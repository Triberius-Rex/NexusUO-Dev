using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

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
                bool sameStep = !string.IsNullOrEmpty(existing.StepId)
                    ? string.Equals(
                        existing.StepId,
                        stepId,
                        StringComparison.OrdinalIgnoreCase)
                    : existing.StepIndex == stepIndex;

                if (existing.Serial == participant.Serial &&
                    sameStep &&
                    NormalizeOccurrence(existing.OccurrenceStartUtc) == occurrence &&
                    string.Equals(
                        existing.EventId,
                        eventId,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        existing.Item,
                        item,
                        StringComparison.OrdinalIgnoreCase))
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

        public static void DeliverPending()
        {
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
                if (!hold.ToldUtc.HasValue)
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

        public static void Deliver(Mobile player)
        {
            if (player == null || player.Deleted || !player.Player)
            {
                return;
            }

            bool changed = false;

            for (int i = _holds.Count - 1; i >= 0; i--)
            {
                HeldReward hold = _holds[i];

                if (hold.Serial != player.Serial.Value)
                {
                    continue;
                }

                int remaining = Math.Max(1, hold.Amount);
                int delivered = 0;
                bool toBackpack = false;
                bool toBank = false;
                bool failed = false;

                while (remaining > 0)
                {
                    if (!TryBuild(
                            hold.Item,
                            remaining,
                            out Item reward,
                            out int take,
                            out string error))
                    {
                        EventEngine.LogNote(
                            hold.EventId,
                            $"held reward '{hold.Item}' for {DisplayName(hold)} " +
                            $"could not be built ({error}) and was dropped",
                            false);

                        _holds.RemoveAt(i);
                        changed = true;
                        failed = true;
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

                    delivered += take;
                    remaining -= take;
                }

                if (failed)
                {
                    continue;
                }

                if (remaining <= 0)
                {
                    _holds.RemoveAt(i);
                    changed = true;

                    string whereText = toBank && toBackpack
                        ? "backpack and bank box"
                        : toBank
                            ? "bank box"
                            : "backpack";

                    player.SendMessage(
                        0x35,
                        $"Your reward from '{EventName(hold.EventId)}' " +
                        $"({hold.Amount} x " +
                        $"{EventCollection.DisplayName(hold.Item)}) is in your " +
                        $"{whereText}.");

                    EventEngine.LogNote(
                        hold.EventId,
                        $"held reward '{hold.Item}' ({hold.Amount}) given to " +
                        $"{DisplayName(hold)} on sign-in" +
                        (toBank ? ", went to the bank box" : string.Empty),
                        true);

                    continue;
                }

                if (delivered > 0)
                {
                    hold.Amount = remaining;
                    hold.ToldUtc = DateTime.UtcNow;
                    changed = true;

                    player.SendMessage(
                        0x35,
                        $"Part of your reward from '{EventName(hold.EventId)}' " +
                        $"({delivered} x " +
                        $"{EventCollection.DisplayName(hold.Item)}) is in your " +
                        "backpack or bank box. The remaining " +
                        $"{remaining} is held until you make room.");
                }
                else if (!hold.ToldUtc.HasValue)
                {
                    hold.ToldUtc = DateTime.UtcNow;
                    changed = true;

                    player.SendMessage(
                        0x22,
                        $"Your reward from '{EventName(hold.EventId)}' " +
                        $"({hold.Amount} x " +
                        $"{EventCollection.DisplayName(hold.Item)}) is held " +
                        "until you make room in your backpack or bank box.");
                }
            }

            if (changed)
            {
                Save();
            }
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

                foreach (HeldReward hold in file.Rewards)
                {
                    if (hold == null ||
                        string.IsNullOrWhiteSpace(hold.EventId) ||
                        string.IsNullOrWhiteSpace(hold.Item) ||
                        hold.Serial <= 0)
                    {
                        continue;
                    }

                    hold.Amount = Math.Max(1, hold.Amount);
                    _holds.Add(hold);
                }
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

            if (pack != null && pack.TryDropItem(player, item, false))
            {
                return DropResult.Backpack;
            }

            BankBox bank = player.BankBox;

            if (bank != null && bank.TryDropItem(player, item, false))
            {
                return DropResult.Bank;
            }

            item.Delete();
            return DropResult.Held;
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

        private static void Save()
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
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not write held rewards: {ex.Message}");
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
        }

        private enum DropResult
        {
            Backpack,
            Bank,
            Held
        }
    }
}
