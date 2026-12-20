// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.Quests;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // One objective in a quest document.
    //
    // Four objective kinds share one shape, so a document stays readable
    // and the builder only needs one row layout:
    //
    //   slay     kill Amount of a definition or creature class
    //   obtain   carry Amount of an item class (counted from the backpack)
    //   deliver  hand Amount of an item to a specific recipient
    //   visit    reach a region, or a point within Radius
    //   ambush   reach the place, then kill the Amount of guardians the
    //            document spawns there
    //
    // DefinitionId names an Encyclopedia creature; TypeName names a
    // compiled class - the delivery item for obtain/deliver, the target
    // for slay, the creature to spawn for ambush. Deliberies add
    // Destination (a recipient class) or DestinationDefinition (an
    // Encyclopedia creature), and visits and ambushes use Region or
    // Location ("x,y" or "x,y,map").
    //
    public sealed class QuestObjectiveDefinition
    {
        public string Kind = "slay";
        public string DefinitionId = string.Empty;
        public string TypeName = string.Empty;
        public string Name = string.Empty;
        public string Region = string.Empty;
        public string Destination = string.Empty;
        public string DestinationDefinition = string.Empty;
        public string DestinationName = string.Empty;
        public string Location = string.Empty;

        // Spoken when an ambush springs; empty means no line.
        public string Message = string.Empty;

        public int Radius = 4;
        public int Amount = 1;
        public int Label;
        public int Seconds;
        public bool Consume;

        // Visit conditions. The step only completes while both apply.
        public bool OnFoot;
        public bool Night;

        // Ambush tuning: spawn at the player instead of the document
        // point, and spring only when no other player is at the site.
        public bool SpawnAtPlayer;
        public bool Alone;
    }

    //
    // One reward in a quest document.
    //
    // Kind is "item" or "gold". The reward is a display name plus an item
    // type and an amount; BaseQuest.GiveRewards does the construction and
    // placement, so a quest reward is exactly a normal quest reward.
    //
    public sealed class QuestRewardDefinition
    {
        public string Kind = "item";
        public string TypeName = string.Empty;
        public string Name = string.Empty;
        public int Amount = 1;

        // Optional item decoration applied when the reward item is created.
        public int Hue;
        public string ItemName = string.Empty;
    }

    //
    // A quest document, as authored in Encyclopedia/<id>.json with
    // "kind": "quest". The document is a snapshot: a quest that is already
    // running keeps its own copy of the text and objectives, so editing the
    // file only changes quests accepted afterwards.
    //
    public sealed class QuestDefinition
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Title = string.Empty;
        public string Description = string.Empty;
        public string OfferMessage = string.Empty;
        public string RefuseMessage = string.Empty;
        public string InProgressMessage = string.Empty;
        public string CompleteMessage = string.Empty;

        // -1 means "cannot be taken again after quitting"; 0 means no delay.
        public int RestartDelaySeconds;

        public bool DoneOnce;

        // A chain is a label rather than a container: every step is its own
        // document, Requires names the steps that must be completed first,
        // and Next names the step offered automatically on completion.
        public string Chain = string.Empty;

        public string Next = string.Empty;

        public readonly List<string> Requires = new List<string>();

        public readonly List<QuestObjectiveDefinition> Objectives =
            new List<QuestObjectiveDefinition>();

        public readonly List<QuestRewardDefinition> Rewards =
            new List<QuestRewardDefinition>();
    }

    //
    // Reads quest documents out of the same Encyclopedia/ folder the
    // Prototyping Lab uses. A file is a quest only when its "kind" is
    // "quest"; every other document in the folder is ignored.
    //
    // The loader is cache-by-write-time, like PrototypeGraph.Load, so a
    // [PrototypeQuest reload or a file edit is picked up without a restart.
    //
    public static class QuestDefinitions
    {
        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        private static readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class CacheEntry
        {
            public DateTime Written;
            public QuestDefinition Definition;
        }

        //
        // Quests have their own folder. A quest written before the split is
        // still found by DefinitionSpawner.FindFile, and the save routes move
        // it here.
        //
        public static string Directory =>
            DefinitionSpawner.KindDirectory("quest");

        public static QuestDefinition Load(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            id = id.Trim().ToLowerInvariant();

            string path = DefinitionSpawner.FindFile(id);

            if (path == null)
            {
                return null;
            }

            DateTime written = File.GetLastWriteTimeUtc(path);

            if (_cache.TryGetValue(id, out CacheEntry cached) &&
                cached.Written == written)
            {
                return cached.Definition;
            }

            QuestDefinition definition = null;

            try
            {
                using JsonDocument document =
                    JsonDocument.Parse(File.ReadAllText(path));

                JsonElement root = document.RootElement;

                if (!Same(StringOf(root, "kind"), "quest"))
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
                    Console.WriteLine($"[Quest] '{id}' rejected: {error}");
                    definition = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Quest] '{id}' could not be read: {ex.Message}");

                definition = null;
            }

            _cache[id] = new CacheEntry
            {
                Written = written,
                Definition = definition
            };

            return definition;
        }

        public static List<QuestDefinition> All()
        {
            var definitions = new List<QuestDefinition>();

            //
            // Every kind folder, plus the folder itself for documents written
            // before the split. The kind check below keeps the non-quests out.
            //
            foreach (string file in DefinitionSpawner.DocumentFiles())
            {
                QuestDefinition definition =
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

        public static void Reload()
        {
            _cache.Clear();
        }

        //
        // Everything Validate needs is already resolvable without a shard,
        // except the compiled-type lookups, which need the script assemblies
        // and therefore only work once the server is running. That is why
        // this is a [PrototypeQuest validate report and not a save-time
        // rejection: the document can be authored before the type exists.
        //
        public static bool IsWarning(string issue)
        {
            return issue != null &&
                   issue.StartsWith(
                       "warning:",
                       StringComparison.OrdinalIgnoreCase);
        }

        public static List<string> Validate(QuestDefinition definition)
        {
            var issues = new List<string>();

            if (definition == null)
            {
                issues.Add("No definition.");
                return issues;
            }

            if (!IdPattern.IsMatch(definition.Id ?? string.Empty))
            {
                issues.Add(
                    $"id '{definition.Id}' must be lower-case letters, digits, " +
                    "'-' or '_' and 2-64 characters long.");
            }

            if (definition.Objectives.Count == 0)
            {
                issues.Add("at least one objective is required.");
            }

            if (definition.RestartDelaySeconds < -1)
            {
                issues.Add("restartDelaySeconds must be -1, 0 or positive.");
            }
            else if (definition.RestartDelaySeconds == -1)
            {
                issues.Add(
                    "warning: restartDelaySeconds is -1, so the quest will " +
                    "not restart after quitting until it is reset by hand.");
            }

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                QuestObjectiveDefinition objective = definition.Objectives[i];
                string label = $"objective {i + 1}";
                string kind = objective.Kind ?? string.Empty;

                if (!IsSupportedKind(kind))
                {
                    issues.Add(
                        $"{label}: kind '{kind}' is not supported " +
                        "(slay, obtain, deliver, visit, ambush).");

                    continue;
                }

                if (objective.Seconds < 0)
                {
                    issues.Add($"{label}: seconds cannot be negative.");
                }

                if (objective.Consume && !Same(kind, "obtain"))
                {
                    issues.Add(
                        $"{label}: consume only applies to an obtain objective.");
                }

                if ((objective.OnFoot || objective.Night) &&
                    !Same(kind, "visit"))
                {
                    issues.Add(
                        $"{label}: onFoot and night only apply to a visit " +
                        "objective.");
                }

                if ((objective.SpawnAtPlayer || objective.Alone) &&
                    !Same(kind, "ambush"))
                {
                    issues.Add(
                        $"{label}: spawnAtPlayer and alone only apply to an " +
                        "ambush objective.");
                }

                if (Same(kind, "ambush"))
                {
                    if (string.IsNullOrWhiteSpace(objective.Region) &&
                        string.IsNullOrWhiteSpace(objective.Location))
                    {
                        issues.Add(
                            $"{label}: an ambush needs 'region' or " +
                            "'location'.");
                    }

                    if (objective.Region.Length > 0 &&
                        !QuestHelper.ValidateRegion(objective.Region))
                    {
                        issues.Add(
                            $"{label}: '{objective.Region}' is not a loaded " +
                            "region name.");
                    }

                    if (objective.Location.Length > 0 &&
                        !TryParseLocation(
                            objective.Location,
                            out _,
                            out _,
                            out string ambushLocationError))
                    {
                        issues.Add($"{label}: {ambushLocationError}");
                    }

                    if (objective.Radius < 1 || objective.Radius > 64)
                    {
                        issues.Add($"{label}: radius must be 1-64.");
                    }

                    if (objective.Amount <= 0)
                    {
                        issues.Add($"{label}: amount must be positive.");
                    }

                    if (objective.DefinitionId.Length == 0 &&
                        objective.TypeName.Length == 0)
                    {
                        issues.Add(
                            $"{label}: an ambush needs 'definition' or 'type' " +
                            "to spawn.");
                    }
                    else if (objective.DefinitionId.Length > 0)
                    {
                        if (!TryResolveDefinition(
                                objective.DefinitionId,
                                out _,
                                out string ambushBase,
                                out string ambushError))
                        {
                            issues.Add($"{label}: {ambushError}");
                        }
                        else if (!string.IsNullOrWhiteSpace(ambushBase) &&
                                 !ResolvesToCreature(ambushBase))
                        {
                            issues.Add(
                                $"{label}: definition " +
                                $"'{objective.DefinitionId}' is not a " +
                                "creature.");
                        }
                    }
                    else if (!ResolvesToCreature(objective.TypeName))
                    {
                        issues.Add(
                            $"{label}: type '{objective.TypeName}' is not a " +
                            "BaseCreature.");
                    }

                    continue;
                }

                if (Same(kind, "visit"))
                {
                    if (string.IsNullOrWhiteSpace(objective.Region) &&
                        string.IsNullOrWhiteSpace(objective.Location))
                    {
                        issues.Add(
                            $"{label}: a visit needs 'region' or 'location'.");
                    }

                    if (objective.Region.Length > 0 &&
                        !QuestHelper.ValidateRegion(objective.Region))
                    {
                        issues.Add(
                            $"{label}: '{objective.Region}' is not a loaded " +
                            "region name.");
                    }

                    if (objective.Location.Length > 0 &&
                        !TryParseLocation(
                            objective.Location,
                            out _,
                            out _,
                            out string locationError))
                    {
                        issues.Add($"{label}: {locationError}");
                    }

                    if (objective.Radius < 1 || objective.Radius > 64)
                    {
                        issues.Add($"{label}: radius must be 1-64.");
                    }

                    continue;
                }

                if (objective.Amount <= 0)
                {
                    issues.Add($"{label}: amount must be positive.");
                }

                if (objective.Label < 0)
                {
                    issues.Add($"{label}: label cannot be negative.");
                }

                if (Same(kind, "obtain") || Same(kind, "deliver"))
                {
                    if (objective.DefinitionId.Length > 0)
                    {
                        issues.Add(
                            $"{label}: a {kind} objective names an item with " +
                            "'type', not 'definition'.");
                    }

                    Type itemType =
                        ScriptCompiler.FindTypeByName(objective.TypeName);

                    if (itemType == null)
                    {
                        issues.Add(
                            $"{label}: type '{objective.TypeName}' is unknown.");
                    }
                    else if (!typeof(Item).IsAssignableFrom(itemType))
                    {
                        issues.Add(
                            $"{label}: type '{objective.TypeName}' is not an " +
                            "item.");
                    }
                }

                if (Same(kind, "deliver"))
                {
                    if (objective.Destination.Length == 0 &&
                        objective.DestinationDefinition.Length == 0)
                    {
                        issues.Add(
                            $"{label}: a delivery needs 'destination' or " +
                            "'destinationDefinition'.");
                    }
                    else if (objective.DestinationDefinition.Length > 0)
                    {
                        if (!TryResolveDefinition(
                                objective.DestinationDefinition,
                                out _,
                                out string recipientType,
                                out string recipientError))
                        {
                            issues.Add($"{label}: {recipientError}");
                        }
                        else if (!string.IsNullOrWhiteSpace(recipientType) &&
                                 !ResolvesToMobile(recipientType))
                        {
                            issues.Add(
                                $"{label}: recipient definition " +
                                $"'{objective.DestinationDefinition}' is not " +
                                "a mobile.");
                        }
                    }
                    else if (!ResolvesToMobile(objective.Destination))
                    {
                        issues.Add(
                            $"{label}: destination '{objective.Destination}' " +
                            "is not a mobile class.");
                    }
                }

                if (Same(kind, "slay") &&
                    !string.IsNullOrWhiteSpace(objective.DefinitionId))
                {
                    if (!TryResolveDefinition(
                            objective.DefinitionId,
                            out _,
                            out string baseType,
                            out string error))
                    {
                        issues.Add($"{label}: {error}");
                    }
                    else if (!string.IsNullOrWhiteSpace(baseType))
                    {
                        Type type = ScriptCompiler.FindTypeByName(baseType);

                        if (type == null)
                        {
                            issues.Add(
                                $"{label}: base type '{baseType}' of definition " +
                                $"'{objective.DefinitionId}' does not resolve.");
                        }
                        else if (!typeof(BaseCreature)
                                     .IsAssignableFrom(type))
                        {
                            issues.Add(
                                $"{label}: definition " +
                                $"'{objective.DefinitionId}' is not a creature.");
                        }
                    }
                }
                else if (Same(kind, "slay"))
                {
                    Type type =
                        ScriptCompiler.FindTypeByName(objective.TypeName);

                    if (type == null)
                    {
                        issues.Add(
                            $"{label}: type '{objective.TypeName}' is unknown.");
                    }
                    else if (!typeof(BaseCreature).IsAssignableFrom(type))
                    {
                        issues.Add(
                            $"{label}: type '{objective.TypeName}' is not a " +
                            "BaseCreature.");
                    }
                }
            }

            for (int i = 0; i < definition.Rewards.Count; i++)
            {
                QuestRewardDefinition reward = definition.Rewards[i];
                string label = $"reward {i + 1}";

                if (reward.Amount <= 0)
                {
                    issues.Add($"{label}: amount must be positive.");
                }

                if (reward.Hue < 0 || reward.Hue > 0xFFFF)
                {
                    issues.Add($"{label}: hue must be 0-65535.");
                }

                if (reward.ItemName.Length > 120)
                {
                    issues.Add(
                        $"{label}: itemName must be 120 characters or " +
                        "fewer.");
                }

                if (Same(reward.Kind, "gold"))
                {
                    if (reward.ItemName.Length > 0)
                    {
                        issues.Add(
                            $"{label}: itemName only applies to an item reward.");
                    }

                    continue;
                }

                if (!Same(reward.Kind, "item"))
                {
                    issues.Add(
                        $"{label}: kind '{reward.Kind}' is not supported.");
                    continue;
                }

                //
                // A reward may name an encyclopedia item definition, the
                // same way a slay objective may name a creature one.
                //
                if (DefinitionSpawner.TryFind(reward.TypeName, out string path))
                {
                    if (!DefinitionSpawner.IsItemDefinition(path))
                    {
                        issues.Add(
                            $"{label}: definition '{reward.TypeName}' is " +
                            "not an item.");
                    }

                    continue;
                }

                Type type = ScriptCompiler.FindTypeByName(reward.TypeName);

                if (type == null)
                {
                    issues.Add($"{label}: type '{reward.TypeName}' is unknown.");
                }
                else if (!typeof(Item).IsAssignableFrom(type))
                {
                    issues.Add(
                        $"{label}: type '{reward.TypeName}' is not an item.");
                }
            }
            if (!string.IsNullOrWhiteSpace(definition.Chain) &&
                !IdPattern.IsMatch(definition.Chain))
            {
                issues.Add(
                    $"chain '{definition.Chain}' must be lower-case letters, " +
                    "digits, '-' or '_' and 2-64 characters long.");
            }

            for (int i = 0; i < definition.Requires.Count; i++)
            {
                CheckLink(
                    definition,
                    "requires",
                    definition.Requires[i],
                    issues);
            }

            if (!string.IsNullOrWhiteSpace(definition.Next))
            {
                CheckLink(definition, "next", definition.Next, issues);
            }

            return issues;
        }

        private static void CheckLink(
            QuestDefinition definition,
            string field,
            string id,
            List<string> issues)
        {
            if (!IdPattern.IsMatch(id ?? string.Empty))
            {
                issues.Add(
                    $"{field} '{id}' is not a valid quest id (lower-case " +
                    "letters, digits, '-' or '_', 2-64 characters).");

                return;
            }

            if (string.Equals(id, definition.Id, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"{field} '{id}' points at this quest.");
                return;
            }

            if (DefinitionSpawner.FindFile(id) == null)
            {
                issues.Add($"{field} '{id}' does not exist in {Directory}.");
            }
        }

        public static bool IsSupportedKind(string kind)
        {
            return Same(kind, "slay") ||
                   Same(kind, "obtain") ||
                   Same(kind, "deliver") ||
                   Same(kind, "visit") ||
                   Same(kind, "ambush");
        }

        public static string DescribeObjective(
            QuestObjectiveDefinition objective)
        {
            if (objective == null)
            {
                return string.Empty;
            }

            if (Same(objective.Kind, "obtain"))
            {
                return $"obtain {objective.Amount} x {objective.Name} " +
                       $"({objective.TypeName})";
            }

            if (Same(objective.Kind, "deliver"))
            {
                return $"deliver {objective.Amount} x {objective.Name} to " +
                       (objective.DestinationDefinition.Length > 0
                           ? objective.DestinationDefinition
                           : objective.Destination);
            }

            if (Same(objective.Kind, "visit"))
            {
                return objective.Region.Length > 0
                    ? $"visit {objective.Region}"
                    : $"visit {objective.Location}";
            }

            if (Same(objective.Kind, "ambush"))
            {
                string place = objective.Region.Length > 0
                    ? objective.Region
                    : objective.Location;

                return $"ambush at {place}: {objective.Amount} x " +
                       (objective.DefinitionId.Length > 0
                           ? objective.DefinitionId
                           : objective.TypeName);
            }

            return $"slay {objective.Amount} x {objective.Name} " +
                   (objective.DefinitionId.Length > 0
                       ? $"(definition {objective.DefinitionId})"
                       : $"(type {objective.TypeName})");
        }

        //
        // Every step of a chain, in the order Next links them. A step that
        // nothing points at starts a run; a cycle or a gap falls back to
        // name order for whatever is left.
        //
        public static List<QuestDefinition> InChain(string chain)
        {
            var steps = new List<QuestDefinition>();

            if (string.IsNullOrWhiteSpace(chain))
            {
                return steps;
            }

            foreach (QuestDefinition definition in All())
            {
                if (Same(definition.Chain, chain))
                {
                    steps.Add(definition);
                }
            }

            if (steps.Count == 0)
            {
                return steps;
            }

            var byId = new Dictionary<string, QuestDefinition>(
                StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < steps.Count; i++)
            {
                byId[steps[i].Id] = steps[i];
            }

            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Next.Length > 0)
                {
                    referenced.Add(steps[i].Next);
                }
            }

            var ordered = new List<QuestDefinition>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < steps.Count; i++)
            {
                if (referenced.Contains(steps[i].Id))
                {
                    continue;
                }

                QuestDefinition current = steps[i];

                while (current != null && seen.Add(current.Id))
                {
                    ordered.Add(current);

                    current =
                        current.Next.Length > 0 &&
                        byId.TryGetValue(current.Next, out QuestDefinition next)
                            ? next
                            : null;
                }
            }

            for (int i = 0; i < steps.Count; i++)
            {
                if (seen.Add(steps[i].Id))
                {
                    ordered.Add(steps[i]);
                }
            }

            return ordered;
        }

        private static bool ResolvesToMobile(string typeName)
        {
            Type type = ScriptCompiler.FindTypeByName(typeName);

            return type != null && typeof(Mobile).IsAssignableFrom(type);
        }

        private static bool ResolvesToCreature(string typeName)
        {
            Type type = ScriptCompiler.FindTypeByName(typeName);

            return type != null && typeof(BaseCreature).IsAssignableFrom(type);
        }

        //
        // "x,y" or "x,y,map". The map defaults to Felucca so a document can
        // be written without knowing the facet list.
        //
        public static bool TryParseLocation(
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

        //
        // Reads a creature definition's display name and base type. Used to
        // label an objective ("5 x Orcish Necromancer") without requiring the
        // author to repeat the name in the quest document.
        //
        public static bool TryResolveDefinition(
            string id,
            out string name,
            out string baseType,
            out string error)
        {
            name = null;
            baseType = null;
            error = null;

            if (string.IsNullOrWhiteSpace(id))
            {
                error = "definition id is empty.";
                return false;
            }

            string path = DefinitionSpawner.FindFile(
                id.Trim().ToLowerInvariant());

            if (path == null)
            {
                error = $"definition '{id}' does not exist.";
                return false;
            }

            try
            {
                using JsonDocument document =
                    JsonDocument.Parse(File.ReadAllText(path));

                JsonElement root = document.RootElement;
                string kind = StringOf(root, "kind");

                if (Same(kind, "item") || Same(kind, "quest"))
                {
                    error = $"definition '{id}' is a {kind}, not a creature.";
                    return false;
                }

                name = StringOf(root, "name");
                baseType = StringOf(root, "baseType");

                if (string.IsNullOrWhiteSpace(baseType))
                {
                    error =
                        $"definition '{id}' has no baseType, so it cannot be " +
                        "spawned as an objective target.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = $"definition '{id}' could not be read: {ex.Message}";
                return false;
            }
        }

        public static QuestDefinition Parse(
            JsonElement root,
            string fileId,
            out string error)
        {
            error = null;

            var definition = new QuestDefinition
            {
                Id = fileId,
                Name = StringOf(root, "name"),
                Title = StringOf(root, "title"),
                Description = StringOf(root, "description"),
                OfferMessage = StringOf(root, "offer"),
                RefuseMessage = StringOf(root, "refuse"),
                InProgressMessage = StringOf(root, "inProgress"),
                CompleteMessage = StringOf(root, "complete"),
                RestartDelaySeconds =
                    IntOf(root, "restartDelaySeconds", 0),
                DoneOnce = BoolOf(root, "doneOnce", false),
                Chain = Lower(StringOf(root, "chain"), string.Empty),
                Next = Lower(StringOf(root, "next"), string.Empty)
            };

            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                definition.Name = definition.Id;
            }

            if (string.IsNullOrWhiteSpace(definition.Title))
            {
                definition.Title = definition.Name;
            }

            string declared = StringOf(root, "id");

            if (!string.IsNullOrWhiteSpace(declared) &&
                !Same(declared, fileId))
            {
                Console.WriteLine(
                    $"[Quest] '{fileId}' declares id '{declared}'; the file " +
                    "name is authoritative.");
            }

            if (root.TryGetProperty("requires", out JsonElement requires) &&
                requires.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in requires.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    string required =
                        (entry.GetString() ?? string.Empty)
                        .Trim()
                        .ToLowerInvariant();

                    if (required.Length > 0 &&
                        !definition.Requires.Contains(required))
                    {
                        definition.Requires.Add(required);
                    }
                }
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

                    var objective = new QuestObjectiveDefinition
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
                        Message = StringOf(entry, "message"),
                        Destination = StringOf(entry, "destination"),
                        DestinationDefinition = FirstString(
                            entry,
                            "destinationDefinition",
                            "deliverTo"),
                        DestinationName = StringOf(entry, "destinationName"),
                        Amount = IntOf(entry, "amount", 1),
                        Label = IntOf(entry, "label", 0),
                        Seconds = IntOf(entry, "seconds", 0),
                        Radius = IntOf(entry, "radius", 4),
                        Consume = BoolOf(entry, "consume", false),
                        OnFoot = BoolOf(entry, "onFoot", false),
                        Night = BoolOf(entry, "night", false),
                        SpawnAtPlayer = BoolOf(entry, "spawnAtPlayer", false),
                        Alone = BoolOf(entry, "alone", false)
                    };

                    if (objective.DefinitionId.Length == 0 &&
                        objective.TypeName.Length == 0 &&
                        !Same(objective.Kind, "visit"))
                    {
                        error =
                            $"a {objective.Kind} objective needs 'type' " +
                            "(or 'definition' for a slay or ambush).";
                        return null;
                    }

                    if (objective.Name.Length == 0)
                    {
                        objective.Name = ResolveName(objective);
                    }

                    definition.Objectives.Add(objective);
                }
            }

            if (root.TryGetProperty("rewards", out JsonElement rewards) &&
                rewards.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in rewards.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    definition.Rewards.Add(
                        new QuestRewardDefinition
                        {
                            Kind = Lower(StringOf(entry, "kind"), "item"),
                            TypeName = StringOf(entry, "type"),
                            Name = StringOf(entry, "name"),
                            Amount = IntOf(entry, "amount", 1),
                            Hue = IntOf(entry, "hue", 0),
                            ItemName = StringOf(entry, "itemName")
                        });
                }
            }

            if (definition.Objectives.Count == 0)
            {
                error = "at least one objective is required.";
                return null;
            }

            return definition;
        }

        private static string ResolveName(
            QuestObjectiveDefinition objective)
        {
            if (string.Equals(
                    objective.Kind,
                    "visit",
                    StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(objective.Region))
                {
                    return objective.Region;
                }

                return string.IsNullOrWhiteSpace(objective.Location)
                    ? "the destination"
                    : "the place at " + objective.Location;
            }

            if (objective.DefinitionId.Length > 0)
            {
                if (TryResolveDefinition(
                        objective.DefinitionId,
                        out string name,
                        out _,
                        out _) &&
                    !string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }

                return Prettify(objective.DefinitionId);
            }

            Type type = ScriptCompiler.FindTypeByName(objective.TypeName);

            return type != null
                ? Prettify(type.Name)
                : objective.TypeName;
        }

        private static string Prettify(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string[] words = raw
                .Replace('-', ' ')
                .Replace('_', ' ')
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < words.Length; i++)
            {
                words[i] = char.ToUpperInvariant(words[i][0]) +
                           words[i].Substring(1);
            }

            return string.Join(" ", words);
        }

        private static string StringOf(JsonElement element, string property)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(property, out JsonElement value))
            {
                return string.Empty;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    return value.GetString() ?? string.Empty;

                case JsonValueKind.Number:
                    return value.ToString();

                case JsonValueKind.True:
                    return "true";

                case JsonValueKind.False:
                    return "false";

                default:
                    return string.Empty;
            }
        }

        private static string FirstString(
            JsonElement element,
            string first,
            string second)
        {
            string value = StringOf(element, first);

            return value.Length > 0 ? value : StringOf(element, second);
        }

        private static int IntOf(
            JsonElement element,
            string property,
            int fallback)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(property, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String &&
                int.TryParse(
                    value.GetString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out number))
            {
                return number;
            }

            return fallback;
        }

        private static bool BoolOf(
            JsonElement element,
            string property,
            bool fallback)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(property, out JsonElement value))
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

            if (value.ValueKind == JsonValueKind.String &&
                bool.TryParse(value.GetString(), out bool parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static string Lower(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value)
                ? fallback
                : value.Trim().ToLowerInvariant();
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(
                left ?? string.Empty,
                right ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
