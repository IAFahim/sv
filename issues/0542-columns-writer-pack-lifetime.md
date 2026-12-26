# 0542 A cached Columns writer queues records after its pack is disposed

Status: closed

At fd0a662, keep a writer from a live world, queue one valid send and one refusal, then dispose its compiled pack. The next valid send returned normally. The writer still owned its buffer, so appending within its allocated capacity bypassed the world's lifetime check. Invalid targets and channels could also increase pending refusals. See docs/v4-spec.md section on disposal.

Reproduce with `dotnet test tests/Sv.Columns.Tests -c Release -m:1 --filter FullyQualifiedName~CachedWriterRejectsEverySendAfterPackDisposal` with the new test against the parent runtime. The first assertion failed with "No exception was thrown".

09c4140 checks the pack before an append or a refusal. The same test passed on the default, AVX2-off and intrinsics-off runs. Send, SendFrom and SendRecord throw ObjectDisposedException and the original record and refusal counts stay at one each. Both warm frame tests passed. `Sv.Columns.Bench records 16384 64 1 64` reported 0 B per step and an equal scalar twin on both runs.
