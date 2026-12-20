// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Engines.Quests;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A quest step answered by arriving somewhere.
    //
    // The stock objective family has nothing for "go and look", and no
    // global event carries a player's movement, so this one is polled by
    // BaseQuest's one-second slice. Timed is set so BaseQuest.HasTimer()
    // reports true and the slice actually starts; the countdown below is
    // ours, because BaseObjective.UpdateTime treats Timed with Seconds 0
    // as an instant failure.
    //
    // Either Region or a point with a radius is the target. A document
    // cannot carry both: the loader picks the region when one is named.
    //
    public sealed class VisitObjective : BaseObjective
    {
        public VisitObjective(
            string name,
            string region,
            Point3D target,
            Map map,
            int radius,
            int seconds,
            bool onFoot = false,
            bool night = false)
            : base(1, seconds)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "the place" : name;
            Region = string.IsNullOrWhiteSpace(region) ? null : region;
            Target = target;
            TargetMap = map ?? Map.Felucca;
            Radius = Math.Clamp(radius, 1, 64);
            OnFoot = onFoot;
            Night = night;
            Timed = true;
        }

        public string Name { get; private set; }

        public string Region { get; private set; }

        public Point3D Target { get; set; }

        public Map TargetMap { get; set; }

        public int Radius { get; private set; }

        // Optional conditions: the player must be dismounted, and it must be
        // night at the player's position (22:00 to 03:59 game time).
        public bool OnFoot { get; private set; }

        public bool Night { get; private set; }

        public static bool IsNightHours(int hours)
        {
            return hours < 4 || hours >= 22;
        }

        public override object ObjectiveDescription => Describe();

        public override void UpdateTime()
        {
            if (Completed || Failed)
            {
                return;
            }

            Mobile owner = Quest?.Owner;

            if (owner == null)
            {
                return;
            }

            if (IsThere(owner))
            {
                Complete();
                return;
            }

            if (Seconds > 0)
            {
                Seconds -= 1;

                if (Seconds == 0)
                {
                    Fail();
                }
            }
        }

        public bool IsThere(Mobile owner)
        {
            if (owner == null || owner.Deleted)
            {
                return false;
            }

            if (OnFoot && owner.Mount != null)
            {
                return false;
            }

            if (Night)
            {
                global::Server.Items.Clock.GetTime(owner.Map, owner.X, owner.Y, out int hours, out int _);

                if (!IsNightHours(hours))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(Region))
            {
                return owner.Region != null && owner.Region.IsPartOf(Region);
            }

            return owner.Map == TargetMap && owner.InRange(Target, Radius);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.WriteEncodedInt(1); // version

            writer.Write(Name ?? string.Empty);
            writer.Write(Region ?? string.Empty);
            writer.Write(Target);
            writer.Write(TargetMap);
            writer.WriteEncodedInt(Radius);
            writer.Write(OnFoot);
            writer.Write(Night);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadEncodedInt(); // version

            string name = reader.ReadString();
            string region = reader.ReadString();

            Name = string.IsNullOrWhiteSpace(name) ? "the place" : name;
            Region = string.IsNullOrWhiteSpace(region) ? null : region;
            Target = reader.ReadPoint3D();
            TargetMap = reader.ReadMap() ?? Map.Felucca;
            Radius = Math.Clamp(reader.ReadEncodedInt(), 1, 64);

            if (version >= 1)
            {
                OnFoot = reader.ReadBool();
                Night = reader.ReadBool();
            }

            Timed = true;
        }

        private string Describe()
        {
            string text;

            if (!string.IsNullOrWhiteSpace(Region))
            {
                text = $"Travel to {Region}.";
            }
            else
            {
                text = TargetMap == null
                    ? $"Travel to {Target.X}, {Target.Y}."
                    : $"Travel to {Target.X}, {Target.Y} in {TargetMap.Name}.";
            }

            if (OnFoot)
            {
                text += " Be on foot.";
            }

            if (Night)
            {
                text += " It must be night.";
            }

            return text;
        }
    }
}
