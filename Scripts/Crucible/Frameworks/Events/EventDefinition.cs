// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.JsonSpawner;
using Server.Engines.Quests;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // One scheduled action inside an event.
    //
    // AtMinutes is relative to the start of the run, so the document
    // describes a timeline ("announce at 0, open the spawn at 0, clear it
    // at 120") rather than a sequence of delays. That survives a restart:
    // a step whose time has already passed is either caught up or skipped
    // by EventEngine, without replaying the ones before it.
    //
    public sealed class EventStep
    {
        // Stable identity for the run's fired set. The editor generates it
        // for new steps; Parse fills a deterministic fallback for a legacy
        // document without ids, and Save writes it into the document.
        public string Id { get; set; } = string.Empty;

        public int AtMinutes { get; set; }

        public string Kind { get; set; } = string.Empty;

        // "skip" (default) or "run": what Evaluate does when the step is
        // found more than GraceMinutes late, for example after a restart.
        public string Missed { get; set; } = "skip";

        public string Text { get; set; } = string.Empty;

        public string Node { get; set; } = string.Empty;

        // An Encyclopedia definition id: the item a reward hands out, or
        // the thing a gate places in the world.
        public string Item { get; set; } = string.Empty;

        public int Amount { get; set; } = 1;

        // "x,y" or "x,y,map"; the map defaults to Felucca.
        public string Where { get; set; } = string.Empty;

        // Run steps only: the id of another event document to start.
        public string Event { get; set; } = string.Empty;

        // Reward steps only: 1-based objective number whose contributors are
        // paid, and the minimum personal progress each contributor needs.
        // Zero means all participants, as before per-player progress existed.
        public int Objective { get; set; }

        public int MinProgress { get; set; } = 1;

        // Sequence steps only: event documents started in order, each one
        // after the previous one is no longer running.
        public List<string> Events { get; set; } = new List<string>();

        // Spawner steps only: node radius in tiles; 0 keeps the default 12.
        public int Radius { get; set; }

        // Spawner steps only: respawn delay in seconds; 0 and 0 keep the
        // default 30-60.
        public int MinRespawnSeconds { get; set; }

        public int MaxRespawnSeconds { get; set; }
    }

    //
    // An event document, as authored in Encyclopedia/events/<id>.json.
    //
    // The same {"kind": "event"} tag the quest store uses keeps the two
    // loaders apart if they are ever pointed at the same folder; today
    // events live in their own subfolder so a quest scan, which only
    // reads the folder root, never sees one.
    //
    public sealed class EventDefinition
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        // Empty means "manual start only"; there is no all-day event.
        public DateTime StartUtc { get; set; } = DateTime.MinValue;

        public int DurationMinutes { get; set; } = 60;

        // 0 runs once. Otherwise the timeline repeats every
        // DurationMinutes + RepeatMinutes, which is what turns a document
        // into a daily or weekly fixture without a second concept.
        public int RepeatMinutes { get; set; }

        // For a repeating document: how many occurrences may pay one
        // participant for the same reward step. 1 pays once (default),
        // 0 pays every repeat (farming allowed), a higher number caps it.
        public int RewardRepeatLimit { get; set; } = 1;

        public bool Enabled { get; set; } = true;

        // Broadcast when every objective is met; empty means the log line
        // in the console is the only notice.
        public string CompletionText { get; set; } = string.Empty;

        // Empty means the run ends on its clock. Otherwise the last
        // objective met ends it instead, and the rest of the timeline
        // runs immediately as the finale.
        public List<EventObjective> Objectives { get; } = new List<EventObjective>();

        public List<EventStep> Steps { get; } = new List<EventStep>();

        // Null when the event runs no collection. Present but with no item
        // is an error, because a collector would have nothing to take.
        public EventCollection Collection { get; set; }

        public string FilePath { get; set; } = string.Empty;

        public DateTime WrittenUtc { get; set; }

        public bool IsManual => StartUtc == DateTime.MinValue;
    }

    //
    // Reads and validates event documents out of Encyclopedia/events/.
    //
    // Cache-by-write-time for the same reason the quest store does it: a
    // text editor save is picked up without a restart, and the web editor
    // calls Reload() after it writes.
    //
    public static class EventDefinitions
    {
        public const int MaxSteps = 64;

        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        private static readonly Regex StepIdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.Compiled);

        private static readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class CacheEntry
        {
            public DateTime Written;
            public EventDefinition Definition;
        }

        public static string Directory =>
            Path.Combine(Core.BaseDirectory, "Encyclopedia", "events");

        public static List<EventDefinition> All()
        {
            var definitions = new List<EventDefinition>();

            if (!System.IO.Directory.Exists(Directory))
            {
                return definitions;
            }

            foreach (string file in
                     System.IO.Directory.GetFiles(Directory, "*.json"))
            {
                EventDefinition definition =
                    Load(Path.GetFileNameWithoutExtension(file));

                if (definition != null)
                {
                    definitions.Add(definition);
                }
            }

            definitions.Sort(
                (a, b) => string.Compare(
                    a.Name,
                    b.Name,
                    StringComparison.OrdinalIgnoreCase));

            return definitions;
        }

        public static EventDefinition Load(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            id = id.Trim().ToLowerInvariant();

            string path = Path.Combine(Directory, id + ".json");

            if (!File.Exists(path))
            {
                return null;
            }

            DateTime written = File.GetLastWriteTimeUtc(path);

            if (_cache.TryGetValue(id, out CacheEntry cached) &&
                cached.Written == written)
            {
                return cached.Definition;
            }

            EventDefinition definition = null;

            try
            {
                using JsonDocument document =
                    JsonDocument.Parse(File.ReadAllText(path));

                JsonElement root = document.RootElement;

                if (!Same(StringOf(root, "kind"), "event"))
                {
                    _cache[id] = new CacheEntry
                    {
                        Written = written,
                        Definition = null
                    };

                    return null;
                }

                definition = Parse(root, id, out string error);

                if (error != null)
                {
                    Console.WriteLine($"[Events] '{id}' rejected: {error}");
                    definition = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Events] '{id}' could not be read: {ex.Message}");

                definition = null;
            }

            if (definition != null)
            {
                definition.FilePath = path;
                definition.WrittenUtc = written;
            }

            _cache[id] = new CacheEntry
            {
                Written = written,
                Definition = definition
            };

            return definition;
        }

        public static void Reload()
        {
            _cache.Clear();
        }

        //
        // Issues that make a document unusable are returned with a leading
        // "error:" so callers can tell them from the notes. Saving refuses
        // an unusable document; running one was already refused at load.
        //
        public static List<string> Validate(EventDefinition definition)
        {
            var issues = new List<string>();

            if (definition == null)
            {
                issues.Add("error: document is null.");
                return issues;
            }

            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                issues.Add("error: name is required.");
            }
            else if (definition.Name.Length > 120)
            {
                issues.Add("error: name is longer than 120 characters.");
            }

            if (definition.Description != null &&
                definition.Description.Length > 4000)
            {
                issues.Add("error: description is longer than 4000 characters.");
            }

            if (definition.DurationMinutes < 1 ||
                definition.DurationMinutes > 10080)
            {
                issues.Add("error: duration must be between 1 and 10080 minutes.");
            }

            if (definition.RepeatMinutes < 0 ||
                definition.RepeatMinutes > 10080)
            {
                issues.Add("error: repeat must be between 0 and 10080 minutes.");
            }

            if (definition.RewardRepeatLimit < 0 ||
                definition.RewardRepeatLimit > 10000)
            {
                issues.Add(
                    "error: reward repeat cap must be between 0 and 10000.");
            }

            if (definition.Steps.Count == 0)
            {
                issues.Add("note: the event has no steps, so it will only log its start.");
            }

            if (definition.Steps.Count > MaxSteps)
            {
                issues.Add($"error: an event may have at most {MaxSteps} steps.");
            }

            var seenStepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasRewardStep = false;

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];

                if (!StepIdPattern.IsMatch(step.Id ?? string.Empty))
                {
                    issues.Add(
                        $"error: step {i + 1} id must be 1-64 characters of " +
                        "a-z, 0-9, '-' or '_', starting with a letter or digit.");
                }
                else if (!seenStepIds.Add(step.Id))
                {
                    issues.Add(
                        $"error: step {i + 1} id '{step.Id}' is used more " +
                        "than once.");
                }

                if (!string.Equals(
                        step.Missed,
                        "skip",
                        StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(
                        step.Missed,
                        "run",
                        StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add(
                        $"error: step {i + 1} missed must be 'skip' or " +
                        "'run'.");
                }

                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    issues.Add($"error: step {i + 1} uses unknown kind '{step.Kind}'.");
                    continue;
                }

                if (step.AtMinutes < 0 ||
                    step.AtMinutes > definition.DurationMinutes)
                {
                    issues.Add(
                        $"error: step {i + 1} is at {step.AtMinutes} minutes, " +
                        $"outside 0-{definition.DurationMinutes}.");
                }

                if (kind.NeedsText &&
                    string.IsNullOrWhiteSpace(step.Text))
                {
                    issues.Add($"error: step {i + 1} ({kind.Id}) needs text.");
                }

                if ((kind.NeedsText || kind.OptionalText) &&
                    step.Text != null &&
                    step.Text.Length > 1000)
                {
                    issues.Add($"error: step {i + 1} text is longer than 1000 characters.");
                }

                if (kind.NeedsNode &&
                    string.IsNullOrWhiteSpace(step.Node))
                {
                    issues.Add($"error: step {i + 1} ({kind.Id}) needs a spawn node id.");
                }

                // Node existence can only be checked once the spawn engine
                // has its database; before that the check is skipped rather
                // than reported as a failure.
                if (kind.NeedsNode &&
                    !string.IsNullOrWhiteSpace(step.Node) &&
                    JsonSpawnerEngine.Definitions.Count > 0 &&
                    !JsonSpawnerEngine.Definitions.ContainsKey(step.Node))
                {
                    issues.Add(
                        $"error: step {i + 1} names spawn node '{step.Node}', " +
                        "which is not in the spawn database.");
                }

                if (kind.NeedsItem)
                {
                    if (string.IsNullOrWhiteSpace(step.Item))
                    {
                        issues.Add(
                            $"error: step {i + 1} ({kind.Id}) needs a definition id.");
                    }
                    else if (!DefinitionSpawner.TryFind(step.Item, out string path) ||
                             !File.Exists(path))
                    {
                        issues.Add(
                            $"error: step {i + 1} names definition '{step.Item}', " +
                            "which is not in Encyclopedia/.");
                    }
                    else if (string.Equals(
                                 kind.Id,
                                 "reward",
                                 StringComparison.OrdinalIgnoreCase) &&
                             !DefinitionSpawner.IsItemDefinition(path))
                    {
                        issues.Add(
                            $"error: step {i + 1} reward '{step.Item}' is not an " +
                            "item definition.");
                    }
                    else if (!string.Equals(
                                 kind.Id,
                                 "reward",
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        string definitionKind = DefinitionSpawner.DefinitionKind(step.Item);

                        if (definitionKind != "item" &&
                            definitionKind != "creature")
                        {
                            issues.Add(
                                $"error: step {i + 1} names '{step.Item}', which " +
                                "is not an item or creature definition.");
                        }
                    }
                }

                if (kind.NeedsEvent)
                {
                    if (string.IsNullOrWhiteSpace(step.Event))
                    {
                        issues.Add(
                            $"error: step {i + 1} ({kind.Id}) needs an event id.");
                    }
                    else if (string.Equals(
                                 step.Event.Trim(),
                                 definition.Id,
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        issues.Add(
                            $"error: step {i + 1} ({kind.Id}) cannot name the " +
                            "event itself.");
                    }
                    else if (!EventDefinitions.IsValidId(step.Event.Trim()) ||
                             EventDefinitions.Load(step.Event) == null)
                    {
                        issues.Add(
                            $"error: step {i + 1} names event '{step.Event}', " +
                            "which is not in Encyclopedia/events/.");
                    }
                }

                if (kind.NeedsEvents)
                {
                    List<string> targets = EventActionKinds.SequenceTargets(step);

                    if (targets.Count == 0)
                    {
                        issues.Add(
                            $"error: step {i + 1} (sequence) needs at least " +
                            "one event id.");
                    }

                    foreach (string target in targets)
                    {
                        if (string.Equals(
                                target,
                                definition.Id,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            issues.Add(
                                $"error: step {i + 1} (sequence) cannot name " +
                                "the event itself.");
                        }
                        else if (!EventDefinitions.IsValidId(target) ||
                                 EventDefinitions.Load(target) == null)
                        {
                            issues.Add(
                                $"error: step {i + 1} names event '{target}', " +
                                "which is not in Encyclopedia/events/.");
                        }
                    }
                }

                if (string.Equals(
                        kind.Id,
                        "spawner",
                        StringComparison.OrdinalIgnoreCase))
                {
                    if (step.Radius != 0 && (step.Radius < 1 || step.Radius > 30))
                    {
                        issues.Add(
                            $"error: step {i + 1} radius must be between 1 and 30.");
                    }

                    if ((step.MinRespawnSeconds == 0) !=
                        (step.MaxRespawnSeconds == 0))
                    {
                        issues.Add(
                            $"error: step {i + 1} needs both minRespawnSeconds " +
                            "and maxRespawnSeconds, or neither.");
                    }
                    else if (step.MinRespawnSeconds != 0 &&
                             (step.MinRespawnSeconds < 5 ||
                              step.MaxRespawnSeconds > 3600 ||
                              step.MaxRespawnSeconds < step.MinRespawnSeconds))
                    {
                        issues.Add(
                            $"error: step {i + 1} respawn seconds must satisfy " +
                            "5 <= minRespawnSeconds <= maxRespawnSeconds <= 3600.");
                    }
                }
                else if (step.Radius != 0 ||
                         step.MinRespawnSeconds != 0 ||
                         step.MaxRespawnSeconds != 0)
                {
                    issues.Add(
                        $"error: step {i + 1} radius and respawn seconds only " +
                        "apply to spawner steps.");
                }

                if (kind.NeedsCollection &&
                    (definition.Collection == null ||
                     !definition.Collection.IsConfigured))
                {
                    issues.Add(
                        $"error: step {i + 1} ({kind.Id}) needs the event to " +
                        "carry a collection.");
                }

                if (kind.NeedsAmount &&
                    (step.Amount < 1 ||
                     step.Amount > EventActionKinds.MaxRewardAmount))
                {
                    issues.Add(
                        $"error: step {i + 1} amount must be between 1 and " +
                        $"{EventActionKinds.MaxRewardAmount}.");
                }

                if (string.Equals(
                        kind.Id,
                        "reward",
                        StringComparison.OrdinalIgnoreCase))
                {
                    hasRewardStep = true;

                    if (step.Objective < 0 ||
                        step.Objective > definition.Objectives.Count)
                    {
                        issues.Add(
                            definition.Objectives.Count == 0
                                ? $"error: step {i + 1} objective must be 0; " +
                                  "the event has no objectives."
                                : $"error: step {i + 1} objective must be " +
                                  $"between 1 and {definition.Objectives.Count}.");
                    }

                    if (step.Objective <= 0 && step.MinProgress != 1)
                    {
                        issues.Add(
                            $"error: step {i + 1} minProgress needs an " +
                            "objective.");
                    }
                    else if (step.Objective > 0 &&
                             (step.MinProgress < 1 ||
                              step.MinProgress >
                                  EventActionKinds.MaxRewardAmount))
                    {
                        issues.Add(
                            $"error: step {i + 1} minProgress must be " +
                            $"between 1 and {EventActionKinds.MaxRewardAmount}.");
                    }
                }
                else if (step.Objective != 0 || step.MinProgress != 1)
                {
                    issues.Add(
                        $"error: step {i + 1} objective and minProgress " +
                        "only apply to reward steps.");
                }

                if (kind.NeedsWhere)
                {
                    if (string.IsNullOrWhiteSpace(step.Where))
                    {
                        issues.Add(
                            $"error: step {i + 1} ({kind.Id}) needs a location " +
                            "('x,y' or 'x,y,map').");
                    }
                    else if (!EventLocations.TryParse(
                                 step.Where,
                                 out _,
                                 out _,
                                 out string whereError))
                    {
                        issues.Add($"error: step {i + 1}: {whereError}");
                    }
                }
            }

            if (hasRewardStep && definition.RepeatMinutes > 0)
            {
                if (definition.RewardRepeatLimit == 0)
                {
                    issues.Add(
                        "note: repeat is greater than 0, so reward steps are " +
                        "paid on every repeat (farming allowed).");
                }
                else if (definition.RewardRepeatLimit == 1)
                {
                    issues.Add(
                        "note: repeat is greater than 0, so each participant is " +
                        "paid at most once for each reward step.");
                }
                else
                {
                    issues.Add(
                        "note: repeat is greater than 0, so each participant is " +
                        $"paid at most {definition.RewardRepeatLimit} times for " +
                        "each reward step.");
                }
            }

            if (definition.Objectives.Count > EventObjectiveKinds.MaxObjectives)
            {
                issues.Add(
                    $"error: an event may have at most " +
                    $"{EventObjectiveKinds.MaxObjectives} objectives.");
            }

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                EventObjective objective = definition.Objectives[i];
                string label = $"objective {i + 1}";

                EventObjectiveKind kind = EventObjectiveKinds.Find(objective.Kind);

                if (kind == null)
                {
                    issues.Add($"error: {label} uses unknown kind '{objective.Kind}'.");
                    continue;
                }

                if (objective.Amount < 1 ||
                    objective.Amount > EventActionKinds.MaxRewardAmount)
                {
                    issues.Add(
                        $"error: {label} amount must be between 1 and " +
                        $"{EventActionKinds.MaxRewardAmount}.");
                }

                if (string.Equals(
                        kind.Id,
                        "visit",
                        StringComparison.OrdinalIgnoreCase) &&
                    objective.Amount > 1)
                {
                    issues.Add(
                        $"error: {label} (visit) needs amount 1; " +
                        "a visit is met by one online player.");
                }

                if (kind.NeedsTarget)
                {
                    if (string.IsNullOrWhiteSpace(objective.DefinitionId) &&
                        string.IsNullOrWhiteSpace(objective.TypeName))
                    {
                        issues.Add(
                            $"error: {label} ({kind.Id}) needs a creature " +
                            "definition or a type.");
                    }
                    else if (!string.IsNullOrWhiteSpace(objective.DefinitionId))
                    {
                        if (!QuestDefinitions.TryResolveDefinition(
                                objective.DefinitionId,
                                out _,
                                out string baseType,
                                out string targetError))
                        {
                            issues.Add($"error: {label}: {targetError}");
                        }
                        else if (!string.IsNullOrWhiteSpace(baseType))
                        {
                            Type type = ScriptCompiler.FindTypeByName(baseType);

                            if (type == null)
                            {
                                issues.Add(
                                    $"error: {label}: base type '{baseType}' of " +
                                    $"definition '{objective.DefinitionId}' does " +
                                    "not resolve.");
                            }
                            else if (!typeof(BaseCreature).IsAssignableFrom(type))
                            {
                                issues.Add(
                                    $"error: {label}: definition " +
                                    $"'{objective.DefinitionId}' is not a creature.");
                            }
                        }
                    }
                    else if (objective.TargetType == null)
                    {
                        issues.Add(
                            $"error: {label}: type '{objective.TypeName}' is unknown.");
                    }
                    else if (!typeof(BaseCreature)
                                 .IsAssignableFrom(objective.TargetType))
                    {
                        issues.Add(
                            $"error: {label}: type '{objective.TypeName}' is not a " +
                            "BaseCreature.");
                    }
                }

                if (kind.NeedsQuest)
                {
                    if (string.IsNullOrWhiteSpace(objective.Quest))
                    {
                        issues.Add(
                            $"error: {label} ({kind.Id}) needs a quest id.");
                    }
                    else if (QuestDefinitions.Load(objective.Quest) == null)
                    {
                        issues.Add(
                            $"error: {label}: quest '{objective.Quest}' does " +
                            "not exist in the encyclopedia.");
                    }
                }

                if (kind.NeedsPlace)
                {
                    if (string.IsNullOrWhiteSpace(objective.Region) &&
                        string.IsNullOrWhiteSpace(objective.Location))
                    {
                        issues.Add(
                            $"error: {label} ({kind.Id}) needs a region or a " +
                            "location.");
                    }

                    if (!string.IsNullOrWhiteSpace(objective.Region) &&
                        !QuestHelper.ValidateRegion(objective.Region))
                    {
                        issues.Add(
                            $"error: {label}: '{objective.Region}' is not a " +
                            "loaded region name.");
                    }

                    if (!string.IsNullOrWhiteSpace(objective.Location) &&
                        !EventLocations.TryParse(
                            objective.Location,
                            out _,
                            out _,
                            out string placeError))
                    {
                        issues.Add($"error: {label}: {placeError}");
                    }

                    if (objective.Radius < 1 || objective.Radius > 64)
                    {
                        issues.Add($"error: {label}: radius must be 1-64.");
                    }
                }
            }

            if (definition.Collection != null &&
                definition.Collection.IsConfigured)
            {
                EventCollection collection = definition.Collection;

                if (collection.Drops.Count > EventCollection.MaxDrops)
                {
                    issues.Add(
                        "error: a collection may have at most " +
                        $"{EventCollection.MaxDrops} drops.");
                }

                bool turnInDrop = false;

                foreach (EventCollectionDrop drop in collection.Drops)
                {
                    if (drop == null || !drop.IsConfigured)
                    {
                        continue;
                    }

                    turnInDrop |= drop.TurnIn;

                    if (!EventCollection.IsValidItem(
                            drop.Item,
                            out string dropReason))
                    {
                        issues.Add(
                            $"error: collection item '{drop.Item}' {dropReason}");
                    }

                    if (drop.Chance < EventCollection.MinChance ||
                        drop.Chance > 1.0)
                    {
                        issues.Add(
                            $"error: collection chance for '{drop.Item}' must " +
                            $"be between {EventCollection.MinChance} and 1.");
                    }

                    if (drop.Points < 1 ||
                        drop.Points > EventCollection.MaxPrizePoints)
                    {
                        issues.Add(
                            $"error: points for '{drop.Item}' must be between " +
                            $"1 and {EventCollection.MaxPrizePoints}.");
                    }
                }

                if (!turnInDrop && !collection.HasPets)
                {
                    issues.Add(
                        "note: no collection drop counts toward the reward, " +
                        "so the collector has nothing to take.");
                }

                if (collection.Required < 1 ||
                    collection.Required > EventCollection.MaxRequired)
                {
                    issues.Add(
                        "error: collection reward cost must be between 1 and " +
                        $"{EventCollection.MaxRequired}.");
                }

                if (collection.DropCooldownSeconds < 0 ||
                    collection.DropCooldownSeconds > EventCollection.MaxDropCooldownSeconds)
                {
                    issues.Add(
                        "error: collection drop cooldown must be between 0 and " +
                        $"{EventCollection.MaxDropCooldownSeconds} seconds.");
                }

                if (collection.DailyDropCap < 0 ||
                    collection.DailyDropCap > EventCollection.MaxDailyDropCap)
                {
                    issues.Add(
                        "error: collection daily drop cap must be between 0 and " +
                        $"{EventCollection.MaxDailyDropCap}.");
                }

                if (!string.IsNullOrWhiteSpace(collection.Map) &&
                    !MapExists(collection.Map))
                {
                    issues.Add(
                        $"error: collection facet '{collection.Map}' is not a " +
                        "loaded map.");
                }

                if (collection.Regions.Count > EventCollection.MaxRegions)
                {
                    issues.Add(
                        "error: a collection may name at most " +
                        $"{EventCollection.MaxRegions} regions.");
                }

                foreach (string name in collection.Regions)
                {
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    if (!RegionExists(name))
                    {
                        issues.Add(
                            $"error: collection region '{name}' is not a " +
                            "loaded region name.");
                    }
                }

                List<EventPrize> prizes = collection.RewardOptions.ToList();

                if (prizes.Count == 0)
                {
                    issues.Add(
                        "error: a collection needs at least one reward.");
                }
                else if (prizes.Count > EventCollection.MaxRewards)
                {
                    issues.Add(
                        "error: a collection may have at most " +
                        $"{EventCollection.MaxRewards} rewards.");
                }

                foreach (EventPrize prize in prizes)
                {
                    if (!EventCollection.IsValidItem(
                            prize.Item,
                            out string rewardReason))
                    {
                        issues.Add(
                            $"error: collection reward '{prize.Item}' {rewardReason}");
                    }

                    if (prize.Points < 1 ||
                        prize.Points > EventCollection.MaxPrizePoints)
                    {
                        issues.Add(
                            $"error: collection reward '{prize.Item}' must " +
                            $"cost between 1 and {EventCollection.MaxPrizePoints} " +
                            "points.");
                    }
                }

                if (collection.Pets.Count > EventCollection.MaxPets)
                {
                    issues.Add(
                        "error: a collection may take at most " +
                        $"{EventCollection.MaxPets} kinds of pet.");
                }

                foreach (EventPet pet in collection.Pets)
                {
                    if (pet == null || !pet.IsConfigured)
                    {
                        continue;
                    }

                    if (!EventCollection.IsValidCreature(
                            pet.Type,
                            out string petReason))
                    {
                        issues.Add(
                            $"error: collection pet '{pet.Type}' {petReason}");
                    }

                    if (pet.Points < 1 ||
                        pet.Points > EventCollection.MaxPrizePoints)
                    {
                        issues.Add(
                            $"error: points for pet '{pet.Type}' must be " +
                            $"between 1 and {EventCollection.MaxPrizePoints}.");
                    }
                }

                //
                // The end-of-run payout: at most five item names, in rank
                // order. Each one is checked the same way a prize is, because
                // the payout builds it with the same code.
                //
                int topCount = 0;

                foreach (string topItem in collection.TopPrizes)
                {
                    if (string.IsNullOrWhiteSpace(topItem))
                    {
                        continue;
                    }

                    topCount++;

                    if (!EventCollection.IsValidItem(
                            topItem,
                            out string topReason))
                    {
                        issues.Add(
                            $"error: top donor prize '{topItem}' {topReason}");
                    }
                }

                if (topCount > EventCollection.MaxTopPrizes)
                {
                    issues.Add(
                        "error: a collection may name at most " +
                        $"{EventCollection.MaxTopPrizes} top donor prizes.");
                }

                bool collector = false;

                foreach (EventStep step in definition.Steps)
                {
                    if (string.Equals(
                            step.Kind,
                            "collector",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        collector = true;
                        break;
                    }
                }

                if (!collector)
                {
                    issues.Add(
                        "note: the collection has no 'collector' step, so its " +
                        "tokens have nowhere to be turned in.");
                }
            }
            else if (definition.Collection != null)
            {
                issues.Add(
                    "error: a collection needs at least one item definition id.");
            }

            ValidateEventCycles(definition, issues);

            return issues;
        }

        //
        // Refuses an indirect cycle through event references (run and stop
        // steps). The per-step checks already catch a missing target and a
        // self-reference; this catches a loop across two or more documents
        // before it can be written to disk.
        //
        private static void ValidateEventCycles(
            EventDefinition definition,
            List<string> issues)
        {
            string start = (definition.Id ?? string.Empty).Trim().ToLowerInvariant();

            if (start.Length == 0)
            {
                return;
            }

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];
                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    continue;
                }

                foreach (string target in EventTargetsOf(step, kind))
                {
                    if (target.Length == 0 ||
                        string.Equals(target, start, StringComparison.OrdinalIgnoreCase) ||
                        !IsValidId(target) ||
                        Load(target) == null)
                    {
                        continue;
                    }

                    var path = new List<string> { start };
                    var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (ReachesEvent(target, start, path, visited))
                    {
                        issues.Add(
                            $"error: step {i + 1} ({kind.Id}) makes an event " +
                            $"cycle: {string.Join(" -> ", path)}.");
                    }
                }
            }
        }

        private static IEnumerable<string> EventTargetsOf(
            EventStep step,
            EventActionKind kind)
        {
            if (kind.NeedsEvent && !string.IsNullOrWhiteSpace(step.Event))
            {
                string target = step.Event.Trim().ToLowerInvariant();

                if (target.Length > 0)
                {
                    yield return target;
                }
            }

            if (kind.NeedsEvents)
            {
                foreach (string target in EventActionKinds.SequenceTargets(step))
                {
                    yield return target;
                }
            }
        }

        private static bool ReachesEvent(
            string current,
            string goal,
            List<string> path,
            HashSet<string> visited)
        {
            string id = (current ?? string.Empty).Trim().ToLowerInvariant();

            if (id.Length == 0)
            {
                return false;
            }

            if (string.Equals(id, goal, StringComparison.OrdinalIgnoreCase))
            {
                path.Add(id);
                return true;
            }

            if (!visited.Add(id))
            {
                return false;
            }

            EventDefinition target = Load(id);

            if (target == null)
            {
                return false;
            }

            path.Add(id);

            foreach (EventStep step in target.Steps)
            {
                EventActionKind kind = EventActionKinds.Find(step.Kind);

                if (kind == null)
                {
                    continue;
                }

                foreach (string next in EventTargetsOf(step, kind))
                {
                    if (ReachesEvent(next, goal, path, visited))
                    {
                        return true;
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
            return false;
        }

        public static bool HasErrors(List<string> issues)
        {
            foreach (string issue in issues)
            {
                if (issue.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        //
        // Writes the canonical document shape. Utf8JsonWriter with
        // Indented keeps the file diffable and means the editor, a hand
        // edit, and a re-save all produce the same bytes.
        //
        public static string Serialize(EventDefinition definition)
        {
            using var stream = new MemoryStream();

            using (var writer = new Utf8JsonWriter(
                       stream,
                       new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();

                writer.WriteString("kind", "event");
                writer.WriteString("id", definition.Id);
                writer.WriteString("name", definition.Name);
                writer.WriteString("description", definition.Description ?? string.Empty);

                if (!string.IsNullOrWhiteSpace(definition.CompletionText))
                {
                    writer.WriteString("complete", definition.CompletionText);
                }

                if (!definition.IsManual)
                {
                    writer.WriteString(
                        "startUtc",
                        definition.StartUtc.ToString(
                            "yyyy-MM-dd'T'HH:mm:ss'Z'",
                            CultureInfo.InvariantCulture));
                }

                writer.WriteNumber("durationMinutes", definition.DurationMinutes);
                writer.WriteNumber("repeatMinutes", definition.RepeatMinutes);

                if (definition.RewardRepeatLimit != 1)
                {
                    writer.WriteNumber("rewardRepeatLimit", definition.RewardRepeatLimit);
                }

                writer.WriteBoolean("enabled", definition.Enabled);

                if (definition.Objectives.Count > 0)
                {
                    writer.WriteStartArray("objectives");

                    foreach (EventObjective objective in definition.Objectives)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("kind", objective.Kind);

                        if (!string.IsNullOrWhiteSpace(objective.DefinitionId))
                        {
                            writer.WriteString("definition", objective.DefinitionId);
                        }

                        if (!string.IsNullOrWhiteSpace(objective.TypeName))
                        {
                            writer.WriteString("type", objective.TypeName);
                        }

                        if (!string.IsNullOrWhiteSpace(objective.Name))
                        {
                            writer.WriteString("name", objective.Name);
                        }

                        if (!string.IsNullOrWhiteSpace(objective.Region))
                        {
                            writer.WriteString("region", objective.Region);
                        }

                        if (!string.IsNullOrWhiteSpace(objective.Location))
                        {
                            writer.WriteString("location", objective.Location);
                        }

                        if (!string.IsNullOrWhiteSpace(objective.Quest))
                        {
                            writer.WriteString("quest", objective.Quest);
                        }

                        if (objective.Radius != 4)
                        {
                            writer.WriteNumber("radius", objective.Radius);
                        }

                        if (objective.Amount != 1)
                        {
                            writer.WriteNumber("amount", objective.Amount);
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                }

                if (definition.Collection != null &&
                    definition.Collection.IsConfigured)
                {
                    EventCollection collection = definition.Collection;

                    writer.WriteStartObject("collection");
                    writer.WriteStartArray("items");

                    foreach (EventCollectionDrop drop in collection.Drops)
                    {
                        if (drop == null || !drop.IsConfigured)
                        {
                            continue;
                        }

                        writer.WriteStartObject();
                        writer.WriteString("item", drop.Item.Trim());
                        writer.WriteNumber("chance", Math.Round(drop.Chance, 4));
                        writer.WriteBoolean("turnIn", drop.TurnIn);

                        if (drop.Points != 1)
                        {
                            writer.WriteNumber("points", drop.Points);
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();

                    if (!string.IsNullOrWhiteSpace(collection.Map))
                    {
                        writer.WriteString("map", collection.Map.Trim());
                    }

                    if (collection.Regions.Any(IsNamed))
                    {
                        writer.WriteStartArray("regions");

                        foreach (string name in collection.Regions)
                        {
                            if (IsNamed(name))
                            {
                                writer.WriteStringValue(name.Trim());
                            }
                        }

                        writer.WriteEndArray();
                    }

                    writer.WriteNumber("required", collection.Required);

                    if (collection.DropCooldownSeconds != EventCollection.DefaultDropCooldownSeconds)
                    {
                        writer.WriteNumber("dropCooldownSeconds", collection.DropCooldownSeconds);
                    }

                    if (collection.DailyDropCap != EventCollection.DefaultDailyDropCap)
                    {
                        writer.WriteNumber("dailyDropCap", collection.DailyDropCap);
                    }

                    if (!collection.AllowCrafted)
                    {
                        writer.WriteBoolean("allowCrafted", false);
                    }

                    if (collection.DonationOnly)
                    {
                        writer.WriteBoolean("donationOnly", true);
                    }

                    if (collection.Prizes.Any(prize => prize != null && prize.IsConfigured))
                    {
                        writer.WriteStartArray("prizes");

                        foreach (EventPrize prize in collection.Prizes)
                        {
                            if (prize == null || !prize.IsConfigured)
                            {
                                continue;
                            }

                            writer.WriteStartObject();
                            writer.WriteString("item", prize.Item.Trim());
                            writer.WriteNumber("points", Math.Max(1, prize.Points));
                            writer.WriteEndObject();
                        }

                        writer.WriteEndArray();
                    }
                    else
                    {
                        writer.WriteStartArray("rewards");

                        foreach (string reward in collection.Rewards)
                        {
                            writer.WriteStringValue(reward.Trim());
                        }

                        writer.WriteEndArray();
                    }

                    if (collection.HasPets)
                    {
                        writer.WriteStartArray("pets");

                        foreach (EventPet pet in collection.Pets)
                        {
                            if (pet == null || !pet.IsConfigured)
                            {
                                continue;
                            }

                            writer.WriteStartObject();
                            writer.WriteString("type", pet.Type.Trim());
                            writer.WriteNumber("points", Math.Max(1, pet.Points));
                            writer.WriteEndObject();
                        }

                        writer.WriteEndArray();
                    }

                    if (collection.HasTopPrizes)
                    {
                        writer.WriteStartArray("topPrizes");

                        foreach (string topItem in collection.TopPrizeOptions)
                        {
                            writer.WriteStringValue(topItem);
                        }

                        writer.WriteEndArray();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteStartArray("steps");

                foreach (EventStep step in definition.Steps)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", step.Id ?? string.Empty);
                    writer.WriteNumber("atMinutes", step.AtMinutes);
                    writer.WriteString("kind", step.Kind);

                    if (!string.Equals(
                            step.Missed ?? string.Empty,
                            "skip",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        writer.WriteString("missed", step.Missed ?? string.Empty);
                    }

                    if (!string.IsNullOrWhiteSpace(step.Text))
                    {
                        writer.WriteString("text", step.Text);
                    }

                    if (!string.IsNullOrWhiteSpace(step.Node))
                    {
                        writer.WriteString("node", step.Node);
                    }

                    if (!string.IsNullOrWhiteSpace(step.Item))
                    {
                        writer.WriteString("item", step.Item);
                    }

                    if (step.Amount != 1)
                    {
                        writer.WriteNumber("amount", step.Amount);
                    }

                    if (!string.IsNullOrWhiteSpace(step.Where))
                    {
                        writer.WriteString("where", step.Where);
                    }

                    if (!string.IsNullOrWhiteSpace(step.Event))
                    {
                        writer.WriteString("event", step.Event);
                    }

                    if (step.Events != null && step.Events.Count > 0)
                    {
                        writer.WriteStartArray("events");

                        foreach (string target in step.Events)
                        {
                            writer.WriteStringValue(target);
                        }

                        writer.WriteEndArray();
                    }

                    if (step.Radius != 0)
                    {
                        writer.WriteNumber("radius", step.Radius);
                    }

                    if (step.MinRespawnSeconds != 0)
                    {
                        writer.WriteNumber(
                            "minRespawnSeconds",
                            step.MinRespawnSeconds);
                    }

                    if (step.MaxRespawnSeconds != 0)
                    {
                        writer.WriteNumber(
                            "maxRespawnSeconds",
                            step.MaxRespawnSeconds);
                    }

                    if (step.Objective > 0)
                    {
                        writer.WriteNumber("objective", step.Objective);
                    }

                    if (step.MinProgress != 1)
                    {
                        writer.WriteNumber("minProgress", step.MinProgress);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();

                writer.WriteEndObject();
            }

            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        //
        // The blocking lines alone. Validate also reports 'note:' advice, and
        // the save path and the activation gate both refuse only on 'error:'.
        //
        public static List<string> Errors(EventDefinition definition)
        {
            var errors = new List<string>();

            foreach (string issue in Validate(definition))
            {
                if (issue.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add(issue);
                }
            }

            return errors;
        }

        public static bool Save(EventDefinition definition, out List<string> issues)
        {
            issues = Validate(definition);

            if (HasErrors(issues))
            {
                return false;
            }

            System.IO.Directory.CreateDirectory(Directory);

            string file = Path.Combine(Directory, definition.Id + ".json");
            string temporary = file + ".tmp";

            File.WriteAllText(temporary, Serialize(definition));
            File.Move(temporary, file, true);

            Reload();

            return true;
        }

        public static bool Delete(string id)
        {
            if (!IdPattern.IsMatch(id ?? string.Empty))
            {
                return false;
            }

            string path = Path.Combine(Directory, id + ".json");

            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            Reload();

            return true;
        }

        public static bool IsValidId(string id)
        {
            return IdPattern.IsMatch(id ?? string.Empty);
        }

        //
        // Parses a document that arrived over HTTP. Unlike Load, the
        // "kind" tag is optional here: the editor sends the canonical
        // shape back, and a hand-written document without the tag is
        // still unambiguous because of where it is being saved.
        //
        public static EventDefinition ParseDocument(
            string json,
            out string id,
            out string error)
        {
            id = string.Empty;
            error = null;

            try
            {
                using JsonDocument document = JsonDocument.Parse(json);

                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "The document must be a JSON object.";
                    return null;
                }

                id = StringOf(root, "id").Trim().ToLowerInvariant();

                if (!IdPattern.IsMatch(id))
                {
                    error = "id must be 2-64 characters of a-z, 0-9, '-' or '_'.";
                    return null;
                }

                return Parse(root, id, out error);
            }
            catch (JsonException ex)
            {
                error = "Invalid JSON: " + ex.Message;
                return null;
            }
        }

        private static EventDefinition Parse(
            JsonElement root,
            string id,
            out string error)
        {
            error = null;

            var definition = new EventDefinition
            {
                Id = id,
                Name = StringOf(root, "name"),
                Description = StringOf(root, "description"),
                CompletionText = StringOf(root, "complete"),
                DurationMinutes = IntOf(root, "durationMinutes", 60),
                RepeatMinutes = IntOf(root, "repeatMinutes", 0),
                RewardRepeatLimit = IntOf(root, "rewardRepeatLimit", 1),
                Enabled = BoolOf(root, "enabled", true)
            };

            string startText = StringOf(root, "startUtc");

            if (!string.IsNullOrWhiteSpace(startText))
            {
                if (!DateTime.TryParse(
                        startText,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal |
                        DateTimeStyles.AssumeUniversal,
                        out DateTime start))
                {
                    error = $"startUtc '{startText}' is not an ISO-8601 timestamp.";
                    return null;
                }

                definition.StartUtc = start;
            }

            if (definition.DurationMinutes < 1)
            {
                error = "durationMinutes must be at least 1.";
                return null;
            }

            if (root.TryGetProperty("objectives", out JsonElement objectives) &&
                objectives.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in objectives.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    definition.Objectives.Add(
                        new EventObjective
                        {
                            Kind = Lower(StringOf(entry, "kind"), "slay"),
                            DefinitionId = FirstString(
                                entry,
                                "definition",
                                "definitionId"),
                            TypeName = StringOf(entry, "type"),
                            Name = StringOf(entry, "name"),
                            Region = StringOf(entry, "region"),
                            Location = StringOf(entry, "location"),
                            Quest = StringOf(entry, "quest"),
                            Radius = IntOf(entry, "radius", 4),
                            Amount = IntOf(entry, "amount", 1)
                        });
                }
            }

            if (root.TryGetProperty("collection", out JsonElement collection) &&
                collection.ValueKind == JsonValueKind.Object)
            {
                var entry = new EventCollection
                {
                    Map = StringOf(collection, "map"),
                    Required = IntOf(collection, "required", 10),
                    DropCooldownSeconds = IntOf(
                        collection,
                        "dropCooldownSeconds",
                        EventCollection.DefaultDropCooldownSeconds),
                    DailyDropCap = IntOf(
                        collection,
                        "dailyDropCap",
                        EventCollection.DefaultDailyDropCap),
                    AllowCrafted = BoolOf(collection, "allowCrafted", true),
                    DonationOnly = BoolOf(collection, "donationOnly", false)
                };

                //
                // "regions" is the current shape; "region" is a single-region
                // document from before the list and still loads, so an
                // existing season does not have to be edited to keep working.
                //
                if (collection.TryGetProperty("regions", out JsonElement regionList) &&
                    regionList.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement region in regionList.EnumerateArray())
                    {
                        if (region.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        string name = region.GetString();

                        if (IsNamed(name))
                        {
                            entry.Regions.Add(name.Trim());
                        }
                    }
                }
                else
                {
                    string legacy = StringOf(collection, "region");

                    if (IsNamed(legacy))
                    {
                        entry.Regions.Add(legacy.Trim());
                    }
                }

                if (collection.TryGetProperty("items", out JsonElement items) &&
                    items.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement drop in items.EnumerateArray())
                    {
                        if (drop.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        entry.Drops.Add(
                            new EventCollectionDrop
                            {
                                Item = StringOf(drop, "item"),
                                Chance = DoubleOf(drop, "chance", 0.05),
                                TurnIn = BoolOf(drop, "turnIn", true),
                                Points = IntOf(drop, "points", 1)
                            });
                    }
                }
                else
                {
                    //
                    // A document written before a season could drop more
                    // than one item: its single token is one turn-in drop.
                    //
                    string legacy = StringOf(collection, "item");

                    if (legacy.Length > 0)
                    {
                        entry.Drops.Add(
                            new EventCollectionDrop
                            {
                                Item = legacy,
                                Chance = DoubleOf(collection, "chance", 0.05),
                                TurnIn = true
                            });
                    }
                }

                if (collection.TryGetProperty("rewards", out JsonElement rewards) &&
                    rewards.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement reward in rewards.EnumerateArray())
                    {
                        if (reward.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        string rewardId =
                            (reward.GetString() ?? string.Empty).Trim();

                        if (rewardId.Length > 0)
                        {
                            entry.Rewards.Add(rewardId);
                        }
                    }
                }

                //
                // "prizes" is the priced shape. An element may be an object
                // { item, points } or a bare string, which costs `required`,
                // so the two shapes and the older list can live side by side
                // in documents without a migration.
                //
                if (collection.TryGetProperty("prizes", out JsonElement prizes) &&
                    prizes.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement prize in prizes.EnumerateArray())
                    {
                        string prizeId = null;
                        int prizePoints = Math.Max(1, entry.Required);

                        if (prize.ValueKind == JsonValueKind.String)
                        {
                            prizeId = prize.GetString();
                        }
                        else if (prize.ValueKind == JsonValueKind.Object)
                        {
                            prizeId = StringOf(prize, "item");
                            prizePoints = IntOf(prize, "points", entry.Required);
                        }

                        prizeId = (prizeId ?? string.Empty).Trim();

                        if (prizeId.Length == 0)
                        {
                            continue;
                        }

                        entry.Prizes.Add(
                            new EventPrize
                            {
                                Item = prizeId,
                                Points = Math.Max(1, prizePoints)
                            });
                    }
                }

                //
                // "pets" is the pet half of a donation event: { type, points }
                // rows, where a bare string pays one point. A row names a
                // creature class or a creature definition id, and a supplied
                // pet is matched by its exact type.
                //
                if (collection.TryGetProperty("pets", out JsonElement pets) &&
                    pets.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement pet in pets.EnumerateArray())
                    {
                        string petType = null;
                        int petPoints = 1;

                        if (pet.ValueKind == JsonValueKind.String)
                        {
                            petType = pet.GetString();
                        }
                        else if (pet.ValueKind == JsonValueKind.Object)
                        {
                            petType = StringOf(pet, "type");
                            petPoints = IntOf(pet, "points", 1);
                        }

                        petType = (petType ?? string.Empty).Trim();

                        if (petType.Length == 0)
                        {
                            continue;
                        }

                        entry.Pets.Add(
                            new EventPet
                            {
                                Type = petType,
                                Points = Math.Max(1, petPoints)
                            });
                    }
                }

                //
                // "topPrizes" is the end-of-run payout: item names in rank
                // order, the first for first place. A bare string carries all
                // a rank needs, so the list stays readable in the file; an
                // object is accepted as `{ "item": "..." }` for symmetry with
                // the prize rows.
                //
                if (collection.TryGetProperty("topPrizes", out JsonElement topPrizes) &&
                    topPrizes.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement top in topPrizes.EnumerateArray())
                    {
                        string topItem = null;

                        if (top.ValueKind == JsonValueKind.String)
                        {
                            topItem = top.GetString();
                        }
                        else if (top.ValueKind == JsonValueKind.Object)
                        {
                            topItem = StringOf(top, "item");
                        }

                        topItem = (topItem ?? string.Empty).Trim();

                        if (topItem.Length == 0)
                        {
                            continue;
                        }

                        entry.TopPrizes.Add(topItem);
                    }
                }

                definition.Collection = entry;
            }

            if (!root.TryGetProperty("steps", out JsonElement steps) ||
                steps.ValueKind != JsonValueKind.Array)
            {
                error = "steps must be an array.";
                return null;
            }

            foreach (JsonElement entry in steps.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    error = "every step must be an object.";
                    return null;
                }

                var step = new EventStep
                {
                    Id = Lower(StringOf(entry, "id"), string.Empty),
                    AtMinutes = IntOf(entry, "atMinutes", 0),
                    Kind = StringOf(entry, "kind"),
                    Missed = Lower(StringOf(entry, "missed"), "skip"),
                    Text = StringOf(entry, "text"),
                    Node = StringOf(entry, "node"),
                    Item = StringOf(entry, "item"),
                    Amount = IntOf(entry, "amount", 1),
                    Where = StringOf(entry, "where"),
                    Event = Lower(StringOf(entry, "event"), string.Empty),
                    Objective = IntOf(entry, "objective", 0),
                    MinProgress = IntOf(entry, "minProgress", 1),
                    Radius = IntOf(entry, "radius", 0),
                    MinRespawnSeconds = IntOf(entry, "minRespawnSeconds", 0),
                    MaxRespawnSeconds = IntOf(entry, "maxRespawnSeconds", 0)
                };

                if (entry.TryGetProperty("events", out JsonElement stepEvents) &&
                    stepEvents.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement target in stepEvents.EnumerateArray())
                    {
                        if (target.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        string targetId = (target.GetString() ?? string.Empty)
                            .Trim()
                            .ToLowerInvariant();

                        if (targetId.Length > 0)
                        {
                            step.Events.Add(targetId);
                        }
                    }
                }

                definition.Steps.Add(step);
            }

            //
            // A document written before step ids existed gets deterministic
            // fallback ids in memory. Saving it writes them to disk, after
            // which the ids stay stable across edits and restarts.
            //
            var usedStepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (EventStep step in definition.Steps)
            {
                if (!string.IsNullOrEmpty(step.Id))
                {
                    usedStepIds.Add(step.Id);
                }
            }

            for (int i = 0; i < definition.Steps.Count; i++)
            {
                EventStep step = definition.Steps[i];

                if (!string.IsNullOrEmpty(step.Id))
                {
                    continue;
                }

                string candidate =
                    "step-" + (i + 1).ToString(CultureInfo.InvariantCulture);
                string baseCandidate = candidate;
                int suffix = 2;

                while (usedStepIds.Contains(candidate))
                {
                    candidate =
                        baseCandidate + "-" +
                        suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }

                step.Id = candidate;
                usedStepIds.Add(candidate);
            }

            return definition;
        }

        //
        // A facet is a loaded map - the name Region.Find resolves a point
        // against, and the same names the spawn manager lists.
        //
        private static bool MapExists(string name)
        {
            foreach (Map map in Map.AllMaps)
            {
                if (map != null &&
                    map != Map.Internal &&
                    string.Equals(
                        map.Name,
                        name.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        //
        // The region half of a collection's scope, checked against the same
        // registry Region.IsPartOf walks, so a name that validates is a name
        // that can match at runtime. Unnamed regions are skipped: an author
        // has no string to name them with.
        //
        private static bool RegionExists(string name)
        {
            foreach (Region region in Region.Regions)
            {
                if (region == null || string.IsNullOrWhiteSpace(region.Name))
                {
                    continue;
                }

                if (string.Equals(
                        region.Name.Trim(),
                        name.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsNamed(string value)
        {
            return !string.IsNullOrWhiteSpace(value);
        }

        private static string StringOf(JsonElement element, string name)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }

            return string.Empty;
        }

        private static string FirstString(
            JsonElement element,
            string first,
            string second)
        {
            string value = StringOf(element, first);

            return value.Length > 0 ? value : StringOf(element, second);
        }

        private static string Lower(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value)
                ? fallback
                : value.Trim().ToLowerInvariant();
        }

        private static int IntOf(JsonElement element, string name, int fallback)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static double DoubleOf(
            JsonElement element,
            string name,
            double fallback)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetDouble(out double parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static bool BoolOf(JsonElement element, string name, bool fallback)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(name, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }

            return fallback;
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    //
    // "x,y" or "x,y,map", the same syntax a quest document uses for a
    // visit or an ambush.
    //
    // The parser is repeated here rather than borrowed from
    // QuestDefinitions so the two frameworks stay independent; the text it
    // accepts is deliberately identical, so an author learns one form and
    // the event editor cannot drift from the quest editor.
    //
    internal static class EventLocations
    {
        public static bool TryParse(
            string text,
            out Point3D location,
            out Map map,
            out string error)
        {
            location = Point3D.Zero;
            map = Map.Felucca;
            error = null;

            string[] parts = (text ?? string.Empty).Split(
                new[] { ',', ' ' },
                StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 2)
            {
                error = "location must be 'x,y' or 'x,y,map'.";
                return false;
            }

            if (!int.TryParse(
                    parts[0],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int x) ||
                !int.TryParse(
                    parts[1],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int y))
            {
                error = "location must start with two whole numbers.";
                return false;
            }

            if (parts.Length > 2)
            {
                Map found = null;

                foreach (Map candidate in Map.AllMaps)
                {
                    if (string.Equals(
                            candidate.Name,
                            parts[2],
                            StringComparison.OrdinalIgnoreCase))
                    {
                        found = candidate;
                        break;
                    }
                }

                if (found == null)
                {
                    error = $"map '{parts[2]}' is unknown.";
                    return false;
                }

                map = found;
            }

            location = new Point3D(x, y, 0);
            return true;
        }
    }
}
