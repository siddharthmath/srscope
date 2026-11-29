using SRScope.Protocol;

namespace SRScope.Protocol.Tests;

public sealed class ReceiverCoreTests
{
    [Fact]
    public void OnDatagram_InOrderDataAndFin_DeliversAndCompletes()
    {
        List<ProtocolEvent> events = [];
        SrReceiverCore core = new(Options(), new ListSink(events));
        RxResult first = core.OnDatagram(Data(0, [1]), 0);
        RxResult fin = core.OnDatagram(Fin(1, [2]), 1);
        Assert.Equal(new byte[] { 1 }, first.Delivered.SelectMany(x => x.ToArray()));
        Assert.Equal(new byte[] { 2 }, fin.Delivered.SelectMany(x => x.ToArray()));
        Assert.True(fin.FinDelivered);
        Assert.Contains(events, e => e.Kind == EventKind.TransferStarted);
        Assert.Contains(events, e => e.Kind == EventKind.TransferCompleted);
    }

    [Fact]
    public void OnDatagram_OutOfOrderPacket_GapFillBurstDeliversInOrder()
    {
        SrReceiverCore core = new(Options(), NullEventSink.Instance);
        Assert.Empty(core.OnDatagram(Data(1, [2]), 0).Delivered);
        RxResult result = core.OnDatagram(Data(0, [1]), 1);
        Assert.Equal(new byte[] { 1, 2 }, result.Delivered.SelectMany(x => x.ToArray()));
    }

    [Fact]
    public void OnDatagram_DuplicatesAndOutsideWindow_HandlesAckRules()
    {
        List<ProtocolEvent> events = [];
        SrReceiverCore core = new(Options(), new ListSink(events));
        RxResult first = core.OnDatagram(Data(0, [1]), 0);
        Assert.NotNull(first.Ack);
        RxResult bufferedDuplicate = core.OnDatagram(Data(1, [2]), 1);
        RxResult duplicate = core.OnDatagram(Data(1, [3]), 2);
        Assert.NotNull(bufferedDuplicate.Ack);
        Assert.NotNull(duplicate.Ack);
        Assert.Equal("re-ack", events.Last(e => e.Kind == EventKind.DuplicateDiscarded).Note);
        Assert.Null(core.OnDatagram(Data(4, [4]), 3).Ack);
        Assert.Contains(events, e => e.Kind == EventKind.PacketIgnored && e.Note == "outside window");
    }

    [Fact]
    public void OnDatagram_InvalidAckAndCorruptPacket_AreHandled()
    {
        List<ProtocolEvent> events = [];
        SrReceiverCore core = new(Options(), new ListSink(events));
        Assert.Null(core.OnDatagram([0], 0).Ack);
        Assert.Null(core.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Ack, 0, ReadOnlyMemory<byte>.Empty)), 1).Ack);
        byte[] corrupt = Data(0, [1]); corrupt[^1] ^= 0x80;
        Assert.Null(core.OnDatagram(corrupt, 2).Ack);
        Assert.Contains(events, e => e.Kind == EventKind.ChecksumFailed);
        Assert.Contains(events, e => e.Kind == EventKind.PacketIgnored && e.Note == "ack-on-receiver");
    }

    [Fact]
    public void OnDatagram_WrapAround_UsesSequenceSpace()
    {
        SrReceiverCore core = new(Options() with { SeqBits = 3, WindowSize = 4 }, NullEventSink.Instance);
        for (int i = 0; i < 6; i++) core.OnDatagram(Data(i % 8, [(byte)i]), i);
        RxResult result = core.OnDatagram(Data(6, [6]), 6);
        Assert.Equal(new byte[] { 6 }, result.Delivered.SelectMany(x => x.ToArray()));
    }

    private static SrOptions Options() => new() { SeqBits = 3, WindowSize = 2 };
    private static byte[] Data(int seq, byte[] payload) => PacketCodec.Encode(new Packet(PacketType.Data, (ushort)seq, payload));
    private static byte[] Fin(int seq, byte[] payload) => PacketCodec.Encode(new Packet(PacketType.Fin, (ushort)seq, payload));
    private sealed class ListSink(List<ProtocolEvent> events) : IEventSink { public void Emit(ProtocolEvent e) => events.Add(e); }
}
