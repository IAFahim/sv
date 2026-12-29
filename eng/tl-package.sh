tl_package_path() {
  local checkout=$1
  if [ -d "$checkout/unity/com.tl.unity" ] && [ -d "$checkout/com.tl.unity" ]; then
    echo "ambiguous tl package roots under $checkout" >&2
    return 1
  elif [ -d "$checkout/unity/com.tl.unity" ]; then
    echo "$checkout/unity/com.tl.unity"
  elif [ -d "$checkout/com.tl.unity" ]; then
    echo "$checkout/com.tl.unity"
  else
    echo "missing unity/com.tl.unity under $checkout; set TL_ROOT to the tl checkout" >&2
    return 1
  fi
}

tl_cache() (
  local dest=$1 url=$2 commit=$3 variable=${4:-SV_TL_UNITY_CACHE} stage head changes
  if [ ! -e "$dest" ] && [ ! -L "$dest" ]; then
    mkdir -p "$(dirname "$dest")" || exit 1
    stage=$(mktemp -d "$dest.tmp.XXXXXXXX") || exit 1
    trap 'rm -rf "$stage"' EXIT
    git -C "$stage" init -q || exit 1
    git -C "$stage" fetch -q --depth 1 "$url" "$commit" || exit 1
    git -C "$stage" checkout -q --detach "$commit" || exit 1
    python3 - "$stage" "$dest" <<'PYTHON' || exit 1
import os, sys

stage, dest = sys.argv[1:]
try:
    os.rename(stage, dest)
except OSError:
    if not os.path.isdir(os.path.join(dest, ".git")):
        raise
PYTHON
  fi
  [ -d "$dest/.git" ] || { echo "unexpected tl cache at $dest; set $variable to a fresh prefix" >&2; exit 1; }
  head=$(git -C "$dest" rev-parse HEAD) || exit 1
  changes=$(git --no-optional-locks -C "$dest" status --porcelain) || exit 1
  if [ "$head" != "$commit" ] || [ -n "$changes" ]; then
    echo "tl cache $dest has local changes or differs from $commit; set $variable to a fresh prefix" >&2
    exit 1
  fi
)

tl_probe() (
  local gate=${1:-engine} stamp="$root/eng/tl-plain.stamp"
  case "${SV_WITH_TL:-1}" in
    0) return 0 ;;
    1) ;;
    *) echo "SV_WITH_TL must be 0 or 1" >&2; return 2 ;;
  esac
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
    local variable=SV_TL_UNITY_CACHE
    cache="${SV_TL_UNITY_CACHE:-${XDG_CACHE_HOME:-$HOME/.cache}/$cache}"
    if [ "$gate" = columns ]; then
      variable=SV_TL_UNITY_COLUMNS_CACHE
      cache="${SV_TL_UNITY_COLUMNS_CACHE:-$cache}"
    fi
    checkout="$cache-$gate-$commit"
    tl_cache "$checkout" "${SV_TL_UNITY_URL:-$url}" "$commit" "$variable" || exit 1
  fi
  checkout=$(cd "$checkout" && pwd) || exit 1
  package=$(tl_package_path "$checkout") || exit 1
  TL_UNITY_ROOT="$checkout" bash "$root/eng/tl-plain-sync.sh" check >&2 || exit 1
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -m "$package"
  else
    echo "$package"
  fi
)

configure_tl_probe() {
  local tl_path
  tl_path=$(tl_probe "$1") || return 1
  tl_dependency=
  tl_commit=none
  if [ -n "$tl_path" ]; then
    tl_commit=$(git -C "$tl_path" rev-parse HEAD 2>/dev/null || echo "$tl_path")
    tl_dependency="    \"com.tl.unity\": \"file:$tl_path\","
    echo "tl leg on: $tl_path ($tl_commit)"
  else
    probe="${probe}-no-tl"
    out="$out/no-tl"
    echo "tl leg off (SV_WITH_TL=0)"
  fi
}
