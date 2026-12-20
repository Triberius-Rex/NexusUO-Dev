// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // One hazard tile for the behaviour graph's world.fireField node.
    //
    // It is deliberately unsaved: it exists for its duration, burns what stands
    // on it, and is gone. A shard that saves while a field is down must not
    // restore a silent tile with no timer, so Deserialize deletes the item.
    //
    // StygianDragon.FireField was the model, but that class only hurts players
    // and player-controlled pets, which is right for a boss and wrong for a
    // general hazard. This one hurts whatever the owner can harm, with a
    // players-only switch for the boss case.
    //
    public class CrucibleFireField : Item
    {
        private readonly Mobile _owner;
        private readonly int _damageMin;
        private readonly int _damageMax;
        private readonly bool _playersOnly;
        private readonly DateTime _ends;

        private Timer _timer;

        public CrucibleFireField(
            Mobile owner,
            int duration,
            int damageMin,
            int damageMax,
            bool playersOnly,
            bool south)
            : base(south ? 0x398C : 0x3996)
        {
            _owner = owner;
            _damageMin = Math.Max(1, damageMin);
            _damageMax = Math.Max(_damageMin, damageMax);
            _playersOnly = playersOnly;

            Movable = false;
            Light = LightType.Circle300;

            _ends = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(1, duration));

            Start();
        }

        public CrucibleFireField(Serial serial)
            : base(serial)
        {
            Start();
        }

        public override bool BlocksFit => true;

        private void Start()
        {
            _timer = Timer.DelayCall(
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1),
                OnTick);
        }

        public override void OnAfterDelete()
        {
            _timer?.Stop();
            _timer = null;

            base.OnAfterDelete();
        }

        private void OnTick()
        {
            if (Deleted)
            {
                return;
            }

            if (DateTime.UtcNow > _ends)
            {
                Delete();
                return;
            }

            var standing = new List<Mobile>();

            IPooledEnumerable eable = GetMobilesInRange(0);

            foreach (Mobile m in eable)
            {
                if (m != null)
                {
                    standing.Add(m);
                }
            }

            eable.Free();

            foreach (Mobile m in standing)
            {
                Burn(m);
            }
        }

        public override bool OnMoveOver(Mobile m)
        {
            Burn(m);

            return true;
        }

        //
        // One hit on one mobile. Staff are skipped, as is the owner, and
        // _playersOnly narrows it to players and their pets the way the
        // Stygian Dragon's field does.
        //
        private void Burn(Mobile m)
        {
            if (m == null || m.Deleted || !m.Alive || m == _owner)
            {
                return;
            }

            if (m.AccessLevel > AccessLevel.Player)
            {
                return;
            }

            if (_playersOnly &&
                !(m is PlayerMobile ||
                  (m is BaseCreature creature && creature.GetMaster() is PlayerMobile)))
            {
                return;
            }

            if (_owner != null && !_owner.CanBeHarmful(m, false))
            {
                return;
            }

            if (_owner != null)
            {
                _owner.DoHarmful(m);
            }

            AOS.Damage(m, _owner, Utility.RandomMinMax(_damageMin, _damageMax), 0, 100, 0, 0, 0);
            m.PlaySound(0x208);
        }

        //
        // Unsaved. A field that survives a save would come back with no timer
        // and burn forever, so a restored copy is removed at load.
        //
        public override void Serialize(GenericWriter writer)
        {
        }

        public override void Deserialize(GenericReader reader)
        {
            Delete();
        }
    }
}
