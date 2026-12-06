using Sv.Columns.Entities;

namespace Sv.Columns.Tests;

public sealed class HostLifecycleTests
{
    [Fact]
    public void PackRemapFollowsNamesAndRejectsRemovedOrReservedIds()
    {
        using var previous = PackJson.Read("""
            {
              "lanes": [{"name":"Health"},{"name":"Shield"},{"name":"Aim"}],
              "channels": ["Hit"],
              "templates": [{"name":"hero"},{"name":"removed"},{"name":"npc"}]
            }
            """).Compile();
        using var next = PackJson.Read("""
            {
              "lanes": [{"name":"Aim"},{"name":"Other"},{"name":"Health"}],
              "channels": ["Hit"],
              "templates": [{"name":"npc"},{"name":"added"},{"name":"hero"}]
            }
            """).Compile();

        previous.Dispose();
        var remap = new ColumnsPackRemap(previous, next);

        Assert.Equal(next.Template("hero"), remap.Template(previous.Template("hero")));
        Assert.Equal(next.Template("npc"), remap.Template(previous.Template("npc")));
        Assert.Equal(-1, remap.Template(previous.Template("removed")));
        Assert.Equal(-1, remap.Template(next.TemplateNames.Count));
        Assert.Equal(next.Lane("Health"), remap.Lane(previous.Lane("Health")));
        Assert.Equal(next.Lane("Aim"), remap.Lane(previous.Lane("Aim")));
        Assert.Equal(-1, remap.Lane(previous.Lane("Shield")));
        Assert.Equal(-1, remap.Lane(previous.Lane("@events")));
        Assert.Equal(-1, remap.Lane(previous.Lane("@entered")));
        Assert.Equal(-1, remap.Lane(-1));
    }

    [Fact]
    public void PackedOutboxRecordKeepsTheEditedSourceGateAcrossSlotReuseAndReplay()
    {
        using var pack = PackJson.Read("""
            {
              "lanes": [{"name":"Health"},{"name":"Poison"},{"name":"Aim"}],
              "channels": ["Fire"],
              "templates": [{"name":"unit"}],
              "rules": [
                {"scale":{"channels":["Fire"],"times":2,"sourceWhen":"Poison > 0"}},
                {"flow":{"lane":"Health","add":["Fire"]}}
              ]
            }
            """).Compile();
        using var world = new ColumnWorld(pack, 64, history: 2);
        var source = world.Spawn(0);
        var target = world.Spawn(0);
        world.Step();
        var aim = pack.Lane("Aim");
        var poison = pack.Lane("Poison");
        var health = pack.Lane("Health");
        var fire = pack.Channel("Fire");
        Assert.Equal(0L, world.ApplySortedLaneSets(new ColumnLaneSet[] { new(source, poison, 1), new(source, aim, target + 1) }));
        var aimed = world.Get(source, aim) - 1;
        Assert.True(world.View.TryRecordFrom(source, aimed, fire, 10, 1, out var record));
        world.Despawn(source);
        Assert.Equal(source, world.Spawn(0));
        world.Writer(0).SendRecord(record);
        world.StepFused();

        Assert.Equal(20, world.Get(target, health));
        Assert.Equal(0, world.Get(source, poison));
        var digest = world.Digest();
        var inputs = world.Inputs(1);
        Assert.Equal(record, inputs.Record(0));
        inputs.ReplaceRecord(0, record);
        world.ResimulateFused();
        Assert.Equal(digest, world.Digest());
    }
}
