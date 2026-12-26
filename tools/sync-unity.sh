#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
root=$(cd "$(dirname "$0")/.." && pwd)
[ "$#" -le 3 ] || exit 2
mode=sync
case "${1:-}" in
  --check) mode=check ;;
  '') ;;
  *) echo "usage: tools/sync-unity.sh [--check]" >&2; exit 2 ;;
esac
target=${2:-both}
case "$target" in
  both|engine|columns) ;;
  *) exit 2 ;;
esac
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

engine_sources() {
  (cd "$root/src/Sv.Core" && find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' | sed 's#^\./##' | sort | sed 's#^#Runtime/Core/#')
  (cd "$root/src/Sv.Host" && find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' -not -name 'HostPack.Plan.cs' -not -name 'ColumnRunner.cs' -not -name 'HostParams.cs' | sed 's#^\./##' | sort | sed 's#^#Runtime/Host/#')
  (cd "$root/src/Sv.Rules" && find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' | sed 's#^\./##' | sort | sed 's#^#Editor/Rules/#')
}

engine_origin() {
  case "$1" in
    Runtime/Core/*) echo "$root/src/Sv.Core/${1#Runtime/Core/}" ;;
    Runtime/Host/*) echo "$root/src/Sv.Host/${1#Runtime/Host/}" ;;
    Editor/Rules/*) echo "$root/src/Sv.Rules/${1#Editor/Rules/}" ;;
  esac
}

columns_sources() {
  (cd "$root/src/Sv.Columns" && find . -name '*.cs' -not -path './bin/*' -not -path './obj/*' | sed 's#^\./##' | sort | sed 's#^#Runtime/Columns/#')
  echo "Tests/Editor/Canon/Canon.cs"
  echo "Tests/Packs~/arena.json"
}

columns_origin() {
  case "$1" in
    Runtime/Columns/*) echo "$root/src/Sv.Columns/${1#Runtime/Columns/}" ;;
    Tests/Editor/Canon/*) echo "$root/tests/Sv.Columns.Tests/Canon/${1#Tests/Editor/Canon/}" ;;
    Tests/Packs~/*) echo "$root/packs/columns/${1#Tests/Packs~/}" ;;
  esac
}

asmdef() {
  local name=$1 references=$2 platforms=$3 engine=$4 namespace=${5:-Sv}
  cat <<JSON
{
    "name": "$name",
    "rootNamespace": "$namespace",
    "references": [$references],
    "includePlatforms": [$platforms],
    "excludePlatforms": [],
    "allowUnsafeCode": true,
    "overrideReferences": false,
    "precompiledReferences": [],
    "autoReferenced": true,
    "defineConstraints": [],
    "versionDefines": [],
    "noEngineReferences": $engine
}
JSON
}


engine_settings() {
  asmdef Sv.Engine.Core "" "" true > "$expected/Runtime/Core/Sv.Engine.Core.asmdef"
  asmdef Sv.Engine.Host '"Sv.Engine.Core"' "" true > "$expected/Runtime/Host/Sv.Engine.Host.asmdef"
  asmdef Sv.Engine.Rules '"Sv.Engine.Core"' '"Editor"' false > "$expected/Editor/Rules/Sv.Engine.Rules.asmdef"
  for area in Runtime/Core Runtime/Host Editor/Rules; do
    printf '%s\n' '-nullable:enable' '-nowarn:UAL0010,UAL0013' > "$expected/$area/csc.rsp"
  done
  cat > "$expected/package.json" <<'JSON'
{
    "name": "com.sv.engine",
    "version": "3.1.0",
    "displayName": "sv engine",
    "description": "sv v3 engine for Unity 7: Sv.Core and Sv.Host (runtime) and Sv.Rules (editor), synced verbatim by eng/engine-sync.sh",
    "unity": "7000.0"
}
JSON
}

columns_settings() {
  asmdef Sv.Columns "" "" true Sv.Columns > "$expected/Runtime/Columns/Sv.Columns.asmdef"
  printf '%s\n' '-nullable:enable' '-nowarn:UAL0010,UAL0013' > "$expected/Runtime/Columns/csc.rsp"
}

asset_metadata() {
  local dest=$1 expected=$2 package=$3 file relative guid tracked
  find "$expected" -mindepth 1 -name '*~' -prune -o ! -name '*.meta' -print > "$stage/assets"
  while IFS= read -r file; do
    file="$dest/${file#"$expected/"}"
    [ -s "$file.meta" ] && continue
    relative="com.sv.$package/${file#"$dest/"}"
    tracked="$root/packages/$relative.meta"
    if [ "$mode" = check ] || { [ "$file.meta" = "$tracked" ] && git -C "$root" ls-files --error-unmatch "$tracked" >/dev/null 2>&1; }; then
      echo "missing metadata: $file.meta (restore existing GUIDs from git)" >&2
      failed=1
      continue
    fi
    guid=$(printf '%s' "$relative" | md5sum | cut -c1-32)
    {
      printf 'fileFormatVersion: 2\nguid: %s\n' "$guid"
      if [ -d "$file" ]; then
        printf 'folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n'
      else
        case "$file" in
          *.cs) printf 'MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n' ;;
          *.asmdef) printf 'AssemblyDefinitionImporter:\n  externalObjects: {}\n' ;;
          */package.json) printf 'PackageManifestImporter:\n  externalObjects: {}\n' ;;
          *) printf 'DefaultImporter:\n  externalObjects: {}\n' ;;
        esac
      fi
      printf '  userData:\n  assetBundleName:\n  assetBundleVariant:\n'
    } > "$file.meta"
  done < "$stage/assets"
}

mirror() {
  local package=$1 dest=$2 expected="$stage/$1" file source area
  shift 2
  mkdir -p "$expected"
  "${package}_sources" > "$expected/SHA256SUMS.paths"
  [ -s "$expected/SHA256SUMS.paths" ] || exit 1
  while IFS= read -r file; do
    source=$("${package}_origin" "$file")
    mkdir -p "$expected/$(dirname "$file")"
    tr -d '\r' < "$source" > "$expected/$file"
  done < "$expected/SHA256SUMS.paths"
  (cd "$expected" && tr '\n' '\0' < SHA256SUMS.paths | xargs -0 sha256sum > SHA256SUMS)
  rm "$expected/SHA256SUMS.paths"
  "${package}_settings"
  if [ "$package" = engine ]; then
    if [ "$mode" = sync ]; then
      if ! grep -Eq '^[a-f0-9]{40}$' "$dest/SOURCE_COMMIT" 2>/dev/null || ! cmp -s "$dest/SHA256SUMS" "$expected/SHA256SUMS"; then
        git -C "$root" rev-parse HEAD > "$expected/SOURCE_COMMIT"
      fi
    elif ! grep -Eq '^[a-f0-9]{40}$' "$dest/SOURCE_COMMIT"; then
      echo "missing or invalid $dest/SOURCE_COMMIT" >&2
      failed=1
    fi
  fi
  (cd "$expected" && find . -type f | sort) > "$stage/files"
  while IFS= read -r file; do
    if ! cmp -s "$expected/$file" "$dest/$file"; then
      if [ "$mode" = check ]; then
        echo "missing or stale: $dest/$file" >&2
        failed=1
      else
        mkdir -p "$dest/$(dirname "$file")"
        cp "$expected/$file" "$dest/$file"
      fi
    fi
  done < "$stage/files"
  for area in "$@"; do
    [ -d "$dest/$area" ] || continue
    find "$dest/$area" -type f \( -name '*.cs' -o -name '*.asmdef' -o -name '*.asmref' -o -name '*.rsp' -o -path '*/Tests/Packs~/*' \) > "$stage/present"
    while IFS= read -r file; do
      [ -f "$expected/${file#"$dest/"}" ] && continue
      if [ "$mode" = check ]; then
        echo "unexpected mirror file: $file" >&2
        failed=1
      else
        rm -f "$file" "$file.meta"
      fi
    done < "$stage/present"
  done
  if [ -d "$dest" ]; then
    asset_metadata "$dest" "$expected" "$package"
  fi
  echo "com.sv.$package: $mode ($(wc -l < "$expected/SHA256SUMS") source and fixture files)"
}

sync_sample() {
  local source=$1 dest=$2
  [ -s "$source" ] || { echo "missing sample source: $source" >&2; exit 1; }
  if ! cmp -s "$source" "$dest"; then
    if [ "$mode" = check ]; then
      echo "missing or stale: $dest" >&2
      failed=1
    else
      mkdir -p "$(dirname "$dest")"
      cp "$source" "$dest"
    fi
  fi
}

failed=0
if [ "$target" = both ] || [ "$target" = engine ]; then
  mirror engine "${3:-$root/packages/com.sv.engine}" Runtime Editor
fi
if [ "$target" = both ] || [ "$target" = columns ]; then
  mirror columns "${3:-$root/packages/com.sv.columns}" Runtime/Columns Tests/Editor/Canon Tests/Packs~
fi
if [ "$target" = both ]; then
  for sample in "$root"/samples/Sv.Hello/pack/*.sv.json; do
    sync_sample "$sample" "$root/packages/com.sv.unity.v4/Samples~/Hello/Pack/${sample##*/}"
  done
  sync_sample "$root/packs/columns/arena.json" "$root/packages/com.sv.columns.entities/Samples~/Arena/arena.json"
fi
exit "$failed"
