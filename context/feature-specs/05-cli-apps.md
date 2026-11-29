# SPEC 05 — Sender & Receiver CLI apps · Day 1
Depends: 01–04 · Branch: `spec-05-cli` · Gate: build ✔ + test ✔

## Goal
Two runnable console apps for two devices, `srscope-sender` and `srscope-receiver`, with readable output, event files and correct exit codes.

## Scope
In: `CliArgs` parser, `SenderApp`, `ReceiverApp`, two `Program.cs`, event wiring (console + jsonl), process-level tests.
Out: `--dash` / `--token` (spec 07), `--mode` (spec 09).

## Commands
```
srscope-receiver --listen 5000 [--out recv.bin] [--m 4] [--window 8] [--timeout-ms 1000]
                 [--idle-timeout-ms 30000] [--events rx.jsonl] [--quiet] [--no-color]
srscope-sender   --to 192.168.1.20:5001 (--msg "hello" | --file photo.jpg) [--m 4] [--window 8]
                 [--timeout-ms 1000] [--chunk 256] [--max-retries 10] [--events tx.jsonl] [--quiet] [--no-color]
```
- `--to` takes `host:port` (DNS or IP). `--help` on both. Unknown, missing or invalid option ⇒ message + usage, exit 2.
- Exit codes: 0 success · 1 transfer failed · 2 usage error · 130 Ctrl+C.
- Both ends print a final summary: bytes + SHA-256, so the two sides can be compared by eye.
- Receiver without `--out`: print the text if valid UTF-8, otherwise write `received.bin`.

## Implementation logic
- `CliArgs` (in `SRScope.Protocol/Cli`): hand-written parser for `--key value` and `--flag`, case-sensitive, duplicates are errors, `GetInt(name, default, min, max)`. No third-party packages.
- Testable entry points: `SenderApp.RunAsync(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken ct) : Task<int>` and `ReceiverApp.RunAsync(...)`. `Program.cs` stays tiny: wire `Console.Out/Error`, `CancelKeyPress` ⇒ cancel, return the exit code.
- Build `SrOptions` from args ⇒ `Validate()` ⇒ `ArgumentException` ⇒ exit 2 with the message.
- Sink = `CompositeEventSink(ConsoleEventSink unless --quiet, JsonLinesEventSink if --events)`.
- Sender: `UdpTransport(0, remote)`; `--file` opened read-only (`FileShare.Read`) or `--msg` as UTF-8 `MemoryStream`; dispose the transport in `finally`.
- Receiver: `UdpTransport(listenPort, null)`; print `listening on udp/5000` and every local IPv4 address (to type into the sender on the other device).
- Console line per event, fixed columns, optional ANSI colour (DATA blue, ACK green, loss/timer yellow, error red):
  `12:00:01.234  SND  PacketSent   seq=3  len=256  win=[2..9]  hdr=0100030100…`
- Write output to `<name>.part` then rename on success (no half-written files).

## Rules
- Apps contain no protocol logic: parse, wire, print, map exceptions to exit codes.
- Never print payload bytes except the 16-byte preview already in events. Limits: `--msg` ≤ 1 MB, `--file` ≤ 100 MB (else exit 2).
- Ports 1–65535 (`--listen 0` only in tests). Help text states that both sides need equal `--m`, `--window`, `--timeout-ms`.

## Tests (in `SRScope.Protocol.Tests`, which also references Sender and Receiver)
- `CliArgs`: parse ok, missing value, duplicate, out-of-range ⇒ errors.
- In-process loopback (free-port helper): `--msg "hello SRScope"` ⇒ receiver output equals the message, both exit 0. A 200 KB random file ⇒ SHA-256 equal.
- Receiver waiting with no sender: cancel via token ⇒ exit 130.
- Sender with nobody listening and `--timeout-ms 50 --max-retries 2` ⇒ exit 1 in < 2 s.
- `--window 9 --m 4` ⇒ exit 2 and stderr names `WindowSize`.
- `--events` file contains at least one `PacketSent` line that parses with `EventJson`.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔, `dotnet test -c Release` ✔.
- Manual check (log in tracker): two terminals, then two devices on the same Wi-Fi, a 1 MB file, equal SHA-256 on both sides. Open the port on Linux: `sudo ufw allow 5000/udp`.

## References
- Console.CancelKeyPress: https://learn.microsoft.com/en-us/dotnet/api/system.console.cancelkeypress
- UdpClient: https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient
