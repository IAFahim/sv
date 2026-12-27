# 0535 Sv.Columns kernels still use vector complement, which a22 Burst miscompiles

Status: closed

Found by: the #131 root-cause work (issue 0534, fix dbd75b6), 2026-11-30.

## Original risk

Issue 0534 recorded Burst turning vector complement into all ones. Unity can define NET. The current Columns Burst jobs dispatch to fused Rows or Scalar. Rows uses its own predicates in RowOps, and the jobs do not invoke the Vector256 predicate kernels. History may run Vector128 XOR and OR during commit.

## Reproduce

Run `rg '~' src/Sv.Columns/Runtime/Kernels.cs` (expect no matches) and `bash eng/hygiene.sh`. The grep gate catches direct vector complements. Review complements on variables separately.

## Unity coverage at 4143618

Run `Sv.Columns.Entities.Tests.ColumnsEntitiesTests.ComplementMasksSelectExactlyTheExpectedRows` in EditMode with Burst enabled. Require both FrameKernel.Rows and FrameKernel.Scalar and check that the SVCOLUMNS bucket and resolve probes both report 1. Prior canon and arena runs lacked these four predicates. The new test checks 67 live rows including a partial chunk. Inputs repeat int.MinValue, -1, 0, 1 and int.MaxValue. The score adds 1 for >= 0, 2 for <= 0, 4 for != 0 and 8 for negated >= 0. Negative, zero and positive inputs must score 14, 3 and 5 respectively.

`dotnet test tests/Sv.Columns.Tests -c Release -m:1` passed 284/284 on SDK 10.0.404. A separate managed StepFused probe using the same pack and sign oracle passed Rows and Scalar. In temporary copies, replacing one literal comparison mask with all ones or dropping negation gave these first Rows failures. Scalar passed every control.

| Change | Row | Expected | Actual |
|---|---:|---:|---:|
| >= always true | 0 | 14 | 15 |
| <= always true | 3 | 5 | 7 |
| != always true | 2 | 3 | 7 |
| Ignore negation | 0 | 14 | 6 |

At sv `4143618623b1a146ed319245763cd00e82972742`, Linux Unity 7000.0.0a22 and Windows Unity 7000.0.0b2 each passed 102/102 selected EditMode cases with zero skips. Both complement cases on each host reported Burst 2.0.0 enabled, bucket probe 1 and resolve probe 1. All 67 scores matched for Rows and Scalar. This covers the two dispatched kernels only. The .NET Vector choice uses Vector128. Portable Simd requires a separate netstandard2.1 build.

## Verification at bb06276

Run `dotnet test tests/Sv.Columns.Tests -c Release -m:1 --filter FullyQualifiedName~ComplementMasks`. Repeat with DOTNET_EnableAVX2=0, then DOTNET_EnableHWIntrinsic=0. Three cases passed on every leg. The test scores Ge, Le, Ne and a negated Ge separately at both int32 extremes, zero and its neighbours on a full chunk and three more live rows. The expected scores come from the sign of the input. On this AVX2 host Best selected Vector256. In an isolated negative control, forcing the int32 complements to all ones changed the first negative score from 14 to 15, failing Best while Scalar and Vector passed. `bash eng/hygiene.sh` passed and `rg '~' src/Sv.Columns/Runtime/Kernels.cs` found no matches.
