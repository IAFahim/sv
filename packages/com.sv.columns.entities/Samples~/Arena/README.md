# Arena

The fire caster sends one hit at a time through sv. The training dummy starts with 100 Health and loses 5 per hit. Watch its health bar and the Dead event, then select **Replay** to reload the fighters and start a fresh round.

1. Import **Arena** from the **sv columns for Entities** package's Samples tab.
2. Choose **sv > Samples > Build Arena**. In Studio, **Studio > Set Up All Demos** builds it automatically.
3. Open **Arena.unity** in the imported sample folder and press Play. The round starts as soon as the fighters are ready.

To tune the round, open **Arena Fighters** in the Hierarchy. On **Fire Caster**, edit **Amount**, **First Hit Delay**, or **Hit Interval** in the Inspector. An interval of zero sends one hit per simulation update. **Training Dummy** reads Health and the Dead event from the rules in **arena.json**, wired through **Arena Rules**. The builder keeps existing scenes when run again.

The attacker sends records with a Burst job before the columns step. A second Burst job reads the resolved Health and Dead event for the display. The Edit Mode tests check those results against the standalone world and verify that the paced demo sends exactly twenty hits and stops sending after death.
