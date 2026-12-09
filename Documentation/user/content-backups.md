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
| `DailyBackups/Automatic/` | the same layout, written when a scheduled restart saves with `AutoRestart.LegacySaveBackup` enabled |
| `FailedSaves/Automatic/` | the same layout, written when a normal save fails |
| `Backups/Content/<yyyy-MM-dd>/` | one weekly copy of `Encyclopedia/` and `Data/`, kept for four weeks |

`Most Recent/` holds the **contents** of `Saves/`, not a `Saves` subfolder: after a
rotation it contains `Accounts`, `Items`, `Mobiles` and so on directly, with
`Encyclopedia/` and `Data/` beside them.

Rotation keeps three. With the default save interval of fifteen minutes that is roughly
forty-five minutes of history, so a mistake noticed an hour later is already gone.

The weekly copies below cover the longer gap.

## Weekly content copies

The three world backups cover minutes. The authored documents change more slowly, so a
fourth kind of copy is taken once a week:

- the first save after **Sunday 00:00** writes `Backups/Content/<that Sunday>/` with
  `Encyclopedia/` and `Data/` inside it;
- every later save in the same week does nothing, so there is one folder per week however
  often the shard restarts;
- four folders are kept. When a fifth week begins, the oldest folder is deleted first, so
  the window always holds the last four weeks.

The folder is named for the Sunday, for example `Backups/Content/2026-12-06/`. To put a
document back, stop the shard, copy the file from that folder into the live
`Encyclopedia/`, and start the shard again.

`Encyclopedia/` is also under Git now: a document there is no longer ignored, so
`git status` lists a change you made, `git diff` shows it and `git checkout` reverts it.
The two cover different mistakes — Git tells you what changed, the weekly folder gives
back what was there.

## Making a backup

- In game, `[save` (Administrator) saves the world and rotates the backups.
- `[SetSaves true` and `[SetSaves false` (Administrator) turn automatic saving on and off
  for the current run; the interval comes from `AutoSave.Frequency`.
- By hand, with the shard stopped, copy `Saves/`, `Encyclopedia/`, `Data/` and
  `Spawns/all_spawns.json` somewhere else. That set is a complete restore point, including
  the spawn database the automatic backups leave out.

## Restoring

Restoring is a manual copy. There is no restore command.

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

- It does not restore itself, and it cannot be browsed in the web UI.
- It holds three saves. Anything older needs an archive you keep yourself.
- It does not contain `Config/` or `Spawns/`.
- It is not a version history of a single file: use `Saves/Crucible`, the content audit
  trail, for what changed and when.

## Need the internals?

`../Engineering/content-backups.md` covers the save pipeline, the staged move, the
`Saves/Crucible` hold and restore, and the failure cases behind the warnings above.
