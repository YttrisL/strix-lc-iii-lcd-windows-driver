#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

CLEAN=false

for arg in "$@"; do
  case "$arg" in
    --clean) CLEAN=true ;;
    *) echo "Unknown flag: $arg (valid: --clean)"; exit 1 ;;
  esac
done

if $CLEAN; then
  rm -rf "$ROOT/build/release"
fi

(cd "$ROOT" && cmake --preset release && cmake --build --preset release)
ln -sfn build/release/compile_commands.json "$ROOT/compile_commands.json"
echo "Daemon binary: build/release/strix-lcd-daemon"
