# SPEC 10 — Packaging, CI, Docker, production deploy, demo kit · Day 3
Depends: 01–09 · Branch: `spec-10-release` · Gate: build ✔ + test ✔ + node ✔ + docker build ✔ + smoke ✔

## Goal
Make the project installable by anyone in minutes: single-file endpoint binaries, a Docker image for dashboard + proxy, CI that proves it, a runbook and a demo script.

## Scope
In: publish script, Dockerfile, compose, GitHub Actions, smoke test, benchmark doc, README/runbook/demo docs, version tag.
Out: new features. Fix only what the gates reveal.

## Deliverables
```
scripts/publish.sh    sender+receiver single-file for linux-x64, win-x64 → dist/<rid>/ (+ zip + SHA-256)
scripts/smoke.sh      end-to-end check (below)        scripts/benchmark.sh   writes docs/benchmark.md
Dockerfile  docker-compose.yml  .dockerignore  .env.example  .github/workflows/ci.yml
README.md  docs/RUNBOOK.md  docs/DEMO.md  CHANGELOG.md
```

## Implementation logic
- Publish: `dotnet publish src/SRScope.Sender -c Release -r $RID --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist/$RID`; same for Receiver. `AssemblyName` = `srscope-sender` / `srscope-receiver`.
- Dockerfile (multi-stage): `mcr.microsoft.com/dotnet/sdk:8.0` build (copy csproj files first for layer cache, then `dotnet publish src/SRScope.Dashboard -c Release -o /out`); runtime `mcr.microsoft.com/dotnet/aspnet:8.0`, non-root `USER $APP_UID`; `ENV ASPNETCORE_URLS=http://0.0.0.0:8080 SRSCOPE_DB=/data/srscope.db SRSCOPE_PROXY_PORT=5001`; `VOLUME /data`; `HEALTHCHECK CMD ["dotnet","SRScope.Dashboard.dll","--healthcheck"]` (Program.cs handles the flag: GET localhost `/healthz`, exit 0/1).
- Compose: service `dashboard`, `network_mode: host` (Linux; the proxy sees real LAN source addresses, no NAT surprises), `restart: unless-stopped`, volume `./data:/data`, `SRSCOPE_TOKEN` from `.env`. Commented alternative `ports: ["8080:8080","5001:5001/udp"]` for non-Linux.
- CI: on push/PR ⇒ setup-dotnet 8, setup-node 20, `dotnet build -c Release -warnaserror`, `dotnet test -c Release`, `node --test` in `wwwroot/js`. On tag `v*` ⇒ publish script, upload artifacts, `docker build`.
- Smoke: start the dashboard (`SRSCOPE_PROXY_PORT=5001`), `PUT /api/proxy` target `127.0.0.1:5000` with 20% loss both ways, start `srscope-receiver --listen 5000 --out out.bin --dash …`, run `srscope-sender --to 127.0.0.1:5001 --file <300 KB random> --dash …`; assert both exit 0, `sha256sum` equal, summary has `retransmissions > 0` and `dropped > 0`. Run for `--mode sr` and `--mode gbn`. `trap` kills every child; ends with `SMOKE OK`.
- Hardening: when `ASPNETCORE_ENVIRONMENT=Production` and the bind address is not localhost, startup REFUSES to run without `SRSCOPE_TOKEN`. Single-line console logs. Graceful shutdown flushes the event channel and checkpoints SQLite WAL. Backup = copy `/data/srscope.db`.
- Docs: README (what/why, the architecture image, 5-command quick start, CLI tables, screenshots); RUNBOOK (firewall `sudo ufw allow 8080/tcp`, `5001/udp`, `5000/udp`; two-device Wi-Fi setup; troubleshooting: no events ⇒ URL/token, sender timeouts ⇒ proxy target/ports, Windows UDP reset); DEMO (5-minute script: clean transfer → 30% loss → ACK-only loss → corrupted packet → SR vs GBN compare).
- `benchmark.sh`: `dotnet test -c Release --filter Category=Benchmark --logger "console;verbosity=detailed"` and write the table to `docs/benchmark.md`.

## Rules
- No new features and no spec changes. Every README command must be copy-paste runnable; run each once yourself.
- Image < 250 MB. No secrets in image or repo (`.env` git-ignored, `.env.example` committed).
- Tag `v1.0.0` only after every gate passes on a clean clone.

## Tests / gates (run on a fresh clone)
`dotnet build -c Release -warnaserror` · `dotnet test -c Release` · `(cd src/SRScope.Dashboard/wwwroot/js && node --test)` · `docker build -t srscope .` · `scripts/smoke.sh` prints `SMOKE OK`.
Two-device acceptance (log in tracker): laptop A runs dashboard + receiver, device B runs the sender, a 1 MB file through the proxy at 25% loss ⇒ equal SHA-256, dashboard shows drops, retransmits and window slides live.

## Outcomes / Done when
- All gates green on a fresh clone; release zips and Docker image build reproducibly.
- `docs/benchmark.md` shows SR retransmissions below GBN; README and DEMO complete; tracker shows 01–10 ✔.

## References
- Single-file publish: https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview
- Containerize a .NET app: https://learn.microsoft.com/en-us/dotnet/core/docker/build-container
- Docker host networking: https://docs.docker.com/engine/network/drivers/host/
- dotnet test in GitHub Actions: https://learn.microsoft.com/en-us/dotnet/devops/dotnet-test-github-action
- ASP.NET Core images: https://hub.docker.com/_/microsoft-dotnet-aspnet
