# AGENTS.md — SRScope (Selective-Repeat Packet Lab)

Real Selective-Repeat (and Go-Back-N) over UDP in C# / .NET 8, with a Linux web dashboard that shows every packet, ACK, timer and window movement live.
Read in order: this file → `context/progress-tracker.md` → the active spec in `context/feature-specs/`.

## Workflow (spec-driven, one spec at a time)
1. Read the active spec fully. The spec is the source of truth. If something is ambiguous, write the question under "Open" in the tracker and stop.
2. Tests first (from the spec's "Tests"), then implement until green.
3. Gate before finishing: `dotnet build -c Release -warnaserror` AND `dotnet test -c Release` (+ any extra gate in the spec). Never mark a spec done on red.
4. When unsure about an API or behaviour, open the spec's "References" links and verify. Do not guess from memory.
5. Update `context/progress-tracker.md`, commit on branch `spec-NN-name`.
6. Do NOT implement ideas outside the spec. Do not edit other specs.

## Build order
- Day 1: 01 codec · 02 abstractions+UDP · 03 sender · 04 receiver+simulator · 05 CLI apps
- Day 2: 06 impairment proxy · 07 dashboard backend · 08 dashboard UI
- Day 3: 09 Go-Back-N + compare · 10 package, CI, deploy

## Architecture
```
Sender app ──UDP──► Impairment proxy ──UDP──► Receiver app
    │ events (HTTP)        │ events (in-proc)        │ events (HTTP)
    └──────────────► Dashboard (ASP.NET Core + SQLite) ◄──────────────┘
                              │ SignalR (WebSocket)
                              ▼
                       Browser UI (Linux)
```
The proxy is a class library hosted inside the dashboard process.

```
SRScope.sln
src/SRScope.Protocol   codec, cores, drivers, sinks, UDP transport (no UI, no web)
src/SRScope.Proxy      impairment proxy library
src/SRScope.Sender     console app  → srscope-sender
src/SRScope.Receiver   console app  → srscope-receiver
src/SRScope.Dashboard  ASP.NET Core + wwwroot (plain JS)
tests/SRScope.Protocol.Tests · SRScope.Proxy.Tests · SRScope.Dashboard.Tests
```

## Invariants
1. Protocol logic lives in pure state machines (`*Core`): no sockets, Console, threads or clock inside. Time is a `long nowMs` argument.
2. Drivers (`SrSender`, `SrReceiver`) are thin async loops around the cores.
3. Every protocol action emits exactly one `ProtocolEvent`. Emitting must never throw or block the protocol.
4. The wire format is fixed by spec 01. Changing it needs a spec change.
5. All network/HTTP input is untrusted: validate sizes and ranges, never trust the Length field.
6. Allowed NuGet: xunit template packages, `Microsoft.Data.Sqlite`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.AspNetCore.SignalR.Client` (tests). No npm packages; the frontend is plain ES modules.

## Code standards
- C# 12, nullable on, warnings as errors, file-scoped namespaces, `sealed` by default, records for data.
- `ReadOnlySpan<byte>` in hot paths; async all the way with `CancellationToken`; no `async void`, no `.Result` / `.Wait()`.
- Name things after protocol terms: `Sf`, `Sn`, `Rn`, `SeqNo`, `Window`.
- Tests: xUnit, `Method_Condition_Expected`, deterministic (seeded `Random`, virtual time), no real sleeps over 200 ms, ephemeral ports only.
- Tools needed: .NET 8 SDK, Node 20+ (only for `node --test`), Docker (spec 10).
