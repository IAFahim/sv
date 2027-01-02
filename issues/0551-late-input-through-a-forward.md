# 0551 The input log must keep the target an input was sent to

Status: closed

[SV #234](https://github.com/IAFahim/sv/issues/234) reproduces on `e0a8867`. A template with `"forwards"` (a hand, a shield, a dropped item) passes a channel on to its owner. Seal rewrites the target of such a record before `LogPhase` reads the sealed records, so the log kept "heal player A" and not "heal the hand". When the input that changes the owner arrives late, `Resolve` replays the frame with the new owner but the heal still goes to the old one. An input that found no live owner at the time was not logged at all, so it stayed lost when the owner arrived late. The peer that got the input late never agreed with the others again.

Contract v3.0.0 clause 27 asks for a replay that reproduces the straight run with the late input at its frame, so the log must keep inputs as they were sent. In a frame where an input aims at a live forwarding row, `FrameLoop` now seals a copy of that frame's inputs with forwarding off and logs that, and then seals the frame as before. Every other frame takes the same path as before, and a world without live forwarders skips the scan. The sealed records, the digests and the pinned values are unchanged.

Run `dotnet test tests/Sv.Host.Tests -c Release --filter FullyQualifiedName~LateForward`. Without the change in `src/Sv.Host/Frame.cs`, 6 of the 7 cases fail. They cover a take-over and a first pick-up that arrive late, the content of the log, and 120 random sessions in each of three shapes (parts, frames per epoch, workers) with changing owners, missing owners, chains of hands, deaths, merged hits and timeline inputs. The last case holds warm frames with forwarded inputs at 0 B.
