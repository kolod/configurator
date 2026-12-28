using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Descriptions
{
    /// <summary>
    /// Finds circles and overlong chains of references. Works without recursion, because the length of a chain
    /// is decided by an untrusted file.
    /// </summary>
    internal sealed class DependencyGraph<T>
    {
        /// <summary>More circles than this are not worth reporting.</summary>
        private const int MaxCycles = 20;

        private readonly IReadOnlyList<T> _nodes;
        private readonly Func<T, IReadOnlyList<KeyValuePair<T, SourcePosition>>> _edges;

        /// <param name="nodes">All nodes in file order.</param>
        /// <param name="edges">What a node refers to and where; targets must be among the nodes.</param>
        public DependencyGraph(IReadOnlyList<T> nodes, Func<T, IReadOnlyList<KeyValuePair<T, SourcePosition>>> edges)
        {
            _nodes = nodes;
            _edges = edges;
        }

        /// <summary>True when there is no circle and no overlong chain.</summary>
        public bool Check(int maxChain, Action<IReadOnlyList<T>, SourcePosition> onCycle, Action<T, SourcePosition> onTooLong)
        {
            var order = _nodes.Select((n, i) => new { n, i }).ToDictionary(x => x.n, x => x.i);
            var heights = new Dictionary<T, int>();
            var onPath = new Dictionary<T, int>();
            var tooLongReported = false;
            var cycles = 0;
            foreach (var root in _nodes)
            {
                if (heights.ContainsKey(root))
                    continue;
                var path = new List<Frame> { new Frame(root, _edges(root)) };
                onPath[root] = 0;
                while (path.Count > 0)
                {
                    var frame = path[path.Count - 1];
                    if (frame.Next == frame.Edges.Count)
                    {
                        heights[frame.Node] = frame.Height;
                        onPath.Remove(frame.Node);
                        path.RemoveAt(path.Count - 1);
                        if (path.Count > 0)
                            path[path.Count - 1].Height = Math.Max(path[path.Count - 1].Height, frame.Height + 1);
                        continue;
                    }

                    var target = frame.Edges[frame.Next++].Key;
                    if (onPath.TryGetValue(target, out var start))
                    {
                        var cycle = path.Skip(start).ToList();
                        var first = cycle.OrderBy(f => order[f.Node]).First();
                        var index = cycle.IndexOf(first);
                        var names = cycle.Skip(index).Concat(cycle.Take(index)).Select(f => f.Node).ToList();
                        names.Add(first.Node);
                        onCycle(names, first.Edges[first.Next - 1].Value);
                        if (++cycles == MaxCycles)
                            return false;
                    }
                    else if (heights.TryGetValue(target, out var height))
                    {
                        frame.Height = Math.Max(frame.Height, height + 1);
                    }
                    else
                    {
                        onPath[target] = path.Count;
                        path.Add(new Frame(target, _edges(target)));
                    }
                }

                if (heights[root] > maxChain && !tooLongReported)
                {
                    tooLongReported = true;
                    onTooLong(root, _edges(root)[0].Value);
                }
            }

            return cycles == 0 && !tooLongReported;
        }

        private sealed class Frame
        {
            public Frame(T node, IReadOnlyList<KeyValuePair<T, SourcePosition>> edges)
            {
                Node = node;
                Edges = edges;
            }

            public T Node { get; }
            public IReadOnlyList<KeyValuePair<T, SourcePosition>> Edges { get; }
            public int Next { get; set; }
            public int Height { get; set; }
        }
    }
}
