<div align="center">

# NEXUSUO

**Ultima Online emulation, rebuilt around data instead of constructors.**

**Not a technological fork — a philosophical one: a reformation of how content creation is thought of.**

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-lightgrey)
![License](https://img.shields.io/badge/license-GPL--2.0-blue)
![Engine](https://img.shields.io/badge/engine-TrueUO%20%2B%2010%20files-orange)

</div>

---

NexusUO began as an effort to make [TrueUO](https://www.trueuo.com) run natively on Linux. It
does now — but the port was the easy part, and the project kept going in a different direction
than a fork usually takes.

**This is not a technological fork.** The engine is still TrueUO's: of 6,178 imported C# files,
**10 are modified** — the Linux portability layer, four event hooks, a region-path fix and one
config-backed constant. Everything else is new work sitting *beside* the core rather than inside
it, which is what keeps a future upstream merge a merge and not an archaeology project.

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

**3. The console is a browser.** The Kestrel host runs inside the same process on port 5000 and
serves management pages — spawn manager, quest and event editors, a prototyping lab, journal,
content registry — over authenticated sessions. No external service, no second deploy.

## Status at a glance

| | |
| --- | --- |
| Engine divergence | 10 files, +299/−14 — **98.5 %** of the imported tree untouched |
| Crucible (server side) | 63 files: framework host, content registry, Kestrel web layer |
| Crucible (script side) | 78 files, 37,170 lines: spawn engine, prototyping, events, quests, tribes |
| Web console | 13 pages on `:5000`, session-auth login |
| Documentation | 28 engineering documents, one per system |
| Tests | none yet — verification is by build plus live shard observation |

## Requirements

- **.NET 10 SDK** (the projects target `net10.0`)
- An **Ultima Online 2D client installation** — the client data is not distributed with this repo
- Windows 10/11 or Linux (x64 or arm64)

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

NexusUO looks for the client folder in this order: `NEXUSUO_DATA`, `UO_DIR`, `UO_DATA`,
`ULTIMA_ONLINE`, XDG paths and `/usr/share/ultima-online`, then the registry (Windows only). You can
also pin it in `Config/DataPath.cfg`. Set `NEXUSUO_NO_REGISTRY=1` to skip the registry entirely.

### Ports

| Service | Where it is configured | Default |
| --- | --- | --- |
| Game listener | `Config/Server.cfg` → `Port` | `2593` |
| Web console (Kestrel) | `KestrelHost.cs` → `ListenAnyIP` | `5000` |

## Content lives in data, not code

The XML spawn databases in `Spawns/` are the import format; the JSON definitions are what the
server actually runs on. `*.json` is ignored on purpose, with one exception: `Encyclopedia/` is
tracked, so an authored definition has a diff and a revert like source does. `Spawns/` stays out,
because the shard writes it. Your world is yours, not the repository's.

| In game | What it does |
| --- | --- |
| `[MigrateSpawns` | Rebuild the JSON set from XML (undoes hand pruning — use sparingly) |
| `[BuildWorld` | Regenerate world content from the spawn definitions |
| `[JsonReload` | Re-read definitions without rewriting the database |
| `[JsonSave` | Write the in-memory set over the file after an external edit |

## Configuration

One `.cfg` per subsystem in `Config/`. Two things are worth knowing before you trust a setting you
just changed:

- **Keys are scoped by file name.** `Config/Server.cfg` is read as `Server.Port`, not `Port`.
- **A leading `@` forces the default.** `@Port=2595` parses fine, logs nothing, and ignores the
  value — the single most invisible way to break a setting in this tree.

Both are covered in [Documentation/Engineering/config.md](Documentation/Engineering/config.md).

## Repository layout

```
Server/              engine core (TrueUO), 10 files diverged from the import
Server/Crucible/     framework host, definitions registry, Kestrel web layer + 13 pages
Scripts/             script layer (RunUO / ServUO lineage)
Scripts/Crucible/    spawn engine, prototyping, events, quests, tribes
Scripts/Custom/      shard content: DeathKnight, XmlAttach, DoorPlacer, ...
Data/                regions, decoration, store data
Spawns/              XML spawn databases (JSON output is git-ignored)
Encyclopedia/        authored definitions, tracked beside the code
Config/              .cfg per subsystem
Documentation/       Engineering/ per-system engineering docs, user/ end-user guides
Saves/  Backups/     runtime world state and rotated backups (git-ignored)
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
| [script-index.md](Documentation/Engineering/script-index.md) | Script load order and how to disable a file |
| [spawn-engine.md](Documentation/Engineering/spawn-engine.md) | The JSON spawn engine that replaced the timer-driven spawner |
| [spawn-regions.md](Documentation/Engineering/spawn-regions.md) | Authoring spawns by area, and the region export |
| [creature-spawn-proof.md](Documentation/Engineering/creature-spawn-proof.md) | The probe that measures spawn and loot parity with upstream |
| [invasion-spawners.md](Documentation/Engineering/invasion-spawners.md) | Creatures that march a route |
| [loot-fidelity.md](Documentation/Engineering/loot-fidelity.md) | Matching loot totals to upstream data |
| [fillable-containers.md](Documentation/Engineering/fillable-containers.md) | Chests that refill from a weighted loot pack |
| [content-audit.md](Documentation/Engineering/content-audit.md) | Revision tokens, audit trail, history snapshots |
| [content-backups.md](Documentation/Engineering/content-backups.md) | World backup rotation and the audit-trail staging order |
| [event-engine.md](Documentation/Engineering/event-engine.md) | Timed events with phases and rewards |
| [quest-engine.md](Documentation/Engineering/quest-engine.md) | Quests, objectives and hand-off to a player |
| [champion-system.md](Documentation/Engineering/champion-system.md) | The champion spawn |
| [death-knight.md](Documentation/Engineering/death-knight.md) | The Death Knight encounter |
| [tribes.md](Documentation/Engineering/tribes.md) | Opposition pairings |
| [tribe-tools.md](Documentation/Engineering/tribe-tools.md) | The tribe pairing editor |
| [door-placer.md](Documentation/Engineering/door-placer.md) | Placing doors and gates with exact facing |
| [ultima-store.md](Documentation/Engineering/ultima-store.md) | The Ultima Store's stock and pricing |
| [sector-activation.md](Documentation/Engineering/sector-activation.md) | World wake-up behaviour |
| [map-rendering.md](Documentation/Engineering/map-rendering.md) | The world map and the density overlay |
| [hello-world-webux.md](Documentation/Engineering/hello-world-webux.md) | How to add a web page or an API route |
| [linux-portability.md](Documentation/Engineering/linux-portability.md) | Signals, native library resolution, GDI+ fallbacks |
| [licensing.md](Documentation/Engineering/licensing.md) | What is under which license, and why |
| [echo-of-mondain.md](Documentation/Engineering/echo-of-mondain.md) | A personal encounter, kept on one machine — see below |
| [moving-fire-wall.md](Documentation/Engineering/moving-fire-wall.md) | Personal staff fire tools — see below |

Two systems are personal work rather than part of the shared shard: the **Echo of Mondain**
encounter (`Scripts/Services/EchoOfMondain/`) and the staff fire tools (`[MovingFireWall`,
`[FireCircle`). Their code is git-ignored on purpose, so a clone builds without it; their pages
stay in this tree because they describe decisions that still apply.

In-game operator commands are listed in [Documentation/user/commands.md](Documentation/user/commands.md).

## License

NexusUO is distributed under the **GNU General Public License v2.0**, the same license as the
TrueUO tree it derives from. The full text is in [LICENSE](LICENSE).

Three origins meet in this repository, and one of them is still open:

- **RunUO / ServUO / TrueUO** code — GPL v2; the 20 inherited RunUO files say "v2 or later"
- **NexusUO**'s own code — GPL v2, following the tree it lives in
- **ModernUO** components — GPL **v3** (`Server/HashUtility.cs`, `Server/Logging/*`,
  `Server/Timer/*`). These came in with the TrueUO import, which ships them the same way, and they
  cannot be redistributed under v2 — the one item still to resolve, by grant or replacement

Ultima Online client data is Electronic Arts' and is not distributed here. The full inventory,
the spawn-data provenance and the open licensing question are set out in
[Documentation/Engineering/licensing.md](Documentation/Engineering/licensing.md).

## Credits

NexusUO stands on [RunUO](https://www.runuo.com), [ServUO](https://www.serveruo.dev) and
[TrueUO](https://www.trueuo.com) for the engine, and on
[ModernUO](https://github.com/modernuo/ModernUO) for the timer wheel, logging and hashing
components. The Heritage Sovereign elements come from Dan Tasar's system at TrueUO. *Ultima Online*
is a trademark of Electronic Arts; no client data or game assets are distributed here.
