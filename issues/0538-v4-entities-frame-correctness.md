# v4 Entities slot ownership and input timing regressions

Status: open

Fixes and EditMode regressions are in the review worktree. The runtime and EditMode test assemblies compile with zero C# errors and warnings using the Unity 7 Bee reference assemblies and source generators with warnings treated as errors. The Unity test runner and Burst execution were outside this task's verification scope.

The regression command on an authorized Unity runner is `SV_UNITY_STEPS='compile EditMode' TL_UNITY_ROOT=/home/os/GitHub/studio/libs/tl.unity bash eng/unity-columns-ci.sh`.

For `sv-6`, the stepper owns slots and the send group rebinds card and outbox indices. Presentation HUD systems cache pack indices when they start. A HUD that survives a direct pack swap can still hold indices from the previous pack if its query matches on consecutive updates. Verify that case separately when reviewing a replacement with a reordered HUD pack.

| Finding | EditMode test | Source trace and required result |
|---|---|---|
| `sv-2` | `A_failed_spawn_batch_keeps_previous_slots_owned` | On `5d01ccd`, spawning 65 rows in capacity 64 throws before the ownership components are attached. An invalid lane also throws after allocating its row. Each accepted entity now gets both ownership components before the next entity, and an invalid lane leaves its row unallocated. |
| `sv-4` | `An_outbox_samples_the_source_gate_after_the_same_tick_card_edit` | The old outbox packed source flags before queued card sets. The test sends Fire 10 with a same-tick card level that doubles Fire. The scheduled frame should deliver 20, including after replacing a pack that reorders the card lane and channel. |
| `sv-5` | `A_lane_edit_dependency_is_consumed_by_the_frame_it_precedes` | The old frame opened before its producer dependency was completed. The test schedules a `Sets.Set` job and checks the Shield edit and its journal action in that frame. |
| `sv-6` | `Replacing_the_config_rebinds_slots_to_the_new_pack` | The old stepper preserved its first host across config removal and replacement. The test checks cleanup and respawn of live bindings, a replacement capacity of 128 and Health 200, with and without an update between configs. |
| `sv-8` | `Refusals_after_bucketing_belong_to_the_next_frame` | The old `Complete` drained refusals after the lists had swapped. The test refuses a send after the job handle completes, steps the next frame, then rewinds to confirm its start still has `Dropped = 0`. |
| `sv-9` | `Burst_resimulation_refuses_to_discard_a_pending_refused_send` | The old guard saw an empty record list after a refusal. The test requires a throw before resimulation, then checks the refusal is consumed by the next frame and survives replay. |
