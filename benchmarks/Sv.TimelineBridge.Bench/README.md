# Timeline event bridge benchmark

The existing Arena pack drives the generated plain .NET TimelineRequests bridge
on 16,384 configured slots. The sparse case spawns 128 actors; the dense case
fills all slots. Staggered health inputs trigger both enter and leave edges.
ColumnWorld resolves the rules and checkpoints the world, then the bridge queues
real playback requests and TL applies and advances them.

The corrected case saves TL, runs four divergent inputs and rewinds both worlds
every 12 authoritative frames. Pass `--deep` to test 24 speculative frames, the
entire retained SV window. The bridge state is rebuilt from restored SV events
before the next authoritative tick. The untimed verification run hashes ordered
requests for every authoritative frame plus the final world and playback state;
it requires the same digest for ordinary playback and corrected replay.

Build in Release, setting `TL_ROOT` to a compatible, fixed TL checkout when
needed. To compare a prior revision, copy this benchmark directory into the
other checkout and build both against the same TL. Run the resulting
Sv.TimelineBridge.Bench.dll with the desired option. Frame time is per
authoritative frame; bridge time is per Apply call, including speculative ones;
restore bridge time is per RestoreEventState call. Managed bytes measure the
calling thread after warmup, not native history, and not a peak RSS figure.

## Measured comparison

Compared with `a0bf75a`; both executables use the unchanged SV runtime and the same TL at `c72a7d4`. To build a local bridge-only baseline, pass `-p:BridgeSource=/absolute/path/to/the/old/Glue.g.cs`.

AMD EPYC 9V74, Linux x86-64, SDK 10.0.401 Release, process pinned to logical CPU 2, tiering off, serialized A/B with shared lock. The deep table reports medians of three interleaved processes per revision. Times are milliseconds.

| Active slots | Corrected | Frame before → after | Apply before → after | RestoreEventState before → after |
|---:|---|---:|---:|---:|
| 128/16384 | False | 0.07290 → 0.00607 | 0.06846 → 0.00120 | — |
| 128/16384 | True | 0.22346 → 0.02173 | 0.06709 → 0.00145 | 0.06855 → 0.00107 |
| 16384/16384 | False | 0.96771 → 0.88612 | 0.37789 → 0.08788 | — |
| 16384/16384 | True | 2.99911 → 2.32660 | 0.36574 → 0.08082 | 0.21764 → 0.04976 |

Ordered request and final state digests matched for every comparison; all measured warm managed allocations were zero. The bridge adds one 64-bit latch-occupancy word per 64 configured slots (2 KiB here, plus the array header); the engine’s checkpoint layout is unchanged.
