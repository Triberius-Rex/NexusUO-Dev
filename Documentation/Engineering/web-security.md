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
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `ApplySecurityHeaders`, `ContentSecurityPolicy`, `CreateScriptNonce`, `AddScriptNonce`, the CSRF check in `AuthorizeAsync`, `AddCsrfToken` and `CsrfFetchScript`, and the `WebSessions.LoadFromDisk()` call in `Start` |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSession` (`Hash`, `ExpiresUtc`, `HardExpiresUtc`), `WebSessions.Create/Find/Remove/LoadFromDisk/RemoveAllForUser`, `CsrfToken`, `ValidateCsrf`, `IsTrustedOrigin`, `MaxStoredSessions`, `SessionAccount`, `AccountResolver` |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | The password change route checks `LoginThrottle`, kicks matching game connections, calls `WebSessions.RemoveAllForUser`, then clears its cookie; the `Origin`/`Referer` check (`IsAllowedOriginAsync`) on `/api/auth/login` and `/api/auth/register`; the Owner-only `POST /api/auth/signout-all` route (`HandleSignOutAllAsync`) |
| `Server/Crucible/Frameworks/Kestrel/SessionStore.cs` | The file: `Read`, `Write` (capped at `WebSessions.MaxStoredSessions`), `Hash`, `FilePath`, `RootOverride` |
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
| `Content-Security-Policy` | `default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'nonce-<per-answer>'; connect-src 'self'; font-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'` |

Scripts need the per-answer nonce, not `'unsafe-inline'`. `HandleRequestAsync`
makes a fresh 16-byte random nonce (`CreateScriptNonce`) for every answer and
puts it in `script-src`. Before the page is written, `AddScriptNonce` adds
`nonce="..."` to every `<script` open tag in the delivered HTML, including the
block `AddCsrfToken` injects and the mobile bar. A script that arrives without
the nonce - for example one injected from player-supplied text - does not run.
The pages were checked: all 33 script tags are plain `<script>` blocks and no
page uses an inline event-handler attribute such as `onclick`, which a nonce
cannot cover. Styles keep `'unsafe-inline'` because a style block cannot run
script. Nothing in the pages loads from another host, so `'self'` costs
nothing today.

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
- The file is capped at `WebSessions.MaxStoredSessions` (128) rows.
  `SessionStore.Write` keeps the rows with the latest `ExpiresUtc` and drops
  the rest; `LoadFromDisk` applies the same cap when it reads an older, larger
  file, and marks the extras as dropped so the file is rewritten. One row is
  one signed-in browser, so a normal panel has a handful.

`Scripts` owns the account table and `Server` cannot reference it, so the lookup
is a `Func<string, SessionAccount>` that Scripts registers. While the delegate
is null, `LoadFromDisk` writes a warning and leaves the file untouched; it never
drops every row because it could not read the accounts.

Writes are atomic: the JSON goes to `web-sessions.json.tmp` and is moved over the
real file. A failed write is one console line and the session still works in
memory, which is the behaviour before this file existed.

### CSRF tokens

Every signed-in page carries a per-session CSRF token in a `<meta name="csrf-token">` tag, and the inline script beside it wraps `window.fetch` so every same-origin request whose method is not `GET`, `HEAD` or `OPTIONS` sends `X-CSRF-Token`. The host puts the meta tag and script after the page's `<meta charset>` tag, so a browser still finds the charset inside its first 1024 bytes. The wrapper skips a cross-origin URL; the policy already refuses one, and the skip keeps the token from leaking if a page later tries.

`KestrelHost.AuthorizeAsync` checks that header before `IsPublic` for any request that has a valid session. A missing or wrong value gets `403` with `{"ok":false,"error":"The CSRF token is missing or stale. Reload the page and try again."}` and one `PanelAudit` line with outcome `refused` and summary `Missing or invalid CSRF token.` The check runs before `IsPublic`, so the public `/api/auth/` routes are covered when the caller is signed in: sign-out, the password change and the account creation flow use the token too. A visitor with no session, such as the sign-in and Create Account forms, has no session token and is left to the route.

The token is derived, not stored: `WebSessions.CsrfToken` is `SessionStore.Hash("crucible-csrf:" + session.Hash)`. `ValidateCsrf` compares it with `CryptographicOperations.FixedTimeEquals`. A session restored from `web-sessions.json` already has its `Hash`, so it gets the same token its page is served, and the session file format does not change. The token is 64 lowercase hex characters. The fetch wrapper leaves an existing `X-CSRF-Token` alone, so a page can still set its own.

### Origin check on the public forms

The sign-in and registration forms run before a session exists, so they carry no
CSRF token. `WebAuthApi.HandleLoginAsync` and `HandleRegisterAsync` call
`IsAllowedOriginAsync`, which asks `WebSessions.IsTrustedOrigin` before the body
is read or a password is checked. The check compares the `Origin` header with
the request's `Host` header; when `Origin` is absent it compares `Referer`
instead. A value for another host or port, a malformed URL and the literal
`null` (a sandboxed frame or a `data:` URL) are refused with `403` and body
`{"ok":false,"error":"Cross-site requests are not allowed here."}`, plus a
`PanelAudit` `refused` row with summary `cross-origin request refused`. A
request that carries neither header is allowed: browsers send `Origin` on a POST,
so a browser form cannot omit it, while curl and tests send neither.

### Signing an account out everywhere

`POST /api/auth/signout-all` with body `{"username":"Name"}` requires a signed-in
Owner session (the host's CSRF check already covers unsafe signed-in requests).
The route calls `WebSessions.RemoveAllForUser` and answers
`{"ok":true,"removed":N}`. A lower rank gets `403` and a `refused` audit row.
The Owner's `/accounts` page (`accounts.md`) lists the accounts and has one
**Sign out everywhere** button per row that posts to this route; the list itself
comes from `GET /api/auth/accounts`.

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
- **A nonce on every script tag rather than `'unsafe-inline'`.** The host
  already rewrites each page to inject the CSRF block, so rewriting `<script`
  tags there costs one regular expression and needs no per-page edit. The pages
  have no inline event-handler attributes, so no page had to change. The
  rejected alternative was a per-page nonce placeholder, which would have
  touched all 21 page files and could be forgotten on a new one.
- **Allow a public form post with neither `Origin` nor `Referer`.** A browser
  sends `Origin` on every POST, so a browser form cannot omit it; curl and the
  tests send neither. Refusing the empty case would break scripted sign-in
  without stopping a form the browser already labels.
- **Cap the session file at 128 rows.** One signed-in browser is one row, so
  the cap is far above a normal panel and stops a stuck client or script from
  growing the file. When it is reached, the soonest-to-expire rows go first.
- **One Owner route for signing an account out everywhere.** The password change
  already removes every session for its own account; an Owner needs the same for
  any account after a ban or a lost laptop. The route sits in `WebAuthApi` with
  the other session routes and checks Owner itself because `/api/auth/` is
  public. The Owner's `/accounts` page (`accounts.md`) carries the **Sign out
  everywhere** button that posts to this route.
- **`X-Frame-Options` beside `frame-ancestors`.** The policy alone is ignored by
  an old browser, and the header alone does not stop `<iframe srcdoc>` tricks in
  a modern one.
- **Derive the CSRF token from the session hash.** A separate stored token would
  add a field to `web-sessions.json` and an upgrade path for existing sessions.
  The session hash is already secret to the browser (the cookie is HttpOnly) and
  already survives a restart, so the derived token needs neither.
- **One fetch wrapper in the page, not one header line per request.** The pages
  keep their own `fetch` calls, including the logout call on every page. Wrapping
  `fetch` once in the HTML the host already edits covers all of them and every
  route added later. It skips cross-origin URLs so the token stays on this host.
- **Check in the host, not in each API.** A route that forgets its own check is
  one rename away from being open. The host sees every request before the API
  does, so one rule covers the content saves, config, backups, the command box,
  the spawn manager and the signed-in auth routes.
- **`X-CSRF-Token` on every unsafe method, not only `POST`.** The panel uses
  `POST` today, but a future `PUT` or `DELETE` is covered by the same rule.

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
- **Rejecting requests with no `Origin` and no `Referer`.** Rejected because
  scripted clients send neither, and a browser POST always carries `Origin`.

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
- **CSRF tokens, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**.
  `dotnet test Server.Tests/Server.Tests.csproj --filter "WebSessionCookieTests" -v q`
  -> **3 passed, 0 failed**. The new test
  `CsrfTokenIsStableAndBoundToTheSession` proves that the token is stable for a
  session, differs between two sessions, accepts its own session's token and
  refuses another session's token, an empty token and a null session.
  On the restarted live shard (web ports 5000/5001), `GET /login` still returned
  all four security headers, a signed-out `/login` carried no `csrf-token` meta
  tag, and a signed-out `POST /api/config/save` still answered `401` with
  `Not signed in.`
- **CSRF tokens on a copy world, 2026-12-18.** A temp copy at
  `%LOCALAPPDATA%\Temp\nexusuo-csrf-check` held the root runtime files, `Config`
  (without token files), `Data`, `Encyclopedia`, `Spawns`, `Server/Crucible/Pages`,
  `runtimes` and `Saves` without `Accounts`; in the copy only, `Server.cfg` used
  `Port=2594`, `Kestrel.cfg` used `HttpsPort=0`, and `Agent.cfg` and the two
  `AutoSave.cfg` switches were off. The live shard was stopped first, so the
  copy used web port 5000. A disposable Owner account `CsrfTester` was created
  through the `This server has no accounts.` console prompt; no workspace account
  file was read or changed.
  Signed in over HTTP: `POST /api/auth/login` answered `200` with
  `accessLevel: Owner`; `GET /config` carried
  `<meta name="csrf-token" content="<64 hex>">` and the fetch wrapper;
  `POST /api/config/save` without the header answered `403` with
  `The CSRF token is missing or stale. Reload the page and try again.` and the
  copy's `Saves/Crucible/panel-audit.jsonl` got a `refused` row for
  `/api/config/save` with summary `Missing or invalid CSRF token.`; the same save
  with `X-CSRF-Token` answered `200 ok`, wrote `Name=NexusUO CSRF Copy` into the
  copy's `Config/Server.cfg`, and logged an `ok` row; a wrong 64-zero token
  answered `403` and logged another `refused` row. The copy was stopped with
  `shutdown.request` and deleted; the live shard was restarted on port 2593.
  **Not seen:** a browser running the wrapper, because the requests were sent
  with curl; the fetch wrapper's script execution is still unexercised. The
  signed-in check used `/api/config/save`; the content, backup, command-box and
  auth routes share the same host check but were not called signed-in on the
  copy.
- **Review pass, 2026-12-18.** The injected block moved from just after `<head>`
  to just after `<meta charset>` for the 1024-byte encoding rule. The wrapper
  now skips cross-origin URLs, uses `Object.assign` for the init copy, and the
  host reads the session once per request instead of twice. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**;
  `dotnet test Server.Tests/Server.Tests.csproj --filter "WebSessionCookieTests" -v q`
  -> **3 passed, 0 failed**. A second copy-world run with a fresh Owner account
  saw `GET /config` serve `<meta charset="UTF-8">` on line 4 and the CSRF token
  on line 5; `POST /api/config/save` without the header answered `403` and wrote
  the `refused` audit row, and with the token answered `200 ok` and rewrote the
  copy's `Config/Server.cfg`. The wrapper text extracted from the page parsed
  with Bun `new Function` (`bun_parse=ok`) and a mock DOM test confirmed a
  same-origin POST gets the token, a `GET` is unchanged, and a cross-origin POST
  gets no options (`wrapper_test=ok`). A real browser has still not run it.

- **Edited 2026-12-19, not yet built or tested when this note was written.**
  Added: the per-answer script nonce in the CSP header and `AddScriptNonce` over
  the delivered HTML; the `Origin`/`Referer` check on `/api/auth/login` and
  `/api/auth/register`; the `WebSessions.MaxStoredSessions` (128) cap in
  `SessionStore.Write` and `LoadFromDisk`; and the Owner-only
  `POST /api/auth/signout-all` route. Tests added in `WebSessionCookieTests` and
  `WebAccessRulesTests`: `TrustedOriginMatchesTheRequestHost`,
  `SessionFileKeepsAtMostTheCapAndDropsSoonestToExpire`,
  `ScriptNonceIsAddedOnlyToScriptOpenTags`,
  `OwnerCanSignOutEveryWebSessionForOneAccount`,
  `NonOwnerCannotSignOutAnotherAccountsWebSessions` and
  `CrossSiteSignInIsRefusedBeforeTheBodyIsUsed`. **Not seen in a browser:** a
  page under the nonce policy. The build and focused test results are recorded
  by the main change that carries this edit.

- **Accounts page, edited 2026-12-19, not yet built or tested when this note
  was written.** Added `Server/Crucible/Pages/accounts.html` served at `/accounts`
  for Owner rank only, with `GET /api/auth/accounts` (name, rank, in-game flag;
  no password, address or character data) and a **Sign out everywhere** button per
  row. `/accounts` and `/api/auth/accounts` are gated at
  `WebSessions.OwnerMinimumAccess` in `KestrelHost.RequiredAccess`, and the list
  route repeats the rank check because `/api/auth/` is public. Tests added in
  `WebAccessRulesTests`: `AccountsPageIsOwnerOnly`, `AccountListIsForOwnersOnly`
  and `WebNewPasswordMustDifferFromTheAccountName`. The sidebar gains an
  **Accounts** entry under Operations on every page that has the sidebar; it is
  hidden for lower ranks by `HideInaccessibleLinks`.

## Known gaps and next step

- **A nonce covers scripts, not script built as text.** `AddScriptNonce` matches
  every `<script` open tag in the served HTML. A future page that uses an inline
  event-handler attribute such as `onclick` would be blocked by the policy and
  needs an event listener instead. No page uses one today.
- **The origin check trusts the `Host` header.** A reverse proxy that rewrites
  `Host`, or an `Origin` that names the public name while `Host` names the
  backend, will be refused. Set the proxy to preserve the public host; the panel
  does not read `Forwarded` headers.
- **The fetch wrapper needs JavaScript.** A scripted client that holds a session
  cookie and posts without the header now gets `403`. That is intended for the
  panel, and the agent bridge uses its own token and no session, so it is not
  affected.
- **Revocation is per session, with two account-wide paths.** The Account page
  password change kicks its game connections and removes every web session for
  the account (`accounts.md`); an Owner can sign every session for a named
  account out from the `/accounts` page, which lists the accounts and posts to
  `POST /api/auth/signout-all` (`accounts.md`). The next start still drops a
  demoted or banned account's sessions.
- **The session file is capped, not rotated.** Expired rows go at each prune, and
  more than 128 rows drop the soonest to expire. No separate rotation exists
  because the file holds only hashes of random tokens.
- **Next step:** one browser pass over `/spawn-manager`, `/config` and
  `/console` to confirm the nonce policy blocks nothing the pages need, then a
  sign-in and a restart to see a session restored.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
