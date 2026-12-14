# Upstream review: ServUO, ModernUO and UOJS

## Purpose and the problem it solves

NexusUO is a fork of a TrueUO/RunUO tree, so the question "is there something in
another emulator we should have" is asked repeatedly and answered from memory.
This page is the answer with proof: three upstream repositories were downloaded,
read and compared with our tree, candidate by candidate, and every claim carries
a path.

It is a planning page. Nothing in it is built, and the shard owner deferred the
work on 2026-12-13 ("ignore it for now"), so the page exists to stop a repeat
survey being done from scratch.

## File map

| File | Owns |
| --- | --- |
| this page | the method, the candidates, the licence answer and the rejected list |

No `.cs` file belongs to this system. If a candidate is later adopted, it gets
its own engineering and user page, and this page keeps only a pointer to it.

## Method

On 2026-12-13, three source archives were downloaded to a temp folder with
`curl` from `codeload.github.com`, unpacked, read, and then deleted:

| Source | Ref | Size | Files |
| --- | --- | --- | --- |
| `ServUO/ServUO` | `pub57` | 6.6 MB archive | 6,323 `.cs` |
| `modernuo/ModernUO` | `main` | 4.3 MB archive | 4,326 `.cs` |
| `UOJS/UOJS-Server` | `main` | 9.1 MB archive | 2,830 `.ts` |

Each tree was surveyed by folder, then judged against what our own
`Documentation/Engineering/` already describes, so a candidate means "absent from
our tree" and not "new to us". The strongest claims were then rechecked against
our own source before this page was written, and two were wrong; see
"Corrections" below.

Two name-level comparisons were used. ServUO: every `.cs` basename against our
`Scripts/` and `Server/` basenames, which found 373 names with no counterpart,
mostly `Services/XmlSpawner` (76), `Services/Reports` (34), `Gumps/Guilds` (27),
`Items/Quest` (25) and `Services/Ethics` (24). ModernUO: a folder-level
comparison only, because it is a rewrite and file names do not correspond.

## Licences: only ModernUO's code may be copied

This decides the shape of every candidate, so it comes first.

| Source | Grant | Can we copy code? |
| --- | --- | --- |
| ServUO | `LICENSE` is GPL v2 text; the camp files carry no header of their own | **No.** v2-only against our GPL-3.0 |
| ModernUO | GPL-3.0 per `LICENSE`, GPL-3.0-or-later headers in the files read | **Yes**, keep the notice |
| UOJS-Server | `THIRD_PARTY_NOTICES` says GPL-2.0-only | **No** |
| NexusUO | GPL-3.0-or-later (`licensing.md`) | - |

So a ServUO or UOJS candidate is "write our own version of this mechanism", and
only a ModernUO candidate is "adapt the code".

## Candidates, ranked by value against effort

| # | Candidate | Source | Size | Effort | Verdict |
| ---: | --- | --- | --- | --- | --- |
| 1 | Headless protocol client for automated checks | UOJS `client/` | ~2,108 line client, plus walker and stream | M, about a week | Write ours |
| 2 | Raidable camps | ServUO `Scripts/Multis/Camps/` | 11 files, 1,494 lines | S-M | Write ours |
| 3 | Settings edited from one spec table | UOJS `server/src/admin/settings.ts` | `SettingSpec[]` | M | Write ours |
| 4 | Spawner modes as data: wave, stages, hours, season | UOJS `server/src/world/spawner-spec.ts` | 408 lines | M | Write ours |
| 5 | Metrics ring and a stall-versus-CPU split | UOJS `admin/history.ts`, `/api/performance` | `Metrics.take`, 720 samples | M | Write ours |
| 6 | Feature flags that block items, spells and skills by type | ModernUO `Engines/FeatureFlags/` | 5 files | M | **Adapt the code** |
| 7 | Security headers and sessions that survive a restart | UOJS `admin-server.ts`, `WebSession` | small | S | Write ours |
| 8 | Panel action audit with secrets stripped | UOJS `AuditLog`, `withoutSecrets` | small | S-M | Write ours |
| 9 | One server per world: a lock file | UOJS `storage/world-lock.ts` | 80 lines | S | Write ours |
| 10 | Backups: "kept for a reason", queued undoable restore | UOJS `storage/backups.ts` | small | S-M | Write ours |
| 11 | Movement step pacing: queue a request, do not refuse it | UOJS `world/step-pacer.ts` | 96 lines | M, needs a client test | Write ours |
| 12 | Wall-clock event scheduler | ModernUO `dev-docs/event-scheduler.md` | doc plus a 1 s timer | M | **Adapt the code** |
| 13 | Jail records with a release time | ModernUO `Systems/JailSystem/` | 4 files, 638 lines | S | **Adapt the code** |
| 14 | Pathing step cache, per-chunk walkability bitmaps | ModernUO `Engines/Pathing/Cache/` | 10 files, 2,983 lines | L | Only if a profile asks |
| 15 | Signed webhooks with retries and auto-off | UOJS `api/webhooks.ts` | small | M | Write ours |
| 16 | API keys with scopes beside the staff panel | UOJS `api/access.ts` | small | M | Write ours |

### 1. The headless client (UOJS)

`client/src/uo-client.ts` is a full protocol client: it logs in with `0xEF` then
`0x80`, follows the `0x8C` relay, opens the game server with a seed and `0x91`,
and then holds real state - `player`, `mobiles`, `items`, `journal`,
`systemMessages`, `gumps`, `trades`, `skills`, `effects`, `sounds`,
`targetCursor`, `prompt`. It acts: `step`/`walk`, `use`, `cast`, `targetReply`,
`gumpReply`, `answerPrompt`, `speech`, `openContainer`, `openSpellbook`. Two
support files carry the discipline: `packet-stream.ts` holds a length table and
stops on any packet it does not know, and `walker.ts` reproduces client pacing -
turn before a new direction, five unconfirmed steps, sequence wrap that skips 0.

Why this is first: it is the only stated cure for the line that appears in
almost every page we write - "not verified in a client". 35 of their test files
drive the headless client and assert facts such as a position or a journal line.
A C# version reuses our `PacketReader` and `PacketWriter`; our
`Server/Network/Compression.cs` already holds the UO Huffman table used by
`Compression.Compress`, so the missing half is a decoder, which is a mirror of
the encoder we have. Attaching ClassicUO by hand stays the tool for "does this
look right"; it cannot assert, cannot run unattended and cannot run per commit.

Rejected alternative: a second browser client or a packet sniffer. Neither can
assert, and both put a human in the loop, which is the current problem.

### 2. Camps (ServUO)

The one real content gap. `BaseCamp` is a `BaseMulti` that assembles itself:
tents, a campfire or a spit, three defenders from a virtual property, two
treasure chests, an optional `Prisoner`, and a `TimeOfDecay` after which it
removes its items and mobiles. Subclasses are one short file each (Orc, Brigand,
Elf Brigand, Lizardmen, Rat, Mage, Healer, Banker, Prisoner, Human Brigand), and
`BaseCamp.Initialize` ticks a static list every 5 s, so nothing rides on the spawn
engine. It needs `BaseMulti`, `AddItem`, `BaseCreature` and `Timer`, all of which
we have. Our tree has no `BaseCamp`; the only match for a camp is
`Scripts/Items/Functional/Campfire.cs`.

Because of the licence, this is a re-implementation, not a port. It was built as
`Scripts/Multis/Camps/`, placed by `[add` or a spawn node; see `camps.md`. The statics are the ones
the shard's own orc camps use: the first tent id, `0x10EE`, drew as the client's
`UNUSED` placeholder, so the tent is now the `0x02EB`/`0x02EC` wall pair. The
camp itself is a plain invisible item; multi `0x1F6D` drew an `UNUSED`
placeholder as well, so the multi was dropped.

### 3 to 5. Panel and spawn engine (UOJS)

- **Settings.** Each setting is declared once with a label, help text, type,
  `applies: now | restart`, `sensitive` (asks for the password again) and
  `secret`. The panel builds the form from that list and the server checks every
  change against it, so the two cannot drift. Our `config.md` documents two
  silent reader traps instead of removing them; a form over a spec table removes
  that class of fault.
- **Spawner modes.** `spawner-spec.ts` is plain data: `SpawnMode` is `steady`,
  `wave` or `stages`, each entry carries `weight`, `max`, `stage` and `pack`, and
  a spec adds `rects`, `hours` (with a `clock` of shard or game, wrapped over
  midnight), `season`, `triggerRange` and `sleep`. One validator and one limits
  table guard it. Our `SpawnDefinition` was read and has radius, home range,
  delays, `IsProgressive`, `Kind`, `Route` and the tier and cap fields, and no
  mode, stage, hours or season. This fills the gap `node-survey.md` item 9 names,
  without touching the behaviour graph.
- **Metrics.** `Metrics.take` samples players, creatures, longest tick and RSS
  every 5 s, keeps 720 samples and charts them. `/api/performance` also separates
  stall time from `cpuMs`, which is the split `game-loop.md` lacks for its
  unexplained Windows-versus-Linux tail.

### Candidates 3 to 5 measured against the JSON spawn engine

Measured on 2026-12-13 by reading the engine, not by a spike. Line counts are
`wc -l`; call-site counts are `grep -c`; effort is an estimate on the same S/M/L
scale as the table above.

| Candidate | What the spawn engine gains | Main risk | Cost | Verdict |
| --- | --- | --- | --- | --- |
| 3. Settings spec table | Nothing: the engine reads no `Config` key | `applies: now` is the whole cost | S-M without "now", M-L with it | Later, and only for the panel |
| 4. Spawner modes | `hours` and `wave` are real; `rects` and `season` are not worth it yet | Fill is event-driven, so a time gate needs its own poll | S-M for `hours`, M for `wave`, L for `rects` | Take `hours` first |
| 5. Metrics ring | History and reach, not new measurement | Sampling adds cost to the loop it measures | S-M | Take after 4 |

#### 3. Settings from one spec table

Our tree has 34 `Config/*.cfg` files with 180 keys and 201 `Config.Get` call
sites in code. `Config.Set` and `Config.Save` already exist, so writing a value
back is not the work. There is no settings page: none of the 17 page files under
`Server/Crucible/Pages` edits configuration, and `KestrelHost` routes none. The
spec table, the page, the route and its access check are all new.

The spawn engine is the awkward part. It reads **no** `Config` key - not one of
the 201 call sites is in `Scripts/Crucible/Frameworks/SpawnEngine/`. Its knobs
are per node, in `SpawnDefinition` and `SpawnEntry` inside
`Spawns/all_spawns.json`, and they are already edited as data on
`/spawn-manager`, checked by `SpawnWebApi.SaveNode` and `SpawnEntry.Validate`.
So this candidate gives the spawn engine nothing and does not remove the node
editor's own risk.

The benefit is real but elsewhere: it retires the two silent traps in
`config.md` (the scope prefix and the `@` prefix) and puts each key's type and
default in one place. The risk is that `applies: now` is the expensive promise.
Consumers cache values in static fields at startup (`ChampionSystem.cs`, 19 call
sites; `IdocSettings.cs`, 23; `GMbody.cs`, 18; `Tracking.cs`, 10), so "now"
means a per-key re-read after the set. A panel that says "now" and still needs a
restart is worse than the file it replaced.

**Cost:** 600-900 lines for the table, the page and the route with every key
marked `restart`; weeks, not days, for real "now" support.

#### 4. Spawner modes as data

The overlap is larger than the candidate note says:

- `Kind` plus `SpawnerHooks` is already a mode dispatch (`standard`,
  `proximity`, `invasion`).
- `IsProgressive`, `Tier`, `TierAdvancementKills` and
  `ActiveSpawnState.CurrentTier` are stages, advanced by kills. A second stage
  mechanism would be a duplicate.
- `TotalCap` with `SpawnEntry.Weight` is the pool and its weights.
- `TriggerRange` is `triggerRange`, but only on a `proximity` node.
- `MinDelay`/`MaxDelay` are a sleep, but only between a death and its respawn.

What is missing is `wave`, an hours window, a season, `pack` and `rects`, and
the pieces cost very differently:

| Piece | Where it lands | Cost |
| --- | --- | --- |
| `hours` | one field with its clock, a gate in `FillPopulation`/`FillCappedPool`, a watcher on the 1 s respawn timer, one form field, docs | S-M, 300-500 lines |
| `wave` | wave index and next-wave time in `ActiveSpawnState`, a clock, a one-shot burst of `pack` entities, panel field, audit output | M, 700-1,100 lines |
| `season` | a shard-level season source; today there is only `Mobile.GetSeason()` for the season packet, no world season | needs a prerequisite, out of scope |
| `rects` | replaces `Location` + `Radius`, so every reader moves: `TileValidator.FindValidSpawnTile` (random draw and outward scan), five `.Radius` uses in `JsonSpawnerEngine`, `SpawnWebApi` node read and save, the map overlay and legend in `spawn-manager.html`, `SpawnRegions` counts, `[SpawnAudit`, `InvasionRoute` | L, 1,200-2,000 lines |

The risk is in the fill model, not the data. Filling is event-driven:
`ReconcileWorld` at load, the `RespawnQueue` on each death, the 2 s
`ProximityWatcher`, and the `TameWatcher`. Nothing polls for a node that is
simply closed now, so an hours window needs its own poll - or a node closed at
dawn keeps its creatures until each one dies. Closing is also a design decision:
delete the creatures and they pop out of sight, or let them die out and the
window is soft.

The data risk is the file. New fields must default so the 2026-12-08 caps and
`TotalCap`s are untouched; `MigrateNode`'s schema bump (v1 to v2) is the place
for that. The first `[JsonSave` then writes 25,138 entries with the new keys, and
`Spawns/all_spawns.json` is git-ignored, so the backup taken before that write is
the only undo.

**Recommendation:** take `hours` only. It is the one piece with an event in it (a
wall clock), it reuses the gate shape `IsProximitySatisfied` already has, and it is
the cheapest answer to "this dungeon is not open at noon".

#### 5. Metrics ring and the stall-versus-CPU split

Most of it already exists in `Server/Main.cs`. `Core.RecordPass` measures each
pass in five parts - delta, timer, pump, flush, web - and keeps a bucket
histogram plus the worst pass. `Core.ReportPasses` prints one `[Core]` line a
minute with passes a second, median, p95, worst, GC counts and `cpu` from
`Process.TotalProcessorTime`, which reads the same on Windows and Linux.
`[CoreLoad` gives a repeatable load and `game-loop.md` holds the measured tables.
The stall-versus-CPU split the candidate asks for is the work ms/pass against
that cpu% - already printed.

What is missing is history and reach: no ring of samples, no players, creatures
or RSS in the line, no route, no chart. `status.html` shows name, online players,
uptime and version only.

**Cost:** S-M, 400-700 lines for a 720-sample ring, a snapshot, a route behind
the staff check and a chart, with no engine change. A per-node fill duration -
the spawn-engine-specific part, and the one that would find the expensive nodes -
is about 30 lines inside `FillPopulation`/`FillCappedPool`.

The risk is small and easy to get wrong: a 5 s sampler that counts creatures by
walking every mobile adds cost to the loop it is measuring. The engine already
tracks live counts in `ActiveSpawnState.LiveEntities` and
`SpawnEntry.CurrentCount`, so sample those; read RSS from
`Process.WorkingSet64`; and run the sampler from the web drain (`Core.Slice`),
not a new world timer.

**Cost basis:** `JsonSpawnerEngine.cs` 4,395 lines, `SpawnWebApi.cs` 1,554,
`spawn-manager.html` 2,640, `SpawnDefinition.cs` 275, `SpawnEntry.cs` 295,
`TileValidator.cs` 551, `Main.cs` 1,323, `Config.cs` 833.

### 6. Feature flags (ModernUO)

Flags that block gumps, items, spells and skills by type, with an admin gump and
JSON settings (`FeatureFlagManager`, `ContentFeatureFlags`,
`FeatureFlagAdminGump`). We have none: a search of our tree for `FeatureFlag`
finds only `Server/ExpansionInfo.cs` and `Server/Network/Packets.cs`, which are
expansion gates, not content switches. Our only switch is `Config/*.cfg`, and
that needs a restart. This is the only content idea in the list whose code we may
copy.

### 7 to 10. Things our panel does badly (UOJS)

These were checked in our tree, not taken on trust:

- **No security headers.** A search of `Server/Crucible` for `X-Frame-Options`,
  `Content-Security-Policy` or `X-Content-Type-Options` finds nothing. Our pages
  can be framed today. UOJS sets all three, plus `nosniff`, `no-referrer` and
  `no-store`, on every answer.
- **Sessions die on restart.** `Server/Crucible/Frameworks/Kestrel/WebSession.cs`
  keeps them in one `ConcurrentDictionary`, so every rebuild signs every staff
  member out. UOJS stores a SHA-256 hash of each token on disk with an idle and an
  absolute timeout.
- **Nothing records a panel action.** `/console` runs a command and `/journal`
  records the content change, but the act itself is only in the feed. UOJS
  records who, from where, the request with passwords and keys replaced by
  `(hidden)`, and the outcome.
- **Backups have no policy beyond rotation.** Our three rotating slots restore by
  moving a folder. UOJS names a pruned file `world-<time>` and a never-pruned one
  `kept-<reason>-<time>`, writes a restore request to `restore.json`, performs it
  at the next start, and keeps the world as it is as `kept-before-restore` first.

### 9. The lock file (UOJS)

`world-lock.ts` writes `world.lock` with pid, host and start time, refuses a
second server with a reason, and takes over a lock left by a dead process. Our
tree has no such guard: a search of `Server` for a mutex, `world.lock` or
"already running" finds nothing. Two `NexusUO.exe` processes in the same folder
would write saves over each other.

## Rejected, with the reason

- **ServUO `Services/XmlSpawner`** (99 files) - replaced by the JSON spawn engine;
  taking it would undo `spawn-engine.md`.
- **ServUO guild gumps** (27 files) - our `GuildGumps` set is the newer one.
- **ServUO `Services/Reports`** as code - it renders HTML into `reports/` and can
  upload by FTP; the panel already serves pages, so only the snapshot data model
  is worth having (folded into candidate 5).
- **ServUO `Services/Ethics`** (24 files) - Hero/Evil powers, complete but dated,
  and it hangs off the old faction system we replaced.
- **ModernUO `Engines/Advanced Search`** (15 files, 3,246 lines) - largely
  covered. Our `Scripts/Services/XmlSpawner/XmlUtils/XmlFind.cs` is 2,198 lines,
  registers `[XmlFind [objecttype] [range]` at GameMaster, searches the world and
  has a Delete button. ModernUO's filters are richer; the gap is small.
- **ModernUO insurance** - already here. `Scripts/Mobiles/PlayerMobile.cs` has the
  toggle, auto-reinsure, the cost from imbuing weight and the Siege check.
- **ModernUO assistant negotiation** - we already register `0xBE` subcommand 0 in
  `Scripts/Network/PlayerPackets.cs:89`; only richer feature negotiation is new.
- **ModernUO `Assistants`, `Network/CrowdSec`, `LoginAllowlist`** - bans and the
  firewall are covered by `bans-and-firewall.md`.
- **ModernUO source-generated serialization and timer wheel** - not portable to a
  RunUO-lineage tree, and the timer wheel solves a cost we have not measured.
- **UOJS multi-shard login and shard manager** - we run one shard in one process;
  `auto-restart.md` covers restart.
- **UOJS era selection and forward migration** - we are a fixed Publish 122 tree.
- **UOJS `storage/journal.ts` and `look-back.ts`** (a change journal that can
  answer "what did this player have at 14:32 last Tuesday") - real value, but L
  effort and it touches the save path; recorded here, not ranked.
- **UOJS content JSON, spell and creature tables** - content volume, not a system.
- **UOJS `uop.ts`, `tile-matrix.ts`** - `Server/FileIndex.cs` and
  `Server/TileMatrix.cs` already do more.
- **`lamo2k123/uojs`** - a different, abandoned 2018 repository with a similar
  name. Its entry point does nothing, one file has a syntax error, and its file
  readers are weaker than ours. Take nothing.

## Corrections

Two claims from the first pass were wrong and are corrected above; they are kept
here so the same mistake is not repeated.

- The first "UOJS" review was of `lamo2k123/uojs`, not `UOJS/UOJS-Server`. The
  real project is active and large.
- An early claim that our tree has no insurance and no `[XmlFind` was wrong on
  both counts. `PlayerMobile.cs` and `XmlFind.cs` were read to settle it.

## Verification status

- **Read only.** Three archives were downloaded, unpacked and read on
  2026-12-13; nothing was built, ported or run, and no upstream feature was
  tried. The archives were deleted afterwards, so nothing from them is in the
  repository.
- **Nothing was changed in our tree** by this review. The claims about our own
  code come from reading the named files, not from tests.
- **Line and file counts** are `wc -l` and `find` over the downloaded trees.
- **Estimates are not measured.** The headless client figure (1,600 to 2,100
  lines, about a week) comes from the TypeScript line counts, not from a spike.
- **Candidates 3 to 5 were measured against the engine on 2026-12-13.** That is a
  reading of `JsonSpawnerEngine.cs`, `SpawnDefinition`, `SpawnEntry`,
  `SpawnWebApi`, `spawn-manager.html`, `Main.cs`, `Config.cs` and the
  `Config/*.cfg` files, plus `wc -l` and `grep -c`. No code was changed, nothing
  was built and nothing was run.
- **Not verified:** whether any camp multi id matches our client art; whether our
  `Compression.cs` Huffman table can be turned into a decoder without surprises;
  and whether the ServUO absent-name count hides a file we renamed.

## Known gaps and next step

- The page names 16 candidates and measures none of them. That is deliberate: the
  work was deferred on 2026-12-13.
- The 3 to 5 costs are line estimates from reading the paths, not a trial build.
  In particular the `hours` gate (300-500 lines) assumes the fill paths do not
  need restructuring once the gate is in place; that is the first thing a spike
  would test.
- Nothing here is a commitment. `node-survey.md` item 9 (a sequence primitive)
  stays closed by decision; candidate 4 is a cheaper answer to the same gap and
  does not reopen it.
- Next step, when the owner picks one: start with candidate 2 (camps) for content,
  or candidate 1 (headless client) if the aim is to stop unverified systems
  accumulating. Candidate 6 is the only one that starts with code we may copy.
