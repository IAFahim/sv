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
  - The v3 reader is `src/Sv.Host/HostParams.cs`, .NET only.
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

## Remaining work and decisions
- G3 counts changed entities under the decision in `docs/consult/BRIEF-weave-params-open.md`, section 0. Full churn exceeded the original budget.
- Cross-pack anchors in Unity have a host binding in `ColumnsWeaveSystem.BindAnchor` (see `docs/UNITY.md`). Run `Sv.Columns.Entities.TlTests.ColumnsWeaveAnchorsTests` for reference parity, removal and replacement, and repeat G3 on the ordinary path.
- v3 weave params in Unity: the v3 reader is .NET only and nothing in Unity resolves or chains v3 params, so studio's sv world (bond's v3 Lego session) cannot be woven. See `0540-v3-weave-params-in-unity.md`.
- The optional 16-sample `curve`.
- P7 (latch, pull mode): only on a designer request or a measurement.
- Unity G1 one-thread row B still needs a post-port comparison. The Unity G1b result alone does not identify the five-round G1 run. Mixed-world .NET G1b and G3 were accepted as measured in the brief, section 0.
- The brief records tl#694 reviewed and merged, tl.unity#72 row B at -1.5%. The runtime and chain editor are in this checkout. The managed integration used the local tl sources. The optional Unity package and editor remain a separate check.
