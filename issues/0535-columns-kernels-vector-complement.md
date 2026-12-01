# 0535 Sv.Columns kernels still use vector complement, which a22 Burst miscompiles

Status: open

Found by: the #131 root-cause work (issue 0534, fix dbd75b6), 2026-11-30.

## What happens
`src/Sv.Columns/Runtime/Kernels.cs` computes `~Vector256.GreaterThan(...)`, `~Vector256.Equals(...)` and `~mask` for the `Ge`, `Le`, `Ne` and negated atoms, under `#if NET`. On Unity 7000.0.0a22 these paths compile as .NET 10, and Burst compiles vector `~v` to all bits set (repro on GitHub #131).

No wrong result has been seen: the Burst job for Sv.Columns takes the scalar path today (not re-verified since 0534). It becomes wrong the day a Burst job calls these kernels.

## Reproduce
`grep -n '~Vector\|~mask' src/Sv.Columns/Runtime/Kernels.cs`

## Wanted
Replace each vector complement with `^ Vector256<long>.AllBitsSet` or `AndNot`, keep results bit-identical, and cover the kernels with a Burst-against-managed test like `BurstLaneLawTests`.
