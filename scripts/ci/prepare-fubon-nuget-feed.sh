#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
DEST="${ROOT}/packages/nuget"
NUPKG="${DEST}/FubonNeo.2.5.0.nupkg"
URL="https://www.fbs.com.tw/TradeAPI_SDK/fubon_binary/FubonNeo.2.5.0.nupkg.zip"

mkdir -p "${DEST}"
if [[ -f "${NUPKG}" ]]; then
  exit 0
fi

attempt=1
max_attempts=5
while [[ "${attempt}" -le "${max_attempts}" ]]; do
  if curl -fsSL --connect-timeout 30 --max-time 180 -o /tmp/FubonNeo.zip "${URL}"; then
    unzip -j /tmp/FubonNeo.zip -d "${DEST}"
    rm -f /tmp/FubonNeo.zip
    exit 0
  fi
  echo "Fubon Neo SDK download attempt ${attempt}/${max_attempts} failed; retrying..." >&2
  sleep $((attempt * 15))
  attempt=$((attempt + 1))
done

echo "Failed to download Fubon Neo SDK after ${max_attempts} attempts." >&2
exit 1