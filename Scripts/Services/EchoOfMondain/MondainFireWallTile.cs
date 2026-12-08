using Server.Items;
using System;

namespace Server.Engines.EchoOfMondain
{
    // One tile of a moving fire wall. The encounter moves these along the wall's
    // axis; they are runtime only and never persisted.
    public class MondainFireWallTile : Static
    {
        [Constructable]
        public MondainFireWallTile()
            : base(0x398C)
        {
            Movable = false;
            Light = LightType.Circle150;
        }

        public MondainFireWallTile(Serial serial)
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