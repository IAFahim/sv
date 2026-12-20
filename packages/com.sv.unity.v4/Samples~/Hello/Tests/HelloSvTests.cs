using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Hello
{
    public sealed class HelloSvTests
    {
        static readonly string[] Expected =
        {
            "frame 1: hero health 25, knight health 85 shield 0, hero low health True, digest D0391ABCE50C62DB",
            "frame 2: hero health 75, knight health 85 shield 0, hero low health False, digest 9078B3C66F1DD3FE",
        };

        [Test]
        public void The_sample_prints_the_same_numbers_and_digests_as_the_dotnet_host() =>
            Assert.That(HelloSv.Run(), Is.EqualTo(Expected));

        [Test]
        public void Running_twice_restarts_health_shield_and_the_digest()
        {
            var first = HelloSv.Run();
            var replay = HelloSv.Run();

            Assert.That(replay, Is.EqualTo(first));
        }
    }

    public sealed class HelloSvSceneTests
    {
        const string Started = "Hello.HelloSvSceneTests.Started";
        const string CreatedMain = "Hello.HelloSvSceneTests.CreatedMain";
        const string CreatedObjects = "Hello.HelloSvSceneTests.CreatedObjects";

        [UnityTest]
        public IEnumerator Opening_the_sample_before_play_loads_the_authored_world_and_reports_both_phases()
        {
            for (var index = 0; index < SceneManager.sceneCount; index++)
                if (SceneManager.GetSceneAt(index).isDirty)
                    Assert.Ignore("Save the open scenes before running the Hello sv scene test.");

            var script = AssetDatabase.FindAssets("HelloSvBuilder t:MonoScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Single(path => Path.GetFileName(path) == nameof(HelloSvBuilder) + ".cs");
            var folder = Path.GetDirectoryName(script)!.Replace('\\', '/');
            var main = folder + "/Hello sv.unity";
            var objects = folder + "/Hello sv Objects.unity";
            SessionState.SetBool(Started, true);
            SessionState.SetString(CreatedMain, File.Exists(main) ? "" : main);
            SessionState.SetString(CreatedObjects, File.Exists(objects) ? "" : objects);

            HelloSvBuilder.BuildAndOpen();
            var scene = EditorSceneManager.OpenScene(main, OpenSceneMode.Single);
            var view = scene.GetRootGameObjects().Select(root => root.GetComponent<HelloSv>())
                .Single(candidate => candidate != null);
            Assert.That(view.UseBakedWorld, Is.True);
            Assert.That(view.SceneObjects, Is.Not.Null);
            Assert.That(view.SceneObjects!.AutoLoadScene, Is.False);
            Assert.That(view.SceneObjects.SceneAsset, Is.EqualTo(AssetDatabase.LoadAssetAtPath<SceneAsset>(objects)));

            var reloadDomain = !EditorSettings.enterPlayModeOptionsEnabled ||
                (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) == 0;
            yield return new EnterPlayMode(reloadDomain);

            var snapshots = new List<string>();
            void Capture(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Log && message.StartsWith("frame ", StringComparison.Ordinal)
                    && message.Contains(": hero health ", StringComparison.Ordinal))
                    snapshots.Add(message);
            }
            Application.logMessageReceived += Capture;
            try
            {
                var deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (snapshots.Count < 2 && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
            }
            finally
            {
                Application.logMessageReceived -= Capture;
            }

            Assert.That(snapshots, Has.Count.EqualTo(2), "The baked Hello sv world must resolve both the hits and the heal.");
            Assert.That(snapshots[0], Does.Match(
                "^frame [0-9]+: hero health 25, knight health 85 shield 0, hero low health True, digest [0-9A-F]{16}$"));
            Assert.That(snapshots[1], Does.Match(
                "^frame [0-9]+: hero health 75, knight health 85 shield 0, hero low health False, digest [0-9A-F]{16}$"));
        }

        [UnityTearDown]
        public IEnumerator ClosePlayAndRemoveScenesCreatedByTheTest()
        {
            if (!SessionState.GetBool(Started, false))
                yield break;
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();

            var main = SessionState.GetString(CreatedMain, "");
            var objects = SessionState.GetString(CreatedObjects, "");
            SessionState.EraseBool(Started);
            SessionState.EraseString(CreatedMain);
            SessionState.EraseString(CreatedObjects);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (File.Exists(main))
                AssetDatabase.DeleteAsset(main);
            if (File.Exists(objects))
                AssetDatabase.DeleteAsset(objects);
        }
    }
}
