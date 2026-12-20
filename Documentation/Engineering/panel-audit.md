# Panel action audit

## Purpose and the problem it solves

The panel could change the shard in four ways and leave no record that outlived
the process:

- a sign-in, whose only trace was one line in the shard feed, a ring of 500 lines
  in memory;
- a line typed into the command box, which `command-box.md` already named as its
  own gap;
- a config save, added on 2026-12-14, which rewrote a `Config/*.cfg` file and
  answered;
- a kept backup or a queued restore, added the same day;
- an account creation, added on 2026-12-17, from the public Create Account page;
- a password change, added on 2026-12-17, which changes the account password
  through the Account page.

`ContentAudit` covers a definition, a quest, an event and the tribe file. Nothing
covered the rest of the panel, so "who changed that" was a question with no
answer after a restart.

## File map

| File | Owns |
| --- | --- |
| `Server/Crucible/Core/PanelAudit.cs` | `Record`, the field list, the cleaning, the append, `Recent`, `ReadNewest`, `RotateIfNeeded`, `PanelAuditEntry`, `MaxBytes` |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `AuthorizeAsync` records a signed-in request refused for a missing or wrong CSRF token |
| `Server/Crucible/Frameworks/Kestrel/Modules/CrucibleJournal/JournalApi.cs` | `GET /api/journal/panel?count=N`, the reader route under the Journal gate |
| `Server/Crucible/Pages/journal.html` | The **Panel actions** section that shows the newest rows |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | A successful sign-in, a refused one, a throttled one, an account creation (`/api/auth/register`) and a password change (`ok` or `refused`) |
| `Scripts/Crucible/Frameworks/Agent/CommandBoxApi.cs` | One line per `/api/console/run` |
| `Scripts/Crucible/Frameworks/Configuration/ConfigApi.cs` | One line per `/api/config/save` |
| `Scripts/Crucible/Frameworks/Kestrel/BackupApi.cs` | One line per keep and per queued restore |
| `Saves/Crucible/panel-audit.jsonl` | The live file |
| `Saves/Crucible/panel-audit.jsonl.1` | The one rotated copy kept beside it |
| `Server.Tests/PanelAuditTests.cs` | The reader across both files, bad-line skip, count limit and rotation |

## How it works

`PanelAudit.Record(actor, address, method, path, outcome, summary)` appends one
JSON line:

```json
{"at":"2026-12-14T05:53:18Z","actor":"no-such-account","from":"::ffff:127.0.0.1","method":"POST","path":"/api/auth/login","outcome":"refused","summary":"Invalid account or password."}
```

| Field | Means |
| --- | --- |
| `at` | UTC, `yyyy-MM-ddTHH:mm:ssZ` |
| `actor` | The signed-in account name, or the name typed into a failed sign-in, or `-` |
| `from` | The caller's address |
| `method` | `GET` or `POST` |
| `path` | The route |
| `outcome` | `ok`, `refused` or `failed` |
| `summary` | What the route decided to say: a command line, `Config/Champions.cfg: Enabled`, `restore: kept-...`, a refusal reason |

The append takes one lock and one `File.AppendAllText`. A failure to write is one
console line and the request still answers, because a page that cannot be audited
is not a reason to refuse the change.

When the live file reaches 5 MB it is moved to `panel-audit.jsonl.1` before the
append (replacing an older rotated copy), so the trail stays bounded without a
scheduler. Rotation is best effort: a refused move leaves the line to append to
the live file, and the next write tries again.

`PanelAudit.Recent(count)` returns up to 500 rows, newest first, reading the live
file and then the rotated copy. A line that is not valid JSON is skipped instead
of failing the read. `GET /api/journal/panel?count=N` serves the same rows to
the `/journal` page, which shows the newest 15 in a **Panel actions** section
under the content trail. The route sits behind the Journal's GameMaster gate
(`KestrelHost.RequiredAccess` already names `/api/journal/`).

Since 2026-12-18 `KestrelHost.AuthorizeAsync` also records a signed-in request
with an unsafe method whose `X-CSRF-Token` is missing or wrong, before the API
runs: outcome `refused`, summary `Missing or invalid CSRF token.` The token is
never written to the file. A request with no session is refused with `401` as
before and writes no line; the public sign-in and registration forms have no
session to check. See [web-security.md](web-security.md) for the token itself.

## Decisions

- **A summary built from named values, not a redacted request body.** Redaction
  reads the password in order to remove it, and one missed field name writes a
  secret to disk. `Record` never receives the body, so a password cannot enter the
  file.
- **The config value is not recorded.** The summary is the file and the key. The
  file holds `Discord.token`'s neighbours and an agent token is read from a file
  beside them, so the value is not worth the risk of writing it down.
- **JSONL, not a table in the audit page.** `ContentAudit` already uses a JSONL
  trail per month, and one more file with the same shape is one more thing an
  operator can `grep`.
- **Its own file, not `content-audit.jsonl`.** The content audit is read by the
  Journal page and its revision fields mean something there. Mixing a sign-in into
  that stream would make both readers skip entries.
- **One rotated copy at 5 MB, not one file per month.** The content audit splits
  by month because its rows are tied to revisions; a sign-in has no month-shaped
  meaning. One size limit and one `.1` file keep the disk use bounded with no
  clock check, and two files are what `Recent` reads. The rejected alternative was
  a monthly split like `ContentAudit`, which adds a time rule for no reader gain.
- **Reader on `/journal`, behind the existing Journal gate.** The panel audit is
  read beside the content trail it already shows. A new page would repeat the
  sign-in, the sidebar and the gate. The rejected alternative was a separate
  Owner-only page; the rows name staff actions and account names, which is the
  Journal's own rank (`GameMaster`).

## Rejected alternatives

- **One line per panel request, including reads.** Most of the panel is polling:
  the feed every two seconds, the spawn manager twice a second. The file would be
  mostly "somebody looked".
- **Printing to the console only.** The shard feed holds 500 lines in memory and
  the console file only exists on a service install, which is the gap this closes.
- **Auditing through `ContentAudit.Record`.** It requires a kind, an id and two
  revisions, which a sign-in does not have.
- **A second logger class with levels and sinks.** The panel needs one line and
  one file; `Console.WriteLine` and `ExceptionLogging` already own the other
  channels.

## Verification

- **Built 2026-12-14:** `dotnet build NexusUO.sln -v q` → 0 warnings, 0 errors.
- **A refused sign-in, seen 2026-12-14** on the running shard:

  ```json
  {"at":"2026-12-14T05:53:18Z","actor":"no-such-account","from":"::ffff:127.0.0.1","method":"POST","path":"/api/auth/login","outcome":"refused","summary":"Invalid account or password."}
  ```

  The address arrived as `::ffff:127.0.0.1` because Kestrel listens on the IPv6
  socket and maps the IPv4 caller, which is what `RemoteIpAddress` reports.
- **The file is created by the first line**, so no directory step is needed after
  a fresh clone.
- **Console and register rows, seen in the live file.** `Saves/Crucible/panel-audit.jsonl`
  holds `{"at":"2026-12-17T17:36:11Z","actor":"Cron949","from":"::ffff:127.0.0.1","method":"POST","path":"/api/console/run","outcome":"ok","summary":"Events list"}`
  and two `refused` rows for `/api/auth/register`. **Not seen in the live
  file:** a row from `/api/config/save`, `/api/backups/keep` or
  `/api/backups/restore`, and an `ok` register row.
- **A password change, seen 2026-12-17** on the running shard: the Account page
  route wrote `{"at":"2026-12-17T07:31:09Z","actor":"HeadlessPlayer","from":"127.0.0.1","method":"POST","path":"/api/auth/password","outcome":"refused","summary":"Current password is incorrect."}`
  and, after a valid change on the earlier build, `"outcome":"ok","summary":"changed account password"`.
  The password itself is not in either line. The 2026-12-17 later build adds the
  session counts to that summary (`changed account password; signed out N web
  session(s) and kicked N game session(s)`) and records `/api/auth/register` as
  `ok` or `refused`; the two `refused` register rows were read from the live
  file, and no `ok` register row has been seen.
- **Not seen:** a `failed` outcome, which needs the disk to refuse a write.
- **CSRF refusal, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**;
  `dotnet test Server.Tests/Server.Tests.csproj --filter "WebSessionCookieTests" -v q`
  -> **3 passed, 0 failed**. On a copy world with a disposable Owner account
  `CsrfTester`, signed in over HTTP, `POST /api/config/save` without the header
  wrote `{"at":"2026-12-18T05:24:26Z","actor":"CsrfTester","from":"::ffff:127.0.0.1","method":"POST","path":"/api/config/save","outcome":"refused","summary":"Missing or invalid CSRF token."}`
  to the copy's `Saves/Crucible/panel-audit.jsonl`, and the same save with the
  page's token wrote `outcome: "ok"` with summary `Server.cfg: Name`. A wrong
  token wrote a second `refused` CSRF row. The copy was deleted and the live
  shard restarted; see [web-security.md](web-security.md) for the run.

## Known gaps and next step

- ~~**No reader.**~~ **Closed 2026-12-19:** `GET /api/journal/panel?count=N`
  and the **Panel actions** section on `/journal` show the newest rows from the
  live file and the rotated copy. Built and unit-tested 2026-12-19; not opened in a
  browser.
- ~~**No rotation.**~~ **Closed 2026-12-19:** the live file rotates to
  `panel-audit.jsonl.1` at 5 MB. Built and unit-tested 2026-12-19; not opened in a
  browser.
- ~~**No CSRF token.** The audit records a change, it does not prevent a forged
  one.~~ **Closed 2026-12-18:** every signed-in request with an unsafe method
  needs `X-CSRF-Token`; a missing or wrong token is refused with `403` and
  written down as `refused`. The public sign-in and registration forms still
  have no session and no CSRF token; see [web-security.md](web-security.md).
- **The summary of a console line is the whole line,** which is what a person
  typed and no more. A future command that takes a secret argument would need
  that row to build its own summary.
- **The live rows for a config save and a backup action are still unwitnessed.**
  The code calls `PanelAudit.Record` on `/api/config/save`, `/api/backups/keep`
  and `/api/backups/restore` (read in `ConfigApi.cs` and `BackupApi.cs`), but no
  such row was seen in the live `Saves/Crucible/panel-audit.jsonl` yet.
- **2026-12-19 changes.** The reader, rotation and Journal section were added
  with `PanelAuditTests`; the 2026-12-19 build and full test check at the end of
  this page passed. The journal page was not opened in a browser.
- **Next step:** sign in and save one config entry, plus one backup keep or
  restore request, then open `/journal` and read the Panel actions rows. The
  console row is already in the live file.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
