namespace SRScope.Protocol;

public enum PacketType : byte
{
    Data = 1,
    Ack = 2,
    Fin = 3
}

public readonly record struct Packet(PacketType Type, ushort Seq, ReadOnlyMemory<byte> Payload);
