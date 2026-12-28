using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Net;

/// <summary>
/// The return-path check in front of a server's connection slots (an OpenSCCT addition, docs/ONLINE.md, "Connecting").
/// A UDP source address can be forged, so a hello takes no slot and costs no key agreement until the sender has shown
/// that it receives what is sent to its address: the server answers a first hello with a cookie and keeps nothing, the
/// client says hello again with the cookie. The cookie is a keyed hash of the address and the time, so the server can
/// check it without having stored it.
/// <para>The marker and the refusals belong to the LiteNetLib requests of builds from before encryption.</para>
/// </summary>
internal sealed class ConnectionCookie
{
    public const byte Marker = 0xC7;

    /// <summary>A request of a build that only asks whether an older build runs here; 1 was the check over LiteNetLib requests.</summary>
    public const byte Version = 2;

    /// <summary>The refusal kind with a text for the player.</summary>
    public const byte Refused = 2;

    public const int Bytes = 16;

    public const int MaxTextBytes = 200;

    /// <summary>A cookie is good for the slot it was made in and the next one: 10 to 20 seconds.</summary>
    private const long SlotMilliseconds = 10_000;

    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);

    /// <summary>Writes the cookie of <paramref name="client"/> for now.</summary>
    public void Write(IPEndPoint client, long nowMilliseconds, Span<byte> cookie) => WriteSlot(client, nowMilliseconds / SlotMilliseconds, cookie);

    public bool Check(IPEndPoint client, ReadOnlySpan<byte> cookie, long nowMilliseconds)
    {
        if (cookie.Length != Bytes)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[Bytes];
        long slot = nowMilliseconds / SlotMilliseconds;
        for (long s = slot; s >= slot - 1; s--)
        {
            WriteSlot(client, s, expected);
            if (CryptographicOperations.FixedTimeEquals(expected, cookie))
            {
                return true;
            }
        }

        return false;
    }

    private void WriteSlot(IPEndPoint client, long slot, Span<byte> cookie)
    {
        Span<byte> text = stackalloc byte[16 + 2 + 8];
        IPAddress ip = client.Address.AddressFamily == AddressFamily.InterNetwork ? client.Address.MapToIPv6() : client.Address;
        ip.TryWriteBytes(text, out _);
        BinaryPrimitives.WriteUInt16BigEndian(text[16..], (ushort)client.Port);
        BinaryPrimitives.WriteInt64BigEndian(text[18..], slot);
        Span<byte> hash = stackalloc byte[32];
        HMACSHA256.HashData(_secret, text, hash);
        hash[..Bytes].CopyTo(cookie);
    }

    /// <summary>A refusal with a text the client shows.</summary>
    public static byte[] RefusalText(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int length = Math.Min(utf8.Length, MaxTextBytes);
        var refusal = new byte[2 + length];
        refusal[0] = Marker;
        refusal[1] = Refused;
        utf8.AsSpan(0, length).CopyTo(refusal.AsSpan(2));
        return refusal;
    }

    /// <summary>
    /// Who counts as one address: an IPv4 address, or an IPv6 /64, which is what one home or one rented machine gets.
    /// </summary>
    public static IPAddress AddressKey(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return address;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes);
    }
}
