#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
source "$root/eng/tl-package.sh"
checkout="${TL_UNITY_ROOT:-${TL_ROOT:-$root/../tl}}"
relative=Tests/Plain/Generator/Tl.Gen.Plain.dll
dll="$root/packages/com.sv.unity.v4/Sv.Unity.V4.TlGenerator/Tl.Gen.Plain.dll"
stamp="$root/eng/tl-plain.stamp"

binary_sha256() {
  sha256sum --binary < "$1" | cut -d' ' -f1
}

validate() {
  local manifest=$1 binary=$2
  [ -s "$binary" ] && [ -s "$manifest" ] || { echo "missing $binary or $manifest" >&2; exit 1; }
  [ "$(grep -Ec '^(sources|tl-kinds)=[a-f0-9]{40}$' "$manifest")" = 1 ] &&
    [ "$(sed -n 's/^Tl\.Gen\.Plain\.dll=//p' "$manifest")" = "$(git hash-object --no-filters "$binary")" ] ||
    { echo "invalid generator stamp $manifest for $binary" >&2; exit 1; }
}

case "${1:-check}" in
  sync)
    checkout=$(cd "$checkout" && pwd)
    package=$(tl_package_path "$checkout")
    manifest="$package/Tools~/generators.stamp"
    binary="$package/$relative"
    validate "$manifest" "$binary"
    prefix=$(git -C "$checkout" rev-parse --show-prefix)
    [ -z "$prefix" ] || { echo "expected tl repository root at $checkout" >&2; exit 1; }
    commit=$(git -C "$checkout" rev-parse HEAD)
    if [ -d "$checkout/unity/com.tl.unity" ]; then
      bash "$checkout/tools/sync-unity.sh" --check
    fi
    changes=$(git -C "$checkout" status --porcelain -- "${package#"$checkout/"}" src/Tl.Gen.CSharp)
    [ -z "$changes" ] ||
      { echo "commit tl package and generator changes before pinning" >&2; exit 1; }
    git -C "$checkout" ls-files --error-unmatch -- "${binary#"$checkout/"}" "${manifest#"$checkout/"}" >/dev/null
    temp=$(mktemp)
    trap 'rm -f "$temp"' EXIT
    printf 'from=%s/%s\n' "${package#"$checkout/"}" "$relative" > "$temp"
    grep -E '^(sources|tl-kinds|Tl\.Gen\.Plain\.dll)=' "$manifest" >> "$temp"
    printf 'sha256=%s\n' "$(binary_sha256 "$binary")" >> "$temp"
    if [ -d "$checkout/unity/com.tl.unity" ]; then
      echo "tl=$commit" >> "$temp"
    else
      echo "tl.unity=$commit" >> "$temp"
    fi
    mkdir -p "$(dirname "$dll")"
    cmp -s "$binary" "$dll" || cp "$binary" "$dll"
    cmp -s "$temp" "$stamp" || cp "$temp" "$stamp"
    echo "Tl.Gen.Plain.dll synced from $checkout at $commit"
    ;;
  check)
    validate "$stamp" "$dll"
    [ "$(sed -n 's/^sha256=//p' "$stamp")" = "$(binary_sha256 "$dll")" ] ||
      { echo "Tl.Gen.Plain.dll differs from eng/tl-plain.stamp" >&2; exit 1; }
    if grep -Eq '^tl=[a-f0-9]{40}$' "$stamp"; then
      prefix=unity/
    else
      prefix=
    fi
    [ "$(grep -Ec '^(tl|tl\.unity)=' "$stamp")" = 1 ] &&
      grep -Eq '^(tl|tl\.unity)=[a-f0-9]{40}$' "$stamp" &&
      grep -Fxq "from=${prefix}com.tl.unity/$relative" "$stamp" ||
      { echo "invalid tl pin in $stamp" >&2; exit 1; }
    if [ -n "${TL_UNITY_ROOT:-${TL_ROOT:-}}" ] || [ -d "$checkout" ]; then
      package=$(tl_package_path "$checkout")
      pin=$(sed -n -e 's/^tl=//p' -e 's/^tl\.unity=//p' "$stamp")
      revision=unknown
      if [ -e "$checkout/.git" ]; then
        revision=$(git -C "$checkout" rev-parse HEAD)
        changes=$(git --no-optional-locks -C "$checkout" status --porcelain -- "${package#"$checkout/"}" src/Tl.Gen.CSharp)
        if [ -n "$changes" ]; then
          revision="$revision with package or generator edits"
        fi
      fi
      if [ "$revision" != "$pin" ]; then
        echo "warning: local tl at $checkout is $revision, CI pins $pin in eng/tl-plain.stamp" >&2
      fi
      manifest="$package/Tools~/generators.stamp"
      validate "$manifest" "$package/$relative"
      cmp -s "$package/$relative" "$dll" ||
        { echo "Tl.Gen.Plain.dll differs from $package/$relative" >&2; exit 1; }
      if grep -q '^sources=' "$stamp" || grep -q '^tl-kinds=' "$manifest"; then
        diff -u <(grep -E '^(sources|tl-kinds)=' "$stamp") <(grep -E '^(sources|tl-kinds)=' "$manifest")
      fi
    fi
    echo "Tl.Gen.Plain.dll matches $(grep -E '^(sources|tl-kinds)=' "$stamp")"
    ;;
  *)
    echo "usage: eng/tl-plain-sync.sh sync|check" >&2
    exit 2
    ;;
esac
