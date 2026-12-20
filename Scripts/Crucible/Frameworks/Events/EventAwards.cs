// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // The prizes a donation event owes its biggest donors.
    //
    // Points buy prizes at the collector during the run. These are the other
    // half: when the run ends, the characters who gave the most, counting
    // everything they handed in and not what is left after a purchase, are
    // paid once each, first place first.
    //
    // A winner is often offline at the end of a run, and an item cannot be
    // posted to a character who is not there. So the award is written to
    // Saves/Events/awards.json and handed over on the winner's next sign-in.
    // Handing over means the backpack first, then the bank box, and a hold
    // only while both are full.
    //
    // The file holds every run an event has paid, not just the last one. A
    // record per event with a single run was wrong: a second payout replaced
    // the first, and a prize still held for an offline winner went with it.
    // Each run carries its occurrence start, which is what stops a restart
    // from paying the same run twice.
    //
    public static class EventAwards
    {
        // How many paid runs one event keeps, once its awards are handed over.
        private const int MaxRuns = 20;

        public static string FilePath =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Events",
                "awards.json");

        private static readonly Dictionary<string, AwardRecord> _records =
            new Dictionary<string, AwardRecord>(StringComparer.OrdinalIgnoreCase);

        //
        // Called when a run ends, never when one is replaced: an operator
        // restarting a run has not finished it, so nothing is paid.
        //
        public static bool PayOut(EventDefinition definition, DateTime occurrence)
        {
            if (definition == null || definition.Collection == null)
            {
                return true;
            }

            EventCollection collection = definition.Collection;

            var prizes = new List<string>();

            foreach (string item in collection.TopPrizeOptions)
            {
                if (prizes.Count >= EventCollection.MaxTopPrizes)
                {
                    break;
                }

                prizes.Add(item);
            }

            if (prizes.Count == 0)
            {
                return true;
            }

            //
            // State stores the occurrence start to whole seconds, so the
            // duplicate check and the stored run use the same precision. A
            // manual start has fractional seconds; comparing them directly
            // would pay the same run again after a restart.
            //
            DateTime normalized = NormalizeOccurrence(occurrence);

            bool createdRecord =
                !_records.TryGetValue(definition.Id, out AwardRecord record);

            if (createdRecord)
            {
                record = new AwardRecord { Id = definition.Id };
                _records[definition.Id] = record;
            }

            //
            // A run that is already in the record has been paid. A restart
            // picking up a state file, or a stop after the clock expired, ends
            // the same run again and must pay nothing.
            //
            foreach (AwardRun paidRun in record.Runs)
            {
                if (NormalizeOccurrence(paidRun.OccurrenceStartUtc) == normalized)
                {
                    return true;
                }
            }

            var run = new AwardRun
            {
                OccurrenceStartUtc = normalized,
                PaidUtc = DateTime.UtcNow
            };

            //
            // The run joins the record before it is filled, so the file keeps
            // it even if no donor is left to pay. If the first write fails the
            // record is restored to what is on disk and the caller retries the
            // payout from the state file's pending flag.
            //
            List<AwardRun> before = new List<AwardRun>(record.Runs);
            record.Runs.Add(run);
            Prune(record);

            List<EventDonor> ranking =
                EventCollectionState.Ranking(definition.Id, prizes.Count);

            if (ranking.Count == 0)
            {
                if (!Save())
                {
                    Restore(record, before, createdRecord, definition.Id);
                    return false;
                }

                EventEngine.LogNote(
                    definition.Id,
                    "run ended with no donations, so no top prize was paid",
                    true);

                return true;
            }

            var pending = new List<PendingAward>();

            for (int i = 0; i < ranking.Count && i < prizes.Count; i++)
            {
                EventDonor donor = ranking[i];
                string itemName = prizes[i];
                int rank = i + 1;
                string rankLabel = Ordinal(rank);
                string name = string.IsNullOrWhiteSpace(donor.Name)
                    ? "a departed donor"
                    : donor.Name;

                if (!EventCollection.TryCreateItem(
                        itemName,
                        out Item prize,
                        out string error))
                {
                    EventEngine.LogNote(
                        definition.Id,
                        $"{rankLabel} prize '{itemName}' {error}",
                        false);

                    continue;
                }

                var award = new Award
                {
                    Serial = donor.Serial,
                    Name = name,
                    Rank = rank,
                    Points = donor.Donated,
                    Item = itemName
                };

                run.Awards.Add(award);
                pending.Add(new PendingAward { Award = award, Item = prize });
            }

            //
            // Write the run and every unpaid award first. Placing a prize after
            // that records its serial in the award row and saves again; the row
            // is finalized only after a successful world save.
            //
            if (!Save())
            {
                foreach (PendingAward entry in pending)
                {
                    entry.Item.Delete();
                }

                Restore(record, before, createdRecord, definition.Id);
                return false;
            }

            var placedPrizes = new List<Item>();
            var messages = new List<(Mobile Player, int Hue, string Text)>();
            var logs = new List<(string EventId, string Text, bool Success)>();
            bool changed = false;

            foreach (PendingAward entry in pending)
            {
                Award award = entry.Award;
                Item prize = entry.Item;
                string rankLabel = Ordinal(award.Rank);
                Mobile mobile = World.FindMobile(award.Serial);
                bool online =
                    mobile != null &&
                    !mobile.Deleted &&
                    mobile.NetState != null;
                DropResult where = DropResult.Held;

                if (online)
                {
                    where = Place(mobile, prize);
                }
                else
                {
                    prize.Delete();
                }

                if (online && where != DropResult.Held)
                {
                    award.PlacedSerial = prize.Serial.Value;
                    award.PlacedUtc = DateTime.UtcNow;
                    placedPrizes.Add(prize);
                    RewardHoldLock.Lock(prize);
                    changed = true;

                    messages.Add(
                        (mobile,
                         0x35,
                         $"You gave the most to '{definition.Name}'. " +
                         $"As {rankLabel} donor ({award.Points} points) you " +
                         $"receive {EventCollection.DisplayName(award.Item)}." +
                         BankSuffix(where)));

                    logs.Add(
                        (definition.Id,
                         $"{rankLabel} prize '{award.Item}' given to " +
                         $"{award.Name} ({award.Points} pts)" + BankNote(where),
                         true));
                }
                else
                {
                    award.HeldUtc = DateTime.UtcNow;
                    changed = true;

                    if (online)
                    {
                        messages.Add(
                            (mobile,
                             0x22,
                             $"Your {rankLabel}-place prize for " +
                             $"'{definition.Name}' is held until you make " +
                             "room: your backpack and your bank box are both " +
                             "full."));
                    }

                    logs.Add(
                        (definition.Id,
                         $"{rankLabel} prize '{award.Item}' held for " +
                         $"{award.Name} ({award.Points} pts) until the next " +
                         "sign-in",
                         true));
                }
            }

            if (changed && !Save())
            {
                foreach (Item prize in placedPrizes)
                {
                    if (prize != null)
                    {
                        RewardHoldLock.Unlock(prize);
                    }

                    if (prize != null && !prize.Deleted)
                    {
                        prize.Delete();
                    }
                }

                foreach (PendingAward entry in pending)
                {
                    entry.Award.PlacedSerial = 0;
                    entry.Award.PlacedUtc = null;
                    entry.Award.HeldUtc = null;
                }

                Console.WriteLine(
                    "[Events] could not write prize placement; the placed item(s) " +
                    "were removed and the awards stay pending.");

                return true;
            }

            foreach (var message in messages)
            {
                message.Player.SendMessage(message.Hue, message.Text);
            }

            foreach (var log in logs)
            {
                EventEngine.LogNote(log.EventId, log.Text, log.Success);
            }

            return true;
        }

        private static void Restore(
            AwardRecord record,
            List<AwardRun> runs,
            bool createdRecord,
            string id)
        {
            record.Runs.Clear();
            record.Runs.AddRange(runs);

            if (createdRecord && record.Runs.Count == 0)
            {
                _records.Remove(id);
            }
        }

        //
        // State stores the occurrence start to whole seconds, so compare and
        // store the same precision the hold ledger uses.
        //
        private static DateTime NormalizeOccurrence(DateTime value)
        {
            long ticks = value.Ticks -
                         (value.Ticks % TimeSpan.TicksPerSecond);

            return new DateTime(ticks, value.Kind);
        }

        //
        // Hands over whatever is held for this character, across every run of
        // every event. Safe to call again: a given award is never given twice.
        //
        public static void Deliver(Mobile player)
        {
            if (player == null || player.Deleted)
            {
                return;
            }

            bool changed = false;
            var placedItems = new List<Item>();
            var messages = new List<(int Hue, string Text)>();
            var logs = new List<(string EventId, string Text, bool Success)>();
            var restores =
                new List<(Award Award, int PlacedSerial, DateTime? PlacedUtc, DateTime? GivenUtc, DateTime? HeldUtc)>();

            foreach (KeyValuePair<string, AwardRecord> pair in _records)
            {
                foreach (AwardRun run in pair.Value.Runs)
                {
                    foreach (Award award in run.Awards)
                    {
                        if (award.Serial != player.Serial.Value ||
                            award.GivenUtc.HasValue ||
                            award.PlacedSerial > 0)
                        {
                            continue;
                        }

                        restores.Add(
                            (award,
                             award.PlacedSerial,
                             award.PlacedUtc,
                             award.GivenUtc,
                             award.HeldUtc));

                        if (!EventCollection.TryCreateItem(
                                award.Item,
                                out Item prize,
                                out string error))
                        {
                            // A name that does not build will not build next
                            // time either. It is logged once and closed out, so
                            // the player is not nagged by a broken document.
                            award.GivenUtc = DateTime.UtcNow;
                            changed = true;

                            logs.Add(
                                (pair.Key,
                                 $"held prize '{award.Item}' for {award.Name} " +
                                 $"{error} and was dropped",
                                 false));

                            continue;
                        }

                        DropResult where = Place(player, prize);

                        if (where == DropResult.Held)
                        {
                            if (!award.HeldUtc.HasValue)
                            {
                                award.HeldUtc = DateTime.UtcNow;
                                changed = true;
                            }

                            messages.Add(
                                (0x22,
                                 "Your event prize is still held: your " +
                                 "backpack and bank box are both full. Make " +
                                 "room and sign in again."));

                            continue;
                        }

                        award.PlacedSerial = prize.Serial.Value;
                        award.PlacedUtc = DateTime.UtcNow;
                        placedItems.Add(prize);
                        RewardHoldLock.Lock(prize);
                        changed = true;

                        messages.Add(
                            (0x35,
                             $"Your {Ordinal(award.Rank)}-place prize from " +
                             $"'{EventName(pair.Key)}' is in your " +
                             (where == DropResult.Bank
                                 ? "bank box."
                                 : "backpack.")));

                        logs.Add(
                            (pair.Key,
                             $"held {Ordinal(award.Rank)} prize '{award.Item}' " +
                             $"given to {award.Name} on sign-in" +
                             BankNote(where),
                             true));
                    }
                }
            }

            if (changed)
            {
                if (!Save())
                {
                    foreach (Item item in placedItems)
                    {
                        if (item != null)
                        {
                            RewardHoldLock.Unlock(item);
                        }

                        if (item != null && !item.Deleted)
                        {
                            item.Delete();
                        }
                    }

                    foreach (var restore in restores)
                    {
                        restore.Award.PlacedSerial = restore.PlacedSerial;
                        restore.Award.PlacedUtc = restore.PlacedUtc;
                        restore.Award.GivenUtc = restore.GivenUtc;
                        restore.Award.HeldUtc = restore.HeldUtc;
                    }

                    Console.WriteLine(
                        "[Events] could not write prize delivery; the placed item(s) " +
                        "were removed and the awards stay pending.");

                    return;
                }
            }

            foreach (var message in messages)
            {
                player.SendMessage(message.Hue, message.Text);
            }

            foreach (var log in logs)
            {
                EventEngine.LogNote(log.EventId, log.Text, log.Success);
            }
        }

        //
        // Called from EventEngine after a successful world save. PlacedSerial
        // marks a prize handed over by the last delivery; it becomes final
        // only after the world file that contains the prize is on disk.
        //
        public static void FinalizeSavedWorld()
        {
            var marked =
                new List<(Award Award, int PlacedSerial, DateTime? PlacedUtc, DateTime? GivenUtc)>();

            foreach (KeyValuePair<string, AwardRecord> pair in _records)
            {
                foreach (AwardRun run in pair.Value.Runs)
                {
                    foreach (Award award in run.Awards)
                    {
                        if (award.PlacedSerial > 0)
                        {
                            marked.Add(
                                (award,
                                 award.PlacedSerial,
                                 award.PlacedUtc,
                                 award.GivenUtc));
                        }
                    }
                }
            }

            if (marked.Count == 0)
            {
                return;
            }

            foreach (var mark in marked)
            {
                RewardHoldLock.Unlock(mark.PlacedSerial);
                mark.Award.GivenUtc = mark.PlacedUtc ?? DateTime.UtcNow;
                mark.Award.PlacedSerial = 0;
                mark.Award.PlacedUtc = null;
            }

            if (Save())
            {
                return;
            }

            foreach (var mark in marked)
            {
                mark.Award.GivenUtc = mark.GivenUtc;
                mark.Award.PlacedSerial = mark.PlacedSerial;
                mark.Award.PlacedUtc = mark.PlacedUtc;
            }

            Console.WriteLine(
                "[Events] could not finalize prize deliveries after the world " +
                "save; they stay marked and will retry on the next save.");
        }

        //
        // Every award the file holds, oldest run first, for a read-only view:
        // the agent bridge answers /api/agent/awards from this. Nothing here
        // changes the record.
        //
        public static List<AwardSnapshot> Snapshot()
        {
            var list = new List<AwardSnapshot>();

            foreach (KeyValuePair<string, AwardRecord> pair in _records)
            {
                foreach (AwardRun run in pair.Value.Runs)
                {
                    foreach (Award award in run.Awards)
                    {
                        list.Add(
                            new AwardSnapshot
                            {
                                EventId = pair.Key,
                                OccurrenceStartUtc = run.OccurrenceStartUtc,
                                Rank = award.Rank,
                                Name = award.Name,
                                Serial = award.Serial,
                                Points = award.Points,
                                Item = award.Item,
                                GivenUtc = award.GivenUtc,
                                HeldUtc = award.HeldUtc
                            });
                    }
                }
            }

            return list;
        }

        public sealed class AwardSnapshot
        {
            public string EventId { get; set; } = string.Empty;

            public DateTime OccurrenceStartUtc { get; set; }

            public int Rank { get; set; }

            public string Name { get; set; } = string.Empty;

            public int Serial { get; set; }

            public int Points { get; set; }

            public string Item { get; set; } = string.Empty;

            public DateTime? GivenUtc { get; set; }

            public DateTime? HeldUtc { get; set; }
        }

        //
        // A deleted document has no awards left to pay, so its record goes
        // with it.
        //
        public static void Remove(string eventId)
        {
            if (!string.IsNullOrWhiteSpace(eventId) &&
                _records.Remove(eventId.Trim()))
            {
                Save();
            }
        }

        //
        // True while any prize waits for a winner. The tick reads this before
        // it walks the file, so a quiet shard pays nothing for the feature.
        //
        public static bool HasHeld
        {
            get
            {
                foreach (KeyValuePair<string, AwardRecord> pair in _records)
                {
                    foreach (AwardRun run in pair.Value.Runs)
                    {
                        foreach (Award award in run.Awards)
                        {
                            if (!award.GivenUtc.HasValue && award.PlacedSerial <= 0)
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
        }

        //
        // Hands over held prizes to every winner who is online now. Called from
        // the event tick, so a prize held for an offline winner arrives on their
        // next sign-in without a login hook.
        //
        public static void DeliverPending()
        {
            var waiting = new List<int>();

            foreach (KeyValuePair<string, AwardRecord> pair in _records)
            {
                foreach (AwardRun run in pair.Value.Runs)
                {
                    foreach (Award award in run.Awards)
                    {
                        if (!award.GivenUtc.HasValue &&
                            award.PlacedSerial <= 0 &&
                            !waiting.Contains(award.Serial))
                        {
                            waiting.Add(award.Serial);
                        }
                    }
                }
            }

            foreach (int serial in waiting)
            {
                Mobile player = World.FindMobile(serial);

                if (player != null && !player.Deleted && player.NetState != null)
                {
                    Deliver(player);
                }
            }
        }

        public static void Load()
        {
            _records.Clear();

            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                AwardFile file =
                    JsonSerializer.Deserialize<AwardFile>(
                        File.ReadAllText(FilePath));

                if (file == null || file.Events == null)
                {
                    Console.WriteLine(
                        "[Events] held prizes: the file has no event list, so " +
                        "nothing was restored.");

                    return;
                }

                int runs = 0;

                foreach (AwardRecord entry in file.Events)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Id))
                    {
                        continue;
                    }

                    // The first version of this file held one run at the top
                    // level of each event. A file written then still loads: its
                    // flat fields become the one run the event has.
                    if ((entry.Runs == null || entry.Runs.Count == 0) &&
                        entry.Awards != null &&
                        entry.Awards.Count > 0)
                    {
                        entry.Runs = new List<AwardRun>
                        {
                            new AwardRun
                            {
                                OccurrenceStartUtc =
                                    entry.OccurrenceStartUtc ?? DateTime.MinValue,
                                PaidUtc = entry.PaidUtc ?? DateTime.MinValue,
                                Awards = entry.Awards
                            }
                        };
                    }

                    entry.Awards = null;
                    entry.Runs ??= new List<AwardRun>();

                    _records[entry.Id] = entry;
                    runs += entry.Runs.Count;
                }

                bool changed = false;
                int rolledBack = 0;

                foreach (KeyValuePair<string, AwardRecord> pair in _records)
                {
                    foreach (AwardRun run in pair.Value.Runs)
                    {
                        foreach (Award award in run.Awards)
                        {
                            if (award.PlacedSerial <= 0)
                            {
                                continue;
                            }

                            Item item = World.FindItem(award.PlacedSerial);

                            if (item != null && !item.Deleted)
                            {
                                item.Delete();
                                rolledBack++;
                            }

                            RewardHoldLock.Unlock(award.PlacedSerial);
                            award.PlacedSerial = 0;
                            award.PlacedUtc = null;
                            changed = true;
                        }
                    }
                }

                if (rolledBack > 0)
                {
                    Console.WriteLine(
                        $"[Events] rolled back {rolledBack} unconfirmed prize item(s) " +
                        "from an interrupted delivery.");
                }

                if (changed && !Save())
                {
                    Console.WriteLine(
                        "[Events] could not save the rolled-back prize markers; " +
                        "the awards stay pending in memory.");
                }

                //
                // One line at boot, so a restart that lost held prizes is
                // visible in the console instead of only in the file.
                //
                Console.WriteLine(
                    $"[Events] held prizes: {_records.Count} event(s), " +
                    $"{runs} run(s) restored from Saves/Events/awards.json.");
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not read held prizes: {ex.Message}");
            }
        }

        //
        // Keeps the file small without ever dropping a prize that is still
        // waiting for someone. Given runs go first, oldest first.
        //
        private static void Prune(AwardRecord record)
        {
            while (record.Runs.Count > MaxRuns)
            {
                int oldest = -1;

                for (int i = 0; i < record.Runs.Count; i++)
                {
                    AwardRun candidate = record.Runs[i];

                    if (candidate.Awards != null &&
                        candidate.Awards.Exists(award => !award.GivenUtc.HasValue))
                    {
                        continue;
                    }

                    if (oldest < 0 ||
                        candidate.OccurrenceStartUtc <
                        record.Runs[oldest].OccurrenceStartUtc)
                    {
                        oldest = i;
                    }
                }

                if (oldest < 0)
                {
                    return;
                }

                record.Runs.RemoveAt(oldest);
            }
        }

        private static string EventName(string id)
        {
            EventDefinition definition = EventDefinitions.Load(id);

            return definition == null || string.IsNullOrWhiteSpace(definition.Name)
                ? id
                : definition.Name;
        }

        private static string Ordinal(int rank)
        {
            switch (rank)
            {
                case 1: return "1st";
                case 2: return "2nd";
                case 3: return "3rd";
                default: return rank + "th";
            }
        }

        //
        // Puts the item in the backpack, or in the bank box when the backpack
        // is full. A character with no room in either keeps the award held
        // instead: the item is built again on sign-in, so this copy is thrown
        // away rather than left on the ground for someone else to take.
        //
        private static DropResult Place(Mobile player, Item item)
        {
            Container pack = player.Backpack;

            if (pack != null && TryPut(pack, player, item))
            {
                return DropResult.Backpack;
            }

            BankBox bank = player.BankBox;

            if (bank != null && TryPut(bank, player, item))
            {
                return DropResult.Bank;
            }

            item.Delete();

            return DropResult.Held;
        }

        //
        // The marker stores the serial of the exact item placed. TryDropItem
        // would merge a stackable prize into an older stack and delete the new
        // serial, so a prize is always placed as its own item.
        //
        private static bool TryPut(Container container, Mobile player, Item item)
        {
            if (!container.CheckHold(player, item, false))
            {
                return false;
            }

            container.DropItem(item);
            return true;
        }

        private static string BankSuffix(DropResult where)
        {
            return where == DropResult.Bank
                ? " Your backpack was full, so it is in your bank box."
                : string.Empty;
        }

        private static string BankNote(DropResult where)
        {
            return where == DropResult.Bank
                ? ", backpack full so it went to the bank box"
                : string.Empty;
        }

        private enum DropResult
        {
            Backpack,
            Bank,
            Held
        }

        private static bool Save()
        {
            try
            {
                var file = new AwardFile();

                foreach (KeyValuePair<string, AwardRecord> pair in _records)
                {
                    file.Events.Add(pair.Value);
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
                    $"[Events] could not write held prizes: {ex.Message}");

                return false;
            }
        }

        private sealed class PendingAward
        {
            public Award Award { get; set; }

            public Item Item { get; set; }
        }

        private sealed class AwardFile
        {
            public List<AwardRecord> Events { get; set; } =
                new List<AwardRecord>();
        }

        private sealed class AwardRecord
        {
            public string Id { get; set; } = string.Empty;

            public List<AwardRun> Runs { get; set; } = new List<AwardRun>();

            // Read-only legacy fields: the first file shape had one run here,
            // and Load turns that shape into a run. A null one is not written,
            // so a record saved now holds its runs and nothing else.
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public DateTime? OccurrenceStartUtc { get; set; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public DateTime? PaidUtc { get; set; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<Award> Awards { get; set; }
        }

        private sealed class AwardRun
        {
            public DateTime OccurrenceStartUtc { get; set; }

            public DateTime PaidUtc { get; set; }

            public List<Award> Awards { get; set; } = new List<Award>();
        }

        private sealed class Award
        {
            public int Serial { get; set; }

            public string Name { get; set; } = string.Empty;

            public int Rank { get; set; }

            public int Points { get; set; }

            public string Item { get; set; } = string.Empty;

            public DateTime? GivenUtc { get; set; }

            public DateTime? HeldUtc { get; set; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public int PlacedSerial { get; set; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public DateTime? PlacedUtc { get; set; }
        }
    }
}
