using System;
using System.Collections.Generic;
using Server.Commands;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    /// <summary>
    /// Holds barrel contents that fit neither the backpack nor the bank box. The
    /// crate sits on Map.Internal, so it saves with the world and nobody can walk
    /// up to it. A one-minute check hands the items over as room appears, and
    /// PlayerMobile.OnLogin tries again after the character logs in.
    /// </summary>
    public class IdocHold : Container
    {
        private const int RetrySeconds = 30;

        private static readonly Dictionary<int, IdocHold> m_Table = new Dictionary<int, IdocHold>();
        private static Timer m_Timer;

        private int m_OwnerSerial;

        public static void Initialize()
        {
            CommandSystem.Register("IdocHolds", AccessLevel.GameMaster, IdocHolds_OnCommand);
        }

        //
        // Lists the hold crates whose character is gone, and gives one crate's
        // items to a living character. Those crates sit on Map.Internal, so this
        // command is the way a GM finds them without reading the save files.
        //
        [Usage("IdocHolds [number character]")]
        [Description("Lists orphaned IDOC hold crates whose owner is gone. With a list number and a character name, gives that crate's items to the character.")]
        private static void IdocHolds_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;
            List<IdocHold> orphans = new List<IdocHold>();

            foreach (Item item in World.Items.Values)
            {
                if (item is IdocHold hold && !hold.Deleted && hold.Items.Count > 0 && hold.Owner == null)
                    orphans.Add(hold);
            }

            orphans.Sort((a, b) => a.Serial.Value.CompareTo(b.Serial.Value));

            if (e.Length == 0)
            {
                if (orphans.Count == 0)
                {
                    from.SendMessage("No orphaned IDOC hold crates.");
                    return;
                }

                from.SendMessage("{0} orphaned IDOC hold crate(s):", orphans.Count);

                for (int i = 0; i < orphans.Count; i++)
                {
                    IdocHold hold = orphans[i];
                    from.SendMessage("#{0}: serial {1}, former owner {2}, {3} item(s)", i + 1, hold.Serial, hold.OwnerSerial, hold.Items.Count);
                }

                from.SendMessage("Use [IdocHolds <number> <character> to give one crate's items to a character.");
                return;
            }

            if (e.Length < 2)
            {
                from.SendMessage("Use [IdocHolds or [IdocHolds <number> <character>.");
                return;
            }

            int number = e.GetInt32(0);

            if (number < 1 || number > orphans.Count)
            {
                from.SendMessage("Use a list number between 1 and {0}.", orphans.Count);
                return;
            }

            string name = e.GetString(1);
            Mobile target = null;

            foreach (Mobile m in World.Mobiles.Values)
            {
                if (m != null && !m.Deleted && m is PlayerMobile && Insensitive.Equals(m.Name, name))
                {
                    target = m;
                    break;
                }
            }

            if (target == null)
            {
                from.SendMessage("No character named '{0}' was found.", name);
                return;
            }

            IdocHold crate = orphans[number - 1];
            List<Item> items = new List<Item>(crate.Items);
            int given = 0;

            foreach (Item item in items)
            {
                if (item == null || item.Deleted)
                    continue;

                if (Give(target, item) || Hold(target, item))
                    given++;
            }

            if (crate.Items.Count == 0)
            {
                m_Table.Remove(crate.OwnerSerial);
                crate.Delete();
            }

            from.SendMessage("Gave {0} item(s) from crate {1} to {2}.", given, crate.Serial, target.Name);
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public Mobile Owner => World.FindMobile(m_OwnerSerial);

        [CommandProperty(AccessLevel.GameMaster)]
        public int OwnerSerial => m_OwnerSerial;

        [CommandProperty(AccessLevel.GameMaster)]
        public int HeldCount => Items.Count;

        [Constructable]
        public IdocHold(Mobile owner)
            : base(0xE76)
        {
            Name = "IDOC barrel overflow";
            Movable = false;
            Weight = 0.0;

            m_OwnerSerial = owner == null ? 0 : owner.Serial.Value;
        }

        public IdocHold(Serial serial)
            : base(serial)
        {
        }

        /// <summary>
        /// Puts one item in the backpack. False when the pack refuses it.
        /// </summary>
        public static bool GiveToPack(Mobile m, Item item)
        {
            if (m == null || item == null || item.Deleted)
                return false;

            Container pack = m.Backpack;

            return pack != null && pack.TryDropItem(m, item, false);
        }

        /// <summary>
        /// Puts one item in the bank box. The box is created when the character
        /// has never opened one. False when the box refuses it.
        /// </summary>
        public static bool GiveToBank(Mobile m, Item item)
        {
            if (m == null || item == null || item.Deleted)
                return false;

            BankBox bank = m.BankBox;

            return bank != null && bank.TryDropItem(m, item, false);
        }

        /// <summary>
        /// Backpack first, bank box second.
        /// </summary>
        public static bool Give(Mobile m, Item item)
        {
            return GiveToPack(m, item) || GiveToBank(m, item);
        }

        /// <summary>
        /// Keeps an item that neither container takes. True when the crate
        /// accepted it.
        /// </summary>
        public static bool Hold(Mobile m, Item item)
        {
            if (m == null || item == null || item.Deleted)
                return false;

            IdocHold hold = Find(m, true);

            if (hold == null)
                return false;

            hold.DropItem(item);

            EnsureTimer();

            return true;
        }

        public static IdocHold Find(Mobile m, bool create)
        {
            if (m == null)
                return null;

            int serial = m.Serial.Value;

            if (m_Table.TryGetValue(serial, out IdocHold hold))
            {
                if (hold != null && !hold.Deleted)
                    return hold;

                m_Table.Remove(serial);
            }

            if (!create)
                return null;

            hold = new IdocHold(m);
            hold.MoveToWorld(new Point3D(0, 0, 0), Map.Internal);
            m_Table[serial] = hold;

            return hold;
        }

        /// <summary>
        /// Hands over everything the crate holds that now fits.
        /// </summary>
        public static void Deliver(Mobile m)
        {
            if (m == null || m.Deleted)
                return;

            if (!m_Table.TryGetValue(m.Serial.Value, out IdocHold hold) || hold == null)
                return;

            if (hold.Deleted)
            {
                m_Table.Remove(m.Serial.Value);
                return;
            }

            List<Item> held = new List<Item>(hold.Items);
            int delivered = 0;

            foreach (Item item in held)
            {
                if (item == null || item.Deleted)
                    continue;

                if (Give(m, item))
                    delivered++;
            }

            if (delivered > 0 && m.NetState != null)
                m.SendMessage("The items held from the IDOC barrels are now in your backpack or your bank box.");

            if (hold.Items.Count == 0)
            {
                m_Table.Remove(m.Serial.Value);
                hold.Delete();
            }
        }

        private static void EnsureTimer()
        {
            if (m_Timer != null && m_Timer.Running)
                return;

            m_Timer = Timer.DelayCall(TimeSpan.FromSeconds(RetrySeconds), TimeSpan.FromSeconds(RetrySeconds), Flush);
        }

        private static void Flush()
        {
            if (m_Table.Count == 0)
            {
                if (m_Timer != null)
                {
                    m_Timer.Stop();
                    m_Timer = null;
                }

                return;
            }

            List<KeyValuePair<int, IdocHold>> holds = new List<KeyValuePair<int, IdocHold>>(m_Table);

            foreach (KeyValuePair<int, IdocHold> pair in holds)
            {
                IdocHold hold = pair.Value;

                if (hold == null || hold.Deleted)
                {
                    m_Table.Remove(pair.Key);
                    continue;
                }

                Mobile owner = hold.Owner;

                if (owner == null)
                {
                    // The character is gone. The crate keeps the items for a GM
                    // and stops asking for the owner.
                    m_Table.Remove(pair.Key);
                    continue;
                }

                Deliver(owner);
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version

            writer.Write(m_OwnerSerial);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt();

            m_OwnerSerial = reader.ReadInt();

            if (m_OwnerSerial != 0)
                m_Table[m_OwnerSerial] = this;

            if (Items.Count > 0)
                EnsureTimer();
        }
    }
}
