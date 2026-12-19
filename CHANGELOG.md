# Changelog

## Unreleased

Proposed as v3.1.0: new Unity systems and tl glue are added and v3 pack writing is fixed, with every pinned digest and every `PackHash` in the repository unchanged. Package versions: engine `com.sv.engine` 3.1.0, adapter `com.sv.unity.v4` 4.1.0, `com.sv.columns` and `com.sv.columns.entities` 4.0.0-preview.2 (their API changed, as a preview may). Upgrade: change `#v3.0.0` to `#v3.1.0` in the Unity package URLs (README chapter 6). The v4 rollback and Entities entries below were listed under v3.0.0 by mistake; they landed after that tag.

### Added
- `docs/v4-guide.md`: the course for the v4 preview (when to use v4 or v3, the host API, Unity, a v3 to v4 mapping, sharp edges), walking through the new runnable `samples/Sv.Columns.Hello`, whose output `eng/v3-verify.sh` and every CI leg check.
- v4 columns rollback: `new ColumnWorld(..., history: H)` keeps the last H frames' start state and inputs; `Rewind(frame)`, `Inputs(frame)` (insert, replace or remove actions and records of a past frame) and `Resimulate()` (also `ColumnRunner.Resimulate()` and Unity's `ColumnStepper.Resimulate()`). The resimulated world equals a fresh run of the corrected inputs bit for bit (sends refused at send included in `Dropped`); keeping history changes no digest. A resimulate replays only the chunks an edit can reach (an edit that spawns or despawns replays everything): one late input over a 32-frame window at 1M entities takes 0.24 s instead of 2.1 s. Sample: `samples/Sv.Columns.Rollback`. `docs/v4-spec.md` section 9.
- sv v4 in Entities and Burst: `packages/com.sv.columns.entities` runs the v4 frame as two Burst jobs with an `ISystem`, ECS components, bakers, an inspector and an Arena sample. `ColumnWorld.StepFused`, `OpenFrame`/`CloseFrame`, `ColumnFrame` and `ColumnView` give the same digests as `Step()` (`docs/v4-spec.md` section 9). The Unity bench compares Burst against the managed kernels at 20k and 1M entities.
- v4 columns: rollback on the Burst path. The fused frame keeps history like `Step()` (it used to throw on a world with `history > 0`): `OpenFrame` logs the writers' records, `KeepFrameRecords` logs records packed elsewhere, `CloseFrame(refused, lost)` logs the refused count, each resolved chunk is checkpointed, and `ResimulateFused` replays edited frames, partially when the edits spawn nothing. `ColumnsBurstHost` gains `Inputs`, `Rewind` and `Resimulate` as Burst jobs, and `ColumnsWorldAuthoring` a `History` field. Digests equal the classic world's, 0 B warm (spec section 10).
- Unity: sv and tl.unity pair in Entities on one fixed-step clock (#128, issue 0528). `SvClock.FixedStep` moves the v3 step into `SvFixedStepGroup`, after tl; `SvOutboxSystem<T>` sends tl's outbox cells as timeline records and `SvTimelineRequestSystem` (only with `com.tl.unity`) turns sv events into timeline requests. v4: `ColumnsFixedStepSystem`, `ColumnsState.Sets` for lane edits between frames, `ColumnsCardSystem<T>` and `ColumnsOutboxSystem<T>`. `sv pack --glue tl --host unity` also emits `GlueEntities.g.cs`.
- v4 column packs take an optional `timelines` section, and `sv pack <pack.json> --glue tl [--host unity]` emits the tl glue for it; `ColumnsTimelineRequestSystem` turns sv events into tl start and stop requests (#130, issues 0525 and 0528). v3: `SvWorldAuthoring` and `SvSlotAuthoring` bake the world, the fixed-step clock and the slot.
- Unity v4 columns timeline glue without code (studio audit 2026-12-18, gaps 11 and 12): `ColumnsWorldAuthoring` bakes the pack's `timelines.starts`, and `ColumnsTimelineStartSystem` turns them into `ColumnsTimelineRule`s once tl registers the named timelines; `ColumnsEntityAuthoring` gets **Hud** and **Hud Rows** toggles that make the HUD systems add the generated `Hud`, `WeaveHud` and rows to that entity; with `com.tl.unity` present, `ColumnsTimelineClockSystem` logs one warning when a render-frame world's pack starts timelines, so cards, outbox and starts are no longer skipped silently; it does not change the clock. `ColumnsTimelineRequestSystem` starts a timeline once when a rule is listed twice.
- `tests/Sv.Fuzz`: a mutation and lockstep fuzzer for v3 packs, v4 packs and the v4 world, with its crash corpus; CI replays the corpus and runs a short smoke on every push (#132, `docs/FUZZING.md`).
- Unity v3 scene authoring without code (studio audit 2026-12-18, gap 10): `SvWorldAuthoring` gets a **Pack** popup and `SvSlotAuthoring` a **Template** name. `sv pack --host unity` now also emits `PackWorldSource` in `PackJobs.g.cs` and registers `SvPackWorldSystem<PackWorldSource>`, which creates the world from the baked `SvWorldConfig`, spawns `SvTemplate` entities with slot cleanup, and `SvWorldReleaseSystem` disposes the world when its entity or ECS world goes. The generated pack's assembly must now reference `Unity.Entities`. Regenerate packs to get it; a pack generated before keeps working from code.

### Changed
- v4 columns rollback: an edit to a frame that leaves the history window before `Resimulate` runs is still refused, never dropped silently, but it no longer blocks the world for good. `DiscardLostEdits()` gives up the lost edit and keeps the edits still in the window (the next `Resimulate` starts from `OldestFrame`), and `EditedFrame` says which frame the next `Resimulate` starts from. The refusal message names the call (issue 0413, `docs/v4-spec.md` section 9).

### Faster
- v4 columns fused frame: a record set already in chunk order with nothing outside the world is bucketed in place instead of copied, which removes one pass over the records in record-heavy Burst frames (issue 0526).

### Fixed
- Unity: the render-frame clock's `SvStepSystem` now publishes `SvFrame` after each step, so `View` and `Events` are no longer empty off the fixed step (studio audit 2026-12-18, gap 26).
- Unity 7000.0.0a22 and newer compile the engine against .NET 10, so its `Vector256` lane helpers now run under Burst, and Burst turns `~v` on a `System.Runtime.Intrinsics` vector into all bits set. `Mask.NonZero`, `Mask.Differ`, `LaneScan.NonZero` and `LaneScan.Differ` and the changed mask in `CommitFold.Lane` now flip the extracted bit mask instead. Before, Burst digests differed from the .NET host in 14 twin replays, and emitted `== 0`, `!= 0` and `a == b` event conditions would have been wrong. The new `BurstLaneLawTests` compares every lane helper in Burst and managed code (#131, issue 0534).
- v4 columns: `SendFrom` from a source that is not alive (despawned, never spawned, outside the world) now sends as no source, like `Send`; it used to drop every scale rule, including those without a source condition (issue 0530).
- v4 columns: `Event`, `Entered` and `ChunkEntered` refuse an event index outside the pack instead of reading another event (issue 0531).
- v4 columns: `BeginFrame` twice, or `Reduce`, `Resolve` or `EndFrame` with no frame open, throw instead of corrupting the frame count or, with history, wiping the current frame's logged actions (issue 0532).
- v4 columns pack compiler (issue 0533): every problem is listed even when a name is declared twice (a name problem used to hide the rule problems after it); null lists, rules, ops and event names are `PackException` problems instead of crashes; a card-op problem is reported once and names the card; repeated atoms in one condition are merged as spec section 1.2 says; `CompiledPack.CardLane` no longer changes when the source `ColumnPack` is edited after compile; `Bound.Of(null)` throws instead of meaning a floor of 0; condition text reads lanes named `not`, `event`, `entered`, `bit` or `of`, and `+5`.
- v4 columns: an out-of-range `Resolve` part or `Reduce` writer, a `Send` during a running frame and history edits inside a frame are refused instead of crashing or corrupting the record log; a refused edit no longer marks its frame; after a rewind `OldestFrame` no longer names frames the ring has overwritten (#132, issues 0403 and 0405 to 0408).
- tl glue: every name is escaped in generated string literals, and names that would become one glue type (cards differing only in case, a card and an outbox channel) are reported instead of emitting a type twice (#132, issue 0404).
- v3 packs: the pack writer keeps unnamed channel numbers, refuses a template that sets one value twice and a card named like another card's value, and escapes tabs and line breaks in `Rules.map.txt`. Every pack in the repository reads with the same `PackHash` (#132, issues 0409 to 0412).
- v4 `PackJson`: nesting past 64 is a `PackException` instead of a stack overflow, and the duplicate-key check is linear (200,000 keys took 2 m 27 s to reject) (#113, issues 0523 and 0524).
- Tests: the v4 churn allocation test warms up as long as it measures and takes the least of three windows, so a runtime tier-up on Windows no longer fails it; a real allocation still does (issue 0527, IAFahim/sv#123).
- The Arena sample now copies the Dead event into `ArenaHealth.Dead` as its package description says, with a test against the classic world; the README and docs name the newest Unity 7 editor, the adapter's real test count (141) and a commit pin instead of the untagged `v3.1.0` (studio audit 2026-12-18, gaps 36 and 39).

## v3.0.0 (2026-11-26)

The first stable release of sv v3. Nothing a game can see changed since rc.4, and every pinned digest is the same. Upgrade: change `#v3.0.0-rc.4` to `#v3.0.0` in both Unity package URLs (README chapter 6). Package versions stay 3.0.0 (engine `com.sv.engine`) and 4.0.0 (adapter `com.sv.unity.v4`). The contract is final from v3.0.0 to v3.2.0: the owner approved v3.2.0 (stat layers and derived stats) on 2026-11-26 (`issues/0390-stat-layers-v3.2.0-readings.md`).

### Preview: sv v4 columns
- `src/Sv.Columns` and the Unity package `com.sv.columns` (`4.0.0-preview.1`) ship in this tag as a preview. They stand beside v3 and change nothing in it: their own pack format, their own pinned digest, no contract yet, and their API may change before 4.0.0. A v3 game does not need them.
- What it is: one integer fold per entity per frame from compiled per-template ops and 8-byte records, bit-exact against a slow reference interpreter, 0 B allocated warm. 1,000,000 entities x 500 column ops take 22 ms on 4 cores (v3: about 15 s as records); in Unity 7 on jobs, 20.3 ms. Spec `docs/v4-spec.md`, design and numbers `docs/v4-design.md`.
- Hardened before the tag (#111, issues 0513 to 0521): the sourced send is `SendFrom(source, target, ...)`; targets outside the world and channels past 15 are refused and counted in `Dropped`; `amount * hits` and `convert` are exact at any size; calls after `Dispose` throw instead of crashing; spawn, despawn and set throw during a frame; a reclaimed chunk no longer takes spawns of its old template. A deep fuzz at the pack limits (`eng/columns-fuzz.sh`) runs against the reference.
- Unity: `"com.sv.columns": "https://github.com/IAFahim/sv.git?path=/packages/com.sv.columns#v3.0.0"`. Its CI job is `.github/workflows/unity-columns.yml` on the self-hosted runner.

### Fixed
- Unity columns bench: its sourced quarter of records used the four-int `Send` overload removed in the v4 hardening, so it measured refused records (issue 0522).
- Unity: `SvStepSystem` frees the sv world handles of its ECS world when the system is destroyed, so disposing an ECS world no longer keeps its sv world alive (IAFahim/sv#107).
- Tests: `MalformedPackDiffTests` compiles each accepted mutation on its own thread with a 60 s hang limit, so one stuck compile can no longer stall CI.
- Docs: the repository is public; README chapter 6, `docs/API-BRIEF.md` and `docs/DEMO.md` no longer say it is private.

### Faster
- Seal: a chunk made of a few long sorted runs plus some unsorted records (the usual shape: a sender's sorted stream plus last frame's reaction records) is merged instead of fully re-sorted. 20k entities x 500 records per frame on 4 workers: Seal.Order 125 -> 52 ms, frame 295 -> 207 ms. `docs/BENCH-REPORT.md`, update "scale".

### Added
- `docs/DEMO.md` (a 10-minute demo script with real outputs) and `docs/API-BRIEF.md` (the full API and architecture, with the runnable `samples/Sv.ApiTour`).
- `v3-scale` benchmark: millions of entities x records per entity x live modifiers per entity.
- Unity CI on a self-hosted runner (`.github/workflows/unity.yml`, `eng/unity-ci.sh`, `eng/unity-bench/SvUnityBench.cs`): adapter compile, EditMode, PlayMode and a Unity-side million-entity benchmark. The job waits until a runner labelled `self-hosted, unity` is registered; `docs/CI-RUNNER.md` says how.

## v3.0.0-rc.4 (2026-11-14)

Fixes everything a fuzzing campaign and a red team found after rc.3. Upgrade: change `#v3.0.0-rc.3` to `#v3.0.0-rc.4` in both Unity package URLs (README chapter 6). Package versions stay 3.0.0 (engine) and 4.0.0 (adapter).

### Behaviour you can see
- `FrameLoop.Send` is single-threaded per frame and throws if a second thread calls it; give each game thread its own writer with `HostOptions.ExternalWriters` and `Sender(i)`. `Send` throws `ArgumentOutOfRangeException` for a kind or channel above 255.
- `FrameLoop.Rewind` (a rollback the game starts) drops the logged input after the rewound frame; play those frames again yourself. `Resolve` keeps the log.
- `Resolve` throws when the input-log cap (`InputLogFrameLimit`, `InputLogFrameBytes`) dropped records the replay needs.
- With one external writer and `ArenaPolicy.Grow`, `Send` grows the raw arena instead of dropping records; `ExternalDropped` counts drops on threaded or hard-capped paths.
- Records on a channel the pack does not have, or from a source outside the world, are dropped in Seal and counted in `RouteFaults` (the reference always did this).
- Calls after `Dispose` throw `ObjectDisposedException`.
- Packs are rejected when they compile: names that collide as C# identifiers (templates included), names that become `value__`, negative rule, card or template ids, value ids out of range. `sv run`, the web designer and `sv pack` now agree.

### Fixed (engine and reference now agree)
- 0401: `per: Frame/Source` emits whose `and` names different `taken`/`offered` channel sets could be skipped.
- 0505: the reference applied a buff refresh (remove and add one source in a frame) in the wrong order.
- 0506: entities in the chunk-rounded part of `EntityCapacity` lost their emits.
- 0507, 0511: hard-capped arenas merged and cut overflowing records differently in the engine and the reference.
- 0501, 0502, 0503, 0504, 0508, 0509, 0510, 0402: see the issue files.

### Proof added
- Fuzz harnesses: send order, rewind and replay, malformed packs (with C# compile of accepted mutations), pack round trip; hard-cap and odd-capacity differential checks; buff refresh shapes in the generator.
- Red-team and lead guard tests (`tests/*/RedTeam`): slot reuse inside the ring, sparse digests with rewind, `LatePolicy.Reject`, threads, arena limits, pack name limits, extreme numbers.
- Unity: Play-mode proof that the auto-created `SvStepSystem` steps sv in the default world; `eng/player-smoke.sh` can target Windows and IL2CPP (not yet run, issue IAFahim/sv#99).

## v3.0.0-rc.3 (2026-11-14)

First v3-only production-test candidate: the sv 2.1 engine removed; CI determinism on six hosts.
