using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Events
{
    //
    // One character's standing in an event's collection.
    //
    // `Donated` is everything the character has ever handed in and never goes
    // down. `Balance` is what is left to spend. Ranking uses `Donated`, so
    // buying a prize does not push a donor down the list: the points were
    // given, and the gift is what the ranking is about.
    //
    public sealed class EventDonor
    {
        public int Serial { get; set; }

        public string Name { get; set; } = string.Empty;

        public int Donated { get; set; }

        public int Balance { get; set; }
    }

    //
    // How many points each character has handed in for each event, and how
    // many are left to spend.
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

        private static readonly Dictionary<string, Dictionary<int, Count>> _counts =
            new Dictionary<string, Dictionary<int, Count>>(
                StringComparer.OrdinalIgnoreCase);

        public static int Get(Mobile player, string eventId)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return 0;
            }

            if (!_counts.TryGetValue(eventId.Trim(), out Dictionary<int, Count> players))
            {
                return 0;
            }

            return players.TryGetValue(player.Serial.Value, out Count count)
                ? count.Balance
                : 0;
        }

        //
        // Adds a turn-in and returns the new balance, which is what the
        // collector says back to the player.
        //
        public static int Add(Mobile player, string eventId, int amount)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return 0;
            }

            string id = eventId.Trim();

            if (!_counts.TryGetValue(id, out Dictionary<int, Count> players))
            {
                players = new Dictionary<int, Count>();
                _counts[id] = players;
            }

            if (!players.TryGetValue(player.Serial.Value, out Count count))
            {
                count = new Count();
                players[player.Serial.Value] = count;
            }

            int paid = Math.Max(1, amount);

            count.Balance = Math.Max(0, count.Balance + paid);
            count.Donated = Math.Max(0, count.Donated + paid);
            count.Name = player.Name ?? string.Empty;

            Save();

            return count.Balance;
        }

        //
        // Takes the price of a reward off the balance. Returns false when
        // the player cannot pay, so a caller never hands out a reward it
        // could not charge for. The donated total is not touched: a prize
        // bought does not undo the gift.
        //
        public static bool Spend(Mobile player, string eventId, int amount)
        {
            if (player == null || string.IsNullOrWhiteSpace(eventId))
            {
                return false;
            }

            string id = eventId.Trim();

            if (!_counts.TryGetValue(id, out Dictionary<int, Count> players) ||
                !players.TryGetValue(player.Serial.Value, out Count count) ||
                count.Balance < amount)
            {
                return false;
            }

            count.Balance -= amount;

            Save();

            return true;
        }

        //
        // The donors of one event, biggest giver first, cut to `limit` rows.
        // A tie is broken by serial so two callers always read the same order.
        // The name comes from the last turn-in, because the ranking is read
        // after the run has ended and an offline character cannot be asked.
        //
        public static List<EventDonor> Ranking(string eventId, int limit)
        {
            var ranked = new List<EventDonor>();

            if (string.IsNullOrWhiteSpace(eventId) ||
                !_counts.TryGetValue(eventId.Trim(), out Dictionary<int, Count> players))
            {
                return ranked;
            }

            foreach (KeyValuePair<int, Count> pair in players)
            {
                if (pair.Value.Donated <= 0)
                {
                    continue;
                }

                ranked.Add(
                    new EventDonor
                    {
                        Serial = pair.Key,
                        Name = pair.Value.Name ?? string.Empty,
                        Donated = pair.Value.Donated,
                        Balance = pair.Value.Balance
                    });
            }

            ranked.Sort(
                delegate (EventDonor left, EventDonor right)
                {
                    int byPoints = right.Donated.CompareTo(left.Donated);

                    return byPoints != 0
                        ? byPoints
                        : left.Serial.CompareTo(right.Serial);
                });

            if (limit > 0 && ranked.Count > limit)
            {
                ranked.RemoveRange(limit, ranked.Count - limit);
            }

            return ranked;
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

                    var players = new Dictionary<int, Count>();

                    if (entry.Players != null)
                    {
                        foreach (CollectionPlayer player in entry.Players)
                        {
                            if (player == null ||
                                (player.TurnedIn <= 0 && player.Donated <= 0))
                            {
                                continue;
                            }

                            players[player.Serial] =
                                new Count
                                {
                                    Name = player.Name ?? string.Empty,
                                    Balance = Math.Max(0, player.TurnedIn),

                                    // A file written before the donated total
                                    // existed has only the balance, which was
                                    // the total before prizes could be bought.
                                    Donated = Math.Max(
                                        0,
                                        player.Donated > 0
                                            ? player.Donated
                                            : player.TurnedIn)
                                };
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

                foreach (KeyValuePair<string, Dictionary<int, Count>> pair in _counts)
                {
                    var entry = new CollectionEntry { Id = pair.Key };

                    foreach (KeyValuePair<int, Count> player in pair.Value)
                    {
                        entry.Players.Add(
                            new CollectionPlayer
                            {
                                Serial = player.Key,
                                Name = player.Value.Name ?? string.Empty,
                                TurnedIn = player.Value.Balance,
                                Donated = player.Value.Donated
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

        private sealed class Count
        {
            public string Name { get; set; } = string.Empty;

            public int Balance { get; set; }

            public int Donated { get; set; }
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

            public string Name { get; set; } = string.Empty;

            public int TurnedIn { get; set; }

            public int Donated { get; set; }
        }
    }
}
