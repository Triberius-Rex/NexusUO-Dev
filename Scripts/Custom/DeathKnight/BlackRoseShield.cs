using System;

namespace Server.Items
{
    public class BlackRoseShield : BaseShield
    {
        public override int BasePhysicalResistance => 0;
        public override int BaseFireResistance => 1;
        public override int BaseColdResistance => 0;
        public override int BasePoisonResistance => 0;
        public override int BaseEnergyResistance => 0;

        public override int InitMinHits => 50;
        public override int InitMaxHits => 65;

        public override int StrReq => 90;

        [Constructable]
        public BlackRoseShield()
            : base(0x2B01)
        {
            Name = "shield of the Black Rose";
            Hue = 1109;
            Weight = 8.0;
        }

        public BlackRoseShield(Serial serial)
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
