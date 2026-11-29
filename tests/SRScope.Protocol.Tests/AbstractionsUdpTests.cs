using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using SRScope.Protocol;

namespace SRScope.Protocol.Tests;

public sealed class AbstractionsUdpTests
{
    [Fact]
    public void Validate_Ranges_EnforcesProtocolLimits()
    {
        Assert.Throws<ArgumentException>(() => new SrOptions { SeqBits = 4, WindowSize = 9 }.Validate());
        new SrOptions { SeqBits = 4, WindowSize = 8 }.Validate();
        new SrOptions { SeqBits = 4, WindowSize = 15, Mode = ProtocolMode.GoBackN }.Validate();
        Assert.Throws<ArgumentException>(() => new SrOptions { SeqBits = 4, WindowSize = 16, Mode = ProtocolMode.GoBackN }.Validate());
        Assert.Throws<ArgumentException>(() => new SrOptions { TimeoutMs = 5 }.Validate());
        Assert.Throws<ArgumentException>(() => new SrOptions { ChunkSize = 513 }.Validate());
    }

    [Fact]
    public void EventJson_RoundTripsAndOmitsNulls()
    {
        ProtocolEvent original = new(DateTimeOffset.UnixEpoch, "sender", EventKind.PacketSent, Seq: 3);
        string json = EventJson.Serialize(original);
        Assert.Equal(original, EventJson.Deserialize(json));
        Assert.Contains("\"kind\":\"PacketSent\"", json);
        Assert.DoesNotContain("\"type\"", json);
    }

    [Fact]
    public async Task JsonLinesSink_ConcurrentWriters_AppendValidLines()
    {
        string path = Path.Combine(Path.GetTempPath(), $"srscope-{Guid.NewGuid():N}.jsonl");
        try
        {
            using JsonLinesEventSink sink = new(path);
            Task[] writers = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
            {
                for (int i = 0; i < 100; i++) sink.Emit(new ProtocolEvent(DateTimeOffset.UnixEpoch, "sender", EventKind.PacketSent, Seq: worker * 100 + i));
            })).ToArray();
            await Task.WhenAll(writers);
            string[] lines = await File.ReadAllLinesAsync(path);
            Assert.Equal(800, lines.Length);
            foreach (string line in lines) Assert.NotNull(JsonDocument.Parse(line));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CompositeSink_ThrowingChild_DoesNotStopOthers()
    {
        int called = 0;
        IEventSink sink = new CompositeEventSink(new ThrowingSink(), new CountingSink(() => called++));
        sink.Emit(new ProtocolEvent(DateTimeOffset.UnixEpoch, "sender", EventKind.PacketSent));
        Assert.Equal(1, called);
    }

    [Fact]
    public async Task UdpTransport_Loopback_LearnsPeerAndPreservesDatagrams()
    {
        int portA = GetFreePort(), portB = GetFreePort();
        await using UdpTransport a = new(portA, new IPEndPoint(IPAddress.Loopback, portB));
        await using UdpTransport b = new(portB, null);
        await a.SendAsync(new byte[] { 1, 2 }, CancellationToken.None);
        await a.SendAsync(new byte[] { 3, 4, 5 }, CancellationToken.None);
        Assert.Equal(new byte[] { 1, 2 }, await b.ReceiveAsync(new CancellationTokenSource(TimeSpan.FromSeconds(3)).Token));
        Assert.Equal(new byte[] { 3, 4, 5 }, await b.ReceiveAsync(new CancellationTokenSource(TimeSpan.FromSeconds(3)).Token));
        await b.SendAsync(new byte[] { 9 }, CancellationToken.None);
        Assert.Equal(new byte[] { 9 }, await a.ReceiveAsync(new CancellationTokenSource(TimeSpan.FromSeconds(3)).Token));
    }

    [Fact]
    public async Task UdpTransport_CancelledReceive_ThrowsOperationCanceledException()
    {
        await using UdpTransport transport = new(0, null);
        using CancellationTokenSource cts = new();
        Task<byte[]> receive = transport.ReceiveAsync(cts.Token).AsTask();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receive);
    }

    private static int GetFreePort()
    {
        using UdpClient client = new(0);
        return ((IPEndPoint)client.Client.LocalEndPoint!).Port;
    }

    private sealed class ThrowingSink : IEventSink { public void Emit(ProtocolEvent e) => throw new InvalidOperationException(); }
    private sealed class CountingSink(Action count) : IEventSink { public void Emit(ProtocolEvent e) => count(); }
}
