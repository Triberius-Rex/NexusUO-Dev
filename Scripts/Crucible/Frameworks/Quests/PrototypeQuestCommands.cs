// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Commands;
using Server.Engines.Quests;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // In-game inspection and test surface for quest documents.
    //
    // list / info / validate / reload cover authoring without a restart;
    // give and state cover the runtime path; clear removes restart history
    // so a test does not have to wait out a delay.
    //
    public static class PrototypeQuestCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "PrototypeQuest",
                AccessLevel.GameMaster,
                OnCommand);
        }

        [Usage(
            "PrototypeQuest list | info <id> | chain <chainId> [player] | " +
            "validate | reload | give <id> [player] | state [player] | " +
            "clear <id> [player]")]
        [Description(
            "Inspects quest documents, walks a chain, offers one to a player, " +
            "and reports or clears the restart history kept in " +
            "Saves/Quests/PrototypeQuests.bin.")]
        private static void OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null || e.Length == 0)
            {
                PrintUsage(from);
                return;
            }

            switch (e.GetString(0).ToLowerInvariant())
            {
                case "list":
                    List(from);
                    break;

                case "info":
                    Info(from, e);
                    break;

                case "chain":
                    Chain(from, e);
                    break;

                case "validate":
                    Validate(from);
                    break;

                case "reload":
                    QuestDefinitions.Reload();
                    from.SendMessage("Quest definition cache cleared.");
                    break;

                case "give":
                    Give(from, e);
                    break;

                case "state":
                    State(from, e);
                    break;

                case "clear":
                    Clear(from, e);
                    break;

                default:
                    PrintUsage(from);
                    break;
            }
        }

        private static void List(Mobile from)
        {
            List<QuestDefinition> definitions = QuestDefinitions.All();

            if (definitions.Count == 0)
            {
                from.SendMessage(
                    $"No quest documents in {QuestDefinitions.Directory}.");

                return;
            }

            from.SendMessage($"{definitions.Count} quest document(s):");

            for (int i = 0; i < definitions.Count; i++)
            {
                QuestDefinition definition = definitions[i];

                from.SendMessage(
                    $"  {definition.Id} - {definition.Name} " +
                    $"({definition.Objectives.Count} objective(s), " +
                    $"{definition.Rewards.Count} reward(s))");
            }
        }

        private static void Info(Mobile from, CommandEventArgs e)
        {
            if (e.Length < 2)
            {
                PrintUsage(from);
                return;
            }

            QuestDefinition definition = QuestDefinitions.Load(e.GetString(1));

            if (definition == null)
            {
                from.SendMessage(
                    $"'{e.GetString(1)}' is not a quest document in " +
                    $"{QuestDefinitions.Directory}.");

                return;
            }

            from.SendMessage($"{definition.Id}: {definition.Name}");
            from.SendMessage($"  title: {definition.Title}");
            from.SendMessage(
                $"  restart: " +
                (definition.RestartDelaySeconds < 0
                    ? "never after quitting"
                    : definition.RestartDelaySeconds + "s") +
                (definition.DoneOnce ? ", one-time" : string.Empty));

            if (definition.Chain.Length > 0)
            {
                from.SendMessage($"  chain: {definition.Chain}");
            }

            if (definition.Requires.Count > 0)
            {
                from.SendMessage(
                    $"  requires: {string.Join(", ", definition.Requires)}");
            }

            if (definition.Next.Length > 0)
            {
                from.SendMessage($"  next: {definition.Next}");
            }

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                from.SendMessage(
                    $"  {QuestDefinitions.DescribeObjective(
                        definition.Objectives[i])}");
            }

            for (int i = 0; i < definition.Rewards.Count; i++)
            {
                QuestRewardDefinition reward = definition.Rewards[i];

                from.SendMessage(
                    $"  reward {reward.Kind} {reward.Amount} x " +
                    $"{(reward.Kind == "gold" ? "gold" : reward.TypeName)}" +
                    (string.IsNullOrWhiteSpace(reward.Name)
                        ? string.Empty
                        : $" \"{reward.Name}\""));
            }

            List<string> issues = QuestDefinitions.Validate(definition);

            if (issues.Count == 0)
            {
                from.SendMessage("  validation: ok");
                return;
            }

            for (int i = 0; i < issues.Count; i++)
            {
                from.SendMessage($"  issue: {issues[i]}");
            }
        }

        private static void Chain(Mobile from, CommandEventArgs e)
        {
            if (e.Length < 2)
            {
                from.SendMessage("Usage: PrototypeQuest chain <chainId> [player]");
                return;
            }

            string chain = e.GetString(1).Trim().ToLowerInvariant();
            PlayerMobile target = from as PlayerMobile;

            if (e.Length > 2)
            {
                target = FindPlayer(e.GetString(2));

                if (target == null)
                {
                    from.SendMessage(
                        $"No player named '{e.GetString(2)}' is online.");

                    return;
                }
            }

            List<QuestDefinition> steps = QuestDefinitions.InChain(chain);

            if (steps.Count == 0)
            {
                from.SendMessage(
                    $"No quest document names chain '{chain}'.");

                return;
            }

            from.SendMessage($"{steps.Count} step(s) in '{chain}':");

            for (int i = 0; i < steps.Count; i++)
            {
                QuestDefinition step = steps[i];
                string status = target == null
                    ? string.Empty
                    : " - " + Status(target, step);

                from.SendMessage(
                    $"  {i + 1}. {step.Id} ({step.Name}){status}");
            }
        }

        private static string Status(
            PlayerMobile player,
            QuestDefinition definition)
        {
            if (PrototypeQuestState.IsCompleted(player, definition.Id))
            {
                return "completed";
            }

            if (!PrototypeQuestState.MeetsRequirements(player, definition))
            {
                return "locked (needs " +
                       string.Join(", ", definition.Requires) + ")";
            }

            return "available";
        }

        private static void Validate(Mobile from)
        {
            List<QuestDefinition> definitions = QuestDefinitions.All();
            int issues = 0;

            for (int i = 0; i < definitions.Count; i++)
            {
                List<string> found =
                    QuestDefinitions.Validate(definitions[i]);

                for (int j = 0; j < found.Count; j++)
                {
                    issues++;
                    from.SendMessage(
                        $"{definitions[i].Id}: {found[j]}");
                }
            }

            from.SendMessage(
                $"{definitions.Count} quest document(s), {issues} issue(s). " +
                "Documents that failed to parse were reported on the console.");
        }

        private static void Give(Mobile from, CommandEventArgs e)
        {
            if (e.Length < 2)
            {
                PrintUsage(from);
                return;
            }

            QuestDefinition definition = QuestDefinitions.Load(e.GetString(1));

            if (definition == null)
            {
                from.SendMessage(
                    $"'{e.GetString(1)}' is not a quest document.");

                return;
            }

            PlayerMobile target = from as PlayerMobile;

            if (e.Length > 2)
            {
                target = FindPlayer(e.GetString(2));

                if (target == null)
                {
                    from.SendMessage(
                        $"No player named '{e.GetString(2)}' is online.");

                    return;
                }
            }

            if (target == null)
            {
                from.SendMessage(
                    "Run this as a player, or name one: " +
                    "PrototypeQuest give <id> <player>.");

                return;
            }

            if (target.Quests.Count >= 10)
            {
                from.SendMessage(
                    $"{target.Name} already has 10 quests.");

                return;
            }

            var quest = new PrototypeQuest(definition)
            {
                Owner = target
            };

            target.CloseGump(typeof(MondainQuestGump));
            target.SendGump(new MondainQuestGump(quest));

            if (from != target)
            {
                from.SendMessage(
                    $"Offered '{definition.Name}' to {target.Name}.");
            }
        }

        private static void State(Mobile from, CommandEventArgs e)
        {
            PlayerMobile target = from as PlayerMobile;

            if (e.Length > 1)
            {
                target = FindPlayer(e.GetString(1));

                if (target == null)
                {
                    from.SendMessage(
                        $"No player named '{e.GetString(1)}' is online.");

                    return;
                }
            }

            if (target == null)
            {
                from.SendMessage(
                    "Run this as a player, or name one: " +
                    "PrototypeQuest state <player>.");

                return;
            }

            List<KeyValuePair<string, QuestStateRecord>> records =
                PrototypeQuestState.Snapshot(target);

            if (records.Count == 0)
            {
                from.SendMessage(
                    $"{target.Name} has no prototype quest history.");

                return;
            }

            from.SendMessage($"{target.Name}:");

            for (int i = 0; i < records.Count; i++)
            {
                QuestStateRecord record = records[i].Value;

                string restart = record.RestartTime == DateTime.MaxValue
                    ? "never"
                    : record.RestartTime == DateTime.MinValue
                        ? "now"
                        : record.RestartTime.ToString("u");

                from.SendMessage(
                    $"  {records[i].Key}: " +
                    $"{(record.Completed ? "completed" : "not completed")}, " +
                    $"restart {restart}");
            }
        }

        private static void Clear(Mobile from, CommandEventArgs e)
        {
            if (e.Length < 2)
            {
                PrintUsage(from);
                return;
            }

            string id = e.GetString(1).Trim().ToLowerInvariant();
            PlayerMobile target = from as PlayerMobile;

            if (e.Length > 2)
            {
                target = FindPlayer(e.GetString(2));

                if (target == null)
                {
                    from.SendMessage(
                        $"No player named '{e.GetString(2)}' is online.");

                    return;
                }
            }

            if (target == null)
            {
                from.SendMessage(
                    "Run this as a player, or name one: " +
                    "PrototypeQuest clear <id> <player>.");

                return;
            }

            PrototypeQuestState.Clear(target, id);
            from.SendMessage($"Cleared '{id}' for {target.Name}.");
        }

        private static PlayerMobile FindPlayer(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile is PlayerMobile player &&
                    string.Equals(
                        player.Name,
                        name,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return player;
                }
            }

            return null;
        }

        private static void PrintUsage(Mobile from)
        {
            if (from == null)
            {
                return;
            }

            from.SendMessage(
                "Usage: PrototypeQuest list | info <id> | chain <chainId> " +
                "[player] | validate | reload | give <id> [player] | " +
                "state [player] | clear <id> [player]");
        }
    }
}
