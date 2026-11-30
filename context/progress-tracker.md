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
| 09 | 3 | Go-Back-N, metrics, compare | PASS | FAIL | NO |
| 10 | 3 | Package, CI, Docker, deploy, docs | PASS | FAIL | NO |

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

- Spec 09: Release build passed with warnings as errors; Node tests passed (6/6); GBN tests and benchmark passed in isolation. Full .NET suite remains red in this Windows environment: pre-existing concurrent JSONL test and SQLite test teardown file-lock failures; initial parallel run also timed out unrelated SR loss tests under contention. Compare panel screenshot and full clean .NET gate pending.
- Spec 10: Release build passed with warnings as errors; benchmark generator passed and wrote `docs/benchmark.md` (SR retransmissions below GBN across seeds 1–5); Node tests passed (6/6). Final full .NET run passed Proxy (8/8), with Protocol 49/50 and Dashboard 7/9 due temp-file SQLite/JSONL locks during Windows teardown. Docker build could not run because Docker is not installed. Smoke test is blocked by Windows Application Control preventing execution of the built dashboard DLL; Linux smoke and two-device Wi-Fi acceptance remain pending. Spec 10 is not complete and no version tag was created.
