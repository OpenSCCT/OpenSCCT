using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using LiteNetLib;

namespace OpenScct.Net;

/// <summary>
/// Who gets a connection slot (docs/ONLINE.md, "Connecting"): the return-path check (<see cref="ConnectionCookie"/>),
/// the limits per address, and the limits on strangers, that is peers no server let in yet (<see cref="Admit"/>).
/// </summary>
public sealed partial class LiteNetLibTransport
{
    /// <summary>
    /// Peers one address may have connected. More than any server of today takes, so that a full lobby or hub of players
    /// behind one router fits with the connections they just lost.
    /// </summary>
    public const int MaxPeersPerAddress = 64;

    /// <summary>
    /// While a slot is free nobody waits for one. When all are taken, an address with more than this many connections
    /// that have not logged in loses its oldest to a newcomer from elsewhere.
    /// </summary>
    public const int MaxStrangersPerAddress = 8;

    /// <summary>
    /// Slots for builds from before the return-path check. They cannot play here (their protocol differs), but they
    /// still get in far enough to be told so. They never take a slot of a checked request.
    /// </summary>
    public const int MaxLegacyPeers = 4;

    public const int MaxLegacyPeersPerAddress = 2;

    /// <summary>How long a peer may stay a stranger. Only time in which this transport was polled counts.</summary>
    public const int StrangerSeconds = 30;

    /// <summary>Most of the time between two polls that counts towards <see cref="StrangerSeconds"/>: a map load does not.</summary>
    private const long MaxPollGapMilliseconds = 250;

    /// <summary>Key agreements at once. Each takes a few milliseconds of a pool thread; a full lobby arriving together waits a moment for its turn.</summary>
    private const int MaxHandshakesAtOnce = 8;

    /// <summary>A build from before encryption, connected through LiteNetLib to be told that its version differs.</summary>
    private sealed class LegacyPeer
    {
        public required LiteNetPeer Peer { get; init; }

        public required IPAddress Address { get; init; }

        public long Since { get; init; }
    }

    private readonly List<int> _strangers = new();
    private long _lastPoll = -1;
    private long _polledMilliseconds;
    private long _strangerSweepAt;

    /// <summary>
    /// Set by a server that calls <see cref="Admit"/> for every player it lets in: connections it never admits make room
    /// when it is full (<see cref="MaxStrangersPerAddress"/>) and are dropped after <see cref="StrangerSeconds"/>.
    /// </summary>
    public bool RequiresAdmission { get; set; }

    /// <summary>Counts this machine's own connections against the limits per address too (tests; players on this PC are not limited).</summary>
    public bool LimitLoopback { get; set; }

    /// <summary>How often each of the limits here acted.</summary>
    public NetGuardStats Guards { get; } = new();

    /// <summary>The code of <see cref="LastRelayError"/>, or 0.</summary>
    public RelayFrames.ErrorCode LastRelayErrorCode { get; private set; }

    /// <summary>Client: forgets the relay's last error (one that passes, such as a host that is loading a map).</summary>
    public void ClearRelayError()
    {
        lock (_gate)
        {
            LastRelayError = null;
            LastRelayErrorCode = 0;
        }
    }

    public void Admit(EndpointId endpoint)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(endpoint.Value, out SecureLink? link))
            {
                link.Admitted = true;
                return;
            }
        }

        // A connection without encryption never carries a player.
        Disconnect(endpoint);
    }

    public int LoadingBeats(EndpointId endpoint)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(endpoint.Value, out SecureLink? link) ? link.Beats : 0;
        }
    }

    public Action? LoadingBeatSender(EndpointId endpoint)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(endpoint.Value, out SecureLink? link))
            {
                return null;
            }

            return () =>
            {
                lock (_gate)
                {
                    if (!_disposed && _byId.ContainsKey(link.Id))
                    {
                        _links.SendBeat(link);
                    }
                }
            };
        }
    }

    public long LinkRoundTripMicros(EndpointId endpoint)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(endpoint.Value, out SecureLink? link) && link.Active is { } path ? path.RoundTrip : -1;
        }
    }

    // ---- encrypted connections ------------------------------------------------------------------------------------

    /// <summary>Decides about the hellos that proved their address since the last poll.</summary>
    private void TakeHellos()
    {
        lock (_gate)
        {
            while (_links.Accepting.Count < MaxHandshakesAtOnce && _links.TryTakePending(out PendingHello hello))
            {
                Decide(hello);
            }
        }
    }

    private void Decide(in PendingHello hello)
    {
        IPEndPoint from = hello.From.EndPoint;
        bool relayed = hello.From.Kind == PathKind.RelayHost;
        IPAddress address = ConnectionCookie.AddressKey(from.Address);
        bool limited = !relayed && (LimitLoopback || !IPAddress.IsLoopback(from.Address));
        if (!relayed && AcceptFilter?.Invoke(from) == false)
        {
            _links.Refuse(hello.From, hello.Core, "The server refused the connection.");
            return;
        }

        if (_links.Links.Count + _links.Accepting.Count >= _maxConnections && !MakeRoom(relayed ? null : address))
        {
            _links.Refuse(hello.From, hello.Core, "The server is full.");
            return;
        }

        if (limited && Count(address, strangers: false) >= MaxPeersPerAddress)
        {
            Guards.Count(NetGuard.PeersPerAddress);
            _links.Refuse(hello.From, hello.Core, "Too many players are connected from your address.");
            return;
        }

        // One that waits gets no answer: it says hello again every half second, and by then someone has logged in or been
        // dropped. Relayed players all come from the relay's one address, so no limit per address can apply; the
        // master limits them per player's address and per server. They leave a few slots to direct players.
        if (RequiresAdmission && relayed && RelayedStrangers() >= Math.Max(MaxLegacyPeers, _maxConnections - MaxLegacyPeers))
        {
            Guards.Count(NetGuard.RelayStrangersWait);
            return;
        }

        SecureLinks.Acceptance acceptance = _links.Begin(hello, _nextId++, relayed ? null : address, _polledMilliseconds);
        ThreadPool.UnsafeQueueUserWorkItem(static work => work.Owner.Agree(work.Acceptance), (Owner: this, Acceptance: acceptance), preferLocal: false);
    }

    private void Agree(SecureLinks.Acceptance acceptance)
    {
        _links.Agree(acceptance);
        lock (_gate)
        {
            if (!_disposed && _links.Finish(acceptance, NowMicros) is { } link)
            {
                _byId[link.Id] = link;
            }
        }
    }

    /// <summary>
    /// The server is full: drops the oldest direct connection that never logged in of the address that has the most of
    /// them, when they are too many to be a group of players and the newcomer (null: relayed) is from elsewhere.
    /// </summary>
    private bool MakeRoom(IPAddress? newcomer)
    {
        if (!RequiresAdmission)
        {
            return false;
        }

        SecureLink? oldest = null;
        int most = MaxStrangersPerAddress;
        foreach (SecureLink link in _links.Links)
        {
            if (link is { Admitted: false, Counted: { } address } && !address.Equals(newcomer) &&
                Count(address, strangers: true) is var n && (n > most || (n == most && oldest is not null && link.Id < oldest.Id)))
            {
                most = n;
                oldest = link;
            }
        }

        if (oldest is null)
        {
            return false;
        }

        Guards.Count(NetGuard.StrangerMadeRoom);
        Disconnect(new EndpointId(oldest.Id));
        return true;
    }

    /// <summary>A client on one address of this machine, so a test can be two addresses.</summary>
    internal static LiteNetLibTransport CreateClientOn(IPAddress address)
    {
        var transport = new LiteNetLibTransport(DefaultConnectionKey, maxConnections: 1, identity: null, wire: null) { LoopbackOnly = true };
        transport._manager.Start(address, IPAddress.IPv6Loopback, 0);
        transport._timer.Change(TickMilliseconds, TickMilliseconds);
        return transport;
    }

    /// <summary>Direct connections of an address (or of all), only those not let in yet when <paramref name="strangers"/> is set.</summary>
    private int Count(IPAddress? address, bool strangers)
    {
        int n = 0;
        foreach (SecureLink link in _links.Links)
        {
            if (link.Counted is { } counted && (!strangers || !link.Admitted) && (address is null || address.Equals(counted)))
            {
                n++;
            }
        }

        foreach (SecureLinks.Acceptance a in _links.Accepting)
        {
            if (a.Counted is { } counted && (address is null || address.Equals(counted)))
            {
                n++;
            }
        }

        return n;
    }

    private int RelayedStrangers()
    {
        int n = 0;
        foreach (SecureLink link in _links.Links)
        {
            if (link is { IsServer: true, Counted: null, Admitted: false })
            {
                n++;
            }
        }

        return n;
    }

    // ---- builds from before encryption ---------------------------------------------------------------------------

    /// <summary>
    /// A LiteNetLib connection request. This build sends one only to learn whether an older build runs at an address.
    /// An older one gets in far enough for its login to be answered with "different version".
    /// </summary>
    private void Requested(LiteConnectionRequest request)
    {
        IPEndPoint from = request.RemoteEndPoint;
        if (!request.Data.TryGetString(out string? key) || key != _key || AcceptFilter?.Invoke(from) == false)
        {
            request.RejectForce();
            return;
        }

        ReadOnlySpan<byte> rest = request.Data.GetRemainingBytesSpan();
        if (rest.Length >= 2 && rest[0] == ConnectionCookie.Marker)
        {
            if (rest[1] >= ConnectionCookie.Version)
            {
                request.RejectForce();
            }
            else
            {
                request.RejectForce(ConnectionCookie.RefusalText(ControlMessage.VersionMismatchText));
            }

            return;
        }

        bool limited = LimitLoopback || !IPAddress.IsLoopback(from.Address);
        IPAddress address = ConnectionCookie.AddressKey(from.Address);
        if (LegacyCount >= MaxLegacyPeers || (limited && LegacyPeers(address) >= MaxLegacyPeersPerAddress))
        {
            Guards.Count(NetGuard.LegacyPeers);
            request.RejectForce();
            return;
        }

        if (request.Accept() is { } peer)
        {
            int id;
            lock (_gate)
            {
                id = _nextId++;
            }

            peer.Tag = id;
            _peers[id] = new LegacyPeer { Peer = peer, Address = address, Since = _polledMilliseconds };
        }
    }

    private int LegacyCount => _peers.Count + _legacyRoutes.Count;

    private int LegacyPeers(IPAddress address)
    {
        int n = 0;
        foreach (LegacyPeer p in _peers.Values)
        {
            if (address.Equals(p.Address))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>A relay's datagram that is not encrypted: an old build's, which starts with the network layer's own first byte.</summary>
    private void ReceivedLegacyRelayed(IPEndPoint relay, uint session, ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0 || payload[0] != PacketHeader.Magic)
        {
            return;
        }

        var key = new SessionKey(new IPEndPoint(relay.Address, relay.Port), session);
        if (!_legacySessions.TryGetValue(key, out int id))
        {
            if (LegacyCount >= MaxLegacyPeers)
            {
                Guards.Count(NetGuard.LegacyPeers);
                return;
            }

            id = _nextId++;
            _legacySessions[key] = id;
            _legacyRoutes[id] = new LegacyRoute { Relay = key.Relay, Session = session };
        }

        _legacyRoutes[id].LastReceived = NowMicros;
        Enqueue(payload, id);
    }

    private void CountPolledTime()
    {
        long now = NowMicros / 1000;
        if (_lastPoll >= 0)
        {
            _polledMilliseconds += Math.Min(now - _lastPoll, MaxPollGapMilliseconds);
        }

        _lastPoll = now;
    }

    /// <summary>Drops the connections that never became players.</summary>
    private void DropStrangers()
    {
        if (!RequiresAdmission || _polledMilliseconds < _strangerSweepAt)
        {
            return;
        }

        _strangerSweepAt = _polledMilliseconds + 500;
        long since = _polledMilliseconds - StrangerMilliseconds;
        lock (_gate)
        {
            foreach (SecureLink link in _links.Links)
            {
                if (link is { IsServer: true, Admitted: false } && link.Since < since)
                {
                    _strangers.Add(link.Id);
                }
            }
        }

        foreach (KeyValuePair<int, LegacyPeer> p in _peers)
        {
            if (p.Value.Since < since)
            {
                _strangers.Add(p.Key);
            }
        }

        foreach (int id in _strangers)
        {
            Guards.Count(NetGuard.StrangerDropped);
            Disconnect(new EndpointId(id));
        }

        _strangers.Clear();
    }

    /// <summary><see cref="StrangerSeconds"/>, shorter in tests.</summary>
    internal long StrangerMilliseconds { get; set; } = StrangerSeconds * 1000L;
}
