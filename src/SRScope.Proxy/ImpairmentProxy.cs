using System.Collections.Concurrent;
using System.Net;
using SRScope.Protocol;

namespace SRScope.Proxy;

public sealed class ImpairmentProxy
{
    private readonly IDatagramSocket _sock;
    private readonly IEventSink _sink;
    private ProxyConfig _config;
    private IPEndPoint? _client;

    public ProxyConfig Config
    {
        get => Volatile.Read(ref _config);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Forward.Validate();
            value.Reverse.Validate();
            Volatile.Write(ref _config, value);
        }
    }

    public ImpairmentProxy(IDatagramSocket sock, IEventSink sink, ProxyConfig initial)
    {
        _sock = sock ?? throw new ArgumentNullException(nameof(sock));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        ArgumentNullException.ThrowIfNull(initial);
        initial.Forward.Validate();
        initial.Reverse.Validate();
        _config = initial;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var sends = new ConcurrentDictionary<int, Task>();
        int nextId = 0;
        var rng = new Random(Config.Seed ?? Environment.TickCount);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                (byte[] Data, IPEndPoint From) received;
                try { received = await _sock.ReceiveAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }

                ProxyConfig config = Config;
                bool reverse = config.Target is not null && received.From.Equals(config.Target);
                string dir = reverse ? "rev" : "fwd";
                IPEndPoint? destination;
                if (reverse) destination = _client;
                else { _client = received.From; destination = config.Target; }

                if (received.Data.Length > 1024)
                {
                    Emit(received.Data, dir, EventKind.ProxyDropped, "datagram over 1 KB");
                    continue;
                }
                if (destination is null)
                {
                    Emit(received.Data, dir, EventKind.PacketIgnored, reverse ? "no client" : "no target");
                    continue;
                }

                try
                {
                    IReadOnlyList<Delivery> deliveries = Impairer.Plan(received.Data, reverse ? config.Reverse : config.Forward, rng);
                    if (deliveries.Count == 0)
                    {
                        Emit(received.Data, dir, EventKind.ProxyDropped, "loss");
                        continue;
                    }
                    foreach (Delivery delivery in deliveries)
                    {
                        Emit(received.Data, dir, EventKind.ProxyForwarded, $"delay={delivery.DelayMs}ms");
                        if (delivery.Corrupted) Emit(received.Data, dir, EventKind.ProxyCorrupted, null);
                        if (delivery.Duplicate) Emit(received.Data, dir, EventKind.ProxyDuplicated, null);
                        if (delivery.Reordered) Emit(received.Data, dir, EventKind.ProxyReordered, null);
                        if (delivery.DelayMs == 0)
                            await _sock.SendToAsync(delivery.Data, destination, ct).ConfigureAwait(false);
                        else
                        {
                            int id = Interlocked.Increment(ref nextId);
                            Task task = DelayedSendAsync(delivery, destination, dir, received.Data, ct);
                            sends[id] = task;
                            _ = task.ContinueWith(completed => sends.TryRemove(id, out Task? removed), CancellationToken.None,
                                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { Emit(received.Data, dir, EventKind.PacketIgnored, ex.Message); }
            }
        }
        finally
        {
            try { await Task.WhenAll(sends.Values).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
        }
    }

    private async Task DelayedSendAsync(Delivery delivery, IPEndPoint destination, string dir, byte[] original, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delivery.DelayMs, ct).ConfigureAwait(false);
            await _sock.SendToAsync(delivery.Data, destination, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Emit(original, dir, EventKind.PacketIgnored, ex.Message); }
    }

    private void Emit(byte[] original, string dir, EventKind kind, string? note)
    {
        PacketCodec.TryPeek(original, out PacketType type, out ushort seq);
        string? header = original.Length >= PacketCodec.HeaderSize ? Convert.ToHexString(original.AsSpan(0, PacketCodec.HeaderSize)) : null;
        try
        {
            _sink.Emit(new ProtocolEvent(DateTimeOffset.UtcNow, "proxy", kind,
                original.Length >= PacketCodec.HeaderSize && Enum.IsDefined(type) ? seq : null,
                original.Length >= PacketCodec.HeaderSize && Enum.IsDefined(type) ? type.ToString() : null,
                Length: original.Length, HeaderHex: header, Dir: dir, Note: note));
        }
        catch { }
    }
}
