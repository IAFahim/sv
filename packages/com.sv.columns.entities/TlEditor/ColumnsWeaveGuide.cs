#nullable enable
using System.Collections.Generic;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEngine;

namespace Sv.Columns.Entities.Timelines
{
    [InitializeOnLoad]
    public static class ColumnsWeaveGuide
    {
        static ColumnsWeaveGuide() => TlExport.ParamSource = Source;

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
