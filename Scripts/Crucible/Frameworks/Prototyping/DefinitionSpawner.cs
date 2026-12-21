// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using Server.Crucible.Frameworks.Diagnostics;
using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Consumer for encyclopedia definitions.
    //
    // A definition inherits a compiled type, so building one is:
    // instantiate the base type, apply overrides, add capabilities,
    // remove suppressed ones, top up the rolls a constructor left
    // behind, pack any authored loot, and record provenance.
    //
    // Two callers share this:
    //   - the Prototyping Lab / [PrototypeSpawn, which also places it
    //   - JsonSpawnerEngine, where a spawn node's template may be a
    //     definition id instead of a class name
    //
    // Must be called on the game thread.
    //
    public static class DefinitionSpawner
    {
        public const string FolderName = "Encyclopedia";

        public static string StorageDirectory =>
            Path.Combine(Core.BaseDirectory, FolderName);

        //
        // Every kind has its own folder, so a quest is not listed beside the
        // creature it sends you to kill. The names are the kind plus an "s".
        //
        // Only the kinds that have a writer appear here: the Lab writes
        // creatures and items, the quest engine writes quests.
        //
        // Events also live in a folder of their own, but not through this
        // table: EventDefinition.Directory owns Encyclopedia/events/ and
        // nothing else writes there. There is no encounter tooling yet, so
        // there is no encounters folder.
        //
        // A kind that is not named here is written in the folder itself,
        // which is where every kind lived before the split.
        //
        public static string FolderForKind(string kind)
        {
            if (Same(kind, "creature"))
            {
                return "creatures";
            }

            if (Same(kind, "item"))
            {
                return "items";
            }

            if (Same(kind, "quest"))
            {
                return "quests";
            }

            return string.Empty;
        }

        public static string KindDirectory(string kind)
        {
            string folder = FolderForKind(kind);

            return folder.Length == 0
                ? StorageDirectory
                : Path.Combine(StorageDirectory, folder);
        }

        //
        // Where a definition document may be, in the order the search
        // uses: the kind folders first, then the folder itself, which still
        // holds documents written before the split.
        //
        // events/ is deliberately absent. The event engine owns that folder,
        // its documents are not definitions, and neither the Lab nor the
        // content registry may list them.
        //
        public static List<string> DocumentDirectories()
        {
            var directories = new List<string>();

            directories.Add(KindDirectory("creature"));
            directories.Add(KindDirectory("item"));
            directories.Add(KindDirectory("quest"));
            directories.Add(StorageDirectory);

            return directories;
        }

        //
        // Every definition document, sorted by path, one entry per id: a
        // document found in its kind folder hides a stale copy of the same
        // id in the folder itself.
        //
        public static List<string> DocumentFiles()
        {
            var files = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string directory in DocumentDirectories())
            {
                if (!System.IO.Directory.Exists(directory))
                {
                    continue;
                }

                foreach (string file in
                         System.IO.Directory.GetFiles(directory, "*.json"))
                {
                    if (seen.Add(Path.GetFileNameWithoutExtension(file)))
                    {
                        files.Add(file);
                    }
                }
            }

            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        //
        // The full path of a definition document, or null when there is
        // none. The id must already be free of path separators.
        //
        public static string FindFile(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            foreach (string directory in DocumentDirectories())
            {
                string candidate = Path.Combine(directory, id + ".json");

                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        // ============================================================
        //  LOOKUP
        // ============================================================

        //
        // Definition ids are file names, so "Orc" (a class) and
        // "ubersquirrel" (a definition) are told apart by the file.
        //
        public static bool TryFind(string templateName, out string path)
        {
            path = null;

            if (string.IsNullOrWhiteSpace(templateName))
            {
                return false;
            }

            string id = templateName.Trim().ToLowerInvariant();

            if (id.Length == 0 ||
                id.IndexOf('/') >= 0 ||
                id.IndexOf('\\') >= 0)
            {
                return false;
            }

            path = FindFile(id);

            return path != null;
        }

        public static List<string> DefinitionIds()
        {
            var ids = new List<string>();

            foreach (string file in DocumentFiles())
            {
                ids.Add(Path.GetFileNameWithoutExtension(file));
            }

            return ids;
        }

        //
        // The "kind" a definition document declares ("item" or
        // "creature"), or an empty string when it declares neither or
        // cannot be read. Callers that only need to filter or label a list
        // must not build the entity to find out.
        //
        public static string DefinitionKind(string templateName)
        {
            if (!TryFind(templateName, out string path))
            {
                return string.Empty;
            }

            try
            {
                using (JsonDocument document =
                       JsonDocument.Parse(File.ReadAllText(path)))
                {
                    return String(document.RootElement, "kind");
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        public static bool IsItemDefinition(string path)
        {
            try
            {
                using (JsonDocument document =
                       JsonDocument.Parse(File.ReadAllText(path)))
                {
                    return Same(String(document.RootElement, "kind"), "item");
                }
            }
            catch
            {
                return false;
            }
        }

        //
        // The display name a definition document declares.
        //
        // Callers that only need a label - a quest reward listed in a gump
        // is the first one - must not build the entity to find out what it
        // is called.
        //
        public static string DefinitionName(string templateName)
        {
            if (TryFind(templateName, out string path))
            {
                try
                {
                    using (JsonDocument document =
                           JsonDocument.Parse(File.ReadAllText(path)))
                    {
                        string name = String(document.RootElement, "name");

                        if (name.Length > 0)
                        {
                            return name;
                        }
                    }
                }
                catch
                {
                    // A broken document is reported when it is built.
                }
            }

            return templateName;
        }

        // ============================================================
        //  FACTORY (spawn engine entry point)
        // ============================================================

        //
        // Returns false when the name is not a definition, which tells
        // the caller to fall back to a compiled type name. Returns true
        // with entity == null when it is a definition but could not be
        // built, so a broken definition is reported instead of being
        // silently treated as an unknown class.
        //
        public static bool TryCreateDefinitionEntity(
            string templateName,
            out object entity,
            out string error,
            bool allowUnique = false)
        {
            entity = null;
            error = null;

            if (!TryFind(templateName, out string path))
            {
                return false;
            }

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                error = "Definition could not be read: " + ex.Message;
                return true;
            }

            using (document)
            {
                JsonElement root = document.RootElement;
                var result = new SpawnResult();

                if (!allowUnique &&
                    UniqueGuard(root, result))
                {
                    error = result.Error;
                    return true;
                }

                entity = Same(String(root, "kind"), "item")
                    ? BuildItem(root, result)
                    : (object)BuildCreature(root, result);

                //
                // A command user sees warnings in the client; a spawn
                // node builds silently, so report them on the console.
                //
                foreach (string warning in result.Warnings)
                {
                    Console.WriteLine(
                        $"[Definition] {Path.GetFileName(path)}: {warning}");
                }

                error = result.Error;
                return true;
            }
        }

        // ============================================================
        //  SPAWN (lab order: build + place)
        // ============================================================

        public static SpawnResult Spawn(
            string definitionPath,
            Mobile near,
            Map map,
            Point3D? requested,
            bool aggro,
            bool allowUnique = false)
        {
            var result = new SpawnResult();

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(File.ReadAllText(definitionPath));
            }
            catch (Exception ex)
            {
                result.Error = "Definition could not be read: " + ex.Message;
                return result;
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                LogDefinition(definitionPath, root);

                if (!allowUnique &&
                    UniqueGuard(root, result))
                {
                    return result;
                }

                if (Same(String(root, "kind"), "item"))
                {
                    return PlaceItem(root, near, map, requested, result);
                }

                BaseCreature creature = BuildCreature(root, result);

                if (creature == null)
                {
                    return result;
                }

                try
                {
                    Map targetMap = map ?? near?.Map ?? Map.Felucca;

                    Point3D center = requested ??
                        (near != null
                            ? near.Location
                            : new Point3D(0, 0, 0));

                    Point3D location = FindLocation(center, targetMap);

                    creature.MoveToWorld(location, targetMap);

                    if (aggro && near != null && !creature.Deleted)
                    {
                        creature.Combatant = near;
                    }

                    result.Ok = true;
                    result.Serial = creature.Serial.Value;
                    result.Name = creature.Name;
                    result.Map = targetMap.Name;
                    result.X = creature.X;
                    result.Y = creature.Y;
                    result.Z = creature.Z;
                    result.Hits = creature.Hits;
                    result.HitsMax = creature.HitsMax;
                    result.Stam = creature.Stam;
                    result.StamMax = creature.StamMax;
                    result.Mana = creature.Mana;
                    result.ManaMax = creature.ManaMax;
                    result.DamageMin = creature.DamageMin;
                    result.DamageMax = creature.DamageMax;
                }
                catch (Exception ex)
                {
                    result.Error = "Spawn failed: " + ex.Message;

                    try
                    {
                        creature.Delete();
                    }
                    catch
                    {
                        // Nothing more to do.
                    }
                }
            }

            return result;
        }

        // ============================================================
        //  BUILD
        // ============================================================

        private static BaseCreature BuildCreature(
            JsonElement root,
            SpawnResult result)
        {
            string definitionName = String(root, "name");
            string baseTypeName = String(root, "baseType");

            if (baseTypeName.Length == 0)
            {
                result.Error = "Definition has no base type.";
                return null;
            }

            Type type = ScriptCompiler.FindTypeByName(baseTypeName);

            if (type == null)
            {
                result.Error = $"Base type '{baseTypeName}' does not exist.";
                return null;
            }

            if (!typeof(BaseCreature).IsAssignableFrom(type))
            {
                result.Error =
                    $"'{baseTypeName}' is not a creature. Use kind 'item' " +
                    "with an item base type, or pick a creature.";
                return null;
            }

            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
            {
                result.Error =
                    $"'{baseTypeName}' cannot be instantiated " +
                    "(abstract, generic, or no parameterless constructor).";
                return null;
            }

            BaseCreature creature;

            try
            {
                creature = (BaseCreature)Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                result.Error = $"'{baseTypeName}' failed to construct: {ex.Message}";
                return null;
            }

            try
            {
                ApplyOverrides(creature, type, root, result);

                //
                // An explicit CorpseNameOverride is an author decision and
                // must survive the automatic name-derived label below.
                //
                string explicitCorpseName = creature.CorpseNameOverride;
                bool authoredName =
                    ApplyName(creature, root, definitionName, AssignedName(root));

                //
                // Graph nodes that describe the creature itself - stats,
                // skills, resistances, AI, identity, taming, mount and loot -
                // run here, in graph order, with the new creature as
                // their target. Dropping a node in is enough; no wiring
                // is required for it to take effect.
                //
                PrototypeGraph graph = PrototypeGraph.Parse(root);

                graph.ApplyCreature(creature, result);

                //
                // The compiled base type's [CorpseName] describes the base
                // creature, not this definition. Only an authored name gets
                // a derived corpse label; a name drawn for a human, elf or
                // gargoyle body keeps the base type's corpse wording.
                //
                if (authoredName &&
                    string.IsNullOrWhiteSpace(explicitCorpseName) &&
                    string.IsNullOrWhiteSpace(creature.CorpseNameOverride))
                {
                    creature.CorpseNameOverride =
                        Corpse.ComposeCorpseName(creature.Name);
                }

                ApplyCapabilities(creature, root, result);
                ApplySuppressions(creature, root, result);

                //
                // Definitions set seeds (HitsMaxSeed, StamMaxSeed,
                // ManaMaxSeed). Those change the cap only: the current
                // values keep whatever the base constructor rolled, so
                // a 440-hit creature arrived with the squirrel's 42-50.
                // A fresh spawn starts full.
                //
                creature.Hits = creature.HitsMax;
                creature.Stam = creature.StamMax;
                creature.Mana = creature.ManaMax;

                AttachDefinition(creature, root);
                AttachGraph(creature, graph, root, result);

                return creature;
            }
            catch (Exception ex)
            {
                result.Error = "Build failed: " + ex.Message;

                try
                {
                    creature.Delete();
                }
                catch
                {
                    // Nothing more to do.
                }

                return null;
            }
        }

        private static Item BuildItem(JsonElement root, SpawnResult result)
        {
            string definitionName = String(root, "name");
            string baseTypeName = String(root, "baseType");

            if (baseTypeName.Length == 0)
            {
                result.Error = "Definition has no base type.";
                return null;
            }

            Type type = ScriptCompiler.FindTypeByName(baseTypeName);

            if (type == null)
            {
                result.Error = $"Base type '{baseTypeName}' does not exist.";
                return null;
            }

            if (!typeof(Item).IsAssignableFrom(type))
            {
                result.Error =
                    $"'{baseTypeName}' is not an item. Use kind 'creature' " +
                    "with a creature base type, or pick an item.";
                return null;
            }

            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
            {
                result.Error =
                    $"'{baseTypeName}' cannot be instantiated " +
                    "(abstract, generic, or no parameterless constructor).";
                return null;
            }

            Item item;

            try
            {
                item = (Item)Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                result.Error = $"'{baseTypeName}' failed to construct: {ex.Message}";
                return null;
            }

            try
            {
                ApplyOverrides(item, type, root, result);
                ApplyName(item, root, definitionName, AssignedName(root));

                PrototypeGraph graph = PrototypeGraph.Parse(root);

                graph.ApplyItem(item, result);

                AttachDefinition(item, root);
                AttachGraph(item, graph, root, result);

                return item;
            }
            catch (Exception ex)
            {
                result.Error = "Build failed: " + ex.Message;

                try
                {
                    item.Delete();
                }
                catch
                {
                    // Nothing more to do.
                }

                return null;
            }
        }

        private static SpawnResult PlaceItem(
            JsonElement root,
            Mobile near,
            Map map,
            Point3D? requested,
            SpawnResult result)
        {
            Item item = BuildItem(root, result);

            if (item == null)
            {
                return result;
            }

            try
            {
                Map targetMap = map ?? near?.Map ?? Map.Felucca;

                Point3D center = requested ??
                    (near != null
                        ? near.Location
                        : new Point3D(0, 0, 0));

                Point3D location = FindLocation(center, targetMap);

                item.MoveToWorld(location, targetMap);

                result.Ok = true;
                result.Serial = item.Serial.Value;
                result.Name = item.Name ?? item.GetType().Name;
                result.Map = targetMap.Name;
                result.X = item.X;
                result.Y = item.Y;
                result.Z = item.Z;
            }
            catch (Exception ex)
            {
                result.Error = "Spawn failed: " + ex.Message;

                try
                {
                    item.Delete();
                }
                catch
                {
                    // Nothing more to do.
                }
            }

            return result;
        }

        private static void ApplyOverrides(
            object target,
            Type type,
            JsonElement root,
            SpawnResult result)
        {
            foreach (KeyValuePair<string, string> pair in Overrides(root))
            {
                if (!PrototypeApi.IsSafeOverride(pair.Key))
                {
                    result.Warnings.Add(
                        $"Property '{pair.Key}' is not in the safe override list.");
                    continue;
                }

                //
                // A dotted key reaches into an attribute set the base type
                // owns ("Attributes.SpellChanneling"), which is the only
                // way to express an item-only property: it has no flat
                // property of its own.
                //
                if (!PrototypeApi.TryFindProperty(
                        type,
                        pair.Key,
                        out PropertyInfo property,
                        out _) ||
                    !property.CanWrite)
                {
                    result.Warnings.Add(
                        $"No writable property '{pair.Key}' on {type.Name}.");
                    continue;
                }

                if (!PrototypeApi.TrySetProperty(
                        target,
                        pair.Key,
                        pair.Value,
                        out string error))
                {
                    result.Warnings.Add(
                        $"Property '{pair.Key}': {error}");
                }
            }
        }

        //
        // A name is either assigned or drawn; there is no third case.
        //
        // Assigned means the author named the creature: an "overrides"
        // Name entry, or the Name field of a creature.identity /
        // item.identity node. That value is used as written. Otherwise a
        // human, elf or gargoyle body draws from Data/names.xml, and any
        // other creature keeps the definition's name.
        //
        // Reading the graph's identity node here, rather than relying on
        // the build pass to set it afterwards, keeps the two channels in
        // one place: the name cannot be lost to node order, and a
        // definition that names its NPC never gets a random name first.
        //
        private static string AssignedName(JsonElement root)
        {
            foreach (KeyValuePair<string, string> pair in Overrides(root))
            {
                if (Same(pair.Key, "Name") &&
                    !string.IsNullOrWhiteSpace(pair.Value))
                {
                    return pair.Value.Trim();
                }
            }

            if (!root.TryGetProperty("nodes", out JsonElement nodes) ||
                nodes.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (JsonElement node in nodes.EnumerateArray())
            {
                if (node.ValueKind != JsonValueKind.Object ||
                    !node.TryGetProperty("type", out JsonElement type) ||
                    type.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string typeName = type.GetString();

                if (!Same(typeName, "creature.identity") &&
                    !Same(typeName, "item.identity"))
                {
                    continue;
                }

                if (!node.TryGetProperty("props", out JsonElement props) ||
                    props.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (JsonProperty property in props.EnumerateObject())
                {
                    if (Same(property.Name, "name") &&
                        property.Value.ValueKind == JsonValueKind.String)
                    {
                        string name = property.Value.GetString();

                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            return name.Trim();
                        }
                    }
                }
            }

            return null;
        }

        //
        // Returns true when the name came from the definition (an assigned
        // name or its fallback label), and false when a body name was drawn
        // randomly. Only the former should drive the corpse label.
        //
        private static bool ApplyName(
            object target,
            JsonElement root,
            string definitionName,
            string assignedName)
        {
            if (!string.IsNullOrWhiteSpace(assignedName))
            {
                if (target is Mobile assignedMobile)
                {
                    assignedMobile.Name = assignedName;
                }
                else if (target is Item assignedItem)
                {
                    assignedItem.Name = assignedName;
                }

                return true;
            }

            if (target is Mobile bodyMobile &&
                TryBodyName(bodyMobile, out string bodyName))
            {
                bodyMobile.Name = bodyName;
                return false;
            }

            if (definitionName.Length == 0)
            {
                return false;
            }

            if (target is Mobile mobile)
            {
                mobile.Name = definitionName;
            }
            else if (target is Item item)
            {
                item.Name = definitionName;
            }

            return true;
        }

        //
        // Data/names.xml carries "male" and "female" for human bodies and
        // "Elf Male", "Gargoyle Female" and so on for the other races, all
        // matched by NameList case-insensitively.
        //
        private static bool TryBodyName(Mobile mobile, out string name)
        {
            name = null;

            if (mobile == null)
            {
                return false;
            }

            string gender = mobile.Female ? "Female" : "Male";
            string list;

            if (mobile.Body.IsGargoyle || mobile.Race == Race.Gargoyle)
            {
                list = "Gargoyle " + gender;
            }
            else if (mobile.Race == Race.Elf)
            {
                list = "Elf " + gender;
            }
            else if (mobile.Body.IsHuman)
            {
                list = gender;
            }
            else
            {
                return false;
            }

            name = NameList.RandomName(list);

            if (string.IsNullOrWhiteSpace(name) && list != gender)
            {
                name = NameList.RandomName(gender);
            }

            return !string.IsNullOrWhiteSpace(name);
        }

        private static void AttachDefinition(object target, JsonElement root)
        {
            string id = String(root, "id");

            if (id.Length == 0)
            {
                return;
            }

            try
            {
                XmlAttach.AttachTo(
                    target,
                    new PrototypeAttachment(id, String(root, "name")));
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] Could not attach '{id}': {ex.Message}");
            }
        }

        private static void AttachGraph(
            object target,
            PrototypeGraph graph,
            JsonElement root,
            SpawnResult result)
        {
            if (graph == null || graph.IsEmpty || !graph.EventTypes.Any())
            {
                return;
            }

            string id = String(root, "id");

            if (id.Length == 0)
            {
                return;
            }

            try
            {
                XmlAttach.AttachTo(target, new PrototypeGraphAttachment(id));

                List<XmlAttachment> attached =
                    XmlAttach.FindAttachments(target);

                CrucibleLog.Detail(
                    $"[Graph] {id}: events bound to {target.GetType().Name}; " +
                    $"{attached?.Count ?? 0} attachment(s) listed right after.");
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"Graph events not bound: {ex.Message}");
            }
        }

        private static void ApplyCapabilities(
            BaseCreature creature,
            JsonElement root,
            SpawnResult result)
        {
            foreach (string id in Strings(root, "capabilities"))
            {
                if (ApplySpecial(creature, id) ||
                    ApplyWeapon(creature, id) ||
                    ApplyArea(creature, id))
                {
                    continue;
                }

                result.Warnings.Add($"Unknown capability '{id}'.");
            }
        }

        private static bool ApplySpecial(BaseCreature creature, string id)
        {
            SpecialAbility ability = SpecialAbility.Abilities
                .FirstOrDefault(
                    candidate => candidate != null &&
                                 Same(candidate.GetType().Name, id));

            if (ability == null)
            {
                return false;
            }

            creature.SetSpecialAbility(ability);
            return true;
        }

        private static bool ApplyWeapon(BaseCreature creature, string id)
        {
            WeaponAbility ability = WeaponAbility.Abilities
                .FirstOrDefault(
                    candidate => candidate != null &&
                                 Same(candidate.GetType().Name, id));

            if (ability == null)
            {
                return false;
            }

            creature.SetWeaponAbility(ability);
            return true;
        }

        private static bool ApplyArea(BaseCreature creature, string id)
        {
            AreaEffect effect = AreaEffect.Effects
                .FirstOrDefault(
                    candidate => candidate != null &&
                                 Same(candidate.GetType().Name, id));

            if (effect == null)
            {
                return false;
            }

            creature.SetAreaEffect(effect);
            return true;
        }

        private static void ApplySuppressions(
            BaseCreature creature,
            JsonElement root,
            SpawnResult result)
        {
            List<string> suppressed = Strings(root, "suppress");

            if (suppressed.Count == 0 || creature.AbilityProfile == null)
            {
                return;
            }

            foreach (string id in suppressed)
            {
                bool removed = false;

                foreach (SpecialAbility ability in
                         creature.AbilityProfile
                             .EnumerateSpecialAbilities()
                             .ToArray())
                {
                    if (Same(ability.GetType().Name, id))
                    {
                        creature.RemoveSpecialAbility(ability);
                        removed = true;
                    }
                }

                WeaponAbility[] weapons =
                    creature.AbilityProfile.WeaponAbilities;

                if (weapons != null)
                {
                    foreach (WeaponAbility ability in weapons.ToArray())
                    {
                        if (Same(ability.GetType().Name, id))
                        {
                            creature.RemoveWeaponAbility(ability);
                            removed = true;
                        }
                    }
                }

                AreaEffect[] areas = creature.AbilityProfile.AreaEffects;

                if (areas != null)
                {
                    foreach (AreaEffect effect in areas.ToArray())
                    {
                        if (Same(effect.GetType().Name, id))
                        {
                            creature.RemoveAreaEffect(effect);
                            removed = true;
                        }
                    }
                }

                if (!removed)
                {
                    result.Warnings.Add(
                        $"Nothing to suppress for '{id}'.");
                }
            }
        }

        //
        // Public because a quest ambush places creatures at a document
        // location and must use the same tile check the spawner does.
        //
        //
        // A unique definition allows one live instance. The unique spawner
        // itself passes allowUnique when it is the one placing the next copy;
        // every hand, command and spawn-node path stops here instead of
        // creating a duplicate that the next world load would leave behind.
        //
        private static bool UniqueGuard(JsonElement root, SpawnResult result)
        {
            string id = String(root, "id").Trim().ToLowerInvariant();

            if (id.Length == 0 ||
                !UniqueSpawns.IsUnique(id) ||
                !UniqueSpawns.TryGetExisting(id, out Mobile existing))
            {
                return false;
            }

            result.Error =
                $"Definition '{id}' is unique and already exists in the " +
                $"world (serial 0x{existing.Serial.Value:X}).";

            return true;
        }

        public static Point3D FindLocation(Point3D center, Map map)
        {
            for (int attempt = 0; attempt < 24; attempt++)
            {
                int x = center.X + Utility.RandomMinMax(-3, 3);
                int y = center.Y + Utility.RandomMinMax(-3, 3);

                if (x < 0 || y < 0 || x >= map.Width || y >= map.Height)
                {
                    continue;
                }

                int z = map.GetAverageZ(x, y);

                if (map.CanFit(x, y, z, 16, false, false))
                {
                    return new Point3D(x, y, z);
                }

                if (map.CanFit(x, y, center.Z, 16, false, false))
                {
                    return new Point3D(x, y, center.Z);
                }
            }

            return center;
        }

        private static void LogDefinition(string path, JsonElement root)
        {
            CrucibleLog.Detail(
                $"[Definition] '{String(root, "id")}' from {path} " +
                $"(saved {File.GetLastWriteTime(path):HH:mm:ss}), " +
                $"base={String(root, "baseType")}.");
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(
                left,
                right,
                StringComparison.OrdinalIgnoreCase);
        }

        private static string String(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static Dictionary<string, string> Overrides(JsonElement root)
        {
            var values = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            if (!root.TryGetProperty("overrides", out JsonElement overrides) ||
                overrides.ValueKind != JsonValueKind.Object)
            {
                return values;
            }

            foreach (JsonProperty property in overrides.EnumerateObject())
            {
                values[property.Name] = property.Value.ValueKind ==
                                        JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ToString();
            }

            return values;
        }

        private static List<string> Strings(JsonElement root, string name)
        {
            var values = new List<string>();

            if (!root.TryGetProperty(name, out JsonElement array) ||
                array.ValueKind != JsonValueKind.Array)
            {
                return values;
            }

            foreach (JsonElement entry in array.EnumerateArray())
            {
                string value = entry.ValueKind == JsonValueKind.String
                    ? entry.GetString() ?? string.Empty
                    : entry.ValueKind == JsonValueKind.Object
                        ? String(entry, "id")
                        : string.Empty;

                if (value.Length > 0)
                {
                    values.Add(value);
                }
            }

            return values;
        }

    }

    public sealed class SpawnResult
    {
        public bool Ok { get; set; }

        public string Error { get; set; }

        public int Serial { get; set; }

        public string Name { get; set; }

        public string Map { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }

        public int Hits { get; set; }

        public int HitsMax { get; set; }

        public int Stam { get; set; }

        public int StamMax { get; set; }

        public int Mana { get; set; }

        public int ManaMax { get; set; }

        public int DamageMin { get; set; }

        public int DamageMax { get; set; }

        public int LootItems { get; set; }

        public List<string> Warnings { get; } = new List<string>();
    }
}
