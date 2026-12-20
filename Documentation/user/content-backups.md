# Content backups

**Who this is for:** operators who need to know what the automatic backups contain, put a
definition, region or save back after a mistake, and understand the warnings a save can
print.

## What a backup is

Every save writes one snapshot, and each snapshot holds three things:

| Part | What it is |
| --- | --- |
| `Accounts/`, `Items/`, `Mobiles/` and the rest | the live world, that is, the contents of `Saves/` |
| `Encyclopedia/` | the authored definitions, quests and events |
| `Data/` | the region data, tribes and world tables those documents resolve against |

Content is copied into the world snapshot rather than rotated separately, so the three
rolling world backups always have three matching content snapshots. A snapshot restores a
world together with the content it was built from, not a world described by whatever
content happens to be on disk today.

`Saves/Events/` travels with `Saves/`, so the event state, held prizes, collection
counts, reward holds and repeat payout records are in every snapshot and come back
with a restore.

`Config/` is deliberately not included: configuration is an operator action and lives in
source control.

`Spawns/all_spawns.json` is **not** included either. The spawn database sits at the shard
root, outside `Saves/`, so no automatic backup covers it. Copy it by hand before
`[MigrateSpawns` or `[BuildWorld`, which both overwrite it.

## Where the backups are

Next to the shard executable:

| Path | Contents |
| --- | --- |
| `Backups/Automatic/Most Recent/` | the newest save |
| `Backups/Automatic/Second Backup/` | the one before it |
| `Backups/Automatic/Third Backup/` | the oldest kept |
| `Backups/Temp/` | scratch space used during a backup |
| `Backups/Recovered/<name>-<utc>/` | a copy kept because part of a backup or restore failed |
| `DailyBackups/<yyyy-MM-dd>/` | `Encyclopedia/` and `Data/` as they stood that day: one folder per day, thirty kept |
| `FailedSaves/Automatic/Most Recent/` | one copy of the save that failed, replaced on the next failure |

`Most Recent/` holds the **contents** of `Saves/`, not a `Saves` subfolder: after a
rotation it contains `Accounts`, `Items`, `Mobiles` and so on directly, with
`Encyclopedia/` and `Data/` beside them.

`Backups` keeps three worlds and no more. `FailedSaves` keeps one copy, replaced on the
next failure, because a fallback is not a history. `DailyBackups` keeps definitions, not
worlds; the next section covers it.

The daily copies below cover the longer gap.

## Daily definition copies

The three world backups cover minutes. The authored documents change more slowly, so
`DailyBackups` keeps them at a daily scale:

- the first save of the day writes `DailyBackups/<today>/` with `Encyclopedia/` and
  `Data/` inside it;
- every later save that day does nothing, so a day with fifty restarts still leaves one
  folder;
- thirty folders are kept. When day thirty-one begins, the oldest folder is deleted
  first, so the window always holds the last thirty days.

It holds no world. A world restore comes from `Backups/Automatic`, which you use with the
shard stopped. Before this change a scheduled restart also wrote a second world copy
there, and three kept worlds sat beside three copies of the same worlds.

The folder is named for the day, for example `DailyBackups/2026-12-12/`. To put a
document back, stop the shard, copy the file from that folder into the live
`Encyclopedia/`, and start the shard again. To keep a different number of days, set
`AutoSave.ContentDaysKept` in `Config/AutoSave.cfg`.

`Encyclopedia/` is also under Git now: a document there is no longer ignored, so
`git status` lists a change you made, `git diff` shows it and `git checkout` reverts it.
The two cover different mistakes — Git tells you what changed, the daily folder gives
back what was there.

## Keeping the folder small

Three world saves are kept. Each one is large: on the development shard a
snapshot is 63 to 73 MB, so `Backups/Automatic` alone is over 200 MB. Two other
folders used to grow without any limit:

- `Backups/Crashed/` gets a copy on every crash, about 55 MB each;
- `Backups/Recovered/` gets a copy when a backup or restore fails.

The shard now removes the oldest of those on every save. It keeps the newest
three of each, and it also caps the whole folder at 1024 MB. When the folder is
over the cap, it removes old crash copies and failed-restore copies. **A world
save is never removed**, however low you set the cap: if the copies are gone and
the folder is still over, the shard prints a warning and keeps the three saves.

Each removal prints one line, for example:

```
Backup retention: removed Backups/Recovered/Crucible-20261208T080332Z (1.2 MB).
```

Change the limits in `Config/AutoSave.cfg` and restart the shard:

| Key | Default | What it does |
| --- | --- | --- |
| `BackupMaxMB` | `1024` | Largest one backup folder may grow, in megabytes. It removes only crash and failed-restore copies. `0` turns the cap off |
| `KeepCrashedCopies` | `3` | Crash copies kept |
| `KeepRecoveredCopies` | `3` | Failed-restore copies kept |

### How often a copy is taken

A snapshot is a full copy of the world, so its cost grows as the world grows.
Two settings decide when that cost is paid:

| Key | Default | What it does |
| --- | --- | --- |
| `BackupsEnabled` | `True` | `False` saves the world but copies nothing |
| `BackupFrequency` | `0` | Smallest gap between two snapshots, `dd:hh:mm:ss`; `0` takes one on every save |

With `BackupFrequency=01:00:00` and a save every fifteen minutes, the shard
copies once an hour. The world is still saved every fifteen minutes, so a crash
costs at most fifteen minutes of play, and the three kept snapshots now cover
three hours instead of forty-five minutes. One copy an hour costs a quarter of
one copy every fifteen minutes.

A demo sandbox that resets its world every hour needs neither the history nor
the copies. Set `BackupsEnabled=False` there: the disk then holds only the live
world.

### The size cap

The cap applies to `Backups`. `DailyBackups` holds definitions, not a world, and
is capped by `ContentDaysKept` instead. On a small host, set `BackupMaxMB` to
what you can spare, for example `300`; the three world saves stay whatever you
set, so the folder can stay over the number.

The cap never removes a world save: when the crash and failed-restore copies are
gone and the folder is still over the cap, the shard prints a warning and keeps
the three saves. Keep a copy of `Saves/` somewhere off the machine if you need
more room.

## Which copy to restore a definition from

Three copies hold definitions, and each one has a job:

| Copy | How far back | How to use it |
| --- | --- | --- |
| **History** button in the editor | the last 25 versions of that one document | Click **Restore**. It is a normal save, so the Journal records it |
| `Backups/Automatic/Most Recent/` | the last three world saves, minutes apart | Stop the shard, then copy the file out of `Most Recent/Encyclopedia/` or `Most Recent/Data/` |
| `DailyBackups/<date>/` | the last 30 days, one folder per day | The disaster copy. Stop the shard and copy the old file over the live one by hand |

The first one is the normal rollback: it keeps the trail, it refuses a stale tab, and it
needs no stop. The second is for "the file is wrong and the editor will not take the old
version". The daily folder is the record you fall back on when both of those are gone or
wrong too, for example after a bad restore, a wiped folder, or a change nobody noticed
for a week. Nothing restores it for you: you copy the file.

## Making a backup

- In game, `[save` (Administrator) saves the world and rotates the backups.
- `[SetSaves true` and `[SetSaves false` (Administrator) turn automatic saving on and off
  for the current run; the interval comes from `AutoSave.Frequency`.
- By hand, with the shard stopped, copy `Saves/`, `Encyclopedia/`, `Data/` and
  `Spawns/all_spawns.json` somewhere else. That set is a complete restore point, including
  the spawn database the automatic backups leave out.

## Restoring

Restoring is a manual copy with the shard stopped, or the queued restore described below, which runs at the next start. No command replaces the live world while the shard runs.

1. Save and stop the shard: `[save`, then `[shutdown`. Restoring under a running shard is
   the one thing that reliably corrupts a world, because the shard holds the account and
   item files open and keeps writing to them.
2. Copy the current `Saves/` aside first, so a wrong choice can be undone.
3. Copy the contents of `Backups/Automatic/Most Recent/` into `Saves/`. Copy the files
   inside the folder, not the folder itself, or the shard looks for `Saves/Most Recent`.
4. Copy `Most Recent/Encyclopedia/` over the shard's `Encyclopedia/`, and
   `Most Recent/Data/` over `Data/`.
5. Start the shard and confirm it loads. If a definition or a region is missing, the two
   content folders and the save came from different points in time.

For a spawn database problem, restore your own copy of `Spawns/all_spawns.json` and then
run `[JsonReload`; do not use `[MigrateSpawns` to "fix" it, because that rebuilds the file
from the XML and discards hand edits.

## Keeping one on purpose

Three world slots keep minutes. When you want a copy that stays, keep one:

| You type | What happens |
| --- | --- |
| `[KeepBackup before the patch` | `Backups/Kept/kept-before-the-patch-<utc>/` holds the world, `Encyclopedia/` and `Data/` |
| `[RestoreSetup` | Lists every folder a restore may name, and says whether one is already queued |
| `[RestoreLater kept-before-the-patch-<utc>` | Queues a restore of that folder for the next start |

All three are Administrator. A kept copy is never deleted by the rotation, so
remove old ones by hand when the disk gets tight: each is the size of a world,
63 to 73 MB here.

## Restoring with the queued restore

A restore cannot run while the shard holds the world open, so it runs at the next
start:

1. In game, run `[RestoreSetup` and copy the folder name you want.
2. Run `[RestoreLater <folder>`. It writes `Backups/restore-request.json`.
3. Stop the shard in the usual way: `shutdown nosave` in the console, or the
   `shutdown.request` file.
4. Start the shard. Before it loads the world, the console prints:

   ```
   [Restore] kept-before-the-patch-20261214T055252Z is now the world. The world it replaced is Backups/Kept/kept-before-restore-20261214T061500Z.
   ```

5. Sign in and check the world.

The world the restore replaced is kept first, and its name is in that line. To go
back, queue a restore of that folder the same way.

Three rules to know:

- A name the panel does not recognise refuses and writes nothing. The boot log
  then says the request names a folder that is not a backup, and the request stays
  so you can correct it. Delete `Backups/restore-request.json` when you no longer
  want it.
- A restore that fails to keep the world first does not run. The world in use is
  left alone and the request stays for the next start.
- A restore copies the backup into a temporary folder first and swaps it with
  `Saves/` only when every file arrived. If the backup has no account or mobile
  folder, or the copy fails, the live `Saves/` is left as it was and the request
  stays for the next start. The world in use was also kept as
  `kept-before-restore-<utc>` as an undo.

## Reading a failed save

- `WARNING: Automatic backup FAILED to Backups` on the console means the snapshot was not
  taken; the shard keeps running on the previous backups.
- A `Saves-Pending` folder means a backup moved `Saves/` aside and could not complete the
  rotation. The next backup puts it back, or preserves it under `Recovered/`.
- A `Backups/Recovered/<name>-<utc>` folder is a copy kept on purpose because restoring
  it failed. Nothing is lost; move it back by hand if the live copy is incomplete.
- `WARNING: Saves could not be moved aside (...); moving its contents instead.`
  means something holds the `Saves` folder itself, usually a scanner, a sync client or
  an open editor. The backup is taken anyway; close the program so the next save can
  move the folder again.
- `WARNING: <name> could not be moved aside (...); copying it instead.` names one entry
  inside `Saves` that was copied rather than moved. The backup still holds it.
- A refusal can come and go: one save takes the slower path and another moves the folder
  again. The backup is taken either way, so keep playing. A restart of the computer has
  cleared it before, and the folder is worth checking again if the warning shows on many
  saves.
- Windows file locks are the usual cause of a refused `Saves/` move, and a backup still
  runs because of it. If the snapshot itself fails, the earlier backups stay intact and
  the shard keeps running on them.
- If the warning keeps appearing with the shard stopped, nothing in the shard is holding
  the folder: the usual reasons are syncing and scanning. OneDrive is not running on this
  machine, so syncing is out and the virus scanner, or another program that guards its own
  files, is what is left. Restarting the computer clears that hold, and keeping the shard
  in a folder that is neither synced nor scanned is what stops it coming back.

## What a backup cannot do

- A backup is not restored by itself: use the queued restore above or copy the files by
  hand. It cannot be browsed in the web UI.
- It holds three saves. Anything older needs an archive you keep yourself.
- It does not contain `Config/` or `Spawns/`.
- It is not a version history of a single file: use `Saves/Crucible`, the content audit
  trail, for what changed and when.

## Need the internals?

`../Engineering/content-backups.md` covers the save pipeline, the staged move, the
`Saves/Crucible`, `Saves/Events` and `Saves/Wanda` hold and restore, and the failure
cases behind the warnings above.
