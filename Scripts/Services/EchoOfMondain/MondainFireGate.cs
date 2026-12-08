using Server.Items;
using System;

namespace Server.Engines.EchoOfMondain
{
    //
    // The ring of fire that guards the Gem of Immortality. It is up for every
    // phase except the last one, and stepping into it kills outright, which is
    // what keeps the Gem out of reach until the finale.
    //
    public class MondainFireGate : Static
    {
        private readonly MondainEncounter m_Encounter;

        public MondainFireGate(MondainEncounter encounter)
            : base(0x398C)
        {
            m_Encounter = encounter;

            Movable = false;
            Light = LightType.Circle150;
        }

        public override bool OnMoveOver(Mobile m)
        {
            m_Encounter?.OnFireGateTouched(m);

            return base.OnMoveOver(m);
        }

        public MondainFireGate(Serial serial)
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