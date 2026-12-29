#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
export TL_UNITY_ROOT="$stage/tl"
package="$TL_UNITY_ROOT/com.tl.unity"
relative=Tests/Plain/Generator/Tl.Gen.Plain.dll
binary="$package/$relative"
mkdir -p "$stage/sv/eng" "$package/Tools~" "$(dirname "$binary")"
cp "$root/eng/tl-plain-sync.sh" "$root/eng/tl-package.sh" "$stage/sv/eng/"
cp "$root/packages/com.sv.unity.v4/Sv.Unity.V4.TlGenerator/Tl.Gen.Plain.dll" "$binary"
grep -E '^(sources|tl-kinds|Tl\.Gen\.Plain\.dll)=' "$root/eng/tl-plain.stamp" > "$package/Tools~/generators.stamp"
git -C "$TL_UNITY_ROOT" init -q
git -C "$TL_UNITY_ROOT" add -f -- com.tl.unity
git -C "$TL_UNITY_ROOT" -c user.name=fixture -c user.email=fixture@example.invalid commit -qm fixture

sha256sum() {
  if [ "${1:-}" = --binary ]; then shift; fi
  if [ "$#" -gt 0 ]; then printf '%s' $'\\'; fi
  command sha256sum --binary "$@"
}
export -f sha256sum
cd "$stage/sv"
bash eng/tl-plain-sync.sh sync
diff -u <(grep '^sha256=' "$root/eng/tl-plain.stamp") <(grep '^sha256=' eng/tl-plain.stamp)
bash eng/tl-plain-sync.sh check
dll=packages/com.sv.unity.v4/Sv.Unity.V4.TlGenerator/Tl.Gen.Plain.dll
printf x >> "$dll"
sed -i "s/^Tl\.Gen\.Plain\.dll=.*/Tl.Gen.Plain.dll=$(git hash-object --no-filters "$dll")/" eng/tl-plain.stamp
if bash eng/tl-plain-sync.sh check > "$stage/log" 2>&1 || ! grep -Fq 'differs from eng/tl-plain.stamp' "$stage/log"; then
  cat "$stage/log" >&2
  echo "expected SHA256 to reject a modified analyzer with an updated Git blob ID" >&2
  exit 1
fi
