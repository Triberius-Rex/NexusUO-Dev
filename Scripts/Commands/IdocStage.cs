using System;
using Server.Multis;
using Server.Targeting;

namespace Server.Commands
{
    public class IdocStage
    {
        public static void Initialize()
        {
            CommandSystem.Register("IdocStage", AccessLevel.Administrator, IdocStage_OnCommand);
        }

        [Usage("IdocStage [time]")]
        [Description("Steps the targeted house one decay stage forward. With a time such as 2h, 45m or 30s it puts the house in the last stage (IDOC) with that much time left.")]
        private static void IdocStage_OnCommand(CommandEventArgs e)
        {
            TimeSpan? left = null;

            if (e.Length > 0)
            {
                if (!TryParseTime(e.GetString(0), out TimeSpan span))
                {
                    e.Mobile.SendMessage("Use a time such as 2h, 1h30m, 45m or 30s.");
                    return;
                }

                left = span;
            }

            e.Mobile.Target = new IdocStageTarget(left);

            e.Mobile.SendMessage(left.HasValue
                ? "Target the house sign. Its house goes to the last stage with that much time left."
                : "Target the house sign. Its house moves one decay stage forward.");
        }

        /// <summary>
        /// Reads times such as 2h, 1h30m, 45m or 30s. A bare number is refused,
        /// because its unit would be a guess.
        /// </summary>
        private static bool TryParseTime(string text, out TimeSpan span)
        {
            span = TimeSpan.Zero;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            double seconds = 0.0;
            int number = 0;
            bool digits = false;
            bool any = false;

            foreach (char c in text.Trim().ToLowerInvariant())
            {
                if (c == ' ')
                    continue;

                if (c >= '0' && c <= '9')
                {
                    number = number * 10 + (c - '0');
                    digits = true;
                    continue;
                }

                if (!digits)
                    return false;

                double unit;

                switch (c)
                {
                    case 'd':
                        unit = 86400.0;
                        break;
                    case 'h':
                        unit = 3600.0;
                        break;
                    case 'm':
                        unit = 60.0;
                        break;
                    case 's':
                        unit = 1.0;
                        break;
                    default:
                        return false;
                }

                seconds += number * unit;
                number = 0;
                digits = false;
                any = true;
            }

            if (digits || !any)
                return false;

            span = TimeSpan.FromSeconds(seconds);

            return true;
        }

        private class IdocStageTarget : Target
        {
            private readonly TimeSpan? m_Left;

            public IdocStageTarget(TimeSpan? left)
                : base(15, false, TargetFlags.None)
            {
                m_Left = left;
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                BaseHouse house = targeted as BaseHouse;

                if (targeted is HouseSign sign)
                    house = sign.Owner;

                if (house == null || house.Deleted)
                {
                    from.SendMessage("That is not a house sign.");
                    return;
                }

                string name = house.Sign != null ? house.Sign.GetName() : "the house";

                // A house whose owner is active never decays, so the test forces
                // it and clears the access lists once.
                bool first = !house.ForceDecay;

                if (first)
                {
                    house.ForceDecay = true;
                    house.OnCondemned();
                }

                if (m_Left.HasValue)
                {
                    TimeSpan left = m_Left.Value;

                    house.SetDynamicDecay(DecayLevel.IDOC);
                    house.NextDecayStage = DateTime.UtcNow + left;

                    if (house.Sign != null)
                        house.Sign.InvalidateProperties();

                    from.SendMessage($"{name} is In Danger of Collapsing. Collapse in {HouseSign.FormatTimeLeft(left)}.");

                    // The decay tick runs once a minute; this keeps a short test on time.
                    Timer.DelayCall(left, () => house.CheckDecay());
                    return;
                }

                if (first)
                {
                    house.SetDynamicDecay(DecayLevel.LikeNew);

                    if (house.Sign != null)
                        house.Sign.InvalidateProperties();

                    from.SendMessage($"{name} is now {DecayLevel.LikeNew}. Next stage in {FormatLeft(house)}.");
                    return;
                }

                DecayLevel stage = house.DecayLevel;

                if (stage == DecayLevel.IDOC || stage == DecayLevel.Collapsed)
                {
                    house.OnCondemned();
                    house.ForceCollapse();

                    from.SendMessage($"{name} reached the end and collapsed.");
                    return;
                }

                DecayLevel next = stage + 1;

                house.SetDynamicDecay(next);

                if (house.Sign != null)
                    house.Sign.InvalidateProperties();

                if (next == DecayLevel.IDOC)
                    from.SendMessage($"{name} is now {DecayLevel.IDOC}, In Danger of Collapsing. Collapse in {FormatLeft(house)}.");
                else
                    from.SendMessage($"{name} is now {next}. Next stage in {FormatLeft(house)}.");
            }

            private static string FormatLeft(BaseHouse house)
            {
                TimeSpan left = house.NextDecayStage - DateTime.UtcNow;

                return left > TimeSpan.Zero ? HouseSign.FormatTimeLeft(left) : "under a second";
            }
        }
    }
}
