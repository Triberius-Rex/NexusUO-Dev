using System;

namespace Server.Items
{
    public class HellishSightLenses : BaseHat
    {
        [Constructable]
        public HellishSightLenses()
            : base(0x2FB8)
        {
            Name = "Hell Fire Sight Lenses";
            Hue = 1161;
            Weight = 3.0;

            Layer = Layer.Earrings;

            LootType = LootType.Blessed;

            Attributes.DefendChance = 20;
            SkillBonuses.SetValues(0, SkillName.MagicResist, 120.0);

            Resistances.Fire = 40;
            Resistances.Cold = 20;
        }

        public HellishSightLenses(Serial serial)
            : base(serial)
        {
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
