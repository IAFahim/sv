# 0548 Prove recorded rewind of generated SV card commands

Status: open

The [SV #203 columns job](https://github.com/IAFahim/sv/actions/runs/52507048237/job/162443134015) at SV `25b778ed256e3fe87c1505cb746cc14dff08cf80` with TL `d9b2c52e97ac45d7d1c84f7598b8df161cc3c9c8` compiled and ran 118 EditMode cases. The only failure was `Tl.Generated.Sv_Columns_Entities_TlTests.EveryClipGoesBack.Forward_and_back`. The full XML lists FireClip, HealingClip and PoisonCardClip. The Actions console truncates the message.

Reproduce with `SV_WITH_TL=1 SV_UNITY_STEPS=EditMode bash eng/unity-columns-ci.sh` at those revisions. The generated test requires a witness for every visible clip. Fire and Healing add a signed amount to generated outboxes and have witnesses. PoisonCardClip implements the card initiation rule from issue 0525. Its track returns the level only on forward clip start. The kind keeps the maximum, and `ColumnsCardSystem` consumes the result as a lane set and clears the mailbox. SV owns the card and its expiry timer.

Starting with a zero mailbox and a clip level of 3, the forward start writes 3. Backward playback produces zero, so the same kind leaves the mailbox at 3. Starting with a nonzero value below 3 also loses that previous value. The TL rewind buffer can restore an explicitly retained mailbox, and the coupled rollback test in `tests/Sv.Columns.Timelines/WeaveRollbackTests.cs` covers SV replay. Those operations do not give the track an inverse for backward playback.

The recorded witness uses the TL #904 test API, keeps a real mailbox initially at 2, and plays the existing poison clip at level 3. The native host proof bakes the same scene with history and an uninvolved second slot. It checks both concurrent track orders and a level-2 control. Each run observes the actual mailbox before the native card consumer and compares copied history inputs, timer, health, events, digest and timeline playback against a separate straight run. It restores both owners at completed fixed ticks and steps the real systems again.

[TL #905](https://github.com/IAFahim/tl/pull/905) merged at `9bb0f221c1fe4180fde984d71da26dfb250ca5a8`. The official `eng/tl-plain-sync.sh sync` copied its committed analyzer and stamped that exact revision for CI. Analyzer and mirror checks passed. The official TL package tests qualify the recorded API on the TL side. The SV proof still needs its native run.

Run both native probes with TL enabled on that exact pin. Expect 175 passing adapter cases and 124 passing columns cases, including the recorded PoisonCard sample, both proof inventories, and all three `The_poison_mailbox_and_native_columns_replay_from_completed_ticks` cases. The accepted SV #205 receipts passed 172 adapter and 117 columns cases before these witness additions. Both no-TL compile legs are controls.
