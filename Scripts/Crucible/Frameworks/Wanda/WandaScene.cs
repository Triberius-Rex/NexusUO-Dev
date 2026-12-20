// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Server.Crucible.Frameworks.Wanda
{
    //
    // One item of a Wanda scene, as the plugin saves it.
    //
    public sealed class WandaItem
    {
        public int Facet { get; set; } = -1;

        public int Graphic { get; set; }

        public int Hue { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }
    }

    //
    // A decoration scene uploaded from the Wanda plugin.
    //
    public sealed class WandaScene
    {
        public string Id { get; set; } = String.Empty;

        public string Name { get; set; } = String.Empty;

        public string UploadedAt { get; set; } = String.Empty;

        public string UploadedBy { get; set; } = String.Empty;

        public List<WandaItem> Items { get; set; } = new List<WandaItem>();

        public string FilePath { get; set; } = String.Empty;
    }

    //
    // The uploaded decoration scenes: Encyclopedia/decorations/<id>.json.
    //
    // A Wanda save is a list of numbers the plugin wrote on the player's own
    // disk, so nothing in it is trusted. ParseUpload reads the plugin's field
    // names (Version, Saved, Items, Facet, Serial, Graphic, Hue, X, Y, Z) and
    // Validate holds every value inside the range the item packet can carry.
    // The stored document is written by this class alone, in one canonical
    // shape, so the file on disk is always one the shard wrote itself.
    //
    public static class WandaScenes
    {
        public const int MaxItems = 2000;

        public const int MaxNameLength = 80;

        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        private static readonly JsonDocumentOptions ParseOptions =
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            };

        public static string Directory =>
            Path.Combine(Core.BaseDirectory, "Encyclopedia", "decorations");

        public static bool IsValidId(string id)
        {
            return IdPattern.IsMatch(id ?? String.Empty);
        }

        public static string PathOf(string id)
        {
            // IsValidId has no '.', '/' or '\', so the file name cannot leave
            // the folder even if the caller checked the id first.
            return Path.Combine(Directory, id + ".json");
        }

        public static List<WandaScene> All()
        {
            var scenes = new List<WandaScene>();

            if (!System.IO.Directory.Exists(Directory))
            {
                return scenes;
            }

            string[] files = System.IO.Directory.GetFiles(Directory, "*.json");

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                WandaScene scene = LoadFile(file);

                if (scene != null)
                {
                    scenes.Add(scene);
                }
            }

            return scenes;
        }

        public static WandaScene Load(string id)
        {
            if (!IsValidId(id))
            {
                return null;
            }

            string file = PathOf(id);

            return File.Exists(file) ? LoadFile(file) : null;
        }

        private static WandaScene LoadFile(string file)
        {
            string text;

            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                return null;
            }

            if (!TryParse(text, out List<WandaItem> items, out string _))
            {
                return null;
            }

            string id = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            string name = id;
            string uploadedAt = String.Empty;
            string uploadedBy = String.Empty;

            try
            {
                using JsonDocument document = JsonDocument.Parse(text, ParseOptions);

                JsonElement root = document.RootElement;

                if (TryGet(root, "name", out JsonElement value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    name = value.GetString() ?? id;
                }

                if (TryGet(root, "uploadedAt", out value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    uploadedAt = value.GetString() ?? String.Empty;
                }

                if (TryGet(root, "uploadedBy", out value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    uploadedBy = value.GetString() ?? String.Empty;
                }
            }
            catch (JsonException)
            {
                return null;
            }

            return new WandaScene
            {
                Id = id,
                Name = name,
                UploadedAt = uploadedAt,
                UploadedBy = uploadedBy,
                Items = items,
                FilePath = file
            };
        }

        //
        // Reads a document saved by Wanda (version 1, 2 or the stored shape).
        // Field names are matched without case, so Graphic and graphic both
        // read. Serial is the plugin's staging id and is ignored.
        //
        public static bool TryParse(
            string text,
            out List<WandaItem> items,
            out string error)
        {
            items = new List<WandaItem>();
            error = null;

            if (String.IsNullOrWhiteSpace(text))
            {
                error = "The document is empty.";
                return false;
            }

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(text, ParseOptions);
            }
            catch (JsonException ex)
            {
                error = "The document is not valid JSON: " + ex.Message;
                return false;
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "The document must be one JSON object, the file Wanda saves.";
                    return false;
                }

                if (!TryGet(root, "items", out JsonElement list))
                {
                    error = "The document has no Items list. Save the scene from Wanda and upload that file.";
                    return false;
                }

                if (list.ValueKind != JsonValueKind.Array)
                {
                    error = "Items must be a list.";
                    return false;
                }

                int index = 0;

                foreach (JsonElement entry in list.EnumerateArray())
                {
                    index++;

                    if (index > MaxItems)
                    {
                        error = "The scene has more than " + MaxItems + " items.";
                        return false;
                    }

                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        error = "Item " + index + " is not an object.";
                        return false;
                    }

                    var item = new WandaItem();

                    if (!Int(entry, "graphic", index, true, out int graphic, ref error) ||
                        !Int(entry, "hue", index, false, out int hue, ref error) ||
                        !Int(entry, "x", index, true, out int x, ref error) ||
                        !Int(entry, "y", index, true, out int y, ref error) ||
                        !Int(entry, "z", index, true, out int z, ref error) ||
                        !Int(entry, "facet", index, true, out int facet, ref error))
                    {
                        return false;
                    }

                    item.Graphic = graphic;
                    item.Hue = hue;
                    item.X = x;
                    item.Y = y;
                    item.Z = z;
                    item.Facet = facet;

                    items.Add(item);
                }
            }

            return true;
        }

        private static bool Int(
            JsonElement entry,
            string name,
            int index,
            bool required,
            out int value,
            ref string error)
        {
            value = 0;

            if (!TryGet(entry, name, out JsonElement element))
            {
                if (required)
                {
                    error = "Item " + index + " has no " + name + ".";
                    return false;
                }

                return true;
            }

            if (element.ValueKind != JsonValueKind.Number ||
                !element.TryGetInt32(out value))
            {
                error = "Item " + index + ": " + name + " is not a whole number.";
                return false;
            }

            return true;
        }

        //
        // Holds every value inside the range an item packet can carry. A facet
        // of -1 is refused: the plugin writes -1 only when the client did not
        // know the map, and an item without a facet cannot be placed.
        //
        public static bool Validate(List<WandaItem> items, out string error)
        {
            error = null;

            if (items == null || items.Count == 0)
            {
                error = "The scene has no items.";
                return false;
            }

            if (items.Count > MaxItems)
            {
                error = "The scene has more than " + MaxItems + " items.";
                return false;
            }

            for (int i = 0; i < items.Count; i++)
            {
                WandaItem item = items[i];
                string at = "Item " + (i + 1) + ": ";

                if (item.Facet < 0 || item.Facet > 255)
                {
                    error = at + "facet " + item.Facet +
                            " is out of range (0-255). Save the scene again in Wanda so each item records the facet.";
                    return false;
                }

                if (item.Graphic < 1 || item.Graphic > 0xFFFF)
                {
                    error = at + "graphic " + item.Graphic +
                            " is out of range (1-65535).";
                    return false;
                }

                if (item.Hue < 0 || item.Hue > 0xFFFF)
                {
                    error = at + "hue " + item.Hue +
                            " is out of range (0-65535).";
                    return false;
                }

                if (item.X < 0 || item.X > 0xFFFF || item.Y < 0 || item.Y > 0xFFFF)
                {
                    error = at + "position " + item.X + "," + item.Y +
                            " is out of range (0-65535).";
                    return false;
                }

                if (item.Z < -128 || item.Z > 127)
                {
                    error = at + "z " + item.Z + " is out of range (-128 to 127).";
                    return false;
                }
            }

            return true;
        }

        //
        // The one stored shape: indented, CRLF, ASCII, one line per item.
        //
        public static string Serialize(WandaScene scene)
        {
            var text = new StringBuilder();

            text.Append("{\r\n");
            text.Append("  \"version\": 1,\r\n");
            text.Append("  \"kind\": \"decoration\",\r\n");
            text.Append("  \"id\": ").Append(Quote(scene.Id)).Append(",\r\n");
            text.Append("  \"name\": ").Append(Quote(scene.Name)).Append(",\r\n");
            text.Append("  \"uploadedAt\": ").Append(Quote(scene.UploadedAt)).Append(",\r\n");
            text.Append("  \"uploadedBy\": ").Append(Quote(scene.UploadedBy)).Append(",\r\n");
            text.Append("  \"items\": [");

            for (int i = 0; i < scene.Items.Count; i++)
            {
                WandaItem item = scene.Items[i];

                text.Append(i > 0 ? ",\r\n" : "\r\n");
                text.Append("    { \"facet\": ").Append(item.Facet.ToString(CultureInfo.InvariantCulture));
                text.Append(", \"graphic\": ").Append(item.Graphic.ToString(CultureInfo.InvariantCulture));
                text.Append(", \"hue\": ").Append(item.Hue.ToString(CultureInfo.InvariantCulture));
                text.Append(", \"x\": ").Append(item.X.ToString(CultureInfo.InvariantCulture));
                text.Append(", \"y\": ").Append(item.Y.ToString(CultureInfo.InvariantCulture));
                text.Append(", \"z\": ").Append(item.Z.ToString(CultureInfo.InvariantCulture));
                text.Append(" }");
            }

            text.Append(scene.Items.Count > 0 ? "\r\n  ]\r\n}\r\n" : "]\r\n}\r\n");

            return text.ToString();
        }

        public static bool Save(WandaScene scene)
        {
            if (scene == null || !IsValidId(scene.Id))
            {
                return false;
            }

            System.IO.Directory.CreateDirectory(Directory);

            string file = PathOf(scene.Id);
            string temporary = file + ".tmp";

            File.WriteAllText(temporary, Serialize(scene), new UTF8Encoding(false));
            File.Move(temporary, file, true);

            scene.FilePath = file;

            return true;
        }

        public static bool Delete(string id)
        {
            if (!IsValidId(id))
            {
                return false;
            }

            string file = PathOf(id);

            if (!File.Exists(file))
            {
                return false;
            }

            File.Delete(file);

            return true;
        }

        //
        // The facets a scene uses, sorted, for the list: "1" or "1, 2".
        //
        public static string Facets(WandaScene scene)
        {
            SortedSet<int> facets = new SortedSet<int>();

            foreach (WandaItem item in scene.Items)
            {
                facets.Add(item.Facet);
            }

            return String.Join(", ", facets.Select(f => f.ToString(CultureInfo.InvariantCulture)));
        }

        private static string Quote(string value)
        {
            // JsonSerializer escapes every non-ASCII character, so the stored
            // file stays ASCII whatever the scene name holds.
            return JsonSerializer.Serialize(value ?? String.Empty);
        }

        private static bool TryGet(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in obj.EnumerateObject())
                {
                    if (String.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }
    }
}
