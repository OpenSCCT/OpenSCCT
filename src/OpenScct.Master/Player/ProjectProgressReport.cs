using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Master.Player;

/// <summary>
/// Serves one immutable report per page. The report comes from the decomp repository's main branch when a feed is
/// configured, then from the sidecar file (which each fetch refreshes), then from the copy embedded at build time.
/// </summary>
internal sealed class ProjectProgressReport : IDisposable
{
    internal const string Filename = "project-progress.json";
    internal const string MainFeed = "https://raw.githubusercontent.com/OpenSCCT/scct-decomp/main/reports/progress.json";
    private const int MaxReportBytes = 1024 * 1024;
    private static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    private static readonly JsonElement Embedded = ReadEmbedded();
    private static readonly Lazy<HttpClient> SharedClient = new(CreateClient);
    private readonly string _path;
    private readonly string? _feed;
    private readonly HttpClient? _client;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private JsonElement _editions = Embedded;
    private JsonElement? _fetched;
    private byte[]? _previous;
    private DateTimeOffset? _checked;
    private ITimer? _timer;
    private bool _disposed;

    /// <param name="path">The sidecar file.</param>
    /// <param name="feed">The report URL to poll, or null or empty to serve only the sidecar and the embedded copy.</param>
    internal ProjectProgressReport(string path, string? feed = null, HttpClient? client = null, TimeProvider? time = null)
    {
        _path = path;
        _feed = string.IsNullOrWhiteSpace(feed) ? null : feed;
        _client = client;
        _time = time ?? TimeProvider.System;
    }

    private static JsonElement ReadEmbedded()
    {
        using var stream = typeof(ProjectProgressReport).Assembly.GetManifestResourceStream(Filename)
            ?? throw new InvalidDataException("The embedded project progress report is missing.");
        using var report = JsonDocument.Parse(stream);
        return report.RootElement.GetProperty("editions").Clone();
    }

    /// <summary>When the feed last answered with a valid report, or null when it has not since the start.</summary>
    internal DateTimeOffset? Checked
    {
        get { lock (_gate) return _checked; }
    }

    /// <summary>
    /// Polls the feed from now on, whether or not anyone opens a page: a refresh started by a visit would show that
    /// visitor the old report. Does nothing without a feed.
    /// </summary>
    internal void Start()
    {
        lock (_gate)
        {
            if (_feed is null || _disposed || _timer is not null) return;
            _timer = _time.CreateTimer(_ => _ = RefreshAsync(), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    internal JsonElement ReadEditions()
    {
        lock (_gate)
        {
            if (_fetched is JsonElement fetched) return fetched;
            if (!File.Exists(_path)) return _editions;
            try
            {
                byte[] data = File.ReadAllBytes(_path);
                if (_previous is not null && data.AsSpan().SequenceEqual(_previous)) return _editions;
                _previous = data;
                if (Parse(data) is JsonElement editions) _editions = editions;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Keep serving the last complete report if an operator supplies an unreadable file.
            }
            return _editions;
        }
    }

    /// <summary>Fetches the feed once. A failed or invalid fetch keeps the current report and retries sooner.</summary>
    internal async Task RefreshAsync()
    {
        bool fetched = false;
        try
        {
            using HttpResponseMessage response = await (_client ?? SharedClient.Value)
                .GetAsync(_feed, HttpCompletionOption.ResponseContentRead, CancellationToken.None).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            byte[] data = await response.Content.ReadAsByteArrayAsync(CancellationToken.None).ConfigureAwait(false);
            if (data.Length <= MaxReportBytes && Parse(data) is JsonElement editions)
            {
                lock (_gate)
                {
                    _fetched = editions;
                    _checked = _time.GetUtcNow();
                }

                fetched = true;
                Persist(data);
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            // GitHub unreachable: keep serving the last good copy.
        }
        finally
        {
            // One shot at a time, so a slow fetch never overlaps the next one.
            lock (_gate) _timer?.Change(fetched ? PollEvery : RetryAfter, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Keeps the fetched report across restarts. Best effort: the in-memory copy is served either way.</summary>
    private void Persist(byte[] data)
    {
        string temporary = _path + ".fetch";
        try
        {
            if (File.Exists(_path) && File.ReadAllBytes(_path).AsSpan().SequenceEqual(data)) return;
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The editions of a complete schema-1 report, or null.</summary>
    private static JsonElement? Parse(byte[] data)
    {
        try
        {
            using JsonDocument report = JsonDocument.Parse(data);
            JsonElement root = report.RootElement;
            if (root.GetProperty("schema_version").GetInt32() == 1 && ValidEditions(root.GetProperty("editions")))
                return root.GetProperty("editions").Clone();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException
            or FormatException or OverflowException)
        {
        }
        return null;
    }

    private static bool ValidEditions(JsonElement editions)
    {
        var remaining = new HashSet<string?> { "ps2", "pc" };
        long matchedTotal = 0;
        foreach (JsonElement edition in editions.EnumerateArray())
        {
            if (!remaining.Remove(edition.GetProperty("id").GetString()) || !HasText(edition, "stage")) return false;
            var ids = new HashSet<string?>();
            foreach (JsonElement target in edition.GetProperty("targets").EnumerateArray())
            {
                if (!HasText(target, "id") || !ids.Add(target.GetProperty("id").GetString())
                    || !HasText(target, "label") || !HasText(target, "scope") || !HasText(target, "evidence")) return false;
                long matched = target.GetProperty("matched_bytes").GetInt64();
                long candidates = target.GetProperty("candidate_bytes").GetInt64();
                long matchedUnits = target.GetProperty("matched_units").GetInt64();
                long candidateUnits = target.GetProperty("candidate_units").GetInt64();
                if (matchedUnits < 0 || matchedUnits > matched || candidateUnits < 0 || candidateUnits > candidates)
                    return false;
                JsonElement total = target.GetProperty("total_bytes");
                if (total.ValueKind != JsonValueKind.Null && checked(matched + candidates) > total.GetInt64()) return false;
                matchedTotal = checked(matchedTotal + matched);
            }
        }
        return remaining.Count == 0;
    }

    private static bool HasText(JsonElement entry, string property) =>
        !string.IsNullOrWhiteSpace(entry.GetProperty(property).GetString());

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxReportBytes };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OpenSCCT-PlayerHub/1.0");
        return client;
    }
}
