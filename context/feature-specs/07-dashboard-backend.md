# SPEC 07 — Dashboard backend: ingest, store, SignalR, proxy host, demo · Day 2
Depends: 01–06 · Branch: `spec-07-dashboard-api` · Gate: build ✔ + test ✔

## Goal
One ASP.NET Core 8 process that collects events from all nodes, stores them per run in SQLite, streams them live over SignalR, hosts the proxy, and can run a self-contained demo transfer.

## Scope
In: `src/SRScope.Dashboard` (web), `HttpEventSink` in Protocol, `--dash` / `--token` CLI flags, `tests/SRScope.Dashboard.Tests`.
Out: all UI (spec 08).

## Components
- `Program.cs`: minimal API + `public partial class Program {}` (for `WebApplicationFactory`).
- `RunStore` (Microsoft.Data.Sqlite): `runs(id INTEGER PK, name, started_at, mode)`, `events(id INTEGER PK AUTOINCREMENT, run_id, ts, node, kind, seq, json)`, `settings(key PK, value)`; `PRAGMA journal_mode=WAL`; index `events(run_id, id)`.
- `EventPipeline`: bounded `Channel<ProtocolEvent>` (10 000, `DropOldest`) ⇒ one background writer: batch ≤ 200 or 50 ms ⇒ one transaction ⇒ assign ids ⇒ `IHubContext<EventHub>` broadcast `event`.
- `EventHub : Hub` (server → client only: `event`, `run`, `proxy`).
- `ProxyHost : BackgroundService` runs `ImpairmentProxy` on `SRSCOPE_PROXY_PORT` (default 5001), its sink feeds the pipeline, config persisted in `settings`; off when `SRSCOPE_PROXY_ENABLED=false`.
- `DemoRunner`: in-process `SrSender` → proxy port → `SrReceiver` on 127.0.0.1 (ephemeral receiver port, proxy target set automatically) sending a sample text; events go straight to the pipeline.

## REST (JSON, camelCase) and hub `/hub`
| route | purpose |
|---|---|
| `POST /api/events` | `ProtocolEvent[]` (≤ 500 items, ≤ 256 KB) ⇒ 202; stamped with the current run |
| `POST /api/runs` | `{name?}` ⇒ new current run, broadcast `run`, prune to last 50 runs |
| `GET /api/runs`, `GET /api/runs/{id}/events?after=&limit=` | history / replay (limit ≤ 2000) |
| `GET`/`PUT /api/proxy` | read / update `ProxyConfig` (validated) ⇒ broadcast `proxy` |
| `POST /api/demo` | `{text?, lossPct?}` ⇒ start a demo run, return run id |
| `GET /healthz` | `{status:"ok", run, events}` |
Env: `ASPNETCORE_URLS` (default `http://0.0.0.0:8080`), `SRSCOPE_DB` (default `./data/srscope.db`), `SRSCOPE_TOKEN`.

## HttpEventSink (Protocol lib)
`HttpEventSink(Uri dashboard, string? token) : IEventSink, IAsyncDisposable`: bounded channel (10 000, `DropOldest`) ⇒ background batches (≤ 100 events or 100 ms) ⇒ `POST /api/events` with `X-Token`. Failure ⇒ drop the batch, warn once. `DisposeAsync` flushes for ≤ 2 s. `Emit` never blocks or throws. Both apps get `--dash http://host:8080 [--token T]` (env `SRSCOPE_DASH`, `SRSCOPE_TOKEN`), composed with console/jsonl sinks.

## Security rules
- `SRSCOPE_TOKEN` set ⇒ every POST/PUT needs header `X-Token` (constant-time compare via `CryptographicOperations.FixedTimeEquals`), else 401. GET and hub stay open (read-only LAN tool, never expose to the Internet).
- 400 on bad JSON or limits, 413 on oversized body. Clamp strings (`Note`, `Preview`) to 200 chars. `Node` ∈ {sender, receiver, proxy}. SQL only via parameters. Send `X-Content-Type-Options: nosniff`.

## Tests (`WebApplicationFactory`, temp DB file, proxy disabled)
- Ingest 3 events ⇒ GET returns them in order with ids; `after` paging works.
- A SignalR client (`Microsoft.AspNetCore.SignalR.Client`) receives a posted event in < 1 s.
- Token set: POST without/with wrong token ⇒ 401, correct ⇒ 202; GET works without it.
- 501 events ⇒ 400; 300 KB body ⇒ 413; bad `Node` ⇒ 400.
- New run changes the `run_id` of later events; pruning keeps 50 runs.
- `HttpEventSink` delivers 1 000 events to the test server; with the server down, 1 000 `Emit` calls take < 200 ms and the process still exits.
- `POST /api/demo {lossPct:20}` ⇒ within 10 s the run contains `TransferCompleted` from sender and receiver.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔.
- `dotnet run --project src/SRScope.Dashboard` starts and `curl localhost:8080/healthz` returns ok.

## References
- Minimal APIs: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis
- SignalR HubContext: https://learn.microsoft.com/en-us/aspnet/core/signalr/hubcontext
- SignalR .NET client: https://learn.microsoft.com/en-us/aspnet/core/signalr/dotnet-client
- Integration tests: https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests
- Microsoft.Data.Sqlite: https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/
- Channels: https://learn.microsoft.com/en-us/dotnet/core/extensions/channels
- Hosted services: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services
