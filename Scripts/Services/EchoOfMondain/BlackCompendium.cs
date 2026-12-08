using Server.Items;

namespace Server.Engines.EchoOfMondain
{
    // Normal-difficulty drop. A full mage spellbook (64 spells) in hue 2076, per
    // the official item listing: blessed, mana regeneration 3, spell damage 50%,
    // faster cast recovery 1, faster casting 1, spell channeling, 6 stones.
    public class BlackCompendium : Spellbook
    {
        [Constructable]
        public BlackCompendium()
        {
            Name = "the Black Compendium";
            Hue = 2076;
            LootType = LootType.Blessed;
            Weight = 6.0;

            Content = 0xFFFFFFFFFFFFFFFFUL;

            Attributes.RegenMana = 3;
            Attributes.SpellDamage = 50;
            Attributes.CastRecovery = 1;
            Attributes.CastSpeed = 1;
            Attributes.SpellChanneling = 1;
        }

        public BlackCompendium(Serial serial)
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