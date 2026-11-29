using System.Diagnostics;

namespace SRScope.Protocol;

public sealed class SrReceiver(ITransport t, SrOptions o, IEventSink sink)
{
    public async Task ReceiveAsync(Stream output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(sink);
        o.Validate();
        IReceiverCore core = ProtocolFactory.CreateReceiver(o, sink);
        Stopwatch sw = Stopwatch.StartNew();
        bool started = false;
        bool finDelivered = false;
        while (true)
        {
            int quietMs = finDelivered ? checked(o.TimeoutMs * 2) : o.IdleTimeoutMs;
            int waitMs = started ? quietMs : Timeout.Infinite;
            using CancellationTokenSource waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task<byte[]> receive = t.ReceiveAsync(waitCts.Token).AsTask();
            Task? delay = waitMs == Timeout.Infinite ? null : Task.Delay(waitMs, ct);
            Task winner = delay is null ? receive : await Task.WhenAny(receive, delay).ConfigureAwait(false);
            if (winner != receive)
            {
                waitCts.Cancel();
                await IgnoreCancellation(receive).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (!finDelivered)
                {
                    Emit(sink, sw.ElapsedMilliseconds, EventKind.TransferFailed, "idle timeout");
                    throw new TransferFailedException("Receiver idle timeout expired.");
                }
                break;
            }
            byte[] datagram = await receive.ConfigureAwait(false);
            long now = sw.ElapsedMilliseconds;
            bool validData = PacketCodec.TryDecode(datagram, out Packet incoming) && incoming.Type is PacketType.Data or PacketType.Fin;
            RxResult result = core.OnDatagram(datagram, now);
            if (result.Ack is not null) await t.SendAsync(result.Ack, ct).ConfigureAwait(false);
            foreach (ReadOnlyMemory<byte> payload in result.Delivered)
                await output.WriteAsync(payload, ct).ConfigureAwait(false);
            if (validData) started = true;
            if (result.FinDelivered) finDelivered = true;
        }
        await output.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task IgnoreCancellation(Task task)
    {
        try { await task.ConfigureAwait(false); } catch (OperationCanceledException) { } catch (ObjectDisposedException) { }
    }

    private static void Emit(IEventSink sink, long nowMs, EventKind kind, string note)
    {
        try { sink.Emit(new ProtocolEvent(DateTimeOffset.UnixEpoch.AddMilliseconds(nowMs), "receiver", kind, Note: note)); }
        catch { }
    }
}
