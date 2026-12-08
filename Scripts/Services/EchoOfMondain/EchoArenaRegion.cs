using Server.Spells.Chivalry;
using Server.Spells.Fourth;
using Server.Spells.Seventh;
using Server.Spells.Sixth;

namespace Server.Engines.EchoOfMondain
{
    //
    // The arena is a runtime region rather than an XmlSpawner region entry:
    // an echo only exists while an encounter is using it, so registering and
    // unregistering it per fight keeps the world files untouched and lets the
    // same code work on whichever facet the statue was placed on.
    //
    public sealed class EchoArenaRegion : Region
    {
        private readonly MondainEncounter m_Encounter;

        public MondainEncounter Encounter => m_Encounter;

        public EchoArenaRegion(MondainEncounter encounter, Map map, Rectangle2D bounds)
            : base("Echo of Mondain", map, DefaultPriority, bounds)
        {
            m_Encounter = encounter;

            Register();
        }

        public override bool OnBeginSpellCast(Mobile m, ISpell s)
        {
            if (m != null && m.Player)
            {
                if (s is MarkSpell)
                {
                    m.SendLocalizedMessage(501802); // Thy spell doth not appear to work...
                    return false;
                }

                if (s is GateTravelSpell || s is RecallSpell || s is SacredJourneySpell)
                {
                    m.SendLocalizedMessage(501035); // You cannot teleport from here to the destination.
                    return false;
                }
            }

            return base.OnBeginSpellCast(m, s);
        }

        public override void OnExit(Mobile m)
        {
            base.OnExit(m);

            m_Encounter?.OnRegionExit(m);
        }
    }
}