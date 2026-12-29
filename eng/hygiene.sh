#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
failed=0

report() {
  local rule=$1
  local hits=$2
  if [ -n "$hits" ]; then
    failed=1
    echo "FAIL $rule:"
    head -20 <<< "$hits"
  else
    echo "ok   $rule"
  fi
}

scan() {
  local rule=$1 pattern=$2 hits status
  hits=$(git grep -nE -e "$pattern" -- '*.cs') || {
    status=$?
    if [ "$status" -ne 1 ]; then
      echo "Cannot check $rule (git grep exited $status)" >&2
      exit "$status"
    fi
  }
  report "$rule" "$hits"
}

scan "no comments in C# (AGENTS.md)" \
  '^\s*(//|/\*|\*/)|[;{}),]\s*(//|/\*)'

scan "no fused multiply-add (AGENTS.md zero-FMA)" \
  'FusedMultiplyAdd|MultiplyAddEstimate|\bFma\.|\bmath\.mad\('

scan "no ~ on a System.Runtime.Intrinsics vector (issues 0534, 0535: Burst turns it into all bits set)" \
  '~\s*\(?\s*Vector(64|128|256|512)?\s*[.<]'

vendored="packages/com.sv.unity.v4/Sv.Unity.V4.TlGenerator/Tl.Gen.Plain.dll"
binaries=$(git ls-files -- ':(icase)*.dll' ':(icase)*.so' ':(icase)*.dylib' \
  ':(icase)*.exe' ':(icase)*.nupkg' ':(icase)*.pdb' ':(icase)*.a' ":(exclude,literal)$vendored")
report "no prebuilt binaries besides $vendored (eng/tl-plain-sync.sh)" "$binaries"

if [ $failed -ne 0 ]; then
  echo "hygiene: FAILED"
  exit 1
fi
echo "hygiene: all green"
