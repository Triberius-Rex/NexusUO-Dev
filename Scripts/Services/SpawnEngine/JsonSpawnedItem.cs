using Server;
using Server.Items;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnedItem : Item
    {
        //
        // The location where the item originally spawned
        //
        private Point3D _spawnLocation;

        //
        // Prevent double-processing when the item is consumed
        //
        private bool _consumed;

        public JsonSpawnedItem(int itemID) : base(itemID)
        {
        }

        public JsonSpawnedItem(Serial serial) : base(serial)
        {
        }

        // ============================================================
        //  AFTER SPAWN
        // ============================================================

        public override void OnAfterSpawn()
        {
            base.OnAfterSpawn();
            _spawnLocation = Location;
        }

        // ============================================================
        //  LOCATION CHANGE = ITEM CONSUMED
        // ============================================================

        public override void OnLocationChange(Point3D oldLocation)
        {
            base.OnLocationChange(oldLocation);

            if (_consumed)
                return;

            //
            // If the item moves from its spawn location,
            // it is considered "consumed" and triggers respawn logic.
            //
            if (Location.X != _spawnLocation.X ||
                Location.Y != _spawnLocation.Y ||
                Location.Z != _spawnLocation.Z)
            {
                _consumed = true;

                //
                // IMPORTANT FIX:
                // NexusUO cannot cast Item → Mobile.
                // The engine now tracks ownership using Dictionary<object,…>
                //
                JsonSpawnerEngine.HandleItemConsumed(this);
            }
        }

        // ============================================================
        //  SERIALIZATION
        // ============================================================

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt(); // version
        }
    }
}
