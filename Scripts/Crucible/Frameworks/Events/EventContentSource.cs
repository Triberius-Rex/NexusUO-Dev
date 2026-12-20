// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;
using Server.Crucible.Frameworks.Quests;

namespace Server.Crucible.Content
{
    //
    // Contributes event documents to the content registry.
    //
    // EventDefinitions.Validate can say whether a step names a spawn node
    // that exists in the loaded spawn database; what it cannot answer is
    // "what would break if this node, creature, quest or region were
    // deleted". That is a graph question, so the references are extracted
    // here in the same shape definitions and spawn nodes use.
    //
    // The expected ContentKind on each reference is the check the author
    // needs: a spawn step that names a quest document resolves to
    // something, but to the wrong kind, and ContentValidator reports it
    // instead of the step quietly doing nothing at runtime.
    //
    // Ids are prefixed "event:" for the same reason spawn nodes are
    // "spawn:". The registry is one case-insensitive dictionary, and an
    // event id can collide with a definition id or a region name.
    //
    public sealed class EventContentSource : IContentSource
    {
        public const string Prefix = "event:";

        public string Name
        {
            get { return "events"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            foreach (EventDefinition definition in EventDefinitions.All())
            {
                ContentDescriptor descriptor = Describe(definition);

                if (descriptor != null)
                {
                    registry.Add(descriptor);
                }
            }
        }

        //
        // Used by the save path as well, so a saved document joins the
        // graph immediately instead of waiting for [ContentRegistry
        // reload.
        //
        public static ContentDescriptor Describe(EventDefinition definition)
        {
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
            {
                return null;
            }

            var descriptor = new ContentDescriptor
            {
                Id = Prefix + definition.Id,
                Kind = ContentKind.Event,
                Name = definition.Name,
                Origin = "event"
            };

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];
                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    continue;
                }

                string field = "steps[" + (i + 1) + "]";

                if (kind.NeedsNode)
                {
                    // Spawn descriptors are keyed "spawn:<id>", so a bare
                    // node id would resolve only by accident.
                    Add(
                        descriptor,
                        "spawn:" + Trim(step.Node),
                        ContentKind.Spawn,
                        field + ".node",
                        true);
                }

                if (kind.NeedsEvent)
                {
                    Add(
                        descriptor,
                        Prefix + Trim(step.Event),
                        ContentKind.Event,
                        field + ".event",
                        true);
                }

                if (kind.NeedsEvents)
                {
                    List<string> targets = EventActionKinds.SequenceTargets(step);

                    for (int t = 0; t < targets.Count; t++)
                    {
                        Add(
                            descriptor,
                            Prefix + targets[t],
                            ContentKind.Event,
                            field + ".events[" + (t + 1) + "]",
                            true);
                    }
                }

                if (kind.NeedsItem)
                {
                    // A reward is always an item definition. A gate may be
                    // an item or a creature, so it asks for Type:
                    // ContentValidator reads that as "creature, item or
                    // compiled type" and still rejects a quest or event.
                    bool reward = Same(kind.Id, "reward");

                    Add(
                        descriptor,
                        Trim(step.Item),
                        reward ? ContentKind.Item : ContentKind.Type,
                        field + ".item",
                        true);
                }
            }

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];
                string field = "objectives[" + (i + 1) + "]";

                Add(
                    descriptor,
                    Trim(objective.DefinitionId),
                    ContentKind.Creature,
                    field + ".definition",
                    true);

                if (!string.IsNullOrWhiteSpace(objective.Region))
                {
                    Add(
                        descriptor,
                        RegionContentSource.Prefix + Trim(objective.Region),
                        ContentKind.Region,
                        field + ".region",
                        true);
                }

                if (!string.IsNullOrWhiteSpace(objective.Quest))
                {
                    Add(
                        descriptor,
                        QuestContentSource.Prefix + Trim(objective.Quest),
                        ContentKind.Quest,
                        field + ".quest",
                        true);
                }
            }

            EventCollection collection = definition.Collection;

            if (collection != null && collection.IsConfigured)
            {
                // The drops and the rewards may each be an item definition or
                // a compiled class name, so a deleted definition is refused
                // while a season still names it, and a class name - which has
                // no document to delete - is not recorded as a reference.
                for (int i = 0; i < collection.Drops.Count; i++)
                {
                    EventCollectionDrop drop = collection.Drops[i];

                    if (drop == null ||
                        !drop.IsConfigured ||
                        !EventCollection.IsDefinitionName(drop.Item))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        Trim(drop.Item),
                        ContentKind.Item,
                        "collection.items[" + (i + 1) + "]",
                        true);
                }

                for (int i = 0; i < collection.Regions.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(collection.Regions[i]))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        RegionContentSource.Prefix + Trim(collection.Regions[i]),
                        ContentKind.Region,
                        "collection.regions[" + (i + 1) + "]",
                        true);
                }

                for (int i = 0; i < collection.Rewards.Count; i++)
                {
                    // A reward may be a compiled class name as well as a
                    // document, and a class is not a content reference; only
                    // the definition shapes are recorded as one.
                    if (!EventCollection.IsDefinitionName(collection.Rewards[i]))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        Trim(collection.Rewards[i]),
                        ContentKind.Item,
                        "collection.rewards[" + (i + 1) + "]",
                        true);
                }

                for (int i = 0; i < collection.Prizes.Count; i++)
                {
                    EventPrize prize = collection.Prizes[i];

                    if (prize == null ||
                        !prize.IsConfigured ||
                        !EventCollection.IsDefinitionName(prize.Item))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        Trim(prize.Item),
                        ContentKind.Item,
                        "collection.prizes[" + (i + 1) + "]",
                        true);
                }

                //
                // Top donor prizes are paid at the end of the run and may be a
                // definition or a class name. Only a document is a content
                // reference, so deleting one must be refused while an event
                // still names it.
                //
                for (int i = 0; i < collection.TopPrizes.Count; i++)
                {
                    string topItem = collection.TopPrizes[i];

                    if (string.IsNullOrWhiteSpace(topItem) ||
                        !EventCollection.IsDefinitionName(topItem))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        Trim(topItem),
                        ContentKind.Item,
                        "collection.topPrizes[" + (i + 1) + "]",
                        true);
                }

                //
                // A pet row may name a creature definition, which is a
                // content reference like any other; deleting that definition
                // must be refused while an event still takes the pet.
                //
                for (int i = 0; i < collection.Pets.Count; i++)
                {
                    EventPet pet = collection.Pets[i];

                    if (pet == null ||
                        !pet.IsConfigured ||
                        !EventCollection.IsDefinitionName(pet.Type))
                    {
                        continue;
                    }

                    Add(
                        descriptor,
                        Trim(pet.Type),
                        ContentKind.Creature,
                        "collection.pets[" + (i + 1) + "]",
                        true);
                }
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
            // A node used by both a spawn and a clear step is one
            // dependency, not two. A field that was never filled in is
            // not a reference: "spawn:" with no id behind it would
            // otherwise be reported as a missing node.
            if (string.IsNullOrWhiteSpace(id) ||
                !HasBody(id) ||
                descriptor.ContainsReference(id))
            {
                return;
            }

            descriptor.References.Add(
                new ContentReference(id, kind, field, required));
        }

        private static string Trim(string value)
        {
            return (value ?? string.Empty).Trim();
        }

        private static bool HasBody(string id)
        {
            int colon = id.IndexOf(':');

            return colon < 0
                ? id.Length > 0
                : id.Substring(colon + 1).Trim().Length > 0;
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(
                left ?? string.Empty,
                right ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
