#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Sv.Unity.Authoring;
using UnityEditor;
using UnityEngine;

namespace Sv.Unity.Editor
{
    public static class SvJsonExport
    {
        static SvPackWindow? Current(out SvWorldAuthoring? world)
        {
            world = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return null;
            }

            var selected = Selection.activeGameObject;
            if (Selection.objects.Length > 1 || (selected == null && Selection.activeObject != null))
            {
                return null;
            }
            if (selected != null)
            {
                world = selected.GetComponent<SvWorldAuthoring>();
                if (world == null || !world.gameObject.scene.isLoaded || !world.isActiveAndEnabled)
                {
                    return null;
                }
            }

            var windows = Resources.FindObjectsOfTypeAll<SvPackWindow>();
            return windows.Length == 1 && windows[0].Loaded != null ? windows[0] : null;
        }

        public static bool CanExport => Current(out _) != null;

        public static void Write(string directory)
        {
            var window = Current(out var world);
            if (window == null)
            {
                throw new InvalidOperationException("Load one pack in Window > sv > Pack Authoring. Select an active sv world or clear the selection for the pack alone.");
            }

            Write(directory, window.Loaded!, world, window.PackNamespace);
        }

        public static void Write(string directory, SvPackAuthoring pack, SvWorldAuthoring? world = null, string packNamespace = "")
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)
                || Directory.EnumerateFileSystemEntries(directory).Any())
            {
                throw new IOException("Choose an existing empty export folder by absolute path.");
            }

            var result = pack.Validate();
            var plan = result.Value ?? throw new InvalidOperationException(string.Join("\n", SvPackAuthoring.Lines(result)));
            if (Array.Exists(plan.Schema.Channels, channel => channel.Timeline) ||
                Array.Exists(plan.Schema.Events, signal => !string.IsNullOrEmpty(signal.Starts)))
            {
                throw new InvalidOperationException("This pack depends on tl. Use the timeline authoring workflow for that pack.");
            }

            var files = new Dictionary<string, string>();
            for (var i = 0; i < SvPackAuthoring.FileNames.Length; i++)
            {
                using var json = JsonDocument.Parse(pack.Text(i));
                files.Add(SvPackAuthoring.FileNames[i], JsonSerializer.Serialize(json.RootElement, new JsonSerializerOptions { WriteIndented = true }));
            }

            if (world != null)
            {
                files.Add("initial.scenario.json", Initial(world, packNamespace, plan.Schema));
            }

            var created = new List<string>();
            try
            {
                foreach (var file in files)
                {
                    var path = Path.Combine(directory, file.Key);
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    created.Add(path);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false, true));
                    writer.NewLine = "\n";
                    writer.WriteLine(file.Value.Replace("\r\n", "\n"));
                }
            }
            catch
            {
                foreach (var path in created)
                {
                    File.Delete(path);
                }

                throw;
            }
        }

        static string Initial(SvWorldAuthoring world, string packNamespace, Rules.PackSchema schema)
        {
            var scene = world.gameObject.scene;
            if (!scene.isLoaded || !world.isActiveAndEnabled || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Choose an enabled sv world in an open scene in Edit Mode.");
            }

            if (world.Pack != packNamespace || string.IsNullOrWhiteSpace(world.Pack) || Encoding.UTF8.GetByteCount(world.Pack) > 125)
            {
                throw new InvalidOperationException("Match the Pack Authoring namespace to the world's Pack (1 to 125 UTF-8 bytes).");
            }

            if (world.Capacity < 1 || world.Capacity >= Slot.Capacity)
            {
                throw new InvalidOperationException("Set world capacity between 1 and " + (Slot.Capacity - 1) + ".");
            }

            foreach (var binding in UnityEngine.Resources.FindObjectsOfTypeAll<SvSlotAuthoring>())
            {
                var bindingScene = binding.gameObject.scene;
                if (bindingScene.isLoaded && bindingScene != scene && binding.World == world)
                {
                    throw new InvalidOperationException(binding.name + " references " + world.name + " from another scene. Move it into the world's scene before exporting.");
                }
            }

            var entities = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var slot in root.GetComponentsInChildren<SvSlotAuthoring>(true))
                {
                    if (slot.World != null && slot.World != world)
                    {
                        continue;
                    }

                    if (slot.World == null || !slot.isActiveAndEnabled || string.IsNullOrWhiteSpace(slot.Template))
                    {
                        throw new InvalidOperationException(slot.name + " needs an active slot, world and spawn template. Fixed slots need host code. Export the pack alone to omit scene bindings.");
                    }

                    if (Encoding.UTF8.GetByteCount(slot.Template) > 61 || !Array.Exists(schema.Templates, row => row.Name == slot.Template))
                    {
                        throw new InvalidOperationException(slot.name + " needs a known template of at most 61 UTF-8 bytes. Check '" + slot.Template + "'.");
                    }

                    if (string.IsNullOrWhiteSpace(slot.name) || !entities.TryAdd(slot.name, slot.Template))
                    {
                        throw new InvalidOperationException("Give each sv slot a unique nonempty name. Check '" + slot.name + "'.");
                    }
                }
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var chunks = 0;
            var lastChunkTemplate = string.Empty;
            foreach (var template in entities.Values)
            {
                counts.TryGetValue(template, out var count);
                if (count % Slot.Rows == 0)
                {
                    chunks++;
                    lastChunkTemplate = template;
                }

                counts[template] = count + 1;
            }

            if (chunks > (world.Capacity + Slot.Rows - 1) / Slot.Rows ||
                (chunks == Slot.MaxChunks && counts[lastChunkTemplate] % Slot.Rows == 0))
            {
                throw new InvalidOperationException("Increase world capacity. Each template uses its own chunks of 64 slots.");
            }

            return JsonSerializer.Serialize(new
            {
                schema = 1,
                name = world.Pack,
                frames = 1,
                capacity = world.Capacity,
                entities = entities.Select(row => new { name = row.Key, template = row.Value })
            }, new JsonSerializerOptions { WriteIndented = true });
        }
    }
}
