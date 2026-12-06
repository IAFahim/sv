# v4 Entities slot ownership and input timing regressions

Status: closed

Fixes and EditMode regressions are in the review worktree. A Roslyn probe of 11 assemblies passed with zero warnings and errors using Unity 7000.0.0a22, Studio's PackageCache, and the Bee references and source generators. EditMode execution and Burst verification are pending on the Unity runner.

The Release solution built with zero warnings and errors. In-process xUnit passed 1,308 baseline cases and 1,310 after the fix, with zero failed or skipped. The Columns suite passed 261 cases with AVX2 disabled and with all hardware intrinsics disabled. All three sync checks and all three sample goldens passed.

The regression command on an authorized Unity runner is `SV_UNITY_STEPS='compile EditMode' TL_UNITY_ROOT=/home/os/GitHub/studio/libs/tl.unity bash eng/unity-columns-ci.sh`.

The follow-up review added these regressions. The shared lifecycle owns retirement and slot rebinding for either clock. Each consumer refreshes its pack-dependent state when its host changes.

| Follow-up | EditMode regression | Expected result |
|---|---|---|
| 1 | `SwitchingClocksRetiresTheOldHostBeforeTheIncomingClockRuns` | The fixed send group sees no outgoing render host. Both switch directions publish one host with live bindings. |
| 2 | `QueuedAimingAndCardEditsReachTheOutboxBeforeItsSourceSlotIsRecycled` | The send delivers 20 to the aimed target and neither lane edit reaches the recycled slot. |
| 3 | `ReplacingThePackRemapsSurvivingTemplatesAndOverridesByName` | A disabled survivor gets the same template and override names after a direct replacement or a config gap. |
| 4 | `HudLanesEventsAnchorsAndRowOwnersFollowTheReplacementHost` | The HUDs read reordered names, including when the old owner-lane index is outside the new pack. |
| 5 | `A_replacement_host_rebuilds_param_rows_without_a_tl_library_reload` | With the tl generation unchanged, the moved survivor reads 14 from its new row in a 128-slot table. |
| 6 | `A_held_event_cannot_stop_the_replacement_packs_timeline_at_the_same_index` | An old held bit issues no stop for the replacement event. |
| 7 | `AnInvalidTemplateLeavesOnlyThatEntityPending` | Invalid template IDs on the first entity take the same batch failure path as invalid lanes. |

| Finding | EditMode test | Source trace and required result |
|---|---|---|
| `sv-2` | `A_failed_spawn_batch_keeps_previous_slots_owned` | On `5d01ccd`, spawning 65 rows in capacity 64 throws before the ownership components are attached. An invalid lane also throws after allocating its row. Each accepted entity now gets both ownership components before the next entity, and an invalid lane leaves its row unallocated. |
| `sv-4` | `An_outbox_samples_the_source_gate_after_the_same_tick_card_edit` | The old outbox packed source flags before queued card sets. The test sends Fire 10 with a same-tick card level that doubles Fire. The scheduled frame should deliver 20, including after replacing a pack that reorders the card lane and channel. |
| `sv-5` | `A_lane_edit_dependency_is_consumed_by_the_frame_it_precedes` | The old frame opened before its producer dependency was completed. The test schedules a `Sets.Set` job and checks the Shield edit and its journal action in that frame. |
| `sv-6` | `Replacing_the_config_rebinds_slots_to_the_new_pack` | The old stepper preserved its first host across config removal and replacement. The test checks cleanup and respawn of live bindings, a replacement capacity of 128 and Health 200, with and without an update between configs. |
| `sv-8` | `Refusals_after_bucketing_belong_to_the_next_frame` | The old `Complete` drained refusals after the lists had swapped. The test refuses a send after the job handle completes, steps the next frame, then rewinds to confirm its start still has `Dropped = 0`. |
| `sv-9` | `Burst_resimulation_refuses_to_discard_a_pending_refused_send` | The old guard saw an empty record list after a refusal. The test requires a throw before resimulation, then checks the refusal is consumed by the next frame and survives replay. |
