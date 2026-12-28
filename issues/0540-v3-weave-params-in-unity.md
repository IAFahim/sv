# 0540 v3 weave params do not reach Unity, so studio's sv world cannot be chained

Status: closed

Found by: Studio audit 2026-12-18, gap 25, checked at sv 0fa09a6, studio 0a98b91 (bond pinned at 2f9de6e, read at aa52187).

## Original symptom

The Chain picker only found v4 Columns worlds. Studio used Bond's v3 Lego host and a separate Timeline library. There was no way for a designer to drive the Leader's pull from that session's Health. The v3 CLI could calculate a value, but Unity lacked the reader, authoring controls and binding.

## Resolution, 2026-12-28

SV `738d4ff` added the portable v3 reader and Timeline adapter. A separate timelines JSON file holds the rules. The **Timeline sources** asset associates the values file and that JSON with the baked rows. The Unity Editor builds the data. The optional runtime reads it against the host pack hash, then samples the host's existing live slots. Neither the engine manifest nor the v3 pack schema changed. The optional adapter includes the scalar rounding functions from the same source as v4. The rules compiler and JSON parser compile in the Editor assembly only. The player assembly references the SV engine and adapter, TL, and Unity. It adds no Columns dependency.

The host passes the actor’s ECS manager, pack, live SV world and TL library to `SvWeave.Open`. It calls `Bind` once per player and slot, then `Sample` after SV writes and before TL reads, including on replay. The bridge checks the lifetime of the slot and removes only its own rows on disposal. [Authoring, export, lifecycle and CLI](../docs/UNITY.md#chain-a-timeline-field-to-v3-health) cover setup, including the separate v3 Overview window.

## How to reproduce and what passed

- Managed proof at `e6c94f0` with SDK 10.0.404 and TL `8c09a5df`: set `TL_ROOT` and `TL_UNITY_ROOT` to the TL checkout. Run `python3 -B tools/sync-weave.py --check` and `bash eng/v3-verify.sh`. The `Sv.Host.Tests` suite passed all 84 cases on default, no AVX2, all hardware intrinsics disabled and SV_CHECKED. Run `dotnet test tests/Sv.Host.Tests -c Release -m:1 --filter 'FullyQualifiedName~HostParam'` for the independent exact reference, baked/live parity, anchors, invalid bytes, rewind and replay.
- Unity 7 Edit Mode with TL installed: run `Sv.Unity.TlEntitiesTests.TimelineWeaveTests`. All nine cases passed on Windows 7000.0.0b2. The tests use the Chain command and verify export, template overrides, validation, observed gameplay, slot reuse, row replacement, disposal in either order and scrub isolation for one director. The clip explanation reads the published row. Editor scrubbing uses an explicitly selected template. The original v4 Overview still belongs to Columns. The complete Edit Mode run passed 122/122 at `b4c4dfa` with TL `e144c68f`. The only subsequent diff through `e6c94f0` is the generator stamp in `eng/tl-plain.stamp`.
- Studio verification used SV `e6c94f0`, TL `8c09a5df` and Bond `a251109c` as candidate pins. Run **Studio > Build Showcase**, then run `Studio.Showcase.Tests.StudioShowcaseTests.TheLeaderPullsWithHealthAndReturnsToTheClipWhenDisconnected` in Play Mode. With the v3 Lego session as the source, a 20-point hit changes both Aura output and Gi gain. Rewind restores them. Disconnecting selects the authored gain of 16 and reconnecting restores the chain. The case passed. The dedicated Edit Mode rerun of `Studio.Editor.Tests.DemoSceneTests.ExistingShowcaseKeepsItsOwnTimelineAndHealthSourceAfterReload` passed after unloading the open scene. This covers the showcase's own player and library. It does not change the default library of every Bond session.
