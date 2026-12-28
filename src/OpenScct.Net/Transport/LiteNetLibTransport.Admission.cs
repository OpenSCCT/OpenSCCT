using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using LiteNetLib;
using LiteNetLib.Utils;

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
    /// While a slot is free nobody waits for one. When all are taken, an address with more than this many peers that
    /// have not logged in loses its oldest to a newcomer from elsewhere.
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

    /// <summary>Cookies a client takes from one server before it gives up.</summary>
    private const int MaxChallenges = 5;

    /// <summary>A LiteNetLib peer, or a client's connection on its way to being one.</summary>
    private sealed class RemotePeer
    {
        public LiteNetPeer? Peer { get; set; }

        /// <summary>Client side: where to connect, once the name was looked up.</summary>
        public IPEndPoint? Target { get; set; }

        public Task<IPEndPoint>? Lookup { get; set; }

        public int Challenges { get; set; }

        public bool Connected { get; set; }

        /// <summary>Server side: the address as the limits count it.</summary>
        public IPAddress? Address { get; init; }

        public bool Legacy { get; init; }

        public bool Admitted { get; set; }

        public long Since { get; init; }

        public bool RoundTripKnown { get; set; }

        public int Beats { get; set; }
    }

    private readonly ConnectionCookie _cookie = new();
    private readonly List<int> _lookups = new();
    private readonly List<int> _strangers = new();
    private readonly Dictionary<int, string> _failures = new();
    private readonly NetDataWriter _request = new();
    private long _lastPoll = -1;
    private long _polledMilliseconds;
    private long _strangerSweepAt;

    /// <summary>
    /// Set by a server that calls <see cref="Admit"/> for every player it lets in: peers it never admits make room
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
        LastRelayError = null;
        LastRelayErrorCode = 0;
    }

    public void Admit(EndpointId endpoint)
    {
        if (_peers.TryGetValue(endpoint.Value, out RemotePeer? peer))
        {
            peer.Admitted = true;
        }
        else if (_routes.TryGetValue(endpoint.Value, out RelayRoute? route))
        {
            route.Admitted = true;
        }
    }

    public int LoadingBeats(EndpointId endpoint) =>
        _peers.TryGetValue(endpoint.Value, out RemotePeer? peer) ? peer.Beats
        : _routes.TryGetValue(endpoint.Value, out RelayRoute? route) ? route.Beats : 0;

    public Action? LoadingBeatSender(EndpointId endpoint)
    {
        if (_peers.TryGetValue(endpoint.Value, out RemotePeer? remote) && remote.Peer is { } peer)
        {
            // LiteNetLib's peers may be used from any thread.
            return () =>
            {
                if (!_disposed && peer.ConnectionState == ConnectionState.Connected)
                {
                    peer.Send(LoadingBeat.Datagram, DeliveryMethod.Unreliable);
                }
            };
        }

        if (_routes.TryGetValue(endpoint.Value, out RelayRoute? route) && route.IsClient)
        {
            var frame = new byte[RelayFrames.ClientHeaderBytes + LoadingBeat.Datagram.Length];
            LoadingBeat.Datagram.CopyTo(frame.AsSpan(RelayFrames.WriteTokenHeader(frame, RelayFrames.ClientData, route.Token)));
            IPEndPoint relay = route.Relay;
            return () =>
            {
                if (!_disposed)
                {
                    _manager.SendUnconnectedMessage(frame, relay);
                }
            };
        }

        return null;
    }

    public long LinkRoundTripMicros(EndpointId endpoint) =>
        _peers.TryGetValue(endpoint.Value, out RemotePeer? remote) && remote is { RoundTripKnown: true, Peer: { } peer }
            ? peer.RoundTripTime * 1000L
            : -1;

    public string? EndpointFailure(EndpointId endpoint) => _failures.GetValueOrDefault(endpoint.Value);

    // ---- client -------------------------------------------------------------------------------------------------

    /// <summary>Sends a connection request, with the cookie the server asked for if any.</summary>
    private LiteNetPeer? Request(RemotePeer state, ReadOnlySpan<byte> cookie)
    {
        _request.Reset();
        _request.Put(_key);
        _request.Put(ConnectionCookie.Marker);
        _request.Put(ConnectionCookie.Version);
        _request.Put(cookie);
        state.Peer = _manager.Connect(state.Target!, _request);
        return state.Peer;
    }

    /// <summary>
    /// A connection this side asked for ended. When the server only wants the cookie back it goes on under the same
    /// endpoint id (true); a refusal with a text is kept for the player.
    /// </summary>
    private bool AnsweredChallenge(int id, LiteNetPeer peer, in DisconnectInfo info)
    {
        if (!_peers.TryGetValue(id, out RemotePeer? state) || state.Target is null || !ReferenceEquals(state.Peer, peer))
        {
            return false;
        }

        ReadOnlySpan<byte> data = info.AdditionalData is { } reader ? reader.GetRemainingBytesSpan() : default;
        if (state.Connected || info.Reason != DisconnectReason.ConnectionRejected || data.Length < 2 || data[0] != ConnectionCookie.Marker)
        {
            if (!state.Connected && info.Reason == DisconnectReason.ConnectionRejected)
            {
                _failures[id] = "The server refused the connection.";
            }

            return false;
        }

        if (data[1] == ConnectionCookie.Challenge && data.Length == 2 + ConnectionCookie.Bytes && state.Challenges < MaxChallenges)
        {
            state.Challenges++;
            if (Request(state, data[2..]) is { } next)
            {
                next.Tag = id;
                return true;
            }
        }

        _failures[id] = data[1] == ConnectionCookie.Refused && data.Length > 2
            ? System.Text.Encoding.UTF8.GetString(data[2..Math.Min(data.Length, 2 + ConnectionCookie.MaxTextBytes)])
            : "The server refused the connection.";
        return false;
    }

    /// <summary>Starts the connections whose host name has been looked up since the last poll.</summary>
    private void FinishLookups()
    {
        for (int i = _lookups.Count - 1; i >= 0; i--)
        {
            int id = _lookups[i];
            if (!_peers.TryGetValue(id, out RemotePeer? state) || state.Lookup is not { } lookup)
            {
                _lookups.RemoveAt(i);
                continue;
            }

            if (!lookup.IsCompleted)
            {
                continue;
            }

            _lookups.RemoveAt(i);
            state.Lookup = null;
            if (lookup.IsCompletedSuccessfully)
            {
                state.Target = lookup.Result;
                if (Request(state, []) is { } peer)
                {
                    peer.Tag = id;
                    continue;
                }
            }

            _ = lookup.Exception;
            _failures[id] = "The server's address could not be found.";
            _gonePeers.Add(id);
        }
    }

    // ---- server -------------------------------------------------------------------------------------------------

    private void Requested(LiteConnectionRequest request)
    {
        IPEndPoint from = request.RemoteEndPoint;
        if (!request.Data.TryGetString(out string? key) || key != _key)
        {
            Refuse(request, null);
            return;
        }

        ReadOnlySpan<byte> rest = request.Data.GetRemainingBytesSpan();
        bool legacy = rest.Length < 2 || rest[0] != ConnectionCookie.Marker;
        bool limited = LimitLoopback || !IPAddress.IsLoopback(from.Address);
        IPAddress address = ConnectionCookie.AddressKey(from.Address);
        if (!legacy && !_cookie.Check(from, rest[2..], NowMilliseconds))
        {
            Guards.Count(NetGuard.CookieAsked);
            request.RejectForce(_cookie.ChallengeFor(from, NowMilliseconds));
            return;
        }

        if (AcceptFilter?.Invoke(from) == false)
        {
            Refuse(request, legacy ? null : "The server refused the connection.");
            return;
        }

        if (legacy)
        {
            if (LegacyPeers(null) >= MaxLegacyPeers || (limited && LegacyPeers(address) >= MaxLegacyPeersPerAddress))
            {
                Guards.Count(NetGuard.LegacyPeers);
                Refuse(request, null);
                return;
            }
        }
        else if (ConnectionCount >= _maxConnections && !MakeRoom(address))
        {
            Refuse(request, "The server is full.");
            return;
        }
        else if (limited && Count(address, strangers: false) >= MaxPeersPerAddress)
        {
            Guards.Count(NetGuard.PeersPerAddress);
            Refuse(request, "Too many players are connected from your address.");
            return;
        }

        if (request.Accept() is not { } peer)
        {
            return;
        }

        int id = _nextId++;
        peer.Tag = id;
        _peers[id] = new RemotePeer { Peer = peer, Address = address, Legacy = legacy, Since = _polledMilliseconds, Connected = true };
    }

    private void Refuse(LiteConnectionRequest request, string? text)
    {
        request.RejectForce(ConnectionCookie.RefusalText(text ?? string.Empty));
    }

    /// <summary>
    /// The server is full: drops the oldest peer that never logged in of the address that has the most of them, when
    /// they are too many to be a group of players and the newcomer is from elsewhere.
    /// </summary>
    private bool MakeRoom(IPAddress newcomer)
    {
        if (!RequiresAdmission)
        {
            return false;
        }

        int oldest = 0;
        int most = MaxStrangersPerAddress;
        foreach (KeyValuePair<int, RemotePeer> p in _peers)
        {
            if (p.Value is { Admitted: false, Legacy: false, Address: { } address } && !address.Equals(newcomer) &&
                Count(address, strangers: true) is var n && (n > most || (n == most && oldest > 0 && p.Key < oldest)))
            {
                most = n;
                oldest = p.Key;
            }
        }

        if (oldest == 0)
        {
            return false;
        }

        Guards.Count(NetGuard.StrangerMadeRoom);
        Disconnect(new EndpointId(oldest));
        return true;
    }

    /// <summary>A client on one address of this machine, so a test can be two addresses.</summary>
    internal static LiteNetLibTransport CreateClientOn(IPAddress address)
    {
        var transport = new LiteNetLibTransport(DefaultConnectionKey, maxConnections: 1) { LoopbackOnly = true };
        transport._manager.Start(address, IPAddress.IPv6Loopback, 0);
        return transport;
    }

    private int LegacyPeers(IPAddress? address)
    {
        int n = 0;
        foreach (RemotePeer p in _peers.Values)
        {
            if (p.Legacy && (address is null || address.Equals(p.Address)))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>Checked peers of an address (or of all), only those not let in yet when <paramref name="strangers"/> is set.</summary>
    private int Count(IPAddress? address, bool strangers)
    {
        int n = 0;
        foreach (RemotePeer p in _peers.Values)
        {
            if (!p.Legacy && p.Address is not null && (!strangers || !p.Admitted) && (address is null || address.Equals(p.Address)))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>
    /// Relay sessions of players nobody let in yet leave a few slots to direct players. They all come from the relay's
    /// one address, so no limit per address can apply; the master limits them per player's address and per server.
    /// </summary>
    private bool TooManyRelayStrangers()
    {
        if (!RequiresAdmission)
        {
            return false;
        }

        int n = 0;
        foreach (int id in _hostSessions.Values)
        {
            if (!_routes[id].Admitted)
            {
                n++;
            }
        }

        return n >= Math.Max(MaxLegacyPeers, _maxConnections - MaxLegacyPeers);
    }

    private void CountPolledTime()
    {
        long now = NowMilliseconds;
        if (_lastPoll >= 0)
        {
            _polledMilliseconds += Math.Min(now - _lastPoll, MaxPollGapMilliseconds);
        }

        _lastPoll = now;
    }

    /// <summary>Drops the peers that connected and never became players.</summary>
    private void DropStrangers()
    {
        if (!RequiresAdmission || _polledMilliseconds < _strangerSweepAt)
        {
            return;
        }

        _strangerSweepAt = _polledMilliseconds + 500;
        long since = _polledMilliseconds - StrangerMilliseconds;
        foreach (KeyValuePair<int, RemotePeer> p in _peers)
        {
            if (!p.Value.Admitted && p.Value.Since < since)
            {
                _strangers.Add(p.Key);
            }
        }

        foreach (int id in _hostSessions.Values)
        {
            if (_routes[id] is { Admitted: false } route && route.Since < since)
            {
                _strangers.Add(id);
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
