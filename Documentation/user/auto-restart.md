# Restarting the shard on a schedule

**Who this is for:** shard operators who want the server to restart itself
nightly, or who need to restart it by hand without losing the world.

## Turning it on

Edit `Config/AutoRestart.cfg`:

```
Enabled=True
Hour=12
Minute=0
Frequency=24
```

- `Hour` and `Minute` are the first restart of the day, in 24 hour time.
- `Frequency` is how many hours between restarts. `24` means once a day at that
  time.

The restart saves the world into the same three snapshots in
`Backups/Automatic` as any other save. It writes no separate world copy.

Restart the shard once after the edit; the file is read at startup only.

## What players see

One minute before the restart, everyone is told the server is going down in
about a minute. At the restart time the world is saved first. Then everyone is
told the server is going down in about ten seconds, the shard closes, and a new
copy starts on its own. Players reconnect after the new copy is listening.

## Restarting by hand

From the shard window:

- `restart` saves, closes and starts again.
- `restart nosave` does the same without saving.
- `shutdown` saves and closes.
- `shutdown nosave` closes without saving.

`shutdown.request` in the shard folder also saves and closes, and is the way to
do it from a script; see `shutdown-request.md`.

If one of those cannot save, the shard stays up and prints a warning. Fix the
cause and run the command again.

In game, an administrator can use `[Restart` or `[Shutdown`. They follow the
same rule: if the save fails, the shard stays up, the initiator gets a message,
and the session is not stopped. If the scheduled restart cannot save, everyone
is told it was cancelled and it is tried again five minutes later.

## Limits worth knowing

- **The new copy needs the same files.** A restart starts the shard again from
  its folder; it does not rebuild the code unless you ask. `[Restart true`
  rebuilds first: on Windows it starts the `Compile.WIN` rebuild script, and on
  Linux it runs `dotnet build NexusUO.sln` in the shard folder and waits for it
  (up to two minutes). A failed build prints one warning and the restart still
  runs on the old files.
- **A failed start leaves the shard down.** The old copy exits whether or not
  the new one started. Read the shard window for
  `WARNING: the restart could not be started` and start the shard yourself.
- **Nothing restarts the shard if it cannot start at all.** That is the job of
  a supervisor such as a `systemd` service with `Restart=always`.
- **With a supervisor, let the supervisor do the restart.** If the shard runs
  under a `systemd` unit, a scheduled restart exits and leaves the new copy to
  the unit's `Restart` setting instead of starting a second process. On Windows,
  a shard started with `-service` does the same and exits for the Service
  Control Manager. Set the service recovery action to restart the service;
  without it the shard stays down after the restart.

Need the internals? `../Engineering/auto-restart.md` covers how the process
starts itself again, why that used to fail on Linux, and the verification.
