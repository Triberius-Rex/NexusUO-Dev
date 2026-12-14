# Web access for Seer accounts

## Purpose and the problem it solves

Guests need to use the web panel without being handed the shard. A friend who builds content
needs the Lab, the spawn map, the quest and event builders and the tribe table. That person does
not need the account list, the ability to stop the shard, or the world-building commands.

The answer is one access level and one account each: **Seer**, which is the highest rank the
panel asks for. This page records what that level opens, where the gate lives, and what it
deliberately leaves closed. The reader page is `../user/web-access.md`.

## File map

| File | Owns |
| --- | --- |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `AuthorizeAsync` (the gate every request passes), `RequiredAccess` (the one place page and API levels live), `HideInaccessibleLinks` (removes sidebar entries the account cannot open) |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSessions.MinimumAccess` (GameMaster), `WebSessions.LabMinimumAccess` (Seer), `WebSessions.OwnerMinimumAccess` (Owner), `Lifetime` (12 hours idle), `AbsoluteLifetime` (7 days), `Create` (copies the account level into the session), `LoadFromDisk` (reads the sessions back at start) |
| `Server/Crucible/Frameworks/Kestrel/SessionStore.cs` | `Saves/Crucible/web-sessions.json`: the hash of each token, never the token |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | Sign in against the game account, sign out |
| `Scripts/Gumps/AdminGump.cs` | Where the operator changes an account's level: `[Admin`, Accounts, the account, **Change Access Level** |
| `Documentation/user/README.md` | The route table with the lowest access per page |

## How it works

1. A request arrives. `AuthorizeAsync` runs before any page or API is dispatched.
2. Public paths pass: `/login`, `/signin`, `/favicon.ico`, `/css/`, `/api/auth/`, `/api/discord/`,
   `/api/agent/`. The last two check for themselves: a token from config, not an account.
   Everything else needs a valid session cookie, or the visitor is sent to `/login?next=<path>`.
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

`/prototyping-lab`, `/quest-engine`, `/event-engine`, `/tribe-tools` and their APIs
(`/api/proto/`, `/api/quests/`, `/api/events/`, `/api/tribes/`, `/api/scripts/`, `/api/history/`) all return
`LabMinimumAccess` = Seer. Seer is above GameMaster, so the GameMaster pages (`/spawn-manager`,
`/spawn`, `/journal` and their APIs) are open too.

Nothing in the panel asks for Administrator. The only rule above Seer is `/config` and
`/api/config/`, which return `WebSessions.OwnerMinimumAccess` = Owner: that page writes the
files the shard reads at start up, and a wrong value there can stop the next boot or lock the
panel. Raising a guest from Seer to Administrator still adds no page; Owner adds the settings
page and the account list.

### What Seer leaves closed

- The account list and every account action. `[Admin` is registered at `AccessLevel.Administrator`.
- `[Shutdown`, `[Restart` and `[Save`, also Administrator.
- The world and facet commands: `[Decorate`, `[CreateWorld`, `[DeleteWorld`, `[UnloadTrammel` and
  the rest.
- In game, Seer adds only `[XmlSpawnerRespawn` and `[XmlSpawnerRespawnAll` above GameMaster, so the
  level is a panel rank more than a game rank.

## Decisions

- **Seer, not Administrator.** The panel ceiling is Seer, so Administrator buys no page and hands
  over the account list, a shard stop and the world commands. Measured on 2026-12-11: Seer adds
  two commands above GameMaster; Administrator adds about 180.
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

## Verification status

- **Read, not run, on 2026-12-11.** `AuthorizeAsync`, `RequiredAccess`, `HideInaccessibleLinks`,
  `WebSessions` and the Admin gump's level button were read in this tree, and every fetch call in
  the five Creation pages was checked against a rule.
- **Run, 2026-12-12, with a Player account.** `BuffyPlayer` signed in (`accessLevel: Player`,
  `canUseTools: false`). A page above that level now answers `302` to `/`: measured on `/commands`,
  `/documentation`, `/documentation/event-engine`, `/journal` and `/quest-engine`. `/status` and
  `/my-characters` answered `200`, and the `/status` sidebar for that session carried three links
  only: `/`, `/status` and `/my-characters`. `/api/quests/list` answered `403` with `This account does
  not have Seer access.` A Seer session got `200` on `/commands` and `/documentation/event-engine`.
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
- **Next step:** raise one test account to Seer, sign in, and walk the five Creation pages. Record
  the redirect a GameMaster gets from `/event-engine` (expect `302` to `/`, not a card), and confirm
  that changing the level needs a sign-out, which is the sentence both pages promise.
