# Weave params: what is still open (brief for a senior reviewer)

Date: 2026-12-02. Plan: `docs/consult/PLAN-weave-params.md`. Section 16 says what is built.
Each item says what blocks it and what decision is needed.

## 1. Who reviews tl#694

- **The chain:** IAFahim/tl#694 (P1, tl core), then IAFahim/tl.unity#71, then IAFahim/sv#138, which re-pins to tl.unity main.
- **What blocks it:** tl's AGENTS.md says the implementer does not approve its own PR. The owner said to launch no more agents.
- **Decision needed:** who reviews #694, or whether the owner waives the rule for it. Until then #71 and #138 stay open and green.

## 2. Backpack rows in the HUD (built)

- Items carry an owner lane (slot + 1). `timelines.hud.rows` names a list and its owner lane, and the glue generates a `<Name>Row` buffer plus `ColumnsHudRowsSystem<T>` (IAFahim/sv#139). Rows come in slot order, in Burst, with 0 B warm.
- Cost: owners x slots per frame. Fine for a few players. Many owners, such as every NPC with a bag, would need an index by owner.
- tl.unity.ui: `TlUiBufferRows.Target` and the Hud sample's hand and backpack (IAFahim/tl.unity.ui#2).

## 3. Speed gates in Unity (G1, G1b, G3)

- **G3, measured on the CI box** (`ColumnsWeaveTests`, Burst, 1,048,576 entities x 4 params, 4 workers):
  - every chunk changed: median 2.904 ms. The gate is 0.5 ms, so it is **not met** (.NET was 13 to 17 ms).
  - a tenth of chunks changed: median 0.321 ms.
  - unchanged chunks: median 0.058 ms. "Unchanged costs 0" is close but not 0: each chunk still reads its source lanes to compare.
  - memory floor: median 0.339 ms. A Burst job on 4 workers that moves the same bytes as an every-chunk-changed resolve (source lanes, snapshot, 16 MB of values) and does no math.
  - The floor is below the gate, so the gap is arithmetic, not bandwidth. The next step is a faster kernel, not commit marks. Commit marks would save at most the 0.058 ms of the unchanged frame and add a correctness risk (a missed mark means a stale value), so I recommend against them.
- **G1 in Unity: met for time.** A plain project (nothing chained) is not slower on the params branch.
  - Setup: Unity 7000.0.0a22, Burst, 11 workers, `KindBench` at 1,000,000 entities (the bench's `N` raised from 100,000 in scratch copies only), on the owner's Linux desktop (12 cores, quiet). Two separate projects, tl.unity main 6a9afe9 and params 91b78f1, 3 rounds taken in turn.
  - Medians, main then params: all playing 13.3 and 13.2 ns/entity; a tenth playing 3.8 and 3.7; staggered 13.2 and 13.2; no boundary 13.2 and 13.2 ns/playback. The gate is +2 %.
  - At 100,000 entities: 14.0 and 13.5; 2.7 and 2.7; 13.2 and 13.0; 12.9 and 13.0.
  - Not done: instruction counts in Unity (the gate asks for them too), and a23. The CI box was not usable: another service there took 2 to 3 cores, and switching one project between tl.unity revisions crashed Unity (segfaults, false "compiler errors").
- **Not done for any Unity gate:**
  - Windows. The Unity licence covers two machines and three use it; the last Windows Unity job (sv `windows-player`, 2026-12-01) ended with exit 198, no licence.
  - A second agent rerunning the headline numbers (plan section 11, rule 16), because the owner said to launch no more agents. The recipe is below, so it is one step for whoever reruns.
- **Rerun recipe:**
  - Take `_work/unity.lock` first (owner rule 6).
  - G1 in Unity: make two scratch projects with the manifest of the local tl.unity probe, `com.tl.unity` pointing at `git archive` copies of tl.unity main and of the params head. In both copies set `const int N = 1000000;` in `Tests/Kinds/Bench/KindBench.cs`. Import each project once. Then run 3 rounds in turn: `Unity -batchmode -quit -projectPath <project> -executeMethod KindGame.KindBench.RunBatch -kindsBench <log>`, and compare the medians of rows A, B, C and D.
  - G3: run sv's `sv Unity columns` workflow on #138 (a push, or `gh workflow run unity-columns.yml --ref feat/0536-weave-unity`) and read the `SVCOLUMNS G3` line.
- **G1b:** not met on .NET (+18 to 20 %), because a kind fed by params loses its tables and dense rows for all entities.
  - The fix, designed and ready to build once tl#694 merges: per word of 64 entities, keep a mask of the entities that play a chained timeline for the kind, updated when playback starts or stops. The generated kind loop runs the plain path over `active & ~chained` and the bound twin over `active & chained`. Tables, dense rows and pulse hits stay on for the plain entities. The cost is one load and one AND per 64 entities.
  - It touches `KindStore` (drop the per-kind `_boundKinds` gating), both generators (`Tl.Gen.CSharp` `SystemEmitter` and `Tl.Gen.Unity`), and needs G1, G1b and G2 measured again on .NET with the tl#692 method, then in Unity.
  - Not stacked on #694 now, because it changes the same core files that are under review.
- **Decision still open:** whether CI numbers are enough or the gates wait for a quiet machine.

## 4. tl.unity.ui gate (done)

- IAFahim/tl.unity.ui#1 passed the gate on Unity 7000.0.0a23 (llm box): compile clean, EditMode 10/10, PlayMode 28/28 twice. It is merged.
- The sample tests need each sample's **Build** item first. Headless, that is `<Sample>Builder.BuildHeadless`.
- IAFahim/tl.unity.ui#2 (Target, hand and backpack) passed the same gate: compile clean, all 5 samples built, EditMode 10/10, PlayMode 29/29 twice, Hud UI code 0 B. It is merged (70b2b41).
- **Decision still open:** add a CI job like tl.unity's, or keep this repo local-only.

## 5. Editor items (built)

- "Chain…" (item 1), the rows in `ColumnsEntityAuthoring` (item 2), Undo (item 7) and scrub preview (item 4) are in IAFahim/sv#138 and IAFahim/tl.unity#71, green in Unity (#138 at de4ecaa: sv Unity, columns, checks and determinism). The pack JSON stays the source of truth: an editor-only object holds it under Undo and writes the file.
- **UI Builder picker: shown** in `docs/consult/weave-params-ui-builder-picker.png`.
  - What it shows: tl.unity.ui's Hud sample in UI Builder (Unity 7000.0.0a22, on a hidden X display on the owner's desktop). The `handHealth` label's text binding inherits the data source type `HudSample.ItemHud` from the hand section, and its path picker lists Health, MaxHealth and HealthFraction.
  - The sample's struct has the shape sv generates. sv's own generated `WeaveHud.uxml` is checked by the #139 Unity test, not pictured.
  - On the CI box a windowed a23 Editor still stops at the new Unity Editor Software Terms dialog. Accepting it is the owner's call.

## 6. P7 (not built)

- The plan makes P7 conditional. Section 12, item 9: "**P7, if wanted.** Latch, and a pull mode only if a measurement asks for it." No designer has asked for "frozen at clip start", and no measurement asks for a pull mode.
- A latch changes tl core, which is under review in tl#694. **Decision needed only if** a designer asks for it.

## 7. Process notes

- **sv main checks were red** between 4ba0782 and 750f18a, because the `com.sv.columns` mirror was not synced after a `src/Sv.Columns` change.
  - The cause: `eng/v3-verify.sh` does not run `eng/columns-sync.sh check`.
  - The fix for agents: run all three sync checks (`engine-sync`, `columns-sync`, `tl-plain-sync`) before any push to main. Adding them to `v3-verify.sh` would make this automatic.
- **tl.unity main does not compile on Unity a23 when it is testable.** `Tests/Plain/Generator/Tl.Unity.Generate.Plain.asmdef` still has `noEngineReferences: true`, and a23 adds `GeneratedPlaymodeTestAttribute`, which needs UnityEngine (CS0246). IAFahim/tl.unity#71 fixes it.
- **The local Unity runs of this work (the G1 bench and the screenshot) did not take `_work/unity.lock`** (owner rule 6). Another session's Editor (bond) started during the screenshot run. Nothing collided (separate projects, a hidden display), but the rule was missed.
- **One CI run on main (2ae0b4b) was broken by this work.** While stopping its own bench on the CI box, the weave session matched processes too broadly and killed the runner's EditMode Unity (`EditMode exit=137 total=0`). A fresh run of the same commit is green (EditMode 51/51). The field notes now say: kill only by your own project path.
- **windows-latest determinism failed once** on a docs-only commit (b802706): `InvarianceTests.AWarmFrameAllocatesNothing` read 1520 B. The commits before and after passed. Tracked in IAFahim/sv#140.
- **Two CI scripts were edited** (`eng/unity-ci.sh`, `eng/unity-columns-ci.sh`) so that each tl.unity pin gets its own cache directory. Two branches pinned to different tl.unity commits were sharing one checkout.
  - These directories pile up on the runner (`~/.cache/sv-tl-unity*-<commit>`), and nothing prunes them yet.
- **sv Unity on main went red at 750f18a.** EditMode crashed with a Burst NullReferenceException in `KindPulseClearJob`, and the bench saw compile errors.
  - The cause: the run before it, on #138 with another tl.unity pin, was cancelled mid-run. That killed Unity inside the shared probe project, so the next run started on a broken `Library`.
  - The fix: both scripts now record the pin and whether the last run finished, and delete the probe's `Library` when either differs (bf8f345, main green again). The cost is a fresh import whenever the pin changes.
