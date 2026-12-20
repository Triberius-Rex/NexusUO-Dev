// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using Server.Crucible.Frameworks.Prototyping;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // Step rewards owed to participants who were offline when a reward step
    // fired.
    //
    // A reward step pays participants online at that moment. A participant who
    // is not online is written here with the item, amount and enough of the
    // run's identity to stop a restart from adding the same hold twice. The
    // event tick hands a held reward over when the player is next online, into
    // the backpack and then the bank box, and keeps it while neither has room.
    //
    public static class EventRewardHolds
    {
        //
        // A held reward that nobody claimed in this many days is removed at
        // startup and on the tick. A row with unconfirmed placed items waits
        // for the next world save instead, so a delivery is never expired
        // mid-confirmation.
        //
        public const int HoldDays = 30;

        public static string FilePath =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Events",
                "reward-holds.json");

        private static readonly List<HeldReward> _holds =
            new List<HeldReward>();

        public static bool HasHeld => _holds.Count > 0;

        public static bool Hold(
            string eventId,
            DateTime occurrenceStartUtc,
            string stepId,
            int stepIndex,
            EventParticipant participant,
            string item,
            int amount)
        {
            if (string.IsNullOrWhiteSpace(eventId) ||
                participant == null ||
                participant.Serial <= 0 ||
                string.IsNullOrWhiteSpace(item))
            {
                return false;
            }

            DateTime occurrence = NormalizeOccurrence(occurrenceStartUtc);

            foreach (HeldReward existing in _holds)
            {
                if (Matches(
                        existing,
                        eventId,
                        occurrence,
                        stepId,
                        stepIndex,
                        participant.Serial,
                        item))
                {
                    return false;
                }
            }

            _holds.Add(
                new HeldReward
                {
                    EventId = eventId.Trim(),
                    OccurrenceStartUtc = occurrence,
                    StepId = stepId ?? string.Empty,
                    StepIndex = stepIndex,
                    Serial = participant.Serial,
                    Name = participant.Name ?? string.Empty,
                    Item = item.Trim(),
                    Amount = Math.Max(1, amount),
                    HeldUtc = DateTime.UtcNow
                });

            Save();
            return true;
        }

        public static bool IsHeld(
            string eventId,
            DateTime occurrenceStartUtc,
            string stepId,
            int stepIndex,
            int serial,
            string item)
        {
            if (string.IsNullOrWhiteSpace(eventId) ||
                serial <= 0 ||
                string.IsNullOrWhiteSpace(item))
            {
                return false;
            }

            DateTime occurrence = NormalizeOccurrence(occurrenceStartUtc);

            foreach (HeldReward existing in _holds)
            {
                if (existing.Amount > 0 &&
                    Matches(
                        existing,
                        eventId,
                        occurrence,
                        stepId,
                        stepIndex,
                        serial,
                        item))
                {
                    return true;
                }
            }

            return false;
        }

        public static void DeliverPending()
        {
            ExpireOld(DateTime.UtcNow);

            var waiting = new List<int>();

            foreach (HeldReward hold in _holds)
            {
                //
                // A hold is handed over from PlayerMobile.OnLogin, once the
                // login packets are queued, so the player sees the message.
                // The tick only retries a hold that sign-in already tried and
                // told the player about (ToldUtc is set when the pack and bank
                // were full or only partly filled).
                //
                if (hold.Amount <= 0 || !hold.ToldUtc.HasValue)
                {
                    continue;
                }

                if (!waiting.Contains(hold.Serial))
                {
                    waiting.Add(hold.Serial);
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

        public static int Deliver(Mobile player, bool signIn = true)
        {
            if (player == null || player.Deleted || !player.Player)
            {
                return 0;
            }

            List<HeldReward> snapshot = Snapshot();
            var placedItems = new List<Item>();
            var messages = new List<(int Hue, string Text)>();
            var logs = new List<(string EventId, string Text, bool Success)>();
            bool changed = false;
            int totalDelivered = 0;

            for (int i = _holds.Count - 1; i >= 0; i--)
            {
                HeldReward hold = _holds[i];

                if (hold.Serial != player.Serial.Value ||
                    hold.Amount <= 0)
                {
                    continue;
                }

                int amountOwed = hold.Amount;
                int remaining = amountOwed;
                int delivered = 0;
                bool toBackpack = false;
                bool toBank = false;
                bool buildFailed = false;

                while (remaining > 0)
                {
                    if (!TryBuild(
                            hold.Item,
                            remaining,
                            out Item reward,
                            out int take,
                            out string error))
                    {
                        logs.Add(
                            (hold.EventId,
                             $"held reward '{hold.Item}' for {DisplayName(hold)} " +
                             $"could not be built ({error}) and was dropped",
                             false));

                        if (delivered == 0)
                        {
                            _holds.RemoveAt(i);
                            changed = true;
                        }
                        else
                        {
                            hold.Amount = remaining;
                            hold.ToldUtc = DateTime.UtcNow;
                            changed = true;
                        }

                        buildFailed = true;
                        break;
                    }

                    DropResult where = Place(player, reward);

                    if (where == DropResult.Held)
                    {
                        break;
                    }

                    if (where == DropResult.Bank)
                    {
                        toBank = true;
                    }
                    else
                    {
                        toBackpack = true;
                    }

                    placedItems.Add(reward);
                    RewardHoldLock.Lock(reward);
                    hold.Placed ??= new List<PlacedReward>();
                    hold.Placed.Add(
                        new PlacedReward
                        {
                            Serial = reward.Serial.Value,
                            Amount = take,
                            PlacedUtc = DateTime.UtcNow
                        });

                    delivered += take;
                    remaining -= take;
                }

                totalDelivered += delivered;

                if (buildFailed)
                {
                    continue;
                }

                if (delivered > 0)
                {
                    hold.Amount = remaining;
                    changed = true;
                }

                if (remaining <= 0)
                {
                    string whereText = toBackpack && toBank
                        ? "backpack and bank box"
                        : toBank
                            ? "bank box"
                            : "backpack";

                    messages.Add(
                        (0x35,
                         $"Your reward from '{EventName(hold.EventId)}' " +
                         $"({amountOwed} x " +
                         $"{EventCollection.DisplayName(hold.Item)}) is in your " +
                         $"{whereText}."));

                    logs.Add(
                        (hold.EventId,
                         $"held reward '{hold.Item}' ({amountOwed}) given to " +
                         $"{DisplayName(hold)}" +
                         (signIn ? " on sign-in" : string.Empty) +
                         (toBank ? ", went to the bank box" : string.Empty),
                         true));

                    continue;
                }

                if (delivered > 0)
                {
                    hold.ToldUtc = DateTime.UtcNow;
                    changed = true;

                    messages.Add(
                        (0x35,
                         $"Part of your reward from '{EventName(hold.EventId)}' " +
                         $"({delivered} x " +
                         $"{EventCollection.DisplayName(hold.Item)}) is in your " +
                         "backpack or bank box. The remaining " +
                         $"{remaining} is held until you make room."));
                }
                else if (!hold.ToldUtc.HasValue)
                {
                    hold.ToldUtc = DateTime.UtcNow;
                    changed = true;

                    messages.Add(
                        (0x22,
                         $"Your reward from '{EventName(hold.EventId)}' " +
                         $"({amountOwed} x " +
                         $"{EventCollection.DisplayName(hold.Item)}) is held " +
                         "until you make room in your backpack or bank box."));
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

                    _holds.Clear();
                    _holds.AddRange(snapshot);

                    Console.WriteLine(
                        "[Events] could not write reward delivery; the placed item(s) " +
                        "were removed and the reward stays pending.");

                    return 0;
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

            return totalDelivered;
        }

        //
        // Called from EventEngine after a successful world save. A placed item
        // is kept in the ledger as Placed until the save that contains it has
        // finished, so a crash before that save can put it back to pending.
        //
        public static void FinalizeSavedWorld()
        {
            if (_holds.Count == 0)
            {
                return;
            }

            bool hasMarkers = false;

            foreach (HeldReward hold in _holds)
            {
                if (hold.Placed != null && hold.Placed.Count > 0)
                {
                    hasMarkers = true;
                    break;
                }
            }

            if (!hasMarkers)
            {
                return;
            }

            List<HeldReward> snapshot = Snapshot();
            bool changed = false;

            for (int i = _holds.Count - 1; i >= 0; i--)
            {
                HeldReward hold = _holds[i];

                if (hold.Placed == null || hold.Placed.Count == 0)
                {
                    continue;
                }

                if (hold.Placed != null)
                {
                    foreach (PlacedReward placed in hold.Placed)
                    {
                        if (placed != null)
                        {
                            RewardHoldLock.Unlock(placed.Serial);
                        }
                    }
                }

                hold.Placed.Clear();
                hold.Placed = null;
                changed = true;

                if (hold.Amount <= 0)
                {
                    _holds.RemoveAt(i);
                }
            }

            if (!changed)
            {
                return;
            }

            if (!Save())
            {
                _holds.Clear();
                _holds.AddRange(snapshot);

                Console.WriteLine(
                    "[Events] could not finalize reward deliveries after the world " +
                    "save; they stay marked and will retry on the next save.");
            }
        }

        public static int ExpireOld(DateTime nowUtc)
        {
            if (_holds.Count == 0)
            {
                return 0;
            }

            DateTime cutoff = nowUtc - TimeSpan.FromDays(HoldDays);
            int expired = 0;

            for (int i = _holds.Count - 1; i >= 0; i--)
            {
                HeldReward hold = _holds[i];

                if (hold == null ||
                    hold.Amount <= 0 ||
                    (hold.Placed != null && hold.Placed.Count > 0) ||
                    hold.HeldUtc == default(DateTime) ||
                    hold.HeldUtc > cutoff)
                {
                    continue;
                }

                _holds.RemoveAt(i);
                expired++;

                EventEngine.LogNote(
                    hold.EventId,
                    $"held reward '{hold.Item}' ({hold.Amount}) for " +
                    $"{DisplayName(hold)} expired after {HoldDays} days",
                    false);
            }

            if (expired > 0 && !Save())
            {
                Console.WriteLine(
                    $"[Events] expired {expired} held reward(s) but could not save " +
                    "the hold file; they are removed from memory.");
            }

            return expired;
        }

        public static void Remove(string eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId))
            {
                return;
            }

            string id = eventId.Trim();

            int removed = _holds.RemoveAll(
                hold => string.Equals(
                    hold.EventId,
                    id,
                    StringComparison.OrdinalIgnoreCase));

            if (removed > 0)
            {
                Save();
            }
        }

        public static void Load()
        {
            _holds.Clear();

            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                HeldFile file =
                    JsonSerializer.Deserialize<HeldFile>(
                        File.ReadAllText(FilePath));

                if (file == null || file.Rewards == null)
                {
                    return;
                }

                bool changed = false;
                int rolledBack = 0;

                foreach (HeldReward hold in file.Rewards)
                {
                    if (hold == null ||
                        string.IsNullOrWhiteSpace(hold.EventId) ||
                        string.IsNullOrWhiteSpace(hold.Item) ||
                        hold.Serial <= 0)
                    {
                        continue;
                    }

                    hold.Placed ??= new List<PlacedReward>();

                    if (hold.Placed.Count > 0)
                    {
                        int restored = 0;

                        foreach (PlacedReward placed in hold.Placed)
                        {
                            if (placed == null || placed.Serial <= 0)
                            {
                                continue;
                            }

                            Item item = World.FindItem(placed.Serial);

                            if (item != null && !item.Deleted)
                            {
                                item.Delete();
                                rolledBack++;
                            }

                            RewardHoldLock.Unlock(placed.Serial);

                            restored += Math.Max(1, placed.Amount);
                        }

                        hold.Amount = Math.Max(0, hold.Amount) + restored;
                        hold.Placed.Clear();
                        hold.Placed = null;
                        changed = true;
                    }

                    hold.Amount = Math.Max(1, hold.Amount);
                    _holds.Add(hold);
                }

                if (rolledBack > 0)
                {
                    Console.WriteLine(
                        $"[Events] rolled back {rolledBack} unconfirmed reward item(s) " +
                        "from an interrupted delivery.");
                }

                if (changed && !Save())
                {
                    Console.WriteLine(
                        "[Events] could not save the rolled-back reward holds; they " +
                        "stay pending in memory.");
                }

                ExpireOld(DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not read held rewards: {ex.Message}");
            }
        }

        private static bool TryBuild(
            string definitionId,
            int amount,
            out Item item,
            out int take,
            out string error)
        {
            item = null;
            take = 0;
            error = string.Empty;

            if (!DefinitionSpawner.TryCreateDefinitionEntity(
                    definitionId,
                    out object entity,
                    out error))
            {
                if (string.IsNullOrWhiteSpace(error))
                {
                    error = "definition not found";
                }

                return false;
            }

            if (entity is not Item built)
            {
                if (entity is Mobile stray)
                {
                    stray.Delete();
                }

                error = "definition is not an item";
                return false;
            }

            take = built.Stackable ? Math.Max(1, amount) : 1;
            built.Amount = take;
            item = built;
            return true;
        }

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
        // Place a separate item instead of letting TryDropItem merge it into an
        // existing stack. The delivery marker needs the serial of the exact
        // item it placed, so a rollback or startup recovery can remove it.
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

        private static string EventName(string id)
        {
            EventDefinition definition = EventDefinitions.Load(id);

            return definition == null ||
                   string.IsNullOrWhiteSpace(definition.Name)
                ? id
                : definition.Name;
        }

        private static string DisplayName(HeldReward hold)
        {
            return string.IsNullOrWhiteSpace(hold.Name)
                ? "a departed participant"
                : hold.Name;
        }

        //
        // State stores the occurrence start to whole seconds. Normalize both
        // sides before compare and save so a step re-fired after a restart
        // finds the hold written by the first run.
        //
        private static DateTime NormalizeOccurrence(DateTime value)
        {
            long ticks = value.Ticks -
                         (value.Ticks % TimeSpan.TicksPerSecond);

            return new DateTime(ticks, value.Kind);
        }

        private static List<HeldReward> Snapshot()
        {
            var copy = new List<HeldReward>(_holds.Count);

            foreach (HeldReward hold in _holds)
            {
                if (hold != null)
                {
                    copy.Add(hold.Clone());
                }
            }

            return copy;
        }

        private static bool Matches(
            HeldReward existing,
            string eventId,
            DateTime occurrence,
            string stepId,
            int stepIndex,
            int serial,
            string item)
        {
            bool sameStep = !string.IsNullOrEmpty(existing.StepId)
                ? string.Equals(
                    existing.StepId,
                    stepId,
                    StringComparison.OrdinalIgnoreCase)
                : existing.StepIndex == stepIndex;

            return existing.Serial == serial &&
                   sameStep &&
                   NormalizeOccurrence(existing.OccurrenceStartUtc) == occurrence &&
                   string.Equals(
                       existing.EventId,
                       eventId,
                       StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(
                       existing.Item,
                       item,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static bool Save()
        {
            try
            {
                var file = new HeldFile();

                foreach (HeldReward hold in _holds)
                {
                    file.Rewards.Add(hold);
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
                    $"[Events] could not write held rewards: {ex.Message}");

                return false;
            }
        }

        private sealed class HeldFile
        {
            public List<HeldReward> Rewards { get; set; } =
                new List<HeldReward>();
        }

        private sealed class HeldReward
        {
            public string EventId { get; set; } = string.Empty;

            public DateTime OccurrenceStartUtc { get; set; }

            public string StepId { get; set; } = string.Empty;

            public int StepIndex { get; set; }

            public int Serial { get; set; }

            public string Name { get; set; } = string.Empty;

            public string Item { get; set; } = string.Empty;

            public int Amount { get; set; } = 1;

            public DateTime HeldUtc { get; set; }

            public DateTime? ToldUtc { get; set; }

            //
            // Items handed over from this row that the next successful world
            // save has not confirmed yet. Amount is still owed; each entry
            // here has already left Amount and is in the player's container.
            //
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<PlacedReward> Placed { get; set; }

            public HeldReward Clone()
            {
                var copy = new HeldReward
                {
                    EventId = EventId,
                    OccurrenceStartUtc = OccurrenceStartUtc,
                    StepId = StepId,
                    StepIndex = StepIndex,
                    Serial = Serial,
                    Name = Name,
                    Item = Item,
                    Amount = Amount,
                    HeldUtc = HeldUtc,
                    ToldUtc = ToldUtc
                };

                if (Placed != null)
                {
                    copy.Placed = new List<PlacedReward>();

                    foreach (PlacedReward placed in Placed)
                    {
                        if (placed != null)
                        {
                            copy.Placed.Add(
                                new PlacedReward
                                {
                                    Serial = placed.Serial,
                                    Amount = placed.Amount,
                                    PlacedUtc = placed.PlacedUtc
                                });
                        }
                    }
                }

                return copy;
            }
        }

        private sealed class PlacedReward
        {
            public int Serial { get; set; }

            public int Amount { get; set; } = 1;

            public DateTime PlacedUtc { get; set; }
        }

        private enum DropResult
        {
            Backpack,
            Bank,
            Held
        }
    }
}
