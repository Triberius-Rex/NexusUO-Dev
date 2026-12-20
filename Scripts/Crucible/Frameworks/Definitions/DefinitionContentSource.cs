// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Prototyping;

namespace Server.Crucible.Content
{
    //
    // Contributes the authored definitions in Encyclopedia/ to the
    // content registry.
    //
    // This is the bridge between the document-first authoring path and
    // Crucible's reference identity. It reads the same JSON the save API
    // writes and extracts every id the document names: base type,
    // capabilities, node types and the template names inside nodes.
    //
    public sealed class DefinitionContentSource : IContentSource
    {
        public string Name
        {
            get { return "definitions"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            //
            // The kind folders first, then the folder itself for documents
            // written before the split. events/ is not here: the event engine
            // owns it and reports its own documents.
            //
            foreach (string file in DefinitionSpawner.DocumentFiles())
            {
                try
                {
                    using JsonDocument document =
                        JsonDocument.Parse(File.ReadAllText(file));

                    JsonElement root = document.RootElement;

                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string id = StringOf(root, "id").Trim().ToLowerInvariant();

                    if (id.Length == 0)
                    {
                        id = Path.GetFileNameWithoutExtension(file)
                            .ToLowerInvariant();
                    }

                    registry.Add(Describe(root, id));
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[ContentRegistry] Could not read definition " +
                        $"'{Path.GetFileName(file)}': {ex.Message}");
                }
            }
        }

        //
        // Used by the save API as well, so a saved definition joins the
        // graph immediately without re-reading the whole directory.
        //
        public static ContentDescriptor Describe(JsonElement root, string id)
        {
            var descriptor = new ContentDescriptor
            {
                Id = id,
                Kind = KindOf(StringOf(root, "kind")),
                Name = StringOf(root, "name"),
                BaseType = StringOf(root, "baseType"),
                Origin = "definition"
            };

            if (descriptor.BaseType.Length > 0)
            {
                descriptor.References.Add(
                    new ContentReference(
                        descriptor.BaseType,
                        ContentKind.Type,
                        "baseType",
                        true));
            }

            AddCapabilityRefs(descriptor, root, "capabilities");
            AddCapabilityRefs(descriptor, root, "suppress");

            if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                nodes.ValueKind == JsonValueKind.Array)
            {
                int index = 0;

                foreach (JsonElement node in nodes.EnumerateArray())
                {
                    index++;

                    if (node.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string nodeId = StringOf(node, "id");
                    string nodeType = StringOf(node, "type");

                    if (nodeType.Length == 0)
                    {
                        continue;
                    }

                    string field = "nodes[" +
                        (nodeId.Length > 0 ? nodeId : index.ToString()) +
                        "]";

                    descriptor.References.Add(
                        new ContentReference(
                            nodeType,
                            ContentKind.Node,
                            field + ".type",
                            true));

                    AddTemplateRefs(descriptor, nodeType, node, field);
                }
            }

            return descriptor;
        }

        private static void AddCapabilityRefs(
            ContentDescriptor descriptor,
            JsonElement root,
            string property)
        {
            if (!root.TryGetProperty(property, out JsonElement value) ||
                value.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement entry in value.EnumerateArray())
            {
                string id = entry.ValueKind == JsonValueKind.String
                    ? entry.GetString() ?? string.Empty
                    : StringOf(entry, "id");

                if (id.Length == 0)
                {
                    continue;
                }

                descriptor.References.Add(
                    new ContentReference(
                        id,
                        ContentKind.Capability,
                        property,
                        true));
            }
        }

        private static void AddTemplateRefs(
            ContentDescriptor descriptor,
            string nodeType,
            JsonElement node,
            string field)
        {
            switch (nodeType.Trim().ToLowerInvariant())
            {
                case "creature.spawn":
                case "creature.group":
                case "item.create":
                case "item.resource":
                case "item.container":
                case "item.fill":
                case "loot.item":
                case "ability.summonadds":
                case "ability.summonundead":
                    AddNames(descriptor, node, "type", field);
                    AddNames(descriptor, node, "types", field);
                    return;

                case "vendor.catalogue":
                    AddRows(descriptor, node, "buy", field);
                    AddRows(descriptor, node, "sell", field);
                    return;
            }
        }

        private static void AddNames(
            ContentDescriptor descriptor,
            JsonElement node,
            string property,
            string field)
        {
            if (!node.TryGetProperty(property, out JsonElement value))
            {
                return;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                string text = value.GetString() ?? string.Empty;

                foreach (string part in text.Split(','))
                {
                    AddName(descriptor, part, field + "." + property);
                }

                return;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement entry in value.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String)
                {
                    AddName(
                        descriptor,
                        entry.GetString(),
                        field + "." + property);
                }
            }
        }

        private static void AddName(
            ContentDescriptor descriptor,
            string raw,
            string field)
        {
            string id = (raw ?? string.Empty).Trim();

            if (LooksLikeValue(id) || descriptor.ContainsReference(id))
            {
                return;
            }

            descriptor.References.Add(
                new ContentReference(id, ContentKind.Unknown, field, false));
        }

        private static void AddRows(
            ContentDescriptor descriptor,
            JsonElement node,
            string property,
            string field)
        {
            if (!node.TryGetProperty(property, out JsonElement rows) ||
                rows.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            int index = 0;

            foreach (JsonElement row in rows.EnumerateArray())
            {
                index++;

                if (row.ValueKind == JsonValueKind.Object)
                {
                    AddName(
                        descriptor,
                        StringOf(row, "type"),
                        field + "." + property + "[" + index + "].type");
                }
            }
        }

        //
        // Template properties may hold a name, a number, a time span or a
        // wildcard instead of an id. Only keep things that could be an
        // id; an optional reference is better than a fabricated one.
        //
        private static bool LooksLikeValue(string value)
        {
            if (value.Length == 0)
            {
                return true;
            }

            if (value.IndexOf(' ') >= 0 ||
                value.IndexOf(':') >= 0 ||
                value.IndexOf('#') >= 0 ||
                value.IndexOf('/') >= 0 ||
                value.IndexOf('\\') >= 0)
            {
                return true;
            }

            if (value == "*" ||
                string.Equals(value, "all", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "any", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "random", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (double.TryParse(
                    value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out _))
            {
                return true;
            }

            return bool.TryParse(value, out _);
        }

        private static ContentKind KindOf(string kind)
        {
            switch ((kind ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "creature":
                    return ContentKind.Creature;

                case "item":
                    return ContentKind.Item;

                case "vendor":
                    return ContentKind.Vendor;

                case "quest":
                    return ContentKind.Quest;

                case "event":
                    return ContentKind.Event;

                case "region":
                    return ContentKind.Region;

                default:
                    return ContentKind.Unknown;
            }
        }

        private static string StringOf(JsonElement element, string property)
        {
            if (!element.TryGetProperty(property, out JsonElement value))
            {
                return string.Empty;
            }

            return value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ValueKind == JsonValueKind.Null
                    ? string.Empty
                    : value.ToString();
        }
    }
}
