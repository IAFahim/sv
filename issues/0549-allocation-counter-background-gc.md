# 0549 The per-thread allocation counter moves during a background collection

Status: closed

[SV #220](https://github.com/IAFahim/sv/issues/220): `A_spawn_skipped_at_capacity_does_not_allocate_during_warm_replay` read 248 bytes once on a hosted run. Nothing was allocated. `GC.GetAllocatedBytesForCurrentThread` jumps by the unused part of the thread's 8 KB allocation buffer when a background collection runs during the measurement.

Observed on .NET 10.0.16, Linux x64, `DOTNET_EnableHWIntrinsic=0`: the same warm replay with another thread requesting background collections read up to 8,176 bytes in 286 of 1,500 windows. In a window that read 8,176 bytes, the objects made just before and just after it were neighbours on the heap. With `DOTNET_gcConcurrent=0` it read zero in 1,500 of 1,500. In three runs of `Sv.Columns.Tests` on its own, background collections had already run before this test started.

`Sv.Columns.Tests`, `Sv.Host.Tests` and `Sv.Laws.Tests` now set `ConcurrentGarbageCollection` to false. No limit or existing test changed. Run `dotnet test tests/Sv.Columns.Tests -c Release --filter FullyQualifiedName~AllocationCounter`: without the setting it reports about 150 false readings a second, with it none, and one 24-byte object still shows as 24.
