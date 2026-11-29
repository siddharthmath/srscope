# SPEC 09 — Go-Back-N mode, metrics, SR-vs-GBN comparison · Day 3
Depends: 01–08 · Branch: `spec-09-compare` · Gate: build ✔ + test ✔ + node test ✔

## Goal
Prove SR's value: run the same transfer under the same network damage with Go-Back-N and with Selective Repeat, and show the difference in retransmissions and time, in tests and on the dashboard.

## Scope
In: `GbnSenderCore`, `GbnReceiverCore`, `ProtocolFactory` GBN cases, `--mode` flag, run summary + compare API, Compare panel, benchmark tests.
Out: wire-format changes (none), congestion control.

## GBN semantics (same packet format; in GBN mode an ACK is CUMULATIVE)
Sender `GbnSenderCore : ISenderCore`: state `Sf`, `Sn`; window ≤ 2^m−1; ONE timer for the oldest unacked packet (`Sf`).
1. `Pump`: send while `Dist(Sf,Sn) < W`; the timer starts when `Sf`'s packet is sent.
2. `OnDatagram` ACK k: `Dist(Sf,k) < inFlight` ⇒ `AckReceived`, `Sf = k+1`, `WindowSlid`, restart timer if still in flight. Otherwise `AckIgnored`.
3. `OnTimers`: deadline passed ⇒ `TimerExpired`, resend ALL packets in `[Sf,Sn)` (each a `PacketRetransmitted`), `retries++` (per `Sf`; `> MaxRetries` ⇒ fail as in SR), restart timer.
Receiver `GbnReceiverCore : IReceiverCore`: state `Rn`, `delivered` count.
1. Corrupt ⇒ `ChecksumFailed`, no ACK. 2. `seq == Rn` ⇒ deliver (`PacketDelivered`), `Rn++`, ACK(seq) (`AckSent`), `WindowSlid`. 3. Anything else ⇒ `PacketIgnored` (note "out-of-order discarded"); if something was delivered re-ACK `Rn−1`, else send nothing.
FIN and the 2×Timeout linger work as in SR (a retransmitted FIN is `Rn−1`, so it is re-ACKed).
All events carry `Mode = "GBN"` (SR cores set `"SR"`).

## Wiring
- `ProtocolFactory.CreateSender/CreateReceiver` switch on `o.Mode`. CLI `--mode sr|gbn` (default `sr`) on both apps; the first console line prints `mode=GBN m=4 window=8`. A mode mismatch between peers is an operator error.
- `SrOptions.Validate()` already enforces the per-mode window limit.

## Metrics and compare
- No new event kinds. `GET /api/runs/{id}/summary` computed in SQL: `mode`, `dataSent` (PacketSent), `retransmissions` (PacketRetransmitted), `acksReceived`, `dropped`, `corrupted`, `durationMs` (sender `TransferStarted`→`TransferCompleted` timestamps), `bytes` (sum of receiver `PacketDelivered` lengths), `goodputKBps`, `efficiency = uniquePackets / (dataSent + retransmissions)`.
- `GET /api/compare?a={id}&b={id}` ⇒ both summaries + `retxSavedPct`.
- `POST /api/demo/compare {lossPct, seed}` runs GBN then SR back-to-back with the SAME proxy seed and rules (enforced server-side) and returns the two run ids.
- UI: `compare.js` with pure `buildComparison(a, b)` (+ `compare.test.js`): table, two bars (retransmissions, duration), winner highlighted, a `Run both` button.

## Rules
- Comparisons always use identical seed, rules, data and window; otherwise the numbers are meaningless.
- GBN must still deliver byte-identical, in-order output under every impairment.
- SR cores change only by the `Mode` label; specs 03/04 tests stay green untouched.
- Tag the benchmark test `[Trait("Category","Benchmark")]` (spec 10 collects its output).

## Tests
- GBN core units: cumulative slide; timer resends the whole window; out-of-order discarded; re-ACK; wrap-around with m=3 (window ≤ 7); no ACK before the first in-order delivery.
- Sim e2e (virtual time, fixed seeds): 100 KB at 0%, 10% and 30% loss ⇒ SHA-256 equal for both modes.
- Benchmark: 30% loss, 200 packets, seeds 1–5 ⇒ `retx(GBN) > retx(SR)` for EVERY seed and mean `duration(SR) ≤ mean duration(GBN)`; print a markdown table to the test output.
- Summary API from seeded events returns exact counts; compare API `retxSavedPct` matches a hand calculation; `/api/demo/compare` ⇒ two completed runs.
- `node --test`: `buildComparison` winner and percentages, divide-by-zero safe.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔, `node --test` (in `wwwroot/js`) ✔.
- Screenshot of the Compare panel at 30% loss with SR retransmissions clearly below GBN saved in `docs/screens/`; tracker updated.

## References
- Go-Back-N ARQ: https://en.wikipedia.org/wiki/Go-Back-N_ARQ
- Selective Repeat ARQ: https://en.wikipedia.org/wiki/Selective_Repeat_ARQ
- Kurose & Ross §3.4.3–3.4.4 (GBN and SR state machines).
- SQLite aggregate functions: https://www.sqlite.org/lang_aggfunc.html
