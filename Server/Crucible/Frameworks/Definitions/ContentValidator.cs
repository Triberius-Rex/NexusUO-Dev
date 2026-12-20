// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // Validates content references, not document shape.
    //
    // PrototypeApi already checks that a definition is well formed. This
    // checks that it points at things that exist: the base type, the
    // capability ids, the node types, and every content reference the
    // source could extract. A compiled type satisfies a reference just
    // as a definition does, which is what makes the two authoring paths
    // equal.
    //
    public static class ContentValidator
    {
        public static IReadOnlyList<ContentIssue> Validate(
            ContentRegistry registry,
            NodeRegistry nodes)
        {
            var issues = new List<ContentIssue>();

            if (registry == null)
            {
                return issues;
            }

            bool capabilityWarningSent = false;
            bool nodeWarningSent = false;

            foreach (ContentDescriptor descriptor in registry.All())
            {
                ValidateOne(
                    descriptor,
                    registry,
                    nodes,
                    issues,
                    ref capabilityWarningSent,
                    ref nodeWarningSent);
            }

            foreach (string[] cycle in registry.Graph.FindCycles(8))
            {
                issues.Add(
                    Warning(
                        "graph.cycle",
                        cycle.Length > 0 ? cycle[0] : string.Empty,
                        "Reference cycle: " + string.Join(" -> ", cycle) + "."));
            }

            return issues;
        }

        //
        // Used by the save path: the document has already been written,
        // so these are reported without rejecting it.
        //
        public static IReadOnlyList<ContentIssue> ValidateDescriptor(
            ContentDescriptor descriptor,
            ContentRegistry registry,
            NodeRegistry nodes)
        {
            var issues = new List<ContentIssue>();

            if (descriptor == null || registry == null)
            {
                return issues;
            }

            bool capabilityWarningSent = false;
            bool nodeWarningSent = false;

            ValidateOne(
                descriptor,
                registry,
                nodes,
                issues,
                ref capabilityWarningSent,
                ref nodeWarningSent);

            return issues;
        }

        private static void ValidateOne(
            ContentDescriptor descriptor,
            ContentRegistry registry,
            NodeRegistry nodes,
            List<ContentIssue> issues,
            ref bool capabilityWarningSent,
            ref bool nodeWarningSent)
        {
            if (descriptor == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(descriptor.Id))
            {
                issues.Add(
                    Error(
                        "content.id",
                        string.Empty,
                        "A content descriptor has no id."));

                return;
            }

            if (descriptor.Kind == ContentKind.Creature ||
                descriptor.Kind == ContentKind.Item)
            {
                ValidateBaseType(descriptor, issues);
            }

            foreach (ContentReference reference in descriptor.References)
            {
                if (reference == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(reference.Id))
                {
                    if (reference.Required)
                    {
                        issues.Add(
                            Error(
                                "ref.empty",
                                descriptor.Id,
                                reference.Field + " is empty."));
                    }

                    continue;
                }

                if (reference.Kind == ContentKind.Capability)
                {
                    if (registry.Capabilities == null)
                    {
                        if (!capabilityWarningSent)
                        {
                            issues.Add(
                                Warning(
                                    "capability.unavailable",
                                    descriptor.Id,
                                    "No capability registry was " +
                                    "contributed; capability ids were " +
                                    "not checked."));

                            capabilityWarningSent = true;
                        }

                        continue;
                    }

                    if (!registry.Capabilities.Contains(reference.Id))
                    {
                        issues.Add(
                            Error(
                                "capability.unknown",
                                descriptor.Id,
                                reference.Field + " names unknown " +
                                "capability '" + reference.Id + "'."));
                    }

                    continue;
                }

                if (reference.Kind == ContentKind.Node)
                {
                    if (nodes == null || nodes.Count == 0)
                    {
                        if (!nodeWarningSent)
                        {
                            issues.Add(
                                Warning(
                                    "node.unavailable",
                                    descriptor.Id,
                                    "No node registry was contributed; " +
                                    "node types were not checked."));

                            nodeWarningSent = true;
                        }

                        continue;
                    }

                    if (!nodes.IsKnown(reference.Id))
                    {
                        issues.Add(
                            Error(
                                "node.unknown",
                                descriptor.Id,
                                reference.Field + " names unknown " +
                                "node '" + reference.Id + "'."));
                    }

                    continue;
                }

                ContentKind target = registry.KindOf(reference.Id);

                if (target == ContentKind.Unknown)
                {
                    issues.Add(
                        reference.Required
                            ? Error(
                                "ref.missing",
                                descriptor.Id,
                                reference.Field + " names '" +
                                reference.Id + "', which is neither a " +
                                "definition nor a compiled type.")
                            : Warning(
                                "ref.unresolved",
                                descriptor.Id,
                                reference.Field + " names '" +
                                reference.Id + "', which does not " +
                                "resolve yet."));

                    continue;
                }

                if (reference.Kind != ContentKind.Unknown &&
                    target != reference.Kind &&
                    !Compatible(reference.Kind, target))
                {
                    issues.Add(
                        Error(
                            "ref.kind",
                            descriptor.Id,
                            reference.Field + " expects " +
                            reference.Kind + " but '" + reference.Id +
                            "' is " + target + "."));
                }
            }
        }

        private static void ValidateBaseType(
            ContentDescriptor descriptor,
            List<ContentIssue> issues)
        {
            if (string.IsNullOrWhiteSpace(descriptor.BaseType))
            {
                issues.Add(
                    Error(
                        "base.missing",
                        descriptor.Id,
                        "A " + descriptor.Kind + " descriptor needs a base " +
                        "type."));

                return;
            }

            Type baseType = ScriptCompiler.FindTypeByName(descriptor.BaseType);

            if (baseType == null)
            {
                issues.Add(
                    Error(
                        "base.unknown",
                        descriptor.Id,
                        "Base type '" + descriptor.BaseType +
                        "' does not exist."));

                return;
            }

            if (descriptor.Kind == ContentKind.Creature &&
                !typeof(Mobile).IsAssignableFrom(baseType))
            {
                issues.Add(
                    Error(
                        "base.kind",
                        descriptor.Id,
                        "'" + descriptor.BaseType + "' is not a mobile."));
            }
            else if (descriptor.Kind == ContentKind.Item &&
                     !typeof(Item).IsAssignableFrom(baseType))
            {
                issues.Add(
                    Error(
                        "base.kind",
                        descriptor.Id,
                        "'" + descriptor.BaseType + "' is not an item."));
            }
        }

        private static bool Compatible(
            ContentKind expected,
            ContentKind actual)
        {
            if (expected == ContentKind.Unknown ||
                expected == ContentKind.Type)
            {
                return actual == ContentKind.Creature ||
                       actual == ContentKind.Item ||
                       actual == ContentKind.Type;
            }

            return expected == actual;
        }

        private static ContentIssue Error(
            string code,
            string subject,
            string message)
        {
            return new ContentIssue(
                ContentIssueSeverity.Error,
                code,
                subject,
                message);
        }

        private static ContentIssue Warning(
            string code,
            string subject,
            string message)
        {
            return new ContentIssue(
                ContentIssueSeverity.Warning,
                code,
                subject,
                message);
        }
    }
}
