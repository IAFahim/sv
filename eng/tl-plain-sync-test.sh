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

reject() {
  local mode=$1 message=$2
  if bash eng/tl-plain-sync.sh "$mode" > "$stage/log" 2>&1 || ! grep -Fq "$message" "$stage/log"; then
    cat "$stage/log" >&2
    echo "expected $mode to reject $message" >&2
    exit 1
  fi
}

bash eng/tl-plain-sync.sh sync
flat=Tl.Unity.Generate.Plain/Tl.Gen.Plain.dll
mkdir -p "$(dirname "$package/$flat")"
mv "$binary" "$package/$flat"
git -C "$TL_UNITY_ROOT" add -f -A -- com.tl.unity
git -C "$TL_UNITY_ROOT" -c user.name=fixture -c user.email=fixture@example.invalid commit -qm flat
bash eng/tl-plain-sync.sh check
bash eng/tl-plain-sync.sh sync
grep -Fxq "from=com.tl.unity/$flat" eng/tl-plain.stamp
bash eng/tl-plain-sync.sh check
expected_package=$package
if command -v cygpath >/dev/null 2>&1; then
  expected_package=$(cygpath -m "$package")
fi
for gate in engine columns; do
  test "$(root="$stage/sv"; source eng/tl-package.sh; tl_probe "$gate")" = "$expected_package"
done

cp eng/tl-plain.stamp "$stage/accepted-stamp"
sed "s|^from=.*|from=com.tl.unity/$relative|" "$stage/accepted-stamp" > eng/tl-plain.stamp
reject check 'differs from the pinned checkout'
cp "$stage/accepted-stamp" eng/tl-plain.stamp
cp "$package/$flat" "$binary"
reject check 'ambiguous Tl.Gen.Plain.dll layout'
reject sync 'ambiguous Tl.Gen.Plain.dll layout'
mv "$binary" "$stage/duplicate.dll"
mkdir -p "$TL_UNITY_ROOT/unity/com.tl.unity"
reject check 'ambiguous tl package roots'
rmdir "$TL_UNITY_ROOT/unity/com.tl.unity"
mv "$package/$flat" "$stage/flat.dll"
reject check 'missing Tl.Gen.Plain.dll'
reject sync 'missing Tl.Gen.Plain.dll'
mv "$stage/flat.dll" "$package/$flat"
cmp "$stage/accepted-stamp" eng/tl-plain.stamp
cmp "$package/$flat" "$dll"

manifest="$package/Tools~/generators.stamp"
cp "$manifest" "$stage/manifest"
sed -E 's/^(sources|tl-kinds)=.*/\1=0000000000000000000000000000000000000000/' "$stage/manifest" > "$manifest"
reject check '0000000000000000000000000000000000000000'
cp "$stage/manifest" "$manifest"
printf '%s\n' 'sources=bad' >> "$manifest"
reject check 'invalid generator stamp'
cp "$stage/manifest" "$manifest"
printf 'x' >> "$package/$flat"
reject check 'invalid generator stamp'
