// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Quests;

namespace Server.Crucible.Content
{
    //
    // Contributes quest documents to the content registry.
    //
    // A quest already validated itself and its chain links when it was
    // saved. This makes the same relations visible to Crucible, so a
    // creature an objective targets, a region a visit names, a reward
    // item and a chain link all become questions the graph can answer:
    // what breaks if it is deleted, and what cycles.
    //
    // Ids are prefixed "quest:" because the registry is one
    // case-insensitive dictionary and a quest id can collide with a
    // definition id.
    //
    public sealed class QuestContentSource : IContentSource
    {
        public const string Prefix = "quest:";

        public string Name
        {
            get { return "quests"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            foreach (QuestDefinition definition in QuestDefinitions.All())
            {
                ContentDescriptor descriptor = Describe(definition);

                if (descriptor != null)
                {
                    registry.Add(descriptor);
                }
            }
        }

        //
        // Used by the save path as well, so an edited quest joins the
        // graph immediately.
        //
        public static ContentDescriptor Describe(QuestDefinition definition)
        {
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
            {
                return null;
            }

            var descriptor = new ContentDescriptor
            {
                Id = Prefix + definition.Id,
                Kind = ContentKind.Quest,
                Name = definition.Name,
                Origin = "quest"
            };

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                QuestObjectiveDefinition objective = definition.Objectives[i];
                string field = "objectives[" + (i + 1) + "]";

                // A creature definition; the stock validator already
                // checks that it builds a BaseCreature.
                Add(
                    descriptor,
                    objective.DefinitionId,
                    ContentKind.Creature,
                    field + ".definition",
                    true);

                Add(
                    descriptor,
                    objective.DestinationDefinition,
                    ContentKind.Creature,
                    field + ".destinationDefinition",
                    true);

                // Compiled classes: ContentKind.Type accepts a mobile or
                // an item, which covers slay targets, obtain/deliver
                // items and a vendor recipient.
                Add(
                    descriptor,
                    objective.TypeName,
                    ContentKind.Type,
                    field + ".type",
                    false);

                Add(
                    descriptor,
                    objective.Destination,
                    ContentKind.Type,
                    field + ".destination",
                    false);

                if (!string.IsNullOrWhiteSpace(objective.Region))
                {
                    Add(
                        descriptor,
                        RegionContentSource.Prefix + objective.Region.Trim(),
                        ContentKind.Region,
                        field + ".region",
                        true);
                }
            }

            for (int i = 0; i < definition.Rewards.Count; i++)
            {
                // A reward type is either an item class or an item
                // definition; KindOf classifies both as Item. Empty for a
                // gold reward that names no type, and optional because
                // the quest validator already decides what a reward must
                // resolve to.
                Add(
                    descriptor,
                    definition.Rewards[i].TypeName,
                    ContentKind.Item,
                    "rewards[" + (i + 1) + "].type",
                    false);
            }

            Add(
                descriptor,
                Prefix + definition.Next,
                ContentKind.Quest,
                "next",
                true);

            for (int i = 0; i < definition.Requires.Count; i++)
            {
                Add(
                    descriptor,
                    Prefix + definition.Requires[i],
                    ContentKind.Quest,
                    "requires",
                    true);
            }

            return descriptor;
        }

        private static void Add(
            ContentDescriptor descriptor,
            string id,
            ContentKind kind,
            string field,
            bool required)
        {
            id = (id ?? string.Empty).Trim();

            // A "quest:" with no id behind it is an empty field, not a
            // reference: an optional next/requires that was never filled
            // in must not become a ref.missing error.
            if (!HasBody(id) || descriptor.ContainsReference(id))
            {
                return;
            }

            descriptor.References.Add(
                new ContentReference(id, kind, field, required));
        }

        private static bool HasBody(string id)
        {
            int colon = id.IndexOf(':');

            return colon < 0
                ? id.Length > 0
                : id.Substring(colon + 1).Trim().Length > 0;
        }
    }
}
