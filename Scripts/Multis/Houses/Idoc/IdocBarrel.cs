using System;
using System.Collections.Generic;
using Server.Items;
using Server.Network;

namespace Server.Multis
{
    /// <summary>
    /// The hit rule both barrels share: the attacker must be unarmed, the damage
    /// is fixed, and a barrel that holds loot also needs room for it.
    /// </summary>
    public static class IdocBarrelRules
    {
        public const int LootItems = 50;
        public const int LootStones = 100;

        public static bool CanDamage(bool breakable, bool deleted)
        {
            return breakable && !deleted;
        }

        public static bool CheckHit(Mobile attacker, bool breakable, bool deleted, bool needsRoom, bool needsOnFoot = false)
        {
            if (attacker == null || !CanDamage(breakable, deleted))
                return false;

            if (needsOnFoot && attacker.Mounted)
            {
                attacker.SendMessage("You must be on foot to break the barrel.");
                return false;
            }

            if (!(attacker.Weapon is Fists))
            {
                attacker.SendMessage("You must be unarmed to break the barrel.");
                return false;
            }

            if (needsRoom && !HasLootRoom(attacker))
            {
                attacker.SendMessage("You must be able to hold 50 items and 100 stones in your backpack to break the barrel.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// True when the attacker's backpack can take the loot a barrel may hold.
        /// Container.CheckHold answers about one item and adds that item's own
        /// count and weight, so it cannot answer this: the first version passed a
        /// null item and CheckHold read item.TotalItems, which threw for every
        /// player (staff skip that block, which hid it). The two limits are asked
        /// directly instead, and staff keep their exemption.
        /// </summary>
        public static bool HasLootRoom(Mobile m)
        {
            Container pack = m == null ? null : m.Backpack;

            if (pack == null)
                return false;

            if (m.IsStaff())
                return true;

            int maxItems = pack.MaxItems;

            if (maxItems != 0 && pack.TotalItems + LootItems > maxItems)
                return false;

            int maxWeight = pack.MaxWeight;

            return maxWeight == 0 || pack.TotalWeight + LootStones <= maxWeight;
        }
    }

    /// <summary>
    /// The IDamageable sound and particle members. Neither Item nor Container
    /// implements them, so both barrel classes forward to this one copy.
    /// </summary>
    public static class IdocBarrelEffect
    {
        public static void PlaySound(Item item, int soundID)
        {
            if (soundID == -1 || item.Map == null)
                return;

            Packet p = Packet.Acquire(new PlaySound(soundID, item));
            IPooledEnumerable<NetState> eable = item.Map.GetClientsInRange(item.Location);

            foreach (NetState state in eable)
            {
                if (state.Mobile.CanSee(item))
                    state.Send(p);
            }

            Packet.Release(p);
            eable.Free();
        }

        public static void MovingEffect(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode)
        {
            Effects.SendMovingEffect(item, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode);
        }

        public static void MovingEffect(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes)
        {
            Effects.SendMovingEffect(item, to, itemID, speed, duration, fixedDirection, explodes, 0, 0);
        }

        public static void MovingParticles(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, EffectLayer layer, int unknown)
        {
            Effects.SendMovingParticles(item, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, layer, unknown);
        }

        public static void MovingParticles(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, int unknown)
        {
            Effects.SendMovingParticles(item, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, (EffectLayer)255, unknown);
        }

        public static void MovingParticles(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound, int unknown)
        {
            Effects.SendMovingParticles(item, to, itemID, speed, duration, fixedDirection, explodes, effect, explodeEffect, explodeSound, unknown);
        }

        public static void MovingParticles(Item item, IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound)
        {
            Effects.SendMovingParticles(item, to, itemID, speed, duration, fixedDirection, explodes, 0, 0, effect, explodeEffect, explodeSound, 0);
        }

        public static void FixedEffect(Item item, int itemID, int speed, int duration, int hue, int renderMode)
        {
            Effects.SendTargetEffect(item, itemID, speed, duration, hue, renderMode);
        }

        public static void FixedEffect(Item item, int itemID, int speed, int duration)
        {
            Effects.SendTargetEffect(item, itemID, speed, duration, 0, 0);
        }

        public static void FixedParticles(Item item, int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer, int unknown)
        {
            Effects.SendLocationParticles(item, itemID, speed, duration, hue, renderMode, effect, unknown);
        }

        public static void FixedParticles(Item item, int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer)
        {
            Effects.SendLocationParticles(item, itemID, speed, duration, hue, renderMode, effect, 0);
        }

        public static void FixedParticles(Item item, int itemID, int speed, int duration, int effect, EffectLayer layer, int unknown)
        {
            Effects.SendLocationParticles(item, itemID, speed, duration, 0, 0, effect, unknown);
        }

        public static void FixedParticles(Item item, int itemID, int speed, int duration, int effect, EffectLayer layer)
        {
            Effects.SendLocationParticles(item, itemID, speed, duration, 0, 0, effect, 0);
        }

        public static void BoltEffect(Item item, int hue)
        {
            Effects.SendBoltEffect(item, true, hue);
        }
    }

    /// <summary>
    /// A barrel of house contents, packed after a collapse. It cannot be opened.
    /// An unarmed attacker with room for 50 items and 100 stones breaks it, and
    /// the contents go to the backpack, then the bank, then a hold.
    /// </summary>
    public class IdocBarrel : Barrel, IDamageableItem
    {
        private int m_Hits;

        // Who hit the barrel and for how much. The contents are split along
        // these numbers, the same way a creature's loot follows its damagers.
        private readonly Dictionary<Mobile, int> m_Damage = new Dictionary<Mobile, int>();

        // The last player to hit the barrel. `BarrelHits` breaks the barrel from
        // the setter, where no attacker is in hand, so this is the fallback that
        // keeps the contents going to a player instead of the ground.
        private Mobile m_LastAttacker;

        [CommandProperty(AccessLevel.GameMaster)]
        public int BarrelHits
        {
            get => m_Hits;
            set
            {
                m_Hits = Math.Max(0, value);

                if (m_Hits == 0)
                    Break(m_LastAttacker);
            }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool Breakable { get; set; }

        public bool CanDamage => IdocBarrelRules.CanDamage(Breakable, Deleted);

        [Constructable]
        public IdocBarrel()
        {
            Movable = false;
            Hue = 0;
            m_Hits = IdocSettings.BarrelHits;
            Breakable = true;
        }

        public IdocBarrel(Serial serial)
            : base(serial)
        {
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null)
                return;

            if (from.Warmode)
                from.Attack(this);
            else
                from.SendMessage("The barrel is sealed shut. Stand near it and break it open with your fists.");
        }

        /// <summary>
        /// No tooltip: whether a barrel is full is meant to be a gamble, so the
        /// client gets no name, weight or contents line.
        /// </summary>
        public override void SendPropertiesTo(Mobile from)
        {
        }

        public override void OnAosSingleClick(Mobile from)
        {
        }

        public bool CheckHit(Mobile attacker)
        {
            return IdocBarrelRules.CheckHit(attacker, Breakable, Deleted, true);
        }

        public void OnHarmfulSpell(Mobile attacker)
        {
            attacker?.SendMessage("The barrel ignores magic. Use your fists.");
        }

        /// <summary>
        /// Empties the barrel. A broken barrel gives what it holds to the
        /// attacker: backpack first, bank box second, and a hold for the rest.
        /// With no attacker the contents fall where the barrel stood.
        /// </summary>
        private void Break(Mobile from)
        {
            if (Deleted)
                return;

            List<Mobile> takers = Takers(from);
            List<Item> contents = new List<Item>(Items);
            Dictionary<Mobile, int> banked = new Dictionary<Mobile, int>();
            Dictionary<Mobile, int> held = new Dictionary<Mobile, int>();

            foreach (Item item in contents)
            {
                if (item == null || item.Deleted)
                    continue;

                Mobile taker = takers.Count == 0 ? null : PickTaker(takers);

                if (taker != null)
                {
                    if (IdocHold.GiveToPack(taker, item))
                        continue;

                    if (IdocHold.GiveToBank(taker, item))
                    {
                        banked[taker] = Count(banked, taker) + 1;
                        continue;
                    }

                    if (IdocHold.Hold(taker, item))
                    {
                        held[taker] = Count(held, taker) + 1;
                        continue;
                    }
                }

                item.MoveToWorld(Location, Map);
            }

            foreach (Mobile taker in banked.Keys)
                taker.SendMessage("Your backpack was full. The rest went to your bank box.");

            foreach (Mobile taker in held.Keys)
                taker.SendMessage("Your backpack and bank box are full. The rest is held until it fits.");

            Effects.PlaySound(Location, Map, 0x3B3);

            Delete();
        }

        private static int Count(Dictionary<Mobile, int> table, Mobile m)
        {
            return table.TryGetValue(m, out int count) ? count : 0;
        }

        /// <summary>
        /// The players with a share, by the creature loot rule: a damager needs
        /// at least a sixteenth of the barrel's hits. The last attacker is the
        /// fallback when nobody reached that.
        /// </summary>
        private List<Mobile> Takers(Mobile from)
        {
            List<Mobile> list = new List<Mobile>();
            int minimum = Math.Max(1, IdocSettings.BarrelHits / 16);

            foreach (KeyValuePair<Mobile, int> pair in m_Damage)
            {
                Mobile m = pair.Key;

                if (m == null || m.Deleted || pair.Value < minimum)
                    continue;

                list.Add(m);
            }

            if (list.Count == 0 && from != null && !from.Deleted)
                list.Add(from);

            return list;
        }

        private Mobile PickTaker(List<Mobile> takers)
        {
            int total = 0;

            foreach (Mobile m in takers)
                total += Count(m_Damage, m);

            if (total <= 0)
                return takers[Utility.Random(takers.Count)];

            int roll = Utility.Random(total);

            foreach (Mobile m in takers)
            {
                roll -= Count(m_Damage, m);

                if (roll < 0)
                    return m;
            }

            return takers[0];
        }

        void IDamageable.PlaySound(int soundID) => IdocBarrelEffect.PlaySound(this, soundID);
        void IDamageable.MovingEffect(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode) => IdocBarrelEffect.MovingEffect(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode);
        void IDamageable.MovingEffect(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes) => IdocBarrelEffect.MovingEffect(this, to, itemID, speed, duration, fixedDirection, explodes);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, EffectLayer layer, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, layer, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, effect, explodeEffect, explodeSound, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, effect, explodeEffect, explodeSound);
        void IDamageable.FixedEffect(int itemID, int speed, int duration, int hue, int renderMode) => IdocBarrelEffect.FixedEffect(this, itemID, speed, duration, hue, renderMode);
        void IDamageable.FixedEffect(int itemID, int speed, int duration) => IdocBarrelEffect.FixedEffect(this, itemID, speed, duration);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer, int unknown) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, hue, renderMode, layer, unknown);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, hue, renderMode, layer);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, EffectLayer layer, int unknown) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, layer, unknown);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, EffectLayer layer) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, layer);
        void IDamageable.BoltEffect(int hue) => IdocBarrelEffect.BoltEffect(this, hue);

        int IDamageable.Hits
        {
            get => m_Hits;
            set => BarrelHits = value;
        }

        int IDamageable.HitsMax => IdocSettings.BarrelHits;
        bool IDamageable.Alive => !Deleted;
        int IDamageable.PhysicalResistance => 0;
        int IDamageable.FireResistance => 0;
        int IDamageable.ColdResistance => 0;
        int IDamageable.PoisonResistance => 0;
        int IDamageable.EnergyResistance => 0;

        int IDamageable.Damage(int amount, Mobile from)
        {
            if (!CanDamage)
                return 0;

            // The damage is fixed: skills, spells and weapon types do not change it.
            int damage = IdocSettings.BarrelDamagePerHit;

            Effects.PlaySound(Location, Map, 0x3B1);

            if (from != null && !from.Deleted)
            {
                m_LastAttacker = from;
                m_Damage[from] = Count(m_Damage, from) + damage;
            }

            BarrelHits = m_Hits - damage;

            return damage;
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1); // version

            writer.Write(m_Hits);
            writer.Write(Breakable);

            //
            // The damage shares survive a restart, so the next attacker on a
            // barrel someone else already hit still splits the contents.
            //
            writer.Write(m_LastAttacker);

            var damage = new List<KeyValuePair<Mobile, int>>();

            foreach (KeyValuePair<Mobile, int> pair in m_Damage)
            {
                if (pair.Key != null && !pair.Key.Deleted && pair.Value > 0)
                    damage.Add(pair);
            }

            writer.Write(damage.Count);

            foreach (KeyValuePair<Mobile, int> pair in damage)
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value);
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            m_Hits = reader.ReadInt();
            Breakable = reader.ReadBool();

            if (version >= 1)
            {
                m_LastAttacker = reader.ReadMobile();

                int damageCount = reader.ReadInt();

                for (int i = 0; i < damageCount; i++)
                {
                    Mobile attacker = reader.ReadMobile();
                    int amount = reader.ReadInt();

                    if (attacker != null && !attacker.Deleted && amount > 0)
                        m_Damage[attacker] = amount;
                }
            }
        }
    }

    /// <summary>
    /// One barrel of the grey fence around a collapsed plot, standing on every
    /// tile of the plot edge so the fence is solid. It carries no loot. It cannot
    /// be broken for Idoc.FenceArmMinutes after it is placed, then it obeys the
    /// same unarmed rule as a loot barrel. It removes itself after
    /// Idoc.FenceHours. The barrel is not movable, so the item decay system
    /// never touches it: the two dates below are the only clocks, and they are
    /// saved so a restart keeps the time that is left.
    /// </summary>
    public class IdocFenceBarrel : Item, IDamageableItem
    {
        /// <summary>
        /// The hue of a fence barrel that can be broken, and the signal to a
        /// player that the minute has passed.
        /// </summary>
        public const int ArmHue = 0;

        private int m_Hits;
        private Timer m_ArmTimer;

        /// <summary>
        /// The moment the barrel removes itself, and the moment it can be
        /// broken. Both are absolute so a restart resumes them instead of
        /// starting a fresh countdown.
        /// </summary>
        private DateTime m_DeleteAt;
        private DateTime m_ArmAt;

        [CommandProperty(AccessLevel.GameMaster)]
        public int BarrelHits
        {
            get => m_Hits;
            set
            {
                m_Hits = Math.Max(0, value);

                if (m_Hits == 0)
                    Break();
            }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool Breakable { get; set; }

        public bool CanDamage => IdocBarrelRules.CanDamage(Breakable, Deleted);

        [Constructable]
        public IdocFenceBarrel()
            : base(0x0E77)
        {
            Movable = false;
            Hue = 0x3B2;
            Weight = 0.0;
            m_Hits = IdocSettings.BarrelHits;
            Breakable = false;
        }

        public IdocFenceBarrel(Serial serial)
            : base(serial)
        {
        }

        /// <summary>
        /// Starts the countdown to the first breakable moment and the clock that
        /// removes the barrel.
        /// </summary>
        public void StartLife()
        {
            Arm();
            ScheduleExpiry();
        }

        private void ScheduleExpiry()
        {
            if (m_DeleteAt == DateTime.MinValue)
                m_DeleteAt = DateTime.UtcNow + IdocSettings.FenceTime;

            TimeSpan delay = m_DeleteAt - DateTime.UtcNow;

            if (delay <= TimeSpan.Zero)
            {
                Delete();
                return;
            }

            Timer.DelayCall(delay, Delete);
        }

        private void Arm()
        {
            if (m_ArmTimer != null)
            {
                m_ArmTimer.Stop();
                m_ArmTimer = null;
            }

            if (Breakable)
                return;

            if (m_ArmAt == DateTime.MinValue)
                m_ArmAt = DateTime.UtcNow + IdocSettings.FenceArmDelay;

            TimeSpan delay = m_ArmAt - DateTime.UtcNow;

            if (delay <= TimeSpan.Zero)
            {
                Hue = ArmHue;
                Breakable = true;
                return;
            }

            m_ArmTimer = Timer.DelayCall(delay, () =>
            {
                m_ArmTimer = null;

                if (!Deleted)
                {
                    // Hue 0 marks the moment a player may break the fence.
                    Hue = ArmHue;
                    Breakable = true;
                }
            });
        }

        public override void SendPropertiesTo(Mobile from)
        {
        }

        public override void OnAosSingleClick(Mobile from)
        {
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null)
                return;

            if (!Breakable)
            {
                from.SendMessage("The barrels are still settling. Wait a minute, then break them with your fists.");
                return;
            }

            if (from.Warmode)
                from.Attack(this);
            else
                from.SendMessage("The barrel is sealed shut. Stand near it and break it open with your fists.");
        }

        public bool CheckHit(Mobile attacker)
        {
            // A rider cannot reach the fence from the saddle, so the fence asks
            // for a player on foot as well as bare fists.
            return IdocBarrelRules.CheckHit(attacker, Breakable, Deleted, false, true);
        }

        public void OnHarmfulSpell(Mobile attacker)
        {
            attacker?.SendMessage("The barrel ignores magic. Use your fists.");
        }

        private void Break()
        {
            if (Deleted)
                return;

            Effects.PlaySound(Location, Map, 0x3B3);

            Delete();
        }

        void IDamageable.PlaySound(int soundID) => IdocBarrelEffect.PlaySound(this, soundID);
        void IDamageable.MovingEffect(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode) => IdocBarrelEffect.MovingEffect(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode);
        void IDamageable.MovingEffect(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes) => IdocBarrelEffect.MovingEffect(this, to, itemID, speed, duration, fixedDirection, explodes);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, EffectLayer layer, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, layer, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int hue, int renderMode, int effect, int explodeEffect, int explodeSound, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, hue, renderMode, effect, explodeEffect, explodeSound, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound, int unknown) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, effect, explodeEffect, explodeSound, unknown);
        void IDamageable.MovingParticles(IEntity to, int itemID, int speed, int duration, bool fixedDirection, bool explodes, int effect, int explodeEffect, int explodeSound) => IdocBarrelEffect.MovingParticles(this, to, itemID, speed, duration, fixedDirection, explodes, effect, explodeEffect, explodeSound);
        void IDamageable.FixedEffect(int itemID, int speed, int duration, int hue, int renderMode) => IdocBarrelEffect.FixedEffect(this, itemID, speed, duration, hue, renderMode);
        void IDamageable.FixedEffect(int itemID, int speed, int duration) => IdocBarrelEffect.FixedEffect(this, itemID, speed, duration);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer, int unknown) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, hue, renderMode, layer, unknown);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, int hue, int renderMode, EffectLayer layer) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, hue, renderMode, layer);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, EffectLayer layer, int unknown) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, layer, unknown);
        void IDamageable.FixedParticles(int itemID, int speed, int duration, int effect, EffectLayer layer) => IdocBarrelEffect.FixedParticles(this, itemID, speed, duration, effect, layer);
        void IDamageable.BoltEffect(int hue) => IdocBarrelEffect.BoltEffect(this, hue);

        int IDamageable.Hits
        {
            get => m_Hits;
            set => BarrelHits = value;
        }

        int IDamageable.HitsMax => IdocSettings.BarrelHits;
        bool IDamageable.Alive => !Deleted;
        int IDamageable.PhysicalResistance => 0;
        int IDamageable.FireResistance => 0;
        int IDamageable.ColdResistance => 0;
        int IDamageable.PoisonResistance => 0;
        int IDamageable.EnergyResistance => 0;

        int IDamageable.Damage(int amount, Mobile from)
        {
            if (!CanDamage)
                return 0;

            int damage = IdocSettings.BarrelDamagePerHit;

            Effects.PlaySound(Location, Map, 0x3B1);

            BarrelHits = m_Hits - damage;

            return damage;
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(2); // version

            writer.Write(m_Hits);
            writer.Write(Breakable);
            writer.WriteDeltaTime(m_DeleteAt);
            writer.WriteDeltaTime(m_ArmAt);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            if (version >= 1)
            {
                m_Hits = reader.ReadInt();
                Breakable = reader.ReadBool();
            }
            else
            {
                // Version 0 wrote no fields: the barrel could not be broken.
                m_Hits = IdocSettings.BarrelHits;
                Breakable = true;
            }

            if (version >= 2)
            {
                m_DeleteAt = reader.ReadDeltaTime();
                m_ArmAt = reader.ReadDeltaTime();
            }

            if (Breakable)
                Hue = ArmHue;
            else
                Arm();

            ScheduleExpiry();
        }
    }
}
