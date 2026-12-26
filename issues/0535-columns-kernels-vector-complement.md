# 0535 Sv.Columns kernels still use vector complement, which a22 Burst miscompiles

Status: closed

Found by: the #131 root-cause work (issue 0534, fix dbd75b6), 2026-11-30.

## What happens
`src/Sv.Columns/Runtime/Kernels.cs` computes `~Vector256.GreaterThan(...)`, `~Vector256.Equals(...)` and `~mask` for the `Ge`, `Le`, `Ne` and negated atoms, under `#if NET`. On Unity 7000.0.0a22 these paths compile as .NET 10, and Burst compiles vector `~v` to all bits set (repro on GitHub #131).

No wrong result has been seen: the Burst job for Sv.Columns takes the scalar path today (not re-verified since 0534). It becomes wrong the day a Burst job calls these kernels.

## Reproduce
`grep -n '~Vector\|~mask' src/Sv.Columns/Runtime/Kernels.cs`

## Wanted
Replace each vector complement with `^ Vector256<long>.AllBitsSet` or `AndNot`, keep results bit-identical, and cover the kernels with a Burst-against-managed test like `BurstLaneLawTests`.

## Progress (2026-12-19)
- Done: `src/Sv.Columns/Runtime/Kernels.cs` has no vector complement left. `Ge`, `Le`, `Ne` and negated atoms use `^ Vector256<long>.AllBitsSet` and `^ Vector256<int>.AllBitsSet` (lines 64 to 87 and 259 to 277); the Scalar, Vector and Vector256 lockstep tests in `Sv.Columns.Tests` hold them bit-identical. The reproduce command above prints nothing.
- Done: `eng/hygiene.sh` (run by `eng/v3-verify.sh` and the `checks` workflow) fails on `~Vector...` anywhere in tracked C#, so the pattern cannot come back unnoticed. A complement of a vector held in a variable (`~mask`) cannot be told from an integer complement by grep; review still has to catch that one.

## Verification at bb06276

Run `dotnet test tests/Sv.Columns.Tests -c Release -m:1 --filter FullyQualifiedName~ComplementMasks`. Repeat with DOTNET_EnableAVX2=0, then DOTNET_EnableHWIntrinsic=0. Three cases passed on every leg. The test scores Ge, Le, Ne and a negated Ge separately at both int32 extremes, zero and its neighbours on a full chunk and three more live rows. The expected scores come from the sign of the input. On this AVX2 host Best selected Vector256. In an isolated negative control, forcing the int32 complements to all ones changed the first negative score from 14 to 15, failing Best while Scalar and Vector passed. `bash eng/hygiene.sh` passed and `rg '~' src/Sv.Columns/Runtime/Kernels.cs` found no matches.

The Unity host schedules the fused FrameKernel.Rows and Scalar jobs. The Vector256 code is inside the NET guard and the job entry points call the fused row law. The release matrix reviewed in the December audit records ColumnsEntitiesTests canon equality on both jobs and random traffic parity on Linux CI, Windows CI and Linux desktop. This is separate from the managed intrinsic test. If Burst ever dispatches to the intrinsics directly, run this mask fixture through that job before enabling it.
