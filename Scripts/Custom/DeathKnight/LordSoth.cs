using System;
using System.Collections.Generic;

using Server.Engines.CannedEvil;
using Server.Items;

namespace Server.Mobiles
{
    [CorpseName("corpse of Lord Soth")]
    public class LordSoth : BaseChampion
    {
        private DateTime m_NextPowerWordKill;

        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime NextPowerWordKill
        {
            get => m_NextPowerWordKill;
            set => m_NextPowerWordKill = value;
        }

        public override ChampionSkullType SkullType => ChampionSkullType.Lust;

        public override bool ClickTitle => false;
        public override bool AlwaysMurderer => true;
        public override bool AutoDispel => true;
        public override double AutoDispelChance => 1.0;
        public override bool BardImmune => true;
        public override bool Unprovokable => true;
        public override bool Uncalmable => true;
        public override Poison PoisonImmune => Poison.Lethal;

        public override WeaponAbility GetWeaponAbility()
        {
            switch (Utility.Random(2))
            {
                case 1: return WeaponAbility.ArmorIgnore;
                default: return WeaponAbility.DoubleStrike;
            }
        }

        [Constructable]
        public LordSoth()
            : base(AIType.AI_Melee)
        {
            Name = "Soth";
            Title = "the Knight of the Black Rose";

            Body = 744; // Human body, per Data/bodyTable.cfg
            BaseSoundID = 451;

            SetStr(488, 620);
            SetDex(121, 170);
            SetInt(498, 657);

            SetHits(12000, 15000);
            SetStam(102, 300);

            SetDamage(10, 20);

            SetDamageType(ResistanceType.Physical, 50);
            SetDamageType(ResistanceType.Energy, 50);

            SetResistance(ResistanceType.Physical, 60, 70);
            SetResistance(ResistanceType.Fire, 60, 70);
            SetResistance(ResistanceType.Cold, 60, 70);
            SetResistance(ResistanceType.Poison, 60, 70);
            SetResistance(ResistanceType.Energy, 60, 70);

            SetSkill(SkillName.Parry, 150.0);
            SetSkill(SkillName.Swords, 150.0);
            SetSkill(SkillName.Tactics, 150.0);
            SetSkill(SkillName.Anatomy, 150.0);
            SetSkill(SkillName.Magery, 150.0);
            SetSkill(SkillName.SpiritSpeak, 150.0);
            SetSkill(SkillName.Healing, 150.0);
            SetSkill(SkillName.EvalInt, 150.0);
            SetSkill(SkillName.MagicResist, 250.0);
            SetSkill(SkillName.Chivalry, 500.0);

            Fame = 25000;
            Karma = -25000;

            AddItem(new HellishSightLenses());
            AddItem(new BlackRoseArms());
            AddItem(new BlackRoseChest());
            AddItem(new BlackRoseGloves());
            AddItem(new BlackRoseLegs());
            AddItem(new ThighBoots());
            AddItem(new UnHolysword());
            AddItem(new BlackRoseHelm());
            AddItem(new BlackRoseShield());

            PackGold(200, 250);

            new Nightmare().Rider = this;
        }

        public LordSoth(Serial serial)
            : base(serial)
        {
        }

        public override Type[] UniqueList => new[] { typeof(FangOfRactus) };

        public override Type[] SharedList => new[]
        {
            typeof(EmbroideredOakLeafCloak),
            typeof(DjinnisRing),
            typeof(DetectiveBoots),
            typeof(GauntletsOfAnger)
        };

        public override Type[] DecorativeList => new[] { typeof(SwampTile), typeof(MonsterStatuette) };

        public override MonsterStatuetteType[] StatueTypes => new[] { MonsterStatuetteType.Slime };

        public override void GenerateLoot()
        {
            AddLoot(LootPack.UltraRich, 2);
            AddLoot(LootPack.FilthyRich, 2);
            AddLoot(LootPack.MedScrolls, 2);

            if (Utility.Random(25) == 0)
            {
                PackItem(new UnHolysword());
            }
        }

        public override void OnDamage(int amount, Mobile from, bool willKill)
        {
            if (from != null && from.Player && !willKill && amount > 5 && Utility.Random(10) < 5)
            {
                string[] toSay =
                {
                    "I do not fear Death, for Death and I are old friends.",
                    "Fight me with honour, and die like a man!",
                    "{0}, you fight bravely, but bravery alone will not save you.",
                    "I have walked the world in undeath since the Cataclysm, and you think you can defeat me?",
                    "You know not who or what I am. If you did, you would not be fighting still - you would be running."
                };

                Say(true, string.Format(toSay[Utility.Random(toSay.Length)], from.Name));
            }

            base.OnDamage(amount, from, willKill);
        }

        //
        // Extracted as a graph node too (ability.powerWordKill); this method
        // stays so [add LordSoth keeps its original behaviour.
        //
        public void PowerWordKill()
        {
            var victims = new List<Mobile>();

            foreach (Mobile m in GetMobilesInRange(1))
            {
                if (m == this || !CanBeHarmful(m) || m.AccessLevel > AccessLevel.Player)
                {
                    continue;
                }

                if (m.Player)
                {
                    victims.Add(m);
                }
            }

            foreach (Mobile m in victims)
            {
                m.SendMessage(
                    "The Death Knight has a remarkable power over death, the ability to kill with a single word... too bad you were listening!");

                DoHarmful(m);
                m.FixedParticles(0x36CB, 1, 9, 9911, 67, 5, EffectLayer.Head);
                m.Damage(Utility.RandomMinMax(50000, 60000), this);
            }

            NextPowerWordKill = DateTime.UtcNow + TimeSpan.FromMinutes(15.0);
        }

        //
        // Extracted as a graph node too (ability.summonAdds), where the pool
        // is a property rather than a fixed list of undead.
        //
        public void SpawnUndeadArmy(Mobile target)
        {
            Map map = Map;

            if (map == null)
            {
                return;
            }

            int nearby = 0;

            foreach (Mobile m in GetMobilesInRange(10))
            {
                if (m is UndeadKnight || m is WailingBanshee)
                {
                    ++nearby;
                }
            }

            if (nearby > 0)
            {
                return;
            }

            PlaySound(0x567);

            int count = Utility.Random(13);

            for (int i = 0; i < count; ++i)
            {
                BaseCreature undead = Utility.Random(2) == 0
                    ? new WailingBanshee()
                    : new UndeadKnight();

                undead.Team = Team;

                bool validLocation = false;
                Point3D loc = Location;

                for (int j = 0; !validLocation && j < 10; ++j)
                {
                    int x = X + Utility.Random(3) - 1;
                    int y = Y + Utility.Random(3) - 1;
                    int z = map.GetAverageZ(x, y);

                    if (validLocation = map.CanFit(x, y, Z, 16, false, false))
                    {
                        loc = new Point3D(x, y, Z);
                    }
                    else if (validLocation = map.CanFit(x, y, z, 16, false, false))
                    {
                        loc = new Point3D(x, y, z);
                    }
                }

                undead.MoveToWorld(loc, map);
                undead.Combatant = target;
            }
        }

        public void DoSpecialAbility(Mobile target)
        {
            if (Hits < 500)
            {
                SpawnUndeadArmy(target);
            }
        }

        public override void OnThink()
        {
            if (Hits < 250 && DateTime.UtcNow >= m_NextPowerWordKill)
            {
                PowerWordKill();
            }

            base.OnThink();
        }

        public override void OnGotMeleeAttack(Mobile attacker)
        {
            base.OnGotMeleeAttack(attacker);

            DoSpecialAbility(attacker);
        }

        public override void OnGaveMeleeAttack(Mobile defender)
        {
            base.OnGaveMeleeAttack(defender);

            DoSpecialAbility(defender);
        }

        public override bool OnBeforeDeath()
        {
            IMount mount = Mount;

            if (mount != null)
            {
                mount.Rider = null;
            }

            if (mount is Mobile mobile)
            {
                mobile.Delete();
            }

            return base.OnBeforeDeath();
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1); // version

            writer.Write(m_NextPowerWordKill);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            switch (reader.ReadInt())
            {
                case 1:
                    {
                        m_NextPowerWordKill = reader.ReadDateTime();
                        break;
                    }
            }
        }
    }
}
