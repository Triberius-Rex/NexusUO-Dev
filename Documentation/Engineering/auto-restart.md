# Auto restart

## Purpose and the problem it solves

A shard runs for weeks, and a restart is how it picks up new assemblies, drops
memory and rotates the world save on a schedule. Doing that by hand means
somebody is awake at the restart hour. `AutoRestart` does it at a configured
time: it warns the players, saves, and starts the process again.

On Linux the last step did nothing. `Core.Kill(true)` started `Core.ExePath`,
and on Linux that is `NexusUO.dll` - a file the kernel will not run as a
program. `Process.Start` threw, this process exited anyway, and the shard stayed
down until somebody noticed. On Windows the same code worked, because
`ExePath` names the `.exe`.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Misc/AutoRestart.cs` | `Enabled`, `Hour`, `Minutes`, `Frequency`, `RestartTime`; the one second timer, the one minute warning, `TimedShutdown`, the `[Restart` and `[Shutdown` commands |
| `Server/Main.cs` | `Core.Kill(bool restart)`, `Core.StartSelf()`, `Core.ExePath`, `Core.Arguments`, `Core.BaseDirectory` |
| `Config/AutoRestart.cfg` | `Enabled`, `Hour`, `Minute`, `Frequency`, `LegacySaveBackup` |

## How it works

1. `Initialize` reads the config. When `Enabled` is true it computes the next
   restart from `Hour` and `Minute`, adding `Frequency` hours if that time has
   already passed today, and starts the timer.
2. `OnTick` runs every second. At `RestartTime - 1 minute` it broadcasts one
   warning and returns. At `RestartTime` it calls
   `AutoSave.Save(LegacySaveBackup)`, sets `Restarting = true` and calls
   `TimedShutdown(true)`.
3. `TimedShutdown` broadcasts "going down in about 10 seconds" and waits
   `RestartDelay`. Then it calls `Core.Kill(restart)`.
4. `Core.Kill(true)` runs `HandleClosed()` (stops the timers, waits for the
   world write, fires the shutdown events), then `StartSelf()`, then
   `Process.Kill()` on itself. The process exit is what closes the listening
   sockets.
5. `StartSelf` starts `Environment.ProcessPath` - the program that is actually
   running - with the working directory set to `Core.BaseDirectory` and the
   flags from `Core.Arguments` (`-debug`, `-service`, `-profile`, `-nocache`,
   `-haltonwarning`, `-vb`, `-noconsole`).

| How the shard was started | `Environment.ProcessPath` | What `StartSelf` runs |
| --- | --- | --- |
| `./NexusUO` (apphost) | `/srv/nexusuo/NexusUO` | the apphost, no extra argument |
| `dotnet NexusUO.dll` | `/usr/bin/dotnet` | `dotnet /srv/nexusuo/NexusUO.dll` plus flags |
| `NexusUO.exe` (Windows) | `C:\...\NexusUO.exe` | the `.exe`, as before |
| `dotnet NexusUO.dll` (Windows) | `C:\Program Files\dotnet\dotnet.exe` | `dotnet ...\NexusUO.dll` plus flags |

The assembly path is added only when the host is `dotnet`: a framework-dependent
launch needs its `.dll`, and an apphost must not be given one. The check is the
host's file name, and it runs on every OS: `dotnet NexusUO.dll` is a valid
launch on Windows as well, and a test that only looked for `dotnet` off Windows
would restart the host there with nothing to run.

## Decisions

- **`Environment.ProcessPath`, not `ExePath`.** `ExePath` answers "where is the
  assembly", which is the right question on Windows and the wrong one on Linux.
  `ProcessPath` answers "what is running", which is what has to be started
  again. The rejected alternative was a Unix branch that always runs
  `dotnet <dll>`: it breaks an apphost publish, which is the normal Linux
  package here.
- **`UseShellExecute = false` with `ArgumentList`.** The arguments are the
  shard's own flags, built as a single space-separated string; the list form
  passes each one unchanged and needs no quoting. With `UseShellExecute = true`
  the working directory and the argument list would not survive.
- **The working directory is set, not inherited.** A restart launched from a
  shell that has since moved, or from a service whose working directory is `/`,
  would otherwise resolve `Config/`, `Data/` and `Saves/` against the wrong
  directory.
- **A failed start is reported, not retried.** `StartSelf` catches the
  `Win32Exception` and logs one line (`WARNING: the restart could not be
  started: ...`). Retrying inside a process that is about to kill itself buys
  nothing; the line is the record. The rejected alternative is to refuse to
  stop when the start fails - that would leave two shards on one port whenever
  the start succeeded, which is worse than a shard that is down and logged.
- **`Process.Kill()` immediately after the start.** The child needs about
  twenty seconds to load the world before it binds `2593`, so the parent is long
  gone by then. A delay would only keep two processes alive in the window.

## Verification

- `dotnet build NexusUO.sln`: 0 warnings, 0 errors.
- **Observed on Windows, 2026-12-10.** With `AutoRestart.Enabled=True` and a
  restart two minutes ahead, the shard saved twice, printed `Exiting...done`,
  and a new process started by itself. The log held two `World: Loading...`
  blocks, the second ended at `Listening: 127.0.0.1:2593`, and the process id
  changed (10764 → 32448). The shard was started through PowerShell
  `Start-Process` so that this session's process tree could not kill the child;
  the same test run as a direct child of the session's shell left no second
  process, which is the harness, not the code.
- **Observed on Windows, 2026-12-10, a `dotnet` launch.** The shard was started
  as `dotnet NexusUO.dll` and given a restart two minutes ahead. The log held
  two `World: Loading...` blocks, and the live process afterwards was
  `"C:\Program Files\dotnet\dotnet.exe" "...\NexusUO.dll" -debug`: the host
  check added the assembly, and passed `-debug` on, on the system where a check
  limited to non-Windows would have started `dotnet` with nothing to run.
- The apphost run above came before the check became OS-independent; after
  that edit only the `dotnet` form was run. For the apphost the test is `false`
  by inspection - the file name is `NexusUO`, not `dotnet` - and the earlier run
  is what proves the rest of the path.
- **Not observed:** the Linux launches - apphost and `dotnet NexusUO.dll` -
  because there is no Linux machine here.
- **Not observed:** `[Restart`, the console's `restart`, and `[Restart true`
  (the recompile path).
- `Config/AutoRestart.cfg` was restored to `Enabled=False`, `Hour=12`,
  `Minute=0` after the test, and `git diff` on it is empty.

## Known gaps and next step

- **`AutoRestart` ignores the save result.** Its three save-and-stop paths -
  the schedule, `[Restart` and the recompile restart - call `AutoSave.Save()`
  and stop without reading the answer, so a failed save loses the world there.
  `shutdown`, `restart` and `shutdown.request` already share
  `AutoSave.TrySave()`; wiring these to it is small, but it changes what a
  scheduled restart does when the disk is full, so it needs its own decision.
  See `shutdown-request.md`.
- **Recompiling is Windows-only.** `RecompilePath` is
  `Compile.WIN - Debug.bat`, so `[Restart true` on Linux reports the file as
  missing and restarts without a rebuild. The publish steps in
  `linux-portability.md` are the Linux equivalent.
- **A supervisor and this timer fight.** With `Restart=always`, `systemd`
  restarts the unit when its main process exits, and that main process exits on
  every scheduled restart; the child this code starts is not the unit's main
  process, so two shards can end up loading the world on one port. The Windows
  SCM has the same shape when the shard runs as a service (`-service`), except
  that it records the service as stopped and does not start anything unless
  recovery is configured. Pick one layer: a supervisor with recovery, or this
  timer. Nothing in the code detects a supervisor - `INVOCATION_ID` on Linux
  would, and skipping the child when it is set is the smallest fix.
- **No outer supervisor.** Nothing restarts the shard if it fails to start at
  all, and nothing records the restart in a file a monitoring tool can read.
- **The argument list is a string.** `Core.Arguments` joins the flags with
  spaces and `StartSelf` splits them again. Every flag today is one word, so
  nothing breaks, but a future flag with a value containing a space would be
  split in two. A `List<string>` read by both the banner and the start would
  remove the round trip.
- **The child shares the parent's console.** A restart started from a console
  writes into the same window and, on a detached start, into the same log; two
  boots in one log is expected, not a duplicate shard.
