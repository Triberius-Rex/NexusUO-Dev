//
//  X-RunUO - Ultima Online Server Emulator
//  Copyright (C) 2015 Pedro Pardal
//
//  This library is free software; you can redistribute it and/or
//  modify it under the terms of the GNU Lesser General Public
//  License as published by the Free Software Foundation; either
//  version 3.0 of the License, or (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU Lesser General Public License for more details.
//
//  You should have received a copy of the GNU Lesser General Public
//  License along with this program.
//

using Server.Spells.Chivalry;
using Server.Spells.Fourth;
using System;

namespace Server.Engines.InstancedPeerless
{
    public class InstanceRegion : Region
    {
        private readonly PeerlessInstance m_Owner;

        public PeerlessInstance Owner => m_Owner;

        public override bool OnBeginSpellCast(Mobile m, ISpell s)
        {
            if (s is RecallSpell || s is SacredJourneySpell)
            {
                m.SendLocalizedMessage(501802); // Thy spell doth not appear to work...
                return false;
            }

            return base.OnBeginSpellCast(m, s);
        }

        public InstanceRegion(PeerlessInstance instance)
            : base(null, instance.Map, Find(instance.EntranceLocation, instance.Map), instance.RegionBounds)
        {
            m_Owner = instance;

            Register();
        }

        public override TimeSpan GetLogoutDelay(Mobile m)
        {
            return TimeSpan.FromMinutes(10.0);
        }

        public static void OnLogout(Mobile m)
        {
            if (m.Region is InstanceRegion region)
            {
                region.Owner.Kick(m);
            }
        }

        public override void OnExit(Mobile m)
        {
            m_Owner.RemoveFighter(m);
        }
    }
}
