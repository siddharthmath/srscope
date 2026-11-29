using System.Diagnostics;

namespace SRScope.Protocol;

public sealed class SrSender(ITransport t, SrOptions o, IEventSink sink)
{
    public async Task SendAsync(Stream data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        o.Validate();
        ISenderCore core = ProtocolFactory.CreateSender(o, sink, new ChunkReader(data, o.ChunkSize));
        Stopwatch sw = Stopwatch.StartNew();
        Task<byte[]> rx = t.ReceiveAsync(ct).AsTask();
        while (true)
        {
            foreach (byte[] wire in core.Pump(sw.ElapsedMilliseconds)) await t.SendAsync(wire, ct).ConfigureAwait(false);
            if (core.Done) break;
            long now = sw.ElapsedMilliseconds;
            long wait = core.NextDeadlineMs is long deadline ? Math.Max(0, deadline - now) : o.TimeoutMs;
            using CancellationTokenSource delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task delay = Task.Delay(TimeSpan.FromMilliseconds(wait), delayCts.Token);
            Task completed = await Task.WhenAny(rx, delay).ConfigureAwait(false);
            delayCts.Cancel();
            if (completed == rx)
            {
                byte[] datagram = await rx.ConfigureAwait(false);
                core.OnDatagram(datagram, sw.ElapsedMilliseconds);
                rx = t.ReceiveAsync(ct).AsTask();
            }
            foreach (byte[] wire in core.OnTimers(sw.ElapsedMilliseconds)) await t.SendAsync(wire, ct).ConfigureAwait(false);
        }
    }
}
