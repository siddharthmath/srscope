# SPEC 08 — Dashboard UI: live packet visualiser · Day 2
Depends: 07 · Branch: `spec-08-ui` · Gate: build ✔ + dotnet test ✔ + node test ✔

## Goal
A single-page, no-build web UI that shows every packet, ACK, timer and window movement as it happens, with pause, step and replay, plus controls for the proxy and the demo.

## Scope
In: `wwwroot/` files, pure JS state and pacer modules with `node --test` tests, static-file/CSP test in C#.
Out: new backend routes.

## Files (plain ES modules, no npm, no frameworks)
```
wwwroot/index.html  css/app.css  lib/signalr.min.js (vendored, see References)
wwwroot/js/package.json   {"type":"module"}   // lets node:test import the modules
wwwroot/js/state.js  pacer.js  hub.js  ui.js  main.js  + state.test.js  pacer.test.js
```
`state.js` and `pacer.js` are pure (no DOM, no network).

## Layout (dark, one screen ≥ 1100 px, stacked below)
1. Top bar: connection dot, run name, `New run`, `Run demo`, speed (0.25×, 1×, 4×, Max), mode `Live | Paused | Step`, `Next ▶`, `Replay run`.
2. Lanes SENDER ⟷ PROXY ⟷ RECEIVER: each packet is a token travelling the lane: DATA blue `D3`, ACK green `A3`, FIN purple, dropped = red `✕` at the proxy, corrupted = orange flash, duplicate = ghost token, timer expiry = pulsing ring on the sender slot.
3. Window strips: sender slots (idle grey, sent blue, acked green, retransmitted amber) with `Sf`/`Sn` markers; receiver slots (expected grey, buffered purple, delivered green) with `Rn` marker. Strip length = `2^m` (max seq seen rounded up to a power of two, or `Note` hint).
4. Event log (last 500, filter by node/kind); click a row ⇒ Inspector.
5. Inspector: all fields, `HeaderHex` split into Type | Seq | Len | Checksum, payload preview hex + text, plus a plain sentence ("Receiver buffered seq 5; still waiting for 3").
6. Counters: sent, retransmitted, dropped, corrupted, acked, delivered, elapsed, efficiency = unique / (sent + retx).
7. Proxy panel: sliders (loss, delay, jitter, duplicate, reorder, corrupt) per direction, receiver `host:port`, `Apply` ⇒ `PUT /api/proxy`.

## Logic
- Boot: `GET /api/runs` ⇒ load current run events ⇒ subscribe to hub `event` / `run` / `proxy`. `withAutomaticReconnect`; on reconnect refetch `after=lastId` and dedupe by `id` (no gaps, no duplicates).
- `applyEvent(state, ev) → newState` is the ONLY place view state changes, so live, paused, step and replay share one reducer. States are immutable, so replay = index into history.
- Pacer: a LAN transfer finishes in microseconds, so events enter a queue and are released with a minimum gap `gapMs = 150 / speed` (Max = 0). Paused holds; Step releases exactly one per `Next`. Show "+37 queued".
- Rendering batched in `requestAnimationFrame`; token travel time = proxy `DelayMs` clamped 150–1200 ms, divided by speed.
- Security: build DOM with `createElement`/`textContent` only (payload text is untrusted); never `innerHTML` with event data; no inline scripts. Dashboard sets `Content-Security-Policy: default-src 'self'; connect-src 'self' ws: wss:; img-src 'self' data:` (middleware in `Program.cs`).

## Rules
- No build tools and no runtime CDN: download the SignalR client once from the pinned URL into `lib/` and commit it.
- Keyboard: Space pause/resume, → step, R replay. Colour is never the only signal (tokens carry text), controls have labels.
- Slot colours must match spec 03/04 event semantics exactly; document the mapping table at the top of `state.js`.

## Tests
- `state.test.js`: script send 0..3, lose 1, ACK 0/2/3, timer expiry, retransmit 1, ACK 1, deliveries ⇒ final sender window slid to 4, counters right, receiver slots delivered; mid-sequence buffered state visible; unknown kind ignored; repeated `id` is idempotent.
- `pacer.test.js`: order preserved, gap respected with fake timestamps, Step releases exactly one, Max drains instantly.
- C#: `GET /` ⇒ 200 containing `<title>SRScope`; `GET /js/state.js` ⇒ 200 `text/javascript`; CSP header present.
- Manual (browser MCP, not a gate): `dotnet run`, open `http://localhost:8080`, `Run demo` at 30% loss ⇒ screenshot shows a dropped `✕`, a retransmit and a window slide; save under `docs/screens/`.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔.
- `cd src/SRScope.Dashboard/wwwroot/js && node --test` ✔ (Node 20+).

## References
- SignalR JS client: https://learn.microsoft.com/en-us/aspnet/core/signalr/javascript-client
- Pinned vendor file: https://cdnjs.cloudflare.com/ajax/libs/microsoft-signalr/8.0.7/signalr.min.js
- node:test: https://nodejs.org/api/test.html
- CSP: https://developer.mozilla.org/en-US/docs/Web/HTTP/CSP
- Static files: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/static-files
