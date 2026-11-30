# SRScope runbook

## Two-device Wi-Fi setup

1. On laptop A, run the dashboard and receiver. Keep the receiver listening on UDP 5000 and the dashboard on TCP 8080.
2. Allow inbound traffic through the host firewall:

   ```sh
   sudo ufw allow 8080/tcp
   sudo ufw allow 5001/udp
   sudo ufw allow 5000/udp
   ```

3. Copy laptop A's LAN IPv4 address from the receiver's `sender address` output.
4. On device B, run `srscope-sender --to <laptop-A-ip>:5001 --file payload.bin --dash http://<laptop-A-ip>:8080`.
5. Configure the proxy target as laptop A's receiver address and UDP 5000. Keep the mode and protocol options equal on both clients.
6. Compare the SHA-256 printed by each client and watch proxy drops, retransmissions, and window slides in the dashboard.

The dashboard requires `SRSCOPE_TOKEN` in Production whenever it binds to an address other than localhost. Pass the same token to clients with `--token` or the environment variable. Do not expose the dashboard to an untrusted network without a private token.

For Docker Compose, set `SRSCOPE_UID` and `SRSCOPE_GID` to the Linux account that owns the checkout before starting the service. Compose uses these IDs for the non-root container process so it can write the bind-mounted `./data` directory:

```sh
export SRSCOPE_UID="$(id -u)"
export SRSCOPE_GID="$(id -g)"
mkdir -p data
docker compose up --build -d
```

## Operations

- Health: `curl http://127.0.0.1:8080/healthz`.
- Docker logs: `docker compose logs -f dashboard`.
- Database backup: stop the dashboard cleanly, then copy `/data/srscope.db` (Compose: `data/srscope.db`).
- Release clients: run `bash scripts/publish.sh`; verify the archive with its adjacent `.sha256` file.

## Troubleshooting

- **No events:** check `--dash` / `SRSCOPE_DASH`, dashboard reachability, and the matching `--token` / `SRSCOPE_TOKEN`.
- **Sender timeouts:** confirm the proxy target host and UDP port, ensure the receiver is listening, and check firewall rules for UDP 5000 and 5001.
- **Windows UDP reset:** Windows may report an ICMP port-unreachable as a UDP socket reset when a peer is stopped or its port is closed. Start the receiver before the sender and confirm the port.
- **Dashboard won't start in Production:** set a non-empty `SRSCOPE_TOKEN` or bind only to localhost.
- **Container unhealthy:** inspect `docker compose logs dashboard` and confirm TCP 8080 is available.
