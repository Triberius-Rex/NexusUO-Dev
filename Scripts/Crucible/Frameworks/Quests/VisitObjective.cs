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
            int seconds)
            : base(1, seconds)
        {
            Name = string.IsNullOrWhiteSpace(name) ? "the place" : name;
            Region = string.IsNullOrWhiteSpace(region) ? null : region;
            Target = target;
            TargetMap = map ?? Map.Felucca;
            Radius = Math.Clamp(radius, 1, 64);
            Timed = true;
        }

        public string Name { get; private set; }

        public string Region { get; private set; }

        public Point3D Target { get; set; }

        public Map TargetMap { get; set; }

        public int Radius { get; private set; }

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

            if (!string.IsNullOrWhiteSpace(Region))
            {
                return owner.Region != null && owner.Region.IsPartOf(Region);
            }

            return owner.Map == TargetMap && owner.InRange(Target, Radius);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.WriteEncodedInt(0); // version

            writer.Write(Name ?? string.Empty);
            writer.Write(Region ?? string.Empty);
            writer.Write(Target);
            writer.Write(TargetMap);
            writer.WriteEncodedInt(Radius);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadEncodedInt(); // version

            string name = reader.ReadString();
            string region = reader.ReadString();

            Name = string.IsNullOrWhiteSpace(name) ? "the place" : name;
            Region = string.IsNullOrWhiteSpace(region) ? null : region;
            Target = reader.ReadPoint3D();
            TargetMap = reader.ReadMap() ?? Map.Felucca;
            Radius = Math.Clamp(reader.ReadEncodedInt(), 1, 64);

            Timed = true;
        }

        private string Describe()
        {
            if (!string.IsNullOrWhiteSpace(Region))
            {
                return $"Travel to {Region}.";
            }

            return TargetMap == null
                ? $"Travel to {Target.X}, {Target.Y}."
                : $"Travel to {Target.X}, {Target.Y} in {TargetMap.Name}.";
        }
    }
}
