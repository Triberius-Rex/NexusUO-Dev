// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Server.Commands;

namespace Server.Crucible.Frameworks.ScriptIndex
{
    //
    // Read-only index over the compiled script types.
    //
    // Crucible could already answer "does this id exist" (ContentRegistry,
    // NodeRegistry, CapabilityRegistry) and the Lab could list the types
    // constructible from one base type, but nothing could answer "which
    // compiled types exist and what can be set on one". This is that
    // answer, flat and searchable.
    //
    // Reflection only, over the assemblies the shard actually loaded: the
    // index cannot disagree with what runs, needs no source files, and
    // needs no compiler of its own. Built once and cached, because types
    // do not change while the shard runs.
    //
    // Deliberately not here: defaults, capability lists and behaviour
    // inference. A default needs an instance (constructing arbitrary
    // types is not safe), and behaviour is not readable from metadata.
    // Those are the tracer's job, not the index's.
    //
    public static class ScriptIndex
    {
        private static readonly object _gate = new object();

        private static ScriptEntry[] _entries;
        private static Dictionary<string, ScriptEntry> _byName;

        public static int Count
        {
            get
            {
                EnsureBuilt();

                return _entries.Length;
            }
        }

        public static ScriptEntry[] All()
        {
            EnsureBuilt();

            return _entries;
        }

        public static ScriptEntry Find(string name)
        {
            EnsureBuilt();

            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            _byName.TryGetValue(name.Trim(), out ScriptEntry entry);

            return entry;
        }

        //
        // needle matches the type name or its base type. Order is exact
        // name, then prefix, then anywhere, so typing "Orc" puts Orc
        // above OrcBomber and OrcCaptain.
        //
        public static List<ScriptEntry> Search(string query, string kind, int limit)
        {
            EnsureBuilt();

            if (limit <= 0)
            {
                limit = 25;
            }

            IEnumerable<ScriptEntry> source = _entries;

            if (!string.IsNullOrWhiteSpace(kind) &&
                !kind.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                source = source.Where(
                    entry => string.Equals(
                        entry.Kind,
                        kind.Trim(),
                        StringComparison.OrdinalIgnoreCase));
            }

            string needle = (query ?? string.Empty).Trim();

            if (needle.Length == 0)
            {
                return source
                    .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(limit)
                    .ToList();
            }

            return source
                .Where(
                    entry =>
                        entry.Name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (entry.BaseType ?? string.Empty)
                            .IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(
                    entry => entry.Name.Equals(
                        needle,
                        StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : entry.Name.StartsWith(
                            needle,
                            StringComparison.OrdinalIgnoreCase)
                            ? 1
                            : 2)
                .ThenBy(entry => entry.Name.Length)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .ToList();
        }

        public static int CountMatching(string query, string kind)
        {
            EnsureBuilt();

            IEnumerable<ScriptEntry> source = _entries;

            if (!string.IsNullOrWhiteSpace(kind) &&
                !kind.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                source = source.Where(
                    entry => string.Equals(
                        entry.Kind,
                        kind.Trim(),
                        StringComparison.OrdinalIgnoreCase));
            }

            string needle = (query ?? string.Empty).Trim();

            if (needle.Length == 0)
            {
                return source.Count();
            }

            return source.Count(
                entry =>
                    entry.Name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (entry.BaseType ?? string.Empty)
                        .IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        //
        // Names the shard declares more than once. Find() answers with the
        // first, so two classes sharing a name are a build problem that only
        // the index can show: the search lists both rows and nothing said
        // which one a definition would actually get.
        //
        public static List<ScriptEntry> Duplicates()
        {
            EnsureBuilt();

            return Duplicates(_entries);
        }

        //
        // The grouping behind Duplicates, split out so a test can hand it a
        // list without a live ScriptCompiler. Every entry of a shared name is
        // returned, ordered by name then assembly, so the caller can show both
        // declarations. The name comparison matches the `_byName` table, which
        // is ordinal-ignore-case, so a difference in case counts as a clash.
        //
        public static List<ScriptEntry> Duplicates(IEnumerable<ScriptEntry> entries)
        {
            var result = new List<ScriptEntry>();

            if (entries == null)
            {
                return result;
            }

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (ScriptEntry entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                counts.TryGetValue(entry.Name, out int count);

                counts[entry.Name] = count + 1;
            }

            foreach (ScriptEntry entry in entries)
            {
                if (entry != null &&
                    !string.IsNullOrEmpty(entry.Name) &&
                    counts[entry.Name] > 1)
                {
                    result.Add(entry);
                }
            }

            result.Sort(
                (a, b) =>
                {
                    int byName = string.Compare(
                        a.Name,
                        b.Name,
                        StringComparison.OrdinalIgnoreCase);

                    return byName != 0
                        ? byName
                        : string.Compare(
                            a.Assembly,
                            b.Assembly,
                            StringComparison.OrdinalIgnoreCase);
                });

            return result;
        }

        private static void EnsureBuilt()
        {
            if (_entries != null)
            {
                return;
            }

            lock (_gate)
            {
                if (_entries != null)
                {
                    return;
                }

                Build();
            }
        }

        private static void Build()
        {
            Dictionary<Type, List<ScriptCommand>> commands = CommandsByType();

            var entries = new List<ScriptEntry>();
            var byName = new Dictionary<string, ScriptEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (Assembly assembly in Assemblies())
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(type => type != null).ToArray();
                }
                catch
                {
                    continue;
                }

                string assemblyName = assembly.GetName().Name ?? string.Empty;

                foreach (Type type in types)
                {
                    if (type == null ||
                        type.IsInterface ||
                        type.IsGenericTypeDefinition ||
                        type.Name.IndexOf('<') >= 0)
                    {
                        continue;
                    }

                    commands.TryGetValue(type, out List<ScriptCommand> ownCommands);

                    string kind = Classify(type, ownCommands);

                    if (kind == null)
                    {
                        continue;
                    }

                    List<ScriptField> properties = Fields(type);

                    ScriptEntry entry = new ScriptEntry
                    {
                        Name = type.Name,
                        Namespace = type.Namespace ?? string.Empty,
                        Assembly = assemblyName,
                        Kind = kind,
                        BaseType = type.BaseType != null
                            ? type.BaseType.Name
                            : string.Empty,
                        Abstract = type.IsAbstract,
                        PropertyCount = properties.Count,
                        Properties = properties,
                        Commands = ownCommands ?? new List<ScriptCommand>()
                    };

                    //
                    // The first type of a name wins: two assemblies that
                    // declare the same class name are already a shard
                    // problem the index should not hide.
                    //
                    if (!byName.ContainsKey(entry.Name))
                    {
                        byName[entry.Name] = entry;
                    }

                    entries.Add(entry);
                }
            }

            entries.Sort(
                (a, b) => string.Compare(
                    a.Name,
                    b.Name,
                    StringComparison.OrdinalIgnoreCase));

            _byName = byName;
            _entries = entries.ToArray();
        }

        private static string Classify(Type type, List<ScriptCommand> commands)
        {
            if (typeof(Mobile).IsAssignableFrom(type))
            {
                return "creature";
            }

            if (typeof(Item).IsAssignableFrom(type))
            {
                return "item";
            }

            if (commands != null && commands.Count > 0)
            {
                return "tool";
            }

            return null;
        }

        private static List<ScriptField> Fields(Type type)
        {
            var rows = new List<ScriptField>();

            PropertyInfo[] properties;

            try
            {
                properties = type.GetProperties(
                    BindingFlags.Public | BindingFlags.Instance);
            }
            catch
            {
                return rows;
            }

            foreach (PropertyInfo property in properties)
            {
                if (property == null ||
                    property.DeclaringType == typeof(object) ||
                    !property.CanWrite ||
                    property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                rows.Add(
                    new ScriptField
                    {
                        Name = property.Name,
                        Type = TypeName(property.PropertyType),
                        Declaring = property.DeclaringType != null
                            ? property.DeclaringType.Name
                            : string.Empty,
                        CanWrite = true
                    });
            }

            rows.Sort(
                (a, b) => string.Compare(
                    a.Name,
                    b.Name,
                    StringComparison.OrdinalIgnoreCase));

            return rows;
        }

        //
        // CommandSystem owns the registry; this only groups it by the type
        // whose Register method declared the command, which is how a
        // creator finds the tool a script adds.
        //
        private static Dictionary<Type, List<ScriptCommand>> CommandsByType()
        {
            var map = new Dictionary<Type, List<ScriptCommand>>();

            try
            {
                foreach (KeyValuePair<string, CommandEntry> pair in CommandSystem.Entries)
                {
                    CommandEntry entry = pair.Value;

                    if (entry == null || entry.Handler == null)
                    {
                        continue;
                    }

                    MethodInfo method = entry.Handler.Method;
                    Type owner = method != null ? method.DeclaringType : null;

                    if (owner == null)
                    {
                        continue;
                    }

                    if (!map.TryGetValue(owner, out List<ScriptCommand> rows))
                    {
                        rows = new List<ScriptCommand>();
                        map[owner] = rows;
                    }

                    rows.Add(
                        new ScriptCommand
                        {
                            Name = pair.Key,
                            Access = entry.AccessLevel.ToString(),
                            Usage = AttributeText(method, "UsageAttribute"),
                            Description = AttributeText(method, "DescriptionAttribute")
                        });
                }
            }
            catch
            {
                // A registry read must never take the index down.
            }

            foreach (List<ScriptCommand> rows in map.Values)
            {
                rows.Sort(
                    (a, b) => string.Compare(
                        a.Name,
                        b.Name,
                        StringComparison.OrdinalIgnoreCase));
            }

            return map;
        }

        //
        // [Usage] and [Description] live in Server.Commands. Read by name
        // so this file keeps compiling if either attribute is renamed.
        //
        private static string AttributeText(MethodInfo method, string attributeName)
        {
            try
            {
                foreach (object attribute in method.GetCustomAttributes(true))
                {
                    if (attribute == null ||
                        !string.Equals(
                            attribute.GetType().Name,
                            attributeName,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    PropertyInfo text = attribute.GetType().GetProperty("Description");

                    if (text != null)
                    {
                        return Convert.ToString(text.GetValue(attribute, null));
                    }
                }
            }
            catch
            {
                // Attributes are optional metadata; a failure is not an error.
            }

            return string.Empty;
        }

        private static string TypeName(Type type)
        {
            if (type == null)
            {
                return string.Empty;
            }

            if (type.IsArray)
            {
                return TypeName(type.GetElementType()) + "[]";
            }

            if (!type.IsGenericType)
            {
                return type.Name;
            }

            string name = type.Name;
            int tick = name.IndexOf('`');

            if (tick > 0)
            {
                name = name.Substring(0, tick);
            }

            Type[] arguments = type.GetGenericArguments();
            var parts = new string[arguments.Length];

            for (int index = 0; index < arguments.Length; index++)
            {
                parts[index] = TypeName(arguments[index]);
            }

            return name + "<" + string.Join(", ", parts) + ">";
        }

        private static IEnumerable<Assembly> Assemblies()
        {
            var seen = new HashSet<Assembly>();

            Assembly[] loaded = null;

            try
            {
                loaded = ScriptCompiler.Assemblies;
            }
            catch
            {
                // A shard that has not loaded its scripts yet still has the
                // core assembly, which is where Mobile and Item live.
            }

            if (loaded != null)
            {
                foreach (Assembly assembly in loaded)
                {
                    if (assembly != null && seen.Add(assembly))
                    {
                        yield return assembly;
                    }
                }
            }

            Assembly own = typeof(ScriptIndex).Assembly;

            if (seen.Add(own))
            {
                yield return own;
            }
        }
    }

    public sealed class ScriptEntry
    {
        public string Name { get; set; }

        public string Namespace { get; set; }

        public string Assembly { get; set; }

        public string Kind { get; set; }

        public string BaseType { get; set; }

        public bool Abstract { get; set; }

        public int PropertyCount { get; set; }

        public List<ScriptField> Properties { get; set; }

        public List<ScriptCommand> Commands { get; set; }
    }

    public sealed class ScriptField
    {
        public string Name { get; set; }

        public string Type { get; set; }

        public string Declaring { get; set; }

        public bool CanWrite { get; set; }
    }

    public sealed class ScriptCommand
    {
        public string Name { get; set; }

        public string Access { get; set; }

        public string Usage { get; set; }

        public string Description { get; set; }
    }
}
