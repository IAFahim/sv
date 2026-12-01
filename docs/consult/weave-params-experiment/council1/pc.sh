#!/bin/bash
export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH
B=${BINDEXP:?set BINDEXP to the demos/bindexp folder}
cd $B/Gen
N=${N:-100000}
run() { perf stat -x, -e instructions:u -- "$@" 2>&1 >/dev/null | grep instructions | cut -d, -f1; }
cfg() {
  local name=$1; shift
  local a=$(run "$@" 150) b=$(run "$@" 750)
  python3 -c "print('$name', round(($b-$a)/($N*600.0),2))"
}
G="dotnet bin/Release/net10.0/BindExp.Gen.dll act-loop.tlib count $N"
P="dotnet ../Patched3/out/BindExp.Gen.dll act-loop.tlib count $N"
for r in $(seq 1 ${R:-2}); do
  cfg main $G none
  BIND_CLIPS=0 cfg p3-stepsunbound $P none
  cfg p3-stepsbound-mask0 $P none
  PULSE_TABLE=0 cfg main-pt-off $G none
  PULSE_TABLE=0 cfg p3-all-pt-off $P all
done
