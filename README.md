<div align="center">

# NEXUSUO

**Ultima Online emulation, rebuilt around data instead of constructors.**

**Not a technological fork — a philosophical one: a reformation of how content creation is thought of.**

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-lightgrey)
![License](https://img.shields.io/badge/license-GPL--3.0-blue)
![Engine](https://img.shields.io/badge/engine-TrueUO%20%2B%2023%20files-orange)

</div>

---

NexusUO began as an effort to make [TrueUO](https://www.trueuo.com) run natively on Linux. It
does now — but the port was the easy part, and the project kept going in a different direction
than a fork usually takes.

**This is not a technological fork.** The engine is still TrueUO's: **23 C# files in `Server/`
differ from upstream** — seventeen modified, +1,093/−53, and six new, 2,192 lines: a 168-line login
throttle, a 156-line registration throttle, a 557-line config editor, a 789-line backup store,
a 75-line reward hold lock and a 447-line world lock — which is 24 paths with `Server.csproj`, or
0.38 % of upstream's C# files. The changes are the Linux portability layer, nine event hooks, a
region-path fix, a config-backed constant and the config audit's read tracking, a console writer
that feeds the shard-feed page, the login and registration throttles, the reward hold lock, the
config editor, the backup store, the world lock, a systemd restart guard in `Server/Main.cs`, the
decode half of the compression table, which lets the headless client read our own packets back,
and hardening changes in items, mobiles and world saving.
Everything else is new work sitting *beside* the core rather than inside it, which is what keeps
a future upstream merge a merge and not an archaeology project.

**It is a philosophical fork, and it amounts to a reformation of how content creation is thought
of.** In a conventional shard, content is code: a creature, a spawn point, a quest step is a
class, and changing it means editing C#, rebuilding and restarting. Here content is data that the
runtime interprets. The people who build the frameworks create the tree; the people who build
content manage the leaves — without a compiler, a build step or a copy of the engine's source.

## The idea

Three decisions carry most of the design:

**1. Middleware, not edits.** [Crucible](Documentation/Engineering/prototyping-framework.md) is a small
framework host inside the server. It discovers `IFramework` implementations in both assemblies at
boot, registers their modules, and gets out of the way. New functionality ships as a Crucible
framework; the core stays clean enough to debug and to upgrade.

**2. Content is data.** A creature or a spawn point is a JSON definition plus metadata, not a
class you have to recompile. Definitions can be validated, diffed, versioned and edited by someone
who does not write C#. The people building the frameworks create the tree; the people building
content manage the leaves.

**3. The console is a browser.** The Kestrel host runs inside the same process, serves the
management pages over HTTPS on port 5001 — spawn manager, quest and event editors, a prototyping
lab, an Owner-only settings page, journal, the panel action log, character profiles, command and
help pages — over authenticated sessions that now survive a restart. No external service, no
second deploy. A fresh checkout has no certificate, so it serves plain HTTP
on 5000 and warns at startup until `Config/crucible.pfx` is added.

## Status at a glance

| | |
| --- | --- |
| Engine divergence | 23 C# files against upstream — 17 modified (+1,093/−53) plus 6 new, 2,192 lines — **0.38 %** of upstream's C# files |
| Crucible (server side) | 69 files, 40,037 lines: framework host, content registry, Discord status, Kestrel web layer, config editor, panel audit, session store |
| Crucible (script side) | 109 source files at 63,023 lines plus one committed `Ultima.dll`: spawn engine with scheduling, prototyping, events, quests, tribes, character profiles, decoration scenes, backup routes |
| Web console | 21 HTML files: 19 routed pages, plus not-found and a mobile bar; HTTPS on `:5001` with `:5000` redirecting once a certificate is set; sign-in behind a throttle, and a session that survives a restart |
| Documentation | 56 engineering documents, one per distributed system (52 tracked in git, four kept local), plus 40 end-user pages |
| Tests | 274 test methods in `Server.Tests`: passwords and registration, sign-in and registration limits, sessions, faction switch, ethics switch, faction alignment node, Discord token, content audit, config editor and audit, tribe declarations, profile and daily play-time rules, event and quest validation warnings, script-index duplicates, spawn conversion, web access rules, backup retention, reward holds, world lock, IDOC ticket price, headless packet lengths and vendor trades |

## The distance to TrueUO

Measured 2026-12-20 (61 commits; `e9451f2` plus the uncommitted Factions, Ethics and documentation edits),
against `TrueUO/TrueUO` `master` `7827f45` (2026-12-06), with a fresh clone made that day.
Upstream has still not moved since the November import and is at that commit, so every difference
below is this tree's work and none of it is upstream drift. The method, the commands, the limits
and the way to repeat the pass are in
[divergence-audit.md](Documentation/Engineering/divergence-audit.md).

| Measure | Value |
| --- | --- |
| Upstream files | 6,436 (6,097 `.cs`) |
| Our tree | 7,014 files (6,502 `.cs`) |
| Identical paths | 6,292 |
| Paths that differ | **742** = 11.5 % of upstream's paths: 598 new, 124 modified, 20 removed |
| `.cs` paths that differ | **518** of 6,502 = 8.0 % |
| Engine core (`Server/`) | **23 `.cs`**: 17 modified (+1,093/−53) and 6 new, 2,192 lines (`LoginThrottle.cs` 168, `RegistrationThrottle.cs` 156, `ConfigEditor.cs` 557, `BackupStore.cs` 789, `RewardHoldLock.cs` 75, `WorldLock.cs` 447), plus `Server.csproj` = 24 paths, **0.38 %** |
| Lines in new files | +466,140 |
| `Spawns/AccurateSpawn.xml` | 261,017 lines = **56.0 %** of every new line |

Read the last row first. Strip the spawn XML (261,017 lines) and the committed `Ultima.dll`
(5,200) and the fork is about 199,900 lines of code, tools and documentation, most of it the two
Crucible layers, the 95-file faction work and the 28-file Ethics port. The 20 removed paths
are packaging, not lost ability: `Application/TrueUO.*` became the `NexusUO` project, the two
CrystalPortal gumps were trimmed, and `Data/SpawnDefinitions.xml` became the JSON spawn database.

**What a merge would cost:** 598 new paths land beside upstream untouched, so the work is the 124
modified paths — 18 of them engine paths. Upstream has taken only two commits and one file since
the November import, which makes this the cheapest moment to merge; wait for a busy upstream
month and the same merge is dearer.

Two things count against the tidy number. `Scripts/Crucible/`, `Server/Crucible/` and the faction
and Ethics ports all landed inside commits whose subjects name something else, so a review that goes by subject
reads less than the commit holds. And eight shard-pack scripts are deliberately outside version
control, so a backup that trusts git does not carry them.

## What this adds

The engine is TrueUO's; the work sits beside it. Grouped by what it gives you, with the engineering
document for each.

**Content as data**

- **Spawn engine** — JSON spawn nodes with tiers and progressive spawns replace the timer-driven
  spawner ([spawn-engine.md](Documentation/Engineering/spawn-engine.md)), and spawns can be planned
  by area and exported as a region ([spawn-regions.md](Documentation/Engineering/spawn-regions.md)).
- **Definitions** — a creature, item or behaviour node is a JSON definition with a behaviour graph,
  discovered, validated and revision-checked instead of compiled
  ([prototyping-framework.md](Documentation/Engineering/prototyping-framework.md),
  [crucible-content-registry.md](Documentation/Engineering/crucible-content-registry.md)).
- **Loot and containers** — loot totals matched to the upstream data
  ([loot-fidelity.md](Documentation/Engineering/loot-fidelity.md)), and fillable chests that now
  take their trade from a dungeon region when no vendor is near
  ([fillable-containers.md](Documentation/Engineering/fillable-containers.md)).
- **Decoration scenes** — the `Wanda.dll` plugin for ClassicUO stages items in the client only;
  a Seer uploads the saved scene on the `/wanda` page, the shard checks it and keeps its own copy
  in `Encyclopedia/decorations/`, then places the items by facet with an optional one-off date
  window and removes exactly what it placed
  ([wanda.md](Documentation/Engineering/wanda.md),
  [seer-plugin.md](Documentation/Engineering/seer-plugin.md)).

**Gameplay systems**

- **Event engine and quest engine** — timed events with phases and rewards, including
  Treasures-style seasons and donation drives with points, prizes, pet turn-ins and top-donor
  awards ([event-engine.md](Documentation/Engineering/event-engine.md)), and quests with objectives
  and a hand-off to a player ([quest-engine.md](Documentation/Engineering/quest-engine.md)).
- **Community collections, measured rather than rebuilt** — the Moonglow Zoo, Vesper Museum and
  Britain Library donation boxes are upstream's and stay as they are. The authorable content in
  that shape is the event engine's collection block; this page records what the zoo depends on —
  its cages are spawn nodes — and checks that the JSON spawn set still feeds every donation type
  ([community-collections.md](Documentation/Engineering/community-collections.md)).
- **Tribes and tribe tools** — opposition pairings ([tribes.md](Documentation/Engineering/tribes.md))
  and a browser editor for them ([tribe-tools.md](Documentation/Engineering/tribe-tools.md)).
- **Factions** — the ServUO faction war, four factions and eight towns, ported as an alternative to
  Vice vs Virtue with a veto so only one of the two runs
  ([factions.md](Documentation/Engineering/factions.md)).
- **Ethics** — the ServUO Hero and Evil faction ethic, tied to the Factions switch: join phrases
  at ankhs, eight powers per side, kill power transfer, and persistence
  ([ethics.md](Documentation/Engineering/ethics.md)).
- **Invasion spawners and the DeathKnight pack** — creatures that march a route
  ([invasion-spawners.md](Documentation/Engineering/invasion-spawners.md)), and the RunUO-era
  DeathKnight pack merged into this shard where it still fits the current code
  ([death-knight.md](Documentation/Engineering/death-knight.md)).
- **Inherited systems changed in place** — the champion spawn gained the Horror of Krynn row and a
  per-altar toggle ([champion-system.md](Documentation/Engineering/champion-system.md)), and the
  Ultima Store's hard-coded catalog became a JSON file regenerated from the stock registration
  table ([ultima-store.md](Documentation/Engineering/ultima-store.md)).
- **Camps and flame text** — raidable camps that place around one tile and remove themselves once
  looted ([camps.md](Documentation/Engineering/camps.md)), and `[FlameText` that spells a word in
  pillars of flame ([flame-text.md](Documentation/Engineering/flame-text.md)).
- **Condemned housing** — the IDOC cycle from live UO: the house sign counts down the last decay
  stage, the house collapses into a fence of loot barrels on its own floor outline, and a ledger,
  a plot region and a broker carry the raffle for the plot
  ([idoc.md](Documentation/Engineering/idoc.md)).
- **Character profiles** — RunUO's MyRunUO rebuilt on the live world: your characters plus a
  directory of every player build, strongest first, so a template can be read and a popular build
  spotted; no MySQL tables and no second sign-in
  ([my-characters.md](Documentation/Engineering/my-characters.md)).

**The web console**

- **Kestrel inside the process** — 19 routed pages, HTTPS on `:5001` with `:5000` redirecting once
  a certificate is set, session cookies, four signed-in access levels and a sidebar that hides what a page
  cannot open
  ([hello-world-webux.md](Documentation/Engineering/hello-world-webux.md)).
- **Discord status** — `/api/discord/status`, guarded by a shared token, for a bot to poll
  ([discord-status.md](Documentation/Engineering/discord-status.md)).
- **Agent bridge** — `/api/agent/*`, live shard state as JSON and an allowlisted `run` route for
  event and quest commands, loopback and token only, for a local tool or test script
  ([agent-bridge.md](Documentation/Engineering/agent-bridge.md)).
- **Journal and map** — the content change trail
  ([content-audit.md](Documentation/Engineering/content-audit.md)) and the world map with a density
  overlay ([map-rendering.md](Documentation/Engineering/map-rendering.md)).
- **Settings page** — `/config`, Owner only: it lists every `.cfg` file and key with its comment and
  rewrites one value on one line, keeping every other byte and copying the file to `Config/Backups`
  first ([config.md](Documentation/Engineering/config.md)).
- **Panel action audit and web hardening** — a line for every sign-in, command box run, config save
  and backup action ([panel-audit.md](Documentation/Engineering/panel-audit.md)), plus security
  headers on every answer and sessions that survive a rebuild
  ([web-security.md](Documentation/Engineering/web-security.md)).

**Operations**

- **Account passwords** — PBKDF2 hashing with a documented way back, web account registration and
  password changes that end every web session and kick game connections, and five failed sign-ins
  from one address stop that address for a cooldown
  ([accounts.md](Documentation/Engineering/accounts.md)).
- **Backups, load order, Linux** — the backup rotation, a kept copy outside it, and a restore queued
  for the next start with the replaced world kept first
  ([content-backups.md](Documentation/Engineering/content-backups.md)),
  script load order and how to disable a file ([script-index.md](Documentation/Engineering/script-index.md)),
  and the layer that made the engine run on Linux ([linux-portability.md](Documentation/Engineering/linux-portability.md)).
- **One shard per folder** — `world.lock` refuses a second process in the same folder with the name
  of the one that holds it, and takes over a lock left by a process that is gone
  ([world-lock.md](Documentation/Engineering/world-lock.md)).
- **Headless client** — a protocol client beside the shard that logs in like a player and reports
  what the server sent, so a change can be checked without a person at the client
  ([headless-client.md](Documentation/Engineering/headless-client.md)).
- **Config reference** — 34 files and 192 live keys, with the two ways a setting is silently
  ignored ([config.md](Documentation/Engineering/config.md)).
- **Tests** — 274 test methods in `Server.Tests` cover the rules that break quietly: password
  hashing and registration, the sign-in and registration limits, session cookies, the faction and
  ethics switches, the faction alignment node, the Discord token, content revisions, the config editor and audit, tribe declarations,
  script-index duplicates, the profile and daily play-time rules, event and quest validation
  warnings, web access rules, backup retention, reward holds, the world lock, the spawn converter,
  and headless packet and vendor-trade handling.

## Requirements

- **.NET 10 SDK** (the projects target `net10.0`)
- An **Ultima Online 2D client installation** — the client data is not distributed with this repo
- Windows 10/11 or Linux (x64)

## Quick start

```bash
git clone git@github.com:Triberius-Rex/NexusUO-Dev.git
cd NexusUO-Dev
dotnet build NexusUO.sln

./NexusUO.exe          # Windows
dotnet NexusUO.dll     # Linux
```

The build writes into the repository root (`OutputPath` is `..\`), so the executable and the source
share a directory. Stop a running shard with `shutdown nosave` before rebuilding — the binaries are
locked while it runs.

### Point it at your client

A folder pinned in `Config/DataPath.cfg` wins. On Windows, NexusUO then reads the EA Games
registry key; on Linux it tries `NEXUSUO_DATA`, `UO_DIR`, `UO_DATA`, `ULTIMA_ONLINE`, then the XDG
locations, `/usr/share/ultima-online`, `/usr/local/share/ultima-online` and `/opt/ultima-online`.
The registry lookup is compiled out with the `NEXUSUO_NO_REGISTRY` build symbol.

### Ports

| Service | Where it is configured | Default |
| --- | --- | --- |
| Game listener | `Config/Server.cfg` → `Port` | `2593` |
| Web console, plain | fixed at `5000` in `KestrelHost` | redirects to HTTPS when a certificate is set |
| Web console, HTTPS | `Config/Kestrel.cfg` → `HttpsPort` + `CertificatePath` | `5001` with `Config/crucible.pfx`, off without it |

## Content lives in data, not code

The XML spawn databases in `Spawns/` are the import format; the JSON definitions are what the
server actually runs on. `*.json` is ignored on purpose, with exceptions: `Encyclopedia/` is
tracked, and so are three `Data/*.json` files (the store catalogue, promo codes and tribes), so an
authored definition has a diff and a revert like source does. `Spawns/` stays out,
because the shard writes it. Your world is yours, not the repository's.

| In game | What it does |
| --- | --- |
| `[MigrateSpawns` | Rebuild the JSON set from XML (undoes hand pruning — use sparingly) |
| `[BuildWorld` | Regenerate world content from the spawn definitions |
| `[JsonReload` | Re-read definitions without rewriting the database |
| `[JsonSave` | Write the in-memory set over the file after an external edit |
| `[Wanda list` / `place` / `remove` | List stored decoration scenes, place one (with an optional date window), or remove it (Seer) |

## Configuration

One `.cfg` per subsystem in `Config/`. Two things are worth knowing before you trust a setting you
just changed:

- **Keys are scoped by file name.** `Config/Server.cfg` is read as `Server.Port`, not `Port`.
- **A leading `@` forces the default.** `@Port=2595` parses fine, logs nothing, and ignores the
  value — the single most invisible way to break a setting in this tree.

Both are covered in [Documentation/Engineering/config.md](Documentation/Engineering/config.md).

## Repository layout

```
Server/              engine core (TrueUO), 23 C# files diverged from upstream
Server/Crucible/     framework host, definitions registry, Kestrel web layer + 21 HTML files
Headless/            protocol client for automated in-game checks
Scripts/             script layer (RunUO / ServUO lineage)
Scripts/Crucible/    spawn engine, prototyping, events, quests, tribes, character profiles, decoration scenes
Scripts/Services/    ported services: Factions, Ethics
Scripts/Custom/      shard content: DeathKnight, XmlAttach, DoorPlacer, ...
Data/                regions, decoration, store data
Spawns/              XML spawn databases (JSON output is git-ignored)
Encyclopedia/        authored definitions, tracked beside the code
Config/              .cfg per subsystem
Documentation/       Engineering/ per-system engineering docs, user/ end-user guides
Tools/               helper tools beside the shard (Ghost client)
Saves/  Backups/     runtime world state and rotated backups (git-ignored)
Wanda.zip            ClassicUO plugin release for the Wanda decoration scenes
```

## Documentation

One file name per system, in two trees:

- `Documentation/Engineering/` — how each system is built: architecture, decisions, rejected
  alternatives, verification status, known gaps. Start with the table below.
- `Documentation/user/` — how players, staff and operators use it: commands with access levels,
  gump labels, web pages, safe procedures. Index: [user/README.md](Documentation/user/README.md).

| Engineering document | Covers |
| --- | --- |
| [crucible-content-registry.md](Documentation/Engineering/crucible-content-registry.md) | How frameworks and definitions are discovered |
| [prototyping-framework.md](Documentation/Engineering/prototyping-framework.md) | The definition graph, node model, revision guards |
| [node-survey.md](Documentation/Engineering/node-survey.md) | Inventory of the behaviour graph behind the definitions |
| [config.md](Documentation/Engineering/config.md) | How config keys resolve, and the two silent failure modes |
| [accounts.md](Documentation/Engineering/accounts.md) | Password hashing, the way back, and the sign-in limit |
| [bans-and-firewall.md](Documentation/Engineering/bans-and-firewall.md) | Account bans, address blocks and how to undo them |
| [script-index.md](Documentation/Engineering/script-index.md) | Script load order and how to disable a file |
| [spawn-engine.md](Documentation/Engineering/spawn-engine.md) | The JSON spawn engine that replaced the timer-driven spawner |
| [spawn-regions.md](Documentation/Engineering/spawn-regions.md) | Authoring spawns by area, and the region export |
| [creature-spawn-proof.md](Documentation/Engineering/creature-spawn-proof.md) | The probe that measures spawn and loot parity with upstream |
| [invasion-spawners.md](Documentation/Engineering/invasion-spawners.md) | Creatures that march a route |
| [loot-fidelity.md](Documentation/Engineering/loot-fidelity.md) | Matching loot totals to upstream data |
| [fillable-containers.md](Documentation/Engineering/fillable-containers.md) | Chests that refill, and the dungeon-region fallback |
| [content-audit.md](Documentation/Engineering/content-audit.md) | Revision tokens, audit trail, history snapshots |
| [content-backups.md](Documentation/Engineering/content-backups.md) | World backup rotation and the audit-trail staging order |
| [event-engine.md](Documentation/Engineering/event-engine.md) | Timed events with phases and rewards |
| [quest-engine.md](Documentation/Engineering/quest-engine.md) | Quests, objectives and hand-off to a player |
| [quest-themes-and-event-gaps.md](Documentation/Engineering/quest-themes-and-event-gaps.md) | Survey of stock quest themes and the Event Engine gaps still open |
| [champion-system.md](Documentation/Engineering/champion-system.md) | The champion spawn, and the Horror of Krynn additions |
| [idoc.md](Documentation/Engineering/idoc.md) | The condemned-housing cycle: decay stages, the barrel fence, the plot ledger and the raffle |
| [death-knight.md](Documentation/Engineering/death-knight.md) | The Death Knight encounter |
| [tribes.md](Documentation/Engineering/tribes.md) | Opposition pairings |
| [tribe-tools.md](Documentation/Engineering/tribe-tools.md) | The tribe pairing editor |
| [community-collections.md](Documentation/Engineering/community-collections.md) | The inherited donation boxes, and the spawn-node interface behind the zoo cages |
| [factions.md](Documentation/Engineering/factions.md) | The faction war, ported, and how it shares the shard with Vice vs Virtue |
| [ethics.md](Documentation/Engineering/ethics.md) | The Hero and Evil faction ethic: join rules, powers, power transfer and persistence |
| [door-placer.md](Documentation/Engineering/door-placer.md) | Placing doors and gates with exact facing |
| [ultima-store.md](Documentation/Engineering/ultima-store.md) | The Ultima Store catalog, its pricing and promo codes |
| [sector-activation.md](Documentation/Engineering/sector-activation.md) | World wake-up behaviour |
| [map-rendering.md](Documentation/Engineering/map-rendering.md) | The world map and the density overlay |
| echo-of-mondain.md (local only) | The Echo of Mondain encounter |
| moving-fire-wall.md (local only) | The moving fire wall |
| [hello-world-webux.md](Documentation/Engineering/hello-world-webux.md) | How to add a web page or an API route |
| [web-access.md](Documentation/Engineering/web-access.md) | Seer access to the web console: route gates, session rules, what a guest may open |
| [web-security.md](Documentation/Engineering/web-security.md) | The security headers on every answer, and the sessions that survive a restart |
| [panel-audit.md](Documentation/Engineering/panel-audit.md) | The line written for every sign-in, command box run, config save and backup action |
| [world-lock.md](Documentation/Engineering/world-lock.md) | One shard per folder, and the lock left by a process that is gone |
| [agent-bridge.md](Documentation/Engineering/agent-bridge.md) | The token-guarded JSON bridge for a local tool: live state and allowlisted event/quest commands |
| [shard-feed.md](Documentation/Engineering/shard-feed.md) | The live console feed served at `/feed` |
| [command-box.md](Documentation/Engineering/command-box.md) | The allowlisted command box served at `/console` |
| [discord-status.md](Documentation/Engineering/discord-status.md) | The token-guarded status address a Discord bot polls |
| [linux-portability.md](Documentation/Engineering/linux-portability.md) | Signals, native library resolution, GDI+ fallbacks |
| [auto-restart.md](Documentation/Engineering/auto-restart.md) | The scheduled restart, and why the Linux relaunch did nothing |
| [shutdown-request.md](Documentation/Engineering/shutdown-request.md) | Asking the running shard to save and stop, without its console |
| [licensing.md](Documentation/Engineering/licensing.md) | What is under which license, and why |
| [my-characters.md](Documentation/Engineering/my-characters.md) | Character profiles built from the live world, replacing the MySQL copy |
| [divergence-audit.md](Documentation/Engineering/divergence-audit.md) | How far the tree is from TrueUO, how that is measured, and how to repeat it |
| [game-loop.md](Documentation/Engineering/game-loop.md) | One pass of the loop, how it paces itself, and what the spin cost |
| [camps.md](Documentation/Engineering/camps.md) | Raidable camps that place around a tile and clean themselves up |
| [flame-text.md](Documentation/Engineering/flame-text.md) | `[FlameText`: a word spelled in pillars of flame |
| [headless-client.md](Documentation/Engineering/headless-client.md) | The protocol client for automated in-game checks |
| [seer-plugin.md](Documentation/Engineering/seer-plugin.md) | The client-side staging plugin: hook and packet history, panel and build |
| [wanda.md](Documentation/Engineering/wanda.md) | Wanda decoration scenes: upload, placement, windows, removal, and the Wanda.dll plugin |

In-game operator commands are listed in [Documentation/user/commands.md](Documentation/user/commands.md).

## License

NexusUO is distributed under the **GNU General Public License v3.0**. The full text is in
[LICENSE](LICENSE).

The tree was published as GPL v2.0 until 2026-12-09. It moved to v3 because its files do not all
carry the same grant:

- **218 NexusUO-authored source files** say GPL **v3 or later** through an SPDX notice
  (`Server/Crucible/**`, `Scripts/Crucible/**`, `Headless/**`, `Server.Tests/**` and four new
  helper files).
- **8 files** (`Server/HashUtility.cs`, `Server/Logging/*`, `Server/Timer/*`) say GPL **v3 or
  later**. They came in with the TrueUO import, which ships them the same way.
- **20 inherited RunUO files** say GPL **v2 or later**, and RunUO's original engine notices say
  the same.
- **13 X-RunUO files** say LGPL **v3 or later**; **1 Vita-Nex file** carries an MIT notice.
- **About 6,273 files** carry no header. They take the notice that shipped with TrueUO, which says
  "version 2 … or any later version", and GPL v2 §9 gives the recipient that choice when no
  version is specified.

v3 covers the ModernUO files and every group with an explicit or-later notice. The open question
is whether the unheadered ServUO/TrueUO contributions were meant as v2-or-later; see the request to
TrueUO in `licensing.md`. The inherited headers are never removed: they are grants from their
authors, and they already permit v3.

Ultima Online client data is Electronic Arts' and is not distributed here. The full inventory,
the spawn-data provenance and the remaining questions are set out in
[Documentation/Engineering/licensing.md](Documentation/Engineering/licensing.md).

## Credits

NexusUO stands on [RunUO](https://www.runuo.com), [ServUO](https://www.serveruo.dev) and
[TrueUO](https://www.trueuo.com) for the engine, and on
[ModernUO](https://github.com/modernuo/ModernUO) for the timer wheel, logging and hashing
components. The Heritage Sovereign elements come from Dan Tasar's system at TrueUO. *Ultima Online*
is a trademark of Electronic Arts; no client data or game assets are distributed here.
