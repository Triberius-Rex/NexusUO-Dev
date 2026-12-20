using System;
using System.Collections.Generic;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    /// <summary>
    /// A raidable camp: an invisible item that builds tents, a fire, guards and
    /// two treasure chests around its own tile, and removes them again when the
    /// camp has been looted. See Documentation/Engineering/camps.md.
    /// </summary>
    public abstract class BaseCamp : Item
    {
        /// <summary>
        /// The art of the camp item itself, which is never drawn. The camp is a
        /// plain invisible item, not a multi: this client has no art for the camp
        /// multi, so it drew an UNUSED placeholder at the camp tile.
        /// </summary>
        public const int CampItemID = 0x0001;

        /// <summary>
        /// The hue of the tent and the fire. It is the hue the shard's own orc
        /// camps use, and every camp shares it until each camp gets its own art.
        /// </summary>
        protected const int CampHue = 0x33;
        /// <summary>
        /// Every camp in the world, so one clock can look at all of them.
        /// </summary>
        public static List<BaseCamp> All { get; } = new List<BaseCamp>();

        private static bool m_ClockStarted;

        private List<Item> m_Items = new List<Item>();
        private List<Mobile> m_Mobiles = new List<Mobile>();
        private List<GuardSpawn> m_GuardSpawns = new List<GuardSpawn>();
        private bool m_Built;

        ///
        /// How long a killed guard stays gone before the camp puts a new one
        /// in the same spot.
        ///
        public const int GuardRespawnSeconds = 60;

        private sealed class GuardSpawn
        {
            public Type Type;
            public int X;
            public int Y;
            public int Z;
            public Mobile Current;
            public DateTime NextSpawnUtc;
        }

        /// <summary>
        /// The moment the camp removes itself. Empty until both chests are
        /// empty, and kept across a save so a restart does not reset it.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime TimeOfDecay { get; set; }

        /// <summary>
        /// The chest a player opens without a lockpick.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public BaseContainer EasyChest { get; private set; }

        /// <summary>
        /// The chest that needs a lockpick.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public BaseContainer HardChest { get; private set; }

        /// <summary>
        /// How long the camp stays after the last chest is empty.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public virtual TimeSpan DecayDelay => TimeSpan.FromMinutes(30.0);

        /// <summary>
        /// True for a camp that must stay: a town camp or one an event runs.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public bool RestrictDecay { get; set; }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool Decaying => TimeOfDecay != DateTime.MinValue;

        /// <summary>
        /// Set it to true to start the decay clock now, as if both chests were
        /// empty. A GM uses it to watch the camp clean itself up.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public bool ForceDecay
        {
            get => false;
            set
            {
                if (value)
                    SetDecayTime();
            }
        }

        protected BaseCamp()
            : base(CampItemID)
        {
            Movable = false;
            Visible = false;

            All.Add(this);

            // A camp that a spawner or `[add` makes is never deserialized, so the
            // clock starts here as well as in Deserialize.
            EnsureClock();
        }

        // Public so the boot-time serialization check finds it: the check looks
        // for a public (Serial) constructor, and an abstract class is never built
        // from one.
        public BaseCamp(Serial serial)
            : base(serial)
        {
        }

        /// <summary>
        /// The tent: the two wall pieces the shard's own orc camps use, one on the
        /// camp tile and one a tile east and north, in <see cref="CampHue"/>.
        /// </summary>
        protected void AddTent()
        {
            AddItem(new Static(0x02EB) { Hue = CampHue }, 0, 0, 0);
            AddItem(new Static(0x02EC) { Hue = CampHue }, 1, -1, 0);
        }

        /// <summary>
        /// The campfire four tiles south, with the cauldron on it.
        /// </summary>
        protected void AddCampfire()
        {
            AddItem(new Static(0x0DE3), 0, 4, 0);
            AddItem(new Static(0x0974), 0, 4, 1);
        }

        /// <summary>
        /// Places the tent, the fire, the chests and the guards. Called once,
        /// when the camp first stands on a facet.
        /// </summary>
        public virtual void AddComponents()
        {
        }

        /// <summary>
        /// Runs <see cref="AddComponents"/> the first time the camp has a real
        /// map, so a camp the spawner or `[Add` places is built as well.
        /// </summary>
        public void Build()
        {
            if (m_Built || Deleted || Map == null || Map == Map.Internal)
                return;

            m_Built = true;

            AddComponents();
        }

        /// <summary>
        /// Puts an item of the camp on a tile of the camp, with the z raised
        /// until the art fits.
        /// </summary>
        public virtual void AddItem(Item item, int xOffset, int yOffset, int zOffset)
        {
            if (item == null || Map == null)
                return;

            item.Movable = false;

            m_Items.Add(item);

            int x = X + xOffset;
            int y = Y + yOffset;

            item.MoveToWorld(new Point3D(x, y, ItemZ(x, y, item.ItemData.Height) + zOffset), Map);
        }

        /// <summary>
        /// Puts a guard, pet or vendor of the camp on a tile of the camp. A
        /// creature gets the spot as its home, so it stays at the camp.
        /// </summary>
        public virtual void AddMobile(Mobile m, int xOffset, int yOffset, int zOffset)
        {
            if (m == null || Map == null)
                return;

            if (!m_Mobiles.Contains(m))
                m_Mobiles.Add(m);

            int x = X + xOffset;
            int y = Y + yOffset;

            Point3D spot = new Point3D(x, y, MobileZ(x, y) + zOffset);

            m.MoveToWorld(spot, Map);

            BaseCreature bc = m as BaseCreature;

            if (bc != null)
            {
                bc.Home = spot;
                bc.RangeHome = 6;
            }

            if (bc != null && !(m is BaseVendor))
                RecordGuard(m, xOffset, yOffset, zOffset);
        }

        private void RecordGuard(Mobile m, int xOffset, int yOffset, int zOffset)
        {
            if (m_GuardSpawns == null)
                m_GuardSpawns = new List<GuardSpawn>();

            GuardSpawn slot = null;

            foreach (GuardSpawn spawn in m_GuardSpawns)
            {
                if (spawn.Type != m.GetType() ||
                    spawn.X != xOffset || spawn.Y != yOffset || spawn.Z != zOffset)
                    continue;

                if (spawn.Current == null || spawn.Current.Deleted || !spawn.Current.Alive)
                {
                    slot = spawn;
                    break;
                }
            }

            if (slot == null)
            {
                slot = new GuardSpawn
                {
                    Type = m.GetType(),
                    X = xOffset,
                    Y = yOffset,
                    Z = zOffset
                };

                m_GuardSpawns.Add(slot);
            }

            slot.Current = m;
            slot.NextSpawnUtc = DateTime.MinValue;
        }

        ///
        /// Puts a new guard in the spot of one that died, after the respawn
        /// delay. Called by the ten-second camp clock.
        ///
        public void CheckGuards()
        {
            if (Deleted || Map == null || Map == Map.Internal ||
                m_GuardSpawns == null || m_GuardSpawns.Count == 0)
                return;

            DateTime now = DateTime.UtcNow;

            foreach (GuardSpawn spawn in m_GuardSpawns.ToArray())
            {
                if (spawn == null || spawn.Type == null)
                    continue;

                Mobile current = spawn.Current;

                if (current != null && !current.Deleted && current.Alive)
                {
                    spawn.NextSpawnUtc = DateTime.MinValue;
                    continue;
                }

                if (current != null && current.Deleted && m_Mobiles != null)
                    m_Mobiles.Remove(current);

                if (spawn.NextSpawnUtc == DateTime.MinValue)
                {
                    spawn.NextSpawnUtc = now + TimeSpan.FromSeconds(GuardRespawnSeconds);
                    continue;
                }

                if (now < spawn.NextSpawnUtc)
                    continue;

                Mobile replacement = null;

                try
                {
                    replacement = Activator.CreateInstance(spawn.Type) as Mobile;
                }
                catch
                {
                    replacement = null;
                }

                if (replacement == null)
                {
                    spawn.NextSpawnUtc = now + TimeSpan.FromSeconds(GuardRespawnSeconds);
                    continue;
                }

                AddMobile(replacement, spawn.X, spawn.Y, spawn.Z);
            }
        }

        /// <summary>
        /// The two chests of a camp: one that opens by hand and one that needs a
        /// lockpick. A subclass calls it from <see cref="AddComponents"/>.
        /// </summary>
        protected virtual void AddCampChests()
        {
            EasyChest = new WoodenTreasureChest { Locked = false };
            AddItem(EasyChest, 2, 2, 0);

            HardChest = new MetalTreasureChest();
            AddItem(HardChest, -2, -2, 0);
        }

        /// <summary>
        /// Starts the decay clock when both chests are empty, and removes the
        /// camp when the clock runs out. The ten-second clock calls it.
        /// </summary>
        public void CheckDecay()
        {
            if (Deleted || RestrictDecay || Map == null || Map == Map.Internal)
                return;

            if (!Decaying)
            {
                if (Empty(EasyChest) && Empty(HardChest))
                    SetDecayTime();

                return;
            }

            if (DateTime.UtcNow >= TimeOfDecay)
                Delete();
        }

        public void SetDecayTime()
        {
            if (Deleted || RestrictDecay)
                return;

            TimeOfDecay = DateTime.UtcNow + DecayDelay;
        }

        private static bool Empty(Container chest)
        {
            return chest == null || chest.Deleted || chest.Items.Count == 0;
        }

        private int ItemZ(int x, int y, int height)
        {
            int z = Map.GetAverageZ(x, y);

            if (Map.CanFit(x, y, z, height))
                return z;

            for (int step = 1; step <= 39; step++)
            {
                if (Map.CanFit(x, y, z + step, height))
                    return z + step;
            }

            return z;
        }

        private int MobileZ(int x, int y)
        {
            int z = Map.GetAverageZ(x, y);

            if (Map.CanSpawnMobile(x, y, z))
                return z;

            for (int step = 1; step <= 39; step++)
            {
                if (Map.CanSpawnMobile(x, y, z + step))
                    return z + step;
            }

            return z;
        }

        public override void OnLocationChange(Point3D old)
        {
            base.OnLocationChange(old);

            int dx = X - old.X;
            int dy = Y - old.Y;
            int dz = Z - old.Z;

            if (m_Items != null)
            {
                foreach (Item item in m_Items)
                {
                    if (item == null || item.Deleted)
                        continue;

                    item.Location = new Point3D(item.X + dx, item.Y + dy, item.Z + dz);
                }
            }

            if (m_Mobiles != null)
            {
                foreach (Mobile m in m_Mobiles)
                {
                    if (m == null || m.Deleted)
                        continue;

                    m.Location = new Point3D(m.X + dx, m.Y + dy, m.Z + dz);

                    BaseCreature bc = m as BaseCreature;

                    if (bc != null)
                        bc.Home = m.Location;
                }
            }

            Build();
        }

        public override void OnMapChange()
        {
            base.OnMapChange();

            // `Item.MoveToWorld` calls OnLocationChange before it sets m_Map and
            // OnMapChange after it, so this is the first hook where the camp has
            // a facet to build on.
            if (m_Items != null)
            {
                foreach (Item item in m_Items)
                {
                    if (item != null && !item.Deleted)
                        item.Map = Map;
                }
            }

            if (m_Mobiles != null)
            {
                foreach (Mobile m in m_Mobiles)
                {
                    if (m != null && !m.Deleted)
                        m.Map = Map;
                }
            }

            Build();
        }

        public override void OnAfterDelete()
        {
            base.OnAfterDelete();

            if (m_Items != null)
            {
                foreach (Item item in m_Items)
                {
                    if (item != null && !item.Deleted)
                        item.Delete();
                }

                m_Items.Clear();
            }

            if (m_Mobiles != null)
            {
                foreach (Mobile m in m_Mobiles)
                {
                    if (m != null && !m.Deleted)
                        m.Delete();
                }

                m_Mobiles.Clear();
            }

            All.Remove(this);
        }

        public virtual void EnsureClock()
        {
            if (m_ClockStarted)
                return;

            m_ClockStarted = true;

            new CampClock().Start();
        }

        /// <summary>
        /// Ten seconds is short enough for a 30-minute camp and cheap enough for
        /// a shard that has none: the list is empty until a camp exists.
        /// </summary>
        private class CampClock : Timer
        {
            public CampClock()
                : base(TimeSpan.FromSeconds(10.0), TimeSpan.FromSeconds(10.0))
            {
            }

            protected override void OnTick()
            {
                foreach (BaseCamp camp in All.ToArray())
                {
                    camp.CheckGuards();
                    camp.CheckDecay();
                }
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1); // version

            writer.Write(EasyChest);
            writer.Write(HardChest);
            writer.WriteItemList(m_Items, true);
            writer.WriteMobileList(m_Mobiles, true);
            writer.WriteDeltaTime(TimeOfDecay);
            writer.Write(m_Built);

            if (m_GuardSpawns == null)
                m_GuardSpawns = new List<GuardSpawn>();

            writer.Write(m_GuardSpawns.Count);

            foreach (GuardSpawn spawn in m_GuardSpawns)
            {
                writer.Write(spawn.Type == null ? string.Empty : spawn.Type.FullName);
                writer.Write(spawn.X);
                writer.Write(spawn.Y);
                writer.Write(spawn.Z);
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            EasyChest = reader.ReadItem() as BaseContainer;
            HardChest = reader.ReadItem() as BaseContainer;
            m_Items = reader.ReadStrongItemList();
            m_Mobiles = reader.ReadStrongMobileList();
            TimeOfDecay = reader.ReadDeltaTime();
            m_Built = reader.ReadBool();

            m_GuardSpawns = new List<GuardSpawn>();

            if (version >= 1)
            {
                int guardCount = reader.ReadInt();

                for (int i = 0; i < guardCount; i++)
                {
                    string typeName = reader.ReadString();
                    int gx = reader.ReadInt();
                    int gy = reader.ReadInt();
                    int gz = reader.ReadInt();

                    Type type = string.IsNullOrEmpty(typeName)
                        ? null
                        : ScriptCompiler.FindTypeByName(typeName, false);

                    if (type == null)
                        continue;

                    m_GuardSpawns.Add(new GuardSpawn { Type = type, X = gx, Y = gy, Z = gz });
                }

                // Link the live guards a save carried to their slots, so a
                // camp saved while its guards stand does not respawn duplicates.
                if (m_Mobiles != null)
                {
                    foreach (Mobile m in m_Mobiles)
                    {
                        if (m == null || m.Deleted || !m.Alive ||
                            !(m is BaseCreature) || m is BaseVendor)
                            continue;

                        GuardSpawn best = null;
                        int bestDistance = int.MaxValue;

                        foreach (GuardSpawn spawn in m_GuardSpawns)
                        {
                            if (spawn.Type != m.GetType() || spawn.Current != null)
                                continue;

                            int dx = (X + spawn.X) - m.X;
                            int dy = (Y + spawn.Y) - m.Y;
                            int distance = (dx * dx) + (dy * dy);

                            if (distance < bestDistance)
                            {
                                bestDistance = distance;
                                best = spawn;
                            }
                        }

                        if (best != null)
                            best.Current = m;
                    }
                }
            }
            else if (m_Mobiles != null)
            {
                //
                // A camp saved before guards were recorded rebuilt its slots
                // from the guards it still has: their home is the spot the
                // camp put them on.
                //
                foreach (Mobile m in m_Mobiles)
                {
                    if (m == null || m.Deleted || !(m is BaseCreature bc) || m is BaseVendor)
                        continue;

                    int gx = bc.Home.X - X;
                    int gy = bc.Home.Y - Y;

                    m_GuardSpawns.Add(new GuardSpawn
                    {
                        Type = m.GetType(),
                        X = gx,
                        Y = gy,
                        Z = 0,
                        Current = m.Alive ? m : null
                    });
                }
            }

            // A camp saved before this change was a multi, so its saved item id is
            // the multi id, and that art is not on this client. The camp goes back
            // to the invisible item id here.
            ItemID = CampItemID;
            Movable = false;
            Visible = false;

            All.Add(this);
            EnsureClock();

            // A camp saved before it was built, or one whose tile had no map
            // when it loaded, is built on its next move.
            if (!m_Built)
                Build();
        }
    }
}
