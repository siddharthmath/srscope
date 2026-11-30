using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using SRScope.Protocol;
using SRScope.Protocol.Cli;

namespace SRScope.Receiver;

public static class ReceiverApp
{
    private const string Usage = "Usage: srscope-receiver --listen port [--out path] [--mode sr|gbn] [--m 4] [--window 8] [--timeout-ms 1000] [--idle-timeout-ms 30000] [--events path] [--dash http://host:8080] [--token T] [--quiet] [--no-color]\nBoth sides need equal --mode, --m, --window, and --timeout-ms.";

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        CliArgs parsed;
        SrOptions options;
        int port;
        try
        {
            parsed = CliArgs.Parse(args, ["listen", "out", "mode", "m", "window", "timeout-ms", "idle-timeout-ms", "events", "dash", "token"]);
            if (parsed.Has("help")) { await stdout.WriteLineAsync(Usage); return 0; }
            if (parsed.Get("listen") is null) throw new ArgumentException("Option '--listen' is required.");
            port = parsed.GetInt("listen", 0, 1, 65535);
            options = new SrOptions
            {
                SeqBits = parsed.GetInt("m", 4, 2, 15), WindowSize = parsed.GetInt("window", 8, 1, int.MaxValue),
                TimeoutMs = parsed.GetInt("timeout-ms", 1000, 20, 60000), IdleTimeoutMs = parsed.GetInt("idle-timeout-ms", 30000, 1, int.MaxValue),
                Mode = parsed.Get("mode")?.ToLowerInvariant() switch { null or "sr" => ProtocolMode.SelectiveRepeat, "gbn" => ProtocolMode.GoBackN, _ => throw new ArgumentException("Option '--mode' must be 'sr' or 'gbn'.") }
            };
            options.Validate();
        }
        catch (ArgumentException ex) { await stderr.WriteLineAsync($"{ex.ParamName ?? "Usage"}: {ex.Message}\n{Usage}"); return 2; }

        string? outputPath = parsed.Get("out");
        string? partPath = outputPath is null ? null : outputPath + ".part";
        List<IDisposable> owned = [];
        List<IAsyncDisposable> asyncOwned = [];
        try
        {
            List<IEventSink> sinks = [];
            string? dash = parsed.Get("dash") ?? Environment.GetEnvironmentVariable("SRSCOPE_DASH");
            string? token = parsed.Get("token") ?? Environment.GetEnvironmentVariable("SRSCOPE_TOKEN");
            HttpEventSink? http = dash is null ? null : new HttpEventSink(new Uri(dash), token);
            if (http is not null) { sinks.Add(http); asyncOwned.Add(http); }
            if (parsed.Get("events") is string events) { JsonLinesEventSink json = new(events); owned.Add(json); sinks.Add(json); }
            CliEventSink sink = new(stdout, !parsed.Has("no-color"), sinks.ToArray());
            await using UdpTransport transport = new(port, null);
            await stdout.WriteLineAsync($"mode={(options.Mode == ProtocolMode.GoBackN ? "GBN" : "SR")} m={options.SeqBits} window={options.WindowSize}");
            await stdout.WriteLineAsync($"listening on udp/{transport.LocalPort}");
            foreach (IPAddress address in NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Distinct())
                await stdout.WriteLineAsync($"sender address: {address}:{transport.LocalPort}");

            await using MemoryStream received = new();
            Stream output = partPath is null ? received : new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            try { await new SrReceiver(transport, options, parsed.Has("quiet") ? new CompositeEventSink(sinks.ToArray()) : sink).ReceiveAsync(output, ct); }
            finally { if (!ReferenceEquals(output, received)) await output.DisposeAsync(); }

            byte[] bytes;
            if (partPath is not null)
            {
                File.Move(partPath, outputPath!, overwrite: true);
                await using FileStream file = new(outputPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
                bytes = await ReadAllBytesAsync(file, ct);
            }
            else
            {
                bytes = received.ToArray();
                if (IsValidUtf8(bytes)) await stdout.WriteLineAsync(new UTF8Encoding(false, true).GetString(bytes));
            }

            if (outputPath is null && !IsValidUtf8(bytes))
            {
                outputPath = "received.bin";
                partPath = outputPath + ".part";
                await File.WriteAllBytesAsync(partPath, bytes, ct);
                File.Move(partPath, outputPath, overwrite: true);
                await stdout.WriteLineAsync($"wrote {outputPath}");
            }
            await stdout.WriteLineAsync($"completed: bytes={bytes.Length} sha256={Convert.ToHexString(SHA256.HashData(bytes))}");
            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 130; }
        catch (TransferFailedException ex) { await stderr.WriteLineAsync($"transfer failed: {ex.Message}"); return 1; }
        catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException or DecoderFallbackException)
        { await stderr.WriteLineAsync($"receiver failed: {ex.Message}"); return 1; }
        finally
        {
            if (partPath is not null && File.Exists(partPath)) File.Delete(partPath);
            foreach (IAsyncDisposable item in asyncOwned) await item.DisposeAsync();
            foreach (IDisposable item in owned) item.Dispose();
        }
    }

    private static bool IsValidUtf8(byte[] bytes)
    {
        try { _ = new UTF8Encoding(false, true).GetString(bytes); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream, CancellationToken ct)
    {
        using MemoryStream memory = new();
        await stream.CopyToAsync(memory, ct);
        return memory.ToArray();
    }
}
