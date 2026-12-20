// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Globalization;
using Server;
using Server.Gumps;
using Server.Network;

namespace Server.Engines.JsonSpawner
{
    /// <summary>
    /// The window editor behind the Scheduled box on the node panel: a
    /// start and an end in the operator's local time, how the window
    /// repeats (hours, days, weeks, months or years), and an optional date
    /// rule such as "the 3rd Tuesday of every month". See
    /// Documentation/Engineering/spawn-engine.md.
    /// </summary>
    public class JsonSpawnerScheduleGump : Gump
    {
        private readonly Mobile _from;
        private readonly string _id;
        private readonly SpawnDefinition _def;

        private const int StartEntry = 1;
        private const int EndEntry = 2;
        private const int RepeatSwitch = 3;
        private const int PeriodEntry = 4;
        private const int OkayButton = 5;
        private const int CancelButton = 6;
        private const int OffButton = 7;
        private const int RuleOrdinalEntry = 8;
        private const int RuleWeekdayEntry = 9;
        private const int RuleMonthEntry = 10;

        private const int UnitHourRadio = 20;
        private const int UnitDayRadio = 21;
        private const int UnitWeekRadio = 22;
        private const int UnitMonthRadio = 23;
        private const int UnitYearRadio = 24;

        public JsonSpawnerScheduleGump(Mobile from, string id, SpawnDefinition def)
            : base(140, 140)
        {
            _from = from;
            _id = id;
            _def = def;

            Closable = true;
            Dragable = true;
            Resizable = false;

            BuildLayout();
        }

        private void BuildLayout()
        {
            AddPage(0);

            AddBackground(0, 0, 580, 444, 5054);

            AddLabel(20, 20, 1152, "Scheduled Spawn");
            AddLabel(20, 40, 1152, $"Node: {_id}");

            // The window the node holds now, or a two hour window at the
            // next full hour, so the form opens with something usable in
            // it instead of two empty boxes.
            DateTime start = SpawnSchedule.HasWindow(_def)
                ? _def.ScheduleStart.ToLocalTime()
                : NextFullHour();

            DateTime end = SpawnSchedule.HasWindow(_def)
                ? _def.ScheduleEnd.ToLocalTime()
                : start.AddHours(2.0);

            AddLabel(20, 75, 1152, "Start (local, yyyy-MM-dd HH:mm):");
            AddImageTiled(330, 75, 190, 20, 0x24B2);
            AddTextEntry(
                332,
                77,
                186,
                16,
                0,
                StartEntry,
                start.ToString(SpawnSchedule.InputFormat, CultureInfo.InvariantCulture));

            AddLabel(20, 105, 1152, "End (local, yyyy-MM-dd HH:mm):");
            AddImageTiled(330, 105, 190, 20, 0x24B2);
            AddTextEntry(
                332,
                107,
                186,
                16,
                0,
                EndEntry,
                end.ToString(SpawnSchedule.InputFormat, CultureInfo.InvariantCulture));

            AddCheck(20, 138, 9721, 9723, _def.ScheduleRepeat, RepeatSwitch);
            AddLabel(48, 138, 1152, "Repeat this window");

            string unit = SpawnSchedule.UnitText(_def);

            AddLabel(20, 170, 1152, "Every");
            AddImageTiled(70, 170, 70, 20, 0x24B2);
            AddTextEntry(
                72,
                172,
                66,
                16,
                0,
                PeriodEntry,
                PeriodValue(unit));

            AddRadio(160, 170, 9721, 9724, unit == SpawnSchedule.UnitHour, UnitHourRadio);
            AddLabel(184, 170, 1152, "hour(s)");

            AddRadio(270, 170, 9721, 9724, unit == SpawnSchedule.UnitDay, UnitDayRadio);
            AddLabel(294, 170, 1152, "day(s)");

            AddRadio(370, 170, 9721, 9724, unit == SpawnSchedule.UnitWeek, UnitWeekRadio);
            AddLabel(394, 170, 1152, "week(s)");

            AddRadio(160, 194, 9721, 9724, unit == SpawnSchedule.UnitMonth, UnitMonthRadio);
            AddLabel(184, 194, 1152, "month(s)");

            AddRadio(270, 194, 9721, 9724, unit == SpawnSchedule.UnitYear, UnitYearRadio);
            AddLabel(294, 194, 1152, "year(s)");

            // The date rule. Text entries rather than a grid of radios:
            // five ordinals times eight weekdays times thirteen months is
            // too many buttons for one gump, and names read better.
            AddLabel(20, 226, 1152, "Date rule (optional, needs Repeat; the Every box is ignored beside one):");

            AddLabel(20, 250, 1152, "Rule:");
            AddImageTiled(62, 250, 45, 20, 0x24B2);
            AddTextEntry(
                64,
                252,
                41,
                16,
                0,
                RuleOrdinalEntry,
                _def.ScheduleRuleOrdinal > 0
                    ? _def.ScheduleRuleOrdinal.ToString(CultureInfo.InvariantCulture)
                    : String.Empty);

            AddLabel(120, 250, 1152, "weekday of");
            AddImageTiled(198, 250, 110, 20, 0x24B2);
            AddTextEntry(
                200,
                252,
                106,
                16,
                0,
                RuleWeekdayEntry,
                _def.ScheduleRuleWeekday ?? String.Empty);

            AddLabel(320, 250, 1152, "month");
            AddImageTiled(372, 250, 110, 20, 0x24B2);
            AddTextEntry(
                374,
                252,
                106,
                16,
                0,
                RuleMonthEntry,
                MonthValue(_def.ScheduleRuleMonth));

            AddLabel(20, 278, 53, "Leave the rule empty for a plain period. Weekday: mon to sun, or weekend.");
            AddLabel(20, 294, 53, "Month: a name, or empty for every month.");
            AddLabel(20, 310, 53, "Example: 3 / tuesday / (empty) = the 3rd Tuesday of every month.");
            AddLabel(20, 326, 53, "Example: 2 / weekend / november = the 2nd Saturday of November.");
            AddLabel(20, 340, 53, "The window above runs first; after it the rule picks each window.");

            AddLabel(20, 360, 53, "A one-off node deletes itself, its creatures and its marker when it ends.");
            AddLabel(20, 374, 53, "A repeating node clears its creatures and waits for the next window.");

            AddButton(20, 404, 4005, 4007, OkayButton, GumpButtonType.Reply, 0);
            AddLabel(60, 404, 1152, "Save Window");

            AddButton(200, 404, 4005, 4007, CancelButton, GumpButtonType.Reply, 0);
            AddLabel(240, 404, 1152, "Cancel");

            AddButton(340, 404, 4017, 4019, OffButton, GumpButtonType.Reply, 0);
            AddLabel(380, 404, 33, "Turn Off");
        }

        // The period box shows hours on an hours window and a count of
        // units on a calendar one, so it opens on the number that applies.
        private string PeriodValue(string unit)
        {
            //
            // A rule sets the gap itself, so the box opens empty rather
            // than showing a period that is not in force.
            //
            if (_def.ScheduleRuleOrdinal > 0)
                return String.Empty;

            if (unit == SpawnSchedule.UnitHour)
                return SpawnSchedule.PeriodHours(_def).ToString("0.##", CultureInfo.InvariantCulture);

            return SpawnSchedule.RepeatCount(_def).ToString(CultureInfo.InvariantCulture);
        }

        private static string MonthValue(int month)
        {
            if (month < 1 || month > 12)
                return String.Empty;

            return CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
        }

        private static DateTime NextFullHour()
        {
            DateTime now = DateTime.Now;
            DateTime next = now.Date.AddHours(now.Hour + 1);

            return next;
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            int bid = info.ButtonID;

            if (bid == 0 || bid == CancelButton)
            {
                _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def));
                return;
            }

            if (bid == OffButton)
            {
                Clear();
                _from.SendMessage("Schedule removed: the node fills all the time.");
                _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def));
                return;
            }

            if (bid != OkayButton)
                return;

            if (!SpawnSchedule.TryParse(info.GetTextEntry(StartEntry)?.Text, out DateTime start))
            {
                Fail($"Start must be a date and time like {DateTime.Now.ToString(SpawnSchedule.InputFormat, CultureInfo.InvariantCulture)}.");
                return;
            }

            if (!SpawnSchedule.TryParse(info.GetTextEntry(EndEntry)?.Text, out DateTime end))
            {
                Fail($"End must be a date and time like {DateTime.Now.ToString(SpawnSchedule.InputFormat, CultureInfo.InvariantCulture)}.");
                return;
            }

            if (end <= start)
            {
                Fail("The end must be after the start.");
                return;
            }

            bool repeat = info.IsSwitched(RepeatSwitch);

            string unit = UnitFromRadios(info);

            double hours = 0.0;
            int count = 0;

            //
            // Read the rule first: a rule sets the gap itself, so the
            // period beside it is neither required nor kept.
            //
            string ordinalText = (info.GetTextEntry(RuleOrdinalEntry)?.Text ?? String.Empty).Trim();

            if (repeat && ordinalText.Length == 0)
            {
                string periodText = info.GetTextEntry(PeriodEntry)?.Text;

                //
                // The Every box opens empty on a node that holds a rule,
                // so clearing the rule meets an empty box. Name the fix
                // instead of quoting a number rule the operator cannot see.
                //
                if (String.IsNullOrWhiteSpace(periodText))
                {
                    Fail("A repeating window needs a period: type a number in Every. A rule needs no period.");
                    return;
                }

                if (unit == SpawnSchedule.UnitHour)
                {
                    if (!double.TryParse(
                            periodText,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out hours) ||
                        hours <= 0.0)
                    {
                        Fail("The period must be a number of hours above 0.");
                        return;
                    }
                }
                else if (!Int32.TryParse(
                             (periodText ?? String.Empty).Trim(),
                             NumberStyles.Integer,
                             CultureInfo.InvariantCulture,
                             out count) ||
                         count < 1)
                {
                    Fail($"The period must be a whole number of {unit}s, 1 or more.");
                    return;
                }
            }

            int ordinal = 0;
            string weekday = String.Empty;
            int month = 0;

            if (ordinalText.Length > 0)
            {
                if (!SpawnSchedule.TryParseOrdinal(ordinalText, out ordinal))
                {
                    Fail("The rule ordinal must be 1 to 5, such as 3 or 3rd.");
                    return;
                }

                if (!SpawnSchedule.TryParseWeekday(
                        info.GetTextEntry(RuleWeekdayEntry)?.Text,
                        out DayOfWeek day))
                {
                    Fail("The rule needs a weekday: mon to sun, or weekend.");
                    return;
                }

                if (!SpawnSchedule.TryParseMonth(
                        info.GetTextEntry(RuleMonthEntry)?.Text,
                        out month))
                {
                    Fail("The rule month must be a month name, or empty for every month.");
                    return;
                }

                weekday = info.GetTextEntry(RuleWeekdayEntry)?.Text?.Trim() ?? String.Empty;

                if (weekday.ToLowerInvariant().StartsWith("weekend", StringComparison.Ordinal))
                    weekday = "weekend";

                // A rule only means something to a node that comes back,
                // so the switch follows the rule instead of rejecting it.
                if (!repeat)
                {
                    repeat = true;
                    _from.SendMessage("Repeat switched on: a date rule needs a repeating window.");
                }

            }

            _def.Scheduled = true;
            _def.ScheduleStart = start;
            _def.ScheduleEnd = end;
            _def.ScheduleRepeat = repeat;
            //
            // A rule decides every window after this one, so the period
            // is not saved beside it: two answers to the same question
            // is how a file starts to disagree with itself.
            //
            bool periodInUse = repeat && ordinal == 0;

            _def.ScheduleRepeatUnit = periodInUse ? unit : null;
            _def.ScheduleRepeatCount =
                periodInUse && unit != SpawnSchedule.UnitHour ? count : 0;
            _def.ScheduleRepeatHours =
                periodInUse && unit == SpawnSchedule.UnitHour ? hours : 0.0;
            _def.ScheduleRuleOrdinal = repeat ? ordinal : 0;
            _def.ScheduleRuleWeekday = repeat && ordinal > 0 ? weekday : null;
            _def.ScheduleRuleMonth = repeat ? month : 0;

            JsonSpawnerEngine.UpdateSpawnDefinition(_id, _def);

            // A window that is open now fills at once; one in the future
            // is picked up by the ScheduleWatcher when it opens.
            JsonSpawnerEngine.ReconcileNode(_id);

            JsonSpawnerEngine.ForceSaveDatabase();

            //
            // A number typed beside a rule is thrown away, so say so
            // instead of letting the operator think it applied.
            //
            string ignoredPeriod = ordinal > 0 &&
                                   !String.IsNullOrWhiteSpace(info.GetTextEntry(PeriodEntry)?.Text)
                ? " The date rule sets the gap, so the Every box was ignored."
                : String.Empty;

            _from.SendMessage($"Schedule set: {SpawnSchedule.Describe(_def)}.{ignoredPeriod}");

            _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def));
        }

        private static string UnitFromRadios(RelayInfo info)
        {
            if (info.IsSwitched(UnitDayRadio))
                return SpawnSchedule.UnitDay;

            if (info.IsSwitched(UnitWeekRadio))
                return SpawnSchedule.UnitWeek;

            if (info.IsSwitched(UnitMonthRadio))
                return SpawnSchedule.UnitMonth;

            if (info.IsSwitched(UnitYearRadio))
                return SpawnSchedule.UnitYear;

            return SpawnSchedule.UnitHour;
        }

        private void Fail(string message)
        {
            _from.SendMessage(message);
            _from.SendGump(new JsonSpawnerScheduleGump(_from, _id, _def));
        }

        private void Clear()
        {
            _def.Scheduled = false;
            _def.ScheduleStart = DateTime.MinValue;
            _def.ScheduleEnd = DateTime.MinValue;
            _def.ScheduleRepeat = false;
            _def.ScheduleRepeatHours = 0.0;
            _def.ScheduleRepeatUnit = null;
            _def.ScheduleRepeatCount = 0;
            _def.ScheduleRuleOrdinal = 0;
            _def.ScheduleRuleWeekday = null;
            _def.ScheduleRuleMonth = 0;

            JsonSpawnerEngine.UpdateSpawnDefinition(_id, _def);
            JsonSpawnerEngine.ForceSaveDatabase();
        }
    }
}
