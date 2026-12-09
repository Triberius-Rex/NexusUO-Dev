# Hello World (WebUX)

Hello World is the web surface of the shard: a small Kestrel host inside the
server process that serves server-rendered HTML pages and JSON APIs.

## Files

| Path | Role |
| --- | --- |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Host, routing, auth, page rendering |
| `Server/Crucible/Pages/*.html` | Pages (`home`, `status`, `journal`, `documentation`, `commands`, `spawn-manager`, `prototyping-lab`, `quest-engine`, `event-engine`, `tribe-tools`, `login`, `notfound`) |
| `Server/Crucible/Pages/css/site.css` | Site stylesheet |
| `Config/Links.cfg` | Addresses for the `Roadmap` and `Community` sidebar entries |
| `Server/Crucible/Core/` | `TokenRenderer`, `GlobalTokens` |
| `Scripts/**/Web/*Api.cs` | Feature APIs discovered by reflection |

## How a request is handled

1. `KestrelHost.HandleRequestAsync` lowercases the path.
2. `AuthorizeAsync` — everything except `/login`, `/signin`, `/favicon.ico`,
   `/css/*` and `/api/auth/*` needs a valid web session; unauthenticated page
   requests redirect to `/login?next=`, API requests get a 401 JSON body.
3. Framework APIs are tried first: every `IKestrelApi` in the loaded assemblies is
   instantiated once and asked `CanHandle(path)`.
4. `/css/*` is served from `Server/Crucible/Pages/css`.
5. Otherwise the path is mapped to a page file, rendered through
   `TokenRenderer.Render(html, GlobalTokens.Get())`, and returned as `text/html`.

## Access levels

- Default for a signed-in account: `AccessLevel.Player`.
- Staff only (`WebSessions.MinimumAccess`, currently `GameMaster`): `/spawn`,
  `/spawn-manager`, `/spawn/*`, `/api/spawn/*`, and `/journal` +
  `/api/journal/*` (the content audit names accounts and document ids).
- Seer and above (`WebSessions.LabMinimumAccess`): `/prototyping-lab`,
  `/api/proto/*`, `/quest-engine` and `/api/quests/*`. These are one rank
  stricter because they write the same authored-content store: a definition is
  an arbitrary compiled type plus a behaviour graph and loot, and a quest names
  those definitions and moves rewards into the world.

All three staff areas write content definitions; player-visible pages do not. A
lower-ranked account stays signed in - it gets the 403 page for the Lab or the
Quest Builder and the `{"ok":false,"error":"This account does not have Seer access."}`
body for their APIs, rather than a redirect to sign in.

**Sign out is on every page.** The sidebar's `Session` group holds a `Sign Out`
entry; it clears the `crucible_web` cookie through `POST /api/auth/logout`
(`WebAuthApi.HandleLogoutAsync`) and sends the browser to `/login`. It is plain
HTML plus a guarded `fetch` in each page file (the handler returns early when
`#signOut` is absent), so it needs no page route and is not affected by the nav
filter (its `href` is `#`, not a page).

**Journal and Event Engine stay at `Player` on purpose.** Both are static
previews today: they describe what is planned and hold no data beyond their own
markup, so there is nothing to protect. When either stops being a placeholder -
a working API, live journal entries, real authoring - it is gated the same way:
add its path prefix to `RequiredAccess` with the rank it deserves and the menu
entry disappears on its own, since hiding derives from that one function. The
Quest Engine used to be in this group; it now has a working builder and moved to
Seer with the Lab.

**Menu entries follow the same rule.** `KestrelHost.HideInaccessibleLinks` runs
over every page after token rendering and removes each `<a href="/...">...</a>`
whose target this account cannot open according to `RequiredAccess`, so a player
never sees Prototyping Lab, Quest Engine or Spawn Manager in the sidebar and a
GameMaster never sees the Lab or the Quest Engine. The sidebar markup stays
identical in all twelve page files - the filter is the single place the rule
lives - and typing a hidden URL still returns the 403 page, since hiding is
presentation, not authorisation.

**One navigation block, twelve copies.** Every page that shows a sidebar carries
the same markup: the `NexusUO` wordmark and tagline, then `Hello World` (Home,
Status), `Creation` (Prototyping Lab, Spawn Manager, Quest Engine, Event Engine,
Tribe Tools), `Operations` (Journal), `Community` (Documentation, Commands,
Roadmap, Community) and `Session` (Sign Out). Only the `active` class moves - the
page's own address on its own page, and none on `notfound.html`. Pages are not
templated, so a new entry is still an edit to each file, but the block is
byte-identical between them apart from that class. `spawn-manager.html` used to
carry a short nav of its own and now matches the rest; `spawn.html` is no longer
routed (`/spawn` serves `spawn-manager.html`) but its nav is kept in step too.
`login.html` is the only page without a sidebar, by design: it is the signed-out
card.

## Roadmap and Community links

The last two entries in the `Community` group have no page here: they point at
the shard owner's own road map and community site. `Config/Links.cfg` supplies
the two addresses, so an owner can link back to their own sites without editing
twelve HTML files:

```
Roadmap=https://example.com/roadmap
Community=https://example.com/discord
```

- The Config keys are `Links.Roadmap` and `Links.Community` - the file name is
the scope. `KestrelHost.ApplyConfigurableLinks` reads them with `Config.Find`
and runs after `TokenRenderer` and before `HideInaccessibleLinks`.
- Each anchor opts in with `data-config-link="Links.Roadmap"` (or
  `Links.Community`), so the renderer knows which key supplies its `href` and
the sidebar stays one block on all twelve pages. The same attribute adds the
next entry of this kind without new code.
- A full `http(s)://` address becomes the `href` and the anchor gains
  `target="_blank" rel="noopener"`: the owner's site opens in a new tab, never
  in place of a page that may hold an unsaved edit. A rooted path (`/news`) is
  used as written, in the same tab.
- An empty value, a missing key, or a value that is neither of those (say
  `javascript:...` or `//host`) removes the whole anchor from the delivered
  page. An entry is a promise that something opens, and the shipped file leaves
  both values empty, so a default install shows no dead links where `/roadmap`
  and `/community` used to fall through to `notfound.html`. Nothing serves
  those two paths.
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
sidebar. Access is the default `Player`; the `Documentation` menu entry already
existed, it simply had no page behind it.

The guides are user-facing, not engineering notes: short sentences, buttons
named as they appear, and only the concepts a creator meets. Their kind lists
come from the code, not memory: five quest objectives and two reward kinds from
`QuestApi`, six event steps from `EventActionKinds` (announce, spawn, clear,
gate, reward, collector) and three event objectives from `EventObjectiveKinds` (slay,
visit, quest),
the spawn node fields from the manager's form, and the node titles the Lab
palette returns.

Each creation page links to its own guide: the five tool pages carry a
`.help-link` pill next to the heading ("How to use this tool") pointing at
`/documentation/<tool>`. The pill is one rule in `site.css`, so a new tool needs
the one line, not its own styles.

## Command reference page

`/commands` serves `Pages/commands.html`: every command NexusUO adds, with its
arguments, the access level it needs and what it is for. It is the web rendition
of `Documentation/user/commands.md`, which says so in its lead line; the two are
kept in step by hand, so an edit to either wants the other.

- Thirteen sections — spawn engine, spawn node tools, invasions, events, quests,
  prototypes, tribes, doors and attachments, content generators, ultima store,
  echo of mondain, moving wall of fire, diagnostics, stock commands, cautions —
  one `<table class="cmd-table">` each, wrapped in
  `.cmd-table-wrap` so the command column can stay `white-space: nowrap` without
  pushing the page sideways on a narrow window.
- The section nav (`.cmd-nav`) is built from the twelve `<h2>` anchors and stays
  sticky beside the tables; each `<article class="cmd-section">` carries the id,
  so a copied `#spawn-engine` link lands on the section.
- Static and unpersonalised: no tokens, no API, and the page is read from disk on
  each request like every other, so HTML edits show on reload without a rebuild.
- Access is the default `Player`, the same as `/documentation`. The commands it
  lists still refuse below their own in-game level - the page is a reference, not
  a grant.
- The sidebar entry sits in the Community group after Documentation, on every
  page that carries the sidebar; `login.html` is the only page without one.
  `HideInaccessibleLinks` leaves it visible because
  `RequiredAccess("/commands")` is the default.

**Branding.** The wordmark at the top of the sidebar stays `NexusUO`. Every
other brand surface says `Hello World`: page `<title>`s, the `eyebrow` line on
the status, journal, spawn and event pages, the login card, the 403 page built in
`KestrelHost`, and `StatusPageDataSource.Version`, which the status page prints.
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

## Notes

- The host listens with `ListenAnyIP(5000)`, not loopback-only.
- Pages are read from disk on each request, so HTML/CSS edits are live; compiled
  changes need a rebuild and a shard restart.
- The site stylesheet exposes `--accent-color`, `--card-background`,
  `--card-border`, `--text-color`, `--secondary-text` and `--sidebar-width`;
  workspace pages (spawn manager, Prototyping Lab) override `main.container`
  width and margin to use the full window.

## Verification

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
  `Roadmap` and `Community` anchors. Build:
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

## Known issue (not changed here)

`site.css` contains two stylesheets in one file and the first
`@media (max-width: 900px)` block is never closed, so every rule after it —
the second sheet's `main`, `.page-title`, `.info-card` and `.footer` — applies
only below 900px. The pages look right because the first sheet defines the
classes they use, and closing the block would change desktop layout. Worth a
separate pass with a visual check on status and home.
