using System;

namespace OpenScct.Net;

/// <summary>
/// The datagram a client sends about once a second while it loads a map (an OpenSCCT addition, docs/ONLINE.md,
/// "Travel"). The load holds the thread that runs the connection, so nothing else tells the server that the player
/// is still there. It carries nothing and the transport counts it (<see cref="ITransport.LoadingBeats"/>); it never
/// reaches the network layer.
/// </summary>
public static class LoadingBeat
{
    private static readonly byte[] Text = [0xA6, (byte)'L', (byte)'O', (byte)'A', (byte)'D', 0xA6, 0x5C, 0x01];

    public static ReadOnlySpan<byte> Datagram => Text;

    public static bool Is(ReadOnlySpan<byte> datagram) => datagram.SequenceEqual(Text);
}
