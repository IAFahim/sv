#nullable enable
using System;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Sv.Columns.Entities.Tests
{
    public sealed class ColumnsJsonExportTests
    {
        static string Arena => Path.GetFullPath(Path.Combine(PackageInfo.FindForAssembly(typeof(ColumnsJsonExportTests).Assembly)!.resolvedPath,
            "..", "..", "samples", "Sv.Export", "Arena"));

        string directory = null!;
        Scene scene;
        ColumnsWorldAuthoring world = null!;
        ColumnsEntityAuthoring player = null!;
        TextAsset pack = null!;
        Object[] previous = Array.Empty<Object>();

        [SetUp]
        public void SetUp()
        {
            previous = Selection.objects;
            scene = EditorSceneManager.NewPreviewScene();
            directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            world = Add<ColumnsWorldAuthoring>("Arena");
            pack = new TextAsset(File.ReadAllText(Path.Combine(Arena, "pack.json")));
            world.Pack = pack;
            world.Capacity = 64;
            player = Add<ColumnsEntityAuthoring>("Player");
            player.World = world;
            player.Template = "Hero";
            player.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Health", Value = 80 } };
            var ally = Add<ColumnsEntityAuthoring>("Ally");
            ally.World = world;
            ally.Template = "Hero";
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
            Selection.objects = previous;
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(pack);
            Directory.Delete(directory, true);
        }

        [Test]
        public void SelectedWorldWritesThePortableFixtureAndRefusesToOverwrite()
        {
            Selection.activeGameObject = world.gameObject;
            Assert.IsTrue(ColumnsJsonExport.CanExport);
            ColumnsJsonExport.Write(directory);
            foreach (var file in new[] { "pack.json", "initial.json" })
            {
                using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Arena, file)));
                var actual = File.ReadAllText(Path.Combine(directory, file));
                Assert.That(actual.Replace("\r\n", "\n").TrimEnd(), Is.EqualTo(
                    JsonSerializer.Serialize(expected.RootElement, new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n")), file);
            }

            Assert.Throws<IOException>(() => ColumnsJsonExport.Write(directory));
            Selection.activeGameObject = player.gameObject;
            Assert.IsFalse(ColumnsJsonExport.CanExport);
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory));
        }

        [Test]
        public void InvalidReferencesAndDuplicateOverridesWriteNothing()
        {
            player.Template = "missing";
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            player.Template = "Hero";
            player.Lanes = new[] { player.Lanes[0], player.Lanes[0] };
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            player.Lanes[1].Lane = "missing";
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            player.Lanes = Array.Empty<ColumnsEntityAuthoring.LaneOverride>();
            player.name = "Ally";
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            player.name = "Player";
            player.World = null;
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty);
        }

        [Test]
        public void UnsupportedGlueAndCapacityAreNotSilentlyDropped()
        {
            player.Hud = true;
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            player.Hud = false;
            player.Template = "poisoned";
            Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            var timelines = new TextAsset(pack.text.Insert(pack.text.IndexOf('{') + 1, "\"timelines\":{},"));
            try
            {
                world.Pack = timelines;
                Assert.Throws<InvalidOperationException>(() => ColumnsJsonExport.Write(directory, world));
            }
            finally
            {
                Object.DestroyImmediate(timelines);
            }

            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty);
        }
    }
}
