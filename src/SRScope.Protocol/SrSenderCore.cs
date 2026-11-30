namespace SRScope.Protocol;

public sealed class SrSenderCore : ISenderCore
{
    private sealed class Slot(byte[] wire, long deadline)
    {
        public byte[] Wire { get; } = wire;
        public long Deadline { get; set; } = deadline;
        public int Retries { get; set; }
        public bool Acked { get; set; }
    }

    private readonly SrOptions _options;
    private readonly IEventSink _sink;
    private readonly ChunkReader _chunks;
    private readonly Slot?[] _slots;
    private int _sf;
    private int _sn;
    private bool _chunksExhausted;
    private bool _started;
    private bool _completed;

    public SrSenderCore(SrOptions o, IEventSink sink, ChunkReader chunks)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(chunks);
        o.Validate();
        if (o.Mode != ProtocolMode.SelectiveRepeat) throw new NotSupportedException("Only Selective Repeat is supported by this sender core.");
        _options = o;
        _sink = sink;
        _chunks = chunks;
        _slots = new Slot[o.Space];
    }

    public long? NextDeadlineMs
    {
        get
        {
            long? next = null;
            int count = InFlight;
            for (int i = 0; i < count; i++)
            {
                Slot? slot = _slots[SeqMath.Add(_sf, i, _options.Space)];
                if (slot is not null && !slot.Acked && (next is null || slot.Deadline < next)) next = slot.Deadline;
            }
            return next;
        }
    }

    public bool Done => _chunksExhausted && InFlight == 0;

    private int InFlight => SeqMath.Dist(_sf, _sn, _options.Space);

    public IReadOnlyList<byte[]> Pump(long nowMs)
    {
        List<byte[]> wires = [];
        if (!_started) { _started = true; Emit(nowMs, EventKind.TransferStarted, mode: "SR"); }
        while (InFlight < _options.WindowSize && !_chunksExhausted)
        {
            if (!_chunks.TryRead(out byte[] payload, out bool isLast)) { _chunksExhausted = true; break; }
            int seq = _sn;
            PacketType type = isLast ? PacketType.Fin : PacketType.Data;
            if (isLast) _chunksExhausted = true;
            byte[] wire = PacketCodec.Encode(new Packet(type, (ushort)seq, payload));
            _slots[seq] = new Slot(wire, checked(nowMs + _options.TimeoutMs));
            _sn = SeqMath.Add(_sn, 1, _options.Space);
            wires.Add(wire);
            Emit(nowMs, EventKind.PacketSent, seq: seq, type: type.ToString(), length: payload.Length,
                retry: 0, headerHex: Convert.ToHexString(wire.AsSpan(0, PacketCodec.HeaderSize)), preview: Preview(payload), window: true);
        }
        CompleteIfDone(nowMs);
        return wires;
    }

    public void OnDatagram(ReadOnlySpan<byte> raw, long nowMs)
    {
        if (!PacketCodec.TryDecode(raw, out Packet packet)) { Emit(nowMs, EventKind.AckIgnored, note: "corrupt"); return; }
        if (packet.Type != PacketType.Ack) { Emit(nowMs, EventKind.AckIgnored, seq: packet.Seq, note: "not-ack"); return; }
        int seq = packet.Seq;
        if (SeqMath.Dist(_sf, seq, _options.Space) >= InFlight)
        { Emit(nowMs, EventKind.AckIgnored, seq: seq, note: "outside window"); return; }
        Slot? slot = _slots[seq];
        if (slot is null || slot.Acked) { Emit(nowMs, EventKind.AckIgnored, seq: seq, note: "duplicate"); return; }
        slot.Acked = true;
        Emit(nowMs, EventKind.AckReceived, seq: seq, type: PacketType.Ack.ToString(), length: 0);
        bool slid = false;
        while (InFlight > 0)
        {
            Slot? first = _slots[_sf];
            if (first is null || !first.Acked) break;
            _slots[_sf] = null;
            _sf = SeqMath.Add(_sf, 1, _options.Space);
            slid = true;
        }
        if (slid) Emit(nowMs, EventKind.WindowSlid, window: true);
        CompleteIfDone(nowMs);
    }

    public IReadOnlyList<byte[]> OnTimers(long nowMs)
    {
        List<byte[]> wires = [];
        int count = InFlight;
        for (int i = 0; i < count; i++)
        {
            int seq = SeqMath.Add(_sf, i, _options.Space);
            Slot? slot = _slots[seq];
            if (slot is null || slot.Acked || slot.Deadline > nowMs) continue;
            slot.Retries++;
            if (slot.Retries > _options.MaxRetries)
            {
                Emit(nowMs, EventKind.TransferFailed, seq: seq, retry: slot.Retries, note: "maximum retries exceeded");
                throw new TransferFailedException($"Maximum retries exceeded for sequence {seq}.");
            }
            slot.Deadline = checked(nowMs + _options.TimeoutMs);
            Emit(nowMs, EventKind.TimerExpired, seq: seq, retry: slot.Retries);
            Emit(nowMs, EventKind.PacketRetransmitted, seq: seq, retry: slot.Retries,
                type: PacketCodec.TryDecode(slot.Wire, out Packet packet) ? packet.Type.ToString() : null,
                length: Math.Max(0, slot.Wire.Length - PacketCodec.HeaderSize),
                headerHex: Convert.ToHexString(slot.Wire.AsSpan(0, PacketCodec.HeaderSize)));
            wires.Add(slot.Wire);
        }
        return wires;
    }

    private void CompleteIfDone(long nowMs)
    {
        if (!Done || _completed) return;
        _completed = true;
        Emit(nowMs, EventKind.TransferCompleted);
    }

    private void Emit(long nowMs, EventKind kind, int? seq = null, string? type = null, int length = 0,
        int retry = 0, string? headerHex = null, string? preview = null, bool window = false, string? mode = null, string? note = null)
    {
        try
        {
            _sink.Emit(new ProtocolEvent(DateTimeOffset.UnixEpoch.AddMilliseconds(nowMs), "sender", kind, seq, type,
                length, retry, window ? _sf : null, window ? SeqMath.Add(_sf, _options.WindowSize - 1, _options.Space) : null,
                headerHex, preview, Mode: mode ?? "SR", Note: note));
        }
        catch { }
    }

    private static string Preview(ReadOnlySpan<byte> payload) => Convert.ToHexString(payload[..Math.Min(payload.Length, 16)]);
}
