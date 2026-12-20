// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using Server.Commands;
using Server.Crucible.Definitions;

namespace Server.Crucible
{
    public static class ContentRegistryCommands
    {
        public static void Register()
        {
            CommandSystem.Register(
                "ContentRegistry",
                AccessLevel.Administrator,
                OnCommand);
        }

        //
        // Usage is printed in-game rather than declared with [Usage]:
        // that attribute lives in the script assembly, which the core
        // Server assembly cannot reference.
        //
        private static void OnCommand(CommandEventArgs e)
        {
            string action = e.Length > 0
                ? e.GetString(0).Trim().ToLowerInvariant()
                : "list";

            ContentRegistry registry = ContentRegistry.Current;

            switch (action)
            {
                case "list":
                    List(registry, e.Mobile);
                    return;

                case "validate":
                    Validate(registry, e.Mobile);
                    return;

                case "reload":
                    ContentRegistry.Rebuild();
                    e.Mobile.SendMessage(
                        "Content registry rebuilt: {0} descriptor(s), " +
                        "{1} reference(s).",
                        registry.Count,
                        registry.Graph.Count);
                    Validate(registry, e.Mobile);
                    return;

                case "nodes":
                    Nodes(e.Mobile);
                    return;

                case "dependants":
                    Related(registry, e, e.Mobile, true);
                    return;

                case "dependencies":
                    Related(registry, e, e.Mobile, false);
                    return;

                case "impact":
                    Impact(e, e.Mobile);
                    return;

                case "orphans":
                    Orphans(registry, e.Mobile);
                    return;

                default:
                    e.Mobile.SendMessage(
                        "Usage: [ContentRegistry " +
                        "list|validate|reload|nodes|dependants <id>|" +
                        "dependencies <id>|impact <id>|orphans");
                    return;
            }
        }

        private static void List(ContentRegistry registry, Mobile from)
        {
            var counts = new Dictionary<ContentKind, int>();

            foreach (ContentDescriptor descriptor in registry.All())
            {
                counts.TryGetValue(descriptor.Kind, out int count);
                counts[descriptor.Kind] = count + 1;
            }

            from.SendMessage(
                "Content registry: {0} descriptor(s), {1} reference(s), " +
                "loaded {2:u}.",
                registry.Count,
                registry.Graph.Count,
                registry.LoadedUtc);

            foreach (KeyValuePair<ContentKind, int> pair in counts)
            {
                from.SendMessage("  {0}: {1}", pair.Key, pair.Value);
            }

            from.SendMessage(
                "Sources: {0}",
                string.Join(", ", registry.Sources));
        }

        private static void Validate(ContentRegistry registry, Mobile from)
        {
            IReadOnlyList<ContentIssue> issues = registry.Validate();

            if (issues.Count == 0)
            {
                from.SendMessage("Content registry: no issues.");
                return;
            }

            int errors = 0;

            foreach (ContentIssue issue in issues)
            {
                if (issue.Severity == ContentIssueSeverity.Error)
                {
                    errors++;
                    from.SendMessage(
                        "ERROR {0} [{1}] {2}",
                        issue.Code,
                        issue.Subject,
                        issue.Message);
                }
                else
                {
                    from.SendMessage(
                        "WARN {0} [{1}] {2}",
                        issue.Code,
                        issue.Subject,
                        issue.Message);
                }
            }

            from.SendMessage(
                "Content registry: {0} error(s), {1} warning(s).",
                errors,
                issues.Count - errors);
        }

        private static void Nodes(Mobile from)
        {
            NodeRegistry nodes = NodeRegistry.Current;

            from.SendMessage(
                "Node registry: {0} node(s) in {1} categories.",
                nodes.Count,
                string.Join(", ", nodes.Categories()));

            foreach (NodeDescriptor descriptor in nodes.All())
            {
                from.SendMessage(
                    "  {0} ({1}{2})",
                    descriptor.Id,
                    descriptor.Category,
                    descriptor.Declarative ? ", declarative" : string.Empty);
            }
        }

        private static void Related(
            ContentRegistry registry,
            CommandEventArgs e,
            Mobile from,
            bool dependants)
        {
            if (e.Length < 2)
            {
                from.SendMessage(
                    "Usage: [ContentRegistry {0} <id>",
                    dependants ? "dependants" : "dependencies");

                return;
            }

            string id = e.GetString(1).Trim();

            List<string> related = dependants
                ? registry.Graph.Dependants(id)
                : registry.Graph.Dependencies(id);

            if (related.Count == 0)
            {
                from.SendMessage(
                    "Nothing {0} '{1}'.",
                    dependants ? "depends on" : "is needed by",
                    id);

                return;
            }

            from.SendMessage(
                "{0} '{1}': {2}",
                dependants ? "Dependants of" : "Dependencies of",
                id,
                related.Count);

            foreach (string item in related)
            {
                from.SendMessage("  {0}", item);
            }
        }

        private static void Impact(CommandEventArgs e, Mobile from)
        {
            if (e.Length < 2)
            {
                from.SendMessage("Usage: [ContentRegistry impact <id> [depth]");
                return;
            }

            string id = e.GetString(1).Trim();

            int depth = ImpactAnalysis.DefaultDepth;

            if (e.Length > 2 &&
                int.TryParse(e.GetString(2), out int parsed))
            {
                depth = parsed;
            }

            List<ImpactEntry> entries = ImpactAnalysis.Of(id, depth);

            if (entries.Count == 0)
            {
                from.SendMessage("Nothing depends on '{0}'.", id);
                return;
            }

            from.SendMessage(
                "Impact of '{0}': {1} dependant(s) within {2} level(s).",
                id,
                entries.Count,
                depth);

            foreach (ImpactEntry entry in entries)
            {
                from.SendMessage(
                    "  {0}{1} ({2}, via {3})",
                    new string(' ', entry.Depth - 1),
                    entry.Id,
                    entry.Kind,
                    entry.Field);
            }
        }

        private static void Orphans(ContentRegistry registry, Mobile from)
        {
            int count = 0;

            foreach (ContentIssue issue in registry.Issues)
            {
                if (issue.Code != "ref.missing" &&
                    issue.Code != "ref.unresolved" &&
                    issue.Code != "base.unknown")
                {
                    continue;
                }

                count++;
                from.SendMessage(
                    "{0} [{1}] {2}",
                    issue.Severity,
                    issue.Subject,
                    issue.Message);
            }

            from.SendMessage(
                "Content registry: {0} unresolved reference(s).",
                count);
        }
    }
}
