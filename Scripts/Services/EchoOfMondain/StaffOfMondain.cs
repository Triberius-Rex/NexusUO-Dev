using Server.Items;

namespace Server.Engines.EchoOfMondain
{
    //
    // Avatar-difficulty reward, built from the item's own tooltip:
    // 13-16 damage, 2.75s, 6 stones, hue 2734, strength 35, brittle, spell
    // channelling, +80% spell damage, +2 faster cast recovery, +1 faster casting,
    // 100% chaos damage, two-handed, mace fighting, 254/255 durability, insured.
    //
    public class StaffOfMondain : QuarterStaff
    {
        public override int StrengthReq => 35;
        public override int MinDamage => 13;
        public override int MaxDamage => 16;
        public override float Speed => 2.75f;

        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        [Constructable]
        public StaffOfMondain()
        {
            Name = "Staff of Mondain";
            Hue = 2734;
            Weight = 6.0;
            Insured = true;

            MaxHitPoints = 255;
            HitPoints = 254;

            Attributes.SpellChanneling = 1;
            Attributes.SpellDamage = 80;
            Attributes.CastRecovery = 2;
            Attributes.CastSpeed = 1;
            Attributes.Brittle = 1;

            AosElementDamages.Chaos = 100;
        }

        public StaffOfMondain(Serial serial)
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
