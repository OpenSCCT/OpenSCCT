using System;

namespace OpenScct.Net;

/// <summary>
/// Unreliable datagram transport under the network layer. It only moves whole datagrams, may drop, duplicate or reorder
/// them, and numbers remote endpoints.
/// <para>A transport is used from one thread. The loopback of a listen server links two threads and is safe for one on
/// each side.</para>
/// </summary>
public interface ITransport : IDisposable
{
    /// <summary>Largest datagram this transport carries, in bytes.</summary>
    int MaxDatagramSize { get; }

    /// <summary>
    /// Starts talking to <paramref name="address"/> and returns its endpoint id. The address is transport specific: a
    /// loopback name, "host:port" for UDP.
    /// </summary>
    EndpointId Connect(string address);

    /// <summary>Sends one datagram. False when it was dropped locally (unknown endpoint, too big, queue full).</summary>
    bool Send(EndpointId to, ReadOnlySpan<byte> datagram);

    /// <summary>
    /// Copies the next received datagram into <paramref name="buffer"/> (at least <see cref="MaxDatagramSize"/> bytes).
    /// False when nothing is waiting.
    /// </summary>
    bool TryReceive(Span<byte> buffer, out EndpointId from, out int length);

    /// <summary>
    /// Forgets an endpoint and drops datagrams to it. Later datagrams from the same remote: loopback drops them until
    /// it connects again, SimLink and UDP report them under a new id.
    /// </summary>
    void Disconnect(EndpointId endpoint);

    /// <summary>
    /// True when <paramref name="endpoint"/> is in this process (loopback). A listen host's own players are not counted
    /// against the send budget.
    /// </summary>
    bool IsLocalEndpoint(EndpointId endpoint) => false;

    /// <summary>
    /// True when a client connection takes its salt from the first packet it receives instead of choosing one. Only
    /// demo playback: the recorded packets carry the recorder's salt.
    /// </summary>
    bool AdoptsRemoteSalt => false;

    /// <summary>
    /// True for a demo with no live remote peer: outgoing packets are consumed and acknowledged locally, and silence
    /// must not time out the connection.
    /// </summary>
    bool IsPlayback => false;

    /// <summary>The remote address of an endpoint as text for logs, bans and the admin status ("ip:port"), or null.</summary>
    string? RemoteAddress(EndpointId endpoint) => null;

    /// <summary>
    /// The player behind an endpoint was let in: it stops counting as a stranger, of which a server holds only a few.
    /// </summary>
    void Admit(EndpointId endpoint)
    {
    }

    /// <summary>How many loading beats (<see cref="LoadingBeatSender"/>) an endpoint sent so far.</summary>
    int LoadingBeats(EndpointId endpoint) => 0;

    /// <summary>
    /// A function that sends a loading beat to an endpoint and may be called from any thread. Null for loopback, where
    /// the server knows its own process is alive.
    /// </summary>
    Action? LoadingBeatSender(EndpointId endpoint) => null;

    /// <summary>
    /// The round trip to an endpoint in microseconds as the socket's own threads measure it, without the wait for the
    /// next tick or frame at either end. -1 when unknown.
    /// </summary>
    long LinkRoundTripMicros(EndpointId endpoint) => -1;

    /// <summary>Why the transport could not reach an endpoint or was refused by it, as a text for the player, or null.</summary>
    string? EndpointFailure(EndpointId endpoint) => null;
}
