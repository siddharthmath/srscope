#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"
for rid in linux-x64 win-x64; do
  for app in Sender Receiver; do
    project="src/SRScope.${app}"
    dotnet publish "$project" -c Release -r "$rid" --self-contained true \
      -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o "dist/$rid"
  done
  archive="dist/srscope-$rid.zip"
  if [[ "$rid" == win-x64 ]]; then
    (cd "dist/$rid" && zip -q -j "../srscope-$rid.zip" srscope-sender.exe srscope-receiver.exe)
  else
    (cd "dist/$rid" && zip -q -j "../srscope-$rid.zip" srscope-sender srscope-receiver)
  fi
  if command -v sha256sum >/dev/null 2>&1; then
    (cd dist && sha256sum "srscope-$rid.zip" > "srscope-$rid.zip.sha256")
  else
    (cd dist && shasum -a 256 "srscope-$rid.zip" > "srscope-$rid.zip.sha256")
  fi
done
