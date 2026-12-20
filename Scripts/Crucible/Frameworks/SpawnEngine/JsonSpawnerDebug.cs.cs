// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server;
using Server.Commands;
using Server.Commands.Generic;
using System;
using System.Linq;

namespace Server.Engines.JsonSpawner
{
    public static class JsonSpawnerDebug
    {
        internal static void Initialize()
        {
            TargetCommands.Register(new JDebugCommand());
            TargetCommands.Register(new JDebugNodeCommand());
            TargetCommands.Register(new JDebugStateCommand());
            TargetCommands.Register(new JDebugQueueCommand());
            TargetCommands.Register(new JDebugOwnershipCommand());
        }

        private class JDebugCommand : BaseCommand
        {
            public JDebugCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JDebug" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                var from = e.Mobile;

                from.SendMessage(1152, "=== JsonSpawner Debug Summary ===");
                from.SendMessage($"Definitions: {JsonSpawnerEngine.Definitions.Count}");
                from.SendMessage($"Active States: {JsonSpawnerEngine.ActiveStates.Count}");
                from.SendMessage($"Ownership Entries: {JsonSpawnerEngine.Ownership.Count}");
                from.SendMessage($"Respawn Queue: {JsonSpawnerEngine.RespawnQueue.Count}");
            }
        }

        private class JDebugNodeCommand : BaseCommand
        {
            public JDebugNodeCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JDebugNode" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                if (e.Length < 1)
                {
                    e.Mobile.SendMessage("Usage: JDebugNode <SpawnerId>");
                    return;
                }

                string id = e.GetString(0);

                if (!JsonSpawnerEngine.Definitions.TryGetValue(id, out var def))
                {
                    e.Mobile.SendMessage($"Spawner '{id}' not found.");
                    return;
                }

                var from = e.Mobile;

                from.SendMessage(1152, $"=== Definition: {id} ===");
                from.SendMessage($"Map: {def.Map?.Name}");
                from.SendMessage($"Location: {def.Location}");
                from.SendMessage($"Radius: {def.Radius}");
                from.SendMessage($"MinDelay: {def.MinDelay}");
                from.SendMessage($"MaxDelay: {def.MaxDelay}");
                from.SendMessage($"Progressive: {def.IsProgressive}");

                foreach (var entry in def.SpawnEntries)
                    from.SendMessage($"  {entry.TemplateName}: Min={entry.MinCount}, Max={entry.MaxCount}, Tier={entry.Tier}");
            }
        }

        private class JDebugStateCommand : BaseCommand
        {
            public JDebugStateCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JDebugState" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                if (e.Length < 1)
                {
                    e.Mobile.SendMessage("Usage: JDebugState <SpawnerId>");
                    return;
                }

                string id = e.GetString(0);

                if (!JsonSpawnerEngine.ActiveStates.TryGetValue(id, out var state))
                {
                    e.Mobile.SendMessage($"Active state for '{id}' not found.");
                    return;
                }

                var from = e.Mobile;

                from.SendMessage(1152, $"=== Active State: {id} ===");
                from.SendMessage($"Current Tier: {state.CurrentTier}");
                from.SendMessage($"Kills In Tier: {state.KillsInCurrentTier}");
                from.SendMessage($"Last Activity: {state.LastProgressiveActivity}");

                foreach (var entity in state.LiveEntities)
                {
                    if (entity is Mobile mob)
                    {
                        from.SendMessage(
                            $"Mobile={mob.GetType().Name} @ {mob.Location}");
                    }
                    else if (entity is Item item)
                    {
                        from.SendMessage(
                            $"Item={item.GetType().Name} @ {item.Location}");
                    }
                }
            }
        }

        private class JDebugQueueCommand : BaseCommand
        {
            public JDebugQueueCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JDebugQueue" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                var from = e.Mobile;

                from.SendMessage(1152, "=== Respawn Queue ===");

                foreach (var node in JsonSpawnerEngine.RespawnQueue)
                {
                    from.SendMessage(
                        $"Spawner={node.SpawnState.Definition.Id}, Entry={node.TargetEntry.TemplateName}, Exec={node.ExecutionTime}");
                }
            }
        }

        private class JDebugOwnershipCommand : BaseCommand
        {
            public JDebugOwnershipCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JDebugOwnership" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                var from = e.Mobile;

                from.SendMessage(1152, "=== Ownership Map ===");

                foreach (var kv in JsonSpawnerEngine.Ownership)
                {
                    object o = kv.Key;
                    var (id, state, entryId) = kv.Value;

                    if (o is Mobile m)
                        from.SendMessage($"Mobile={m.GetType().Name}, Spawner={id}, Loc={m.Location}");
                    else if (o is Item it)
                        from.SendMessage($"Item={it.GetType().Name}, Spawner={id}, Loc={it.Location}");
                    else
                        from.SendMessage($"Unknown={o.GetType().Name}, Spawner={id}");
                }
            }
        }
    }
}
