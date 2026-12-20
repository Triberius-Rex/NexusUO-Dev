// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

using Server.Crucible.Content;
using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Events
{
    //
    // One kind of thing a step can do.
    //
    // This table is the vocabulary of the event system. The runtime, the
    // validator (EventDefinitions.Validate) and the editor palette
    // (/api/events/catalog) all read it, so adding an action is one entry
    // here and nothing else — no second switch to keep in step, which is
    // how the quest and behaviour vocabularies drifted.
    //
    // A kind that needs a new primitive of its own still needs code, but
    // it needs exactly one place to put it.
    //
    public sealed class EventActionKind
    {
        public string Id { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;

        public bool NeedsText { get; set; }

        // Text is shown and length-checked, but may be empty.
        public bool OptionalText { get; set; }

        public bool NeedsNode { get; set; }

        // An Encyclopedia item (reward) or any definition (gate).
        public bool NeedsItem { get; set; }

        public bool NeedsAmount { get; set; }

        public bool NeedsWhere { get; set; }

        // The id of another event document that a run step starts.
        public bool NeedsEvent { get; set; }

        // A list of event documents that a sequence step starts in order.
        public bool NeedsEvents { get; set; }

        // Needs the event to carry a collection block: the step places the
        // NPC that takes that collection's tokens.
        public bool NeedsCollection { get; set; }

        // Returns the line written to the event log.
        public Func<EventStep, EventActionContext, string> Run { get; set; }
    }

    //
    // What a step may do to the run it belongs to.
    //
    // Placed is the run's own list: EventEngine hands the runtime's list
    // in by reference, so anything a kind tracks here is exactly what the
    // state file remembers and what a stop or the end of the run removes.
    // A kind that places nothing simply ignores it.
    //
    //
    // One player who took part in a run. The serial is what the payout uses;
    // the name is kept because the state file is read after the run, when the
    // player may be offline.
    //
    public sealed class EventParticipant
    {
        public int Serial { get; set; }

        public string Name { get; set; } = string.Empty;

        // One counter per objective, in document order. Slay counts matching
        // kills, visit records an arrival (1), and quest records a finished
        // quest (1). Old state without this list loads as zeroes.
        public List<int> Progress { get; set; } = new List<int>();

        // Accepted collection turn-ins in this run, not lifetime totals.
        public int TurnIns { get; set; }

        public int TurnInPoints { get; set; }
    }

    public sealed class EventActionContext
    {
        public string EventId { get; set; } = string.Empty;

        public List<int> Placed { get; set; } = new List<int>();

        // Spawn nodes this step created for the run. The engine removes
        // every node in this list at a stop or the end of the run.
        public List<string> Spawners { get; set; } = new List<string>();

        // Sub-events this run started with a run step. The engine stops
        // them when this run ends for any reason.
        public List<string> Children { get; set; } = new List<string>();

        // The run's participants, handed in by reference like Placed, so a
        // reward step can pay only the players who took part.
        public List<EventParticipant> Participants { get; set; } =
            new List<EventParticipant>();

        // The occurrence and step firing now. A reward held for an offline
        // participant remembers both, so a restart cannot hold it twice.
        public DateTime OccurrenceStartUtc { get; set; }

        // True when the document repeats. A repeating document pays each
        // participant according to RewardRepeatLimit: 1 pays once per step,
        // 0 pays every repeat, a higher number caps repeated payouts.
        public bool Repeat { get; set; }

        public int RewardRepeatLimit { get; set; } = 1;

        public string StepId { get; set; } = string.Empty;

        public int StepIndex { get; set; }

        // Set by a fail step so the engine finishes the run as failed.
        public bool FailureRequested { get; set; }

        // Set by the next-to-last target of a sequence step: the step is
        // left unfired so the next tick starts the following target once
        // the waiting one stops.
        public bool KeepStepOpen { get; set; }

        public string SequenceWaitingFor { get; set; } = string.Empty;

        // Next target index per sequence step id, handed in by reference
        // so the run's state file remembers how far a sequence got.
        public Dictionary<string, int> SequencePositions { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void Track(Item item)
        {
            if (item != null)
            {
                Placed.Add(item.Serial.Value);
            }
        }

        public void Track(Mobile mobile)
        {
            if (mobile != null)
            {
                Placed.Add(mobile.Serial.Value);
            }
        }

        public void TrackSpawner(string nodeId)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                Spawners.Add(nodeId);
            }
        }

        public void TrackChild(string eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId))
            {
                return;
            }

            string id = eventId.Trim().ToLowerInvariant();

            foreach (string existing in Children)
            {
                if (string.Equals(existing, id, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            Children.Add(id);
        }
    }

    public static class EventActionKinds
    {
        // The validator and the editor palette both read this, so the
        // ceiling on a reward is one number rather than two.
        public const int MaxRewardAmount = 100;

        // The node id is derived from the event and step so a re-run
        // replaces its own node instead of stacking a second one beside it.
        private const string SpawnerNodePrefix = "evt-";

        private const int SpawnerRadius = 12;

        private const int SpawnerMinDelaySeconds = 30;

        private const int SpawnerMaxDelaySeconds = 60;

        private static readonly List<EventActionKind> _all =
            new List<EventActionKind>
            {
                new EventActionKind
                {
                    Id = "announce",
                    Label = "Announce",
                    Summary = "Broadcast one line to every online player.",
                    NeedsText = true,
                    Run = ExecuteAnnounce
                },
                new EventActionKind
                {
                    Id = "spawn",
                    Label = "Activate spawn group",
                    Summary = "Refill a JSON spawn node now instead of waiting " +
                              "for its timer to come due.",
                    NeedsNode = true,
                    Run = ExecuteSpawn
                },
                new EventActionKind
                {
                    Id = "clear",
                    Label = "Clear spawn group",
                    Summary = "Despawn everything a JSON spawn node currently owns.",
                    NeedsNode = true,
                    Run = ExecuteClear
                },
                new EventActionKind
                {
                    Id = "spawner",
                    Label = "Place a spawner",
                    Summary = "Create a temporary spawner for an Encyclopedia " +
                              "definition at a point. The run removes it when " +
                              "it stops or ends.",
                    NeedsItem = true,
                    NeedsAmount = true,
                    NeedsWhere = true,
                    Run = ExecuteSpawner
                },
                new EventActionKind
                {
                    Id = "run",
                    Label = "Run another event",
                    Summary = "Start another event document now. It runs on " +
                              "its own timeline. When this run ends for any " +
                              "reason, a still-running event it started stops " +
                              "too.",
                    NeedsEvent = true,
                    Run = ExecuteRun
                },
                new EventActionKind
                {
                    Id = "stop",
                    Label = "Stop another event",
                    Summary = "Stop another event document now, with the " +
                              "same cleanup as pressing Stop. Does nothing " +
                              "if that event is not running.",
                    NeedsEvent = true,
                    Run = ExecuteStop
                },
                new EventActionKind
                {
                    Id = "wait",
                    Label = "Wait for another event",
                    Summary = "Pause later steps until another event document " +
                              "is no longer running. Does nothing if that event " +
                              "is not running.",
                    NeedsEvent = true,
                    Run = ExecuteWait
                },
                new EventActionKind
                {
                    Id = "sequence",
                    Label = "Run a sequence of events",
                    Summary = "Start a list of event documents in order. Each " +
                              "one starts after the previous one is no longer " +
                              "running. When this run ends for any reason, a " +
                              "still-running event it started stops too.",
                    NeedsEvents = true,
                    Run = ExecuteSequence
                },
                new EventActionKind
                {
                    Id = "fail",
                    Label = "Fail the run",
                    Summary = "End the run now as failed. Optional text is " +
                              "broadcast first. Later steps do not run, and " +
                              "gates, event spawners and sub-events are " +
                              "removed. A won run skips fail steps.",
                    OptionalText = true,
                    Run = ExecuteFail
                },
                new EventActionKind
                {
                    Id = "gate",
                    Label = "Open a gate",
                    Summary = "Place an Encyclopedia definition at a point and " +
                              "leave it there for the run. A stop, or the end of " +
                              "the run, removes it.",
                    NeedsItem = true,
                    NeedsWhere = true,
                    Run = ExecuteGate
                },
                new EventActionKind
                {
                    Id = "collector",
                    Label = "Place a collector",
                    Summary = "Place the NPC that takes the collection's counted drops " +
                              "and trades them for its rewards. A stop, or the end " +
                              "of the run, removes it.",
                    NeedsWhere = true,
                    NeedsCollection = true,
                    Run = ExecuteCollector
                },
                new EventActionKind
                {
                    Id = "reward",
                    Label = "Reward participants",
                    Summary = "Give each player who took part in this run an " +
                              "amount of an Encyclopedia item definition. A " +
                              "participant who is offline receives it on sign-in.",
                    NeedsItem = true,
                    NeedsAmount = true,
                    Run = ExecuteReward
                }
            };

        public static IReadOnlyList<EventActionKind> All => _all;

        //
        // The event ids a sequence step names, trimmed, lower-case and
        // without repeats. Shared by the validator, the cycle check, the
        // content references, the runtime and the editor catalog.
        //
        public static List<string> SequenceTargets(EventStep step)
        {
            var targets = new List<string>();

            if (step == null || step.Events == null)
            {
                return targets;
            }

            foreach (string raw in step.Events)
            {
                string id = (raw ?? string.Empty).Trim().ToLowerInvariant();

                if (id.Length > 0 && !targets.Contains(id))
                {
                    targets.Add(id);
                }
            }

            return targets;
        }

        public static EventActionKind Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            foreach (EventActionKind kind in _all)
            {
                if (string.Equals(kind.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return kind;
                }
            }

            return null;
        }

        //
        // Hue 0x35 is the system-message yellow every shard already uses
        // for staff broadcasts; ascii is false-safe for the plain text the
        // editor writes.
        //
        private static string ExecuteAnnounce(EventStep step, EventActionContext context)
        {
            string text = step.Text ?? string.Empty;

            World.Broadcast(0x35, true, text);

            return "announced: " + text;
        }

        //
        // RespawnNode returns how many it removed before refilling, not
        // how many it placed, so the log line reports the rebuild rather
        // than a population count it does not have.
        //
        private static string ExecuteSpawn(EventStep step, EventActionContext context)
        {
            int removed = JsonSpawnerEngine.RespawnNode(step.Node);

            return $"activated '{step.Node}': rebuilt (removed {removed}, refilled)";
        }

        private static string ExecuteClear(EventStep step, EventActionContext context)
        {
            int count = JsonSpawnerEngine.DespawnNode(step.Node);

            return $"cleared '{step.Node}': {count} removed";
        }

        public static string SpawnerNodeId(string eventId, string stepId)
        {
            return SpawnerNodePrefix +
                   (eventId ?? string.Empty).Trim().ToLowerInvariant() +
                   "-" +
                   (stepId ?? string.Empty).Trim().ToLowerInvariant();
        }

        //
        // A spawner step owns its node for the run: the node is created
        // at the location the author gave, filled at once, and its id is
        // tracked on the run so a stop or the end of the run deletes the
        // node and every creature it still owns. The node is not left in
        // the spawn database after the event.
        //
        private static string ExecuteSpawner(
            EventStep step,
            EventActionContext context)
        {
            if (!EventLocations.TryParse(
                    step.Where,
                    out Point3D location,
                    out Map map,
                    out string locationError))
            {
                return $"spawner '{step.Item}' not placed: {locationError}";
            }

            string template = (step.Item ?? string.Empty).Trim();

            if (template.Length == 0 ||
                !DefinitionSpawner.TryFind(template, out string path) ||
                !File.Exists(path))
            {
                return $"spawner '{step.Item}' not placed: no such definition.";
            }

            int count = step.Amount < 1
                ? 1
                : Math.Min(step.Amount, MaxRewardAmount);

            string nodeId = SpawnerNodeId(context.EventId, context.StepId);

            RemoveSpawnerNode(nodeId);

            location = new Point3D(
                location.X,
                location.Y,
                map.GetAverageZ(location.X, location.Y));

            int radius = step.Radius > 0 ? step.Radius : SpawnerRadius;
            int minDelay = step.MinRespawnSeconds > 0
                ? step.MinRespawnSeconds
                : SpawnerMinDelaySeconds;
            int maxDelay = step.MaxRespawnSeconds > 0
                ? step.MaxRespawnSeconds
                : SpawnerMaxDelaySeconds;

            JsonSpawnerEngine.CreateNode(
                nodeId,
                location,
                map,
                radius);

            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    nodeId,
                    out SpawnDefinition definition) ||
                definition == null)
            {
                return $"spawner '{template}' not placed: the spawn node " +
                       "could not be created.";
            }

            definition.MinDelay = TimeSpan.FromSeconds(minDelay);
            definition.MaxDelay = TimeSpan.FromSeconds(maxDelay);
            definition.HomeRange = radius;
            definition.SpawnEntries = new List<SpawnEntry>
            {
                new SpawnEntry(template, count, count, 1)
            };

            JsonSpawnerEngine.RespawnNode(nodeId);
            JsonSpawnerEngine.ForceSaveDatabase();
            SpawnContentSource.Refresh(definition);
            context.TrackSpawner(nodeId);

            return $"placed spawner '{nodeId}': {count} x '{template}' " +
                   $"at {location} ({map.Name}), radius {radius}, respawn " +
                   $"{minDelay}-{maxDelay}s";
        }

        private static void RemoveSpawnerNode(string nodeId)
        {
            JsonSpawnerProxy proxy = JsonSpawnerEngine.GetProxy(nodeId);

            if (!JsonSpawnerEngine.Definitions.ContainsKey(nodeId) &&
                proxy == null)
            {
                return;
            }

            JsonSpawnerEngine.DespawnNode(nodeId);
            JsonSpawnerEngine.DeleteNode(nodeId);

            if (proxy != null && !proxy.Deleted)
            {
                proxy.Delete();
            }
        }

        //
        // A sub-event runs on its own timeline: its steps, participants and
        // placements belong to its own run. This run keeps the target id so
        // every ending of the parent stops the child too, including expiry and
        // a win. A running target is skipped instead of restarted, which also
        // breaks a reference cycle at the first link back to a live run.
        //
        private static string ExecuteRun(EventStep step, EventActionContext context)
        {
            string target = (step.Event ?? string.Empty).Trim().ToLowerInvariant();

            if (target.Length == 0)
            {
                return "event not started: no event id.";
            }

            if (string.Equals(
                    target,
                    context.EventId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return $"event '{target}' not started: it cannot run itself.";
            }

            if (EventEngine.IsRunning(target))
            {
                return $"event '{target}' not started: it is already running.";
            }

            if (!EventEngine.TryStartFromEvent(
                    context.EventId,
                    target,
                    out string error))
            {
                return $"event '{target}' not started: {error}";
            }

            context.TrackChild(target);

            return $"started event '{target}'";
        }

        //
        // The other half of composition: stop another event through the same
        // path an operator Stop uses, so its cleanup is identical. A target
        // that is not running does nothing, and stopping this run's own child
        // drops its Children entry so a later parent end does not stop it again.
        //
        private static string ExecuteStop(EventStep step, EventActionContext context)
        {
            string target = (step.Event ?? string.Empty).Trim().ToLowerInvariant();

            if (target.Length == 0)
            {
                return "event not stopped: no event id.";
            }

            if (string.Equals(
                    target,
                    context.EventId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return $"event '{target}' not stopped: it cannot stop itself.";
            }

            if (!EventEngine.IsRunning(target))
            {
                return $"event '{target}' not stopped: it is not running.";
            }

            if (!EventEngine.TryStop(target, out string error))
            {
                return $"event '{target}' not stopped: {error}";
            }

            context.Children.RemoveAll(
                id => string.Equals(id, target, StringComparison.OrdinalIgnoreCase));

            return $"stopped event '{target}'";
        }

        //
        // A sequence starts one event at a time. EventEngine.Evaluate holds
        // the step back while the previous target still runs, and this starts
        // the next target. The position is kept on the run so a restart picks
        // up at the next target instead of starting the first one again.
        //
        private static string ExecuteSequence(
            EventStep step,
            EventActionContext context)
        {
            List<string> targets = SequenceTargets(step);

            if (targets.Count == 0)
            {
                return "sequence skipped: no event id.";
            }

            if (!context.SequencePositions.TryGetValue(
                    step.Id,
                    out int position))
            {
                position = 0;
            }

            if (position < 0)
            {
                position = 0;
            }

            if (position >= targets.Count)
            {
                return $"sequence of {targets.Count} event(s) already started";
            }

            string target = targets[position];

            if (string.Equals(
                    target,
                    context.EventId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return $"event '{target}' not started: it cannot run itself.";
            }

            if (EventEngine.IsRunning(target))
            {
                return $"event '{target}' not started: it is already running.";
            }

            if (!EventEngine.TryStartFromEvent(
                    context.EventId,
                    target,
                    out string error))
            {
                return $"event '{target}' not started: {error}";
            }

            context.TrackChild(target);
            context.SequencePositions[step.Id] = position + 1;

            if (position + 1 < targets.Count)
            {
                context.KeepStepOpen = true;
                context.SequenceWaitingFor = target;
            }

            return $"started event '{target}' " +
                   $"({position + 1}/{targets.Count} in sequence)";
        }

        //
        // The wait step's pause happens in EventEngine.Evaluate before this
        // runs: while the target is running the timeline stops at this step.
        // This line runs once the target is no longer running.
        //
        private static string ExecuteWait(EventStep step, EventActionContext context)
        {
            string target = (step.Event ?? string.Empty).Trim().ToLowerInvariant();

            if (target.Length == 0)
            {
                return "wait skipped: no event id.";
            }

            if (string.Equals(
                    target,
                    context.EventId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return $"wait skipped: event '{target}' cannot wait for itself.";
            }

            return $"event '{target}' is not running; wait ended.";
        }

        //
        // A fail step is a failure condition on the timeline: the run fails
        // if it is still live when the step's minute arrives. The run then
        // ends at once as failed, not expired. A won run skips this step
        // in its finale.
        //
        private static string ExecuteFail(EventStep step, EventActionContext context)
        {
            context.FailureRequested = true;

            string text = (step.Text ?? string.Empty).Trim();

            if (text.Length == 0)
            {
                return "failed";
            }

            World.Broadcast(0x35, true, text);

            return "announced and failed: " + text;
        }

        //
        // The gate is the event's own placement: built once, moved to the
        // point the author gave, and remembered by serial so the run can
        // take it away again. The serial rather than the object is what
        // makes the cleanup survive a restart - the state file holds an
        // int, and World.FindItem/FindMobile resolve it in the new process.
        //
        private static string ExecuteGate(EventStep step, EventActionContext context)
        {
            if (!EventLocations.TryParse(
                    step.Where,
                    out Point3D location,
                    out Map map,
                    out string locationError))
            {
                return $"gate '{step.Item}' not opened: {locationError}";
            }

            if (!DefinitionSpawner.TryCreateDefinitionEntity(
                    step.Item,
                    out object entity,
                    out string error))
            {
                return $"gate '{step.Item}' not opened: no such definition.";
            }

            if (entity is Mobile creature)
            {
                creature.MoveToWorld(location, map);
                context.Track(creature);

                return $"opened gate '{step.Item}': {creature.GetType().Name} " +
                       $"at {location} ({map.Name})";
            }

            if (entity is Item item)
            {
                item.MoveToWorld(location, map);
                context.Track(item);

                return $"opened gate '{step.Item}': {item.GetType().Name} " +
                       $"at {location} ({map.Name})";
            }

            return $"gate '{step.Item}' built nothing" +
                   (string.IsNullOrEmpty(error) ? "." : ": " + error);
        }

        //
        // One build per item: a stackable reward goes in as one stack, a
        // reward that cannot stack goes in as copies, because setting
        // Amount above 1 on a non-stackable item describes a pile the item
        // does not have.
        //
        //
        // The collector is built rather than authored as a definition: its
        // only field is the event id, which is what makes one NPC class
        // serve every collection. It is tracked like a gate, so a stop or
        // the end of the run takes it away even after a restart.
        //
        private static string ExecuteCollector(
            EventStep step,
            EventActionContext context)
        {
            if (!EventLocations.TryParse(
                    step.Where,
                    out Point3D location,
                    out Map map,
                    out string locationError))
            {
                return $"collector not placed: {locationError}";
            }

            //
            // The location form carries no height, so a collector in a
            // building would otherwise stand in the floor at z = 0. Snap to
            // the surface at that spot.
            //
            location = new Point3D(
                location.X,
                location.Y,
                map.GetAverageZ(location.X, location.Y));

            EventDefinition definition = EventDefinitions.Load(context.EventId);

            if (definition == null ||
                definition.Collection == null ||
                !definition.Collection.IsConfigured)
            {
                return "collector not placed: the event has no collection.";
            }

            var collector = new EventCollector(definition.Id);

            collector.MoveToWorld(location, map);
            context.Track(collector);

            return $"placed the collector at {location} ({map.Name})";
        }

        private static string ExecuteReward(EventStep step, EventActionContext context)
        {
            int amount = step.Amount < 1 ? 1 : step.Amount;
            int rewarded = 0;
            int skipped = 0;
            int held = 0;

            List<EventParticipant> participants =
                context.Participants ?? new List<EventParticipant>();

            if (participants.Count == 0)
            {
                return $"no participants took part, so no '{step.Item}' " +
                       "was paid";
            }

            var eligible = new List<EventParticipant>();
            int required = Math.Max(1, step.MinProgress);

            foreach (EventParticipant participant in participants)
            {
                if (step.Objective > 0)
                {
                    int index = step.Objective - 1;
                    int progress = participant != null &&
                                   participant.Progress != null &&
                                   index >= 0 &&
                                   index < participant.Progress.Count
                        ? participant.Progress[index]
                        : 0;

                    if (progress < required)
                    {
                        continue;
                    }
                }

                eligible.Add(participant);
            }

            if (eligible.Count == 0 && step.Objective > 0)
            {
                return $"no participants reached progress {required} on " +
                       $"objective {step.Objective}, so no '{step.Item}' was paid";
            }

            int repeatSkipped = 0;

            if (context.Repeat)
            {
                for (int i = eligible.Count - 1; i >= 0; i--)
                {
                    if (eligible[i] == null)
                    {
                        eligible.RemoveAt(i);
                        continue;
                    }

                    if (context.RewardRepeatLimit > 0 &&
                        EventRewardPayouts.PaidBefore(
                            context.EventId,
                            context.StepId,
                            eligible[i].Serial,
                            context.OccurrenceStartUtc) >=
                        context.RewardRepeatLimit)
                    {
                        eligible.RemoveAt(i);
                        repeatSkipped++;
                    }
                }
            }

            if (eligible.Count == 0)
            {
                return repeatSkipped > 0
                    ? $"no '{step.Item}' was paid: {repeatSkipped} " +
                      "participant(s) reached the repeat cap"
                    : $"no '{step.Item}' was paid";
            }

            var fresh = new List<bool>(eligible.Count);

            foreach (EventParticipant participant in eligible)
            {
                fresh.Add(
                    EventRewardHolds.Hold(
                        context.EventId,
                        context.OccurrenceStartUtc,
                        context.StepId,
                        context.StepIndex,
                        participant,
                        step.Item,
                        amount));
            }

            int unrecorded = 0;

            //
            // Limit 0 pays on every repeat and never reads the ledger, so do
            // not write a row for each occurrence; the file would grow without
            // bound for a busy event that is meant to farm.
            //
            if (context.Repeat && context.RewardRepeatLimit > 0)
            {
                foreach (EventParticipant participant in eligible)
                {
                    if (!EventRewardPayouts.MarkPaid(
                            context.EventId,
                            context.StepId,
                            participant.Serial,
                            participant.Name,
                            context.OccurrenceStartUtc))
                    {
                        unrecorded++;
                    }
                }
            }

            //
            // Hold first, then save the fired step, then hand the items over.
            // A crash before the save finds the hold and runs this step again
            // without adding a second row; a crash after the save finds the
            // step fired and delivers the existing hold once.
            //
            bool saved = EventEngine.SaveState();

            for (int i = 0; i < eligible.Count; i++)
            {
                EventParticipant participant = eligible[i];
                Mobile player = World.FindMobile(participant.Serial);
                int delivered = 0;

                if (saved && IsOnlinePlayer(player))
                {
                    delivered = EventRewardHolds.Deliver(player, false);
                }

                if (delivered > 0)
                {
                    rewarded++;
                }

                bool waiting = EventRewardHolds.IsHeld(
                    context.EventId,
                    context.OccurrenceStartUtc,
                    context.StepId,
                    context.StepIndex,
                    participant.Serial,
                    step.Item);

                if (waiting)
                {
                    if (fresh[i] || delivered > 0)
                    {
                        held++;
                    }
                }
                else if (delivered == 0)
                {
                    skipped++;
                }
            }

            string line = $"rewarded {rewarded} participant(s) with {amount} x " +
                          $"'{step.Item}'";

            if (step.Objective > 0)
            {
                line += $" for objective {step.Objective} " +
                        $"(progress {required}+)";
            }

            if (held > 0)
            {
                line += $" ({held} held for next sign-in)";
            }

            if (skipped > 0)
            {
                line += $" ({skipped} not delivered)";
            }

            if (repeatSkipped > 0)
            {
                line += $" ({repeatSkipped} reached the repeat cap)";
            }

            if (unrecorded > 0)
            {
                line += $" ({unrecorded} paid row(s) not saved)";
            }

            return line;
        }

        private static bool IsOnlinePlayer(Mobile mobile)
        {
            return mobile != null &&
                   !mobile.Deleted &&
                   mobile.Player &&
                   mobile.NetState != null &&
                   mobile.Backpack != null;
        }
    }
}
