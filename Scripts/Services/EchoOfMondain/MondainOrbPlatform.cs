using Server.Items;
using System;

namespace Server.Engines.EchoOfMondain
{
    // The raised stone platform the orb stands on, at the arena's west edge.
    // Runtime only: it is removed with the encounter and never persisted.
    public class MondainOrbPlatform : Static
    {
        [Constructable]
        public MondainOrbPlatform()
            : base(0x0709)
        {
            Movable = false;
        }

        public MondainOrbPlatform(Serial serial)
            : base(serial)
        {
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            Timer.DelayCall(TimeSpan.Zero, Delete);
        }
    }
}