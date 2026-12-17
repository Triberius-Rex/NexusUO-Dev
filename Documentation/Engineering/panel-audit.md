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
| `Server/Crucible/Core/PanelAudit.cs` | `Record`, the field list, the cleaning, the append |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | A successful sign-in, a refused one, a throttled one, an account creation (`/api/auth/register`) and a password change (`ok` or `refused`) |
| `Scripts/Crucible/Frameworks/Agent/CommandBoxApi.cs` | One line per `/api/console/run` |
| `Scripts/Crucible/Frameworks/Configuration/ConfigApi.cs` | One line per `/api/config/save` |
| `Scripts/Crucible/Frameworks/Kestrel/BackupApi.cs` | One line per keep and per queued restore |
| `Saves/Crucible/panel-audit.jsonl` | The file |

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
- **No rotation yet.** Nothing else rotates this file, and it gains a line only
  when a person acts, so it is small. The rule belongs with a retention decision,
  not with a new route.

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
- **Not seen:** a line from `/api/console/run`, `/api/config/save`,
  `/api/backups/keep` or `/api/backups/restore`. All four need a signed-in
  account, and the sign-in needs a game password.
- **A password change, seen 2026-12-17** on the running shard: the Account page
  route wrote `{"at":"2026-12-17T07:31:09Z","actor":"HeadlessPlayer","from":"127.0.0.1","method":"POST","path":"/api/auth/password","outcome":"refused","summary":"Current password is incorrect."}`
  and, after a valid change on the earlier build, `"outcome":"ok","summary":"changed account password"`.
  The password itself is not in either line. The 2026-12-17 later build adds the
  session counts to that summary (`changed account password; signed out N web
  session(s) and kicked N game session(s)`) and records `/api/auth/register` as
  `ok` or `refused`; those new rows were not read back from the file for this pass.
- **Not seen:** a `failed` outcome, which needs the disk to refuse a write.

## Known gaps and next step

- **No reader.** The file is read by hand. A filtered view belongs on `/journal`
  beside the content trail, which already names accounts and ids.
- **No rotation.** One file per month, the way `ContentAudit` does it, is the next
  step if it grows.
- **No CSRF token.** The audit records a change, it does not prevent a forged
  one.
- **The summary of a console line is the whole line,** which is what a person
  typed and no more. A future command that takes a secret argument would need
  that row to build its own summary.
- **Next step:** sign in and run one console line and one config save, then read
  the two rows. That is the check that the two hooks sit on the paths a page
  actually uses.
