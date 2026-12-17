using System;
using System.Collections.Generic;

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

        public bool NeedsNode { get; set; }

        // An Encyclopedia item (reward) or any definition (gate).
        public bool NeedsItem { get; set; }

        public bool NeedsAmount { get; set; }

        public bool NeedsWhere { get; set; }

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

        // The run's participants, handed in by reference like Placed, so a
        // reward step can pay only the players who took part.
        public List<EventParticipant> Participants { get; set; } =
            new List<EventParticipant>();

        // The occurrence and step firing now. A reward held for an offline
        // participant remembers both, so a restart cannot hold it twice.
        public DateTime OccurrenceStartUtc { get; set; }

        public string StepId { get; set; } = string.Empty;

        public int StepIndex { get; set; }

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
    }

    public static class EventActionKinds
    {
        // The validator and the editor palette both read this, so the
        // ceiling on a reward is one number rather than two.
        public const int MaxRewardAmount = 100;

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

            foreach (EventParticipant participant in eligible)
            {
                Mobile player = World.FindMobile(participant.Serial);

                if (!IsOnlinePlayer(player))
                {
                    if (EventRewardHolds.Hold(
                            context.EventId,
                            context.OccurrenceStartUtc,
                            context.StepId,
                            context.StepIndex,
                            participant,
                            step.Item,
                            amount))
                    {
                        held++;
                    }

                    continue;
                }

                if (GiveToPlayer(player, step.Item, amount))
                {
                    rewarded++;
                }
                else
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

        private static bool GiveToPlayer(Mobile player, string definitionId, int amount)
        {
            int remaining = amount;
            bool delivered = false;

            while (remaining > 0)
            {
                if (!DefinitionSpawner.TryCreateDefinitionEntity(
                        definitionId,
                        out object entity,
                        out string error))
                {
                    return delivered;
                }

                if (entity is not Item item)
                {
                    if (entity is Mobile stray)
                    {
                        stray.Delete();
                    }

                    return delivered;
                }

                int take = item.Stackable ? remaining : 1;

                item.Amount = take;
                remaining -= take;

                if (!player.AddToBackpack(item))
                {
                    item.Delete();
                    return delivered;
                }

                delivered = true;
            }

            return delivered;
        }
    }
}
