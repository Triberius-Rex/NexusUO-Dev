// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Globalization;

namespace Server.Engines.JsonSpawner
{
    /// <summary>
    /// The wall-clock window a scheduled node fills in.
    ///
    /// A node without a window is open all the time, which is every node
    /// that predates the field. A node with a window fills only between
    /// <see cref="SpawnDefinition.ScheduleStart"/> and
    /// <see cref="SpawnDefinition.ScheduleEnd"/>; a repeating node moves
    /// that window forward when the window closes, and a one-off node
    /// deletes itself. The engine's ScheduleWatcher does the moving and the
    /// deleting; this class only answers the questions.
    ///
    /// Three ways to repeat, in the order Advance picks them:
    ///
    /// 1. a date rule (`ScheduleRuleOrdinal`, `ScheduleRuleWeekday`,
    ///    `ScheduleRuleMonth`): the next Nth weekday of the month, so
    ///    "the 3rd Tuesday of every month" or "the 2nd weekend of
    ///    November";
    /// 2. a calendar unit (`ScheduleRepeatUnit` of day, week, month or
    ///    year): the local time of day is kept and the date moves by the
    ///    unit, so a monthly window stays on its day of the month;
    /// 3. hours (`ScheduleRepeatHours`): the original path, which shifts
    ///    the window by whole periods.
    ///
    /// Times are held in UTC and shown in the operator's local time. See
    /// Documentation/Engineering/spawn-engine.md.
    /// </summary>
    public static class SpawnSchedule
    {
        /// <summary>
        /// The repeat period when the node does not name one. 0 on the
        /// field means "use this", so a node that is not scheduled keeps
        /// no period in the saved file.
        /// </summary>
        public const double DefaultRepeatHours = 24.0;

        /// <summary>
        /// The shape the gump accepts and prints: local time, to the
        /// minute. A date is enough, so "2026-12-13 00:00" opens at
        /// midnight and "2026-12-13 23:59" is the end of the day.
        /// </summary>
        public const string InputFormat = "yyyy-MM-dd HH:mm";

        public const string UnitHour = "hour";
        public const string UnitDay = "day";
        public const string UnitWeek = "week";
        public const string UnitMonth = "month";
        public const string UnitYear = "year";

        public static bool HasWindow(SpawnDefinition def)
        {
            return def != null &&
                   def.Scheduled &&
                   def.ScheduleStart > DateTime.MinValue &&
                   def.ScheduleEnd > def.ScheduleStart;
        }

        /// <summary>
        /// True when the node may fill. A node with no window is always
        /// open, so nothing outside this feature changes behaviour.
        /// </summary>
        public static bool IsOpen(SpawnDefinition def, DateTime utcNow)
        {
            return !HasWindow(def) ||
                   (utcNow >= def.ScheduleStart && utcNow < def.ScheduleEnd);
        }

        public static bool Expired(SpawnDefinition def, DateTime utcNow)
        {
            return HasWindow(def) && utcNow >= def.ScheduleEnd;
        }

        public static double PeriodHours(SpawnDefinition def)
        {
            return def != null && def.ScheduleRepeatHours >= 1.0
                ? def.ScheduleRepeatHours
                : DefaultRepeatHours;
        }

        /// <summary>
        /// The unit the period is counted in. Empty and anything
        /// unrecognised are hours, which is what every node written before
        /// the field existed holds.
        /// </summary>
        public static string UnitText(SpawnDefinition def)
        {
            return NormalizeUnit(def?.ScheduleRepeatUnit);
        }

        public static string NormalizeUnit(string text)
        {
            string unit = (text ?? String.Empty).Trim().ToLowerInvariant();

            switch (unit)
            {
                case UnitDay:
                case UnitWeek:
                case UnitMonth:
                case UnitYear:
                    return unit;

                default:
                    return UnitHour;
            }
        }

        /// <summary>
        /// The number of calendar units a period spans. Only the calendar
        /// units use it; hours are a double and read ScheduleRepeatHours.
        /// </summary>
        public static int RepeatCount(SpawnDefinition def)
        {
            return def != null && def.ScheduleRepeatCount >= 1
                ? def.ScheduleRepeatCount
                : 1;
        }

        /// <summary>
        /// True when a date rule drives the repeat. A rule needs a
        /// repeating window: a one-off node derives nothing from it.
        /// </summary>
        public static bool HasRule(SpawnDefinition def)
        {
            if (def == null || !def.Scheduled || !def.ScheduleRepeat)
                return false;

            if (def.ScheduleRuleOrdinal < 1 || def.ScheduleRuleOrdinal > 5)
                return false;

            return TryParseWeekday(def.ScheduleRuleWeekday, out _);
        }

        /// <summary>
        /// The window in plain words: "2nd Tuesday of every month" or
        /// "every 2 weeks". Used by the gump, the panel and the web page.
        /// </summary>
        public static string PeriodText(SpawnDefinition def)
        {
            if (def == null || !def.ScheduleRepeat)
                return "once";

            if (HasRule(def))
                return RuleText(def);

            string unit = UnitText(def);

            if (unit == UnitHour)
                return $"every {PeriodHours(def):0.#} h";

            int count = RepeatCount(def);

            return count == 1
                ? $"every {unit}"
                : $"every {count} {unit}s";
        }

        public static string RuleText(SpawnDefinition def)
        {
            if (!HasRule(def))
                return String.Empty;

            TryParseWeekday(def.ScheduleRuleWeekday, out DayOfWeek day);

            string weekday = (def.ScheduleRuleWeekday ?? String.Empty)
                .Trim()
                .ToLowerInvariant()
                .StartsWith("weekend", StringComparison.Ordinal)
                ? "weekend"
                : DayName(day);

            string month = def.ScheduleRuleMonth < 1
                ? "every month"
                : CultureInfo.InvariantCulture.DateTimeFormat
                    .GetMonthName(def.ScheduleRuleMonth);

            return $"{OrdinalText(def.ScheduleRuleOrdinal)} {weekday} of {month}";
        }

        /// <summary>
        /// Moves a repeating window forward until it ends after
        /// <paramref name="utcNow"/>. A shard that was down for a week
        /// therefore comes back inside the current window, not seven
        /// windows behind. The length of the window is kept.
        /// </summary>
        public static bool Advance(SpawnDefinition def, DateTime utcNow)
        {
            if (!HasWindow(def) || def.ScheduleEnd > utcNow)
                return false;

            if (HasRule(def))
                return AdvanceByRule(def, utcNow);

            string unit = UnitText(def);

            if (unit != UnitHour)
                return AdvanceByCalendar(def, utcNow, unit, RepeatCount(def));

            TimeSpan period = TimeSpan.FromHours(PeriodHours(def));

            if (period <= TimeSpan.Zero)
                return false;

            double periods =
                Math.Floor((utcNow - def.ScheduleEnd).TotalSeconds / period.TotalSeconds) + 1.0;

            TimeSpan shift = TimeSpan.FromSeconds(period.TotalSeconds * periods);

            def.ScheduleStart = def.ScheduleStart.Add(shift);
            def.ScheduleEnd = def.ScheduleEnd.Add(shift);

            return true;
        }

        /// <summary>
        /// The next occurrence of "the Nth weekday of the month" whose end
        /// is after now. The search walks months from the month the window
        /// is in, so a rule that names a month waits for that month, and
        /// an ordinal of 5 skips the months that have no fifth weekday.
        /// The local time of day and the length of the window are kept.
        /// </summary>
        private static bool AdvanceByRule(SpawnDefinition def, DateTime utcNow)
        {
            TimeSpan length = def.ScheduleEnd - def.ScheduleStart;

            if (length <= TimeSpan.Zero)
                return false;

            DateTime localStart = def.ScheduleStart.ToLocalTime();
            TimeSpan timeOfDay = localStart.TimeOfDay;
            DateTime baseMonth = new DateTime(localStart.Year, localStart.Month, 1);

            TryParseWeekday(def.ScheduleRuleWeekday, out DayOfWeek day);

            for (int i = 0; i < 240; i++)
            {
                DateTime month = baseMonth.AddMonths(i);

                if (def.ScheduleRuleMonth > 0 && month.Month != def.ScheduleRuleMonth)
                    continue;

                DateTime date = NthWeekday(month.Year, month.Month, day, def.ScheduleRuleOrdinal);

                if (date == DateTime.MinValue)
                    continue;

                DateTime candidate =
                    DateTime.SpecifyKind(date.Date + timeOfDay, DateTimeKind.Local);

                if (candidate <= localStart)
                    continue;

                DateTime start = candidate.ToUniversalTime();
                DateTime end = start + length;

                if (end <= utcNow)
                    continue;

                def.ScheduleStart = start;
                def.ScheduleEnd = end;

                return true;
            }

            return false;
        }

        /// <summary>
        /// Steps a window by calendar units in local time, so 20:00 stays
        /// 20:00 across a daylight-saving change and the 15th stays the
        /// 15th in a short month.
        /// </summary>
        private static bool AdvanceByCalendar(
            SpawnDefinition def,
            DateTime utcNow,
            string unit,
            int count)
        {
            TimeSpan length = def.ScheduleEnd - def.ScheduleStart;

            if (length <= TimeSpan.Zero || count < 1)
                return false;

            // A day or a week is bounded by the guard; a month and a year
            // pass it far sooner. The guard only stops a broken unit from
            // looping forever.
            int guard = 0;

            while (def.ScheduleEnd <= utcNow && guard++ < 10000)
            {
                DateTime local = def.ScheduleStart.ToLocalTime();
                DateTime next;

                switch (unit)
                {
                    case UnitDay:
                        next = local.AddDays(count);
                        break;

                    case UnitWeek:
                        next = local.AddDays(7 * count);
                        break;

                    case UnitMonth:
                        next = local.AddMonths(count);
                        break;

                    default:
                        next = local.AddYears(count);
                        break;
                }

                DateTime start =
                    DateTime.SpecifyKind(next, DateTimeKind.Local).ToUniversalTime();

                def.ScheduleStart = start;
                def.ScheduleEnd = start + length;
            }

            return def.ScheduleEnd > utcNow;
        }

        /// <summary>
        /// The Nth <paramref name="day"/> of a month, or MinValue when that
        /// month has no such day (a fifth Tuesday, for example).
        /// </summary>
        private static DateTime NthWeekday(int year, int month, DayOfWeek day, int ordinal)
        {
            if (ordinal < 1 || month < 1 || month > 12)
                return DateTime.MinValue;

            DateTime first = new DateTime(year, month, 1);

            int offset = ((int)day - (int)first.DayOfWeek + 7) % 7;

            DateTime date = first.AddDays(offset + (ordinal - 1) * 7);

            return date.Month == month ? date : DateTime.MinValue;
        }

        /// <summary>
        /// Reads an operator's local time. Returns UTC, which is what the
        /// fields hold and what the engine compares against.
        /// </summary>
        public static bool TryParse(string text, out DateTime utc)
        {
            utc = DateTime.MinValue;

            if (String.IsNullOrWhiteSpace(text))
                return false;

            if (!DateTime.TryParseExact(
                    text.Trim(),
                    InputFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime local))
            {
                return false;
            }

            utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

            return true;
        }

        public static string OrdinalText(int ordinal)
        {
            switch (ordinal)
            {
                case 1:
                    return "1st";

                case 2:
                    return "2nd";

                case 3:
                    return "3rd";

                case 5:
                    return "5th";

                default:
                    return ordinal + "th";
            }
        }

        /// <summary>
        /// "3", "3rd" and "third" all give 3. Only 1 to 5 are accepted,
        /// because a calendar month never holds a sixth of a weekday.
        /// </summary>
        public static bool TryParseOrdinal(string text, out int ordinal)
        {
            ordinal = 0;

            string value = (text ?? String.Empty).Trim().ToLowerInvariant();

            if (value.Length > 2 &&
                (value.EndsWith("st", StringComparison.Ordinal) ||
                 value.EndsWith("nd", StringComparison.Ordinal) ||
                 value.EndsWith("rd", StringComparison.Ordinal) ||
                 value.EndsWith("th", StringComparison.Ordinal)))
            {
                value = value.Substring(0, value.Length - 2);
            }

            switch (value)
            {
                case "first":
                    value = "1";
                    break;

                case "second":
                    value = "2";
                    break;

                case "third":
                    value = "3";
                    break;

                case "fourth":
                    value = "4";
                    break;

                case "fifth":
                    value = "5";
                    break;
            }

            return Int32.TryParse(value, out ordinal) && ordinal >= 1 && ordinal <= 5;
        }

        /// <summary>
        /// A weekday name, full or three letters, or the number 0 (Sunday)
        /// to 6 (Saturday). "weekend" counts Saturdays, so a rule on the
        /// second weekend of November is the second Saturday of November;
        /// the window itself decides how long the weekend lasts.
        /// </summary>
        public static bool TryParseWeekday(string text, out DayOfWeek day)
        {
            day = DayOfWeek.Sunday;

            string value = (text ?? String.Empty).Trim().ToLowerInvariant();

            if (value.Length == 0)
                return false;

            if (value.StartsWith("weekend", StringComparison.Ordinal) ||
                value == "sat/sun" ||
                value == "sat+sun")
            {
                day = DayOfWeek.Saturday;

                return true;
            }

            if (Int32.TryParse(value, out int number))
            {
                if (number < 0 || number > 6)
                    return false;

                day = (DayOfWeek)number;

                return true;
            }

            foreach (DayOfWeek candidate in Enum.GetValues(typeof(DayOfWeek)))
            {
                string name = DayName(candidate).ToLowerInvariant();

                if (name == value ||
                    (value.Length >= 3 && name.StartsWith(value, StringComparison.Ordinal)))
                {
                    day = candidate;

                    return true;
                }
            }

            return false;
        }

        public static string DayName(DayOfWeek day)
        {
            return CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day);
        }

        /// <summary>
        /// A month name, full or three letters, or 1 to 12. Empty, "every"
        /// and 0 all mean every month.
        /// </summary>
        public static bool TryParseMonth(string text, out int month)
        {
            month = 0;

            string value = (text ?? String.Empty).Trim().ToLowerInvariant();

            if (value.Length == 0 ||
                value == "0" ||
                value == "every" ||
                value == "any" ||
                value == "all")
            {
                return true;
            }

            if (Int32.TryParse(value, out int number))
            {
                if (number < 0 || number > 12)
                    return false;

                month = number;

                return true;
            }

            for (int i = 1; i <= 12; i++)
            {
                string name = CultureInfo
                    .InvariantCulture.DateTimeFormat
                    .GetMonthName(i)
                    .ToLowerInvariant();

                if (name == value ||
                    (value.Length >= 3 && name.StartsWith(value, StringComparison.Ordinal)))
                {
                    month = i;

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The window in local time, for the gump and the docs.
        /// </summary>
        public static string Describe(SpawnDefinition def)
        {
            if (!HasWindow(def))
                return "no window";

            DateTime start = def.ScheduleStart.ToLocalTime();
            DateTime end = def.ScheduleEnd.ToLocalTime();

            return start.ToString(InputFormat, CultureInfo.InvariantCulture) +
                   " to " +
                   end.ToString(InputFormat, CultureInfo.InvariantCulture) +
                   " (" + PeriodText(def) + ")";
        }

        /// <summary>
        /// A short state for the node panel, kept under about 25 characters
        /// so it fits beside the checkbox.
        /// </summary>
        public static string Status(SpawnDefinition def, DateTime utcNow)
        {
            if (!HasWindow(def))
                return "no window";

            DateTime start = def.ScheduleStart.ToLocalTime();
            DateTime end = def.ScheduleEnd.ToLocalTime();

            if (utcNow < def.ScheduleStart)
                return "opens " + start.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);

            if (utcNow < def.ScheduleEnd)
                return "until " + end.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);

            return "closed " + end.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
