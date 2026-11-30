# Progress Tracker

Keep this file short. Update after every spec.

## Status
| # | Day | Spec | Build | Tests | Done |
|---|-----|------|-------|-------|------|
| 01 | 1 | Solution, packet codec, checksum | ✔ | ✔ | ✔ |
| 02 | 1 | Options, events, sinks, UDP transport | ✔ | ✔ | ✔ |
| 03 | 1 | SR sender core + driver | ✔ | ✔ | ✔ |
| 04 | 1 | SR receiver core + simulator | ✔ | ✔ | ✔ |
| 05 | 1 | Sender and Receiver CLI apps | ✔ | ✔ | ✔ |
| 06 | 2 | Impairment proxy | ✔ | ✔ | ✔ |
| 07 | 2 | Dashboard backend (ingest, SignalR, SQLite, demo) | ✔ | ✔ | ✔ |
| 08 | 2 | Dashboard UI | ✔ | ✔ | ✔ |
| 09 | 3 | Go-Back-N, metrics, compare | ✔ | ✔ | ✔ |
| 10 | 3 | Package, CI, Docker, deploy, docs | ✔ | ✔ | NO |

## Open questions
- None

## Decisions
- UDP port defaults: receiver 5000, proxy 5001, dashboard HTTP 8080.
- Proxy runs inside the dashboard process.

## Manual verification log
- (add two-device test results and screenshots here)
- Spec 04: solution build and test gates passed; tests passed twice (37/37 each), including simulator seeds 1–3 and the SimTransport driver transfer.
- Spec 05: Release build passed with warnings as errors; all 44 tests passed, including CLI loopback transfers, cancellation, retries, validation, and event JSONL. Two-device Wi-Fi and 1 MB manual check pending.
- Spec 06: serial Release build passed with warnings as errors; all 52 tests passed three consecutive times, including seeded impairment statistics, fake-socket routing/config swap, and loopback UDP transfer through 20% forward/reverse loss.
- Spec 07: Release build passed with warnings as errors; all 60 tests passed on the final run (44 Protocol, 8 Proxy, 8 Dashboard), including HTTP ingest/history, SignalR broadcast, auth and request limits, 1,000-event HTTP sink delivery, run pruning, and demo transfer at 20% loss. Manual `/healthz` check returned `{"status":"ok","run":1,"events":0}`.
- Spec 08: Release build passed with warnings as errors; all 61 .NET tests passed; Node tests passed. Browser check at 30% demo loss showed drops, retransmissions, and a completed transfer; screenshot saved to `docs/screens/spec-08-demo.jpg`.

- Spec 09: Linux Release build passed with warnings as errors; full .NET suite passed (Protocol 53/53, Proxy 8/8, Dashboard 11/11); `node --test` passed. GBN cumulative ACK, whole-window timeout, wraparound, discard/re-ACK, and SR/GBN impairment simulations are covered. Benchmark passed for seeds 1–5. Compare API and 30% loss UI flow verified; screenshot saved to `docs/screens/spec-09-compare.jpg`.
- Spec 10 Linux verification: Release build passed with warnings as errors; .NET tests passed (Protocol 53/53, Proxy 8/8, Dashboard 12/12); Node tests passed (3/3). `scripts/smoke.sh` passed for SR and GBN at 20% bidirectional loss with matching file hashes and nonzero retransmissions/drops. `scripts/benchmark.sh` regenerated `docs/benchmark.md`; SR retransmissions were lower for seeds 1–5. `scripts/publish.sh` produced Linux x64 and Windows x64 single-file archives and SHA-256 files; both archive checksums passed and the Linux standalone clients completed a matching-hash UDP transfer. Docker build passed; image size is 202,201,065 bytes. Docker Compose ran as the checkout UID/GID and `/healthz` returned `ok`. Two-device Wi-Fi acceptance remains pending; Spec 10 is not marked done and no version tag was created.
