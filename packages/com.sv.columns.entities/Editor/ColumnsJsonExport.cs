#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityEditor;

namespace Sv.Columns.Entities
{
    public static class ColumnsJsonExport
    {
        static ColumnsWorldAuthoring? Selected()
        {
            var selected = Selection.activeGameObject;
            if (selected == null || Selection.objects.Length != 1 || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return null;
            }

            var world = selected.GetComponent<ColumnsWorldAuthoring>();
            return world != null && world.isActiveAndEnabled && world.gameObject.scene.isLoaded && world.Pack != null ? world : null;
        }

        public static bool CanExport => Selected() != null;

        public static void Write(string directory)
        {
            var world = Selected();
            if (world == null)
            {
                throw new InvalidOperationException("Select an active Columns World with a pack in an open scene in Edit Mode.");
            }

            Write(directory, world);
        }

        [MenuItem("CONTEXT/ColumnsWorldAuthoring/Export Columns JSON")]
        static void Export(MenuCommand command)
        {
            var directory = EditorUtility.OpenFolderPanel("Choose an empty Columns export folder", "", "");
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            try
            {
                Write(directory, (ColumnsWorldAuthoring)command.context);
                EditorUtility.RevealInFinder(directory);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("Columns export failed", error.Message, "OK");
            }
        }

        public static void Write(string directory, ColumnsWorldAuthoring world)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)
                || Directory.EnumerateFileSystemEntries(directory).Any())
            {
                throw new IOException("Choose an existing empty export folder by absolute path.");
            }

            if (world == null || !world.gameObject.scene.isLoaded || !world.isActiveAndEnabled || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Choose an active Columns World in an open scene in Edit Mode.");
            }

            if (world.Pack == null || world.Capacity < ColumnWorld.Rows || world.Capacity > Record.SlotLimit)
            {
                throw new InvalidOperationException("Assign a Columns pack and set Capacity between 64 and " + Record.SlotLimit + ".");
            }

            var json = world.Pack.text;
            var source = PackJson.Read(json);
            using var pack = source.Compile();
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("timelines", out _))
            {
                throw new InvalidOperationException("This export supports standalone Columns packs. Timeline and HUD bindings require the separate tl host.");
            }

            foreach (var binding in UnityEngine.Resources.FindObjectsOfTypeAll<ColumnsEntityAuthoring>())
            {
                var bindingScene = binding.gameObject.scene;
                if (bindingScene.isLoaded && bindingScene != world.gameObject.scene && binding.World == world)
                {
                    throw new InvalidOperationException(binding.name + " references " + world.name + " from another scene. Move it into the world's scene before exporting.");
                }
            }

            var entities = new SortedDictionary<string, ColumnsEntityAuthoring>(StringComparer.Ordinal);
            foreach (var root in world.gameObject.scene.GetRootGameObjects())
            {
                foreach (var entity in root.GetComponentsInChildren<ColumnsEntityAuthoring>(true))
                {
                    if (entity.World != null && entity.World != world)
                    {
                        continue;
                    }

                    if (entity.World == null || !entity.isActiveAndEnabled || entity.Hud || entity.HudRows)
                    {
                        throw new InvalidOperationException(entity.name + " needs an active entity assigned to a world without HUD bindings.");
                    }

                    if (string.IsNullOrWhiteSpace(entity.name) || !entities.TryAdd(entity.name, entity))
                    {
                        throw new InvalidOperationException("Give each entity a unique nonempty GameObject name. Check '" + entity.name + "'.");
                    }
                }
            }

            var rows = new JsonArray();
            var counts = new int[pack.TemplateNames.Count];
            var chunks = 0;
            foreach (var entity in entities.Values)
            {
                var template = pack.FindTemplate(entity.Template.AsSpan());
                if (template < 0)
                {
                    throw new InvalidOperationException(entity.name + " has unknown template '" + entity.Template + "'.");
                }

                if (counts[template]++ % ColumnWorld.Rows == 0)
                {
                    chunks++;
                }

                var lanes = new JsonArray();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entity.Lanes ?? Array.Empty<ColumnsEntityAuthoring.LaneOverride>())
                {
                    if (pack.FindLane(entry.Lane.AsSpan()) < 0 || !seen.Add(entry.Lane))
                    {
                        throw new InvalidOperationException(entity.name + " has an unknown or repeated lane '" + entry.Lane + "'.");
                    }

                    lanes.Add(new JsonObject { ["lane"] = entry.Lane, ["value"] = entry.Value });
                }

                rows.Add(new JsonObject { ["name"] = entity.name, ["template"] = entity.Template, ["lanes"] = lanes });
            }

            if (chunks > (world.Capacity + ColumnWorld.Rows - 1) / ColumnWorld.Rows)
            {
                throw new InvalidOperationException("Increase Columns Capacity. Each template occupies separate 64-slot chunks.");
            }

            var initial = new JsonObject { ["schema"] = 1, ["capacity"] = world.Capacity, ["entities"] = rows };
            var options = new JsonSerializerOptions { WriteIndented = true };
            var files = new Dictionary<string, string>
            {
                ["pack.json"] = JsonSerializer.Serialize(document.RootElement, options),
                ["initial.json"] = initial.ToJsonString(options)
            };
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
    }
}
