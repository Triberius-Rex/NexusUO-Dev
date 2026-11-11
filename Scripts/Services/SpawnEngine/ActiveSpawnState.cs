using System;
using System.Collections.Generic;
using Server;

namespace Server.Engines.JsonSpawner
{
    public class ActiveSpawnState
    {
        // ============================================================
        //  DEFINITION
        // ============================================================

        //
        // Definition backing this runtime state.
        //
        public SpawnDefinition Definition { get; set; }

        // ============================================================
        //  PROGRESSIVE SPAWNER STATE
        // ============================================================

        //
        // Current active tier.
        //
        public int CurrentTier { get; set; } = 1;

        //
        // Kills accumulated within the current tier.
        //
        public int KillsInCurrentTier { get; set; } = 0;

        //
        // Last activity timestamp.
        //
        // Used for future progressive timeout logic.
        //
        public DateTime LastProgressiveActivity
        {
            get;
            set;
        }
            = DateTime.UtcNow;

        // ============================================================
        //  RUNTIME ENTITY TRACKING
        // ============================================================

        //
        // Tracks all active spawned entities.
        //
        // This intentionally stores objects rather than
        // Mobile or Item references exclusively.
        //
        // Supported:
        //
        // Mobile
        // Item
        // Container
        // Future spawnable entity types
        //
        public HashSet<object> LiveEntities
        {
            get;
        }
            = new HashSet<object>();

        // ============================================================
        //  CONSTRUCTION
        // ============================================================

        public ActiveSpawnState(
            SpawnDefinition def)
        {
            Definition = def;
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        public void RegisterEntity(
            object entity)
        {
            if (entity == null)
            {
                return;
            }

            LiveEntities.Add(entity);
        }

        public void UnregisterEntity(
            object entity)
        {
            if (entity == null)
            {
                return;
            }

            LiveEntities.Remove(entity);
        }

        public void ClearEntities()
        {
            LiveEntities.Clear();
        }

        public int ActiveEntityCount
        {
            get
            {
                return LiveEntities.Count;
            }
        }
    }
}
