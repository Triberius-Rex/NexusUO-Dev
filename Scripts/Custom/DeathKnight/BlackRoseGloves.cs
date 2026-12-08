using System;

namespace Server.Items
{
    [Flipable(0x2643, 0x2644)]
    public class BlackRoseGloves : BaseArmor
    {
        public override int BasePhysicalResistance => 3;
        public override int BaseFireResistance => 3;
        public override int BaseColdResistance => 3;
        public override int BasePoisonResistance => 3;
        public override int BaseEnergyResistance => 3;

        public override int InitMinHits => 55;
        public override int InitMaxHits => 75;

        public override int StrReq => 75;

        public override int AosDexBonus => -2;

        public override ArmorMaterialType MaterialType => ArmorMaterialType.Plate;

        [Constructable]
        public BlackRoseGloves()
            : base(0x2643)
        {
            Name = "gauntlets of the Black Rose";
            Hue = 1109;
            Weight = 2.0;
        }

        public BlackRoseGloves(Serial serial)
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
