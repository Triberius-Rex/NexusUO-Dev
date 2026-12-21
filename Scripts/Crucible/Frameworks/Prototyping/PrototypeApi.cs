// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Diagnostics;
using Server.Crucible.Kestrel;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Encyclopedia storage for the Prototyping Lab.
    //
    // A definition is an overlay on a compiled type, not a replacement
    // for it: "Bloodfang Chieftain" inherits Orc, overrides a few
    // properties, adds capabilities and may suppress inherited ones.
    // The compiled class stays the behaviour substrate, so overrides in
    // Orc.cs (AI, OnDeath, loot) still run.
    //
    // Nothing here instantiates world content except the spawn route,
    // which runs its work on the game thread. The rest only reads types
    // to describe them and stores authored JSON, so it is safe to use
    // while the shard is running.
    //
    public sealed class PrototypeApi : IKestrelApi
    {
        private const string Prefix = "/api/proto/";
        private const int MaxBodyBytes = 2 * 1024 * 1024;

        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        //
        // The curated list of properties a definition's overrides may set.
        // These are the identity, preview, stat and damage fields authors
        // actually use, plus the basic item fields and the item attribute
        // groups. Anything else - Serial, Map, Blessed, AccessLevel,
        // Location - is refused at validation and skipped at spawn.
        //
        private static readonly HashSet<string> SafeOverrides =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Name",
                "Title",
                "TribeOverride",
                "AI",
                "CorpseNameOverride",
                "BodyValue",
                "Female",
                "Hue",
                "NameHue",
                "Hits",
                "Stam",
                "Mana",
                "HitsMaxSeed",
                "StamMaxSeed",
                "ManaMaxSeed",
                "Str",
                "Dex",
                "Int",
                "Karma",
                "Fame",
                "VirtualArmor",
                "DamageMin",
                "DamageMax",
                "PhysicalResistanceSeed",
                "FireResistSeed",
                "ColdResistSeed",
                "PoisonResistSeed",
                "EnergyResistSeed",
                "ChaosDamage",
                "PoisonDamage",
                "QuestIds",
                "Amount",
                "Weight",
                "LootType",
                "ItemID",
                "Stackable",
                "QuestItem"
            };

        //
        // Dotted override names are accepted only when the first segment is
        // one of these item attribute groups; the reflection walk still
        // checks the leaf on the base type.
        //
        private static readonly HashSet<string> SafeOverrideGroups =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Attributes",
                "WeaponAttributes",
                "ArmorAttributes",
                "SkillBonuses",
                "AosElementDamages"
            };

        internal static bool IsSafeOverride(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string[] segments = path.Trim().Split('.');

            if (segments.Length == 1)
            {
                return SafeOverrides.Contains(segments[0].Trim());
            }

            if (segments.Length == 2)
            {
                return SafeOverrideGroups.Contains(segments[0].Trim()) &&
                       segments[1].Trim().Length > 0;
            }

            return false;
        }

        //
        // What the Lab can build. Encounters and events have their own
        // systems and their own editors, so a document of those kinds is
        // refused here rather than written where nothing reads it.
        //
        private static readonly string[] Kinds =
        {
            "creature",
            "item"
        };

        private static readonly JsonSerializerOptions WriteOptions =
            new JsonSerializerOptions
            {
                WriteIndented = true
            };

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        private static List<CatalogEntry> _catalog;
        private static readonly object _catalogLock = new object();

        private static List<CapabilityEntry> _capabilities;
        private static readonly object _capabilityLock = new object();

        public string Name => "Prototyping Lab API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            string route = path.Substring(Prefix.Length).Trim('/');

            switch (route)
            {
                case "catalog":
                    await WriteJson(context, GetCatalog());
                    return;

                case "capabilities":
                    await WriteJson(context, new { ok = true, capabilities = Capabilities });
                    return;

                case "nodes":
                    await WriteJson(context, GetNodeRegistry());
                    return;

                case "dependencies":
                    await WriteJson(context, GetDependencies(context));
                    return;

                case "registry":
                    await WriteJson(context, GetRegistrySummary());
                    return;

                case "query":
                    await WriteJson(context, RunQuery(context));
                    return;

                case "impact":
                    await WriteJson(context, GetImpact(context));
                    return;

                case "properties":
                    await HandlePropertiesAsync(context);
                    return;

                case "entries":
                    await WriteJson(context, GetEntryList());
                    return;

                case "entry":
                    await HandleEntryAsync(context);
                    return;

                case "delete":
                    await HandleDeleteAsync(context);
                    return;

                case "export":
                    await HandleExportAsync(context);
                    return;

                case "spawn":
                    await HandleSpawnAsync(context);
                    return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Unknown route." },
                404);
        }

        // ============================================================
        //  TYPE CATALOG
        // ============================================================
        //
        // Every constructible creature and item type, so the editor can
        // offer a base type instead of one node per class.
        //
        private static object GetCatalog()
        {
            List<CatalogEntry> catalog = Catalog;

            return new
            {
                ok = true,
                creatures = catalog
                    .Where(e => e.Kind == "creature")
                    .Select(e => new { e.Name, e.Category })
                    .ToArray(),
                items = catalog
                    .Where(e => e.Kind == "item")
                    .Select(e => new { e.Name, e.Category })
                    .ToArray(),
                count = catalog.Count
            };
        }

        private static List<CatalogEntry> Catalog
        {
            get
            {
                if (_catalog != null)
                {
                    return _catalog;
                }

                lock (_catalogLock)
                {
                    if (_catalog != null)
                    {
                        return _catalog;
                    }

                    var entries = new List<CatalogEntry>();

                    Collect(entries, typeof(BaseCreature), "creature");
                    Collect(entries, typeof(Item), "item");

                    entries.Sort(
                        (a, b) =>
                        {
                            int byKind = string.CompareOrdinal(a.Kind, b.Kind);
                            if (byKind != 0)
                            {
                                return byKind;
                            }

                            int byCategory =
                                string.CompareOrdinal(a.Category, b.Category);

                            return byCategory != 0
                                ? byCategory
                                : string.CompareOrdinal(a.Name, b.Name);
                        });

                    _catalog = entries;

                    return _catalog;
                }
            }
        }

        private static void Collect(
            List<CatalogEntry> into,
            Type baseType,
            string kind)
        {
            Assembly[] assemblies;

            try
            {
                assemblies = ScriptCompiler.Assemblies;
            }
            catch
            {
                assemblies = null;
            }

            if (assemblies == null || assemblies.Length == 0)
            {
                assemblies = new[] { baseType.Assembly };
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (Assembly assembly in assemblies.Distinct())
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types
                        .Where(t => t != null)
                        .ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (!IsAuthorable(type, baseType))
                    {
                        continue;
                    }

                    if (!seen.Add(type.FullName))
                    {
                        continue;
                    }

                    into.Add(
                        new CatalogEntry(
                            type.Name,
                            kind,
                            CategoryOf(type)));
                }
            }
        }

        private static bool IsAuthorable(Type type, Type baseType)
        {
            return type != null &&
                   type.IsClass &&
                   !type.IsAbstract &&
                   !type.IsGenericType &&
                   type.FullName != null &&
                   type.IsVisible &&
                   baseType.IsAssignableFrom(type) &&
                   type != baseType &&
                   type.GetConstructor(Type.EmptyTypes) != null;
        }

        private static string CategoryOf(Type type)
        {
            if (typeof(BaseMount).IsAssignableFrom(type))
            {
                return "Mount";
            }

            if (typeof(BaseVendor).IsAssignableFrom(type))
            {
                return "Vendor";
            }

            if (typeof(BaseHire).IsAssignableFrom(type))
            {
                return "Hireable";
            }

            if (typeof(BaseChampion).IsAssignableFrom(type))
            {
                return "Boss";
            }

            if (typeof(BaseCreature).IsAssignableFrom(type))
            {
                return "Creature";
            }

            if (typeof(BaseAddon).IsAssignableFrom(type) ||
                typeof(AddonComponent).IsAssignableFrom(type))
            {
                return "Addon";
            }

            if (typeof(BaseWeapon).IsAssignableFrom(type))
            {
                return "Weapon";
            }

            if (typeof(BaseArmor).IsAssignableFrom(type))
            {
                return "Armor";
            }

            if (typeof(BaseJewel).IsAssignableFrom(type))
            {
                return "Jewelry";
            }

            if (typeof(BaseClothing).IsAssignableFrom(type))
            {
                return "Clothing";
            }

            if (typeof(Container).IsAssignableFrom(type))
            {
                return "Container";
            }

            if (typeof(BaseTool).IsAssignableFrom(type))
            {
                return "Tool";
            }

            if (typeof(BasePotion).IsAssignableFrom(type))
            {
                return "Potion";
            }

            return "Item";
        }

        // ============================================================
        //  CAPABILITIES
        // ============================================================
        //
        // The stock ability families the engine already dispatches from
        // BaseCreature: special (think / approach / melee / spell),
        // weapon abilities and area effects. A definition names them by
        // class name, which is what SetSpecialAbility / SetWeaponAbility
        // take today.
        //
        private static List<CapabilityEntry> Capabilities
        {
            get
            {
                if (_capabilities != null)
                {
                    return _capabilities;
                }

                lock (_capabilityLock)
                {
                    if (_capabilities != null)
                    {
                        return _capabilities;
                    }

                    var list = new List<CapabilityEntry>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    Add(list, seen, "special", SpecialAbility.Abilities);
                    Add(list, seen, "weapon", WeaponAbility.Abilities);
                    Add(list, seen, "area", AreaEffect.Effects);

                    list.Sort(
                        (a, b) => string.CompareOrdinal(a.Id, b.Id));

                    _capabilities = list;

                    return _capabilities;
                }
            }
        }

        private static void Add<T>(
            List<CapabilityEntry> list,
            HashSet<string> seen,
            string family,
            T[] abilities)
        {
            if (abilities == null)
            {
                return;
            }

            foreach (T ability in abilities)
            {
                if (ability == null)
                {
                    continue;
                }

                string id = ability.GetType().Name;

                if (!seen.Add(id))
                {
                    continue;
                }

                list.Add(new CapabilityEntry(id, family));
            }
        }

        private static bool IsKnownCapability(string id)
        {
            return Capabilities.Any(
                c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        // ============================================================
        //  TYPE PROPERTIES
        // ============================================================
        //
        // Describes what a definition inherits: every public, readable
        // property the type exposes, grouped by the class that declares
        // it, with the value a fresh instance carries. That value is
        // what the editor shows as "inherited" until an override exists.
        //
        // A temporary instance is created and deleted; types with heavy
        // constructors are guarded and reported, never allowed to take
        // the request down.
        //
        private static async Task HandlePropertiesAsync(HttpContext context)
        {
            string typeName = context.Request.Query["type"].ToString().Trim();

            if (typeName.Length == 0)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "A type name is required." },
                    400);
                return;
            }

            Type type = ScriptCompiler.FindTypeByName(typeName);

            if (type == null ||
                (!typeof(Mobile).IsAssignableFrom(type) &&
                 !typeof(Item).IsAssignableFrom(type)))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = $"Unknown type '{typeName}'." },
                    404);
                return;
            }

            if (!IsAuthorable(type, typeof(Mobile)) &&
                !IsAuthorable(type, typeof(Item)))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error =
                            $"'{type.Name}' cannot be instantiated as a " +
                            "definition base (abstract, generic, or has no " +
                            "parameterless constructor)."
                    },
                    400);
                return;
            }

            object instance;

            try
            {
                instance = Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = $"'{type.Name}' could not be instantiated: {ex.Message}"
                    },
                    400);
                return;
            }

            try
            {
                var groups = new List<PropertyGroup>();
                var inherited = new List<string>();

                if (instance is BaseCreature creature &&
                    creature.AbilityProfile != null)
                {
                    foreach (SpecialAbility ability in
                             creature.AbilityProfile.EnumerateSpecialAbilities())
                    {
                        AddName(inherited, ability);
                    }

                    WeaponAbility[] weaponAbilities =
                        creature.AbilityProfile.WeaponAbilities;

                    if (weaponAbilities != null)
                    {
                        foreach (WeaponAbility ability in weaponAbilities)
                        {
                            AddName(inherited, ability);
                        }
                    }
                }

                for (Type current = type;
                     current != null && current != typeof(object);
                     current = current.BaseType)
                {
                    var group = new PropertyGroup
                    {
                        Name = current.Name
                    };

                    foreach (PropertyInfo property in current.GetProperties(
                                 BindingFlags.Public |
                                 BindingFlags.Instance |
                                 BindingFlags.DeclaredOnly))
                    {
                        if (!property.CanRead ||
                            property.GetIndexParameters().Length > 0)
                        {
                            continue;
                        }

                        if (!IsSupported(property.PropertyType))
                        {
                            //
                            // A nested attribute set (Attributes and
                            // friends) has no flat property of its own, so
                            // its leaves are listed under a dotted name.
                            //
                            if (IsPropertyGroup(property.PropertyType))
                            {
                                AddGroupProperties(
                                    group,
                                    instance,
                                    property);
                            }

                            continue;
                        }

                        group.Properties.Add(
                            new PropertyEntry
                            {
                                Name = property.Name,
                                Type = FriendlyType(property.PropertyType),
                                Writable = property.CanWrite,
                                Value = ReadValue(instance, property)
                            });
                    }

                    if (group.Properties.Count > 0)
                    {
                        groups.Add(group);
                    }
                }

                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        type = type.Name,
                        kind = typeof(Mobile).IsAssignableFrom(type)
                            ? "creature"
                            : "item",
                        inheritedAbilities = inherited,
                        groups
                    });
            }
            finally
            {
                Delete(instance);
            }
        }

        private static void AddName(List<string> into, object ability)
        {
            if (ability == null)
            {
                return;
            }

            string name = ability.GetType().Name;

            if (!into.Contains(name))
            {
                into.Add(name);
            }
        }

        private static void Delete(object instance)
        {
            try
            {
                switch (instance)
                {
                    case Mobile mobile:
                        mobile.Delete();
                        break;
                    case Item item:
                        item.Delete();
                        break;
                }
            }
            catch
            {
                // A half-constructed instance must never fail the request.
            }
        }

        //
        // A property whose value is one of an item's attribute sets:
        // AosAttributes (Spell Channeling, Cast Speed, stat bonuses),
        // AosWeaponAttributes, AosElementAttributes (damage types),
        // AosArmorAttributes, AosSkillBonuses and the rest. Such a set has
        // no flat property of its own, so the editor lists its leaves under
        // a dotted name and the setter walks the path.
        //
        // The test is deliberately strict: every declared readable property
        // must already be a value type the setter understands. That admits
        // the attribute sets and rejects everything structural, and it also
        // keeps structs such as Point3D out, whose properties cannot be
        // written through a boxed copy.
        //
        private static bool IsPropertyGroup(Type type)
        {
            if (type == null ||
                type.IsValueType ||
                type.IsArray ||
                type.IsGenericType ||
                type == typeof(string) ||
                typeof(Item).IsAssignableFrom(type) ||
                typeof(Mobile).IsAssignableFrom(type))
            {
                return false;
            }

            PropertyInfo[] properties = type.GetProperties(
                BindingFlags.Public |
                BindingFlags.Instance |
                BindingFlags.DeclaredOnly);

            if (properties.Length == 0 || properties.Length > 64)
            {
                return false;
            }

            int leaves = 0;

            foreach (PropertyInfo property in properties)
            {
                if (property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                if (!property.CanRead || !IsSupported(property.PropertyType))
                {
                    return false;
                }

                leaves++;
            }

            return leaves > 0;
        }

        //
        // One level only: a group's own properties are all simple values,
        // so there is nothing further to walk into.
        //
        private static void AddGroupProperties(
            PropertyGroup group,
            object instance,
            PropertyInfo groupProperty)
        {
            object value;

            try
            {
                value = groupProperty.GetValue(instance);
            }
            catch
            {
                return;
            }

            if (value == null)
            {
                return;
            }

            foreach (PropertyInfo property in value.GetType().GetProperties(
                         BindingFlags.Public |
                         BindingFlags.Instance |
                         BindingFlags.DeclaredOnly))
            {
                if (!property.CanRead ||
                    property.GetIndexParameters().Length > 0 ||
                    !IsSupported(property.PropertyType))
                {
                    continue;
                }

                group.Properties.Add(
                    new PropertyEntry
                    {
                        Name = groupProperty.Name + "." + property.Name,
                        Type = FriendlyType(property.PropertyType),
                        Writable = property.CanWrite,
                        Value = ReadValue(value, property)
                    });
            }
        }

        private static bool IsSupported(Type type)
        {
            return type == typeof(string) ||
                   type == typeof(bool) ||
                   type == typeof(int) ||
                   type == typeof(long) ||
                   type == typeof(short) ||
                   type == typeof(byte) ||
                   type == typeof(uint) ||
                   type == typeof(double) ||
                   type == typeof(float) ||
                   type == typeof(decimal) ||
                   type == typeof(TimeSpan) ||
                   type.IsEnum;
        }

        private static string FriendlyType(Type type)
        {
            return type.IsEnum ? "enum" : type.Name.ToLowerInvariant();
        }

        private static string ReadValue(object instance, PropertyInfo property)
        {
            try
            {
                object value = property.GetValue(instance);

                return FormatValue(value);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string FormatValue(object value)
        {
            switch (value)
            {
                case null:
                    return string.Empty;
                case bool flag:
                    return flag ? "true" : "false";
                case TimeSpan span:
                    return span.ToString();
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        // ============================================================
        //  ENTRIES
        // ============================================================

        private static object GetEntryList()
        {
            var entries = new List<EntrySummary>();

            foreach (string file in DefinitionSpawner.DocumentFiles())
            {
                try
                {
                    using (JsonDocument document =
                           JsonDocument.Parse(File.ReadAllText(file)))
                    {
                        JsonElement root = document.RootElement;

                        //
                        // The folder also holds quest documents, which the
                        // quest engine owns. The Lab authors creatures and
                        // items only, so a quest is left out of the list.
                        //
                        if (string.Equals(
                                StringOf(root, "kind"),
                                "quest",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        entries.Add(
                            new EntrySummary
                            {
                                Id = Path.GetFileNameWithoutExtension(file),
                                Name = StringOf(root, "name"),
                                Kind = StringOf(root, "kind"),
                                BaseType = StringOf(root, "baseType"),
                                Capabilities = CountOf(root, "capabilities"),
                                Nodes = CountOf(root, "nodes"),
                                Updated = File.GetLastWriteTimeUtc(file)
                                    .ToString("yyyy-MM-ddTHH:mm:ssZ")
                            });
                    }
                }
                catch
                {
                    // A hand-mangled file must not break the list.
                }
            }

            entries.Sort(
                (a, b) => string.CompareOrdinal(a.Name + a.Id, b.Name + b.Id));

            return new { ok = true, entries };
        }

        private static string StringOf(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : string.Empty;
        }

        private static int CountOf(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Array
                ? value.GetArrayLength()
                : 0;
        }

        private static object GetNodeRegistry()
        {
            NodeRegistry nodes = NodeRegistry.Current;

            List<string> problems = PrototypeGraph.VerifyRegistry();

            //
            // One line per mismatch, logged once per build of the set
            // rather than per request. The page shows the same list, so a
            // maintainer sees it without opening the console.
            //
            if (problems.Count > 0 && _coverageReported != problems.Count)
            {
                _coverageReported = problems.Count;

                foreach (string problem in problems)
                {
                    CrucibleLog.Warn("[NodeRegistry] " + problem);
                }
            }

            return new
            {
                ok = true,
                count = nodes.Count,
                categories = nodes.Categories(),
                coverage = new
                {
                    ok = problems.Count == 0,
                    problems = problems.ToArray()
                },
                nodes = nodes.All()
                    .OrderBy(
                        node => node.Id,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(
                        node => new
                        {
                            id = node.Id,
                            title = node.Title,
                            category = node.Category,
                            description = node.Description,
                            declarative = node.Declarative,
                            pins = node.Pins
                                .OrderBy(pin => pin.Direction)
                                .ThenBy(pin => pin.Index)
                                .Select(
                                    pin => new
                                    {
                                        name = pin.Name,
                                        index = pin.Index,
                                        direction = pin.Direction ==
                                            NodePinDirection.Input
                                                ? "input"
                                                : "output",
                                        kind = pin.Kind
                                    })
                                .ToArray(),
                            properties = node.Properties
                                .Select(PropertyJson)
                                .ToArray()
                        })
                    .ToArray()
            };
        }

        private static int _coverageReported = -1;

        //
        // The editor draws a widget from this and nothing else. `type`
        // names the widget, `source` names a shared vocabulary the page
        // owns (SKILLS, SLAYERS and so on), and `columns` describes a
        // table.
        //
        private static object PropertyJson(NodePropertyDescriptor property)
        {
            return new
            {
                name = property.Name,
                label = property.Label.Length > 0
                    ? property.Label
                    : property.Name,
                type = PropertyTypeName(property.Type),
                required = property.Required,
                defaultValue = property.DefaultValue,
                help = property.Help,
                source = property.Source,
                options = property.Options.ToArray(),
                columns = property.Columns.Select(PropertyJson).ToArray()
            };
        }

        private static string PropertyTypeName(NodePropertyType type)
        {
            switch (type)
            {
                case NodePropertyType.Number:
                    return "number";

                case NodePropertyType.Boolean:
                    return "bool";

                case NodePropertyType.Choice:
                    return "select";

                case NodePropertyType.Table:
                    return "rows";

                case NodePropertyType.TextList:
                    return "textarea";

                case NodePropertyType.Creature:
                    return "creature";

                case NodePropertyType.Item:
                    return "item";

                default:
                    return "text";
            }
        }

        private static object GetDependencies(HttpContext context)
        {
            ContentRegistry registry = ContentRegistry.Current;

            string id = context.Request.Query["id"].ToString().Trim();

            if (id.Length == 0)
            {
                const int limit = 2000;

                return new
                {
                    ok = true,
                    descriptors = registry.Count,
                    references = registry.Graph.Count,
                    truncated = registry.Graph.Count > limit,
                    edges = registry.Graph.Edges
                        .Take(limit)
                        .Select(
                            edge => new
                            {
                                from = edge.From,
                                to = edge.To,
                                field = edge.Field
                            })
                        .ToArray()
                };
            }

            //
            // The lists answer "what"; the edges answer "how". A caller
            // that wants "which quests require this" reads relation, not
            // a substring of field.
            //
            var edges = new List<object>();

            foreach (ContentEdge edge in registry.Graph.Outgoing(id))
            {
                edges.Add(Edge("dependency", edge));
            }

            foreach (ContentEdge edge in registry.Graph.Incoming(id))
            {
                edges.Add(Edge("dependant", edge));
            }

            return new
            {
                ok = true,
                id,
                kind = registry.KindOf(id).ToString().ToLowerInvariant(),
                dependencies = registry.Graph.Dependencies(id),
                dependants = registry.Graph.Dependants(id),
                edges = edges.ToArray()
            };
        }

        private static object Edge(string direction, ContentEdge edge)
        {
            return new
            {
                direction,
                from = edge.From,
                to = edge.To,
                field = edge.Field,
                relation = edge.Relation.ToString().ToLowerInvariant()
            };
        }

        //
        // One read across every source the registry holds: descriptors
        // (definitions, spawns, events, quests, regions) and, on request,
        // the compiled type catalog. Filters are additive, so
        // ?kind=item&q=ring asks for item definitions whose id or name
        // contains "ring".
        //
        private static object RunQuery(HttpContext context)
        {
            ContentRegistry registry = ContentRegistry.Current;

            string text = context.Request.Query["q"].ToString().Trim();
            string origin = context.Request.Query["origin"].ToString().Trim();
            string reference = context.Request.Query["references"].ToString().Trim();
            string source = context.Request.Query["source"].ToString().Trim();

            ContentKind? wanted = QueryKind(
                context.Request.Query["kind"].ToString());

            ContentRelation? relation = QueryRelation(
                context.Request.Query["relation"].ToString());

            int limit = QueryLimit(context);

            bool descriptors =
                source.Length == 0 ||
                QuerySame(source, "all") ||
                QuerySame(source, "descriptors");

            bool types =
                QuerySame(source, "all") ||
                QuerySame(source, "types");

            var entries = new List<object>();
            int total = 0;

            if (descriptors)
            {
                foreach (ContentDescriptor descriptor in registry.All())
                {
                    if (wanted.HasValue &&
                        descriptor.Kind != wanted.Value)
                    {
                        continue;
                    }

                    if (origin.Length > 0 &&
                        !QuerySame(descriptor.Origin, origin))
                    {
                        continue;
                    }

                    if (text.Length > 0 &&
                        descriptor.Id.IndexOf(
                            text,
                            StringComparison.OrdinalIgnoreCase) < 0 &&
                        (descriptor.Name ?? string.Empty).IndexOf(
                            text,
                            StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    if (reference.Length > 0 &&
                        !descriptor.ContainsReference(reference))
                    {
                        continue;
                    }

                    if (relation.HasValue &&
                        !HasRelation(descriptor, relation.Value))
                    {
                        continue;
                    }

                    total++;

                    if (entries.Count < limit)
                    {
                        entries.Add(
                            new
                            {
                                id = descriptor.Id,
                                kind = descriptor.Kind
                                    .ToString()
                                    .ToLowerInvariant(),
                                name = descriptor.Name ?? string.Empty,
                                origin = descriptor.Origin ?? string.Empty,
                                references = descriptor.References.Count
                            });
                    }
                }
            }

            //
            // A type has no references and no origin, so it cannot
            // satisfy either of those filters; asking for them means the
            // caller wants documents.
            //
            if (types &&
                !relation.HasValue &&
                origin.Length == 0 &&
                reference.Length == 0)
            {
                foreach (KeyValuePair<string, ContentKind> pair in
                         TypeCatalog.Current.All())
                {
                    if (wanted.HasValue && pair.Value != wanted.Value)
                    {
                        continue;
                    }

                    if (text.Length > 0 &&
                        pair.Key.IndexOf(
                            text,
                            StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    total++;

                    if (entries.Count < limit)
                    {
                        entries.Add(
                            new
                            {
                                id = pair.Key,
                                kind = pair.Value
                                    .ToString()
                                    .ToLowerInvariant(),
                                name = pair.Key,
                                origin = "type",
                                references = 0
                            });
                    }
                }
            }

            return new
            {
                ok = true,
                count = total,
                truncated = total > entries.Count,
                limit,
                entries
            };
        }

        //
        // Everything that would be affected if this id changed, with the
        // depth it was reached at and the field that named its parent.
        //
        private static object GetImpact(HttpContext context)
        {
            string id = context.Request.Query["id"].ToString().Trim();

            if (id.Length == 0)
            {
                return new { ok = false, error = "Query 'id' is required." };
            }

            int depth = ImpactAnalysis.DefaultDepth;

            if (int.TryParse(
                    context.Request.Query["depth"].ToString(),
                    out int parsed))
            {
                depth = parsed;
            }

            List<ImpactEntry> entries = ImpactAnalysis.Of(id, depth);

            return new
            {
                ok = true,
                id,
                kind = ContentRegistry.Current
                    .KindOf(id)
                    .ToString()
                    .ToLowerInvariant(),
                depth,
                truncated = entries.Count >= ImpactAnalysis.MaxEntries,
                count = entries.Count,
                entries = entries
                    .Select(
                        entry => new
                        {
                            id = entry.Id,
                            kind = entry.Kind
                                .ToString()
                                .ToLowerInvariant(),
                            depth = entry.Depth,
                            field = entry.Field,
                            relation = entry.Relation
                                .ToString()
                                .ToLowerInvariant()
                        })
                    .ToArray()
            };
        }

        private static int QueryLimit(HttpContext context)
        {
            return int.TryParse(
                       context.Request.Query["limit"].ToString(),
                       out int parsed) &&
                   parsed > 0
                ? Math.Min(parsed, 500)
                : 200;
        }

        private static ContentKind? QueryKind(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return Enum.TryParse(text.Trim(), true, out ContentKind kind)
                ? kind
                : (ContentKind?)null;
        }

        private static ContentRelation? QueryRelation(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return Enum.TryParse(
                       text.Trim(),
                       true,
                       out ContentRelation relation)
                ? relation
                : (ContentRelation?)null;
        }

        private static bool HasRelation(
            ContentDescriptor descriptor,
            ContentRelation wanted)
        {
            ContentRegistry registry = ContentRegistry.Current;

            foreach (ContentReference reference in descriptor.References)
            {
                if (ContentRelations.Of(
                        reference,
                        registry.KindOf(reference.Id)) == wanted)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool QuerySame(string left, string right)
        {
            return string.Equals(
                left ?? string.Empty,
                right ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }

        private static object GetRegistrySummary()
        {
            ContentRegistry registry = ContentRegistry.Current;

            //
            // Recomputed per request: the save and spawn-editor paths
            // mutate the graph without running a full validation pass.
            //
            IReadOnlyList<ContentIssue> issues = registry.Validate();

            const int limit = 200;

            return new
            {
                ok = true,
                loaded = registry.Loaded,
                loadedUtc = registry.LoadedUtc,
                descriptors = registry.Count,
                references = registry.Graph.Count,
                sources = registry.Sources,
                nodes = NodeRegistry.Current.Count,
                capabilities = registry.Capabilities == null
                    ? 0
                    : registry.Capabilities.Ids.Count(),
                errors = issues.Count(
                    issue => issue.Severity == ContentIssueSeverity.Error),
                warnings = issues.Count(
                    issue => issue.Severity == ContentIssueSeverity.Warning),
                truncated = issues.Count > limit,
                issues = issues
                    .Take(limit)
                    .Select(
                        issue => new
                        {
                            severity = issue.Severity
                                .ToString()
                                .ToLowerInvariant(),
                            code = issue.Code,
                            subject = issue.Subject,
                            message = issue.Message
                        })
                    .ToArray()
            };
        }

        private static async Task HandleEntryAsync(HttpContext context)
        {
            if (string.Equals(
                    context.Request.Method,
                    "GET",
                    StringComparison.OrdinalIgnoreCase))
            {
                string id =
                    context.Request.Query["id"].ToString().Trim().ToLowerInvariant();

                if (!IdPattern.IsMatch(id))
                {
                    await WriteJson(
                        context,
                        new { ok = false, error = "Invalid definition id." },
                        400);
                    return;
                }

                string file = DefinitionSpawner.FindFile(id);

                if (file == null)
                {
                    await WriteJson(
                        context,
                        new { ok = false, error = "Definition not found." },
                        404);
                    return;
                }

                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.Headers["X-Content-Revision"] =
                    ContentAudit.Revision(file);

                await context.Response.WriteAsync(File.ReadAllText(file));
                return;
            }

            if (!string.Equals(
                    context.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use GET or POST." },
                    405);
                return;
            }

            string body;

            using (var reader = new StreamReader(context.Request.Body))
            {
                body = await reader.ReadToEndAsync();
            }

            if (body.Length > MaxBodyBytes)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Definition is too large." },
                    413);
                return;
            }

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (Exception ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid JSON: " + ex.Message },
                    400);
                return;
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    await WriteJson(
                        context,
                        new { ok = false, error = "Definition must be an object." },
                        400);
                    return;
                }

                string id = StringOf(root, "id").Trim().ToLowerInvariant();

                if (!IdPattern.IsMatch(id))
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error =
                                "Definition id must be 2-64 characters of " +
                                "a-z, 0-9, '-' or '_'."
                        },
                        400);
                    return;
                }

                List<string> errors = Validate(root);

                if (errors.Count > 0)
                {
                    await WriteJson(
                        context,
                        new { ok = false, errors },
                        400);
                    return;
                }

                string kind = StringOf(root, "kind").Trim().ToLowerInvariant();

                //
                // The document's own kind picks the folder, so a creature and
                // a quest can never share one. A document written to the
                // folder itself before the split moves on its next save, and
                // the revision belongs to whichever file exists now.
                //
                string existing = DefinitionSpawner.FindFile(id);

                string file = Path.Combine(
                    DefinitionSpawner.KindDirectory(kind),
                    id + ".json");

                string revisionFile = existing ?? file;

                string expectedRevision =
                    ContentAudit.ExpectedRevision(context);

                if (!ContentAudit.Matches(
                        revisionFile,
                        expectedRevision,
                        out string currentRevision))
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error = "This definition changed since it was " +
                                    "loaded. Reload it before saving.",
                            revision = currentRevision
                        },
                        409);
                    return;
                }

                bool existed = existing != null;

                ContentAudit.Snapshot("definition", id, revisionFile);

                Directory.CreateDirectory(Path.GetDirectoryName(file));

                string temporary = file + ".tmp";

                string json = JsonSerializer.Serialize(root, WriteOptions);

                File.WriteAllText(temporary, json);
                File.Move(temporary, file, true);

                //
                // The kind folder wins. Remove the older copy so one id has
                // one file, which is what every lookup assumes.
                //
                if (existed &&
                    !string.Equals(
                        existing,
                        file,
                        StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(existing);
                }

                string revision = ContentAudit.Revision(file);

                context.Response.Headers["X-Content-Revision"] = revision;

                ContentAudit.Record(
                    "definition",
                    id,
                    existed ? "save" : "create",
                    ContentAudit.Actor(context),
                    currentRevision,
                    revision,
                    $"base={StringOf(root, "baseType")}, " +
                    $"overrides={OverridesOf(root).Count}, " +
                    $"capabilities={CountOf(root, "capabilities")}");

                ContentDescriptor descriptor =
                    DefinitionContentSource.Describe(root, id);

                ContentRegistry.Current.Upsert(descriptor);

                string[] warnings = ContentValidator
                    .ValidateDescriptor(
                        descriptor,
                        ContentRegistry.Current,
                        NodeRegistry.Current)
                    .Select(issue => issue.Message)
                    .ToArray();

                CrucibleLog.Detail(
                    $"[PrototypeApi] Saved definition '{id}' " +
                    $"(base={StringOf(root, "baseType")}, " +
                    $"overrides={OverridesOf(root).Count}, " +
                    $"capabilities={CountOf(root, "capabilities")}).");

                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        id,
                        file = Path.GetFileName(file),
                        revision,
                        baseType = StringOf(root, "baseType"),
                        overrides = OverridesOf(root).Count,
                        capabilities = CountOf(root, "capabilities"),
                        warnings
                    });
            }
        }

        private static Dictionary<string, string> OverridesOf(JsonElement root)
        {
            var values = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            if (root.TryGetProperty("overrides", out JsonElement overrides) &&
                overrides.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in overrides.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        values[property.Name] = property.Value.GetString();
                    }
                    else if (property.Value.ValueKind != JsonValueKind.Null)
                    {
                        values[property.Name] = property.Value.ToString();
                    }
                }
            }

            return values;
        }

        internal static List<string> Validate(JsonElement root)
        {
            var errors = new List<string>();

            string name = StringOf(root, "name");

            if (name.Length == 0)
            {
                errors.Add("A definition needs a name.");
            }
            else if (name.Length > 120)
            {
                errors.Add("Name must be 120 characters or fewer.");
            }

            string kind = StringOf(root, "kind").ToLowerInvariant();

            if (!Kinds.Contains(kind))
            {
                errors.Add(
                    "Kind must be one of: " + string.Join(", ", Kinds) + ".");
            }

            string baseTypeName = StringOf(root, "baseType");
            Type baseType = null;

            if (baseTypeName.Length > 0)
            {
                baseType = ScriptCompiler.FindTypeByName(baseTypeName);

                if (baseType == null)
                {
                    errors.Add($"Base type '{baseTypeName}' does not exist.");
                }
                else if (kind == "creature" &&
                         !typeof(Mobile).IsAssignableFrom(baseType))
                {
                    errors.Add(
                        $"'{baseTypeName}' is not a mobile type.");
                }
                else if (kind == "item" &&
                         !typeof(Item).IsAssignableFrom(baseType))
                {
                    errors.Add(
                        $"'{baseTypeName}' is not an item type.");
                }
            }
            else if (kind == "creature" || kind == "item")
            {
                errors.Add(
                    "A " + kind + " definition must inherit a base type.");
            }

            if (root.TryGetProperty("unique", out JsonElement unique) &&
                unique.ValueKind != JsonValueKind.Null)
            {
                if (unique.ValueKind != JsonValueKind.True &&
                    unique.ValueKind != JsonValueKind.False)
                {
                    errors.Add("'unique' must be true or false.");
                }
                else if (unique.ValueKind == JsonValueKind.True &&
                         kind != "creature")
                {
                    errors.Add("Only a creature definition can be unique.");
                }
            }

            if (root.TryGetProperty("uniqueMaps", out JsonElement uniqueMaps) &&
                uniqueMaps.ValueKind == JsonValueKind.String)
            {
                foreach (string entry in
                         (uniqueMaps.GetString() ?? string.Empty).Split(','))
                {
                    string facet = entry.Trim();

                    if (facet.Length == 0)
                    {
                        continue;
                    }

                    Map map = Map.Parse(facet);

                    if (map == null || map == Map.Internal)
                    {
                        errors.Add($"Unknown facet '{facet}'.");
                    }
                }
            }

            if (root.TryGetProperty("uniqueDelay", out JsonElement uniqueDelay) &&
                uniqueDelay.ValueKind != JsonValueKind.Null &&
                !(uniqueDelay.ValueKind == JsonValueKind.Number &&
                  uniqueDelay.TryGetInt32(out int seconds) &&
                  seconds >= 0))
            {
                errors.Add(
                    "'uniqueDelay' must be a whole number of seconds, zero or more.");
            }

            Dictionary<string, string> overrides = OverridesOf(root);

            if (baseType != null)
            {
                foreach (KeyValuePair<string, string> pair in overrides)
                {
                    if (!TryFindProperty(
                            baseType,
                            pair.Key,
                            out PropertyInfo property,
                            out string pathError))
                    {
                        errors.Add(pathError);
                        continue;
                    }

                    if (!property.CanWrite)
                    {
                        errors.Add($"Property '{pair.Key}' is read-only.");
                        continue;
                    }

                    if (!IsSupported(property.PropertyType))
                    {
                        errors.Add(
                            $"Property '{pair.Key}' has an unsupported type.");
                        continue;
                    }

                    if (!IsSafeOverride(pair.Key))
                    {
                        errors.Add(
                            $"Property '{pair.Key}' is not in the safe override list.");
                        continue;
                    }

                    if (!TryConvert(
                            property.PropertyType,
                            pair.Value,
                            out _,
                            out string conversionError))
                    {
                        errors.Add(
                            $"Property '{pair.Key}': {conversionError}");
                    }
                }
            }

            if (root.TryGetProperty("capabilities", out JsonElement caps) &&
                caps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement capability in caps.EnumerateArray())
                {
                    string id = CapabilityIdOf(capability);

                    if (id.Length == 0)
                    {
                        errors.Add("Every capability needs an id.");
                    }
                    else if (!IsKnownCapability(id))
                    {
                        errors.Add($"Unknown capability '{id}'.");
                    }
                }
            }

            if (root.TryGetProperty("suppress", out JsonElement suppress) &&
                suppress.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in suppress.EnumerateArray())
                {
                    string id = entry.ValueKind == JsonValueKind.String
                        ? entry.GetString()
                        : string.Empty;

                    if (id.Length == 0 || !IsKnownCapability(id))
                    {
                        errors.Add($"Unknown capability to suppress: '{id}'.");
                    }
                }
            }

            bool hasNodes = false;

            if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                nodes.ValueKind == JsonValueKind.Array)
            {
                hasNodes = nodes.GetArrayLength() > 0;

                var nodeIds = new HashSet<string>(StringComparer.Ordinal);

                foreach (JsonElement node in nodes.EnumerateArray())
                {
                    if (node.ValueKind != JsonValueKind.Object)
                    {
                        errors.Add("Every node must be an object.");
                        continue;
                    }

                    string nodeId = StringOf(node, "id");
                    string nodeType = StringOf(node, "type");

                    if (nodeId.Length == 0)
                    {
                        errors.Add("Every node needs an id.");
                        continue;
                    }

                    if (!nodeIds.Add(nodeId))
                    {
                        errors.Add($"Duplicate node id '{nodeId}'.");
                    }

                    if (nodeType.Length == 0)
                    {
                        errors.Add($"Node '{nodeId}' has no type.");
                    }
                    else if (NodeRegistry.Current.Count > 0 &&
                             !NodeRegistry.Current.IsKnown(nodeType))
                    {
                        errors.Add(
                            $"Node '{nodeId}' has unknown type " +
                            $"'{nodeType}'.");
                    }
                    else if (NodeRegistry.Current.TryGet(
                                 nodeType,
                                 out NodeDescriptor descriptor))
                    {
                        ValidateNodeProperties(nodeId, node, descriptor, errors);
                    }
                }

                if (root.TryGetProperty("connections", out JsonElement links) &&
                    links.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement link in links.EnumerateArray())
                    {
                        string from = EndpointNode(link, "from");
                        string to = EndpointNode(link, "to");

                        if (from.Length == 0 || to.Length == 0)
                        {
                            errors.Add(
                                "Every connection needs a source and a target.");
                            continue;
                        }

                        if (!nodeIds.Contains(from))
                        {
                            errors.Add(
                                $"Connection starts at missing node '{from}'.");
                        }

                        if (!nodeIds.Contains(to))
                        {
                            errors.Add(
                                $"Connection ends at missing node '{to}'.");
                        }
                    }
                }
            }

            if (baseTypeName.Length == 0 && !hasNodes)
            {
                errors.Add(
                    "A definition needs a base type or at least one node.");
            }

            errors.AddRange(PrototypeGraph.DoubleRunErrors(root));

            return errors;
        }

        //
        // Checks one node's props against its descriptor: an unknown name,
        // a missing required value and a value of the wrong shape. Every
        // descriptor is a closed schema now, including the event nodes
        // that take no properties at all: a prop there is an error, not
        // something to pass through unchecked.
        //
        private static void ValidateNodeProperties(
            string nodeId,
            JsonElement node,
            NodeDescriptor descriptor,
            List<string> errors)
        {
            bool hasProps = node.TryGetProperty(
                                "props",
                                out JsonElement props) &&
                            props.ValueKind == JsonValueKind.Object;

            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (NodePropertyDescriptor property in descriptor.Properties)
            {
                declared.Add(property.Name);
            }

            if (hasProps)
            {
                foreach (JsonProperty entry in props.EnumerateObject())
                {
                    if (!declared.Contains(entry.Name))
                    {
                        errors.Add(
                            $"Node '{nodeId}' ({descriptor.Id}) does not " +
                            $"declare a property named '{entry.Name}'.");
                    }
                }
            }

            foreach (NodePropertyDescriptor property in descriptor.Properties)
            {
                JsonElement value = default;
                bool present = hasProps &&
                               props.TryGetProperty(property.Name, out value);

                if (!present)
                {
                    if (property.Required)
                    {
                        errors.Add(
                            $"Node '{nodeId}' ({descriptor.Id}) needs a " +
                            $"value for '{property.Name}'.");
                    }

                    continue;
                }

                string problem = PropertyProblem(property, value);

                if (problem != null)
                {
                    errors.Add(
                        $"Node '{nodeId}' ({descriptor.Id}) property " +
                        $"'{property.Name}' {problem}");
                }
            }
        }

        private static string PropertyProblem(
            NodePropertyDescriptor property,
            JsonElement value)
        {
            switch (property.Type)
            {
                case NodePropertyType.Number:

                    if (value.ValueKind == JsonValueKind.Number)
                    {
                        return null;
                    }

                    if (value.ValueKind == JsonValueKind.String &&
                        (value.GetString() ?? string.Empty).Length == 0)
                    {
                        return property.Required ? "must not be empty." : null;
                    }

                    return value.ValueKind == JsonValueKind.String &&
                           double.TryParse(
                               value.GetString(),
                               NumberStyles.Float,
                               CultureInfo.InvariantCulture,
                               out _)
                        ? null
                        : "must be a number.";

                case NodePropertyType.Boolean:

                    if (value.ValueKind == JsonValueKind.True ||
                        value.ValueKind == JsonValueKind.False)
                    {
                        return null;
                    }

                    string flag = value.ValueKind == JsonValueKind.String
                        ? (value.GetString() ?? string.Empty).Trim().ToLowerInvariant()
                        : string.Empty;

                    return flag == "true" || flag == "false" ||
                           flag == "yes" || flag == "no" ||
                           flag == "1" || flag == "0"
                        ? null
                        : "must be true or false.";

                case NodePropertyType.Choice:

                    if (value.ValueKind != JsonValueKind.String)
                    {
                        return "must be one of the listed values.";
                    }

                    string choice = value.GetString() ?? string.Empty;

                    if (property.Options.Count == 0)
                    {
                        return !string.IsNullOrEmpty(property.Source)
                            ? $"uses unknown vocabulary '{property.Source}'."
                            : "has no listed values.";
                    }

                    foreach (string option in property.Options)
                    {
                        if (string.Equals(
                                option,
                                choice,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            return null;
                        }
                    }

                    return "must be one of: " +
                           string.Join(", ", property.Options) + ".";

                case NodePropertyType.Table:

                    if (value.ValueKind != JsonValueKind.Array)
                    {
                        return "must be a list of rows.";
                    }

                    int rowIndex = 0;

                    foreach (JsonElement row in value.EnumerateArray())
                    {
                        if (row.ValueKind != JsonValueKind.Object)
                        {
                            return $"row {rowIndex} must be an object.";
                        }

                        foreach (NodePropertyDescriptor column in property.Columns)
                        {
                            if (!TryCell(row, column.Name, out JsonElement cell))
                            {
                                continue;
                            }

                            string columnProblem = PropertyProblem(column, cell);

                            if (columnProblem != null)
                            {
                                return $"row {rowIndex} column " +
                                       $"'{column.Name}' {columnProblem}";
                            }
                        }

                        rowIndex++;
                    }

                    return null;

                case NodePropertyType.TextList:

                    return value.ValueKind == JsonValueKind.Array ||
                           value.ValueKind == JsonValueKind.String
                        ? null
                        : "must be text or a list of lines.";

                case NodePropertyType.Item:
                case NodePropertyType.Creature:

                    if (value.ValueKind != JsonValueKind.String)
                    {
                        return "must be a type name.";
                    }

                    return TypeReferenceProblem(
                        property.Type,
                        (value.GetString() ?? string.Empty).Trim(),
                        property.Required);

                default:
                    return null;
            }
        }

        private static bool TryCell(
            JsonElement row,
            string name,
            out JsonElement value)
        {
            foreach (JsonProperty property in row.EnumerateObject())
            {
                if (string.Equals(
                        property.Name,
                        name,
                        StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        //
        // A type property names a compiled class or a definition id.
        // Checking it at save turns a typo into a save error instead of a
        // missing object discovered at spawn time. Vendor catalogue rows
        // accept "*" on the sell side, which is a wildcard for its own
        // validation and is skipped here.
        //
        private static string TypeReferenceProblem(
            NodePropertyType type,
            string name,
            bool required)
        {
            if (name.Length == 0)
            {
                return required ? "must not be empty." : null;
            }

            if (name == "*")
            {
                return null;
            }

            Type compiled = ScriptCompiler.FindTypeByName(name);

            if (compiled != null)
            {
                if (type == NodePropertyType.Item &&
                    !typeof(Item).IsAssignableFrom(compiled))
                {
                    return $"names '{name}', which is not an item type.";
                }

                if (type == NodePropertyType.Creature &&
                    !typeof(Mobile).IsAssignableFrom(compiled))
                {
                    return $"names '{name}', which is not a creature type.";
                }

                return null;
            }

            string wanted = type == NodePropertyType.Item ? "item" : "creature";
            string kind = DefinitionSpawner.DefinitionKind(name);

            if (string.Equals(kind, wanted, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (kind.Length > 0)
            {
                return $"names '{name}', which is a {kind} definition, not a {wanted}.";
            }

            return $"names unknown {wanted} type or definition '{name}'.";
        }

        private static string CapabilityIdOf(JsonElement capability)
        {
            if (capability.ValueKind == JsonValueKind.String)
            {
                return capability.GetString() ?? string.Empty;
            }

            if (capability.ValueKind == JsonValueKind.Object)
            {
                return StringOf(capability, "id");
            }

            return string.Empty;
        }

        internal static PropertyInfo FindProperty(Type type, string name)
        {
            for (Type current = type;
                 current != null && current != typeof(object);
                 current = current.BaseType)
            {
                PropertyInfo property = current.GetProperty(
                    name,
                    BindingFlags.Public |
                    BindingFlags.Instance |
                    BindingFlags.IgnoreCase |
                    BindingFlags.DeclaredOnly);

                if (property != null)
                {
                    return property;
                }
            }

            return null;
        }

        //
        // Property names may address a nested group:
        // "Attributes.SpellChanneling" walks to the AosAttributes instance
        // the item already owns and sets the leaf there. Item-only groups
        // (armour and weapon attributes, element damage, skill bonuses) have
        // no flat equivalent, so without this only the simple top-level
        // properties were reachable.
        //
        internal static bool TrySetProperty(
            object target,
            string path,
            string raw,
            out string error)
        {
            error = null;

            if (target == null || String.IsNullOrWhiteSpace(path))
            {
                error = "has no target.";
                return false;
            }

            object holder = target;
            PropertyInfo leaf = null;

            string[] segments = path.Split('.');

            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i].Trim();

                if (segment.Length == 0)
                {
                    error = "is not a property name.";
                    return false;
                }

                PropertyInfo property = FindProperty(holder.GetType(), segment);

                if (property == null)
                {
                    error =
                        $"'{holder.GetType().Name}' has no property " +
                        $"'{segment}'.";
                    return false;
                }

                if (i == segments.Length - 1)
                {
                    leaf = property;
                    break;
                }

                if (!property.CanRead)
                {
                    error = $"'{segment}' cannot be read.";
                    return false;
                }

                object next;

                try
                {
                    next = property.GetValue(holder);
                }
                catch (Exception ex)
                {
                    error = $"'{segment}' failed: {ex.Message}";
                    return false;
                }

                if (next == null)
                {
                    error = $"'{segment}' is null.";
                    return false;
                }

                //
                // The group is mutated in place. BaseWeapon's element
                // damage setter is a no-op for exactly this reason, so a
                // writable group property is not required.
                //
                holder = next;
            }

            if (leaf == null || !leaf.CanWrite)
            {
                error = "is read-only.";
                return false;
            }

            if (!IsSupported(leaf.PropertyType))
            {
                error = "has an unsupported type.";
                return false;
            }

            if (!TryConvert(
                    leaf.PropertyType,
                    raw,
                    out object value,
                    out error))
            {
                return false;
            }

            try
            {
                leaf.SetValue(holder, value);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        //
        // The same walk over a type alone, for validating a document
        // before anything is built.
        //
        internal static bool TryFindProperty(
            Type type,
            string path,
            out PropertyInfo property,
            out string error)
        {
            property = null;
            error = null;

            if (type == null || String.IsNullOrWhiteSpace(path))
            {
                error = "has no type.";
                return false;
            }

            Type current = type;
            string[] segments = path.Split('.');

            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i].Trim();

                if (segment.Length == 0)
                {
                    error = "is not a property name.";
                    return false;
                }

                PropertyInfo found = FindProperty(current, segment);

                if (found == null)
                {
                    error = $"'{current.Name}' has no property '{segment}'.";
                    return false;
                }

                if (i == segments.Length - 1)
                {
                    property = found;
                    return true;
                }

                current = found.PropertyType;
            }

            error = "is not a property name.";
            return false;
        }

        internal static bool TryConvert(
            Type type,
            string raw,
            out object value,
            out string error)
        {
            value = null;
            error = null;

            try
            {
                if (type == typeof(string))
                {
                    value = raw ?? string.Empty;
                    return true;
                }

                if (type == typeof(bool))
                {
                    if (bool.TryParse(raw, out bool flag))
                    {
                        value = flag;
                        return true;
                    }

                    error = "expected true or false.";
                    return false;
                }

                if (type == typeof(TimeSpan))
                {
                    if (TimeSpan.TryParse(
                            raw,
                            CultureInfo.InvariantCulture,
                            out TimeSpan span))
                    {
                        value = span;
                        return true;
                    }

                    error = "expected a time span such as 00:03:00.";
                    return false;
                }

                if (type.IsEnum)
                {
                    if (Enum.TryParse(type, raw, true, out object parsed))
                    {
                        value = parsed;
                        return true;
                    }

                    if (long.TryParse(
                            raw,
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out long number))
                    {
                        value = Enum.ToObject(type, number);
                        return true;
                    }

                    error = "expected one of: " +
                            string.Join(", ", Enum.GetNames(type)) + ".";
                    return false;
                }

                value = Convert.ChangeType(
                    raw,
                    type,
                    CultureInfo.InvariantCulture);

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string EndpointNode(JsonElement link, string side)
        {
            if (link.ValueKind != JsonValueKind.Object ||
                !link.TryGetProperty(side, out JsonElement endpoint) ||
                endpoint.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            return StringOf(endpoint, "node");
        }

        private static async Task HandleDeleteAsync(HttpContext context)
        {
            if (!string.Equals(
                    context.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST." },
                    405);
                return;
            }

            string id =
                context.Request.Query["id"].ToString().Trim().ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid definition id." },
                    400);
                return;
            }

            string file = DefinitionSpawner.FindFile(id);

            if (file == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Definition not found." },
                    404);
                return;
            }

            // Removing a definition that other definitions inherit or
            // reference is a refactor, not a delete. Report the
            // dependants instead of orphaning them.
            List<string> dependants = ContentDependencies.Dependants(id);

            if (dependants.Count > 0)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        errors = new[]
                        {
                            "Definition is still referenced by: " +
                            string.Join(", ", dependants) + "."
                        }
                    },
                    409);
                return;
            }

            string expectedRevision =
                ContentAudit.ExpectedRevision(context);

            if (!ContentAudit.Matches(
                    file,
                    expectedRevision,
                    out string currentRevision))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This definition changed since it was " +
                                "loaded. Reload it before deleting.",
                        revision = currentRevision
                    },
                    409);
                return;
            }

            ContentAudit.Snapshot("definition", id, file);

            File.Delete(file);

            ContentAudit.Record(
                "definition",
                id,
                "delete",
                ContentAudit.Actor(context),
                currentRevision,
                string.Empty,
                "deleted");

            ContentRegistry.Current.Remove(id);

            CrucibleLog.Detail($"[PrototypeApi] Deleted definition '{id}'.");

            await WriteJson(context, new { ok = true, id });
        }

        private static async Task HandleExportAsync(HttpContext context)
        {
            string id =
                context.Request.Query["id"].ToString().Trim().ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid definition id." },
                    400);
                return;
            }

            string file = DefinitionSpawner.FindFile(id);

            if (file == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Definition not found." },
                    404);
                return;
            }

            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json";
            context.Response.Headers["Content-Disposition"] =
                $"attachment; filename=\"{id}.json\"";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(File.ReadAllText(file));
        }

        // ============================================================
        //  SPAWN
        // ============================================================
        //
        // Proof of concept: put a real creature in the world from a
        // saved definition. Overrides become ordinary property values on
        // a compiled instance, so the creature survives a restart
        // without the encyclopedia; only its definition id is recorded.
        //
        // Query: id, map, x, y, z, aggro=0|1. Without coordinates the
        // creature appears next to the signed-in character.
        //
        private static async Task HandleSpawnAsync(HttpContext context)
        {
            if (!string.Equals(
                    context.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST." },
                    405);
                return;
            }

            string id =
                context.Request.Query["id"].ToString().Trim().ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid definition id." },
                    400);
                return;
            }

            string file = DefinitionSpawner.FindFile(id);

            if (file == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Definition not found." },
                    404);
                return;
            }

            if (!TryParseCoordinate(context, "x", out int? x) ||
                !TryParseCoordinate(context, "y", out int? y) ||
                !TryParseCoordinate(context, "z", out int? z))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "x, y and z must be whole numbers." },
                    400);
                return;
            }

            if ((x == null) != (y == null))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Give both x and y, or neither." },
                    400);
                return;
            }

            int zValue = z ?? 0;

            string mapName =
                context.Request.Query["map"].ToString();

            bool aggro = !string.Equals(
                context.Request.Query["aggro"].ToString(),
                "0",
                StringComparison.OrdinalIgnoreCase);

            string username = WebSessions.FromRequest(context)?.Username;

            SpawnResult result;

            try
            {
                result = await GameThread.Run(() =>
                {
                    Mobile character = FindOnlineCharacter(username);

                    //
                    // No character and no coordinates used to land the
                    // creature at Felucca 0,0 - the middle of nothing -
                    // which read as a silent failure in game. Refuse
                    // instead, so the author knows to log a character in
                    // or give a place.
                    //
                    if (character == null && !x.HasValue)
                    {
                        return null;
                    }

                    return DefinitionSpawner.Spawn(
                        file,
                        character,
                        ResolveMap(mapName),
                        x.HasValue
                            ? new Point3D(x.Value, y.Value, zValue)
                            : (Point3D?)null,
                        aggro);
                });
            }
            catch (Exception ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Spawn failed: " + ex.Message },
                    500);
                return;
            }

            if (result == null)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "No character of this account is in the " +
                                "world, so the spawn has no place to land. " +
                                "Log a character in, or give x, y and map."
                    },
                    400);
                return;
            }

            if (!result.Ok)
            {
                await WriteJson(context, result, 400);
                return;
            }

            CrucibleLog.Detail(
                $"[PrototypeApi] Spawned '{id}' as {result.Name} at " +
                $"{result.X},{result.Y} ({result.Map}).");

            await WriteJson(context, result);
        }

        private static bool TryParseCoordinate(
            HttpContext context,
            string name,
            out int? value)
        {
            value = null;

            string raw = context.Request.Query[name].ToString().Trim();

            if (raw.Length == 0)
            {
                return true;
            }

            //
            // Present but unparseable is an error, not "use the
            // character's position": a typo in x must not silently
            // move the spawn somewhere else.
            //
            if (!int.TryParse(
                    raw,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int parsed))
            {
                return false;
            }

            value = parsed;
            return true;
        }

        private static Mobile FindOnlineCharacter(string username)
        {
            if (string.IsNullOrEmpty(username))
            {
                return null;
            }

            IAccount account = Accounts.GetAccount(username);

            if (account == null)
            {
                return null;
            }

            for (int index = 0; index < account.Count; index++)
            {
                Mobile mobile = account[index];

                if (mobile != null &&
                    !mobile.Deleted &&
                    mobile.NetState != null &&
                    mobile.Map != null &&
                    mobile.Map != Map.Internal)
                {
                    return mobile;
                }
            }

            return null;
        }

        private static Map ResolveMap(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "trammel":
                    return Map.Trammel;

                case "felucca":
                    return Map.Felucca;

                case "ilshenar":
                    return Map.Ilshenar;

                case "malas":
                    return Map.Malas;

                case "tokuno":
                    return Map.Tokuno;

                case "termur":
                    return Map.TerMur;

                default:
                    return null;
            }
        }

        private static async Task WriteJson(
            HttpContext context,
            object value,
            int status = 200)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(value, ResponseOptions));
        }

        private sealed class EntrySummary
        {
            public string Id { get; set; }

            public string Name { get; set; }

            public string Kind { get; set; }

            public string BaseType { get; set; }

            public int Capabilities { get; set; }

            public int Nodes { get; set; }

            public string Updated { get; set; }
        }

        private sealed class CapabilityEntry
        {
            public CapabilityEntry(string id, string family)
            {
                Id = id;
                Family = family;
            }

            public string Id { get; }

            public string Family { get; }
        }

        private sealed class PropertyGroup
        {
            public string Name { get; set; }

            public List<PropertyEntry> Properties { get; } =
                new List<PropertyEntry>();
        }

        private sealed class PropertyEntry
        {
            public string Name { get; set; }

            public string Type { get; set; }

            public bool Writable { get; set; }

            public string Value { get; set; }
        }

        private sealed class CatalogEntry
        {
            public CatalogEntry(string name, string kind, string category)
            {
                Name = name;
                Kind = kind;
                Category = category;
            }

            public string Name { get; }

            public string Kind { get; }

            public string Category { get; }
        }
    }
}
