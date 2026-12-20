// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Mobiles;
using Server.Spells;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // The Stygian Dragon's crimson meteor, as a reusable effect.
    //
    // It is a tick sequence, not a region and not an item: one strike every
    // 250 ms for `ticks` ticks, each inside a box around the centre, one damage
    // pulse at the halfway tick on the mobiles that were inside the box when the
    // shower started, and a chance per tick to leave a short-lived fire tile at
    // the strike point.
    //
    // The victim list is fixed at the start because that is what the boss does:
    // running out of the box does not save you, and running in late is safe.
    //
    public class CrucibleMeteorShower
    {
        private readonly Mobile _from;
        private readonly Map _map;
        private readonly Rectangle2D _area;
        private readonly List<Mobile> _victims = new List<Mobile>();

        private readonly int _ticks;
        private readonly int _damageMin;
        private readonly int _damageMax;
        private readonly int _fieldChance;
        private readonly int _fieldDuration;
        private readonly bool _playersOnly;

        private Point3D _last;
        private int _count;
        private bool _done;
        private Timer _timer;

        public CrucibleMeteorShower(
            Mobile from,
            Point3D center,
            int radius,
            int ticks,
            int damageMin,
            int damageMax,
            int fieldChance,
            int fieldDuration,
            bool playersOnly)
        {
            _from = from;
            _map = from.Map;
            _ticks = Math.Max(1, ticks);
            _damageMin = Math.Max(1, damageMin);
            _damageMax = Math.Max(_damageMin, damageMax);
            _fieldChance = Math.Max(0, Math.Min(100, fieldChance));
            _fieldDuration = Math.Max(1, fieldDuration);
            _playersOnly = playersOnly;
            _last = center;

            radius = Math.Max(1, radius);
            _area = new Rectangle2D(center.X - radius, center.Y - radius, radius * 2, radius * 2);

            Collect();

            _timer = Timer.DelayCall(
                TimeSpan.FromMilliseconds(250),
                TimeSpan.FromMilliseconds(250),
                OnTick);
        }

        private void Collect()
        {
            IPooledEnumerable eable = _map.GetMobilesInBounds(_area);

            foreach (Mobile m in eable)
            {
                if (m == null || m == _from || m.Deleted || !m.Alive)
                {
                    continue;
                }

                if (m.AccessLevel > AccessLevel.Player)
                {
                    continue;
                }

                if (_playersOnly &&
                    !(m is PlayerMobile ||
                      (m is BaseCreature creature && creature.GetMaster() is PlayerMobile)))
                {
                    continue;
                }

                if (!_from.CanBeHarmful(m, false))
                {
                    continue;
                }

                _victims.Add(m);
            }

            eable.Free();
        }

        private void OnTick()
        {
            if (_from.Deleted || _from.Map != _map)
            {
                Stop();
                return;
            }

            if (_fieldChance > 0 && Utility.Random(100) < _fieldChance)
            {
                var field = new CrucibleFireField(
                    _from,
                    _fieldDuration,
                    _damageMin,
                    _damageMax,
                    _playersOnly,
                    Utility.RandomBool());

                field.MoveToWorld(_last, _map);
            }

            var finish = new Point3D(
                _area.X + Utility.Random(_area.Width),
                _area.Y + Utility.Random(_area.Height),
                _from.Z);

            SpellHelper.AdjustField(ref finish, _map, 16, false);

            var start = new Point3D(
                finish.X + Utility.RandomMinMax(-4, 4),
                finish.Y - 15,
                finish.Z + 50);

            Effects.SendMovingParticles(
                new Entity(Serial.Zero, start, _map),
                new Entity(Serial.Zero, finish, _map),
                0x36D4,
                15,
                0,
                false,
                false,
                0,
                0,
                9502,
                1,
                0,
                (EffectLayer)255,
                0x100);

            Effects.PlaySound(finish, _map, 0x11D);

            _last = finish;
            _count++;

            if (!_done && _count >= Math.Max(1, _ticks / 2))
            {
                Pulse();
                _done = true;
                return;
            }

            if (_count >= _ticks)
            {
                Stop();
            }
        }

        private void Pulse()
        {
            foreach (Mobile m in _victims)
            {
                if (m == null || m.Deleted || !m.Alive)
                {
                    continue;
                }

                _from.DoHarmful(m);

                AOS.Damage(
                    m,
                    _from,
                    Utility.RandomMinMax(_damageMin, _damageMax),
                    0,
                    100,
                    0,
                    0,
                    0);

                m.FixedParticles(0x36BD, 1, 15, 9502, 0, 3, (EffectLayer)255);
            }
        }

        private void Stop()
        {
            _timer?.Stop();
            _timer = null;
        }
    }
}
