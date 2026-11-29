using System.Net;
using System.Security.Cryptography;
using System.Threading.Channels;
using SRScope.Proxy;
using SRScope.Protocol;

namespace SRScope.Proxy.Tests;

public sealed class ImpairmentProxyTests
{
    [Fact]
    public async Task RunAsync_ForwardAndReply_RouteToTargetAndClient()
    {
        var sock = new FakeSocket();
        var sink = new CollectingSink();
        var client = new IPEndPoint(IPAddress.Loopback, 41001);
        var target = new IPEndPoint(IPAddress.Loopback, 41002);
        var proxy = new ImpairmentProxy(sock, sink, new ProxyConfig(target, new ProxyRules(), new ProxyRules(), 4));
        using var cts = new CancellationTokenSource();
        Task run = proxy.RunAsync(cts.Token);

        await sock.Input.Writer.WriteAsync((PacketCodec.Encode(new Packet(PacketType.Data, 4, new byte[] { 8 })), client));
        await sock.WaitForSendCountAsync(1);
        await sock.Input.Writer.WriteAsync((PacketCodec.Encode(new Packet(PacketType.Ack, 4, Array.Empty<byte>())), target));
        await sock.WaitForSendCountAsync(2);
        cts.Cancel();
        await run;

        Assert.Equal(target, sock.Sent[0].To);
        Assert.Equal(client, sock.Sent[1].To);
        Assert.Contains(sink.Events, e => e.Kind == EventKind.ProxyForwarded && e.Dir == "fwd");
        Assert.Contains(sink.Events, e => e.Kind == EventKind.ProxyForwarded && e.Dir == "rev");
    }

    [Fact]
    public async Task RunAsync_NoTarget_DropsAndEmitsIgnored()
    {
        var sock = new FakeSocket();
        var sink = new CollectingSink();
        var proxy = new ImpairmentProxy(sock, sink, new ProxyConfig(null, new ProxyRules(), new ProxyRules(), 1));
        using var cts = new CancellationTokenSource();
        Task run = proxy.RunAsync(cts.Token);
        await sock.Input.Writer.WriteAsync((new byte[] { 1 }, new IPEndPoint(IPAddress.Loopback, 41001)));
        await sink.WaitForCountAsync(1);
        cts.Cancel();
        await run;
        Assert.Contains(sink.Events, e => e.Kind == EventKind.PacketIgnored && e.Note == "no target");
        Assert.Empty(sock.Sent);
    }

    [Fact]
    public async Task Config_LossChange_AppliesToNextReceivedDatagram()
    {
        var sock = new FakeSocket();
        var sink = new CollectingSink();
        var target = new IPEndPoint(IPAddress.Loopback, 41002);
        var proxy = new ImpairmentProxy(sock, sink, new ProxyConfig(target, new ProxyRules(), new ProxyRules(), 10));
        using var cts = new CancellationTokenSource();
        Task run = proxy.RunAsync(cts.Token);
        IPEndPoint client = new(IPAddress.Loopback, 41001);
        byte[] packet = PacketCodec.Encode(new Packet(PacketType.Data, 1, Array.Empty<byte>()));
        await sock.Input.Writer.WriteAsync((packet, client));
        await sock.WaitForSendCountAsync(1);
        proxy.Config = new ProxyConfig(target, new ProxyRules(LossPct: 100), new ProxyRules(), 10);
        await sock.Input.Writer.WriteAsync((packet, client));
        await sink.WaitForKindAsync(EventKind.ProxyDropped);
        cts.Cancel();
        await run;
        Assert.Single(sock.Sent);
    }

    [Fact]
    public async Task RunAsync_LoopbackWithLoss_TransfersMatchingData()
    {
        await using var receiverTransport = new UdpTransport(0, null);
        await using var proxySocket = new UdpDatagramSocket(0);
        await using var senderTransport = new UdpTransport(0, new IPEndPoint(IPAddress.Loopback, proxySocket.LocalPort));
        var proxy = new ImpairmentProxy(proxySocket, NullEventSink.Instance,
            new ProxyConfig(new IPEndPoint(IPAddress.Loopback, receiverTransport.LocalPort),
                new ProxyRules(LossPct: 20), new ProxyRules(LossPct: 20), 1234));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task proxyRun = proxy.RunAsync(cts.Token);
        var options = new SrOptions { TimeoutMs = 40, IdleTimeoutMs = 10_000 };
        using var output = new MemoryStream();
        Task receive = new SrReceiver(receiverTransport, options, NullEventSink.Instance).ReceiveAsync(output, cts.Token);
        byte[] input = RandomNumberGenerator.GetBytes(12_000);
        await new SrSender(senderTransport, options, NullEventSink.Instance).SendAsync(new MemoryStream(input), cts.Token);
        await receive;
        cts.Cancel();
        try { await proxyRun; } catch (OperationCanceledException) { }
        Assert.Equal(SHA256.HashData(input), SHA256.HashData(output.ToArray()));
    }

    private sealed class CollectingSink : IEventSink
    {
        private readonly object _gate = new();
        private readonly List<ProtocolEvent> _events = new();
        private readonly SemaphoreSlim _changed = new(0);
        public ProtocolEvent[] Events { get { lock (_gate) return _events.ToArray(); } }
        public void Emit(ProtocolEvent e) { lock (_gate) _events.Add(e); _changed.Release(); }
        public async Task WaitForCountAsync(int count)
        {
            while (Events.Length < count) await _changed.WaitAsync(TimeSpan.FromSeconds(2));
        }
        public async Task WaitForKindAsync(EventKind kind)
        {
            while (!Events.Any(e => e.Kind == kind)) await _changed.WaitAsync(TimeSpan.FromSeconds(2));
        }
    }

    private sealed class FakeSocket : IDatagramSocket
    {
        private readonly SemaphoreSlim _sentChanged = new(0);
        private readonly List<(byte[] Data, IPEndPoint To)> _sent = new();
        public Channel<(byte[] Data, IPEndPoint From)> Input { get; } = Channel.CreateUnbounded<(byte[], IPEndPoint)>();
        public (byte[] Data, IPEndPoint To)[] Sent { get { lock (_sent) return _sent.ToArray(); } }
        public async ValueTask<(byte[] Data, IPEndPoint From)> ReceiveAsync(CancellationToken ct) => await Input.Reader.ReadAsync(ct);
        public ValueTask SendToAsync(byte[] data, IPEndPoint to, CancellationToken ct)
        {
            lock (_sent) _sent.Add((data.ToArray(), to));
            _sentChanged.Release();
            return ValueTask.CompletedTask;
        }
        public async Task WaitForSendCountAsync(int count)
        {
            while (Sent.Length < count) await _sentChanged.WaitAsync(TimeSpan.FromSeconds(2));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
