using System;
using System.Collections.Generic;
using Hello.Sv;
using Sv;
using Sv.Host;
using Sv.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Scenes;
using UnityEngine;
using EcsWorld = Unity.Entities.World;
using Event = Hello.Sv.Event;

namespace Hello
{
    public sealed class HelloSv : MonoBehaviour
    {
        [Min(0.1f)] public float SecondsBeforeHits = 1.5f;
        [Min(0.1f)] public float SecondsBeforeHealing = 2.75f;
        public bool UseBakedWorld;
        public SubScene? SceneObjects;

        const int PhysicalHit = 30;
        const int FireHit = 45;
        const int Healing = 50;
        const float DesignWidth = 800;
        const float DesignHeight = 448;

        static Color Background => new Color32(18, 23, 34, 255);
        static Color Card => new Color32(29, 39, 55, 255);
        static Color Track => new Color32(52, 65, 84, 255);
        static Color Ink => new Color32(243, 247, 255, 255);
        static Color Muted => new Color32(181, 197, 220, 255);
        static Color Hero => new Color32(255, 159, 112, 255);
        static Color Knight => new Color32(113, 218, 214, 255);
        static Color Shield => new Color32(148, 183, 255, 255);
        static Color Recovery => new Color32(151, 227, 157, 255);

        Trial? trial;
        bool requestedScene;
        long pendingFrame = -1;
        int frame;
        float next;
        Fighter hero;
        Fighter knight;
        string action = "";
        string progress = "";
        GUIStyle? title;
        GUIStyle? heading;
        GUIStyle? number;
        GUIStyle? subhead;
        GUIStyle? label;
        GUIStyle? button;

        void OnEnable()
        {
            requestedScene = false;
            if (!UseBakedWorld)
                Restart();
        }

        void OnDisable()
        {
            trial?.Dispose();
            trial = null;
        }

        void Restart()
        {
            trial?.Dispose();
            trial = new Trial();
            StartComparison();
        }

        void StartComparison()
        {
            pendingFrame = -1;
            frame = 0;
            next = Time.time + SecondsBeforeHits;
            Refresh();
        }

        void Update()
        {
            if (trial?.IsDisposed == true)
                trial = null;
            if (trial == null)
            {
                if (UseBakedWorld && TryConnect())
                    StartComparison();
                return;
            }
            if (pendingFrame >= 0)
            {
                if (trial.Frame <= pendingFrame)
                    return;
                pendingFrame = -1;
                PublishFrame();
                return;
            }
            if (frame == 2 || Time.time < next)
                return;

            if (UseBakedWorld)
            {
                EcsWorld.DefaultGameObjectInjectionWorld.EntityManager.CompleteDependencyBeforeRW<SvFrame>();
                pendingFrame = trial.Frame;
            }
            if (frame == 0)
                trial.Hits();
            else
                trial.Heal();

            if (!UseBakedWorld)
                PublishFrame();
        }

        void PublishFrame()
        {
            frame++;
            next = Time.time + SecondsBeforeHealing;
            var active = trial!;
            Debug.Log(active.Report("frame " + active.Frame));
            Refresh();
        }

        bool TryConnect()
        {
            var ecs = EcsWorld.DefaultGameObjectInjectionWorld;
            if (ecs == null || !ecs.IsCreated)
                return false;
            var manager = ecs.EntityManager;
            if (SceneObjects != null && !requestedScene)
            {
                var scene = SceneSystem.GetSceneEntity(ecs.Unmanaged, SceneObjects.SceneGUID);
                if (scene == Entity.Null || !manager.HasBuffer<ResolvedSectionEntity>(scene)
                    || manager.GetBuffer<ResolvedSectionEntity>(scene, true).Length == 0)
                    return false;
                if (!SceneSystem.IsSceneLoaded(ecs.Unmanaged, scene))
                    SceneSystem.LoadSceneAsync(ecs.Unmanaged, sceneEntity: scene);
                requestedScene = true;
            }
            using var handles = manager.CreateEntityQuery(ComponentType.ReadOnly<SvWorldHandle>(), ComponentType.ReadOnly<SvWorldConfig>());
            if (handles.CalculateEntityCount() != 1 || handles.GetSingleton<SvWorldConfig>().Pack.ToString() != "Hello.Sv")
                return false;
            var world = SvEntities.WorldOf(handles.GetSingleton<SvWorldHandle>());
            if (world == null || world.IsDisposed)
                return false;
            using var participants = manager.CreateEntityQuery(ComponentType.ReadOnly<SvTemplate>(), ComponentType.ReadOnly<SvSlot>());
            if (participants.CalculateEntityCount() < 4)
                return false;

            using var templates = participants.ToComponentDataArray<SvTemplate>(Allocator.Temp);
            using var slots = participants.ToComponentDataArray<SvSlot>(Allocator.Temp);
            var heroSlot = -1;
            var knightSlot = -1;
            var goblinSlot = -1;
            var dragonSlot = -1;
            for (var i = 0; i < templates.Length; i++)
                if (templates[i].Pack.ToString() == "Hello.Sv")
                    switch (templates[i].Name.ToString())
                    {
                        case "hero": heroSlot = slots[i].Value; break;
                        case "knight": knightSlot = slots[i].Value; break;
                        case "goblin": goblinSlot = slots[i].Value; break;
                        case "dragon": dragonSlot = slots[i].Value; break;
                    }
            if (heroSlot < 0 || knightSlot < 0 || goblinSlot < 0 || dragonSlot < 0)
                return false;
            manager.CompleteDependencyBeforeRO<SvFrame>();
            trial = new Trial(world, heroSlot, knightSlot, goblinSlot, dragonSlot);
            return true;
        }

        void Refresh()
        {
            if (trial == null)
                return;
            hero = trial.Hero;
            knight = trial.Knight;
            action = frame switch
            {
                1 => $"Goblin {PhysicalHit} physical    ·    Dragon {FireHit} fire",
                2 => $"The hero receives {Healing} healing",
                _ => "Starting values from the sv pack"
            };
            progress = frame switch
            {
                1 => "Hits resolved",
                2 => "Healed",
                _ => "Ready"
            };
        }

        public static List<string> Run()
        {
            using var trial = new Trial();
            trial.Hits();
            var first = trial.Report("frame 1");
            trial.Heal();
            return new List<string> { first, trial.Report("frame 2") };
        }

        sealed class Trial : IDisposable
        {
            readonly ISvWorld world;
            readonly bool ownsWorld;
            readonly int hero;
            readonly int knight;
            readonly int goblin;
            readonly int dragon;

            public Trial()
            {
                ownsWorld = true;
                world = PackWorld.Create(new HostOptions { Workers = 1 });
                hero = world.Spawn((int)Template.hero);
                knight = world.Spawn((int)Template.knight);
                goblin = world.Spawn((int)Template.goblin);
                dragon = world.Spawn((int)Template.dragon);
            }

            public Trial(ISvWorld world, int hero, int knight, int goblin, int dragon)
            {
                this.world = world;
                this.hero = hero;
                this.knight = knight;
                this.goblin = goblin;
                this.dragon = dragon;
            }

            public long Frame => world.Frame;
            public bool IsDisposed => world.IsDisposed;
            public Fighter Hero => Read(hero);
            public Fighter Knight => Read(knight);

            public void Hits()
            {
                Hit(hero);
                Hit(knight);
                if (ownsWorld)
                    world.Step();
            }

            void Hit(int target)
            {
                world.Send(target, goblin, (int)Kind.Goblin, (int)Channel.Physical, PhysicalHit, 1, Origin.Direct);
                world.Send(target, dragon, (int)Kind.Dragon, (int)Channel.Fire, FireHit, 1, Origin.Direct);
            }

            public void Heal()
            {
                world.Send(hero, hero, 0, (int)Channel.Healing, Healing, 1, Origin.Direct);
                if (ownsWorld)
                    world.Step();
            }

            Fighter Read(int slot) => new Fighter(
                world.Read(slot, (int)Intrinsic.Health), world.Read(slot, (int)Stat.MaxHealth),
                world.Read(slot, (int)Intrinsic.Shield), world.Read(slot, (int)Intrinsic.FireWard) != 0,
                world.Level(slot, (int)Event.LowHealth));

            public string Report(string when)
            {
                var heroState = Hero;
                var knightState = Knight;
                return $"{when}: hero health {heroState.Health}, knight health {knightState.Health} shield {knightState.Shield}, hero low health {heroState.LowHealth}, digest {world.LastDigest:X16}";
            }

            public void Dispose()
            {
                if (ownsWorld)
                    world.Dispose();
            }
        }

        readonly struct Fighter
        {
            public readonly int Health;
            public readonly int MaxHealth;
            public readonly int Shield;
            public readonly bool FireWard;
            public readonly bool LowHealth;
            public readonly string HealthText;
            public readonly string ShieldText;

            public Fighter(int health, int maxHealth, int shield, bool fireWard, bool lowHealth)
            {
                Health = health;
                MaxHealth = maxHealth;
                Shield = shield;
                FireWard = fireWard;
                LowHealth = lowHealth;
                HealthText = health + " / " + maxHealth;
                ShieldText = shield.ToString();
            }
        }

        void OnGUI()
        {
            title ??= Style(37, FontStyle.Bold);
            heading ??= Style(27, FontStyle.Bold);
            number ??= Style(34, FontStyle.Bold);
            subhead ??= Style(23, FontStyle.Bold);
            label ??= Style(21, FontStyle.Normal);
            button ??= new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };

            Paint(new Rect(0, 0, Screen.width, Screen.height), Background);
            var scale = Mathf.Min(Screen.width / DesignWidth, Screen.height / DesignHeight);
            var offset = new Vector3((Screen.width - DesignWidth * scale) / 2, (Screen.height - DesignHeight * scale) / 2);
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(scale, scale, 1f));
            try
            {
                Text(new Rect(26, 13, 568, 46), "Damage, shields and healing", title, Ink);
                if (trial == null)
                {
                    Text(new Rect(26, 62, 748, 32), "Loading Hello sv Objects", label, Muted);
                    return;
                }
                Text(new Rect(26, 62, 566, 32), action, label, Muted);
                Text(new Rect(603, 60, 171, 36), progress, subhead, frame == 2 ? Recovery : Muted);
                DrawFighter(26, "Hero", hero, Hero);
                DrawFighter(410, "Knight", knight, Knight);
                Paint(new Rect(26, 392, 748, 2), Track);
                Text(new Rect(26, 404, 610, 28), "sv · Hello sv", label, Muted);
                if (frame == 2 && !UseBakedWorld)
                {
                    var replay = new Rect(640, 401, 134, 36);
                    Paint(replay, Track);
                    if (GUI.Button(replay, "Replay", button))
                        Restart();
                }
            }
            finally
            {
                GUI.matrix = previous;
            }
        }

        void DrawFighter(float x, string name, Fighter fighter, Color accent)
        {
            Paint(new Rect(x, 110, 364, 270), Card);
            Paint(new Rect(x, 110, 364, 4), accent);
            Text(new Rect(x + 18, 121, 329, 34), name, heading!, accent);
            Text(new Rect(x + 18, 165, 329, 26), "Health", label!, Muted);
            Text(new Rect(x + 18, 192, 329, 50), fighter.HealthText, number!, Ink);
            var bar = new Rect(x + 18, 248, 328, 14);
            Paint(bar, Track);
            bar.width *= Mathf.Clamp01((float)fighter.Health / Mathf.Max(1, fighter.MaxHealth));
            Paint(bar, fighter.LowHealth ? Hero : accent);
            Text(new Rect(x + 18, 280, 130, 30), "Shield", label!, Muted);
            Text(new Rect(x + 148, 280, 197, 30), fighter.ShieldText, subhead!, Shield);
            var condition = fighter.LowHealth ? "Low health" : fighter.FireWard ? "Fire ward" : "Health stable";
            Text(new Rect(x + 18, 330, 328, 30), condition, subhead!, fighter.LowHealth ? Hero : Muted);
        }

        static GUIStyle Style(int size, FontStyle weight) => new GUIStyle
        {
            fontSize = size,
            fontStyle = weight,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = Ink }
        };

        static void Text(Rect rect, string value, GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            GUI.Label(rect, value, style);
        }

        static void Paint(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
