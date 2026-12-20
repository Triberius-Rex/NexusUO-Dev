# Hello World (WebUX)

Hello World is the web surface of the shard: a small Kestrel host inside the
server process that serves server-rendered HTML pages and JSON APIs.

## Files

| Path | Role |
| --- | --- |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Host, routing, auth, page rendering |
| `Server/Crucible/Pages/*.html` | Pages (`home`, `status`, `my-characters`, `account`, `accounts`, `journal`, `feed`, `console`, `config`, `documentation`, `commands`, `spawn-manager`, `prototyping-lab`, `quest-engine`, `event-engine`, `tribe-tools`, `wanda`, `login`, `register`, `notfound`) |
| `Server/Crucible/Pages/css/site.css` | Site stylesheet |
| `Server/Crucible/Pages/mobile-bar.html` | The bar and menu button that open the drawer on a small screen |
| `Config/Links.cfg` | Addresses for the `Website` (key `Links.Roadmap`) and `Community` sidebar entries |
| `Config/Kestrel.cfg` | HTTPS settings and `Kestrel.WebAccountCreation`, the switch for the public `/register` page |
| `Server/Crucible/Frameworks/Kestrel/GlobalToken.cs` | `GlobalTokens`, the values every page can use |
| `Server/Crucible/Frameworks/Kestrel/Modules/Status/` | `StatusPageDataSource`, `StatusViewModel`, `TokenRenderer` |
| `Scripts/Crucible/Frameworks/**/*Api.cs` | Feature APIs discovered by reflection |

## How a request is handled

1. `KestrelHost.HandleRequestAsync` lowercases the path.
2. `AuthorizeAsync` — everything except `/login`, `/signin`, `/register` (only
   while `Kestrel.WebAccountCreation` is True), `/favicon.ico`, `/css/*`,
   `/api/auth/*`, `/api/discord/*` and `/api/agent/*` needs a valid web session;
   unauthenticated page requests redirect to `/login?next=`, API requests get a
   401 JSON body. `/api/discord/*` is the Discord bot's status
   address: it has no session, so the handler checks a token instead (see
   `discord-status.md`). `/api/agent/*` is the local tool bridge, which checks
   loopback and its own token (see `agent-bridge.md`).
3. Framework APIs are tried first: every `IKestrelApi` in the loaded assemblies is
   instantiated once and asked `CanHandle(path)`.
4. `/css/*` is served from `Server/Crucible/Pages/css`.
5. Otherwise the path is mapped to a page file, rendered through
   `TokenRenderer.Render(html, GlobalTokens.Get())` from the token snapshot the
   game thread publishes, and returned as `text/html`. A page load does not
   cross the queue.

## The game thread rule

The Kestrel host runs on its own threads. The world, the spawn engine, the event
engine and the content registries are only safe on the thread that runs
`Core.Run()`. So one rule holds for every page and every API:

**No request reads or changes world state off the game thread. It calls
`GameThread.Run` and awaits the answer.**

The hand-off lives in one file, `Server/Crucible/Core/GameThread.cs`:

- `GameThread.Run<T>(Func<T>)` returns a `Task<T>`. On the game thread it runs
  the work inline; on a Kestrel thread it queues it.
- `Core.Slice` drains the queue once per game loop pass, at most 32 items or
  4 ms, so a burst of requests cannot slow the shard. There is no timer per
  request.
- A queued item that has not run within 30 seconds fails with a
  `TimeoutException` instead of hanging. A game loop blocked in `World.Save()`
  blocks the queue with it; the host's own 30 second abort (`RequestTimeoutSeconds`)
  is the backstop for that case.
- An exception is passed back to the caller, so a handler keeps its own error
  reply.
- `GameThread.Initialize` records the thread id and hooks `Core.Slice` during the
  shard's `Initialize` pass, at `CallPriority(-1000)`, before the Kestrel host
  starts at 2000.
- `Drain` counts what the web layer costs the loop: `_crossings` (queued from a
  request thread), `_drained` (items executed) and `_drainTicks` (time spent
  inside `Drain`, which is inside the timed part of `Core.Run`). `Report` prints
  one line a minute, and only for a minute that had work, so an idle shard stays
  quiet. These numbers are what a change to `DrainBudgetItems` or
  `DrainBudgetMilliseconds` is judged on.

What the web thread still owns: request parsing, the revision check against a
file, and writing the response. What must cross the hand-off: `World.Mobiles`,
`World.Items`, `JsonSpawnerEngine`, `WandaPlacements`, `DefinitionSpawner`,
`EventEngine`, `EventDefinitions` and `QuestDefinitions` reloads,
`TribeRegistry`, `ContentRegistry` and `ContentDependencies`.

Page tokens do not cross the queue any more. `GlobalTokens.Initialize` publishes
the first snapshot on the game thread at startup (`CallPriority(1990)`, before
the host starts at 2000) and refreshes it once a second from `Core.Slice`, so
`KestrelHost.HandleRequestAsync` calls `TokenRenderer.Render(html,
GlobalTokens.Get())` directly. `NetState.Instances` and `Core.StartTime` are
still read only on the game thread. The cost is that `{{OnlinePlayers}}` and
`{{Uptime}}` can be up to one second old, below the four second refresh the
spawn manager already uses.

Build the reply object on the game thread and serialise it afterwards. An
anonymous object is a copy; a reference into a live collection is not.

This was learned the hard way. Three private copies of the same helper
(`SpawnWebApi`, `PrototypeApi`, `WebAuthApi`) each used `Timer.DelayCall`, and two
routes skipped it entirely: `EventApi` called `EventEngine.TryStart` on the
request thread, and `TribeEditor.Save` wrote and reloaded the tribe table there.
All of them now share `GameThread.Run`. The quest editor did the same on save and
delete: it cleared `QuestDefinitions` on the request thread. Both routes now
reload inside the hand-off, and the save route re-reads the document and upserts
`ContentRegistry` in that same hand-off.

## Access levels

- Default for a signed-in account: `AccessLevel.Player`.
- Staff only (`WebSessions.MinimumAccess`, currently `GameMaster`): `/spawn`,
  `/spawn-manager`, `/spawn/*`, `/api/spawn/*`, and `/journal` +
  `/api/journal/*` (the content audit names accounts and document ids), `/feed`
  and `/api/feed/*` (the console feed, whose login lines name accounts too), and
  `/console` + `/api/console/*` (the command box runs staff commands).
- Seer and above (`WebSessions.LabMinimumAccess`): `/prototyping-lab`,
  `/api/proto/*`, `/quest-engine`, `/api/quests/*`, `/event-engine`,
  `/api/events/*`, `/tribe-tools`, `/api/tribes/*`, `/wanda`, `/api/wanda/*`,
  `/api/scripts/*` and `/api/history/*`. These are one rank
  stricter because they write the same authored-content store: a definition is
  an arbitrary compiled type plus a behaviour graph and loot, and a quest names
  those definitions and moves rewards into the world.
- Owner only (`WebSessions.OwnerMinimumAccess`): `/config` and `/api/config/*`,
  the settings editor; `/accounts` and `/api/auth/accounts`, the account list;
  `/api/backups/*`, the kept backup and queued restore routes; and the
  Owner check inside `POST /api/auth/signout-all`. The settings editor writes
  the files the shard reads at start up, and a wrong value there can stop the
  next boot or lock the panel, so it sits above every other page rather than
  with the builders.

All six Creation pages write content definitions; player-visible pages do not. A
lower-ranked account stays signed in - the Lab page or the Quest Builder sends
it back to `/` with a `302`, and their APIs answer the
`{"ok":false,"error":"This account does not have Seer access."}` body, rather
than a redirect to sign in.

**`/api/discord/status` and `/api/agent/*` are the two public paths that check
their own token.** A Discord bot has no game account, so its path skips the
session check and `DiscordApi` checks a shared token from `Config/Discord.token`
(or the `NEXUSUO_DISCORD_TOKEN` environment variable) instead. It reports the shard
name, an `up` flag, the player count and the uptime, and takes no input. The
agent bridge skips the session for the same reason and checks loopback plus the
token in `Config/Agent.token`; `agent-bridge.md` has the full account. The
Discord endpoint is in `discord-status.md`.

**Sign out is on every page.** The sidebar's `Session` group holds a `Sign Out`
entry; it clears the `crucible_web` cookie through `POST /api/auth/logout`
(`WebAuthApi.HandleLogoutAsync`) and sends the browser to `/login`. It is plain
HTML plus a guarded `fetch` in each page file (the handler returns early when
`#signOut` is absent), so it needs no page route and is not affected by the nav
filter (its `href` is `#`, not a page).

**Account is on every page.** The same `Session` group holds an `Account` entry
linking to `/account`, a Player page with the password form. `POST
/api/auth/password` is handled by `WebAuthApi`, checks the session itself because
`/api/auth/` is public, removes every web session for the account and kicks its
game connections; see `accounts.md`.

**Create Account is the public registration page.** `/register` serves
`Pages/register.html` without a session while `Kestrel.WebAccountCreation` is
True. The sign-in page links to it. `POST /api/auth/register` creates the account
on the game thread and signs it in. The route also checks `RegistrationThrottle`
(three attempts per address per hour by default; see `accounts.md`). Turning the
switch off closes `/register` and the API, and removes the link from `login.html`
through `KestrelHost.ApplyRegistrationLink`; game login then uses the old
automatic creation path.

**Every Creation page is gated, and so is the API behind it.** `RequiredAccess`
holds one rule per prefix: `/prototyping-lab`, `/quest-engine`, `/event-engine`,
`/tribe-tools`, `/wanda`, `/api/proto/`, `/api/quests/`, `/api/events/`, `/api/tribes/`, `/api/wanda/`,
`/api/scripts/` and `/api/history/` at Seer (`WebSessions.LabMinimumAccess`);
`/spawn`, `/spawn-manager`, `/api/spawn/`, and the `/journal`, `/feed` and
`/console` pages with their `/api/journal/`, `/api/feed/` and `/api/console/`
prefixes at GameMaster (`WebSessions.MinimumAccess`). Page and endpoint sit in the same rule, so a
prefix cannot be opened for the page and forgotten for its API. The menu entry
disappears on its own, since hiding derives from that one function.

Both Journal and Event Engine were `Player` while they were previews. Each now
holds real data - live journal entries, authored event documents that touch
running spawn groups - so each moved up: Event Engine to Seer with the Lab and
the Quest Engine, the Journal to GameMaster. Any prefix the host does not name
still falls through at `Player`, so a page added without a rule is open to every
signed-in account. `/api/scripts/` was in that position until 2026-12-11: it
checked Seer inside `ScriptIndexApi` and reached the host as `Player`. The rule
now sits in `RequiredAccess` with the other Creation prefixes, and the endpoint
keeps its own check as a second line.

**Menu entries follow the same rule.** `KestrelHost.HideInaccessibleLinks` runs
over every page after token rendering and removes each `<a href="/...">...</a>`
whose target this account cannot open according to `RequiredAccess`, so a player
never sees any Creation page in the sidebar and a
GameMaster never sees the Seer-only Creation pages (Prototyping Lab, Quest Engine, Event Engine, Tribe Tools, Wanda). The sidebar markup stays
identical in all eighteen page files that carry it - the filter is the single place
the rule lives - and typing a hidden URL still refuses, since hiding is
presentation, not authorisation: the page answers `302` to `/`, the API answers
`403`.

**One navigation block, eighteen copies.** Every page that shows a sidebar carries
the same markup: the `NexusUO` wordmark and tagline, then `Hello World` (Home,
Status, My NexusUO), `Creation` (Prototyping Lab, Spawn Manager, Quest Engine, Event Engine,
Tribe Tools, Wanda), `Operations` (Journal, Shard Feed, Command Box, Config, Accounts), `Community` (Documentation, Commands,
Website, Community) and `Session` (Account, Sign Out). Only the `active` class moves - the
page's own address on its own page, and none on `notfound.html`. Pages are not
templated, so a new entry is still an edit to each file, but the block is
byte-identical between them apart from that class. `spawn-manager.html` used to
carry a short nav of its own and now matches the rest. The old `spawn.html` was
**deleted** on 2026-12-11: nothing routed to it (`/spawn` serves
`spawn-manager.html`), so its copy of the block could only drift from the
others.
`login.html` and `register.html` are the only pages without a sidebar, by design: they are the
signed-out cards.

## Mobile navigation

Below `900px` the stylesheet turns the sidebar into a drawer: it waits off the
left edge, a shade covers the page, and the page takes the full width. A drawer
needs a handle, so every page with a sidebar also carries a bar:

- `Pages/mobile-bar.html` holds the bar and its script: the `NexusUO` wordmark
  as a link to `/`, and the menu button `navToggle`.
- `KestrelHost.AddMobileBar` inserts that file just after `<body>`, and only
  when the page carries `id="sidebar"`. `login.html` and `register.html` therefore stay plain
  cards, and a page added later needs no copy of the bar.
- The script opens and closes the drawer and keeps `aria-expanded` in step. It
  closes the drawer on a chosen entry, on a tap beside it, on Escape, and on a
  window wider than `900px`.
- A page without `<div id="sidebarOverlay">` gets one from the same insertion:
  seven pages shipped without it, so a tap beside the open drawer did nothing.
- `.mobile-bar` is `display: none` above `900px`. The button sits inside the
  bar, so a wide window shows no menu button at all.

The bar is added on the server, so one file reaches every page. The copies of
the button in `documentation.html`, `quest-engine.html` and
`prototyping-lab.html` were **removed** on 2026-12-12, with the drawer script in
`documentation.html` and `quest-engine.html`: the inserted bar also listens on
that button, and two handlers on one button cancel each other. `quest-engine.html`
also lost a `collapsed` branch, which toggled two class names that no stylesheet
defines.

The drawer lists the same entries as the sidebar, already filtered for the
account, because `AddMobileBar` runs after `HideInaccessibleLinks`.

## Website and Community links

The last two entries in the `Community` group have no page here: they point at
the shard owner's own website and community site. The visible label is
`Website`; its config key stays `Links.Roadmap` so existing files keep working.
`Config/Links.cfg` supplies the two addresses, so an owner can link back to
their own sites without editing eighteen HTML files:

```
Roadmap=https://example.com/roadmap
Community=https://example.com/discord
```

- The Config keys are `Links.Roadmap` and `Links.Community` - the file name is
the scope. `KestrelHost.ApplyConfigurableLinks` reads them with `Config.Find`
and runs after `TokenRenderer` and before `HideInaccessibleLinks`.
- Each anchor opts in with `data-config-link="Links.Roadmap"` (or
  `Links.Community`), so the renderer knows which key supplies its `href` and
the sidebar stays one block on every page that carries it. The same attribute adds the
next entry of this kind without new code.
- A full `http(s)://` address becomes the `href` and the anchor gains
  `target="_blank" rel="noopener"`: the owner's site opens in a new tab, never
  in place of a page that may hold an unsaved edit. A rooted path (`/news`) is
  used as written, in the same tab.
- An empty value, a missing key, or a value that is neither of those (say
  `javascript:...` or `//host`) removes the whole anchor from the delivered
  page. An entry is a promise that something opens; the shipped
  `Config/Links.cfg` sets `Roadmap=https://nexusuo.dev/roadmap/` and
  `Community=https://community.nexusuo.dev/index.php`, so a default install
  shows both entries as external links. Nothing serves `/roadmap` or
  `/community` on this shard.
- The URL is HTML-encoded into the attribute, so a query string (`?a=1&b=2`)
  survives intact.
- `Config` is loaded once at start up, so an edit to `Links.cfg` needs a shard
  restart; the page markup is still read per request.

## Documentation area

`/documentation` and its five sub-paths (`/documentation/prototyping-lab`,
`/spawn-manager`, `/quest-engine`, `/event-engine`, `/tribe-tools`) all map to
`Pages/documentation.html`. The paths are listed one by one in the page switch,
so an unknown sub-path still falls through to `notfound.html` instead of
silently serving the guides.

The file holds one `<article data-doc="...">` per guide plus a script that shows
the article named by the address, marks its entry in the guide list active, and
rewrites `document.title`. The sidebar and the guide list are written once, so
adding a guide is one article plus one nav entry, not another page with a copied
sidebar. Access is `WebSessions.MinimumAccess` (GameMaster), the same as
`/commands`; the `Documentation` menu entry already existed, it simply had no
page behind it.

The guides are user-facing, not engineering notes: short sentences, buttons
named as they appear, and only the concepts a creator meets. Their kind lists
come from the code, not memory: five quest objectives and two reward kinds from
`QuestApi`, six event steps from `EventActionKinds` (announce, spawn, clear,
gate, reward, collector) and three event objectives from `EventObjectiveKinds` (slay,
visit, quest),
the spawn node fields from the manager's form, and the node titles the Lab
palette returns.

Five tool pages carry a `.help-link` pill next to the heading ("How to use
this tool") pointing at `/documentation/<tool>`: Prototyping Lab, Spawn Manager,
Quest Engine, Event Engine and Tribe Tools. The Wanda page has no guide article
yet and no pill. The pill is one rule in `site.css`, so a new tool needs the one
line, not its own styles.

## Command reference page

`/commands` serves `Pages/commands.html`: every command NexusUO adds, with its
arguments, the access level it needs and what it is for. It is the web rendition
of `Documentation/user/commands.md`, which says so in its lead line; the two are
kept in step by hand, so an edit to either wants the other.

- Nineteen sections — spawn engine, spawn node tools, invasions, events, wanda,
  quests, prototypes, tribes, doors and attachments, content generators, factions,
  ultima store, character profiles, backups, diagnostics, stock commands,
  housing, fun/effects/encounters, cautions — one `<table class="cmd-table">` each, wrapped in
  `.cmd-table-wrap` so the command column can stay `white-space: nowrap` without
  pushing the page sideways on a narrow window.
- The section nav (`.cmd-nav`) is built from the nineteen `<h2>` anchors and stays
  sticky beside the tables; each `<article class="cmd-section">` carries the id,
  so a copied `#spawn-engine` link lands on the section.
- Static and unpersonalised: no tokens, no API, and the page is read from disk on
  each request like every other, so HTML edits show on reload without a rebuild.
- Access is `WebSessions.MinimumAccess` (GameMaster), the first staff rank, for
  `/commands` and `/documentation` alike. A player sees neither entry in the
  sidebar and neither address is served; every staff rank above keeps both. The
  commands the page lists still refuse below their own in-game level - the page
  is a reference, not a grant.
- The sidebar entry sits in the Community group after Documentation, on every
  page that carries the sidebar; `login.html` and `register.html` are the only pages without one.
  `HideInaccessibleLinks` removes it below GameMaster, because `RequiredAccess`
  now names `/commands` and `/documentation` at `MinimumAccess`.

**Branding.** The wordmark at the top of the sidebar stays `NexusUO`. Every
other brand surface says `Hello World`: page `<title>`s, the `eyebrow` line on
the status, journal, spawn and event pages, the login card, and `StatusPageDataSource.Version`, which the status page prints.
`StatusPageDataSource.ShardName` still defaults to `NexusUO` from
`Config.Get("Server.Name")`; the status page no longer prints that token, so the
configured name and the visible brand can differ.

## Console output

`KestrelHost.StartAsync` builds the host with `ConfigureLogging` lowercasing the
framework's own logging to `Warning`: `ClearProviders()`, `AddConsole()` and
`SetMinimumLevel(LogLevel.Warning)`. The default builder logs "Request starting"
and "Request finished" for every call at information level, and the spawn manager
polls `/api/spawn/character` and `/api/spawn/players` twice a second, which was
the bulk of the shard console. Warnings and errors still print.

`GameThread.Report` adds a separate line, one a minute, and only for a minute
that queued or drained something: `[GameThread] <n> crossings, <n> drained,
<ms> ms in the last minute.` It is the measurement behind
the drain budget, not a per-request log.

`application never completed` is Kestrel's critical line for a response that
was never finished, and it fires when a request handler waits on something that
does not answer. `HandleRequestAsync` now closes that gap on three sides:

- the handler is waited on with `Task.WhenAny(handling, Task.Delay(...))` and
  `RequestTimeoutSeconds` (30). A handler that has not answered prints
  `[Kestrel] <api> did not answer <path> in 30s; connection closed.` and
  `context.Abort()` ends the connection, so no response is left hanging,
- an exception after `Response.HasStarted` also calls `context.Abort()`, since a
  started response cannot take a 500 and leaving it unfinished is the same
  critical line,
- `SpawnWebApi.WriteJson` returns without writing when
  `context.RequestAborted` is set, so a page that navigated away or cancelled a
  fetch no longer throws inside the write.

Application chatter is controlled separately by `CrucibleLog`
(`Server.Crucible.Frameworks.Diagnostics`), quiet by default and toggled with
`[CrucibleVerbose on|off]`.

## Adding a page

1. Create `Server/Crucible/Pages/<name>.html`, reusing the sidebar markup so
   navigation stays consistent.
2. Add a `case "/<name>": pageFile = "<name>.html";` entry in `KestrelHost`.
3. Add a nav link in every page that shares the sidebar (the markup is duplicated
   per page, not templated).
4. If the page writes data, add a staff rule in `RequiredAccess`.

## Adding an API

Implement `IKestrelApi` (`Name`, `CanHandle`, `HandleAsync`) anywhere in the
loaded assemblies; discovery is automatic. Return JSON, set
`Cache-Control: no-store` on personalised data, and keep world state changes on
the game thread.

## HTTPS

The site is served over TLS on port 5001 in the shipped config, and the plain
port 5000 answers only with a redirect. Four keys in `Config/Kestrel.cfg`
control it; `HttpsPort=0` turns TLS off and serves plain HTTP on 5000 alone:

- `Kestrel.HttpsPort` - the TLS port, `0` for off;
- `Kestrel.CertificatePath` - a PFX file, read from the shard folder when the
  path is relative;
- `Kestrel.CertificatePassword` - the PFX password, empty for a PFX that has
  none;
- `Kestrel.RedirectHttpToHttps` - default `True`: with a certificate, plain
  HTTP answers only with a redirect to the TLS port.

**Shipped state (2026-12-09):** the file named in the repository sets
`HttpsPort=5001`, `CertificatePath=Config/crucible.pfx`, an empty password and
`RedirectHttpToHttps=True`, so a serving shard redirects `:5000` to `:5001`.
The PFX itself is not in Git (`*.pfx`), so a fresh checkout has no certificate.
`StartAsync` then prints `Certificate not found at ...; HTTPS is off.`, leaves
`httpsListening` false, and the redirect branch in `HandleRequestAsync` never
runs because it also tests `_httpsListening`. Plain HTTP on 5000 is the whole
site in that case, which is why the user page says to make a certificate.

`KestrelHost.StartAsync` adds
`options.ListenAnyIP(httpsPort, listen => listen.UseHttps(path, password))` only
when the port is above zero and the file exists. Otherwise it prints
`KestrelHost: Certificate not found at ...; HTTPS is off.` The HTTP port stays
open either way, so an owner can still reach the UI locally.

`WebSession.Attach` and `WebSession.Clear` set
`Secure = WebSession.IsSecure(context)`, which is `context.Request.IsHttps`. A
cookie set over TLS is therefore marked Secure and is never sent on a
clear-text request, and the clear path uses the same flag so the browser really
drops it.

With no certificate the console says, at every start up:
`KestrelHost: No HTTPS endpoint. Sign-in passwords cross the network in clear
text; see Config/Kestrel.cfg.`

Behind a reverse proxy the request reaches Kestrel as plain HTTP, so
`Request.IsHttps` is false even when the browser used HTTPS. Set
`Kestrel.TrustForwardedProto=True` in `Config/Kestrel.cfg` and `IsSecure` also
reads `X-Forwarded-Proto`: the cookie is then marked Secure when that header
says `https`. The header is ignored by default, because any client can send it.
A proxy chain that appends its own value (`https, http`) is handled - only the
first entry counts, which is the scheme the browser used. The operator steps for
Nginx Proxy Manager, with `HttpsPort=0`, `TrustForwardedProto=True` and a
placeholder for the shard address, are in `Documentation/user/config.md`.

With a certificate the plain HTTP port answers every request with
`308 Permanent Redirect` to the same path on the TLS port, before a page, an API
or the sign in form is reached. The target is built from the request's `Host`
header and keeps the query string, so `http://host:5000/login?next=/spawn` lands
on `https://host:5001/login?next=/spawn`. That is what keeps a password off the
network: the form is only ever delivered over TLS. `Kestrel.RedirectHttpToHttps`
turns the redirect off for a reverse proxy that forwards plain HTTP to the shard
after ending TLS itself; that install needs `TrustForwardedProto=True` instead.
The redirect is a courtesy, not a wall: port 5000 still accepts a connection, so
an owner who wants no plain HTTP at all closes it at the firewall. On a proxied
install the shard's own port should not be reachable from outside.

Certificate files are ignored by Git: `.gitignore` carries `*.pfx` and `*.p12`,
so a key cannot be committed by accident.

## Sign-in attempts

`/api/auth/login` and the game login share `Server/LoginThrottle.cs`. Five
failures from one address stop it. The web route answers
`429 {"ok":false,"error":"Too many failed sign-ins. Try again in N minute(s)."}`
instead of checking the password, so the shard pays nothing per try. The game
login is refused before `CheckPassword` runs and prints
`Login: <state>: Too many failed sign-ins; refused for N more minutes`; the
client gets `ALRReason.BadPass`, because the login packet has no "too many
tries" reason. A successful sign in clears the count.

Both values come from `Config/Accounts.cfg`: `Accounts.LoginFailureLimit` (5)
and `Accounts.LoginFailureCooldown` (`00:00:10:00`). Either set to zero turns
the limit off. The count is per address, never per account, so a script cannot
rotate names to escape it.

Registration has its own per-address limit in `RegistrationThrottle`:
`Accounts.RegistrationLimit` (3) and `Accounts.RegistrationCooldown`
(`00:01:00:00`, one hour). A successful registration also counts, because the
limit is there to stop scripted account creation, not only failed passwords.
The fourth try from a locked address gets HTTP 429 with `Too many account
registrations from this address. Try again in N minute(s).`; a try while locked
does not extend the lock. The counts are in memory and clear on restart.

## Notes

- The host listens with `ListenAnyIP(5000)`, not loopback-only, plus a TLS
  listener on `Kestrel.HttpsPort` when `Config/Kestrel.cfg` names a certificate.
- Pages are read from disk on each request, so HTML/CSS edits are live; compiled
  changes need a rebuild and a shard restart.
- The site stylesheet exposes `--accent-color`, `--card-background`,
  `--card-border`, `--text-color`, `--secondary-text` and `--sidebar-width`;
  workspace pages (spawn manager, Prototyping Lab) override `main.container`
  width and margin to use the full window.
- Unused scaffolding was deleted on 2026-12-09: `IKestrelRegistry`,
  `IAccessValidator`, `IKestrelSessionManager`, `IKestrelContributor`,
  `IKestrelSession`, `INodeDefinition`, `IPage`, `IWorkspace`, the empty
  `TestSpawnContributor` (in a file spelled `TestSawnContributor.cs`), and the two
  `IWorkspace` implementations `Modules/SpawnWorkspace.cs` and
  `Modules/CrucibleJournal/JournalWorkspace.cs`. The only implementer was the
  empty `TestSpawnContributor`, deleted with them; no other class implemented
  these interfaces and no code read them, so the panel behaves the same.
- The empty modules `PageModule`, `NodeModule`, `WorkspaceModule`,
  `WebHostModule` and `JournalModule` **stay**. `Crucible.Initialize` finds every
  `IModule` in the assembly at startup, so they are constructed and print a
  `Found module type [...]` line even though `Register()` does nothing.

## Verification

- Mobile navigation, 2026-12-12: `Pages/mobile-bar.html` (new),
  `KestrelHost.AddMobileBar`, the `.mobile-bar` rules in `site.css`, the
  `main.container` reset in `prototyping-lab.html`, and the removal of the old
  button and drawer script from `documentation.html`, `quest-engine.html` and
  `prototyping-lab.html`. Built with the shard stopped:
  `dotnet build NexusUO.sln --no-incremental -v q` → 0 warnings, 0 errors.
  Seen on the serving shard with `curl` and a Seer session: all fourteen pages
  that carry a sidebar deliver exactly one `mobile-bar`, one `navToggle` and one
  `sidebarOverlay`, and `/login` delivers none. Seen in Chromium at 390x844: the
  bar is 56px tall with `body` padding to match, `/`, `/quest-engine` and
  `/prototyping-lab` have no sideways scroll, the drawer opens to 260px with the
  shade visible and `aria-expanded="true"`, and the Lab now takes the full
  width. `document.elementFromPoint` at the button returns the button.
  **Not seen**: a real phone, a tablet, Safari or Firefox, and the sign-in flow
  in the same run (the pages were fetched with a cookie). One limit of the run:
  the tool's own mouse click on the `/quest-engine` copy delivered no click
  event, so that page was opened and closed with `element.click()` instead.
- `/api/scripts/` moved to the host, and `spawn.html` deleted, 2026-12-11.
  `KestrelHost.RequiredAccess` returns `WebSessions.LabMinimumAccess` for
  `/api/scripts/`, beside the other Creation prefixes, and `ScriptIndexApi`
  keeps its own check as a second line. Built:
  `dotnet build NexusUO.sln -c Debug -v q -p:OutputPath=<temp>` → 0 warnings,
  0 errors, out of tree in case a shard is running. The twelve sidebar pages are
  untouched, and `grep` finds no remaining reference to `Pages/spawn.html`
  outside this document. **Not run**: no request has reached `/api/scripts/`
  since the move, so a GameMaster's 403 and a Seer's 200 are unverified in a
  browser.
- Built: `dotnet build NexusUO.sln -o
  %LOCALAPPDATA%/Temp/nexusuo-docs-build1` → **0 errors, 40 warnings** (36
  baseline plus the four `-o` output lines). The build covers the new page
  routes in `KestrelHost` and the `StatusPageDataSource` version string.
- Checked by inspection: `documentation.html` has 6 `<article>` elements and 6
  matching `data-doc` values in its guide list, and `NexusUO` now appears only
  in the eleven sidebar wordmarks plus the `Server.Name` default.
- **Not run**: the shard was not restarted, so no `/documentation` path has been
  requested. The page has not been opened in a browser; the layout, the guide
  switch and the mobile sidebar are unverified.
- Review pass: `documentation.html` no longer carries its own `Session` group
  or the sign-out script (`status` and `journal` do not either), and the
  `data-title` attributes are gone — the title is read from each article's `h2`.
  The help-link pill was added to the five creation pages. Only `.html` and
  `.css` changed, so no build was needed for this pass.
- Next step: restart the shard, open `/documentation` and one sub-path, and
  confirm the article matches the address and the guide entry highlights.
- `/commands` added 2026-12-08: `Pages/commands.html` (29,270 bytes, 542 lines,
  12 tables, 113 `<tr>`, 159 `<code>` spans), generated from
  `Documentation/user/commands.md` and checked by inspection - balanced
  `<table>`/`</table>`, `<article>`/`</article>`, `<tr>`/`</tr>` and `<td>`/`</td>`,
  no duplicate ids, no leftover markdown (`**`, escaped pipes) in the output.
- Faction commands added to `/commands` on 2026-12-09: the `Factions` section from
  `Documentation/user/commands.md` (8 rows, `[GenerateFactions` through
  `[GrantTownSilver <amount>`) sits between content generators and Ultima Store,
  with its own nav entry. The page now has nineteen sections and nineteen `<h2>`
  anchors. Checked by inspection with a Bun script: 15 `<article>` open and
  close, 14 tables, 131 `<tr>`, 345 `<td>`, 181 `<code>` spans, all balanced; 17
  ids with no duplicate; 14 nav anchors and none without a target; no leftover
  markdown and line endings still CRLF throughout. The file is read per request,
  so the running shard serves the new section without a restart, and no `.cs`
  change means no build. **Not run**: the page was not opened in a browser, so
  the new section's layout and its nav entry are unverified on screen.
- Character profiles added to `/commands` on 2026-12-09: the `Character profiles` section from
  `Documentation/user/commands.md` (2 rows, `[PublicChar` and `[PrivateChar`) sits between Ultima
  Store and Diagnostics, with its own nav entry, and the character profiles entry (now **My NexusUO**) joined the `Hello World`
  group in all twelve sidebars (`login.html` has none). Checked by inspection: 16 `<article>` elements, 15 of them
  command sections; 15 `<table class="cmd-table">`, 134 `<tr>`, 351 `<td>`, 185 `<code>` spans;
  15 `<h2>` and 15 nav anchors, none without a target; no duplicate ids; CRLF throughout. Only
  `.html` changed, so no build. **Not run**: the page was not opened in a browser on a shard
  running this build, so the new section and the character profiles entry are unverified on screen.
- `KestrelHost` gained `case "/commands": pageFile = "commands.html"`, and the
  Commands link was added to ten page sidebars (`home`, `status`, `journal`,
  `documentation`, `spawn`, `prototyping-lab`, `quest-engine`, `event-engine`,
  `tribe-tools`, `notfound`), matching each file's own two-line or one-line
  anchor style, then indented to the surrounding markup.
- Built: `dotnet build NexusUO.sln -v q -o %LOCALAPPDATA%/Temp/nexusuo-build-commands`
  → **0 errors, 5 warnings** (the baseline `CS8632` / `CA2022` set plus the
  solution-output `NETSDK1194`).
- **Not run**: the shard was not restarted and `/commands` was not requested in a
  browser, so the rendered layout, the sticky nav on a narrow window and the
  table overflow behaviour are unverified.
- Response completion added 2026-12-09: `KestrelHost.RequestTimeoutSeconds`, the
  bounded wait around `api.HandleAsync`, and the `context.Abort()` branch for a
  started response; `SpawnWebApi.WriteJson` skips the write on an aborted
  request. Built to a temporary `OutputPath` (0 errors) because the shard was
  running. **Not run**: the timeout was not forced, so the 30 second path and the
  abort branch have not been seen; the critical line was reported after a
  successful `node/move`, and this change targets the unfinished response, not a
  proven cause.
- Configurable links added 2026-12-08: `Config/Links.cfg` (new), `KestrelHost`
  gained `ConfigurableLinkPattern`, `ApplyConfigurableLinks` and its call after
  token rendering, and the twelve sidebars carry `data-config-link` on the
  `Website` (`Links.Roadmap`) and `Community` anchors. Build:
  `dotnet build NexusUO.sln -v q -o %LOCALAPPDATA%/Temp/nexusuo-build-links` →
  **0 errors, 5 warnings** (the baseline set plus `NETSDK1194`).
- Checked without a running shard by reproducing both patterns and every rule in
  a Bun script against the real `home.html`: unset and missing keys remove both
  entries, `https://` addresses produce
  `<a target="_blank" rel="noopener" href="...">` with `&` encoded as `&amp;`,
  rooted paths stay in the same tab, and `javascript:` / `//host` are removed.
- **Not run**: the shard was not restarted, so no page has been requested through
  the new renderer, the values have not been read back through the real `Config`
  parser, and no page was opened in a browser.

- The game thread rule was written down and enforced on 2026-12-09:
  `Server/Crucible/Core/GameThread.cs` is new (queue, `Core.Slice` drain,
  30 second deadline, inline path), the three `OnGameThread` copies in
  `SpawnWebApi`, `PrototypeApi` and `WebAuthApi` are deleted in favour of
  `GameThread.Run`, and `EventApi` plus `TribeToolsApi`/`TribeEditor` moved their
  world work onto it. Build: `dotnet build NexusUO.sln --no-incremental -v q` →
  **0 errors, 4 warnings** (the baseline `CS8632` ×2 and `CA2022` ×2).
- **Run on 2026-12-09**: a live shard served `/login` with 200 in 11 ms through
  the page hand-off. Staff then saved an event, started it, and saved a tribe
  group. The document `Encyclopedia/events/2026-12-09.json` appeared and
  `Data/Tribes.json` changed, so both save paths ran their world work inside
  the hand-off and returned. `Logs/Crash/Exceptions` is empty and no `[Kestrel]`
  error or deadline timeout was logged.
- **Not run**: the inline path under real client load, the 30 second deadline
  branch, event stop, and the 409 revision conflict on a stale event save. The
  JSON contracts of the event and tribe routes are unchanged.
- Quest definitions joined the rule on 2026-12-09: `QuestApi` save and delete
  call `QuestDefinitions.Reload()` inside `GameThread.Run`, and save also does
  its `Load`, `Validate` and `ContentRegistry` upsert in the same hand-off.
  Run on the same day: staff saved `Encyclopedia/dmatop.json` (03:08) and
  deleted `Encyclopedia/hunt-orcish-necromancers.json`, with no console
  message and no exception log. Not run: the timeout branch. A
  `TimeoutException` from a save that already wrote its file leaves the file on
  disk and the cache stale; the next save or a `[PrototypeQuest reload` clears
  it.

- HTTPS and cookie flags added 2026-12-09: `Config/Kestrel.cfg` is new,
  `KestrelHost` reads `Kestrel.HttpsPort`, `Kestrel.CertificatePath` and
  `Kestrel.CertificatePassword` and adds a TLS listener when the file exists,
  `WebSession.Attach` and `Clear` derive `Secure` from `Request.IsHttps` through
  the new `IsSecure`, and start up now names each scheme it serves or warns that
  there is none. Build: `dotnet build NexusUO.sln --no-incremental -v q` -> 0
  errors, 4 warnings (the baseline four).
- **Run on 2026-12-09** with a throwaway certificate from
  `dotnet dev-certs https -ep` (CN=localhost, valid to 2027-03-04), a copy of
  `Config/Kestrel.cfg` pointing at it with `HttpsPort=5001`, and a live shard.
  Start up printed both lines: `Listening on http://0.0.0.0:5000` and
  `Listening on https://0.0.0.0:5001`. `GET https://127.0.0.1:5001/login`
  returned 200 in 35 ms and `GET http://127.0.0.1:5000/login` returned 200.
  `POST /api/auth/logout` over HTTPS answered with
  `Set-Cookie: crucible_web=; ...; secure; samesite=lax; httponly`; the same call
  over HTTP answered with the identical header **without** `secure`. The
  certificate and the edited config were removed afterwards and the shard was
  stopped, so the tree shipped `HttpsPort=0` until the certificate below.
- **Run on 2026-12-09, second pass - shipped certificate and redirect.**
  `Config/crucible.pfx` is a self-signed certificate made with
  `openssl req -x509 -newkey rsa:2048` and `openssl pkcs12 -export`. The file in
  the tree today reads CN `YOUR-PC`, SANs `localhost` and `127.0.0.1`,
  thumbprint `94A2BA9E56013D39D32EBBA5D157FDF15EE4877A`, valid to 2029-03-13, no
  password; the first one this pass used CN `DESKTOP` with `DESKTOP` and
  `192.168.1.227` as well, so a machine reached by its own name needs the
  replacement command from `Documentation/user/config.md`. `Config/Kestrel.cfg` names it with
  `HttpsPort=5001`, `CertificatePassword=` empty and `RedirectHttpToHttps=True`.
  On the live shard, none of these over plain HTTP: `GET /login` answered
  `308` with `Location: https://127.0.0.1:5001/login`, `Host: DESKTOP:5000`
  produced `https://DESKTOP:5001/login`, `?next=%2Fspawn` survived, and
  `POST /api/auth/logout` answered 308 instead of 401. Over TLS:
  `GET https://127.0.0.1:5001/login` answered 200, `/css/site.css` answered 200,
  and `POST /api/auth/logout` sent `Set-Cookie: ...; secure; ...`. Start up
  printed `Listening on https://0.0.0.0:5001` and
  `http://0.0.0.0:5000 redirects to HTTPS; no page or sign in is served over
  plain HTTP.`
- **A browser over trusted TLS, 2026-12-12.** Chromium refused the self-signed
  file first (`ERR_CERT_AUTHORITY_INVALID`). That certificate was then added to
  `CurrentUser\Root` (no administrator rights), and the same browser opened
  `https://localhost:5001` with no warning; `BuffyStaff` signed in through the
  page and the four editors loaded and ran a History restore. The step is in
  `Documentation/user/config.md`. A computer that reaches the shard by its own
  name is not covered: the current SANs are `localhost` and `127.0.0.1` only.
- **Not run:** the `Certificate not found` branch, and a session cookie seen
  with `secure` in a real browser (the flag was seen on the logout path, which
  uses the same `IsSecure` helper).
- Reverse proxy support added 2026-12-09: `Kestrel.TrustForwardedProto` in
  `Config/Kestrel.cfg` (default `False`), `WebSession.TrustForwardedProto`, and
  `IsSecure` extended to read `X-Forwarded-Proto` and take the first entry of a
  comma-separated chain. `.gitignore` gained `*.p12` beside the existing `*.pfx`;
  `git check-ignore` confirms both match a `cert.pfx` / `cert.p12` at any depth.
  Build: `dotnet build NexusUO.sln --no-incremental -v q` with `-p:OutputPath`
  in the temp folder, because a shard was running -> 0 errors, 4 warnings.
- Sign-in limit added 2026-12-09: `Server/LoginThrottle.cs` is new, the private
  attempt map in `WebAuthApi` is deleted in favour of it, and `AccountHandler`
  checks and records in both `EventSink_AccountLogin` and `TryGameLogin`.
  `Config/Accounts.cfg` gained `Accounts.LoginFailureLimit=5` and
  `Accounts.LoginFailureCooldown=00:00:10:00`.
- **Run on 2026-12-09** with a one minute cooldown and a live shard: six
  `POST /api/auth/login` calls with a wrong password gave five 401 replies and a
  sixth `429 Too many failed sign-ins. Try again in 1 minute(s).`; a seventh call
  after 70 seconds returned 401 again, so the cooldown expires and the count
  starts clean. A scratch program calling `LoginThrottle` directly showed the
  same five-then-locked sequence. The first version failed this check: `IsLocked`
  removed a live entry, which wiped the count on every attempt, and the probe
  caught it before the live run.
- **Not run**: a sixth bad password from a game client, and a good password
  clearing a partial count.
- **Run on 2026-12-09** with `Kestrel.TrustForwardedProto=True` and a live shard
  on port 5000. `POST /api/auth/logout` with `X-Forwarded-Proto: https` replied
  with `Set-Cookie: ...; secure; ...`; with no header, and with the header set to
  `http`, the reply had no `secure`; with `https, http` it had `secure` (first
  entry wins); with `HTTPS` it had `secure` (case-insensitive). The flag was then
  put back to `False`, the shard restarted, and the same header was ignored: the
  cookie came back without `secure`, which is the shipped state.
- Status tokens joined the rule on 2026-12-09: `KestrelHost.HandleRequestAsync`
  awaits `GameThread.Run(GlobalTokens.Get)` before `TokenRenderer.Render`, so
  `NetState.Instances` and `Core.StartTime` are read on the game thread. Same
  build as the queue itself.
- **Local HTTPS switched on 2026-12-09**: `Config/Kestrel.cfg` now ships
  `HttpsPort=5001` beside the existing `CertificatePath` and redirect, so the
  default install serves the pages over TLS instead of leaving the certificate
  idle. Config only - no code changed, so no build. The NPM block is unchanged
  and stays the alternative for an install that puts a name and a trusted
  certificate in front of the shard. The shard that was running at the time had
  started before the edit, so it still answered 200 on 5000 and refused 5001.
  After the owner restarted it, the same probe gave
  `http://127.0.0.1:5000/login` -> `308` with
  `Location: https://127.0.0.1:5001/login` and
  `https://127.0.0.1:5001/login` -> `200`, and the owner confirmed the panel
  works in the browser. **Not verified**: the `Secure` flag on a real browser
  sign-in with this certificate, which `curl` cannot show for a session cookie.

- Web layer counters and a token snapshot added 2026-12-10:
  `Server/Crucible/Core/GameThread.cs` now counts `_crossings`, `_drained` and
  `_drainTicks`, and `Report` prints `[GameThread] <n> crossings, <n> drained,
  <ms> ms in the last minute.` once a minute when that minute had work.
  `Server/Crucible/Frameworks/Kestrel/GlobalToken.cs` gained
  `Initialize` (`CallPriority(1990)`), `Refresh` (`Core.Slice`, one second),
  `Publish` and `Build`; `Get` reads the published dictionary with
  `Volatile.Read` instead of reading the world. `KestrelHost.HandleRequestAsync`
  now calls `TokenRenderer.Render(html, GlobalTokens.Get())` with no
  `GameThread.Run`, so a page load no longer crosses the queue. Build:
  `dotnet build NexusUO.sln -c Debug -v q -p:OutputPath=$TEMP/nbg/` -> 0 errors,
  0 warnings.
- **Run on 2026-12-10** on a shard restarted on this build (root build, 0 errors,
  0 warnings). Without a session `GET https://127.0.0.1:5001/status` and `/spawn`
  answered `302` to `/login`, and `http://127.0.0.1:5000/status` answered `308` to
  `https://127.0.0.1:5001/status`. Two `POST /api/auth/login` calls with a wrong
  password answered `401 {"ok":false,"error":"Invalid account or password."}`,
  and the first window printed
  `[GameThread] 2 crossings, 2 drained, 0.5 ms in the last minute.` - one crossing
  per sign-in and nothing else. A second window held 20 `GET /login` page renders
  and one bad sign-in and printed
  `[GameThread] 1 crossings, 1 drained, 0.0 ms in the last minute.`, so twenty
  page renders crossed the queue zero times.
- **Run on 2026-12-10, after the pluralised line**: the shard was stopped with
  `shutdown.request` (save finished in 0.35 s), rebuilt to the root and started
  again; it listened after 8 s. The first window printed
  `[GameThread] 21 crossings, 21 items drained, 48.7 ms in the last minute.` -
  one sign-in plus the spawn manager's first load, 2.3 ms per crossing on
  average, with four `[SpawnWebApi] Regions` lines from two map requests. Every
  window after that printed nothing, so the restart had ended the browser
  session and no page was polling. A later bad sign-in printed
  `[GameThread] 1 crossing, 1 item drained, 0.2 ms in the last minute.`, which is
  the singular form the pluralised line needed.
- **Run on 2026-12-10, signed in with the pages open**: the owner signed in and
  kept `/status` and the spawn manager open in the browser, and the shard printed
  `[GameThread] 18 crossings, 18 items drained, 38.1 ms in the last minute.` for
  the first minute and
  `[GameThread] 8 crossings, 8 items drained, 0.1 ms in the last minute.` for the
  next one. The first minute is the sign-in and the spawn manager's first load,
  about 2.1 ms per crossing; the second is the character and player polls alone,
  about 12 microseconds per crossing, or a tenth of a millisecond for the minute.
  `/status` crosses zero times. The map image already renders in `Task.Run`
  (`SendMapImageAsync`), so the first-load cost is the world reads behind it
  (`GetRegionsAsync`, `GetNodesAsync`, `GetMapsAsync`), not the picture.
- **Run on 2026-12-10, after the per-map region cache**: the shard was stopped
  with `shutdown.request` (gone in 2 s), rebuilt to the root (0 errors,
  0 warnings) and started detached; it listened after 5 s. The owner signed in
  with the spawn manager open on Trammel with **Regions** on. The first minute
  printed `[GameThread] 26 crossings, 26 items drained, 45.1 ms in the last
  minute.` - the cold cache, which built Trammel (389 shapes) and Malas
  (63 shapes) once each. The next minutes printed `30 crossings, 0.2 ms`,
  `24 crossings, 5.3 ms`, `12 crossings, 1.4 ms`, then five minutes of
  `30 crossings, 30 items drained, 0.2 ms`. In those twenty-one minutes the page
  polled `/api/spawn/regions` every four seconds and the handler printed two
  `[SpawnWebApi] Regions` lines in total, so every request after the first was a
  cache hit; a refresh-only minute of 30 crossings now costs 0.2 ms, about
  7 microseconds per crossing, against 2.1 ms per crossing for the first load
  before the cache. No per-request timing exists, so the 0.2 ms covers every
  crossing in that minute, not the regions request alone. A later minute that
  carried five node moves and one rebuilt region answer read
  `[GameThread] 48 crossings, 48 items drained, 48.5 ms`; each move respawns its
  node and queues a spawn database save, so that minute is a content-write
  minute, not a web-layer one.
- **Not run**: `/status` was rendered by the owner in a browser, not by me, so the
  substituted `{{OnlinePlayers}}` and `{{Uptime}}` values were seen on screen but
  never compared against `NetState.Instances`. The drain budget was not reached,
  so `DrainBudgetMilliseconds` and the `DrainBudgetItems` stop still have no
  reading.

- **Sidebar: the guides and the command reference are staff pages,
  2026-12-12.** `KestrelHost.RequiredAccess` now names `/commands`,
  `/documentation` and every `/documentation/<guide>` at
  `WebSessions.MinimumAccess`. The rank order decides the rest: in this tree
  `Seer` sits above `GameMaster`, so the gate is the first staff rank and no
  staff member lost a page they had. Built: `dotnet build NexusUO.sln
  --no-incremental` -> 0 warnings, 0 errors, shard stopped first. Tests:
  `dotnet test Server.Tests --filter WebAccessRulesTests` -> 13 passed, which
  covers the seven paths at `MinimumAccess`, four player pages still at
  `Player`, and `Player < MinimumAccess`. Run: shard restarted with
  `[ContentRegistry] ... 49 node(s), 0 error(s)` and no drift line; `GET
  /commands` with no session answered `302`; a **Seer** session (`BuffyStaff`)
  answered `200` for `/commands`, `/documentation` and
  `/documentation/event-engine`, and that session still carries both sidebar
  links. Run, 2026-12-12, as `BuffyPlayer` (Player): the `/status` sidebar
  carried `/`, `/status` and `/my-characters` only, so both entries were gone.

- **A refused page goes home, 2026-12-12.** `AuthorizeAsync` answers a page above
  the account's rank with `302` to `/` instead of the 403 card, which is removed
  from the host. The API branch keeps its 403 JSON. Built:
  `dotnet build NexusUO.sln --no-incremental` -> 0 warnings, 0 errors (shard
  stopped). Run: shard restarted, `[ContentRegistry] ... 49 node(s), 0 error(s)`;
  a Seer session answered `200` on `/commands`, `/documentation` and
  `/documentation/event-engine`; with no session `/commands` answered `302` to
  `/login?next=...`. Measured with `BuffyPlayer`: `/commands`, `/documentation`,
  `/documentation/event-engine`, `/journal` and `/quest-engine` answered `302` to
  `/`, `/status` and `/my-characters` answered `200`, and `/api/quests/list`
  answered `403` with `This account does not have Seer access.`

- **Account page and password change, 2026-12-17.** Built: `dotnet build
  NexusUO.sln -v q` -> 0 warnings, 0 errors; 23 tests passed, including
  `/account` at Player. On the rebuilt shard, a Player session got 200 on
  `/account` with the form and the sidebar `Account` link; no session got 401 on
  `POST /api/auth/password`; wrong current, short new and mismatched confirmation
  each got 400 with the expected message; a valid change got 200, the old
  password failed and the new one signed in, then the password was restored and
  the original signed in again. The form was not clicked in a browser.
- **Registration page, Website label and switch, 2026-12-17.** Built: 0 warnings,
  0 errors; 27 focused tests passed. On the rebuilt shard with
  `WebAccountCreation=True`, anonymous `GET /register` answered 200 and served
  the form, `/login` linked to `/register`, the sidebar read `Website`, and a
  password change invalidated two test web sessions and disconnected a headless
  game client (`HeadlessPlayer`). With
  `WebAccountCreation=False` and a restart, `/register` answered 302 to
  `/login?next=%2Fregister`, `/login` had no `/register` link, and `POST
  /api/auth/register` answered 403. The switch was returned to `True` and the
  shard restarted. **Not verified:** a successful registration live, the game
  login auto-create path with the switch off, and the browser click on either
  form. (Successful registration and the rate limit were exercised on a
  temporary copy on 2026-12-18; see `accounts.md`.)
- **Registration rate limit, 2026-12-18.** `POST /api/auth/register` now checks
  `RegistrationThrottle` before the game thread. Built: 0 warnings, 0 errors;
  full `Server.Tests` -> 154 passed. On a temporary copy, three valid
  registrations answered 200 and the fourth answered 429; the full sequence is
  in `accounts.md`.

## Stylesheet layout

`site.css` still contains two sheets in one file, but the earlier report that
its first `@media (max-width: 900px)` block never closed does not match the
file. On 2026-12-17 its braces balance to zero, and the second `:root` block
starts at depth 0 after the first media block closes. The second sheet's
`main`, `.page-title`, `.info-card` and `.footer` rules therefore apply at
every width. No browser visual check was run for this note.

## Backlog: ideas from other admin tools (not built)

2026-12-12. `Luke-Tomasello/UOAdmin` was read and compared with this panel. It is
a Windows console client (GPL-3.0, created 2026-12-09) that logs a staff
character into each shard over the game protocol, sends `[...` staff commands,
prints the system messages the shard sends back, and can serve a localhost-only
MCP endpoint plus a read-only WebSocket event stream. The tool itself does not
fit here: this panel is served from inside the shard, so a protocol client that
logs in would duplicate it, and its multi-shard profiles, focus and DPAPI
password cache exist for an operator who runs several shards. Three of its ideas
are worth taking later, in this order.

1. **A local agent bridge.** UOAdmin lets a local program read the shard and run
   one line at a time, behind a mode the operator sets at the keyboard. The panel
   had no equivalent: the only machine-readable routes are content ones, and
   `/api/journal/entries` is the content audit trail, not the shard's runtime
   output. **Built 2026-12-12**, in `agent-bridge.md`:
   `/api/agent/status|events|log|awards|players|journal|history` as the read half,
   `POST /api/agent/run` as the allowlisted action, all behind a loopback check and
   the token in `Config/Agent.token`, modelled on `DiscordApi`. The table `run`
   executes is the command box's, item 3 below.
2. **A live shard feed page. Built 2026-12-12** as `shard-feed.md`. Before it,
   the panel showed none of the shard's runtime output: `journal.html` is the
   content audit, `CrucibleLog` writes warnings to the console only, and
   `Logs/Exceptions` was on disk with no page. UOAdmin's kind tags and mute list
   are the useful half, so `/feed` now reads a bounded in-memory ring of console
   lines, tags each by kind and filters in the browser. The ring, the route and
   the page are one file each; a command box is still item 3.
3. **A narrow command box. Built 2026-12-12** as `command-box.md`. `commands.html`
   was a reference table and `[Kestrel` only opened a browser, so nothing in the
   panel could run `[Events status`. `/console` now runs a ten-row allowlist of
   event and quest commands, and the bridge's `run` route is the same table behind
   the token. `CommandSystem.Handle` was rejected: its reply goes to a character,
   so the rows call the engines and return text. Spawn commands are still out,
   because they print through a character or the console, take a target, or delete
   world entities behind a `confirm` word.

Rejected now, with the reason: the protocol login and packet layer (the panel is
inside the shard), multi-shard focus and aliases (one shard), the DPAPI password
cache (the panel signs in with game accounts), and the UOGateway readiness probe
(`shutdown.request` and the auto-restart work already cover stopping and
starting). Licensing is not an obstacle: this repository is GPL-3.0 as well, so
code may be taken; the plan above takes the ideas, not the code.

Comparison done so far is a read of the README and a read of this panel's routes;
no trial of UOAdmin against this shard was made. All three items are built:
`agent-bridge.md` closed the first with its journal read and `run` route,
`shard-feed.md` is the second, and `command-box.md` is the third - which is also
the page that `run` shares its table with. The spawn commands of the third item
are the one part still open.
