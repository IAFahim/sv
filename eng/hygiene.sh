#!/usr/bin/env bash
set -uo pipefail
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
    printf '%s\n' "$hits" | head -20
  else
    echo "ok   $rule"
  fi
}

sources=$(git ls-files -- '*.cs')

report "no comments in C# (AGENTS.md)" \
  "$(printf '%s\n' "$sources" | xargs -r grep -nE '^\s*(//|/\*|\*/)|[;{}),]\s*(//|/\*)' 2>/dev/null)"

report "no fused multiply-add (AGENTS.md zero-FMA)" \
  "$(printf '%s\n' "$sources" | xargs -r grep -nE 'FusedMultiplyAdd|MultiplyAddEstimate|\bFma\.|\bmath\.mad\(' 2>/dev/null)"

report "no ~ on a System.Runtime.Intrinsics vector (issues 0534, 0535: Burst turns it into all bits set)" \
  "$(printf '%s\n' "$sources" | xargs -r grep -nE '~\s*\(?\s*Vector(64|128|256|512)?\s*[.<]' 2>/dev/null)"

vendored="packages/com.sv.unity.v4/Tests/Tl/Generator/Tl.Gen.Plain.dll"
report "no prebuilt binaries besides $vendored (eng/tl-plain-sync.sh)" \
  "$(git ls-files | grep -iE '\.(dll|so|dylib|exe|nupkg|pdb|a)$' | grep -vxF "$vendored")"

if [ $failed -ne 0 ]; then
  echo "hygiene: FAILED"
  exit 1
fi
echo "hygiene: all green"
