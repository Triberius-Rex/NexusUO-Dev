# Account passwords

## Purpose

An account password must be expensive to guess from the account file. Before
this change the shard stored a single fast hash of the password, so a stolen
`Saves/Accounts/accounts.xml` could be attacked at billions of guesses per
second on a graphics card, and two accounts with the same password stored the
same value.

The shard now stores a salted, stretched hash: PBKDF2-SHA256, 210,000
iterations, a 16 byte random salt per password. The salt makes every stored
value unique. The iteration count makes each guess cost about 70 ms of CPU
instead of one hash.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Accounting/Account.cs` | `PlainPassword`, `_MD5Password`, `_SHA1Password`, `_SHA512Password`, `_Pbkdf2Password`; `SetPassword`; `CheckPassword`; `HashMD5`, `HashSHA1`, `HashSHA512`, `HashPbkdf2`, `CheckPbkdf2`; the `password` / `cryptPassword` / `newCryptPassword` / `newSecureCryptPassword` / `pbkdf2Password` XML elements in the load switch and in `Save` |
| `Scripts/Accounting/AccountHandler.cs` | `enum PasswordProtection` and `ProtectPasswords`, read once at start up from `Accounts.ProtectPasswords`; `MinimumPasswordLength` (8) and `IsPasswordLongEnough`, used by account creation and password-change entry points; `WebAccountCreationEnabled`, `AutoAccountCreation` and `RegisterAccount` for WebUX account creation |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | Web sign in, sign out, account registration at `/api/auth/register` and the signed-in password change route `/api/auth/password`; `IsAcceptableNewPassword` (length, printable, not the account name); checks the current password on the game thread, calls `Account.SetPassword`, removes all web sessions and kicks game connections; the Owner-only `GET /api/auth/accounts` list and `POST /api/auth/signout-all` |
| `Server/Crucible/Pages/account.html` | The Account page form: current password, new password, confirmation |
| `Server/Crucible/Pages/accounts.html` | The Owner's Accounts page: names, ranks, in-game flag and a Sign out everywhere button per account |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Serves `/accounts` and gates it, with `/api/auth/accounts`, at `WebSessions.OwnerMinimumAccess` |
| `Server/Crucible/Pages/register.html` | The public Create Account form: account name, password, confirmation |
| `Server/Crucible/Pages/login.html` | The sign-in card, with the `Create an account` link the host removes when registration is off |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSessions.RemoveAllForUser`, which removes every session for one account |
| `Config/Kestrel.cfg` | `Kestrel.WebAccountCreation`: `True` uses the WebUX form, `False` uses old game-login creation |
| `Config/Accounts.cfg` | `ProtectPasswords`, `AutoCreateAccounts`, and the login and registration limits with their comments |
| `Server/LoginThrottle.cs` | Per-address failed sign-in count shared by the game and web sign-in paths |
| `Server/RegistrationThrottle.cs` | Per-address web registration attempt limit; `IsLocked` and `RecordAttempt` |
| `Server.Tests/*.cs` | the tests that pin this behaviour: `AccountPasswordTests`, `LoginThrottleTests`, `RegistrationThrottleTests`, `WebSessionCookieTests` |

Callers of `SetPassword` and `CheckPassword`:

- `AccountHandler`: game client login, game account creation when `AutoAccountCreation` is on, and `RegisterAccount` from the WebUX registration form.
- `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs`: web sign in (`ValidateAccount`), account registration (`RegisterAccount`) and the Account page password change (`ChangePassword`).
- `Scripts/Services/RemoteAdmin/PacketHandlers.cs:177` and `Network.cs:190`.
- `Scripts/Gumps/AdminGump.cs:2377`: a staff member sets another account's password.
- The `[password` command, only when `PasswordCommandEnabled=True`.

## How it works

`PasswordProtection` has five values: `None`, `Crypt`, `NewCrypt`,
`NewSecureCrypt`, `Pbkdf2`. `AccountHandler.ProtectPasswords` is the one the
shard writes. An account stores exactly one password field, the one for the mode
it was written in, and `Save` writes only the field that is not null.

The load switch picks a field in the order the configured mode prefers. Under
`Pbkdf2` an account is read as `pbkdf2Password`, then `newSecureCryptPassword`,
then `newCryptPassword`, then `cryptPassword`, then a plain password. An account
written under any older mode therefore still loads.

`CheckPassword` tries the fields in the order: plain, PBKDF2, MD5, SHA1,
SHA-512. It records which mode answered, and if that mode is not the configured
one it calls `SetPassword` with the plain password. That is the migration: an
account moves to the current mode on its next successful sign in, because a
successful sign in is the only moment the plain password exists.

The PBKDF2 record is one string:

```
pbkdf2-sha256$210000$<salt base64>$<hash base64>
```

The iteration count lives in the record, so `Pbkdf2Iterations` can be raised for
new passwords without invalidating old ones: `CheckPbkdf2` uses the count it
reads, not the constant.

### Minimum password length

`AccountHandler.MinimumPasswordLength` is 8 and `IsPasswordLongEnough`
returns the message used by every interactive entry point:

- game accounts created at login in `AccountHandler.CreateAccount` (only when `Kestrel.WebAccountCreation=False` and `Accounts.AutoCreateAccounts=True`),
- the `[Password` command when `Accounts.PasswordCommandEnabled` is on,
- adding an account and changing a password in `AdminGump`,
- creating or updating an account in RemoteAdmin's `UpdateAccount`,
- the console's first-owner `AccountPrompt`,
- the WebUX Create Account page through `POST /api/auth/register`,
- the WebUX Account page through `POST /api/auth/password`.

Both web forms use `WebAuthApi.IsAcceptableNewPassword`: at least 8 characters,
printable ASCII only, and not the account name itself. The name rule is the same
`AccountHandler.IsPasswordDifferentFromName` the game entry points use.

`Account.SetPassword` itself is not gated: the loader's `"empty"` placeholder,
legacy accounts and test fixtures use shorter values, and sign-in must keep
working for accounts created before the rule. A short password is refused on
creation or change, not on sign-in.

The WebUX Account page also requires printable ASCII characters (0x20-0x7E)
in a new password; the game account creation paths apply the same character
rule.

## Account creation and password changes

`Kestrel.WebAccountCreation` in `Config/Kestrel.cfg` chooses where new accounts
come from:

- `True` (shipped): `/register` and `POST /api/auth/register` are public, and the
  sign-in page links to the form. The game client does not create an account at
  login, even when `Accounts.AutoCreateAccounts=True`. `AccountHandler.RegisterAccount`
  applies the same empty-name, forbidden-character, printable-character,
  eight-character and `Accounts.AccountsPerIp` rules as `CreateAccount`, creates
  the account on the game thread, records the address with `LogAccess`, and
  returns it. The route signs the new account in with a `WebSession` and audits
  the result.
- `False`: `/register` is not public (`KestrelHost.IsPublic` returns false and
  the page switch serves `notfound.html`), the sign-in link is removed by
  `KestrelHost.ApplyRegistrationLink`, `POST /api/auth/register` answers `403`,
  and game login uses the old path: `Accounts.AutoCreateAccounts` decides
  whether an unknown name is created by `CreateAccount`.

The register page is public without a session. `/login`, `/signin`,
`/favicon.ico`, `/css/*` and `/api/auth/*` were already public;
`/api/auth/register` checks the switch itself because the whole `/api/auth/`
prefix bypasses `AuthorizeAsync`.

`POST /api/auth/register` also checks `RegistrationThrottle` after the firewall
check and before `GameThread.Run`. Three attempts from one address are allowed
in one hour (`Accounts.RegistrationLimit`, `Accounts.RegistrationCooldown` in
`Config/Accounts.cfg`); a fourth answers `429` with `Too many account
registrations from this address. Try again in N minute(s).` and writes a
`refused` panel-audit line. Every request that passes the local name and
password checks counts, whether it succeeds or is refused; a try while locked
does not extend the lock.

`POST /api/auth/password` checks the address with the shared `LoginThrottle`
before crossing to the game thread and records a wrong current password as a
failed attempt. A successful password change calls
`WebSessions.RemoveAllForUser(username)` and `WebSessions.Clear(context)`, so
every web session for that account, including the one that made the change, is
removed from memory and `Saves/Crucible/web-sessions.json`, and the page redirects
to `/login`. On the game thread `ChangePassword` calls `KickGameSessions(username)`,
which finds every `NetState` whose `Account.Username` matches, sends the player a
message, and calls `NetState.Dispose()` like `[Kick`. The route answers
`{"ok":true,"relogin":true}` and records the number of web sessions signed out
and game sessions kicked.

## Decisions

- **PBKDF2-SHA256 rather than bcrypt or Argon2.** Both are better choices on
  paper, but neither ships with .NET; both need a package, and the project does
  not carry one for hashing today. PBKDF2 is in the base class library, is
  approved by NIST, and 210,000 iterations is the current OWASP figure for
  PBKDF2-SHA256.
- **A salt per password, not the account name.** The older modes hash
  `Username + password`, which keeps two accounts with one password apart but
  does nothing against a rainbow table built per account name. A random salt
  does both jobs, and it does not break when a name changes.
- **Parameters inside the record.** A bare hash would pin the iteration count
  forever. Carrying them lets a later change stay compatible.
- **Migration on sign in, not a batch rewrite.** A rewrite needs every plain
  password, and the shard does not have them. Sign-in migration needs nothing
  and needs no downtime.
- **The 256 character cut stays.** `HashMD5`, `HashSHA1` and `HashSHA512` cut the
  password at 256 characters before hashing, so a long password already means
  its first 256 characters. `HashPbkdf2` cuts at the same place, so a password
  keeps its meaning across the switch and a migrating account still verifies.
- **Constant time compare.** `CheckPbkdf2` ends in
  `CryptographicOperations.FixedTimeEquals`, so a wrong password cannot be
  narrowed down by timing.
- **Eight-character minimum, checked at entry points.** Long enough to stop
  empty and trivial passwords without making staff reset workflows painful;
  no complexity classes are required because the 256-character cut and a long
  passphrase already cover that better. The rejected alternative of enforcing
  in `SetPassword` would have broken the loader's `"empty"` fallback, test
  fixtures, and PBKDF2 migration of an old short-password account. The policy
  does not force existing accounts to change.
- **Config left able to roll back.** `Config/Accounts.cfg` ships `Pbkdf2`. Setting
  `NewCrypt` and restarting restores the old behaviour for any account that has
  not signed in since the switch, because its old field is still in the file.
- **The web form asks for the current password.** A session cookie proves
  sign-in, but requiring the current password stops a borrowed browser session
  from silently taking over the account. `POST /api/auth/password` checks the
  session itself because `/api/auth/` is public in `KestrelHost.IsPublic`,
  validates the confirmation, length and printable characters before crossing to
  the game thread, checks the shared `LoginThrottle` for the address, and calls
  `Account.SetPassword` inside `GameThread.Run`. Rejected alternative: trusting
  the session alone.
- **One switch in `Kestrel.cfg` for where accounts come from.**
  `Kestrel.WebAccountCreation` defaults to `True`: the public `/register` form is
  on and game-login auto creation is off. `False` restores the old method: the
  page and route are closed and `Accounts.AutoCreateAccounts` controls
  game-login creation again. Rejected alternative: changing
  `Accounts.AutoCreateAccounts` alone, which gives no way to disable the public
  form and leaves two settings that can contradict each other.
- **A registration rate limit, not an email check or captcha.** An email check
  needs an email address and delivery on the account, which the account store
  has never had; a captcha needs a third-party service or a challenge page and
  a new form field. A per-address attempt limit stops scripted account creation
  now without either. `Accounts.AccountsPerIp` remains a total cap and its
  shipped value stays 999, so the rate limit is what stops a script; a tighter
  total cap would block households behind one address.
- **A password change signs out everywhere.** Removing every web session for the
  account and kicking its game connections means an old cookie or a running
  client cannot keep access after the password changes. Rejected alternative:
  keeping the current session signed in, which leaves a stolen cookie working
  until its timeout.

Rejected: batch rehash of `accounts.xml` (no plaintext), salted SHA-512 (one
fast iteration, still cheap to attack), and leaving the mode at `NewCrypt` with
a note (nothing changes for a shard owner who never reads the note).

## Verification

- Built: `dotnet build NexusUO.sln --no-incremental -v q` -> 0 errors, 4
  warnings (the baseline `CS8632` x2 and `CA2022` x2).
- Round-trip check: `HashPbkdf2` and `CheckPbkdf2` were copied out of
  `Account.cs` by line range (791-868) into a scratch console project, so the
  text under test is the shipped text. Twelve checks, all pass:
  the record starts with `pbkdf2-sha256$210000$`; `secret` verifies; `wrong`
  fails; an empty password fails; two hashes of `secret` differ; a tampered
  hash fails; `not-a-record`, an empty string and a broken salt each return
  false without throwing; a record written with 1000 iterations verifies (the
  count comes from the record); a 300 character password verifies; and a 260
  character password also verifies against it, which is the 256 cut.
- Run on 2026-12-09: an existing account signed in first in the game client and
  then on the WebUX panel, both accepted, with the shard running throughout.
  That is the migration end to end. The first sign in loaded the account from its
  `newCryptPassword`, verified SHA-1, and `SetPassword` rewrote it as a PBKDF2
  record in memory. The second sign in verified that new record through
  `CheckPbkdf2`, so both the old-hash path and the PBKDF2 path answered for a
  real account.
- On disk: a manual world save at 03:25 rewrote `Saves/Accounts/accounts.xml`.
  `Accounts.Save` is subscribed to `EventSink.WorldSave`, so a manual save and an
  autosave both write every account through `Account.Save`, which writes the
  `pbkdf2Password` element for a migrated account. The file itself was not read,
  per the rule that account data stays out of the tooling; the element was for
  the owner to confirm.
- Tests, 2026-12-09: `dotnet test Server.Tests/Server.Tests.csproj` -> 7 passed,
  0 failed, 250 ms. `Server.Tests` is a new project in `NexusUO.sln`. It
  references `Scripts` (and through it `Server`) and never `Application`, so a
  test run does not write `NexusUO.exe` in the repository root and the shard may
  keep running. What the seven check:
  - PBKDF2 accepts its own password and rejects `Correct horse`, a trailing
    space and an empty string; the record splits into four parts titled
    `pbkdf2-sha256` with `210000` iterations.
  - The 256 character cut: a 266 character password verifies against the same
    first 256 and 270 characters, and fails when character 256 differs.
  - Migration: an account written under `NewCrypt` holds `_SHA1Password`; after a
    successful `CheckPassword` under `Pbkdf2` that field is null,
    `_Pbkdf2Password` holds a record, and the record answers for the same
    password.
  - Five failures lock an address and report more than nine minutes left; more
    tries do not unlock it; a second address stays free; a good password clears
    it; four failures, then a success, then four failures still do not lock.
  - The session cookie carries `Secure` over `https`, not over `http`, and not
    for a client that sends `X-Forwarded-Proto: https` while
    `Kestrel.TrustForwardedProto` is off.
  The tests run with no `Config/Accounts.cfg` beside them, so the values they
  check are the shipped defaults: five failures and ten minutes.
- On disk, confirmed: the repository owner opened
  `Saves/Accounts/accounts.xml` on 2026-12-09 and found the `pbkdf2Password`
  element on the signed-in account. That closes the loop: the record the shard
  wrote in memory is the record in the file. The tooling still does not read the
  file.

- **Built and tested, 2026-12-17.** `dotnet build NexusUO.sln -v q` -> 0 errors,
  0 warnings. `GapFixTests` and `AccountPasswordTests` -> 8 passed, including
  `PasswordPolicyRequiresEightCharacters` (null and 7 characters rejected, 8
  accepted). A rebuilt shard started and an existing account signed in on the
  web panel (200, Player).
- **Short-password rejection observed live, 2026-12-17.** A game login that tried
  to auto-create an account with a short password was refused, and the console
  printed `Login: 127.0.0.1: Account '<name>' not created, Password must be at
  least 8 characters.` No account was created. The RemoteAdmin rejection message
  was not exercised live.
- **Observed by the owner, 2026-12-17:** the admin gump refuses short passwords.
  The `[Password` command is not registered in this install
  (`Accounts.PasswordCommandEnabled=False`), so the game reports it as an
  invalid command; that is the shipped setting, not a fault.
- **Web password form built and run, 2026-12-17.** `dotnet build NexusUO.sln -v q`
  -> 0 warnings, 0 errors. `dotnet test Server.Tests --no-restore --filter
  "FullyQualifiedName~GapFixTests|FullyQualifiedName~AccountPasswordTests|FullyQualifiedName~WebAccessRulesTests"`
  -> 23 passed. On the rebuilt shard, `GET /account` with a Player session
  answered 200 and served `id="passwordForm"`, `href="/account"` and
  `Change Password`. `POST /api/auth/password` with no session answered 401;
  with a wrong current password answered 400 `Current password is incorrect.`;
  with a 5-character new password answered 400 `Password must be at least 8
  characters.`; with mismatched confirmation answered 400 `The new passwords do
  not match.`; with the correct current password and a temporary 8+ character
  password answered 200 `{"ok":true}`. The old password then answered 401 and
  the new one 200; the password was changed back and the original signed in
  again. The form itself was not clicked in a browser.
  `Saves/Crucible/panel-audit.jsonl` recorded `refused` with `Current password
  is incorrect.` and `ok` with `changed account password`; the console printed
  `[Web Auth] HeadlessPlayer changed the account password from 127.0.0.1.`
- **Account registration, Website label, password-change sign-out and the
  Kestrel switch, 2026-12-17 (later build).** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors. `dotnet test
  Server.Tests --no-restore --filter
  "FullyQualifiedName~GapFixTests|FullyQualifiedName~AccountPasswordTests|FullyQualifiedName~WebAccessRulesTests|FullyQualifiedName~WebSessionCookieTests"`
  -> 27 passed, including `RegistrationAppliesTheNameAndPasswordRules`,
  `RegistrationCreatesAnAccountWithTheGivenPassword` and
  `RemoveAllForUserSignsOutEverySessionForThatAccount`. On the rebuilt shard
  with `WebAccountCreation=True`: anonymous `GET /register` answered 200 with
  `id="registerForm"`; anonymous `GET /login` answered 200 with a link to
  `/register`; anonymous `GET /account` answered 302 to `/login`. Invalid
  registration posts answered 400 for a short password, mismatched confirmation
  and an invalid account name. With two web sessions for `HeadlessPlayer`, a
  password change answered 200 `{"ok":true,"relogin":true}` and cleared the
  cookie; both old cookies then answered `authenticated:false`; the old password
  answered 401, the new one 200, and changing the password back restored the
  original sign-in. The sidebar served `Website` and no `Roadmap` label. After
  setting `WebAccountCreation=False` and restarting: anonymous `GET /register`
  answered 302 to `/login?next=%2Fregister`, `/login` had no `/register` link,
  and `POST /api/auth/register` answered 403 `Account registration is turned
  off.`   The switch was set back to `True` and the shard restarted; `GET
  /register` answered 200 and the link was present again.
- **Password-change kick with a headless game client, 2026-12-17.**
  `Headless/bin/Debug/NexusUO.Headless.dll stand` logged in as `HeadlessPlayer`
  with character `Headless Player`, and two WebUX sessions signed in. A password
  change from the first WebUX session answered 200 `{"ok":true,"relogin":true}`;
  both WebUX sessions then answered `authenticated:false`, the old password
  answered 401, and the headless client printed `stopped after 0 s at
  1602,1591,20 (the shard closed the connection)`. The kick message did not
  print in the stand output before the close. The temporary password was changed
  back to the original; the original password answered 200 on WebUX and `run
  login` as the headless client printed `PASS login`, so `.env.player` stayed
  valid. **Not verified live:** a successful registration through the route (to
  avoid adding an account to the shard; `AccountHandler.RegisterAccount`
  success is covered by the unit test) and game-login auto-create with the
  switch off.
- **Review fixes, 2026-12-17.** `POST /api/auth/password` now checks the shared
  `LoginThrottle` before crossing to the game thread, records a wrong current
  password as a failure, and rejects new passwords with non-printable
  characters; registration no longer trims the account name, so leading or
  trailing spaces fail the same check as `CreateAccount`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors. Focused
  `Server.Tests` run (`AccountPasswordTests`, `GapFixTests`,
  `HeadlessClientTests`, `MyRunUOTests`, `DailyPlayTimeTests`,
  `WebAccessRulesTests`, `WebSessionCookieTests`) -> 77 passed, 0 failed. **Not
  verified live:** the throttle and printable responses and the registration
  space rejection were not exercised against a running shard.
- **Registration rate limit, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; full `Server.Tests`
  run -> 154 passed, 0 failed, 0 skipped, including `RegistrationThrottleTests`
  (three attempts lock the address, another address is unaffected, empty
  address is ignored). On a temporary world copy at
  `%LOCALAPPDATA%\Temp\nexusuo-p1-7-check` (ports 2594/5000, HTTPS off, agent
  and auto-save off, `Saves` copied without `Accounts`, disposable Owner
  `TempOwner`), a registration post with a 5-character password answered 400
  `Password must be at least 8 characters.` and did not count. Three valid
  registrations (`regseven1` to `regseven3`) each answered 200 with
  `"ok":true`; the fourth (`regseven4`) answered 429
  `Too many account registrations from this address. Try again in 60 minute(s).`
  and `Saves/Crucible/panel-audit.jsonl` recorded `refused` with
  `registration throttled: the address is cooling down`. The copy was stopped
  with `shutdown.request` and deleted, and the live shard was restarted on the
  workspace world. **Not verified live:** the lock expiring after an hour and
  the browser form showing the 429 message; the page shows `data.error` for any
  failed response, the same path the 400 messages use.

### Accounts page

`/accounts` is served only to an Owner, belongs to the Operations group in the
sidebar, and sits beside `/config` in `KestrelHost.RequiredAccess`. The page
calls `GET /api/auth/accounts`, which returns each account's name, rank and an
`inGame` flag (true while a `NetState` for that account has a character in the
world) and never returns a password field, an address or a character list.
Each row has a **Sign out everywhere** button that posts the name to
`POST /api/auth/signout-all`; the answer is the number of web sessions ended.
A game client stays connected. The route checks the Owner rank itself because
the whole `/api/auth/` prefix is public in `KestrelHost.IsPublic`; the CSRF
header is still required for the signed-in POST because that check runs before
`IsPublic`.

## Gaps and next step

- An account that never signs in again keeps its old hash. That is by design;
  a shard owner who wants them all moved can set each password once.
- The web sign in sets its cookie with `Secure` only when the request arrived
  over TLS (`WebSession.IsSecure`). `Config/Kestrel.cfg` now names
  `Config/crucible.pfx`, so the pages are served over TLS on port 5001 and plain
  port 5000 answers only with a redirect. The certificate is self-signed, so a
  browser warns until it is trusted on that computer, and port 5000 still accepts a
  connection: close it at the firewall when no plain request should arrive. See
  `../Engineering/hello-world-webux.md`.
- Failed sign-ins are limited per address by `Server/LoginThrottle.cs`, which
  `AccountHandler` and `WebAuthApi` both call: five failures lock the address
  for ten minutes (`Accounts.LoginFailureLimit`, `Accounts.LoginFailureCooldown`
  in `Config/Accounts.cfg`), and a successful sign in clears the count. The
  class is covered by `LoginThrottleTests` and the web route was seen to answer
  429 on the sixth try; the game client's own sixth attempt was never tried, and
  the class is the only thing the two paths share.
- The limit is per address, so a school, a cafe or a household behind one NAT
  can lock its neighbours out for the cooldown. Counting per account instead
  would let one script rotate names and never trip the limit.
- New passwords need at least eight characters and, since 2026-12-19, must
  not be the account name itself (`AccountHandler.IsPasswordDifferentFromName`,
  called from registration, automatic account creation, `[password`, and the web
  routes through `WebAuthApi.IsAcceptableNewPassword`). Existing shorter
  passwords keep working and are not forced to change; there is still no
  complexity, breached-password or reuse check. Complexity classes were rejected
  for the reason in Decisions: a long passphrase is the better rule, and the
  name check adds a small local safeguard without breaking an operator's test
  passwords. A breach check needs an external service or list and is an operator
  decision; `Account.SetPassword` and direct account-file edits bypass the check
  by design. Tests for the name rule are in `AccountPasswordTests` and
  `WebAccessRulesTests`, which passed in the 2026-12-19 build and test run
  recorded at the end of this page.
- Web registration has no email check or captcha; both need an operator choice
  (mail provider or captcha service) and are not built. A per-address rate limit
  stops scripts: `RegistrationThrottle` allows three attempts per hour
  (`Accounts.RegistrationLimit`, `Accounts.RegistrationCooldown`) and the route
  answers `429` after that. `Accounts.AccountsPerIp` is still a total cap, not a
  rate, and the shipped file sets it to 999; lower it if the shard needs a hard
  per-address account ceiling.
- The signed-in account list and the Sign out everywhere button are built
  (`/accounts`, Owner only, see Accounts page above). There is still no
  read-only staff rank. Adding one is not a small change: `AccessLevel` is an
  ordered enum and the game compares `>=` it in command properties and staff
  checks, so a new rank between Player and GameMaster would change what every
  existing staff rank may do. The WebUX also has no separate read/write rank
  for its GET and POST routes. That needs an operator decision on the rank's
  place in the order and its staff commands; it is left open.
- The self-signed certificate, port 5000 accepting plain requests, and the
  shared-address lockout tradeoff above need an operator decision (a trusted
  certificate or firewall rule; keeping the per-address limit).
- The tests do not cover the game-thread hand-off: its timeout is a fixed 30
  seconds, so a test of it would have to wait that long or the shipping code
  would need an injectable clock.
- A merge from TrueUO can still remove the tests themselves. The protection is
  that `Server.Tests` now sits in `NexusUO.sln`, so a solution build compiles them and
  `dotnet test` runs them.
- The certificate is trusted on one computer at a time. The step and its undo are
  in `../user/config.md`; it ran on 2026-12-12, so `https://localhost:5001` opens
  without a warning here. A new computer still warns until the same step runs
  there.
- Next step: replace the certificate with one from a real certificate authority
  if the panel is reachable from outside the local network.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
