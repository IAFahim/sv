# 0546 Future imported deaths must wake the allocator at expiry

Status: open

[SV #200](https://github.com/IAFahim/sv/issues/200) reproduces on `7d76676c`. A source world releases a row at epoch 3 and saves its chunk. A destination with the same layout loads that image at epoch 1 and proceeds to allocate from a later chunk. Once the death plus the destination ring length is reached, `Available(0)` reports the free row, but the allocator returns slot 66 or throws because the old chunk was skipped.

The stock .NET 10 Release probe matched 10 imported failures and two synchronized controls. The candidate resolves the first deadline per imported chunk, derives later deadlines from current lanes, and rebuilds the hint queue after rewind. Canonical bytes and runtime representations are checked by `ExpiryLaws`. Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~ExpiryLaws`. Release and Unity verification are pending.

Candidate `a0ac4373` passed all 20 focused Release cases while preserving both synchronized controls. All 27 expiry laws passed with the combined #201 fix. A follow-up candidate removes idle journal work and leaves final timing qualification pending.
