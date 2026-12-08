using Server.Gumps;

namespace Server.Engines.EchoOfMondain
{
    // The entrance. Place with [EchoOfMondain arena; double-click to be asked
    // whether to step into the echo.
    public class MondainEchoStatue : Item
    {
        [Constructable]
        public MondainEchoStatue()
            : base(0x139A)
        {
            Name = "a likeness of Mondain";
            Hue = 0x835;
            Movable = false;
            Weight = 10.0;
        }

        public MondainEchoStatue(Serial serial)
            : base(serial)
        {
        }

        public override bool ForceShowProperties => true;

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Deleted)
            {
                return;
            }

            if (!from.Alive)
            {
                from.SendMessage(0x22, "The dead have no business with the echo.");
                return;
            }

            if (!from.InRange(GetWorldLocation(), 3))
            {
                from.SendLocalizedMessage(500446); // That is too far away.
                return;
            }

            from.SendGump(new EchoEnterGump(this));
        }

        public void TryEnter(Mobile from)
        {
            if (MondainEncounter.TryBegin(from, out string error))
            {
                from.CloseGump(typeof(EchoEnterGump));
                return;
            }

            from.SendMessage(0x22, error);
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