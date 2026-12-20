// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    public sealed class ContentEdge
    {
        public ContentEdge(
            string from,
            string to,
            string field,
            ContentRelation relation)
        {
            From = from ?? string.Empty;
            To = to ?? string.Empty;
            Field = field ?? string.Empty;
            Relation = relation;
        }

        public string From { get; }

        public string To { get; }

        public string Field { get; }

        //
        // What the reference means, derived from Field and the expected
        // kind the source declared. See ContentRelations.Of.
        //
        public ContentRelation Relation { get; }

        public override string ToString()
        {
            return From + " -> " + To + " (" + Field + ")";
        }
    }

    //
    // Directed graph of content references. Edges point from the content
    // that names an id to the id it names, so:
    //
    //   Dependencies(id) -> what id needs in order to work
    //   Dependants(id)   -> what would break if id were removed
    //
    // Ids are matched case-insensitively, like the rest of the content
    // layer. The graph is rebuilt from descriptors rather than mutated
    // edge by edge, because a definition save replaces all of its
    // references at once.
    //
    public sealed class DependencyGraph
    {
        private readonly Dictionary<string, List<ContentEdge>> _outgoing =
            new Dictionary<string, List<ContentEdge>>(
                StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, List<ContentEdge>> _incoming =
            new Dictionary<string, List<ContentEdge>>(
                StringComparer.OrdinalIgnoreCase);

        private readonly List<ContentEdge> _edges = new List<ContentEdge>();

        public int Count
        {
            get { return _edges.Count; }
        }

        public IReadOnlyList<ContentEdge> Edges
        {
            get { return _edges; }
        }

        public void Clear()
        {
            _outgoing.Clear();
            _incoming.Clear();
            _edges.Clear();
        }

        public void Rebuild(
            IEnumerable<ContentDescriptor> descriptors,
            Func<string, ContentKind> kindOf = null)
        {
            Clear();

            if (descriptors == null)
            {
                return;
            }

            foreach (ContentDescriptor descriptor in descriptors)
            {
                if (descriptor == null ||
                    string.IsNullOrWhiteSpace(descriptor.Id))
                {
                    continue;
                }

                foreach (ContentReference reference in descriptor.References)
                {
                    if (reference == null ||
                        string.IsNullOrWhiteSpace(reference.Id))
                    {
                        continue;
                    }

                    // The target's kind decides collect-vs-target for an
                    // objective's "type"; an unresolved id is Unknown,
                    // which classifies what it can from the field alone.
                    ContentKind target = kindOf == null
                        ? ContentKind.Unknown
                        : kindOf(reference.Id);

                    AddEdge(
                        descriptor.Id,
                        reference.Id,
                        reference.Field,
                        ContentRelations.Of(reference, target));
                }
            }
        }

        public void AddEdge(
            string from,
            string to,
            string field,
            ContentRelation relation = ContentRelation.Unknown)
        {
            if (string.IsNullOrWhiteSpace(from) ||
                string.IsNullOrWhiteSpace(to))
            {
                return;
            }

            var edge = new ContentEdge(from, to, field, relation);

            _edges.Add(edge);

            if (!_outgoing.TryGetValue(from, out List<ContentEdge> outgoing))
            {
                outgoing = new List<ContentEdge>();
                _outgoing[from] = outgoing;
            }

            outgoing.Add(edge);

            if (!_incoming.TryGetValue(to, out List<ContentEdge> incoming))
            {
                incoming = new List<ContentEdge>();
                _incoming[to] = incoming;
            }

            incoming.Add(edge);
        }

        public IReadOnlyList<ContentEdge> Outgoing(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return Array.Empty<ContentEdge>();
            }

            return _outgoing.TryGetValue(id, out List<ContentEdge> edges)
                ? (IReadOnlyList<ContentEdge>)edges
                : Array.Empty<ContentEdge>();
        }

        public IReadOnlyList<ContentEdge> Incoming(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return Array.Empty<ContentEdge>();
            }

            return _incoming.TryGetValue(id, out List<ContentEdge> edges)
                ? (IReadOnlyList<ContentEdge>)edges
                : Array.Empty<ContentEdge>();
        }

        public List<string> Dependencies(string id)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();

            foreach (ContentEdge edge in Outgoing(id))
            {
                if (seen.Add(edge.To))
                {
                    result.Add(edge.To);
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public List<string> Dependants(string id)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();

            foreach (ContentEdge edge in Incoming(id))
            {
                if (seen.Add(edge.From))
                {
                    result.Add(edge.From);
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        //
        // Depth-first search for cycles. Returns at most maxCycles paths,
        // each beginning and ending at the same id. Content is not
        // supposed to cycle today, but a definition graph or a future
        // quest chain can, and a cycle must be reported instead of
        // hanging a resolver. The two directions of a quest chain link
        // are collapsed, so a chain is not reported as a cycle.
        //
        public List<string[]> FindCycles(int maxCycles)
        {
            var cycles = new List<string[]>();

            if (maxCycles <= 0)
            {
                return cycles;
            }

            var state = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            var stack = new List<string>();

            foreach (string start in _outgoing.Keys)
            {
                Visit(start, state, stack, cycles, maxCycles);

                if (cycles.Count >= maxCycles)
                {
                    break;
                }
            }

            return cycles;
        }

        private void Visit(
            string id,
            Dictionary<string, int> state,
            List<string> stack,
            List<string[]> cycles,
            int maxCycles)
        {
            if (cycles.Count >= maxCycles)
            {
                return;
            }

            if (state.TryGetValue(id, out int current))
            {
                if (current == 1)
                {
                    int start = stack.FindIndex(
                        item => string.Equals(
                            item,
                            id,
                            StringComparison.OrdinalIgnoreCase));

                    if (start >= 0)
                    {
                        var path = new string[stack.Count - start + 1];

                        for (int i = start; i < stack.Count; i++)
                        {
                            path[i - start] = stack[i];
                        }

                        path[path.Length - 1] = id;
                        cycles.Add(path);
                    }
                }

                return;
            }

            state[id] = 1;
            stack.Add(id);

            foreach (ContentEdge edge in Outgoing(id))
            {
                //
                // A quest's `next` and its successor's `requires` are the
                // same chain link pointed both ways, so every chained quest
                // looked like a cycle: 1 next-> 2, 2 requires-> 1. The pair
                // is one link, not a loop, so neither direction is walked.
                // A loop written only with `next`, or two quests that
                // require each other, are not inverse pairs and are still
                // reported.
                //
                if (IsChainLink(edge))
                {
                    continue;
                }

                Visit(edge.To, state, stack, cycles, maxCycles);

                if (cycles.Count >= maxCycles)
                {
                    break;
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[id] = 2;
        }

        private bool IsChainLink(ContentEdge edge)
        {
            foreach (ContentEdge reverse in Outgoing(edge.To))
            {
                if (!string.Equals(
                        reverse.To,
                        edge.From,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if ((edge.Relation == ContentRelation.LeadsTo &&
                     reverse.Relation == ContentRelation.Requires) ||
                    (edge.Relation == ContentRelation.Requires &&
                     reverse.Relation == ContentRelation.LeadsTo))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
