#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Sv.Unity;
using Sv.Unity.Authoring;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hello
{
    public static class HelloSvBuilder
    {
        [MenuItem("sv/Samples/Build Hello sv")]
        public static void BuildAndOpen()
        {
            var builders = AssetDatabase.FindAssets("HelloSvBuilder t:MonoScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => Path.GetFileName(path) == nameof(HelloSvBuilder) + ".cs")
                .ToArray();
            if (builders.Length != 1)
                throw new InvalidOperationException("Import one copy of the Hello sv sample before building its scene.");

            var folder = Path.GetDirectoryName(builders[0])!.Replace('\\', '/');
            var path = folder + "/Hello sv.unity";
            if (SceneManager.GetActiveScene().path == path)
                return;
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
            {
                EditorSceneManager.OpenScene(path);
                return;
            }
            if (File.Exists(path))
                throw new IOException("An unreadable Hello sv scene already exists at " + path);

            var objectsPath = folder + "/Hello sv Objects.unity";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(objectsPath) == null)
            {
                if (File.Exists(objectsPath))
                    throw new IOException("An unreadable Hello sv SubScene already exists at " + objectsPath);
                var objects = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var world = new GameObject("Hello sv World").AddComponent<SvWorldAuthoring>();
                world.Pack = "Hello.Sv";
                world.Clock = SvClock.RenderFrame;
                AddSlot(world, "Hero", "hero");
                AddSlot(world, "Knight", "knight");
                AddSlot(world, "Goblin", "goblin");
                AddSlot(world, "Dragon", "dragon");
                if (!EditorSceneManager.SaveScene(objects, objectsPath))
                    throw new IOException("Could not save " + objectsPath);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(18, 23, 34, 255);
            new GameObject("Hello sv").AddComponent<HelloSv>().UseBakedWorld = true;
            var subScene = new GameObject("Hello sv Objects").AddComponent<SubScene>();
            subScene.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(objectsPath);
            subScene.AutoLoadScene = true;
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new IOException("Could not save " + path);
        }

        static void AddSlot(SvWorldAuthoring world, string name, string template)
        {
            var slot = new GameObject(name).AddComponent<SvSlotAuthoring>();
            slot.World = world;
            slot.Template = template;
        }
    }
}
#endif
