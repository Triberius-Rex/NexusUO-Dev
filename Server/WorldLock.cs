using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Server
{
    //
    // One shard per folder.
    //
    // Two NexusUO.exe processes in the same folder both load the world and both
    // write Saves/, so the last write wins and half of one world is lost. A
    // lock file beside the executable refuses the second process before it
    // reads the configuration, and says which process holds it.
    //
    // The lock is a file, not a named mutex: a file also answers "which
    // process, since when" to a person reading the folder, and it works the
    // same on Windows and Linux.
    //
    // A lock left by a process that is gone is taken over. That is what makes
    // it safe with Core.Kill, which ends the process without unwinding. The
    // shard also releases it before it starts its own replacement, so an auto
    // restart does not race its child.
    //
    public sealed class WorldLock : IDisposable
    {
        public const string FileName = "world.lock";

        private static readonly object Sync = new object();

        private static WorldLock _held;

        private readonly string _path;

        private readonly int _processId;

        private WorldLock(string path, int processId)
        {
            _path = path;
            _processId = processId;
        }

        public static string LockPath =>
            Path.Combine(Core.BaseDirectory ?? ".", FileName);

        public static bool IsHeld => _held != null;

        //
        // Returns the lock, or null when another live process holds it. Null is
        // the signal to stop: the caller prints nothing else and returns from
        // Main, so the process exits without touching Saves/.
        //
        public static WorldLock Acquire()
        {
            int processId = Environment.ProcessId;
            string path = LockPath;

            lock (Sync)
            {
                if (_held != null)
                {
                    return _held;
                }

                if (IsNetworkShare(path))
                {
                    Console.WriteLine(
                        "World lock: warning: " + path +
                        " is on a network share; a process id from another machine cannot be checked, so this lock is not reliable there.");
                }

                for (int attempt = 0; attempt < 2; ++attempt)
                {
                    try
                    {
                        using (var stream = new FileStream(
                                   path,
                                   FileMode.CreateNew,
                                   FileAccess.Write,
                                   FileShare.Read))
                        using (var writer = new StreamWriter(stream))
                        {
                            writer.NewLine = "\n";
                            writer.WriteLine("pid=" + processId);
                            writer.WriteLine("host=" + Environment.MachineName);
                            writer.WriteLine(
                                "started=" +
                                DateTime.UtcNow.ToString(
                                    "yyyy-MM-ddTHH:mm:ssZ",
                                    CultureInfo.InvariantCulture));

                            DateTime? processStarted = CurrentProcessStartUtc();

                            if (processStarted.HasValue)
                            {
                                writer.WriteLine(
                                    "processStarted=" +
                                    processStarted.Value.ToString(
                                        "yyyy-MM-ddTHH:mm:ssZ",
                                        CultureInfo.InvariantCulture));
                            }
                        }

                        _held = new WorldLock(path, processId);

                        return _held;
                    }
                    catch (IOException)
                    {
                        if (attempt > 0 || !IsStale(path))
                        {
                            break;
                        }

                        //
                        // The shard that wrote this lock is not running. Take it
                        // over and try once more; the file is deleted only when
                        // its owner is known to be gone.
                        //
                        Console.WriteLine(
                            "World lock: taking over " + path +
                            " left by a shard that is no longer running (" +
                            Describe(path) + ").");

                        if (!TryDelete(path))
                        {
                            break;
                        }
                    }
                    catch (UnauthorizedAccessException e)
                    {
                        Console.WriteLine(
                            "World lock: " + path + " could not be created (" +
                            e.Message + ").");
                        Console.WriteLine(
                            "World lock: this process (" + processId +
                            ") will not load the world.");

                        return null;
                    }
                }

                Console.WriteLine(
                    "World lock: " + path + " is held by " + Describe(path) + ".");
                Console.WriteLine(
                    "World lock: this process (" + processId +
                    ") will not load the world. Stop that shard first.");

                return null;
            }
        }

        //
        // Called by Core.Kill before it starts the replacement process, and on
        // the way out of a plain stop. Anything that ends the process without
        // reaching here leaves the file for the next start to take over.
        //
        public static void Release()
        {
            WorldLock held;

            lock (Sync)
            {
                held = _held;
                _held = null;
            }

            held?.Delete();
        }

        public void Dispose()
        {
            lock (Sync)
            {
                if (_held == this)
                {
                    _held = null;
                }
            }

            Delete();
        }

        //
        // Deletes the file only when it still names this process, so a second
        // shard's lock is never removed by the first one to exit.
        //
        private void Delete()
        {
            try
            {
                if (!File.Exists(_path))
                {
                    return;
                }

                string text = File.ReadAllText(_path);

                if (!text.StartsWith(
                        "pid=" + _processId,
                        StringComparison.Ordinal))
                {
                    return;
                }

                File.Delete(_path);
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: the world lock could not be removed (" +
                    e.Message + "). The next start takes it over.");
            }
        }

        private static bool IsStale(string path)
        {
            int processId = ReadProcessId(path);

            if (processId <= 0)
            {
                //
                // A file with no pid is not a lock anybody can honour, and it
                // would otherwise refuse every start for ever.
                //
                return true;
            }

            if (processId == Environment.ProcessId)
            {
                return false;
            }

            return !IsLiveShard(processId, ReadProcessStarted(path));
        }

        //
        // True when the process that wrote a lock is still the same run. A live
        // process whose start time differs from the one in the lock file is a
        // recycled process id, not the shard that wrote the file. An older lock
        // file with no processStarted line keeps the old check: the id alone.
        //
        public static bool IsLiveShard(int processId, DateTime? processStartedUtc)
        {
            if (processId <= 0)
            {
                return false;
            }

            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    if (process.HasExited)
                    {
                        return false;
                    }

                    if (processStartedUtc.HasValue)
                    {
                        try
                        {
                            DateTime actual = process.StartTime.ToUniversalTime();

                            if (Math.Abs((actual - processStartedUtc.Value).TotalSeconds) > 2.0)
                            {
                                return false;
                            }
                        }
                        catch (Exception)
                        {
                            //
                            // The start time is not readable on this host. Fall
                            // back to the id check; refusing is the safe side.
                            //
                            return true;
                        }
                    }

                    return true;
                }
            }
            catch (ArgumentException)
            {
                //
                // No process with that id: the writer is gone.
                //
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static DateTime? CurrentProcessStartUtc()
        {
            try
            {
                using (Process current = Process.GetCurrentProcess())
                {
                    return current.StartTime.ToUniversalTime();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool IsNetworkShare(string path)
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(path));

                if (String.IsNullOrEmpty(root))
                {
                    return false;
                }

                return new DriveInfo(root).DriveType == DriveType.Network;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string Describe(string path)
        {
            try
            {
                string[] lines = File.ReadAllLines(path);

                var text = new StringBuilder();

                foreach (string line in lines)
                {
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    if (text.Length > 0)
                    {
                        text.Append(", ");
                    }

                    text.Append(line);
                }

                return text.Length == 0 ? "no details" : text.ToString();
            }
            catch (Exception)
            {
                return "no details";
            }
        }

        private static int ReadProcessId(string path)
        {
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    if (!line.StartsWith("pid=", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Int32.TryParse(
                            line.Substring(4).Trim(),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int value))
                    {
                        return value;
                    }
                }
            }
            catch (Exception)
            {
                return 0;
            }

            return 0;
        }

        private static DateTime? ReadProcessStarted(string path)
        {
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    if (!line.StartsWith("processStarted=", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (DateTime.TryParse(
                            line.Substring("processStarted=".Length).Trim(),
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                            out DateTime value))
                    {
                        return value;
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }

            return null;
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);

                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "World lock: the stale lock could not be removed (" +
                    e.Message + ").");

                return false;
            }
        }
    }
}
