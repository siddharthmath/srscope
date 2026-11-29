using System.Threading.Channels;
using SRScope.Protocol;

namespace SRScope.Protocol.Tests.Sim;

public sealed class SimTransport : ITransport
{
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
    private SimTransport? _peer;
    private readonly Random _random;
    private readonly int _lossPct;
    private readonly int _dupPct;
    private readonly int _reorderPct;
    private readonly int _corruptPct;
    private readonly int _delayMs;
    private SimTransport(int seed, int lossPct, int dupPct, int reorderPct, int corruptPct, int delayMs)
    { _random = new Random(seed); _lossPct = lossPct; _dupPct = dupPct; _reorderPct = reorderPct; _corruptPct = corruptPct; _delayMs = delayMs; }

    public static (SimTransport A, SimTransport B) CreatePair(int seed, int lossPct = 0, int dupPct = 0, int reorderPct = 0, int corruptPct = 0, int delayMs = 0)
    {
        SimTransport a = new(seed, lossPct, dupPct, reorderPct, corruptPct, delayMs);
        SimTransport b = new(seed ^ 0x5f3759df, lossPct, dupPct, reorderPct, corruptPct, delayMs);
        a._peer = b; b._peer = a;
        return (a, b);
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken ct)
    {
        SimTransport peer = _peer ?? throw new InvalidOperationException("Transport is not paired.");
        if (_random.Next(100) < _lossPct) return;
        byte[] packet = datagram.ToArray();
        if (_random.Next(100) < _corruptPct && packet.Length > PacketCodec.HeaderSize) packet[^1] ^= 1;
        int delay = _delayMs + (_random.Next(100) < _reorderPct ? Math.Max(1, _delayMs + 1) : 0);
        if (delay > 0) await Task.Delay(delay, ct).ConfigureAwait(false);
        await peer._incoming.Writer.WriteAsync(packet, ct).ConfigureAwait(false);
        if (_random.Next(100) < _dupPct) await peer._incoming.Writer.WriteAsync(packet.ToArray(), ct).ConfigureAwait(false);
    }

    public ValueTask<byte[]> ReceiveAsync(CancellationToken ct) => _incoming.Reader.ReadAsync(ct);
    public ValueTask DisposeAsync() { _incoming.Writer.TryComplete(); return ValueTask.CompletedTask; }
}
