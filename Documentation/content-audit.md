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
| `Server/Crucible/Core/ContentAudit.cs` | Revision hash, revision match, previous-version snapshot, append-only audit record, recent-entry query |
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
  content-audit.jsonl                  one line per create/save/delete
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

`/api/journal/entries?count=100` returns the newest entries first. The Journal page renders them as a list of time, action, kind/id, actor and
`old → new` revision, with the save summary underneath. It polls nothing: the
page loads once and the Refresh button re-reads. The endpoint is read-only and
the page sits at GameMaster, next to the content builders, because the log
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

## Verification

- Built on 2026-12-08 to a temporary output directory:

  `dotnet build NexusUO.sln -v q -o %LOCALAPPDATA%/Temp/nexusuo-build-audit`

  **Build succeeded, 0 errors, 5 warnings.** The warnings are the existing
  `NETSDK1194`, two `CS8632` notes in `Server/HashUtility.cs` and two `CA2022`
  notes in `Server/ArtData.cs` and `Server/FileIndex.cs`; none is in the new
  files.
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
- **Not run.** The shard was not restarted, so no audit line has been written,
  no history copy has been made, the journal table has never loaded, and no
  `409` has been observed. The following are the first checks on the next
  start:
  1. Save a definition once → `Saves/Crucible/content-audit.jsonl` gains one
     `create` line and `/journal` shows it.
  2. Save it again → the first file appears under
     `Saves/Crucible/history/definition/<id>/`, the line says `save`, and the
     revision changes.
  3. Open the same definition in a second tab, save there, then save the first
     tab → the first tab gets a `409` and its file on disk is unchanged.
  4. Delete a definition → a `delete` line and a history copy exist.
  5. Repeat one save for a quest, an event and the tribe file, and confirm each
     has its own `kind` folder.
  6. Sign in as a Player and open `/journal` → the navigation entry is hidden
     and the direct URL is refused at GameMaster.

## Known gaps and next step

- **No restore endpoint or UI.** History files are recoverable by hand but the
  Journal cannot list or re-apply one. The next step is
  `GET /api/journal/history?kind=&id=` plus a `GET ...&revision=` download, and a
  "copy this version" action that writes through the same save path (so the
  restore itself is audited).
- **The audit file is never rotated.** It is one line per save, so growth is
  slow, but a busy shard should rotate by month and keep the last N months.
- **`Recent(500)` reads the whole file.** Fine at current volume; rotation is
  the fix if it ever grows into the hundreds of thousands.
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
