// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

using Server;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // One remembered quest outcome.
    //
    // Completed distinguishes "this character has finished the quest" (which
    // DoneOnce cares about) from "this character may not take it again until
    // RestartTime". RestartTime is DateTime.MaxValue for a permanent lock.
    //
    public sealed class QuestStateRecord
    {
        public bool Completed;
        public DateTime RestartTime = DateTime.MinValue;
    }

    //
    // Restart and done-once history for prototype quests.
    //
    // The stock engine keys this on quest type, which is exactly what a
    // data-driven quest cannot provide: every document shares the type
    // PrototypeQuest, so PlayerMobile.DoneQuests would record that type once
    // and lock out every other prototype quest on the character. Widening
    // DoneQuests would mean a PlayerMobile save-version bump and a change to
    // every quest that reads it.
    //
    // This keeps the history in its own versioned file, keyed by player
    // serial and definition id:
    //   Saves/Quests/PrototypeQuests.bin
    //
    // It holds only records that mean something - a completion or a live
    // lockout. Expired lockouts are pruned on save and on CanOffer.
    //
    public static class PrototypeQuestState
    {
        public static string FilePath =
            Path.Combine("Saves/Quests", "PrototypeQuests.bin");

        private static Dictionary<int, Dictionary<string, QuestStateRecord>>
            _state;

        private static Dictionary<int, Dictionary<string, QuestStateRecord>>
            State
        {
            get
            {
                if (_state == null)
                {
                    _state =
                        new Dictionary<int,
                            Dictionary<string, QuestStateRecord>>();
                }

                return _state;
            }
        }

        public static void Configure()
        {
            _state =
                new Dictionary<int,
                    Dictionary<string, QuestStateRecord>>();

            EventSink.WorldSave += OnWorldSave;
            EventSink.WorldLoad += OnWorldLoad;
        }

        public static bool CanOffer(
            PlayerMobile player,
            QuestDefinition definition,
            out DateTime restartTime)
        {
            restartTime = DateTime.MinValue;

            if (player == null || definition == null)
            {
                return false;
            }

            if (!TryGet(player, definition.Id, out QuestStateRecord record))
            {
                return true;
            }

            if (record.RestartTime > DateTime.UtcNow)
            {
                //
                // A permanent lock is written by a document that said -1
                // ("never again") or by a doneOnce completion. It does not
                // outlive the rule that wrote it: once the document allows a
                // repeat, the stale DateTime.MaxValue is dropped and the step
                // can be offered again. Completed is kept, so a later link's
                // Requires still sees this step as finished.
                //
                bool permanent = record.RestartTime == DateTime.MaxValue;

                if (!permanent ||
                    definition.DoneOnce ||
                    definition.RestartDelaySeconds < 0)
                {
                    restartTime = record.RestartTime;
                    return false;
                }

                record.RestartTime = DateTime.MinValue;
            }

            if (record.Completed && definition.DoneOnce)
            {
                restartTime = DateTime.MaxValue;
                return false;
            }

            if (!record.Completed)
            {
                Remove(player, definition.Id);
            }
            else
            {
                record.RestartTime = DateTime.MinValue;
            }

            return true;
        }

        //
        // Called from PrototypeQuest.RemoveQuest.
        //
        // completed=true: the quest was finished, so DoneOnce is satisfied
        // and a positive RestartDelay starts now.
        // completed=false: the player quit. Only a quest whose document says
        // -1 ("cannot be taken again") leaves anything behind.
        //
        // -1 arrives here as TimeSpan.MaxValue, and no date exists past
        // DateTime.MaxValue, so a delay that large is written as a permanent
        // lock rather than added to the clock: UtcNow + TimeSpan.MaxValue
        // throws ArgumentOutOfRangeException.
        //
        public static void MarkFinished(
            PlayerMobile player,
            string definitionId,
            TimeSpan restartDelay,
            bool doneOnce,
            bool completed)
        {
            if (player == null || string.IsNullOrWhiteSpace(definitionId))
            {
                return;
            }

            QuestStateRecord record = GetOrCreate(player, definitionId);

            record.Completed = record.Completed || completed;

            if ((completed && doneOnce) || restartDelay == TimeSpan.MaxValue)
            {
                record.RestartTime = DateTime.MaxValue;
            }
            else if (completed && restartDelay > TimeSpan.Zero)
            {
                record.RestartTime = RestartAt(restartDelay);
            }
            else
            {
                record.RestartTime = DateTime.MinValue;
            }

            if (!record.Completed && record.RestartTime == DateTime.MinValue)
            {
                Remove(player, definitionId);
            }
        }

        //
        // A restart delay is authored as whole seconds, so every value that
        // fits an int lands on a valid date. The clamp is here for the one
        // delay that does not: nothing may be added past DateTime.MaxValue.
        //
        private static DateTime RestartAt(TimeSpan delay)
        {
            long now = DateTime.UtcNow.Ticks;

            return delay.Ticks > DateTime.MaxValue.Ticks - now
                ? DateTime.MaxValue
                : new DateTime(now + delay.Ticks, DateTimeKind.Utc);
        }

        //
        // True when the character has finished this document at least once,
        // whatever the restart delay says now. Chains gate on this, so a
        // repeatable step still counts as done for the step that follows it.
        //
        public static bool IsCompleted(PlayerMobile player, string definitionId)
        {
            return TryGet(player, definitionId, out QuestStateRecord record) &&
                   record.Completed;
        }

        public static bool MeetsRequirements(
            PlayerMobile player,
            QuestDefinition definition)
        {
            if (player == null || definition == null)
            {
                return false;
            }

            for (int i = 0; i < definition.Requires.Count; i++)
            {
                if (!IsCompleted(player, definition.Requires[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public static List<KeyValuePair<string, QuestStateRecord>> Snapshot(
            PlayerMobile player)
        {
            var snapshot =
                new List<KeyValuePair<string, QuestStateRecord>>();

            if (player == null ||
                !State.TryGetValue(
                    player.Serial.Value,
                    out Dictionary<string, QuestStateRecord> records))
            {
                return snapshot;
            }

            foreach (KeyValuePair<string, QuestStateRecord> record in records)
            {
                snapshot.Add(
                    new KeyValuePair<string, QuestStateRecord>(
                        record.Key,
                        new QuestStateRecord
                        {
                            Completed = record.Value.Completed,
                            RestartTime = record.Value.RestartTime
                        }));
            }

            snapshot.Sort(
                (a, b) => string.Compare(
                    a.Key,
                    b.Key,
                    StringComparison.OrdinalIgnoreCase));

            return snapshot;
        }

        public static void Clear(PlayerMobile player, string definitionId)
        {
            if (player == null || string.IsNullOrWhiteSpace(definitionId))
            {
                return;
            }

            Remove(player, definitionId.Trim());
        }

        public static void ClearAll(PlayerMobile player)
        {
            if (player != null)
            {
                State.Remove(player.Serial.Value);
            }
        }

        private static void OnWorldSave(WorldSaveEventArgs e)
        {
            Prune();

            Persistence.Serialize(
                FilePath,
                writer =>
                {
                    writer.Write(0); // version

                    Dictionary<int, Dictionary<string, QuestStateRecord>>
                        players = State;

                    writer.Write(players.Count);

                    foreach (KeyValuePair<int,
                                 Dictionary<string, QuestStateRecord>> player
                             in players)
                    {
                        writer.Write(player.Key);

                        Dictionary<string, QuestStateRecord> records =
                            player.Value;

                        writer.Write(records.Count);

                        foreach (KeyValuePair<string, QuestStateRecord>
                                     record in records)
                        {
                            writer.Write(record.Key);
                            writer.Write(record.Value.Completed);
                            writer.Write(record.Value.RestartTime);
                        }
                    }
                });
        }

        private static void OnWorldLoad()
        {
            _state =
                new Dictionary<int,
                    Dictionary<string, QuestStateRecord>>();

            Persistence.Deserialize(
                FilePath,
                reader =>
                {
                    reader.ReadInt(); // version

                    int players = reader.ReadInt();

                    for (int i = 0; i < players; i++)
                    {
                        int serial = reader.ReadInt();
                        int count = reader.ReadInt();

                        var records =
                            new Dictionary<string, QuestStateRecord>(
                                StringComparer.OrdinalIgnoreCase);

                        for (int j = 0; j < count; j++)
                        {
                            string id = reader.ReadString();
                            bool completed = reader.ReadBool();
                            DateTime restartTime = reader.ReadDateTime();

                            if (!string.IsNullOrWhiteSpace(id))
                            {
                                records[id] = new QuestStateRecord
                                {
                                    Completed = completed,
                                    RestartTime = restartTime
                                };
                            }
                        }

                        if (records.Count > 0)
                        {
                            _state[serial] = records;
                        }
                    }
                });
        }

        private static void Prune()
        {
            Dictionary<int, Dictionary<string, QuestStateRecord>> players =
                State;

            var emptyPlayers = new List<int>();

            foreach (KeyValuePair<int,
                         Dictionary<string, QuestStateRecord>> player
                     in players)
            {
                var expired = new List<string>();

                foreach (KeyValuePair<string, QuestStateRecord> record
                         in player.Value)
                {
                    if (!record.Value.Completed &&
                        record.Value.RestartTime <= DateTime.UtcNow)
                    {
                        expired.Add(record.Key);
                    }
                }

                for (int i = 0; i < expired.Count; i++)
                {
                    player.Value.Remove(expired[i]);
                }

                if (player.Value.Count == 0)
                {
                    emptyPlayers.Add(player.Key);
                }
            }

            for (int i = 0; i < emptyPlayers.Count; i++)
            {
                players.Remove(emptyPlayers[i]);
            }
        }

        private static bool TryGet(
            PlayerMobile player,
            string definitionId,
            out QuestStateRecord record)
        {
            record = null;

            if (player == null || string.IsNullOrWhiteSpace(definitionId))
            {
                return false;
            }

            return State.TryGetValue(
                       player.Serial.Value,
                       out Dictionary<string, QuestStateRecord> records) &&
                   records.TryGetValue(definitionId, out record);
        }

        private static QuestStateRecord GetOrCreate(
            PlayerMobile player,
            string definitionId)
        {
            Dictionary<int, Dictionary<string, QuestStateRecord>> players =
                State;

            if (!players.TryGetValue(
                    player.Serial.Value,
                    out Dictionary<string, QuestStateRecord> records))
            {
                records =
                    new Dictionary<string, QuestStateRecord>(
                        StringComparer.OrdinalIgnoreCase);

                players[player.Serial.Value] = records;
            }

            if (!records.TryGetValue(
                    definitionId,
                    out QuestStateRecord record))
            {
                record = new QuestStateRecord();
                records[definitionId] = record;
            }

            return record;
        }

        private static void Remove(PlayerMobile player, string definitionId)
        {
            if (player == null)
            {
                return;
            }

            if (State.TryGetValue(
                    player.Serial.Value,
                    out Dictionary<string, QuestStateRecord> records))
            {
                records.Remove(definitionId);

                if (records.Count == 0)
                {
                    State.Remove(player.Serial.Value);
                }
            }
        }
    }
}
