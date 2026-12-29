# 0547 Replay the allocator wake when a local death re-expires

Status: closed

[SV #201](https://github.com/IAFahim/sv/issues/201) reproduces on `7d76676c` with normal public world operations. Release one row, move the template cursor into a later chunk, cross expiry, and observe correct earliest-row reuse. Rewind to the start of the preceding retained epoch, replay the later allocations, and cross expiry again. The dying row is available, but the same allocation incorrectly returns a later row or throws.

The stock .NET 10 Release probe matched all eight failures after verifying each first-expiry control. The candidate saves native chunk hints by due epoch as the death bucket retires and checks restored dying rows on replay. Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~ExpiryLaws` for the public API matrix, bounded allocator oracle, and overlapping imported deadlines. Release and Unity verification are pending.

Candidate `a0ac4373` passed all 27 expiry laws and all 40 warm rows matched digest and zero managed allocation. Empty and interleaved Mark timings regressed. The follow-up shares one next-record lookup across expiry and lane advance, wakes only retained distinct chunks when compaction is needed, and checks retained hints inside previously visited replay intervals. Final timing qualification is pending.

The defensive follow-up keeps out-of-range journal hints from indexing the compaction bitmap or the replay death lane. Two focused expiry laws cover Shared and Dense worlds with 66 valid interleaved kill hints, a two-frame epoch, canonical import cancellation and a failed truncated import. They rewind the compacted hints, check full-world refusal before the deadline, and compare first-slot reuse, lifetime changes and digest across repeated valid histories.

Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~ExpiryLaws`. At `13e893cc`, all 29 cases passed, including replay after local compaction and replacement of an imported chunk. The independent probe reproduced 18 failures and two passing controls on `7d76676c`. All 20 cases passed on the correction. Across two stock builds and the candidate, all 60 warm measurements agreed on digests and operation counts with zero managed bytes. The empty-tick slowdown in the first prototype did not recur. These are managed test results for the measured scenarios.
