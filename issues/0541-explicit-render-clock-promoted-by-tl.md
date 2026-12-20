# 0541 tl promotion overrides a host's render-frame clock

Status: open (awaiting Unity verification)

Publishing a v3 Sv world with `SvClock.RenderFrame` should keep it in `SvStepSystem` after a `TimelineLibrary` loads. In Bond's Timeline Unit scene, automatic promotion added `SvFixedStep` to this handle. Bond advanced from frame 8 to 208 while repeatedly skipping Observe because Sv had not stepped since Apply. The timeline request never fired. See [the Bond PlayMode reproduction](https://github.com/IAFahim/bond/actions/runs/50541321847).

Run `Sv.Unity.TlEntitiesTests.TlEntitiesTwinTests` in EditMode in a project with `com.tl.unity` and `com.sv.unity.v4`. The explicit render regression checks the clock after initialization and verifies that the render system advances one Sv frame. The existing automatic-clock test checks that publishing with the two-argument overload still promotes the world after a timeline library loads.
