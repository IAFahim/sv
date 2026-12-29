#!/usr/bin/env bash
set -euo pipefail

fixture=$(mktemp -d)
trap 'rm -rf -- "$fixture"' EXIT
mkdir -p "$fixture/eng"
cp "$(dirname "$0")/hygiene.sh" "$fixture/eng/"
cd "$fixture"
if bash eng/hygiene.sh >result 2>&1; then
  echo "Expected an error outside a repository" >&2
  exit 1
fi

git init --quiet
source="Motion test.cs"
vendored="packages/com.sv.unity.v4/Sv.Unity.V4.TlGenerator/Tl.Gen.Plain.dll"
mkdir -p "$(dirname "$vendored")"
touch "$vendored" "$source"
git add "$vendored" "$source"
bash eng/hygiene.sh >result

reject() {
  if bash eng/hygiene.sh >result 2>&1 || ! grep -Fq -- "$1" result; then
    cat result >&2
    echo "Expected hygiene to report $1" >&2
    exit 1
  fi
}

for violation in '// comment' 'math.mad(x,y,z)' '~Vector256<int>.Zero'; do
  printf '%s\n' "$violation" > "$source"
  reject "$source"
done
printf 'class Motion {}\n' > "$source"
touch 'Extra Library.DLL'
git add 'Extra Library.DLL'
reject 'Extra Library.DLL'
