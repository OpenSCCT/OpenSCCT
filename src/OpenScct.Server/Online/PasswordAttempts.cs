using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Server.Online;

/// <summary>
/// Slows down guessing at a server's admin password (an OpenSCCT addition): after <see cref="FreeTries"/> wrong ones
/// an address waits a minute, then twice as long after each further one, up to a quarter of an hour. It counts by
/// address, so leaving and joining again does not help.
/// </summary>
internal sealed class PasswordAttempts
{
    public const int FreeTries = 5;

    private const long FirstWaitMicros = 60_000_000;
    private const int MaxDoublings = 4;
    private const int MaxAddresses = 256;

    private readonly Dictionary<string, (int Wrong, long Until)> _addresses = new(StringComparer.Ordinal);

    /// <summary>Seconds this address still has to wait, or 0.</summary>
    public int WaitSeconds(string? address, long now) =>
        _addresses.TryGetValue(Key(address), out (int Wrong, long Until) a) && a.Until > now ? (int)((a.Until - now + 999_999) / 1_000_000) : 0;

    /// <summary>Counts a wrong password; true when the address now has to wait.</summary>
    public bool Failed(string? address, long now)
    {
        string key = Key(address);
        if (!_addresses.TryGetValue(key, out (int Wrong, long Until) a) && _addresses.Count >= MaxAddresses)
        {
            Forget(now);
        }

        int wrong = a.Wrong + 1;
        long wait = wrong < FreeTries ? 0 : Math.Min(FirstWaitMicros << Math.Min(wrong - FreeTries, MaxDoublings), 15 * FirstWaitMicros);
        _addresses[key] = (wrong, now + wait);
        return wait > 0;
    }

    public void Succeeded(string? address) => _addresses.Remove(Key(address));

    /// <summary>Compares without telling by the time it takes how much was right.</summary>
    public static bool Same(string given, string password) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(password)));

    /// <summary>Makes room: those who are not waiting, or else everyone.</summary>
    private void Forget(long now)
    {
        var done = new List<string>();
        foreach ((string key, (int _, long until)) in _addresses)
        {
            if (until <= now)
            {
                done.Add(key);
            }
        }

        foreach (string key in done)
        {
            _addresses.Remove(key);
        }

        if (_addresses.Count >= MaxAddresses)
        {
            _addresses.Clear();
        }
    }

    /// <summary>"ip:port" or "relay ip:port" without the port, which changes with every connection.</summary>
    private static string Key(string? address)
    {
        if (address is null)
        {
            return string.Empty;
        }

        int colon = address.LastIndexOf(':');
        return colon > 0 ? address[..colon] : address;
    }
}
