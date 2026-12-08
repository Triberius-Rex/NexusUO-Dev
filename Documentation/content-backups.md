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
| `Scripts/Misc/AutoSave.cs` | `Backup` rotates the folders, holds and restores `Saves/Crucible`, and calls `CopyContent`; `CopyContent` copies the two trees; `CopyFolder` copies a named shard-root tree, `CopyTree` copies between two arbitrary paths |
| `Encyclopedia/` | The authored documents: definitions and quests as `Encyclopedia/<id>.json`, events as `Encyclopedia/events/<id>.json` |
| `Data/` | The world documents those resolve against: `Regions.xml`, `TeleporterRegions.xml`, `objects.xml`, the tribe documents and the flat config tables |

At the time of writing `Encyclopedia/` is 13 files (48 KB) and `Data/` is 260
files (2.4 MB), so a snapshot is roughly 2.5 MB and three rotations hold about
7.5 MB.

## How it works

`AutoSave.Save()` is the pipeline every save goes through:

1. `World.WaitForWriteCompletion()` — wait for any threaded save still flushing
2. `RunBackup("Backups")` → `Backup("Backups")`
3. `World.Save(true, new ThreadedSaveStrategy())`
4. on failure, `RunBackup("FailedSaves")` and a blocking save

The wait belongs **before** the backup, not after it. `Backup` moves `Saves/`,
and a save that is still writing keeps handles open inside that tree, which is
exactly what produces `IOException: Access to the path '...\Saves' is denied`.

`Backup(folder)` runs in this order:

1. clear `<rootFolder>/Temp/`, preserving anything a previous run left behind
   (see below);
2. put a leftover `Saves-Pending` back into "Most Recent", or preserve it under
   `Recovered/` if that slot is occupied;
3. move `Saves/` into `Backups/Automatic/Saves-Pending` — **before** the
   rotation, so a refused move aborts with every existing backup untouched;
4. hold `Saves-Pending/Crucible` in `Temp/Crucible`;
5. copy the held trail straight back to `Saves/Crucible`, so the live log is
   restored before anything else in the run can fail;
6. rotate the three names in `m_Backups` — "Most Recent" → "Second Backup" →
   "Third Backup" → deleted. The oldest is renamed into `Temp/Oldest-<utc>`
   first, because `Temp/` is already holding the trail and cannot itself be the
   rename target;
7. move `Saves-Pending` into "Most Recent";
8. delete the held copy in `Temp/`;
9. copy `Encyclopedia/` and `Data/` into "Most Recent".

`World.Save` recreates the rest of `Saves/` afterwards.

`Saves/Crucible` is the exception to that move. The content audit trail and its
version history are written by `ContentAudit`, not by `World.Save`, so a plain
move carried them into the backup and left the live tree without them: the log
restarted from the first save after every backup, and the folder only reappeared
when something saved again. `Backup` holds `Saves-Pending/Crucible` in
`Temp/Crucible` while the rotation runs, copies it back to `Saves/Crucible` once
the promotion succeeds, and then deletes the held copy. The trail is therefore
continuous on disk *and* present in every backup.

A held copy that is still in `Temp/` at the start of the next backup means the
copy back threw, so `Backup` does not simply clear `Temp/`: `Preserve` moves it
to `<rootFolder>/Recovered/<label>-<utc>` first. Without that, the next run's
cleanup would delete the only copy of the trail at the moment it is needed for
recovery. The same helper keeps a `Saves-Pending` that could not be promoted when
the "Most Recent" slot was already occupied.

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

- **Move `Saves/` aside before rotating.** The rotation deletes the oldest
  folder, so rotating first meant a refused move still cost a backup — the
  failure on 2026-12-08 destroyed two of the three. Staging into
  `Saves-Pending` makes the expensive, failure-prone step a precondition of the
  cheap one instead.
- **Copy into the world backup, not a separate content rotation.** A parallel
  rotation would need its own timing, its own retention and its own pairing rule,
  and the pairing is the whole point: content is only meaningful next to the save
  it was live with.
- **Hold and restore `Saves/Crucible` rather than exclude it from the move.** It
  belongs in the backup — it is the record of what the content was — but it is not
  world state, so `World.Save` will not recreate it afterwards. Copying it aside,
  moving, and copying it back keeps it in both places; excluding it from the move
  would keep it in neither.
- **A failed restore is preserved, not cleaned up.** `Temp/` is scratch and is
  cleared on every run, but a held copy surviving into the next run is evidence
  that the copy back failed. It is moved to `Recovered/Crucible-<utc>` and
  announced on the console instead of being deleted with the rest of `Temp/`.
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
- **The staged order, observed at runtime on 2026-12-08.** The first run of the
  staged version (shard built 03:17:19) rotated at 03:17:34 and left three
  matching generations — "Most Recent" 03:17:34, "Second Backup" 03:14:44,
  "Third Backup" 03:12:39 — each with 22 entries and a `Crucible/` folder.
  `Saves-Pending` was gone, `Backups/Temp/` was empty and no `Oldest-*` folder
  survived, so the move, the hold, the copy back and the cleanup all completed.
  The live log kept its ten lines across the rotation instead of restarting.
- **An earlier generation of the hold/restore was observed too.** A rotation at
  02:54:09 on the pre-staging build also preserved the trail; that check is what
  found the move-before-rotate ordering and the `Temp/` name collision.
- **`Preserve` has run, but not for a genuine restore failure.** Two
  `Recovered/Crucible-<utc>` folders appeared on 2026-12-08, both left by the
  earlier shared-`try` bug that reported a failed cleanup as a failed restore;
  their contents matched the live log. A copy back that really fails has not been
  forced.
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

- **A directory lock can still fail the whole backup.** On 2026-12-08
  `Directory.Move` of `Saves/` threw `IOException: Access to the path '...\Saves'
  is denied` with VS Code and Windows Defender running over the repository. The
  rotation had already shifted `Most Recent` to `Second Backup`, so the set was
  left without a `Most Recent` until the next successful run — which self-heals,
  but that save had no backup of its own. Nothing inside `Saves/` was read-only
  and it is not a reparse point, so this is a transient handle rather than
  corruption. Three further attempts each shifted the rotation again, leaving a
  single folder, which is why the order changed. `MoveWithRetry` tries six times,
  300 ms apart, and a move that still fails now aborts before anything rotates:
  the exception reaches `RunBackup`, the backup is skipped, `Saves/` stays where
  it is and every earlier backup survives. A leftover `Saves-Pending` from a
  failed promotion is put back into "Most Recent" at the start of the next run.
- **Cleaning up the held copy is separate from restoring it.** `File.Copy` of one
  file inside the trail can fail on a transient handle, and deleting the held
  tree can fail on the same. Both retry now — `CopyFile` makes four attempts 150
  ms apart — and the delete has its own `try` and its own message. They used to
  share one `try`, so a held copy that could not be deleted was reported as
  "`Saves\Crucible` was not restored" while the live tree was already complete,
  and the leftover was then preserved a run later under `Recovered/`.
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
