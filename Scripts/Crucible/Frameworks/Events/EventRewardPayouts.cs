// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Events
{
    //
    // Who has already been paid by a repeating event's reward step.
    //
    // A repeating document runs the same timeline again every period. A row
    // records one event, step, serial and the occurrence that paid it. A
    // later occurrence counts these rows against the event's reward repeat
    // limit: 1 skips after the first payout, a higher number allows that many
    // occurrences, and 0 skips nothing. A re-run of the same occurrence
    // (crash before the run save) still finds the existing hold and delivers
    // it once.
    //
    public static class EventRewardPayouts
    {
        public static string FilePath =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Events",
                "reward-paid.json");

        private static readonly List<Payout> _paid =
            new List<Payout>();

        public static int PaidBefore(
            string eventId,
            string stepId,
            int serial,
            DateTime occurrenceStartUtc)
        {
            if (string.IsNullOrWhiteSpace(eventId) || serial <= 0)
            {
                return 0;
            }

            string id = eventId.Trim();
            DateTime occurrence = NormalizeOccurrence(occurrenceStartUtc);
            int paidCount = 0;

            foreach (Payout paid in _paid)
            {
                if (paid == null ||
                    paid.Serial != serial ||
                    !string.Equals(
                        paid.EventId,
                        id,
                        StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(
                        paid.StepId ?? string.Empty,
                        stepId ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (NormalizeOccurrence(paid.OccurrenceStartUtc) < occurrence)
                {
                    paidCount++;
                }
            }

            return paidCount;
        }

        public static bool MarkPaid(
            string eventId,
            string stepId,
            int serial,
            string name,
            DateTime occurrenceStartUtc)
        {
            if (string.IsNullOrWhiteSpace(eventId) || serial <= 0)
            {
                return false;
            }

            string id = eventId.Trim();
            string step = stepId ?? string.Empty;
            DateTime occurrence = NormalizeOccurrence(occurrenceStartUtc);

            foreach (Payout paid in _paid)
            {
                if (paid != null &&
                    paid.Serial == serial &&
                    string.Equals(
                        paid.EventId,
                        id,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        paid.StepId ?? string.Empty,
                        step,
                        StringComparison.OrdinalIgnoreCase) &&
                    NormalizeOccurrence(paid.OccurrenceStartUtc) == occurrence)
                {
                    return true;
                }
            }

            _paid.Add(
                new Payout
                {
                    EventId = id,
                    StepId = step,
                    Serial = serial,
                    Name = name ?? string.Empty,
                    OccurrenceStartUtc = occurrence,
                    PaidUtc = DateTime.UtcNow
                });

            return Save();
        }

        public static void Remove(string eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId))
            {
                return;
            }

            string id = eventId.Trim();

            int removed = _paid.RemoveAll(
                paid => paid != null &&
                        string.Equals(
                            paid.EventId,
                            id,
                            StringComparison.OrdinalIgnoreCase));

            if (removed > 0)
            {
                Save();
            }
        }

        public static void Load()
        {
            _paid.Clear();

            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                PaidFile file =
                    JsonSerializer.Deserialize<PaidFile>(
                        File.ReadAllText(FilePath));

                if (file == null || file.Payouts == null)
                {
                    return;
                }

                foreach (Payout paid in file.Payouts)
                {
                    if (paid == null ||
                        string.IsNullOrWhiteSpace(paid.EventId) ||
                        string.IsNullOrWhiteSpace(paid.StepId) ||
                        paid.Serial <= 0)
                    {
                        continue;
                    }

                    _paid.Add(paid);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not read reward payouts: {ex.Message}");
            }
        }

        private static DateTime NormalizeOccurrence(DateTime value)
        {
            long ticks = value.Ticks -
                         (value.Ticks % TimeSpan.TicksPerSecond);

            return new DateTime(ticks, value.Kind);
        }

        private static bool Save()
        {
            try
            {
                var file = new PaidFile();

                foreach (Payout paid in _paid)
                {
                    if (paid != null)
                    {
                        file.Payouts.Add(paid);
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));

                string temporary = FilePath + ".tmp";

                File.WriteAllText(
                    temporary,
                    JsonSerializer.Serialize(
                        file,
                        new JsonSerializerOptions { WriteIndented = true }));

                File.Move(temporary, FilePath, true);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not write reward payouts: {ex.Message}");

                return false;
            }
        }

        private sealed class PaidFile
        {
            public List<Payout> Payouts { get; set; } =
                new List<Payout>();
        }

        private sealed class Payout
        {
            public string EventId { get; set; } = string.Empty;

            public string StepId { get; set; } = string.Empty;

            public int Serial { get; set; }

            public string Name { get; set; } = string.Empty;

            public DateTime OccurrenceStartUtc { get; set; }

            public DateTime PaidUtc { get; set; }
        }
    }
}
