# Web access for Seer accounts

## Purpose and the problem it solves

Guests need to use the web panel without being handed the shard. A friend who builds content
needs the Lab, the spawn map, the quest and event builders and the tribe table. That person does
not need the account list, the ability to stop the shard, or the world-building commands.

The answer is one access level and one account each: **Seer**, the highest rank the content pages
ask for; only the Owner-only pages (`/config`, `/accounts` and the backup actions) sit above it. This page records what those levels
open, where the gate lives, and what they deliberately leave closed. The reader page is
`../user/web-access.md`.

## File map

| File | Owns |
| --- | --- |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `AuthorizeAsync` (the gate every request passes), `RequiredAccess` (the one place page and API levels live), `HideInaccessibleLinks` (removes sidebar entries the account cannot open) |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSessions.MinimumAccess` (GameMaster), `WebSessions.LabMinimumAccess` (Seer), `WebSessions.OwnerMinimumAccess` (Owner), `Lifetime` (12 hours idle), `AbsoluteLifetime` (7 days), `Create` (copies the account level into the session), `LoadFromDisk` (reads the sessions back at start) |
| `Server/Crucible/Frameworks/Kestrel/SessionStore.cs` | `Saves/Crucible/web-sessions.json`: the hash of each token, never the token |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | Sign in against the game account, sign out, account registration at `/api/auth/register`, and the signed-in password change route `/api/auth/password` |
| `Server/Crucible/Pages/account.html` | The Account page: current password, new password, confirmation |
| `Server/Crucible/Pages/register.html` | The public Create Account page, shown only while `Kestrel.WebAccountCreation` is True |
| `Scripts/Gumps/AdminGump.cs` | Where the operator changes an account's level: `[Admin`, Accounts, the account, **Change Access Level** |
| `Documentation/user/README.md` | The route table with the lowest access per page |

## How it works

1. A request arrives. `AuthorizeAsync` runs before any page or API is dispatched.
2. Public paths pass: `/login`, `/signin`, `/register` (only while `Kestrel.WebAccountCreation` is True), `/favicon.ico`, `/css/`, `/api/auth/`, `/api/discord/`,
   `/api/agent/`. The last two check for themselves: a token from config, not an account.
   `/api/auth/password` is under the public auth prefix, so `WebAuthApi` checks the session
   itself and answers 401 without one. Everything else needs a valid session cookie, or the
   visitor is sent to `/login?next=<path>`.
3. `RequiredAccess(path)` returns the level for that prefix. The page and its API share one rule,
   for example `/event-engine` and `/api/events/` both return `LabMinimumAccess`.
4. The session's level is compared with the requirement. A short page gives a `302` back to `/`;
   an API call gives a 403 JSON body naming the level it needs.
5. On a rendered page, `HideInaccessibleLinks` removes every sidebar anchor whose target this
   account cannot open, so the menu never offers a page that would only send the account home.

The level in the session is copied at sign-in from the account. Nothing re-reads the account
during the session, which is why a level change needs a fresh sign-in. The lifetime is 12 hours
and `Find` extends it on each request.

### What Seer opens

`/prototyping-lab`, `/quest-engine`, `/event-engine`, `/tribe-tools`, `/wanda` and their APIs
(`/api/proto/`, `/api/quests/`, `/api/events/`, `/api/tribes/`, `/api/wanda/`, `/api/scripts/`, `/api/history/`) all return
`LabMinimumAccess` = Seer. Seer is above GameMaster, so the GameMaster pages (`/spawn-manager`,
`/spawn`, `/journal`, `/feed`, `/console`, `/documentation`, `/commands` and their APIs) are
open too.

Nothing in the panel asks for Administrator. The rules above Seer are Owner
(`WebSessions.OwnerMinimumAccess`): `/config` and `/api/config/` (the settings editor
that writes the files the shard reads at start up, where a wrong value can stop the
next boot or lock the panel); `/api/backups/` (kept backups and queued restores);
`/accounts` and `/api/auth/accounts` (the account list); and the Owner check inside
`POST /api/auth/signout-all`. Raising a guest from Seer to Administrator still adds
no page; Owner adds the settings page, the backup actions and the account list.

### What Seer leaves closed

- The web account list (`/accounts`, Owner only) and every account action. `[Admin`, which changes a level, password or ban, is registered at `AccessLevel.Administrator`.
- `[Shutdown`, `[Restart` and `[Save`, also Administrator.
- The world and facet commands: `[Decorate`, `[CreateWorld`, `[DeleteWorld`, `[UnloadTrammel` and
  the rest.
- In game, Seer adds `[Events`, `[Wanda`, `[XmlSpawnerRespawn` and `[XmlSpawnerRespawnAll` above GameMaster, so the
  level is a panel rank more than a game rank.

### Creating an account

`/register` is public only while `Kestrel.WebAccountCreation` is True in
`Config/Kestrel.cfg`. The form posts `username`, `password` and `confirmPassword`
to `POST /api/auth/register`. The route checks the switch itself because
`/api/auth/` is public, validates the confirmation, password length, printable
characters and that the password is not the account name, and runs
`AccountHandler.RegisterAccount` inside `GameThread.Run`. It then signs the
new account in and audits the result. When the switch is False, `/register` is
not public, the sign-in page link is removed, the API answers 403, and game
login uses the old automatic account creation path.

### Changing your own password

`/account` is a Player page in the `Session` group. The form posts
`currentPassword`, `newPassword` and `confirmPassword` to
`POST /api/auth/password`. The route requires a live session, checks the new
password with `WebAuthApi.IsAcceptableNewPassword` (at least 8 characters,
printable ASCII, not the account name), and runs the current
password check and `Account.SetPassword` inside `GameThread.Run`. On success it
removes every web session for the account with `WebSessions.RemoveAllForUser`,
clears the cookie, and kicks every matching game `NetState` on the game thread.
It records `ok` or `refused` in `PanelAudit` without the password.

## Decisions

- **Seer, not Administrator.** The content-page ceiling is Seer, with `/config` at Owner above it,
  so Administrator buys no page and hands over the account list, a shard stop and the world
  commands. Measured on 2026-12-11: Seer added two commands above GameMaster; `[Events` and `[Wanda` now also sit at Seer. Administrator adds
  about 180.
- **One account per guest.** The content journal and the command log record the account name, so
  a bad edit or a report can be traced to a person, and one account can be lowered without
  touching the others.
- **A level change does not touch a live session.** Rejected alternative: re-reading the account
  on every request. That would put an account lookup on the web path for every asset and page,
  and it would let a level drop take effect in the middle of a save. A fresh sign-in is the price.
- **A refused page redirects, an API refuses.** Rejected alternative, kept until 2026-12-12: a 403
  card naming both levels. The card stopped nobody and a player who typed an old address got a dead
  end; a `302` to `/` lands on a page the account can always open. The API keeps its 403 because a
  script needs a reason and a status, not HTML.
- **No read-only rank.** Rejected for now: a Viewer level between Player and GameMaster. Every
  Creation page writes, and a read-only panel would need a second rule per route, which the single
  `RequiredAccess` function is not shaped for. The operator's protection today is the level and the
  Journal.
- **The gate is one function.** Every page and API level lives in `RequiredAccess`, and the sidebar
  filter reads the same function. `/api/scripts/` moved there on 2026-12-11 from a check inside the
  endpoint, because the default return is `Player`: anything the host does not name is open to
  every signed-in account.
- **The password form asks for the current password.** Rejected alternative:
  trusting the session cookie alone. A borrowed browser session should not be
  able to take over the account without the current password. The route checks
  the session itself because `/api/auth/` is public in `KestrelHost.IsPublic`.
- **Registration is one public page behind one switch.** `/register` is public
  without an account only while `Kestrel.WebAccountCreation` is True; False
  closes it and restores game-login creation. The sign-in page is still public,
  because a visitor needs it to enter a password. Rejected alternative: letting
  the registration form live on a signed-in page, which a new player could not
  open. `POST /api/auth/register` also uses `RegistrationThrottle` (three
  attempts per address per hour by default; see `accounts.md`).
- **A password change ends every session.** The route removes all web sessions
  for the account and kicks its game connections. Rejected alternative:
  leaving other sessions alive until their idle timeout.

## Verification status

- **Read, not run, on 2026-12-11.** `AuthorizeAsync`, `RequiredAccess`, `HideInaccessibleLinks`,
  `WebSessions` and the Admin gump's level button were read in this tree, and every fetch call in
  the six Creation pages was checked against a rule.
- **Run, 2026-12-12, with a Player account.** `BuffyPlayer` signed in (`accessLevel: Player`,
  `canUseTools: false`). A page above that level now answers `302` to `/`: measured on `/commands`,
  `/documentation`, `/documentation/event-engine`, `/journal` and `/quest-engine`. `/status` and
  `/my-characters` answered `200`, and the `/status` sidebar for that session carried three links
  only: `/`, `/status` and `/my-characters`. `/api/quests/list` answered `403` with `This account does
  not have Seer access.` A Seer session got `200` on `/commands` and `/documentation/event-engine`.
- **Account page and password change, 2026-12-17.** Built and tested:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; 23 tests passed,
  including `/account` at Player in `WebAccessRulesTests`. On the rebuilt shard,
  a Player session got 200 on `/account` with the form and the sidebar `Account`
  link; no session got 401 on `POST /api/auth/password`; wrong current, short new
  and mismatched confirmation each got 400 with the expected message; a valid
  change got 200, the old password failed and the new one signed in, then the
  password was restored and the original signed in again. The form was not
  clicked in a browser.
- **Registration page and switch, 2026-12-17.** Built: 0 warnings, 0 errors;
  27 focused tests passed. On the rebuilt shard with `WebAccountCreation=True`,
  anonymous `GET /register` answered 200, `/login` linked to it, and `/account`
  still answered 302 to `/login`. Invalid registration posts answered 400. With
  `WebAccountCreation=False` and a restart, `/register` answered 302 to
  `/login?next=%2Fregister`, the sign-in link was gone and `POST
  /api/auth/register` answered 403. A password change removed both test web
  sessions (`authenticated:false` for each) and the old password answered 401.
  A headless game client logged in as `HeadlessPlayer` was disconnected by the
  same password change, and the original password was restored and signed in
  again. See `accounts.md` for the full sequence and the paths not verified live.
- **Registration rate limit, 2026-12-18.** Built with the shard stopped:
  0 warnings, 0 errors; full `Server.Tests` -> 154 passed. `POST /api/auth/register`
  checks `RegistrationThrottle`; on a temporary copy three valid registrations
  answered 200 and the fourth answered 429 with the cooling-down message. See
  `accounts.md` for the full sequence.
- **Not verified:** the fresh sign-in after a level change has not been seen in a browser. Hiding
  for a GameMaster is held by the same comparison that hid both entries for the Player above.
- **Not verified:** that `AdminGump`'s account list hides accounts ranked above the viewer. The
  level button is guarded (a lower level only, unless the viewer is Owner); the **Change Password**
  form is not, so Administrator is treated as "can take over any account below Owner".

## Known gaps and next step

- ~~Sessions live in memory.~~ **Closed 2026-12-14:** each session is written to `Saves/Crucible/web-sessions.json`
  as a SHA-256 hash and read back at start, with a 12-hour idle timeout and a 7-day absolute one. See
  `web-security.md`. There is still no page that lists who is signed in.
- **The panel has no read-only rank**, so a guest who only wants to look needs a level that can
  also save.
- **Next step:** raise one test account to Seer, sign in, and walk the six Creation pages. Record
  the redirect a GameMaster gets from `/event-engine` (expect `302` to `/`, not a card), and confirm
  that changing the level needs a sign-out, which is the sentence both pages promise.
