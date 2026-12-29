# 0548 Prove recorded rewind of generated SV card commands

Status: open

The [SV #203 columns job](https://github.com/IAFahim/sv/actions/runs/52507048237/job/162443134015) at SV `25b778ed256e3fe87c1505cb746cc14dff08cf80` with TL `d9b2c52e97ac45d7d1c84f7598b8df161cc3c9c8` compiled and ran 118 EditMode cases. The only failure was `Tl.Generated.Sv_Columns_Entities_TlTests.EveryClipGoesBack.Forward_and_back`. The full XML lists FireClip, HealingClip and PoisonCardClip. The Actions console truncates the message.

Reproduce with `SV_WITH_TL=1 SV_UNITY_STEPS=EditMode bash eng/unity-columns-ci.sh` at those revisions. The generated test requires a witness for every visible clip. Fire and Healing add a signed amount to generated outboxes and have witnesses. PoisonCardClip implements the card initiation rule from issue 0525. Its track returns the level only on forward clip start. The kind keeps the maximum, and `ColumnsCardSystem` consumes the result as a lane set and clears the mailbox. SV owns the card and its expiry timer.

Starting with a zero mailbox and a clip level of 3, the forward start writes 3. Backward playback produces zero, so the same kind leaves the mailbox at 3. Starting with a nonzero value below 3 also loses that previous value. The TL rewind buffer can restore an explicitly retained mailbox, and the coupled rollback test in `tests/Sv.Columns.Timelines/WeaveRollbackTests.cs` covers SV replay. Those operations do not give the track an inverse for backward playback.

The recorded witness uses the TL #904 test API, keeps a real mailbox initially at 2, and plays the existing poison clip at level 3. The native host proof bakes the same scene with history and an uninvolved second slot. It checks both concurrent track orders and a level-2 control. Each run observes the actual mailbox before the native card consumer and compares copied history inputs, timer, health, events, digest and timeline playback against a separate straight run. It restores both owners at completed fixed ticks and steps the real systems again.

Coverage is pending the accepted TL #904 commit, the official SV analyzer sync and the native columns gate. Run `The_poison_mailbox_and_native_columns_replay_from_completed_ticks` and the generated `EveryClipGoesBack` inventory on that pin. The earlier failing aggregate remains the only native result for this recorded coverage.
