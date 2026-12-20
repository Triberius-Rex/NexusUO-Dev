// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server;
using System;
using System.Collections.Generic;

namespace Server.Engines.JsonSpawner
{
    public class SpawnEntry
    {
        // ============================================================
        //  SPAWN TARGET
        // ============================================================

        //
        // Class name to instantiate.
        //
        public string TemplateName { get; set; }

        // ============================================================
        //  QUANTITY
        // ============================================================

        //
        // For normal item/mobile spawning:
        //     Number of instances.
        //
        // For stack spawning:
        //     Stack amount range.
        //
        public int MinCount { get; set; } = 1;

        public int MaxCount { get; set; } = 1;

        //
        // Selection weight inside a node that has a TotalCap
        // (XMLSpawner's PR). Zero means unweighted, which counts as 1.
        // Ignored on a node without a TotalCap, where every entry fills
        // on its own and nothing competes for a shared slot.
        //
        public int Weight { get; set; }

        public string EntryId { get; set; } = Guid.NewGuid().ToString();
        //
        // If true and the spawned object is stackable,
        // MinCount/MaxCount become Item.Amount.
        //
        // Example:
        //
        // BlackPearl
        // Min=10
        // Max=10
        // SpawnAsStack=false
        //
        // => 10 individual pearls
        //
        // Arrow
        // Min=200
        // Max=500
        // SpawnAsStack=true
        //
        // => 1 stack of 200-500 arrows
        //
        public bool SpawnAsStack { get; set; }

        // ============================================================
        //  PROGRESSIVE SYSTEM
        // ============================================================

        public int Tier { get; set; }

        // ============================================================
        //  CONSTRUCTOR ARGUMENTS
        // ============================================================

        //
        // Special constructor arguments.
        //
        // Examples:
        //
        // GreatApe(true)
        // TribeWarrior(Barrab)
        //
        public List<string> SpawnArguments { get; set; }
            = new List<string>();

        // ============================================================
        //  PROPERTY INJECTION
        // ============================================================

        //
        // XMLSpawner style property assignment.
        //
        // Examples:
        //
        // Hue=1150
        // Name=Ancient Gold
        // Movable=false
        //
        public Dictionary<string, string> Properties
        {
            get;
            set;
        }
            = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

        // ============================================================
        //  RUNTIME FIELDS
        // ============================================================

        //
        // Runtime only.
        //
        // Tracks active spawned entities associated
        // with this entry.
        //
        public int CurrentCount { get; set; }

        // ============================================================
        //  CONSTRUCTORS
        // ============================================================

        public SpawnEntry(
            string templateName,
            int minCount,
            int maxCount,
            int tier)
        {
            TemplateName = templateName;
            MinCount = minCount;
            MaxCount = maxCount;
            Tier = tier;

            Validate();
        }

        public SpawnEntry(
            string templateName,
            int maxCount,
            int tier)
        {
            TemplateName = templateName;

            MinCount = 1;
            MaxCount = maxCount;

            Tier = tier;

            Validate();
        }

        public SpawnEntry()
        {
        }

        // ============================================================
        //  VALIDATION
        // ============================================================

        public void Validate()
        {
            if (MinCount <= 0)
            {
                MinCount = 1;
            }

            if (MaxCount < MinCount)
            {
                MaxCount = MinCount;
            }

            if (Weight < 0)
            {
                Weight = 0;
            }

            //
            // Progressive nodes start at tier 1, so a blank or legacy
            // zero would leave the entry in a tier nothing ever
            // reaches.
            //
            if (Tier < 1)
            {
                Tier = 1;
            }

            SpawnArguments ??=
                new List<string>();

            Properties ??=
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
        }

        // ============================================================
        //  SERIALIZATION
        // ============================================================

        public void Serialize(
            GenericWriter writer)
        {
            writer.Write(1); // version

            writer.Write(TemplateName);

            writer.Write(MinCount);
            writer.Write(MaxCount);

            writer.Write(SpawnAsStack);

            writer.Write(Tier);

            //
            // SpawnArguments
            //
            writer.Write(SpawnArguments.Count);

            foreach (string arg in SpawnArguments)
            {
                writer.Write(arg);
            }

            //
            // Properties
            //
            writer.Write(Properties.Count);

            foreach (var kv in Properties)
            {
                writer.Write(kv.Key);
                writer.Write(kv.Value);
            }
        }

        public void Deserialize(
            GenericReader reader)
        {
            int version =
                reader.ReadInt();

            TemplateName =
                reader.ReadString();

            MinCount =
                reader.ReadInt();

            MaxCount =
                reader.ReadInt();

            if (version >= 1)
            {
                SpawnAsStack =
                    reader.ReadBool();
            }

            Tier =
                reader.ReadInt();

            SpawnArguments =
                new List<string>();

            Properties =
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);

            if (version >= 1)
            {
                int argCount =
                    reader.ReadInt();

                for (int i = 0; i < argCount; i++)
                {
                    SpawnArguments.Add(
                        reader.ReadString());
                }

                int propertyCount =
                    reader.ReadInt();

                for (int i = 0; i < propertyCount; i++)
                {
                    string key =
                        reader.ReadString();

                    string value =
                        reader.ReadString();

                    Properties[key] =
                        value;
                }
            }

            Validate();
        }
    }
}
