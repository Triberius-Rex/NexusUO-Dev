# Web security headers and sessions

## Purpose and the problem it solves

Two gaps in the web panel, both found while comparing our tree with UOJS on
2026-12-13 and accepted for building on 2026-12-14.

1. **The panel could be framed.** A search of `Server/Crucible` for
   `X-Frame-Options`, `Content-Security-Policy`, `X-Content-Type-Options` and
   `Referrer-Policy` found nothing, and only a handful of routes set
   `Cache-Control: no-store` by hand. Any site could put `/config` or
   `/console` in a frame, and a GM could click what the other site drew.
2. **Every rebuild signed everybody out.** `WebSessions` held its sessions in
   one `ConcurrentDictionary` and nothing wrote them down, so a restart that
   took five seconds also ended every staff member's 12-hour session.

## File map

| File | Owns |
| --- | --- |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `ApplySecurityHeaders`, `ContentSecurityPolicy`, and the `WebSessions.LoadFromDisk()` call in `Start` |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSession` (`Hash`, `ExpiresUtc`, `HardExpiresUtc`), `WebSessions.Create/Find/Remove/LoadFromDisk/RemoveAllForUser`, `SessionAccount`, `AccountResolver` |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | The password change route checks `LoginThrottle`, kicks matching game connections, calls `WebSessions.RemoveAllForUser`, then clears its cookie |
| `Server/Crucible/Frameworks/Kestrel/SessionStore.cs` | The file: `Read`, `Write`, `Hash`, `FilePath`, `RootOverride` |
| `Scripts/Crucible/Frameworks/Kestrel/WebSessionAccounts.cs` | `Initialize` registers the account lookup; the lookup itself |
| `Server.Tests/WebSessionCookieTests.cs` | The cookie's `Secure` flag over TLS, over plain HTTP and with a spoofed proxy header |
| `Saves/Crucible/web-sessions.json` | The sessions that survive a restart |

## How it works

### The headers

`ApplySecurityHeaders` runs as the first statement of `HandleRequestAsync`, so
every answer carries them, including the plain HTTP `308` redirect and every
`401`/`403` refusal.

| Header | Value |
| --- | --- |
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `no-referrer` |
| `Content-Security-Policy` | `default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; connect-src 'self'; font-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'` |

`'unsafe-inline'` is the one concession, and it is deliberate: every page keeps
its script and its style in a `<style>` or `<script>` block inside the page. A
nonce would mean generating a token per answer and editing every page to carry
it; there is no build step that could inject one. Nothing in the pages loads
from another host, so `'self'` costs nothing today.

Framing is refused twice because two generations of browser read two different
things: `X-Frame-Options` for the old one and `frame-ancestors` for the current
one.

### The sessions

A session is still one `WebSession` in `_sessions`. What changed:

- The dictionary is keyed by **`Hash`, the SHA-256 hex of the token**, not by the
  token. The token itself lives only long enough for `Attach` to put it in the
  cookie.
- Two timeouts. `ExpiresUtc` is the idle timeout: each request pushes it out 12
  hours. `HardExpiresUtc` is `CreatedUtc + 7 days` and no request extends it, so
  a copied cookie stops working a week after it was issued.
- `Create`, `Remove`, `Prune` and every tenth minute of use call `Persist`,
  which writes `Saves/Crucible/web-sessions.json`:

  ```json
  {
    "version": 1,
    "sessions": [
      {
        "hash": "9f2c...",
        "username": "BuffyStaff",
        "createdUtc": "2026-12-14T05:52:52.0000000Z",
        "expiresUtc": "2026-12-14T17:52:52.0000000Z"
      }
    ]
  }
  ```

- `LoadFromDisk` runs in `KestrelHost.Start`, after `World.Load` has filled the
  account table and before the first request. A row is kept when both timeouts
  hold and the account still exists and is not banned. It is dropped when the
  account is gone, and the file is rewritten only when something was dropped.
- The rank is **not** stored. `LoadFromDisk` asks `AccountResolver`, which
  `WebSessionAccounts.Initialize` sets at start up, and takes `AccessLevel` from
  the account. A demotion, a ban or a deleted account therefore ends the session
  at the next start instead of outliving it.
- `RemoveAllForUser` removes every session for one username and persists the file.
  The Account page's password change route checks the shared `LoginThrottle`,
  kicks matching game connections, calls it, then clears the cookie
  (`accounts.md`).

`Scripts` owns the account table and `Server` cannot reference it, so the lookup
is a `Func<string, SessionAccount>` that Scripts registers. While the delegate
is null, `LoadFromDisk` writes a warning and leaves the file untouched; it never
drops every row because it could not read the accounts.

Writes are atomic: the JSON goes to `web-sessions.json.tmp` and is moved over the
real file. A failed write is one console line and the session still works in
memory, which is the behaviour before this file existed.

## Decisions

- **Hash the token, never store it.** The file sits in `Saves/`, which the world
  backup copies and an operator may copy elsewhere. A copy that held tokens is a
  set of working sessions; a copy that holds hashes is not.
- **Read the rank from the account, not from the file.** The alternative, storing
  `accessLevel` beside each row, is one field less work and makes a demotion
  invisible until the stored value expires.
- **Idle and absolute timeouts.** A sliding timeout alone means a stolen cookie
  that is used every few hours never expires. Seven days is the ceiling.
- **Write on the tenth minute of the idle timeout, not on every request.** Every
  page load would otherwise do a disk write for a value that is only used at the
  next boot.
- **A JSON file, not a database and not the world save.** One file of a few
  hundred bytes, written by one process. A second store with its own lifecycle
  would be the first thing to drift, and `Saves/` already has one owner.
- **`'unsafe-inline'` rather than a nonce.** A nonce is stronger and needs a
  change in every page and in every place that serves one. When a page gains a
  build step, moving to a nonce is the improvement.
- **`X-Frame-Options` beside `frame-ancestors`.** The policy alone is ignored by
  an old browser, and the header alone does not stop `<iframe srcdoc>` tricks in
  a modern one.

## Rejected alternatives

- **A session cookie with no server state** (signed claims in the cookie). It
  needs a signing key on disk, a rotation story for that key, and it cannot
  revoke a session before it expires. The dictionary plus a file already answers
  "who is signed in".
- **Keeping sessions in memory and accepting the sign-out.** It is what the code
  did, and it is what a rebuild costs every staff member.
- **Storing the token in the file to keep the dictionary key.** Rejected for the
  reason above.
- **`Strict-Transport-Security`.** A browser that remembers it for this host
  cannot be talked back out of it, and the panel is reached over plain HTTP by
  default in a fresh install. It belongs with a decision about TLS on this shard,
  not with a header pass.

## Verification

- **Built 2026-12-14:** `dotnet build NexusUO.sln -v q` → **0 warnings, 0
  errors**. An earlier build failed with 11 errors: the panel-audit file had been
  put in the namespace `Server.Crucible.Core`, which shadows `Server.Core` in
  every file under `Server.Crucible` (`CS0234` on `BaseDirectory`, `Slice`,
  `StartTime`). The namespace moved to `Server.Crucible.Audit`. The same trap hit
  `Server.Crucible.Frameworks.Kestrel.Accounts`, which shadowed
  `Server.Accounting.Accounts`; it is now `...Kestrel.Sessions`.
- **Tests, 2026-12-14:** `dotnet test Server.Tests/Server.Tests.csproj --filter
  "WebSessionCookieTests|WebAccessRulesTests|ConfigEditorTests|BackupRetentionTests"`
  → `Passed! - Failed: 0, Passed: 23`. The cookie test also proves `Create` does
  not touch the disk when `Core.BaseDirectory` is null, which is the test case.
- **Base-directory fix, 2026-12-17:** `Application/NexusUO.cs` assigns
  `Core.Assembly` before `WorldLock.Acquire()`, so the first `Core.BaseDirectory`
  read no longer caches an empty path and `SessionStore.Root` resolves to
  `Saves/Crucible`. Built with the shard stopped: `dotnet build NexusUO.sln -v q`
  -> 0 warnings, 0 errors; focused `Server.Tests` run -> 35 passed, 0 failed.
  **Not seen live:** a boot that restores a web session from the file.
- **Headers, seen 2026-12-14** on the running shard (PID 20520):
  `curl -sk -D - https://127.0.0.1:5001/login` answered `HTTP/1.1 200 OK` with
  all four headers, and the policy text above.
- **The gate, seen the same day:** `/config` → `302`, `/api/backups/list` → `401
  {"ok":false,"error":"Not signed in.","login":"/login"}`.
- **Not seen:** a session restored from the file. That needs a successful sign-in,
  which needs a game account password; `Saves/Accounts/accounts.xml` is off
  limits, so the user has to check it. The check is: sign in, rebuild and restart,
  sign nothing again, and read the `KestrelHost: 1 web session(s) restored from
  ...` line in the boot log.
- **Not seen:** a page rendered under the new policy. A blocked script shows as a
  dead button, so the first browser visit wants one click on a panel that runs
  script, such as `/spawn-manager` or `/config`.

## Known gaps and next step

- **The policy allows every inline script in the page.** A page that prints
  player-supplied text into an inline script would be a hole the policy cannot
  see. The fix is a nonce, or no inline JSON.
- **No CSRF token still.** `SameSite=Lax` is the only protection on the save
  routes; the content audit page records this as its own gap.
- **Revocation is per session, with one account-wide path.** The Account page password change
  kicks its game connections and removes every web session for the account with
  `WebSessions.RemoveAllForUser` (`accounts.md`). There is no separate administrator "sign this account out
  everywhere" action; the next start drops a demoted or banned account.
- **`web-sessions.json` is not rotated or capped.** A row is removed on logout
  and at expiry, so it stays small; a check on the row count is cheap if it ever
  matters.
- **Next step:** one browser pass over `/spawn-manager`, `/config` and
  `/console` to confirm the policy blocks nothing the pages need, then a sign-in
  and a restart to see a session restored.
