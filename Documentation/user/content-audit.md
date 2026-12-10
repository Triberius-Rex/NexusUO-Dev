# Content audit and the Journal

**Who this is for:** staff who edit content definitions in the web workbench, and
operators asked "who changed this, and when?".

## What it is

Four web builders write content: the Prototyping Lab, Quest Engine, Event Engine and
Tribe Tools. They edit `Encyclopedia/` documents and `Data/Tribes.json`. Each save
through them now leaves a trail:

- one line appended to `Saves/Crucible/content-audit.jsonl` (the current month's
  file; past months sit beside it, see below),
- a copy of the previous version under `Saves/Crucible/history/`,
- and a refusal instead of a silent overwrite when the tab you are saving from is
  older than the file on disk.

## Opening the Journal

The page is `/journal`, in the **Operations** group of the navigation. It needs a
game account at **GameMaster** or above; below that the navigation entry is hidden
and the address is refused.

The content-change table sits at the top, under **Content changes**, with a status
line and a **Refresh** button. Nothing polls: the page loads once and Refresh re-reads
it.

## Reading an entry

Each row shows:

| Part | Meaning |
| --- | --- |
| Time | When the save happened, in UTC |
| Action | `create`, `save` or `delete` |
| Kind and id | Which kind of document changed, and its id, for example `definition` / `urchillian` |
| By | The signed-in game account that made the change |
| `abcd1234 -> ef567890` | The revision the tab was editing, then the revision it wrote. The first 8 characters of a content hash; `new` means the document did not exist before |
| Summary | What the editor said changed, for example `overrides=3` |

The page draws **the four most recent changes** and nothing else. When there are
more, the status reads `Latest 4 changes` and the list ends with a line telling you
the full log is in `Saves/Crucible/`. That folder is the authoritative record: one
JSON object per line with `at`, `kind`, `id`, `action`, `actor`, `oldRevision`,
`newRevision` and `summary`. It is plain text, so it can be read with any editor or
searched with `findstr` / `grep`.

The log is split by month. `content-audit.jsonl` holds the current month, and each
finished month is a file beside it named `content-audit-YYYY-MM.jsonl`. The table on
the page reads the current month first and then the older files, so a change made
late last month still appears when the page loads early this month.

Deleting a document is recorded too. A delete snapshots the file first, so it is
recoverable even though the Journal has no restore button.

## When a save is refused

If someone else saved the same document after your tab loaded it, your Save is
refused rather than winning. In the Prototyping Lab the red toast reads:

```
NOT SAVED - it changed since you loaded it. Reload before saving.
```

The other three builders show the same refusal with their own wording. Nothing was
written: the file keeps the revision it had, and the log gets no line.

What to do:

1. Copy anything you want to keep out of your tab, or note what you changed.
2. Reload the document so the tab picks up the current version.
3. Re-apply your change.
4. Save. This time it goes through and the new revision appears in the Journal.

Do not fight it by saving again: the tab keeps the stale revision and will be
refused until it reloads. Reloading is the whole point of the guard.

## Where previous versions live

```
Saves/Crucible/
  content-audit.jsonl                      this month: one line per create/save/delete
  content-audit-2026-11.jsonl              a finished month, same format
  history/
    definition/<id>/<utc>-<revision>.json
    quest/<id>/<utc>-<revision>.json
    event/<id>/<utc>-<revision>.json
    tribe/tribes/<utc>-<revision>.json
```

Each file is the exact previous content, named after the UTC time and the revision
it held. Every document keeps its **last 25 versions**; older ones are removed after
a successful save, so the folder does not grow without limit.

`Saves/Crucible` is carried through the automatic world backup, so these versions
survive a restart and a restore. See `content-backups.md` for the backup itself.

## Recovering a version by hand

There is no restore button yet. The reliable way back:

1. Find the version you want in the history folder for that kind and id. The newest
   files are the most recent previous states; the revision in the file name is the
   one it held.
2. Open the document in its usual editor.
3. Put the old values back by hand, or paste the old JSON into the editor's JSON view
   if it has one.
4. Save.

Saving through the editor is deliberate: a recovery is then audited like any other
change, the revision moves forward, and an open tab elsewhere is refused instead of
quietly overwriting your recovery. Copying the history file straight over the live
file also works, but it leaves no audit line and every open tab for that document
will be refused until reloaded.

## What it does not cover

- Only the four web builders. Changes to the spawn database (`Spawns/all_spawns.json`),
  config files, `Data/` files edited by hand and anything done in game are not in
  this log.
- No restore endpoint, no browsable history list, and no filtered view: history is
  read from disk.
- The log is split by month but nothing deletes old months. Every month's file is
  kept for good; removing one by hand is safe, it only removes that history line.
- A save made in the instant an automatic backup is moving `Saves/` aside can be
  lost from the trail. The window is small; avoid saving while the shard announces a
  backup.
- Two shards sharing the same `Encyclopedia/` folder can still interleave a read and
  a write. The log records both saves, so the loss is visible rather than silent.

## Need the internals?

Revision hashing, the snapshot order, the rejected alternatives and the runtime
evidence are in `../Engineering/content-audit.md`.
