// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server;
using Server.Items;

namespace Server.Engines.JsonSpawner
{
    //
    // Legacy item wrapper.
    //
    // The engine now spawns real template types, so new spawns are
    // not wrapped in this class. It stays for saves that still hold
    // instances of it, and it retires a spawn the same way the engine
    // does: when the item leaves the world for a container or mobile.
    //
    public class JsonSpawnedItem : Item
    {
        public JsonSpawnedItem(int itemID) : base(itemID)
        {
        }

        public JsonSpawnedItem(Serial serial) : base(serial)
        {
        }

        // ============================================================
        //  PARENT CHANGE = ITEM CONSUMED
        // ============================================================

        protected override void OnParentChanged(object oldParent)
        {
            base.OnParentChanged(oldParent);

            if (oldParent != null || Parent == null)
                return;

            JsonSpawnerEngine.HandleItemConsumed(this);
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
