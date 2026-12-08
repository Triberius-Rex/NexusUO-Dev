using System;

namespace Server.Items
{
    [Flipable(0x26CE, 0x26CF)]
    public class UnHolysword : BaseSword
    {
        public override WeaponAbility PrimaryAbility => WeaponAbility.DoubleStrike;
        public override WeaponAbility SecondaryAbility => WeaponAbility.ArmorIgnore;

        public override int StrengthReq => 30;
        public override int MinDamage => 14;
        public override int MaxDamage => 15;
        public override float Speed => 3.50f;

        public override int DefHitSound => 0x237;
        public override int DefMissSound => 0x23A;

        public override int InitMinHits => 200;
        public override int InitMaxHits => 255;

        [Constructable]
        public UnHolysword()
            : base(0x26CE)
        {
            Name = "an unholy blade";
            Hue = 1109;
            Weight = 6.0;

            // Regular rather than blessed: Soth wears one and also drops one
            // from GenerateLoot, and a blessed monster drop can never be lost.
            LootType = LootType.Regular;

            Slayer = SlayerName.Exorcism;
            Slayer2 = SlayerName.Repond;

            Attributes.WeaponDamage = 40;
            WeaponAttributes.HitDispel = 33;
        }

        public UnHolysword(Serial serial)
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
