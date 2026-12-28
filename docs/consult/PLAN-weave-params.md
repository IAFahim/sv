# Weave params: any clip value or UI value can come from sv

Current checks: [0536](../../issues/0536-weave-params.md) records the one-thread replay, cross-pack anchors and four-worker costs. [0540](../../issues/0540-v3-weave-params-in-unity.md) records the v3 Unity and Studio results. The original estimates and experiments below describe the revisions being measured.

Status: plan, 2026-12-02. Revised after a council of two reviewers (engine, and designer + UI). At the time of the plan, the experiments were in `weave-params-experiment/` beside this file (section 10). The senior brief is `SENIOR-BRIEF-weave-params.md`.

## 1. The short answer

- **Yes, one layer on top does it.** Gameplay code stays the same. A track still reads `frame.Clip.Height`. tl swaps in the entity's own value just before that code runs.
- **One field, two ways to fill it.** On the clip, `Height` is `5`, or it is chained (⛓) to a **param**. The param falls back to 5 when an entity has no source for it. Each sv template says where its value comes from: the player uses `Dexterity x 0.1 + 2`, the goblin has no row and keeps 5. Same timeline, same field, no copies, no second field.
- **bool works the same way.** Teleport `ComeBack` chains to `can_come_back`. Its source is the condition `CanGoBackAfterTeleport == 1`, written in the same text sv rules already use.
- **Small sums are allowed; ordered rules are not.**
  - A source may add up to 4 values (`Dex x 0.1 + ArmorBonus − Weight`), then clamp and take a min or max.
  - Damage types, immunity, the order armor applies in, power from gear: these depend on order, and sv's rules already run them in a fixed order (`deny`, `scale`, `convert`, `absorb`, `flow`, `bounds`). A param only reads the finished values.
- **UI uses the same names.** In UI Builder you pick `Hand.Health`, `Self.Health_Percent` or `Backpack.Weight` from the list. The HUD data types are generated from the sv pack.
- **The designer works in one place.** Click ⛓ on the clip field, then pick template, value and math in a small panel. In Play mode the field shows `7.0 ← Dexterity 50 x 0.1 + 2`, or the reason it fell back (`goblin: no source, default 5`).
- **It moves to other engines.** Param sources are plain JSON in the sv pack. A generic kernel (netstandard2.1 C#, no Unity types) runs them on any host. Only the Inspector parts and the UI Toolkit data are Unity's.
- **Tested today in .NET:**
  - Every-tick fields bind correctly.
  - Clip-boundary pulses are shared by every entity, so a bound pulse needs one tl change. With it, it bound correctly.
  - The hook costs about 1.7 % instructions on clips that bind nothing.
- **What the council found still open:**
  - tl has more shared fast paths that would silently skip a param: precombine, dense rows, Unity's load-time `Fold`.
  - The rounding must be exact.
  - Rollback must rewind tl and sv together.
  - All of these are in the plan, behind a test gate (G0) that runs before any tl code changes.
- **Needs your yes** (section 13): tl's JSON and library format, tl's generator and runtime, tl.unity's clip Inspector and settings, the sv pack's `params` section, and a new entity-bound data source in tl.unity.ui.

## 2. Words (frozen before P1, rule 14)

| Word | Means | Lives in |
|---|---|---|
| param | a named, typed per-entity input that a clip field can be chained to, with the clip's own value as its default | tl (declared in Project Settings > Tl beside the channel names; exported to `tl.project.json`) |
| source | where one template's param value comes from: up to 4 sv values, math, or a condition | sv pack, `timelines.params` |
| anchor | another entity whose sv values a source or HUD may read (hand, backpack) | an sv lane holding that entity's slot + 1 |
| HUD data | generated UI Toolkit data: the values of a focused entity and its anchors | tl.unity.ui data source plus generated property bags |
| Weave | the generated glue between tl, sv and UI (the name from `layers-and-library-roles.md`) | glue in the host |

The word "bind" is avoided in names, because UI Toolkit bindings and `Bind(World)` already use it. "view" is avoided because Tl UI Entity Views and `ColumnView` already use it.

## 3. The picture

```
fixed step k (one clock, as the sv + tl.unity pairing already runs it)

  tl tick k ──► track code reads frame.Clip.X ──► kind Apply ──► outbox sends
       ▲               (X already swapped in)                          │
       │                                                               ▼
  param rows ◄── Weave resolve (pure, no state) ◄── sv frame k commits lanes
  (per entity)                                              │
       │                                                    ▼
       └── read by tl at tick k+1                 HUD data (focused entity)
```

- The order is sv frame k, then resolve, then tl tick k+1: one frame of lag. This is the standing decision from the Weave study (B9).
- Resolve holds no state, so after a rewind it simply runs again (section 7).

## 4. Where each kind of wish goes

| The designer wants | Where | How |
|---|---|---|
| jump height grows with Dexterity | param source | `Dexterity x 0.1 + 2` |
| jump height = Dex x 0.1 + armor bonus − weight | param source | up to 4 terms, then clamp |
| teleport may come back when an intrinsic is 1 | param source (bool) | condition `CanGoBackAfterTeleport == 1` |
| allowed if A and not B | param source (bool) | condition `A > 0 and not event Stunned` |
| goblin keeps 5 | nothing | no row for goblin → the clip's own 5 |
| damage types combined, immunity, armor order, gear power | sv rules | `deny`/`denyByMask`, `scale`, `convert`, `absorb`, `flow`, `bounds` (v4); gates, absorb, shaping (v3) |
| anything that reacts per hit or must keep its own state | sv rules or game code | not a param |
| show hand health | HUD data | UI Builder path `Hand.Health` |
| health bar | HUD data | `Self.Health_Percent` (generated for every lane with a `bounds` ceiling, or any `A/B` pair the HUD lists) |
| backpack contents | HUD rows | generated `TlUiBufferRows` over the backpack's item entities |
| play a timeline when Stunned starts | existing glue | `timelines.starts` |

The rule: **a source is pure and stateless.**
- It reads the lanes of one frame and does exact math on them.
- It never depends on the order things happened in, and never keeps memory between frames.
- Anything order-dependent or stateful is game logic, and goes into sv.

This keeps one editable home per value (rule 21) and keeps resolve one pass per chunk.

## 5. The pieces (each a layer with the five properties of rule 19)

| Layer | Library | Job | Input → output | Alone-test | Preview | Reference form |
|---|---|---|---|---|---|---|
| params | tl | swap chained clip fields with the entity's param value before any track, Fold or event code reads the clip | library + param rows → frames | a run with params equals the same run on a library rebaked with that entity's values written as raw bits | `tl decode` writes `{"param", "default"}` back; a trace of swapped fields | the rebaked library (shown in section 10) |
| resolve | glue | turn sv lanes into param rows | pack sources + sv view → param rows | entity order, chunk split and worker count do not change the rows; the kernel equals the reference | `sv params dump`: `entity 17 player: jump_height = 7.0 ← Dexterity 50 x 0.1 + 2`; the same text in the Inspector in Play mode | `ReferenceParams`: reads the pack JSON and calls `Get` per lane |
| HUD data | glue → tl.unity.ui | copy the lanes of a focused entity and its anchors into a property bag | sv view + focus + anchors → HUD struct | the struct's bytes equal `Get` per lane | the struct as JSON | `Get` per lane |

### 5.1 tl params (generic: tl never sees an sv name)

**Declaring.** In Unity, params sit in Project Settings > Tl next to the channel names (`TlProjectSettings`). They export to `tl.project.json` as `"params": [{"name": "jump_height", "type": "float"}]`. Types are `float`, `int` and `bool`; an enum field takes an `int` param. Ids are keyed by name, so a settings edit that `TlDirectorBaker` does not track can never shift them.

**Clip data.** A chained field is written `"Height": {"param": "jump_height", "default": 5}`. The bake checks the type, and an unknown name fails the bake. `TlExport.ImportJson`/`Fill` must read this form back.

**Unity clip mirror.**
- The generated field stays exactly as it is (`public float Height;`, `UnityMirrorEmitter.cs:108`), so no `.playable` loses data.
- A hidden sibling field `Height_Param` holds the param name. `TlClipEditor` draws the pair as one row: `[ 5.0 ] [⛓ jump_height]`, with `[CanEditMultipleObjects]`.

**Library format.**
- Params go in a sidecar section, following the kind-section precedent in `library-layout.md`: a header version bump, `Reserved` words for offset and length. A library that uses no params stays byte-identical, and every pinned hash holds.
- Entries are keyed by (manifest timeline, slot row, field offset and width), never by value-pool index, because identical defaults share one pool value.
- Every step of a multi-stage window is stamped.
- The section also stores the declarations, so `tl decode` round-trips them.
- A single-`.tlb` bake that uses params is an error.
- Unity's runtime-assembled libraries (`TlLibrary.cs`) carry the section in `LibraryPart`.

**Runtime step data.**
- `LibraryStep` gets `FirstBind`, `SecondBind` and a bound bit. They fit in the 6 padding bytes before `FoldLane`; `sizeof` stays 64 (measured).
- Field order is the ABI, so this is `AbiVersion` 3 → 4. `library-view-abi.md` is stale and still says v2.
- The struct has three copies: tl, tl.unity `Core`, `external/tl-kinds`. `ViewBuilder.cs` and sv's vendored `Tl.Gen.Plain.dll` change too.

**Param rows.**
- One layout per template: a layout id, then that template's slots. A table per layout maps param to slot.
- A library may declare many params. Each template uses at most 31.
- A "has params" bit sits in a word tl already loads, so an entity without params never touches a row.
- On .NET the `KindStore` owns the rows. In Unity they are job data, never a static (rule 23).

**Generator (the split path, measured).**
- Today's `Frame_N` stays as it is.
- New: `Frame_N_Bound` patches the first and second clip copies before the blend. A straight-line `Patch_N` does one test per chainable field, with no loop and no switch.
- The call site picks with `if ((def->FirstBind | def->SecondBind) == 0)`.
- The same change goes into `Tl.Gen.CSharp`, `Tl.Gen.Unity` (Burst) and the vendored `Tl.Gen.Plain`.

**Every shared fast path reads the bound bit.** Otherwise the param is silently skipped. Council 1 traced each path in the source:

| Path | Today | With a bound step |
|---|---|---|
| `[Feeds]` span walk, entry walk (with `KindRules.Due`), foreign-feed entries, `OnClipStart`/`OnClipEnd`/`ExecuteActive`, close loop, `__PChunk` workers | per entity | covered by the split call site |
| pulse table (`KindPulses_N.Evaluate`; `RouteEvents` `KindRules.cs:397-410`, `Backfill`, dense hit push `KindStore.Dense.cs:288-292`) | one value per (timeline, tick), chosen per kind | keep the hits, and re-evaluate bound cells per entity inside the hit loop, so the apply order holds (`Tl.Core`) |
| precombined spans (`EmitValueWalk` `SystemEmitter.cs:584-601`; Fused/Small/Dense 407-510) | one combined row per (timeline, tick, kind); `RowOf == null` silently `continue`s | the whole (timeline, tick, kind) cell is evaluated per entity in authored order, so float `Combine` keeps its bits |
| dense rows (#673) | no per-entity evaluator | a cell with a bound step is not dense-eligible |
| Unity `Fold` (`TimelineWorld.Library.cs:480-539`, `UnityKindJobEmitter.cs:1902-1925`) | baked into `FoldLane` at load | the loader leaves `FoldLane` null on bound steps |
| horizon, `KindCalm`, lazy ticks | event bits only | nothing |
| markers, track settings, `TlCurve`, `TlText`, `TimelineId` | n/a | chaining them is a bake error in v1 |

To keep this list from rotting, every new shared fast path in tl gets the same check from a test that runs it over a library with params (G0).

### 5.2 Param sources (sv pack)

```json
"timelines": {
  "anchors": { "hand": { "lane": "HandSlot", "pack": "items" }, "backpack": { "lane": "BackpackSlot", "pack": "bags" } },
  "params": {
    "jump_height":   { "player": { "terms": [ ["self.Dexterity", "0.1"], ["self.ArmorBonus", "1"], ["self.Weight", "-0.5"] ],
                                   "add": "2", "clamp": ["1", "12"] } },
    "can_come_back": { "*": { "when": "CanGoBackAfterTeleport == 1" } },
    "hand_heavy":    { "*": { "from": "hand.Weight", "atLeast": 10 } }
  },
  "hud": { "lanes": ["Health", "MaxHealth", "Weight"], "percent": [ ["Health", "MaxHealth"] ] }
}
```

- **Rows are per template.** `"*"` means every template. A template with no row leaves the param unset, so the clip's default applies.
- **Number sources:** up to 4 `terms` of `anchor.lane x rational`, then `add`, `clamp`, `min`/`max` and an optional 16-sample `curve`.
- **Bool sources:**
  - `when` is condition text parsed by sv's existing v4 parser (`"Health < 30% of MaxHealth and not event Dead"`). That grammar reads only the entity's own lanes.
  - An anchored bool in v1 is a single-lane compare: `{"from": "hand.Weight", "atLeast": 10}`.
  - Extending the grammar to `hand.Weight` is optional, and is a yes item.
- **Anchors** are lanes the pack declares (section 5.4).
- **v3 packs** use the same JSON with stat, intrinsic and event names. A stat's `scale` is applied inside the exact math.
- **Exact math, one rounding.**
  - Terms are exact decimals held as integers over 10^6, with zero FMA.
  - There is no Int128: `Sv.Columns` targets netstandard2.1 (C# 9), and Burst support is unverified. Instead, the validator proves from the int32 lane range, the term count (at most 4) and the coefficient sizes that the int64 sum cannot overflow. A pack that could overflow is a compile error.
  - A float result is the correctly rounded float of the exact rational (ties to even), computed by an integer routine. It is not `(float)(double)`, and not Q16.16, which council 1 showed breaks the reference.
  - An int result rounds half to even and saturates at int32. The validator warns when the range can saturate.
  - Every host and every Burst float mode gives the same bits.
- Checked by name, the way `cards`, `outbox` and `starts` are. It changes nothing in the compiled sv world.

### 5.3 Resolve: data, not compiled code

- Sources are **baked data**, read from the pack `TextAsset`. `ColumnsWorldAuthoring` already calls `DependsOn(Pack)`, so editing 0.1 to 0.2 rebakes the SubScene. There is no regenerate step and no domain reload (council 2, F6).
- **One generic kernel** (netstandard2.1, C# 9, Burst-safe, in `Sv.Columns`) runs over a compact source table. Per 64-row chunk and per bound term it makes one pass over the lane.
  - Measured, a hand-specialized 2-param pass: 2.4 ms per 1M entities, against 4.2 to 8.0 ms reading per entity.
  - The generic kernel, with its correct-rounding routine, is projected, not measured. G3 is not yet met.
- It **skips** chunks of templates with no rows, and chunks whose source lanes did not change. Commit marks those, and the skip is in v1 (council 1, F8).
- **Generated code is limited to:** param id constants, HUD data types, and the Unity systems. They are generated from a Unity menu or `sv pack --glue tl`, stamped with the pack hash, and flagged when stale.
- **Unity:** `WeaveResolveSystem` runs in `ColumnsEventGroup` inside `ColumnsFixedStepGroup`, chained on the sv Burst host's job handle. `ColumnsStepSystem` is the render-clock system, and `UpdateAfter` across groups is ignored with a warning (rule 22). It also resolves on spawn, before the first tl tick.
- **sv API addition:** a read-only lane pointer per chunk on `ColumnView`. Today `ChunkLanes` is private.

### 5.4 Anchors (hand, backpack)

- **An anchor is an sv lane holding the target's slot + 1** (0 = none), the existing outbox `Aim` convention. It is part of sv's state, history and digest, so rollback restores it.
- In Unity the authoring holds an `Entity` reference wired in the Inspector (rule 10). Slots exist only after `world.Spawn` at runtime (`ColumnsStepSystem.cs:181-189`). So a system writes slot + 1 with `Set` between frames, once both entities have spawned (council 2, F2).
- Gear changes write the lane through sends or game commands. It is never looked up by name.
- An anchor into another pack also names that pack's world, and that world steps first in the fixed step.

## 6. UI (tl.unity.ui)

- **Generated HUD data.** `[GeneratePropertyBag]` structs: one per pack with the lanes the pack's `hud` lists, as `int`, or as `float` for v3 stats with the scale already applied. They include events as `bool` and `<A>_Percent` for listed pairs and `bounds` ceilings. A root `WeaveHud` holds `Self`, `Hand`, `Backpack` and the entity's `Params`.
- **No converter chain needed.** Values arrive in the type the screen shows (Unity: "source and destination types must match perfectly"). The existing `tl-integer`, `tl-percent` and `tl-visible` converters apply as they do today. There is no `sv-fixed` converter.
- **Focus per data source, not one per world** (council 2, F3; rule 23). tl.unity.ui gets a new data source bound to one entity:
  - It has `Target` (an Entity, set by the game: local player 1, local player 2, the selected unit), and `World` (bound per view).
  - Split screen means two panels with two targets.
  - `TlUiData<T>` stays for true singletons.
- **Backpack contents** are generated `TlUiBufferRows` over the backpack's item entities. Nameplates stay `TlUiEntityViews` with a generated per-entity component holding only the listed lanes.
- **TwoWay bindings** on HUD data are a validation error. The game writes sv through sends, never through the UI.
- **UI Builder walk:**
  - The generated root element sets `data-source-type="WeaveHud"`, so the path picker lists `Hand.Health` at design time. The panel's real data source is a scene MonoBehaviour that UI Builder cannot see.
  - Shown: the picker on screen in `docs/consult/weave-params-ui-builder-picker.png`. It is tl.unity.ui's Hud sample (hand Health, MaxHealth, HealthFraction) on Unity a22, not sv's generated `WeaveHud.uxml`.

## 7. Determinism and rollback

- Resolve is a pure function of (pack, sv state), and anchors are sv lanes. Only resolve writes param rows. They are derived state and never saved.
- **Coupled rollback.** With params, tl's output depends on sv, so sv's `Resimulate()` alone is wrong: it folds logged tl-origin records that may now be stale, and new sends would count twice. The protocol:
  1. Rewind sv (history) and tl (save and restore) to the same frame.
  2. Step coupled, frame by frame: resolve → tl tick → kinds → outbox → sv frame.
  3. Regenerate tl-origin records. Never replay them.
  4. Test: the resimulated digest equals a fresh coupled run.
- **v1 is live.**
  - A pulse reads its param at the pulse tick.
  - A span reads it every tick, so a mid-jump Dexterity change bends the arc.
  - Reverse playback reads today's params, so it does not retrace a forward run whose params changed.
  - A `"latch": "clipStart"` option, kept per playback slot, is phase 6.

## 8. Editor: one place to work (council 2, Q2)

1. **⛓ on the clip field opens "Chain to sv…"** with three pickers: template (or all), value (lanes of the pack, through anchors), and math or condition.
   - The param is named after the clip field (`jump_height`) unless the designer renames it. Nobody has to invent names.
   - The pickers write the pack's `params` row and the param declaration through an editor hook that the Weave glue registers in tl.unity. This follows the `TlMenuEntries` precedent: the libraries stay independent and tl.unity never references sv.
2. **The same rows are editable** in the player's `ColumnsEntityAuthoring` Inspector, as a list of "this template's params".
3. **In Play mode** the chained field shows its live value and why: `7.0 ← Dexterity 50 x 0.1 + 2`, or `goblin: no source, default 5`.
4. **Scrub preview:**
   - Today `TlPreview.Record` copies only the baked tl entities (`TlPreview.cs:111-175`), so scrubbing shows the defaults.
   - A preview hook in tl.unity, filled by sv's editor glue, adds "Preview as: template ▾, Dexterity [50]".
5. **The Weave window** is an overview only: params down the side, templates across the top, problems marked.
6. **Validation** appears where the designer is looking: HelpBoxes in the clip Inspector and in `ColumnsEntityAuthoring`, plus pack-compile and bake diagnostics, each naming the place and the fix. The checks:
   - unknown param, lane or anchor
   - type mismatch
   - a param no clip uses
   - a param no template sources (the default applies everywhere)
   - unsupported field type
   - TwoWay on HUD data
   - a chained span on an Associative kind (precombine is off for that step)
   - saturation risk
7. **Undo.** Pack and settings writes go through `Undo`-recorded editor objects that write the JSON on save. Plain file writes would escape Ctrl+Z.
8. **The designer guide** gets a generated table: each param, which clips chain to it, and its source per template.

## 9. What becomes generated ("automagic")

Generated:
- param id constants
- HUD data types and `_Percent` fields
- Unity resolve and anchor systems
- the patch functions in tl's generated systems
- validation messages
- `sv params dump` and its Inspector twin
- the designer guide table

The source math is data, not code, so tuning never needs a rebuild. Programmers still write clip structs, kinds, and sv rules for new math.

## 10. Experiment (2026-12-02, scratch tl worktree off `main` 353b20dc, nothing pushed)

The scratch project is `JumpClip { float Height }`, a span feeder `4 h p (1 − p)`, and `TeleportClip { float Distance; bool ComeBack }` with start and end pulses. The player's `jump_height` = Dex 50 x 0.1 + 2 = 7 and `can_come_back` = false; the goblin has no params. tl's generated system was patched by a script where a generator change would touch.

| Check | Result |
|---|---|
| player vs main generated code on a library rebaked with `Height 7, ComeBack false` | equal on all 23 traced ticks (3 of 3 runs) |
| goblin vs unpatched main | equal |
| bound pulse with tl's shared pulse table on | **ignored**: the player came back at tick 119 |
| same, bound pulse on the per-entity path | equal to the reference |
| `sizeof(LibraryStep)` with the new fields | 64 B |
| warm allocation, all configurations | 0 B |

Instructions per entity-tick (`perf stat -e instructions:u`, ticks subtracted, .NET 10, one thread):

| Configuration | Mine (200k, default tiering, 3 runs) | Council 1 (100k, `TieredCompilation=0`, deterministic) |
|---|---|---|
| main | 306.7–307.1 | 419.6 (= 0 %) |
| split path, nothing bound | 307.7–312.1 | +1.7 % |
| bound step, entity with no params | — | +4.4 % |
| everything bound, pulse table off | 344.5–345.3 | +6.3 % |
| first try (hook inside `Frame_N`), nothing bound | 330–336 (+7 to +9 %), rejected | — |

With default tiering, main alone moved 302–312 between runs. Trust the deterministic column.

Time per tick at 1M entities, busy machine (load 5 to 10 of 12), median of 5 interleaved rounds. These runs used the **rejected first hook**, and the split path is untimed:

| Configuration | ms per tick |
|---|---|
| main | 15.8 |
| first hook, nothing bound | 17.6 |
| main, pulse table off | 20.3 |
| first hook, everything bound | 23.1 |
| first hook, everything bound, plus resolve every tick | 25.1 (resolve 2.25 of it) |

One timing run crashed in `KindStore.StepOf`. The cause was the experiment's own setup code asking for window indexes past the end. After the fix, 3 of 3 trace runs were clean.

Resolve on real sv v4 storage, 1M entities x 2 params, scalar .NET:

| Pass | ms |
|---|---|
| `view.Get` per entity, slot order | 4.2 |
| `view.Get` per entity, shuffled | 8.0 |
| one pass per 64-row lane chunk | 2.4 |

Gaps:
- The trace never ran a blend, reverse, rated playback or a loop wrap.
- The experiment never reached precombine, dense rows or Unity `Fold`.
- It used a static table, which the real design must not (rule 23).
- Not measured: Unity with Burst, workers, a quiet machine, anchored gathers, v3.

## 11. Gates

G0 runs in scratch and is reversible, so it needs no yes (rule 15). It runs next, so the yes is given with its results in hand.


- **G0** (before P1). The extended experiment passes. It covers:
  - an Associative kind (precombine)
  - a dense-eligible shape
  - mixed bound and unbound pulses on one entity
  - a blend, reverse and rated playback, and a loop wrap
  - Unity `Fold`

  Bits are hashed on every tick against the rebake reference.
- **G1.** Steps with nothing chained cost at most +2 % instructions and +2 % time at 1M entities on a quiet machine, on .NET and in Unity with Burst, at the same worker count. Report tiering with every number.
- **G1b.** A bound step on an entity with no params costs at most +2 %.
- **G2.** A bound visit costs at most +15 % instructions over tl's per-entity path.
- **G3.** Resolve takes at most 0.5 ms for 1M entities x 4 params on 4 workers in Unity with Burst. Unchanged chunks cost 0.
  - Changed by decision (2026-12-03, owner's delegation): the 0.5 ms counts changed entities. The all-changed cost is accepted as measured (section 16).
- **G4.** Warm allocation is 0 B everywhere.
- **G5.** A library without params is byte-identical. Pinned hashes and digests are unchanged, no test is loosened, and a fresh clone compiles.
- **G6.** Prove the wiring (rule 21g): change Dexterity, a source row, a default and an anchor, and watch each change the behaviour in Play mode. Two worlds run side by side (rule 23). The UI Builder picker is shown on screen.
- A second agent reruns the headline numbers (rule 16).

## 12. Phases (each ends green and pushed)

1. **P0.** Your yes on section 13.
2. **P0.5, runs now, beside P0.** The extended experiment (G0), and timing of the split path. Change the design here if a path cannot keep its bits or speed.
3. **P1, tl core on .NET.**
   - Params and the JSON form; the sidecar with decode; `LibraryStep` bind ids and bound bit (`AbiVersion` 4).
   - Per-template rows and the has-params bit; the split path and every fast-path opt-out from 5.1.
   - Then the TLGEN errors and the rebake-reference tests.
   - Public-API approval files, migration notes and the release notes entry.
   - G1, G1b, G2, G4, G5.
4. **P2, sv on .NET.** The pack `params`, `anchors` and `hud`, validated; the generic resolve kernel with exact rounding and change-skip; `ReferenceParams` and `sv params dump`; the `ColumnView` lane pointer; coupled rollback and its test. G3 on .NET.
5. **P3, Unity runtime.** The `Tl.Gen.Unity` split path in Burst and `FoldLane` null on bound steps; `WeaveResolveSystem` in `ColumnsEventGroup`; the anchor slot writer. A PlayMode test: jump height follows Dexterity. G1 to G6 in Unity.
6. **P4, editor.** Params in Project Settings > Tl; the mirror sibling field and the ⛓ row; "Chain to sv…" through the registered hook; Play-mode live values; the scrub-preview hook; HelpBox validation; the Weave overview; the guide table.
7. **P5, UI.** Generated HUD data with `data-source-type`; the entity-bound data source; HUD rows for the backpack; the TwoWay check. A tl.unity.ui sample "hand and backpack HUD".
8. **P6, the v3 reader.** The same JSON over v3 stats (scale inside the math), intrinsics and events. This is your vocabulary, so it is a named phase, not an extra.
9. **P7, if wanted.** Latch, and a pull mode only if a measurement asks for it.

**v4 first.** Only v4 has the Entities pairing with tl.unity today: one fixed-step clock, Burst glue, `ColumnView` (sv 0528, PRs #128 and #130). Its lanes are the chunks measured above. v4 is a preview (its API may change before 4.0.0), and v3 follows in P6.

## 13. Needs your yes

1. **tl JSON and library format:** `params` declarations, the `{"param", "default"}` clip field form, and a sidecar section in `game.tlib`. Libraries without params stay byte-identical.
2. **tl runtime and generator:**
   - `LibraryStep` bind ids and the bound bit (`AbiVersion` 4)
   - per-template param rows on `KindStore`
   - the split generated path
   - the `Tl.Core` change that re-evaluates bound pulse cells per entity
   - the precombine and dense-row opt-outs
3. **tl.unity:**
   - params in `TlProjectSettings`
   - a hidden `_Param` sibling field on generated clip mirrors (existing fields unchanged)
   - the editor hook for "Chain to sv…"
   - a scrub-preview hook
   - `FoldLane` null on bound steps
4. **sv:** the pack's `timelines.params`, `anchors` and `hud`; the generic resolve kernel in `Sv.Columns`; a public read-only lane pointer on `ColumnView`; the coupled rollback protocol.
5. **tl.unity.ui:** an entity-bound data source (`Target` plus `World`), generated HUD data and HUD rows, and the TwoWay check.
6. **Names:** param, source, anchor, HUD data, Weave (section 2).
7. **tl source budget.**
   - On main: `src` 542,024 of 560,000 bytes, `shipped-tools` 346,929 of 347,000, `portable-json-tools` 36,346 of 36,500.
   - P1 adds to all three: about 8 to 13 KB in `src` (projected), and several KB of bake, decode and JSON code in the tools.
   - The tools have no room. Either you waive the budget for them, or P1 finds offsetting deletions first, or the sidecar's bake and decode move into a separate tool package.
8. **Optional:** extend sv's v4 condition grammar with anchored lanes (`hand.Weight >= 10`).

## 14. Open questions and risks

- **Precombine and dense rows** are the fast paths at your scale. Chaining spans on Associative kinds turns them off for those cells. P0.5 measures how much content that touches.
- **Gather cost.** In Unity, ECS chunk order is not sv slot order (per-entity reads are 2x slower shuffled: 4.2 vs 8.0 ms). Option: rows indexed by sv slot, read by tl.unity through the entity's slot. Decide in P3.
- **Per template, at most 31 params.** Does any template need more?
- **Pulse order** when one entity has table hits and per-entity entries in one tick: `Each`-mode applies may reorder (council 1, unverified). G0 covers it.
- **Converters.** Chaining is undocumented in Unity, so the HUD data delivers display-ready types. Revisit if Unity 7 documents chaining.
- **Live spans.** If designers expect "frozen at jump start", the latch moves earlier.
- **Coupled-rollback memory.** Rewinding tl needs a tl save per frame in the window, or a snapshot plus replay. sv's guide puts H = 32 at 1M entities at about 5 GB for sv alone. Measure the tl side in P2, or scope rollback to smaller worlds (a match, not a whole MMO shard).

## 15. As built (P1 and P2, 2026-12-02)

What changed from the plan, on purpose, and what the gates measured.

**P1, tl (IAFahim/tl#694, issue tl#692).**
- Plain and bound twins. Every generated kind method and event loop comes twice: the plain copy is main's code, and the bound copy patches chained clips. A never-taken call in the hot `Run` cost about 4%, so no bind code is in the plain copy.
- Bound kinds opt out of the span and pulse value tables and dense mode, for every entity (`KindStore.BoundKinds`, from `TimelineWorld.Chains(pairKey)`). This is G1b's cost.
- `ParamRows` holds a `ParamHeader*`, so a copy stays right after `AddLayout` and `Resize`.
- The JSON front end is a separate `tools/Tl.Params` package. The budget waiver was not assumed.
- The `when` grammar was not extended. An anchored bool is a single-lane compare (`from` + `atLeast`/`atMost`).
- Gates:

  | Gate | Result |
  |---|---|
  | G1 | instructions per tick vs main: +0.018% to −0.08% |
  | G1b | not met: +17.9% / +20.1% (bound kinds lose tables for all entities). tl#695: met when no entity has params |
  | G2 | over the per-entity path (tl#695 bench, `chained-all` vs `rebaked-off`): `loop` +22.3 %, `act` +5.6 %; `loop` is over +15 %; cause not known yet (not dense mode: the baseline has none) |
  | G4 | 0 B |
  | G5 | byte-identical |

**P2, sv (issue 0536).**
- Change-skip compares each chunk's source lanes, alive word and template with a snapshot. It does not use commit marks.
  - It is right after a rollback, because it compares values.
  - It is not free: an unchanged chunk costs a read of its source lanes, 1.1 to 1.4 ms per 1M entities x 4 params on 4 workers.
  - Commit marks from the sv frame would make that 0; they are not built.
- Exact math: integer-only float rounding (ties to even) and int rounding (half to even, saturating). Measured cost per entity per param:

  | Param | Instructions |
  |---|---|
  | float, 3 terms | 127 |
  | bool `when` | 95 |
  | int, 1 term | 66 |
  | int, add only | 58 |

- G3 is not met on .NET.
  - 1M x 4 params, 4 workers, on a loaded machine: 13 to 17 ms with every chunk changed, 1.1 to 1.4 ms unchanged.
  - The 0.5 ms target assumed a SIMD-cheap conversion.
  - The Unity Burst number comes with P3.
- `min` and `max` are the two ends of `clamp`. The 16-sample `curve` is not built.
- An empty or dead anchor reads 0.
- Host contracts, all shown in `tests/Sv.Columns.Timelines/WeaveRollbackTests.cs`:
  - Each param's kind comes from the tl declaration (`ParamResolver(pack, kinds, capacity)`).
  - Call `Bind` again after `ParamTable.Resize`. Without it, the test host crashes.
  - Re-derive param layouts from the view after `Rewind` (`SyncLayouts`).
  - Coupled rollback: rewind sv and restore tl, then step coupled and regenerate tl records. sv-only `Resimulate()` replays stale records and differs.

## 16. As built (P3 to P6, 2026-12-02)

**Where each part is, and what blocks merging.**

| Part | Where | State |
|---|---|---|
| P1 tl core | IAFahim/tl#694 | green, waits for a review by another agent (tl rule: no self-approval) |
| P3, P4 tl.unity | IAFahim/tl.unity#71 | green in Unity 7000.0.0a23 at 5ff5144; merges after tl#694 |
| P3, P4 sv weave system and editor glue | IAFahim/sv#138 (draft) | green in Unity at 6bf54c9 (EditMode 51 of 51, no own warnings); pins tl.unity to the #71 head, moves to main after #71 |
| P5 sv HUD data | sv main (#137 merged) | green in Unity |
| P5 tl.unity.ui | IAFahim/tl.unity.ui#1 (draft) | never compiled in Unity yet (no CI there, local Unity was busy) |
| P6 v3 reader | sv | .NET and the optional Unity Timeline adapter ([0540](../../issues/0540-v3-weave-params-in-unity.md)) |

Open decisions are in `docs/consult/BRIEF-weave-params-open.md`.

**P3, Unity runtime.**
- tl.unity: the singleton `TimelineParams { Rows, Stamp }`. Each generated kind job reads its rows through `TimelineParams.Of`. Each entity gets a `TimelineParamRow`.
- The stamp is per library build (`KindIndex.Stamp`). Rows stamped for an older build are ignored, so entities play the baked values. This closes the one-tick window after a hot swap.
- Chained kinds leave the span, pulse, dense and fused tables (`KindIndex.PerEntity`), as on .NET.
- Gather cost (section 14): rows are indexed by sv slot. An entity's `TimelineParamRow` is its `ColumnsSlot`.
- sv: `ColumnsWeaveSystem` in `ColumnsEventGroup` resolves the pack's params per chunk into tl's `ParamTable`. It rebuilds when the library generation changes. It is hand-written, not generated.
- Same-pack anchors only in Unity. An anchor into another pack is refused with a message.
- Gates:

  | Gate | Result |
  |---|---|
  | G6 | met: `ColumnsWeaveTests`. A Timeline fire clip chained to `burn` hits two units by their own Dexterity (3 and 7 a tick) and follows a change to 10. |
  | Params tests | 8 of 8 green in Unity (`Tests/Params`). Burst compiles synchronously, so the Burst jobs are what ran. |
  | G3 in Unity | not met as written; accepted as measured (decision 2026-12-03; the gate counts changed entities). 1,048,576 entities x 4 params, 4 workers, Burst, CI box, `ColumnsWeaveTests`, every chunk changed (gate 0.5 ms): fractional rules 3.226 ms; whole-number int rules 0.713 ms after #141 (2.901 before), with small lane values (the int32 path; large-value chunks use the int64 loop, untimed with row-major writes). A tenth changed: 0.134 ms (whole-number). Unchanged: 0.060 ms. Memory floor: 0.320 ms. Decision in the brief, sections 0 and 3. |
  | G1 in Unity | instructions met; time met at 11 workers; row B medians 31.0 to 31.0 ns/entity after the port ([0536](../../issues/0536-weave-params.md)). For tl.unity 91b78f1; measured again after the Unity G1b port. 1,000,000 entities, Burst, 11 workers, Unity 7000.0.0a22 on the owner's quiet Linux desktop, 3 rounds taken in turn. Medians main then params: 13.3 and 13.2 ns/entity all playing, 3.8 and 3.7 a tenth playing, 13.2 and 13.2 staggered and no boundary. One thread, 2 rounds: a tenth playing 23.6 and 25.4 ns/entity (+7.6 %, equal instructions). Instructions (2026-12-03, one thread, `perf stat -e instructions:u` around the measured steps only, mean of 2 rounds): all playing -0.001 %, a tenth playing 0.000 %, staggered -0.034 %, no boundary +0.050 %; rounds differ by up to 0.063 %. |
  | G1b | .NET (IAFahim/tl#695): met when no entity has params (+0.0 %); entities without params in a mixed world +2.3 % / +3.5 % (0.1 % bound) to +5.8 % / +8.4 % (half), so not met there. Unity: the port landed in tl.unity#72. |

**P4, editor.**
- Built:
  - Params in Project Settings > Tl: add, remove and type. Names are checked: a to z, 0 to 9 and `_`, not starting with a digit, at most 60 bytes.
  - The hidden `_Param` sibling on generated clip mirrors, drawn as a popup beside the field. A chained field shows "(default)".
  - HelpBox warnings for a missing param or the wrong type.
  - The packer warns and the clip plays its baked value.
  - Tl > Export writes a chained field as `{"param", "default"}` and declares the params in `tl.project.json`, only when some clip is chained, so plain projects stay readable by the plain tl tools. Tl > Import strips the chains before the plain reader, adds the params to Project Settings > Tl and sets the mirror's `_Param` field. Export, import and export again give the same files (`ParamsTests`).
  - Tl > Export Library keeps the chain in the `.tlib` for the .NET host. Tl > Export Scene works with a chained project, and the scene runner plays it (`ParamsTests`). Before this, scene export threw on the `params` key.
  - Item 3, live values: in Play mode a chained field shows up to eight live entities with their value and why, for example `entity 0 dummy: burn = 10 <- 0 + 1 x Dexterity 10`. The text refreshes four times a second, because the host syncs jobs to read it. tl.unity draws it through the `TlClipEditor.LiveValue` hook, and sv's editor glue (`TlEditor/ColumnsWeaveGuide.cs`) fills it from `ReferenceParams.Explain` (`ColumnsWeaveTests`).
  - Item 5, the overview: Window > sv > Weave Overview. It puts params down the side and templates across the top. Each cell is the template's rule or `default`, and problems are marked. It is read only.
  - Item 6, checks:
    - Export and Export Library warn about a declared param that no clip chains.
    - The weave system logs a count of library params that the pack does not feed.
    - It also logs the resolver's int saturation warnings, which were dropped in Unity before.
    - The overview marks bool and number mismatches.
    - A chained field on a precombined kind (Associative or Combine) says that it plays per entity. tl already routes such a kind to its per-entity path.
  - The plain tl tools (`tools/Tl.Bake`) still refuse a project with `params` ("unknown project property 'params'"). `tools/Tl.Params` strips them, as P2 decided; the message does not point there yet.
  - Item 8, the guide: Tl > Export Params Guide writes a markdown table of each param: its type, every clip field chained to it with its baked default, and its sv source per template. sv fills the source column through `TlExport.ParamSource`.
  - Item 1, "Chain…": a button beside a chainable clip field opens sv's picker (tl.unity `TlClipEditor.ChainToHost`, sv `TlEditor/ColumnsWeaveChain.cs`). It offers:
    - the pack, from the open scenes
    - the template, or every template
    - the param name, suggested in snake_case from the field
    - a number source (a lane of the entity or an anchor, times, plus) or, for a bool field, a condition
    One Undo step adds the tl param, chains the clip and writes `timelines.params` in the pack JSON. Nothing else in the JSON changes; conditions keep `<` as typed. A source that the resolver rejects writes nothing, and the picker shows why.
  - Item 2, rows: the `ColumnsEntityAuthoring` Inspector lists the template's params with their source, editable, and Remove for the template's own source.
  - Item 7, Undo: the pack JSON stays the source of truth. `ColumnsPackEdit` holds it under Undo and writes the file again after undo and redo. Params in Project Settings > Tl are undoable too.
  - Item 4, scrub preview: scrubbing a timeline on a `ColumnsEntityAuthoring` resolves its template and authored lanes into the preview entity (tl.unity `TlPreview.PreviewParams`). `ColumnsWeaveTests` checks that a preview burns by the unit's Dexterity 7, not the baked 20.

**P5, UI.**
- sv generates `Hud` per pack: listed lanes as int, `<Lane>_Percent` as a 0..1 float, and events as bool. All have `[GeneratePropertyBag]`.
- sv generates `WeaveHud`: `Self`, plus one `Hud` per same-pack anchor and a `Has<Anchor>` flag. A designer binds `Hand.Health` or `Self.Health` in UI Builder. `ColumnsHudSystem<T>` fills them in Burst after the step.
- tl.unity.ui `TlUiEntityData<T>`:
  - shows one entity's data. With `Panel` and `ContainerId`, one panel shows several entities (the player, the hand, the backpack).
  - warns when a binding is TwoWay or ToSource, because the UI never writes game values.
- HUD rows (IAFahim/sv#139): `timelines.hud.rows` names a list and its owner lane. Items carry the owner's slot + 1. The glue generates `<Name>Row : IBufferElementData` (`Item`, the pack's `Hud`, and `Slot`) and `ColumnsHudRowsSystem<T>`, which fills each owner's buffer in slot order, in Burst, with 0 B warm. Cost: owners x slots per frame.
- `data-source-type`: with one `.asmdef` in the glue folder, the glue also writes `WeaveHud.uxml` (root `data-source-type` = `WeaveHud`, one section per anchor, a ListView per rows entry) and `<Name>Row.uxml`. Without one it warns SV0903. A Unity test imports the screen, checks `dataSourceType` and resolves `Hand.Health` and `Item.Health`.
- tl.unity.ui (IAFahim/tl.unity.ui#2): `TlUiBufferRows.Target`, and the Hud sample's hand and backpack: Hand View with Target, Backpack Rows with Target, Hud Focus setting both, and Swap. Passed in Unity 7000.0.0a23 (EditMode 10/10, PlayMode 29/29 twice, UI code 0 B) and merged (70b2b41).
- UI Builder picker on screen (G6): `docs/consult/weave-params-ui-builder-picker.png`. tl.unity.ui's Hud sample on Unity a22: the hand label's text binding inherits `HudSample.ItemHud`, and the path picker lists Health, MaxHealth and HealthFraction. The #139 Unity test checks sv's generated `WeaveHud.uxml` the same way.

**P6, the v3 reader (`src/Sv.Host/HostParams.cs`).**
- It takes the same `timelines` JSON as v4, anchors and params only. The v3 pack schema is unchanged, so no PackHash or digest moves.
- Scale inside the math:
  - Each term's times are divided by the lane's scale when the JSON is compiled.
  - Times finer than the lane keeps are refused by name, for example "Crit keeps 4 decimals (scale 10000), so its times can have at most 2".
  - The sum stays in exact micros, and v4's `ParamKernel.IntOf` and `FloatBits` round it once. There is one rounding law for v3 and v4.
- Literals in `when` and in compares are scaled to the lane. Two lanes are compared at their common scale. `below()` needs both lanes at one scale.
- Events are read as levels. `entered` is refused, because v3 does not keep the entering frame per slot.
- An anchor lane holds slot + 1, as in v4. 0, or a dead slot, reads 0. This differs from v3's outbox target lane, where 0 means the row itself.
- Only the Live bit counts. Dying slots are not read.
- Proof (`tests/Sv.Host.Tests/HostParamsTests.cs`):
  - The reader equals a BigInteger rational reference on random worlds with extreme lanes, dead slots and anchors.
  - Digests are equal with the reader on and off.
  - Resolving allocates 0 B once warm.
  - Refusals are by name.
- Preview: `sv params dump <v3 pack folder> --params p.json [--set Lane=v] [--int p]`.
- Unity now consumes baked v3 sources in the optional `Sv.Unity.V4.Tl` adapter. The compiler stays in its Editor assembly. [Wire a v3 source](../UNITY.md#chain-a-timeline-field-to-v3-health) and [verify the bridge](../../issues/0540-v3-weave-params-in-unity.md).

**P7.** Not built. The plan makes it conditional: a latch only if designers ask for "frozen at clip start", and a pull mode only if a measurement asks for one. Neither has happened. A latch also changes tl core, which is under review in tl#694.
