using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Net;

/// <summary>
/// The return-path check in front of a server's connection slots (an OpenSCCT addition, docs/ONLINE.md, "Connecting").
/// A UDP source address can be forged, so a request takes no slot until the sender has shown that it receives what is
/// sent to its address: the server answers a first request with a cookie and keeps nothing, the client asks again
/// with the cookie. The cookie is a keyed hash of the address and the time, so the server can check it without
/// having stored it.
/// <para>A request is LiteNetLib's length-prefixed key string (all that builds before the check send and read),
/// <see cref="Marker"/>, <see cref="Version"/> and, the second time, the cookie. A refusal is <see cref="Marker"/>, a
/// kind byte and the cookie or a text for the player. The cookie answer is shorter than the request, so a forged
/// address gets less traffic than the forger sends.</para>
/// </summary>
internal sealed class ConnectionCookie
{
    public const byte Marker = 0xC7;

    public const byte Version = 1;

    /// <summary>Refusal kinds: ask again with this cookie, and refused with a text.</summary>
    public const byte Challenge = 1;

    public const byte Refused = 2;

    public const int Bytes = 16;

    public const int MaxTextBytes = 200;

    /// <summary>A cookie is good for the slot it was made in and the next one: 10 to 20 seconds.</summary>
    private const long SlotMilliseconds = 10_000;

    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);

    /// <summary>A challenge refusal for <paramref name="client"/>.</summary>
    public byte[] ChallengeFor(IPEndPoint client, long nowMilliseconds)
    {
        var refusal = new byte[2 + Bytes];
        refusal[0] = Marker;
        refusal[1] = Challenge;
        Write(client, nowMilliseconds / SlotMilliseconds, refusal.AsSpan(2));
        return refusal;
    }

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
            Write(client, s, expected);
            if (CryptographicOperations.FixedTimeEquals(expected, cookie))
            {
                return true;
            }
        }

        return false;
    }

    private void Write(IPEndPoint client, long slot, Span<byte> cookie)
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
