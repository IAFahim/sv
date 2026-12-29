using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Sv.Columns.Entities.Timelines;
using Sv.Columns.Entities.TlTests.Glue;
using Tl.Generated;
using Tl.Testing;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace Sv.Columns.Entities.TlTests
{
    static class ColumnsOutboxGoesBack
    {
        static void SeedOutboxes(Stage stage)
        {
            stage.Entities.AddComponentData(stage.Player, new FireOut { Value = 17 });
            stage.Entities.AddComponentData(stage.Player, new HealingOut { Value = 29 });
            stage.Keep(buffer => buffer.Keep<FireOut>().Keep<HealingOut>());
        }

        [GoesBack(typeof(FireClip), typeof(FireOut))]
        static void Fire(Stage stage)
        {
            SeedOutboxes(stage);
            stage.Play(new FireClip { Amount = 3 });
        }

        [GoesBack(typeof(HealingClip), typeof(HealingOut))]
        static void Healing(Stage stage)
        {
            SeedOutboxes(stage);
            stage.Play(new HealingClip { Amount = 5 });
        }

        [GoesBack(typeof(PoisonCardClip), typeof(PoisonCard), Mode = GoesBackMode.Recorded)]
        static void Poison(Stage stage)
        {
            stage.Entities.AddComponentData(stage.Player, new PoisonCard { Value = 2 });
            stage.Keep(buffer => buffer.Keep<PoisonCard>());
            stage.Play(new PoisonCardClip { Level = 3 });
        }
    }

    public sealed class ColumnsWeaveTests
    {
        const float FixedStep = 1f / 60f;
        const double TicksPerSecond = 60.0;
        const int Capacity = 256;
        const int BurnTicks = 4;
        const int BakedAmount = 20;
        const string Param = "burn";

        readonly List<Object> made = new List<Object>();
        bool synchronousBefore;
        bool addedParam;
        double elapsed;

        static string Pack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TlTests/Pack~/arena-weave.json"));

        [SetUp]
        public void SetUp()
        {
            synchronousBefore = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            if (!TlProjectSettings.instance.TryParamType(Param, out _))
            {
                Assert.IsTrue(TlProjectSettings.instance.TryAddParam(Param, global::Tl.ParamType.Int, out var error), error);
                addedParam = true;
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in made)
            {
                if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }

            made.Clear();
            BurstCompiler.Options.EnableBurstCompileSynchronously = synchronousBefore;
            if (addedParam)
            {
                TlProjectSettings.instance.RemoveParam(Param);
                addedParam = false;
            }
        }

        GameObject[] Objects(string json, params (string name, int dexterity)[] units)
        {
            var burn = ScriptableObject.CreateInstance<TimelineAsset>();
            burn.name = "burn";
            made.Add(burn);
            var track = burn.CreateTrack<TlTrack>(null, "burn");
            track.Template = new Sv_Columns_Entities_TlTests_Glue_FireClip_TlData();
            var clip = track.CreateClip<TlClip>();
            clip.start = 0.0;
            clip.duration = BurnTicks / TicksPerSecond;
            var data = (Sv_Columns_Entities_TlTests_Glue_FireClip_TlData)((TlClip)clip.asset).Data;
            data.Amount = BakedAmount;
            data.Amount_Param = Param;
            var packAsset = new TextAsset(json) { name = "arena-weave" };
            made.Add(packAsset);
            var worldObject = new GameObject("columns world");
            made.Add(worldObject);
            var world = worldObject.AddComponent<ColumnsWorldAuthoring>();
            world.Pack = packAsset;
            world.Capacity = Capacity;
            world.Writers = 1;
            world.ResolveParts = 1;
            world.FixedStep = true;
            var roots = new List<GameObject> { worldObject };
            foreach (var (name, dexterity) in units)
            {
                var unit = new GameObject(name);
                made.Add(unit);
                var entity = unit.AddComponent<ColumnsEntityAuthoring>();
                entity.World = world;
                entity.Template = "dummy";
                entity.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Dexterity", Value = dexterity } };
                var director = unit.AddComponent<PlayableDirector>();
                director.playableAsset = burn;
                director.playOnAwake = false;
                roots.Add(unit);
            }

            return roots.ToArray();
        }

        static World WeaveWorld()
        {
            var world = new World("sv columns weave");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(FixedStepSimulationSystemGroup),
                typeof(global::Tl.TlSimulationGroup),
                typeof(TimelineSimulationGroup),
                typeof(TlFeedGroup),
                typeof(ColumnsFixedStepGroup),
                typeof(ColumnsSendGroup),
                typeof(ColumnsEventGroup),
                typeof(TlLibrarySystem),
                typeof(TlTimelineRegisterSystem),
                typeof(TimelineRequestSystem),
                typeof(TimelineAdvanceSystem),
                typeof(TimelineKindTickSystem),
                typeof(TlKindSystem<TlAuto_Sv_Columns_Entities_TlTestGlue_Jobs>),
                typeof(ColumnsFixedStepSystem),
                typeof(ColumnsOutboxSystem<FireOut>),
                typeof(ColumnsWeaveSystem),
            });
            world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>().Timestep = FixedStep;
            return world;
        }

        void Step(World world, int frames)
        {
            var simulation = world.GetExistingSystemManaged<SimulationSystemGroup>();
            for (var frame = 0; frame < frames; frame++)
            {
                world.SetTime(new TimeData(elapsed, FixedStep));
                simulation.Update();
                elapsed += FixedStep;
            }

            world.EntityManager.CompleteAllTrackedJobs();
        }

        static Entity Named(EntityManager manager, string name)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TlTimelineSet>());
            using var entities = query.ToEntityArray(global::Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                if (manager.GetName(entity) == name)
                {
                    return entity;
                }
            }

            Assert.Fail("no baked entity named " + name);
            return Entity.Null;
        }

        static ushort Find(EntityManager manager, Entity unit, string timeline)
        {
            var set = manager.GetBuffer<TlTimelineSet>(unit);
            for (var i = 0; i < set.Length; i++)
            {
                var blob = set[i].Blob;
                if (TlTimelineBlobs.NameOf(ref blob.Value) == timeline)
                {
                    return set[i].Id;
                }
            }

            return 0;
        }

        static ColumnsBurstHost Host(EntityManager manager)
        {
            using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            manager.CompleteAllTrackedJobs();
            var host = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
            host.Complete();
            return host;
        }

        static int Lane(EntityManager manager, Entity unit, string lane)
        {
            var host = Host(manager);
            return host.World.Get(manager.GetComponentData<ColumnsSlot>(unit).Value, host.World.Pack.Lane(lane));
        }

        [Test]
        public void The_tl_params_guide_shows_each_params_sv_source()
        {
            Assert.AreEqual("no sv pack in the open scenes", ColumnsWeaveGuide.Source(Param));
            var pack = new TextAsset(Pack()) { name = "arena-weave" };
            made.Add(pack);
            var world = new GameObject("World");
            made.Add(world);
            world.AddComponent<ColumnsWorldAuthoring>().Pack = pack;
            Assert.AreEqual("sv pack arena-weave: every template: number = 0 + 1 x self.Dexterity", ColumnsWeaveGuide.Source(Param));
            Assert.IsNull(ColumnsWeaveGuide.Source("missing"), "a param the pack does not source");
            Assert.IsNotNull(TlExport.ParamSource, "sv fills the guide's source column when the editor loads");
            StringAssert.Contains("| burn | int | no clip, so a source for it changes nothing | sv pack arena-weave: every template: number = 0 + 1 x self.Dexterity |", TlExport.ParamsGuide(Array.Empty<TimelineAsset>()));

            var problems = new List<string>();
            using var compiled = PackJson.Read(Pack()).Compile();
            var declared = new[]
            {
                new TlParamSetting { Name = Param, Type = global::Tl.ParamType.Bool },
                new TlParamSetting { Name = "jump", Type = global::Tl.ParamType.Float },
            };
            var rows = ColumnsWeaveGuide.Overview(compiled, declared, problems);
            Assert.AreEqual("param", rows[0][0]);
            Assert.AreEqual("tl type", rows[0][1]);
            Assert.AreEqual(compiled.TemplateNames[0], rows[0][2]);
            Assert.AreEqual(Param + " bool ! number = 0 + 1 x self.Dexterity", rows[1][0] + " " + rows[1][1] + " " + rows[1][2]);
            Assert.AreEqual("jump float default", rows[2][0] + " " + rows[2][1] + " " + rows[2][2]);
            CollectionAssert.Contains(problems, "'burn' on " + compiled.TemplateNames[0] + " is a number source but the tl param is bool");
            CollectionAssert.Contains(problems, "'jump' has no sv source in this pack, so every entity plays the clip's default");
        }

        [Test]
        public void Chain_to_sv_writes_pack_settings_and_clip_and_one_undo_takes_all_three_back()
        {
            const string folder = "Assets/WeaveChainTest";
            const string heat = "heat";
            var path = folder + "/pack.json";
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, Pack());
            UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceSynchronousImport);
            var pack = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            var clip = ScriptableObject.CreateInstance<TlClip>();
            made.Add(clip);
            clip.Data = new Sv_Columns_Entities_TlTests_Glue_FireClip_TlData { Amount = 5 };
            string paramPath;
            using (var serialized = new UnityEditor.SerializedObject(clip))
            {
                paramPath = serialized.FindProperty("Data").FindPropertyRelative("Amount_Param").propertyPath;
            }

            var request = new TlClipEditor.TlChainRequest { Clip = clip, ParamPath = paramPath, Field = "Amount", Suggested = TlClipEditor.ParamNameFor("Amount"), Type = global::Tl.ParamType.Int };
            string ChainedParam() => ((Sv_Columns_Entities_TlTests_Glue_FireClip_TlData)clip.Data).Amount_Param ?? string.Empty;
            string Disk() => File.ReadAllText(path);
            string WithoutParams(string json) => ColumnsWeaveChain.WithSource(ColumnsWeaveChain.WithSource(json, heat, "dummy", null), Param, ColumnsWeaveChain.Every, null);
            try
            {
                Assert.AreEqual("amount", request.Suggested);
                var guarded = ColumnsWeaveChain.WithSource(Pack(), "warded", ColumnsWeaveChain.Every, ColumnsWeaveChain.Condition("Health < 50 and Shield > 0"));
                StringAssert.Contains("\"when\": \"Health < 50 and Shield > 0\"", guarded, "conditions keep < and > as typed");
                StringAssert.Contains("needs a number source", ColumnsWeaveChain.Chain(request, pack, heat, ColumnsWeaveChain.Every, ColumnsWeaveChain.Condition("Health < 50")) ?? "accepted");
                StringAssert.Contains("Nope", ColumnsWeaveChain.Chain(request, pack, heat, ColumnsWeaveChain.Every, ColumnsWeaveChain.Number("self.Nope", "1", "0")) ?? "accepted");
                Assert.AreEqual(Pack(), Disk(), "a refused chain writes nothing");
                Assert.IsFalse(TlProjectSettings.instance.TryParamType(heat, out _));

                Assert.IsNull(ColumnsWeaveChain.Chain(request, pack, heat, "dummy", ColumnsWeaveChain.Number("self.Dexterity", "2", "1")));
                Assert.AreEqual("{\"terms\":[[\"self.Dexterity\",\"2\"]],\"add\":\"1\"}", ColumnsWeaveChain.SourceOf(Disk(), heat, "dummy"));
                Assert.AreEqual(WithoutParams(Pack()), WithoutParams(Disk()), "only timelines.params changes");
                Assert.IsTrue(TlProjectSettings.instance.TryParamType(heat, out var type) && type == global::Tl.ParamType.Int);
                Assert.AreEqual(heat, ChainedParam());

                UnityEditor.Undo.PerformUndo();
                Assert.IsNull(ColumnsWeaveChain.SourceOf(Disk(), heat, "dummy"), "undo rewrites the pack file");
                Assert.IsFalse(TlProjectSettings.instance.TryParamType(heat, out _), "the same undo removes the param");
                Assert.AreEqual(string.Empty, ChainedParam(), "the same undo unchains the clip");

                UnityEditor.Undo.PerformRedo();
                Assert.IsNotNull(ColumnsWeaveChain.SourceOf(Disk(), heat, "dummy"));
                Assert.IsTrue(TlProjectSettings.instance.TryParamType(heat, out _));
                Assert.AreEqual(heat, ChainedParam());

                Assert.IsNull(ColumnsWeaveChain.Edit(pack, heat, "dummy", ColumnsWeaveChain.Number("self.Dexterity", "3", "0")));
                Assert.AreEqual("{\"terms\":[[\"self.Dexterity\",\"3\"]]}", ColumnsWeaveChain.SourceOf(Disk(), heat, "dummy"));
                UnityEditor.Undo.PerformUndo();
                Assert.AreEqual("{\"terms\":[[\"self.Dexterity\",\"2\"]],\"add\":\"1\"}", ColumnsWeaveChain.SourceOf(Disk(), heat, "dummy"), "a template row edit is undone on its own");
            }
            finally
            {
                if (TlProjectSettings.instance.TryParamType(heat, out _))
                {
                    TlProjectSettings.instance.RemoveParam(heat);
                }

                UnityEditor.AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void G3_resolving_four_params_for_a_million_entities_on_four_workers_is_timed()
        {
            var whole = G3Measure(new[] { "2", "3", "4", "5" }, "1", new[] { ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Int }, true);
            var fractional = G3Measure(new[] { "0.5", "1.5", "2.5", "3.5" }, "0.25", new[] { ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Float }, false);
            Debug.Log("SVCOLUMNS G3 weave resolve, 1048576 entities x 4 params, Burst " + BurstCompiler.IsEnabled + ". Whole-number int rules: " + whole + " | fractional rules (3 int, 1 float): " + fractional + " (gate 0.5 ms; CI runner, not a quiet machine)");
        }

        unsafe string G3Measure(string[] coefficients, string add, ParamKind[] kindOf, bool withFloor)
        {
            var json = Pack();
            var names = new[] { "g3_a", "g3_b", "g3_c", "g3_d" };
            for (var p = 0; p < names.Length; p++)
            {
                json = ColumnsWeaveChain.WithSource(json, names[p], ColumnsWeaveChain.Every, ColumnsWeaveChain.Number("self.Dexterity", coefficients[p], add));
            }

            using var pack = PackJson.Read(json).Compile();
            const int count = 1 << 20;
            using var world = new ColumnWorld(pack, count);
            var template = pack.Template("dummy");
            for (var i = 0; i < count; i++)
            {
                world.Spawn(template);
            }

            var dexterity = pack.Lane("Dexterity");
            for (var slot = 0; slot < count; slot += count / 64)
            {
                world.Set(slot, dexterity, slot % 97);
            }

            var paramCount = pack.Params.Names.Count;
            var kinds = new ParamKind[paramCount];
            for (var p = 0; p < paramCount; p++)
            {
                kinds[p] = ParamKind.Int;
            }

            for (var q = 0; q < names.Length; q++)
            {
                kinds[pack.Params.IndexOf(names[q])] = kindOf[q];
            }

            using var resolver = new ParamResolver(pack, kinds, count);
            using var table = new global::Tl.ParamTable(paramCount, Math.Max(1, resolver.Stride), count);
            var templates = pack.TemplateNames.Count;
            var chunks = (count + Law.Rows - 1) / Law.Rows;
            var layoutOfTemplate = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc(templates * sizeof(int), 4, Unity.Collections.Allocator.Persistent);
            var seenAlive = (ulong*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc(chunks * sizeof(ulong), 8, Unity.Collections.Allocator.Persistent);
            var seenTemplate = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc(chunks * sizeof(int), 4, Unity.Collections.Allocator.Persistent);
            var workers = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount;
            string result;
            try
            {
                for (var t = 0; t < templates; t++)
                {
                    var slots = resolver.LayoutOf(t);
                    var paramOfSlot = new ushort[slots.Count];
                    for (var s = 0; s < slots.Count; s++)
                    {
                        paramOfSlot[s] = (ushort)slots[s];
                    }

                    layoutOfTemplate[t] = slots.Count == 0 ? 0 : table.AddLayout(paramOfSlot);
                }

                for (var c = 0; c < chunks; c++)
                {
                    seenAlive[c] = 0;
                    seenTemplate[c] = -2;
                }

                resolver.Bind(table.ValuesOf(0), resolver.Stride);
                var job = new ColumnsWeaveJob { Run = resolver.Run, View = world.View, Header = table.Rows.Header, LayoutOfTemplate = layoutOfTemplate, SeenAlive = seenAlive, SeenTemplate = seenTemplate, Chunks = chunks };
                Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = Math.Min(4, Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount);
                var warmed = System.Diagnostics.Stopwatch.StartNew();
                for (var warm = 0; warm < 10 || warmed.ElapsedMilliseconds < 3000; warm++)
                {
                    Unity.Jobs.IJobParallelForExtensions.Schedule(job, chunks, 16).Complete();
                }

                var run = resolver.Run;
                string Median(double[] times)
                {
                    Array.Sort(times);
                    return "median " + times[times.Length / 2].ToString("F3") + " ms, min " + times[0].ToString("F3") + " ms, p90 " + times[times.Length * 9 / 10].ToString("F3") + " ms";
                }

                string Timed(int everyNth)
                {
                    var times = new double[60];
                    for (var at = 0; at < times.Length; at++)
                    {
                        for (var c = 0; everyNth > 0 && c < chunks; c += everyNth)
                        {
                            run.Snapshots[(long)c * run.Tables->SnapshotInts] = 0;
                        }

                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        Unity.Jobs.IJobParallelForExtensions.Schedule(job, chunks, 16).Complete();
                        times[at] = clock.Elapsed.TotalMilliseconds;
                    }

                    return Median(times);
                }

                var unchanged = Timed(0);
                var changed = Timed(1);
                var tenth = Timed(10);
                var floor = "not timed";
                var compute = "not timed";
                var place = "not timed";
                if (withFloor)
                {
                    string TimeJob(Func<Unity.Jobs.JobHandle> schedule)
                    {
                        var warmed = System.Diagnostics.Stopwatch.StartNew();
                        for (var warm = 0; warm < 10 || warmed.ElapsedMilliseconds < 3000; warm++)
                        {
                            schedule().Complete();
                        }

                        var samples = new double[60];
                        for (var at = 0; at < samples.Length; at++)
                        {
                            var clock = System.Diagnostics.Stopwatch.StartNew();
                            schedule().Complete();
                            samples[at] = clock.Elapsed.TotalMilliseconds;
                        }

                        return Median(samples);
                    }

                    var source = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc((long)count * 4, 64, Unity.Collections.Allocator.Persistent);
                    var kept = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc((long)count * 4, 64, Unity.Collections.Allocator.Persistent);
                    var written = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc((long)count * names.Length * 4, 64, Unity.Collections.Allocator.Persistent);
                    var staged = (int*)Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Malloc((long)count * names.Length * 4, 64, Unity.Collections.Allocator.Persistent);
                    try
                    {
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemClear(source, (long)count * 4);
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemClear(kept, (long)count * 4);
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemClear(staged, (long)count * names.Length * 4);
                        var bytes = new G3FloorJob { Source = source, Kept = kept, Written = written, Params = names.Length };
                        floor = TimeJob(() => Unity.Jobs.IJobParallelForExtensions.Schedule(bytes, chunks, 16));
                        var math = new G3ComputeJob { Source = source, Staged = staged };
                        compute = TimeJob(() => Unity.Jobs.IJobParallelForExtensions.Schedule(math, chunks, 16));
                        var rows = new G3PlaceJob { Staged = staged, Written = written };
                        place = TimeJob(() => Unity.Jobs.IJobParallelForExtensions.Schedule(rows, chunks, 16));
                    }
                    finally
                    {
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(source, Unity.Collections.Allocator.Persistent);
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(kept, Unity.Collections.Allocator.Persistent);
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(written, Unity.Collections.Allocator.Persistent);
                        Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(staged, Unity.Collections.Allocator.Persistent);
                    }
                }

                result = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount + " workers: every chunk changed " + changed + "; a tenth of chunks changed " + tenth + "; unchanged " + unchanged + "; memory floor (the bytes an all-changed resolve moves, no math) " + floor + "; parts of a whole-number resolve on their own: int32 math for 4 params into a contiguous buffer " + compute + ", row-major write of 4 params " + place;
                var layout = resolver.LayoutOf(template);
                int SlotOf(string param)
                {
                    for (var s = 0; s < layout.Count; s++)
                    {
                        if (layout[s] == pack.Params.IndexOf(param))
                        {
                            return s;
                        }
                    }

                    return -1;
                }

                for (var slot = 0; slot < count; slot += count / 64)
                {
                    var values = table.ValuesOf(slot);
                    for (var p = 0; p < names.Length; p++)
                    {
                        var exact = Micros(coefficients[p]) * (slot % 97) + Micros(add);
                        Assert.AreEqual(kindOf[p] == ParamKind.Float ? ParamKernel.FloatBits(exact) : ParamKernel.IntOf(exact), values[SlotOf(names[p])], names[p] + " at slot " + slot);
                    }
                }
            }
            finally
            {
                Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = workers;
                Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(layoutOfTemplate, Unity.Collections.Allocator.Persistent);
                Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(seenAlive, Unity.Collections.Allocator.Persistent);
                Unity.Collections.LowLevel.Unsafe.UnsafeUtility.Free(seenTemplate, Unity.Collections.Allocator.Persistent);
            }

            return result;
        }

        static long Micros(string text) => (long)(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture) * 1000000m);

        [Test]
        public void Scrubbing_a_chained_clip_previews_the_units_authored_lanes()
        {
            var objects = Objects(Pack(), ("quick", 7));
            var director = objects[1].GetComponent<PlayableDirector>();
            director.playOnAwake = true;
            int Burned()
            {
                var total = 0;
                Assert.IsTrue(TlPreview.Record(director, (entities, entity, tick) => total = entities.GetComponentData<FireOut>(entity).Value), "the preview did not play the burn timeline");
                return total;
            }

            var host = TlPreview.PreviewParams;
            try
            {
                Assert.IsNotNull(host, "sv registers the scrub preview hook when the editor loads");
                var woven = Burned();
                TlPreview.PreviewParams = null;
                TlPreview.Clear();
                var baked = Burned();
                Assert.Greater(woven, 0);
                Assert.AreEqual(baked * 7, woven * BakedAmount, "the preview burns by the unit's Dexterity 7, not the baked " + BakedAmount);
            }
            finally
            {
                TlPreview.PreviewParams = host;
                TlPreview.Clear();
            }
        }

        [Test]
        public void A_fire_clip_chained_to_burn_hits_each_unit_by_its_own_Dexterity_and_follows_a_change()
        {
            using var baked = new Baked(Objects(Pack(), ("slow", 3), ("quick", 7)));
            var world = WeaveWorld();
            try
            {
                var manager = world.EntityManager;
                manager.MoveEntitiesFrom(baked.World.EntityManager);
                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                var slow = Named(manager, "slow");
                var quick = Named(manager, "quick");
                var burn = Find(manager, slow, "burn");
                Assert.AreNotEqual(0, burn, "the baked director has no burn timeline");
                Step(world, 6);

                using (var libraries = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineLibrary>()))
                {
                    var kinds = libraries.GetSingleton<TimelineLibrary>().Kinds;
                    Assert.AreEqual(0, kinds.ParamOf(Param), "the clip's chain did not bake a burn param into the library");
                    Assert.AreEqual(global::Tl.ParamType.Int, kinds.ParamTypeOf(0));
                }

                using (var weaves = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>()))
                {
                    Assert.AreEqual(1, weaves.CalculateEntityCount(), "the weave system did not publish sv params to tl");
                }

                foreach (var unit in new[] { slow, quick })
                {
                    Assert.IsTrue(manager.HasComponent<TimelineParamRow>(unit), "the weave system did not give the unit its param row");
                    Assert.AreEqual(manager.GetComponentData<ColumnsSlot>(unit).Value, manager.GetComponentData<TimelineParamRow>(unit).Value, "the param row is not the unit's sv slot");
                    Assert.AreEqual(100, Lane(manager, unit, "Health"));
                }

                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(slow), burn);
                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(quick), burn);
                Step(world, BurnTicks + 6);
                Assert.AreEqual(100 - BurnTicks * 3, Lane(manager, slow, "Health"), "Dexterity 3 should burn 3 a tick, not the baked " + BakedAmount);
                Assert.AreEqual(100 - BurnTicks * 7, Lane(manager, quick, "Health"), "Dexterity 7 should burn 7 a tick");

                var host = Host(manager);
                host.World.Set(manager.GetComponentData<ColumnsSlot>(slow).Value, host.World.Pack.Lane("Dexterity"), 10);
                Step(world, 3);
                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(slow), burn);
                Step(world, BurnTicks + 6);
                Assert.AreEqual(100 - BurnTicks * 3 - BurnTicks * 10, Lane(manager, slow, "Health"), "after Dexterity became 10 the next burn should hit 10 a tick");
                Assert.AreEqual(100 - BurnTicks * 7, Lane(manager, quick, "Health"), "the other unit is untouched");
                var live = ColumnsWeaveGuide.Live(Param);
                StringAssert.Contains(": burn = 10 <- 0 + 1 x Dexterity 10", live, "the clip Inspector's live line for the slow unit");
                StringAssert.Contains(": burn = 7 <- 0 + 1 x Dexterity 7", live);
                Assert.IsNull(ColumnsWeaveGuide.Live("missing"));
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                world.Dispose();
            }
        }

        sealed class Baked : IDisposable
        {
            public readonly World World;
            readonly BlobAssetStore blobs;

            public Baked(GameObject[] roots)
            {
                var hybrid = typeof(Baker<>).Assembly;
                var utility = hybrid.GetType("Unity.Entities.BakingUtility", true)!;
                var flags = Enum.Parse(utility.GetNestedType("BakingFlags", BindingFlags.Public | BindingFlags.NonPublic)!, "AssignName");
                World = new World("sv columns weave baking");
                blobs = new BlobAssetStore(128);
                var settings = Activator.CreateInstance(hybrid.GetType("Unity.Entities.BakingSettings", true)!, flags, blobs);
                utility.GetMethod("BakeGameObjects", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { World, roots, settings! });
            }

            public void Dispose()
            {
                World.Dispose();
                blobs.Dispose();
            }
        }
    }

    public sealed class ColumnsWeaveLifecycleTests
    {
        const string Pack = @"{
            ""lanes"":[{""name"":""Dexterity"",""default"":7}],
            ""channels"":[""Fire""],
            ""templates"":[{""name"":""unit""}],
            ""timelines"":{""params"":{""burn"":{""*"":{""terms"":[[""self.Dexterity"",""1""]]}}}}
        }";

        [TestCase(false)]
        [TestCase(true)]
        public void Destroying_the_publication_still_releases_the_weave(bool updateBeforeDisposing)
        {
            var released = DestroyWeavePublication(updateBeforeDisposing);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.IsFalse(released.IsAlive, "the old weave GCHandle still owns its target");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static unsafe WeakReference DestroyWeavePublication(bool updateBeforeDisposing)
        {
            var key = global::Tl.TlText.Of("burn").Value;
            var type = (byte)global::Tl.ParamType.Int;
            using var blob = ColumnsPacks.Create(Pack);
            ColumnsWeave weave;
            using (var world = new World("sv lost weave publication"))
            {
                var manager = world.EntityManager;
                var step = world.CreateSystem<ColumnsFixedStepSystem>();
                var system = world.CreateSystem<ColumnsWeaveSystem>();
                var library = manager.CreateEntity(typeof(TimelineLibrary));
                manager.SetComponentData(library, new TimelineLibrary
                {
                    Generation = 1,
                    Kinds = new KindIndex { Stamp = 1, ParamCount = 1, ParamKeys = &key, ParamTypes = &type },
                });
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
                step.Update(world.Unmanaged);
                system.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                using var publications = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWeaveHandle>());
                var published = publications.GetSingletonEntity();
                var handle = manager.GetComponentData<ColumnsWeaveHandle>(published);
                weave = (ColumnsWeave)GCHandle.FromIntPtr(handle.Value).Target!;
                Assert.IsTrue(weave.Rows.Header != null);
                manager.DestroyEntity(published);
                if (updateBeforeDisposing)
                {
                    system.Update(world.Unmanaged);
                    Assert.AreNotEqual(published, publications.GetSingletonEntity());
                    Assert.IsTrue(weave.Rows.Header == null);
                }
            }

            Assert.IsTrue(weave.Rows.Header == null);
            return new WeakReference(weave);
        }

        [Test]
        public unsafe void A_replacement_host_rebuilds_param_rows_without_a_tl_library_reload()
        {
            var key = global::Tl.TlText.Of("burn").Value;
            var type = (byte)global::Tl.ParamType.Int;
            using var before = ColumnsPacks.Create(Pack);
            using var after = ColumnsPacks.Create(Pack.Replace(@"""1""", @"""2"""));
            using var world = new World("sv weave host replacement");
            var manager = world.EntityManager;
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var weave = world.CreateSystem<ColumnsWeaveSystem>();
            var library = manager.CreateEntity(typeof(TimelineLibrary));
            manager.SetComponentData(library, new TimelineLibrary
            {
                Generation = 1,
                Kinds = new KindIndex { Stamp = 1, ParamCount = 1, ParamKeys = &key, ParamTypes = &type },
            });
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            var settings = new ColumnsWorldConfig { Pack = before, Capacity = 64 };
            manager.SetComponentData(config, settings);
            var first = manager.CreateEntity(typeof(ColumnsTemplate));
            var survivor = manager.CreateEntity(typeof(ColumnsTemplate));
            if (first.CompareTo(survivor) > 0)
            {
                (first, survivor) = (survivor, first);
            }

            manager.AddBuffer<global::Tl.Unity.Playback>(survivor);
            var unrelated = manager.CreateEntity(typeof(TimelineParamRow));
            manager.SetComponentData(unrelated, new TimelineParamRow { Value = 23 });
            using var published = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());

            void Update()
            {
                step.Update(world.Unmanaged);
                weave.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
            }

            Update();
            var oldTableEntity = published.GetSingletonEntity();
            CheckRow(1, 64, 7);

            manager.DestroyEntity(first);
            settings.Pack = after;
            settings.Capacity = 128;
            manager.SetComponentData(config, settings);
            Update();

            Assert.AreNotEqual(oldTableEntity, published.GetSingletonEntity());
            Assert.AreEqual(1u, manager.GetComponentData<TimelineLibrary>(library).Generation);
            CheckRow(0, 128, 14);

            manager.DestroyEntity(config);
            Update();
            Assert.IsTrue(published.IsEmpty);
            Assert.IsFalse(manager.HasComponent<TimelineParamRow>(survivor));
            Assert.AreEqual(23, manager.GetComponentData<TimelineParamRow>(unrelated).Value);

            void CheckRow(int expectedSlot, int capacity, int amount)
            {
                var slot = manager.GetComponentData<ColumnsSlot>(survivor).Value;
                Assert.AreEqual(expectedSlot, slot);
                var row = manager.GetComponentData<TimelineParamRow>(survivor).Value;
                Assert.AreEqual(slot, row);
                var header = published.GetSingleton<TimelineParams>().Rows.Header;
                Assert.AreEqual(capacity, header->Count);
                Assert.AreNotEqual(0, header->Layouts[row]);
                Assert.AreEqual(amount, header->Values[row * header->Stride]);
            }
        }
    }

    public sealed class ColumnsWeaveAnchorsTests
    {
        const string Reader = @"{
            ""lanes"":[{""name"":""Hand"",""default"":1},{""name"":""Bag"",""default"":1}],
            ""channels"":[""Fire""],
            ""templates"":[{""name"":""player""}],
            ""timelines"":{
                ""anchors"":{""hand"":{""lane"":""Hand"",""pack"":""gear""},""bag"":{""lane"":""Bag"",""pack"":""bags""}},
                ""params"":{""burn"":{""*"":{""terms"":[[""hand.Weight"",""-2""],[""bag.Count"",""1""]],""add"":""1"",""clamp"":[""-1000"",""1000""]}}}
            }
        }";

        const string Gear = @"{ ""lanes"":[{""name"":""Weight"",""default"":3}],""channels"":[""Add""],""templates"":[{""name"":""item""}] }";
        const string Bags = @"{ ""lanes"":[{""name"":""Count"",""default"":7}],""channels"":[""Add""],""templates"":[{""name"":""pouch""}] }";

        [Test]
        public void Chain_uses_each_named_pack_for_choices_and_rechecks_the_external_lane_before_writing()
        {
            var items = new List<Object>();
            ColumnsWorldAuthoring Add(string name, string json)
            {
                var owner = new GameObject(name + " schema");
                items.Add(owner);
                var asset = new TextAsset(json) { name = name };
                items.Add(asset);
                var world = owner.AddComponent<ColumnsWorldAuthoring>();
                world.Pack = asset;
                return world;
            }

            try
            {
                using var pack = PackJson.Read(Reader).Compile();
                var bags = Add("bags", Bags);
                StringAssert.Contains("gear", ColumnsWeaveChain.Problem(Reader, "burn", global::Tl.ParamType.Int) ?? "accepted");
                var gear = Add("gear", Gear);
                Assert.IsNull(ColumnsWeaveChain.Problem(Reader, "burn", global::Tl.ParamType.Int));
                var choices = ColumnsWeaveChain.Lanes(pack);
                CollectionAssert.Contains(choices, "hand.Weight");
                CollectionAssert.Contains(choices, "bag.Count");
                CollectionAssert.Contains(choices, "self.Hand");
                CollectionAssert.DoesNotContain(choices, "bag.Weight");
                CollectionAssert.DoesNotContain(choices, "hand.Bag");
                var changed = ColumnsWeaveChain.WithSource(Reader, "burn", "*", ColumnsWeaveChain.Number("bag.Count", "2", "0"));
                Assert.IsNull(ColumnsWeaveChain.Problem(changed, "burn", global::Tl.ParamType.Int));
                var wrong = ColumnsWeaveChain.WithSource(Reader, "burn", "*", ColumnsWeaveChain.Number("hand.Count", "2", "0"));
                StringAssert.Contains("Count", ColumnsWeaveChain.Problem(wrong, "burn", global::Tl.ParamType.Int) ?? "accepted");
                var duplicate = Add("gear", Bags);
                StringAssert.Contains("gear", ColumnsWeaveChain.Problem(Reader, "burn", global::Tl.ParamType.Int) ?? "accepted");
                duplicate.Pack = gear.Pack;
                Assert.IsNull(ColumnsWeaveChain.Problem(Reader, "burn", global::Tl.ParamType.Int));
                bags.Pack = null;
                StringAssert.Contains("bags", ColumnsWeaveChain.Problem(changed, "burn", global::Tl.ParamType.Int) ?? "accepted");
            }
            finally
            {
                foreach (var item in items) Object.DestroyImmediate(item);
            }
        }

        [Test]
        public unsafe void Missing_reordered_disposed_and_rebound_worlds_follow_the_external_schema()
        {
            var key = global::Tl.TlText.Of("burn").Value;
            var type = (byte)global::Tl.ParamType.Int;
            using var pack = ColumnsPacks.Create(Reader);
            using var gearPack = PackJson.Read(Gear).Compile();
            using var bagPack = PackJson.Read(Bags).Compile();
            using var replacementPack = PackJson.Read(Bags.Replace(@"""lanes"":[", @"""lanes"":[{""name"":""Other"",""default"":55},")).Compile();
            using var gear = new ColumnsBurstHost(gearPack, 64);
            using var bags = new ColumnsBurstHost(bagPack, 64);
            using var replacement = new ColumnsBurstHost(replacementPack, 128);
            using var world = new World("Reading two packs");
            var manager = world.EntityManager;
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var weave = world.CreateSystem<ColumnsWeaveSystem>();
            var library = manager.CreateEntity(typeof(TimelineLibrary));
            manager.SetComponentData(library, new TimelineLibrary
            {
                Generation = 1,
                Kinds = new KindIndex { Stamp = 1, ParamCount = 1, ParamKeys = &key, ParamTypes = &type }
            });
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = pack, Capacity = 128 });
            var player = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.AddBuffer<global::Tl.Unity.Playback>(player);
            using var published = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            step.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            var hero = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
            hero.Complete();
            var slot = manager.GetComponentData<ColumnsSlot>(player).Value;
            var target = bags.World.Spawn(0);
            gear.World.Spawn(0);
            replacement.World.Spawn(0);
            var foreign = new World("another consumer in the same process");
            foreign.CreateSystem<ColumnsWeaveSystem>();
            using var foreignLease = ColumnsWeaveSystem.BindAnchor(foreign, "gear", replacement);
            foreign.Dispose();
            Assert.Throws<ArgumentException>(() => ColumnsWeaveSystem.BindAnchor(foreign, "gear", gear));
            using var bagLease = ColumnsWeaveSystem.BindAnchor(world, "bags", bags);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("sv weave: .*gear.*not given"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("sv weave: .*Weight.*gear"));
            Update();
            Missing();
            using var gearLease = ColumnsWeaveSystem.BindAnchor(world, "gear", gear);
            foreignLease.Dispose();
            Assert.Throws<InvalidOperationException>(() => ColumnsWeaveSystem.BindAnchor(world, "gear", replacement));
            Update();
            Check(bags, 2);
            var first = published.GetSingletonEntity();
            bags.World.Set(target, bagPack.Lane("Count"), 19);
            bags.Schedule();
            Update();
            Assert.IsFalse(bags.Running);
            Check(bags, 14);
            hero.World.Set(slot, hero.World.Pack.Lane("Bag"), 0);
            Update();
            Check(bags, -5);
            hero.World.Set(slot, hero.World.Pack.Lane("Bag"), target + 1);
            bags.World.Despawn(target);
            Update();
            Check(bags, -5);
            bagLease.Dispose();
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("sv weave: .*bags.*not given"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("sv weave: .*Count.*bags"));
            Update();
            Missing();
            Update();
            Missing();
            using var newLease = ColumnsWeaveSystem.BindAnchor(world, "bags", replacement);
            replacement.World.Set(0, replacementPack.Lane("Count"), 31);
            bagLease.Dispose();
            Update();
            Assert.AreNotEqual(first, published.GetSingletonEntity());
            Check(replacement, 26);
            replacement.Dispose();
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "sv weave: an anchor world was disposed. Remove its binding and bind a live host.");
            Update();
            Missing();
            newLease.Dispose();
            Assert.Throws<ObjectDisposedException>(() => ColumnsWeaveSystem.BindAnchor(world, "bags", replacement));
            using var last = ColumnsWeaveSystem.BindAnchor(world, "bags", bags);
            Update();
            Check(bags, -5);

            void Update()
            {
                weave.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
            }

            void Missing()
            {
                Assert.IsTrue(published.IsEmpty);
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(player));
            }

            void Check(ColumnsBurstHost bag, int expected)
            {
                var packs = new Dictionary<string, CompiledPack> { ["bags"] = bag.World.Pack, ["gear"] = gearPack };
                var views = new Dictionary<string, ColumnView> { ["bags"] = bag.View, ["gear"] = gear.View };
                var reference = new ReferenceParams(hero.World.Pack, new[] { ParamKind.Int }, packs);
                var row = manager.GetComponentData<TimelineParamRow>(player).Value;
                var rows = published.GetSingleton<TimelineParams>().Rows.Header;
                Assert.AreEqual(slot, row);
                Assert.AreEqual(expected, reference.Value(hero.View, views, slot, 0));
                Assert.AreEqual(expected, rows->Values[row * rows->Stride]);
                var handle = manager.GetComponentData<ColumnsWeaveHandle>(published.GetSingletonEntity());
                var current = (ColumnsWeave)GCHandle.FromIntPtr(handle.Value).Target!;
                CollectionAssert.AreEquivalent(new[] { "gear", "bags" }, current.Resolver.ViewPacks);
                StringAssert.Contains(reference.Explain(hero.View, views, slot, 0), current.Explain(hero.View, "burn", 1));
            }
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    unsafe struct G3FloorJob : Unity.Jobs.IJobParallelFor
    {
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Source;
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Kept;
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Written;
        public int Params;

        public void Execute(int chunk)
        {
            var first = (long)chunk * Law.Rows;
            var source = Source + first;
            var kept = Kept + first;
            var written = Written + first * Params;
            var differ = 0;
            for (var row = 0; row < Law.Rows; row++)
            {
                differ |= source[row] ^ kept[row];
                kept[row] = source[row];
            }

            for (var row = 0; row < Law.Rows; row++)
            {
                var value = source[row] + differ;
                for (var p = 0; p < Params; p++)
                {
                    written[row * Params + p] = value;
                }
            }
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    unsafe struct G3ComputeJob : Unity.Jobs.IJobParallelFor
    {
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Source;
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Staged;

        public void Execute(int chunk)
        {
            var source = Source + (long)chunk * Law.Rows;
            var staged = Staged + (long)chunk * 4 * Law.Rows;
            for (var p = 0; p < 4; p++)
            {
                var times = p + 2;
                var into = staged + p * Law.Rows;
                for (var row = 0; row < Law.Rows; row++)
                {
                    var sum = 1 + source[row] * times;
                    into[row] = sum > int.MaxValue - 1 ? int.MaxValue - 1 : sum < int.MinValue + 1 ? int.MinValue + 1 : sum;
                }
            }
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    unsafe struct G3PlaceJob : Unity.Jobs.IJobParallelFor
    {
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Staged;
        [Unity.Collections.LowLevel.Unsafe.NativeDisableUnsafePtrRestriction] public int* Written;

        public void Execute(int chunk)
        {
            var staged = Staged + (long)chunk * 4 * Law.Rows;
            var written = Written + (long)chunk * Law.Rows * 4;
            for (var row = 0; row < Law.Rows; row++)
            {
                var into = written + row * 4;
                into[0] = staged[row];
                into[1] = staged[Law.Rows + row];
                into[2] = staged[2 * Law.Rows + row];
                into[3] = staged[3 * Law.Rows + row];
            }
        }
    }
}
