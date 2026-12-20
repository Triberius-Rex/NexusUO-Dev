// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    // and every due step whose id has not fired is executed on the next
    // tick. That makes a restart safe — nothing depends on a timer having
    // survived — and it makes the editor's "start now" the same code path
    // with an occurrence start of DateTime.UtcNow.
    //
    // Fired step ids are persisted in Saves/Events/state.json, so a restart
    // inside a run does not re-announce what already happened. A due step
    // more than GraceMinutes late is missed: its Missed rule either skips it
    // or runs it now.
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
            EventRewardHolds.Load();
            EventRewardPayouts.Load();

            // Kills are the only objective signal the shard pushes rather
            // than one this system polls; arrivals are checked on the tick.
            EventSink.MobileDeath += OnMobileDeath;
            EventSink.WorldSave += OnWorldSave;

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
            return TryStart(id, force, "manual start", out error);
        }

        //
        // A run step starts another document without operator input. The log
        // line says so, and the target still passes the same validation gate.
        //
        public static bool TryStartFromEvent(
            string sourceId,
            string id,
            out string error)
        {
            string source = string.IsNullOrWhiteSpace(sourceId)
                ? "event"
                : "event '" + sourceId.Trim().ToLowerInvariant() + "'";

            return TryStart(id, false, "started by " + source, out error);
        }

        //
        // A non-event system, such as an invasion arrival, starts a document
        // through the same validation gate. The log line names the hook so
        // it is not mistaken for a manual start.
        //
        public static bool TryStartFromHook(
            string source,
            string id,
            out string error)
        {
            string reason = string.IsNullOrWhiteSpace(source)
                ? "started by a hook"
                : "started by " + source.Trim();

            return TryStart(id, false, reason, out error);
        }

        private static bool TryStart(
            string id,
            bool force,
            string reason,
            out string error)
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

                int spawners = RemoveSpawners(previous);

                if (spawners > 0)
                {
                    Note(
                        definition.Id,
                        $"restart removed {spawners} event spawner(s)",
                        true);
                }

                StopChildren(definition.Id, previous);
            }

            _runtime[definition.Id] = new EventRuntime
            {
                OccurrenceStartUtc = now,
                Manual = true,
                Finished = false
            };

            if (force && errors.Count > 0)
            {
                Note(
                    definition.Id,
                    reason + $" forced past {errors.Count} validation " +
                    $"error(s): {errors[0]}",
                    false);
            }

            Note(definition.Id, reason, true);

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

            int spawners = RemoveSpawners(runtime);

            if (spawners > 0)
            {
                Note(definition.Id, $"stop removed {spawners} event spawner(s)", true);
            }

            StopChildren(definition.Id, runtime);

            runtime.WaitingFor = string.Empty;
            runtime.Finished = true;
            runtime.Outcome = "stopped";

            Note(definition.Id, "stopped", true);

            //
            // A stop is a run ending, so the top donors are paid here too.
            // The awards file remembers the run, so the scheduled end that
            // follows cannot pay it a second time.
            //
            runtime.PayoutPending =
                !EventAwards.PayOut(definition, runtime.OccurrenceStartUtc);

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
                status.StepsFired = FiredCount(definition, runtime);
                status.Outcome = runtime.Outcome ?? string.Empty;
                status.WaitingFor = runtime.WaitingFor ?? string.Empty;
                status.OccurrenceStartUtc = Format(runtime.OccurrenceStartUtc);
                status.EndsUtc = Format(
                    runtime.OccurrenceStartUtc +
                    TimeSpan.FromMinutes(definition.DurationMinutes));
                status.Manual = runtime.Manual || definition.IsManual;

                EnsureProgress(definition, runtime);

                for (int i = 0; i < runtime.Participants.Count; i++)
                {
                    EventParticipant participant = runtime.Participants[i];
                    string name = string.IsNullOrWhiteSpace(participant.Name)
                        ? "serial " + participant.Serial.ToString(CultureInfo.InvariantCulture)
                        : participant.Name;

                    status.Participants.Add(name);
                    status.ParticipantProgress.Add(
                        new EventParticipantStatus
                        {
                            Serial = participant.Serial,
                            Name = name,
                            Progress = new List<int>(participant.Progress),
                            TurnIns = participant.TurnIns,
                            TurnInPoints = participant.TurnInPoints
                        });
                }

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
        // A top-donor payout whose first ledger write failed is still owed.
        // The run's state row carries PayoutPending, so this retries once a
        // second and after a restart until the award row is on disk.
        //
        private static void RetryPendingPayouts()
        {
            var ids = new List<string>(_runtime.Keys);
            bool cleared = false;

            foreach (string id in ids)
            {
                if (!_runtime.TryGetValue(id, out EventRuntime runtime) ||
                    !runtime.PayoutPending)
                {
                    continue;
                }

                EventDefinition definition = EventDefinitions.Load(id);

                if (definition == null)
                {
                    continue;
                }

                if (EventAwards.PayOut(definition, runtime.OccurrenceStartUtc))
                {
                    runtime.PayoutPending = false;
                    cleared = true;
                }
            }

            if (cleared)
            {
                SaveState();
            }
        }

        //
        // ============================================================
        //  SCHEDULING
        // ============================================================
        //

        private static void OnWorldSave(WorldSaveEventArgs e)
        {
            if (!World.LastSaveSucceeded)
            {
                return;
            }

            EventAwards.FinalizeSavedWorld();
            EventRewardHolds.FinalizeSavedWorld();
        }

        private static void Tick()
        {
            DateTime now = DateTime.UtcNow;

            RetryPendingPayouts();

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

            if (EventRewardHolds.HasHeld)
            {
                EventRewardHolds.DeliverPending();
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
            runtime.WaitingFor = string.Empty;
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

            int spawners = RemoveSpawners(runtime);

            if (spawners > 0)
            {
                Note(
                    definition.Id,
                    $"run end removed {spawners} event spawner(s)",
                    true);
            }

            //
            // Every parent ending stops the sub-events it started, including
            // expiry and a win, so no child outlives its parent's timeline.
            //
            StopChildren(definition.Id, runtime);

            Note(
                definition.Id,
                string.IsNullOrEmpty(outcome)
                    ? "run finished"
                    : $"run finished ({outcome})",
                true);

            runtime.PayoutPending =
                !EventAwards.PayOut(definition, runtime.OccurrenceStartUtc);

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
                    RemoveSpawners(runtime);
                    StopChildren(definition.Id, runtime);
                }

                runtime = new EventRuntime
                {
                    OccurrenceStartUtc = occurrence,
                    Manual = manual,
                    Finished = false
                };

                _runtime[definition.Id] = runtime;
            }

            if (runtime.Finished)
            {
                return;
            }

            double elapsed = (now - occurrence).TotalMinutes;

            var context = new EventActionContext
            {
                EventId = definition.Id,
                OccurrenceStartUtc = runtime.OccurrenceStartUtc,
                Repeat = definition.RepeatMinutes > 0,
                RewardRepeatLimit = definition.RewardRepeatLimit,
                Placed = runtime.Placed,
                Spawners = runtime.Spawners,
                Children = runtime.Children,
                Participants = runtime.Participants,
                SequencePositions = runtime.SequencePositions
            };

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];

                if (IsFired(runtime, step))
                {
                    continue;
                }

                if (step.AtMinutes > elapsed)
                {
                    continue;
                }

                EventActionKind kind = EventActionKinds.Find(step.Kind);

                bool resumedWait = false;

                if (kind != null &&
                    string.Equals(
                        kind.Id,
                        "wait",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string waitTarget = WaitTargetOf(definition, step);

                    if (waitTarget.Length > 0 && IsRunning(waitTarget))
                    {
                        //
                        // A paused run still ends on its clock: a manual
                        // run waiting for an event that never stops must
                        // not stay live past durationMinutes.
                        //
                        if (elapsed >= definition.DurationMinutes)
                        {
                            Finish(definition, runtime, "expired");
                            return;
                        }

                        if (!string.Equals(
                                runtime.WaitingFor,
                                waitTarget,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            runtime.WaitingFor = waitTarget;

                            Note(
                                definition.Id,
                                $"waiting for event '{waitTarget}'",
                                true);

                            SaveState();
                        }

                        return;
                    }

                    resumedWait = string.Equals(
                        runtime.WaitingFor,
                        waitTarget,
                        StringComparison.OrdinalIgnoreCase);

                    runtime.WaitingFor = string.Empty;
                }

                if (kind != null &&
                    string.Equals(
                        kind.Id,
                        "sequence",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string sequenceTarget = SequenceWaitTarget(runtime, step);

                    if (sequenceTarget.Length > 0)
                    {
                        if (elapsed >= definition.DurationMinutes)
                        {
                            Finish(definition, runtime, "expired");
                            return;
                        }

                        if (!string.Equals(
                                runtime.WaitingFor,
                                sequenceTarget,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            runtime.WaitingFor = sequenceTarget;

                            Note(
                                definition.Id,
                                $"waiting for event '{sequenceTarget}'",
                                true);

                            SaveState();
                        }

                        return;
                    }
                }

                if (!resumedWait &&
                    elapsed - step.AtMinutes > GraceMinutes &&
                    !string.Equals(
                        step.Missed,
                        "run",
                        StringComparison.OrdinalIgnoreCase))
                {
                    runtime.Fired.Add(step.Id);

                    Note(
                        definition.Id,
                        $"skipped missed step {i + 1} ({step.Id}, " +
                        $"{step.Kind} at {step.AtMinutes}m)",
                        false);

                    SaveState();
                    continue;
                }

                if (kind == null)
                {
                    runtime.Fired.Add(step.Id);

                    Note(
                        definition.Id,
                        $"step {i + 1} uses unknown kind '{step.Kind}'",
                        false);

                    continue;
                }

                FireStep(definition, runtime, context, i, kind, step);

                if (runtime.Finished)
                {
                    return;
                }
            }

            if (elapsed >= definition.DurationMinutes)
            {
                Finish(definition, runtime, "expired");
            }
        }

        //
        // The target a sequence step is paused on: either the target it
        // started last (still running), or a target that was already running
        // when the step came due. Empty when the next target can start.
        //
        private static string SequenceWaitTarget(
            EventRuntime runtime,
            EventStep step)
        {
            List<string> targets = EventActionKinds.SequenceTargets(step);

            if (targets.Count == 0)
            {
                return string.Empty;
            }

            if (!runtime.SequencePositions.TryGetValue(
                    step.Id,
                    out int position))
            {
                position = 0;
            }

            if (position > 0 &&
                position <= targets.Count &&
                IsRunning(targets[position - 1]))
            {
                return targets[position - 1];
            }

            if (position < targets.Count && IsRunning(targets[position]))
            {
                return targets[position];
            }

            return string.Empty;
        }

        private static string WaitTargetOf(
            EventDefinition definition,
            EventStep step)
        {
            string target = (step.Event ?? string.Empty).Trim().ToLowerInvariant();

            if (target.Length == 0 ||
                string.Equals(
                    target,
                    definition.Id,
                    StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            return target;
        }

        private static bool IsFired(EventRuntime runtime, EventStep step)
        {
            foreach (string id in runtime.Fired)
            {
                if (string.Equals(id, step.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static int FiredCount(
            EventDefinition definition,
            EventRuntime runtime)
        {
            int count = 0;

            foreach (EventStep step in definition.Steps)
            {
                if (IsFired(runtime, step))
                {
                    count++;
                }
            }

            return count;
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
            EnsureProgress(definition, runtime);
            runtime.Fired.Add(step.Id);
            context.StepId = step.Id;
            context.StepIndex = index;
            context.KeepStepOpen = false;
            context.SequenceWaitingFor = string.Empty;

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

            bool keepOpen = context.KeepStepOpen;
            string sequenceWaitingFor = context.SequenceWaitingFor ?? string.Empty;

            context.KeepStepOpen = false;
            context.SequenceWaitingFor = string.Empty;

            bool failed = context.FailureRequested;

            context.FailureRequested = false;

            if (failed && !runtime.Finished)
            {
                Finish(definition, runtime, "failed");
                return;
            }

            if (keepOpen && !runtime.Finished)
            {
                //
                // A sequence with targets left stays open: the next tick
                // waits on the target just started, then starts the next.
                //
                runtime.Fired.Remove(step.Id);
                runtime.WaitingFor = sequenceWaitingFor;
            }
            else if (string.Equals(
                         kind.Id,
                         "sequence",
                         StringComparison.OrdinalIgnoreCase))
            {
                runtime.WaitingFor = string.Empty;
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

                if (!objective.IsVisit)
                {
                    continue;
                }

                bool found = RecordVisitors(
                    definition,
                    runtime,
                    objective,
                    i,
                    out bool participantChanged);

                if (participantChanged)
                {
                    changed = true;
                }

                if (!found || runtime.Progress[i] >= objective.Amount)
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

                if (!objective.IsQuest)
                {
                    continue;
                }

                int finished = RecordQuestFinishers(
                    definition,
                    runtime,
                    objective,
                    i,
                    out bool participantChanged);

                if (participantChanged)
                {
                    changed = true;
                }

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

        private static int RecordQuestFinishers(
            EventDefinition definition,
            EventRuntime runtime,
            EventObjective objective,
            int objectiveIndex,
            out bool participantChanged)
        {
            participantChanged = false;

            if (string.IsNullOrWhiteSpace(objective.Quest))
            {
                return 0;
            }

            string id = objective.Quest.Trim().ToLowerInvariant();
            int count = 0;

            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile is not PlayerMobile player ||
                    player.Deleted ||
                    player.NetState == null)
                {
                    continue;
                }

                if (!PrototypeQuestState.IsCompleted(player, id))
                {
                    continue;
                }

                count++;

                EventParticipant participant = AddOrGetParticipant(
                    definition,
                    runtime,
                    player,
                    out _);

                if (participant != null &&
                    participant.Progress[objectiveIndex] < 1)
                {
                    participant.Progress[objectiveIndex] = 1;
                    participantChanged = true;
                }
            }

            return count;
        }

        //
        // Arrivals record every player standing in the objective as a
        // participant, not just a yes/no, because those are the players a
        // reward step should pay. Each arrival also records one point of
        // personal progress for that objective.
        //
        private static bool RecordVisitors(
            EventDefinition definition,
            EventRuntime runtime,
            EventObjective objective,
            int objectiveIndex,
            out bool participantChanged)
        {
            bool found = false;
            participantChanged = false;

            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile == null ||
                    mobile.Deleted ||
                    !mobile.Player ||
                    mobile.NetState == null)
                {
                    continue;
                }

                if (!objective.IsAt(mobile))
                {
                    continue;
                }

                found = true;

                EventParticipant participant = AddOrGetParticipant(
                    definition,
                    runtime,
                    mobile,
                    out _);

                if (participant != null &&
                    participant.Progress[objectiveIndex] < 1)
                {
                    participant.Progress[objectiveIndex] = 1;
                    participantChanged = true;
                }
            }

            return found;
        }

        //
        // Adds one character to the run's participant list or returns the
        // existing row, and keeps its per-objective progress list the same
        // length as the document. The caller saves state.
        //
        private static EventParticipant AddOrGetParticipant(
            EventDefinition definition,
            EventRuntime runtime,
            Mobile player,
            out bool added)
        {
            added = false;

            if (runtime == null ||
                player == null ||
                player.Deleted ||
                !player.Player)
            {
                return null;
            }

            int serial = player.Serial.Value;

            foreach (EventParticipant participant in runtime.Participants)
            {
                if (participant.Serial == serial)
                {
                    EnsureParticipantProgress(definition, participant);
                    return participant;
                }
            }

            var created = new EventParticipant
            {
                Serial = serial,
                Name = player.Name ?? string.Empty
            };

            EnsureParticipantProgress(definition, created);
            runtime.Participants.Add(created);
            added = true;

            return created;
        }

        //
        // Records an accepted turn-in at a collector as participation and
        // adds to the player's run counters. The collector calls this after
        // the page has accepted the item or pet, so a refused hand-in cannot
        // change the counters.
        //
        public static bool RecordTurnIn(string id, Mobile player, int points)
        {
            if (string.IsNullOrWhiteSpace(id) ||
                player == null ||
                player.Deleted ||
                !player.Player)
            {
                return false;
            }

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null ||
                !_runtime.TryGetValue(definition.Id, out EventRuntime runtime) ||
                runtime.Finished ||
                !IsRunActive(definition, runtime, DateTime.UtcNow))
            {
                return false;
            }

            EnsureProgress(definition, runtime);

            EventParticipant participant = AddOrGetParticipant(
                definition,
                runtime,
                player,
                out _);

            if (participant == null)
            {
                return false;
            }

            participant.TurnIns++;
            participant.TurnInPoints += Math.Max(0, points);

            SaveState();
            return true;
        }

        //
        // Kills arrive through EventSink.MobileDeath, which fires for every
        // mobile in the world. This handler ignores anything that is not a
        // BaseCreature killed by a player (or a player's pet), then checks
        // each live run for collection drops and slay objectives.
        //
        private static void OnMobileDeath(Mobile killed, Container corpse)
        {
            //
            // MobileDeath fires after OnDeath, and OnDeath deletes a
            // non-player mobile. The creature is therefore already Deleted
            // here; its killer and prototype attachment are still readable.
            //
            if (killed == null || killed is not BaseCreature)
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
                bool tookPart = false;

                if (definition.Collection != null &&
                    definition.Collection.IsConfigured)
                {
                    tookPart = RollCollectionDrop(
                        definition,
                        runtime,
                        definition.Collection,
                        killed,
                        corpse,
                        killer);
                }

                if (definition.Objectives.Count == 0)
                {
                    if (tookPart)
                    {
                        SaveState();
                    }

                    continue;
                }

                bool advanced = AdvanceKills(definition, runtime, killed, killer);

                if (tookPart && !advanced)
                {
                    SaveState();
                }

                if (advanced)
                {
                    EvaluateCompletion(definition, runtime);
                }
            }
        }

        //
        // A pet's or summon's kill is the kill of the player who controls it.
        // A tamed pet names the owner in ControlMaster; a summon can be
        // uncontrolled and then names the caster in SummonMaster. Follow the
        // chain so a pet of a summon still reaches its player. Anything else
        // (an NPC, a trap, the environment) is not a player action and does
        // not count.
        //
        private static Mobile PlayerBehind(Mobile killer)
        {
            Mobile current = killer;

            for (int depth = 0; current != null && depth < 8; depth++)
            {
                if (current.Player)
                {
                    return current;
                }

                if (current is not BaseCreature creature)
                {
                    return null;
                }

                Mobile master = null;

                if (creature.Controlled && creature.ControlMaster != null)
                {
                    master = creature.ControlMaster;
                }
                else if (creature.Summoned && creature.SummonMaster != null)
                {
                    master = creature.SummonMaster;
                }

                if (master == null || ReferenceEquals(master, current))
                {
                    return null;
                }

                current = master;
            }

            return null;
        }

        private static bool AdvanceKills(
            EventDefinition definition,
            EventRuntime runtime,
            Mobile killed,
            Mobile killer)
        {
            EnsureProgress(definition, runtime);

            bool changed = false;

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];

                if (!objective.IsSlay || !objective.Matches(killed))
                {
                    continue;
                }

                EventParticipant participant = AddOrGetParticipant(
                    definition,
                    runtime,
                    killer,
                    out _);

                if (participant == null)
                {
                    continue;
                }

                participant.Progress[i]++;
                changed = true;

                if (runtime.Progress[i] >= objective.Amount)
                {
                    continue;
                }

                runtime.Progress[i]++;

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
        private static bool RollCollectionDrop(
            EventDefinition definition,
            EventRuntime runtime,
            EventCollection collection,
            Mobile killed,
            Container corpse,
            Mobile killer)
        {
            if (killed is not BaseCreature creature ||
                creature.Controlled ||
                creature.Owners.Count > 0)
            {
                return false;
            }

            //
            // Where the season is live: a facet, a set of named regions, or
            // both. The creature is already deleted, so its map and region
            // are gone; the corpse still has the death place.
            //
            if (!collection.Covers(
                    corpse?.Map ?? killed.Map,
                    corpse?.GetRegion() ?? killed.Region))
            {
                return false;
            }

            //
            // A donation event hands its items in; it does not put them on
            // corpses. The collector still reads the same list, so the only
            // difference is where the item comes from.
            //
            if (collection.DonationOnly)
            {
                return false;
            }

            AddOrGetParticipant(definition, runtime, killer, out bool recorded);

            DateTime now = DateTime.UtcNow;
            int allowance = EventCollectionState.DropAllowance(
                killer,
                definition.Id,
                collection.DailyDropCap,
                collection.DropCooldownSeconds,
                now);

            if (allowance <= 0)
            {
                return recorded;
            }

            int dropped = 0;

            foreach (EventCollectionDrop drop in collection.Drops)
            {
                if (allowance <= 0)
                {
                    break;
                }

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
                    allowance--;
                    dropped++;

                    Note(
                        definition.Id,
                        $"collection: '{drop.Item}' dropped for {killer.Name}",
                        true);

                    continue;
                }

                if (killer.BankBox != null &&
                    killer.BankBox.TryDropItem(killer, item, false))
                {
                    allowance--;
                    dropped++;

                    Note(
                        definition.Id,
                        $"collection: '{drop.Item}' went to the bank of " +
                        $"{killer.Name}",
                        true);

                    continue;
                }

                item.MoveToWorld(killer.Location, killer.Map);
                allowance--;
                dropped++;

                Note(
                    definition.Id,
                    $"collection: '{drop.Item}' dropped at the feet of " +
                    $"{killer.Name}",
                    true);
            }

            if (dropped > 0)
            {
                EventCollectionState.RecordDrop(
                    killer,
                    definition.Id,
                    dropped,
                    now);
            }

            return recorded;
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
                OccurrenceStartUtc = runtime.OccurrenceStartUtc,
                Repeat = definition.RepeatMinutes > 0,
                RewardRepeatLimit = definition.RewardRepeatLimit,
                Placed = runtime.Placed,
                Spawners = runtime.Spawners,
                Children = runtime.Children,
                Participants = runtime.Participants,
                SequencePositions = runtime.SequencePositions
            };

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];

                if (IsFired(runtime, step))
                {
                    continue;
                }

                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    runtime.Fired.Add(step.Id);

                    Note(
                        definition.Id,
                        $"step {i + 1} uses unknown kind '{step.Kind}'",
                        false);

                    continue;
                }

                if (string.Equals(kind.Id, "fail", StringComparison.OrdinalIgnoreCase))
                {
                    runtime.Fired.Add(step.Id);

                    Note(
                        definition.Id,
                        $"skipped fail step {i + 1} ({step.Id}) on a won run",
                        true);

                    continue;
                }

                if (string.Equals(kind.Id, "wait", StringComparison.OrdinalIgnoreCase))
                {
                    runtime.Fired.Add(step.Id);
                    runtime.WaitingFor = string.Empty;

                    Note(
                        definition.Id,
                        $"skipped wait step {i + 1} ({step.Id}) on a won run",
                        true);

                    continue;
                }

                if (string.Equals(kind.Id, "sequence", StringComparison.OrdinalIgnoreCase))
                {
                    runtime.Fired.Add(step.Id);

                    List<string> targets = EventActionKinds.SequenceTargets(step);
                    int position = runtime.SequencePositions.TryGetValue(
                        step.Id,
                        out int started)
                        ? started
                        : 0;

                    for (int t = position; t < targets.Count; t++)
                    {
                        string target = targets[t];

                        if (string.Equals(
                                target,
                                definition.Id,
                                StringComparison.OrdinalIgnoreCase) ||
                            IsRunning(target))
                        {
                            continue;
                        }

                        if (TryStartFromEvent(
                                definition.Id,
                                target,
                                out string sequenceError))
                        {
                            context.TrackChild(target);
                            Note(definition.Id, $"started event '{target}'", true);
                        }
                        else
                        {
                            Note(
                                definition.Id,
                                $"event '{target}' not started: {sequenceError}",
                                false);
                        }
                    }

                    runtime.SequencePositions[step.Id] = targets.Count;
                    runtime.WaitingFor = string.Empty;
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

            foreach (EventParticipant participant in runtime.Participants)
            {
                EnsureParticipantProgress(definition, participant);
            }
        }

        private static void EnsureParticipantProgress(
            EventDefinition definition,
            EventParticipant participant)
        {
            if (participant == null)
            {
                return;
            }

            if (participant.Progress == null)
            {
                participant.Progress = new List<int>();
            }

            while (participant.Progress.Count < definition.Objectives.Count)
            {
                participant.Progress.Add(0);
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

            foreach (EventStep step in definition.Steps)
            {
                if (!IsFired(runtime, step) ||
                    !string.Equals(
                        step.Kind,
                        "spawn",
                        StringComparison.OrdinalIgnoreCase))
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

        //
        // Removes the spawn nodes the run created. Deleting the node
        // despawns its creatures and drops its queued respawns, so the
        // spawner itself is gone from the spawn database and not only
        // empty. The ids are in the state file, so this works after a
        // restart as well.
        //
        private static int RemoveSpawners(EventRuntime runtime)
        {
            int removed = 0;

            if (runtime == null || runtime.Spawners == null)
            {
                return 0;
            }

            foreach (string nodeId in runtime.Spawners)
            {
                if (string.IsNullOrWhiteSpace(nodeId))
                {
                    continue;
                }

                JsonSpawnerProxy proxy = JsonSpawnerEngine.GetProxy(nodeId);

                bool known =
                    JsonSpawnerEngine.Definitions.ContainsKey(nodeId) ||
                    proxy != null;

                JsonSpawnerEngine.DespawnNode(nodeId);
                JsonSpawnerEngine.DeleteNode(nodeId);

                if (proxy != null && !proxy.Deleted)
                {
                    proxy.Delete();
                }

                if (known)
                {
                    removed++;
                }
            }

            runtime.Spawners.Clear();
            return removed;
        }

        //
        // Stops the sub-events this run started with a run step. Every ending
        // of the parent calls this: stop, disable, restart, delete, fail,
        // expiry and win.
        //
        private static int StopChildren(string parentId, EventRuntime runtime)
        {
            if (runtime == null || runtime.Children == null)
            {
                return 0;
            }

            int stopped = 0;
            var children = new List<string>(runtime.Children);

            runtime.Children.Clear();

            foreach (string childId in children)
            {
                if (string.IsNullOrWhiteSpace(childId) || !IsRunning(childId))
                {
                    continue;
                }

                if (TryStop(childId, out string error))
                {
                    stopped++;
                    Note(parentId, $"stopped sub-event '{childId}'", true);
                }
                else
                {
                    Note(
                        parentId,
                        $"could not stop sub-event '{childId}': {error}",
                        false);
                }
            }

            return stopped;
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

                if (!pair.Value.Finished || pair.Value.PayoutPending)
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
                    RemoveSpawners(runtime);
                    StopChildren(id, runtime);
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

        //
        // Adds a line to the Recent activity list without a second console
        // echo. A subsystem that already prints its own console line (the
        // invasion abandoned-waypoint line) uses this so the operator sees
        // the detail in both places without duplicate output.
        //
        public static void LogActivity(string id, string message, bool ok)
        {
            AddLog(id, message, ok);
        }

        private static void Note(string id, string message, bool ok)
        {
            AddLog(id, message, ok);
            Console.WriteLine($"[Events] {id}: {message}");
        }

        private static void AddLog(string id, string message, bool ok)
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

            // won, expired, stopped, disabled, failed or invalid; empty while
            // running.
            public string Outcome = string.Empty;

            // Event id a wait step is paused on; empty when not waiting.
            public string WaitingFor = string.Empty;

            // True while a top-donor payout still needs its first ledger write.
            public bool PayoutPending;

            // True only while the finale is firing, so a kill caused by one
            // of its steps cannot start a second finale.
            public bool Completing;

            public readonly List<string> Fired = new List<string>();

            // One counter per objective, in document order.
            public readonly List<int> Progress = new List<int>();

            // Players who took part in the run, in the order they first did.
            // Serial and name; persisted so a restart keeps them.
            public readonly List<EventParticipant> Participants =
                new List<EventParticipant>();

            // Serials of what gate steps placed, so stop and the end of
            // the run can take them away again.
            public readonly List<int> Placed = new List<int>();

            // Ids of the spawn nodes spawner steps created, so stop and
            // the end of the run delete them too.
            public readonly List<string> Spawners = new List<string>();

            // Ids of the sub-events run steps started, so every ending of
            // the parent stops them too.
            public readonly List<string> Children = new List<string>();

            // Next target index per sequence step id, persisted so a
            // restart does not start the first event of a sequence again.
            public readonly Dictionary<string, int> SequencePositions =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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

            public string WaitingFor { get; set; } = string.Empty;

            public List<string> Participants { get; set; } =
                new List<string>();

            public List<EventParticipantStatus> ParticipantProgress { get; set; } =
                new List<EventParticipantStatus>();

            public List<EventObjectiveStatus> Objectives { get; set; } =
                new List<EventObjectiveStatus>();
        }

        public sealed class EventParticipantStatus
        {
            public int Serial { get; set; }

            public string Name { get; set; } = string.Empty;

            public List<int> Progress { get; set; } = new List<int>();

            public int TurnIns { get; set; }

            public int TurnInPoints { get; set; }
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

            public bool PayoutPending { get; set; }

            public string Outcome { get; set; } = string.Empty;

            // Non-null only while a wait step is paused on a target event.
            public string WaitingFor { get; set; }

            public List<string> FiredSteps { get; set; }

            // State files written before step ids stored fired indexes here.
            // LoadState maps them to the current document's step ids.
            public List<int> Fired { get; set; }

            public List<int> Progress { get; set; } = new List<int>();

            public List<int> Placed { get; set; } = new List<int>();

            public List<string> Spawners { get; set; } = new List<string>();

            public List<string> Children { get; set; } = new List<string>();

            public Dictionary<string, int> SequencePositions { get; set; }

            public List<EventParticipant> Participants { get; set; } =
                new List<EventParticipant>();
        }

        //
        // Returns whether the file was written. A caller that is about to hand
        // out a reward saves first and keeps the reward pending when the write
        // fails, so a crash cannot pay the same step twice.
        //
        internal static bool SaveState()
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
                            PayoutPending = pair.Value.PayoutPending,
                            Outcome = pair.Value.Outcome ?? string.Empty,
                            WaitingFor = string.IsNullOrEmpty(pair.Value.WaitingFor)
                                ? null
                                : pair.Value.WaitingFor,
                            FiredSteps = new List<string>(pair.Value.Fired),
                            Progress = new List<int>(pair.Value.Progress),
                            Placed = new List<int>(pair.Value.Placed),
                            Spawners = new List<string>(pair.Value.Spawners),
                            Children = new List<string>(pair.Value.Children),
                            SequencePositions = new Dictionary<string, int>(
                                pair.Value.SequencePositions,
                                StringComparer.OrdinalIgnoreCase),
                            Participants = new List<EventParticipant>(
                                pair.Value.Participants)
                        });
                }

                string path = StatePath;

                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));

                string temporary = path + ".tmp";

                File.WriteAllText(
                    temporary,
                    JsonSerializer.Serialize(
                        file,
                        new JsonSerializerOptions
                        {
                            WriteIndented = true,
                            DefaultIgnoreCondition =
                                JsonIgnoreCondition.WhenWritingNull
                        }));

                File.Move(temporary, path, true);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Events] could not write state: {ex.Message}");
                return false;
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
                        PayoutPending = entry.PayoutPending,
                        Outcome = entry.Outcome ?? string.Empty,
                        WaitingFor = entry.WaitingFor ?? string.Empty
                    };

                    if (entry.FiredSteps != null)
                    {
                        foreach (string id in entry.FiredSteps)
                        {
                            if (!string.IsNullOrWhiteSpace(id))
                            {
                                runtime.Fired.Add(id);
                            }
                        }
                    }
                    else if (entry.Fired != null && entry.Fired.Count > 0)
                    {
                        EventDefinition definition =
                            EventDefinitions.Load(entry.Id);

                        if (definition != null)
                        {
                            foreach (int index in entry.Fired)
                            {
                                if (index < 0 ||
                                    index >= definition.Steps.Count)
                                {
                                    continue;
                                }

                                string id = definition.Steps[index].Id;

                                if (!runtime.Fired.Contains(id))
                                {
                                    runtime.Fired.Add(id);
                                }
                            }
                        }
                    }

                    if (entry.Progress != null)
                    {
                        runtime.Progress.AddRange(entry.Progress);
                    }

                    if (entry.Placed != null)
                    {
                        runtime.Placed.AddRange(entry.Placed);
                    }

                    if (entry.Spawners != null)
                    {
                        foreach (string nodeId in entry.Spawners)
                        {
                            if (!string.IsNullOrWhiteSpace(nodeId))
                            {
                                runtime.Spawners.Add(nodeId);
                            }
                        }
                    }

                    if (entry.Children != null)
                    {
                        foreach (string childId in entry.Children)
                        {
                            if (!string.IsNullOrWhiteSpace(childId))
                            {
                                runtime.Children.Add(childId);
                            }
                        }
                    }

                    if (entry.SequencePositions != null)
                    {
                        foreach (KeyValuePair<string, int> sequence in entry.SequencePositions)
                        {
                            if (!string.IsNullOrWhiteSpace(sequence.Key))
                            {
                                runtime.SequencePositions[sequence.Key] = sequence.Value;
                            }
                        }
                    }

                    if (entry.Participants != null)
                    {
                        foreach (EventParticipant participant in entry.Participants)
                        {
                            if (participant != null)
                            {
                                runtime.Participants.Add(participant);
                            }
                        }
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
