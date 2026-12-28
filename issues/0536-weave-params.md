# 0536 Weave params: pack sources, resolve kernel and coupled rollback (P2)

Status: open

Found by: the owner's weave params request, 2026-12-02. Plan: `docs/consult/PLAN-weave-params.md` (P2). tl side: IAFahim/tl#692, PR IAFahim/tl#694.

## What was missing
A tl clip field can be chained to a param (tl#694), but nothing in sv computed the value.

## Done (P2, .NET)
- Pack JSON `timelines.anchors`, `timelines.params` and `timelines.hud`: read by `PackJson`, checked by name in `PackCompiler.Params.cs`, kept in `CompiledPack.Params` (`ParamSources`). The compiled sv world does not change (params use their own atom list).
- Sources per template (`"*"` = every template): a number (up to 4 `self.Lane` or `anchor.Lane` x decimal terms, `add`, `clamp` or `min`/`max`), a condition (`when`, the v4 grammar, own lanes), or a compare (`from` + `atLeast`/`atMost`, one lane, own or anchored).
- Decimals have at most 6 places, coefficients are within ±1000, add and clamp within ±1e9. The compiler proves the int64 sum cannot overflow.
- `ParamKernel.ResolveChunk` (Burst-shaped, unmanaged tables) and `ParamResolver` (builds tables, layout per template, checks each param's kind against its source, warns on int saturation, owns the change-skip snapshots).
  - Float: correctly rounded float of the exact decimal, ties to even, integer-only.
  - Int: half to even, saturating.
  - Bool: 0 or 1.
  - Change-skip compares a chunk's source lanes, alive word and template with a snapshot. It compares values, so it stays right after a rollback. Chunks with anchored sources are never skipped.
- `ReferenceParams` (BigInteger, walks the `Cond` tree, float by exact distance to neighbours) and `sv params dump <pack.json> [--set Lane=v,..] [--int p,..]`.
- `ColumnView.ChunkCount`, `ChunkAlive`, `ChunkTemplate`, `ChunkLane` (read-only use).
- Tests: `tests/Sv.Columns.Tests/ParamTests.cs` (32), `tests/Sv.Columns.Timelines/WeaveRollbackTests.cs` (4, compiled only when the tl checkout has `src/Tl.Core/Params.cs`: run with `TL_ROOT=<tl with #694>`).
  - `ParamTests` covers full and part chunks with 1, 2, 3 and 4 terms against the reference, and checks that chunk split, order and 4 threads give the same rows.
  - Negative controls, each turns a test red:
    - skip ignores lanes (before and after the XOR rewrite)
    - anchored chunks skipped
    - float ties away from even
    - int ties away from even
    - the 4th term dropped
    - 3 terms on the 2-term path
    - the full-chunk path without a floor
    - no tl restore on rollback
    - no resolve
    - no layout sync after rewind
    - no rebind after `Resize` (the test host crashes)
- The sv integration suites pass with `TL_ROOT` at tl#694 as well (Twin 32, NorthStar3 24, Columns.Timelines 9, Web 6).

## Coupled rollback (plan section 7)
`Weave` in `WeaveRollbackTests.cs` is the host protocol: save the tl `PlaybackImage` at each frame start; to roll back, `World.Rewind(f)` + `players.Restore(image f)`, then step coupled (inputs, resolve, tl tick, kinds, outbox, sv frame), regenerating tl-origin records. The rolled-back run equals a fresh run cell for cell, digest for digest and layout for layout, with a spawn and a despawn that exist only in the original script. Param layouts are host state: re-derive them from the view after `Rewind` (`SyncLayouts`), and call `Bind` again after `ParamTable.Resize`. sv-only `Resimulate()` after the same edit gives a different digest (it replays stale tl records).

## G3 (not met on .NET)
`Sv.Columns.Bench params 1000000 0 4 200`: 1M entities x 4 params (2 float, 1 int, 1 bool), 4 workers, on a loaded machine (load average 10):
- all chunks changed: 13 to 17 ms; 1 worker: 37 to 41 ms
- unchanged: 1.1 to 1.4 ms
- reference mismatches: 0

Instructions per entity per resolve (`perf stat -e instructions:u`, load-proof): float with 3 terms 127, bool `when` with 2 atoms 95, int with 1 term 66, int add only 58; unchanged: 17 for 3 source lanes, 7 for 1. Exact rounding is most of it; the 0.5 ms target assumed a SIMD-cheap conversion. Unchanged chunks cost a read of their source lanes, not 0: commit marks from the sv frame would make that 0 and are not built.

## P3 to P6 (2026-12-02)
Full detail: plan section 16.
- P3:
  - `ColumnsWeaveSystem` was in draft PR #138, green in Unity: G6, Dexterity drives a burn clip.
  - The original draft targeted tl.unity#71. The current package compiles its weave assembly conditionally when com.tl.unity is present.
- P4: tl.unity#71 and #138 add chain export and import, the params guide, Play-mode live values, the Weave Overview window and the section 8 item 6 checks.
- P5: `Hud` and `WeaveHud` (`Self` plus one `Hud` per same-pack anchor) are on main (#137), green in Unity.
- P6:
  - The .NET compiler lives in `src/Sv.Host/HostParams.cs`. The optional reader in `src/Sv.Host/HostParamRows.cs` also serves Unity (0540).
  - Lane scales are folded into term coefficients, and v4's rounding is reused.
  - It is proven against a BigInteger reference (`HostParamsTests`).
  - Preview: `sv params dump <v3 folder> --params`.

## Editor, rows and gates (2026-12-02, later)
- #138 (with tl.unity#71 hooks): "Chain…" picker with one Undo step for the tl param, the clip and the pack JSON; template rows in `ColumnsEntityAuthoring`; scrub preview through `TlPreview.PreviewParams`. Green in Unity (EditMode 54/54).
- #139: `timelines.hud.rows` (owner lane), `<Name>Row` buffers and `ColumnsHudRowsSystem<T>`, plus `WeaveHud.uxml` and `<Name>Row.uxml` with `data-source-type`. Green in Unity (51/51, rows 0 B warm).
- tl.unity.ui: #1 merged after its first Unity gate; #2 adds `TlUiBufferRows.Target` and the Hud sample's hand and backpack (PlayMode 29/29 twice, UI code 0 B), merged.
- G3 in Unity with Burst (CI box, 1,048,576 x 4 params, 4 workers), every chunk changed: fractional rules 3.226 ms, whole-number int rules 0.713 ms after #141 (was 2.901). The gate is 0.5 ms, so it is not met. A tenth changed: 0.134 ms. Unchanged: 0.060 ms. Floor: 0.320 ms.
- G1 in Unity with Burst (Unity a22, quiet PC, 1,000,000 entities, 11 workers), for tl.unity 91b78f1: time met at 11 workers (all playing 13.3 and 13.2 ns/entity). Instructions met (one thread, `perf stat` around the measured steps, 2 rounds): -0.034 % to +0.050 % against main in all four rows; the gate is +2 %. One-thread time for a tenth playing is +7.6 % with equal instructions: still open until the Unity G1b port, then measured again.
- UI Builder picker on screen: `docs/consult/weave-params-ui-builder-picker.png` (tl.unity.ui Hud sample, Unity a22).

## Managed verification at 268e69f

P2 complete. SDK 10.0.404, Release, single MSBuild node. Run `dotnet test tests/Sv.Columns.Tests -c Release -m:1 --filter FullyQualifiedName~ParamTests` and `dotnet test tests/Sv.Columns.Timelines -c Release -m:1 -p:TlRoot=<absolute-path-to-tl> -v:normal` with TlRoot pointing at a checkout containing src/Tl.Core/Params.cs (03a796ef). Confirm that the output names WeaveRollbackTests. The project excludes the file if Tl.Core/Params.cs is absent.

- 41 ParamTests passed including exact reference comparisons, invalidation and partition invariance.
- 15 timeline cases passed twice, 0 skipped. Eight were WeaveRollbackTests. The coupled correction matched fresh cells, digests, bindings and layouts. The sv-only control replayed stale records. All three oldest-frame seeds passed after ring wrap.
- Run `sv params dump packages/com.sv.columns.entities/Tests/Tl/Pack~/arena-weave.json --set Dexterity=7 --int burn`, then set Dexterity to 3. All nine templates returned burn 7 then 3.

## Unity and host checks, 2026-12-28

The v3 reader, host slot binding and Inspector now work in Unity. [0540](0540-v3-weave-params-in-unity.md) records the runtime, editor and Studio tests. The CLI and Unity adapter consume the same baked program. V3 sources use their own Timeline JSON. V4 keeps its pack JSON and Columns world.

**Cross-pack anchors.** A host binds external worlds by exact pack name through `ColumnsWeaveSystem.BindAnchor`. The host steps the providers first. The consumer completes their pending jobs before reading them. The editor checks external lanes again before writing a Chain. In Unity Edit Mode with TL installed run `Sv.Columns.Entities.TlTests.ColumnsWeaveAnchorsTests`, `Sv.Columns.Entities.TlTests.ColumnsWeaveTests` and `Sv.Unity.TlEntitiesTests.TimelineWeaveTests`. Windows Unity 7000.0.0b2 passed all 16 cases. The two anchor cases check pack selection, validation, reference values, removal, disposal and replacement. [World setup and slot reuse](../docs/UNITY.md#sv-v4-columns-in-entities-and-burst-comsvcolumnsentities).

**Managed coverage.** At `e6c94f0`, set `TL_ROOT` and `TL_UNITY_ROOT` to the TL checkout at `8c09a5df` and run `bash eng/v3-verify.sh`. Default runs passed all 284 Columns cases and 15 Columns.Timelines cases including eight coupled rollback cases. Run `dotnet test tests/Sv.Columns.Timelines -c Release -m:1 -p:TlRoot="$TL_ROOT" --filter FullyQualifiedName~WeaveRollbackTests` for the coupled path. The two `dotnet run --project benchmarks/Sv.Bench -c Release -- --ms 1000` runs reported 0 B for the warmed v3 frame loop. The optional parameter resolver has its own allocation checks.

### G1 one-thread comparison

The port comparison is complete for the two historical tl.unity revisions. Linux Unity 7000.0.0a22, Burst enabled, 0 job workers, 1,000,000 entities, CPU 5 with sibling 11 idle. Run `KindBench.RunBatch` with the same warmed harness in two projects at `6a9afe9` (before params) and `7e5db3c` (after the `f1cea35` port). Set the bench size to one million in temporary copies. Run ten warmup steps and 200 measured steps in each process. Alternate the two warmed projects in the order `ABBAABBAABBA`. In row B, one tenth play and no entity has any parameter rows. Its medians were 31.0 and 31.0 ns/entity (0.0%, paired median −1.129%), inside the +2% time limit. The other median deltas were −0.732% for all playing, −1.711% for staggered starts and −1.800% away from boundaries. This comparison covers row B timing on those two revisions. The earlier instruction counts belong to a separate run. The mixed-world cost with some bound entities belongs to G1b.

### G3 on the ordinary path

Run the Edit Mode test `Sv.Columns.Entities.TlTests.ColumnsWeaveTests.G3_resolving_four_params_for_a_million_entities_on_four_workers_is_timed` with `-job-worker-count 4 --burst-force-sync-compilation`. Read the `SVCOLUMNS G3` output. The NUnit result records that the timer ran. Compare the reported medians to the budget separately.

Windows Unity 7000.0.0b2 with Burst, 1,048,576 entities × four parameters, four workers. Times below are milliseconds per resolve on the ordinary path, without external anchor traffic. The second run used Studio with SV `e6c94f0` and TL `8c09a5df`. All 16 targeted cases passed on the package host. The G3 case also passed in Studio. The broader Studio run had failures outside the SV suite.

| Project and rule type | All chunks changed | 10% of chunks changed | Unchanged |
|---|---:|---:|---:|
| Package host, whole numbers (4 int) | 1.277 | 0.249 | 0.104 |
| Package host, fractional (3 int, 1 float) | 5.257 | 0.602 | 0.104 |
| Studio, whole numbers (4 int) | 0.747 | 0.151 | 0.059 |
| Studio, fractional (3 int, 1 float) | 3.393 | 0.371 | 0.060 |

Both full-change paths exceed the original **0.5 ms** budget on both hosts. Even the unchanged path reads source lanes. Copying the same data without arithmetic took 0.627 ms on the package host. With the changed-entity decision, both one-tenth whole-number measurements fit 0.5 ms. The fractional one-tenth case exceeded it on the package host and fit it in Studio. Neither timer establishes the highest supported change rate on another machine.

## Remaining scope

- The all-changed 0.5 ms target remains unmet. The [decision record](../docs/consult/BRIEF-weave-params-open.md) accepts measured G3 costs and budgets the changed entities. Measure representative changes and external anchor traffic before quoting a host-specific capacity.
- G1b covers unbound entities in a mixed world. Earlier .NET mixed-world overhead and the G2 loop instruction result were accepted as measured. The plain-project G1 time comparison above cannot establish either mixed-world parity or a fresh current-head instruction count.
- The optional 16-sample `curve` remains open. P7 latch and pull mode remain conditional on a designer request or a measurement.
