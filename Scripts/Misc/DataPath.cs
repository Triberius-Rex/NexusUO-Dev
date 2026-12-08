#region References
using System;
using System.Collections.Generic;
using System.IO;

#if !NEXUSUO_NO_REGISTRY
using Microsoft.Win32;
#endif
#endregion

namespace Server.Misc
{
    public class DataPath
    {
        /* If you have not installed Ultima Online,
        * or wish the server to use a separate set of datafiles,
        * change the 'CustomPath' value.
        * Example:
        *  private static string CustomPath = @"C:\Program Files\Ultima Online";
        */
        private static readonly string CustomPath = Config.Get(@"DataPath.CustomPath", default(string));

        static DataPath()
        {
            string path;

            if (CustomPath != null)
            {
                path = CustomPath;
            }
            else if (Core.IsWindows)
            {
                path = GetWindowsPath(@"Electronic Arts\EA Games\Ultima Online Classic", "InstallDir");
            }
            else
            {
                path = GetUnixPath();
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                Core.DataDirectories.Add(path);
            }
        }

        /* The following is a list of files which a required for proper execution:
        * 
        * Multi.idx
        * Multi.mul
        * VerData.mul
        * TileData.mul
        * Map*.mul or Map*LegacyMUL.uop
        * StaIdx*.mul
        * Statics*.mul
        * MapDif*.mul
        * MapDifL*.mul
        * StaDif*.mul
        * StaDifL*.mul
        * StaDifI*.mul
        */
        public static void Configure()
        {
            //
            // Never block on a prompt when nobody can answer it; a
            // container or systemd unit has no interactive stdin and
            // would otherwise hang before the shard ever opens.
            //
            if (Core.DataDirectories.Count == 0 && !Core.Service && !Console.IsInputRedirected)
            {
                Console.WriteLine("Enter the Ultima Online directory:");
                Console.Write("> ");

                Core.DataDirectories.Add(Console.ReadLine());
            }
            else if (Core.DataDirectories.Count == 0)
            {
                Console.WriteLine(
                    "No Ultima Online data directory was found. Set NEXUSUO_DATA " +
                    "(or UO_DIR) to the client folder, or add it to Config/DataPath.cfg.");
            }

            Utility.PushColor(ConsoleColor.DarkYellow);
            Console.WriteLine("DataPath: " + Core.DataDirectories[0]);
            Utility.PopColor();
        }

        //
        // *nix has no registry. Look where the Linux client packages
        // put the data: an explicit environment variable first, then
        // the usual XDG and system locations.
        //
        private static string GetUnixPath()
        {
            var candidates = new List<string>();

            foreach (string variable in new[]
                     {
                         "NEXUSUO_DATA",
                         "UO_DIR",
                         "UO_DATA",
                         "ULTIMA_ONLINE"
                     })
            {
                AddCandidate(candidates, Environment.GetEnvironmentVariable(variable));
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (!string.IsNullOrEmpty(home))
            {
                AddCandidate(candidates, Path.Combine(home, ".local", "share", "ultima-online"));
                AddCandidate(candidates, Path.Combine(home, "ultima-online"));
                AddCandidate(candidates, Path.Combine(home, ".local", "share", "Ultima Online"));
            }

            AddCandidate(candidates, "/usr/share/ultima-online");
            AddCandidate(candidates, "/usr/local/share/ultima-online");
            AddCandidate(candidates, "/opt/ultima-online");

            foreach (string candidate in candidates)
            {
                if (HasMapData(candidate))
                {
                    return candidate;
                }
            }

            //
            // Nothing with map data, but an existing directory is still
            // better than an interactive prompt during startup.
            //
            foreach (string candidate in candidates)
            {
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static void AddCandidate(List<string> candidates, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                candidates.Add(value);
            }
        }

        private static bool HasMapData(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return false;
            }

            return
                File.Exists(Path.Combine(directory, "map0LegacyMUL.uop")) ||
                File.Exists(Path.Combine(directory, "map0.mul"));
        }

        private static string GetWindowsPath(string subName, string keyName)
        {
            //
            // OperatingSystem.IsWindows() is what the platform analyzer
            // understands, and it keeps the registry type untouched on
            // every other platform.
            //
            if (!OperatingSystem.IsWindows())
            {
                return null;
            }

#if NEXUSUO_NO_REGISTRY
            return null;
#else
            try
            {
                string keyString;

                if (Core.Is64Bit)
                    keyString = @"SOFTWARE\Wow6432Node\{0}";
                else
                    keyString = @"SOFTWARE\{0}";

                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(string.Format(keyString, subName)))
                {
                    if (key == null)
                        return null;

                    string v = key.GetValue(keyName) as string;

                    if (string.IsNullOrEmpty(v))
                        return null;

                    if (keyName == "InstallDir")
                        v = v + @"\";

                    v = Path.GetDirectoryName(v);

                    if (string.IsNullOrEmpty(v))
                        return null;

                    return v;
                }
            }
            catch (Exception e)
            {
                Diagnostics.ExceptionLogging.LogException(e);
                return null;
            }
#endif
        }
    }
}
