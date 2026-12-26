# 0541 tl promotion overrides a host's render-frame clock

Status: closed

Publishing a v3 Sv world with `SvClock.RenderFrame` should keep it in `SvStepSystem` after a `TimelineLibrary` loads. In Bond's Timeline Unit scene, automatic promotion added `SvFixedStep` to this handle. Bond advanced from frame 8 to 208 while repeatedly skipping Observe because Sv had not stepped since Apply. The timeline request never fired. See [the Bond PlayMode reproduction](https://github.com/IAFahim/bond/actions/runs/50541321847).

Run `Sv.Unity.TlEntitiesTests.TlEntitiesTwinTests` in EditMode in a project with `com.tl.unity` and `com.sv.unity.v4`. The explicit render regression checks the clock after initialization and verifies that the render system advances one Sv frame. The existing automatic-clock test checks that publishing with the two-argument overload still promotes the world after a timeline library loads.

## Verification at fd0a662

The overload in `Runtime/SvSlot.cs` adds SvRenderFrame for an explicit render clock. The automatic overload creates only the handle and frame. `Tl/SvTimelines.cs` requires a published library and selects handles with neither SvFixedStep nor SvRenderFrame. `SvStepSystem` selects handles without SvFixedStep.

The release-cases.tsv results recorded in the supplied audit cover both of these EditMode controls on Linux CI main, Windows CI main and Linux desktop main:

- `An_explicit_render_frame_sv_world_keeps_its_clock_when_a_tl_library_is_published` publishes render explicitly, runs initialization with the library, checks the clock, runs simulation and observes frame 1.
- `A_published_tl_library_moves_a_render_frame_sv_world_onto_the_fixed_step_clock` checks the unmarked overload before and after initialization without the library. Publishing the library and running initialization adds SvFixedStep.

The second case proves that timeline promotion ran. Both assertions and the production query are present in this checkout. The recorded case results are prior Unity runs. The current verification reviewed the sources and requested an independent editor rerun.
