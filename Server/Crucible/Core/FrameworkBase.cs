// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Server.Crucible
{
    public abstract class FrameworkBase : IFramework
    {
        private readonly List<IModule> _modules = new();

        public abstract string Id { get; }

        public abstract string Name { get; }

        public IReadOnlyList<IModule> Modules => _modules;

        public virtual void Register()
        {
            Console.WriteLine(
                $"{GetType().Name}: Registering modules");

            DiscoverModules();

            Console.WriteLine(
                $"{GetType().Name}: {_modules.Count} module(s) registered.");
        }

        protected virtual void DiscoverModules()
        {
            Assembly assembly = GetType().Assembly;

            foreach (Type type in assembly.GetTypes())
            {
                if (!typeof(IModule).IsAssignableFrom(type))
                {
                    continue;
                }

                if (type.IsInterface || type.IsAbstract)
                {
                    continue;
                }

                IModule module =
                    (IModule)Activator.CreateInstance(type);

                if (!string.Equals(
                    module.FrameworkId,
                    Id,
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Console.WriteLine(
                    $"{GetType().Name}: Found module type [{type.Name}]");

                _modules.Add(module);

                Console.WriteLine(
                    $"{GetType().Name}: Registered Module [{module.Name}]");

                module.Register();
            }
        }
    }
}
