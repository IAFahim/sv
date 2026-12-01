# Weave binds: any clip value or UI value can come from sv

Status: plan, 2026-12-02. Nothing here is built on `main`. The experiment lives in a scratch tl worktree (section 9).

## 1. The short answer

- **Yes, one layer on top does it.** Gameplay code stays the same. A track still reads `frame.Clip.Height`. tl swaps in the entity's own value just before that code runs.
- **One field, two ways to fill it.** In the timeline a field is either `5` or "param `jump_height`, default 5". Each sv template then says what `jump_height` means for its entities: the player gets `Dexterity x 0.1 + 2`, the goblin gets nothing and keeps 5. Same timeline, same field, no copies, no extra field.
- **bool works the same way.** Teleport `ComeBack` is "param `can_come_back`, default true". The pack says `can_come_back = CanGoBackAfterTeleport equals 1`.
- **UI uses the same names.** In UI Builder you pick `Hand.Health` or `Backpack.Weight` from a list and choose a converter. The view types are generated from the sv pack.
- **Rules stay in sv.** Damage types, immunity, the order armor applies in, power from gear: sv's rules already run these in a fixed order (`deny`, `scale`, `convert`, `absorb`, `flow`, `bounds`). This layer only reads finished values. It never combines them.
- **It moves to other engines.** The bindings are plain JSON in the sv pack. The generated code is netstandard2.1 C# with no Unity types. Only the Inspector toggles and the UI views are Unity's.
- **Tested today in .NET:**
  - Fields that feed every tick bind correctly.
  - Clip-boundary pulses are computed once per timeline tick and shared by every entity. A bound pulse therefore needs one tl change: it must take tl's per-entity path. Done that way, it bound correctly.
  - The binding hook costs about 1.7 % more instructions on clips that bind nothing. Time is not yet measured. Section 9 has the numbers.
- **The council found what is still open:**
  - tl has more shared fast paths that would silently skip a bind: precombine, dense rows, Unity's load-time `Fold`. Each needs the same opt-out.
  - The map rounding must be specified exactly.
  - Rollback must rewind tl and sv together.
  - All of this is in the plan, with a test gate (G0) before any tl code changes.
- **Needs your yes** (section 12): tl's JSON and library format, tl's generator, a new `params` section in the sv pack, and tl.unity's generated clip mirrors.

## 2. The picture

```
fixed step k (one clock, as the sv + tl.unity pairing already runs it)

  tl tick k ──► track code reads frame.Clip.X ──► kind Apply ──► outbox sends
       ▲               (bound X already swapped in)                   │
       │                                                              ▼
  param rows ◄── Weave resolve (pure, no state) ◄── sv frame k commits lanes
  (per entity)                                             │
       │                                                   ▼
       └── read by tl at tick k+1                 UI views (focused entity)
```

- The order is sv frame k, then the binds, then tl tick k+1: one frame of lag. This is the standing decision from the Weave study (B9: "reactions lag one frame").
- The binds hold no state, so a rewind or resimulate in sv just runs them again.

## 3. Where each kind of wish goes

| The designer wants | Where it lives | How |
|---|---|---|
| jump height grows with Dexterity | bind (sv pack `params`) | `from: self.Dexterity, map: scale 0.1 add 2` |
| teleport may come back when an intrinsic is 1 | bind | `from: self.CanGoBackAfterTeleport, map: equals 1` → bool |
| goblin keeps 5 | nothing | no bind for goblin → the clip's own 5 |
| many damage types combined, immunity, armor order, gear power | sv rules | `deny`/`denyByMask`, `scale`, `convert`, `absorb`, `flow`, `bounds` (v4); gates, absorb, shaping (v3) |
| jump height = Dex x 0.1 + armor bonus − weight | sv lane, then one bind | a template op (v4) or `derive` stat (v3) computes it in sv's order; the bind reads that one lane |
| show hand health | UI view | UI Builder path `Hand.Health`, converter `tl-integer` |
| health bar | UI view | `Self.Health_Fraction`, generated for every lane with a `bounds` ceiling |
| play a timeline when Stunned starts | existing glue | `timelines.starts` |

The rule behind the table: **a bind has one source and a pure map.** Anything that combines two values, or depends on order, is game logic. It goes into sv, where order, rewind and digests already hold. This keeps one editable home per value (skill rule 21) and keeps the resolve pass one read per param.

## 4. The pieces (each is a layer with the five properties of skill rule 19)

| Layer | Library | Job | Input → output | Alone-test | Preview | Reference form |
|---|---|---|---|---|---|---|
| params | tl | swap bound clip fields with the entity's param value before any track, Fold or event code reads the clip | library + param rows → frames | a bound run equals the same run on a library rebaked with that entity's values as constants | `tl decode` writes `{"param": ..., "default": ...}` back; a trace of swapped fields | the rebaked library (proved in section 9) |
| resolve | glue (generated by `sv pack --glue tl`) | turn sv lanes into param rows | pack binds + sv view + anchors → param rows | entity order, chunk split and worker count do not change the rows; compiled equals the reference interpreter | `sv binds dump`: `entity 17 player: jump_height = 7.0 ← self.Dexterity 50 x 0.1 + 2` | `ReferenceBinds`, which reads the pack JSON and calls `Get` per lane |
| views | glue → tl.unity.ui | copy the lanes of the focused entity and its anchors into a property bag | sv view + focus + anchors → view struct | view bytes equal `Get` per lane | the view struct as JSON | `Get` per lane |

The editor (section 7) is tooling, not a layer.

### 4.1 tl params (generic: tl never sees an sv name)

- **Declared in `tl.project.json`.** It gets a `params` list, ordered like `channels`: `"params": [ {"name": "jump_height", "type": "float"}, {"name": "can_come_back", "type": "bool"} ]`. Types are `float`, `int` and `bool`. An enum field takes an `int` param.
- **Referenced from clip data.** Write `"Height": { "param": "jump_height", "default": 5 }`. The bake checks the type against the field. An unknown name fails the bake.
- **Stored in a sidecar.** The bindings go in their own section of the library, not inside the clip bytes. This follows the kind-section precedent in `library-layout.md`: a header version bump, `Reserved` words for offset and length, and byte-identical output when unused. A library that uses no params stays byte-identical to today's, and every pinned hash holds.
  - Key each entry by (manifest timeline, slot row, field offset and width), never by value-pool index. Identical defaults dedupe into one pool value, so a pool index would bind every copy.
  - Stamp every step of a window that spans several stages.
  - Store the `params` declarations in the sidecar, so `tl decode` can round-trip them.
  - A single-`.tlb` bake that uses params is a bake error.
  - Unity assembles libraries at runtime (`TlLibrary.cs`), so `LibraryPart` carries the binds payload too. The Unity Timeline exporter writes the same section.
- **Runtime step data.** `LibraryStep` gets `FirstBind` and `SecondBind` (`ushort`, 0 = none). They sit in the 6 padding bytes before `FoldLane`, so the struct stays 64 B (measured).
  - `library-view-abi.md` says field order is the ABI, so this is `AbiVersion` 3 → 4 even at the same size. The doc itself is stale (it says v2).
  - There are three copies of the struct (tl, tl.unity `Core`, `external/tl-kinds`), plus `ViewBuilder.cs` and the `Tl.Gen.Plain.dll` vendored in sv.
- **Param rows use one layout per template, not one per library** (council 1, finding 8). A row is a layout id plus that template's slots. A table per layout maps each param to its slot.
  - A library may declare many params (a player may hold 1000 timelines). Each template carries only the ones it binds, at most 31 per template.
  - Memory and bandwidth scale with what is bound. A flat row of 31 slots would cost 128 MB at 1M entities.
  - On .NET the `KindStore` owns the rows like a column. In Unity they are job data or a component, and never a static (rule 23).
- **A "has params" bit** sits in a word tl already loads per entity. An entity without params (the goblin) never touches a row, even on a bound step.
- **Generator, the split path (measured in section 9).**
  - Today's `Frame_N` stays exactly as it is.
  - New: `Frame_N_Bound` patches the first and second clip copies before the blend, then builds the frame. Fold, feeders and event hooks therefore all see the bound value.
  - The call site picks one with `if ((def->FirstBind | def->SecondBind) == 0)`.
  - Each clip type gets a straight-line `Patch_N`, one test per bindable field. There is no loop and no switch.
- **One "bound" bit per step, set at load from the sidecar.** Every path that runs without an entity in hand reads it. Otherwise the bind is silently skipped. Council 1 checked each path in the source:

  | Path | Today | What a bound step does |
  |---|---|---|
  | `[Feeds]` span walk, entry walk (with `KindRules.Due` substeps), foreign-feed entries, `OnClipStart`/`OnClipEnd`/`ExecuteActive`, the close loop, `__PChunk` workers | per entity | the split call site covers it |
  | pulse table (`KindPulses_N.Evaluate`; `RouteEvents` in `KindRules.cs:397-410`, `Backfill`, the dense hit push in `KindStore.Dense.cs:288-292`) | one value per (timeline, tick), chosen per kind | keep the hits, and re-evaluate bound cells per entity inside the hit loop. Apply order is unchanged. This is a `Tl.Core` change. |
  | precombined spans (`EmitValueWalk`, `SystemEmitter.cs:584-601`; Fused, Small, Dense at 407-510) | one combined row per (timeline, tick, kind); `RowOf == null` silently `continue`s | the opt-out unit is the whole (timeline, tick, kind) cell, evaluated per entity in authored order, so float `Combine` gives the same bits |
  | dense rows (#673) | no per-entity evaluator | a cell with a bound step is not dense-eligible |
  | Unity `Fold` (`TimelineWorld.Library.cs:480-539`, `UnityKindJobEmitter.cs:1902-1925`) | Fold results baked into `FoldLane` at load | the loader leaves `FoldLane` null on bound steps, so the job calls `Fold` with the bound clip |
  | horizon, `KindCalm`, lazy ticks | event bits only, no clip reads | nothing |
  | markers | per marker | out of scope in v1 (a bake error) |

  Before P1, the experiment must reach the four paths it never ran: a bound span on an `Associative` kind (precombine), a dense-eligible shape, mixed bound and unbound pulses on one entity, and Unity `Fold`.
- **Unsupported in v1, and a bake error, never ignored:** binding a marker field, a track-settings field, `TlCurve`, `TlText` or `TimelineId`.
- **The same change in three generators:** `Tl.Gen.CSharp`, tl.unity's `Tl.Gen.Unity` (Burst), and the `Tl.Gen.Plain.dll` vendored in sv.

### 4.2 Binds in the sv pack (the glue's data)

The pack's existing `timelines` section (`cards`, `outbox`, `starts`) gets two more entries:

```json
"timelines": {
  "anchors": { "hand": { "pack": "items" }, "backpack": { "pack": "bags" } },
  "params": {
    "jump_height":   { "player": { "from": "self.Dexterity", "map": { "scale": "0.1", "add": "2" } } },
    "can_come_back": { "*":      { "from": "self.CanGoBackAfterTeleport", "map": { "equals": 1 } } },
    "hand_heavy":    { "*":      { "from": "hand.Weight", "map": { "atLeast": 10 } } }
  }
}
```

- **Rows are per template.** `"*"` means every template. A template with no row leaves the param unset, so the clip's default applies.
- **Source** is `anchor.lane`, with anchor `self` or a declared anchor. For v4 the name is a lane or an event (`event Dead`). For v3 it is a stat, an intrinsic or an event; a stat's `scale` is applied first.
- **Maps** (one per param, applied in this order):
  - `scale` and `add`: exact decimal strings, held as rationals.
  - `clamp`.
  - `curve`: 16 samples over `[from, to]`.
  - `equals`, `atLeast`, `below`, `bit` n: these give a bool.
  - Events give a bool by themselves.
- **Exact arithmetic, one specified rounding** (council 1, finding 4).
  - The map runs on exact rationals in integers (int64, Int128 where needed), with zero FMA.
  - A float output is the **correctly rounded float (ties to even) of the exact rational**, computed by an integer routine. It is not `(float)(double)` (that rounds twice) and not Q16.16 (Q16.16 gives 5.3000031 where float 5.3 is 5.3000002).
  - An int output rounds half to even and saturates at int32. The pack validator warns when the range can saturate.
  - A bool comes only from `equals`, `atLeast`, `below`, `bit` or an event.
  - Every host and every Burst float mode then gives the same bits.
  - The reference rebake writes the resolved bits verbatim, not a decimal string through `TryGetSingle`.
- **Checked by name**, the way `cards`, `outbox` and `starts` are today. It changes nothing in the compiled sv world.

### 4.3 What `sv pack --glue tl` emits

- `Binds.g.cs` (netstandard2.1, C# 9, no Unity types): `Resolve(in ColumnView view, int chunk, ...)` does one pass per 64-row chunk per bound lane. It writes the param rows and the masks. Chunks of a template with no binds are skipped.
- `ReferenceBinds` (a slow interpreter) and `sv binds dump` (the preview).
- With `--host unity`: `WeaveResolveSystem` (an `ISystem` running a Burst job) and an anchor authoring component.
  - It runs in `ColumnsEventGroup`, inside `ColumnsFixedStepGroup`, chained on the sv Burst host's job handle. `ColumnsStepSystem` is the render-clock system, and `UpdateAfter` across groups is ignored with a warning (rule 22).
  - It also resolves on spawn, before the entity's first tl tick.
- sv needs one small API addition: a read-only lane pointer per chunk on `ColumnView` (today `ChunkLanes` is private). Section 9 shows why: one pass per lane chunk takes 2.4 ms, against 4.2 to 8.0 ms when reading per entity.
- **Skip unchanged chunks, in v1** (council 1, finding 8). sv's commit marks which chunks had a source lane change, and resolve skips the rest. A stat like Dexterity then costs nothing on frames where it does not change. Rewriting every row every frame would be bandwidth-bound against gate G3.

### 4.4 Anchors (hand, backpack)

- **An anchor is an sv lane holding the target's slot + 1** (0 = none). This is the existing outbox `Aim` convention. The anchor is then part of sv's state, history and digest, so rollback restores it (council 1, finding 5).
- A designer wires the starting anchor in the Inspector as an Entity reference on an authoring component (skill rule 10). The baker writes the target's slot into the lane.
- Game rules or sends change it when gear changes. It is never looked up by name.
- An anchor into another pack also names that pack's world.
- Resolve reads anchored lanes by gather. Anchored binds cost more than `self` binds: measure them separately.

## 5. UI views (tl.unity.ui)

- **Generated from the pack and its anchors.** `[GeneratePropertyBag]` structs: one per pack with every lane as an `int`, every event as a `bool`, and `<Lane>_Fraction` for every lane with a `bounds` ceiling. A root `WeaveView` holds `Self`, `Hand`, `Backpack` and the entity's `Params`.
- **Focused entity.** A Burst system fills the view for the entity named by a `WeaveFocus` singleton, which the game or the authoring sets. A generated `TlUiData<WeaveView>` subclass shows it, copied once per frame and versioned by bytes, as today.
- **Per entity (nameplates).** `TlUiEntityViews<T>` with a generated component holding only the lanes listed in `views.entity`, which keeps memory small.
- **Converters.** The existing `tl-integer`, `tl-percent`, `tl-clock`, `tl-visible` and `tl-not`, plus a new `sv-fixed` for v3 stats.
- **The designer's walk.** UI Builder → Data Source `WeaveHudView` → the binding path dropdown lists `Hand.Health`, `Backpack.Weight`, `Self.Health_Fraction` → pick a converter. No code.

## 6. Determinism and rollback

- The binds are a pure function of (pack, sv state). Anchors are sv lanes. Only the resolve writes param rows. Param rows are derived state and are never saved.
- **Coupled rollback** (council 1, finding 5). With binds, tl's output depends on sv, so sv's `Resimulate()` alone is wrong: it folds logged tl-origin records that may now be stale, and records sent again would count twice. The protocol:
  1. Rewind sv (history) and tl (save and restore) to the same frame.
  2. Step frame by frame, coupled: resolve → tl tick → kinds → outbox → sv frame.
  3. Regenerate tl-origin records. Never replay them.
  4. Test: the resimulated digest equals a fresh coupled run of the corrected inputs.
- tl's reverse playback (`forward: false`) reads today's params, so it does not retrace a forward run whose params changed. Live binds are documented that way. A retrace needs the phase 6 latch.
- **v1 is live.** A pulse reads its param at the pulse tick, which acts as a latch at that moment. A span (`[Feeds]`) reads every tick, so if Dexterity changes mid-jump the arc follows it.
- A `"latch": "clipStart"` option, kept per playback slot, is phase 6 if you want it.

## 7. Editor (the "feels native" part)

1. **Clip Inspector.** tl.unity's generated clip mirrors get a bind toggle on every bindable field: `[ 5.0 ] [⛓]`. Clicking it opens a dropdown of the library's params of the same type, plus "New param…", which adds the param to `tl.project.json`.
2. **Weave window** (com.sv.columns editor):
   - A grid: params down the side, templates across the top.
   - Each cell has: anchor ▾, lane ▾ (from the pack), map ▾ with its fields.
   - In Play mode a live column shows, for one picked entity, the lane value and the param value.
3. **Validation** at pack and bake time. Every message names the place and the fix:
   - unknown param, lane or anchor
   - type mismatch, for example a bool field fed by a float param with no compare
   - a param no clip uses (warning)
   - a param no template binds (info: the default applies everywhere)
   - a bound field type that is unsupported (error)
   - a bound span on an Associative kind (info: precombine is off for that step)
4. **Text only.** Everything writes the tl timeline JSON or the sv pack JSON. No tool writes Unity YAML.
5. **Designer guide.** It gets a generated table: each param, where it is used, and what fills it per template.

## 8. What becomes generated ("automagic")

Generated:
- param ids
- `Binds.g.cs`
- Unity's resolve system and anchor authoring
- the view property bags and their `_Fraction` fields
- the patch functions in tl's generated systems
- validation messages and the `sv binds dump` preview
- the guide table

Programmers still write the clip structs, the kinds, and the sv rules that need new math.

## 9. Experiment (2026-12-02, scratch tl worktree off `main` 353b20dc, nothing pushed)

The scratch project is `JumpClip { float Height }`, a span feeder `4 h p (1 − p)`, and `TeleportClip { float Distance; bool ComeBack }` with start and end pulses. The player has param `jump_height` = Dex 50 x 0.1 + 2 = 7 and `can_come_back` = false. The goblin has no params. The tl generated system was patched by a script at the places a generator change would touch.

| Check | Result |
|---|---|
| player trace vs main generated code on a library rebaked with `Height 7, ComeBack false` | equal on all 23 traced ticks (3 of 3 runs) |
| goblin trace vs unpatched main | equal (authored 5 and true) |
| bound pulse with tl's shared pulse table on | **bind ignored**: the player came back at tick 119. The table (`KindPulses_N.Evaluate`) has no entity. |
| same with bound pulses on the per-entity path | equal to the reference |
| `sizeof(LibraryStep)` with `FirstBind` and `SecondBind` | 64 B (they fill padding) |
| warm allocation, every configuration | 0 B |

Instructions per entity-tick (`perf stat -e instructions:u`, 200,000 entities, one looping 150-tick timeline each, .NET 10, one thread, 3 runs each; unaffected by machine load):

| Configuration | Instructions | vs main |
|---|---|---|
| main | 306.7–307.1 | — |
| split path, nothing bound | 307.7–312.1 | +0.3 % to +1.7 % |
| first try (hook inside `Frame_N`, bind looked up in a side table), nothing bound | 330–336 | +7 % to +9 %, rejected |
| main, shared pulse table off | 313–316 | +2 % (but +28 % time: memory-bound) |
| split path, everything bound, pulse table off | 344.5–345.3 | +12 % |

Council 1 reran the counts with `DOTNET_TieredCompilation=0`, which was deterministic and identical across 2 runs. Setup: 100k entities, ticks 750 minus 150, main at 419.6 instructions per entity-tick.

| Configuration | vs main |
|---|---|
| split path, steps unbound | +1.7 % |
| bound step on an entity with no params (the goblin case) | +4.4 % |
| everything bound, pulse table off | +6.3 % |

With default tiering, main alone moved 302–312 between runs, so the +0.3 to +1.7 % above sits inside that noise. With default tiering the goblin case measured +6 to +13 %. Use the tiering-off numbers.

Time per tick at 1,000,000 entities: the median of 5 interleaved rounds on a busy machine (another session's Unity editor, load 5 to 10 of 12). Correction from council 1: these runs used the first, rejected hook (inside `Frame_N`), not the split path. **The split path has not been timed.**

| Configuration | ms per tick | Notes |
|---|---|---|
| main | 15.8 | |
| first hook, nothing bound | 17.6 | above main in 4 of 5 rounds |
| main, pulse table off | 20.3 | |
| first hook, everything bound | 23.1 | |
| first hook, everything bound, plus resolve every tick | 25.1 | resolve 2.25 ms of it, flat arrays, every entity bound |

One "everything bound" timing run crashed in `KindStore.StepOf`. The cause was the experiment's own setup code, which asked for window indexes past the timeline's 2 windows. After the fix, 3 of 3 trace runs were clean. The timing matrix was not rerun.

Resolve against real sv v4 storage (`Sv.Columns`, 1,000,000 entities, 2 params, scalar .NET):

| Pass | ms |
|---|---|
| per entity through `view.Get`, slots in order | 4.2 |
| per entity through `view.Get`, slots shuffled (ECS order) | 8.0 |
| one pass per 64-row lane chunk | 2.4 |

What this means:
- Hooks on clips that bind nothing cost about 1.7 % in instructions, as long as the generator keeps the old frame function and branches once at the call site. Time is not measured.
- A bound step on an entity with no params costs +4.4 %. The "has params" bit has to remove that.
- The real cost of binding is losing the shared tables (the pulse table here). The opt-out must be as small as one cell, never a whole kind.
- Resolve must walk sv chunks, skip templates with no binds, and skip chunks whose lanes did not change. The 2.4 ms assumes the tl row equals the sv slot, which holds on .NET but not in Unity (section 13).

Gaps in the experiment:
- The trace checked 23 ticks at 4 decimals. It never ran a blend (`SecondBind`), reverse, rated playback or a loop wrap.
- It never reached precombine, dense rows or Unity `Fold`.
- The experiment's static `BindTables` would break rule 23 and likely Burst. The real design passes rows as job data.

Not measured: Unity with Burst, worker threads, a quiet machine, anchored (gather) binds, v3 storage.

## 10. Gates (all must hold before anything ships)

- **G0.** Before P1, the extended experiment passes. It covers: an Associative kind (precombine), a dense-eligible shape, mixed bound and unbound pulses on one entity, a blend, reverse and rated playback, a loop wrap, and Unity `Fold`. Bits are hashed on every tick against the rebake reference.
- **G1.** Clips that bind nothing cost at most +2 % instructions and +2 % time at 1M entities on a quiet machine, on .NET and on Unity with Burst, at the same worker count. Report the tiering setting with every number.
- **G1b.** A bound step on an entity with no params costs at most +2 %.
- **G2.** A bound visit costs at most +15 % instructions over tl's per-entity path.
- **G3.** Resolve takes at most 0.5 ms for 1M entities x 4 params on 4 workers in Unity with Burst. Unchanged chunks cost 0.
- **G4.** Warm allocation is 0 B everywhere.
- **G5.** A library without params is byte-identical, every pinned hash and digest is unchanged, no test is loosened, and a fresh clone compiles.
- **G6.** Prove the wiring (rule 21g): change Dexterity, the template row, a default, and an anchor, and watch each one change the behaviour in Unity Play mode. Run two worlds side by side (rule 23).
- A second agent reruns the headline numbers (rule 16).

## 11. Phases (each ends green and pushed)

1. **P0.** Your yes on section 12.
2. **P0.5, extended experiment.** Extend the scratch experiment to the four untested paths (G0), and time the split path. If a path cannot keep its bits or its speed, change the design before P1.
3. **P1, tl core on .NET.**
   - Params in `tl.project.json`, the JSON field form, and the sidecar section with decode round trip.
   - `LibraryStep` bind ids and the bound bit, with `AbiVersion` 4.
   - Per-template param rows and the "has params" bit.
   - The split generator path and the cell opt-outs from the table in 4.1.
   - Then the TLGEN errors and the rebake-reference tests. Gates G1, G1b, G2, G4, G5 on .NET.
4. **P2, sv glue on .NET.**
   - The pack `params` and `anchors` (as lanes) with validation.
   - `Binds.g.cs` with the specified rounding and change-skip, the reference interpreter, `sv binds dump`, and the `ColumnView` lane pointer.
   - The coupled rollback protocol and its test.
   - `tests/Sv.Columns.Timelines` proves the digests equal hand-written cells. G3 on .NET.
5. **P3, Unity runtime.**
   - The `Tl.Gen.Unity` split path in Burst, `FoldLane` left null on bound steps, and param rows as job data.
   - `WeaveResolveSystem` in `ColumnsEventGroup`, and anchor authoring.
   - A PlayMode test: jump height follows Dexterity. G1 to G6 in Unity.
6. **P4, editor.** The clip mirror param reference per scalar field, with a drawer (`UnityMirrorEmitter.cs` emits one public field per clip field today). The Weave window, validation, Play-mode live values, and the designer guide.
7. **P5, UI views.** The generated view types, focus, `_Fraction`, `sv-fixed`, and a tl.unity.ui sample "hand and backpack HUD".
8. **P6, if wanted.** Latch, the v3 reader, and a pull mode only if a measurement asks for it.

**v4 first.** Only v4 has the Entities pairing with tl.unity today: one fixed-step clock, Burst glue, `ColumnView` (sv 0528, PRs #128 and #130). Its lanes are the int32 SoA chunks measured above. v3 follows with the same JSON: stat, intrinsic and event names, with the stat scale applied by the map. Note that v4 is still a preview (its API may change before 4.0.0).

## 12. Needs your yes

1. **tl JSON and library format:** `params` in `tl.project.json`, the `{"param", "default"}` clip field form, and a sidecar section in `game.tlib`. Libraries without params stay byte-identical.
2. **tl runtime and generator API:**
   - `LibraryStep.FirstBind`/`SecondBind` and the bound bit (`AbiVersion` 3 → 4; the size is unchanged).
   - Per-template param rows on `KindStore`.
   - The split generated path.
   - The `Tl.Core` change that re-evaluates bound pulse cells per entity.
   - The cell opt-outs for precombine and dense rows.
   - tl.unity's loader leaving `FoldLane` null on bound steps.
3. **tl.unity:** the generated clip mirrors get a param reference per bindable field, which changes their serialized shape, plus a `TlParams` component.
4. **sv:** the pack's `timelines.params` and `timelines.anchors`, and a public read-only lane pointer on `ColumnView`.
5. **tl.unity.ui:** generated view types, a `WeaveFocus` singleton, and the `sv-fixed` converter.
6. **The name.** "Weave" is the glue's name from `references/layers-and-library-roles.md`. This plan is its first job.

## 13. Open questions and risks

- **Precombine and dense rows.** They are the fast paths at the owner's scale. A content-heavy game that binds spans on Associative kinds loses them for those steps. Measure in P1 how much content that is.
- **Gather cost.** In Unity, ECS chunk order differs from sv slot order, and per-entity reads cost 2x more shuffled (4.2 vs 8.0 ms). Option: write param rows indexed by slot and let tl.unity read them through the entity's slot. That needs tl.unity to accept a host-supplied row index: decide in P3.
- **Param count.** With per-template layouts, a library can declare many params, and each template binds at most 31. Does any template need more?
- **Pulse order** when one entity has both table hits and per-entity entries in a tick: `Each`-mode applies may reorder (council 1, unverified). G0 must cover it.
- **Anchors to other packs** need those packs' worlds as inputs to resolve. Their step order must come first in the fixed step.
- **Feeds stay live** in v1. If designers expect "frozen at jump start", the latch option moves earlier.
