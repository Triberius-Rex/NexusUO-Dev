// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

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

        //
        // Set once the node's non-patrol column has settled and its
        // ArrivalEvent has been started or attempted, or once a failure has
        // stopped a later arrival. Runtime only; the attachments carry a
        // marker across a shard restart. Despawn and respawn clear it for the
        // next force.
        //
        public bool ArrivalHandled { get; set; }

        //
        // Set once the node's FailureEvent has been started or attempted, or
        // once a non-patrol column settled without failing. Runtime only; the
        // attachments carry the failure marker across a shard restart.
        //
        public bool FailureHandled { get; set; }

        //
        // True only when the failure event actually fired or was attempted.
        // New creatures spawned while the node is already failed carry the
        // failure marker from this flag.
        //
        public bool FailureFired { get; set; }

        //
        // When the current stretch without route progress began. The watcher
        // starts it on the first sample of a live force, so a node built
        // long before its scheduled window opens does not start with an old
        // timer. Watcher runtime only.
        //
        public DateTime FailureProgressSinceUtc { get; set; } = DateTime.UtcNow;

        //
        // Hash of the live route positions seen by the failure watcher and
        // whether it has sampled once. Runtime only.
        //
        public int FailureProgressKey { get; set; }

        public bool FailureProgressSet { get; set; }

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

        //
        // Clear arrival/failure latches and the failure timeout window for a
        // fresh force. Despawn and scheduled window close both call this so a
        // later force cannot inherit an old marker or an old timer.
        //
        public void ResetRouteOutcome()
        {
            ArrivalHandled = false;
            FailureHandled = false;
            FailureFired = false;
            FailureProgressKey = 0;
            FailureProgressSet = false;
            FailureProgressSinceUtc = DateTime.UtcNow;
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
