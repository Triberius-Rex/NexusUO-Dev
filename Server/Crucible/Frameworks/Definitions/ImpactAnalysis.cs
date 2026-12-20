// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // One content id that would be affected if another id changed.
    //
    public sealed class ImpactEntry
    {
        public string Id { get; set; } = string.Empty;

        public ContentKind Kind { get; set; }

        // 1 is a direct dependant; 2 is something that depends on that.
        public int Depth { get; set; }

        // The field on the dependant that names its parent, so a report
        // can say why the dependency exists.
        public string Field { get; set; } = string.Empty;

        // What the edge means (requires, rewards, places...).
        public ContentRelation Relation { get; set; }
    }

    //
    // Transitive closure of "what depends on this".
    //
    // DependencyGraph.Dependants answers one hop, which is what the
    // delete guards need. The authoring question is wider: deleting a
    // creature can break a quest, which is offered by a giver, which an
    // event places. This walks the incoming edges breadth-first so a
    // depth can be reported, and stops at a bound rather than trusting
    // the graph to be acyclic (it reports cycles, it does not remove
    // them).
    //
    public static class ImpactAnalysis
    {
        public const int DefaultDepth = 4;

        public const int MaxDepth = 8;

        public const int MaxEntries = 500;

        public static List<ImpactEntry> Of(string id, int maxDepth)
        {
            var entries = new List<ImpactEntry>();

            if (string.IsNullOrWhiteSpace(id))
            {
                return entries;
            }

            id = id.Trim();

            if (maxDepth < 1)
            {
                maxDepth = DefaultDepth;
            }
            else if (maxDepth > MaxDepth)
            {
                maxDepth = MaxDepth;
            }

            ContentRegistry registry = ContentRegistry.Current;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                id
            };

            var frontier = new List<string> { id };

            for (int depth = 1;
                 depth <= maxDepth && frontier.Count > 0;
                 depth++)
            {
                var next = new List<string>();

                foreach (string current in frontier)
                {
                    foreach (ContentEdge edge in registry.Graph.Incoming(current))
                    {
                        if (!seen.Add(edge.From))
                        {
                            continue;
                        }

                        entries.Add(
                            new ImpactEntry
                            {
                                Id = edge.From,
                                Kind = registry.KindOf(edge.From),
                                Depth = depth,
                                Field = edge.Field,
                                Relation = edge.Relation
                            });

                        next.Add(edge.From);

                        if (entries.Count >= MaxEntries)
                        {
                            return entries;
                        }
                    }
                }

                frontier = next;
            }

            return entries;
        }
    }
}
