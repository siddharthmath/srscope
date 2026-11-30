using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using SRScope.Protocol;
using SRScope.Protocol.Cli;

namespace SRScope.Sender;

public static class SenderApp
{
    private const string Usage = "Usage: srscope-sender --to host:port (--msg text | --file path) [--mode sr|gbn] [--m 4] [--window 8] [--timeout-ms 1000] [--chunk 256] [--max-retries 10] [--events path] [--dash http://host:8080] [--token T] [--quiet] [--no-color]\nBoth sides need equal --mode, --m, --window, and --timeout-ms.";

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        CliArgs parsed;
        try
        {
            parsed = CliArgs.Parse(args, ["to", "msg", "file", "mode", "m", "window", "timeout-ms", "chunk", "max-retries", "events", "dash", "token"]);
            if (parsed.Has("help")) { await stdout.WriteLineAsync(Usage); return 0; }
            if (parsed.Get("to") is null) throw new ArgumentException("Option '--to' is required.");
            if ((parsed.Get("msg") is null) == (parsed.Get("file") is null)) throw new ArgumentException("Specify exactly one of '--msg' or '--file'.");
        }
        catch (ArgumentException ex) { await stderr.WriteLineAsync($"{ex.Message}\n{Usage}"); return 2; }

        string? sourcePath = parsed.Get("file");
        byte[]? message = parsed.Get("msg") is string text ? Encoding.UTF8.GetBytes(text) : null;
        if (message is { Length: > 1_000_000 }) return UsageError(stderr, "--msg is limited to 1 MB.");
        if (sourcePath is not null)
        {
            try { if (new FileInfo(sourcePath).Length > 100_000_000) return UsageError(stderr, "--file is limited to 100 MB."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return UsageError(stderr, ex.Message); }
        }

        SrOptions options;
        IPEndPoint remote;
        try
        {
            options = new SrOptions
            {
                SeqBits = parsed.GetInt("m", 4, 2, 15), WindowSize = parsed.GetInt("window", 8, 1, int.MaxValue),
                TimeoutMs = parsed.GetInt("timeout-ms", 1000, 20, 60000), ChunkSize = parsed.GetInt("chunk", 256, 1, 512),
                MaxRetries = parsed.GetInt("max-retries", 10, 0, 100)
                ,Mode = ParseMode(parsed.Get("mode"))
            };
            options.Validate();
            remote = ParseEndpoint(parsed.Get("to")!);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or SocketException) { return UsageError(stderr, ex.Message); }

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
            await stdout.WriteLineAsync($"mode={(options.Mode == ProtocolMode.GoBackN ? "GBN" : "SR")} m={options.SeqBits} window={options.WindowSize}");
            await using UdpTransport transport = new(0, remote);
            await using Stream input = sourcePath is null
                ? new MemoryStream(message!, writable: false)
                : new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await new SrSender(transport, options, parsed.Has("quiet") ? new CompositeEventSink(sinks.ToArray()) : sink).SendAsync(input, ct);
            byte[] hash;
            if (sourcePath is not null)
            {
                await using FileStream hashStream = new(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                hash = await SHA256.HashDataAsync(hashStream, ct);
            }
            else hash = SHA256.HashData(message!);
            await stdout.WriteLineAsync($"completed: bytes={input.Length} sha256={Convert.ToHexString(hash)}");
            return 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (ex is TransferFailedException or IOException or SocketException or UnauthorizedAccessException)
        { await stderr.WriteLineAsync($"transfer failed: {ex.Message}"); return 1; }
        finally { foreach (IAsyncDisposable item in asyncOwned) await item.DisposeAsync(); foreach (IDisposable item in owned) item.Dispose(); }
    }

    private static IPEndPoint ParseEndpoint(string value)
    {
        int separator = value.LastIndexOf(':');
        if (separator < 1 || !int.TryParse(value[(separator + 1)..], out int port) || port is < 1 or > 65535) throw new ArgumentException("--to must be host:port with a port from 1 to 65535.");
        string host = value[..separator];
        IPAddress address = IPAddress.TryParse(host, out IPAddress? ip) ? ip : Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? throw new ArgumentException($"Host '{host}' did not resolve to IPv4.");
        return new IPEndPoint(address, port);
    }

    private static ProtocolMode ParseMode(string? value) => value?.ToLowerInvariant() switch { null or "sr" => ProtocolMode.SelectiveRepeat, "gbn" => ProtocolMode.GoBackN, _ => throw new ArgumentException("Option '--mode' must be 'sr' or 'gbn'.") };

    private static int UsageError(TextWriter stderr, string message) { stderr.WriteLine($"{message}\n{Usage}"); return 2; }
}
