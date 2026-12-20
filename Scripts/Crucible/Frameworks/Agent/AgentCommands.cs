// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.Json;

using Server.Commands;
using Server.Crucible.Frameworks.Events;
using Server.Crucible.Frameworks.Quests;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // One command box run: what was asked, and what came back.
    //
    // Error is set only when the call was refused or threw. A command that
    // ran and could not find its id answers with a line of text and Ok
    // true, because the box did run it: read Lines for the answer.
    //
    public sealed class AgentCommandRun
    {
        public bool Ok { get; set; }

        public string Usage { get; set; } = string.Empty;

        public string Line { get; set; } = string.Empty;

        public List<string> Lines { get; set; } = new List<string>();

        public string Error { get; set; } = string.Empty;
    }

    //
    // One row of the allowlist.
    //
    // A row is defined by its usage string - "Events status <id>" - and the
    // word and action the box must match come out of that string, so the
    // table cannot say one thing and match another. Alias is the in-game
    // spelling where it differs (PrototypeQuest), so a line pasted from the
    // client still runs.
    //
    public sealed class AgentCommandRow
    {
        public string[] Words { get; set; }

        public string Action { get; set; } = string.Empty;

        public string Usage { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;

        public AccessLevel Access { get; set; }

        //
        // True for a row that changes the running world. Both doors ask for an
        // explicit confirmation beside the line before such a row runs.
        //
        public bool Destructive { get; set; }

        public Func<string[], List<string>> Handler { get; set; }
    }

    //
    // The narrow command line: a fixed table of Crucible commands, run inside
    // the shard, with the reply returned as text instead of sent to a
    // character.
    //
    // Why a table and not CommandSystem.Handle: every handler there answers
    // with from.SendMessage, which is packet output to one client. A web
    // request has no character and no client, so it cannot read that reply.
    // These handlers call the same engine the commands call - EventEngine,
    // EventDefinitions, QuestDefinitions - and return the lines directly. No
    // packet is built, and nothing depends on a staff character being online.
    //
    // What is in and what is out: events and quests, because both are read
    // and controlled through a public engine API that needs no Mobile. Spawn
    // commands are out: [SpawnAudit and [JDebug print through a character or
    // the console, the rest take a target, and the respawn and purge rows
    // delete world entities behind a confirm word.
    //
    // This runs on the game thread. The two routes that call it hand the work
    // to GameThread.Run first, because the event engine and the definition
    // caches belong to that thread.
    //
    public static class AgentCommands
    {
        public const int MaxLineLength = 200;

        public const int MaxLines = 200;

        // Longest id the box will pass to a definition loader. Every loader
        // already refuses a bad id; this keeps a request from carrying a
        // paragraph.
        private const int MaxIdLength = 64;

        private static readonly AgentCommandRow[] Table = BuildTable();

        public static List<AgentCommandRow> All()
        {
            return new List<AgentCommandRow>(Table);
        }

        //
        // True when the line names a row that changes the running world and
        // needs confirm: true beside it. A refused or unknown line returns
        // false here and is answered by Run with its own error.
        //
        public static bool RequiresConfirmation(string line)
        {
            string text = (line ?? string.Empty).Trim();

            if (text.StartsWith(CommandSystem.Prefix, StringComparison.Ordinal))
            {
                text = text.Substring(CommandSystem.Prefix.Length).Trim();
            }

            string[] words = CommandSystem.Split(text);

            if (words.Length < 2)
            {
                return false;
            }

            AgentCommandRow row = Find(
                words[0].ToLowerInvariant(),
                words[1].ToLowerInvariant());

            return row != null && row.Destructive;
        }

        //
        // The confirmation flag out of a JSON body: {"line":"...","confirm":true}.
        // A plain text body, or JSON without a true flag, has no confirmation.
        //
        public static bool ReadConfirm(string body)
        {
            string text = (body ?? string.Empty).Trim();

            if (!text.StartsWith("{", StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(text);

                return document.RootElement.ValueKind == JsonValueKind.Object &&
                       document.RootElement.TryGetProperty(
                           "confirm",
                           out JsonElement confirm) &&
                       confirm.ValueKind == JsonValueKind.True;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        //
        // Run one line as the given rank. The line may carry the in-game
        // bracket or not, so "[Events status id" and "Events status id" are
        // the same request.
        //
        public static AgentCommandRun Run(string line, AccessLevel who)
        {
            var run = new AgentCommandRun
            {
                Line = (line ?? string.Empty).Trim()
            };

            if (run.Line.Length == 0)
            {
                return Fail(run, "No command given.");
            }

            if (run.Line.Length > MaxLineLength)
            {
                return Fail(
                    run,
                    "The line is longer than " + MaxLineLength + " characters.");
            }

            string text = run.Line.StartsWith(
                    CommandSystem.Prefix,
                    StringComparison.Ordinal)
                ? run.Line.Substring(CommandSystem.Prefix.Length).Trim()
                : run.Line;

            string[] words = CommandSystem.Split(text);

            string word = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;

            string action = words.Length > 1
                ? words[1].ToLowerInvariant()
                : string.Empty;

            AgentCommandRow row = Find(word, action);

            if (row == null)
            {
                return Fail(
                    run,
                    HasWord(word)
                        ? "Unknown action for '" + word + "'. Use: " + Usages(word) + "."
                        : "This box does not run '" + word +
                          "'. It runs events and quests.");
            }

            run.Usage = row.Usage;

            if (who < row.Access)
            {
                return Fail(
                    run,
                    row.Usage + " needs " + row.Access + " access; this caller is " +
                    who + ".");
            }

            string[] arguments = new string[Math.Max(0, words.Length - 2)];

            Array.Copy(words, 2, arguments, 0, arguments.Length);

            try
            {
                run.Lines = row.Handler(arguments) ?? new List<string>();
            }
            catch (Exception exception)
            {
                return Fail(run, "The command failed: " + exception.Message);
            }

            if (run.Lines.Count > MaxLines)
            {
                run.Lines.RemoveRange(MaxLines, run.Lines.Count - MaxLines);
                run.Lines.Add("[more lines cut]");
            }

            run.Ok = true;

            return run;
        }

        //
        // The line out of a JSON body: {"line":"Events status id"}. A body
        // that is not JSON is taken as the line itself, so a plain text POST
        // also works.
        //
        public static string ReadLine(string body)
        {
            string text = (body ?? string.Empty).Trim();

            if (text.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(text);

                    if (document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty(
                            "line",
                            out JsonElement line) &&
                        line.ValueKind == JsonValueKind.String)
                    {
                        return line.GetString().Trim();
                    }
                }
                catch (JsonException)
                {
                    // A body that only looks like JSON is still a line.
                }
            }

            return text;
        }

        private static AgentCommandRun Fail(AgentCommandRun run, string error)
        {
            run.Error = error;

            return run;
        }

        private static AgentCommandRow Find(string word, string action)
        {
            foreach (AgentCommandRow row in Table)
            {
                if (row.Action == action &&
                    Array.IndexOf(row.Words, word) >= 0)
                {
                    return row;
                }
            }

            return null;
        }

        private static bool HasWord(string word)
        {
            foreach (AgentCommandRow row in Table)
            {
                if (Array.IndexOf(row.Words, word) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string Usages(string word)
        {
            var usages = new List<string>();

            foreach (AgentCommandRow row in Table)
            {
                if (Array.IndexOf(row.Words, word) >= 0)
                {
                    usages.Add(row.Usage);
                }
            }

            return usages.Count == 0 ? "none" : string.Join(", ", usages);
        }

        //
        // A row is one usage line, its rank, one sentence for the page, and a
        // handler. The typed word and the action are read out of the usage, so
        // there is one place to change a line's wording.
        //
        private static AgentCommandRow Row(
            string usage,
            AccessLevel access,
            string summary,
            Func<string[], List<string>> handler,
            bool destructive = false)
        {
            string[] parts = CommandSystem.Split(usage);

            string word = parts[0].ToLowerInvariant();

            return new AgentCommandRow
            {
                Words = word == "quests"
                    ? new[] { "quests", "prototypequest" }
                    : new[] { word },
                Action = parts.Length > 1 ? parts[1].ToLowerInvariant() : string.Empty,
                Usage = usage,
                Summary = summary,
                Access = access,
                Destructive = destructive,
                Handler = handler
            };
        }

        private static AgentCommandRow[] BuildTable()
        {
            return new[]
            {
                Row(
                    "Events list",
                    AccessLevel.Seer,
                    "Every event document with its phase, duration and step count.",
                    EventsList),

                Row(
                    "Events status <id>",
                    AccessLevel.Seer,
                    "One run: phase, steps fired, outcome, participants, per-player progress, objectives, next start, validation issues.",
                    EventsStatus),

                Row(
                    "Events start <id> [force]",
                    AccessLevel.Seer,
                    "Starts the event now, ignoring its schedule; force starts past validation errors.",
                    EventsStart,
                    true),

                Row(
                    "Events stop <id>",
                    AccessLevel.Seer,
                    "Stops a running event and pays the top donors.",
                    EventsStop,
                    true),

                Row(
                    "Events reload",
                    AccessLevel.Seer,
                    "Re-reads the event documents from Encyclopedia/events/.",
                    EventsReload),

                Row(
                    "Quests list",
                    AccessLevel.GameMaster,
                    "Every quest document with its objective and reward counts.",
                    QuestsList),

                Row(
                    "Quests info <id>",
                    AccessLevel.GameMaster,
                    "One quest document: title, restart rule, chain, requirements and validation issues.",
                    QuestsInfo),

                Row(
                    "Quests chain <chainId>",
                    AccessLevel.GameMaster,
                    "Every step of a chain, in order.",
                    QuestsChain),

                Row(
                    "Quests validate",
                    AccessLevel.GameMaster,
                    "Checks every quest document for missing definitions, regions or classes.",
                    QuestsValidate),

                Row(
                    "Quests reload",
                    AccessLevel.GameMaster,
                    "Clears the quest definition cache so edited files are read again.",
                    QuestsReload)
            };
        }

        private static List<string> One(string line)
        {
            return new List<string> { line };
        }

        //
        // The id at args[index], or empty. A value longer than an id could be
        // is treated as missing, which makes the handler answer with its usage.
        //
        private static string Id(string[] args, int index)
        {
            if (args == null || index < 0 || index >= args.Length)
            {
                return string.Empty;
            }

            string value = (args[index] ?? string.Empty).Trim();

            return value.Length > MaxIdLength ? string.Empty : value;
        }

        // ============================================================
        //  EVENTS
        // ============================================================

        private static List<string> EventsList(string[] args)
        {
            List<EventEngine.EventStatus> events = EventEngine.DescribeAll();

            if (events.Count == 0)
            {
                return One("No event documents in Encyclopedia/events/.");
            }

            var lines = new List<string>();

            foreach (EventEngine.EventStatus status in events)
            {
                lines.Add(
                    $"{status.Id} - {status.Name} [{status.Phase}] " +
                    $"{status.DurationMinutes}m, {status.StepCount} step(s)");
            }

            return lines;
        }

        private static List<string> EventsStatus(string[] args)
        {
            string id = Id(args, 0);

            if (id.Length == 0)
            {
                return One("Usage: Events status <id>");
            }

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null)
            {
                return One($"No event document named '{id}'.");
            }

            EventEngine.EventStatus status = EventEngine.Describe(definition);

            var lines = new List<string>
            {
                $"{status.Id} - {status.Name}",
                "phase: " + status.Phase,
                $"steps fired: {status.StepsFired}/{status.StepCount}"
            };

            if (!string.IsNullOrEmpty(status.Outcome))
            {
                lines.Add("outcome: " + status.Outcome);
            }

            if (!string.IsNullOrEmpty(status.WaitingFor))
            {
                lines.Add("waiting for: " + status.WaitingFor);
            }

            lines.Add(
                status.Participants.Count == 0
                    ? "participants: none"
                    : $"participants: {status.Participants.Count} - " +
                      string.Join(", ", status.Participants));

            foreach (EventEngine.EventObjectiveStatus objective in status.Objectives)
            {
                lines.Add(
                    $"objective: {objective.Progress}/{objective.Amount} " +
                    objective.Name);
            }

            foreach (EventEngine.EventParticipantStatus participant in status.ParticipantProgress)
            {
                string progress = participant.Progress.Count == 0
                    ? "none"
                    : string.Join(", ", participant.Progress);

                lines.Add(
                    $"player: {participant.Name} - objectives [{progress}], " +
                    $"turn-ins {participant.TurnIns} " +
                    $"({participant.TurnInPoints} points)");
            }

            if (!string.IsNullOrEmpty(status.NextStartUtc))
            {
                lines.Add("next start: " + status.NextStartUtc);
            }

            lines.AddRange(EventDefinitions.Validate(definition));

            return lines;
        }

        private static List<string> EventsStart(string[] args)
        {
            string id = Id(args, 0);

            if (id.Length == 0)
            {
                return One("Usage: Events start <id> [force]");
            }

            bool force = string.Equals(
                Id(args, 1),
                "force",
                StringComparison.OrdinalIgnoreCase);

            return One(
                EventEngine.TryStart(id, force, out string error)
                    ? force
                        ? $"Started '{id}' anyway, past validation errors."
                        : $"Started '{id}'."
                    : error);
        }

        private static List<string> EventsStop(string[] args)
        {
            string id = Id(args, 0);

            if (id.Length == 0)
            {
                return One("Usage: Events stop <id>");
            }

            return One(
                EventEngine.TryStop(id, out string error)
                    ? $"Stopped '{id}'."
                    : error);
        }

        private static List<string> EventsReload(string[] args)
        {
            EventDefinitions.Reload();

            return One($"Reloaded {EventDefinitions.All().Count} event document(s).");
        }

        // ============================================================
        //  QUESTS
        // ============================================================

        private static List<string> QuestsList(string[] args)
        {
            List<QuestDefinition> definitions = QuestDefinitions.All();

            if (definitions.Count == 0)
            {
                return One($"No quest documents in {QuestDefinitions.Directory}.");
            }

            var lines = new List<string>
            {
                $"{definitions.Count} quest document(s):"
            };

            foreach (QuestDefinition definition in definitions)
            {
                lines.Add(
                    $"  {definition.Id} - {definition.Name} " +
                    $"({definition.Objectives.Count} objective(s), " +
                    $"{definition.Rewards.Count} reward(s))");
            }

            return lines;
        }

        private static List<string> QuestsInfo(string[] args)
        {
            string id = Id(args, 0);

            if (id.Length == 0)
            {
                return One("Usage: Quests info <id>");
            }

            QuestDefinition definition = QuestDefinitions.Load(id);

            if (definition == null)
            {
                return One(
                    $"'{id}' is not a quest document in " +
                    $"{QuestDefinitions.Directory}.");
            }

            var lines = new List<string>
            {
                $"{definition.Id}: {definition.Name}",
                "  title: " + definition.Title,
                "  restart: " +
                (definition.RestartDelaySeconds < 0
                    ? "never after quitting"
                    : definition.RestartDelaySeconds + "s") +
                (definition.DoneOnce ? ", one-time" : string.Empty)
            };

            if (definition.Chain.Length > 0)
            {
                lines.Add("  chain: " + definition.Chain);
            }

            if (definition.Requires.Count > 0)
            {
                lines.Add("  requires: " + string.Join(", ", definition.Requires));
            }

            if (definition.Next.Length > 0)
            {
                lines.Add("  next: " + definition.Next);
            }

            foreach (QuestObjectiveDefinition objective in definition.Objectives)
            {
                lines.Add("  " + QuestDefinitions.DescribeObjective(objective));
            }

            foreach (QuestRewardDefinition reward in definition.Rewards)
            {
                lines.Add(
                    $"  reward {reward.Kind} {reward.Amount} x " +
                    $"{(reward.Kind == "gold" ? "gold" : reward.TypeName)}" +
                    (string.IsNullOrWhiteSpace(reward.Name)
                        ? string.Empty
                        : $" \"{reward.Name}\""));
            }

            List<string> issues = QuestDefinitions.Validate(definition);

            if (issues.Count == 0)
            {
                lines.Add("  validation: ok");
            }

            foreach (string issue in issues)
            {
                lines.Add("  issue: " + issue);
            }

            return lines;
        }

        private static List<string> QuestsChain(string[] args)
        {
            string chain = Id(args, 0).ToLowerInvariant();

            if (chain.Length == 0)
            {
                return One("Usage: Quests chain <chainId>");
            }

            List<QuestDefinition> steps = QuestDefinitions.InChain(chain);

            if (steps.Count == 0)
            {
                return One($"No quest document names chain '{chain}'.");
            }

            var lines = new List<string>
            {
                $"{steps.Count} step(s) in '{chain}':"
            };

            for (int index = 0; index < steps.Count; index++)
            {
                lines.Add($"  {index + 1}. {steps[index].Id} ({steps[index].Name})");
            }

            return lines;
        }

        private static List<string> QuestsValidate(string[] args)
        {
            var lines = new List<string>();

            List<QuestDefinition> definitions = QuestDefinitions.All();
            int issues = 0;

            foreach (QuestDefinition definition in definitions)
            {
                foreach (string issue in QuestDefinitions.Validate(definition))
                {
                    issues++;
                    lines.Add($"{definition.Id}: {issue}");
                }
            }

            lines.Add(
                $"{definitions.Count} quest document(s), {issues} issue(s). " +
                "Documents that failed to parse were reported on the console.");

            return lines;
        }

        private static List<string> QuestsReload(string[] args)
        {
            QuestDefinitions.Reload();

            return One("Quest definition cache cleared.");
        }
    }
}
