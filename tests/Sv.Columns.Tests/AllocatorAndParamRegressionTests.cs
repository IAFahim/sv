namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed class AllocatorAndParamRegressionTests
{
    [Fact]
    public void A_failed_spawn_preserves_the_next_slot_after_replay()
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 128, history: 4);
        var template = pack.Template("dummy");
        var lane = pack.Lane("Health");
        for (var slot = 0; slot < world.Capacity; slot++)
        {
            Assert.Equal(slot, world.Spawn(template));
        }

        world.Step();
        Assert.Throws<InvalidOperationException>(() => world.Spawn(template));
        world.Despawn(0);
        world.Despawn(64);
        var spawned = world.Spawn(template);
        world.Step();

        var expected = world.Digest();
        var inputs = world.Inputs(1);
        inputs.AddAction(ColumnAction.Set(spawned, lane, world.Get(spawned, lane)));
        world.Resimulate();

        Assert.Equal(spawned, inputs.Action(2).Slot);
        Assert.Equal(expected, world.Digest());
    }

    [Fact]
    public void A_spawn_skipped_at_capacity_does_not_allocate_during_warm_replay()
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, history: 4);
        var template = pack.Template("dummy");
        for (var slot = 0; slot < world.Capacity; slot++)
        {
            world.Spawn(template);
        }

        world.Step();
        world.Step();
        var inputs = world.Inputs(1);
        var spawn = ColumnAction.Spawn(template);
        inputs.AddAction(spawn);
        for (var i = 0; i < 32; i++)
        {
            inputs.ReplaceAction(0, spawn);
            world.Resimulate();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 32; i++)
        {
            inputs.ReplaceAction(0, spawn);
            world.Resimulate();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.False(inputs.Action(0).Applied);
        Assert.Equal(-1, inputs.Action(0).Slot);
    }

    [Fact]
    public unsafe void An_anchored_template_invalidates_the_param_snapshot_of_the_chunk_it_reuses()
    {
        const string json = """
            {
              "lanes": [{"name":"Anchor","default":1},{"name":"Value","default":7}],
              "channels": ["Hit"],
              "templates": [{"name":"local"},{"name":"anchored"}],
              "timelines": {
                "anchors": {"target":{"lane":"Anchor"}},
                "params": {"result":{"local":{"add":"1"},"anchored":{"terms":[["target.Value","1"]]}}}
              }
            }
            """;
        using var pack = PackJson.Read(json).Compile();
        using var world = new ColumnWorld(pack, 64);
        using var resolver = new ParamResolver(pack, new[] { ParamKind.Int }, world.Capacity);
        using var fresh = new ParamResolver(pack, new[] { ParamKind.Int }, world.Capacity);
        var rows = stackalloc int[world.Capacity];
        var freshRows = stackalloc int[world.Capacity];
        resolver.Bind(rows, 1);
        fresh.Bind(freshRows, 1);

        var slot = world.Spawn(pack.Template("local"));
        resolver.Resolve(world.View, default);
        Assert.Equal(1, rows[slot]);
        world.Despawn(slot);
        Assert.Equal(slot, world.Spawn(pack.Template("anchored")));
        resolver.Resolve(world.View, default);
        Assert.Equal(7, rows[slot]);

        world.Despawn(slot);
        Assert.Equal(slot, world.Spawn(pack.Template("local")));
        resolver.Resolve(world.View, default);
        fresh.Resolve(world.View, default);
        Assert.Equal(1, freshRows[slot]);
        Assert.Equal(freshRows[slot], rows[slot]);
    }
}
