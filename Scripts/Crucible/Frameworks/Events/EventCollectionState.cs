using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Events
{
    //
    // How many tokens each character has handed in for each event.
    //
    // JSON in Saves/Events/ for the same reason the run state is JSON: it
    // is one small file an operator can read during a live event, and it
    // is disposable content state rather than player history. It has to
    // outlive a restart inside a run, because the counter is the only
    // thing standing between a token and a reward.
    //
    public static class EventCollectionState
    {
        public static string FilePath =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Events",
                "collections.json");

        private static readonly Dictionary<string, Dictionary<int, int>> _counts =
            new Dictionary<string, Dictionary<int, int>>(
                StringComparer.OrdinalIgnoreCase);

        public static int Get(Mobile player, string eventId)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return 0;
            }

            if (!_counts.TryGetValue(eventId.Trim(), out Dictionary<int, int> players))
            {
                return 0;
            }

            return players.TryGetValue(player.Serial.Value, out int count)
                ? count
                : 0;
        }

        //
        // Adds one turn-in and returns the new total, which is what the
        // collector says back to the player.
        //
        public static int Add(Mobile player, string eventId, int amount)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return 0;
            }

            string id = eventId.Trim();

            if (!_counts.TryGetValue(id, out Dictionary<int, int> players))
            {
                players = new Dictionary<int, int>();
                _counts[id] = players;
            }

            players.TryGetValue(player.Serial.Value, out int current);

            int total = Math.Max(0, current + Math.Max(1, amount));

            players[player.Serial.Value] = total;

            Save();

            return total;
        }

        //
        // Takes the price of a reward off the counter. Returns false when
        // the player cannot pay, so a caller never hands out a reward it
        // could not charge for.
        //
        public static bool Spend(Mobile player, string eventId, int amount)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return false;
            }

            string id = eventId.Trim();

            if (!_counts.TryGetValue(id, out Dictionary<int, int> players) ||
                !players.TryGetValue(player.Serial.Value, out int current) ||
                current < amount)
            {
                return false;
            }

            players[player.Serial.Value] = current - amount;

            Save();

            return true;
        }

        //
        // A deleted document has no season left to pay out, so its counts
        // are dropped with it rather than kept for a file nobody reads.
        //
        public static void Remove(string eventId)
        {
            if (!string.IsNullOrWhiteSpace(eventId) &&
                _counts.Remove(eventId.Trim()))
            {
                Save();
            }
        }

        public static void Load()
        {
            _counts.Clear();

            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                CollectionFile file =
                    JsonSerializer.Deserialize<CollectionFile>(
                        File.ReadAllText(FilePath));

                if (file == null || file.Events == null)
                {
                    return;
                }

                foreach (CollectionEntry entry in file.Events)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Id))
                    {
                        continue;
                    }

                    // A count whose document is gone is a closed season.
                    if (EventDefinitions.Load(entry.Id) == null)
                    {
                        continue;
                    }

                    var players = new Dictionary<int, int>();

                    if (entry.Players != null)
                    {
                        foreach (CollectionPlayer player in entry.Players)
                        {
                            if (player != null && player.TurnedIn > 0)
                            {
                                players[player.Serial] = player.TurnedIn;
                            }
                        }
                    }

                    _counts[entry.Id] = players;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] could not read collection counts: {ex.Message}");
            }
        }

        private static void Save()
        {
            try
            {
                var file = new CollectionFile();

                foreach (KeyValuePair<string, Dictionary<int, int>> pair in _counts)
                {
                    var entry = new CollectionEntry { Id = pair.Key };

                    foreach (KeyValuePair<int, int> player in pair.Value)
                    {
                        entry.Players.Add(
                            new CollectionPlayer
                            {
                                Serial = player.Key,
                                TurnedIn = player.Value
                            });
                    }

                    file.Events.Add(entry);
                }

                System.IO.Directory.CreateDirectory(
                    Path.GetDirectoryName(FilePath));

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
                    $"[Events] could not write collection counts: {ex.Message}");
            }
        }

        private sealed class CollectionFile
        {
            public List<CollectionEntry> Events { get; set; } =
                new List<CollectionEntry>();
        }

        private sealed class CollectionEntry
        {
            public string Id { get; set; } = string.Empty;

            public List<CollectionPlayer> Players { get; set; } =
                new List<CollectionPlayer>();
        }

        private sealed class CollectionPlayer
        {
            public int Serial { get; set; }

            public int TurnedIn { get; set; }
        }
    }
}
