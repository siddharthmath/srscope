using System.Security.Cryptography;
using SRScope.Protocol;

namespace SRScope.Protocol.Tests.Sim;

public sealed record SimResult(byte[] Delivered, IReadOnlyList<ProtocolEvent> Events, long ElapsedMs);

public static class SimRunner
{
    public static SimResult Run(byte[] data, SrOptions options, SimLink link)
    {
        List<ProtocolEvent> events = [];
        IEventSink sink = new ListSink(events);
        ISenderCore sender = ProtocolFactory.CreateSender(options, sink, new ChunkReader(new MemoryStream(data), options.ChunkSize));
        IReceiverCore receiver = ProtocolFactory.CreateReceiver(options, sink);
        using MemoryStream output = new();
        long now = 0;
        int steps = 0;
        while (!sender.Done)
        {
            if (++steps > 2_000_000) throw new InvalidOperationException("Simulation did not converge.");
            foreach (byte[] wire in sender.Pump(now)) link.Send(true, wire, now);
            bool progressed = false;
            while (link.TryReceive(now, out bool toReceiver, out byte[] bytes))
            {
                progressed = true;
                if (toReceiver)
                {
                    RxResult result = receiver.OnDatagram(bytes, now);
                    foreach (ReadOnlyMemory<byte> payload in result.Delivered) output.Write(payload.Span);
                    if (result.Ack is not null) link.Send(false, result.Ack, now);
                }
                else sender.OnDatagram(bytes, now);
            }
            if (sender.Done) break;
            long? deadline = sender.NextDeadlineMs;
            long? delivery = link.NextDeliveryMs;
            long next = new[] { deadline, delivery }.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty(now + 1).Min();
            if (next <= now && !progressed) next = now + 1;
            now = next;
            foreach (byte[] retry in sender.OnTimers(now)) link.Send(true, retry, now);
        }
        byte[] resultBytes = output.ToArray();
        if (!SHA256.HashData(resultBytes).SequenceEqual(SHA256.HashData(data))) throw new InvalidOperationException("Simulation output hash mismatch.");
        return new SimResult(resultBytes, events, now);
    }

    private sealed class ListSink(List<ProtocolEvent> events) : IEventSink { public void Emit(ProtocolEvent e) => events.Add(e); }
}
