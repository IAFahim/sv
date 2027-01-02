# 0553 A spawn that Resolve replays must keep the unit's identity

Status: closed

[SV #236](https://github.com/IAFahim/sv/issues/236) reproduces on `e0a8867`. `FrameLoop.Resolve` rewinds and replays the spawns from its own log, and `World.Acquire` counted each of them as a new occupant of the slot. A late input older than a unit's spawn therefore changed the unit's lifetime. `SvTimelineRows.Sample` compares that lifetime with the one it stored in `Bind`, took the unit for somebody else and removed the binding, so its timelines fell back to the clip's default numbers for good.

`Resolve` now replays a logged spawn as the same occupant, as long as it lands in the logged slot. The rule in `docs/UNITY.md` is unchanged: reacquiring a slot creates a new lifetime. That still covers a unit that the game spawns again after its own `Rewind`, because the engine cannot know that it is the same unit, and `ExpiryLaws` pins it. The guide now says both. Lifetimes are host-only observation, so no digest, image or slot changes. `Sv.Core` opens its internals to `Sv.Host` and `Sv.Engine.Host` for this one call and the public API stays as it was.

Run `dotnet test tests/Sv.Host.Tests -c Release --filter FullyQualifiedName~Lifetime`. Without the change, 4 of the 7 cases fail. They send late inputs for every frame before and after the spawn with 1, 2 and 3 frames per epoch, and run 60 random sessions of spawns, deaths and late inputs in which every unit must keep one lifetime that no other unit of its slot ever had. The comparison in `SvTimelineRows` itself is unchanged and was read, not run in Unity.
