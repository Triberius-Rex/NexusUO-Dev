using System;
using Server;
using Server.Commands;
using Server.Commands.Generic;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerCommands : BaseCommand
    {
        public static void Initialize()
        {
            //
            // NexusUO uses TargetCommands.Register for BaseCommand subclasses.
            //
            TargetCommands.Register(new AddJsonSpawnCommand());
        }
    }

    // ============================================================
    //  MANUAL PROXY PLACEMENT COMMAND
    // ============================================================

    public class AddJsonSpawnCommand : BaseCommand
    {
        public AddJsonSpawnCommand()
        {
            AccessLevel = AccessLevel.Administrator;
            Supports = CommandSupport.Simple | CommandSupport.Self;

            Commands = new[] { "AddJsonSpawn", "AddJSpawn" };
            ObjectTypes = ObjectTypes.All;

            Usage = "AddJsonSpawn";
            Description = "Adds a JsonSpawner proxy node at the targeted location.";
        }

        public override void Execute(CommandEventArgs e, object obj)
        {
            IPoint3D p = obj as IPoint3D;
            if (p == null)
                return;

            //
            // Normalize target location
            //
            if (p is Item item)
                p = item.GetWorldTop();
            else if (p is Mobile mob)
                p = mob.Location;

            Point3D targetLoc = new Point3D(p);
            Mobile admin = e.Mobile;

            //
            // Generate unique ID
            //
            string newSpawnId = $"manual_spawn_{Guid.NewGuid().ToString()[..8]}";

            //
            // Create proxy node with readable name
            //
            JsonSpawnerProxy proxy = new JsonSpawnerProxy(newSpawnId, "Manual Json Spawner");

            //
            // Move proxy into the world FIRST
            //
            proxy.MoveToWorld(targetLoc, admin.Map);

            //
            // Create definition AFTER proxy is placed
            //
            JsonSpawnerEngine.CreateManualSpawnDefinition(newSpawnId, targetLoc, admin.Map);

            //
            // Register proxy AFTER definition exists
            //
            JsonSpawnerEngine.RegisterProxyObject(proxy);

            admin.SendMessage(1152, $"JsonSpawner proxy created with ID '{newSpawnId}'.");
            admin.SendMessage(1152, "Double-click the proxy or use [JProps to configure it.");
        }
    }
}
