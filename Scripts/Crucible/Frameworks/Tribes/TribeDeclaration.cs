using System;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // The group a saved definition names, read from the document alone.
    // [PrototypeInfo uses it so a builder can see where a creature ends
    // up without building it, and so the answer matches what
    // DefinitionSpawner will do.
    //
    // The order is the spawner's: ApplyOverrides runs first, then the
    // graph build pass, so a creature.tribe node overrides the overrides
    // map - including with an empty group, which clears it back to the
    // compiled class (PrototypeGraph.RunTribe writes null for an empty
    // group). A node that follows the last one, or none at all, leaves
    // the override as it stands.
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

            string value = String(root, "baseType");

            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        //
        // The group the document places the creature in, or null when it
        // leaves that to the base class. Case-insensitive on every key, so
        // a hand-edited document is read the same way the spawner reads it.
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
                declared = Clean(String(overrides, "TribeOverride"));
            }

            if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                nodes.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement node in nodes.EnumerateArray())
                {
                    if (node.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (!string.Equals(
                            String(node, "type")?.Trim(),
                            "creature.tribe",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    //
                    // A node with no group key still runs at spawn: the
                    // graph reads a missing property as an empty string,
                    // and RunTribe clears the override for that. Reading
                    // it as "no declaration" would report the override
                    // the runtime has already dropped.
                    //
                    declared = node.TryGetProperty("props", out JsonElement props) &&
                               props.ValueKind == JsonValueKind.Object
                        ? Clean(String(props, "group"))
                        : null;
                }
            }

            return declared;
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
        // A property by name, ignoring case, without materialising a
        // dictionary. Empty for a missing key or a non-string value.
        //
        private static string String(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString()
                    : null;
            }

            return null;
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
