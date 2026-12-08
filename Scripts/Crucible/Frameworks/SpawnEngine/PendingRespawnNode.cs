using System;

namespace Server.Engines.JsonSpawner
{
    public class PendingRespawnNode
    {
        //
        // Which spawner this respawn belongs to
        //
        public ActiveSpawnState SpawnState { get; set; }

        //
        // Which entry is being respawned
        //
        public SpawnEntry TargetEntry { get; set; }

        //
        // When the respawn should occur
        //
        public DateTime ExecutionTime { get; set; }
    }
}
