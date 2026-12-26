#nullable enable
using System;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Sv.Unity.Authoring;
using Sv.Unity.Editor;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sv.Unity.Tests
{
    public sealed class SvJsonExportTests
    {
        static string Hello => Path.GetFullPath(Path.Combine(PackageInfo.FindForAssembly(typeof(SvJsonExportTests).Assembly)!.resolvedPath,
            "..", "..", "samples", "Sv.Export", "Hello"));

        Scene scene;
        string directory = null!;
        SvWorldAuthoring world = null!;
        SvSlotAuthoring player = null!;
        SvPackAuthoring pack = null!;

        [SetUp]
        public void SetUp()
        {
            directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            scene = EditorSceneManager.NewPreviewScene();
            world = Add<SvWorldAuthoring>("Game");
            world.Capacity = 128;
            world.Pack = "Hello.Sv";
            player = Add<SvSlotAuthoring>("Player");
            player.World = world;
            player.Template = "hero";
            var ally = Add<SvSlotAuthoring>("Ally");
            ally.World = world;
            ally.Template = "hero";
            pack = new SvPackAuthoring(Hello);
        }

        T Add<T>(string name) where T : Component
        {
            var gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            return gameObject.AddComponent<T>();
        }

        [TearDown]
        public void TearDown()
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Directory.Delete(directory, true);
        }

        [Test]
        public void WorldMatchesTheScenarioRunByThePortableHost()
        {
            SvJsonExport.Write(directory, pack, world, world.Pack);
            foreach (var file in SvPackAuthoring.FileNames)
            {
                JsonAssert(file);
            }

            JsonAssert("initial.scenario.json");
            Assert.Throws<IOException>(() => SvJsonExport.Write(directory, pack));
            JsonAssert("initial.scenario.json");
        }

        void JsonAssert(string file)
        {
            using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Hello, file)));
            var actual = File.ReadAllText(Path.Combine(directory, file));
            Assert.That(actual.Replace("\r\n", "\n").TrimEnd(), Is.EqualTo(
                JsonSerializer.Serialize(expected.RootElement, new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n")), file);
        }

        [Test]
        public void PackOnlyUsesCurrentWindowTextWithoutSavingTheSource()
        {
            pack.AddValue("Armor", "intrinsic", "12");
            SvJsonExport.Write(directory, pack);
            var copy = new SvPackAuthoring(directory);
            Assert.That(copy.Validate().Value, Is.Not.Null);
            StringAssert.Contains("Armor", copy.Values);
            Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(4));
        }

        [Test]
        public void TimelineChannelsRequireTheTimelineHost()
        {
            pack.Values = pack.Values.Replace("\"name\": \"Physical\"", "\"name\": \"Physical\", \"timeline\": true");
            StringAssert.Contains("\"timeline\": true", pack.Values);
            var error = Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack));
            StringAssert.Contains("tl", error!.Message);
            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty);
        }

        [Test]
        public void InvalidSceneAndPackDoNotPublishFiles()
        {
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack, world, "Other.Sv"));
            player.Template = "missing";
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack, world, world.Pack));
            player.Template = "";
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack, world, world.Pack));
            player.Template = "knight";
            world.Capacity = 64;
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack, world, world.Pack));
            world.Capacity = 128;
            player.name = "Ally";
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack, world, world.Pack));
            pack.Rules = "{}";
            Assert.Throws<InvalidOperationException>(() => SvJsonExport.Write(directory, pack));
            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty);
        }
    }
}
