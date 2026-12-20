# Shutdown request

## Purpose and the problem it solves

The shard can only be stopped from its own console: `shutdown` and
`shutdown nosave` are read by `ServerConsole`'s `Console.ReadLine` loop. A
rebuild needs the process gone, and the build tools have no console to type
into. Killing the process instead skips `AutoSave.Save()`, so the world goes
back to the last autosave - up to `AutoSave.Frequency` (15 minutes in
`Config/AutoSave.cfg`) of play is lost, and a player who dropped an item in
that window finds it back in their pack.

This system adds a second, local way to ask for the same thing: a file.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Misc/ShutdownRequest.cs` | `ShutdownRequest.Initialize` (the 5 second timer), `Tick`, `FileName`, `FilePath` |
| `Scripts/Misc/AutoSave.cs` | `AutoSave.Save()` - the save, including its backup, and `AutoSave.TrySave()` - the same save with the shared failure report; returns whether a save reached the disk |
| `Scripts/Misc/ConsoleCommands.cs` | The console's `shutdown` and `restart`, which call `AutoSave.TrySave()` and stop only on `true` |
| `Server/Main.cs:761` | `ScriptCompiler.Invoke("Initialize")`, which calls `ShutdownRequest.Initialize` by name |
| `shutdown.request` (shard root) | The request itself; ignored by `.gitignore` |

## How it works

1. `ShutdownRequest.Initialize` first removes any `shutdown.request` already on
   disk - a file left by a killed build or copied in with the folder - and says
   so in one line. A request counts only when it is created while the shard
   runs.
2. It then schedules `Tick` every five seconds with `Timer.DelayCall`, so it
   runs on the world timer thread, never on a socket thread.
3. `Tick` returns at once when `Core.Crashed`, `Core.Closing` or
   `AutoRestart.Restarting` is set, so a stop in progress is not started twice.
4. When `shutdown.request` exists beside `NexusUO.exe`, the file is deleted
   first. A file that cannot be deleted refuses the stop with one console line -
   repeated only once, not every five seconds, until the file is gone.
5. The shard prints `[Shutdown] shutdown.request found; saving and stopping.`
   and broadcasts "The shard is saving and shutting down." at hue `0x35`
   *before* the save, so a signed-in player hears it while it runs.
6. It runs `AutoSave.TrySave()`, the same call the console's `shutdown` and
   `restart` make. It saves with the backup rotation, and reports a `false`
   result or a throw from a save strategy or a `WorldSave` handler the same way
   for every stop path. On failure the shard prints one warning, broadcasts
   that the shutdown was cancelled, and keeps running: stopping there would
   lose exactly what the save could not write.
7. On `true` it broadcasts "The shard is shutting down." and calls
   `Core.Kill(false)`. The request file is already deleted, so the operator asks
   again once saving works.

## Decisions

- **A file, not a port.** An HTTP route would repeat the web sign-in, the
  session check and the access rule for one operation that only an operator
  with write access to the shard folder can ask for; it would also add a remote
  stop to a server that currently has none. A file needs exactly the access a
  rebuild already has.
- **Beside the executable, not under `Saves/`.** `AutoSave.Backup` moves
  `Saves/` into the backup rotation, so a request written there would travel
  into a backup, or be blocked by the same locks the backup works around.
- **Polling every 5 seconds.** A file watcher would react sooner and cost more:
  a watcher per shard process, a callback thread, and a race with the delete.
  Five seconds is shorter than a rebuild's copy of the assemblies.
- **No `nosave` option.** The console already has `shutdown nosave` for the case
  where the world state must not be written; this request exists for the
  opposite case, and one file with one meaning cannot be misread.
- **A stale file is removed at startup, not honoured.** A request left by a
  killed build, or copied in with the shard folder, would otherwise stop a
  freshly started shard within five seconds. The rejected alternative is an age
  check against the process start time: it keeps the file on disk for ever and
  needs a clock comparison that adds nothing once the file is gone.
- **Delete before save.** If the save fails or throws, the request is gone and
  the shard stays up; the operator sees the failure and asks again. The alternative -
  delete after the save - repeats the request on every tick while the save is
  still running, which is the one state `Core.Closing` guards but a failed save
  does not.
- **One rule for the console and the request.** `AutoSave.TrySave()` holds it:
  save, report a failure or a throw, and stop only on `true`. The console's
  `shutdown` and `restart`, the request file, and now `AutoRestart`'s
  `SaveBeforeStop` all call it, so a fix to one cannot leave another stopping
  over an unwritten world. The rejected alternative for the console was to keep stopping regardless, on
  the grounds that a person is watching - that is exactly the case where a failed
  save is easiest to miss, because the warning scrolls past the kill.

## Verification

- `dotnet build NexusUO.sln` to a temp output path (a shard was running):
  0 warnings, 0 errors.
- **Observed on 2026-12-10, end to end.** The shard was rebuilt into the repo
  root and started, then an empty `shutdown.request` was created at 23:34:42.
  The log shows, in order:
  `[Shutdown] shutdown.request found; saving and stopping.`,
  `World: Saving...`, `Save finished in 0.30 seconds.`, `Exiting...done`.
  The request file was gone afterwards and `NexusUO.exe` had exited, so the
  delete-before-save rule, the timer, the save and the stop all ran.
- **Observed on 2026-12-10, stale file and the second build.** A
  `shutdown.request` created before the shard started produced
  `[Shutdown] a stale shutdown.request was removed; a request must be created
  while the shard runs.`, the file was gone, and the shard kept running. A
  request created after boot then produced `[Shutdown] shutdown.request found;
  saving and stopping.`, `World: Saving...`, `Save finished in 0.32 seconds.`,
  `Exiting...done`.
- 2026-12-10: the rule was extended to the console. `dotnet build NexusUO.sln` -
  0 warnings, 0 errors with `AutoSave.TrySave()` shared by `shutdown`,
  `restart` and the request. The console path itself was **not** observed: this
  environment has no console input, so `shutdown` was never typed. The request
  was run again after the change and still produced `[Shutdown] shutdown.request
  found; saving and stopping.`, `World: Saving...`, `Save finished in 0.31
  seconds.`, `Exiting...done`, so the shared helper's success path is unchanged.
- On 2026-12-17 the rebuilt shard was stopped twice through this file. Both
  stops printed `[Shutdown] shutdown.request found; saving and stopping.`,
  `Save finished in 0.31 seconds.` / `0.34 seconds.`, and `Exiting...done`.
- Not observed: the broadcast lines in a client (no player was signed in), the
  refusal path where the file cannot be deleted, and the failed-save and
  thrown-save branches. Those need a save that fails on a running shard, which
  was not forced: making `Saves/` unwritable on this machine would risk the
  world it exists to protect.
- 2026-12-18: `World.Save` now returns `false` and prints a warning when a save
  is already running, instead of claiming success. Built only: no overlapping
  save was forced on the live shard, so the warning and the cancelled stop are
  read from the code.

## Known gaps and next step

- **One request, one meaning.** There is no "restart" or "save only" file. A
  save-only request would be three lines beside this one if it is ever wanted.
- **No authentication on purpose.** The stop is exactly as strong as write
  access to the shard folder, which is also enough to replace `NexusUO.exe`.
  A tighter rule would buy nothing.
- **The file is read five seconds late at worst.** A build script that writes
  the request and then waits for the process must poll for the exit, not sleep
  a fixed time.
- **A save already running cancels the stop.** `World.Save` used to return
  `true` when `Saving` was set, so `AutoSave.Save()` could report success
  without this call's state being written. Since 2026-12-18 it prints
  `WARNING: a world save is already running; this save was not started.` and
  returns `false`; `TrySave()` then warns and the shard stays up. Ask again
  after the save ends.
- **`AutoRestart` now follows the rule.** Its scheduled restart and its
  `[Shutdown`/`[Restart` paths call `AutoSave.TrySave()` through
  `SaveBeforeStop`; a failed save leaves the shard up and the schedule retries
  in five minutes. See `auto-restart.md` for that policy and its unverified
  branches.
