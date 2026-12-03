# Weave params: what is still open (brief for a senior reviewer)

Date: 2026-12-02. Plan: `docs/consult/PLAN-weave-params.md`. Section 16 says what is built.
Each item says what blocks it and what decision is needed.

## 0. Decisions taken (2026-12-03)

The owner handed the open decisions to the agent on 2026-12-03 ("take decisions for me"). Taken:

- **G3:** accepted as measured. It is not met as written. The gate now counts changed entities, by this decision. Net of the 0.060 ms that unchanged chunks cost, 0.5 ms covers about 1 in 7 entities changing for fractional rules ((0.5 - 0.060) / (3.226 - 0.060) = 0.14) and about 2 in 3 for whole-number rules ((0.5 - 0.060) / (0.713 - 0.060) = 0.67). A vectorisable exact rounding (option b) is not funded. No more kernel work.
- **G1b:** build it now, as a PR stacked on tl#694. tl's AGENTS.md allows stacked review, and a #694 reviewer would flag the +18 to 20 % anyway. Built: IAFahim/tl#695 (section 3).
- **Re-pin:** when tl#694 merges, merge tl.unity#71, re-pin sv#138 to tl.unity main, and merge it. Any session that sees the merge does this.
- **tl#694 review:** still needs one reviewer. The implementer does not approve it, and no new agent is started (owner rule).
- **Windows Unity runs:** skipped. A seat costs money. Linux CI covers the Unity gates; windows-latest covers .NET determinism.
- **CI box terms dialog:** left unaccepted. It only stops a windowed a23 Editor, and nothing needs one now.
- **Second-agent rerun:** dropped. The recipe stays in section 3.
- **Where gates run:** relative gates (G1, G1b, G2) on the owner's quiet Linux desktop under `bench.lock` and `unity.lock`; G3 on the CI box, as before.
- **tl.unity.ui CI job:** not added. It stays local-only; the Unity gate is run by hand before each merge.

## 1. Who reviews tl#694

- **The chain:** IAFahim/tl#694 (P1, tl core), then IAFahim/tl.unity#71, then IAFahim/sv#138, which re-pins to tl.unity main.
- **What blocks it:** tl's AGENTS.md says the implementer does not approve its own PR. The owner said to launch no more agents.
- **Decided (2026-12-03):** it waits for one reviewer. Until then #71 and #138 stay open and green.

## 2. Backpack rows in the HUD (built)

- Items carry an owner lane (slot + 1). `timelines.hud.rows` names a list and its owner lane, and the glue generates a `<Name>Row` buffer plus `ColumnsHudRowsSystem<T>` (IAFahim/sv#139). Rows come in slot order, in Burst, with 0 B warm.
- Cost: owners x slots per frame. Fine for a few players. Many owners, such as every NPC with a bag, would need an index by owner.
- tl.unity.ui: `TlUiBufferRows.Target` and the Hud sample's hand and backpack (IAFahim/tl.unity.ui#2).

## 3. Speed gates in Unity (G1, G1b, G3)

- **G3: not met as written; accepted on the owner's delegation (2026-12-03, section 0).** Measured on the CI box: Ryzen 5 8500G, 16 MB L3 cache. Test: `ColumnsWeaveTests`, Burst, 1,048,576 entities x 4 params, 4 workers. Medians in ms; the gate is 0.5 ms with every chunk changed.

  | case | before #141 | after #141 |
  |---|---|---|
  | fractional rules (3 int, 1 float), every chunk changed | 3.455 | **3.226** |
  | whole-number int rules, every chunk changed | 2.901 | **0.713** |
  | whole-number, a tenth of chunks changed | 0.323 | 0.134 |
  | unchanged chunks | 0.061 | 0.060 |
  | memory floor: the same bytes moved with no math | 0.345 | 0.320 |

  - Fractional rules are the general case (dex x 0.1 + 5). They stay on the exact micros path, with a 64-bit division for every value, so they are about 10 times the floor.
  - #141 (merged) adds an exact fast path for rules whose add, factors and bounds are whole numbers.
    - It sums in whole units, in int32 when the chunk's lane range rules out overflow, and in int64 otherwise.
    - It writes the rules row-major.
    - Results are the same as before. That is tested against `ReferenceParams`, and mutants of each new path fail.
  - Scope of 0.713 ms: in the test, Dexterity is 0 to 96, so every chunk takes the int32 path. A chunk with large lane values falls back to the int64 loop. That fallback has not been timed with the row-major write; the nearest number is 1.483 ms (the int64 loop alone, e33afa3).
  - Where the 0.713 ms goes is not attributed. Timed separately: the floor is 0.320 ms and the int32 math alone is 0.104 ms, which together make about 0.43 ms. The other 0.28 ms is unexplained. Candidates: the world's chunk lane layout, and the snapshot pass.
  - Unchanged chunks cost 0.060 ms, not 0: each chunk still reads its source lanes to compare. Commit marks could remove that read. They would save at most 0.06 ms and add a risk of stale values (a missed mark), so I recommend against them.
  - Kernel work for G3 stops here.
  - **Decided (2026-12-03):** (a) accept about 3.2 ms per million changed entities for fractional rules (0.36 ms when a tenth change) and 0.7 ms for whole-number rules. The gate counts changed entities. Not taken: (b) a vectorisable exact rounding, for example a fixed-point multiply that avoids the division.
- **G1 in Unity: instructions met; time met at 11 workers; one-thread row B +7.6 % still open.** A plain project (nothing chained) runs the same instructions on the params branch. These numbers are for tl.unity params head 91b78f1. Row B stays open until the Unity G1b port changes that loop; then G1 is measured again, with row B on one thread over 5 or more rounds.
  - Setup: Unity 7000.0.0a22, Burst, 11 workers, `KindBench` at 1,000,000 entities (the bench's `N` raised from 100,000 in scratch copies only), on the owner's Linux desktop (12 cores, quiet). Two separate projects, tl.unity main 6a9afe9 and params 91b78f1, 3 rounds taken in turn.
  - Medians, main then params: all playing 13.3 and 13.2 ns/entity; a tenth playing 3.8 and 3.7; staggered 13.2 and 13.2; no boundary 13.2 and 13.2 ns/playback. The gate is +2 %.
  - At 100,000 entities: 14.0 and 13.5; 2.7 and 2.7; 13.2 and 13.0; 12.9 and 13.0.
  - Instructions (2026-12-03): the same two projects, Unity a22, Burst, 0 workers so one thread runs every step. `perf stat -e instructions:u` counted only the measured steps (switched on and off through `--control fifo`). 2 rounds taken in turn. This run took `_work/unity.lock`.
  - Means, main then params: all playing 253.811 G and 253.809 G (-0.001 %); a tenth playing 42.706 G and 42.705 G (0.000 %); staggered 253.921 G and 253.833 G (-0.034 %); no boundary 253.908 G and 254.034 G (+0.050 %). Rounds differ by up to 0.063 %. The gate is +2 %.
  - One-thread times from the same run, for the record: all playing 76.7 and 76.6 ns/entity; staggered 75.5 and 76.5; no boundary 77.3 and 78.9; a tenth playing 23.6 and 25.4 (+7.6 %). The tenth-playing gap has equal instructions, so it is not extra work. The time gate is judged on the 3-round 11-worker run above (3.8 and 3.7). To check it, rerun row B on one thread with more rounds.
  - Not done: a23. The CI box was not usable: another service there took 2 to 3 cores, and switching one project between tl.unity revisions crashed Unity (segfaults, false "compiler errors").
- **Skipped by decision (2026-12-03), for every Unity gate:**
  - Windows. The Unity licence covers two machines and three use it; the last Windows Unity job (sv `windows-player`, 2026-12-01) ended with exit 198, no licence.
  - A second agent rerunning the headline numbers (plan section 11, rule 16). The owner said to launch no more agents. The recipe is below, so it is one step for whoever reruns.
- **Rerun recipe:**
  - Take `_work/unity.lock` first (owner rule 6).
  - G1 in Unity, time: make two scratch projects with the manifest of the local tl.unity probe, `com.tl.unity` pointing at `git archive` copies of tl.unity main and of the params head. In both copies set `const int N = 1000000;` in `Tests/Kinds/Bench/KindBench.cs`. Import each project once. Then run 3 rounds in turn: `Unity -batchmode -quit -projectPath <project> -executeMethod KindGame.KindBench.RunBatch -kindsBench <log>`, and compare the medians of rows A, B, C and D.
  - G1 in Unity, instructions: in the same scratch copies, make `KindBench` write `enable` before and `disable` after the measured steps to a FIFO, and wait for the ack. Run each row under `perf stat -e instructions:u -x, --control fifo:<ctl>,<ack> -D -1 -- Unity ...` with 0 job workers.
  - G3: run sv's `sv Unity columns` workflow on #138 (a push, or `gh workflow run unity-columns.yml --ref feat/0536-weave-unity`) and read the `SVCOLUMNS G3` line.
- **G1b on .NET: met when no entity has params; not met in a mixed world.** IAFahim/tl#695, stacked on tl#694.
  - The change: fed kinds keep their span and pulse tables. The bound copy reads the tables only for entities without a param layout. While any entity has params, fed pulses travel as entries and fused runs with a fed kind step aside. An entity with params never goes dense. No public API change; 258 bytes of the `src` budget left.
  - Bench `benchmarks/ParamsFed` (params test game, 1M entities, one timeline, hash-checked), instructions per tick against the rebaked library, tl#694 then tl#695:
    - no entity bound: `loop` +111.5 % to +0.0 %, `act` +101.0 % to +0.0 %;
    - half bound: +129.4 % to +116.6 %, +115.5 % to +100.5 %;
    - every entity bound: +134.5 % to +133.7 %, +118.6 % to +118.3 %.
  - G1 (KindShape, nothing chained) against tl#694, instructions only: +0.023 %, +0.51 % (spread 1.5 %), -0.043 %, same hashes. Time not measured.
  - G2 (a bound visit over the per-entity path, `chained-all` against `rebaked-off`): `loop` +22.7 % to +22.3 %, `act` +5.7 % to +5.6 %. Unchanged, and `loop` is still over the +15 % gate. The cause is not known yet: dense mode is not it (the baseline has none either). Candidates: the tick pass runs `DenseRange` with no dense entity because Sway keeps its tables, and `ParamRows.Copy` on every visit. tl#694's other G2 measure (against the same library's plain path) no longer applies, because that path now has its tables.
  - In a mixed world, entities without params still cost about +99 % (`loop`) and +83 % (`act`). About 95 % of that is the fused run falling back to per-kind loops. The fix (the fused run skips entities with a layout; the bound copies run for only those) needs about 600 bytes of generator source, more than the 258 left. A budget raise is the tl reviewer's call, listed in tl#695.
  - Unity: not done, by decision (2026-12-03). tl.unity gates fed kinds in its own `KindIndex` (`ChainedKinds`) and generators. The port waits for the tl#695 review, because its core approach is not reviewed yet; a mixed-world fused step, if the budget raise is granted, would come on top. It then goes in a tl.unity PR stacked on #71. tl#695 CI is green.
- **Decided (2026-12-03):** relative gates run on the quiet desktop, G3 on the CI box.

## 4. tl.unity.ui gate (done)

- IAFahim/tl.unity.ui#1 passed the gate on Unity 7000.0.0a23 (llm box): compile clean, EditMode 10/10, PlayMode 28/28 twice. It is merged.
- The sample tests need each sample's **Build** item first. Headless, that is `<Sample>Builder.BuildHeadless`.
- IAFahim/tl.unity.ui#2 (Target, hand and backpack) passed the same gate: compile clean, all 5 samples built, EditMode 10/10, PlayMode 29/29 twice, Hud UI code 0 B. It is merged (70b2b41).
- **Decided (2026-12-03):** no CI job for now; the repo stays local-only.

## 5. Editor items (built)

- "Chain…" (item 1), the rows in `ColumnsEntityAuthoring` (item 2), Undo (item 7) and scrub preview (item 4) are in IAFahim/sv#138 and IAFahim/tl.unity#71, green in Unity (#138 at de4ecaa: sv Unity, columns, checks and determinism). The pack JSON stays the source of truth: an editor-only object holds it under Undo and writes the file.
- **UI Builder picker: shown** in `docs/consult/weave-params-ui-builder-picker.png`.
  - What it shows: tl.unity.ui's Hud sample in UI Builder (Unity 7000.0.0a22, on a hidden X display on the owner's desktop). The `handHealth` label's text binding inherits the data source type `HudSample.ItemHud` from the hand section, and its path picker lists Health, MaxHealth and HealthFraction.
  - The sample's struct has the shape sv generates. sv's own generated `WeaveHud.uxml` is checked by the #139 Unity test, not pictured.
  - On the CI box a windowed a23 Editor still stops at the new Unity Editor Software Terms dialog. Left unaccepted by decision (section 0): nothing needs a windowed Editor there now.

## 6. P7 (not built)

- The plan makes P7 conditional. Section 12, item 9: "**P7, if wanted.** Latch, and a pull mode only if a measurement asks for it." No designer has asked for "frozen at clip start", and no measurement asks for a pull mode.
- A latch changes tl core, which is under review in tl#694. **Decision needed only if** a designer asks for it.

## 7. Process notes

- **sv main checks were red** between 4ba0782 and 750f18a, because the `com.sv.columns` mirror was not synced after a `src/Sv.Columns` change.
  - The cause: `eng/v3-verify.sh` does not run `eng/columns-sync.sh check`.
  - The fix for agents: run all three sync checks (`engine-sync`, `columns-sync`, `tl-plain-sync`) before any push to main. Adding them to `v3-verify.sh` would make this automatic.
- **tl.unity main does not compile on Unity a23 when it is testable.** `Tests/Plain/Generator/Tl.Unity.Generate.Plain.asmdef` still has `noEngineReferences: true`, and a23 adds `GeneratedPlaymodeTestAttribute`, which needs UnityEngine (CS0246). IAFahim/tl.unity#71 fixes it.
- **The local Unity runs of this work (the G1 time bench and the screenshot) did not take `_work/unity.lock`** (owner rule 6). Another session's Editor (bond) started during the screenshot run. Nothing collided (separate projects, a hidden display), but the rule was missed. The G1 instruction run did take it. It found the lock left over from 01:04 with its holder gone and no Unity running, removed it, then took it.
- **One CI run on main (2ae0b4b) was broken by this work.** While stopping its own bench on the CI box, the weave session matched processes too broadly and killed the runner's EditMode Unity (`EditMode exit=137 total=0`). A fresh run of the same commit is green (EditMode 51/51). The field notes now say: kill only by your own project path.
- **windows-latest determinism failed once** on a docs-only commit (b802706): `InvarianceTests.AWarmFrameAllocatesNothing` read 1520 B. The commits before and after passed. Tracked in IAFahim/sv#140.
- **Two CI scripts were edited** (`eng/unity-ci.sh`, `eng/unity-columns-ci.sh`) so that each tl.unity pin gets its own cache directory. Two branches pinned to different tl.unity commits were sharing one checkout.
  - These directories pile up on the runner (`~/.cache/sv-tl-unity*-<commit>`), and nothing prunes them yet.
- **sv Unity on main went red at 750f18a.** EditMode crashed with a Burst NullReferenceException in `KindPulseClearJob`, and the bench saw compile errors.
  - The cause: the run before it, on #138 with another tl.unity pin, was cancelled mid-run. That killed Unity inside the shared probe project, so the next run started on a broken `Library`.
  - The fix: both scripts now record the pin and whether the last run finished, and delete the probe's `Library` when either differs (bf8f345, main green again). The cost is a fresh import whenever the pin changes.
