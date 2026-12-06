using System;
using System.Collections.Generic;

namespace Sv.Columns.Entities
{
    internal readonly struct ColumnsPackRemap
    {
        public ColumnsPackRemap(CompiledPack previous, CompiledPack next)
        {
            Templates = new NameMap(previous.TemplateNames, next.TemplateNames, 0);
            Lanes = new NameMap(previous.LaneNames, next.LaneNames, 2);
        }

        public NameMap Templates { get; }

        public NameMap Lanes { get; }

        public int Template(int index) => Templates.Resolve(index);

        public int Lane(int index) => Lanes.Resolve(index);

        internal readonly struct NameMap
        {
            readonly IReadOnlyList<string> previous;
            readonly int previousCount;
            readonly Dictionary<string, int> nextIds;

            public NameMap(IReadOnlyList<string> previous, IReadOnlyList<string> next, int reserved)
            {
                this.previous = previous;
                previousCount = previous.Count - reserved;
                nextIds = new Dictionary<string, int>(next.Count - reserved, StringComparer.Ordinal);
                for (var i = 0; i < next.Count - reserved; i++)
                {
                    nextIds.Add(next[i], i);
                }
            }

            public string? Name(int index) => (uint)index < (uint)previousCount ? previous[index] : null;

            public int Resolve(int index) => Name(index) is string name ? Resolve(name) : -1;

            public int Resolve(string name) => nextIds.TryGetValue(name, out var index) ? index : -1;
        }
    }
}
