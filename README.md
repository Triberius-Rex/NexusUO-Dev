<div align="center">

# NEXUSUO

**Ultima Online emulation, rebuilt around data instead of constructors.**

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-lightgrey)
![License](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)
![Engine](https://img.shields.io/badge/engine-TrueUO%20%2B%2010%20files-orange)

</div>

---

NexusUO began as an effort to make [TrueUO](https://www.trueuo.com) run natively on Linux. It
does now — but the port was the easy part, and the project kept going: the parts of a shard that
are usually written as code (spawns, creatures, items, quests, events) became **definitions the
runtime interprets**, and the engine was left alone to do what an engine does.

The engine is still TrueUO's. Of 6,178 imported C# files, **10 are modified** — the Linux
portability layer, four event hooks, a region-path fix and one config-backed constant. Everything
else is new work sitting *beside* the core rather than inside it, which is what keeps a future
upstream merge a merge and not an archaeology project.

## The idea

Three decisions carry most of the design:

**1. Middleware, not edits.** [Crucible](Documentation/prototyping-framework.md) is a small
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
| Crucible (script side) | 78 files, 36,573 lines: spawn engine, prototyping, events, quests, tribes |
| Web console | 13 pages on `:5000`, session-auth login |
| Documentation | 26 engineering documents, one per system |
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
server actually runs on. `*.json` is git-ignored on purpose, so a fresh clone starts with the XML
and an empty `Encyclopedia/` — your content is yours, not the repository's.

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

Both are covered in [Documentation/config.md](Documentation/config.md).

## Repository layout

```
Server/              engine core (TrueUO), 10 files diverged from the import
Server/Crucible/     framework host, definitions registry, Kestrel web layer + 13 pages
Scripts/             script layer (RunUO / ServUO lineage)
Scripts/Crucible/    spawn engine, prototyping, events, quests, tribes
Scripts/Custom/      shard content: DeathKnight, EchoOfMondain, XmlAttach, ...
Data/                regions, decoration, store data
Spawns/              XML spawn databases (JSON output is git-ignored)
Encyclopedia/        per-definition metadata (git-ignored, local)
Config/              .cfg per subsystem
Documentation/       one markdown per system, engineering set
Saves/  Backups/     runtime world state and rotated backups (git-ignored)
```

## Documentation

Every system has its own document under `Documentation/`. Start with these:

| Document | Covers |
| --- | --- |
| [prototyping-framework.md](Documentation/prototyping-framework.md) | The definition graph, node model, revision guards |
| [crucible-content-registry.md](Documentation/crucible-content-registry.md) | How frameworks and definitions are discovered |
| [spawn-engine.md](Documentation/spawn-engine.md) | The JSON spawn engine that replaced the timer-driven spawner |
| [content-audit.md](Documentation/content-audit.md) | Revision tokens, audit trail, history snapshots |
| [content-backups.md](Documentation/content-backups.md) | World backup rotation and the audit-trail staging order |
| [config.md](Documentation/config.md) | How config keys resolve, and the two silent failure modes |
| [linux-portability.md](Documentation/linux-portability.md) | Signals, native library resolution, GDI+ fallbacks |
| [licensing.md](Documentation/licensing.md) | What is under which license, and why |

In-game operator commands are listed in [Documentation/user/commands.md](Documentation/user/commands.md).

## License

NexusUO is distributed under the **GNU General Public License v3.0 or later**. The full text is in
[LICENSE](LICENSE).

The tree is a combination of three licenses of origin, which is why v3 is the only coherent target:

- **RunUO / ServUO / TrueUO** code — GPL v2 *or later* (28 files carry the header explicitly)
- **ModernUO** code — GPL v3 *or later* (`Server/HashUtility.cs`, `Server/Logging/*`,
  `Server/Timer/*`)
- **NexusUO**'s own code — GPL v3, as the work above is under

The inherited GPL v2 text is preserved at
[Documentation/licenses/GPL-2.0.txt](Documentation/licenses/GPL-2.0.txt). What is *not* covered by
this license — Ultima Online client data and the third-party content origins — is set out in
[Documentation/licensing.md](Documentation/licensing.md).

## Credits

NexusUO stands on [RunUO](https://www.runuo.com), [ServUO](https://www.serveruo.dev) and
[TrueUO](https://www.trueuo.com) for the engine, and on
[ModernUO](https://github.com/modernuo/ModernUO) for the timer wheel, logging and hashing
components. The Heritage Sovereign elements come from Dan Tasar's system at TrueUO. *Ultima Online*
is a trademark of Electronic Arts; no client data or game assets are distributed here.
