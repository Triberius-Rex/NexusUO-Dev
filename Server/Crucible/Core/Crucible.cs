// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Server.Crucible
{
    public static class Crucible
    {
        private static readonly List<IFramework> _frameworks = new();

        public static bool Initialized { get; private set; }

        public static IReadOnlyList<IFramework> Frameworks => _frameworks;

        //
        // Runs from ScriptCompiler.Invoke("Initialize").
        //
        // Priority 1000 is the slot the spawn engine used to
        // claim for itself, so framework registration keeps
        // the same ordering relative to other scripts.
        //
        [CallPriority(1000)]
        public static void Initialize()
        {
            if (Initialized)
            {
                return;
            }

            Initialized = true;

            Console.WriteLine("Crucible: Initialized");

            DiscoverFrameworks();

            Console.WriteLine(
                $"Crucible: {_frameworks.Count} framework(s) registered.");
        }

        public static void Register(IFramework framework)
        {
            if (framework == null)
            {
                throw new ArgumentNullException(nameof(framework));
            }

            if (_frameworks.Exists(f =>
                string.Equals(
                    f.Name,
                    framework.Name,
                    StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"Framework '{framework.Name}' is already registered.");
            }

            _frameworks.Add(framework);

            Console.WriteLine(
                $"Crucible: Registered Framework [{framework.Name}]");
        }

        private static void DiscoverFrameworks()
        {
            foreach (Assembly assembly in GetFrameworkAssemblies())
            {
                DiscoverFrameworks(assembly);
            }
        }

        private static void DiscoverFrameworks(Assembly assembly)
        {
            foreach (Type type in assembly.GetTypes())
            {
                if (!typeof(IFramework).IsAssignableFrom(type))
                {
                    continue;
                }

                if (type.IsInterface || type.IsAbstract)
                {
                    continue;
                }

                Console.WriteLine($"Crucible: Found framework type [{type.Name}]");
                IFramework framework = (IFramework)Activator.CreateInstance(type);

                Register(framework);

                framework.Register();
            }
        }

        //
        // Frameworks can live in the script assembly as well,
        // which is where content-layer frameworks such as the
        // spawn engine are compiled.
        //
        private static IEnumerable<Assembly> GetFrameworkAssemblies()
        {
            Assembly[] assemblies = ScriptCompiler.Assemblies;

            if (assemblies == null || assemblies.Length == 0)
            {
                yield return typeof(Crucible).Assembly;
                yield break;
            }

            var seen = new HashSet<Assembly>();

            for (var index = 0; index < assemblies.Length; index++)
            {
                Assembly assembly = assemblies[index];

                if (assembly == null || !seen.Add(assembly))
                {
                    continue;
                }

                yield return assembly;
            }
        }
    }
}
