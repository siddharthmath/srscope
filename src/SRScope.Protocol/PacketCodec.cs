using System.Buffers.Binary;

namespace SRScope.Protocol;

public static class PacketCodec
{
    public const int HeaderSize = 7;
    public const int MaxPayload = 512;

    public static byte[] Encode(in Packet p)
    {
        if (p.Type is not (PacketType.Data or PacketType.Ack or PacketType.Fin))
            throw new ArgumentException("Unknown packet type.", nameof(p));
        if (p.Payload.Length > MaxPayload)
            throw new ArgumentException($"Payload must be at most {MaxPayload} bytes.", nameof(p));
        if (p.Type == PacketType.Ack && p.Payload.Length != 0)
            throw new ArgumentException("ACK packets cannot carry a payload.", nameof(p));

        byte[] raw = new byte[HeaderSize + p.Payload.Length];
        raw[0] = (byte)p.Type;
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1, 2), p.Seq);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(3, 2), (ushort)p.Payload.Length);
        p.Payload.Span.CopyTo(raw.AsSpan(HeaderSize));
        // The fixed 7-byte header places the checksum on an odd byte boundary.
        // Reverse the computed word so its two bytes contribute in the expected
        // order to the adjacent big-endian words in the RFC 1071 sum.
        ushort checksum = BinaryPrimitives.ReverseEndianness(Checksum16.Compute(raw));
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(5, 2), checksum);
        return raw;
    }

    public static bool TryDecode(ReadOnlySpan<byte> raw, out Packet p)
    {
        p = default;
        if (raw.Length < HeaderSize || !IsPacketType(raw[0]))
            return false;

        ushort length = BinaryPrimitives.ReadUInt16BigEndian(raw.Slice(3, 2));
        if (length > MaxPayload || raw.Length != HeaderSize + length)
            return false;

        PacketType type = (PacketType)raw[0];
        if (type == PacketType.Ack && length != 0)
            return false;
        if (Checksum16.Compute(raw) != 0)
            return false;

        ushort seq = BinaryPrimitives.ReadUInt16BigEndian(raw.Slice(1, 2));
        p = new Packet(type, seq, raw.Slice(HeaderSize, length).ToArray());
        return true;
    }

    public static bool TryPeek(ReadOnlySpan<byte> raw, out PacketType t, out ushort seq)
    {
        t = default;
        seq = default;
        if (raw.Length < HeaderSize || !IsPacketType(raw[0]))
            return false;

        t = (PacketType)raw[0];
        seq = BinaryPrimitives.ReadUInt16BigEndian(raw.Slice(1, 2));
        return true;
    }

    private static bool IsPacketType(byte value) => value is (byte)PacketType.Data or (byte)PacketType.Ack or (byte)PacketType.Fin;
}
