// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;

namespace Server.Engines.JsonSpawner
{
    //
    // Extension points for spawn behaviour the engine does not own:
    // invasions, events, quest spawns, scripted encounters.
    //
    // A hook is selected by the node's Kind, which is the same field the
    // invasion kind already uses. Registering a kind does not change how
    // the node fills; it only lets that kind answer the four questions
    // below. Without a registered hook every call is a no-op, so a node
    // behaves exactly as it did before hooks existed.
    //
    // The engine calls these on the world thread, inside its own spawn
    // path. Keep them cheap and never start a timer that touches the
    // entity after it has been deleted.
    //
    public interface ISpawnerHook
    {
        //
        // Veto point, before the entity is constructed. Returning false
        // skips this attempt without counting it as a failure.
        //
        bool BeforeSpawn(ActiveSpawnState state, SpawnEntry entry);

        //
        // Last word on where the entity lands. `suggested` is what
        // TileValidator produced; return it unchanged to accept.
        //
        Point3D GetSpawnPosition(
            ActiveSpawnState state,
            SpawnEntry entry,
            Point3D suggested);

        //
        // The entity is in the world, owned by the node and counted.
        //
        void OnSpawned(ActiveSpawnState state, SpawnEntry entry, object entity);

        //
        // The entity died. The node has already released its slot and
        // queued the respawn when this runs.
        //
        void OnSpawnedDeath(ActiveSpawnState state, SpawnEntry entry, object entity);
    }

    public static class SpawnerHooks
    {
        private static readonly Dictionary<string, ISpawnerHook> Hooks =
            new Dictionary<string, ISpawnerHook>(
                StringComparer.OrdinalIgnoreCase);

        //
        // One hook per Kind. Registering the same kind twice is a
        // programming error, not a merge: two hooks answering the same
        // question would make the node's behaviour depend on load order.
        //
        public static void Register(string kind, ISpawnerHook hook)
        {
            if (String.IsNullOrWhiteSpace(kind))
            {
                throw new ArgumentException("A spawner hook needs a kind.", nameof(kind));
            }

            if (hook == null)
            {
                throw new ArgumentNullException(nameof(hook));
            }

            if (Hooks.ContainsKey(kind))
            {
                throw new InvalidOperationException(
                    $"A spawner hook for kind '{kind}' is already registered.");
            }

            Hooks[kind] = hook;
        }

        public static ISpawnerHook For(SpawnDefinition def)
        {
            if (def == null || String.IsNullOrWhiteSpace(def.Kind))
            {
                return null;
            }

            return Hooks.TryGetValue(def.Kind, out ISpawnerHook hook)
                ? hook
                : null;
        }

        public static bool BeforeSpawn(ActiveSpawnState state, SpawnEntry entry)
        {
            ISpawnerHook hook = For(state?.Definition);

            return hook == null || hook.BeforeSpawn(state, entry);
        }

        public static Point3D GetSpawnPosition(
            ActiveSpawnState state,
            SpawnEntry entry,
            Point3D suggested)
        {
            ISpawnerHook hook = For(state?.Definition);

            return hook == null
                ? suggested
                : hook.GetSpawnPosition(state, entry, suggested);
        }

        public static void OnSpawned(
            ActiveSpawnState state,
            SpawnEntry entry,
            object entity)
        {
            For(state?.Definition)?.OnSpawned(state, entry, entity);
        }

        public static void OnSpawnedDeath(
            ActiveSpawnState state,
            SpawnEntry entry,
            object entity)
        {
            For(state?.Definition)?.OnSpawnedDeath(state, entry, entity);
        }
    }
}
