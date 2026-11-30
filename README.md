# SRScope

SRScope is a live lab for Selective Repeat (SR) and Go-Back-N (GBN) over UDP. It exposes each packet, ACK, timeout, retransmission, and window movement in a browser dashboard. The dashboard hosts the impairment proxy and stores run history in SQLite.

![SRScope architecture](docs/architecture.svg)

## Quick start (Linux / macOS)

Requires the .NET 8 SDK. Run each command from the repository root.

```sh
dotnet build -c Release -warnaserror
dotnet run --project src/SRScope.Dashboard
```

In a second terminal, start a receiver:

```sh
dotnet run --project src/SRScope.Receiver -- --listen 5000 --out received.bin --dash http://127.0.0.1:8080
```

In a third terminal, send a message through the dashboard proxy:

```sh
dotnet run --project src/SRScope.Sender -- --to 127.0.0.1:5001 --msg "hello SRScope" --dash http://127.0.0.1:8080
```

Check dashboard health:

```sh
curl http://127.0.0.1:8080/healthz
```

That is the fifth quick start command.

Open <http://127.0.0.1:8080>. The dashboard starts with 0% proxy loss; configure loss from its proxy controls or use the demo controls.

![Dashboard demo](docs/screens/spec-08-demo.jpg)

## Install standalone clients

On Linux with `dotnet` and `zip` installed:

```sh
bash scripts/publish.sh
unzip -o dist/srscope-linux-x64.zip -d dist/clients
./dist/clients/srscope-receiver --listen 5000 --out received.bin
```

In another terminal:

```sh
./dist/clients/srscope-sender --to 127.0.0.1:5000 --msg "standalone transfer"
```

The publish script also creates the `win-x64` client archive and SHA-256 sidecars.

Verify the Linux archive checksum:

```sh
(cd dist && sha256sum -c srscope-linux-x64.zip.sha256)
```

## Docker dashboard

On Linux with Docker Compose:

```sh
cp .env.example .env
```

Set a private token in `.env`, then prepare the bind-mounted database directory with your Linux user and start the service:

```sh
export SRSCOPE_UID="$(id -u)"
export SRSCOPE_GID="$(id -g)"
mkdir -p data
docker compose up --build -d
curl http://127.0.0.1:8080/healthz
docker compose logs -f dashboard
```

Compose runs as that non-root UID/GID so it can write to `./data`. The dashboard listens on TCP 8080 and proxy on UDP 5001. Compose uses host networking on Linux so it can observe real LAN source addresses. Back up the database by copying `data/srscope.db` while the dashboard is stopped.

## CLI options

Sender options:

| Option | Default | Meaning |
|---|---:|---|
| `--to host:port` | required | UDP destination (usually the proxy) |
| `--msg text` / `--file path` | required, exactly one | Data to transfer |
| `--mode sr\|gbn` | `sr` | Protocol mode |
| `--m bits` | `4` | Sequence number width |
| `--window count` | `8` | Sender window size |
| `--timeout-ms ms` | `1000` | Retransmission timeout |
| `--chunk bytes` | `256` | Payload bytes per packet |
| `--max-retries count` | `10` | Retry limit |
| `--dash URL` | unset | Dashboard event endpoint |
| `--token value` | unset | Dashboard `X-Token` |
| `--events path` | unset | JSON Lines event output |
| `--quiet` | off | Suppress event lines on stdout |

Receiver options:

| Option | Default | Meaning |
|---|---:|---|
| `--listen port` | required | UDP port to bind |
| `--out path` | unset | Write received bytes to a file |
| `--mode sr\|gbn` | `sr` | Must match sender |
| `--m bits`, `--window count`, `--timeout-ms ms` | `4`, `8`, `1000` | Must match sender |
| `--idle-timeout-ms ms` | `30000` | Stop waiting after inactivity |
| `--dash URL`, `--token value` | unset | Dashboard event endpoint and token |
| `--events path`, `--quiet` | unset, off | JSON Lines output; suppress event lines |

Set `SRSCOPE_DASH` and `SRSCOPE_TOKEN` to provide dashboard settings through the environment. See the [runbook](docs/RUNBOOK.md) and [demo script](docs/DEMO.md).

## Development gates

```sh
dotnet build -c Release -warnaserror
dotnet test -c Release
(cd src/SRScope.Dashboard/wwwroot/js && node --test)
docker build -t srscope .
scripts/smoke.sh
```

The deterministic performance comparison is generated with `bash scripts/benchmark.sh` and saved to `docs/benchmark.md`.
