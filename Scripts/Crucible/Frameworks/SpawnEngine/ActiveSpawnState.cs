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
        //  FILL HEALTH
        // ============================================================

        //
        // Fills that produced nothing, back to back. Reset by a fill that
        // lands at least one entity. A node that never fills is almost
        // always misconfigured (template gone, node underwater, tile
        // unreachable), and retrying it every respawn only hides that.
        //
        public int ConsecutiveFillFailures { get; set; }

        //
        // Set once ConsecutiveFillFailures reaches the engine threshold.
        // Runtime only: a restart gives the node a fresh chance.
        //
        public bool Abandoned { get; set; }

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
