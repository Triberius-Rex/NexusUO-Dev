// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NexusUO.Headless.Scenarios;
using NexusUO.Headless.Testing;
using NexusUO.Headless.Tools;
using NexusUO.Headless.Transport;

namespace NexusUO.Headless
{
    /// <summary>
    ///     The command line. Everything is a subcommand, so one binary is the
    ///     census, the runner, the fuzzer, the soak and the version matrix.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var options = new SessionOptions();
            var rest = new List<string>();

            for (int i = 0; i < args.Length; ++i)
            {
                string arg = args[i];

                switch (arg)
                {
                    case "--host":
                        options.Host = Next(args, ref i);
                        break;
                    case "--port":
                        options.Port = int.Parse(Next(args, ref i));
                        break;
                    case "--account":
                        options.Account = Next(args, ref i);
                        break;
                    case "--password":
                        options.Password = Next(args, ref i);
                        break;
                    case "--version":
                        options.Version = Next(args, ref i);
                        break;
                    case "--character":
                        options.CharacterName = Next(args, ref i);
                        break;
                    case "--slot":
                        options.Slot = int.Parse(Next(args, ref i));
                        break;
                    case "--player-account":
                        options.PlayerAccount = Next(args, ref i);
                        break;
                    case "--player-password":
                        options.PlayerPassword = Next(args, ref i);
                        break;
                    case "--player-character":
                        options.PlayerCharacter = Next(args, ref i);
                        break;
                    case "--kick-wait":
                        options.KickWait = int.Parse(Next(args, ref i));
                        break;
                    case "--trade-spacing-ms":
                        options.TradeSpacingMs = int.Parse(Next(args, ref i));
                        break;
                    default:
                        rest.Add(arg);
                        break;
                }
            }

            string command = rest.Count > 0 ? rest[0] : "help";

            int Int(string name, int fallback)
            {
                int index = rest.IndexOf(name);

                return index >= 0 && index + 1 < rest.Count ? int.Parse(rest[index + 1]) : fallback;
            }

            string Text(string name, string fallback)
            {
                int index = rest.IndexOf(name);

                return index >= 0 && index + 1 < rest.Count ? rest[index + 1] : fallback;
            }

            bool Has(string name) => rest.Contains(name);

            try
            {
                switch (command)
                {
                    case "help":
                    case "--help":
                    case "-h":
                        Help();

                        return 0;
                    case "create-character":
                        return CreateCharacter(options, rest.Skip(1).ToList());
                    case "list":
                        foreach (ScenarioDefinition scenario in BuiltIn.All())
                        {
                            Console.WriteLine($"{scenario.Name,-18} {scenario.Description}");
                        }

                        return 0;
                    case "run":
                        {
                            var names = new List<string>();

                            for (int index = 1; index < rest.Count; ++index)
                            {
                                string arg = rest[index];

                                if (arg == "--repeat" || arg == "--item")
                                {
                                    ++index;
                                    continue;
                                }

                                if (arg.StartsWith("--"))
                                {
                                    continue;
                                }

                                names.Add(arg);
                            }

                            return RunScenarios(options, names, Int("--repeat", 1), Text("--item", null));
                        }
                    case "stand":
                        return Stand.Run(options, Int("--seconds", 3600), Console.Out);
                    case "probe":
                        return Probe.Run(
                            options,
                            Int("--seconds", 3),
                            Int("--use", 0),
                            Text("--say", null),
                            Text("--walk", null),
                            Int("--menu", 0),
                            Int("--tooltip", 0),
                            Has("--war"),
                            Has("--pack"),
                            Has("--all"),
                            Has("--sell"),
                            Console.Out);
                    case "census":
                        return Census.Run(options, Int("--seconds", 5), Console.Out);
                    case "sniff":
                        return Sniffer.Run(options, Int("--seconds", 5), Console.Out);
                    case "fuzz":
                        return Fuzzer.Run(options, Int("--rounds", 40), rest.Contains("--random"), Console.Out);
                    case "soak":
                        return Soak.Run(options, Int("--clients", 5), Int("--seconds", 10), Int("--parallel", 5), Console.Out).Failed == 0 ? 0 : 6;
                    case "matrix":
                        return VersionMatrix.Run(options, Console.Out);
                    case "template":
                        return Template(rest.Count > 1 ? rest[1] : "example", Text("--out", null));
                    case "golden":
                        return Golden(options, Text("--image", "gump.png"), Text("--golden", "gump.golden.png"));
                    default:
                        Console.WriteLine($"Unknown command '{command}'.");
                        Help();

                        return 1;
                }
            }
            catch (UnknownPacketException unknown)
            {
                Console.WriteLine(unknown.Message);

                return 2;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"{ex.GetType().Name}: {ex.Message}");

                if (ex.StackTrace != null)
                {
                    Console.WriteLine(ex.StackTrace);
                }

                return 1;
            }
        }

        private static int CreateCharacter(SessionOptions options, List<string> args)
        {
            string name = (options.CharacterName ?? "").Trim();

            if (name.Length == 0)
            {
                Console.WriteLine("create-character needs --character <name>.");

                return 1;
            }

            if (!CharacterName.IsValid(name, out string reason))
            {
                Console.WriteLine(
                    $"create-character will not use the name \"{name}\": the name {reason}. Nothing was sent, so no character was created.");

                return 1;
            }

            var create = new CreateCharacterOptions();
            bool confirm = false;

            for (int index = 0; index < args.Count; ++index)
            {
                string arg = args[index];
                string Value()
                {
                    if (index + 1 >= args.Count)
                    {
                        throw new ArgumentException($"{arg} needs a value.");
                    }

                    return args[++index];
                }

                string error;

                switch (arg)
                {
                    case "--confirm":
                        confirm = true;
                        break;
                    case "--race":
                        if (!create.SetRace(Value(), out error))
                        {
                            Console.WriteLine($"create-character will not use these options: {error}.");

                            return 1;
                        }

                        break;
                    case "--gender":
                        if (!create.SetGender(Value(), out error))
                        {
                            Console.WriteLine($"create-character will not use these options: {error}.");

                            return 1;
                        }

                        break;
                    case "--female":
                        create.Female = true;
                        break;
                    case "--profession":
                        if (!int.TryParse(Value(), out int profession))
                        {
                            Console.WriteLine("create-character will not use these options: the profession must be a number from 0 to 7.");

                            return 1;
                        }

                        create.Profession = profession;
                        break;
                    case "--stats":
                        if (!create.SetStats(Value(), out error))
                        {
                            Console.WriteLine($"create-character will not use these options: {error}.");

                            return 1;
                        }

                        break;
                    case "--skills":
                        if (!create.SetSkills(Value(), out error))
                        {
                            Console.WriteLine($"create-character will not use these options: {error}.");

                            return 1;
                        }

                        break;
                    case "--city":
                        if (!create.SetCity(Value(), out error))
                        {
                            Console.WriteLine($"create-character will not use these options: {error}.");

                            return 1;
                        }

                        break;
                    case "--skin-hue":
                    case "--hair":
                    case "--hair-hue":
                    case "--beard":
                    case "--beard-hue":
                    case "--shirt-hue":
                    case "--pants-hue":
                        if (!int.TryParse(Value(), out int look))
                        {
                            Console.WriteLine($"create-character will not use these options: {arg} needs a number.");

                            return 1;
                        }

                        switch (arg)
                        {
                            case "--skin-hue": create.SkinHue = look; break;
                            case "--hair": create.HairStyle = look; break;
                            case "--hair-hue": create.HairHue = look; break;
                            case "--beard": create.BeardStyle = look; break;
                            case "--beard-hue": create.BeardHue = look; break;
                            case "--shirt-hue": create.ShirtHue = look; break;
                            case "--pants-hue": create.PantsHue = look; break;
                        }

                        break;
                    default:
                        Console.WriteLine($"create-character does not know the option {arg}.");

                        return 1;
                }
            }

            if (!create.Validate(out string optionError))
            {
                Console.WriteLine($"create-character will not use these options: the options are not valid: {optionError}.");

                return 1;
            }

            if (!confirm)
            {
                Console.WriteLine(
                    $"No character was created. Add --confirm to create \"{name}\" on {options.Account}@{options.Host}:{options.Port}: {create.Describe()}.");

                return 1;
            }

            using var session = new Session(options);

            session.Connect();
            session.CreateCharacter(name, create);

            Console.WriteLine(
                $"created {session.World.PlayerName} 0x{session.World.PlayerSerial:X8} at {session.World.X},{session.World.Y},{session.World.Z}");

            return 0;
        }

        private static int RunScenarios(SessionOptions options, List<string> names, int repeat, string vendorItem)
        {
            List<ScenarioDefinition> scenarios = Resolve(names, vendorItem);

            if (scenarios.Count == 0)
            {
                Console.WriteLine("No scenario matched. Run `list`, or give a JSON file path.");

                return 1;
            }

            int failures = 0;

            foreach (ScenarioDefinition scenario in scenarios)
            {
                for (int run = 0; run < repeat; ++run)
                {
                    var perRun = new SessionOptions
                    {
                        Host = options.Host,
                        Port = options.Port,
                        Account = scenario.Account ?? options.Account,
                        Password = scenario.Password ?? options.Password,
                        Version = options.Version,
                        CharacterName = scenario.Character ?? options.CharacterName,
                        TradeSpacingMs = options.TradeSpacingMs,
                        KeepPacketLog = true
                    };

                    using var session = new Session(perRun);

                    try
                    {
                        session.Connect();
                        session.Enter();

                        ScenarioResult result = ScenarioRunner.Run(session, scenario, perRun);

                        Console.WriteLine(result);

                        if (!result.Passed)
                        {
                            failures++;
                            Console.WriteLine("  journal:");
                            Console.WriteLine(Indent(result.Journal));
                            Console.WriteLine("  trace:");
                            Console.WriteLine(Indent(string.Join(Environment.NewLine, result.Trace)));
                        }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        Console.WriteLine($"FAIL {scenario.Name}: could not start: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }

            Console.WriteLine();

            return failures == 0 ? 0 : 7;
        }

        private static List<ScenarioDefinition> Resolve(List<string> names, string vendorItem)
        {
            var all = BuiltIn.All();

            if (!string.IsNullOrEmpty(vendorItem))
            {
                all = all.ConvertAll(scenario =>
                    scenario.Name == "vendor" ? BuiltIn.Vendor(vendorItem) : scenario);
            }

            var chosen = new List<ScenarioDefinition>();

            if (names.Count == 0)
            {
                names = new List<string> { "login" };
            }

            foreach (string name in names)
            {
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(name))
                {
                    chosen.Add(ScenarioDefinition.Load(name));

                    continue;
                }

                List<ScenarioDefinition> matches = all.FindAll(
                    s => s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));

                chosen.AddRange(matches);
            }

            return chosen;
        }

        private static int Template(string name, string path)
        {
            var scenario = new ScenarioDefinition
            {
                Name = name,
                Description = "Describe the one thing this proves.",
                Steps = new List<ScenarioStep>
                {
                    new ScenarioStep { Command = "FlameText HELLO", Note = "run a command" },
                    new ScenarioStep { ExpectJournal = "HELLO", Note = "the reply names the word" },
                    new ScenarioStep { ExpectEffect = BuiltIn.FlamePillar, ExpectEffectNearRange = 12, Note = "a pillar appeared" }
                }
            };

            path ??= name + ".json";
            scenario.Save(path);

            Console.WriteLine($"wrote {path}");

            return 0;
        }

        private static int Golden(SessionOptions options, string imagePath, string goldenPath)
        {
            using var session = new Session(options);

            session.Connect();
            session.Enter();

            Console.WriteLine("Waiting for a gump. Use an item or run a command that opens one.");

            if (!session.WaitForGump(TimeSpan.FromSeconds(20)))
            {
                Console.WriteLine("No gump arrived, so there is nothing to draw.");

                return 8;
            }

            string hash = GumpImage.Render(session.World.LatestGump, imagePath);

            Console.WriteLine($"wrote {imagePath} ({hash[..16]}…)");

            if (!File.Exists(goldenPath))
            {
                File.Copy(imagePath, goldenPath, true);
                Console.WriteLine($"no golden existed, so {goldenPath} is now the reference");

                return 0;
            }

            bool same = GumpImage.Compare(goldenPath, imagePath, out string detail);

            Console.WriteLine(same ? detail : "MISMATCH: " + detail);

            return same ? 0 : 9;
        }

        private static string Indent(string text)
        {
            return string.Join(
                Environment.NewLine,
                (text ?? "").Split('\n').Select(line => "    " + line.TrimEnd()));
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
            {
                throw new ArgumentException($"{args[i]} needs a value.");
            }

            return args[++i];
        }

        private static void Help()
        {
            Console.WriteLine(
                "NexusUO headless client\n\n" +
                "  run [names|file.json] [--repeat N] [--item selector]   run scenarios (default: login);\n" +
                "        --item sets the graphic or name the built-in vendor check trades (default 0xF6B)\n" +
                "  create-character --character name [--race human|elf|gargoyle] [--gender male|female]\n" +
                "        [--profession 0..7] [--stats S,D,I] [--skills Name:Value,...] [--city N|name]\n" +
                "        [--skin-hue N] [--hair N] [--hair-hue N] [--beard N] [--beard-hue N]\n" +
                "        [--shirt-hue N] [--pants-hue N] --confirm  create one character and enter the world with it\n" +
                "  list                                 list built-in scenarios\n" +
                "  stand [--seconds N]                  log in and stay connected, sending nothing but pings\n" +
                "  probe [--seconds N] [--use serial] [--say text] [--walk dirs] [--menu serial [--sell]] [--tooltip serial]\n" +
                "        [--war] [--pack] [--all]      log in, act once, print what the stream says\n" +
                "  census [--seconds N]                 log in, print every packet the shard sends\n" +
                "  sniff [--seconds N]                  send the account login, print what comes back, expect nothing\n" +
                "  fuzz [--rounds N] [--random]         send broken input, then prove the shard still serves\n" +
                "  soak [--clients N] [--seconds N] [--parallel N]   many sessions at once\n" +
                "  matrix [--player-account name --player-password pass]\n" +
                "        [--player-character name] [--kick-wait N]  log in once per client version; the player pass waits N s (default 22)\n" +
                "  template <name> [--out file]          write a scenario file to edit\n" +
                "  golden [--image file] [--golden file] draw the next gump and compare it with a reference\n\n" +
                "Connection options: --host --port --account --password --version --character --slot --trade-spacing-ms\n" +
                "Matrix options: --player-account --player-password --player-character --kick-wait\n" +
                "Exit codes: 0 ok, 1 error, 2 unknown server packet, 3 login for fuzz missing,\n" +
                "            4 shard dead after fuzz, 5 no version accepted, 6 soak failures,\n" +
                "            7 scenario failed, 8 no gump, 9 golden mismatch");
        }
    }
}
