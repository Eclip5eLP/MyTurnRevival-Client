#!/usr/bin/env bash
# Pack the read-only game data a regional node needs (the battle engine reads the config tables).
# Run on the machine that has the repo and build/extracted (Git Bash is fine):
#   server-rs/scripts/pack-node-data.sh [output.tar.gz]
# Then pass the file to setup-node.sh on the VPS:  --data node-data.tar.gz
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
OUT="${1:-$ROOT/build/node-data.tar.gz}"
CFG="build/extracted/2.1/cfg/TextAsset"

cd "$ROOT"
[ -d "$CFG" ]              || { echo "missing $CFG (run the asset extraction first)" >&2; exit 1; }
[ -d content/cfg_patches ] || { echo "missing content/cfg_patches" >&2; exit 1; }
[ -f config.json ]         || { echo "missing config.json" >&2; exit 1; }

# Stage the same layout the server finds from MT_REPO_ROOT: config.json + content/ + build/extracted/...
STAGE="$(mktemp -d)"; trap 'rm -rf "$STAGE"' EXIT
mkdir -p "$STAGE/content" "$STAGE/$(dirname "$CFG")"
cp config.json server-rs/economy.json "$STAGE/"
cp -r content/cfg_patches content/lang "$STAGE/content/"
cp -r "$CFG" "$STAGE/$CFG"

mkdir -p "$(dirname "$OUT")"
OUT="$(cd "$(dirname "$OUT")" && pwd)/$(basename "$OUT")"
# cd + bare file name: GNU tar on Windows reads "C:\..." as a remote host
(cd "$(dirname "$OUT")" && tar czf "$(basename "$OUT")" -C "$STAGE" .)
echo "wrote $OUT ($(du -h "$OUT" | cut -f1))"
