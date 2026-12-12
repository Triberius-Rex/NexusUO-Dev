using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.JsonSpawner;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // Runs the timeline in an event document.
    //
    // The schedule is derived from wall-clock time, not from a chain of
    // timers: an occurrence is [StartUtc + k*period, start + duration),
    // and every due step whose index has not fired is executed on the next
    // tick. That makes a restart safe — nothing depends on a timer having
    // survived — and it makes the editor's "start now" the same code path
    // with an occurrence start of DateTime.UtcNow.
    //
    // Fired indexes are persisted in Saves/Events/state.json, so a restart
    // inside a run does not re-announce what already happened. When the
    // server was down for most of a run, steps that are already more than
    // GraceMinutes stale are marked fired without executing: a catch-up
    // pass should recover the run, not replay an hour of messages.
    //
    public static class EventEngine
    {
        private const int GraceMinutes = 5;
        private const int MaxLogEntries = 200;
        private const int PruneAfterHours = 24;

        private static readonly Dictionary<string, EventRuntime> _runtime =
            new Dictionary<string, EventRuntime>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<EventLogEntry> _log =
            new List<EventLogEntry>();

        private static readonly object _logLock = new object();

        private static Timer _timer;

        public static string StatePath =>
            Path.Combine(Core.BaseDirectory, "Saves", "Events", "state.json");

        public static int LoadedCount => EventDefinitions.All().Count;

        [CallPriority(1500)]
        public static void Initialize()
        {
            LoadState();
            EventCollectionState.Load();
            EventAwards.Load();

            // Kills are the only objective signal the shard pushes rather
            // than one this system polls; arrivals are checked on the tick.
            EventSink.MobileDeath += OnMobileDeath;

            _timer = new TickTimer();
            _timer.Start();

            Console.WriteLine(
                $"[Events] {LoadedCount} event document(s) loaded from " +
                "Encyclopedia/events/.");

            foreach (KeyValuePair<string, EventRuntime> pair in _runtime)
            {
                if (!pair.Value.Finished)
                {
                    Console.WriteLine(
                        $"[Events] Resuming '{pair.Key}' from " +
                        $"{pair.Value.OccurrenceStartUtc:u} " +
                        $"({pair.Value.Fired.Count} step(s) already fired).");
                }
            }
        }

        //
        // ============================================================
        //  PUBLIC SURFACE
        // ============================================================
        //

        public static bool TryStart(string id, out string error)
        {
            return TryStart(id, false, out error);
        }

        //
        // The activation gate.
        //
        // Publish validation proves a document was coherent when it was saved.
        // It cannot prove the world is still coherent now: a definition can be
        // deleted, a region renamed, a class removed by a rebuild, and the
        // document stays valid on disk while being unable to run. Without this
        // the failure surfaced as a console line once the season was live.
        //
        // So the same validator runs again here. Errors refuse the start; notes
        // stay advisory, which is the split the save path already uses. force is
        // the operator override, and a forced start is recorded in the log so it
        // is never mistaken for a clean one.
        //
        public static bool TryStart(string id, bool force, out string error)
        {
            error = null;

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null)
            {
                error = $"No event named '{id}' in Encyclopedia/events/.";
                return false;
            }

            List<string> errors = EventDefinitions.Errors(definition);

            if (!force && errors.Count > 0)
            {
                error =
                    $"'{definition.Id}' has {errors.Count} validation error(s) " +
                    $"and was not started: {errors[0]} " +
                    $"(see [Events status {definition.Id}, or force it).";

                return false;
            }

            DateTime now = DateTime.UtcNow;

            //
            // Starting over replaces the run, so whatever the previous run
            // placed has to go first: its serials live in the runtime that
            // is about to be dropped.
            //
            if (_runtime.TryGetValue(definition.Id, out EventRuntime previous) &&
                !previous.Finished)
            {
                int cleaned = RemovePlaced(previous);

                if (cleaned > 0)
                {
                    Note(
                        definition.Id,
                        $"restart removed {cleaned} gate placement(s)",
                        true);
                }
            }

            _runtime[definition.Id] = new EventRuntime
            {
                OccurrenceStartUtc = now,
                Manual = true,
                Finished = false,
                Primed = false
            };

            if (force && errors.Count > 0)
            {
                Note(
                    definition.Id,
                    $"manual start forced past {errors.Count} validation " +
                    $"error(s): {errors[0]}",
                    false);
            }

            Note(definition.Id, "manual start", true);

            Evaluate(definition, now, true, now);
            SaveState();

            return true;
        }

        public static bool TryStop(string id, out string error)
        {
            error = null;

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null)
            {
                error = $"No event named '{id}' in Encyclopedia/events/.";
                return false;
            }

            if (!_runtime.TryGetValue(definition.Id, out EventRuntime runtime) ||
                runtime.Finished)
            {
                error = $"'{definition.Id}' is not running.";
                return false;
            }

            foreach (string node in ActivatedNodes(definition, runtime))
            {
                int removed = JsonSpawnerEngine.DespawnNode(node);

                Note(definition.Id, $"stop cleared '{node}': {removed} removed", true);
            }

            int placed = RemovePlaced(runtime);

            if (placed > 0)
            {
                Note(definition.Id, $"stop removed {placed} gate placement(s)", true);
            }

            runtime.Finished = true;
            runtime.Outcome = "stopped";

            Note(definition.Id, "stopped", true);

            //
            // A stop is a run ending, so the top donors are paid here too.
            // The awards file remembers the run, so the scheduled end that
            // follows cannot pay it a second time.
            //
            EventAwards.PayOut(definition, runtime.OccurrenceStartUtc);

            SaveState();

            return true;
        }

        //
        // True while a run object exists and has not finished. The delete
        // path asks this: a deleted document is cleaned up by Prune, but
        // an operator should stop a live run rather than discover it gone.
        //
        public static bool IsRunning(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            return _runtime.TryGetValue(
                       id.Trim(),
                       out EventRuntime runtime) &&
                   !runtime.Finished;
        }

        public static EventStatus Describe(EventDefinition definition)
        {
            DateTime now = DateTime.UtcNow;

            var status = new EventStatus
            {
                Id = definition.Id,
                Name = definition.Name,
                Enabled = definition.Enabled,
                Manual = definition.IsManual,
                StepCount = definition.Steps.Count,
                StartUtc = Format(definition.StartUtc),
                DurationMinutes = definition.DurationMinutes,
                RepeatMinutes = definition.RepeatMinutes
            };

            _runtime.TryGetValue(definition.Id, out EventRuntime runtime);

            if (runtime != null)
            {
                status.StepsFired = runtime.Fired.Count;
                status.Outcome = runtime.Outcome ?? string.Empty;
                status.OccurrenceStartUtc = Format(runtime.OccurrenceStartUtc);
                status.EndsUtc = Format(
                    runtime.OccurrenceStartUtc +
                    TimeSpan.FromMinutes(definition.DurationMinutes));
                status.Manual = runtime.Manual || definition.IsManual;

                EnsureProgress(definition, runtime);

                for (int i = 0; i < definition.Objectives.Count; i++)
                {
                    EventObjective objective = definition.Objectives[i];
                    int progress = i < runtime.Progress.Count
                        ? runtime.Progress[i]
                        : 0;

                    status.Objectives.Add(
                        new EventObjectiveStatus
                        {
                            Name = objective.Describe(),
                            Progress = Math.Min(progress, objective.Amount),
                            Amount = objective.Amount,
                            Complete = progress >= objective.Amount
                        });
                }
            }

            if (runtime != null && runtime.Finished)
            {
                status.Phase = "finished";
            }
            else if (runtime != null &&
                     (now - runtime.OccurrenceStartUtc).TotalMinutes <
                     definition.DurationMinutes)
            {
                status.Phase = "running";
            }
            else if (!definition.IsManual && now < definition.StartUtc)
            {
                status.Phase = "scheduled";
            }
            else
            {
                status.Phase = "idle";
            }

            status.NextStartUtc = NextStart(definition, now, runtime);

            return status;
        }

        public static List<EventStatus> DescribeAll()
        {
            var list = new List<EventStatus>();

            foreach (EventDefinition definition in EventDefinitions.All())
            {
                list.Add(Describe(definition));
            }

            return list;
        }

        public static List<EventLogEntry> LogSnapshot(int count)
        {
            lock (_logLock)
            {
                var entries = new List<EventLogEntry>();

                for (int i = _log.Count - 1; i >= 0 && entries.Count < count; i--)
                {
                    entries.Add(_log[i]);
                }

                return entries;
            }
        }

        //
        // ============================================================
        //  SCHEDULING
        // ============================================================
        //

        private static void Tick()
        {
            DateTime now = DateTime.UtcNow;

            foreach (EventDefinition definition in EventDefinitions.All())
            {
                if (!definition.Enabled)
                {
                    // A disabled document is not running: close the run it
                    // left behind so its gate placements do not linger.
                    if (_runtime.TryGetValue(definition.Id, out EventRuntime paused) &&
                        !paused.Finished)
                    {
                        Finish(definition, paused, "disabled");
                    }

                    continue;
                }

                if (definition.IsManual)
                {
                    if (!_runtime.TryGetValue(definition.Id, out EventRuntime manual) ||
                        manual.Finished)
                    {
                        continue;
                    }

                    Evaluate(definition, manual.OccurrenceStartUtc, true, now);
                    PollObjectives(definition, now);
                    continue;
                }

                DateTime occurrence = CurrentOccurrence(definition, now, out bool active);

                if (occurrence == DateTime.MinValue)
                {
                    continue;
                }

                if (!active)
                {
                    //
                    // The occurrence window closed between ticks, or this
                    // is the gap before the next occurrence of a repeat.
                    // Either way the run that used this timeline is over,
                    // and this is when it gets marked finished - Evaluate
                    // is never reached with an elapsed time past the end
                    // for a scheduled event.
                    //
                    CloseEndedRun(definition, occurrence);
                    continue;
                }

                //
                // A scheduled run gets the same gate as a manual one, but
                // there is no operator awake to refuse: it is refused here and
                // logged once for the occurrence, so a season that lost a
                // definition fails loudly instead of quietly dropping nothing.
                // The check runs only as a new occurrence begins - validation
                // touches the file system, so it must not run every second.
                //
                if (!_runtime.TryGetValue(definition.Id, out EventRuntime dueBySchedule) ||
                    dueBySchedule.OccurrenceStartUtc != occurrence)
                {
                    List<string> errors = EventDefinitions.Errors(definition);

                    if (errors.Count > 0)
                    {
                        Note(
                            definition.Id,
                            $"not started: {errors.Count} validation error(s): " +
                            errors[0],
                            false);

                        _runtime[definition.Id] = new EventRuntime
                        {
                            OccurrenceStartUtc = occurrence,
                            Manual = false,
                            Finished = true,
                            Primed = false,
                            Outcome = "invalid"
                        };

                        SaveState();
                        continue;
                    }
                }

                Evaluate(definition, occurrence, false, now);
                PollObjectives(definition, now);
            }

            //
            // A top-donor prize cannot be posted to a character who is not
            // there. Held prizes are handed over on the first tick that finds
            // the winner online, which is their next sign-in. This core has no
            // login event to hang it on, and the tick is already running.
            //
            if (EventAwards.HasHeld)
            {
                EventAwards.DeliverPending();
            }

            Prune();
        }

        //
        // Marks the run the clock has left behind as finished, which is
        // what removes its gate placements. A run that is already finished
        // is left alone, so a repeating document logs its ending once
        // rather than once a second through the whole gap.
        //
        private static void CloseEndedRun(
            EventDefinition definition,
            DateTime occurrence)
        {
            if (!_runtime.TryGetValue(definition.Id, out EventRuntime runtime) ||
                runtime.Finished)
            {
                return;
            }

            if (runtime.OccurrenceStartUtc <= occurrence)
            {
                Finish(definition, runtime, "expired");
            }
        }

        private static void Finish(
            EventDefinition definition,
            EventRuntime runtime,
            string outcome)
        {
            runtime.Finished = true;
            runtime.Outcome = outcome ?? string.Empty;

            int cleaned = RemovePlaced(runtime);

            if (cleaned > 0)
            {
                Note(
                    definition.Id,
                    $"run end removed {cleaned} gate placement(s)",
                    true);
            }

            Note(
                definition.Id,
                string.IsNullOrEmpty(outcome)
                    ? "run finished"
                    : $"run finished ({outcome})",
                true);

            EventAwards.PayOut(definition, runtime.OccurrenceStartUtc);

            SaveState();
        }

        private static DateTime CurrentOccurrence(
            EventDefinition definition,
            DateTime now,
            out bool active)
        {
            active = false;

            if (definition.IsManual || now < definition.StartUtc)
            {
                return DateTime.MinValue;
            }

            TimeSpan duration = TimeSpan.FromMinutes(definition.DurationMinutes);

            if (definition.RepeatMinutes <= 0)
            {
                active = now < definition.StartUtc + duration;

                return definition.StartUtc;
            }

            double period = definition.DurationMinutes + definition.RepeatMinutes;
            double elapsed = (now - definition.StartUtc).TotalMinutes;

            int index = (int)Math.Floor(elapsed / period);

            DateTime occurrence =
                definition.StartUtc + TimeSpan.FromMinutes(index * period);

            active = (now - occurrence) < duration;

            return occurrence;
        }

        private static string NextStart(
            EventDefinition definition,
            DateTime now,
            EventRuntime runtime)
        {
            if (runtime != null && !runtime.Finished)
            {
                return string.Empty;
            }

            if (definition.IsManual)
            {
                return string.Empty;
            }

            if (now < definition.StartUtc)
            {
                return Format(definition.StartUtc);
            }

            if (definition.RepeatMinutes <= 0)
            {
                return string.Empty;
            }

            DateTime occurrence = CurrentOccurrence(definition, now, out _);

            if (occurrence == DateTime.MinValue)
            {
                return string.Empty;
            }

            return Format(
                occurrence +
                TimeSpan.FromMinutes(
                    definition.DurationMinutes + definition.RepeatMinutes));
        }

        private static void Evaluate(
            EventDefinition definition,
            DateTime occurrence,
            bool manual,
            DateTime now)
        {
            if (!_runtime.TryGetValue(definition.Id, out EventRuntime runtime) ||
                runtime.OccurrenceStartUtc != occurrence)
            {
                // The run being replaced is never evaluated again, so its
                // gate placements have to go now rather than wait for a
                // stop that can no longer find them.
                if (runtime != null && !runtime.Finished)
                {
                    RemovePlaced(runtime);
                }

                runtime = new EventRuntime
                {
                    OccurrenceStartUtc = occurrence,
                    Manual = manual,
                    Finished = false,
                    Primed = false
                };

                _runtime[definition.Id] = runtime;
            }

            if (runtime.Finished)
            {
                return;
            }

            double elapsed = (now - occurrence).TotalMinutes;

            bool primed = runtime.Primed;
            runtime.Primed = true;

            var context = new EventActionContext
            {
                EventId = definition.Id,
                Placed = runtime.Placed
            };

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                if (runtime.Fired.Contains(i))
                {
                    continue;
                }

                EventStep step = definition.Steps[i];

                if (step.AtMinutes > elapsed)
                {
                    continue;
                }

                if (!primed && elapsed - step.AtMinutes > GraceMinutes)
                {
                    runtime.Fired.Add(i);

                    Note(
                        definition.Id,
                        $"skipped stale step {i + 1} " +
                        $"({step.Kind} at {step.AtMinutes}m)",
                        false);

                    continue;
                }

                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    runtime.Fired.Add(i);

                    Note(
                        definition.Id,
                        $"step {i + 1} uses unknown kind '{step.Kind}'",
                        false);

                    continue;
                }

                FireStep(definition, runtime, context, i, kind, step);
            }

            if (elapsed >= definition.DurationMinutes)
            {
                Finish(definition, runtime, "expired");
            }
        }

        //
        // One place marks a step fired, runs it, logs it and saves, so the
        // timeline and the finale cannot drift apart on any of the four.
        //
        private static void FireStep(
            EventDefinition definition,
            EventRuntime runtime,
            EventActionContext context,
            int index,
            EventActionKind kind,
            EventStep step)
        {
            runtime.Fired.Add(index);

            try
            {
                Note(definition.Id, kind.Run(step, context), true);
            }
            catch (Exception ex)
            {
                Note(
                    definition.Id,
                    $"step {index + 1} ({kind.Id}) failed: {ex.Message}",
                    false);
            }

            SaveState();
        }

        //
        // ============================================================
        //  OBJECTIVES
        // ============================================================
        //
        // Objectives are the run's success condition. The clock is still
        // the deadline: a run whose objectives are never met ends on its
        // duration, exactly as before, and this system changes nothing
        // about that path.
        //

        private static void PollObjectives(EventDefinition definition, DateTime now)
        {
            if (definition.Objectives.Count == 0)
            {
                return;
            }

            if (!_runtime.TryGetValue(definition.Id, out EventRuntime runtime) ||
                !IsRunActive(definition, runtime, now))
            {
                return;
            }

            PollVisits(definition, runtime);
            PollQuests(definition, runtime);
        }

        //
        // Arrival is polled rather than pushed: no global event carries a
        // player's movement cheaply enough for every step, and a run
        // lasts minutes, so one check a second against the online players
        // is the smaller of the two costs.
        //
        private static void PollVisits(EventDefinition definition, EventRuntime runtime)
        {
            EnsureProgress(definition, runtime);

            bool changed = false;

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];

                if (!objective.IsVisit ||
                    runtime.Progress[i] >= objective.Amount)
                {
                    continue;
                }

                if (!AnyPlayerAt(objective))
                {
                    continue;
                }

                runtime.Progress[i] = objective.Amount;
                changed = true;

                Note(
                    definition.Id,
                    $"objective {i + 1}/{definition.Objectives.Count} met: " +
                    objective.Describe(),
                    true);
            }

            if (!changed)
            {
                return;
            }

            SaveState();
            EvaluateCompletion(definition, runtime);
        }

        //
        // A quest objective reads the quest side-state store, not the
        // player's quest log: a finished quest leaves the log, and the
        // record MarkFinished writes outlives it. Completion therefore
        // counts for anybody online who has finished the document, whenever
        // they did it, which is what lets an event follow a quest line.
        //
        private static void PollQuests(
            EventDefinition definition,
            EventRuntime runtime)
        {
            EnsureProgress(definition, runtime);

            bool changed = false;

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];

                if (!objective.IsQuest ||
                    runtime.Progress[i] >= objective.Amount)
                {
                    continue;
                }

                int finished = CountPlayersFinished(objective.Quest);

                if (finished <= runtime.Progress[i])
                {
                    continue;
                }

                runtime.Progress[i] = Math.Min(finished, objective.Amount);
                changed = true;

                bool met = runtime.Progress[i] >= objective.Amount;

                Note(
                    definition.Id,
                    met
                        ? $"objective {i + 1}/{definition.Objectives.Count} met: " +
                          objective.Describe()
                        : $"objective {i + 1}/{definition.Objectives.Count} " +
                          $"{runtime.Progress[i]}/{objective.Amount}: " +
                          objective.Describe(),
                    true);
            }

            if (!changed)
            {
                return;
            }

            SaveState();
            EvaluateCompletion(definition, runtime);
        }

        private static int CountPlayersFinished(string quest)
        {
            if (string.IsNullOrWhiteSpace(quest))
            {
                return 0;
            }

            string id = quest.Trim().ToLowerInvariant();
            int count = 0;

            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile is not PlayerMobile player ||
                    player.Deleted ||
                    player.NetState == null)
                {
                    continue;
                }

                if (PrototypeQuestState.IsCompleted(player, id))
                {
                    count++;
                }
            }

            return count;
        }

        private static bool AnyPlayerAt(EventObjective objective)
        {
            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile == null ||
                    mobile.Deleted ||
                    !mobile.Player ||
                    mobile.NetState == null)
                {
                    continue;
                }

                if (objective.IsAt(mobile))
                {
                    return true;
                }
            }

            return false;
        }

        //
        // Kills arrive through EventSink.MobileDeath, which fires for
        // every mobile in the world. This handler therefore decides what
        // it does not care about first: no running event with objectives,
        // or a killer who is not a player, and it returns.
        //
        private static void OnMobileDeath(Mobile killed, Container corpse)
        {
            if (killed == null || killed.Deleted || killed is not BaseCreature)
            {
                return;
            }

            Mobile killer = PlayerBehind(killed.LastKiller);

            if (killer == null)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;

            // Complete() can finish a run, and Finish writes state, so the
            // key list is taken first rather than enumerated live.
            var ids = new List<string>(_runtime.Keys);

            foreach (string id in ids)
            {
                if (!_runtime.TryGetValue(id, out EventRuntime runtime) ||
                    runtime.Finished)
                {
                    continue;
                }

                EventDefinition definition = EventDefinitions.Load(id);

                if (definition == null ||
                    !IsRunActive(definition, runtime, now))
                {
                    continue;
                }

                //
                // A collection is not an objective: a run with one drops
                // for every player kill while it is active, whether or not
                // it also has objectives to win.
                //
                if (definition.Collection != null &&
                    definition.Collection.IsConfigured)
                {
                    RollCollectionDrop(
                        definition,
                        definition.Collection,
                        killed,
                        killer);
                }

                if (definition.Objectives.Count == 0)
                {
                    continue;
                }

                if (AdvanceKills(definition, runtime, killed))
                {
                    EvaluateCompletion(definition, runtime);
                }
            }
        }

        //
        // A pet's kill is the owner's kill. Anything else (an NPC, a trap,
        // the environment) is not a player action and does not count.
        //
        private static Mobile PlayerBehind(Mobile killer)
        {
            if (killer == null)
            {
                return null;
            }

            if (killer.Player)
            {
                return killer;
            }

            if (killer is BaseCreature creature &&
                creature.Controlled &&
                creature.ControlMaster != null &&
                creature.ControlMaster.Player)
            {
                return creature.ControlMaster;
            }

            return null;
        }

        private static bool AdvanceKills(
            EventDefinition definition,
            EventRuntime runtime,
            Mobile killed)
        {
            EnsureProgress(definition, runtime);

            bool changed = false;

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];

                if (!objective.IsSlay ||
                    runtime.Progress[i] >= objective.Amount ||
                    !objective.Matches(killed))
                {
                    continue;
                }

                runtime.Progress[i]++;
                changed = true;

                Note(
                    definition.Id,
                    $"objective {i + 1}/{definition.Objectives.Count} " +
                    $"{runtime.Progress[i]}/{objective.Amount}: " +
                    objective.Describe(),
                    true);
            }

            if (changed)
            {
                SaveState();
            }

            return changed;
        }

        //
        // The drop roll. The stock TreasuresOfTokuno service scales its
        // chance with the killer's luck and the creature's fame; a document
        // says a flat chance per item instead, so an author can predict how
        // many kills a season costs. Each drop rolls on its own, which is
        // what lets a season mix currency with loot worth keeping, and a kill
        // can rarely produce two. The creature has to be unowned, and in the
        // collection's region when one is named.
        //
        private static void RollCollectionDrop(
            EventDefinition definition,
            EventCollection collection,
            Mobile killed,
            Mobile killer)
        {
            if (killed is not BaseCreature creature ||
                creature.Controlled ||
                creature.Owners.Count > 0)
            {
                return;
            }

            //
            // Where the season is live: a facet, a set of named regions, or
            // both. One call answers it so the drop rule and the validator
            // cannot disagree about the scope.
            //
            if (!collection.Covers(killed))
            {
                return;
            }

            //
            // A donation event hands its items in; it does not put them on
            // corpses. The collector still reads the same list, so the only
            // difference is where the item comes from.
            //
            if (collection.DonationOnly)
            {
                return;
            }

            foreach (EventCollectionDrop drop in collection.Drops)
            {
                if (drop == null || !drop.IsConfigured)
                {
                    continue;
                }

                if (drop.Chance < 1.0 &&
                    Utility.RandomDouble() >= drop.Chance)
                {
                    continue;
                }

                if (!EventCollection.TryCreateItem(
                        drop.Item,
                        out Item item,
                        out string error))
                {
                    Note(
                        definition.Id,
                        $"collection item '{drop.Item}' could not be built" +
                        (string.IsNullOrEmpty(error) ? "." : ": " + error),
                        false);

                    continue;
                }

                item.Amount = 1;

                if (killer.PlaceInBackpack(item))
                {
                    Note(
                        definition.Id,
                        $"collection: '{drop.Item}' dropped for {killer.Name}",
                        true);

                    continue;
                }

                if (killer.BankBox != null &&
                    killer.BankBox.TryDropItem(killer, item, false))
                {
                    Note(
                        definition.Id,
                        $"collection: '{drop.Item}' went to the bank of " +
                        $"{killer.Name}",
                        true);

                    continue;
                }

                item.MoveToWorld(killer.Location, killer.Map);

                Note(
                    definition.Id,
                    $"collection: '{drop.Item}' dropped at the feet of " +
                    $"{killer.Name}",
                    true);
            }
        }

        //
        // The collection the document's live run is offering, or null when
        // there is no run, no collection, or the run is outside its window.
        // The collector asks this rather than reading the document, so a
        // token cannot be turned in after the season has ended, even in the
        // second before the NPC is removed.
        //
        public static EventCollection LiveCollection(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null ||
                definition.Collection == null ||
                !definition.Collection.IsConfigured)
            {
                return null;
            }

            if (!_runtime.TryGetValue(id.Trim(), out EventRuntime runtime) ||
                runtime.Finished)
            {
                return null;
            }

            return IsRunActive(definition, runtime, DateTime.UtcNow)
                ? definition.Collection
                : null;
        }

        private static void EvaluateCompletion(
            EventDefinition definition,
            EventRuntime runtime)
        {
            if (runtime.Finished || !ObjectivesMet(definition, runtime))
            {
                return;
            }

            Complete(definition, runtime);
        }

        private static bool ObjectivesMet(
            EventDefinition definition,
            EventRuntime runtime)
        {
            if (definition.Objectives.Count == 0)
            {
                return false;
            }

            EnsureProgress(definition, runtime);

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                if (runtime.Progress[i] < definition.Objectives[i].Amount)
                {
                    return false;
                }
            }

            return true;
        }

        //
        // The last objective met ends the run, but not before the rest of
        // the timeline runs: an author can put the payout and the cleanup
        // at minute 120 and still see them when the invasion is won at
        // minute 20. That is why a won run is never left with steps that
        // never fired.
        //
        private static void Complete(EventDefinition definition, EventRuntime runtime)
        {
            // A finale step can kill or spawn, which can re-enter this
            // through the death handler; the run is not finished until the
            // last step has run, so the guard is a separate flag.
            if (runtime.Finished || runtime.Completing)
            {
                return;
            }

            runtime.Completing = true;

            Note(definition.Id, "objectives complete", true);

            if (!string.IsNullOrWhiteSpace(definition.CompletionText))
            {
                World.Broadcast(0x35, true, definition.CompletionText);
                Note(definition.Id, "announced: " + definition.CompletionText, true);
            }

            var context = new EventActionContext
            {
                EventId = definition.Id,
                Placed = runtime.Placed
            };

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                if (runtime.Fired.Contains(i))
                {
                    continue;
                }

                EventStep step = definition.Steps[i];
                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    runtime.Fired.Add(i);

                    Note(
                        definition.Id,
                        $"step {i + 1} uses unknown kind '{step.Kind}'",
                        false);

                    continue;
                }

                FireStep(definition, runtime, context, i, kind, step);
            }

            Finish(definition, runtime, "won");
        }

        private static void EnsureProgress(
            EventDefinition definition,
            EventRuntime runtime)
        {
            while (runtime.Progress.Count < definition.Objectives.Count)
            {
                runtime.Progress.Add(0);
            }
        }

        //
        // A run counts kills and arrivals only inside its own window, so
        // a leftover runtime that the clock has left behind cannot keep
        // advancing while the next occurrence waits to begin.
        //
        private static bool IsRunActive(
            EventDefinition definition,
            EventRuntime runtime,
            DateTime now)
        {
            if (runtime == null ||
                runtime.Finished ||
                runtime.OccurrenceStartUtc == DateTime.MinValue)
            {
                return false;
            }

            return (now - runtime.OccurrenceStartUtc).TotalMinutes <
                   definition.DurationMinutes;
        }

        //
        // Nodes this run actually activated, so a manual stop can clean up
        // even when the document has no matching clear step.
        //
        private static List<string> ActivatedNodes(
            EventDefinition definition,
            EventRuntime runtime)
        {
            var nodes = new List<string>();

            foreach (int index in runtime.Fired)
            {
                if (index < 0 || index >= definition.Steps.Count)
                {
                    continue;
                }

                EventStep step = definition.Steps[index];

                if (!string.Equals(step.Kind, "spawn", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(step.Node) &&
                    !nodes.Contains(step.Node))
                {
                    nodes.Add(step.Node);
                }
            }

            return nodes;
        }

        //
        // Removes what the run placed. The state file holds serials, not
        // object references, so this works after a restart as well: the
        // entity is looked up in the world it was restored into.
        //
        private static int RemovePlaced(EventRuntime runtime)
        {
            int removed = 0;

            foreach (int serial in runtime.Placed)
            {
                Item item = World.FindItem(serial);

                if (item != null && !item.Deleted)
                {
                    item.Delete();
                    removed++;
                    continue;
                }

                Mobile mobile = World.FindMobile(serial);

                if (mobile != null && !mobile.Deleted)
                {
                    mobile.Delete();
                    removed++;
                }
            }

            runtime.Placed.Clear();
            return removed;
        }

        private static void Prune()
        {
            var stale = new List<string>();

            foreach (KeyValuePair<string, EventRuntime> pair in _runtime)
            {
                EventDefinition definition = EventDefinitions.Load(pair.Key);

                if (definition == null)
                {
                    stale.Add(pair.Key);
                    continue;
                }

                if (!pair.Value.Finished)
                {
                    continue;
                }

                TimeSpan age = DateTime.UtcNow - pair.Value.OccurrenceStartUtc;

                if (age.TotalHours > PruneAfterHours)
                {
                    stale.Add(pair.Key);
                }
            }

            foreach (string id in stale)
            {
                if (_runtime.TryGetValue(id, out EventRuntime runtime))
                {
                    RemovePlaced(runtime);
                }

                _runtime.Remove(id);
            }
        }

        //
        // ============================================================
        //  LOG
        // ============================================================
        //

        //
        // The award path writes to the same activity list the panel shows, so
        // a payout is never only in the console.
        //
        public static void LogNote(string id, string message, bool ok)
        {
            Note(id, message, ok);
        }

        private static void Note(string id, string message, bool ok)
        {
            lock (_logLock)
            {
                _log.Add(
                    new EventLogEntry
                    {
                        AtUtc = Format(DateTime.UtcNow),
                        EventId = id,
                        Message = message,
                        Ok = ok
                    });

                while (_log.Count > MaxLogEntries)
                {
                    _log.RemoveAt(0);
                }
            }

            Console.WriteLine($"[Events] {id}: {message}");
        }

        public sealed class EventLogEntry
        {
            public string AtUtc { get; set; } = string.Empty;

            public string EventId { get; set; } = string.Empty;

            public string Message { get; set; } = string.Empty;

            public bool Ok { get; set; }
        }

        //
        // ============================================================
        //  STATE
        // ============================================================
        //

        private sealed class EventRuntime
        {
            public DateTime OccurrenceStartUtc;
            public bool Manual;
            public bool Finished;
            public bool Primed;

            // won, expired, stopped or disabled; empty while running.
            public string Outcome = string.Empty;

            // True only while the finale is firing, so a kill caused by one
            // of its steps cannot start a second finale.
            public bool Completing;

            public readonly List<int> Fired = new List<int>();

            // One counter per objective, in document order.
            public readonly List<int> Progress = new List<int>();

            // Serials of what gate steps placed, so stop and the end of
            // the run can take them away again.
            public readonly List<int> Placed = new List<int>();
        }

        public sealed class EventStatus
        {
            public string Id { get; set; } = string.Empty;

            public string Name { get; set; } = string.Empty;

            public string Phase { get; set; } = "idle";

            public bool Enabled { get; set; }

            public bool Manual { get; set; }

            public string StartUtc { get; set; } = string.Empty;

            public string OccurrenceStartUtc { get; set; } = string.Empty;

            public string EndsUtc { get; set; } = string.Empty;

            public string NextStartUtc { get; set; } = string.Empty;

            public int DurationMinutes { get; set; }

            public int RepeatMinutes { get; set; }

            public int StepCount { get; set; }

            public int StepsFired { get; set; }

            public string Outcome { get; set; } = string.Empty;

            public List<EventObjectiveStatus> Objectives { get; set; } =
                new List<EventObjectiveStatus>();
        }

        public sealed class EventObjectiveStatus
        {
            public string Name { get; set; } = string.Empty;

            public int Progress { get; set; }

            public int Amount { get; set; }

            public bool Complete { get; set; }
        }

        private sealed class StateFile
        {
            public List<StateEntry> Events { get; set; } = new List<StateEntry>();
        }

        private sealed class StateEntry
        {
            public string Id { get; set; } = string.Empty;

            public string OccurrenceStartUtc { get; set; } = string.Empty;

            public bool Manual { get; set; }

            public bool Finished { get; set; }

            public bool Primed { get; set; }

            public string Outcome { get; set; } = string.Empty;

            public List<int> Fired { get; set; } = new List<int>();

            public List<int> Progress { get; set; } = new List<int>();

            public List<int> Placed { get; set; } = new List<int>();
        }

        private static void SaveState()
        {
            try
            {
                var file = new StateFile();

                foreach (KeyValuePair<string, EventRuntime> pair in _runtime)
                {
                    file.Events.Add(
                        new StateEntry
                        {
                            Id = pair.Key,
                            OccurrenceStartUtc = Format(pair.Value.OccurrenceStartUtc),
                            Manual = pair.Value.Manual,
                            Finished = pair.Value.Finished,
                            Primed = pair.Value.Primed,
                            Outcome = pair.Value.Outcome ?? string.Empty,
                            Fired = new List<int>(pair.Value.Fired),
                            Progress = new List<int>(pair.Value.Progress),
                            Placed = new List<int>(pair.Value.Placed)
                        });
                }

                string path = StatePath;

                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));

                string temporary = path + ".tmp";

                File.WriteAllText(
                    temporary,
                    JsonSerializer.Serialize(
                        file,
                        new JsonSerializerOptions { WriteIndented = true }));

                File.Move(temporary, path, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Events] could not write state: {ex.Message}");
            }
        }

        private static void LoadState()
        {
            _runtime.Clear();

            try
            {
                if (!File.Exists(StatePath))
                {
                    return;
                }

                StateFile file =
                    JsonSerializer.Deserialize<StateFile>(File.ReadAllText(StatePath));

                if (file == null || file.Events == null)
                {
                    return;
                }

                foreach (StateEntry entry in file.Events)
                {
                    if (string.IsNullOrWhiteSpace(entry.Id) ||
                        !DateTime.TryParse(
                            entry.OccurrenceStartUtc,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal |
                            DateTimeStyles.AssumeUniversal,
                            out DateTime start))
                    {
                        continue;
                    }

                    var runtime = new EventRuntime
                    {
                        OccurrenceStartUtc = start,
                        Manual = entry.Manual,
                        Finished = entry.Finished,
                        Primed = entry.Primed,
                        Outcome = entry.Outcome ?? string.Empty
                    };

                    if (entry.Fired != null)
                    {
                        runtime.Fired.AddRange(entry.Fired);
                    }

                    if (entry.Progress != null)
                    {
                        runtime.Progress.AddRange(entry.Progress);
                    }

                    if (entry.Placed != null)
                    {
                        runtime.Placed.AddRange(entry.Placed);
                    }

                    _runtime[entry.Id] = runtime;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Events] could not read state: {ex.Message}");
            }
        }

        private static string Format(DateTime value)
        {
            if (value == DateTime.MinValue)
            {
                return string.Empty;
            }

            return value.ToUniversalTime().ToString(
                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture);
        }

        private sealed class TickTimer : Timer
        {
            public TickTimer()
                : base(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    EventEngine.Tick();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Events] tick failed: {ex.Message}");
                }
            }
        }
    }
}
