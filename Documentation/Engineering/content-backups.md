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
| `Scripts/Misc/AutoSave.cs` | `Backup` rotates the folders, holds and restores the `HeldFolders` (`Saves/Crucible`, `Saves/Events`, `Saves/Wanda`), and calls `CopyContent`; `m_Backups` is the three-slot world history and `m_SingleBackup` the one-slot list `DailyBackups` and `FailedSaves` use; `RemoveStaleSlots` deletes a folder whose slot a change removed; `CopyContent` copies the two trees into the snapshot; `CopyDailyContent` and `PruneDailyContent` keep the dated definition folders in `DailyBackups/`; `CopyFolder` copies a named shard-root tree, `CopyTree` copies between two arbitrary paths |
| `Encyclopedia/` | The authored documents, one folder per kind: `creatures/`, `items/`, `quests/`, `events/` and `decorations/`. `CopyFolder` walks it recursively, so a new kind folder is backed up without a code change |
| `Data/` | The world documents those resolve against: `Regions.xml`, `TeleporterRegions.xml`, `objects.xml`, the tribe documents and the flat config tables |
| `Scripts/Misc/BackupRetention.cs` | `Prune`: the count limits on `Crashed` and `Recovered`, and the `BackupMaxMB` cap that removes only those two kinds and never a world snapshot |
| `Server/BackupStore.cs` | `Keep`, `Queue`, `RunPending`, `Kept`, `Restorable`: kept copies under `Backups/Kept`, the `Backups/restore-request.json` request and the swap at the next start |
| `Scripts/Misc/BackupCommands.cs` | `[KeepBackup`, `[RestoreSetup`, `[RestoreLater`, all at Administrator |
| `Scripts/Crucible/Frameworks/Kestrel/BackupApi.cs` | `/api/backups/list`, `/api/backups/keep` and `/api/backups/restore`, Owner only |

On 2026-12-20 `Encyclopedia/` is 48 files (about 183 KB) and `Data/` is 259
files (about 2.4 MB), so a snapshot is roughly 2.6 MB and three rotations hold
about 8 MB.

## How it works

`AutoSave.Save()` is the pipeline every save goes through:

1. `World.WaitForWriteCompletion()` — wait for any threaded save still flushing
2. `RunBackup("Backups")` → `Backup("Backups")`
3. `World.Save(true, new ThreadedSaveStrategy())`
4. on failure, `RunBackup("FailedSaves")` and a blocking save

It returns whether the last of those writes reached the disk. `AutoSave.TrySave()`
wraps it for the stop paths: it reports a failed or thrown save once and returns
`false`, and the console's `shutdown`/`restart` and `shutdown.request` stop only
on `true`, so a failed save keeps the shard up instead of closing over unsaved
state (see `shutdown-request.md`).

The wait belongs **before** the backup, not after it. `Backup` moves `Saves/`,
and a save that is still writing keeps handles open inside that tree, which is
exactly what produces `IOException: Access to the path '...\Saves' is denied`.

`Backup(folder)` runs in this order:

1. clear `<rootFolder>/Temp/`, preserving anything a previous run left behind
   (see below);
2. put a leftover `Saves-Pending` back into "Most Recent", or preserve it under
   `Recovered/` if that slot is occupied;
3. move `Saves/` into `Backups/Automatic/Saves-Pending` — **before** the
   rotation, so a refused move never costs an existing backup. When the
   container refuses, move its children into `Saves-Pending` one at a time and
   copy only a child that refuses as well, then carry on;
4. hold `Saves-Pending/Crucible`, `Saves-Pending/Events` and
   `Saves-Pending/Wanda` in `Temp/`, one sub-folder each (`HeldFolders`);
5. copy each held folder straight back to `Saves/`, so the live log, the event
   state and the Wanda placement state are restored before anything else in the
   run can fail;
6. rotate the three names in `m_Backups` — "Most Recent" → "Second Backup" →
   "Third Backup" → deleted. The oldest is renamed into `Temp/Oldest-<utc>`
   first, because `Temp/` is already holding the trail and cannot itself be the
   rename target;
7. move `Saves-Pending` into "Most Recent";
8. delete the held copy in `Temp/`;
9. copy `Encyclopedia/` and `Data/` into "Most Recent".

`World.Save` recreates the rest of `Saves/` afterwards.

`Saves/Crucible`, `Saves/Events` and `Saves/Wanda` are the exceptions to that
move. The content audit trail and its version history are written by
`ContentAudit`, the event state and its held prizes by `EventEngine`,
`EventCollectionState`, `EventAwards` and `EventRewardHolds`, the repeat payout
ledger by `EventRewardPayouts`, and the Wanda
placement state by `WandaPlacements` - none of them by `World.Save` - so a plain
move carried them into the backup and left the live tree without them. The
trail's log restarted after every backup and only reappeared when something
saved again. The event state did worse: `Saves/Events` was empty after the
15-minute save, so an unfinished run could not resume and a prize held for an
offline winner was lost on the next restart. Wanda lost its placement record on
the first save: the scene items stayed in the world, but the page showed the
scene as `Not placed.` and Remove could not find its items. `Backup` holds
`Saves-Pending/Crucible`, `Saves-Pending/Events` and `Saves-Pending/Wanda` in
`Temp/` while the rotation runs, copies each back once the promotion succeeds,
and then deletes the held copy. All three folders are therefore continuous on
disk *and* present in every backup. Only a *move* needs the hold: a folder that
was copied never left the live tree, so nothing is copied back over whatever
the shard appended while the copy ran. `HeldFolders` is the list, so a further
folder to keep is one line.

Both holds and both copies back run inside `ContentAudit.WithLock`, the lock
`ContentAudit.Record` appends under. Before that, a content save that landed
between the two copies wrote its line into the fresh `Saves/Crucible` and the
copy back overwrote it: the line was in neither the log nor the backup. The
critical section is two tree copies of a few megabytes, so a save waits
milliseconds instead of losing a line. The delete of the held copy now runs only
when the copy back succeeded: a failed restore leaves it in `Temp/`, and the next
backup moves it to `Recovered/` rather than deleting the only copy.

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

`FailedSaves` goes through the same `RunBackup` → `Backup` path, so it gets the
same content copy. A failed save therefore also preserves what was live at the
moment it failed. `DailyBackups` does not: it holds definitions only.

### The daily definition snapshots

Three world rotations cover three saves, which is minutes of history.
`Encyclopedia/` changes less often but is hand-written, so a bad document found
a week later has already rolled out of every world snapshot. `CopyDailyContent()`
runs from `Save()` when `AutoSave.BackupsEnabled` is `True` and writes
`DailyBackups/<yyyy-MM-dd>/` with `Encyclopedia/` and `Data/` inside it.

It holds no world. A world restore after a crash comes from `Backups/`, which is
used with the shard stopped anyway, so a second world history beside it was a
second copy of the same three worlds for no extra protection.

The date is today's local date:

- the first save of the day finds no folder and writes one;
- every later save that day finds the folder and returns at once;
- a day with many restarts still leaves one folder.

The copy is written into `<date>.partial` and renamed to `<date>` only after
`CopyFolder` has finished, the same rule as `Saves-Pending`: a folder that wears
the day's name must be complete, or the next save would skip an empty one. A
run that fails leaves the `.partial` behind, and the next save deletes it and
starts again.

`PruneDailyContent(root)` runs after the rename. It lists the folders in
`DailyBackups/`, keeps the names that parse as `yyyy-MM-dd`, sorts them
ordinally — the name already sorts by date — and deletes the oldest until
`AutoSave.ContentDaysKept` (30) remain. A name that is not a date is not ours
and is never touched. A folder that will not delete is one console line; the
window is a convenience, not a precondition for the save. At about 2.5 MB a
folder, thirty days cost about 75 MB.

### Retention: the count and the size cap

The three world slots are bounded, but they are not small. A snapshot is 63 to
73 MB here, so `Backups/Automatic` alone measured 219 MB on 2026-12-12. Two
folders beside them had no limit at all: `CrashGuard.Backup` wrote a 55 MB copy
under `Backups/Crashed/<stamp>/` on every crash, and `Preserve` wrote one under
`Backups/Recovered/<label>-<stamp>/` on every failed restore. Neither was ever
cleared. The whole tree that day was 570 MB (219 MB `Automatic`, 55 MB
`Crashed`, 79 MB `Recovered`, 214 MB `DailyBackups`) against a 67 MB live
world.

### Three layers of definition recovery

The copies overlap on purpose, and each answers a different question:

| Layer | Owner | Window | Restored by |
| --- | --- | --- | --- |
| One document's versions | `Saves/Crucible/history/<kind>/<id>/` | 25 versions | the editor's History button, which restores through its own save route |
| The world snapshots | `Backups/Automatic/Most Recent`, `Second`, `Third` | three saves | a manual copy with the shard stopped; each snapshot carries `Encyclopedia/` and `Data/` |
| The daily definitions | `DailyBackups/<yyyy-MM-dd>/` | `AutoSave.ContentDaysKept` (30) | a manual copy with the shard stopped; nothing in the panel reads it |

The ordering is the point. The History button is the ordinary rollback: it is audited,
it refuses a stale tab, and it is what a staff member uses first. A world snapshot
answers "the live file is wrong and the editor refuses the old version", at the cost of
a stop. The daily folder is the record of last resort, used when both the live tree and
the three snapshots are wrong too, and it is deliberately the only one with no route:
the recovery is a file copy, and the operator sees every step of it. Rejected: a restore
button for `DailyBackups`, which would put a 30-day-old document over the live one from
a page that cannot show its diff.

### One history, one fallback

Only `Backups` is a world history. `FailedSaves` (the copy kept when a save
fails) is a fallback: `m_SingleBackup` holds just `"Most Recent"`, so the next
failure replaces the copy instead of adding one.

Before 2026-12-12 a scheduled restart wrote the world twice, once as the old
`.bin` format and once in the current format, and rotated both sets: three kept
worlds beside three more copies of the same three worlds. `Save(bool
saveLegacyBackup)` and `AutoRestart.LegacySaveBackup` are gone. A restart now
writes the world once, and a restore after a crash uses `Backups/`, which needs
the shard stopped anyway.

Shrinking a slot list leaves old folders behind, because a rotation only looks
for the names it is given. `RemoveStaleSlots(root, slots)` runs after the
rotation and deletes any folder under `Automatic/` that is not a slot and not
`Saves-Pending`, printing one retention line for each. On 2026-12-12 it took
`DailyBackups/Automatic` from 214 MB to 73 MB on the first scheduled restart
after the change; that folder was then removed by hand, because `DailyBackups`
now holds dated definition folders.

`PruneBackups(rootFolder)` runs at the end of `Backup()`, so it runs for
`Backups` and `FailedSaves`. It applies two rules:

- **A count, always.** `Crashed/` keeps the newest
  `AutoSave.KeepCrashedCopies` (3), and `Recovered/` the newest
  `AutoSave.KeepRecoveredCopies` (3). `PruneOldest` orders them by folder write
  time, because the crash name (`M-d-yyyy-HH-mm-ss`) and the recovered name
  (`yyyyMMddTHHmmssZ`) do not sort by date as text.
- **A size, when over budget.** `AutoSave.BackupMaxMB` (1024) caps one backup
  folder, measured by summing file lengths under it. Over budget,
  `SacrificeOrder` removes the oldest crash copy, then the oldest recovered
  copy, and stops there: no world snapshot is on the list. When the copies are
  gone and the folder is still over, the shard prints one warning naming the
  size it reached and keeps every save.

The rule lives in `BackupRetention` (`Scripts/Misc/BackupRetention.cs`), not in
`AutoSave`. `Prune` takes the folder and the three limits as parameters, so a
test can run it on a scratch tree: touching `AutoSave` from a test would run its
static constructor, which starts the autosave timer and needs a running shard.
`BackupRetention` is `internal`, exposed to the tests by
`[assembly: InternalsVisibleTo("Server.Tests")]` in `Scripts/AssemblyInfo.cs`,
the same arrangement `Server/Crucible/Core/ContentAudit.cs` uses.
`Server.Tests/BackupRetentionTests.cs` holds two facts: a 1 MB cap over 3 MB of
snapshots removes both crash copies and both recovered copies and leaves all
three slots, and an 8 MB cap over 10 MB of files removes only the two crash
copies. As a check that the test can fail, `Second Backup` and `Third Backup`
were put back into `SacrificeOrder` for one run on 2026-12-12: it failed with
`the size cap removed the world snapshot 'Second Backup'`.

Every removal prints one line, `Backup retention: removed
Backups/Crashed/6-12-2026-20-19-59 (55.0 MB).` A run that reaches the budget
prints one line with the new size; a run that cannot prints a warning naming
the size it reached and says the newest snapshot is kept. The cap never fails a
save: each call catches and logs, and `Backup` returns its usual answer.

### How often a snapshot is taken

`Save()` used to run the rotation on every call, so the cost of a save was
proportional to the world: a 67 MB live world meant a 73 MB copy every fifteen
minutes, and a scheduled restart added a second full save and a second
rotation. Two keys now separate the two decisions:

| Key | Default | Effect |
| --- | --- | --- |
| `AutoSave.BackupsEnabled` | `True` | `False` skips `RunBackup("Backups")`; `World.Save` still runs |
| `AutoSave.BackupFrequency` | `0` | Smallest gap between snapshots; `0` keeps one per save |

`ShouldBackup()` compares `m_LastBackup`, which advances only when `RunBackup`
promoted a snapshot, so a failed backup tries again on the next save instead of
waiting out the interval. Both keys default to the behaviour before them.

What the keys do not change is the shape of the cost: a snapshot is still a
full copy, so the floor is the kept snapshots times the world. At 500 MB a
snapshot that is 1.5 GB for `Backups`. `BackupMaxMB` caps the ceiling;
`BackupFrequency` lowers the writes.
Going below the floor needs compression or a delta, and both change the restore
path, so neither belongs in this change.

A backup folder holds the *contents* of `Saves/`, not a `Saves/` subfolder: after
a rotation, `Most Recent/` contains `Accounts`, `Items`, `Mobiles` and the rest
directly. `Encyclopedia/` and `Data/` therefore sit beside them, and a restore is
one folder — copy its contents back into `Saves/`, and the two content trees back
to the shard root.

### Kept copies and the queued restore

A rotation deletes the snapshot somebody wanted, and a manual restore is a copy
with no undo. Two additions answer those separately.

**A kept copy.** `BackupStore.Keep(reason)` copies the live `Saves/` contents,
`Encyclopedia/` and `Data/` into
`Backups/Kept/kept-<reason>-<yyyyMMddTHHmmssZ>/`. It is outside every rotation, and
`BackupRetention` never sees it: its rules only look at `Crashed/`, `Recovered/`
and the three slots under `Automatic/`. The name carries the reason and the UTC
time, so the folder answers "why is this here" without a manifest. Three words
reach it: `[KeepBackup <reason>`, `POST /api/backups/keep`, and the panel it will
have when a page exists.

**A queued restore.** A restore cannot run while this process holds the world
open, so it is a file read at start:

| Step | Where |
| --- | --- |
| Write the request | `[RestoreLater <folder>` or `POST /api/backups/restore` |
| Read it | `BackupStore.RunPending()`, from `Core.Setup` |
| Keep the world in use | `Keep("before-restore")` — the undo |
| Replace `Saves/` | delete the folder, copy the chosen snapshot into it |
| Restore content | copy the snapshot's `Encyclopedia/` and `Data/` over the live ones |
| Remove the request | only after the copy succeeded |

The order is the point. `before-restore` is written first, so a restore always
has an undo, and a request that cannot keep the world does not run at all. A
failure after `Saves/` was cleared leaves the request in place, because the next
start is the only place a retry can happen. The same applies to a partial copy:
`ReplaceWorld` returns `false` when `CopyContents` missed a file, and
`RunPending` returns `false` when the `Encyclopedia/` or `Data/` copy missed a
file. In both cases the warning says the request is kept for the next start.
The world in use was already replaced, so the `before-restore` copy is the undo.

`Queue` stores the folder name as typed (a bare `kept-<reason>-<utc>`, or a
slot name), not the resolved path. The first version stored `Normalize`'s result
(`Kept/kept-...`), which `RunPending` could not resolve, so a queued kept copy
was refused at the next start. The automatic slots hid the bug because
`Automatic/<slot>` is accepted both ways.

The list is ordered by each folder's write time, newest first. The name starts
with the reason and ends with the stamp, so two reasons do not sort together by
time, which is why the order is read rather than derived from the name.

What a request may name is matched against the folders that exist:
`BackupStore.Normalize` accepts a kept folder name or one of
`Most Recent`, `Second Backup` and `Third Backup`, and `Resolve` checks that the
resolved path sits inside `Backups/`. A path with `..` or a drive letter cannot be
named, so a mistyped request refuses instead of picking a folder at random.

`BackupStore` lives in `Server`, not `Scripts`, because `Core.Setup` has to call
it before `World.Load()` and `Server` cannot reference `Scripts`. The commands
are in `Scripts/Misc/BackupCommands.cs` and the routes in
`Scripts/Crucible/Frameworks/Kestrel/BackupApi.cs`; both only call into it.

## Decisions

- **A kept copy is a copy, not a fourth rotation slot.** A fourth slot would be
  pruned on its own schedule; the whole point of a kept copy is that nothing
  deletes it. The cost is that `Backups/Kept/` grows for ever, so each copy is
  about the size of a snapshot (63 to 73 MB here) and keeping one is deliberate.
- **The restore runs at start, not from the request.** `Saves/` is open, the
  world is in memory and `World.Save` would write it straight back over a tree
  replaced underneath it. A start has no world loaded, no save pending and no
  player connected.
- **`before-restore` is kept before the replacement, not after.** After it, the
  world it was supposed to save is already gone.
- **A bad name refuses and the file stays.** Deleting it would lose the record of
  what somebody asked for; leaving it means the next start says the same thing
  once, which is the reminder that it was never applied.
- **The kept copy is made from the live trees, not from a snapshot.** A person
  keeps what is on disk now, which may be newer than the last automatic save. The
  copy is not atomic with the save; it is a copy of the files as they are.
- **Store the typed name, not the resolved path.** `RunPending` resolves the
  stored name again, and `Normalize` accepts only the bare kept folder name or
  `Automatic/<slot>`. Storing the resolved `Kept/<name>` path made every queued
  kept-copy restore refuse at the next start.
- **A partial restore keeps the request.** Returning success after a missed
  file deleted the only record that the restore was incomplete. Rejected:
  deleting the request because most files were copied; a partial world is not a
  restore.

- **Move `Saves/` aside before rotating.** The rotation deletes the oldest
  folder, so rotating first meant a refused move still cost a backup — the
  failure on 2026-12-08 destroyed two of the three. Staging into
  `Saves-Pending` makes the expensive, failure-prone step a precondition of the
  cheap one instead.
- **A refused move is reported in one line, not through
  `ExceptionLogging`.** The fallback handles it, so the console gets
  `WARNING: Saves could not be moved aside (...); moving its contents instead.`
  and nothing else. `ExceptionLogging.LogException` always prints a red
  `Caught Exception:` block, which reads as a failed backup to anyone watching;
  on 2026-12-08 that block appeared on every save while the backup itself
  succeeded. The exception is not swallowed: a refusal that the fallback cannot
  survive rethrows into `RunBackup`, which reports it with the full trace.
- **A refused move falls back to moving the children.** On this machine the
  container is refused while everything inside it is free: `Directory.Move` of
  `Saves/` fails in 1 ms with no process holding it, and all 20 children rename
  one at a time. Moving the children costs milliseconds and leaves the same
  `Saves-Pending` snapshot, so the rotation, the promotion and the retention are
  untouched, and only a child that refuses as well is copied. The four loose
  files need `File.Move`, so they go through `MoveFileWithRetry`.
- **Promotion retries, then copies.** The promotion is a rename too, and a
  folder that was filled seconds earlier can be held: at 17:19 the per-child
  move filled `Saves-Pending`, then the rename into "Most Recent" was denied
  and the save lost its backup altogether. `MoveOrCopyTree` gives the rename
  twenty attempts (six seconds) and then copies the tree into the slot and
  deletes the source, so a snapshot that was written is always promoted. The
  copy costs 63 MB, but only when the rename keeps failing.
- **Rejected: copying the whole tree on a refusal.** That was the first version:
  it took the snapshot, but it read and wrote 63 MB on every save for a refusal
  that affects only the container's own name. The copy stays in the code for a
  child that refuses, not for the tree.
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
  The cleanup at the end of the same run is skipped when the restore threw, so
  the copy survives to be preserved instead of being deleted moments after the
  warning that says it is needed.
- **One lock, shared with the audit log.** The hold and the copy back are the only
  moment the live trail is removed and rewritten, so they run under
  `ContentAudit.WithLock`, the same object `Record` appends under. Rejected:
  holding the lock for the whole rotation, which would block content saves for the
  duration of three folder renames and a 63 MB copy when only two small tree
  copies are the risk.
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
- **Four weeks, not more.** `Encyclopedia/` is 61 KB and `Data/` is 2.4 MB, so a
  weekly folder is about 2.5 MB and four of them are 10 MB — small beside a
  66 MB world snapshot. Keeping every week would grow for ever for content that
  changes a few times a week, and a monthly copy only would let a mistake sit
  for four weeks before anyone could see it. Rejected as well: pruning at
  startup (a shard that runs for a month would never prune) and pruning by file
  age (a new week's folder is the newest file, so the rule would delete the
  wrong end).
- **The folder is named for the Sunday, not the save.** A save-driven name would
  let a busy week write five folders and an idle week none, and comparing weeks
  would need a date parser on the name anyway. The anchor is the same moment for
  every save in the week, so the name is the week.
- **Staging folder, rename last.** A half-written folder that already wears the
  week's name is worse than no folder: every later save in that week skips it.
  Rejected: copying straight into the dated folder.
- **Definitions get their own daily scale.** A world snapshot lasts three
  saves, which is minutes; a hand-written definition needs a week or a month,
  and it is small (2.5 MB). `DailyBackups` is that scale, and it does not carry
  a world: the world has its own three copies, and a restore needs the shard
  stopped either way.
- **A fallback keeps one copy, not three.** The value of a failed-save copy is
  the most recent one: nobody restores a failed save from three failures ago.
  Rotating it made every failure add a full world copy, which is the
  duplication the cap could otherwise only hide.
- **The old single-file world format is gone from the save path.** It wrote the
  same world twice per scheduled restart, for a format the shard no longer
  reads as its primary save. Rejected: keeping it as a third copy - that is the
  duplication this page exists to prevent.
- **A size cap on top of the rotation, not a fourth rotation.** The rotation
  already answers "how many saves do I keep"; it does not answer "how much disk
  may this use". A demo shard with an hourly restart makes the second question
  the one that matters, and a count alone cannot answer it because a snapshot
  grows with the world.
- **Count the copies, cap the folder.** A crash copy and a failed-restore copy
  are useful for a day and worthless after a week, so their count is the rule
  that always applies. The size budget then covers the case the count cannot:
  a world that grows past what the demo host can spare.
- **The copy is scheduled, not implied by the save.** Durability and history
  are different needs: a crash wants the last fifteen minutes on disk, a
  restore wants a few points an hour apart. Binding them meant the history cost
  the same as the durability, so a world that doubled doubled both.
  `BackupFrequency` lets the save stay frequent and the copies stay rare.
- **`BackupsEnabled=False` still saves.** The rejected alternative was
  `AutoSave.Enabled=False`, which stops the world write and loses everything
  since the last save. A demo needs the write and not the copy.
- **Defaults keep the old behaviour.** `True` and `0` take a snapshot on every
  save, so an existing shard changes nothing until an operator sets a value.
  Changing the default rate here would silently shorten the history on every
  installed shard.
- **A failed backup does not consume the interval.** `RunBackup` returns
  whether a snapshot was promoted, and only then does `m_LastBackup` move. A
  refused move (the 2026-12-08 failure) therefore retries on the next save
  instead of leaving the shard without history for the next interval.
- **The cap is per root folder, not per disk.** `BackupMaxMB` is measured and
  enforced once per root, so `Backups` and `FailedSaves` are measured on their
  own. `DailyBackups` is not measured by it at all: it holds definitions and is
  capped by `ContentDaysKept`. A single budget across all three
  would need the sizes of trees that the current save does not touch, and a
  root's budget is the one an operator can reason about. The consequence is
  printed in the user page: the disk can hold about twice the value.
- **The cap may not touch a world snapshot.** A cap that can delete the second
  and third saves turns one wrong number in a config file into a lost history,
  which is the opposite of what a backup guard is for. The cap therefore
  removes only the two copy folders, and a budget it cannot reach is a warning,
  not a deletion.
- **No snapshot is removed for the budget.** The first version protected only
  `Most Recent` and removed `Third` then `Second`; a 2 MB test on 2026-12-12 did
  exactly that and left one generation. That is not a size guard, it is a
  shorter history, and it must not be reachable from a config value.
- **Delete on the spot, not at startup.** A shard that runs for a month would
  never prune at startup, which is the same reason `PruneDailyContent` runs
  on the save that writes a folder.
- **Rejected: differencing snapshots.** A delta would cut 73 MB to a few MB,
  but it needs a base copy, a chain that can be broken by one missing file, and
  a restore path that understands the chain. The rotation and a budget are far
  less machinery for a demo host.
- **`Encyclopedia/` is no longer ignored by Git.** `*.json` hid every authored
  document, so a bad save of `ubersquirrel.json` had no diff and no revert. The
  rule `!/Encyclopedia/**` puts them under source control; `Spawns/` stays
  ignored because the shard writes that file on every save and it is 11 MB.
  The weekly window and Git therefore cover different failures: Git shows what
  changed, the window restores what was.

## Verification status

- **The whole `Server.Tests` suite passed after the move, 2026-12-12.**
  `dotnet test Server.Tests/Server.Tests.csproj` reported `Passed! - Failed: 0,
  Passed: 71, Skipped: 0, Total: 71` in 1 s, with the shard still running. That
  run covers the two `BackupRetentionTests` facts and every other fact in the
  assembly, so the new `Scripts/AssemblyInfo.cs` and the code moved out of
  `AutoSave` broke nothing else. The test build writes to `Scripts/bin` and
  `Server.Tests/bin`, not to the root, so it does not lock `NexusUO.exe`.
- **The count rule ran on a real save, 2026-12-12.** `Backups/Recovered` held
  five folders from the shared-`try` bug of 2026-12-08. The rebuilt shard was
  stopped with `shutdown.request`, so the stop's `AutoSave.Save()` ran
  `Backup()` and then `PruneBackups("Backups")`. The console printed
  `Backup retention: removed Backups\Recovered\Crucible-20261208T080332Z
  (4.4 MB).` and the same line for `...T080356Z`; the three newest folders were
  kept and `Backups` went from 350 MB to 341 MB. No line appeared for
  `Crashed/`, which held one folder against a limit of three.
- **Superseded: the size rule below removed snapshots.** The cap no longer
  removes a world snapshot, by decision on 2026-12-12.
- **The size rule ran too, and it took real snapshots with it.** To reach the
  branch without inventing a 1 GB folder, `AutoSave.BackupMaxMB` was set to `2`
  for one run. The cap applies to **each root folder the save touches**, not
  only to the folder under test, so the stop's save pruned `Backups` itself:
  it removed the crash copy (54.2 MB), the three recovered folders (69.4 MB),
  `Third Backup` (68.1 MB) and `Second Backup` (72.1 MB), kept
  `Automatic/Most Recent` (74.1 MB), and printed
  `WARNING: backup retention (Backups) can only reach 74.1 MB of 2 MB; the
  newest world snapshot is kept.` The setting was restored to `1024` and two
  saves were run, so the three slots are whole again (222 MB). `DailyBackups`
  was not touched by that run: it is written only when a restart saves with
  `LegacySaveBackup` enabled, so its root was not part of the stop's save.
  What this proves: the sacrifice order, the size measurement, the message, the
  warning when the budget cannot be met, and that `Most Recent` survives. What
  it also proves: a small `BackupMaxMB` trims the world rotation to one save,
  so the value is an operator decision, not a default to leave low.
- **Superseded by the daily definition snapshots: the fallback test below.** It
  recorded the one-slot `DailyBackups` world copy, which no longer exists.
- **A 2 MB cap removed no snapshot, 2026-12-12.** This is the setting that,
  one build earlier, deleted `Third Backup` and `Second Backup`. With the built
  change running and the shard restarted, one stop save over 219 MB of snapshots
  printed `WARNING: backup retention (Backups) is 216.7 MB and cannot reach 2
  MB; only crash and failed-restore copies are removed, so the world snapshots
  stay.` and deleted nothing: `Most Recent`, `Second Backup` and `Third Backup`
  were all present afterwards and the save took 0.40 s. The key was set back to
  `1024`. **Not seen:** the size rule removing a crash or recovered copy under
  the new order, because neither folder exists on this shard any more; the
  count rule that removes them was seen on 2026-12-12.
- **The daily definition snapshot, seen on 2026-12-12.** With the built change
  running and the shard restarted, one `shutdown.request` save produced
  `DailyBackups/2026-12-12/Encyclopedia/` and `DailyBackups/2026-12-12/Data/`,
  2.5 MB together, and no world copy: `Backups/Automatic` kept its three folders
  at 219 MB and no `Backups/Content` folder was written. The boot dump printed
  `AutoSave.ContentDaysKept=30`, so the key resolved. The stale world folder
  `DailyBackups/Automatic` and the weekly `Backups/Content/2026-12-06` were
  deleted by hand, because both came from code that no longer runs. **Not
  seen:** the day rollover writing a second folder, and the prune at
  thirty-one folders; both are read from the code.
- **One fallback slot, seen on a scheduled restart, 2026-12-12 at 14:32.**
  `AutoRestart.Enabled` was set to `True`, `LegacySaveBackup` to `True`, and the
  restart time two minutes ahead. The shard saved with the legacy strategy,
  ran `Backup("DailyBackups", m_SingleBackup)`, and printed
  `Backup retention: removed DailyBackups/Automatic\Second Backup (70.3 MB).`
  and the same line for `Third Backup`, then restarted itself: `Exiting...done`,
  a second boot, and `KestrelHost: Listening on https://0.0.0.0:5001`.
  `DailyBackups` went from 214 MB to 73 MB and holds one `Most Recent`;
  `Backups/Automatic` kept its three folders at 222 MB. Both keys were then set
  back to `Enabled=False` and `LegacySaveBackup=False`.
- **`BackupsEnabled=False` ran on a real save, 2026-12-12.** The key was set
  to `False`, the shard restarted, and `shutdown.request` ran its stop save. The
  console printed `World: Saving...` and `Save finished in 0.24 seconds.`,
  `Saves/Mobiles/Mobiles.bin` took the moment of the save, and the three folders
  under `Backups/Automatic` kept their earlier times, so the world was written
  and nothing was copied. The key was then set back to `True`.
- **`BackupFrequency=01:00:00` let the first save through.** With the interval
  set to an hour, the restart's stop save promoted a new `Most Recent` and
  rolled the set (14:23:01, 14:21:57, 14:19:25), which is the "due" branch of
  `ShouldBackup` after a restart. **Not seen:** the skip branch, that is a
  second save inside the hour writing no snapshot, because one process could not
  produce two saves in a short window here. The key is back at `0`.
- **Not seen:** `PruneBackups("FailedSaves")`, because a save that succeeds
  never runs `Backup("FailedSaves")`; the scratch tree built to test it was
  therefore never pruned and has been deleted. Also not seen: a folder that
  refuses deletion, and a `Content/` folder removed by the size rule.
- **Built:** `dotnet build NexusUO.sln -o %LOCALAPPDATA%/Temp/nexusuo-build-retention`
  while the shard ran: 0 errors, the one `NETSDK1194` output warning. Then
  `dotnet build NexusUO.sln --no-incremental -v q` with the shard stopped:
  0 warnings, 0 errors into the repository root, and the shard started on it,
  so the retention code is in the running binary.

- **`Saves/Events` held like `Saves/Crucible`, seen on 2026-12-12 at 21:30.** The
  shard wrote `Saves/Events/awards.json` and `state.json` by running an event and
  stopping it, then a `shutdown.request` stopped it through `AutoSave.Save` and
  so through `Backup`. After that save both files were still in `Saves/Events/`,
  the same two were in `Backups/Automatic/Most Recent/Events/`, and
  `Backups/Temp` was empty, which is the held copy put back and then deleted.
  The next boot printed `[Events] held prizes: 1 event(s), 1 run(s) restored`.
  Not seen: the refused-move path with `Events` in it (the container move
  succeeded every time), a failed hold or copy back for `Events`, and the
  `Preserve` of a leftover `Temp/Events` into `Recovered/`.
- **`Saves/Wanda` held like `Saves/Crucible`, seen on 2026-12-17.** The owner
  reported `jaildeco` still in the world but shown as `Not placed.` after a
  restart. `Saves/Wanda/placements.json` was absent from `Saves/` and from the
  three automatic backups because `HeldFolders` did not name `Wanda`. After
  adding it, the rebuilt shard recreated the placement record, a
  `shutdown.request` save kept `Saves/Wanda/placements.json` live and in
  `Backups/Automatic/Most Recent/Wanda/`, and `Backups/Temp` was empty. The next
  boot kept the file. Not seen: the refused-move path with `Wanda` in it, a
  failed hold or copy back for `Wanda`, and the `Preserve` of a leftover
  `Temp/Wanda` into `Recovered/`.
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
- **Superseded: the copy was seen on 2026-12-08** (the run below records
  `Encyclopedia/` and `Data/` in "Most Recent"). At this earlier point all three
  rotations were identical (200,147 items, 62,319 mobiles) and none of them held
  `Encyclopedia/` or `Data/`, so the running shard still predated the change.
  Still not seen: that `DailyBackups` and `FailedSaves` receive them, or that a file
  locked elsewhere is reported rather than aborting the save. The first check is
  one autosave after a rebuild of the running shard: both folders should appear
  beside `Accounts` and `Items` in "Most Recent", and after two more saves they
  should have moved to "Second Backup".

- **The copy fallback ran, and the snapshot held.** On 2026-12-08 the rebuilt
  shard (started 13:21 after `shutdown` and a rebuild) took the copy path on its
  first save: the console printed `WARNING: Saves could not be moved aside
  (Access to the path '...\Saves' is denied.); copying it into the backup
  instead.`, then `World: Saving...` and `Save finished in 0.26 seconds`. That
  run also printed the red `Caught Exception:` trace through
  `ExceptionLogging`, which is what the one-line reporting above replaced. The
  quieter form was seen at runtime on 2026-12-08: one warning line, no trace.
  `Backups/Automatic/Most Recent` was written at 13:21 with `Accounts`,
  `Items`, `Mobiles`, `Misc`, `Crucible` and the rest directly inside it, plus
  `Encyclopedia/` and `Data/`, while `Saves/` stayed live; "Second Backup" and
  "Third Backup" carried the 12:22 and 12:07 snapshots, so the rotation shifted.
  The copy is 63 MB per snapshot (`Most Recent` 63 MB, `Backups/` 315 MB). Not
  seen: the cleanup of a half-written copy.
- **A save on the ARM64 host, and what the printed time leaves out.** 2026-12-11 on
  a Raspberry Pi 5 (16 GB): `World: Saving...`, `totalItemCount: 133587
  original: 133587`, then `Save finished in 0.27 seconds`. The `[Core]` minute that
  held it read `5967 passes in 60.0 s (99.4/s); work median 0.05 ms, p95 0.75 ms,
  worst 341.88 ms; cpu 3.89%`, against 100.0/s and `cpu 2.15` to `2.43%` in the ten
  idle minutes around it. So the pass stalled 341.88 ms while the save reported
  0.27 s. The printed figure covers the write; the pass that holds it also counts
  the world and moves the rotation. Read it as a floor, not as what a player feels.
- **The refusal came and went, then came back.** The machine restarted at 16:16
  and the shard was stopped at 16:24: with nothing running, the rename of
  `Saves/` succeeded in 0 ms — the call that had been refused for hours before
  the restart. The automatic save at 16:39:07 then moved the tree with no
  warning: `Saves/` was recreated at 16:38:58, `Most Recent` kept the 12:22
  creation time of the folder it was, the rotation shifted (16:21 / 13:56 /
  13:50) and no `Temp/` or `Saves-Pending` leftover remained. Every other save
  that day copied: 16:21:47 and 16:45:30, typed by hand seconds after a start,
  and 17:00:23 and 17:06:40, later saves of the same runs. Each rebuilt
  `Most Recent` with a new creation time, left `Saves/` at its old creation
  time and showed no `Temp` hold. Rename probes were denied in 1 ms at 17:01
  with the shard running, and again after it was stopped, with nothing on 5000
  or 2593 and no `NexusUO.exe` in the process list. So the holder is outside
  the shard and outlives its shutdown, and the single success at 16:24 shows
  it comes and goes without the code changing.
- **2026-12-18, scratch-world restore harness:** a temporary xUnit test ran
  against a temp base directory, with `Core.BaseDirectory` redirected. Two tests
  passed. The first queued a kept folder, ran `RunPending()`, and checked that
  `Saves/`, `Encyclopedia/` and `Data/` held the snapshot's files, the old world
  was under `Backups/Kept/kept-before-restore-<utc>/`, and the request was gone.
  It also found that `Queue` stored `Kept/kept-test` instead of the bare name,
  so kept-folder restores always refused; the stored name was fixed. The second
  held a source file open and checked that `RunPending()` returned `false` and
  left the request in place. **Not verified:** the live shard's `[RestoreLater`
  or HTTP routes; a restore of this shard's real `Saves/`; a content-only copy
  miss separately; and the directory-handle refusal during a restore copy. The
  live `[KeepBackup` was seen on 2026-12-19 (next block).
- **2026-12-19, live `[KeepBackup Testing`:** `Logs/Commands/Saturday, December
  19, 2026.log` records `Owner ... used command 'KeepBackup Testing'` at 9:00:43
  PM (21:00:43Z). `Backups/Kept/kept-testing-20261219T210043Z/` exists (75 MB)
  and holds the live `Saves/` contents (`Accounts`, `Items`, `Mobiles`,
  `Crucible`, `Events`, `Wanda` and the rest) plus `Encyclopedia/` and `Data/`.
  `Events/` has `awards.json`, `collections.json`, `reward-holds.json` and
  `state.json`; `Crucible/` has `content-audit.jsonl`, `history`, `maps`,
  `panel-audit.jsonl` and `web-sessions.json`. **Not verified:** a queued
  restore of this folder, `[RestoreLater`, the HTTP routes and a restore of the
  live `Saves/`.
- **2026-12-18, `Saves/Events/reward-paid.json` backup check (code read
  only):** `BackupStore.Keep` calls `CopyContents(Saves, ...)`,
  `BackupStore.ReplaceWorld` clears `Saves/` and calls `CopyContents(source,
  Saves)`, and `AutoSave.Backup` holds the whole `Saves/Events` folder from
  `HeldFolders` and copies the tree back. There is no fixed file list for event
  files, so the new repeat payout ledger is included in kept copies, automatic
  snapshots and restores without a code change. **Not run:** a live save or
  restore with `reward-paid.json` present.

- **2026-12-19, queued restore hardening (built and unit-tested in the
  2026-12-19 check at the end; not seen live):** `BackupStore.ReplaceWorld` now copies the snapshot
  into `Saves-Restore-<utc>` first, swaps that with `Saves/` (rename with six
  retries, a copy fallback, and a rollback when the copy is incomplete), and
  keeps the old tree as `Saves-Replaced-<utc>` only until the swap succeeds.
  `CopyWorldContents` keeps the snapshot's `Encyclopedia/` and `Data/` out of
  `Saves/`; they are copied to the shard root separately. `CopyFile` retries
  four times 150 ms apart. New `BackupStoreTests` cover a queued kept restore
  with undo kept and no stray `Saves/Encyclopedia`, the bare kept name in the
  request, refusal of an unknown name, and a source with no world folder
  leaving `Saves/` and the request alone. `BackupApi` writes `PanelAudit` rows
  for keep and restore, and `ConfigApi` writes them for config save (code read
  only; no keep/restore/config row was seen live).

## Known gaps and next step

- **The handle behind the refused move is still unexplained.** On 2026-12-08
  `Directory.Move` of `Saves/` threw `IOException: Access to the path '...\Saves'
  is denied` on every fifteen-minute save. The folder is not a reparse point, the
  account holds `DELETE` on it, and its children are free, so the refusal is a
  reference to the directory object rather than a permission on it.
- **Ruled out, all with the shard stopped** (2026-12-08):
  - **The shard.** No `NexusUO.exe` was running and nothing was listening on 5000
    or 2593, and the rename still failed, so no code in the shard process holds
    it.
  - **A locked file inside the tree.** All 20 entries directly inside `Saves/`
    — 16 folders and 4 loose files — rename and rename back one at a time; the
    refusal is on the container only.
  - **An enumerable process handle.** An elevated walk of the system handle table
    (`SeDebugPrivilege`, 4,811 handle names resolved) found none named `Saves` or
    `Crucible`. 9,591 handles stayed unreadable even elevated, which is where a
    kernel-mode holder hides.
  - **Permissions.** The ACL matches `Spawns/`, `Documentation/` and `Backups/`,
    and opening the directory with `DELETE` access succeeds.
  - **The name, the contents or the working directory.** A `robocopy` copy of the
    same tree (`Saves2/`) renames without complaint while the original keeps
    refusing, and a parked process whose current directory was `Spawns/` did not
    block renaming `Spawns/`.
  - **OneDrive.** The shard sits under `OneDrive\Desktop\nexusuo-dev - Copy`, but
    OneDrive is not running on this machine, so no cloud filter is attached to the
    path and the directory is an ordinary local one. This was the first suspect
    before it was checked; it is out.
  - **The web console.** Kestrel runs inside `NexusUO.exe` on port 5000 and takes
    its pages and CSS from `Server/Crucible/Pages`; the only path it touches under
    `Saves/` is `Saves/Crucible/content-audit.jsonl`, opened and closed inside one
    call under `ContentAudit.Sync`. There is no `FileSystemWatcher` anywhere in
    the tree, no endpoint that streams a file out of `Saves/`, and a browser tab
    holds no handle on the server's disk in any case. The
    `ERROR_SHARING_VIOLATION` that `Saves/Crucible` answered earlier is gone as
    well — it renames fine now — so it was a transient reader, not the blocker.
- **The per-child move ran, and the promotion failed.** The 17:19 save on
  2026-12-08 printed `WARNING: Saves could not be moved aside (...); moving its
  contents instead.`, moved all 20 children into `Saves-Pending` with no
  per-child warning, and then threw `IOException: Access to the path
  '...\Backups\Automatic\Saves-Pending' is denied` from the promotion rename.
  `RunBackup` printed `WARNING: Automatic backup FAILED to Backups` with the
  red trace, the world still saved in 0.26 s, and the set was left with
  `Saves-Pending` (20 entries), no "Most Recent", "Second Backup" 17:06:40,
  "Third Backup" 17:00:23 and `Backups/Temp/Crucible` still held.
- **A directory rename is refused at random, even on a new folder.** Probes
  after that save: `Saves` renamed and the rename back was denied a moment
  later (put back at once, 20 entries), `Saves-Pending` was denied outright,
  and a fresh folder holding one file renamed both ways. The refusal is short
  and comes and goes, which is why promotion now retries for six seconds
  before it copies.
- **The 17:47 save on the fixed build completed.** The build at 17:30 gave 0
  warnings and 0 errors. Then `save` printed one warning only:
  `WARNING: Saves-Pending could not be renamed to Most Recent (...); copying it
  instead.` That was the leftover snapshot from 17:19 going back into the set
  through the new fallback. `Saves` then moved as one folder with no per-child
  warning, and the promotion of the new snapshot was a rename with no warning.
  Result: "Most Recent" 22 entries (20 plus `Encyclopedia/` and `Data/`) with
  the 16:38:58 creation time of the moved `Saves`, "Second Backup" 20 entries
  (the copied snapshot), "Third Backup" 22, `Saves` recreated at 17:47:13 with
  20 entries, `Temp/` empty and no `Saves-Pending` left. So the refusal came
  and went inside a single run.
- **The per-child rollback and copy refusal now have unit tests (2026-12-19,
  built and tested in the check at the end).** The child loop and rollback moved
  to `SaveTreeMover.MoveChildren` (Scripts/Misc/SaveTreeMover.cs) so a test can
  force them without starting the save timer. `SaveTreeMoverTests` force a
  refused child (copied, live copy stays) and an abort (moved children put
  back). A refusal inside a real save has still not printed the warning.
- **What is left is not in the process table.** The refusal is a kernel-mode
  reference to the directory object, from software that protects its own
  handles: a scanner's filter driver is the one suspect still standing. User
  mode cannot name it, and the probe with the shard stopped shows it is not
  the shard either: the holder outlived the shutdown. The per-child move —
  move what renames, copy only the child that refuses — is therefore the fix
  that does not depend on finding it, because it never asks for the whole
  folder at once. The 17:47 save proved that: the whole folder moved that time
  and the same build had refused it at 17:19. Next step is to name the holder,
  not to change the backup code again.
- **A copied backup is a copy, not a move.** The live `Saves/` stays in place
  for the whole run, so the world save overwrites it as usual instead of writing
  into a folder the shard has to recreate. Nothing prunes a file the live tree no
  longer has, but the move did not either: `World.Save` writes the same files
  either way.
- **Cleaning up the held copy is separate from restoring it.** `File.Copy` of one
  file inside the trail can fail on a transient handle, and deleting the held
  tree can fail on the same. Both retry now — `CopyFile` makes four attempts 150
  ms apart — and the delete has its own `try` and its own message. They used to
  share one `try`, so a held copy that could not be deleted was reported as
  "`Saves\Crucible` was not restored" while the live tree was already complete,
  and the leftover was then preserved a run later under `Recovered/`.
- **A lost audit line during a backup is closed (2026-12-10).** `Backup` copied
  the trail out, moved `Saves/`, then copied it back; a save in between was
  overwritten and reached neither place. `HoldAndRestoreTrail` now holds the lock
  for both copies. Built only: `dotnet build NexusUO.sln` gave 0 warnings and 0
  errors, and no save has been timed against the new critical section. The lock
  is per process, so two shards sharing one `Saves/` remain unprotected.
- **Cost is a full copy per save.** Fine at 2.5 MB; if `Data/` or the definition
  set grows into hundreds of megabytes, the copy becomes the slowest part of the
  save pipeline and would want either a hard-link copy or a delta against the
  previous snapshot.
- **Content has no retention of its own.** It is bound to the world rotation, so
  a definition deleted an hour ago is gone as soon as three saves have passed.
  That is the intended coupling; anything longer wants a separate archive, not a
  longer rotation.
- ~~No restore path.~~ **Closed 2026-12-14:** the restore is queued with
  `[RestoreLater` or `POST /api/backups/restore` and runs at the next start, after
  the world in use is kept as `kept-before-restore-<utc>`. What is still missing
  is a page for it and a browser check.
- **The queued restore is still unverified on the live shard.** `[KeepBackup
  Testing` ran here on 2026-12-19 and made
  `Backups/Kept/kept-testing-20261219T210043Z/`, but `[RestoreLater`, the HTTP
  backup routes and a restore of this shard's live `Saves/` are still unrun.
  A successful restore has run only on a scratch tree: on 2026-12-18 the
  harness restored a kept folder under a temp base directory and checked the
  world, content and `before-restore` copy. It has not replaced this shard's
  live `Saves/`. The refusal path was seen here on 2026-12-14. There is still
  no restore page and no browser check.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
