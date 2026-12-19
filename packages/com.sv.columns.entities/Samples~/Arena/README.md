# Arena sample

Units hit each other with Fire through a Burst `IJobEntity` and read their Health and the Dead event back through another.

1. Make a SubScene. Add a GameObject with `ColumnsWorldAuthoring` and wire `arena.json` from this folder.
2. Add two unit GameObjects with `ColumnsEntityAuthoring` (World: the first object; Template: `dummy`).
3. On the attacker add `ArenaAttackAuthoring` (World, Target: the other unit, Channel `Fire`, Amount 5). On the target add `ArenaHealthAuthoring` (World, Lane `Health`, Dead Event `Dead`).
4. Enter Play mode. `ArenaAttackSystem` sends before `ColumnsStepSystem` steps; `ArenaHealthSystem` copies Health and whether the Dead event is raised into `ArenaHealth` in the presentation group, which the Entities Hierarchy shows. After 20 hits of 5 Fire the target is at 0 Health and `Dead` turns on, and it stays on.

`Tests/ArenaSampleTests.cs` runs the same systems in a hand-made world and checks Health and Dead every frame against a plain `ColumnWorld`.
