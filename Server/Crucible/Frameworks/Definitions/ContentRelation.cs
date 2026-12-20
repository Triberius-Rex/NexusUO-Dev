// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Definitions
{
    //
    // What a reference means, as opposed to what it points at.
    //
    // ContentKind says the target is a Quest; this says the source
    // requires it, rewards it, or merely mentions it. The vocabulary is
    // closed and small on purpose: it describes the relations the five
    // content sources can already express, not a taxonomy an author has
    // to learn.
    //
    public enum ContentRelation
    {
        Unknown = 0,

        // A definition extends a compiled class.
        Inherits,

        // A definition grants a capability.
        Uses,

        // A definition is built from a graph node.
        Composes,

        // A spawn node (or a definition's nodes) places a creature or item.
        Places,

        // An event switches a spawn node on or off.
        Activates,

        // An event places a creature or item in the world.
        Gates,

        // An event or quest hands an item out.
        Rewards,

        // An objective counts a creature.
        Targets,

        // An objective counts an item the player carries.
        Collects,

        // A quest step hands something to a recipient.
        Delivers,

        // A quest step depends on another being completed first.
        Requires,

        // A quest step continues into another.
        LeadsTo,

        // An objective or a definition happens in a region.
        OccursIn
    }

    //
    // Classification is derived, not stored on the reference.
    //
    // Every case below is decided by data a reference already carries:
    // its Field names the site, and its Kind is the expected target kind
    // the source declared. That Kind is what separates the cases that
    // look alike - a "steps[i].item" is a gate when the step expects a
    // Type and a reward when it expects an Item, and "nodes[x].type" is
    // a graph node when it expects Node and a template name when it
    // expects Unknown.
    //
    // The target's own kind is passed in for the two fields whose
    // meaning depends on it: an objective's "type" counts an item
    // (collect) or a class (target).
    //
    public static class ContentRelations
    {
        public static ContentRelation Of(
            ContentReference reference,
            ContentKind target)
        {
            if (reference == null)
            {
                return ContentRelation.Unknown;
            }

            string field = reference.Field ?? string.Empty;

            switch (reference.Kind)
            {
                case ContentKind.Capability:
                    return ContentRelation.Uses;

                case ContentKind.Node:
                    return ContentRelation.Composes;

                case ContentKind.Spawn:
                    return ContentRelation.Activates;

                case ContentKind.Region:
                    return ContentRelation.OccursIn;

                case ContentKind.Quest:
                    return Is(field, "next")
                        ? ContentRelation.LeadsTo
                        : ContentRelation.Requires;

                case ContentKind.Item:
                    return StartsWith(field, "steps[") ||
                           StartsWith(field, "rewards[")
                        ? ContentRelation.Rewards
                        : ContentRelation.Unknown;
            }

            if (Is(field, "baseType"))
            {
                return ContentRelation.Inherits;
            }

            // A gate expects Type, so this is checked before the target
            // kind below: a gate that points at an item definition must
            // still read as a gate, not as an objective collect.
            if (StartsWith(field, "steps["))
            {
                return ContentRelation.Gates;
            }

            if (EndsWith(field, ".destination") ||
                EndsWith(field, ".destinationDefinition"))
            {
                return ContentRelation.Delivers;
            }

            if (StartsWith(field, "nodes[") ||
                Is(field, "SpawnEntries.TemplateName"))
            {
                return ContentRelation.Places;
            }

            if (target == ContentKind.Item)
            {
                return ContentRelation.Collects;
            }

            if (target == ContentKind.Creature)
            {
                return ContentRelation.Targets;
            }

            return ContentRelation.Unknown;
        }

        private static bool Is(string field, string value)
        {
            return string.Equals(field, value, StringComparison.OrdinalIgnoreCase);
        }

        private static bool StartsWith(string field, string value)
        {
            return field.StartsWith(value, StringComparison.OrdinalIgnoreCase);
        }

        private static bool EndsWith(string field, string value)
        {
            return field.EndsWith(value, StringComparison.OrdinalIgnoreCase);
        }
    }
}
