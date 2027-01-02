# 0554 The Unity outbox must not lose timeline records past the raw arena

Status: open

[SV #235](https://github.com/IAFahim/sv/issues/235) was found by reading `Sv.Unity.V4/SvOutbox.cs` on `e0a8867` and running its lines in .NET. `SvOutbox.Send` wrote with `Sender->Send`, which cannot grow the arena, and `SvOutboxSystem` zeroed the cell whether the record was accepted or not. Under the default `ArenaPolicy.Grow`, a tick with more than 131,072 timeline records lost the rest every tick, while `Outbox.Send` in .NET grows the arena and keeps them all. Issue 0502 fixed the same loss in `FrameLoop.Send`.

A Burst system cannot allocate the next arena segment. A record that finds the arena full now waits in a list on `SvFrame`, and `SvWorld.Step` sends the list on the main thread, growing the arena as `FrameLoop.Send` does, before it steps. The records arrive in the tick that sent them, so the digest equals the .NET host's. The list fills only in a tick that outgrows the arena, and the arena keeps its new size. `ArenaPolicy.HardCap` and several `ExternalWriters` still refuse and count, as documented. A rewind drops the waiting records together with that frame's sends. The engine is unchanged.

Receipts so far: the changed files compiled in .NET against small stand-ins for the Unity types. There both new `SvClockTests` bodies pass, and without the change the first one reports 524,295 refused records. Nothing has run in Unity yet.

Close this when the adapter job has run `SvClockTests.Timeline_records_past_the_raw_arena_arrive_in_the_tick_that_sent_them`, `SvClockTests.A_hard_capped_arena_still_refuses_and_counts_timeline_records` and, with tl, `TlEntitiesTwinTests.The_burst_outbox_sends_every_cell_when_a_tick_has_more_than_the_raw_arena_holds`: `SV_WITH_TL=1 SV_UNITY_STEPS=EditMode bash eng/unity-ci.sh`.
