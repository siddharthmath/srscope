#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"
tmp="$(mktemp -d)"
children=()
cleanup() {
  for pid in "${children[@]}"; do kill "$pid" 2>/dev/null || true; done
  for pid in "${children[@]}"; do wait "$pid" 2>/dev/null || true; done
  rm -rf "$tmp"
}
trap cleanup EXIT INT TERM

dotnet build src/SRScope.Dashboard -c Release >/dev/null
SRSCOPE_DB="$tmp/srscope.db" SRSCOPE_PROXY_PORT=5001 ASPNETCORE_URLS=http://127.0.0.1:8080 \
  dotnet src/SRScope.Dashboard/bin/Release/net8.0/SRScope.Dashboard.dll >"$tmp/dashboard.log" 2>&1 &
children+=("$!")
for _ in $(seq 1 50); do
  if curl -fsS http://127.0.0.1:8080/healthz >/dev/null 2>&1; then break; fi
  sleep .2
done
curl -fsS http://127.0.0.1:8080/healthz >/dev/null || { cat "$tmp/dashboard.log"; exit 1; }
curl -fsS -X PUT http://127.0.0.1:8080/api/proxy -H 'Content-Type: application/json' \
  -d '{"targetHost":"127.0.0.1","targetPort":5000,"forward":{"lossPct":20},"reverse":{"lossPct":20},"seed":123}' >/dev/null
head -c 300000 /dev/urandom > "$tmp/input.bin"

for mode in sr gbn; do
  run_id="$(curl -fsS -X POST http://127.0.0.1:8080/api/runs -H 'Content-Type: application/json' -d "{\"name\":\"Smoke $mode\"}" | sed -E 's/.*"id":([0-9]+).*/\1/')"
  [[ "$run_id" =~ ^[0-9]+$ ]]
  port=5000
  dotnet run --no-build -c Release --project src/SRScope.Receiver -- --listen "$port" --out "$tmp/out-$mode.bin" --mode "$mode" --idle-timeout-ms 30000 --dash http://127.0.0.1:8080 --quiet >"$tmp/receiver-$mode.log" 2>&1 &
  receiver_pid=$!; children+=("$receiver_pid")
  sleep .2
  set +e
  dotnet run --no-build -c Release --project src/SRScope.Sender -- --to 127.0.0.1:5001 --file "$tmp/input.bin" --mode "$mode" --timeout-ms 300 --max-retries 100 --dash http://127.0.0.1:8080 --quiet >"$tmp/sender-$mode.log" 2>&1
  sender_status=$?
  wait "$receiver_pid"; receiver_status=$?
  set -e
  if [[ $sender_status -ne 0 || $receiver_status -ne 0 ]]; then cat "$tmp/sender-$mode.log" "$tmp/receiver-$mode.log"; exit 1; fi
  cmp -s "$tmp/input.bin" "$tmp/out-$mode.bin"
  if command -v sha256sum >/dev/null 2>&1; then
    [[ "$(sha256sum "$tmp/input.bin" | cut -d' ' -f1)" == "$(sha256sum "$tmp/out-$mode.bin" | cut -d' ' -f1)" ]]
  fi
  for _ in $(seq 1 50); do
    summary="$(curl -fsS "http://127.0.0.1:8080/api/runs/$run_id/summary" 2>/dev/null || true)"
    [[ "$summary" == *'"retransmissions":'* && "$summary" == *'"dropped":'* ]] && break
    sleep .2
  done
  grep -Eq '"retransmissions":[1-9][0-9]*' <<<"$summary" || { echo "No retransmissions in $mode smoke run: $summary"; exit 1; }
  grep -Eq '"dropped":[1-9][0-9]*' <<<"$summary" || { echo "No drops in $mode smoke run: $summary"; exit 1; }
done
echo 'SMOKE OK'
