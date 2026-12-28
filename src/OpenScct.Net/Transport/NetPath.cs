using System.Net;

namespace OpenScct.Net;

/// <summary>What a way to a server is, as the join screen names it.</summary>
public enum RouteKind
{
    /// <summary>The server's address on the player's own network.</summary>
    Lan,

    Direct,

    /// <summary>An address a NAT punch opened.</summary>
    Punch,

    Relay,
}

/// <summary>How the datagrams of a path travel.</summary>
internal enum PathKind : byte
{
    Udp,

    /// <summary>A client's way through a relay, under its token.</summary>
    RelayClient,

    /// <summary>A host's way to one relay session.</summary>
    RelayHost,
}

/// <summary>Where a path leads: an address, or a relay with the token or session on it.</summary>
internal readonly record struct PathKey(PathKind Kind, IPEndPoint EndPoint, ulong Token = 0, uint Session = 0);

/// <summary>One of the ways a link can take, with what is known about it.</summary>
internal sealed class NetPath(PathKey key, RouteKind route)
{
    public PathKey Key { get; } = key;

    public RouteKind Route { get; } = route;

    public bool IsRelay => Key.Kind != PathKind.Udp;

    /// <summary>The address in the form the socket sends to without making garbage.</summary>
    public SocketAddress Address { get; } = key.EndPoint.Serialize();

    // ---- the handshake (client) ----

    public byte[]? Cookie { get; set; }

    public long NextHello { get; set; }

    public int Hellos { get; set; }

    /// <summary>When the first hello went out, or -1.</summary>
    public long FirstHello { get; set; } = -1;

    /// <summary>Something of the secure protocol came back.</summary>
    public bool Answered { get; set; }

    /// <summary>Why this way is closed, or null.</summary>
    public string? Failure { get; set; }

    /// <summary>The other end runs a build that speaks another version.</summary>
    public bool OtherVersion { get; set; }

    /// <summary>The builds from before encryption were asked for at this address.</summary>
    public bool OldBuildAsked { get; set; }

    // ---- once linked ----

    /// <summary>The other side answered over this path with something only it can seal, so packets sent here arrive at it.</summary>
    public bool Valid { get; set; }

    /// <summary>Probes answered in a row.</summary>
    public int Answers { get; set; }

    public long RoundTrip { get; set; } = -1;

    public long LastHeard { get; set; } = long.MinValue / 2;

    public ulong ProbeNonce { get; set; }

    public long ProbeSent { get; set; } = long.MinValue / 2;

    public bool ProbeOpen { get; set; }

    public long NextProbe { get; set; }
}
