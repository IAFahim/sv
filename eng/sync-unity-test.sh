#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
export native_sha256sum
native_sha256sum=$(command -v sha256sum)
cat > "$stage/sha256sum" <<'SH'
#!/usr/bin/env bash
exec "$native_sha256sum" --binary "$@"
SH
chmod +x "$stage/sha256sum"
export PATH="$stage:$PATH"

for package in engine columns; do
  source="$root/packages/com.sv.$package"
  dest="$stage/com.sv.$package"
  cp -R "$source" "$dest"
  sync="$root/eng/$package-sync.sh"
  area=Runtime/Core
  if [ "$package" = columns ]; then area=Runtime/Columns; fi
  touch "$dest/$area/Sv.gen.csproj" "$dest/$area/Sv.Analyzers.gen.props" "$dest/$area/.editor-sidecar"
  bash "$sync" check "$dest"
  : > "$dest/SHA256SUMS"
  bash "$sync" sync "$dest"
  cmp "$source/SHA256SUMS" "$dest/SHA256SUMS"
  bash "$sync" check "$dest"
  touch "$dest/$area/Untracked.cs"
  if bash "$sync" check "$dest" > "$stage/log" 2>&1 || ! grep -Fq "unexpected mirror file: $dest/$area/Untracked.cs" "$stage/log"; then
    echo "expected $package to reject untracked C# source" >&2
    exit 1
  fi
done
