using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Server.Online;

/// <summary>
/// Slows down guessing at a server's admin password (an OpenSCCT addition). After <see cref="FreeTries"/> wrong ones
/// from an address, a player there waits <see cref="WaitMicros"/> after each wrong one of his own. The count goes by
/// address, so leaving and joining again does not start it afresh. The wait goes by player and never grows: nobody can
/// lock out an admin who shares his address, and an admin who mistypes is held up for a moment only.
/// </summary>
internal sealed class PasswordAttempts
{
    public const int FreeTries = 5;

    public const long WaitMicros = 3_000_000;

    /// <summary>An address without a wrong password for this long starts afresh.</summary>
    private const long ForgetMicros = 600_000_000;

    private const int MaxAddresses = 256;

    private readonly Dictionary<string, (int Wrong, long Last)> _addresses = new(StringComparer.Ordinal);

    /// <summary>Seconds a player still has to wait whose last wrong password was at <paramref name="lastWrong"/> (-1: none), or 0.</summary>
    public int WaitSeconds(string? address, long lastWrong, long now)
    {
        long left = lastWrong < 0 ? 0 : lastWrong + WaitMicros - now;
        return left > 0 && _addresses.TryGetValue(Key(address), out (int Wrong, long Last) a) && a.Wrong >= FreeTries
            ? (int)((left + 999_999) / 1_000_000)
            : 0;
    }

    /// <summary>Counts a wrong password; true when it uses up the address's free tries.</summary>
    public bool Failed(string? address, long now)
    {
        string key = Key(address);
        if (!_addresses.TryGetValue(key, out (int Wrong, long Last) a) && _addresses.Count >= MaxAddresses)
        {
            _addresses.Clear();
        }

        int wrong = now - a.Last > ForgetMicros ? 1 : a.Wrong + 1;
        _addresses[key] = (wrong, now);
        return wrong == FreeTries;
    }

    public void Succeeded(string? address) => _addresses.Remove(Key(address));

    /// <summary>Compares without telling by the time it takes how much was right.</summary>
    public static bool Same(string given, string password) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(password)));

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
