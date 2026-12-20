using System.Collections;
using Unity.Entities;
using Unity.Scenes;
using UnityEngine;

namespace Sv.Columns.Entities.Samples.Arena
{
    public sealed class ArenaView : MonoBehaviour
    {
        public SubScene? Fighters;

        static Color Ink => new Color32(9, 16, 28, 255);
        static Color Panel => new Color32(16, 31, 48, 255);
        static Color Rail => new Color32(36, 62, 81, 255);
        static Color Text => new Color32(235, 249, 253, 255);
        static Color Muted => new Color32(155, 185, 202, 255);
        static Color Mint => new Color32(79, 238, 197, 255);
        static Color Flame => new Color32(255, 181, 91, 255);
        static Color Red => new Color32(253, 106, 121, 255);

        World? world;
        EntityQuery targets;
        int health = -1;
        int startingHealth;
        bool dead;
        bool replaying;
        float lastHit = -10f;
        string healthText = "";
        GUIStyle? title;
        GUIStyle? label;
        GUIStyle? centered;

        void LateUpdate()
        {
            if (world == null || !world.IsCreated)
            {
                world = World.DefaultGameObjectInjectionWorld;
                if (world == null || !world.IsCreated) return;
                targets = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<ArenaHealth>(), ComponentType.ReadOnly<ColumnsSlot>());
            }

            if (replaying) return;
            targets.CompleteDependency();
            if (!targets.TryGetSingleton<ArenaHealth>(out var target)) return;
            if (health < 0 && target.Value == 0 && !target.Dead) return;
            if (health == target.Value && dead == target.Dead) return;
            if (health < 0) startingHealth = target.Value;
            if (health >= 0 && target.Value < health) lastHit = Time.time;
            health = target.Value;
            dead = target.Dead;
            healthText = health + " / " + startingHealth;
        }

        void OnDisable()
        {
            if (world != null && world.IsCreated) targets.Dispose();
            world = null;
        }

        IEnumerator Replay()
        {
            if (Fighters == null) yield break;
            replaying = true;
            health = -1;
            dead = false;
            lastHit = -10f;
            Fighters.enabled = false;
            yield return null;
            Fighters.enabled = true;
            replaying = false;
        }

        void OnGUI()
        {
            title ??= Style(24, Text);
            label ??= Style(12, Muted);
            centered ??= Style(12, Text, TextAnchor.MiddleCenter);

            var previous = GUI.matrix;
            var scale = Mathf.Min(Screen.width / 400f, Screen.height / 224f);
            var position = new Vector3((Screen.width - 400f * scale) * 0.5f, (Screen.height - 224f * scale) * 0.5f, 0f);
            GUI.matrix = Matrix4x4.TRS(position, Quaternion.identity, new Vector3(scale, scale, 1f));
            try
            {
                DrawArena(title, label, centered);
                if (GUI.Button(new Rect(310, 173, 76, 36), GUIContent.none, GUIStyle.none) && !replaying)
                    StartCoroutine(Replay());
                GUI.Label(new Rect(310, 173, 76, 36), "Replay", centered);
            }
            finally
            {
                GUI.matrix = previous;
            }
        }

        void DrawArena(GUIStyle heading, GUIStyle detail, GUIStyle middle)
        {
            Fill(0, 0, 400, 224, Ink);
            Fill(14, 15, 3, 30, Mint);
            GUI.Label(new Rect(25, 11, 290, 30), "Arena", heading);
            GUI.Label(new Rect(26, 39, 230, 15), "Fire damage", detail);

            var stateColor = health < 0 ? Rail : dead ? Red : Mint;
            Fill(300, 20, 86, 26, Panel);
            Fill(300, 44, 86, 2, stateColor);
            GUI.Label(new Rect(300, 20, 86, 26), health < 0 ? "Loading" : dead ? "Dead" : "Alive", middle);

            Fill(14, 62, 372, 100, Panel);
            Fill(14, 62, 372, 1, Rail);
            Fill(14, 161, 372, 1, Rail);
            for (var x = 26; x < 380; x += 16) Fill(x, 128, 8, 1, Rail);
            Fill(14, 129, 372, 2, Rail);
            Fill(58, 130, 66, 3, Flame);
            Fill(280, 130, 54, 3, dead ? Red : Mint);

            var hit = Mathf.Clamp01(1f - (Time.time - lastHit) * 7f);
            if (hit > 0f)
            {
                Fill(112, 104, 182, 6, new Color(1f, 0.54f, 0.20f, hit * 0.35f));
                Fill(112, 106, 182, 2, new Color(1f, 0.79f, 0.45f, hit));
                Fill(283, 99, 12, 15, new Color(1f, 0.82f, 0.59f, hit));
            }

            DrawCaster();
            DrawDummy(dead, hit);
            GUI.Label(new Rect(49, 137, 84, 19), "Fire caster", middle);
            GUI.Label(new Rect(249, 137, 116, 19), "Training dummy", middle);

            GUI.Label(new Rect(14, 173, 130, 18), "Training dummy health", detail);
            GUI.Label(new Rect(207, 173, 88, 18), health < 0 ? "" : healthText, middle);
            Fill(14, 195, 280, 14, Panel);
            var fraction = startingHealth > 0 && health > 0 ? Mathf.Clamp01((float)health / startingHealth) : 0f;
            if (fraction > 0f) Fill(14, 195, 280 * fraction, 14, fraction <= 0.25f ? Red : Mint);
            for (var x = 27; x < 294; x += 14) Fill(x, 195, 1, 14, Ink);

            Fill(310, 173, 76, 36, Panel);
            Fill(310, 207, 76, 2, stateColor);
        }

        static void DrawCaster()
        {
            Fill(72, 121, 38, 7, Ink);
            Fill(77, 103, 28, 20, Flame);
            Fill(81, 95, 18, 10, Flame);
            Fill(88, 97, 8, 4, Ink);
            Fill(103, 103, 19, 8, Flame);
            Fill(107, 105, 17, 3, Text);
            Fill(81, 114, 19, 3, Ink);
        }

        static void DrawDummy(bool knockedOut, float hit)
        {
            var body = knockedOut ? Red : Color.Lerp(Mint, Text, hit);
            if (knockedOut)
            {
                Fill(288, 116, 35, 11, body);
                Fill(319, 120, 9, 7, body);
                Fill(293, 119, 12, 4, Ink);
                return;
            }

            Fill(294, 93, 25, 29, body);
            Fill(301, 85, 12, 8, body);
            Fill(289, 99, 6, 17, body);
            Fill(319, 99, 6, 17, body);
            Fill(297, 121, 19, 6, body);
            Fill(300, 100, 13, 12, Ink);
            Fill(304, 101, 5, 10, Flame);
            Fill(301, 104, 11, 4, Flame);
        }

        static GUIStyle Style(int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft) =>
            new GUIStyle(GUI.skin.label)
            {
                alignment = anchor,
                fontSize = size,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(),
                normal = { textColor = color },
            };

        static void Fill(float x, float y, float width, float height, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
