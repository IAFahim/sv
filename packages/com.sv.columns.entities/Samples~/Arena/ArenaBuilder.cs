#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sv.Columns.Entities.Samples.Arena
{
    public static class ArenaBuilder
    {
        [MenuItem("sv/Samples/Build Arena")]
        public static void Build()
        {
            var script = AssetDatabase.FindAssets("ArenaBuilder t:MonoScript")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Single(path => path.StartsWith("Assets/", StringComparison.Ordinal) &&
                                AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass() == typeof(ArenaBuilder));
            var folder = Path.GetDirectoryName(script)!.Replace('\\', '/');
            var gamePath = folder + "/Arena.unity";
            var subScenePath = folder + "/Arena Fighters.unity";
            var fighters = AssetDatabase.LoadAssetAtPath<SceneAsset>(subScenePath);
            if (fighters == null)
            {
                var pack = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "/arena.json");
                if (pack == null) throw new InvalidOperationException("Arena needs the imported arena.json beside its builder.");
                CreateScene(subScenePath, () => CreateFighters(pack));
                fighters = AssetDatabase.LoadAssetAtPath<SceneAsset>(subScenePath);
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(gamePath) == null)
            {
                CreateScene(gamePath, () =>
                {
                    var camera = new GameObject("Arena Camera").AddComponent<Camera>();
                    camera.tag = "MainCamera";
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = new Color32(9, 16, 28, 255);
                    camera.orthographic = true;

                    var subScene = new GameObject("Arena Fighters").AddComponent<SubScene>();
                    subScene.SceneAsset = fighters;
                    subScene.AutoLoadScene = true;

                    var display = new GameObject("Arena Display").AddComponent<ArenaView>();
                    display.Fighters = subScene;
                });
            }
        }

        static void CreateFighters(TextAsset pack)
        {
            var world = new GameObject("Arena Rules").AddComponent<ColumnsWorldAuthoring>();
            world.Pack = pack;
            world.Capacity = 64;

            var target = new GameObject("Training Dummy");
            AddUnit(target, world);
            target.AddComponent<ArenaHealthAuthoring>().World = world;

            var attacker = new GameObject("Fire Caster");
            AddUnit(attacker, world);
            var attack = attacker.AddComponent<ArenaAttackAuthoring>();
            attack.World = world;
            attack.Target = target;
            attack.FirstHitDelay = 0.55f;
            attack.HitInterval = 0.17f;
        }

        static void AddUnit(GameObject unit, ColumnsWorldAuthoring world)
        {
            var binding = unit.AddComponent<ColumnsEntityAuthoring>();
            binding.World = world;
            binding.Template = "dummy";
        }

        static void CreateScene(string path, Action populate)
        {
            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                populate();
                if (!EditorSceneManager.SaveScene(scene, path))
                    throw new InvalidOperationException("Could not save " + path);
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
#endif
