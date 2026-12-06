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

## PR 145 re-review

| Finding | Regression | Expected result |
|---|---|---|
| 1 | `A_failed_spawn_batch_keeps_previous_slots_owned`, `AnInvalidTemplateLeavesOnlyThatEntityPending`, `Try_spawn_refuses_bad_or_full_bindings_without_allocating_or_recording_actions` | Valid entities advance every frame. Each invalid binding logs once until it changes. Capacity and invalid IDs leave the world and its history untouched. |
| 2 | `Destroying_the_active_clock_releases_the_host_in_a_live_world`, `Disposing_a_world_with_both_clocks_releases_the_host_without_logging` | Both clocks release their active host on live destruction. Unity 7000.0.0a22 returns false from `IsSystemValid` while systems are being destroyed, so the shared lifecycle releases the host at shutdown. |
| 3 | `Pending_bindings_follow_two_pack_swaps_even_when_names_are_temporarily_missing` | Pending bindings retain removed names and pick up the template and lane IDs when those names return. |
| 4 | `Live_baked_ids_from_the_incoming_pack_are_not_remapped_as_outgoing_ids` | Incoming baked IDs remain valid alongside remapped outgoing IDs. A missing baked lane stays pending until its name returns. |
| 5 | `Destroying_the_publication_still_releases_the_weave` | Losing the publication releases the owned table and handle on the next update or at world disposal. |

The Release solution built with zero warnings and errors before and after the patch. The default .NET run passed 1,310 cases at `76e17cb` and 1,311 with the fix, with zero failures or skips. Each of the AVX2-off, hardware-intrinsics-off and `SvChecked=true` runs verified 1,240 core cases. The checked run retried its fixture-path failures after the isolated build was given access to the source fixtures. VSTest could not open a loopback socket in the sandbox, so the test counts come from running the same assemblies in-process through xUnit.

Unity 7000.0.0a22 Roslyn compiled all 11 Columns assemblies, including the Entities and Tl EditMode tests, with warnings treated as errors. EditMode execution remains pending. Run `dotnet build sv.slnx -c Release -p:NuGetAudit=false` and `dotnet test sv.slnx -c Release -p:NuGetAudit=false` for the .NET build and default tests.

Run the three mirror checks with `bash eng/engine-sync.sh check`, `bash eng/columns-sync.sh check` and `bash eng/tl-plain-sync.sh check` (use the checkout pinned by `eng/tl-plain.stamp` for `TL_UNITY_ROOT`). Both source mirror checks and the pinned generator check passed. The three sample outputs and the four v3 benchmark digests matched their goldens. The latter reported zero warm allocation, as did `dotnet run -c Release --project benchmarks/Sv.Columns.Bench -- history 20000 500 4 24 8`.

## Council review follow-up

The copied pending binding and older prefab now use the same spawn path. A binding owns its name text in a dynamic buffer, and the active pack resolves the template and overrides at spawn. The pack-swap remap pass and its retained name blobs were removed.

`A_pending_copy_keeps_its_baked_lane_name_after_the_original_is_rebaked` releases the original baking store while the runtime copy is pending, then makes the missing lane available. `An_instance_of_an_older_baked_prefab_spawns_against_the_active_pack` instantiates after a swap that reorders template and lane IDs. Both EditMode cases passed the Unity 7000.0.0a22 Roslyn probe. Runtime execution remains pending.

## PR 146 re-review

Numeric IDs use the pack active at spawn. Authoring and `ColumnsBindings.SetNamed` write owned name text. Each call to `SetNamed` replaces the previous template and overrides. Removing the template releases its name storage at the next step. A failed resolution stays pending against its pack and binding. Read-only ECS change versions skip untouched chunks, and a capacity retry can use its previous resolution.

| Finding | EditMode regression | Expected result |
|---|---|---|
| P2 #1 | `Numeric_ids_use_the_pack_active_at_spawn` | A disabled entity and a live survivor both use the new pack's numeric IDs after a reorder. |
| P2 #2 | `Numeric_edits_while_waiting_for_capacity_are_used_on_spawn` | Edits to a numeric lane, and to its template in the second case, survive a capacity retry. |
| P3 #1 | `Pooled_numeric_respawns_never_allocate_name_storage`, `Named_replacement_reuses_storage_and_removal_releases_it` | Thirty-two pooled respawns create no name buffer. Repeated named replacements reuse storage, and shortening or removing the binding releases it. |
| P3 #2 | `An_unchanged_pending_wave_does_zero_binding_comparisons` | After a pack removes a lane, 128 idle pending bindings cause zero per-entity binding comparisons across eight frames. An edit retries the changed binding, and restoring the pack retries the rest. |

The seven EditMode cases compile under the Unity 7000.0.0a22 Roslyn probe. The probe compiled 15 assemblies with zero warnings and errors. For runtime reproduction, use `SV_UNITY_STEPS='compile EditMode' TL_UNITY_ROOT=/home/os/GitHub/studio/libs/tl.unity bash eng/unity-columns-ci.sh` on a Unity runner.

The Release solution built with zero warnings and errors at `5fbd2da` and with the fix. The default .NET run passed 1,316 cases in each tree. The fixed build passed 1,245 core cases each with AVX2 disabled, all hardware intrinsics disabled, and `SvChecked=true`. Every run had zero failures and skips. VSTest was denied a loopback socket, so xUnit executed the built assemblies in-process. All three package checks and sample goldens passed.

The four v3 Lego cases at `--ms 1000` matched their pinned digests and allocated 0 B. The v4 mixed bench, with a fixed 128-frame warmup in a scratch copy, produced `F99103413F2266E5` on both builds with 0 B allocated during measurement. The history bench reported bit-identical resimulation and 0 B allocated on both builds.

Removing the per-binding pack stamps changed the x64 component sizes from 32 to 12 bytes for `ColumnsTemplate` and from 32 to 16 bytes for `ColumnsLaneValue`. No pinned digest, fixture file, or golden moved.
