using Server.Network;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


namespace Server
{
    public delegate void Slice();

    public static class Core
    {
        static Core()
        {
            DataDirectories = new List<string>();

            GlobalMaxUpdateRange = 24;
            GlobalUpdateRange = 18;
            GlobalRadarRange = 40;

            Unix = !IsWindows;
        }

        public static Action<CrashedEventArgs> CrashedHandler { get; set; }

        public static bool Crashed => _Crashed;

        private static bool _Crashed;
        private static string _BaseDirectory;
        private static string _ExePath;

        private static bool _Cache = true;

        private static bool _Profiling;
        private static DateTime _ProfileStart;
        private static TimeSpan _ProfileTime;

        public static MessagePump MessagePump { get; set; }

        public static Slice Slice;

        public static bool Profiling
        {
            get => _Profiling;
            set
            {
                if (_Profiling == value)
                {
                    return;
                }

                _Profiling = value;

                if (_ProfileStart > DateTime.MinValue)
                {
                    _ProfileTime += DateTime.UtcNow - _ProfileStart;
                }

                _ProfileStart = _Profiling ? DateTime.UtcNow : DateTime.MinValue;
            }
        }

        public static TimeSpan ProfileTime
        {
            get
            {
                if (_ProfileStart > DateTime.MinValue)
                {
                    return _ProfileTime + (DateTime.UtcNow - _ProfileStart);
                }

                return _ProfileTime;
            }
        }

        public static bool Service { get; private set; }

        public static bool NoConsole { get; private set; }
        public static bool Debug { get; private set; }

        public static bool HaltOnWarning { get; private set; }
        public static bool VBdotNet { get; private set; }

        public static List<string> DataDirectories { get; private set; }

        public static Assembly Assembly { get; set; }

        public static Process Process { get; private set; }
        public static Thread Thread { get; private set; }

        public static MultiTextWriter MultiConsoleOut { get; private set; }

        private static readonly long _TickOrigin = Stopwatch.GetTimestamp();

        public static long TickCount => (Stopwatch.GetTimestamp() - _TickOrigin) * 1000L / Stopwatch.Frequency;

        public static readonly bool Is64Bit = Environment.Is64BitProcess;
        public static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        public static readonly string Framework = RuntimeInformation.FrameworkDescription;

        public static bool MultiProcessor { get; private set; }
        public static int ProcessorCount { get; private set; }

        public static bool Unix { get; private set; }

        public static DateTime StartTime { get; private set; }
        

        public static string FindDataFile(string path)
        {
            if (DataDirectories.Count == 0)
            {
                throw new InvalidOperationException("Attempted to FindDataFile before DataDirectories list has been filled.");
            }

            string fullPath = null;

            for (int index = 0; index < DataDirectories.Count; index++)
            {
                string p = DataDirectories[index];
                fullPath = Path.Combine(p, path);

                if (File.Exists(fullPath))
                {
                    break;
                }

                fullPath = null;
            }

            return fullPath;
        }

        public static string FindDataFile(string format, params object[] args)
        {
            return FindDataFile(string.Format(format, args));
        }

        public static Expansion Expansion => Expansion.EJ;

        public static string ExePath => _ExePath ?? (_ExePath = IsWindows ? Path.ChangeExtension(Assembly.Location, ".exe") : Assembly.Location);

        public static string BaseDirectory
        {
            get
            {
                if (_BaseDirectory == null)
                {
                    try
                    {
                        _BaseDirectory = ExePath;

                        if (_BaseDirectory.Length > 0)
                        {
                            _BaseDirectory = Path.GetDirectoryName(_BaseDirectory);
                        }
                    }
                    catch
                    {
                        _BaseDirectory = "";
                    }
                }

                return _BaseDirectory;
            }
        }

        private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Console.WriteLine(e.IsTerminating ? "Error:" : "Warning:");
            Console.WriteLine(e.ExceptionObject);

            if (e.IsTerminating)
            {
                _Crashed = true;

                bool close = false;

                CrashedEventArgs args = new CrashedEventArgs(e.ExceptionObject as Exception);

                try
                {
                    EventSink.InvokeCrashed(args);
                    close = args.Close;
                }
                catch (Exception ex)
                {
                    Diagnostics.ExceptionLogging.LogException(ex);
                }

                if (CrashedHandler != null)
                {
                    try
                    {
                        CrashedHandler(args);
                        close = args.Close;
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.ExceptionLogging.LogException(ex);
                    }
                }

                if (!close && !Service)
                {
                    try
                    {
                        for (int index = 0; index < MessagePump.Listeners.Length; index++)
                        {
                            Listener l = MessagePump.Listeners[index];
                            l.Dispose();
                        }
                    }
                    catch
                    {
                    }

                    Console.WriteLine("This exception is fatal, press return to exit");

                    if (!Console.IsInputRedirected)
                    {
                        Console.ReadLine();
                    }
                }

                Kill();
            }
        }

        private enum ConsoleEventType
        {
            CTRL_C_EVENT,
            CTRL_BREAK_EVENT,
            CTRL_CLOSE_EVENT,
            CTRL_LOGOFF_EVENT = 5,
            CTRL_SHUTDOWN_EVENT
        }

        private delegate bool ConsoleEventHandler(ConsoleEventType type);

        private static ConsoleEventHandler m_ConsoleEventHandler;

        private static class UnsafeNativeMethods
        {
            [DllImport("Kernel32")]
            public static extern bool SetConsoleCtrlHandler(ConsoleEventHandler callback, bool add);
        }

        private static bool OnConsoleEvent(ConsoleEventType type)
        {
            if (World.Saving || Service && type == ConsoleEventType.CTRL_LOGOFF_EVENT)
            {
                return true;
            }

            Kill(); //Kill -> HandleClosed will handle waiting for the completion of flushing to disk

            return true;
        }

        //
        // *nix has no console control handler: the terminal delivers
        // POSIX signals instead, so the same shutdown path is bound to
        // SIGINT, SIGTERM, SIGQUIT and SIGHUP. PosixSignalRegistration
        // is part of the runtime, so no libc call is needed.
        //
        private static readonly List<PosixSignalRegistration> _posixSignals =
            new List<PosixSignalRegistration>();

        private static void RegisterPosixSignals()
        {
            foreach (PosixSignal signal in new[]
                     {
                         PosixSignal.SIGINT,
                         PosixSignal.SIGTERM,
                         PosixSignal.SIGQUIT,
                         PosixSignal.SIGHUP
                     })
            {
                try
                {
                    _posixSignals.Add(
                        PosixSignalRegistration.Create(
                            signal,
                            context =>
                            {
                                context.Cancel = true;

                                Kill();
                            }));
                }
                catch (PlatformNotSupportedException)
                {
                    // Signal not available on this platform.
                }
                catch (ArgumentException)
                {
                    // Signal already registered by the host.
                }
            }
        }

        //
        // The server asks for "libc" and "libz", which only resolve
        // by those names on Windows. Map them onto the shared objects
        // the host actually ships so the same binaries run on *nix.
        //
        private static bool _nativeLibraryResolverRegistered;

        private static void RegisterNativeLibraryResolver()
        {
            if (_nativeLibraryResolverRegistered)
            {
                return;
            }

            _nativeLibraryResolverRegistered = true;

            try
            {
                NativeLibrary.SetDllImportResolver(
                    typeof(Core).Assembly,
                    ResolveNativeLibrary);
            }
            catch (InvalidOperationException)
            {
                // A resolver is already installed for this assembly.
            }
        }

        private static IntPtr ResolveNativeLibrary(
            string libraryName,
            Assembly assembly,
            DllImportSearchPath? searchPath)
        {
            switch (libraryName)
            {
                case "libc":
                    return LoadNativeLibrary(
                        "libc.so.6",
                        "libc.so",
                        "libc.musl-x86_64.so.1",
                        "libc.dylib",
                        "libc");

                case "libz":
                    return LoadNativeLibrary(
                        "libz.so.1",
                        "libz.so",
                        "libz.dylib",
                        "libz");
            }

            return IntPtr.Zero;
        }

        private static IntPtr LoadNativeLibrary(params string[] candidates)
        {
            foreach (string candidate in candidates)
            {
                if (NativeLibrary.TryLoad(candidate, out IntPtr handle))
                {
                    return handle;
                }
            }

            return IntPtr.Zero;
        }

        private static void CurrentDomain_ProcessExit(object sender, EventArgs e)
        {
            HandleClosed();
        }

        public static bool Closing { get; private set; }

        private static int _CycleIndex = -1;
        private static readonly double[] _CyclesPerSecond = new double[100];

        public static double CyclesPerSecond => _CycleIndex >= 0 ? _CyclesPerSecond[_CycleIndex] : 0;

        public static double AverageCPS
        {
            get
            {
                double t = 0.0d;
                int c = 0;

                for (int i = 0; i < _CycleIndex && i < _CyclesPerSecond.Length; ++i)
                {
                    t += _CyclesPerSecond[i];
                    ++c;
                }

                return t / Math.Max(c, 1);
            }
        }

        public static void Kill()
        {
            Kill(false);
        }

        public static void Kill(bool restart)
        {
            HandleClosed();

            //
            // The lock is released before the replacement process starts: that
            // process takes the lock as its first act, and this one is still
            // alive here. Without this an auto restart would refuse to come up.
            //
            WorldLock.Release();

            if (restart)
            {
                if (!string.IsNullOrEmpty(
                        Environment.GetEnvironmentVariable("INVOCATION_ID")))
                {
                    Console.WriteLine(
                        "WARNING: systemd supervisor detected (INVOCATION_ID is set); " +
                        "exiting for systemd to restart the shard without a second child.");
                    Console.Out.Flush();
                }
                else if (Service && IsWindows)
                {
                    //
                    // A Windows service is owned by the SCM. Starting a child
                    // here would leave the SCM tracking the parent that exits
                    // and a child it never started. Exit so the service's
                    // recovery action can restart it.
                    //
                    Console.WriteLine(
                        "WARNING: Windows service supervisor detected (-service is set); " +
                        "exiting for the service manager to restart the shard without a second child.");
                    Console.Out.Flush();
                }
                else
                {
                    StartSelf();
                }
            }

            Process.Kill();
        }

        //
        // Start the shard again the way it was started: the apphost, or dotnet
        // with the assembly as its first argument. Process.Start on ExePath put
        // the .dll on Linux, which the kernel will not run, so the shard stayed
        // down there.
        //
        private static void StartSelf()
        {
            string host = Environment.ProcessPath;

            if (string.IsNullOrEmpty(host))
            {
                //
                // No host name is a host that predates the property. On Windows
                // the program is the .exe beside the assembly; on Unix the
                // assembly is a .dll, so dotnet is the only program that can run
                // it - falling back to ExePath there is the bug this fixes.
                //
                host = IsWindows ? ExePath : "dotnet";
            }

            var info = new ProcessStartInfo
            {
                FileName = host,
                UseShellExecute = false,
                WorkingDirectory = BaseDirectory
            };

            //
            // Asked of the host name on every OS: "dotnet NexusUO.dll" is a
            // valid way to start the shard on Windows too, and restarting dotnet
            // without its assembly would open a host with nothing to run.
            //
            bool viaHost = string.Equals(
                Path.GetFileNameWithoutExtension(host),
                "dotnet",
                StringComparison.OrdinalIgnoreCase);

            if (viaHost)
            {
                info.ArgumentList.Add(Assembly.Location);
            }

            foreach (string argument in ArgumentList)
            {
                info.ArgumentList.Add(argument);
            }

            try
            {
                System.Diagnostics.Process.Start(info);
            }
            catch (Exception e)
            {
                //
                // This process stops either way, so this line is the only record
                // that the replacement never started.
                //
                Console.WriteLine($"WARNING: the restart could not be started: {e.Message}");

                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        private static void HandleClosed()
        {
            if (Closing)
            {
                return;
            }

            Closing = true;

            if (Debug)
            {
                Console.Write("Exiting...");
            }

            World.WaitForWriteCompletion();

            if (!_Crashed)
            {
                EventSink.InvokeShutdown(new ShutdownEventArgs());
            }

            if (Debug)
            {
                Console.WriteLine("done");
            }
        }

        private static readonly AutoResetEvent _Signal = new AutoResetEvent(true);

        public static void Set()
        {
            _Signal.Set();
        }

        public static void Setup(IEnumerable<string> args)
        {
            StartTime = DateTime.UtcNow;
#if DEBUG
            Debug = true;
#endif
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            AppDomain.CurrentDomain.ProcessExit += CurrentDomain_ProcessExit;

            foreach (string a in args)
            {
                if (Insensitive.Equals(a, "-debug"))
                {
                    Debug = true;
                }
                else if (Insensitive.Equals(a, "-service"))
                {
                    Service = true;
                }
                else if (Insensitive.Equals(a, "-profile"))
                {
                    Profiling = true;
                }
                else if (Insensitive.Equals(a, "-nocache"))
                {
                    _Cache = false;
                }
                else if (Insensitive.Equals(a, "-haltonwarning"))
                {
                    HaltOnWarning = true;
                }
                else if (Insensitive.Equals(a, "-vb"))
                {
                    VBdotNet = true;
                }
                else if (Insensitive.Equals(a, "-noconsole"))
                {
                    NoConsole = true;
                }
                else if (Insensitive.Equals(a, "-h") || Insensitive.Equals(a, "-help"))
                {
                    Console.WriteLine("An Ultima Online server emulator written in C# - Visit https://github.com/NexusUO/NexusUO for more information.\n\n");
                    Console.WriteLine(AppDomain.CurrentDomain.FriendlyName + " [Parameter]\n\n");
                    Console.WriteLine("     -debug              Starting NexusUO in Debug Mode. Debug Mode is being used in Core and Scripts to give extended information during runtime.");
                    Console.WriteLine("     -haltonwarning      NexusUO halts if any warning is raised during compilation of scripts.");
                    Console.WriteLine("     -h or -help         Displays this help text.");
                    Console.WriteLine("     -nocache            No known effect.");
                    Console.WriteLine("     -noconsole          No user interaction during startup and runtime.");
                    Console.WriteLine("     -profile            Enables profiling allowing to get performance diagnostic information of packets, timers etc. in AdminGump -> Maintenance. Use with caution. This increases server load.");
                    Console.WriteLine("     -service            This parameter should be set if you're running NexusUO as a Windows Service. No user interaction. *Windows only*");
                    Console.WriteLine("     -usehrt             Enables High Resolution Timing if requirements are met. Increasing the resolution of the timer. *Windows only*");
                    Console.WriteLine("     -vb                 Enables compilation of VB.NET Scripts. Without this option VB.NET Scripts are skipped.");

                    Environment.Exit(0);
                }
            }

            if (!Environment.UserInteractive || Service)
            {
                NoConsole = true;
            }

            try
            {
                if (Service)
                {
                    if (!Directory.Exists("Logs"))
                    {
                        Directory.CreateDirectory("Logs");
                    }

                    Console.SetOut(MultiConsoleOut = new MultiTextWriter(new FileLogger("Logs/Console.log"), Crucible.Frameworks.Diagnostics.ShardFeed.Writer));
                }
                else
                {
                    Console.SetOut(MultiConsoleOut = new MultiTextWriter(Console.Out, Crucible.Frameworks.Diagnostics.ShardFeed.Writer));
                }
            }
            catch (Exception e)
            {
                Diagnostics.ExceptionLogging.LogException(e);
            }

            Thread = Thread.CurrentThread;
            Process = Process.GetCurrentProcess();
            Assembly = Assembly.GetEntryAssembly();

            if (Thread != null)
            {
                Thread.Name = "Core Thread";
            }

            if (BaseDirectory.Length > 0)
            {
                Directory.SetCurrentDirectory(BaseDirectory);
            }

            Version ver = Assembly.GetName().Version;
            DateTime buildDate = new DateTime(2000, 1, 1).AddDays(ver.Build).AddSeconds(ver.Revision * 2);

            Utility.PushColor(ConsoleColor.Cyan);
#if DEBUG
            Console.WriteLine(
                "NexusUO - [https://github.com/NexusUO/NexusUO] Version {0}.{1}, Build {2}.{3} - Build on {4} UTC - Debug",
                ver.Major,
                ver.Minor,
                ver.Build,
                ver.Revision,
                buildDate);
#else
			Console.WriteLine(
				"NexusUO - [https://github.com/NexusUO/NexusUO] Version {0}.{1}, Build {2}.{3} - Build on {4} UTC - Release",
				ver.Major,
				ver.Minor,
				ver.Build,
				ver.Revision,
				buildDate);
#endif
            Utility.PopColor();

            string s = Arguments;

            if (s.Length > 0)
            {
                Utility.PushColor(ConsoleColor.Yellow);
                Console.WriteLine("Core: Running with arguments: {0}", s);
                Utility.PopColor();
            }

            ProcessorCount = Environment.ProcessorCount;

            if (ProcessorCount > 1)
            {
                MultiProcessor = true;
            }

            if (MultiProcessor)
            {
                Utility.PushColor(ConsoleColor.Green);
                Console.WriteLine($"Core: Optimizing for {ProcessorCount} processor{(ProcessorCount == 1 ? "" : "s")}");
                Utility.PopColor();
            }

            RegisterNativeLibraryResolver();

            if (IsWindows)
            {
                m_ConsoleEventHandler = OnConsoleEvent;
                UnsafeNativeMethods.SetConsoleCtrlHandler(m_ConsoleEventHandler, true);
            }
            else
            {
                RegisterPosixSignals();
            }

            Utility.PushColor(ConsoleColor.Green);
            Console.WriteLine($"Core: Running on {Framework}");
            Utility.PopColor();

            if (GCSettings.IsServerGC)
            {
                Utility.PushColor(ConsoleColor.Green);
                Console.WriteLine("Core: Server garbage collection mode enabled");
                Utility.PopColor();
            }

            Utility.PushColor(ConsoleColor.DarkYellow);
            Console.WriteLine("Core: High resolution timing ({0})", Stopwatch.IsHighResolution ? "Supported" : "Unsupported");
            Utility.PopColor();

            Utility.PushColor(ConsoleColor.Green);
            Console.WriteLine("Core: Loading config...");
            Config.Load();
            Utility.PopColor();

            while (!ScriptCompiler.Compile(Debug, _Cache))
            {
                Utility.PushColor(ConsoleColor.Red);
                Console.WriteLine("Scripts: One or more scripts failed to compile or no script files were found.");
                Utility.PopColor();

                if (Service)
                {
                    return;
                }

                Console.WriteLine(" - Press return to exit, or R to try again.");

                if (Console.ReadKey(true).Key != ConsoleKey.R)
                {
                    return;
                }
            }

            Timer.Init(TickCount);

            ScriptCompiler.Invoke("Configure");

            Region.Load();

            //
            // A queued restore runs here: the lock is held and nothing has read
            // the world yet, so the shard loads the restored tree instead of a
            // half-swapped one. See BackupStore.
            //
            BackupStore.RunPending();

            World.Load();
            
            ScriptCompiler.Invoke("Initialize");

            MessagePump = new MessagePump();

            for (int index = 0; index < Map.AllMaps.Count; index++)
            {
                TileMatrix.Force();
            }

            NetState.Initialize();
        }

        //
        // What a pass costs, so the loop's health is a console line instead of
        // a trace. The work half of a pass is what matters: the wait is pacing,
        // not work. A histogram keeps this free of allocation and of a sort on
        // the game thread. Five hundred and twelve buckets of 0.1 ms cover 0 to
        // 51.2 ms, which is five passes; a pass beyond that is counted in the
        // overflow and still shows in the exact worst figure.
        //
        private const int PassReportMilliseconds = 60_000;
        private const int PassBucketCount = 512;
        private const double PassBucketMilliseconds = 0.1;

        private static readonly int[] _PassBuckets = new int[PassBucketCount];

        private static int _PassOverflow;
        private static int _PassCount;
        private static double _PassWorst;
        private static long _PassWindowStart = Environment.TickCount64;

        private static long _DeltaTicks;
        private static long _TimerTicks;
        private static long _PumpTicks;
        private static long _FlushTicks;
        private static long _WebTicks;

        private static int _Gc0 = GC.CollectionCount(0);
        private static int _Gc2 = GC.CollectionCount(2);

        //
        // The process's own CPU time, read at the instant the pass window closes.
        // TotalProcessorTime means the same thing on Windows and Linux, so this
        // is the figure that compares hosts without top or ps. It counts every
        // thread in the process, not only this loop.
        //
        private static readonly Process _Self = Process.GetCurrentProcess();
        private static long _CpuTicks = _Self.TotalProcessorTime.Ticks;

        private static void RecordPass(
            long deltaTicks,
            long timerTicks,
            long pumpTicks,
            long flushTicks,
            long webTicks)
        {
            _DeltaTicks += deltaTicks;
            _TimerTicks += timerTicks;
            _PumpTicks += pumpTicks;
            _FlushTicks += flushTicks;
            _WebTicks += webTicks;

            long workTicks = deltaTicks + timerTicks + pumpTicks + flushTicks + webTicks;
            double milliseconds = workTicks * 1000.0 / Stopwatch.Frequency;

            _PassCount++;

            if (milliseconds > _PassWorst)
            {
                _PassWorst = milliseconds;
            }

            int bucket = (int)(milliseconds / PassBucketMilliseconds);

            if (bucket < PassBucketCount)
            {
                _PassBuckets[bucket]++;
            }
            else
            {
                _PassOverflow++;
            }

            long now = Environment.TickCount64;

            if (now - _PassWindowStart >= PassReportMilliseconds)
            {
                ReportPasses(now);
            }
        }

        //
        // One line a minute. Unlike the web line this prints even for a quiet
        // minute, because the pass rate is the reading that says whether the
        // loop still keeps its target.
        //
        private static void ReportPasses(long now)
        {
            int passes = _PassCount;
            double seconds = (now - _PassWindowStart) / 1000.0;
            double worst = _PassWorst;
            long deltaTicks = _DeltaTicks;
            long timerTicks = _TimerTicks;
            long pumpTicks = _PumpTicks;
            long flushTicks = _FlushTicks;
            long webTicks = _WebTicks;
            double median = Percentile(_PassBuckets, _PassOverflow, passes, 0.50);
            double p95 = Percentile(_PassBuckets, _PassOverflow, passes, 0.95);

            int gc0 = GC.CollectionCount(0) - _Gc0;
            int gc2 = GC.CollectionCount(2) - _Gc2;
            long cpuNow = _Self.TotalProcessorTime.Ticks;
            long cpuTicks = cpuNow - _CpuTicks;

            //
            // TotalProcessorTime ticks are 100 ns of processor time, so ticks a
            // second divided by 100000 is this process's share of one core as a
            // percentage. The same arithmetic on both platforms, which is the
            // point of the field.
            //
            double cpuPercent = seconds > 0 ? cpuTicks / (seconds * 100000.0) : 0.0;

            _PassWindowStart = now;
            _PassCount = 0;
            _PassWorst = 0;
            _DeltaTicks = 0;
            _TimerTicks = 0;
            _PumpTicks = 0;
            _FlushTicks = 0;
            _WebTicks = 0;
            _PassOverflow = 0;
            _Gc0 = GC.CollectionCount(0);
            _Gc2 = GC.CollectionCount(2);
            _CpuTicks = cpuNow;

            Array.Clear(_PassBuckets, 0, _PassBuckets.Length);

            if (passes == 0 || seconds <= 0)
            {
                return;
            }

            var invariant = System.Globalization.CultureInfo.InvariantCulture;

            Console.WriteLine(
                "[Core] " + passes + " passes in " + seconds.ToString("0.0", invariant) +
                " s (" + (passes / seconds).ToString("0.0", invariant) +
                "/s); work median " + median.ToString("0.00", invariant) +
                " ms, p95 " + p95.ToString("0.00", invariant) +
                " ms, worst " + worst.ToString("0.00", invariant) +
                " ms; cpu " + cpuPercent.ToString("0.00", invariant) + "%; delta " +
                PerPass(deltaTicks, passes) +
                ", timer " + PerPass(timerTicks, passes) +
                ", pump " + PerPass(pumpTicks, passes) +
                ", flush " + PerPass(flushTicks, passes) +
                ", web " + PerPass(webTicks, passes) +
                " ms/pass; gc " + gc0 + "/" + gc2 + ".");
        }

        private static string PerPass(long ticks, int passes)
        {
            if (passes <= 0)
            {
                return "0.00";
            }

            double milliseconds = ticks * 1000.0 / Stopwatch.Frequency / passes;

            return milliseconds.ToString(
                "0.00",
                System.Globalization.CultureInfo.InvariantCulture);
        }

        //
        // Bucket midpoints, so the reading is within a bucket width of the real
        // value and nothing is sorted on the game thread.
        //
        private static double Percentile(
            int[] buckets,
            int overflow,
            int passes,
            double fraction)
        {
            int target = (int)Math.Ceiling(passes * fraction);
            int seen = 0;

            for (int i = 0; i < buckets.Length; i++)
            {
                seen += buckets[i];

                if (seen >= target)
                {
                    return (i + 0.5) * PassBucketMilliseconds;
                }
            }

            return overflow > 0 ? buckets.Length * PassBucketMilliseconds : 0.0;
        }

        //
        // Waits until an absolute timestamp.
        //
        // This used to spin on a Stopwatch for the whole remainder of every
        // pass, which held one core at 100% for the life of the shard: a five
        // minute trace put 93% of the game thread in that loop and 6.6% in
        // timer work.
        //
        // The wait is on the event the network pump sets when a packet arrives
        // and the listener sets when a client connects. Its result is ignored
        // on purpose: the wait holds its deadline, so the rate does not follow
        // traffic. A wake that lands early costs one more wait, not a pass.
        //
        private static void WaitUntil(long target)
        {
            while (!Closing)
            {
                long remaining = target - Stopwatch.GetTimestamp();

                if (remaining <= 0)
                {
                    return;
                }

                //
                // Whole milliseconds, rounded down. Rounding up would push
                // every wait past its pass and give the rate back to the
                // clock. A remainder under a millisecond waits one anyway,
                // because a zero wait would turn this into a spin.
                //
                long milliseconds = remaining * 1000 / Stopwatch.Frequency;

                _Signal.WaitOne((int)(milliseconds > 0 ? milliseconds : 1));
            }
        }

        public static void Run()
        {
            try
            {
                const int interval = 100;
                const double intervalDurationMs = 1000.0 / interval;
                const int calculationIntervalMilliseconds = 1000;

                long intervalTicks = (long)Math.Round(
                    intervalDurationMs * Stopwatch.Frequency / 1000.0);
                long resyncThresholdTicks = intervalTicks * 10;

                int loopCount = 0;

                Stopwatch stopwatch = Stopwatch.StartNew();

                long nextPass = Stopwatch.GetTimestamp();

                while (!Closing)
                {
                    long last = Stopwatch.GetTimestamp();

                    Mobile.ProcessDeltaQueue();
                    Item.ProcessDeltaQueue();

                    long afterDelta = Stopwatch.GetTimestamp();

                    Timer.Slice(TickCount);

                    long afterTimer = Stopwatch.GetTimestamp();

                    MessagePump.Slice();

                    long afterPump = Stopwatch.GetTimestamp();

                    NetState.FlushAll();
                    NetState.ProcessDisposedQueue();

                    long afterFlush = Stopwatch.GetTimestamp();

                    Slice?.Invoke();

                    long afterWeb = Stopwatch.GetTimestamp();

                    RecordPass(
                        afterDelta - last,
                        afterTimer - afterDelta,
                        afterPump - afterTimer,
                        afterFlush - afterPump,
                        afterWeb - afterFlush);

                    nextPass += intervalTicks;

                    long now = Stopwatch.GetTimestamp();

                    //
                    // A fixed schedule, not "wait 10 ms from the end of this
                    // pass". Windows can hold a short wait until its next clock,
                    // about 15.6 ms, so a per-pass wait settles near 60 passes a
                    // second. On a fixed schedule a late pass is followed by
                    // passes that do not wait, which brings the average back to
                    // the 100 a second the rest of the tree is sized against,
                    // without spinning.
                    //
                    if (now < nextPass)
                    {
                        WaitUntil(nextPass);
                    }
                    else if (now - nextPass > resyncThresholdTicks)
                    {
                        //
                        // A save, a world load or one long content pass is not
                        // replayed as a burst of passes afterwards.
                        //
                        nextPass = now;
                    }

                    loopCount++;

                    double loopFrequency = loopCount / stopwatch.Elapsed.TotalSeconds;

                    if (++_CycleIndex >= _CyclesPerSecond.Length)
                    {
                        _CycleIndex = 0;
                    }

                    _CyclesPerSecond[_CycleIndex] = loopFrequency;

                    if (stopwatch.ElapsedMilliseconds >= calculationIntervalMilliseconds)
                    {
                        loopCount = 0;
                        stopwatch.Restart();
                    }
                }
            }
            catch (Exception e)
            {
                CurrentDomain_UnhandledException(null, new UnhandledExceptionEventArgs(e, true));
            }
        }

        //
        // The flags as separate words. StartSelf passes them straight to
        // ProcessStartInfo.ArgumentList, so a future flag whose value holds a
        // space is not split by a join-and-split round trip. Arguments below is
        // the same list joined for the boot banner and crash restart.
        //
        public static IReadOnlyList<string> ArgumentList
        {
            get
            {
                var arguments = new List<string>();

                if (Debug)
                {
                    arguments.Add("-debug");
                }

                if (Service)
                {
                    arguments.Add("-service");
                }

                if (Profiling)
                {
                    arguments.Add("-profile");
                }

                if (!_Cache)
                {
                    arguments.Add("-nocache");
                }

                if (HaltOnWarning)
                {
                    arguments.Add("-haltonwarning");
                }

                if (VBdotNet)
                {
                    arguments.Add("-vb");
                }

                if (NoConsole)
                {
                    arguments.Add("-noconsole");
                }

                return arguments;
            }
        }

        public static string Arguments => string.Join(" ", ArgumentList);

        public static int GlobalUpdateRange { get; set; }
        public static int GlobalMaxUpdateRange { get; set; }
        public static int GlobalRadarRange { get; set; }

        private static int m_ItemCount, m_MobileCount, m_CustomsCount;

        public static int ScriptItems => m_ItemCount;
        public static int ScriptMobiles => m_MobileCount;
        public static int ScriptCustoms => m_CustomsCount;

        public static void VerifySerialization()
        {
            m_ItemCount = 0;
            m_MobileCount = 0;
            m_CustomsCount = 0;

            VerifySerialization(Assembly.GetCallingAssembly());

            for (int index = 0; index < ScriptCompiler.Assemblies.Length; index++)
            {
                Assembly a = ScriptCompiler.Assemblies[index];
                VerifySerialization(a);
            }
        }

        private static readonly Type[] m_SerialTypeArray = { typeof(Serial) };

        private static void VerifyType(Type t)
        {
            bool isItem = t.IsSubclassOf(typeof(Item));

            if (isItem || t.IsSubclassOf(typeof(Mobile)))
            {
                if (isItem)
                {
                    Interlocked.Increment(ref m_ItemCount);
                }
                else
                {
                    Interlocked.Increment(ref m_MobileCount);
                }

                StringBuilder warningSb = null;

                try
                {
                    if (t.GetConstructor(m_SerialTypeArray) == null)
                    {
                        warningSb = new StringBuilder();

                        warningSb.AppendLine("       - No serialization constructor");
                    }

                    if (t.GetMethod("Serialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) == null)
                    {
                        if (warningSb == null)
                        {
                            warningSb = new StringBuilder();
                        }

                        warningSb.AppendLine("       - No Serialize() method");
                    }

                    if (t.GetMethod("Deserialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) == null)
                    {
                        if (warningSb == null)
                        {
                            warningSb = new StringBuilder();
                        }

                        warningSb.AppendLine("       - No Deserialize() method");
                    }

                    if (warningSb != null && warningSb.Length > 0)
                    {
                        Utility.PushColor(ConsoleColor.Yellow);
                        Console.WriteLine("Warning: {0}\n{1}", t, warningSb);
                        Utility.PopColor();
                    }
                }
                catch
                {
                    Utility.PushColor(ConsoleColor.Yellow);
                    Console.WriteLine("Warning: Exception in serialization verification of type {0}", t);
                    Utility.PopColor();
                }
            }
        }

        private static void VerifySerialization(Assembly a)
        {
            if (a != null)
            {
                Parallel.ForEach(a.GetTypes(), VerifyType);
            }
        }
    }

    public class FileLogger : TextWriter
    {
        public const string DateFormat = "[MMMM dd hh:mm:ss.f tt]: ";

        private bool _NewLine;

        public string FileName { get; private set; }

        public FileLogger(string file)
            : this(file, false)
        { }

        public FileLogger(string file, bool append)
        {
            FileName = file;

            using (StreamWriter writer = new StreamWriter(new FileStream(FileName, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read)))
            {
                writer.WriteLine(">>>Logging started on {0:f}.", DateTime.Now);
            }

            _NewLine = true;
        }

        public override void Write(char ch)
        {
            using (StreamWriter writer = new StreamWriter(new FileStream(FileName, FileMode.Append, FileAccess.Write, FileShare.Read)))
            {
                if (_NewLine)
                {
                    writer.Write(DateTime.UtcNow.ToString(DateFormat));
                    _NewLine = false;
                }

                writer.Write(ch);
            }
        }

        public override void Write(string str)
        {
            using (StreamWriter writer = new StreamWriter(new FileStream(FileName, FileMode.Append, FileAccess.Write, FileShare.Read)))
            {
                if (_NewLine)
                {
                    writer.Write(DateTime.UtcNow.ToString(DateFormat));
                    _NewLine = false;
                }

                writer.Write(str);
            }
        }

        public override void WriteLine(string line)
        {
            using (StreamWriter writer = new StreamWriter(new FileStream(FileName, FileMode.Append, FileAccess.Write, FileShare.Read)))
            {
                if (_NewLine)
                {
                    writer.Write(DateTime.UtcNow.ToString(DateFormat));
                }

                writer.WriteLine(line);
                _NewLine = true;
            }
        }

        public override Encoding Encoding => Encoding.Default;
    }

    public class MultiTextWriter : TextWriter
    {
        private readonly List<TextWriter> _Streams;

        public MultiTextWriter(params TextWriter[] streams)
        {
            _Streams = new List<TextWriter>(streams);

            if (_Streams.Count < 0)
            {
                throw new ArgumentException("You must specify at least one stream.");
            }
        }

        public void Add(TextWriter tw)
        {
            _Streams.Add(tw);
        }

        public void Remove(TextWriter tw)
        {
            _Streams.Remove(tw);
        }

        public override void Write(char ch)
        {
            for (int index = 0; index < _Streams.Count; index++)
            {
                TextWriter t = _Streams[index];

                t.Write(ch);
            }
        }

        public override void WriteLine(string line)
        {
            for (int index = 0; index < _Streams.Count; index++)
            {
                TextWriter t = _Streams[index];

                t.WriteLine(line);
            }
        }

        public override void WriteLine(string line, params object[] args)
        {
            WriteLine(string.Format(line, args));
        }

        public override Encoding Encoding => Encoding.Default;
    }
}
