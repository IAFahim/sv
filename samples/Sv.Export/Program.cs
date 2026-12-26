using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Sv.Columns;
using Sv.Pack;
using Sv.Rules;

if (args.Length is not (0 or 2))
{
    throw new ArgumentException("Pass the exported Hello and Arena directories, or no arguments to run the included examples.");
}

var hello = args.Length == 0 ? Path.Combine(AppContext.BaseDirectory, "Hello") : args[0];
var arena = args.Length == 0 ? Path.Combine(AppContext.BaseDirectory, "Arena") : args[1];
var compiled = PackCompiler.Compile(PackFolder.Read(hello));
var plan = compiled.Value ?? throw new InvalidDataException(string.Join("\n", compiled.Diagnostics.Select(row => row.Message)));
var file = Path.Combine(hello, "initial.scenario.json");
var input = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
var initial = ScenarioReader.Read(file, input.ToJsonString(), plan.Schema);
var player = initial.Entities.Single(entity => entity.Name == "Player");
Console.WriteLine($"{initial.Name} capacity {initial.Capacity}, Player template {plan.Schema.Templates[player.TemplateIndex].Name}");
input["frames"] = 2;
input["sends"] = new JsonArray(new JsonObject
{
    ["frame"] = 1, ["target"] = player.Name, ["channel"] = "Physical", ["amount"] = 25
});
input["expect"] = new JsonArray(
    new JsonObject { ["frame"] = 0, ["entity"] = player.Name, ["value"] = "Health", ["equals"] = 100 },
    new JsonObject { ["frame"] = 1, ["entity"] = player.Name, ["value"] = "Health", ["equals"] = 75 },
    new JsonObject { ["frame"] = 1, ["entity"] = "Ally", ["value"] = "Health", ["equals"] = 100 });
var outcome = ScenarioRunner.Reference(plan, ScenarioReader.Read(file, input.ToJsonString(), plan.Schema));
if (!outcome.Passed)
{
    throw new InvalidDataException(string.Join("\n", outcome.Failures));
}

Console.WriteLine("Hello Player Health 100 -> 75, Ally 100");
using var pack = PackJson.Read(File.ReadAllText(Path.Combine(arena, "pack.json"))).Compile();
var start = JsonSerializer.Deserialize<Initial>(File.ReadAllText(Path.Combine(arena, "initial.json")),
    new JsonSerializerOptions(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow })!;
using var world = new ColumnWorld(pack, start.Capacity);
var slots = Spawn(start, pack, world);
var target = slots["Player"];
var health = pack.Lane("Health");
var before = world.Get(target, health);
world.Writer(0).Send(target, pack.Channel("Physical"), 25);
world.Step();
var after = world.Get(target, health);
var ally = world.Get(slots["Ally"], health);
Console.WriteLine($"Arena capacity {start.Capacity}, Player template {pack.TemplateNames[world.TemplateOf(target)]}");
Console.WriteLine($"Arena Player Health {before} -> {after}, Ally {ally}");
if (before != 80 || after != 55 || ally != 100)
{
    throw new InvalidDataException("Expected the Player override, 25 physical damage and an untouched Ally");
}

if (args.Length == 0)
{
    input["entities"]![0]!["template"] = "Missing";
    try
    {
        ScenarioReader.Read(file, input.ToJsonString(), plan.Schema);
        throw new InvalidDataException("Scenario accepted a missing template.");
    }
    catch (ScenarioError error)
    {
        Console.WriteLine("Rejected unknown scenario template: " + error.Message);
    }

    using var invalid = new ColumnWorld(pack, start.Capacity);
    var broken = start with { Entities = [new Entity("Test", "Hero", [new Override("Missing", 1)])] };
    try
    {
        Spawn(broken, pack, invalid);
        throw new InvalidDataException("Columns accepted a missing lane.");
    }
    catch (KeyNotFoundException error)
    {
        Console.WriteLine("Rejected unknown Columns lane: " + error.Message);
    }
}

static Dictionary<string, int> Spawn(Initial input, CompiledPack pack, ColumnWorld world)
{
    if (input.Schema != 1)
    {
        throw new InvalidDataException("Expected Columns initial schema 1.");
    }

    var slots = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (var entity in input.Entities)
    {
        if (string.IsNullOrWhiteSpace(entity.Name) || slots.ContainsKey(entity.Name))
        {
            throw new InvalidDataException("Expected unique nonempty entity names.");
        }

        var slot = world.Spawn(pack.Template(entity.Template));
        slots.Add(entity.Name, slot);
        var seen = new HashSet<int>();
        foreach (var entry in entity.Lanes)
        {
            var lane = pack.Lane(entry.Lane);
            if (!seen.Add(lane))
            {
                throw new InvalidDataException(entity.Name + " repeats lane " + entry.Lane);
            }

            world.Set(slot, lane, entry.Value);
        }
    }

    return slots;
}

sealed record Initial(int Schema, int Capacity, Entity[] Entities);
sealed record Entity(string Name, string Template, Override[] Lanes);
sealed record Override(string Lane, int Value);
