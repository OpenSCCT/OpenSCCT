using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using LiteNetLib;
using LiteNetLib.Utils;

namespace OpenScct.Net;

/// <summary>One way to a server. <paramref name="DelaySeconds"/> gives the others a head start.</summary>
public sealed record ConnectRoute(RouteKind Kind, string Address, float DelaySeconds = 0f);

/// <summary>
/// The ways to one server, tried at the same time: the first that answers carries the connection, and a better one takes
/// over later. With <paramref name="HostKey"/> (<see cref="HostIdentity.Fingerprint"/>) only that server is accepted.
/// </summary>
public sealed record ConnectPlan(IReadOnlyList<ConnectRoute> Routes, string? HostKey = null, string? Introducer = null, string? PunchToken = null)
{
    /// <summary>Seconds until the NAT punch is asked for.</summary>
    public float PunchDelaySeconds { get; init; }
}

/// <summary>A client's side: opening connections over several ways, NAT punches and the builds from before encryption.</summary>
public sealed partial class LiteNetLibTransport
{
    /// <summary>How long a punch is asked for, and how often: any packet of an introduction can get lost.</summary>
    private const long PunchMicros = 10_000_000;

    private const long PunchRepeatMicros = 500_000;

    /// <summary>A server that says nothing for this long may be an old build.</summary>
    private const long OldBuildMicros = 1_000_000;

    private sealed class ClientConnection
    {
        public required SecureLink Link { get; init; }

        public required string Address { get; init; }

        public required ConnectPlan Plan { get; init; }

        public List<(ConnectRoute Route, Task<IPEndPoint> Lookup)> Lookups { get; } = new();

        public Task<IPEndPoint>? Introducer { get; set; }

        public long PunchFrom { get; init; }

        public long NextPunch { get; set; }

        public string? LookupFailure { get; set; }

        /// <summary>The routes that got an endpoint so far.</summary>
        public int Opened { get; set; }
    }

    private readonly Dictionary<int, ClientConnection> _clients = new();
    private readonly Dictionary<string, ConnectPlan> _plans = new();
    private readonly NetDataWriter _request = new();

    /// <summary>
    /// Starts a connection over every way of <paramref name="plan"/> and returns its address for <see cref="Connect(string)"/>,
    /// which gives this connection for it, or a new one over the same ways once it has ended.
    /// </summary>
    public string Open(ConnectPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ObjectDisposedException.ThrowIf(_disposed, this);
        string address = LinkScheme + (_plans.Count + 1).ToString(CultureInfo.InvariantCulture);
        Connect(plan, address);
        _plans[address] = plan;
        return address;
    }

    private EndpointId Connect(ConnectPlan plan, string address)
    {
        // What is wrong with an address shows at once, before anything is sent.
        var lookups = new List<(ConnectRoute, Task<IPEndPoint>)>();
        foreach (ConnectRoute route in plan.Routes)
        {
            lookups.Add((route, ResolveAsync(route.Kind == RouteKind.Relay ? ParseRelay(route.Address, out _) : route.Address)));
        }

        lock (_gate)
        {
            long now = NowMicros;
            int id = _nextId++;
            SecureLink link = _links.Connect(id, HostIdentity.IsFingerprint(plan.HostKey) ? plan.HostKey : null, now);
            _byId[id] = link;
            var client = new ClientConnection
            {
                Link = link, Plan = plan, Address = address, PunchFrom = now + (long)(plan.PunchDelaySeconds * 1e6f),
                NextPunch = now + (long)(plan.PunchDelaySeconds * 1e6f),
            };
            client.Lookups.AddRange(lookups);
            _clients[id] = client;
            LastRelayError = null;
            LastRelayErrorCode = 0;
            FinishLookups();
            _links.Tick(now);
            KeepConnecting();
            return new EndpointId(id);
        }
    }

    private static string ParseRelay(string address, out ulong token)
    {
        string rest = address.StartsWith(RelayScheme, StringComparison.OrdinalIgnoreCase) ? address[RelayScheme.Length..] : address;
        int slash = rest.LastIndexOf('/');
        if (slash <= 0 || !RelayFrames.TryParseToken(rest[(slash + 1)..], out token))
        {
            throw new FormatException($"Expected relay://host:port/token, got '{address}'.");
        }

        return rest[..slash];
    }

    /// <summary>Starts the ways whose host name has been looked up since the last poll.</summary>
    private void FinishLookups()
    {
        lock (_gate)
        {
            foreach (ClientConnection client in _clients.Values)
            {
                for (int i = 0; i < client.Lookups.Count; i++)
                {
                    (ConnectRoute route, Task<IPEndPoint> lookup) = client.Lookups[i];
                    if (!lookup.IsCompleted)
                    {
                        continue;
                    }

                    client.Lookups.RemoveAt(i--);
                    if (!lookup.IsCompletedSuccessfully)
                    {
                        _ = lookup.Exception;
                        client.LookupFailure = "The server's address could not be found.";
                        continue;
                    }

                    client.Opened++;
                    PathKey key = route.Kind == RouteKind.Relay && ParseRelay(route.Address, out ulong token) is not null
                        ? new PathKey(PathKind.RelayClient, lookup.Result, Token: token)
                        : new PathKey(PathKind.Udp, lookup.Result);
                    _links.AddPath(client.Link, key, route.Kind, Math.Max(NowMicros, client.Link.Started + (long)(route.DelaySeconds * 1e6f)));
                }
            }
        }
    }

    /// <summary>Asks for punches, and whether an old build runs at an address that says nothing.</summary>
    private void KeepConnecting()
    {
        if (_clients.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            long now = NowMicros;
            foreach (ClientConnection client in _clients.Values)
            {
                SecureLink link = client.Link;
                if (client.Plan is { Introducer: { } introducer, PunchToken: { } token } && now >= client.NextPunch &&
                    now - client.PunchFrom < PunchMicros && (!link.Established || link.Active is { IsRelay: true }))
                {
                    AskForPunch(client, introducer, token, now);
                }

                if (link.Established)
                {
                    continue;
                }

                foreach (NetPath path in link.Paths)
                {
                    if (path is { IsRelay: false, Answered: false, OldBuildAsked: false, FirstHello: >= 0 } && now - path.FirstHello > OldBuildMicros)
                    {
                        path.OldBuildAsked = true;
                        _request.Reset();
                        _request.Put(_key);
                        _request.Put(ConnectionCookie.Marker);
                        _request.Put(ConnectionCookie.Version);
                        if (_manager.Connect(path.Key.EndPoint, _request) is { } peer)
                        {
                            peer.Tag = path;
                        }
                    }
                }
            }
        }
    }

    private void AskForPunch(ClientConnection client, string introducer, string token, long now)
    {
        client.Introducer ??= ResolveAsync(introducer);
        if (client.Introducer.IsCompletedSuccessfully)
        {
            client.NextPunch = now + PunchRepeatMicros;
            RequestIntroduction(client.Introducer.Result, "c:" + token);
        }
        else if (client.Introducer.IsCompleted)
        {
            // The next repeat looks it up again.
            _ = client.Introducer.Exception;
            client.Introducer = null;
            client.NextPunch = now + PunchRepeatMicros;
        }
    }

    /// <summary>A punch got through: its address is one more way, now or for a later move away from the relay.</summary>
    private bool PunchedThrough(IPEndPoint target, string token)
    {
        lock (_gate)
        {
            foreach (ClientConnection client in _clients.Values)
            {
                if (client.Plan.PunchToken is { } mine && token.Length == mine.Length + 2 && token.EndsWith(mine, StringComparison.Ordinal))
                {
                    long now = NowMicros;
                    _links.AddPath(client.Link, new PathKey(PathKind.Udp, target), RouteKind.Punch, now);
                    _links.Tick(now);
                    return true;
                }
            }
        }

        return false;
    }

    private void FoundOldBuild(NetPath path)
    {
        lock (_gate)
        {
            path.Failure = ControlMessage.VersionMismatchText;
            path.OtherVersion = true;
        }
    }

    public string? EndpointFailure(EndpointId endpoint) => EndpointFailure(endpoint, out _);

    /// <summary>As the other, saying too whether the server is there but runs another version.</summary>
    public string? EndpointFailure(EndpointId endpoint, out bool otherVersion)
    {
        lock (_gate)
        {
            otherVersion = false;
            if (!_clients.TryGetValue(endpoint.Value, out ClientConnection? client) || client.Link.Established || client.Lookups.Count > 0)
            {
                return null;
            }

            return client.Opened == 0 && client.LookupFailure is { } text ? text : SecureLinks.FailureOf(client.Link, NowMicros, out otherVersion);
        }
    }
}
