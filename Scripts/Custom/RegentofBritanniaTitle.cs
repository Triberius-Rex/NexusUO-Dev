using System;
using Server;

namespace Server.Items
{
    // =========================================================================
    // ⭐ THE FORGING — REGENT OF BRITANNIA EXCLUSIVE TITLE DEED
    // Inherits base reward title deed logic to grant a custom string literal title
    // =========================================================================
    public class RegentOfBritanniaDeed : BaseRewardTitleDeed
    {
        private TextDefinition _Title;

        // Overrides the base framework property to deliver your custom title string literal
        public override TextDefinition Title => _Title;

        [Constructable]
        public RegentOfBritanniaDeed() : base()
        {
            Name = "Reward Deed: Regent of Britannia Title";
            Hue = 0x55; // Commemorative neon metallic hue line index
            LootType = LootType.Blessed; // Protected from PvP corpse looting losses

            // ⭐ HARD-LOCK THE CUSTOM STRING LITERAL
            // Bypasses localization cliloc restrictions by establishing a raw string definition
            _Title = new TextDefinition("Regent of Britannia");
        }

        public override void AddNameProperties(ObjectPropertyList list)
        {
            base.AddNameProperties(list);
            list.Add("Double-click to permanently unlock the prestigious title 'Regent of Britannia' on this character.");
        }

        public RegentOfBritanniaDeed(Serial serial) : base(serial)
        {
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version tracking map

            TextDefinition.Serialize(writer, _Title);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();

            _Title = TextDefinition.Deserialize(reader);
        }
    }
}
