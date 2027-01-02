# sv in Unity 7

The newest Unity 7 editor (the `sv Unity` CI job ran 7000.0.0b2 on 2026-12-20), Entities 7.0.0, Collections 7.0.0, Burst 2.0.0. sv does not reference tl or Unity; the Unity adapter and the tl glue live in the host.

## Export starting state for a .NET host

Use Edit Mode and choose an **existing empty folder** for each export. Cancellation leaves the folder alone.

- **sv pack** (`com.sv.unity.v4`): open **Window > sv > Pack Authoring**, load the pack and choose
  **Export pack JSON**. This validates the four current editor buffers, including unsaved changes.
  To include the initial scene, set the namespace beside Regenerate to the world's Pack, select the
  GameObject with Sv World Authoring and choose **Export pack + selected world JSON**.
  Keep the pack window open for Studio. Clear selection there for pack only.
- **Columns** (`com.sv.columns.entities`): assign the pack JSON TextAsset and choose **Export Columns JSON**
  from the Columns World Authoring component menu. Select that world for Studio.

The optional Studio actions write the same files. A scene export reads the selected world's scene
and uses each bound GameObject's unique name as its key. Renaming an object changes its key.
Use active objects with assigned worlds, known templates and enough capacity for separate
64-slot chunks per template. A capacity of 65 gives two chunks, so 66 entities of one template
fit. Three templates need three chunks. Keep every object assigned to a world in that world's
scene. The exporter names any binding to it in another loaded scene and stops before writing.
Entities are sorted by ordinal name, so use names instead of
assuming Unity slot numbers. This is authored initial state. Scheduling, job settings, live values
and future input belong to the host. Fixed slot bindings need application code. Packs with tl
bindings and Columns HUD or timelines need the corresponding separate integration.

The [portable sample](../samples/Sv.Export) shows both directory layouts. Run
`dotnet run --project samples/Sv.Export -c Release` from the checkout. To test exports with the same
game rules and names, append `-- <HelloFolder> <ArenaFolder>`.
The build copies [Hello](../packages/com.sv.unity.v4/Tests/Editor/Hello) and
[Arena](../packages/com.sv.columns.entities/Tests/Editor/Arena) from the packages into the sample output.
Each Editor test reads its fixture from the installed package.

## Packages

| Package | What it is |
|---|---|
| `com.sv.engine` | `Sv.Core`, `Sv.Host` (runtime) and `Sv.Rules` (editor only) copied verbatim from `src` by `tools/sync-unity.sh` (`--check` fails on drift) |
| `com.sv.unity.v4` | the adapter: generated Burst jobs per frame phase, `SvWorld`, `SvStepSystem` and the fixed-step systems, `SvSlot`, `SvOutboxSystem<T>`, reload hook, pack authoring window; `Sv.Unity.V4.Tl` (only with `com.tl.unity`): `SvTimelineRequestSystem`, `SvTimelineClockSystem` |
| `com.sv.columns` | sv v4: `Sv.Columns` copied verbatim by `tools/sync-unity.sh`, plus `ColumnHost` (MonoBehaviour) and `ColumnStepper` (managed jobs) |
| `com.sv.columns.entities` | sv v4 in Entities and Burst: the frame as two Burst jobs, an `ISystem`, components, bakers and an Arena sample (below) |

Edit shared C# in `src`. Run `bash tools/sync-unity.sh` to refresh both packages and `bash tools/sync-unity.sh --check` to compare the sources, assembly definitions, compiler settings, checksums and columns fixtures. The same command refreshes the Hello and Arena sample packs. Restore missing tracked metadata from git to preserve GUIDs. For new paths, sync copies the files and reports missing metadata. Import once in Unity, commit the generated metadata and rerun the check. Keep the Unity jobs and authoring in the adapter folders. `HostPack.Plan.cs`, `ColumnRunner.cs` and `HostParams.cs` belong to the .NET host. The mirror excludes them.

## Use

1. Add `com.sv.engine` and `com.sv.unity.v4` to `Packages/manifest.json` as `"file:<sv checkout>/packages/<name>"`.
2. Write the pack (`values`, `rules`, `cards`, `templates` `.sv.json`) with the authoring window (Window > sv > Pack Authoring) or by hand and generate with `sv pack <folder> --host unity --namespace <ns> --out <dir>` or the window's Regenerate. The output is `Values.g.cs`, `Kernels.g.cs`, `HostKernels.g.cs`, `PackData.g.cs`, `PackJobs.g.cs`, `Rules.map.txt`. Put it in a game assembly that references `Sv.Engine.Core`, `Sv.Engine.Host`, `Sv.Unity.V4`, `Unity.Entities`, `Unity.Burst`, `Unity.Collections`. `PackJobs.g.cs` also holds `PackWorldSource` (the pack's name, its templates by name, `Create`) and registers `SvPackWorldSystem<PackWorldSource>`, which lets a scene create the world without code (step 5).
3. `PackWorld.Create(new HostOptions { Workers = ..., Parts = 64 })` returns an `SvWorld<HostKernels>`. `Spawn(template)`, `Send(...)`, `Modify(StatOp)`, `Step()`, `Read(slot, lane)`, `Digest()`.
4. In ECS: `SvEntities.Publish(entityManager, world)` creates the world handle entity, `SvEntities.Attach(entityManager, entity, world, template)` gives an entity a slot, and `SvStepSystem` (in `SimulationSystemGroup`, first) kills the slots of destroyed entities and steps the world. `SvWorlds.DisposeAll()` runs before every assembly reload.
5. Put one `SvWorldAuthoring` on a GameObject in a SubScene and pick the generated **Pack**, clock, capacity, workers and parts. For each `SvSlotAuthoring`, drag the world authoring component to **World** and enter a **Template** from the pack's `templates.sv.json`. A loaded ECS world can host one sv world. If more than one authored world is loaded, the system reports the conflict and waits for a single choice before spawning more units.

   During initialization, the generated `SvPackWorldSystem<PackWorldSource>` creates the world and gives matching entities slots in entity order. A missing template reports the pack's available templates. Destroying an entity frees its slot at the next step. Unloading the world config removes the slot bindings and disposes that world. Surviving entities with templates can spawn again when the same pack returns. Disposing the ECS world also disposes its authored sv world. Leave **Pack** empty when publishing from code as in step 4. Leave **Template** empty to bind a fixed **Slot**.

## Proof

`COMPILE_ONLY=1 T=c1 bash m8-run/locked.sh m8-run/gate.sh` then the same without `COMPILE_ONLY` (scripts in `eng/m8-run`, set-up in `docs/M8-HANDOFF.md`). Expect 0 `error CS`, 0 `warning CS`, 0 `error BC` and every EditMode test green. Every generated job carries a probe: 1 means it ran as a Burst job.

## Player builds (Burst AOT; Linux CoreCLR proven, Windows and IL2CPP selectable)

The target follows the OS (`linux64`, or `win64` under Git Bash on Windows; override with `SMOKE_TARGET`) and the backend is `SMOKE_BACKEND=coreclr` (default) or `il2cpp`; the build fails if the backend did not take. The run line also prints `il2cpp=yes|no` (a `GameAssembly` file next to the player). On Windows set `U` to `Unity.exe`, for example `U="/c/Program Files/Unity/Hub/Editor/<version>/Editor/Unity.exe" SMOKE_BACKEND=il2cpp bash eng/player-smoke.sh`.

`bash eng/player-smoke.sh` builds a Linux player from a throwaway project (the three test packs as a runtime assembly, the 37 twin journals under StreamingAssets), runs it headless and replays every journal at 1 and 11 job workers: every per-frame digest must equal the .NET host's and every phase must run as Burst (`SvProbe.ManagedRuns` 0). Set `KEEP=1` to keep the project, `U` for another editor. Result on 2026-11-14 (Unity 7000.0.0a16, `LinuxStandaloneSupport` CoreCLR player): build Succeeded, 0 error CS, 0 error BC, `lib_burst_generated.so` present; `SVSMOKE summary cases 74 frames 324 failures 0 maxJobWorkers 11 managedRuns 0`. This editor ships CoreCLR players only (no Mono, no IL2CPP variation installed), so those backends are not covered.

## tl in Unity (plain host, M9 Unity leg)

tl runs inside Unity on its plain host: `TimelineWorld`, `PlaybackTable`, `KindStore` and the generated system over managed column arrays, on the main thread or `TlWorkers`. No SubScene, Timeline asset or ECS system is involved. The worked example is `packages/com.sv.unity.v4/Tests/Tl` (NorthStar3).

1. Import `com.tl.unity` (`"com.tl.unity": "file:<tl checkout>/unity/com.tl.unity"` or `https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#<commit>`). The plain path uses only its `Tl.Core` assembly, whose sources equal tl's `src/Tl.Core`. Do not list `com.tl.unity` under `testables`: its own test assemblies would register kinds twice. The sv tl leg (`Sv.Unity.V4.TlGenerator`, `Sv.NorthStar3`, `Sv.Unity.V4.TlTests`) compiles only when `com.tl.unity` is in the project (`versionDefines` set `SV_TL_UNITY`) and tests are included, so a project without tl still compiles the rest of `com.sv.unity.v4`.
2. The test assembly uses `Tl.Gen.Plain.dll` as a Roslyn analyzer. Set `TL_ROOT` to the tl repository (default `../tl`) for both hosts. `TL_UNITY_ROOT` overrides Unity resolution and can point at the same root or a legacy checkout with a top-level `com.tl.unity`. After tl publishes a revision, use a clean checkout at that revision, run `bash eng/tl-plain-sync.sh sync` from sv. It runs tl’s `tools/sync-unity.sh --check`, then copies the compiler tool from the selected package's `Tests/Plain/Generator` or `Tl.Unity.Generate.Plain` folder and records the source fingerprint, DLL blob, SHA256 and tl commit in `eng/tl-plain.stamp`. Run `bash eng/tl-plain-sync.sh check` to verify the vendored tool offline and compare against the checkout when available. CI uses the stamp. Local Unity probes prefer a unified sibling checkout when no override is supplied. The analyzer sits in a folder with its own asmdef (`Sv.Unity.V4.TlGenerator`), and the game assembly references that asmdef, so the analyzer runs on the game assembly only. Its plugin settings are label `RoslynAnalyzer` and no platforms. Set them through Unity, never in the `.meta` by hand: an `-executeMethod` in the scratch project that calls `PluginImporter.SetCompatibleWithAnyPlatform(false)`, `SetCompatibleWithEditor(false)`, `SaveAndReimport()` and `AssetDatabase.SetLabels(dll, new[] { "RoslynAnalyzer" })`. The committed `.meta` carries the result. Unity cannot run that method while a script fails to compile, so do it before adding code that uses the generated system.
3. `Tl.Gen.Plain` runs on any assembly with a timeline declaration (clips, tracks, kinds, states), as tl's .NET generator does (since tl.unity `6d613db`; before it, the glue had to carry an empty `[TimelineSystem]` struct). It emits `Tl.Generated.TlAuto_<AssemblyName>`, the same code tl's .NET generator emits. Since tl `d87d1998` there is no module to install: the host builds the generated struct and calls `Run`.
4. Bake the library with tl's `tlb library` over the timeline JSON, against the compiled game assembly: `dotnet Tl.Bake.dll library Tests/Tl/Glue/Timelines~ --assembly <project>/Library/ScriptAssemblies/Sv.NorthStar3.dll --out Tests/Tl/Glue/game.bytes --no-sources`. The library metadata records the clip type's assembly name, so the Unity glue assembly has the same name as the .NET one (`Sv.NorthStar3`). Then the bytes equal the library the .NET host bakes in code. `tests/Sv.NorthStar3/UnityLegTests.cs` checks three things: the Unity glue equals the emitter output, `game.bytes` equals `Rig.Library()`, and the fixture bakes to the same bytes. `SV_UPDATE_TWIN=1` rewrites the glue and `game.bytes`.
5. Each frame: `NorthStar3Timelines.TickAndFillOutboxes()` (tl `Tick`, then `TlAuto_Sv_NorthStar3.Run` adds the clip amounts to the `[TlState]` outbox columns), then `Outbox.Send(world.Loop, cells, channel, kindLane, targetLane)` per timeline channel (Collect: the cells become `Origin.Timeline` records), then `SvWorld.Step()` (the generated Burst jobs), then `TimelineRequests.Apply` with the frame's events.

Proof: `Sv.Unity.V4.TlTests` replays the five NorthStar3 journals at 1 and 11 job workers. tl writes the outbox, and Collect feeds the SvWorld. Each frame, the cells tl wrote equal the timeline sends the .NET host collected, and every per-frame digest equals the journal's, including the pins `A566FAEC8837BA57` and `2D6A06776AE25DCB`.

## tl and sv in Entities (one clock, Burst glue; issue 0528)

The tl Unity package ticks in `TlSimulationGroup`, inside `FixedStepSimulationSystemGroup`. sv has two clocks, picked per world handle, and exactly one runs:

- **Render frame**. `SvStepSystem` steps once per rendered frame, first in `SimulationSystemGroup`, then publishes `SvFrame` (the view, the external sender and the step's events) for systems that run after it in the frame. Use `SvEntities.Publish(manager, world, SvClock.RenderFrame)` to keep this clock when a timeline library loads. The event and outbox glue below runs on the fixed step only.
- **Fixed step**. `SvEntities.Publish(manager, world, SvClock.FixedStep)` adds `SvFixedStep` to the handle entity. Then `SvFixedStepGroup` (last in `FixedStepSimulationSystemGroup`, so after tl) runs `SvOpenFrameSystem` (kills released slots, publishes `SvFrame`), `SvSendGroup` (systems that send into the open frame), `SvFixedStepSystem` (steps, republishes `SvFrame` with the frame's events) and `SvEventGroup` (systems that read the events). One fixed tick is one tl tick, then one sv step, the order `Outbox.Send` assumes in .NET. `SvStepSystem` skips a handle with `SvFixedStep`.

`SvEntities.Publish(manager, world)` uses the automatic clock. It starts on render frames and moves to fixed steps when `SvTimelineClockSystem` (`Sv.Unity.V4.Tl`) finds a `TimelineLibrary` in that ECS world.

The baker honors the **Clock** on `SvWorldAuthoring`, including when you publish on its config entity from code. Fixed Step remains the default. Existing scenes that saved Render Frame (0) now keep it when tl loads. If your scene relied on automatic promotion for timeline requests or outbox sends, select Fixed Step (1) and rebake the SubScene.

`SvFrame` is unmanaged: `World` (a `WorldView` for `Lanes.Read`), `Sender` (the external `EffectWriter*`), `Events`/`EventCount` (the last step's `HostEvent`s), `Frame`, `LastDigest`. sv never references tl:

1. `SvOutboxSystem<TCell>` (Burst `ISystem`, in `com.sv.unity.v4`, in `SvSendGroup`) reads every `TCell : IComponentData, ISvOutboxCell` on an entity with `SvSlot`, turns each non-zero cell into the record `Outbox.Send` makes (source the slot, target from the aim lane holding slot + 1 or 0 for self, kind from the kind lane clamped to 0..255, `Origin.Timeline`) and zeroes the cell. When a tick holds more records than the raw arena has room for, the rest wait in the frame and `SvWorld.Step` sends them after growing the arena, so they still arrive in that tick, as in .NET. With `ArenaPolicy.HardCap` or several `ExternalWriters` the arena does not grow: the rest are refused and count in `Refused` and `ExternalDropped`. Your own Burst system that calls `Sender->Send` gets `false` from a full arena, so raise `RawCapacity` for it.
2. `SvTimelineRequestSystem` (Burst, in `Sv.Unity.V4.Tl`, compiled only with `com.tl.unity`, in `SvEventGroup`) reads the step's events and the `SvTimelineRule` buffer on the handle entity, and adds `TlRequests.Start`/`Stop` to the `DynamicBuffer<TimelineRequest>` of the entity whose `SvSlot` raised the event. tl applies them on the next tick, as `TimelineRequests.Apply` does in .NET.
3. `sv pack <folder> --glue tl --host unity` also writes `GlueEntities.g.cs`: per timeline channel a `partial struct XOut : ISvOutboxCell` (channel, kind and target lanes from the pack's `Kind` and `Target` intrinsics) and its `RegisterGenericSystemType(SvOutboxSystem<XOut>)`, plus `TimelineRules.AddTo(rules, findTimeline)`, one rule per event that starts a timeline. tl.unity's generator makes each `[TlState] XOut` an `IComponentData` and emits `TlKindSystem<TlAuto_<Assembly>_Jobs>`. Resolve timeline names once on the main thread: `TimelineRules.AddTo(SvTimelines.Rules(manager, handle), library.Find)`.
4. A tl player is an entity with `SvSlot`, `Playback`, `TimelineRequest`, `TimelinePlaying` (disabled), the `XOut` cells and each kind's `Types` (then `Init`).

Proof: `Sv.Unity.V4.TlEntitiesTests` builds a World in code (`TimelineKindTickSystem`, the generated `TlKindSystem`, the sv fixed-step systems, the two outbox systems and the request system) from `game.bytes`, gives every NorthStar3 slot a tl player entity and replays the five journals at 30, 60 and 144 rendered fps, at 1 and 11 job workers. Each fixed tick the cells tl wrote equal the journal's timeline sends, every digest equals the journal's (pins `A566FAEC8837BA57`, `2D6A06776AE25DCB`), sv steps exactly as many ticks as the journal has frames whatever the render rate, and the glue systems and every frame phase report Burst. `Sv.Unity.V4.Tests.SvClockTests` checks that each clock steps alone. Baked: `SvWorldAuthoring` (assembly `Sv.Unity.V4.Authoring`: pack, clock, capacity, workers, parts; bakes `SvWorldConfig` and, on the fixed step, `SvFixedStep`) and `SvSlotAuthoring` (bakes `SvTemplate`, or `SvSlot` when its Template is empty) sit beside a `PlayableDirector` that tl.unity's `TlDirectorBaker` bakes. With a Pack picked, the world is created and its template entities spawned as in Use step 5; with Pack empty, build the sv world from the config (`SvEntities.ClockOf`, `SvWorldConfig`) and publish it onto that entity with `SvEntities.Publish(manager, world, config)`, as `TlSceneTests` does. `TlPoisonScene` (menu `sv/Samples/Build Tl Poison Scene`) writes the sample: a poison timeline asset, a SubScene with the world and one director on a status slot. `TlSceneTests` bakes the same objects, plays both NorthStar3 poison journals at 30, 60 and 144 rendered fps and checks every frame digest against the .NET host.

tl glue: `sv pack <folder> --glue tl` and `docs/V3-HANDOFF.md` (M9). The old adapter v3 (`com.sv.unity`: `SvHost`, `SvLinkRegistry`, `SvJobs`) was deleted in M11; its history is in git and its issues are `issues/0127`, `0140`, `0142`.

## Chain a Timeline field to v3 Health

The optional `Sv.Unity.V4.Tl` adapter reads an existing v3 slot. Its editor compiler runs when you author a source. The SV pack, TL declaration, clip and source map are separately editable. A project without the TL package pays no registration, row storage or sampling cost.

1. Install `com.sv.engine`, `com.sv.unity.v4` and `com.tl.unity`. Put the four files of the v3 pack under Assets. The **Hello** sample has a hero with the integer intrinsic `Health`. Put an independent file named `hero.timelines.json` containing `{}` outside that pack folder, also under Assets.
2. Create **sv > Timeline sources** in the Project window. Select its `values.sv.json` asset and the separate timelines file. On a TL clip integer field click **Chain…**, choose that source asset, name the TL parameter `health`, choose the hero and `Health`, then **Chain**. A bool field also asks for a threshold. Choose **Other Timeline source** for the previously registered provider, including the v4 columns UI. In a project with no v3 source assets the previous handler receives the click directly.
3. Chain checks the source against the selected pack and declared type before writing it and binding the clip. You can also edit the separate JSON directly. Declare the TL parameter and its type in Project Settings > Tl > Params, choose the source asset and click **Compile Timeline sources** after editing JSON, pack or declarations. Rebuild the TL library after adding/changing a declaration. Commit the source JSON with the rebuilt binding. A different SV hash or missing or mistyped TL parameter stops binding at load.
4. In the **Timeline sources** Inspector click **Export pack and Timeline sources** and select a separate destination folder. The optional adapter checks the current pack and JSON against TL declarations on disk. It writes the four v3 source files, the editable source under the fixed name `timelines.sv.json` and the referenced TL types in `timelines.types.json`. The hidden `.sv-timelines` receipt lets the exporter replace its own unchanged files on a repeat export. Local changes to generated files stop the export. Keep other files in place. To import, select the exported `values.sv.json` and `timelines.sv.json` in a new Timeline sources asset, declare matching types from the type list and compile. The clip and TL library travel through TL's own authoring tools. The standalone Pack Authoring export keeps its existing file set.
5. In your host, open once after loading the generated `HostPack`, its simulation and the TL library. `manager` belongs to the player's ECS world. `state` is your v3 `FrameLoop.World` (for `SvWorld<TKernels>`, use `world.Loop.World`). Bind the player's existing sv slot. After sv finishes writing and before the next TL step, sample once. Resample after every rewind or replay before TL consumes it again.

```csharp
var bridge = binding.Open(manager, pack, state, library);
bridge.Bind(player, slot);
bridge.Sample();
```

### Owner, clock and teardown

The host chooses the clock. On the main thread, finish SV's frame writer, then call `Sample()` before TL schedules that frame's reads. After a rewind or replay, sample again before playback. The binding never steps, creates or rewinds the player. A missing source for the template selects the clip's authored default. TL playback history belongs to the host.

TL's tick and generated kind/feed jobs pass a read-only `TimelineParamRow` component handle through their system dependency. The publisher waits for readers and writers of that component before writing native memory. If a custom job borrows a TL parameter pointer directly, include the same read-only component handle and register its dependency, or explicitly finish the job before mutating or disposing the bridge. The sample loop skips the fence when it has no players. Adding or removing row components is a structural ECS change on attach and detach. Normal sampling leaves the archetype alone.

Keep the returned bridge with the actor owner. `Bind(player, slot)` requires a live slot and an enabled entity. If the player carries `SvSlot`, its value must match. Explicitly `Unbind(player)` when disabling, then `Bind` after reactivation. Sampling also retires disabled or destroyed players, lost ownership, mismatched `SvSlot`, deaths and slot reuse. Once detached, a different occupant needs a fresh bind. A successful chunk import starts fresh identities for that chunk. Rewind keeps a surviving occupant's identity. `Resolve` replays a logged spawn as the same occupant, so its identity and its binding stay too. After your own `Rewind`, a unit that your game spawns again is a new occupant and needs a fresh bind. Reacquisition at the same numeric slot creates a new lifetime even when sampling skipped the whole death quarantine. `World.TrackSlots()` provides this host-only observation. The first observer shares a directory with other observers, with counters allocated by watched chunk. The last observer frees the generation counters. Successful import provenance is retained separately within the rewind ring so an observer attached later can still retire a discarded imported lifetime. No extra snapshot bytes, digest lanes or stepping phases.

Use one publisher per ECS world. Call `Dispose()` on disable or shutdown, including when the ECS or SV owner has already been disposed. Repeated disposal is safe. If the publication disappears or changes owners, the next active sample retires this bridge and respects the replacement. Open again and bind players when the new SV world and TL library are available. Dispose before rebuilding the TL library. The bridge owns the row table and its binding components, the host owns the players, worlds and library.

### Editable files outside Unity

The separate source file with the hero-only mapping is:

```json
{"params":{"health":{"hero":{"terms":[["self.Health","1"]]}}}}
```

Preview and bake the same data with the CLI from the repository root. `--int health` declares an integer field. Numeric sources otherwise produce single-precision bits, and conditions are bool. In Unity, the TL declaration supplies this type.

```sh
sv params dump packages/com.sv.unity.v4/Samples~/Hello/Pack --params hero.timelines.json --int health --set Health=17
sv params bake packages/com.sv.unity.v4/Samples~/Hello/Pack --params hero.timelines.json --int health --out hero.bytes
```

### Inspect and scrub v3 sources

Select a **Timeline sources** asset and open **Window > sv > Weave Overview (v3)**. The matrix lists the TL parameter, declared kind and source for each template. An explicit template overrides `*`. A missing rule uses the clip default. Refresh after changing project declarations. **Tl > Export Params Guide** includes the authored source JSON. If the v4 package is installed, its overview and preview hooks remain available.

For edit-time scrubbing, select a scene Playable Director with the desired Timeline, choose a template and click **Scrub with this template**. Move the playhead to resample against the authored template defaults. The override belongs only to this director and clip library in the current editor session. Closing the window, changing selection in the fields, exiting the current mode or reloading scripts releases its rows. **Stop scrub override** returns the director to the baked values. Another director using the same Timeline keeps its own preview.

In Play mode the clip inspector displays the last published value, slot, template and formula for up to eight current bindings per source opened with `SvWeave.Open`. It reads the published table on demand. Sampling, time and rewind stay with the owner. Recompile the source and reopen its binding after source edits. The live view does not step SV or write into the game.

A code-created host can load `Sv.Host.HostParamRows.Load(bytes, pack)` once. `rows.Sample(state, slot, buffer)` returns the template index or -1. Read entries in `rows.LayoutOf(template)` order. A row has `rows.Stride` integers. Use `new SvTimelineRows(manager, state, library, rows)` to publish an externally baked program directly. Keep these files separate from the generated kernels. The same timeline sources can be edited and recompiled without regenerating the pack.

For maintainers, `python3 tools/sync-weave.py --check` verifies the optional runtime reader and editor compiler. Run without `--check` after changing the canonical v3 reader, JSON parser or rounding law. Both mirrors use the existing checked schema rules and exact integer rounding. Only the optional Editor assembly includes the JSON compiler. The runtime has no v4 columns assembly dependency.

### Watch a v3 rule change an existing clip in Studio

Choose **Studio > Build Showcase** in a fresh Studio checkout. If the scene already exists, save your changes before using **Studio > Rebuild Showcase...**. Open **Assets/Showcase/Leader Pull.playable** and inspect **Gain** on the **Pull** clip. **Chain…** shows the v3 source on that clip. The Leader's gain follows `self.Health` times 0.16, rounded to the nearest integer. A drop from 100 Health to 80 changes the gain from 16 to 13.

In Play mode, clear **Leader Pull** on the **Showcase** object to try the authored gain of 16. Assign **Leader Health** again to follow the first Lego unit's Health. The [verification record](../issues/0540-v3-weave-params-in-unity.md) identifies the package versions and the test that checks both the clip and the Gi emitter on every change.

## sv v4 columns in Entities and Burst (`com.sv.columns.entities`)

Add `com.sv.columns` and `com.sv.columns.entities` as `file:` packages; the second pulls Entities 7.0.0, Burst 2.0.0 and Collections 7.0.0.

1. Put `ColumnsWorldAuthoring` on one GameObject in a SubScene and wire the pack JSON `TextAsset`, capacity, writers, resolve parts (0 picks four per job thread), kernel and history (frames kept for rollback; 0 keeps none). Its baker compiles the pack (a broken pack fails the bake with its place) and bakes it into a `ColumnsPackBlob`.
2. Put `ColumnsEntityAuthoring` on each unit, wire the world authoring and pick the template and any lane values from the popups. The baker stores the names on the entity, so baked units and prefab instances can resolve them in whichever pack is active at spawn.
3. `ColumnsStepSystem` (`ISystem`, last in `SimulationSystemGroup`) steps the render-frame clock. Both clocks share the lifecycle that reads one config and publishes one host entity with `ColumnsState` (`View`, `Sender`, `Sets`, frame, dropped and Burst probes) and `ColumnsHostHandle`. Each tick closes the previous frame, applies queued lane edits, and packs queued outbox records using the source slot's aim and gate. It then despawns removed bindings in ascending slot order, spawns new ones in entity order with their lane values, adds `ColumnsSlot` and `ColumnsSlotCleanup`, and schedules the frame.
4. Game systems send from Burst jobs: take `SystemAPI.GetSingleton<ColumnsState>().Sender` into an `IJobEntity` and call `Send(target, channel, amount, hits)` or `SendFrom(source, target, ...)`; a refused record counts in `Dropped`. Read lanes in later systems' jobs with `View.Get(slot, lane)`, `View.Event`, `View.IsAlive`. The step system writes `ColumnsState` and the readers read it, so Entities orders the jobs; on the main thread call `CompleteDependency()` on a `ColumnsState` query first.

5. `ColumnsState.Sets.Set(slot, lane, value)` queues an edit. Edits sort by slot, lane and value, so the larger value wins for a slot and lane. Edits for dead slots and engine lanes count in `ColumnsBurstHost.RefusedSets`.
6. Fixed step (for com.tl.unity, which ticks in `FixedStepSimulationSystemGroup`): tick `Fixed Step` on `ColumnsWorldAuthoring`, or add `ColumnsFixedStep` to the config entity. With `com.tl.unity` in the project, `ColumnsTimelineClockSystem` (`Sv.Columns.Entities.Tl`, `InitializationSystemGroup`) logs one warning when a world whose pack starts timelines steps on the render frame, because the timeline glue then never runs; it does not change the clock. Then `ColumnsFixedStepSystem` steps once per fixed tick, last in that group after `ColumnsSendGroup`, and `ColumnsStepSystem` leaves the config alone. Two generic Burst systems in `ColumnsSendGroup` take tl's cells (any `IComponentData` on an entity with `ColumnsSlot`), cards first: `ColumnsCardSystem<TCell : IColumnsCardCell>` turns a non-zero `Level` into a `Sets` edit of the card's lane (`Card` names it; the card's timer channel ends it, so no records are sent), and `ColumnsOutboxSystem<TCell : IColumnsOutboxCell>` turns a non-zero `Amount` into `SendFrom(slot, target, channel, amount)` (target from the `TargetLane` holding slot + 1, or self). Both zero the cell; names resolve against the pack when the system starts. Register each with `RegisterGenericSystemType`.
7. Generated tl glue: list the cards, outbox channels and event starts under the pack's `timelines` section and run `sv pack <pack.json> --glue tl --host unity --namespace <ns>`. `Glue.g.cs` holds the tl kinds, clips and tracks; `GlueEntities.g.cs` holds the cells (`IComponentData`, `IColumnsCardCell` or `IColumnsOutboxCell`), their `RegisterGenericSystemType` lines and `TimelineRules.AddTo`. With `com.tl.unity` in the project, `Sv.Columns.Entities.Tl` adds `ColumnsTimelineRequestSystem` (Burst, in `ColumnsEventGroup` after the fixed step): its rules come from the pack without code: `ColumnsWorldAuthoring` bakes each `timelines.starts` entry as a `ColumnsTimelineStart` (event index, timeline name), and `ColumnsTimelineStartSystem` runs after tl registration. A start binds only when exactly one registered timeline with that name is loaded. Two instances of the same timeline can share one binding. Distinct timelines with the same name produce a warning and suspend that authored rule until only one remains. Loading and unloading timelines updates authored rules while preserving rules added in code. Use `TimelineRules.AddTo(ColumnsTimelines.Rules(manager, config), pack, findTimeline)` to add manual rules. A rule listed twice starts its timeline once. An event that enters on a slot adds `TlRequests.Start` to the `TimelineRequest` buffer of the entity with that `ColumnsSlot`; one that leaves adds `Stop`. `docs/v4-guide.md` section 6 has the pack format.

   Run the Unity pack generator again after changing a HUD's lanes, percent formulas, events, anchors, or rows. On `ColumnsEntityAuthoring`, tick **Hud** for the generated `Hud` and `WeaveHud`, or **Hud Rows** for the generated row buffers. Baking requires one generated HUD registration matching the exact schema of the assigned world pack. It reports missing or duplicate registrations. A pack change removes components added by the old schema while preserving components added by game code.

Changing the clock or replacing the config retires the old host before the new clock's sends or step. Surviving bindings respawn from the active pack's defaults and apply their lane overrides. HUD indices and timeline parameter rows refresh for the new host, and rebinding clears held-event bits. Destroying the ECS world disposes its host.

- **Numeric bindings** use `ColumnsTemplate.Value` and `ColumnsLaneValue.Lane` as IDs in the pack active at spawn. This also applies to disabled entities enabled after a swap and to live entities respawned into a replacement host. For example, if a swap changes template 0 from `hero` to `npc`, a numeric binding to 0 spawns an `npc`.
- **Named bindings** come from authoring or `ColumnsBindings.SetNamed`. Use these to keep the same template and lane names across pack swaps. `SetNamed` replaces the full named binding, including its overrides. Pass an empty override span to remove all overrides. Removing `ColumnsTemplate` releases its named binding at the next step.

An unknown name or out-of-range ID keeps the entity pending while the batch processes the other entities. The stepper uses read-only ECS change versions to skip unchanged pending chunks, and logs each failed binding once per change to its inputs or the active pack. A valid binding waiting for a free slot can retry with its resolved IDs. Edits made while it waits take effect on its next spawn.

Edit a binding through `EntityManager`, `ColumnsBindings.SetNamed` or a buffer you fetch in the same frame. Unity Entities tracks changes when write access is taken, so a `DynamicBuffer` handle kept from an earlier frame can write without the stepper noticing, and the entity stays pending until something else changes it.

Outside ECS, `ColumnsBurstHost(pack, capacity, writers, parts, kernel, history: h)` runs the same frame: `Schedule(dependsOn)`, `Complete()`, `Step()`, `Sender`, `View`, `World`.

In the v4 Chain picker, give each external pack JSON asset the exact name used by its anchor, for example `bags.json` for `"pack":"bags"`. Assign that asset to a Columns World in an open scene. Chain reads each target's own lanes and flags missing or ambiguous schemas before updating the clip. Multiple worlds using the same asset share one schema. Authoring validates names. The host supplies live views during playback.

With the optional tl integration, bind each external `timelines.anchors` pack by its exact name after creating the consumer world's `ColumnsWeaveSystem`. For example, keep the lease from `ColumnsWeaveSystem.BindAnchor(consumerWorld, "bags", bagHost)` for as long as the consumer reads that host. The anchor lane stores the target slot plus one. Zero and dead slots contribute zero. Reusing a slot makes it refer to its new occupant.

Register, step and release on the main thread. Schedule the external hosts first. The consumer completes their pending steps and finishes the cross-pack reads before returning. Keep the hosts and their packs alive through this update. After a rewind, restore all participating worlds before resolving again. Dispose the lease to remove its binding, then bind a replacement under the same name. Duplicate names in one consumer throw. Missing or disposed sources withdraw the table and its row bindings on the next weave update. The caller owns the hosts and chooses their stepping order.

Rollback runs on the Burst jobs too (spec section 9). With history above 0, records sent through `Sender` and the writers are logged per frame, and the host has `Inputs(frame)`, `Rewind(frame)` and `Resimulate()`; `Resimulate` replays the edited frames as the same two Burst jobs, resolving only the chunks an edit can reach. In ECS take the host with `ColumnsStepSystem.HostOf(entityManager, entity)` on the `ColumnsHostHandle` entity and call them on the main thread between updates. Resimulate before sending for the current frame (it throws otherwise). `Rewind` and edits that spawn or despawn can move slots, so the `ColumnsSlot` of an entity is only kept right if the same entities spawn in the same order again. The Arena sample (Package Manager > Samples) has a Burst attack system, a Burst health readout and their bakers.

Proof (the `sv Unity columns` job): the canon digest `77EC257ECB72B2CF` from the Burst host on both kernels and several writer and part counts, from records sent inside a Burst `IJobParallelFor`, a lockstep against `ColumnWorld.Step` under random traffic (strays, raw records, wide values, spawn and despawn), the ECS step system against a classic world frame by frame, baking, play mode in the default world, the canon late-input digest `143EFA56C94222D1` and a lockstep with a classic world through late inputs, rewinds and resimulates (partial and whole world), the ECS step system resimulating against a classic world, 0 B on warm Burst frames with and without history, and Burst probes at 1. `ColumnsClockTests`: each clock steps alone, lane edits apply between frames (and are logged as inputs for rollback), and card and outbox cells on the fixed clock give a hand-stepped `ColumnWorld`'s digest every tick at 30, 60 and 144 rendered fps. The bench prints `burst-rows` and `burst-scalar` beside the managed kernels for every shape.
