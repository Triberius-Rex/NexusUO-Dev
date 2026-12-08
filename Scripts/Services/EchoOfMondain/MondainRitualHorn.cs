namespace Server.Engines.EchoOfMondain
{
    // Spawned beside the challenger, deleted once the countdown starts or the
    // encounter ends. Never persisted: a saved horn belongs to a dead encounter.
    public class MondainRitualHorn : Item
    {
        private readonly MondainEncounter m_Encounter;

        public MondainRitualHorn(MondainEncounter encounter)
            : base(0x2DB7)
        {
            m_Encounter = encounter;

            Name = "Horn Of The Champion";
            Movable = false;
            Insured = true;
            Light = LightType.Circle150;
            Weight = 1.0;
        }

        public override void OnDoubleClick(Mobile from)
        {
            m_Encounter?.UseHorn(from);
        }

        public MondainRitualHorn(Serial serial)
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

            Delete();
        }
    }
}