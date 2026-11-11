using Server;
using Server.Commands;
using Server.Commands.Generic;
using Server.Items;
using Server.Mobiles;
using System;

namespace Server.Engines.JsonSpawner
{
    public static class JsonSpawnerGMTools
    {
        public static void Initialize()
        {
            TargetCommands.Register(new JAddMobCommand());
            TargetCommands.Register(new JAddItemCommand());
            TargetCommands.Register(new JAddTierCommand());
        }

        private class JAddMobCommand : BaseCommand
        {
            public JAddMobCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JAddMob" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                if (e.Length < 1)
                {
                    e.Mobile.SendMessage("Usage: JAddMob <template>");
                    return;
                }

                string template = e.GetString(0);
                Type t = ScriptCompiler.FindTypeByName(template);

                if (t == null)
                {
                    e.Mobile.SendMessage($"Template '{template}' not found.");
                    return;
                }

                Mobile mob = Activator.CreateInstance(t) as Mobile;
                if (mob == null)
                {
                    e.Mobile.SendMessage("Failed to create mobile.");
                    return;
                }

                mob.MoveToWorld(e.Mobile.Location, e.Mobile.Map);
                e.Mobile.SendMessage(1152, $"Spawned mobile '{template}'.");
            }
        }

        private class JAddItemCommand : BaseCommand
        {
            public JAddItemCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JAddItem" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                if (e.Length < 1)
                {
                    e.Mobile.SendMessage("Usage: JAddItem <itemID>");
                    return;
                }

                int itemID = e.GetInt32(0);

                Item item = new Item(itemID);
                item.MoveToWorld(e.Mobile.Location, e.Mobile.Map);

                e.Mobile.SendMessage(1152, $"Spawned item 0x{itemID:X}.");
            }
        }

        private class JAddTierCommand : BaseCommand
        {
            public JAddTierCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.Simple;
                Commands = new[] { "JAddTier" };
                ObjectTypes = ObjectTypes.All;
            }

            public override void Execute(CommandEventArgs e, object obj)
            {
                if (e.Length < 2)
                {
                    e.Mobile.SendMessage("Usage: JAddTier <SpawnerId> <TierNumber>");
                    return;
                }

                string id = e.GetString(0);
                int tier = e.GetInt32(1);

                if (!JsonSpawnerEngine.Definitions.TryGetValue(id, out var def))
                {
                    e.Mobile.SendMessage($"Spawner '{id}' not found.");
                    return;
                }

                if (def.TierAdvancementKills.ContainsKey(tier))
                {
                    e.Mobile.SendMessage($"Tier {tier} already exists.");
                    return;
                }

                def.TierAdvancementKills[tier] = 0;
                JsonSpawnerEngine.UpdateSpawnDefinition(id, def);
                JsonSpawnerEngine.ForceSaveDatabase();

                e.Mobile.SendMessage(1152, $"Added Tier {tier}.");
            }
        }
    }
}
