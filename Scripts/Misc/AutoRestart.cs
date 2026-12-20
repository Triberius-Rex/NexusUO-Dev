using Server.Commands;

using System;
using System.IO;
using System.Diagnostics;

namespace Server.Misc
{
    public class AutoRestart : Timer
    {
        private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(10);  // how long the server should remain active before restart (period of 'server wars')
        private static readonly TimeSpan WarningDelay = TimeSpan.FromMinutes(1.0); // at what interval should the shutdown message be displayed?

        public static DateTime RestartTime { get; private set; }
        public static bool Restarting { get; private set; }
        public static Timer Timer { get; private set; }
        public static bool DoneWarning { get; private set; }

        public static bool Enabled = Config.Get("AutoRestart.Enabled", false);
        public static int Hour = Config.Get("AutoRestart.Hour", 12);
        public static int Minutes = Config.Get("AutoRestart.Minute", 0);
        public static int Frequency = Config.Get("AutoRestart.Frequency", 24);

        public static readonly bool IsWindowsHost = OperatingSystem.IsWindows();

        public static readonly string RecompilePath = Path.Combine(
            Core.BaseDirectory,
            IsWindowsHost
                ? (Core.Debug ? "Compile.WIN - Debug.bat" : "Compile.WIN - Release.bat")
                : "dotnet");

        public AutoRestart()
            : base(TimeSpan.FromSeconds(1.0), TimeSpan.FromSeconds(1.0))
        {
        }

        public static void Initialize()
        {
            CommandSystem.Register("Restart", AccessLevel.Administrator, Restart_OnCommand);
            CommandSystem.Register("Shutdown", AccessLevel.Administrator, Shutdown_OnCommand);

            if (Enabled)
            {
                DateTime now = DateTime.Now;
                DateTime force = new DateTime(now.Year, now.Month, now.Day, Hour, Minutes, 0);

                if (now > force)
                {
                    force += TimeSpan.FromHours(Frequency);
                }

                RestartTime = force;

                BeginTimer();

                Utility.WriteConsoleColor(ConsoleColor.Magenta, "[Auto Restart] Configured for {0}:{1}:00, every {2} hours!", RestartTime.Hour, RestartTime.Minute, Frequency);
                Utility.WriteConsoleColor(ConsoleColor.Magenta, "[Auto Restart] Next Shard Restart: {0}", RestartTime.ToString());
            }
        }

        public static void Restart_OnCommand(CommandEventArgs e)
        {
            if (Restarting)
            {
                e.Mobile.SendMessage("The server is already restarting.");
            }
            else
            {
                e.Mobile.SendMessage("You have initiated server restart.");

                Mobile from = e.Mobile;

                StopTimer();

                bool recompile = e.Arguments.Length > 0 && e.Arguments[0].ToLower() == "true";

                if (recompile)
                {
                    if (IsWindowsHost && !File.Exists(RecompilePath))
                    {
                        e.Mobile.SendMessage("Unable to Re-Compile due to missing file: {0}", RecompilePath);
                        recompile = false;
                    }
                    else
                    {
                        e.Mobile.SendMessage("Recompiling after restart!");
                    }
                }

                DelayCall(TimeSpan.FromSeconds(1), () =>
                    {
                        if (!SaveBeforeStop(from, "restart"))
                            return;

                        Restarting = true;
                        TimedShutdown(true, recompile);
                    });
            }
        }

        public static void Shutdown_OnCommand(CommandEventArgs e)
        {
            if (Restarting)
            {
                e.Mobile.SendMessage("The server is already shutting down.");
            }
            else
            {
                e.Mobile.SendMessage("You have initiated server shutdown.");

                Mobile from = e.Mobile;

                StopTimer();

                DelayCall(TimeSpan.FromSeconds(1), () =>
                {
                    if (!SaveBeforeStop(from, "shutdown"))
                        return;

                    Restarting = true;
                    TimedShutdown(false);
                });
            }
        }

        private static void BeginTimer()
        {
            StopTimer();

            Timer = new AutoRestart();
            Timer.Start();
        }

        private static void StopTimer()
        {
            if (Timer != null)
            {
                Timer.Stop();
                Timer = null;
            }
        }

        protected override void OnTick()
        {
            if (Restarting || !Enabled)
                return;

            if (WarningDelay > TimeSpan.Zero && !DoneWarning && RestartTime - WarningDelay < DateTime.Now)
            {
                World.Broadcast(0x22, true, "The server will be going down in about {0} minute{1}.", WarningDelay.TotalMinutes.ToString(), WarningDelay.TotalMinutes == 1 ? "" : "s");

                DoneWarning = true;
                return;
            }

            if (DateTime.Now < RestartTime)
            {
                return;
            }

            if (!AutoSave.TrySave())
            {
                DoneWarning = false;
                RestartTime = DateTime.Now.AddMinutes(5);

                const string message =
                    "The scheduled save failed; the restart is cancelled and " +
                    "will be tried again in 5 minutes.";

                World.Broadcast(0x35, true, message);
                Console.WriteLine("WARNING: " + message);
                return;
            }

            Restarting = true;

            TimedShutdown(true);
        }

        //
        // One rule for every save-and-stop path here: use TrySave, and stop
        // only when a save reached the disk. A failed save leaves the shard
        // running; a manual command tells its initiator, the schedule waits
        // five minutes before it tries again.
        //
        private static bool SaveBeforeStop(Mobile initiator, string action)
        {
            if (AutoSave.TrySave())
            {
                return true;
            }

            string message =
                $"The {action} was cancelled because the world save failed. " +
                "The shard stays up.";

            if (initiator != null)
            {
                initiator.SendMessage(33, message);
            }
            else
            {
                World.Broadcast(0x35, true, message);
            }

            Console.WriteLine("WARNING: " + message);

            if (Enabled)
            {
                DoneWarning = false;
                BeginTimer();
            }

            return false;
        }

        private static void TimedShutdown(bool restart)
        {
            TimedShutdown(restart, false);
        }

        //
        // Linux and macOS have no Compile.WIN bat. Run the same solution build
        // in place and wait for it: the shard is already counting down the
        // ten-second warning, so the operator sees the build result before
        // Core.Kill restarts the process. A failed build still restarts on the
        // old binaries and prints one warning, the same as the Windows path.
        //
        private static void RecompileOnUnix()
        {
            Console.WriteLine("Recompiling before restart: dotnet build NexusUO.sln ...");
            Console.Out.Flush();

            try
            {
                var info = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    WorkingDirectory = Core.BaseDirectory,
                    UseShellExecute = false
                };

                info.ArgumentList.Add("build");
                info.ArgumentList.Add("NexusUO.sln");
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add(Core.Debug ? "Debug" : "Release");

                using (Process build = Process.Start(info))
                {
                    if (build == null)
                    {
                        Console.WriteLine("WARNING: the recompile could not be started; the restart continues on the old binaries.");
                        return;
                    }

                    if (!build.WaitForExit(120000))
                    {
                        Console.WriteLine("WARNING: the recompile did not finish in 120 seconds; the restart continues on the old binaries.");

                        try
                        {
                            build.Kill();
                        }
                        catch (Exception)
                        {
                        }

                        return;
                    }

                    if (build.ExitCode != 0)
                    {
                        Console.WriteLine("WARNING: the recompile failed with exit code " + build.ExitCode + "; the restart continues on the old binaries.");
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("WARNING: the recompile could not be started: " + e.Message);
            }
        }

        private static void TimedShutdown(bool restart, bool recompile)
        {
            World.Broadcast(0x22, true, $"The server will be going down in about {RestartDelay.TotalSeconds} seconds!");
            DelayCall(RestartDelay, (rest, recomp) =>
                {
                    if (recomp)
                    {
                        if (IsWindowsHost)
                        {
                            Process.Start(RecompilePath);
                            Core.Kill();
                        }
                        else
                        {
                            RecompileOnUnix();
                            Core.Kill(rest);
                        }
                    }
                    else
                    {
                        Core.Kill(rest);
                    }
                },
                restart, recompile);
        }
    }
}
