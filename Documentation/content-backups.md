# Content Backups

## Purpose

The shard's content — item and creature definitions, events, quests, tribes and
the region data documents resolve against — lives outside `Saves/`. The world
backup in `Scripts/Misc/AutoSave.cs` only ever moved `Saves/`, so every automatic
backup was a snapshot of the world as it *is* and nothing about the world as it
was *made*. Delete a definition, or rename a region, and the three rolling world
backups restore items the shard can no longer describe.

Both content trees are now copied into the same backup folder on every world
save, so the existing rotation carries them with the save they belong to.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Misc/AutoSave.cs` | `Backup` rotates the folders and calls `CopyContent`; `CopyContent` copies the two trees; `CopyFolder` does the recursive copy |
| `Encyclopedia/` | The authored documents: definitions and quests as `Encyclopedia/<id>.json`, events as `Encyclopedia/events/<id>.json` |
| `Data/` | The world documents those resolve against: `Regions.xml`, `TeleporterRegions.xml`, `objects.xml`, the tribe documents and the flat config tables |

At the time of writing `Encyclopedia/` is 13 files (48 KB) and `Data/` is 260
files (2.4 MB), so a snapshot is roughly 2.5 MB and three rotations hold about
7.5 MB.

## How it works

`AutoSave.Save()` is the pipeline every save goes through:

1. `RunBackup("Backups")` → `Backup("Backups")`
2. `World.Save(true, new ThreadedSaveStrategy())`
3. on failure, `RunBackup("FailedSaves")` and a blocking save

`Backup(folder)` rotates `Backups/Automatic/` through the three names in
`m_Backups` — "Most Recent", "Second Backup", "Third Backup" — by moving each
existing folder one place older and deleting the oldest. It then **moves**
`Saves/` into `Most Recent`, and `World.Save` recreates `Saves/` afterwards.

`CopyContent(mostRecent)` runs immediately after that move and copies
`Encyclopedia/` and `Data/` recursively into `Most Recent/Encyclopedia/` and
`Most Recent/Data/`. Because they land inside the folder that was just promoted,
the next rotation carries them without any further bookkeeping: three world
backups, three matching content snapshots.

`DailyBackups` and `FailedSaves` go through the same `RunBackup` → `Backup` path,
so they get the same content copy. A failed save therefore also preserves what
was live at the moment it failed.

A backup folder holds the *contents* of `Saves/`, not a `Saves/` subfolder: after
a rotation, `Most Recent/` contains `Accounts`, `Items`, `Mobiles` and the rest
directly. `Encyclopedia/` and `Data/` therefore sit beside them, and a restore is
one folder — copy its contents back into `Saves/`, and the two content trees back
to the shard root.

## Decisions

- **Copy into the world backup, not a separate content rotation.** A parallel
  rotation would need its own timing, its own retention and its own pairing rule,
  and the pairing is the whole point: content is only meaningful next to the save
  it was live with.
- **`Data/` is copied too, not just the documents.** A definition can name a
  region, and an event's collection scope is a list of region names; a backup of
  the documents without `Regions.xml` restores documents that no longer resolve.
  The tribe documents live in `Data/` as well, so this also covers them without
  knowing where any individual framework writes.
- **Whole trees, not known framework directories.** Copying `Encyclopedia/events/`
  and the definition folder by name would fail open the day a framework adds a
  directory — it would be silently unprotected. Two recursive copies have no list
  to keep current.
- **Full copy each time, no hashing or delta.** The target folder is new on every
  rotation, so a diff would still have to walk every file to decide, and would
  then need a hash store to be sure. 2.5 MB is not worth the machinery.
- **`Config/` is deliberately excluded.** Configuration is an operator action and
  is in source control; a copy here would suggest it is restorable from a backup
  in a way it is not.
- **Failure is isolated.** A content copy never fails a world save: `CopyFolder`
  catches per file, logs through `Diagnostics.ExceptionLogging`, and prints one
  warning naming how many of how many files were missed.
- **Rejected: a `[ContentSave` command.** The cadence was the requirement, and a
  manual snapshot duplicates a system that already runs on a timer and on demand
  through `AutoSave.Save()`.

## Verification status

- **Built only.** `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-backup`
  gave 0 errors (the usual `NETSDK1194` warning for an out-of-tree solution
  build). The shard was running, so nothing was written to the real output
  directory.
- **Not runtime-verified.** At the time of writing all three rotations are
  identical (200,147 items, 62,319 mobiles) and none of them contains
  `Encyclopedia/` or `Data/`, so the running shard still predates this change: no
  copy has been observed. Not seen either: that the rotation moves the two trees
  intact, that `DailyBackups` and `FailedSaves` receive them, or that a file
  locked elsewhere is reported rather than aborting the save. The first check is
  one autosave after a rebuild of the running shard: both folders should appear
  beside `Accounts` and `Items` in "Most Recent", and after two more saves they
  should have moved to "Second Backup".

## Known gaps and next step

- **Cost is a full copy per save.** Fine at 2.5 MB; if `Data/` or the definition
  set grows into hundreds of megabytes, the copy becomes the slowest part of the
  save pipeline and would want either a hard-link copy or a delta against the
  previous snapshot.
- **Content has no retention of its own.** It is bound to the world rotation, so
  a definition deleted an hour ago is gone as soon as three saves have passed.
  That is the intended coupling; anything longer wants a separate archive, not a
  longer rotation.
- **No restore path.** This preserves files; it does not put them back. A restore
  is still a manual copy, and a command that stages a backup folder for review
  before overwriting is the obvious next step.
