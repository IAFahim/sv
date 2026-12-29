# Play both exported examples

Run `dotnet run --project samples/Sv.Export -c Release` from the repository root.
The build copies the Editor test fixtures into the output as `Hello` and `Arena`.
The program reads those copies and checks two bad inputs in memory.
Pass two export folders after `--` to replay your own copies of the examples.

## Hello

Load the four [Hello](../../packages/com.sv.unity.v4/Sv.Unity.V4.Tests/Hello) pack documents in **Window > sv > Pack Authoring**.
Use matching namespace and world Pack `Hello.Sv`, capacity 128. Assign two active
Sv Slot Authoring objects called Player and Ally to that world, both template `hero`.
Export the pack and selected world. The four documents keep the existing lane IDs,
rules, channels, cards and template defaults. `initial.scenario.json` uses scenario
schema 1 with one frame, capacity and named spawns. A folder with only the four
pack documents needs its own host spawns.

The example compiles the pack and loads the scenario through ScenarioReader. It
adds a second frame with 25 Physical damage to Player and verifies Health 100 to
75 and Ally 100 using ScenarioRunner.Reference. The files stay untouched.

## Columns

Assign [Arena/pack.json](../../packages/com.sv.columns.entities/Sv.Columns.Entities.Tests/Arena/pack.json) to Columns World Authoring with capacity 64.
Add two Columns Entity Authoring objects called Player and Ally, each wired to this
world with template `Hero`. Set Player's Health lane to 80. Use **Export Columns JSON**
on the world component. [initial.json](../../packages/com.sv.columns.entities/Sv.Columns.Entities.Tests/Arena/initial.json) has schema 1, capacity
and an ordered entities array. Each entity has a name, template and a lanes array
of lane names and signed integer values. An empty array keeps all template defaults.

The host compiles the exported pack with PackJson, spawns by template name, applies
the overrides and keeps its own name-to-slot table. ColumnWorld resolves a 25-point
Physical send in one step. Player drops from 80 to 55 and Ally stays at 100.
Bind entity names to your own ECS as needed. The default run also verifies rejection
of an unknown scenario template and an unknown Columns lane.

The matching Editor tests are SvJsonExportTests and ColumnsJsonExportTests.
Each test finds its JSON under `Tests/Editor` in its installed package.
