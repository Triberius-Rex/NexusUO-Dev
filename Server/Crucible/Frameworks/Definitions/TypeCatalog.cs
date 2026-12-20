// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Server.Crucible.Definitions
{
    //
    // Name -> ContentKind for the compiled creature and item classes.
    //
    // ContentRegistry.KindOf used to answer this with ScriptCompiler.FindTypeByName
    // on every question. That still works, but it is a reflection lookup per
    // reference and it cannot be listed: an author asking "which item types
    // exist" had to read the Lab's constructible catalogue instead.
    //
    // The catalog is deliberately only Mobile/Item. Everything else stays
    // Unknown here and falls through to FindTypeByName in KindOf, so the
    // classification of a non-content class is unchanged.
    //
    // Types do not change while the shard runs, so this is built once and
    // never rebuilt: [ContentRegistry reload does not pay for it again.
    //
    public sealed class TypeCatalog
    {
        private static readonly Lazy<TypeCatalog> _current =
            new Lazy<TypeCatalog>(() => new TypeCatalog());

        public static TypeCatalog Current
        {
            get { return _current.Value; }
        }

        private readonly object _gate = new object();

        private Dictionary<string, ContentKind> _kinds =
            new Dictionary<string, ContentKind>(StringComparer.OrdinalIgnoreCase);

        public void Rebuild()
        {
            var kinds = new Dictionary<string, ContentKind>(
                StringComparer.OrdinalIgnoreCase);

            foreach (Assembly assembly in Assemblies())
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    var loaded = new List<Type>();

                    foreach (Type type in ex.Types)
                    {
                        if (type != null)
                        {
                            loaded.Add(type);
                        }
                    }

                    types = loaded.ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (type == null ||
                        type.IsGenericTypeDefinition ||
                        kinds.ContainsKey(type.Name))
                    {
                        continue;
                    }

                    ContentKind kind = Classify(type);

                    if (kind != ContentKind.Unknown)
                    {
                        kinds[type.Name] = kind;
                    }
                }
            }

            lock (_gate)
            {
                _kinds = kinds;
            }
        }

        //
        // Unknown means "not a creature or an item". The caller still
        // falls back to FindTypeByName, which is what classifies
        // everything else.
        //
        public ContentKind KindOf(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return ContentKind.Unknown;
            }

            lock (_gate)
            {
                return _kinds.TryGetValue(name.Trim(), out ContentKind kind)
                    ? kind
                    : ContentKind.Unknown;
            }
        }

        public List<KeyValuePair<string, ContentKind>> All()
        {
            lock (_gate)
            {
                var list = new List<KeyValuePair<string, ContentKind>>(_kinds);

                list.Sort(
                    (a, b) => string.Compare(
                        a.Key,
                        b.Key,
                        StringComparison.OrdinalIgnoreCase));

                return list;
            }
        }

        private static ContentKind Classify(Type type)
        {
            if (typeof(Mobile).IsAssignableFrom(type))
            {
                return ContentKind.Creature;
            }

            if (typeof(Item).IsAssignableFrom(type))
            {
                return ContentKind.Item;
            }

            return ContentKind.Unknown;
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
                // A shard that has not compiled scripts yet still has the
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

            Assembly own = typeof(TypeCatalog).Assembly;

            if (seen.Add(own))
            {
                yield return own;
            }
        }
    }
}
