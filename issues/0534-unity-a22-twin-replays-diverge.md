# 0534 Unity 7000.0.0a22: 14 lego twin replays diverge from the .NET host

Status: closed (2026-11-30, dbd75b6; GitHub #131; `sv Unity` workflow green on a22)

Found by: the `sv Unity` workflow on the self-hosted runner, first on 2026-11-26.

## What happens
The adapter's EditMode suite runs 140 tests. On Unity 7000.0.0a22, 29 fail: `TwinReplayTests.Replay` for lego scenarios at 1 and 11 job workers (seen in the log: bricks 31, 32, 34, 36 and main 01, 05, 08; the log cuts off at 150 lines) and `Every_phase_runs_as_a_Burst_job_somewhere_in_the_scenarios`, each with "frame N: digest differs from the .NET host", N being 0, 1 or 2. Every other test passes, and the v4 columns Unity job (`sv Unity columns`, pinned canon digest) passes on a22.

## Why it is the editor, not sv
- The same sv commit, d929d03, passed 140 of 140 on 7000.0.0a21 (run 45780033938, 2026-11-26 10:13) and failed 29 on a22 (run 45853185255, 15:54). 507b43b fails the same 29 on a22 (run 46007872934).
- The Unity million-entity bench is deterministic (fixed seed, 32 frames) and its digests changed with the editor alone: 1M x 1 `828B215542B1D0DC` on a21, `4D3F7847A8C24121` on a22.
- The .NET side agrees with the journals on every leg (default, AVX2 off, scalar, checked) and on the six determinism hosts.
- Ruled out on .NET: reads of uninitialized native memory (every `Memory.Alloc` filled with 0xA5: Laws, Scenario, Lego, Host and Twin.Fixtures all green) and stack locals without zeroing (`SkipLocalsInit` on Sv.Core, Sv.Host and the lego kernels: Lego, Twin.Fixtures and Host green).

## The supported editor is not the CI editor
README chapter 6, `docs/UNITY.md` and tl.unity name exactly 7000.0.0a16 as the supported editor, but `eng/unity-ci.sh` runs the newest editor installed on the runner (a21, then a22). So CI has not tested the editor users are told to install since the runner upgraded. The owner should pick one: point the job at a16 (`UNITY=<path to 7000.0.0a16>` in `.github/workflows/unity.yml`, if a16 is still installed on sv-unity-llm), or move the documented editor to a22 once this divergence is fixed.

## Cause (found on 2026-11-30 with a22 on the Linux box)
- a22 compiles scripts and packages against .NET 10. `Library/Bee/artifacts/*/Sv.Engine.Core.rsp` has `-define:NET` and `NET10_0_OR_GREATER` and no `NETSTANDARD2_1`; on a21 it was the reverse. The a22 release notes: "User scripts now compile against .NET 10 with C# 14 on platforms that support it." So every `#if NET` block in the engine (the `Vector256`/`Vector128` lane helpers) runs under Burst for the first time.
- The Burst compiler did not change: `Data/Tools/Burst` is byte-identical in a21 and a22 (`version.txt` de1cc551). `System.Private.CoreLib` differs only in the SharedArrayPool registry.
- Burst compiles `~v` and `Vector128/Vector256.OnesComplement(v)` on `System.Runtime.Intrinsics` vectors to all bits set, whatever `v` is (int and long). `v ^ AllBitsSet`, `Xor` and `AndNot` are right. This is a Burst bug, not undefined behaviour in sv: the expressions are pure functions of loaded lanes. Repro and draft Unity report are on GitHub #131.
- First differing frame 0, phase `Digest`. Running only `Digest` as the Burst job reproduces all 14 failing journals; every phase but `Digest` in Burst gives 37 of 37. `WorldDigest.Cells` reads `Mask.Differ`, which became all ones, so every live row of a written lane was hashed. The lanes themselves were right.
- The same bug made `LaneScan.NonZero`/`Differ` and the changed mask of `CommitFold.Lane` all ones in Commit. Emitted `== 0`, `!= 0` and `a == b` event conditions (`Mask.NonZero`/`Mask.Differ`) would have been wrong under Burst; no shipped pack uses them.

## Fix
The eight vector complements in `Mask.NonZero`, `Mask.Differ`, `LaneScan.NonZero`, `LaneScan.Differ` and `CommitFold.Lane` (128 and 256) now flip the extracted bit mask (`^ 0xFFu`, `^ 0xFu`). This is bit-identical on .NET. `Sv.Columns` keeps its vector `~`, because only the managed `ColumnWorld` path uses it; the Burst job (`ColumnFrame.Resolve`) uses the scalar `Law`. Regression test: `packages/com.sv.unity.v4/Tests/Editor/BurstLaneLawTests.cs` runs every lane helper reachable from the jobs as one Burst job and as a managed call over 64 adversarial rounds, with a probe negative control. Before the fix it fails on a22 on `Mask.NonZero`.

## Receipts
`EditMode exit=2 total=140 passed=111 failed=29`, Unity 7000.0.0a22, Burst 2.0.0, Entities 7.0.0, runner sv-unity-llm.
After the fix, a22 on the Linux box, scratch probe from `eng/unity-ci.sh`:
- `compile exit=0 errorCS=0 warningCS=0 errorBC=0` and `EditMode exit=0 total=141 passed=141 failed=0`.
- The bench gives exactly a21's digests: 1M x 1 `828B215542B1D0DC`, 1M x 4 `436BF42FFA39DC1C`, 20000 x 200 `B3329A9D3E04DE59`, 20000 x 500 `40678E20AD9B0976`, 4M x 1 `01A53E8226303C5D`. Allocation was 0 B, and the bench timings were taken under load (not compared).
- `bash eng/v3-verify.sh`: all green.
CI on a22, the `sv Unity` workflow for dbd75b6 (run 46431105490):
- `compile exit=0 errorCS=0 warningCS=0 errorBC=0` and `EditMode exit=0 total=141 passed=141 failed=0`.
- The five bench digests equal a21's (above), with 0 B allocation.
- One run's 1M x 1 step median: 17.9 ms, against 23.8 ms on a21 (scalar paths) and 18.6 ms on a22 before the fix.

## Windows player (2026-12-02)
- PR #134's Windows player smoke (run 46013823078, base 507b43b, before dbd75b6) failed the same twins on a CoreCLR player with Burst AOT: bricks 31, 32, 34, 36 and main 01, 05, 08, 09, 10, 11 at 1 and 11 workers. That matches this issue's cause.
- #134 was merged on 2026-12-02 (909f4c6). The rerun on main (run 46715387244, `workflow_dispatch`) stopped at `build exit=198`, the Unity licence exit, before any test. The Windows player is not re-verified after dbd75b6; rerun `sv Windows player` once the Windows PC holds a licence seat.
- Kept closed: the only Windows failure ran on 507b43b, before the fix, and the post-fix run stopped at the licence exit before any test. Reopen if a Windows run after dbd75b6 fails.
