using System;
using System.IO;

namespace Server.Misc
{
    //
    // Save and stop without the shard's console.
    //
    // The console is the only place "shutdown" can be typed, and a rebuild needs
    // the process gone. A build script has no console to type into, and killing
    // the process loses whatever the last autosave did not write. So the shard
    // watches its own folder for a request file: create shutdown.request beside
    // NexusUO.exe and the shard saves, tells the players, and stops.
    //
    // A file needs the same access a rebuild already has, and adds no socket.
    // See Documentation/Engineering/shutdown-request.md for the decisions.
    //
    public static class ShutdownRequest
    {
        public const string FileName = "shutdown.request";

        private static readonly TimeSpan Check = TimeSpan.FromSeconds(5);

        // One warning per stuck request, not one every five seconds.
        private static bool _stuck;

        public static string FilePath =>
            Path.Combine(Core.BaseDirectory, FileName);

        public static void Initialize()
        {
            //
            // A file that is already here was left by a killed build or copied
            // in with the shard folder. Honouring it at startup would stop a
            // shard nobody asked to stop, so a request counts only when it is
            // created while the shard runs.
            //
            if (File.Exists(FilePath) && TryDelete(FilePath))
            {
                Console.WriteLine(
                    $"[Shutdown] a stale {FileName} was removed; " +
                    "a request must be created while the shard runs.");
            }

            Timer.DelayCall(Check, Check, Tick);
        }

        private static void Tick()
        {
            if (Core.Crashed || Core.Closing || AutoRestart.Restarting)
            {
                return;
            }

            string path = FilePath;

            if (!File.Exists(path))
            {
                _stuck = false;

                return;
            }

            //
            // Delete before saving: a request that cannot be cleared would be
            // honoured again on the next tick, and two saves must not run for
            // one request.
            //
            if (!TryDelete(path))
            {
                if (!_stuck)
                {
                    _stuck = true;

                    Console.WriteLine(
                        $"WARNING: {FileName} could not be removed; not stopping. " +
                        "Remove it by hand to ask again.");
                }

                return;
            }

            _stuck = false;

            Console.WriteLine($"[Shutdown] {FileName} found; saving and stopping.");

            // Before the save, so a signed-in player hears it while it runs.
            Broadcast("The shard is saving and shutting down.");

            if (!AutoSave.TrySave())
            {
                Console.WriteLine($"Write {FileName} again once saving works.");

                Broadcast("The shutdown was cancelled because the world save failed.");

                return;
            }

            Broadcast("The shard is shutting down.");

            Core.Kill(false);
        }

        private static void Broadcast(string message)
        {
            try
            {
                World.Broadcast(0x35, false, message);
            }
            catch (Exception e)
            {
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);

                return true;
            }
            catch (Exception e) when (
                e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
