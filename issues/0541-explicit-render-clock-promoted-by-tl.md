# 0541 tl promotion overrides a host's render-frame clock

Status: closed

Publishing a v3 Sv world with `SvClock.RenderFrame` should keep it in `SvStepSystem` after a `TimelineLibrary` loads. In Bond's Timeline Unit scene, automatic promotion added `SvFixedStep` to this handle. Bond advanced from frame 8 to 208 while repeatedly skipping Observe because Sv had not stepped since Apply. The timeline request never fired. See [the Bond PlayMode reproduction](https://github.com/IAFahim/bond/actions/runs/50541321847).

Run `Sv.Unity.TlEntitiesTests.TlEntitiesTwinTests` in EditMode in a project with `com.tl.unity` and `com.sv.unity.v4`. The explicit render regression checks the clock after initialization and verifies that the render system advances one Sv frame. The existing automatic-clock test checks that publishing with the two-argument overload still promotes the world after a timeline library loads.

## Authored worlds at b308952

At 41a62bc, bake a GameObject with SvWorldAuthoring.Clock set to RenderFrame, move its config into a world and call `SvEntities.Publish(manager, sv, config)`. The baker emits neither clock tag. Once a library is present, the initialization query adds SvFixedStep. The previous explicit and automatic tests both publish from code without baking a config, so their prior passes missed this case.

The authoring field has defaulted to FixedStep since d929d03. RenderFrame serializes as 0 and FixedStep as 1. A saved zero carries no record of how it was selected. The baker now adds SvRenderFrame for zero, including on an empty Pack config. Select Fixed Step and rebake scenes that depended on promotion for tl requests and outbox sends.

A .NET probe called the actual baker with a recording stand-in for AddComponent and applied the library query rule. Before, RenderFrame emitted no marker and became FixedStep (exit 1). After, both clocks emitted their own marker and kept their selection (exit 0). This is a baker check only.

Run the full EditMode fixture `Sv.Unity.TlEntitiesTests.TlSceneTests` with tl installed. Both cases of `A_baked_world_keeps_its_authored_clock_when_a_tl_library_is_published` must verify the baked tags, clock after initialization and render step count (1 for RenderFrame and 0 for FixedStep). Rerun both publication controls below.

## EditMode verification at 4143618

Both selected runs used sv `4143618623b1a146ed319245763cd00e82972742` and Burst 2.0.0.

| Host | tl source | Passed | Skipped |
|---|---|---:|---:|
| Linux Unity 7000.0.0a22 | `90d84209d45f6089995c15ee5ed880be00234a8d` | 102/102 | 0 |
| Windows Unity 7000.0.0b2 | `3b0f35bb262852c0a7074aeade47f25ab95d8b27` | 102/102 | 0 |

Each run passed both authored cases and both code controls. Both configs had the expected tags. Each published world kept its selected clock through initialization with a live library. One simulation update advanced RenderFrame once and FixedStep zero times. This verifies v3 clock selection in EditMode. The Bond scene still requires a separate PlayMode check.

## Code publication controls

The overload in `Runtime/SvSlot.cs` adds SvRenderFrame for an explicit render clock. The automatic overload creates only the handle and frame. `Tl/SvTimelines.cs` requires a published library and selects handles with neither SvFixedStep nor SvRenderFrame. `SvStepSystem` selects handles without SvFixedStep.

Both `TlEntitiesTwinTests` controls passed on each host (32/32 cases in the fixture).

- `An_explicit_render_frame_sv_world_keeps_its_clock_when_a_tl_library_is_published` publishes render explicitly, runs initialization with the library, checks the clock, runs simulation and observes frame 1.
- `A_published_tl_library_moves_a_render_frame_sv_world_onto_the_fixed_step_clock` checks the unmarked overload before and after initialization without the library. Publishing the library and running initialization adds SvFixedStep.

The second case proves that timeline promotion ran.
