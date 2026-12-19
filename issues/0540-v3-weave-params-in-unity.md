# 0540 v3 weave params do not reach Unity, so studio's sv world cannot be chained

Status: open

Found by: Studio audit 2026-12-18, gap 25, checked at sv 0fa09a6, studio 0a98b91 (bond pinned at 2f9de6e, read at aa52187).

## What a designer sees
In studio, the tl clip inspector's "Chain…" button opens a popup that says "No sv pack in the open scenes". The Weave Overview window (Window > sv > Weave Overview) is empty too.

## Why
The chain popup, the Weave Overview, the clip's live values and the scrub preview all look for `ColumnsWorldAuthoring` components with a `Pack` TextAsset (`ColumnsWeaveChain.OpenPacks`, `ColumnsWeaveGuide.OnGUI` and `Source`). At runtime only `ColumnsWeaveSystem` writes tl param rows, and it reads a v4 `ColumnsWorld`. Weave params in Unity are v4 only.

Studio has no v4 world. No scene, sample or builder in studio, bond, tl.unity or the other libraries puts a `ColumnsWorldAuthoring` in a scene. The columns Arena sample has no scene either; its README has you build one by hand. Studio's only sv world is bond's Lego session (`BondSvLegoSession`), which `StudioShowcase` and `BondSvLegoPlayground` create from code. It is a v3 world (`SvWorld<HostKernels>` in `com.sv.unity.v4`), generated from `packs/lego` by bond's `eng/gen-unity-lego.sh`, so its pack JSON is not an asset in the Unity project.

`eng/engine-sync.sh` leaves `src/Sv.Host/HostParams.cs` (the v3 reader, 0536 P6) out of `com.sv.engine`. Adding it to the sync alone does not compile. It uses `Sv.Columns` (`ParamKind`, `ParamKernel`, `PackJson.ReadTimelines`, `ReferenceParams`), which `Sv.Engine.Host` does not reference, and `Sv.Rules.PackSchema`, which is in the editor-only `Sv.Engine.Rules`. Even when it compiles, nothing in Unity would call it: there is no v3 weave system and no v3 chain target.

On .NET the reader already works on the Lego pack. With `{"params":{"hit_scale":{"*":{"terms":[["self.Power","0.5"]],"add":"1"}},"low_health":{"*":{"when":"Health < 30"}}}}` in `p.json`, `dotnet src/Sv.Pack/bin/Release/net10.0/sv.dll params dump packs/lego --params p.json` prints `entity 0 dummy: hit_scale = 6 <- 1 + 0.5 x Power 10` and `entity 0 dummy: low_health = false <- lt(Health, 30)` for each template.

## What it takes
sv:
- Split `HostParams` into a compiler that needs `PackSchema` (editor or build time) and a resolver that needs only `Sv.Core` and `ParamKernel`. Bake the compiled rules into data the runtime reads. Alternatively, make `Sv.Rules`' schema reader available at runtime.
- Decide which package owns it. `com.sv.engine` would depend on `com.sv.columns`, or the v3 resolver gets its own copy of the rounding law.
- Add a v3 weave system in `com.sv.unity.v4/Tl` that does what `ColumnsWeaveSystem` does for the world on an `SvWorldHandle` entity: bind `TimelineParamRow` on `SvSlot` entities that have tl `Playback`, and publish `TimelineParams`.
- Decide where the v3 `timelines` JSON lives. A v3 pack is four files, and the reader takes `params` and `anchors` from a separate file. Then teach the chain popup, the Weave Overview, the live values and the preview to read it. Weave params would follow the generated-pack authoring of IAFahim/sv#154.

bond:
- Studio's units play tl clips in bond's own ECS world (`BondTlWorld`, "bond-tl-world"). That world has a library made by `BuildDefaultLibrary`, not the project's Tl settings. A param chained in a studio clip would not exist there, and the clips a designer edits are not the ones bond's units play.
- The Lego session would need to publish its sv world and its units' slots where a weave system can see them, and ship the Lego pack's params file as an asset.

studio:
- After the work above, the showcase needs a params file wired in the Inspector and a tl clip with a chained field. Alternatively, add a v4 weave scene (a `ColumnsWorldAuthoring` with a pack, entities with `ColumnsEntityAuthoring` and tl playback) to the demos, so the chain popup has a pack to write to.

These choices (v3 weave in Unity, the package dependency, and bond's tl world) are the owner's. Until then the popup and the Weave Overview say that weave params need a v4 columns world, and that a v3 world has none in Unity.
