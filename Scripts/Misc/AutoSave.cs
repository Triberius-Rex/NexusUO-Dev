using Server.Commands;
using System;
using System.Collections.Generic;
using System.IO;

namespace Server.Misc
{
    public static class AutoSave
    {
        private static readonly string[] m_Backups =
        {
            "Third Backup",
            "Second Backup",
            "Most Recent"
        };

        private static readonly TimeSpan m_Delay;
        private static readonly TimeSpan m_Warning;

        private static readonly Timer m_Timer;

        public static bool SavesEnabled { get; set; }

        static AutoSave()
        {
            SavesEnabled = Config.Get("AutoSave.Enabled", true);

            m_Delay = Config.Get("AutoSave.Frequency", TimeSpan.FromMinutes(5.0));
            m_Warning = Config.Get("AutoSave.WarningTime", TimeSpan.Zero);

            m_Timer = Timer.DelayCall(m_Delay - m_Warning, m_Delay, Tick);
            m_Timer.Stop();
        }

        public static void Initialize()
        {
            m_Timer.Start();

            CommandSystem.Register("SetSaves", AccessLevel.Administrator, SetSaves_OnCommand);
        }

        [Usage("SetSaves <true | false>")]
        [Description("Enables or disables automatic shard saving.")]
        public static void SetSaves_OnCommand(CommandEventArgs e)
        {
            if (e.Length == 1)
            {
                SavesEnabled = e.GetBoolean(0);

                e.Mobile.SendMessage("Saves have been {0}.", SavesEnabled ? "enabled" : "disabled");
            }
            else
                e.Mobile.SendMessage("Format: SetSaves <true | false>");
        }

        public static void Save(bool saveLegacyBackup = false)
        {
            if (AutoRestart.Restarting || CreateWorld.WorldCreating)
                return;

            RunBackup("Backups");
            World.WaitForWriteCompletion();

            if (saveLegacyBackup)
            {
                World.Save(true, new BackupStrategy());
                RunBackup("DailyBackups");
            }

            bool saveSuccessful = World.Save(true, new ThreadedSaveStrategy());

            if (!saveSuccessful)
            {
                RunBackup("FailedSaves");
                World.Save(true, new BackupStrategy());
            }
        }

        private static void RunBackup(string folder)
        {
            try
            {
                if (!Backup(folder))
                    Console.WriteLine($"WARNING: Automatic backup FAILED to {folder}");
            }
            catch (Exception e)
            {
                Console.WriteLine("WARNING: Automatic backup FAILED to folder{0}:\n{1}",folder, e);
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        private static void Tick()
        {
            if (!SavesEnabled || AutoRestart.Restarting || CreateWorld.WorldCreating)
                return;

            if (m_Warning == TimeSpan.Zero)
                Save();
            else
            {
                int s = (int)m_Warning.TotalSeconds;
                int m = s / 60;
                s %= 60;

                if (m > 0 && s > 0)
                    World.Broadcast(0x35, false, "The world will save in {0} minute{1} and {2} second{3}.", m, m != 1 ? "s" : "", s, s != 1 ? "s" : "");
                else if (m > 0)
                    World.Broadcast(0x35, false, "The world will save in {0} minute{1}.", m, m != 1 ? "s" : "");
                else
                    World.Broadcast(0x35, false, "The world will save in {0} second{1}.", s, s != 1 ? "s" : "");

                Timer.DelayCall(m_Warning, () => Save());
            }
        }

        private static bool Backup(string rootFolder)
        {
            if (m_Backups.Length == 0)
                return false;

            string root = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Automatic");

            if (!Directory.Exists(root))
                Directory.CreateDirectory(root);

            string tempRoot = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Temp");

            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);

            string[] existing = Directory.GetDirectories(root);

            bool anySuccess = existing.Length == 0;

            for (int i = 0; i < m_Backups.Length; ++i)
            {
                DirectoryInfo dir = Match(existing, m_Backups[i]);

                if (dir == null)
                {
                    continue;
                }

                if (i > 0)
                {
                    try
                    {
                        dir.MoveTo(Path.Combine(root, m_Backups[i - 1]));

                        anySuccess = true;
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }
                }
                else
                {
                    try
                    {
                        dir.MoveTo(tempRoot);
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }

                    try
                    {
                        dir.Delete(true);
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }
                }
            }

            string mostRecent = Path.Combine(root, m_Backups[m_Backups.Length - 1]);
            string saves = Path.Combine(Core.BaseDirectory, "Saves");

            if (Directory.Exists(saves))
                Directory.Move(saves, mostRecent);

            if (Directory.Exists(mostRecent))
                CopyContent(mostRecent);

            return anySuccess;
        }

        //
        // The content documents live outside Saves/, so a world backup that
        // only moves Saves/ is a backup of the world as it is, not of the
        // world as it was made. They are copied into the same "Most Recent"
        // folder, which means the existing rotation carries them with the save
        // they belong to: three backups, three matching content snapshots.
        //
        // Content is small next to a world save, and copying it whole avoids
        // the only alternative worth considering - deciding which files
        // changed - which would need a hash store and would still have to walk
        // every file to decide. Config/ is deliberately not copied: a config
        // change is an operator action, and the file is in source control
        // where a rollback is visible.
        //
        private static void CopyContent(string target)
        {
            //
            // Data/ is copied beside Encyclopedia/ because the authored
            // documents resolve against it: Regions.xml names the places a
            // season is scoped to and the tribes live there, so a backup of
            // the definitions without it would restore documents that no
            // longer resolve.
            //
            CopyFolder("Encyclopedia", target);
            CopyFolder("Data", target);
        }

        private static void CopyFolder(string name, string target)
        {
            string source = Path.Combine(Core.BaseDirectory, name);

            if (!Directory.Exists(source))
                return;

            string destination = Path.Combine(target, name);

            string[] files;

            try
            {
                files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: content backup could not read {name}: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);
                return;
            }

            int failed = 0;

            foreach (string file in files)
            {
                string relative = file.Substring(source.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (relative.Length == 0)
                    continue;

                string copy = Path.Combine(destination, relative);

                try
                {
                    string folder = Path.GetDirectoryName(copy);

                    if (!string.IsNullOrEmpty(folder))
                        Directory.CreateDirectory(folder);

                    File.Copy(file, copy, true);
                }
                catch (Exception e)
                {
                    failed++;
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            if (failed > 0)
                Console.WriteLine($"WARNING: content backup missed {failed} of {files.Length} file(s) in {target}");
        }

        private static DirectoryInfo Match(IReadOnlyList<string> paths, string match)
        {
            for (int i = 0; i < paths.Count; ++i)
            {
                DirectoryInfo info = new DirectoryInfo(paths[i]);

                if (info.Name.StartsWith(match))
                    return info;
            }

            return null;
        }
    }
}
