namespace OpenScct.Net;

/// <summary>
/// Header at the start of every packet. Acks are piggybacked: <see cref="Ack"/> is the newest packet received
/// from the other side and bit i of <see cref="AckBits"/> says whether packet Ack-1-i was received too.
/// The sender remembers when it sent packet <see cref="Ack"/>, so <see cref="EchoDelay"/> is all it needs to measure
/// the round trip without a synchronised clock. <see cref="Salt"/> ties every packet to one connection: the side that connects picks it, the
/// other side learns it from the first packet, and both drop packets with any other salt (a spoofed or late datagram).
/// </summary>
internal struct PacketHeader
{
    public const byte Magic = 0xA7;

    /// <summary>Header size when every optional part is present.</summary>
    public const int MaxBits = 8 + 32 + 16 + 1 + 16 + 32 + 16 + 8 + 32 + 1;

    /// <summary>Header size without acks.</summary>
    public const int MinBits = 8 + 32 + 16 + 1 + 32 + 1;

    /// <summary>The connection's salt (chosen by the connecting side, never 0 on a real connection).</summary>
    public uint Salt;

    public ushort Seq;
    public bool HasAck;
    public ushort Ack;
    public uint AckBits;

    /// <summary>How long packet <see cref="Ack"/> was held before this packet was sent (0.1 ms, saturating).</summary>
    public ushort EchoDelay;

    /// <summary>
    /// Packets that arrived late and are not acked since they carried something skipped, counted from 0 to 255 and
    /// round again. The other side sends that data again, yet its rate control knows the link did not lose them.
    /// </summary>
    public byte LateCount;

    /// <summary>Simulation tick of the sender when the packet was built.</summary>
    public uint Tick;

    /// <summary>
    /// Set on the last packet of a server replication pass that covered every relevant actor: actors with no
    /// bunch in that pass did not change.
    /// </summary>
    public bool bFlushComplete;

    public readonly void Write(FBitWriter w)
    {
        w.WriteByte(Magic);
        w.WriteUInt32(Salt);
        w.WriteUInt16(Seq);
        w.WriteBit(HasAck);
        if (HasAck)
        {
            w.WriteUInt16(Ack);
            w.WriteUInt32(AckBits);
            w.WriteUInt16(EchoDelay);
            w.WriteByte(LateCount);
        }

        w.WriteUInt32(Tick);
        w.WriteBit(bFlushComplete);
    }

    public static bool Read(FBitReader r, out PacketHeader header)
    {
        header = default;
        if (r.ReadByte() != Magic)
        {
            return false;
        }

        header.Salt = r.ReadUInt32();
        header.Seq = r.ReadUInt16();
        header.HasAck = r.ReadBit();
        if (header.HasAck)
        {
            header.Ack = r.ReadUInt16();
            header.AckBits = r.ReadUInt32();
            header.EchoDelay = r.ReadUInt16();
            header.LateCount = (byte)r.ReadByte();
        }

        header.Tick = r.ReadUInt32();
        header.bFlushComplete = r.ReadBit();
        return !r.IsError;
    }
}
