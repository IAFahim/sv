cd "$(dirname "$0")/Gen"
G="dotnet bin/Release/net10.0/BindExp.Gen.dll act-loop.tlib bench 1000000"
P="dotnet ../Patched2/out/BindExp.Gen.dll act-loop.tlib bench 1000000"
for r in 1 2 3 4 5; do
  echo "# round $r load $(cut -d' ' -f1 /proc/loadavg) ci=$(pgrep -x Runner.Worker >/dev/null && echo busy || echo idle)"
  echo -n "A "; $G none
  echo -n "C2 "; BIND_CLIPS=0 BIND_RESOLVE=0 $P none
  echo -n "B "; PULSE_TABLE=0 $G none
  echo -n "D2 "; PULSE_TABLE=0 BIND_RESOLVE=0 $P all
  echo -n "E2 "; PULSE_TABLE=0 $P all
done
