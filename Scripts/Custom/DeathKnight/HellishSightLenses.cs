using Server.Mobiles;

namespace Server.Items
{
    //
    // Soth's visual lenses. They stay on the earring slot and behave like
    // the shard's Glasses (repairable, base armor), so a player who owns a
    // pair gets ordinary glasses behaviour and drops it on death like any
    // other glasses. Soth's own pair stays with him instead of falling on
    // his corpse.
    //
    public class HellishSightLenses : Glasses
    {
        [Constructable]
        public HellishSightLenses()
        {
            Name = "Hell Fire Sight Lenses";
            Hue = 1161;
            Weight = 3.0;

            Layer = Layer.Earrings;

            LootType = LootType.Regular;

            Attributes.DefendChance = 20;
            SkillBonuses.SetValues(0, SkillName.MagicResist, 120.0);
        }

        public override int BaseFireResistance => 40;
        public override int BaseColdResistance => 20;

        public HellishSightLenses(Serial serial)
            : base(serial)
        {
        }

        public override DeathMoveResult OnParentDeath(Mobile parent)
        {
            if (parent is PlayerMobile)
            {
                return base.OnParentDeath(parent);
            }

            return DeathMoveResult.RemainEquiped;
        }

        public override DeathMoveResult OnInventoryDeath(Mobile parent)
        {
            if (parent is PlayerMobile)
            {
                return base.OnInventoryDeath(parent);
            }

            return DeathMoveResult.MoveToBackpack;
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
        }
    }
}
