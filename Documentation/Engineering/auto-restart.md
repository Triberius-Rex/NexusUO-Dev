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
| `Server/Main.cs` | `Core.Kill(bool restart)`, `Core.StartSelf()`, `Core.ExePath`, `Core.ArgumentList`, `Core.Arguments`, `Core.BaseDirectory` |
| `Config/AutoRestart.cfg` | `Enabled`, `Hour`, `Minute`, `Frequency` |

## How it works

1. `Initialize` reads the config. When `Enabled` is true it computes the next
   restart from `Hour` and `Minute`, adding `Frequency` hours if that time has
   already passed today, and starts the timer.
2. `OnTick` runs every second. At `RestartTime - 1 minute` it broadcasts one
   warning and returns. At `RestartTime` it calls `AutoSave.TrySave()`. On true
   it sets `Restarting = true` and calls `TimedShutdown(true)`. On false it
   clears `DoneWarning`, moves `RestartTime` five minutes ahead, broadcasts that
   the restart was cancelled and will be tried again, prints the same warning,
   and returns; the next tick continues from the new time.
3. `TimedShutdown` broadcasts "going down in about 10 seconds" and waits
   `RestartDelay`. Then it calls `Core.Kill(restart)`.
4. `Core.Kill(true)` runs `HandleClosed()` (stops the timers, waits for the
   world write, fires the shutdown events). If `INVOCATION_ID` is set it logs
   that systemd is the supervisor and skips `StartSelf()`; if `-service` is set
   on Windows (`Core.Service`) it logs that the Windows service manager is the
   supervisor and also skips `StartSelf()`; otherwise it calls `StartSelf()`.
   Then `Process.Kill()` exits the process, which closes the listening sockets
   and lets systemd or the SCM's recovery action restart it. The scheduled restart
   and `[Restart`/`[Shutdown` both save through `SaveBeforeStop`, which calls
   `AutoSave.TrySave()`: a failed save cancels the stop, tells the initiator,
   re-arms the timer when `Enabled`, and leaves the shard up.
5. `StartSelf` starts `Environment.ProcessPath` - the program that is actually
   running - with the working directory set to `Core.BaseDirectory` and the
   flags from `Core.ArgumentList` (`-debug`, `-service`, `-profile`, `-nocache`,
   `-haltonwarning`, `-vb`, `-noconsole`), added one by one to
   `ProcessStartInfo.ArgumentList`. `Core.Arguments` joins the same list with
   spaces for the boot banner and the crash restart only.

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
  shard's own flags, built as a list; the list form passes each one unchanged
  and needs no quoting. With `UseShellExecute = true` the working directory and
  the argument list would not survive. Since 2026-12-19 `Core.ArgumentList` is
  the source for both the banner string and the start, so a future flag with a
  space in its value is not split in two.
- **The working directory is set, not inherited.** A restart launched from a
  shell that has since moved, or from a service whose working directory is `/`,
  would otherwise resolve `Config/`, `Data/` and `Saves/` against the wrong
  directory.
- **A failed save cancels the stop; the schedule retries in five minutes.**
  Stopping after a failed save loses the world the save exists to protect. The
  five-minute move of `RestartTime` avoids retrying a failing disk every second
  and filling the backup rotation with failed copies; `DoneWarning` is cleared so
  the one-minute warning runs again before the retry. Manual `[Restart` and
  `[Shutdown` report the failure to the initiator and restore the timer
  immediately instead of scheduling a retry.
- **`INVOCATION_ID` means systemd owns the restart.** With `Restart=always`,
  systemd restarts the unit when its main process exits; spawning a second
  child from `Core.Kill(true)` makes two shards compete for one port. Exiting
  without a child lets the supervisor do the one restart it already promised.
  The variable is set by systemd for the unit, so no config switch is needed;
  the rejected alternative was a manual "do not self-restart" flag that an
  operator would have to remember.
- **`-service` means the Windows SCM owns the restart.** `-service` is the flag
  the Windows service wrapper passes. `Core.Kill(true)` now logs and exits for
  the SCM instead of starting a child, the same way the Linux branch exits for
  systemd. Spawning a child would leave the SCM tracking a parent that exited
  and a child it never started. Rejected alternative: keeping the old Windows
  shape where the service spawns its own replacement. The service must have its
  recovery action set to restart the service; without that the shard stays down
  and the log line says why.
- **A failed start is reported, not retried.** `StartSelf` catches `Exception`
  and logs one line (`WARNING: the restart could not be started: ...`) plus the
  exception through `Diagnostics.ExceptionLogging.LogException`. Retrying inside a process that is about to kill itself buys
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
- **Built and started, 2026-12-17.** `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`; the rebuilt shard started and answered web sign-in.
  `shutdown.request` was used twice on the rebuilt shard; both stops saved
  (`0.31 s`, `0.34 s`) and exited with `Exiting...done`. The changed
  `AutoRestart` save-failure, retry and `INVOCATION_ID` branches were **not**
  observed: no failed save was forced, no scheduled restart was waited out, and
  no Linux systemd unit is available here.
- **Observed by the owner, 2026-12-17:** the console's `restart` saved, exited
  and started a new shard process. A failed save could not be simulated, so the
  save-failure, retry and `INVOCATION_ID` branches remain unverified.
- **Observed on Windows, 2026-12-18, scheduled restart on a scratch copy.**
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)` and the full
  `Server.Tests` run passed 154 of 154. On a temporary world copy (ports
  2594/5000, HTTPS off, `AutoSave.Enabled=False`, backups off, a disposable
  owner account, no `Accounts` copied), `AutoRestart` was set two minutes ahead.
  At 05:47:00 the log printed `World: Saving...`, `Save finished in 0.37
  seconds.` and `Exiting...done`; the second boot printed `World: Loading...`
  and `KestrelHost: Listening on http://0.0.0.0:5000`. The new process had PID
  37052, started 05:47:10, and `world.lock` held `pid=37052`,
  `started=2026-12-18T10:47:10Z`; no `World lock:` line appeared. A wrapper
  shell stayed alive until the child was up, because the background shell's job
  teardown would otherwise kill the child (the same harness limit noted above).
  The temporary copy was stopped and deleted; the live shard was restarted
  afterwards.
- **Observed on Windows, 2026-12-18, `-service` branch on a scratch copy.** With
  the same temporary world and `NexusUO.exe -service`, the scheduled restart at
  05:49:00 saved (`Save finished in 0.32 seconds.`), printed `Exiting...done` at
  05:49:10 and then `WARNING: Windows service supervisor detected (-service is
  set); exiting for the service manager to restart the shard without a second
  child.` The process exited, no child started, and `world.lock` was removed.
  This was not under a real Service Control Manager service; it proves the
  `-service` branch and that no child is spawned. SCM recovery was not exercised.
- **Observed on Windows, 2026-12-18, systemd branch simulated on a scratch
  copy.** With `INVOCATION_ID=temp-systemd-check` set on the same temporary
  world, the scheduled restart at 05:51:00 saved (`Save finished in 0.34
  seconds.`), printed `Exiting...done` at 05:51:11 and then `WARNING: systemd
  supervisor detected (INVOCATION_ID is set); exiting for systemd to restart
  the shard without a second child.` The process exited, no child started, and
  `world.lock` was removed. This was not under a real systemd unit.
- **Not observed:** the Linux launches - apphost and `dotnet NexusUO.dll` -
  because there is no Linux machine here.
- **Not observed:** `[Restart` and `[Restart true` (the recompile path).
- `Config/AutoRestart.cfg` was restored to `Enabled=False`, `Hour=12`,
  `Minute=0` after the test, and `git diff` on it is empty.

## Known gaps and next step

- **`[Restart true` on Linux/macOS is code-complete but unrun.** The
  non-Windows branch builds the solution in place before restarting; no Linux
  host was available to see the build or the 120-second timeout.
- **The Linux branch is not verified under a real systemd unit.** On Linux
  `INVOCATION_ID` is checked and the exit-without-child branch was exercised on
  a temporary Windows copy with the variable set, but no real systemd unit or
  Linux host was available in this workspace.
- **No supervisor on Windows by default.** On Linux systemd can restart the unit
  when `INVOCATION_ID` is set; on Windows a plain console start has no supervisor,
  nothing restarts the shard if it fails to start at all, and nothing records
  the restart in a file a monitoring tool can read. A Windows service now exits
  for the SCM on restart, but its recovery action must be configured by the
  operator.
- ~~**The argument list is a string.**~~ **Closed 2026-12-19:** `Core.ArgumentList`
  holds the flags as separate words; `StartSelf` passes them unchanged and
  `Core.Arguments` is only their joined copy for the banner and crash restart.
- **The child shares the parent's console (accepted, not a defect).** A
  restart started from a console writes into the same window and, on a detached
  start, into the same log; two boots in one log is expected, not a duplicate
  shard. Starting the child in a new console would hide a failed start from the
  operator, so it stays this way.
- **Recompile on Linux and macOS (2026-12-19, built with the check at the end;
  not run on a non-Windows host).** On a non-Windows host `[Restart true` runs
  `dotnet build NexusUO.sln -c Debug` (or `Release`) in `Core.BaseDirectory`,
  waits up to 120 seconds for the result, prints one warning when the build
  fails or times out, and then restarts on whatever binaries are there. The
  Windows path still starts the `Compile.WIN` `.bat` as before.
- **Changed 2026-12-19 (built and unit-tested in the check below; not run on a
  non-Windows host):** `Core.ArgumentList` and `CoreArgumentsTests` (the list
  joins to `Core.Arguments` and no flag holds a space); the non-Windows
  `RecompileOnUnix` path above.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
