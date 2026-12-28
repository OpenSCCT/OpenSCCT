using System;
using System.Collections.Generic;
using System.IO;

namespace OpenScct.Net.Discovery;

/// <summary>
/// The fingerprints of servers a player visited by address (trust on first use, spec/net/secure-transport.md): one
/// "address fingerprint" line each, the latest visit last. It only ever informs, it refuses nobody.
/// </summary>
public sealed class KnownHosts(string path)
{
    public const int MaxHosts = 500;

    /// <summary>The game's list.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSCCT", "known-hosts.txt");

    private readonly object _gate = new();

    /// <summary>Notes a visit. False when the server at this address had another key the last time.</summary>
    public bool Remember(string address, string fingerprint)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        lock (_gate)
        {
            try
            {
                List<string> lines = File.Exists(path) ? [.. File.ReadAllLines(path)] : [];
                string? before = lines.FindLast(l => l.StartsWith(address + " ", StringComparison.OrdinalIgnoreCase));
                string line = address + " " + fingerprint;
                if (before == line && lines[^1] == line)
                {
                    return true;
                }

                lines.RemoveAll(l => l == before);
                lines.Add(line);
                if (lines.Count > MaxHosts)
                {
                    lines.RemoveRange(0, lines.Count - MaxHosts);
                }

                if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllLines(path, lines);
                return before is null || before == line;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }
}
