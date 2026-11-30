using System.Security.Cryptography;
using SRScope.Protocol;

namespace SRScope.Protocol.Tests.Sim;

public sealed class SimulationTests
{
    [Fact]
    public void Run_NoImpairment100Kb_PreservesHash()
    {
        AssertRun(new byte[100_000], Options(), new SimLink(99));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void Run_LossReorderDuplicateCorruption_PreservesHashAndAckedPacketsStayAcked(int seed)
    {
        byte[] data = Enumerable.Range(0, 32_000).Select(i => (byte)(i * 17)).ToArray();
        SimResult result = SimRunner.Run(data, Options(), new SimLink(seed, 30, 10, 20, 5, 2));
        Assert.Equal(SHA256.HashData(data), SHA256.HashData(result.Delivered));
        HashSet<int> acked = [];
        foreach (ProtocolEvent e in result.Events)
        {
            if (e.Kind == EventKind.PacketSent && e.Seq is int sent) acked.Remove(sent);
            if (e.Kind == EventKind.AckReceived && e.Seq is int ack) acked.Add(ack);
            if (e.Kind == EventKind.PacketRetransmitted && e.Seq is int seq) Assert.DoesNotContain(seq, acked);
        }
    }

    [Fact]
    public void Run_AckLoss_PreservesHashAndReacksDeliveredPackets()
    {
        byte[] data = Enumerable.Range(0, 2000).Select(i => (byte)i).ToArray();
        SimLink link = new(420, 0) { AckLossPct = 50 };
        SimResult result = SimRunner.Run(data, Options(), link);
        Assert.Equal(SHA256.HashData(data), SHA256.HashData(result.Delivered));
        Assert.Contains(result.Events, e => e.Kind == EventKind.DuplicateDiscarded && e.Note == "re-ack");
    }

    [Fact]
    public void Run_WrapOneByteAndEmptyInputs_PreservesHash()
    {
        AssertRun(new byte[5 * 8], Options() with { SeqBits = 3, WindowSize = 4, ChunkSize = 1 }, new SimLink(7));
        AssertRun([42], Options(), new SimLink(8));
        AssertRun([], Options(), new SimLink(9));
    }

    [Fact]
    public async Task ReceiveAsync_SimTransport20PercentLoss_CompletesUnderFiveSeconds()
    {
        (SimTransport senderTransport, SimTransport receiverTransport) = SimTransport.CreatePair(31, lossPct: 20);
        // This exercises the async driver on a real thread pool. Keep the
        // retransmission interval long enough for loaded CI runners, and let
        // the receiver wait for the sender's retry budget to recover from loss.
        SrOptions options = Options() with { TimeoutMs = 100, IdleTimeoutMs = 5_000 };
        SrReceiver receiver = new(receiverTransport, options, NullEventSink.Instance);
        SrSender sender = new(senderTransport, options, NullEventSink.Instance);
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
        MemoryStream output = new();
        Task receiving = receiver.ReceiveAsync(output, cts.Token);
        await sender.SendAsync(new MemoryStream(new byte[20_000]), cts.Token);
        await receiving;
        Assert.Equal(20_000, output.Length);
        await senderTransport.DisposeAsync();
        await receiverTransport.DisposeAsync();
    }

    [Fact]
    public async Task ReceiveAsync_ValidPacketThenIdleTimeout_EmitsTransferFailed()
    {
        (SimTransport client, SimTransport transport) = SimTransport.CreatePair(41);
        List<ProtocolEvent> events = [];
        SrReceiver receiver = new(transport, Options() with { IdleTimeoutMs = 1 }, new ListSink(events));
        byte[] packet = PacketCodec.Encode(new Packet(PacketType.Data, 0, new byte[] { 7 }));
        await client.SendAsync(packet, CancellationToken.None);
        await Assert.ThrowsAsync<TransferFailedException>(() => receiver.ReceiveAsync(Stream.Null, CancellationToken.None));
        Assert.Contains(events, e => e.Kind == EventKind.TransferFailed);
        await client.DisposeAsync();
        await transport.DisposeAsync();
    }

    private static void AssertRun(byte[] data, SrOptions options, SimLink link)
    {
        SimResult result = SimRunner.Run(data, options, link);
        Assert.Equal(SHA256.HashData(data), SHA256.HashData(result.Delivered));
    }
    private static SrOptions Options() => new() { SeqBits = 4, WindowSize = 8, TimeoutMs = 20, MaxRetries = 100, ChunkSize = 128 };
    private sealed class ListSink(List<ProtocolEvent> events) : IEventSink { public void Emit(ProtocolEvent e) => events.Add(e); }
}
