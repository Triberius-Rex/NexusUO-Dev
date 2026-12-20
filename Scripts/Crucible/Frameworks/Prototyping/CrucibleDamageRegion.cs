// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Mobiles;
using Server.Network;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // A damage rectangle that lives only as long as the graph's node asked for.
    //
    // This is a real Region: it registers on the map, lands in Region.Regions,
    // and the engine's own enter / exit / move hooks start and stop the per-mobile
    // timer, the same way DamagingRegion's XML regions do. It is not saved; a
    // region written by XML at load is the only kind that survives a restart, so
    // one of these is gone after a reboot and its damage with it.
    //
    // It is created through the node's call rather than through XmlElement, so a
    // rectangle inside a higher-priority region (a town, a dungeon guard zone)
    // may lose to that region in Region.Find and never see an OnEnter. The node's
    // constructor scan covers the mobiles already standing inside it.
    //
    public class CrucibleDamageRegion : Region
    {
        private static int _counter;

        private readonly Mobile _owner;
        private readonly int _damageMin;
        private readonly int _damageMax;
        private readonly bool _playersOnly;
        private readonly string _message;
        private readonly TimeSpan _interval;
        private readonly Dictionary<Mobile, Timer> _timers = new Dictionary<Mobile, Timer>();

        private Timer _life;

        public CrucibleDamageRegion(
            Map map,
            Rectangle2D area,
            Mobile owner,
            int damageMin,
            int damageMax,
            bool playersOnly,
            int duration,
            int interval,
            string message)
            : base(
                   string.Format("crucible-damage-{0}", ++_counter),
                   map,
                   (Region)null,
                   area)
        {
            _owner = owner;
            _damageMin = Math.Max(1, damageMin);
            _damageMax = Math.Max(_damageMin, damageMax);
            _playersOnly = playersOnly;
            _message = message;
            _interval = TimeSpan.FromSeconds(Math.Max(1, interval));

            Register();

            _life = Timer.DelayCall(TimeSpan.FromSeconds(Math.Max(1, duration)), Expire);

            IPooledEnumerable eable = map.GetMobilesInBounds(area);

            var inside = new List<Mobile>();

            foreach (Mobile m in eable)
            {
                if (m != null)
                {
                    inside.Add(m);
                }
            }

            eable.Free();

            foreach (Mobile m in inside)
            {
                Start(m);
            }
        }

        public override void OnEnter(Mobile m)
        {
            base.OnEnter(m);

            Start(m);
        }

        public override void OnExit(Mobile m)
        {
            base.OnExit(m);

            Stop(m);
        }

        public override void OnLocationChanged(Mobile m, Point3D oldLocation)
        {
            base.OnLocationChanged(m, oldLocation);

            if (!Contains(m.Location))
            {
                Stop(m);
            }
            else if (!Contains(oldLocation))
            {
                Start(m);
            }
        }

        public bool CanDamage(Mobile m)
        {
            if (m == null || m.Deleted || !m.Alive || m.Blessed || m.Map != Map || !Contains(m.Location))
            {
                return false;
            }

            if (m.AccessLevel > AccessLevel.Player)
            {
                return false;
            }

            if (_playersOnly &&
                !(m is PlayerMobile ||
                  (m is BaseCreature creature && creature.GetMaster() is PlayerMobile)))
            {
                return false;
            }

            if (_owner != null && !_owner.CanBeHarmful(m, false))
            {
                return false;
            }

            return true;
        }

        private void Start(Mobile m)
        {
            if (m == null || m.Deleted || !Registered)
            {
                return;
            }

            if (_timers.TryGetValue(m, out Timer timer) && timer != null)
            {
                timer.Start();
                return;
            }

            _timers[m] = Timer.DelayCall(_interval, _interval, Damage, m);
        }

        private void Stop(Mobile m)
        {
            if (m == null)
            {
                return;
            }

            if (_timers.TryGetValue(m, out Timer timer))
            {
                timer?.Stop();
                _timers.Remove(m);
            }
        }

        private void Damage(Mobile m)
        {
            if (!CanDamage(m))
            {
                Stop(m);
                return;
            }

            m.RevealingAction();

            if (_owner != null)
            {
                _owner.DoHarmful(m);
            }

            AOS.Damage(
                m,
                _owner,
                Utility.RandomMinMax(_damageMin, _damageMax),
                0,
                100,
                0,
                0,
                0);

            m.FixedParticles(0x36BD, 1, 15, 9502, 0, 3, (EffectLayer)255);

            if (!string.IsNullOrEmpty(_message))
            {
                m.LocalOverheadMessage(MessageType.Regular, 0x21, false, _message);
            }
        }

        private void Expire()
        {
            _life = null;

            foreach (Timer timer in _timers.Values)
            {
                timer?.Stop();
            }

            _timers.Clear();

            Unregister();
        }
    }
}
