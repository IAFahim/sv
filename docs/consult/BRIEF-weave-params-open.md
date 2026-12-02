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
  - every chunk changed: median 2.92 ms. The gate is 0.5 ms, so it is **not met** (.NET was 13 to 17 ms).
  - unchanged chunks: median 0.060 ms. "Unchanged costs 0" is close but not 0: each chunk still reads its source lanes to compare.
  - The way to the gate is commit marks: the sv frame marks the chunks it wrote, and resolve skips the others without reading. That is sv engine work in the step kernels (zero-FMA, pinned digests), so it waits for a decision.
  - **Decision needed:** build commit marks, or accept about 3 ms per million changed entities.
- **G1 in Unity: met for time.** A plain project (nothing chained) is not slower on the params branch.
  - Setup: Unity 7000.0.0a22, Burst, 11 workers, `KindBench` at 1,000,000 entities (the bench's `N` raised from 100,000 in scratch copies only), on the owner's Linux desktop (12 cores, quiet). Two separate projects, tl.unity main 6a9afe9 and params 91b78f1, 3 rounds taken in turn.
  - Medians, main then params: all playing 13.3 and 13.2 ns/entity; a tenth playing 3.8 and 3.7; staggered 13.2 and 13.2; no boundary 13.2 and 13.2 ns/playback. The gate is +2 %.
  - At 100,000 entities: 14.0 and 13.5; 2.7 and 2.7; 13.2 and 13.0; 12.9 and 13.0.
  - Not done: instruction counts in Unity (the gate asks for them too), and a23. The CI box was not usable: another service there took 2 to 3 cores, and switching one project between tl.unity revisions crashed Unity (segfaults, false "compiler errors").
- **Not done for any Unity gate:** Windows (the Unity licence covers two machines and three use it), and a second agent rerunning the headline numbers (plan section 11, rule 16), because the owner said to launch no more agents.
- **G1b:** not met on .NET (+18 to 20 %), because a kind fed by params loses its tables and dense rows for all entities. The fix is a per-entity choice of fast path in tl core, which is under review in tl#694.
- **Decision still open:** whether CI numbers are enough or the gates wait for a quiet machine.

## 4. tl.unity.ui gate (done)

- IAFahim/tl.unity.ui#1 passed the gate on Unity 7000.0.0a23 (llm box): compile clean, EditMode 10/10, PlayMode 28/28 twice. It is merged.
- The sample tests need each sample's **Build** item first. Headless, that is `<Sample>Builder.BuildHeadless`.
- IAFahim/tl.unity.ui#2 (Target, hand and backpack) passed the same gate: compile clean, all 5 samples built, EditMode 10/10, PlayMode 29/29 twice, Hud UI code 0 B. It is merged (70b2b41).
- **Decision still open:** add a CI job like tl.unity's, or keep this repo local-only.

## 5. Editor items (built)

- "Chain…" (item 1), the rows in `ColumnsEntityAuthoring` (item 2), Undo (item 7) and scrub preview (item 4) are in IAFahim/sv#138 and IAFahim/tl.unity#71, green in Unity (#138 at de4ecaa: sv Unity, columns, checks and determinism). The pack JSON stays the source of truth: an editor-only object holds it under Undo and writes the file.
- **UI Builder screenshot: blocked.** A windowed Editor on the llm box stops at the "Unity Editor Software Terms" dialog (terms dated November 17, 2026, Unity 7000.0.0a23). Batch mode never shows it, so every test ran; only the screenshot needs a window.
  - Stand-in: the Unity test `TheGeneratedWeaveHudScreenNamesItsTypeForUiBuilderAndEverySectionPathResolves` (#139) imports `WeaveHud.uxml`, checks `dataSourceType` and resolves `Hand.Health` and `Item.Health`.
  - **Decision needed:** accept the new terms on the box (once, in a window or with the Unity CLI), then the screenshot run can go again.

## 6. P7 (not built)

- The plan makes P7 conditional: a latch only if designers ask for "frozen at clip start", and a pull mode only if a measurement asks for one. Neither has happened.
- A latch changes tl core, which is under review in tl#694. **Decision needed only if** a designer asks for it.

## 7. Process notes

- **sv main checks were red** between 4ba0782 and 750f18a, because the `com.sv.columns` mirror was not synced after a `src/Sv.Columns` change.
  - The cause: `eng/v3-verify.sh` does not run `eng/columns-sync.sh check`.
  - The fix for agents: run all three sync checks (`engine-sync`, `columns-sync`, `tl-plain-sync`) before any push to main. Adding them to `v3-verify.sh` would make this automatic.
- **tl.unity main does not compile on Unity a23 when it is testable.** `Tests/Plain/Generator/Tl.Unity.Generate.Plain.asmdef` still has `noEngineReferences: true`, and a23 adds `GeneratedPlaymodeTestAttribute`, which needs UnityEngine (CS0246). IAFahim/tl.unity#71 fixes it.
- **One CI run on main (2ae0b4b) was broken by this work.** While stopping its own bench on the CI box, the weave session matched processes too broadly and killed the runner's EditMode Unity (`EditMode exit=137 total=0`). A fresh run of the same commit is green (EditMode 51/51). The field notes now say: kill only by your own project path.
- **windows-latest determinism failed once** on a docs-only commit (b802706): `InvarianceTests.AWarmFrameAllocatesNothing` read 1520 B. The commits before and after passed. Tracked in IAFahim/sv#140.
- **Two CI scripts were edited** (`eng/unity-ci.sh`, `eng/unity-columns-ci.sh`) so that each tl.unity pin gets its own cache directory. Two branches pinned to different tl.unity commits were sharing one checkout.
  - These directories pile up on the runner (`~/.cache/sv-tl-unity*-<commit>`), and nothing prunes them yet.
- **sv Unity on main went red at 750f18a.** EditMode crashed with a Burst NullReferenceException in `KindPulseClearJob`, and the bench saw compile errors.
  - The cause: the run before it, on #138 with another tl.unity pin, was cancelled mid-run. That killed Unity inside the shared probe project, so the next run started on a broken `Library`.
  - The fix: both scripts now record the pin and whether the last run finished, and delete the probe's `Library` when either differs (bf8f345, main green again). The cost is a fresh import whenever the pin changes.
