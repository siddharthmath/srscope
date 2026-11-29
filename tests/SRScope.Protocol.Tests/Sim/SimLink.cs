using SRScope.Protocol;

namespace SRScope.Protocol.Tests.Sim;

public sealed class SimLink(int seed, int lossPct = 0, int dupPct = 0, int reorderPct = 0, int corruptPct = 0, int delayMs = 0)
{
    private readonly Random _random = new(seed);
    private readonly PriorityQueue<(bool ToReceiver, byte[] Bytes), long> _queue = new();
    public int AckLossPct { get; init; }
    public long? NextDeliveryMs => _queue.TryPeek(out _, out long due) ? due : null;

    public void Send(bool toReceiver, ReadOnlySpan<byte> bytes, long nowMs)
    {
        bool isAck = PacketCodec.TryPeek(bytes, out PacketType type, out _) && type == PacketType.Ack;
        if (_random.Next(100) < (isAck ? AckLossPct : lossPct)) return;
        byte[] copy = bytes.ToArray();
        if (_random.Next(100) < corruptPct && copy.Length > PacketCodec.HeaderSize)
            copy[_random.Next(PacketCodec.HeaderSize, copy.Length)] ^= (byte)(1 << _random.Next(8));
        long due = checked(nowMs + delayMs);
        if (_random.Next(100) < reorderPct) due = checked(due + Math.Max(1, delayMs + 1));
        _queue.Enqueue((toReceiver, copy), due);
        if (_random.Next(100) < dupPct) _queue.Enqueue((toReceiver, copy.ToArray()), checked(due + _random.Next(0, Math.Max(1, delayMs + 1))));
    }

    public bool TryReceive(long nowMs, out bool toReceiver, out byte[] bytes)
    {
        if (_queue.TryPeek(out _, out long due) && due <= nowMs)
        {
            (toReceiver, bytes) = _queue.Dequeue();
            return true;
        }
        toReceiver = false; bytes = [];
        return false;
    }
}
