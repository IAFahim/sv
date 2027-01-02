# 0550 The oldest epoch must not move back with a rewind

Status: closed

[SV #237](https://github.com/IAFahim/sv/issues/237) reproduces on `e0a8867`. `Journal.Oldest` was computed from the current epoch alone, so right after a rewind it named epochs whose slots in the ring had already been overwritten. `BeginOf` answers -1 for those, and `FrameLoop.Late` compared the frame of a late input with that -1. An input older than the ring was then neither clamped nor rejected: it was written into the log slot of a newer frame, whose inputs were wiped, and the next `Resolve` found no epoch to go back to. That peer never agreed with the others again.

The journal now keeps its oldest epoch. Only `Advance` moves it, when the ring overwrites the epoch before it. `World.OldestEpoch`, `FrameLoop.Late` and `Replay.Late` read it. Without a rewind the value is the same as before, so no digest changes. Issue 0408 was the same fault in the v4 history.

Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~JournalLaws` and `dotnet test tests/Sv.Host.Tests -c Release --filter FullyQualifiedName~LateAfterRewind`. Without the change in `src/Sv.Core/Journal.cs`, 28 of the 181 journal laws and 18 of the 25 host cases fail. With it all pass. The host cases send one late input for every frame ever played, after rewinds of 0 to 3 epochs, and compare the digest with a run that had the input on time.
