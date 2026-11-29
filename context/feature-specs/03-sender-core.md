# SPEC 03 — Selective-Repeat sender (core + driver) · Day 1
Depends: 01, 02 · Branch: `spec-03-sender` · Gate: build ✔ + test ✔

## Goal
The sender side of SR as a deterministic state machine, plus a thin async driver that sends a `Stream` reliably.

## Scope
In: `ISenderCore`, `SrSenderCore`, `ChunkReader`, `ProtocolFactory` (SR only), `SrSender` driver, sender events.
Out: receiver (04), CLI (05), GBN (09 adds `GbnSenderCore` behind the same interface).

## Architecture
```csharp
public interface ISenderCore {
  IReadOnlyList<byte[]> Pump(long nowMs);                    // new packets that fit in the window now
  void OnDatagram(ReadOnlySpan<byte> raw, long nowMs);        // ACK from the wire; garbage is safe
  IReadOnlyList<byte[]> OnTimers(long nowMs);                 // retransmissions due at nowMs
  long? NextDeadlineMs { get; }                               // earliest timer, null if none
  bool Done { get; }                                          // last chunk sent as FIN and everything acked
}
```
`SrSenderCore(SrOptions o, IEventSink sink, ChunkReader chunks)`. `ChunkReader` reads `ChunkSize` bytes from a Stream with one chunk of lookahead so the final chunk is sent as `Fin` (empty stream ⇒ one empty `Fin`). `ProtocolFactory.CreateSender(o, sink, chunks)` returns the SR core (throws `NotSupportedException` for GBN until spec 09).

## State
`Sf` first unacked seq · `Sn` next seq · `slots[Space]` {byte[] wire, long deadline, int retries, bool acked} · `inFlight = Dist(Sf, Sn)`.

## Logic
1. `Pump`: while `inFlight < WindowSize` and a chunk exists: seq=Sn; encode (Data, or Fin if last); store slot; deadline = now+TimeoutMs; `Sn = Add(Sn,1)`; emit `PacketSent` (Seq, Type, Length, Retry 0, HeaderHex, Preview, window `Sf..Sf+W−1`).
2. `OnDatagram`: decode fails or Type ≠ Ack ⇒ `AckIgnored` (note "corrupt"/"not-ack"). `Dist(Sf,seq) ≥ inFlight` ⇒ `AckIgnored` ("outside window"). Slot already acked ⇒ `AckIgnored` ("duplicate"). Else `acked = true`, emit `AckReceived`.
3. After marking: `while inFlight > 0 && slots[Sf].acked` clear slot, `Sf = Add(Sf,1)`. If `Sf` moved emit one `WindowSlid` (WindowStart=Sf, WindowEnd=Sf+W−1).
4. `OnTimers`: for each unacked in-flight slot with `deadline <= now`: `retries++`; `retries > MaxRetries` ⇒ emit `TransferFailed`, throw `TransferFailedException`; else `deadline = now+Timeout`, emit `TimerExpired` then `PacketRetransmitted` (Retry=n), return its wire bytes. Retransmit ONLY that packet.
5. `NextDeadlineMs` = min deadline over unacked in-flight slots. `Done` = chunks exhausted && `inFlight == 0`.
6. First `Pump` emits `TransferStarted` (Mode "SR"); the first time `Done` becomes true emit `TransferCompleted`.

## Driver
`SrSender(ITransport t, SrOptions o, IEventSink sink)` with `Task SendAsync(Stream data, CancellationToken ct)`. Calls `o.Validate()` first. Single task, no locks:
`sw = Stopwatch.StartNew(); rx = t.ReceiveAsync(ct).AsTask();` loop: send `Pump`; break if `Done`; `wait = max(0, NextDeadline − now)`; `await Task.WhenAny(rx, Task.Delay(wait, delayCts.Token))`; cancel `delayCts`; if `rx` finished ⇒ `OnDatagram(await rx)` and start the next `rx`; send `OnTimers`.

## Rules
- The core is synchronous: no `Task`, no clock, no sockets, no allocation beyond wire arrays and events.
- An acked packet is never resent. Window ≤ 2^(m−1) is enforced by `Validate()`.
- `OnDatagram` never throws on garbage, empty or oversized input.

## Tests (core driven by hand with virtual time, no sleeps)
- First `Pump` sends exactly W packets; ACK of seq 1 (not Sf) marks it but the window does not slide; ACK of Sf slides over 0..1 in one `WindowSlid`.
- No ACK ⇒ at +Timeout only that seq retransmits, retry count increments, acked packets are never resent.
- Duplicate, out-of-window and corrupt ACKs ⇒ `AckIgnored` only, no state change.
- Wrap-around: m=3, 40 chunks acked in order ⇒ seqs reused, `Done` true.
- `MaxRetries` exceeded ⇒ `TransferFailedException` + `TransferFailed` event.
- Empty stream ⇒ a single `Fin`; last chunk is always `Fin`; one-chunk stream ⇒ `Fin` only.
- Driver smoke: fake `ITransport` that ACKs everything; 10 KB completes in < 1 s.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔.
- Every sender-side `EventKind` in this spec is emitted by at least one test.

## References
- Selective Repeat ARQ: https://en.wikipedia.org/wiki/Selective_Repeat_ARQ
- Kurose & Ross, "Computer Networking", §3.4.4 (SR sender events). Optional: put the textbook PDF in `docs/references/`.
- Task.WhenAny: https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.whenany
