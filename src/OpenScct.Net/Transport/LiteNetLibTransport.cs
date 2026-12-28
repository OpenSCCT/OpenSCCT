using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib;
using LiteNetLib.Utils;

namespace OpenScct.Net;

/// <summary>A message that arrived outside any connection (server queries, master probes), with its sender.</summary>
public delegate void UnconnectedMessageHandler(IPEndPoint from, ReadOnlySpan<byte> data, bool broadcast);

/// <summary>A NAT introduction that succeeded: the endpoint to talk to and the token the introducer paired on.</summary>
public readonly record struct NatPunchResult(IPEndPoint Target, string Token, bool External);

/// <summary>
/// UDP transport. LiteNetLib gives us the socket and NAT punch-through; connections, encryption and the choice between
/// several ways to a server are ours (<see cref="SecureLinks"/>, spec/net/secure-transport.md), and only unreliable
/// delivery exists: our own packets carry everything else. Datagrams are collected on the caller's thread by
/// <see cref="TryReceive"/> (or <see cref="Poll"/>). Packets are opened, answered and moved to another path on the
/// socket's own thread, so a connection lives on while the caller loads a map.
/// <para>A path is an address, a session of a relay this host registered with (<see cref="AttachRelay"/>, frames in
/// <see cref="RelayFrames"/>) or a client's route through a relay (<see cref="RelayAddress"/>). One endpoint id stands for
/// a connection whatever its path. Ids are never reused while the transport lives, so a late datagram of a closed
/// connection can never be taken for a new one.</para>
/// <para>Messages outside connections (server info queries, the master's reachability probes) stay readable. They go to
/// <see cref="Unconnected"/>; <see cref="SendUnconnected"/> answers them.</para>
/// </summary>
public sealed partial class LiteNetLibTransport : ITransport, ILiteNetEventListener, INatPunchListener, ILinkOwner
{
    /// <summary>LiteNetLib connection key; peers with another key are refused.</summary>
    public const string DefaultConnectionKey = "SVM";

    /// <summary>
    /// Largest UDP payload LiteNetLib may use. 1232 bytes fits the IPv6 minimum MTU (1280) after IP and UDP headers, so
    /// it passes nearly every path without fragmentation.
    /// </summary>
    public const int Mtu = 1232;

    /// <summary>
    /// Largest datagram a connection carries: sealed it is <see cref="SecureLinks.Overhead"/> bytes longer and stays under
    /// 1200 bytes, and under <see cref="Mtu"/> inside a relay frame.
    /// </summary>
    public const int MaxDatagram = 1176;

    /// <summary>Prefix of the address <see cref="Open"/> gives a connection.</summary>
    private const string LinkScheme = "link:";

    /// <summary>Prefix of a client's relay route address: <c>relay://host:port/token</c>.</summary>
    public const string RelayScheme = "relay://";

    private readonly struct Received(byte[] data, int length, int endpoint)
    {
        public readonly byte[] Data = data;
        public readonly int Length = length;
        public readonly int Endpoint = endpoint;
    }

    /// <summary>A build from before encryption that reaches this host through the relay: it is only told that its version differs.</summary>
    private sealed class LegacyRoute
    {
        public required IPEndPoint Relay { get; init; }

        public uint Session { get; init; }

        public long LastReceived { get; set; }
    }

    /// <summary>Real time: the socket's threads run on it (the transport has no clock of its own). Microseconds.</summary>
#pragma warning disable RS0030
    private static long NowMicros => System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1_000_000);
#pragma warning restore RS0030

    /// <summary>How often hellos, probes and the choice of path are looked after.</summary>
    private const int TickMilliseconds = 50;

    private readonly record struct SessionKey(IPEndPoint Relay, uint Session);

    /// <summary>Held around the links, the received datagrams and the relay tables: the socket's thread, a timer and the caller use them.</summary>
    private readonly object _gate = new();
    private readonly LiteNetManager _manager;
    private readonly SecureLinks _links;
    private readonly Dictionary<int, SecureLink> _byId = new();
    private readonly string _key;
    private readonly int _maxConnections;
    private readonly Queue<Received> _received = new(256);
    private readonly Stack<byte[]> _pool = new();
    private readonly Dictionary<int, LegacyPeer> _peers = new();
    private readonly Dictionary<int, LegacyRoute> _legacyRoutes = new();
    private readonly Dictionary<SessionKey, int> _legacySessions = new();
    private readonly Dictionary<SessionKey, string> _relayedFrom = new();
    private readonly Dictionary<IPEndPoint, ulong> _relays = new();
    private readonly List<NatPunchResult> _punches = new();
    private readonly List<int> _gonePeers = new();
    private readonly List<SecureLink> _goneLinks = new();
    private readonly List<int> _idleRoutes = new();
    private readonly byte[] _frame = new byte[1 + RelayFrames.MaxFrameBytes];
    private readonly Timer _timer;
    private int _nextId = 1;
    private volatile bool _disposed;

    private LiteNetLibTransport(string key, int maxConnections, HostIdentity? identity, ITestWire? wire)
    {
        _key = key;
        _maxConnections = maxConnections;
        _wire = wire;
        Identity = identity;
        _links = new SecureLinks(this, identity, Guards);
        _manager = new LiteNetManager(this, new SocketLayer(this))
        {
            DisconnectTimeout = (int)(K.ConnectionTimeout * 1000f),
            MtuOverride = Mtu,
            AutoRecycle = false,
            UnconnectedMessagesEnabled = true,
            NatPunchEnabled = true,
        };
        _manager.NatPunchModule.Init(this);
        _timer = new Timer(static state => ((LiteNetLibTransport)state!).OnTimer(), this, Timeout.Infinite, Timeout.Infinite);
    }

    private void OnTimer()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _links.Tick(NowMicros);
            }
        }
    }

    public int MaxDatagramSize => MaxDatagram;

    /// <summary>The key this server proves itself with; null for a client.</summary>
    public HostIdentity? Identity { get; }

    /// <summary>
    /// The outside address a router's port mapping gave this host ("ip:port"), or null. Set from any thread; the
    /// master hands it to players besides the address it sees itself.
    /// </summary>
    public string? MappedAddress { get => _mappedAddress; set => _mappedAddress = value; }

    private volatile string? _mappedAddress;

    /// <summary>Port the socket is bound to.</summary>
    public int LocalPort => _manager.LocalPort;

    /// <summary>True when the socket is bound to 127.0.0.1 and ::1 only (tests): nothing outside this machine reaches it.</summary>
    public bool LoopbackOnly { get; private set; }

    /// <summary>Datagrams dropped because a peer could not take them (not connected, too big).</summary>
    public long SendFailures { get; private set; }

    /// <summary>Messages that arrived outside connections, other than relay frames (called on the polling thread).</summary>
    public UnconnectedMessageHandler? Unconnected { get; set; }

    /// <summary>Decides whether a connection request from an address is accepted (bans); null accepts every request.</summary>
    public Func<IPEndPoint, bool>? AcceptFilter { get; set; }

    /// <summary>The last error a relay sent this client (readable, for the join screen), or null.</summary>
    public string? LastRelayError { get; private set; }

    /// <summary>Relay frames this transport forwarded or received, both ways (diagnostics).</summary>
    public long RelayFramesSent { get; private set; }

    public long RelayFramesReceived { get; private set; }

    /// <summary>
    /// A server socket on <paramref name="port"/>. With <paramref name="loopbackOnly"/> it binds 127.0.0.1 and
    /// ::1 only (tests; no firewall prompt), otherwise every interface.
    /// </summary>
    public static LiteNetLibTransport Listen(int port, int maxConnections, bool loopbackOnly = false,
        string key = DefaultConnectionKey, HostIdentity? identity = null) =>
        Listen(port, maxConnections, loopbackOnly, key, identity, wire: null);

    internal static LiteNetLibTransport Listen(int port, int maxConnections, bool loopbackOnly, string key, HostIdentity? identity, ITestWire? wire)
    {
        var transport = new LiteNetLibTransport(key, maxConnections, identity ?? HostIdentity.Process, wire) { LoopbackOnly = loopbackOnly };
        bool started = loopbackOnly
            ? transport._manager.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, port)
            : transport._manager.Start(port);
        if (!started)
        {
            transport.Dispose();
            throw new InvalidOperationException($"Could not open UDP port {port}. Is it already used?");
        }

        transport._timer.Change(TickMilliseconds, TickMilliseconds);
        return transport;
    }

    /// <summary>A client socket on an ephemeral port.</summary>
    public static LiteNetLibTransport CreateClient(bool loopbackOnly = false, string key = DefaultConnectionKey) =>
        CreateClient(loopbackOnly, key, wire: null);

    internal static LiteNetLibTransport CreateClient(bool loopbackOnly, string key, ITestWire? wire)
    {
        var transport = new LiteNetLibTransport(key, maxConnections: 1, identity: null, wire) { LoopbackOnly = loopbackOnly };
        bool started = loopbackOnly
            ? transport._manager.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0)
            : transport._manager.Start();
        if (!started)
        {
            transport.Dispose();
            throw new InvalidOperationException("Could not open a UDP socket.");
        }

        transport._timer.Change(TickMilliseconds, TickMilliseconds);
        return transport;
    }

    /// <summary>The address <see cref="Connect"/> takes for a route through a relay with a client token.</summary>
    public static string RelayAddress(string relay, ulong clientToken) => RelayScheme + relay + "/" + RelayFrames.TokenText(clientToken);

    /// <summary>
    /// Connects to "host:port" (IPv6 as "[addr]:port"), through a relay for <c>relay://host:port/token</c>
    /// (<see cref="RelayAddress"/>), or gives the connection <see cref="Open"/> made for its address.
    /// </summary>
    public EndpointId Connect(string address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (KeyValuePair<int, ClientConnection> c in _clients)
        {
            if (c.Value.Address == address)
            {
                if (!c.Value.Link.Gone)
                {
                    return new EndpointId(c.Key);
                }

                Disconnect(new EndpointId(c.Key));
                break;
            }
        }

        if (_plans.TryGetValue(address, out ConnectPlan? plan))
        {
            return Connect(plan, address);
        }

        bool relay = address.StartsWith(RelayScheme, StringComparison.OrdinalIgnoreCase);
        return Connect(new ConnectPlan([new ConnectRoute(relay ? RouteKind.Relay : RouteKind.Direct, address)]), address);
    }

    public bool Send(EndpointId to, ReadOnlySpan<byte> datagram)
    {
        if (_disposed || !to.IsValid || datagram.Length > MaxDatagramSize)
        {
            SendFailures++;
            return false;
        }

        bool sent = false;
        lock (_gate)
        {
            if (_byId.TryGetValue(to.Value, out SecureLink? link))
            {
                sent = _links.Send(link, datagram);
            }
            else if (_legacyRoutes.TryGetValue(to.Value, out LegacyRoute? route))
            {
                SendRelayFrame(RelayFrames.WriteSessionHeader(_frame.AsSpan(1), RelayFrames.HostData, route.Session), route.Relay.Serialize(), datagram);
                sent = true;
            }
        }

        if (!sent && _peers.TryGetValue(to.Value, out LegacyPeer? old) && old.Peer.ConnectionState == ConnectionState.Connected)
        {
            old.Peer.Send(datagram, DeliveryMethod.Unreliable);
            _manager.TriggerUpdate();
            sent = true;
        }

        if (!sent)
        {
            SendFailures++;
        }

        return sent;
    }

    public bool TryReceive(Span<byte> buffer, out EndpointId from, out int length)
    {
        if (!TryTake(buffer, out from, out length))
        {
            ForgetGone();
            Poll();
            return TryTake(buffer, out from, out length);
        }

        return true;
    }

    private bool TryTake(Span<byte> buffer, out EndpointId from, out int length)
    {
        lock (_gate)
        {
            while (_received.TryDequeue(out Received datagram))
            {
                bool known = _byId.ContainsKey(datagram.Endpoint) || _peers.ContainsKey(datagram.Endpoint) || _legacyRoutes.ContainsKey(datagram.Endpoint);
                if (known)
                {
                    datagram.Data.AsSpan(0, datagram.Length).CopyTo(buffer);
                }

                _pool.Push(datagram.Data);
                if (!known)
                {
                    continue;
                }

                length = datagram.Length;
                from = new EndpointId(datagram.Endpoint);
                return true;
            }
        }

        from = EndpointId.None;
        length = 0;
        return false;
    }

    /// <summary>Runs LiteNetLib's and the NAT punch module's events on this thread (receive, unconnected, punch).</summary>
    public void Poll()
    {
        if (_disposed)
        {
            return;
        }

        CountPolledTime();
        FinishLookups();
        _manager.PollEvents();
        _manager.NatPunchModule.PollEvents();
        TakeHellos();
        KeepConnecting();
    }

    /// <summary>
    /// Lets go of the endpoints nobody will disconnect: a connection that ended (everything it sent has been handed
    /// out, the queue is empty) and an old build that went away. Without this an endpoint that never became a player
    /// (refused during a map change, or it never sent a valid start) would count against the connection limit for good.
    /// </summary>
    private void ForgetGone()
    {
        foreach (int id in _gonePeers)
        {
            _peers.Remove(id);
        }

        _gonePeers.Clear();
        lock (_gate)
        {
            if (_received.Count > 0)
            {
                return;
            }

            foreach (SecureLink link in _links.Links)
            {
                if (link is { Gone: true, IsServer: true })
                {
                    _goneLinks.Add(link);
                }
            }

            foreach (SecureLink link in _goneLinks)
            {
                Drop(link);
            }

            _goneLinks.Clear();
            foreach (KeyValuePair<int, LegacyRoute> route in _legacyRoutes)
            {
                if (NowMicros - route.Value.LastReceived > SecureLinks.SilenceMicros)
                {
                    _idleRoutes.Add(route.Key);
                }
            }

            foreach (int id in _idleRoutes)
            {
                DropLegacyRoute(id);
            }

            _idleRoutes.Clear();
        }

        DropStrangers();
    }

    /// <summary>Ends a link and its relay sessions (under the lock).</summary>
    private void Drop(SecureLink link)
    {
        _links.Disconnect(link);
        _byId.Remove(link.Id);
        foreach (NetPath path in link.Paths)
        {
            if (path.Key.Kind == PathKind.RelayHost)
            {
                _relayedFrom.Remove(new SessionKey(path.Key.EndPoint, path.Key.Session));
                SendRelayFrame(RelayFrames.WriteSessionHeader(_frame.AsSpan(1), RelayFrames.HostClose, path.Key.Session), path.Address, []);
            }
            else if (path.Key.Kind == PathKind.RelayClient && path.FirstHello >= 0)
            {
                SendRelayFrame(RelayFrames.WriteTokenHeader(_frame.AsSpan(1), RelayFrames.ClientClose, path.Key.Token), path.Address, []);
            }
        }
    }

    private void DropLegacyRoute(int id)
    {
        if (_legacyRoutes.Remove(id, out LegacyRoute? route))
        {
            _legacySessions.Remove(new SessionKey(route.Relay, route.Session));
            SendRelayFrame(RelayFrames.WriteSessionHeader(_frame.AsSpan(1), RelayFrames.HostClose, route.Session), route.Relay.Serialize(), []);
        }
    }

    public void Disconnect(EndpointId endpoint)
    {
        if (!endpoint.IsValid || _disposed)
        {
            return;
        }

        lock (_gate)
        {
            _clients.Remove(endpoint.Value);
            if (_byId.TryGetValue(endpoint.Value, out SecureLink? link))
            {
                Drop(link);
                return;
            }

            DropLegacyRoute(endpoint.Value);
        }

        if (_peers.Remove(endpoint.Value, out LegacyPeer? old))
        {
            _manager.DisconnectPeer(old.Peer);
        }
    }

    /// <summary>
    /// The remote address of an endpoint as text. A relayed one starts with "relay ": the server names the player's
    /// address as the relay reported it, a client the relay's.
    /// </summary>
    public string? RemoteAddress(EndpointId endpoint)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(endpoint.Value, out SecureLink? link))
            {
                NetPath? path = link.Active ?? (link.Paths.Count > 0 ? link.Paths[0] : null);
                return path is null ? null
                    : !path.IsRelay ? FormatEndPoint(path.Key.EndPoint)
                    : _relayedFrom.GetValueOrDefault(new SessionKey(path.Key.EndPoint, path.Key.Session)) ?? "relay " + FormatEndPoint(path.Key.EndPoint);
            }

            if (_legacyRoutes.TryGetValue(endpoint.Value, out LegacyRoute? route))
            {
                return _relayedFrom.GetValueOrDefault(new SessionKey(route.Relay, route.Session)) ?? "relay";
            }
        }

        return _peers.TryGetValue(endpoint.Value, out LegacyPeer? old) ? FormatEndPoint(old.Peer) : null;
    }

    /// <summary>True when the endpoint reaches its remote through a relay now.</summary>
    public bool IsRelayed(EndpointId endpoint)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(endpoint.Value, out SecureLink? link) ? link.Active is { IsRelay: true } : _legacyRoutes.ContainsKey(endpoint.Value);
        }
    }

    /// <summary>The way a connection takes now and its address, or null while it is not made.</summary>
    public (RouteKind Kind, string Address)? RouteOf(EndpointId endpoint)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(endpoint.Value, out SecureLink? link) && link is { Established: true, Active: { } path }
                ? (path.Route, FormatEndPoint(path.Key.EndPoint))
                : null;
        }
    }

    /// <summary>The fingerprint of the server a client's connection reached, or null while it is not made.</summary>
    public string? HostFingerprint(EndpointId endpoint)
    {
        lock (_gate)
        {
            return _byId.TryGetValue(endpoint.Value, out SecureLink? link) ? link.Keys?.HostFingerprint : null;
        }
    }

    /// <summary>Sends a message outside any connection (an answer to a query, a probe).</summary>
    public bool SendUnconnected(IPEndPoint to, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(to);
        return !_disposed && _manager.SendUnconnectedMessage(data, to);
    }

    // ---- relay (host side) ----------------------------------------------------------------------------------

    /// <summary>
    /// Host: accepts relay sessions from <paramref name="relay"/> under <paramref name="hostToken"/> (from the master's
    /// heartbeat answer) and sends the first hello. A new token for a relay already attached replaces the old one, and
    /// the sessions open through it go on. Call <see cref="SendRelayHello"/> every few seconds afterwards so the
    /// relay keeps the registration and the NAT keeps the mapping.
    /// </summary>
    public void AttachRelay(IPEndPoint relay, ulong hostToken)
    {
        ArgumentNullException.ThrowIfNull(relay);
        lock (_gate)
        {
            if (!_relays.TryGetValue(relay, out ulong old) || old != hostToken)
            {
                _relays[relay] = hostToken;
                RelayAcknowledged = false;
            }
        }

        SendRelayHello();
    }

    /// <summary>Host: stops taking sessions from <paramref name="relay"/> (open sessions stay until their connections end).</summary>
    public void DetachRelay(IPEndPoint relay)
    {
        lock (_gate)
        {
            _relays.Remove(relay);
        }
    }

    /// <summary>Host: the relays this host registered with.</summary>
    public IEnumerable<IPEndPoint> Relays => _relays.Keys;

    /// <summary>Host: sends the registration hello to every attached relay.</summary>
    public void SendRelayHello()
    {
        KeyValuePair<IPEndPoint, ulong>[] relays;
        lock (_gate)
        {
            relays = [.. _relays];
        }

        foreach (KeyValuePair<IPEndPoint, ulong> relay in relays)
        {
            SendRelayHello(relay.Key, relay.Value);
        }
    }

    /// <summary>
    /// Host: one registration hello, from any thread. The master link keeps the registration alive with it while the
    /// thread that polls this transport loads a map.
    /// </summary>
    public void SendRelayHello(IPEndPoint relay, ulong hostToken)
    {
        Span<byte> hello = stackalloc byte[RelayFrames.ClientHeaderBytes];
        RelayFrames.WriteTokenHeader(hello, RelayFrames.HostHello, hostToken);
        _manager.SendUnconnectedMessage(hello, relay);
    }

    /// <summary>True once a relay answered the host's hello (<see cref="RelayFrames.HostHelloAck"/>).</summary>
    public bool RelayAcknowledged { get; private set; }

    // ---- NAT punch ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Asks the introducer to pair this socket with another one registered under the same token (LiteNetLib NAT punch).
    /// A host repeats its registration every few seconds; a client sends its join token once or twice and waits for
    /// <see cref="TryTakePunch"/>.
    /// </summary>
    public void RequestIntroduction(IPEndPoint introducer, string token)
    {
        ArgumentNullException.ThrowIfNull(introducer);
        ArgumentException.ThrowIfNullOrEmpty(token);
        _manager.NatPunchModule.SendNatIntroduceRequest(introducer, token);
    }

    /// <summary>The endpoint a punch with <paramref name="token"/> reached, if one succeeded since the last call.</summary>
    public bool TryTakePunch(string token, out NatPunchResult result)
    {
        for (int i = 0; i < _punches.Count; i++)
        {
            if (_punches[i].Token == token)
            {
                result = _punches[i];
                _punches.RemoveAt(i);
                return true;
            }
        }

        result = default;
        return false;
    }

    /// <summary>Punches that succeeded and nobody took yet (a host sees one per client it was introduced to).</summary>
    public int PendingPunches => _punches.Count;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_gate)
        {
            foreach (SecureLink link in new List<SecureLink>(_links.Links))
            {
                Drop(link);
            }

            _disposed = true;
        }

        _timer.Dispose();
        _manager.Stop();
    }

    internal static void ParseAddress(string address, out string host, out int port)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        int colon = address.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
            port is <= 0 or > 65535)
        {
            throw new FormatException($"Expected host:port, got '{address}'.");
        }

        host = address[..colon];
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            host = host[1..^1];
        }
    }

    /// <summary>Resolves "host:port" (a name, IPv4 or bracketed IPv6) to an endpoint, preferring IPv4.</summary>
    public static IPEndPoint Resolve(string address)
    {
        ParseAddress(address, out string host, out int port);
        return IPAddress.TryParse(host, out IPAddress? ip) ? new IPEndPoint(ip, port) : Choose(host, port, Dns.GetHostAddresses(host));
    }

    /// <summary><see cref="Resolve"/> without holding the caller's thread; an IP address gives a finished task.</summary>
    public static Task<IPEndPoint> ResolveAsync(string address)
    {
        ParseAddress(address, out string host, out int port);
        return IPAddress.TryParse(host, out IPAddress? ip) ? Task.FromResult(new IPEndPoint(ip, port)) : LookUp(host, port);
    }

    private static async Task<IPEndPoint> LookUp(string host, int port) =>
        Choose(host, port, await Dns.GetHostAddressesAsync(host).ConfigureAwait(false));

    private static IPEndPoint Choose(string host, int port, IPAddress[] addresses)
    {
        IPAddress? chosen = null;
        foreach (IPAddress a in addresses)
        {
            if (a.AddressFamily == AddressFamily.InterNetwork)
            {
                chosen = a;
                break;
            }

            chosen ??= a;
        }

        return chosen is null ? throw new FormatException($"Could not resolve '{host}'.") : new IPEndPoint(chosen, port);
    }

    /// <summary>"ip:port", with IPv6 in brackets.</summary>
    public static string FormatEndPoint(IPEndPoint endPoint)
    {
        ArgumentNullException.ThrowIfNull(endPoint);
        IPAddress ip = endPoint.Address.IsIPv4MappedToIPv6 ? endPoint.Address.MapToIPv4() : endPoint.Address;
        string host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + ip + "]" : ip.ToString();
        return host + ":" + endPoint.Port.ToString(CultureInfo.InvariantCulture);
    }

    private void Enqueue(ReadOnlySpan<byte> data, int endpoint)
    {
        if (data.Length > MaxDatagramSize)
        {
            return;
        }

        byte[] buffer = _pool.Count > 0 ? _pool.Pop() : new byte[MaxDatagramSize];
        data.CopyTo(buffer);
        _received.Enqueue(new Received(buffer, data.Length, endpoint));
    }

    // ---- LiteNetLib events (raised inside Poll on the caller's thread) ------------------------------------------

    void ILiteNetEventListener.OnPeerConnected(LiteNetPeer peer)
    {
        if (peer.Tag is NetPath asked)
        {
            // This build's servers never accept such a request, so an older one runs here.
            FoundOldBuild(asked);
            _manager.DisconnectPeer(peer);
        }
    }

    void ILiteNetEventListener.OnPeerDisconnected(LiteNetPeer peer, DisconnectInfo disconnectInfo)
    {
        // An old build's endpoint stays known until the datagrams that arrived before it went away have been delivered.
        if (peer.Tag is int id)
        {
            _gonePeers.Add(id);
        }
        else if (peer.Tag is NetPath asked && disconnectInfo is { Reason: DisconnectReason.ConnectionRejected, AdditionalData: { AvailableBytes: >= 2 } said } &&
            said.PeekByte() == ConnectionCookie.Marker)
        {
            FoundOldBuild(asked);
        }
    }

    void ILiteNetEventListener.OnNetworkError(IPEndPoint endPoint, SocketError socketError)
    {
    }

    void ILiteNetEventListener.OnNetworkReceive(LiteNetPeer peer, NetPacketReader reader, DeliveryMethod deliveryMethod)
    {
        if (peer.Tag is int id)
        {
            lock (_gate)
            {
                Enqueue(reader.GetRemainingBytesSpan(), id);
            }
        }

        reader.Recycle();
    }

    void ILiteNetEventListener.OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader,
        UnconnectedMessageType messageType)
    {
        ReadOnlySpan<byte> data = reader.GetRemainingBytesSpan();
        if (data.Length > 0)
        {
            // An empty one is what SocketLayer leaves of a packet it took.
            Unconnected?.Invoke(remoteEndPoint, data, messageType == UnconnectedMessageType.Broadcast);
        }

        reader.Recycle();
    }

    void ILiteNetEventListener.OnNetworkLatencyUpdate(LiteNetPeer peer, int latency)
    {
    }

    void ILiteNetEventListener.OnConnectionRequest(LiteConnectionRequest request) => Requested(request);

    void ILiteNetEventListener.OnMessageDelivered(LiteNetPeer peer, object userData)
    {
    }

    void ILiteNetEventListener.OnPeerAddressChanged(LiteNetPeer peer, IPEndPoint previousAddress)
    {
    }

    void INatPunchListener.OnNatIntroductionRequest(IPEndPoint localEndPoint, IPEndPoint remoteEndPoint, string token)
    {
    }

    void INatPunchListener.OnNatIntroductionSuccess(IPEndPoint targetEndPoint, NatAddressType type, string token)
    {
        if (PunchedThrough(targetEndPoint, token))
        {
            return;
        }

        if (_punches.Count >= 64)
        {
            _punches.RemoveAt(0);
        }

        _punches.Add(new NatPunchResult(targetEndPoint, token, type == NatAddressType.External));
    }
}
