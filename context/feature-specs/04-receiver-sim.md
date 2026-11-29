# SPEC 04 — Selective-Repeat receiver + simulation harness · Day 1
Depends: 01–03 · Branch: `spec-04-receiver` · Gate: build ✔ + test ✔

## Goal
The receiver side of SR (buffering, selective ACKs, in-order delivery) and a deterministic simulator that proves sender + receiver survive loss, reorder, duplication and corruption.

## Scope
In: `IReceiverCore`, `SrReceiverCore`, `SrReceiver` driver, `ProtocolFactory.CreateReceiver`, test-only `SimLink`, `SimRunner`, `SimTransport`.
Out: CLI (05), GBN receiver (09).

## Architecture
```csharp
public sealed record RxResult(byte[]? Ack, IReadOnlyList<ReadOnlyMemory<byte>> Delivered, bool FinDelivered);
public interface IReceiverCore { RxResult OnDatagram(ReadOnlySpan<byte> raw, long nowMs); }
```
State: `Rn` (next expected seq), `buf[Space]` {bool has, byte[] payload, bool fin}, `W = WindowSize` (must equal the sender's).

## Logic (`SrReceiverCore.OnDatagram`)
1. Decode fails ⇒ emit `ChecksumFailed`; return no ACK (never ACK corrupt data).
2. Type is Ack ⇒ `PacketIgnored` (note "ack-on-receiver").
3. Emit `PacketReceived`. Let `d = Dist(Rn, seq)`.
4. `d < W` (inside receive window): already buffered ⇒ `DuplicateDiscarded`; else store a COPY of the payload (+fin flag) and emit `PacketBuffered`. ALWAYS return ACK(seq) and emit `AckSent`.
5. `d ≥ Space − W` (inside previous window `[Rn−W, Rn)`): already delivered, our ACK was lost ⇒ re-ACK(seq), emit `DuplicateDiscarded` (note "re-ack") + `AckSent`.
6. Otherwise `PacketIgnored` (note "outside window"), no ACK.
7. After step 4, while `buf[Rn].has`: add payload to `Delivered`, emit `PacketDelivered`, clear slot, if fin ⇒ `FinDelivered = true`, `Rn = Add(Rn,1)`. If `Rn` moved, emit one `WindowSlid` (window `Rn..Rn+W−1`).
8. First valid packet ⇒ `TransferStarted`; FIN delivered ⇒ `TransferCompleted`.
ACK = `PacketCodec.Encode(new Packet(PacketType.Ack, seq, ReadOnlyMemory<byte>.Empty))`.

## Driver
`SrReceiver(ITransport t, SrOptions o, IEventSink sink)` with `Task ReceiveAsync(Stream output, CancellationToken ct)`.
Loop: receive datagram (wait forever for the first valid one, then `IdleTimeoutMs` silence ⇒ emit `TransferFailed` + throw `TransferFailedException`); send ACK; write `Delivered` to `output` in order. After `FinDelivered`, keep serving datagrams until quiet for `2 × TimeoutMs` (re-ACKs a retransmitted FIN), flush, return.

## Simulator (tests project, `Sim/`)
- `SimLink(seed, lossPct, dupPct, reorderPct, corruptPct, delayMs)`: event queue on virtual time using `new Random(seed)`.
- `SimRunner.Run(data, options, link)`: advance virtual time to the next of {link delivery, sender deadline}; feed `SrSenderCore` / `SrReceiverCore`; return delivered bytes, event list, virtual elapsed ms. Instant, no `Task.Delay`.
- `SimTransport`: in-memory `ITransport` pair with the same impairments in real time (use `TimeoutMs = 30`) for driver tests.

## Rules
- Output order always equals input order. Payload copies only (datagram buffers may be reused).
- Do not ACK anything outside `[Rn−W, Rn+W)`.
- Sender and receiver must use the same `m` and `W`; mismatch is a config error (documented in CLI help, spec 05).

## Tests
- Core units: in-order delivery; out-of-order buffered then burst-delivered when the gap fills; duplicate inside window; re-ACK of delivered seq; outside-window ignored; corrupt ⇒ no ACK; wrap-around with m=3.
- Sim e2e, each asserts SHA-256(output) == SHA-256(input): 100 KB at 0% loss; 30% loss + 20% reorder + 10% dup + 5% corrupt with seeds 1, 2, 3; 50% ACK-only loss (receiver re-ACK path); m=3, W=4, 5×2^m packets; 1-byte and empty input.
- SR property: in the 30% loss run no seq is retransmitted after its `AckReceived` event (scan the events).
- Driver e2e over `SimTransport`: 20 KB at 20% loss completes in < 5 s.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔ (all three seeds green, run twice for stability).
- Every receiver-side `EventKind` is exercised by at least one test.

## References
- Selective Repeat ARQ (buffer out-of-order, ACK each packet): https://en.wikipedia.org/wiki/Selective_Repeat_ARQ
- Why window ≤ 2^(m−1): Kurose & Ross §3.4.4 "dilemma" figure (textbook PDF optional in `docs/references/`).
- Stopwatch / virtual time pattern: pass `nowMs` into cores, never read a clock inside them.
