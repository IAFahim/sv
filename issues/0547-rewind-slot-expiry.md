# 0547 Replay the allocator wake when a local death re-expires

Status: open

[SV #201](https://github.com/IAFahim/sv/issues/201) reproduces on `7d76676c` with normal public world operations. Release one row, move the template cursor into a later chunk, cross expiry, and observe correct earliest-row reuse. Rewind to the start of the preceding retained epoch, replay the later allocations, and cross expiry again. The dying row is available, but the same allocation incorrectly returns a later row or throws.

The stock .NET 10 Release probe matched all eight failures after verifying each first-expiry control. The candidate saves native chunk hints by due epoch as the death bucket retires and checks restored dying rows on replay. Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~ExpiryLaws` for the public API matrix, bounded allocator oracle, and overlapping imported deadlines. Release and Unity verification are pending.
