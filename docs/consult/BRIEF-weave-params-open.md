# Weave params: what is still open (brief for a senior reviewer)

Date: 2026-12-02. Plan: `docs/consult/PLAN-weave-params.md`. Section 16 says what is built.
Each item says what blocks it and what decision is needed.

## 1. Who reviews tl#694

- **The chain:** IAFahim/tl#694 (P1, tl core), then IAFahim/tl.unity#71, then IAFahim/sv#138, which re-pins to tl.unity main.
- **What blocks it:** tl's AGENTS.md says the implementer does not approve its own PR. The owner said to launch no more agents.
- **Decision needed:** who reviews #694, or whether the owner waives the rule for it. Until then #71 and #138 stay open and green.

## 2. Backpack rows in the HUD

- **Today:** v4 anchors are single slots. An anchor lane holds slot + 1 (0 = none). So `WeaveHud` shows `Self` and one `Hud` per anchor (the hand), but not a list (the backpack).
- **What's missing:** `TlUiBufferRows` needs a list of item entities. sv has no "contains" relation to read that list from.
- **Options:**
  - a. Items carry an `Owner` lane (slot + 1). Rows are the live entities whose `Owner` is the player. This is one scan per chunk, and it needs a filter in the HUD system.
  - b. A fixed set of anchor lanes, `Bag0` to `BagN`. This needs nothing new, but caps the backpack size.
  - c. A real list or relation in sv. This is new engine work.
- **Decision needed:** which one. b ships today. a fits the "world never knows adapters" rule best.

## 3. Speed gates in Unity (G1, G1b, G3)

- **Today:** they were measured on .NET only (tl#692 receipts). The sv columns Unity job already runs a million-entity bench, which is the natural place for G3: weave on vs off, ns per entity per tick.
- **What blocks it:** a quiet machine. The local machine is shared and busy, and CI runners are noisy.
- **Decision needed:** whether CI numbers with a wide margin are enough, or the gate waits for a quiet run.

## 4. tl.unity.ui gate

- **Today:** IAFahim/tl.unity.ui#1 (`TlUiEntityData<T>`) has never been compiled in Unity. Its .NET tests cover only `com.tl.ui`. The repo has no CI, and local Unity was held by another session's job for hours.
- **Still to do:** run AGENTS.md's gate (compile, EditMode, PlayMode twice, 0 B), then commit the Unity-written `.meta` for `Runtime/Data/TlUiEntityData.cs`.
- **Decision needed:** add a CI job like tl.unity's, or keep this repo local-only.

## 5. Editor items not built (plan section 8)

- **"Chain to sv…" (item 1), the same rows in `ColumnsEntityAuthoring` (item 2) and Undo (item 7).**
  - These write the pack JSON from the editor.
  - Recommendation: keep the TextAsset JSON as the source of truth, because it is what the .NET host and other engines read. Add an editor-only object that holds the rows under `Undo` and writes the JSON on save.
  - Not chosen: making the pack a ScriptableObject would make the JSON second-class.
- **Scrub preview (item 4):** `TlPreview.Record` copies only baked tl entities. It needs a preview hook in tl.unity, plus a fake sv slot with designer-set lanes ("Preview as: template, Dexterity [50]").
- **Built and tested in Unity (#71, #138):**
  - Play-mode live values (item 3)
  - the Weave Overview window (item 5)
  - the item 6 checks
  - the guide table (item 8)

## 6. Process notes

- **sv main checks were red** between 4ba0782 and 750f18a, because the `com.sv.columns` mirror was not synced after a `src/Sv.Columns` change.
  - The cause: `eng/v3-verify.sh` does not run `eng/columns-sync.sh check`.
  - The fix for agents: run all three sync checks (`engine-sync`, `columns-sync`, `tl-plain-sync`) before any push to main. Adding them to `v3-verify.sh` would make this automatic.
- **Two CI scripts were edited** (`eng/unity-ci.sh`, `eng/unity-columns-ci.sh`) so that each tl.unity pin gets its own cache directory. Two branches pinned to different tl.unity commits were sharing one checkout.
  - These directories pile up on the runner (`~/.cache/sv-tl-unity*-<commit>`), and nothing prunes them yet.
- **sv Unity on main went red at 750f18a.** EditMode crashed with a Burst NullReferenceException in `KindPulseClearJob`, and the bench saw compile errors.
  - The cause: the run before it, on #138 with another tl.unity pin, was cancelled mid-run. That killed Unity inside the shared probe project, so the next run started on a broken `Library`.
  - The fix: both scripts now record the pin and whether the last run finished, and delete the probe's `Library` when either differs (bf8f345, main green again). The cost is a fresh import whenever the pin changes.
