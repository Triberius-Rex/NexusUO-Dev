using System;

namespace Server.Items
{
    [Flipable(0x2641, 0x2642)]
    public class BlackRoseChest : BaseArmor
    {
        public override int BasePhysicalResistance => 3;
        public override int BaseFireResistance => 3;
        public override int BaseColdResistance => 3;
        public override int BasePoisonResistance => 3;
        public override int BaseEnergyResistance => 3;

        public override int InitMinHits => 55;
        public override int InitMaxHits => 75;

        public override int StrReq => 75;

        public override int AosDexBonus => -8;

        public override ArmorMaterialType MaterialType => ArmorMaterialType.Plate;

        [Constructable]
        public BlackRoseChest()
            : base(0x2641)
        {
            Name = "chest of the Black Rose";
            Hue = 1109;
            Weight = 10.0;
        }

        public BlackRoseChest(Serial serial)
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
