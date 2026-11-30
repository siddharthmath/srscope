namespace SRScope.Protocol;

public sealed class SrReceiverCore : IReceiverCore
{
    private sealed class Slot { public bool Has; public byte[] Payload = []; public bool Fin; }

    private readonly SrOptions _options;
    private readonly IEventSink _sink;
    private readonly Slot[] _buf;
    private int _rn;
    private bool _started;
    private bool _completed;

    public SrReceiverCore(SrOptions o, IEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(sink);
        o.Validate();
        if (o.Mode != ProtocolMode.SelectiveRepeat) throw new NotSupportedException("Only Selective Repeat is supported by this receiver core.");
        _options = o;
        _sink = sink;
        _buf = Enumerable.Range(0, o.Space).Select(_ => new Slot()).ToArray();
    }

    public RxResult OnDatagram(ReadOnlySpan<byte> raw, long nowMs)
    {
        if (!PacketCodec.TryDecode(raw, out Packet packet))
        {
            Emit(nowMs, EventKind.ChecksumFailed, note: "corrupt");
            return new RxResult(null, Array.Empty<ReadOnlyMemory<byte>>(), false);
        }
        if (packet.Type == PacketType.Ack)
        {
            Emit(nowMs, EventKind.PacketIgnored, seq: packet.Seq, type: packet.Type.ToString(), note: "ack-on-receiver");
            return new RxResult(null, Array.Empty<ReadOnlyMemory<byte>>(), false);
        }

        int seq = packet.Seq;
        int d = SeqMath.Dist(_rn, seq, _options.Space);
        Emit(nowMs, EventKind.PacketReceived, seq: seq, type: packet.Type.ToString(), length: packet.Payload.Length);
        if (!_started) { _started = true; Emit(nowMs, EventKind.TransferStarted, mode: "SR"); }

        byte[]? ack = null;
        List<ReadOnlyMemory<byte>> delivered = [];
        bool finDelivered = false;
        bool inWindow = d < _options.WindowSize;
        if (inWindow)
        {
            Slot slot = _buf[seq];
            if (slot.Has)
                Emit(nowMs, EventKind.DuplicateDiscarded, seq: seq, type: packet.Type.ToString(), note: "duplicate");
            else
            {
                slot.Has = true;
                slot.Payload = packet.Payload.ToArray();
                slot.Fin = packet.Type == PacketType.Fin;
                Emit(nowMs, EventKind.PacketBuffered, seq: seq, type: packet.Type.ToString(), length: packet.Payload.Length);
            }
            ack = MakeAck(seq);
            Emit(nowMs, EventKind.AckSent, seq: seq, type: PacketType.Ack.ToString());

            int oldRn = _rn;
            while (_buf[_rn].Has)
            {
                Slot current = _buf[_rn];
                delivered.Add(new ReadOnlyMemory<byte>(current.Payload));
                Emit(nowMs, EventKind.PacketDelivered, seq: _rn, type: current.Fin ? PacketType.Fin.ToString() : PacketType.Data.ToString(), length: current.Payload.Length);
                if (current.Fin) finDelivered = true;
                current.Has = false;
                current.Payload = [];
                current.Fin = false;
                _rn = SeqMath.Add(_rn, 1, _options.Space);
            }
            if (_rn != oldRn) Emit(nowMs, EventKind.WindowSlid);
        }
        else if (d >= _options.Space - _options.WindowSize)
        {
            Emit(nowMs, EventKind.DuplicateDiscarded, seq: seq, type: packet.Type.ToString(), note: "re-ack");
            ack = MakeAck(seq);
            Emit(nowMs, EventKind.AckSent, seq: seq, type: PacketType.Ack.ToString());
        }
        else Emit(nowMs, EventKind.PacketIgnored, seq: seq, type: packet.Type.ToString(), note: "outside window");

        if (finDelivered && !_completed) { _completed = true; Emit(nowMs, EventKind.TransferCompleted); }
        return new RxResult(ack, delivered, finDelivered);
    }

    private static byte[] MakeAck(int seq) => PacketCodec.Encode(new Packet(PacketType.Ack, (ushort)seq, ReadOnlyMemory<byte>.Empty));

    private void Emit(long nowMs, EventKind kind, int? seq = null, string? type = null, int length = 0,
        int? windowStart = null, int? windowEnd = null, string? mode = null, string? note = null)
    {
        try
        {
            bool hasWindow = kind == EventKind.WindowSlid;
            _sink.Emit(new ProtocolEvent(DateTimeOffset.UnixEpoch.AddMilliseconds(nowMs), "receiver", kind, seq, type,
                length, WindowStart: hasWindow ? _rn : windowStart,
                WindowEnd: hasWindow ? SeqMath.Add(_rn, _options.WindowSize - 1, _options.Space) : windowEnd,
                Mode: mode ?? "SR", Note: note));
        }
        catch { }
    }
}
