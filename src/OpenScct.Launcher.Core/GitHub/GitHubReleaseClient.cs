using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;

namespace OpenScct.Launcher.GitHub;

/// <summary>Where releases come from, with optional authentication for callers using a private repository.</summary>
public sealed record ReleaseSource(string Owner, string Repo, string? Token)
{
    public const string DefaultOwner = "OpenSCCT";
    public const string DefaultRepo = "OpenSCCT";

    /// <summary>The public OpenSCCT releases used by the launcher, without GitHub sign-in.</summary>
    public static ReleaseSource Official { get; } = new(DefaultOwner, DefaultRepo, null);

    public bool Authenticated => !string.IsNullOrEmpty(Token);

    /// <summary>GitHub's website, where public release assets download from without an API request.</summary>
    public const string Website = "https://github.com";

    /// <summary>The public download link of asset <paramref name="name"/> in release <paramref name="tag"/>.</summary>
    public string DownloadUrl(string tag, string name) =>
        $"{Website}/{Uri.EscapeDataString(Owner)}/{Uri.EscapeDataString(Repo)}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(name)}";
}

/// <summary>
/// Reads the release list of a repository with conditional requests. The last answer and its ETag are cached on
/// disk, so a check that finds nothing new downloads nothing, and the launcher still shows the last known releases when
/// it is offline or rate limited. Without a token GitHub allows one address 60 requests an hour, and counts the 304 answers
/// too: read the list only as often as <see cref="Update.PollSchedule"/> says.
/// </summary>
public sealed class GitHubReleaseClient
{
    public const string ApiBase = "https://api.github.com";
    public const int PageSize = 30;

    /// <summary>How long GitHub may take for a whole answer before the cached list stands in.</summary>
    public static readonly TimeSpan DefaultAnswerTimeout = TimeSpan.FromSeconds(30);

    /// <summary>GitHub's limit is counted by the hour, so no wait is longer, whatever the PC's clock says.</summary>
    private static readonly TimeSpan LongestRateLimit = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly ReleaseSource _source;
    private readonly string _cacheDir;
    private readonly TimeProvider _time;
    private readonly GitHubRateLimit? _limit;

    /// <param name="limit">Shared by the clients of several repositories: GitHub counts their requests together.</param>
    public GitHubReleaseClient(HttpClient http, ReleaseSource source, string cacheDir, TimeProvider? time = null, GitHubRateLimit? limit = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(cacheDir);
        _http = http;
        _source = source;
        _cacheDir = cacheDir;
        _time = time ?? TimeProvider.System;
        _limit = source.Authenticated ? null : limit;
    }

    /// <summary>A whole answer's time limit. It has to be here: a limit on the caller's token looks like the player's stop.</summary>
    internal TimeSpan AnswerTimeout { get; init; } = DefaultAnswerTimeout;

    public string ReleasesUrl =>
        $"{ApiBase}/repos/{Uri.EscapeDataString(_source.Owner)}/{Uri.EscapeDataString(_source.Repo)}/releases?per_page={PageSize.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The release list, newest first as GitHub returns it, drafts removed.</summary>
    public async Task<ReleaseFeed> GetReleasesAsync(CancellationToken cancel)
    {
        CacheEntry? cached = LoadCache();
        DateTimeOffset now = _time.GetUtcNow();

        if (Later(cached?.RateLimitedUntil, _limit?.Until) is { } until && until > now && until - now <= LongestRateLimit)
        {
            _limit?.Hit(until);
            return FromCache(cached, until, "GitHub rate limit reached; showing the last known releases.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
        AddApiHeaders(request, "application/vnd.github+json");
        if (cached?.ETag is { Length: > 0 } etag && EntityTagHeaderValue.TryParse(etag, out EntityTagHeaderValue? tag))
        {
            request.Headers.IfNoneMatch.Add(tag);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(AnswerTimeout);
        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
            {
                return new ReleaseFeed(Visible(cached.Releases), ReleaseFeedSource.NotModified, null, null);
            }

            if (RateLimit.IsRateLimited(response, now, out DateTimeOffset reset))
            {
                reset = reset > now + LongestRateLimit ? now + LongestRateLimit : reset;
                _limit?.Hit(reset);
                if (cached is not null)
                {
                    cached.RateLimitedUntil = reset;
                    SaveCache(cached);
                }

                return FromCache(cached, reset, "GitHub rate limit reached until " + reset.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) + ". Try again after that time.");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                string why = _source.Authenticated
                    ? $"Repository {_source.Owner}/{_source.Repo} not found, or the token cannot read it."
                    : $"Repository {_source.Owner}/{_source.Repo} not found or not publicly accessible.";
                return FromCache(cached, null, why) with { RepositoryNotFound = true };
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return FromCache(cached, null, "GitHub refused access to the releases (401).");
            }

            if (!response.IsSuccessStatusCode)
            {
                return FromCache(cached, null, $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            string body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            List<ReleaseInfo> releases = JsonSerializer.Deserialize<List<ReleaseInfo>>(body, Json) ?? [];
            var entry = new CacheEntry
            {
                ETag = response.Headers.ETag?.ToString(),
                Releases = releases,
                FetchedAt = now,
            };
            SaveCache(entry);
            return new ReleaseFeed(Visible(releases), ReleaseFeedSource.Network, null, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            // No connection, or one that broke off inside the list.
            return FromCache(cached, null, "GitHub could not be reached (" + ex.Message + ").");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return FromCache(cached, null, "GitHub did not answer in time.");
        }
        catch (JsonException ex)
        {
            return FromCache(cached, null, "GitHub sent a release list that could not be read (" + ex.Message + ").");
        }
    }

    /// <summary>The releases of the last answer, without asking GitHub; empty when there has been none.</summary>
    public IReadOnlyList<ReleaseInfo> KnownReleases() => LoadCache() is { } cached ? Visible(cached.Releases) : [];

    /// <summary>
    /// An asset by its public download link alone, with no request to GitHub's API. Null for a source with a token, whose
    /// repository may be private and have no such links.
    /// </summary>
    public ReleaseAsset? PublicAsset(string tag, string name, long size) => _source.Authenticated
        ? null
        : new ReleaseAsset { Name = name, Size = size, BrowserDownloadUrl = _source.DownloadUrl(tag, name) };

    /// <summary>
    /// One release by its tag (GET /releases/tags/{tag}), for a release older than the first page of the list.
    /// Null when there is none, it is a draft, or GitHub cannot be asked.
    /// </summary>
    public async Task<ReleaseInfo?> GetReleaseByTagAsync(string tag, CancellationToken cancel)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (_limit?.Until > _time.GetUtcNow()) return null;
        string url = $"{ApiBase}/repos/{Uri.EscapeDataString(_source.Owner)}/{Uri.EscapeDataString(_source.Repo)}/releases/tags/{Uri.EscapeDataString(tag)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddApiHeaders(request, "application/vnd.github+json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(AnswerTimeout);
        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                DateTimeOffset now = _time.GetUtcNow();
                if (RateLimit.IsRateLimited(response, now, out DateTimeOffset reset)) _limit?.Hit(reset > now + LongestRateLimit ? now + LongestRateLimit : reset);
                return null;
            }

            string body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            ReleaseInfo? release = JsonSerializer.Deserialize<ReleaseInfo>(body, Json);
            return release is { Draft: false } ? Visible([release])[0] : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>
    /// A request for an asset's bytes. With a token: through the API, which also works for a private repository.
    /// Without one: the public download link, because every API request counts against the 60 an hour GitHub allows
    /// anonymous callers, and a fresh install downloads far more files than that.
    /// </summary>
    public HttpRequestMessage CreateAssetRequest(ReleaseAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        string? url = !_source.Authenticated && !string.IsNullOrEmpty(asset.BrowserDownloadUrl)
            ? asset.BrowserDownloadUrl
            : !string.IsNullOrEmpty(asset.Url) ? asset.Url : asset.BrowserDownloadUrl;
        if (string.IsNullOrEmpty(url))
        {
            throw new ArgumentException("Asset has no URL.", nameof(asset));
        }

        var request = new HttpRequestMessage(HttpMethod.Get, url);

        // HttpClient drops the Authorization header when GitHub redirects to its storage host, as it should.
        AddApiHeaders(request, "application/octet-stream");
        return request;
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null || b > a ? b : a;

    private void AddApiHeaders(HttpRequestMessage request, string accept)
    {
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd(accept);
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (request.Headers.UserAgent.Count == 0)
        {
            request.Headers.UserAgent.ParseAdd("OpenSCCT-Launcher");
        }

        if (_source.Authenticated)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _source.Token);
        }
    }

    /// <summary>The releases without drafts, each without the assets that are still being uploaded.</summary>
    private static List<ReleaseInfo> Visible(IEnumerable<ReleaseInfo> releases)
    {
        List<ReleaseInfo> visible = releases.Where(r => !r.Draft).ToList();
        foreach (ReleaseInfo release in visible)
        {
            release.Assets.RemoveAll(a => !a.IsUploaded);
        }

        return visible;
    }

    private static ReleaseFeed FromCache(CacheEntry? cached, DateTimeOffset? reset, string problem) =>
        cached is null
            ? new ReleaseFeed([], ReleaseFeedSource.None, reset, problem)
            : new ReleaseFeed(Visible(cached.Releases), ReleaseFeedSource.Cache, reset, problem);

    // Keep the release caches already installed before the repositories moved to the organization.
    private string CachePath
    {
        get
        {
            string owner = _source.Owner;
            if (owner.Equals(ReleaseSource.DefaultOwner, StringComparison.OrdinalIgnoreCase) &&
                _source.Repo is "OpenSCCT" or "OpenSCCT-Editor" or "OpenSCCT-Unreal")
                owner = "Lumbridge";
            return Path.Combine(_cacheDir, $"releases-{Safe(owner)}-{Safe(_source.Repo)}-{(_source.Authenticated ? "auth" : "anon")}.json");
        }
    }

    private static string Safe(string s) => string.Concat(s.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_'));

    private CacheEntry? LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return null;
            }

            return JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(CachePath), Json);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveCache(CacheEntry entry)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir);
            AtomicFile.WriteAllText(CachePath, JsonSerializer.Serialize(entry, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be written only costs a full request next time.
        }
    }

    internal sealed class CacheEntry
    {
        public string? ETag { get; set; }

        public DateTimeOffset FetchedAt { get; set; }

        public DateTimeOffset? RateLimitedUntil { get; set; }

        public List<ReleaseInfo> Releases { get; set; } = [];
    }
}

/// <summary>Until when GitHub refuses this address. Every repository's client learns it from the first one that was refused.</summary>
public sealed class GitHubRateLimit
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _until;

    public DateTimeOffset? Until { get { lock (_gate) return _until; } }

    internal void Hit(DateTimeOffset until)
    {
        lock (_gate) if (_until is null || until > _until) _until = until;
    }
}

/// <summary>Reads GitHub's rate limit answers: 403 or 429 with no requests left, or a Retry-After.</summary>
public static class RateLimit
{
    public static bool IsRateLimited(HttpResponseMessage response, DateTimeOffset now, out DateTimeOffset reset)
    {
        ArgumentNullException.ThrowIfNull(response);
        reset = now;
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
        {
            return false;
        }

        if (response.Headers.RetryAfter is { } retry)
        {
            reset = retry.Date ?? now + (retry.Delta ?? TimeSpan.FromMinutes(1));
            return true;
        }

        if (Header(response, "X-RateLimit-Remaining") is "0")
        {
            // Counted from the answer's own date, so that a wrong clock on this PC does not stretch the wait.
            reset = long.TryParse(Header(response, "X-RateLimit-Reset"), NumberStyles.None, CultureInfo.InvariantCulture, out long epoch)
                ? now + (DateTimeOffset.FromUnixTimeSeconds(epoch) - (response.Headers.Date ?? now))
                : now + TimeSpan.FromMinutes(5);
            return true;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            reset = now + TimeSpan.FromMinutes(1);
            return true;
        }

        return false;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
}
