#nullable enable
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Tl.Unity.Editor;
using Unity.Entities;
using UnityEditor;
using UnityEngine;

namespace Sv.Columns.Entities.Timelines
{
    [InitializeOnLoad]
    public static class ColumnsWeaveGuide
    {
        public const int LiveLimit = 8;

        static ColumnsWeaveGuide()
        {
            TlExport.ParamSource = Source;
            TlClipEditor.LiveValue = Live;
        }

        public static string? Live(string param)
        {
            var lines = new List<string>();
            foreach (var world in World.All)
            {
                var manager = world.EntityManager;
                using var weaves = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWeaveHandle>());
                using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsState>(), ComponentType.ReadOnly<ColumnsHostHandle>());
                if (weaves.CalculateEntityCount() != 1 || hosts.CalculateEntityCount() != 1)
                {
                    continue;
                }

                manager.CompleteAllTrackedJobs();
                var weave = GCHandle.FromIntPtr(weaves.GetSingleton<ColumnsWeaveHandle>().Value).Target as ColumnsWeave;
                var text = weave?.Explain(ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity()).View, param, LiveLimit);
                if (text != null)
                {
                    lines.Add(text);
                }
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        public static string? Source(string param)
        {
            var parts = new List<string>();
            var seen = new HashSet<TextAsset>();
            foreach (var world in Object.FindObjectsByType<ColumnsWorldAuthoring>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (world.Pack == null || !seen.Add(world.Pack))
                {
                    continue;
                }

                try
                {
                    using var pack = PackJson.Read(world.Pack.text).Compile();
                    var index = pack.Params.IndexOf(param);
                    if (index >= 0)
                    {
                        parts.Add("sv pack " + world.Pack.name + ": " + pack.Params.Source(pack, index));
                    }
                }
                catch (PackException error)
                {
                    parts.Add("sv pack " + world.Pack.name + " does not compile: " + error.Message);
                }
            }

            return seen.Count == 0 ? "no sv pack in the open scenes" : parts.Count == 0 ? null : string.Join("<br>", parts);
        }
    }
}
