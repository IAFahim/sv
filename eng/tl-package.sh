tl_package_path() {
  local checkout=$1
  if [ -d "$checkout/unity/com.tl.unity" ]; then
    echo "$checkout/unity/com.tl.unity"
  elif [ -d "$checkout/com.tl.unity" ]; then
    echo "$checkout/com.tl.unity"
  else
    echo "missing unity/com.tl.unity under $checkout; set TL_ROOT to the tl checkout" >&2
    return 1
  fi
}

tl_probe() {
  set -euo pipefail
  local stamp="$root/eng/tl-plain.stamp"
  local checkout="${TL_UNITY_ROOT:-${TL_ROOT:-}}" commit url cache package
  if [ -z "$checkout" ] && [ -z "${CI:-}" ] && [ -d "$root/../tl/unity/com.tl.unity" ]; then
    checkout="$root/../tl"
  fi
  commit=$(sed -n 's/^tl=//p' "$stamp")
  url=https://github.com/IAFahim/tl.git
  cache=sv-tl
  if [ -z "$commit" ]; then
    commit=$(sed -n 's/^tl\.unity=//p' "$stamp")
    url=https://github.com/IAFahim/tl.unity.git
    cache=sv-tl-unity
  fi
  if [ -z "$checkout" ]; then
    [[ $commit =~ ^[a-f0-9]{40}$ ]] || { echo "invalid tl pin in $stamp" >&2; exit 1; }
    checkout="${SV_TL_UNITY_CACHE:-${XDG_CACHE_HOME:-$HOME/.cache}/$cache}-$commit"
    if [ ! -d "$checkout/.git" ]; then
      mkdir -p "$checkout"
      git -C "$checkout" init -q
    fi
    if [ "$(git -C "$checkout" rev-parse HEAD 2>/dev/null)" != "$commit" ]; then
      git -C "$checkout" fetch -q --depth 1 "${SV_TL_UNITY_URL:-$url}" "$commit"
      git -C "$checkout" checkout -q --detach "$commit"
    fi
  fi
  checkout=$(cd "$checkout" && pwd)
  package=$(tl_package_path "$checkout")
  TL_UNITY_ROOT="$checkout" bash "$root/eng/tl-plain-sync.sh" check >&2
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -m "$package"
  else
    echo "$package"
  fi
}
