using System;

namespace Server.Items
{
    public class BlackRoseHelm : BaseArmor
    {
        public override int BasePhysicalResistance => 4;
        public override int BaseFireResistance => 1;
        public override int BaseColdResistance => 4;
        public override int BasePoisonResistance => 4;
        public override int BaseEnergyResistance => 2;

        public override int InitMinHits => 45;
        public override int InitMaxHits => 60;

        public override int StrReq => 55;

        public override ArmorMaterialType MaterialType => ArmorMaterialType.Plate;

        [Constructable]
        public BlackRoseHelm()
            : base(0x140E)
        {
            Name = "helm of the Black Rose";
            Hue = 1109;
            Weight = 5.0;
        }

        public BlackRoseHelm(Serial serial)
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
