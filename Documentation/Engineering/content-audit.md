# Content audit and save protection

## Purpose and the problem it solves

Crucible's content editors — the Prototyping Lab, Quest Engine, Event Engine and
Tribe Tools — and the Wanda decoration page all followed the same contract: the browser read a
document and posted the whole thing back. Nothing recorded who saved it, and
nothing stopped a stale tab from replacing a newer file. Two staff members
editing one definition ended with whoever clicked last, and the previous version
was gone.

This layer adds custody to that contract:

- an append-only audit line for every create, save and delete,
- a copy of the previous file before it is overwritten,
- a list of those copies with a one-click restore in all four editors and on the
  Wanda scene page,
- a revision token the editor must return, so a stale editor is refused instead
  of silently winning.

The revision is a hash of the file bytes, not a field inside the document. That
one decision is why the guard works for old documents, hand edits and all of
them without a schema migration.

## Where each function lives

| Path | Role |
| --- | --- |
| `Server/Crucible/Core/ContentAudit.cs` | Revision hash, revision match, previous-version snapshot, append-only audit record, month rotation, recent-entry query, `History` and `ReadVersion` (`ContentVersion`) |
| `Server/Crucible/Pages/event-engine.html` | The History button, the kept-version list and the restore for one event |
| `Server/Crucible/Pages/quest-engine.html` | The same for one quest |
| `Server/Crucible/Pages/prototyping-lab.html` | The same for one definition |
| `Server/Crucible/Pages/tribe-tools.html` | The same for `Data/Tribes.json` |
| `Server.Tests/ContentAuditTests.cs` | The rotation, the cross-file read and the snapshot skip, against a scratch folder |
| `Server/Crucible/Frameworks/Kestrel/Modules/CrucibleJournal/JournalApi.cs` | Read-only `/api/journal/entries` |
| `Server/Crucible/Frameworks/Kestrel/Modules/CrucibleJournal/HistoryApi.cs` | Read-only `/api/history/versions` and `/api/history/version` |
| `Server/Crucible/Pages/journal.html` | The Journal page's content-change table |
| `Server/Crucible/Pages/css/site.css` | Journal layout |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | Definition save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Quests/QuestApi.cs` | Quest save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Events/EventApi.cs` | Event save/delete guard and audit |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsApi.cs` | Tribe save guard and audit |
| `Scripts/Crucible/Frameworks/Wanda/WandaApi.cs` | Decoration scene save/delete guard and audit |
| `Server/Crucible/Pages/wanda.html` | The History button, kept-version list and restore for one scene |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/journal` and `/api/journal/` sit at `WebSessions.MinimumAccess` (GameMaster); `/api/history/` at `WebSessions.LabMinimumAccess` (Seer) |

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
    decoration/<id>/<utc>-<revision>.json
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

The editors and the Wanda page implement the client half:

- `prototyping-lab.html` reads the header through a non-enumerable
  `__revision` property on the loaded object, and sends `state.revision`.
- `quest-engine.html` does the same, and clears the token when the id changes
  (save-as), so a new document is not compared against the old file.
- `event-engine.html` keeps `currentRevision` from the `entry` response and
  sends it on save and delete.
- `tribe-tools.html` reads `state.revision` from `/api/tribes/state` and sends
  it on save.
- `wanda.html` sends the scene revision from `/api/wanda/list` on save and
  delete.

Every editor shows the server's conflict message and does not retry with the
new token; the author has to reload, which is the point.

## CSRF token

The revision token guards a stale tab. The CSRF token guards a forged request,
which is the other half of the same save route. Since 2026-12-18 every save and
delete from the four editors and the Wanda page is a `POST` and must also carry
`X-CSRF-Token`.
`KestrelHost.AuthorizeAsync` checks it before the API runs: a signed-in request
with a missing or wrong token answers `403` with
`{"ok":false,"error":"The CSRF token is missing or stale. Reload the page and try again."}`
and writes nothing, so there is no snapshot, no new file and no content-audit
line. The token is derived from the session hash and injected into every
signed-in page with a fetch wrapper; see
[web-security.md](web-security.md) for the token and the wrapper.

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

## History and restore

`Snapshot` already kept the previous file of every save. This is the read side
of that folder, and the first way to put a version back.

### The read routes

Both answer from `Saves/Crucible/history/<kind>/<id>/` and nothing else.

| Route | Answers |
| --- | --- |
| `GET /api/history/versions?kind=event&id=<id>` | `versions`: one row per revision with `at` (UTC, the newest time it was kept), `revision`, `bytes` and `times` (every time it was kept, newest first), newest row first. An id with no folder is an empty list, not an error |
| `GET /api/history/version?kind=event&id=<id>&revision=<rev>` | The stored bytes, served as `application/json` |
| `GET /api/agent/history?...` | The same two answers, behind the loopback check and the token |

`kind` is one of `definition`, `quest`, `event`, `tribe` and `decoration`: the
five folder names the editors and the Wanda page write. `ContentAudit.IsKind`
holds that list for both routes, so a kind cannot be a path.

The rank is Seer (`WebSessions.LabMinimumAccess`, the rule in `RequiredAccess`),
not the Journal's GameMaster. The people who edit a definition, a quest or the
tribe file are Seer, and they are the ones who restore; this route only reads
copies of content the caller can already change. The audit trail still names
accounts, so `/api/journal/` stays one rank higher.
`ContentAudit.ReadVersion` matches the revision against the names the folder
holds instead of building a path from it, so a revision cannot leave the folder
either. The id is lowercased by the route, which matches the rule every content
id already follows.

The file name is the whole index:
`20261212T002304002Z-51f0d07c99453857.json`. The stamp gives `at`, the tail gives
the revision, and the size comes from the file, so nothing else records what the
folder holds.

### The one-click restore

There is no restore route. The editor does it with two requests it already
understands:

1. `GET /api/history/version?kind=event&id=<id>&revision=<rev>` - the old bytes.
2. `POST /api/events/save` (or `/api/quests/entry`) with those bytes as the body
   and `X-Content-Revision` set to the revision the form holds.

The second request is an ordinary save, so a restore is validated, snapshotted
and audited like an edit: the version in use is kept first, the audit line names
the account that restored, and a tab that is behind gets the usual `409`. A
version that no longer parses or validates is refused and the live file is left
alone.

All four editors and the Wanda page carry the button, over the kind each one
writes: the Event Engine (`event`) and the Quest Engine (`quest`) list the open
document, the Prototyping Lab (`definition`) lists the open definition, Tribe
Tools (`tribe`) lists the one `tribes` file, and the Wanda page (`decoration`)
lists the selected scene's saved versions. It draws one row per kept version: time,
revision, size and a **Restore** button. Restore asks `window.confirm` once,
posts the bytes to that editor's own save route, then reloads the document and
the list. The two editor pages that list a document by id refuse while nothing
is open, because the history folder is keyed by the id already on disk.

## Decisions

- **Hash the file, do not add a `revision` field to the document.** A field
  would have to be added to four typed models, would be dropped by any hand
  edit or older serializer, and would still not tell the server what the author
  actually opened. A hash of the bytes is free for old documents and honest
  about formatting changes.
- **No copy when the revision did not change.** `Snapshot` compares the hash it
  just took with the revision in the newest kept file's name, and returns when
  they match. The save is still audited, but one version does not get two rows.
  Reading the newest copy to compare its bytes was rejected: the name already
  carries the revision, so the check needs no read.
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
- **Restore through the save route.** A restore that copied the file would skip
  validation, the snapshot of the version it replaced and the audit line, and
  every open tab would be refused with nothing recording why. Posting the old
  bytes back to the editor's own route costs one more request and keeps one
  write path, one audit trail and the revision guard.
- **The history list is the folder.** A manifest beside it would be a second
  record to keep in step with the files, and it would be wrong after a hand
  delete or a restored backup. The name already holds the time and the revision.
- **Kinds are a fixed list.** `history/` is a tree of folder names, so an
  allowlist in `ContentAudit.IsKind` is the cheapest way to keep a request
  inside it.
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

- **2026-12-12, history list and version read.** Built with
  `dotnet build NexusUO.sln --no-incremental -v q` (0 warnings, 0 errors) and the
  shard restarted on it. `GET /api/agent/history?kind=event&id=donation-test`
  answered the one kept version that exists,
  `{"at":"2026-12-12T00:23:04Z","revision":"51f0d07c99453857","bytes":1213}`,
  which is the file
  `Saves/Crucible/history/event/donation-test/20261212T002304002Z-51f0d07c99453857.json`
  - the snapshot of the deleted `donation-test` event, so a delete is now
  recoverable from the page instead of from disk. The same address with
  `&revision=51f0d07c99453857` returned that document's JSON.
- **The refusals, measured:** `kind=quest&id=nothing-here` answered
  `versions: []` with `200`; `kind=../x` answered `404` with the kind list; a
  16-hex revision the folder does not hold answered `404`. The history routes
  moved to `/api/history/` in the same change, at Seer rather than the Journal's
  GameMaster, because the four editors are Seer; `/api/history/versions` without
  a session answers `401`.
- **All four editor pages parse:** each inline script block of
  `event-engine.html`, `quest-engine.html`, `prototyping-lab.html` and
  `tribe-tools.html` compiles under Bun's `new Function` (2 blocks each). The two
  later pages needed no server change: `kind=definition` and `kind=tribe` were
  already served by `ContentAudit.History`, and `tribe/tribes` is the folder
  `TribeToolsApi` already writes. All four pages ask `/api/history/versions`
  and `/api/history/version`, which sit at Seer, so the button works for the
  rank that owns the editors.

- **The `/api/history/` door, signed in, 2026-12-12.** `POST /api/auth/login`
  as `BuffyStaff` answered `accessLevel: "Seer"`, and the same cookie got
  `GET /api/history/versions?kind=event&id=donation-test` → `200` with its one
  version, `&revision=51f0d07c99453857` → that document's JSON, a `POST` → `405`
  "Use GET. This route only reads.", `kind=nope` → `404`, an unknown revision →
  `404`, and the removed `/api/journal/history` → `404`. A Seer reaches the
  list; the Journal's GameMaster rank is not needed.
- **A restore, run end to end through the API, 2026-12-12.** The pages could not
  be clicked in a browser here (last bullet), so the requests they send were
  replayed as `BuffyStaff`: `top-prize-test` was saved with its description
  changed (`c54e403044469a41` → `639c6c2f6bc95563`, `issues: []`), the history
  list then held `c54e...` (972 bytes), `/api/history/version` returned those
  bytes, and posting them to `/api/events/save` with `X-Content-Revision:
  639c...` answered `200` with `issues: []` and `revision: c54e...`. The file is
  byte-identical to the copy taken before the run (md5
  `4bd3ea958406ed5634cf973bd1381e62`), and the audit tail shows the two saves by
  `BuffyStaff` with `oldRevision`/`newRevision` in both directions. A third save
  with the stale `639c...` token answered `409` "This event changed since it was
  loaded", which is the guard the restore relies on.
- **The tribe path, run the same way, 2026-12-12.** `/api/tribes/state` answered
  the revision `67ccf695a45d94e6`; a save whose body added one trailing newline
  was accepted (`200`) but kept the same revision, because the tribe token is a
  hash of the parsed groups rather than the file bytes, so a whitespace change
  does not count. The history list then held
  `tribe/tribes/...-67ccf695a45d94e6.json` (1451 bytes) and
  `/api/history/version` returned the whole file, which `/api/tribes/save`
  accepted again with `200`. `Data/Tribes.json` is byte-identical to its copy
  (md5 `f582aff64173f6a61a9e5dbac068257e`). A save without the current token
  answered `409` before that.
- **Grouping, run 2026-12-12.** As `BuffyStaff` (Seer), `top-prize-test` was
  saved as A, saved as B, restored to the original and restored to B through
  the API. The list ended 4 rows long before grouping and 3 after: the
  original revision came back once with `times` `2026-12-12T05:38:32Z` and
  `2026-12-12T05:18:56Z`. The Event Engine showed the same three rows, the
  grouped one reading both stamps in its time column. The file was then put
  back to its original bytes (md5 `4bd3ea958406ed5634cf973bd1381e62`) and the
  copies the run made were removed.
- **The duplicate copy, fixed and measured, 2026-12-12.** Built with
  `--no-incremental` (0 warnings, 0 errors) and the shard restarted. On
  `top-prize-test`, two identical saves in a row: the first added a copy (the
  newest kept revision was a different one) and the second added none, the list
  staying at three versions. A changed save then added one, and a restore added
  one; the file came back byte-identical (md5
  `4bd3ea958406ed5634cf973bd1381e62`).
- **The four pages in the browser, 2026-12-12.** `Config/crucible.pfx` was added
  to `CurrentUser\Root` (CN=YOUR-PC, SAN `localhost` and `127.0.0.1`), and
  Chromium then opened `https://localhost:5001` with no warning: the earlier
  `ERR_CERT_AUTHORITY_INVALID` was this trust gap, not the shard. Signed in as
  `BuffyStaff` (Seer): the Event Engine listed two versions with time, revision,
  size and **Restore**, and two clicks restored the newer text and then the
  original, each adding one `save` line to the audit and leaving the file
  byte-identical. The Quest Engine, Prototyping Lab and Tribe Tools each opened
  their panel; with nothing kept they read "No kept version yet. The version in
  use now is kept when ... is saved again." The lab also answered "Load or save
  a definition first." and the toast "No definition is open." with nothing open,
  and `0 kept version(s) of "orcbrawler"` once one was loaded.
- **Not run:** a restore of a *deleted* document (it needs the id typed into the
  editor first), and the lab's restore with a kept version: no definition on
  this shard has one. The copies the checks above left were removed afterwards,
  so `history/event/top-prize-test` holds one real version of that event
  (`...-c54e403044469a41.json`, 972 bytes) and no test text.
- **CSRF on the save routes, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**;
  `dotnet test Server.Tests/Server.Tests.csproj --filter "WebSessionCookieTests" -v q`
  -> **3 passed, 0 failed**, including the new CSRF token test. On the restarted
  live shard a signed-out `POST /api/config/save` still answered `401`.
  On a copy world with a disposable Owner account `CsrfTester`, the signed-in
  check was seen through `/api/config/save`: no header -> `403` and a `refused`
  panel-audit row with `Missing or invalid CSRF token.`; the page's meta token in
  `X-CSRF-Token` -> `200 ok` and the copy's `Config/Server.cfg` changed; a wrong
  token -> `403` and another `refused` row. The four content save and delete
  routes use the same host check, but they were not called signed-in on the
  copy; see [web-security.md](web-security.md) for the full run.

## Known gaps and next step

- **Grouping is by revision, not by content.** Two files whose bytes match but
  whose revisions differ (a hand edit that restored the same text under another
  revision) stay two rows. The revision is the identifier every other part of
  the change uses, so a second identifier for the page is one too many.
- **No diff.** A row gives the time, revision and size; choosing between two
  versions means opening one and reading it. A compare view is the next
  improvement.
- ~~One revision can still appear twice after a round trip.~~ **Closed
  2026-12-12:** `History` answers one row per revision with every stamp in
  `Times`, so save A, save B, restore A, restore B shows A once with two times.
  The folder still holds both copies: the list is shorter, the archive is not.
- ~~A same-revision save keeps a duplicate copy.~~ **Closed 2026-12-12:**
  `Snapshot` returns when the newest kept file already holds the revision it
  just hashed (`NewestHoldsRevision`), so one version gets one row. The audit
  still records the save, with `oldRevision` and `newRevision` the same: a
  person did click Save, and hiding it would make the trail a worse record than
  the file.
- **A restore is only as good as the version.** A history copy that no longer
  passes the editor's checks is refused, and the message does not say which
  definition, region or class disappeared. The version stays on disk for a hand
  recovery.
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
- ~~**No CSRF token on the save routes.**~~ **Closed 2026-12-18:** every save
  and delete needs `X-CSRF-Token` beside the revision token; the host refuses a
  signed-in request without it with `403`. `SameSite=Lax` is no longer the only
  protection. The token covers all four editors through the shared page
  wrapper, and the check is in [web-security.md](web-security.md).
- **Rotation added 2026-12-10; unit tested, not seen at runtime.** The rotation
  and the read are split out as `internal` helpers (`RotateIfNeeded`,
  `ReadNewest`) so they can be driven against a temporary folder;
  `[assembly: InternalsVisibleTo("Server.Tests")]` in `Server/AssemblyInfo.cs` is
  what lets the test project see them. `Snapshot` takes the history root the
  same way, as `internal Snapshot(kind, id, path, historyRoot)`: the public
  overload always passes `HistoryDirectory`. Eleven tests in
  `Server.Tests/ContentAuditTests.cs` pass: an earlier month is renamed, a file
  from the current month is left alone, an existing month file is never
  overwritten (the name gains `-2`), a missing file returns `null`, the read
  returns the live file's newest line before the older month's, the files are
  ordered by write time so a `-2` duplicate reads before its base name, it stops
  at the count asked for, it skips a line that is not JSON,
  `Snapshot_keeps_one_copy_when_the_revision_stays_the_same`, and
  `Snapshot_keeps_a_copy_when_the_document_changed`, and
  `History_groups_rows_that_share_a_revision` (three kept files over two
  revisions come back as two rows, the doubled one holding both stamps newest
  first). The two snapshot tests
  write one document, snapshot it twice with a 10 ms gap so the names would
  differ, and check one copy, then change the text, snapshot again and check
  two copies holding the old and the new text. Both were run with the check in
  place (10 passed) and with `NewestHoldsRevision` forced to `false` for one run
  (1 failed, the same-revision test), so they bite. What is still unseen:
  a real `Record` turning a month, and the Journal page reading two files. To
  check on a scratch shard: save one definition, set the audit file's modified
  time to the previous month (`(Get-Item ...).LastWriteTime = ...`), save again,
  then confirm `content-audit-<last month>.jsonl` holds the first line, the live
  file holds the second, and the Journal lists both.
