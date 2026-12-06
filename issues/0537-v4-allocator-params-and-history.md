# v4 allocator, param snapshot and refusal history regressions

Status: closed

Baseline `5d01ccd`. Reproduce with `dotnet test tests/Sv.Columns.Tests -c Release -p:NuGetAudit=false --filter 'FullyQualifiedName~AllocatorAndParamRegressionTests|FullyQualifiedName~RefusalHistoryRegressionTests'`. The sandbox blocks the VSTest loopback socket. The verification used the same compiled tests and the xUnit discovery and execution pipeline in-process.

| Finding | Baseline receipt | Fix |
|---|---|---|
| `sv-1` | `A_failed_spawn_preserves_the_next_slot_after_replay` recorded slot 64 live and slot 0 on replay. `A_spawn_skipped_at_capacity_does_not_allocate_during_warm_replay` allocated 13,824 B in 32 warm replays. | The allocator finds a usable chunk before changing its open lists or cursor. Replay skips a failed spawn through the same allocator without throwing. |
| `sv-3` | `An_anchored_template_invalidates_the_param_snapshot_of_the_chunk_it_reuses` returned 7 after replacing the anchored template with the local template, whose fresh resolution was 1. | An anchored write invalidates its chunk's cached snapshot. |
| `sv-7` | `Parallel_reductions_keep_every_refused_send_in_history` counted 4,096 live refusals and restored 3,466 during one baseline run. | Opening the frame sums writer refusals before the parallel reduce phase. |
| `sv-9` | Both `Resimulation_refuses_to_discard_a_pending_refused_send` cases completed without throwing after a current-frame refusal. | Both .NET replay entry points reject pending refusals. The Unity counterpart is tracked in `0538-v4-entities-frame-correctness.md`. |
| `sv-11` | Both `Invalid_history_is_rejected_before_the_constructor_accesses_pack_tables` cases reached the pack tables before rejecting `history`. | The constructor rejects an invalid history length before it reads the pack or allocates a world buffer. |

All eight cases failed against the original sources and passed after the fix. `eng/v3-verify.sh` passed 251 `Sv.Columns.Tests` cases before and 259 after on each of its default, no-AVX2, scalar, and checked legs, including the pinned canon and late-input canon. Across all suites that is 4,987 passing executions before and 5,019 after, with zero failures and skips. The Release solution built with zero warnings and errors on both versions.

`dotnet benchmarks/Sv.Bench/bin/Release/net10.0/Sv.Bench.dll v3-lego-<shape> --ms 1000` matched the existing pins for A (`DAF3A1D9BD73BA10`), B (`6E7618BF0900D3F8`), C (`D3C714D46555B7CE`), D (`7413F619472566C4`) and r (`9CFD52083A9DA3FB`). Each reported 0 B on the main thread and across all threads before and after. `dotnet benchmarks/Sv.Columns.Bench/bin/Release/net10.0/Sv.Columns.Bench.dll history 20000 500 4 20 8` also reported 0 B and bit-identical replay on both versions.
