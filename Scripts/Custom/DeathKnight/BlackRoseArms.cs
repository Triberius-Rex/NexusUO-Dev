using System;

namespace Server.Items
{
    [Flipable(0x2657, 0x2658)]
    public class BlackRoseArms : BaseArmor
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
        public BlackRoseArms()
            : base(0x2657)
        {
            Name = "arms of the Black Rose";
            Hue = 1109;
            Weight = 5.0;
        }

        public BlackRoseArms(Serial serial)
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
