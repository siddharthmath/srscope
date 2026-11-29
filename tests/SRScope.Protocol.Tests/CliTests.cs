using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using SRScope.Protocol;
using SRScope.Protocol.Cli;
using SRScope.Receiver;
using SRScope.Sender;

namespace SRScope.Protocol.Tests;

public sealed class CliTests
{
    [Fact]
    public void CliArgs_ParseValidAndRejectsMissingDuplicateAndOutOfRange()
    {
        CliArgs parsed = CliArgs.Parse(["--listen", "5000", "--quiet"], ["listen"]);
        Assert.Equal(5000, parsed.GetInt("listen", 1, 1, 65535));
        Assert.True(parsed.Has("quiet"));
        Assert.Throws<ArgumentException>(() => CliArgs.Parse(["--listen"], ["listen"]));
        Assert.Throws<ArgumentException>(() => CliArgs.Parse(["--listen", "1", "--listen", "2"], ["listen"]));
        Assert.Throws<ArgumentException>(() => CliArgs.Parse(["--listen", "65536"], ["listen"]).GetInt("listen", 1, 1, 65535));
    }

    [Fact]
    public async Task RunAsync_MessageLoopback_TransfersAndSummarizes()
    {
        int port = GetFreePort();
        using CancellationTokenSource receiverCancellation = new(TimeSpan.FromSeconds(5));
        StringWriter receiverOut = new();
        StringWriter receiverError = new();
        Task<int> receiver = ReceiverApp.RunAsync(["--listen", port.ToString(), "--idle-timeout-ms", "5000", "--quiet", "--no-color"], receiverOut, receiverError, receiverCancellation.Token);
        await Task.Delay(50);
        StringWriter senderOut = new();
        StringWriter senderError = new();
        int senderCode = await SenderApp.RunAsync(["--to", $"127.0.0.1:{port}", "--msg", "hello SRScope", "--quiet", "--no-color"], senderOut, senderError, CancellationToken.None);
        Assert.Equal(0, senderCode);
        Assert.Equal(0, await receiver);
        Assert.Contains("hello SRScope", receiverOut.ToString());
        Assert.Contains(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("hello SRScope"))), receiverOut.ToString());
        Assert.Empty(senderError.ToString());
        Assert.Empty(receiverError.ToString());
    }

    [Fact]
    public async Task RunAsync_RandomFileLoopback_HashesMatch()
    {
        string path = Path.Combine(Path.GetTempPath(), $"srscope-{Guid.NewGuid():N}.bin");
        byte[] data = RandomNumberGenerator.GetBytes(200_000);
        await File.WriteAllBytesAsync(path, data);
        int port = GetFreePort();
        string outputPath = path + ".received";
        using CancellationTokenSource receiverCancellation = new(TimeSpan.FromSeconds(10));
        Task<int> receiver = ReceiverApp.RunAsync(["--listen", port.ToString(), "--out", outputPath, "--idle-timeout-ms", "10000", "--quiet", "--no-color"], TextWriter.Null, TextWriter.Null, receiverCancellation.Token);
        await Task.Delay(50);
        try
        {
            int senderCode = await SenderApp.RunAsync(["--to", $"127.0.0.1:{port}", "--file", path, "--quiet", "--no-color"], TextWriter.Null, TextWriter.Null, CancellationToken.None);
            Assert.Equal(0, senderCode);
            Assert.Equal(0, await receiver);
            Assert.Equal(SHA256.HashData(data), SHA256.HashData(await File.ReadAllBytesAsync(outputPath)));
        }
        finally { File.Delete(path); if (File.Exists(outputPath)) File.Delete(outputPath); }
    }

    [Fact]
    public async Task RunAsync_ReceiverCancelledWhileWaiting_Returns130()
    {
        using CancellationTokenSource cancellation = new();
        Task<int> run = ReceiverApp.RunAsync(["--listen", GetFreePort().ToString(), "--quiet", "--no-color"], TextWriter.Null, TextWriter.Null, cancellation.Token);
        await Task.Delay(50);
        cancellation.Cancel();
        Assert.Equal(130, await run);
    }

    [Fact]
    public async Task RunAsync_SenderWithoutReceiver_ExhaustsRetriesQuickly()
    {
        StringWriter error = new();
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
        int code = await SenderApp.RunAsync(["--to", $"127.0.0.1:{GetFreePort()}", "--msg", "retry", "--timeout-ms", "50", "--max-retries", "2", "--quiet", "--no-color"], TextWriter.Null, error, CancellationToken.None);
        Assert.Equal(1, code);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task RunAsync_InvalidWindow_NamesWindowSize()
    {
        StringWriter error = new();
        int code = await SenderApp.RunAsync(["--to", "127.0.0.1:5000", "--msg", "x", "--window", "9", "--m", "4"], TextWriter.Null, error, CancellationToken.None);
        Assert.Equal(2, code);
        Assert.Contains("WindowSize", error.ToString());
    }

    [Fact]
    public async Task RunAsync_EventsFile_ContainsDeserializablePacketSent()
    {
        string events = Path.Combine(Path.GetTempPath(), $"srscope-{Guid.NewGuid():N}.jsonl");
        int port = GetFreePort();
        using CancellationTokenSource receiverCancellation = new(TimeSpan.FromSeconds(5));
        Task<int> receiver = ReceiverApp.RunAsync(["--listen", port.ToString(), "--idle-timeout-ms", "5000", "--quiet", "--no-color"], TextWriter.Null, TextWriter.Null, receiverCancellation.Token);
        await Task.Delay(50);
        try
        {
            Assert.Equal(0, await SenderApp.RunAsync(["--to", $"127.0.0.1:{port}", "--msg", "event", "--events", events, "--quiet", "--no-color"], TextWriter.Null, TextWriter.Null, CancellationToken.None));
            Assert.Equal(0, await receiver);
            ProtocolEvent sent = File.ReadLines(events).Select(EventJson.Deserialize).First(e => e.Kind == EventKind.PacketSent);
            Assert.Equal(EventKind.PacketSent, sent.Kind);
        }
        finally { if (File.Exists(events)) File.Delete(events); }
    }

    private static int GetFreePort()
    {
        using UdpClient udp = new(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }
}
