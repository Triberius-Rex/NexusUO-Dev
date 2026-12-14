using System;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    /// <summary>
    /// A brigand camp: the camp tent and fire, three brigands and the two chests.
    /// See Documentation/Engineering/camps.md.
    /// </summary>
    public class BrigandCamp : BaseCamp
    {
        [Constructable]
        public BrigandCamp()
        {
        }

        public BrigandCamp(Serial serial)
            : base(serial)
        {
        }

        public override void AddComponents()
        {
            Visible = false;

            AddTent();
            AddCampfire();
            AddCampChests();

            for (int i = 0; i < 3; i++)
                AddMobile(new Brigand(), Utility.RandomMinMax(-7, 7), Utility.RandomMinMax(-7, 7), 0);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt(); // version
        }
    }
}
