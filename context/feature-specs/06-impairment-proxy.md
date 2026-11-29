# SPEC 06 — Impairment proxy (bad-network simulator) · Day 2
Depends: 01, 02 · Branch: `spec-06-proxy` · Gate: build ✔ + test ✔

## Goal
A UDP man-in-the-middle that drops, delays, reorders, duplicates and corrupts packets on demand, per direction, so SR behaviour can be forced and observed.

## Scope
In: classlib `SRScope.Proxy`, `ProxyRules`, `ProxyConfig`, pure `Impairer`, `ImpairmentProxy`, proxy events, `tests/SRScope.Proxy.Tests`.
Out: hosting, REST and UI (07/08).

## Model
```csharp
public sealed record ProxyRules(double LossPct = 0, int DelayMs = 0, int JitterMs = 0,
                                double DuplicatePct = 0, double ReorderPct = 0, double CorruptPct = 0) { public void Validate(); }
public sealed record ProxyConfig(IPEndPoint? Target, ProxyRules Forward, ProxyRules Reverse, int? Seed = null);
public readonly record struct Delivery(int DelayMs, byte[] Data, bool Corrupted, bool Duplicate, bool Reordered);
public static class Impairer { public static IReadOnlyList<Delivery> Plan(byte[] dgram, ProxyRules r, Random rng); } // empty = dropped
public interface IDatagramSocket : IAsyncDisposable {
  ValueTask<(byte[] Data, IPEndPoint From)> ReceiveAsync(CancellationToken ct);
  ValueTask SendToAsync(byte[] data, IPEndPoint to, CancellationToken ct);
}
public sealed class ImpairmentProxy(IDatagramSocket sock, IEventSink sink, ProxyConfig initial) {
  public ProxyConfig Config { get; set; }     // volatile swap, applies to the next datagram
  public Task RunAsync(CancellationToken ct);
}
```
Also `UdpDatagramSocket(int port)` (bind `IPAddress.Any`, same Windows SIO_UDP_CONNRESET fix as spec 02).

## Logic
- Topology: sender → proxy `:P` → `Target` (receiver), one socket on `P`. A datagram whose source equals `Target` is REVERSE (ACK) and goes to the last-seen client. Anything else is FORWARD: remember the source as `client`, send to `Target`. No `Target` or no `client` ⇒ drop and emit one `PacketIgnored` (node proxy, note "no target" / "no client").
- `Plan` decision order, all via the supplied `rng`: 1) loss: `rng.NextDouble()*100 < LossPct` ⇒ empty list. 2) delay = `DelayMs + rng.Next(−J, J+1)`, clamp ≥ 0. 3) reorder (ReorderPct): add `Max(2*DelayMs, 60) + rng.Next(0, 40)` ms and flag. 4) corrupt (CorruptPct): copy the array, flip ONE random bit anywhere, flag. 5) duplicate (DuplicatePct): second `Delivery` with delay + `rng.Next(5, 30)`, flag.
- Sending: delay 0 ⇒ `await SendToAsync` inline (keeps order). Delay > 0 ⇒ a tracked `DelayedSendAsync` that awaits `Task.Delay`, sends, and catches/logs its own exceptions (never unobserved). On cancel wait up to 1 s for outstanding sends.
- Events (node `proxy`, `Dir` fwd|rev, `Seq`/`Type`/`HeaderHex` from `PacketCodec.TryPeek` on the ORIGINAL bytes): drop ⇒ `ProxyDropped`; each delivery ⇒ `ProxyForwarded` (note `delay=120ms`) plus `ProxyCorrupted` / `ProxyDuplicated` / `ProxyReordered` when flagged. Emit at decision time, not at send time.
- `rng = new Random(Seed ?? Environment.TickCount)`, used only from the single receive loop.

## Rules
- The proxy never reads past the 7-byte header and never changes a packet except the single bit flip.
- Percent 0–100, delay/jitter 0–10 000 ms (`Validate()` throws `ArgumentException`). Datagrams over 1 KB are dropped with an event.
- One bad datagram must never stop the loop: catch, emit `PacketIgnored` (note = error), continue.

## Tests (`tests/SRScope.Proxy.Tests`, references Protocol)
- Seeded statistics: 10 000 datagrams at `LossPct 30` ⇒ 27–33% dropped; 0 ⇒ none; 100 ⇒ all.
- Corruption: XOR popcount of original vs result = 1 and `TryDecode` fails; duplicate yields 2 deliveries; jittered delay never < 0.
- Routing with a fake `IDatagramSocket`: forward reaches the target, target reply reaches the client, no target ⇒ dropped + event.
- Live config swap (loss 0 → 100 mid-run) affects only subsequent datagrams.
- Integration over real loopback UDP: `SrSender` → proxy (Forward loss 20%, Reverse loss 20%) → `SrReceiver`, `TimeoutMs = 40` ⇒ SHA-256 equal.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔ (run 3× to prove seeded tests are stable).

## References
- UdpClient / sockets: https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient
- Linux netem (real-world analogue, reference only): https://man7.org/linux/man-pages/man8/tc-netem.8.html
- Selective Repeat ARQ: https://en.wikipedia.org/wiki/Selective_Repeat_ARQ
