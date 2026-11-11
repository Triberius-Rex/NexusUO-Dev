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
            var assembly = typeof(Crucible).Assembly;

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
    }
}
