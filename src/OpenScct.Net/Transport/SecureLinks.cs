using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace OpenScct.Net;

/// <summary>What the links need from the socket under them. Called under the links' lock.</summary>
internal interface ILinkOwner
{
    void Send(NetPath path, ReadOnlySpan<byte> packet);

    /// <summary>A game datagram of a link, decrypted.</summary>
    void Deliver(SecureLink link, ReadOnlySpan<byte> datagram);
}

/// <summary>One encrypted connection, over whichever of its paths works best.</summary>
internal sealed class SecureLink(int id, bool isServer, ushort localId)
{
    public int Id { get; } = id;

    public bool IsServer { get; } = isServer;

    /// <summary>The number the other side writes on packets for this link.</summary>
    public ushort LocalId { get; } = localId;

    public SecureHandshake.Keys? Keys { get; set; }

    public bool Established => Keys is not null;

    /// <summary>The other side closed the link, or nothing came from it for too long.</summary>
    public bool Gone { get; set; }

    public List<NetPath> Paths { get; } = new(4);

    public NetPath? Active { get; set; }

    public ulong SendCounter { get; set; }

    public ReplayWindow Window { get; } = new();

    public long Started { get; init; }

    public long EstablishedAt { get; set; }

    public long LastHeard { get; set; }

    public int Beats { get; set; }

    // ---- client ----

    public SecureHandshake? Handshake { get; init; }

    /// <summary>The server's fingerprint as the master gave it, or null for a typed address (any server will do).</summary>
    public string? ExpectedHost { get; init; }

    /// <summary>Datagrams from before the link stood: they leave with its first moment instead of waiting for a resend.</summary>
    public List<byte[]> Early { get; } = new(SecureLinks.MaxEarly);

    /// <summary>How often the client changed its path.</summary>
    public int Moves { get; set; }

    // ---- server ----

    public byte[]? HelloKey { get; init; }

    public byte[]? Answer { get; init; }

    /// <summary>The counter of the newest packet that says which path the client uses.</summary>
    public ulong ChosenAt { get; set; }

    /// <summary>The path the client uses, while its address is still being checked.</summary>
    public NetPath? Wanted { get; set; }

    public long ForgedSecond { get; set; }

    public int ForgedInSecond { get; set; }

    public bool Admitted { get; set; }

    /// <summary>The address the connection limits count it under (the one it connected from).</summary>
    public IPAddress? Counted { get; init; }

    public long Since { get; init; }

    public NetPath? Find(in PathKey key)
    {
        foreach (NetPath p in Paths)
        {
            if (p.Key.Kind == key.Kind && p.Key.Session == key.Session && p.Key.Token == key.Token && p.Key.EndPoint.Equals(key.EndPoint))
            {
                return p;
            }
        }

        return null;
    }
}

/// <summary>A hello that proved its address and waits for the server's thread.</summary>
internal readonly record struct PendingHello(PathKey From, byte[] Core);

/// <summary>
/// The encrypted connections of one socket (spec/net/secure-transport.md): the handshake, the packets, and which
/// path each link takes. It knows no sockets and no clock, so tests run it on simulated networks. Not locked itself:
/// its owner holds one lock around every call.
/// </summary>
internal sealed class SecureLinks
{
    // First bytes of our packets. LiteNetLib's have a value under 19 in the low five bits; ours have 31.
    public const byte Hello = 0x1F;
    public const byte CookieAnswer = 0x3F;
    public const byte Answer = 0x5F;
    public const byte Refused = 0x7F;
    public const byte Data = 0x9F;
    public const byte Control = 0xBF;

    /// <summary>First byte, link id and the low half of the counter's low word.</summary>
    public const int HeaderBytes = 1 + 2 + 2;

    /// <summary>What encryption adds to a datagram.</summary>
    public const int Overhead = HeaderBytes + PacketCipher.TagBytes;

    /// <summary>A hello is padded to more than any answer to it, so a forged sender address gains nothing.</summary>
    public const int HelloBytes = 240;

    private const int EchoBytes = 8;
    private const int EchoedHeader = 1 + 2 + EchoBytes;
    public const int MaxRefusalText = 200;

    public const int MaxEarly = 2;
    public const int MaxPaths = 8;
    public const int MaxPending = 256;

    /// <summary>Forged packets a link looks at in a second when they come from an address it does not know.</summary>
    public const int MaxForgedPerSecond = 64;

    private const ulong LastCounter = 1UL << 48;

    private const long Millisecond = 1000;
    private const long Second = 1_000_000;

    private const byte Probe = 1;
    private const byte ProbeAnswer = 2;
    private const byte Close = 3;
    private const byte Beat = 4;
    private const byte ChosenFlag = 1;
    private const int ProbeBytes = 2 + 8;

    /// <summary>A link nothing came over for this long is let go (the game's own timeout is shorter).</summary>
    public const long SilenceMicros = 30 * Second;

    /// <summary>A direct path may be this much slower than the relay and still be taken.</summary>
    private const long RelayBonus = 20 * Millisecond;

    /// <summary>The path in use counts as broken after this much silence, when another one answers.</summary>
    private const long BrokenAfter = 1 * Second;

    private readonly ILinkOwner _owner;
    private readonly HostIdentity? _identity;
    private readonly NetGuardStats _guards;
    private readonly ConnectionCookie _cookie = new();
    private readonly Dictionary<ushort, SecureLink> _byLocalId = new();
    private readonly List<SecureLink> _links = new();
    private readonly Queue<PendingHello> _pending = new();
    private readonly List<Acceptance> _accepting = new();
    private readonly byte[] _packet = new byte[2048];
    private readonly byte[] _plain = new byte[2048];

    /// <param name="identity">The server's lasting key; null for a client.</param>
    public SecureLinks(ILinkOwner owner, HostIdentity? identity, NetGuardStats guards)
    {
        _owner = owner;
        _identity = identity;
        _guards = guards;
    }

    /// <summary>The ciphers this side takes (less in tests).</summary>
    public CipherSuites Suites { get; set; } = SecureHandshake.Supported;

    public IReadOnlyList<SecureLink> Links => _links;

    /// <summary>The link a packet names, if it is one of ours.</summary>
    public SecureLink? Named(ReadOnlySpan<byte> packet) =>
        packet.Length >= 3 ? _byLocalId.GetValueOrDefault(BinaryPrimitives.ReadUInt16LittleEndian(packet[1..])) : null;

    public int Pending => _pending.Count;

    private static ReadOnlySpan<byte> KeyOf(ReadOnlySpan<byte> core) => core.Slice(4, SecureHandshake.PublicKeyBytes);

    private ushort NewLocalId()
    {
        ushort id;
        do
        {
            id = (ushort)RandomNumberGenerator.GetInt32(1, 65536);
        }
        while (_byLocalId.ContainsKey(id) || _accepting.Exists(a => a.LocalId == id));
        return id;
    }

    private void Add(SecureLink link)
    {
        _links.Add(link);
        _byLocalId[link.LocalId] = link;
    }

    /// <summary>Forgets a link without a word to the other side.</summary>
    public void Remove(SecureLink link)
    {
        if (_links.Remove(link))
        {
            _byLocalId.Remove(link.LocalId);
            link.Handshake?.Dispose();
            link.Keys?.Send.Dispose();
            link.Keys?.Receive.Dispose();
        }
    }

    // ---- client -------------------------------------------------------------------------------------------------

    public SecureLink Connect(int id, string? expectedHost, long now)
    {
        ushort local = NewLocalId();
        var link = new SecureLink(id, isServer: false, local)
        {
            Handshake = new SecureHandshake(local, Suites), ExpectedHost = expectedHost, Started = now, LastHeard = now,
        };
        Add(link);
        return link;
    }

    /// <summary>Adds a way to try from <paramref name="start"/> on. On a link that stands it is only tested, for a move.</summary>
    public NetPath AddPath(SecureLink link, in PathKey key, RouteKind route, long start)
    {
        if (link.Find(key) is { } known)
        {
            return known;
        }

        var path = new NetPath(key, route) { NextHello = start, NextProbe = start };
        MakeRoom(link);
        link.Paths.Add(path);
        return path;
    }

    private static void MakeRoom(SecureLink link)
    {
        if (link.Paths.Count < MaxPaths)
        {
            return;
        }

        NetPath? oldest = null;
        foreach (NetPath p in link.Paths)
        {
            if (p != link.Active && p != link.Wanted && (oldest is null || p.LastHeard < oldest.LastHeard))
            {
                oldest = p;
            }
        }

        if (oldest is not null)
        {
            link.Paths.Remove(oldest);
        }
    }

    private void SendHello(SecureLink link, NetPath path, long now)
    {
        Span<byte> hello = _packet.AsSpan(0, HelloBytes);
        hello.Clear();
        hello[0] = Hello;
        link.Handshake!.HelloCore.CopyTo(hello[1..]);
        path.Cookie?.CopyTo(hello[(1 + SecureHandshake.HelloCoreBytes)..]);
        path.Hellos++;
        if (path.FirstHello < 0)
        {
            path.FirstHello = now;
        }

        // 200 ms after the first, then slower: a lost packet costs little, and a line of 250 ms sees two copies.
        path.NextHello = now + Math.Min(100 + 100 * path.Hellos, 500) * Millisecond;
        _owner.Send(path, hello);
    }

    // ---- server -------------------------------------------------------------------------------------------------

    /// <summary>The next hello to decide about, or false.</summary>
    public bool TryTakePending(out PendingHello hello) => _pending.TryDequeue(out hello);

    /// <summary>A hello that was let in and whose key agreement is under way.</summary>
    public sealed record Acceptance(PendingHello Hello, int Id, ushort LocalId, IPAddress? Counted, long Since)
    {
        internal byte[] Answer { get; } = new byte[1 + 2 + SecureHandshake.AnswerBytes];

        internal SecureHandshake.Keys? Keys { get; set; }
    }

    /// <summary>The acceptances under way: they hold a slot already.</summary>
    public IReadOnlyList<Acceptance> Accepting => _accepting;

    /// <summary>Lets a hello in. <see cref="Agree"/> and <see cref="Finish"/> follow.</summary>
    public Acceptance Begin(in PendingHello hello, int id, IPAddress? counted, long since)
    {
        var acceptance = new Acceptance(hello, id, NewLocalId(), counted, since);
        _accepting.Add(acceptance);
        return acceptance;
    }

    /// <summary>The key agreement: some milliseconds of arithmetic that need no lock, so not on the game's thread.</summary>
    public void Agree(Acceptance acceptance)
    {
        acceptance.Answer[0] = Answer;
        acceptance.Hello.Core.AsSpan(2, 2).CopyTo(acceptance.Answer.AsSpan(1));
        SecureHandshake.TryAnswer(_identity!, acceptance.Hello.Core, acceptance.LocalId, Suites, acceptance.Answer.AsSpan(3), out SecureHandshake.Keys? keys);
        acceptance.Keys = keys;
    }

    /// <summary>Makes the link and answers the client; null when the hello made no sense.</summary>
    public SecureLink? Finish(Acceptance acceptance, long now)
    {
        _accepting.Remove(acceptance);
        if (acceptance.Keys is not { } keys)
        {
            _guards.Count(NetGuard.HandshakeInvalid);
            return null;
        }

        PendingHello hello = acceptance.Hello;
        var link = new SecureLink(acceptance.Id, isServer: true, acceptance.LocalId)
        {
            Keys = keys, HelloKey = KeyOf(hello.Core).ToArray(), Answer = acceptance.Answer, Counted = acceptance.Counted, Since = acceptance.Since,
            Started = now, EstablishedAt = now, LastHeard = now,
        };
        var path = new NetPath(hello.From, hello.From.Kind == PathKind.Udp ? RouteKind.Direct : RouteKind.Relay)
        {
            Valid = true, LastHeard = now, NextProbe = now + Second,
        };
        link.Paths.Add(path);
        link.Active = path;
        Add(link);
        _owner.Send(path, acceptance.Answer);
        return link;
    }

    public void Refuse(in PathKey to, ReadOnlySpan<byte> core, string text, bool otherVersion = false)
    {
        Span<byte> packet = stackalloc byte[EchoedHeader + 1 + MaxRefusalText];
        WriteEchoed(packet, Refused, core);
        packet[EchoedHeader] = otherVersion ? (byte)1 : (byte)0;
        Encoding.UTF8.TryGetBytes(text, packet[(EchoedHeader + 1)..], out int length);
        _owner.Send(new NetPath(to, RouteKind.Direct), packet[..(EchoedHeader + 1 + length)]);
    }

    private static void WriteEchoed(Span<byte> packet, byte kind, ReadOnlySpan<byte> core)
    {
        packet[0] = kind;
        core.Slice(2, 2).CopyTo(packet[1..]);
        KeyOf(core)[..EchoBytes].CopyTo(packet[3..]);
    }

    /// <summary>A key to keep: the socket library may hand out an endpoint it goes on using itself.</summary>
    private static PathKey Own(in PathKey key) =>
        key.EndPoint.GetType() == typeof(IPEndPoint) ? key : key with { EndPoint = new IPEndPoint(key.EndPoint.Address, key.EndPoint.Port) };

    private void ReceivedHello(in PathKey from, ReadOnlySpan<byte> packet, long now)
    {
        if (_identity is null || packet.Length < 1 + SecureHandshake.HelloCoreBytes + ConnectionCookie.Bytes)
        {
            return;
        }

        ReadOnlySpan<byte> core = packet.Slice(1, SecureHandshake.HelloCoreBytes);
        if (core[0] != SecureHandshake.Version)
        {
            Refuse(from, core, ControlMessage.VersionMismatchText, otherVersion: true);
            return;
        }

        // A relay session needs no cookie: the relay passes answers on to the address its token was used from.
        if (from.Kind == PathKind.Udp &&
            !_cookie.Check(from.EndPoint, packet.Slice(1 + SecureHandshake.HelloCoreBytes, ConnectionCookie.Bytes), now / Millisecond))
        {
            _guards.Count(NetGuard.CookieAsked);
            Span<byte> answer = stackalloc byte[EchoedHeader + ConnectionCookie.Bytes];
            WriteEchoed(answer, CookieAnswer, core);
            _cookie.Write(from.EndPoint, now / Millisecond, answer[EchoedHeader..]);
            _owner.Send(new NetPath(from, RouteKind.Direct), answer);
            return;
        }

        foreach (SecureLink link in _links)
        {
            if (link.HelloKey is { } key && KeyOf(core).SequenceEqual(key))
            {
                // Our answer got lost, or the client tries another way as well. Who proves himself there comes later.
                _owner.Send(link.Find(from) ?? new NetPath(from, RouteKind.Direct), link.Answer);
                return;
            }
        }

        foreach (PendingHello waiting in _pending)
        {
            if (KeyOf(waiting.Core).SequenceEqual(KeyOf(core)))
            {
                return;
            }
        }

        foreach (Acceptance acceptance in _accepting)
        {
            if (KeyOf(acceptance.Hello.Core).SequenceEqual(KeyOf(core)))
            {
                return;
            }
        }

        if (_pending.Count >= MaxPending)
        {
            _guards.Count(NetGuard.HandshakeQueue);
            return;
        }

        _pending.Enqueue(new PendingHello(Own(from), core.ToArray()));
    }

    // ---- packets ------------------------------------------------------------------------------------------------

    /// <summary>True for a first byte of ours.</summary>
    public static bool IsOurs(byte first) => (first & 0x1F) == 0x1F && first <= Control;

    /// <summary>A packet of ours arrived.</summary>
    public void Receive(in PathKey from, ReadOnlySpan<byte> packet, long now)
    {
        switch (packet[0])
        {
            case Hello:
                ReceivedHello(from, packet, now);
                break;
            case CookieAnswer or Refused when packet.Length >= EchoedHeader:
                ReceivedEchoed(from, packet, now);
                break;
            case Answer when packet.Length == 1 + 2 + SecureHandshake.AnswerBytes:
                ReceivedAnswer(from, packet, now);
                break;
            case Data or Control when packet.Length >= Overhead:
                ReceivedSealed(from, packet, now);
                break;
        }
    }

    private void ReceivedEchoed(in PathKey from, ReadOnlySpan<byte> packet, long now)
    {
        if (!_byLocalId.TryGetValue(BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]), out SecureLink? link) || link.Established ||
            link.Handshake is not { } handshake || link.Find(from) is not { Failure: null } path ||
            !KeyOf(handshake.HelloCore)[..EchoBytes].SequenceEqual(packet.Slice(3, EchoBytes)))
        {
            return;
        }

        path.Answered = true;
        ReadOnlySpan<byte> rest = packet[EchoedHeader..];
        if (packet[0] == CookieAnswer)
        {
            if (rest.Length == ConnectionCookie.Bytes && (path.Cookie is null || !rest.SequenceEqual(path.Cookie)))
            {
                path.Cookie = rest.ToArray();
                SendHello(link, path, now);
            }
        }
        else if (rest.Length > 0)
        {
            path.OtherVersion = rest[0] == 1;
            path.Failure = rest.Length > 1 ? Encoding.UTF8.GetString(rest[1..Math.Min(rest.Length, 1 + MaxRefusalText)]) : "The server refused the connection.";
        }
    }

    private void ReceivedAnswer(in PathKey from, ReadOnlySpan<byte> packet, long now)
    {
        if (!_byLocalId.TryGetValue(BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]), out SecureLink? link) || link.IsServer ||
            link.Handshake is not { } handshake)
        {
            return;
        }

        NetPath? path = link.Find(from);
        if (link.Established || path?.Failure is not null)
        {
            // The same server's answer on a second path: it is reached there too.
            if (path is not null && link.Established)
            {
                path.Answered = true;
                path.NextProbe = Math.Min(path.NextProbe, now);
            }

            return;
        }

        if (!handshake.TryFinish(packet[3..], out SecureHandshake.Keys? keys))
        {
            _guards.Count(NetGuard.HandshakeInvalid);
            return;
        }

        if (link.ExpectedHost is { } expected && expected != keys.HostFingerprint)
        {
            _guards.Count(NetGuard.WrongHost);
            keys.Send.Dispose();
            keys.Receive.Dispose();
            if (path is not null)
            {
                path.Failure = "Another server answered at this address.";
            }

            return;
        }

        // Some routers answer from the server's own address when both are behind them.
        path ??= AddPath(link, Own(from), RouteKind.Direct, now);
        link.Keys = keys;
        link.EstablishedAt = now;
        link.LastHeard = now;
        link.Active = path;
        path.Answered = true;
        path.Valid = true;
        path.LastHeard = now;
        path.RoundTrip = path.Hellos == 1 ? now - path.FirstHello : -1;
        foreach (NetPath p in link.Paths)
        {
            p.NextProbe = p.FirstHello >= 0 ? now : Math.Max(now, p.NextHello);
        }

        foreach (byte[] early in link.Early)
        {
            Seal(link, path, Data, early);
        }

        link.Early.Clear();
    }

    private void ReceivedSealed(in PathKey from, ReadOnlySpan<byte> packet, long now)
    {
        if (!_byLocalId.TryGetValue(BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]), out SecureLink? link) || link.Keys is not { } keys || link.Gone)
        {
            return;
        }

        NetPath? path = link.Find(from);
        if (path is null && !MayTry(link, now))
        {
            _guards.Count(NetGuard.ForgedPacket);
            return;
        }

        ulong counter = link.Window.Expand(BinaryPrimitives.ReadUInt16LittleEndian(packet[3..]));
        if (!link.Window.IsNew(counter))
        {
            _guards.Count(NetGuard.RepeatedPacket);
            return;
        }

        ReadOnlySpan<byte> sealedText = packet[HeaderBytes..];
        if (sealedText.Length > _plain.Length || !keys.Receive.TryOpen(counter, packet[..HeaderBytes], sealedText, _plain))
        {
            _guards.Count(NetGuard.ForgedPacket);
            if (path is null)
            {
                link.ForgedInSecond++;
            }

            return;
        }

        link.Window.Mark(counter);
        link.LastHeard = now;
        ReadOnlySpan<byte> plain = _plain.AsSpan(0, sealedText.Length - PacketCipher.TagBytes);
        if (path is null)
        {
            // Genuine, from an address we have not seen: the player's router or network changed.
            path = AddPath(link, Own(from), from.Kind == PathKind.Udp ? RouteKind.Direct : RouteKind.Relay, now);
        }

        path.LastHeard = now;
        if (packet[0] == Data)
        {
            Chosen(link, path, counter, now);
            _owner.Deliver(link, plain);
            return;
        }

        switch (plain.Length > 0 ? plain[0] : 0)
        {
            case Probe when plain.Length >= ProbeBytes:
                if ((plain[1] & ChosenFlag) != 0)
                {
                    Chosen(link, path, counter, now);
                }

                Span<byte> reply = stackalloc byte[ProbeBytes];
                plain[..ProbeBytes].CopyTo(reply);
                reply[0] = ProbeAnswer;
                reply[1] = 0;
                Seal(link, path, Control, reply);
                break;
            case ProbeAnswer when plain.Length >= ProbeBytes:
                if (path.ProbeOpen && BinaryPrimitives.ReadUInt64LittleEndian(plain[2..]) == path.ProbeNonce)
                {
                    Proved(link, path, now);
                }

                break;
            case Beat:
                Chosen(link, path, counter, now);
                link.Beats++;
                break;
            case Close:
                link.Gone = true;
                break;
        }
    }

    /// <summary>A packet from an unknown address costs a try to open it: a link affords only so many forged ones.</summary>
    private static bool MayTry(SecureLink link, long now)
    {
        if (now / Second != link.ForgedSecond)
        {
            link.ForgedSecond = now / Second;
            link.ForgedInSecond = 0;
        }

        return link.ForgedInSecond < MaxForgedPerSecond;
    }

    /// <summary>Server: the client sent this over the path it uses. Ours follows, once the address proved to be his.</summary>
    private void Chosen(SecureLink link, NetPath path, ulong counter, long now)
    {
        if (!link.IsServer || counter < link.ChosenAt)
        {
            return;
        }

        link.ChosenAt = counter;
        if (path == link.Active)
        {
            link.Wanted = null;
        }
        else if (path.Valid)
        {
            Move(link, path);
        }
        else
        {
            // Someone on the way may have passed a genuine packet on from an address of his choice: ask there first.
            if (link.Wanted != path)
            {
                link.Wanted = path;
                _guards.Count(NetGuard.AddressChecked);
            }

            if (!path.ProbeOpen || now - path.ProbeSent > 100 * Millisecond)
            {
                SendProbe(link, path, now);
            }
        }
    }

    private void Proved(SecureLink link, NetPath path, long now)
    {
        path.ProbeOpen = false;
        path.Valid = true;
        path.Answers++;
        long sample = now - path.ProbeSent;
        path.RoundTrip = path.RoundTrip < 0 ? sample : (path.RoundTrip * 3 + sample) / 4;
        if (link.Wanted == path)
        {
            Move(link, path);
        }
    }

    private static void Move(SecureLink link, NetPath path)
    {
        link.Active = path;
        link.Wanted = null;
        link.Moves++;
    }

    private void SendProbe(SecureLink link, NetPath path, long now)
    {
        Span<byte> probe = stackalloc byte[ProbeBytes];
        probe[0] = Probe;
        probe[1] = !link.IsServer && path == link.Active ? ChosenFlag : (byte)0;
        RandomNumberGenerator.Fill(probe[2..]);
        if (path.ProbeOpen)
        {
            path.Answers = 0;
        }

        path.ProbeNonce = BinaryPrimitives.ReadUInt64LittleEndian(probe[2..]);
        path.ProbeSent = now;
        path.ProbeOpen = true;
        Seal(link, path, Control, probe);
    }

    private bool Seal(SecureLink link, NetPath path, byte kind, ReadOnlySpan<byte> plain)
    {
        if (link.Keys is not { } keys || link.SendCounter >= LastCounter)
        {
            return false;
        }

        ulong counter = link.SendCounter++;
        Span<byte> packet = _packet.AsSpan(0, plain.Length + Overhead);
        packet[0] = kind;
        BinaryPrimitives.WriteUInt16LittleEndian(packet[1..], keys.RemoteLinkId);
        BinaryPrimitives.WriteUInt16LittleEndian(packet[3..], (ushort)counter);
        keys.Send.Seal(counter, packet[..HeaderBytes], plain, packet[HeaderBytes..]);
        _owner.Send(path, packet);
        return true;
    }

    /// <summary>Sends a game datagram. Before the link stands the first few wait for it.</summary>
    public bool Send(SecureLink link, ReadOnlySpan<byte> datagram)
    {
        if (link.Gone)
        {
            return false;
        }

        if (link.Active is { } path && link.Established)
        {
            return Seal(link, path, Data, datagram);
        }

        if (link.Early.Count >= MaxEarly)
        {
            return false;
        }

        link.Early.Add(datagram.ToArray());
        return true;
    }

    public void SendBeat(SecureLink link)
    {
        if (link is { Established: true, Gone: false, Active: { } path })
        {
            Seal(link, path, Control, [Beat]);
        }
    }

    /// <summary>Tells the other side that the link ends (three times, one may get lost), and forgets it.</summary>
    public void Disconnect(SecureLink link)
    {
        if (link is { Established: true, Gone: false, Active: { } path })
        {
            for (int i = 0; i < 3; i++)
            {
                Seal(link, path, Control, [Close]);
            }
        }

        Remove(link);
    }

    // ---- time ---------------------------------------------------------------------------------------------------

    /// <summary>Repeats hellos, probes paths and picks among them. Call about every 50 ms.</summary>
    public void Tick(long now)
    {
        for (int i = _links.Count - 1; i >= 0; i--)
        {
            SecureLink link = _links[i];
            if (link.Gone)
            {
                continue;
            }

            if (!link.Established)
            {
                foreach (NetPath path in link.Paths)
                {
                    if (path.Failure is null && now >= path.NextHello)
                    {
                        SendHello(link, path, now);
                    }
                }

                continue;
            }

            if (now - link.LastHeard > SilenceMicros)
            {
                link.Gone = true;
                continue;
            }

            if (!link.IsServer)
            {
                Choose(link, now);
            }

            bool silent = IsSilent(link, now);
            foreach (NetPath path in link.Paths)
            {
                if (path.Failure is not null || (path != link.Active && (link.IsServer || (path.IsRelay && !silent && !IsFresh(link, path, now)))))
                {
                    continue;
                }

                if (now >= path.NextProbe || (silent && path.NextProbe - now > 300 * Millisecond))
                {
                    path.NextProbe = now + ProbeInterval(link, path, now);
                    SendProbe(link, path, now);
                }
            }
        }
    }

    private static bool IsSilent(SecureLink link, long now) => link.Active is { } active && now - active.LastHeard > BrokenAfter;

    /// <summary>A relay path that is not in use is asked only while it was just tried: then its session at the relay may lapse.</summary>
    private static bool IsFresh(SecureLink link, NetPath path, long now) => path.FirstHello >= 0 && now - link.EstablishedAt < 10 * Second;

    /// <summary>
    /// Often while a better path may turn up or the one in use is silent, once a second on the one in use, and every
    /// 15 s on the others, so that a router keeps them open for the day the one in use breaks.
    /// </summary>
    private static long ProbeInterval(SecureLink link, NetPath path, long now)
    {
        long age = now - link.EstablishedAt;
        if (link.IsServer)
        {
            return Second;
        }

        if (IsSilent(link, now))
        {
            return 300 * Millisecond;
        }

        if (path == link.Active)
        {
            return age < 3 * Second ? 250 * Millisecond : Second;
        }

        if (!path.Answered && !path.Valid && age > 120 * Second)
        {
            return 60 * Second;
        }

        return age < 10 * Second ? 250 * Millisecond : link.Active!.IsRelay && age < 120 * Second ? Second : 15 * Second;
    }

    /// <summary>Client: moves to a path that is better than the one in use, or that still works when that one does not.</summary>
    private void Choose(SecureLink link, long now)
    {
        NetPath active = link.Active!;
        NetPath? best = null;
        bool broken = now - active.LastHeard > Math.Max(BrokenAfter, 4 * active.RoundTrip);
        foreach (NetPath path in link.Paths)
        {
            if (path == active || !path.Valid || path.Failure is not null || path.RoundTrip < 0 || now - path.LastHeard > BrokenAfter)
            {
                continue;
            }

            bool better = broken ||
                (active.IsRelay && !path.IsRelay ? path.Answers >= 3 && (active.RoundTrip < 0 || path.RoundTrip <= active.RoundTrip + RelayBonus)
                : active.IsRelay == path.IsRelay && path.Answers >= 3 && active.RoundTrip >= 0 && now - link.EstablishedAt < 10 * Second &&
                    path.RoundTrip + Math.Max(5 * Millisecond, active.RoundTrip / 10) < active.RoundTrip);
            if (better && (best is null || (best.IsRelay && !path.IsRelay) || (best.IsRelay == path.IsRelay && path.RoundTrip < best.RoundTrip)))
            {
                best = path;
            }
        }

        if (best is not null)
        {
            Move(link, best);
            best.NextProbe = now;
        }
    }

    /// <summary>
    /// Why a client's link will not come about, or null while there is hope: every way is closed, or one end refused and
    /// the others had their time.
    /// </summary>
    public static string? FailureOf(SecureLink link, long now, out bool otherVersion)
    {
        otherVersion = false;
        if (link.Established || link.Paths.Count == 0)
        {
            return null;
        }

        string? text = null;
        bool open = false;
        foreach (NetPath path in link.Paths)
        {
            if (path.Failure is null)
            {
                open = true;
            }
            else if (text is null || path.OtherVersion)
            {
                text = path.Failure;
                otherVersion |= path.OtherVersion;
            }
        }

        return text is not null && (!open || now - link.Started > 2 * Second) ? text : null;
    }
}
