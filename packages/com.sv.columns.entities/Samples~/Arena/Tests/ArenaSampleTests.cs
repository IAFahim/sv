using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using UnityEditor.PackageManager;

namespace Sv.Columns.Entities.Samples.Arena.Tests
{
    public sealed class ArenaSampleTests
    {
        [Test]
        public void BurstAttacksAndReadsMatchTheClassicWorld()
        {
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns/Tests/Packs~/arena.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            using var mirror = new ColumnWorld(pack, 256);
            var world = new World("sv columns arena sample");
            try
            {
                var manager = world.EntityManager;
                var attack = world.CreateSystem<ArenaAttackSystem>();
                var step = world.CreateSystem<ColumnsStepSystem>();
                var read = world.CreateSystem<ArenaHealthSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 2 });
                var fire = pack.Channel("Fire");
                var health = pack.Lane("Health");
                var victims = new Entity[8];
                var attackers = new Entity[8];
                for (var i = 0; i < victims.Length; i++)
                {
                    victims[i] = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaHealth));
                    manager.SetComponentData(victims[i], new ColumnsTemplate { Value = pack.Template("dummy") });
                    manager.SetComponentData(victims[i], new ArenaHealth { Lane = health });
                }

                for (var i = 0; i < attackers.Length; i++)
                {
                    attackers[i] = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaAttack));
                    manager.SetComponentData(attackers[i], new ColumnsTemplate { Value = pack.Template("dummy") });
                    manager.SetComponentData(attackers[i], new ArenaAttack { Target = victims[i], Channel = fire, Amount = 1 + i });
                }

                var victimSlots = new int[victims.Length];
                var attackerSlots = new int[attackers.Length];
                var spawnOrder = new List<Entity>(victims);
                spawnOrder.AddRange(attackers);
                spawnOrder.Sort();
                foreach (var entity in spawnOrder)
                {
                    var slot = mirror.Spawn(pack.Template("dummy"));
                    var victim = Array.IndexOf(victims, entity);
                    if (victim >= 0)
                    {
                        victimSlots[victim] = slot;
                    }
                    else
                    {
                        attackerSlots[Array.IndexOf(attackers, entity)] = slot;
                    }
                }

                for (var frame = 0; frame < 12; frame++)
                {
                    if (frame > 0)
                    {
                        for (var i = 0; i < attackers.Length; i++)
                        {
                            mirror.Writer(0).SendFrom(attackerSlots[i], victimSlots[i], fire, 1 + i);
                        }
                    }

                    attack.Update(world.Unmanaged);
                    step.Update(world.Unmanaged);
                    read.Update(world.Unmanaged);
                    mirror.Step();
                    manager.CompleteAllTrackedJobs();
                    for (var i = 0; i < victims.Length; i++)
                    {
                        Assert.AreEqual(victimSlots[i], manager.GetComponentData<ColumnsSlot>(victims[i]).Value);
                        Assert.AreEqual(mirror.Get(victimSlots[i], health), manager.GetComponentData<ArenaHealth>(victims[i]).Value, "frame " + frame + " victim " + i);
                    }
                }

                Assert.Less(manager.GetComponentData<ArenaHealth>(victims[7]).Value, 100);
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void TheHealthReadCopiesTheDeadEventLikeTheClassicWorld()
        {
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns/Tests/Packs~/arena.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            using var mirror = new ColumnWorld(pack, 256);
            var world = new World("sv columns arena sample dead");
            try
            {
                var manager = world.EntityManager;
                var attack = world.CreateSystem<ArenaAttackSystem>();
                var step = world.CreateSystem<ColumnsStepSystem>();
                var read = world.CreateSystem<ArenaHealthSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 2 });
                var fire = pack.Channel("Fire");
                var health = pack.Lane("Health");
                var dead = pack.Event("Dead");
                var victim = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaHealth));
                manager.SetComponentData(victim, new ColumnsTemplate { Value = pack.Template("dummy") });
                manager.SetComponentData(victim, new ArenaHealth { Lane = health, DeadEvent = dead });
                var attacker = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaAttack));
                manager.SetComponentData(attacker, new ColumnsTemplate { Value = pack.Template("dummy") });
                manager.SetComponentData(attacker, new ArenaAttack { Target = victim, Channel = fire, Amount = 30 });
                var spawnOrder = new List<Entity> { victim, attacker };
                spawnOrder.Sort();
                var victimSlot = -1;
                var attackerSlot = -1;
                foreach (var entity in spawnOrder)
                {
                    var slot = mirror.Spawn(pack.Template("dummy"));
                    if (entity == victim)
                    {
                        victimSlot = slot;
                    }
                    else
                    {
                        attackerSlot = slot;
                    }
                }

                for (var frame = 0; frame < 6; frame++)
                {
                    if (frame > 0)
                    {
                        mirror.Writer(0).SendFrom(attackerSlot, victimSlot, fire, 30);
                    }

                    attack.Update(world.Unmanaged);
                    step.Update(world.Unmanaged);
                    read.Update(world.Unmanaged);
                    mirror.Step();
                    manager.CompleteAllTrackedJobs();
                    var shown = manager.GetComponentData<ArenaHealth>(victim);
                    Assert.AreEqual(victimSlot, manager.GetComponentData<ColumnsSlot>(victim).Value);
                    Assert.AreEqual(mirror.Get(victimSlot, health), shown.Value, "frame " + frame + " health");
                    Assert.AreEqual(mirror.Event(victimSlot, dead), shown.Dead, "frame " + frame + " dead");
                }

                Assert.IsTrue(manager.GetComponentData<ArenaHealth>(victim).Dead, "four hits of 30 Fire leave the dummy dead");
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }
        [Test]
        public void PacedArenaSendsTwentyHitsAndStopsWhenDead()
        {
            var package = PackageInfo.FindForAssembly(typeof(ColumnsStepSystem).Assembly);
            var json = File.ReadAllText(Path.Combine(package.resolvedPath, "Samples~", "Arena", "arena.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv columns paced arena");
            try
            {
                var manager = world.EntityManager;
                var attack = world.CreateSystem<ArenaAttackSystem>();
                var step = world.CreateSystem<ColumnsStepSystem>();
                var read = world.CreateSystem<ArenaHealthSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64, Writers = 1 });
                var dummy = new ColumnsTemplate { Value = pack.Template("dummy") };
                var target = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaHealth));
                manager.SetComponentData(target, dummy);
                manager.SetComponentData(target, new ArenaHealth { Lane = pack.Lane("Health"), DeadEvent = pack.Event("Dead") });
                var caster = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ArenaAttack));
                manager.SetComponentData(caster, dummy);
                manager.SetComponentData(caster, new ArenaAttack
                {
                    Target = target,
                    Channel = pack.Channel("Fire"),
                    Amount = 5,
                    HitInterval = 0.25f,
                    FirstHitDelay = 0.25f,
                });
                using var state = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsState>());
                var fireTaken = pack.Lane("FireTaken");

                for (var frame = 0; frame < 50; frame++)
                {
                    world.SetTime(new TimeData(frame * 0.125, 0.125f));
                    attack.Update(world.Unmanaged);
                    step.Update(world.Unmanaged);
                    read.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    var hits = frame < 3 ? 0 : Math.Min(20, 1 + (frame - 3) / 2);
                    var shown = manager.GetComponentData<ArenaHealth>(target);
                    Assert.That(shown.Value, Is.EqualTo(100 - 5 * hits), "health at frame " + frame);
                    Assert.That(shown.Dead, Is.EqualTo(hits == 20), "dead event at frame " + frame);
                    var slot = manager.GetComponentData<ColumnsSlot>(target).Value;
                    Assert.That(state.GetSingleton<ColumnsState>().View.Get(slot, fireTaken),
                        Is.EqualTo(5 * hits), "fire taken at frame " + frame);
                }
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }
    }
}
