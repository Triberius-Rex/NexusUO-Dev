# Content audit and save protection

## Purpose and the problem it solves

Crucible's four content editors — the Prototyping Lab, Quest Engine, Event
Engine and Tribe Tools — all followed the same contract: the browser read a
document and posted the whole thing back. Nothing recorded who saved it, and
nothing stopped a stale tab from replacing a newer file. Two staff members
editing one definition ended with whoever clicked last, and the previous version
was gone.

This layer adds custody to that contract:

- an append-only audit line for every create, save and delete,
- a copy of the previous file before it is overwritten,
- a revision token the editor must return, so a stale editor is refused instead
  of silently winning.

The revision is a hash of the file bytes, not a field inside the document. That
one decision is why the guard works for old documents, hand edits and all four
editors without a schema migration.

## Where each function lives

| Path | Role |
| --- | --- |
| `Server/Crucible/Core/ContentAudit.cs` | Revision hash, revision match, previous-version snapshot, append-only audit record, month rotation, recent-entry query |
| `Server.Tests/ContentAuditTests.cs` | The rotation and the cross-file read, against a scratch folder |
| `Server/Crucible/Frameworks/Kestrel/Modules/CrucibleJournal/JournalApi.cs` | Read-only `/api/journal/entries` |
| `Server/Crucible/Pages/journal.html` | The Journal page's content-change table |
| `Server/Crucible/Pages/css/site.css` | Journal layout |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | Definition save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Quests/QuestApi.cs` | Quest save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Events/EventApi.cs` | Event save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsApi.cs` | Tribe save guard and audit |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/journal` and `/api/journal/` sit at `WebSessions.MinimumAccess` (GameMaster) |

## Storage

Everything is under `Saves/`:

```
Saves/Crucible/
  content-audit.jsonl                  this month: one line per create/save/delete
  content-audit-YYYY-MM.jsonl          a finished month, same format
  history/
    definition/<id>/<utc>-<revision>.json
    quest/<id>/<utc>-<revision>.json
    event/<id>/<utc>-<revision>.json
    tribe/tribes/<utc>-<revision>.json
```

- The audit line is JSON with `at`, `kind`, `id`, `action`, `actor`,
  `oldRevision`, `newRevision` and `summary`. `at` is UTC in
  `yyyy-MM-ddTHH:mm:ssZ` form.
- `actor` is the signed-in game account name from `WebSessions.FromRequest`.
- The history copy is the exact previous file, named after the UTC save time
  and the revision it held. Each document keeps the last 25 versions; older
  copies are deleted after a successful snapshot.
- A delete is audited too. It snapshots the file first, so a deletion is
  recoverable from history even though there is no restore endpoint yet.

`Saves/Crucible` sits inside the tree the world backup moves. `AutoSave.Backup`
takes the whole of `Saves/` into `Backups/Automatic/Most Recent` and `World.Save`
recreates `Saves/` from world state, which does not include `Crucible` — so
without help the live trail was relocated on every autosave and the log restarted
from the first save afterwards. `Backup` now copies `Saves/Crucible` aside before
the move and copies it back immediately after, keeping it in both places; see
`Documentation/Engineering/content-backups.md`. Both copies run inside
`ContentAudit.WithLock`, the same lock `Record` appends under, so a save cannot
land between the copy out and the copy back and be overwritten by it.

## Revision protocol

1. A `GET` that serves a content document adds:

   ```
   X-Content-Revision: 4f2c9a0d1b7e6358
   ```

   The token is the first 8 bytes of the SHA-256 of the file, rendered as 16
   lowercase hex characters.
2. The editor stores the token and sends it on `POST save` and `POST delete` as
   `X-Content-Revision`. The query string `?revision=` is accepted as a fallback
   for hand-written requests.
3. The server computes the current file's token before touching it:
   - no file yet: an empty token is accepted, so a new document saves;
   - existing file: the token must match exactly;
   - missing or stale token: `409` with
     `{ "ok": false, "error": "...", "revision": "<current>" }` and no write.
4. After a successful write the response carries the **new** token in both the
   `X-Content-Revision` header and the JSON `revision` field, so the editor can
   save again without reopening.

The four editors implement the client half:

- `prototyping-lab.html` reads the header through a non-enumerable
  `__revision` property on the loaded object, and sends `state.revision`.
- `quest-engine.html` does the same, and clears the token when the id changes
  (save-as), so a new document is not compared against the old file.
- `event-engine.html` keeps `currentRevision` from the `entry` response and
  sends it on save and delete.
- `tribe-tools.html` reads `state.revision` from `/api/tribes/state` and sends
  it on save.

Every editor shows the server's conflict message and does not retry with the
new token; the author has to reload, which is the point.

## Journal page

The Journal page shows **the four most recent changes only** — time, action,
kind/id, actor, `old → new` revision and the save summary underneath. It asks
`/api/journal/entries?count=5` for one entry more than it draws, so it can tell
whether the log continues and, when it does, say where to look:
`Saves/Crucible/content-audit.jsonl`, read by hand. The page requests one extra
entry rather than a total, so `/api/journal/entries` keeps its single
`?count=` parameter (clamped to 1–500) with no second route. It polls nothing:
the page loads once and the Refresh button re-reads. The endpoint is read-only
and the page sits at GameMaster, next to the content builders, because the log
names accounts and document ids.

The previous page was a vision statement for a world-event ledger. The existing
sections are still below the live table; the live table is the part that is
real today.

## Decisions

- **Hash the file, do not add a `revision` field to the document.** A field
  would have to be added to four typed models, would be dropped by any hand
  edit or older serializer, and would still not tell the server what the author
  actually opened. A hash of the bytes is free for old documents and honest
  about formatting changes.
- **Snapshot before the write, after validation and the revision check.**
  Rejected saves do not fill the history folder, and a failed write still
  leaves the previous version recoverable.
- **25 versions per document.** A fixed cap keeps `Saves/` bounded without a
  retention service. The oldest file is removed after a successful snapshot.
- **Audit line after the write.** A line is only appended once the file is on
  disk, so the log never claims a save that did not happen.
- **The audit is a JSONL file, not a database.** The content stores are files
  and the shard is single-process; a second store with its own lifecycle would
  be the first thing to drift. JSONL is append-friendly and human-readable.
- **Journal is GameMaster, not Seer.** It reveals account names and content
  ids, but it is operational, not authoring. It uses the existing
  `WebSessions.MinimumAccess` rather than adding a third tier.
- **Delete is guarded and audited.** The request only named saves, but a stale
  tab deleting a newer document is the same failure with a worse outcome.
- **Four entries on the page, the file for everything else.** The page is a
  glance, not a viewer: staff want the last few changes, and a long list pushes
  the reference material below the fold. Everything older belongs in the JSONL,
  which is the authoritative record anyway. `MAX_ENTRIES = 4` in
  `journal.html` is the single place the cap lives.

## Rejected alternatives

- **`LastWriteTimeUtc` as the revision.** Cheap, but a copy, a restore or a
  clock change makes it lie, and it cannot distinguish two writes with the same
  timestamp resolution.
- **A sidecar `.rev` file per document.** Two files to keep in step, and a
  hand edit updates one but not the other.
- **In-memory audit only.** `CrucibleJournal` was already in the tree and had
  no writers; an in-memory log would disappear on the restart that usually
  prompts the investigation.
- **Automatic merge or last-write-wins with a warning.** A merge needs a
  document-aware diff that does not exist; a warning still loses the other
  author's save.
- **Paging controls, or clamping the cap on the server.** Paging turns a glance
  into a browsing session and needs cursor state the log does not have; a
  server-side clamp would let one page's layout rule the API's contract for
  every future reader.

## Verification

- Built on 2026-12-08 to a temporary output directory:

  `dotnet build NexusUO.sln -v q -o %LOCALAPPDATA%/Temp/nexusuo-build-audit`

  **Build succeeded, 0 errors, 5 warnings.** The warnings are the existing
  `NETSDK1194`, two `CS8632` notes in `Server/HashUtility.cs` and two `CA2022`
  notes in `Server/ArtData.cs` and `Server/FileIndex.cs`; none is in the new
  files.
- Rebuilt for the shard on 2026-12-08 with `dotnet build -c Debug` into the
  repository root: **0 errors, 4 warnings**, the same `CS8632` and `CA2022`
  notes (`NETSDK1194` only appears when `-o` is passed). The root `Server.dll`
  and `Server/bin/Debug/Server.dll` are byte-identical and `NexusUO.exe` was
  rebuilt in the same minute, so the shard that ran held this code.
- **2026-12-10:** those four notes are fixed, so a build now reports **0
  warnings** (see `map-rendering.md` for the read-loop change). The dated entries
  above stay as the record of the earlier builds.
- All inline `<script>` blocks in the five touched pages parse under Bun
  (`new Function`): `prototyping-lab.html`, `quest-engine.html`,
  `event-engine.html`, `tribe-tools.html`, `journal.html`.
- A standalone harness against the built `Server.dll` exercised `Revision`,
  `Matches`, `Snapshot`, `Record` and `Recent` with a temporary file. All 13
  checks passed: the token is 16 hex characters, matches and mismatches behave,
  a new file accepts only an empty token, a content change invalidates the old
  token, the audit line keeps both revisions and the actor, and the history copy
  holds the previous bytes. **This does not cover the HTTP routes or the
  editors** — it only proves the file-level service.
- **Runtime, 2026-12-08.** The shard was restarted and one definition
  (`urchillian`, stored at `Encyclopedia/urchillian.json`) was created and then
  saved again from the Prototyping Lab as `Cron949`. The log recorded:

  ```
  create  definition/urchillian  07:28:55Z  ""                -> 0b1b0e2553ea39a7  overrides=2
  save    definition/urchillian  07:29:19Z  0b1b0e2553ea39a7 -> 934a860e9adff6e7  overrides=3
  save    definition/urchillian  07:52:05Z  1157dc6f9d056041 -> 4b493cf4841acca7  overrides=3
  ```

  Against the real files this confirms:
  - the `create` line carries an empty `oldRevision` and made **no** snapshot,
    because there was no previous file to keep;
  - the `save` line kept both revisions and the actor, and the summary followed
    the content (`overrides=2` → `3`);
  - `Saves/Crucible/history/definition/urchillian/20261208T072919481Z-0b1b0e2553ea39a7.json`
    holds the previous bytes: its SHA-256 prefix is `0b1b0e2553ea39a7`, exactly
    the `oldRevision` in the audit line;
  - the live `Encyclopedia/urchillian.json` hashes to `934a860e9adff6e7`,
    exactly the `newRevision` — direct proof that the token is the file-byte
    hash and not a stored field;
  - `at` is UTC: `07:28:55Z` against a local file time of `02:28`.
  - the third line was written after a shard restart, so the log appended to the
    restored file instead of starting over, and its snapshot
    (`...20261208T075205632Z-1157dc6f9d056041.json`, 550 bytes) hashes to
    `1157dc6f9d056041` — the token the save replaced.
- **A stale save is refused, observed 2026-12-08.** With `urchillian` loaded in
  the Prototyping Lab, `meta.updated` was rewritten on disk behind the open tab
  and Save was pressed. The editor showed the red toast `NOT SAVED - it changed
  since you loaded it. Reload before saving.`, `Encyclopedia/urchillian.json`
  kept the token it had (`8b8431ea1159b0c1`), and the log stayed at nine lines —
  a refused save writes nothing. This is the conflict path the feature exists
  for, and the first time it has fired.
- **Still not observed.** The other three editors and the Journal have not been
  exercised: `/journal` has not been loaded against this log (including the
  four-entry cap and its "older entries" line), no `delete` has been audited,
  and the 25-version prune has not run because only eight versions exist. The
  remaining checks:
  1. Delete a definition → a `delete` line and a snapshot of the deleted file.
  2. One save each for a quest, an event and the tribe file, and confirm the
     `quest/`, `event/` and `tribe/tribes/` history folders appear.
  3. Sign in below GameMaster and open `/journal` → the navigation entry is
     hidden and the direct URL is refused.
- **The `AutoSave` hold/restore survives a rotation, observed 2026-12-08.** The
  first run of the staged order (shard built 03:17:19) rotated at 03:17:34: the
  ten lines already in `Saves/Crucible/content-audit.jsonl` were still there
  afterwards instead of restarting, all three generations
  (03:17:34 / 03:14:44 / 03:12:39) hold a `Crucible/` folder, `Saves-Pending` was
  gone and `Backups/Temp/` was empty. The earlier 02:54:09 rotation proved the
  same thing for the pre-staging version. A copy back that genuinely fails — the
  `Preserve` rescue into `Recovered/` — has still not been forced.

## Known gaps and next step

- **No restore endpoint or UI.** History files are recoverable by hand but the
  Journal cannot list or re-apply one. The next step is
  `GET /api/journal/history?kind=&id=` plus a `GET ...&revision=` download, and a
  "copy this version" action that writes through the same save path (so the
  restore itself is audited).
- ~~The audit file is never rotated.~~ **Closed 2026-12-10:** `Record` calls
  `RotateIfNeeded()` under the same lock. When the live file's last write is in
  an earlier month, it is renamed to `content-audit-YYYY-MM.jsonl` (with `-2`,
  `-3` on a name clash) before the new line is appended, so no file outgrows a
  month. `Recent(n)` reads the live file first, then the rotated months newest
  first, until it has `n` entries; the Journal therefore spans the turn of the
  month. Months are never deleted — a retention count is still open.
- ~~A save during the `Backup` hold/restore window can be lost.~~ **Closed
  2026-12-10:** `ContentAudit.WithLock` takes the same object `Record`,
  `Snapshot` and `Recent` lock, and `AutoSave.HoldAndRestoreTrail` wraps the copy
  out and the copy back in it, so an append cannot land between them. The
  critical section is two tree copies of a few megabytes. Two limits remain: the
  lock is per process, so two shards on one `Saves/` are still unprotected, and
  the delete of the held copy now runs only when the restore succeeded — a failed
  restore leaves the copy in `Backups/Temp/`, which the next backup moves to
  `Recovered/` instead of deleting.
- **The read order follows the file's write time, not its name.** A month can
  hold `content-audit-2026-11.jsonl` and `content-audit-2026-11-2.jsonl` after a
  backup put `Crucible` back; by name the `-2` file sorts first, which would
  read the newer duplicate as the older. `NewestFirst` sorts by
  `File.GetLastWriteTimeUtc` and uses the name only as a tie-break.
- **`Recent(500)` reads whole files.** It reads each file completely because a
  text file cannot be read backwards, and stops once it has enough entries. The
  monthly rotation is what keeps one file bounded; a month of heavy editing is
  still read whole for the first request of the month.
- **History is capped per document, not per shard.** Twenty-five copies of a
  2 MB definition is 50 MB; a global budget is a later concern.
- **The hash changes on formatting.** A save rewrites canonical JSON, so the
  token changes even when the values do not; the conflict message is still
  correct, but a future version could hash a normalised document.
- **Single-process assumption.** The revision check closes the stale-editor
  window, but two shards sharing the same `Encyclopedia/` can still interleave
  a read and a write, and two simultaneous requests carrying the same token
  can both pass the check before either writes. The audit log records both, so
  the loss is visible rather than silent; a per-document lock around
  check + snapshot + write is the next hardening step.
- **The Journal does not show deletes distinctly enough for recovery.** The
  row says `delete` and the revision column ends in `new`; a filtered view and
  a link to the history copy belong with the restore endpoint.
- **No CSRF token on the save routes.** The guard prevents silent overwrite,
  not a forged request; `SameSite=Lax` is the only current protection.
- **Rotation added 2026-12-10; unit tested, not seen at runtime.** The rotation
  and the read are split out as `internal` helpers (`RotateIfNeeded`,
  `ReadNewest`) so they can be driven against a temporary folder;
  `[assembly: InternalsVisibleTo("Server.Tests")]` in `Server/AssemblyInfo.cs` is
  what lets the test project see them. Eight tests in
  `Server.Tests/ContentAuditTests.cs` pass: an earlier month is renamed, a file
  from the current month is left alone, an existing month file is never
  overwritten (the name gains `-2`), a missing file returns `null`, the read
  returns the live file's newest line before the older month's, the files are
  ordered by write time so a `-2` duplicate reads before its base name, it stops
  at the count asked for, and it skips a line that is not JSON. What is still unseen:
  a real `Record` turning a month, and the Journal page reading two files. To
  check on a scratch shard: save one definition, set the audit file's modified
  time to the previous month (`(Get-Item ...).LastWriteTime = ...`), save again,
  then confirm `content-audit-<last month>.jsonl` holds the first line, the live
  file holds the second, and the Journal lists both.
