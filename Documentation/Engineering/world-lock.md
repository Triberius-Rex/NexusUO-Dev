# World lock

## Purpose and the problem it solves

Nothing stopped two `NexusUO.exe` processes in the same folder. Both would load
the world, both would bind nothing (the second fails on the port), and both would
write `Saves/` on their own save timer, so the last write won and part of one
world was lost. `content-audit.md` already named the same hole from another side:
its per-process lock does not protect `Saves/` when two shards share it.

`auto-restart.md` records the same fault in its own shape: with a supervisor and
the restart timer both active, two shards can load the world on one port.

## File map

| File | Owns |
| --- | --- |
| `Server/WorldLock.cs` | `Acquire`, `Release`, `IsStale`, `Describe`, the file's contents, the takeover |
| `Application/NexusUO.cs` | `Main` takes the lock before `Core.Setup` and holds it for the run |
| `Server/Main.cs` | `Core.Kill` releases it before the replacement process starts |
| `world.lock` | The record: `pid`, `host`, `started`, `processStarted`, one per line |

## How it works

`Main` takes the lock before the configuration is read, so a refused process
touches nothing:

```csharp
using (WorldLock guard = WorldLock.Acquire())
{
    if (guard == null)
    {
        return;
    }

    Core.Setup(args);
    Core.Run();
}
```

Before the lock, `Main` assigns `Core.Assembly = Assembly.GetEntryAssembly()`.
`Core.BaseDirectory` reads that assembly's location and caches the result;
calling it through `Acquire` before `Core.Setup` would catch a null assembly,
cache an empty directory, and leave `SessionStore` without a path for the run.

`Acquire` creates `world.lock` with `FileMode.CreateNew` and `FileShare.Read`, so
the file is created only when it does not exist. It holds:

```
pid=20520
host=DESKTOP
started=2026-12-14T05:52:52Z
processStarted=2026-12-14T05:52:49Z
```

A second process finds the file. It reads the pid and asks the operating system
whether that process is alive:

- **alive and the same process** → two console lines naming the holder and the
  refused pid, and `Main` returns. The exit code is 0 and nothing under `Saves/`
  is touched.
- **gone, or a different process with the same pid** → one line saying the lock
  is being taken over, the file is deleted and the creation is tried once more.
  A shard that crashed, or that was killed, does not lock the folder for ever, and
  a recycled process id no longer refuses the start: `processStarted` is
  compared with the live process's start time (two-second tolerance). An older
  lock file without that line falls back to the pid check.
- **The lock sits on a mapped network drive (Windows)** → the shard prints one
  warning at start. A process id from another machine cannot be checked, so the
  lock is not reliable there. On Linux the drive-type check does not run.

`Core.Kill(restart)` calls `WorldLock.Release()` **before** `StartSelf()`. That
order matters: `StartSelf` starts the child and then kills this process, so the
child takes the lock while the parent is still alive. Without the release, every
auto restart would refuse to start.

`Delete` reads the file first and removes it only when it still names this
process, so one shard's exit never deletes another shard's lock.

## Decisions

- **A file, not a named mutex.** A mutex is released by the operating system when
  the process dies, which is stronger, but it leaves nothing a person can read and
  it cannot say "pid 20520 since 05:52". The file answers the question an operator
  asks.
- **Take over a dead lock rather than refuse.** `Core.Kill` ends the process
  without unwinding, so the file is often left behind by a normal stop. Refusing
  would make the shard start only after somebody deletes a file by hand.
- **Release before the restart, not in a `ProcessExit` handler.** `Process.Kill`
  does not promise the handler runs, and the ordering problem is with the child,
  not with the exit.
- **Delete only a lock with our pid.** A lock from another folder, or a stale one
  another process is about to take over, is not ours to remove.
- **The lock stays at the shard root.** `Saves/world.lock` would move with the
  world during a backup and would be deleted by a restore, which is the moment the
  guard must stay.
- **A file with no pid counts as stale.** Otherwise a hand-written empty file
  refuses every start for ever.
- **The process start time is in the file.** The first build of the lock stored
  only the pid, so a recycled pid read as a live shard. The start time is one
  more line and a comparison of at most two seconds; it is optional on read so
  an old file is still honoured.

## Rejected alternatives

- **A named mutex held for the run.** It solves the double start but not the
  stale file, and it says nothing when someone reads the folder.
- **A port check.** The shard could try to bind 2593 and refuse when it fails, but
  Kestrel binds 5000/5001 and a shard started with a different port would pass.
  The folder, not the port, is what the lock protects.
- **Detecting a supervisor and refusing to start the child** (`auto-restart.md`'s
  own note). Useful, and separate: the lock now catches the case the supervisor
  creates.

## Verification

- **Built 2026-12-14:** `dotnet build NexusUO.sln -v q` → 0 warnings, 0 errors.
- **A stale lock is taken over, seen 2026-12-14.** `world.lock` was written by
  hand with `pid=999999, host=ghost`, and the shard was started. Line 1 of the
  boot log read:

  ```
  World lock: taking over world.lock left by a shard that is no longer running (pid=999999, host=ghost, started=2026-12-14T00:00:00Z).
  ```

  The shard listened on `127.0.0.1:2593` after 7 s, and the file then held
  `pid=20520`, `host=DESKTOP`, `started=2026-12-14T05:52:52Z`.
- **A second process is refused, seen the same day.** With that shard running,
  `./NexusUO.exe -noconsole` printed:

  ```
  World lock: world.lock is held by pid=20520, host=DESKTOP, started=2026-12-14T05:52:52Z.
  World lock: this process (40416) will not load the world. Stop that shard first.
  ```

  It exited with code 0 and never reached the world load.
- **Release before a restart, seen 2026-12-17.** The console's `restart` saved,
  exited and started a new shard process (`auto-restart.md`); that path calls
  `Core.Kill(true)`, which releases `world.lock` before `StartSelf()`.
- **A scheduled restart released and retook the lock, seen 2026-12-18.** On a
  temporary world with `AutoRestart` two minutes ahead, the log held two
  `World: Loading...` blocks and `Save finished in 0.37 seconds.`, followed by
  `Exiting...done` and the child boot. No `World lock:` line appeared (neither a
  refusal nor a takeover). The only process afterwards was PID 37052, started
  05:47:10, and `world.lock` held `pid=37052` with
  `started=2026-12-18T10:47:10Z`. The temporary copy was then stopped and
  deleted.
- **A normal stop removes the file, seen 2026-12-14.** `shutdown.request` stopped
  the shard and `world.lock` was gone before the next start, so `Core.Kill`
  reached `WorldLock.Release`. The takeover path is still what covers a crash or
  a killed process.
- **Not seen:** a lock that cannot be deleted.
- **Not seen on Linux.** `Process.GetProcessById` behaves the same there, but no
  Linux machine was available.
- **Base-directory fix, 2026-12-17.** `Application/NexusUO.cs` now assigns
  `Core.Assembly` before `WorldLock.Acquire()`. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused
  `Server.Tests` run -> 35 passed, 0 failed. **Not seen with this build:** a
  boot from another working directory, and a restart that restores a web
  session from `Saves/Crucible/web-sessions.json`.

- **Changed 2026-12-19 (built and unit-tested in the check below; not seen
  live):** the lock file carries `processStarted`, `WorldLock.IsLiveShard`
  compares it with the live process's start time (two-second tolerance), and a
  network-share path prints a warning at start. `WorldLockTests` cover the
  recycled id, the old file without the line, a missing pid, and the takeover
  write of a dead lock. Not seen on Linux or on a real network share.

## Known gaps and next step

- ~~**A recycled process id reads as a live shard.**~~ **Closed in code
  2026-12-19** (tests added, main pass builds and runs): the lock records when
  its writer started, so a live process with a different start time is treated
  as gone and the lock is taken over.
- **A lock on a network share is still unreliable.** The shard now prints a
  warning when the lock path is on a mapped network drive; two machines on one
  folder still each see only a local process id, so keep one shard per shared
  folder.
- **`world.lock` is git-ignored, not removed from the index.** A fresh clone has
  no file until the first start.
- **Next step:** run one scheduled `AutoRestart` under a real systemd unit or
  Windows SCM and confirm the restarted service takes the lock.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
