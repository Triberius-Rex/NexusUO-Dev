// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // The group a saved definition names, read from the document alone.
    //
    // Two readers already exist for the same bytes, and this one has to agree
    // with both, so the rules below are theirs rather than new ones:
    //
    // - DefinitionSpawner.Overrides: the overrides map matches by name
    //   ignoring case, and a value that is not a string is stringified.
    // - PrototypeGraph.Parse: a node needs a non-empty string id and type,
    //   and the first node with an id wins.
    // - PrototypeGraph.RunTribe: props.group is read ignoring case and may
    //   be a number, and an empty group clears the override, so a node that
    //   follows the override map decides the answer.
    //
    public static class TribeDeclaration
    {
        //
        // The base type the document names - a compiled class, or another
        // definition id. Null when the document has none.
        //
        public static string BaseType(string json)
        {
            if (!TryParse(json, out JsonElement root))
            {
                return null;
            }

            return Clean(Str(root, "baseType"));
        }

        //
        // The group the document places the creature in, or null when it
        // leaves that to the base class.
        //
        public static string Group(string json)
        {
            if (!TryParse(json, out JsonElement root))
            {
                return null;
            }

            string declared = null;

            if (root.TryGetProperty("overrides", out JsonElement overrides) &&
                overrides.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in overrides.EnumerateObject())
                {
                    if (Same(property.Name, "TribeOverride"))
                    {
                        declared = Clean(Text(property.Value));
                    }
                }
            }

            if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                nodes.ValueKind == JsonValueKind.Array)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (JsonElement node in nodes.EnumerateArray())
                {
                    if (node.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string id = Str(node, "id");
                    string type = Str(node, "type");

                    //
                    // The same three refusals PrototypeGraph.Parse makes,
                    // in the same order: a node the graph drops never runs,
                    // so it must not be reported either.
                    //
                    if (id.Length == 0 ||
                        type.Length == 0 ||
                        !seen.Add(id))
                    {
                        continue;
                    }

                    if (!Same(type, "creature.tribe"))
                    {
                        continue;
                    }

                    declared = Clean(GroupOf(node));
                }
            }

            return declared;
        }

        //
        // props.group, read the way PrototypeGraph.GetString reads it: any
        // key case, string or number, and nothing when the node has no props.
        //
        private static string GroupOf(JsonElement node)
        {
            if (!node.TryGetProperty("props", out JsonElement props) ||
                props.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (JsonProperty property in props.EnumerateObject())
            {
                if (Same(property.Name, "group"))
                {
                    return Text(property.Value);
                }
            }

            return null;
        }

        private static bool TryParse(string json, out JsonElement root)
        {
            root = default;

            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(json);

                root = document.RootElement.Clone();

                return root.ValueKind == JsonValueKind.Object;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        //
        // A string value by name. The property name is case-sensitive here
        // because PrototypeGraph.Str is: "Nodes" or "Id" is a document the
        // graph does not read.
        //
        private static string Str(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        //
        // A value as the spawner would apply it: a string as written, and
        // anything else the way JsonElement renders it, so a numeric
        // TribeOverride becomes "123" rather than nothing.
        //
        private static string Text(JsonElement value)
        {
            return value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString();
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static string Clean(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            return value.Trim();
        }
    }
}
