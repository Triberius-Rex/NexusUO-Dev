using Server.Items;
using Server.Mobiles;
using Server.Network;
using System;

namespace Server.Engines.EchoOfMondain
{
    [CorpseName("the remains of an echo")]
    public class MondainEcho : BaseCreature
    {
        public MondainEncounter Encounter { get; set; }

        [Constructable]
        public MondainEcho()
            : base(AIType.AI_Mage, FightMode.Closest, 12, 1, 0.2, 0.4)
        {
            Name = "the Echo of Mondain";
            Body = 0x190;
            Hue = 0x482;
            BaseSoundID = 0x47D;

            SetStr(700, 800);
            SetDex(120, 150);
            SetInt(850, 950);

            SetHits(8000);
            SetMana(2000);

            SetDamage(16, 24);

            SetDamageType(ResistanceType.Physical, 40);
            SetDamageType(ResistanceType.Fire, 30);
            SetDamageType(ResistanceType.Energy, 30);

            SetResistance(ResistanceType.Physical, 55, 65);
            SetResistance(ResistanceType.Fire, 70, 80);
            SetResistance(ResistanceType.Cold, 40, 50);
            SetResistance(ResistanceType.Poison, 60, 70);
            SetResistance(ResistanceType.Energy, 60, 70);

            SetSkill(SkillName.Magery, 120.0);
            SetSkill(SkillName.EvalInt, 120.0);
            SetSkill(SkillName.Meditation, 120.0);
            SetSkill(SkillName.MagicResist, 120.0);
            SetSkill(SkillName.Wrestling, 110.0);
            SetSkill(SkillName.Tactics, 110.0);
            SetSkill(SkillName.Anatomy, 100.0);

            Fame = 32000;
            Karma = -32000;
            Tamable = false;

            AddItem(new Robe(0x21));
            AddItem(new WizardsHat(0x21));
        }

        public MondainEcho(Serial serial)
            : base(serial)
        {
        }

        public override bool OnBeforeDeath()
        {
            MondainEncounter encounter = Encounter;

            if (encounter != null && !encounter.CanBossDie)
            {
                Hits = Math.Max(1, Hits);

                PublicOverheadMessage(MessageType.Regular, 0x21, false, "Not while the orb endures.");
                encounter.Player?.SendMessage(0x22, "The echo cannot fall while the orb endures.");

                return false;
            }

            return base.OnBeforeDeath();
        }

        public override void OnDeath(Container c)
        {
            // Captured before the base call: the base death path can delete this
            // creature, and OnDelete clears Encounter, which would otherwise lose
            // the fight's reward step.
            MondainEncounter encounter = Encounter;
            Mobile killer = LastKiller;
            Point3D location = Location;
            Map map = Map;

            base.OnDeath(c);

            // Corpse loot so an echo spawned outside an encounter (or killed before
            // the cache exists) is not an empty body. The real rewards are the
            // cache and the backpack scrolls handled by the encounter.
            if (c != null)
            {
                c.DropItem(new Gold(Utility.RandomMinMax(400, 800)));

                if (Utility.RandomDouble() < 0.25)
                {
                    c.DropItem(new SingedScroll(Utility.RandomMinMax(1, 2)));
                }
            }

            if (encounter != null)
            {
                encounter.OnBossDeath();
            }
            else
            {
                // Free-spawned echo: leave the same cache and scrolls behind so it
                // can be tested without running the whole encounter.
                EchoChampionCache cache = new EchoChampionCache();
                cache.MoveToWorld(location, map);

                if (killer != null && !killer.Deleted)
                {
                    killer.AddToBackpack(new SingedScroll(Utility.RandomMinMax(2, 4)));
                }
            }
        }

        public override void OnDelete()
        {
            base.OnDelete();

            Encounter = null;
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();

            // An encounter lives only in memory, so a saved echo is always an
            // orphan: delete it instead of resuming a fight nobody is in.
            Timer.DelayCall(TimeSpan.Zero, Delete);
        }
    }
}