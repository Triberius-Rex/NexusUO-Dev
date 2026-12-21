using System;

namespace Server.Mobiles
{
    //
    // A healer for one opposition group (Data/Tribes.json): it casts Cure,
    // Greater Heal and Heal on members of its own tribe (BaseCreature.TribeName)
    // instead of on its Team. Spells, priorities and thresholds are HealerAI's.
    //
    // The creature needs mana for the spells and Magery skill for their effect:
    // the cure chance and both heal amounts scale with Magery, and Heal costs
    // 4 mana, Cure 6 and Greater Heal 11.
    //
    public class TribeHealerAI : HealerAI
    {
        public TribeHealerAI(BaseCreature m)
            : base(m)
        { }

        protected override bool IsAlly(Mobile m)
        {
            if (m == m_Mobile)
                return true;

            if (m is not BaseCreature c)
                return false;

            string mine = m_Mobile.TribeName;

            return mine != null &&
                   c.TribeName != null &&
                   string.Equals(mine, c.TribeName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
