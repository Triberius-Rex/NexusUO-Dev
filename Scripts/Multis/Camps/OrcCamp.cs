using System;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    /// <summary>
    /// An orc camp: a tent and a fire, three orcs, and one chest that opens by
    /// hand and one that needs a lockpick. See Documentation/Engineering/camps.md.
    /// </summary>
    public class OrcCamp : BaseCamp
    {
        /// <summary>
        /// The camp is a plain invisible item, not a multi: the tent and the fire
        /// are the statics this class places. See Documentation/Engineering/camps.md.
        /// </summary>
        [Constructable]
        public OrcCamp()
            : base()
        {
        }

        public OrcCamp(Serial serial)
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
                AddMobile(new Orc(), Utility.RandomMinMax(-7, 7), Utility.RandomMinMax(-7, 7), 0);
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
