# Saving and stopping the shard without its console

**Who this is for:** anyone who has to stop the shard before a rebuild, a file
copy or a restart, and who cannot type into the shard window - a remote session,
a scheduled job, or a helper program.

## The file

Create a file named `shutdown.request` in the shard folder, the one that holds
`NexusUO.exe`. Nothing goes in it; an empty file is enough.

Within five seconds the shard:

1. deletes the file,
2. prints `[Shutdown] shutdown.request found; saving and stopping.`,
3. tells everyone in game "The shard is saving and shutting down.",
4. saves the world, with the same automatic backup the timed save takes,
5. closes - but only if the save worked. If it did not, the shard prints one
   warning and keeps running, and you can ask again once saving works.

On Windows, in the folder that holds the shard:

```
type nul > shutdown.request
```

In Git Bash or a shell:

```
: > shutdown.request
```

Then wait for the shard window to close, or for the `NexusUO.exe` process to
end, before you rebuild. The build needs the process gone, not just the file
created.

## What it does not do

- **It always saves.** There is no "do not save" version. To stop without
  writing the world, use the shard window and type `shutdown nosave`.
- **It does not compete with a save already running.** If another save is in
  progress, the shutdown is cancelled with a warning and the shard stays up.
  Write `shutdown.request` again once the save finishes.
- **It does not stop over a failed save.** The shard prints a warning and keeps
  running. The warning names the last good copy, under
  `Backups/Automatic/Most Recent`: that is the world as it stood before the
  request, because the backup is taken before the save. Typing `shutdown` or
  `restart` in the shard window follows the same rule.
- **It does not restart the shard.** Start it again yourself after the rebuild.
- **It does not wait for players to log out.** They get the message and the
  shard closes; anything they were holding is saved with the world.
- **It does not report success to you.** Read the shard window, or watch for the
  process to end. If the file cannot be deleted, the shard says so and keeps
  running instead of stopping.

## If it does nothing

- Check the file name: `shutdown.request`, all lower case, in the shard folder,
  not in `Saves/` and not in `Config/`.
- Check that `NexusUO.exe` is actually the process running from that folder.
- Check the shard window for the warning line about the file. If the save fails,
  the shard stays up and prints `WARNING: the world save failed` or
  `WARNING: the world save threw`. The live `Saves/` folder may hold a
  half-written attempt; `Backups/Automatic/Most Recent` holds the copy taken
  just before it. Ask again once the cause is fixed.
- A `shutdown.request` that was already in the folder when the shard started is
  removed at startup and does nothing. Create the file only while the shard is
  running.

Need the internals? `../Engineering/shutdown-request.md` covers the timer, the
delete-before-save rule and the choices that were rejected.
