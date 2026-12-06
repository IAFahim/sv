using System;
using System.Collections.Generic;

namespace Sv.Columns.Entities
{
    internal readonly struct ColumnsPackRemap
    {
        readonly int[] templates;
        readonly int[] lanes;

        public ColumnsPackRemap(CompiledPack previous, CompiledPack next)
        {
            templates = ByName(previous.TemplateNames, next.TemplateNames, 0);
            lanes = ByName(previous.LaneNames, next.LaneNames, 2);
        }

        public int Template(int index) => (uint)index < (uint)templates.Length ? templates[index] : -1;

        public int Lane(int index) => (uint)index < (uint)lanes.Length ? lanes[index] : -1;

        static int[] ByName(IReadOnlyList<string> previous, IReadOnlyList<string> next, int reserved)
        {
            var ids = new Dictionary<string, int>(next.Count - reserved, StringComparer.Ordinal);
            for (var i = 0; i < next.Count - reserved; i++)
            {
                ids.Add(next[i], i);
            }

            var remap = new int[previous.Count - reserved];
            for (var i = 0; i < remap.Length; i++)
            {
                remap[i] = ids.TryGetValue(previous[i], out var index) ? index : -1;
            }

            return remap;
        }
    }
}
