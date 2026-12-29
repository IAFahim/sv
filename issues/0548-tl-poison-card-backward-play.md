# 0548 Define backward playback for generated SV card commands

Status: open

The [SV #203 columns job](https://github.com/IAFahim/sv/actions/runs/52507048237/job/162443134015) at SV `25b778ed256e3fe87c1505cb746cc14dff08cf80` with TL `d9b2c52e97ac45d7d1c84f7598b8df161cc3c9c8` compiled and ran 118 EditMode cases. The only failure was `Tl.Generated.Sv_Columns_Entities_TlTests.EveryClipGoesBack.Forward_and_back`. The full XML lists FireClip, HealingClip and PoisonCardClip. The Actions console truncates the message.

Reproduce with `SV_WITH_TL=1 SV_UNITY_STEPS=EditMode bash eng/unity-columns-ci.sh` at those revisions. The generated test requires a witness for every visible clip. Fire and Healing add a signed amount to generated outboxes and have witnesses. PoisonCardClip implements the card initiation rule from issue 0525. Its track returns the level only on forward clip start. The kind keeps the maximum, and `ColumnsCardSystem` consumes the result as a lane set and clears the mailbox. SV owns the card and its expiry timer.

Starting with a zero mailbox and a clip level of 3, the forward start writes 3. Backward playback produces zero, so the same kind leaves the mailbox at 3. Starting with a nonzero value below 3 also loses that previous value. The TL rewind buffer can restore an explicitly retained mailbox, and the coupled rollback test in `tests/Sv.Columns.Timelines/WeaveRollbackTests.cs` covers SV replay. Those operations do not give the track an inverse for backward playback.

Resolve the contract for this command before claiming bidirectional coverage. Preserve forward start timing, max combination of concurrent requests and the SV timer. Keep both the existing forward/SV rollback checks and the generated TL coverage check active.
