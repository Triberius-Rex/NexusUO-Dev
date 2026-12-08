using System;
using System.IO;

using Server;
using Server.Commands;
using Server.Targeting;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // In-game entry points for the definition loop, so a builder can
    // verify create -> spawn -> fight without leaving the client.
    //
    // Both commands go through the same DefinitionSpawner the WebUX
    // uses; the command only parses arguments and reports the result.
    //
    public static class PrototypeCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "PrototypeSpawn",
                AccessLevel.GameMaster,
                PrototypeSpawn_OnCommand);

            CommandSystem.Register(
                "PrototypeInfo",
                AccessLevel.GameMaster,
                PrototypeInfo_OnCommand);
        }

        [Usage("PrototypeSpawn <definition id> [x y [z]] [facet]")]
        [Description(
            "Spawns a creature or item from Encyclopedia/<id>.json. With no " +
            "coordinates it targets like [Add; with coordinates it spawns " +
            "there directly.")]
        private static void PrototypeSpawn_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            if (e.Length < 1 || string.IsNullOrWhiteSpace(e.GetString(0)))
            {
                from.SendMessage(
                    33,
                    "Usage: PrototypeSpawn <definition id> [x y [z]] [facet]");
                return;
            }

            string id = e.GetString(0).Trim().ToLowerInvariant();
            string path = Path.Combine(
                DefinitionSpawner.StorageDirectory,
                id + ".json");

            if (!File.Exists(path))
            {
                from.SendMessage(33, $"No definition named '{id}' in Encyclopedia/.");
                return;
            }

            Map map = from.Map;
            Point3D? location = null;

            if (e.Length > 1)
            {
                if (!int.TryParse(e.GetString(1), out int x))
                {
                    //
                    // [PrototypeSpawn <id> trammel — a bare facet name
                    // means "target a spot on that facet".
                    //
                    if (e.Length == 2 &&
                        TryResolveMap(e.GetString(1), out Map namedMap))
                    {
                        map = namedMap;
                    }
                    else
                    {
                        from.SendMessage(
                            33,
                            "x and y must both be whole numbers, or give a " +
                            "facet name. Usage: PrototypeSpawn <definition id> " +
                            "[x y [z]] [facet]");
                        return;
                    }
                }
                else
                {
                    if (e.Length < 3 ||
                        !int.TryParse(e.GetString(2), out int y))
                    {
                        from.SendMessage(
                            33,
                            "Give both x and y as whole numbers. " +
                            "Usage: PrototypeSpawn <definition id> " +
                            "[x y [z]] [facet]");
                        return;
                    }

                    int z = from.Z;
                    int next = 3;

                    if (e.Length > 3 &&
                        int.TryParse(e.GetString(3), out int parsedZ))
                    {
                        z = parsedZ;
                        next = 4;
                    }

                    if (e.Length > next)
                    {
                        if (!TryResolveMap(e.GetString(next), out map))
                        {
                            from.SendMessage(
                                33,
                                $"Unknown facet '{e.GetString(next)}'. Use " +
                                "trammel, felucca, ilshenar, malas, tokuno or " +
                                "termur.");
                            return;
                        }

                        next++;
                    }

                    if (e.Length > next)
                    {
                        from.SendMessage(
                            33,
                            "Too many arguments. " +
                            "Usage: PrototypeSpawn <definition id> " +
                            "[x y [z]] [facet]");
                        return;
                    }

                    location = new Point3D(x, y, z);
                }
            }

            if (location == null)
            {
                from.Target = new PrototypeSpawnTarget(path, map);
                from.SendMessage(
                    1152,
                    $"Target a location for '{id}' (Esc to cancel).");
                return;
            }

            Report(from, DefinitionSpawner.Spawn(path, from, map, location, true));
        }

        private static void Report(Mobile from, SpawnResult result)
        {
            if (!result.Ok)
            {
                from.SendMessage(33, "Spawn failed: " + result.Error);
                return;
            }

            from.SendMessage(
                1152,
                $"Spawned {result.Name} at {result.X},{result.Y},{result.Z} " +
                $"on {result.Map}" +
                (result.Hits > 0
                    ? $" with {result.Hits}/{result.HitsMax} hits, damage " +
                      $"{result.DamageMin}-{result.DamageMax} and " +
                      $"{result.LootItems} loot items"
                    : String.Empty) +
                $" (serial 0x{result.Serial:X}).");

            foreach (string warning in result.Warnings)
            {
                from.SendMessage(53, warning);
            }
        }

        //
        // Targeting works like [Add: click the ground, an item or a
        // creature, and the definition lands around that point.
        //
        private class PrototypeSpawnTarget : Target
        {
            private readonly string _path;
            private readonly Map _map;

            public PrototypeSpawnTarget(string path, Map map)
                : base(12, true, TargetFlags.None)
            {
                _path = path;
                _map = map;
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                IPoint3D point = targeted as IPoint3D;

                if (point == null)
                {
                    from.SendMessage(33, "Target the ground, an item or a creature.");
                    return;
                }

                if (point is Item item)
                {
                    point = item.GetWorldTop();
                }
                else if (point is Mobile mobile)
                {
                    point = mobile.Location;
                }

                Report(
                    from,
                    DefinitionSpawner.Spawn(
                        _path,
                        from,
                        _map ?? from.Map,
                        new Point3D(point),
                        true));
            }

            protected override void OnTargetCancel(
                Mobile from,
                TargetCancelType cancelType)
            {
                from.SendMessage("Spawn cancelled.");
            }
        }

        [Usage("PrototypeInfo <template>")]
        [Description(
            "Reports whether a spawn template resolves to an encyclopedia " +
            "definition or to a compiled class.")]
        private static void PrototypeInfo_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            if (e.Length < 1 || string.IsNullOrWhiteSpace(e.GetString(0)))
            {
                from.SendMessage(33, "Usage: PrototypeInfo <template>");
                return;
            }

            string template = e.GetString(0).Trim();

            if (DefinitionSpawner.TryFind(template, out string path))
            {
                bool isItem = DefinitionSpawner.IsItemDefinition(path);

                from.SendMessage(
                    1152,
                    $"'{template}' -> definition {Path.GetFileName(path)} " +
                    $"'{(isItem ? "item" : "creature")}'.");

                return;
            }

            Type type = ScriptCompiler.FindTypeByName(template);

            if (type == null)
            {
                from.SendMessage(
                    33,
                    $"'{template}' is neither a definition nor a compiled type.");
                return;
            }

            string kind = typeof(Mobile).IsAssignableFrom(type)
                ? "mobile"
                : typeof(Item).IsAssignableFrom(type)
                    ? "item"
                    : "unsupported";

            from.SendMessage(
                1152,
                $"'{template}' -> compiled type {type.Name} '{kind}'.");
        }

        private static bool TryResolveMap(string name, out Map map)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "trammel":
                    map = Map.Trammel;
                    return true;

                case "felucca":
                    map = Map.Felucca;
                    return true;

                case "ilshenar":
                    map = Map.Ilshenar;
                    return true;

                case "malas":
                    map = Map.Malas;
                    return true;

                case "tokuno":
                    map = Map.Tokuno;
                    return true;

                case "termur":
                    map = Map.TerMur;
                    return true;

                default:
                    map = null;
                    return false;
            }
        }
    }
}
