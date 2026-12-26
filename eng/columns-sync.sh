#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
case "${1:-}" in
  sync) mode="" ;;
  check) mode=--check ;;
  *) echo "usage: eng/columns-sync.sh sync|check [packages/com.sv.columns]" >&2; exit 2 ;;
esac
exec bash "$root/tools/sync-unity.sh" "$mode" columns "${2:-}"
