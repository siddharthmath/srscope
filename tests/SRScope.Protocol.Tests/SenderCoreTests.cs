using SRScope.Protocol;

namespace SRScope.Protocol.Tests;

public sealed class SenderCoreTests
{
    [Fact]
    public void Pump_WindowAndAckOutOfOrder_SlidesWhenGapCloses()
    {
        MemoryStream stream = new(Enumerable.Range(0, 4).Select(i => (byte)i).ToArray());
        List<ProtocolEvent> events = [];
        SrSenderCore core = new(Options(), new ListSink(events), new ChunkReader(stream, 1));
        IReadOnlyList<byte[]> first = core.Pump(0);
        Assert.Equal(2, first.Count);
        core.OnDatagram(Ack(1), 1);
        Assert.Equal(0, events.Count(e => e.Kind == EventKind.WindowSlid));
        core.OnDatagram(Ack(0), 2);
        Assert.Equal(1, events.Count(e => e.Kind == EventKind.WindowSlid));
        Assert.Equal(2, events.Single(e => e.Kind == EventKind.WindowSlid).WindowStart);
        Assert.Equal(2, core.Pump(3).Count);
    }

    [Fact]
    public void OnTimers_DueSlots_RetransmitsOnlyUnackedPacket()
    {
        List<ProtocolEvent> events = [];
        SrSenderCore core = new(Options(), new ListSink(events), new ChunkReader(new MemoryStream(new byte[] { 1, 2, 3 }), 1));
        byte[][] sent = core.Pump(0).ToArray();
        core.OnDatagram(Ack(0), 1);
        IReadOnlyList<byte[]> retransmit = core.OnTimers(100);
        Assert.Single(retransmit);
        Assert.Equal(sent[1], retransmit[0]);
        Assert.Contains(events, e => e.Kind == EventKind.PacketRetransmitted && e.Seq == 1 && e.Retry == 1);
    }

    [Fact]
    public void OnDatagram_InvalidDuplicateAndOutsideAcks_OnlyIgnored()
    {
        List<ProtocolEvent> events = [];
        SrSenderCore core = new(Options(), new ListSink(events), new ChunkReader(new MemoryStream(new byte[] { 1, 2 }), 1));
        core.Pump(0);
        core.OnDatagram([], 1);
        core.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Data, 0, ReadOnlyMemory<byte>.Empty)), 1);
        core.OnDatagram(Ack(7), 1);
        core.OnDatagram(Ack(0), 1);
        core.OnDatagram(Ack(0), 1);
        Assert.Equal(4, events.Count(e => e.Kind == EventKind.AckIgnored));
        Assert.Single(events.Where(e => e.Kind == EventKind.AckReceived));
    }

    [Fact]
    public void Pump_EmptyAndSingleChunk_UseFin()
    {
        foreach (byte[] input in new[] { Array.Empty<byte>(), new byte[] { 42 } })
        {
            SrSenderCore core = new(Options(), NullEventSink.Instance, new ChunkReader(new MemoryStream(input), 1));
            IReadOnlyList<byte[]> wires = core.Pump(0);
            Assert.Single(wires);
            Assert.True(PacketCodec.TryDecode(wires[0], out Packet packet));
            Assert.Equal(PacketType.Fin, packet.Type);
            Assert.Equal(input, packet.Payload.ToArray());
        }
    }

    [Fact]
    public void OnTimers_RetriesExceeded_EmitsFailureAndThrows()
    {
        List<ProtocolEvent> events = [];
        SrSenderCore core = new(Options() with { MaxRetries = 0 }, new ListSink(events), new ChunkReader(new MemoryStream(new byte[] { 1 }), 1));
        core.Pump(0);
        Assert.Throws<TransferFailedException>(() => core.OnTimers(100));
        Assert.Contains(events, e => e.Kind == EventKind.TransferFailed);
    }

    [Fact]
    public void Pump_AckFortyChunksAcrossWrap_Completes()
    {
        SrSenderCore core = new(Options() with { SeqBits = 3, WindowSize = 4 }, NullEventSink.Instance,
            new ChunkReader(new MemoryStream(new byte[40]), 1));
        int acked = 0;
        while (!core.Done)
        {
            foreach (byte[] wire in core.Pump(acked))
            {
                Assert.True(PacketCodec.TryDecode(wire, out Packet packet));
                core.OnDatagram(Ack(packet.Seq), acked++);
            }
        }
        Assert.True(core.Done);
    }

    [Fact]
    public async Task SendAsync_FakeTransport_Completes10Kb()
    {
        FakeTransport transport = new();
        SrSender sender = new(transport, Options() with { ChunkSize = 256 }, NullEventSink.Instance);
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(1));
        await sender.SendAsync(new MemoryStream(new byte[10_240]), cts.Token);
    }

    private static SrOptions Options() => new() { SeqBits = 3, WindowSize = 2, TimeoutMs = 100 };
    private static byte[] Ack(int seq) => PacketCodec.Encode(new Packet(PacketType.Ack, (ushort)seq, ReadOnlyMemory<byte>.Empty));
    private sealed class ListSink(List<ProtocolEvent> events) : IEventSink { public void Emit(ProtocolEvent e) => events.Add(e); }
    private sealed class FakeTransport : ITransport
    {
        private readonly System.Threading.Channels.Channel<byte[]> _acks = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        public ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken ct)
        {
            if (PacketCodec.TryDecode(datagram.Span, out Packet packet)) _acks.Writer.TryWrite(Ack(packet.Seq));
            return ValueTask.CompletedTask;
        }
        public ValueTask<byte[]> ReceiveAsync(CancellationToken ct) => _acks.Reader.ReadAsync(ct);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
