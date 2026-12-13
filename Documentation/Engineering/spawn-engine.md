# JSON Spawn Engine

The spawn engine is the active, data-driven spawner. It owns the spawn database,
creates and tracks the entities it spawns, and exposes them to the Hello World
web editor.

A node whose `Kind` is `invasion` carries a route and marches its creatures to
it; that extension has its own document, `Documentation/Engineering/invasion-spawners.md`,
because the pathfinding and the in-game surface are a system of their own.

## Files

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | Load, reconcile, spawn, ownership, save |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnDefinition.cs` | One spawn node (map, location, radius, delays, entries) |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnEntry.cs` | One creature/item template inside a node |
| `Scripts/Crucible/Frameworks/SpawnEngine/ActiveSpawnState.cs` | Per-node runtime state: tier progress, live entities, fill health |
| `Scripts/Crucible/Frameworks/SpawnEngine/TileValidator.cs` | Spawn tile choice, surface cache and spawn position cache |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnerHooks.cs` | `ISpawnerHook` / `SpawnerHooks`, the per-`Kind` extension surface |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerAttachement.cs` | Ownership attachment placed on spawned entities |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerCommands.cs` | `[AddJsonSpawn`, `[JsonReload`, `[JsonSave`, `[JsonResetNode`, `[SpawnAudit` |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionRoute.cs` | Invasion routes: apply, reapply, arrival, patrol (see `invasion-spawners.md`) |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionCommands.cs` | `[Invasion` in-game management |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionGump.cs` | The invasion node panel |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerAdmin.cs` | `[MigrateSpawns` (XML -> JSON) |
| `Scripts/Crucible/Frameworks/SpawnEngine/BuildWorld.cs` | `[BuildWorld` pipeline |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnWebApi.cs` | `/api/spawn/*` |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnRegions.cs` | Region geometry, per-region node counts and the regional export; see `Documentation/Engineering/spawn-regions.md` |
| `Scripts/Crucible/Frameworks/SpawnEngine/XmlToNativeJsonConverter.cs` | Migration source |

## Database

- Path: `Core.BaseDirectory/Spawns/all_spawns.json`, indented, CRLF line endings,
  two-space indent, ASCII. Git-ignored (`*.json`).
- Loaded by `LoadDatabaseStreaming()` into `Definitions`, a dictionary keyed by
  `SpawnDefinition.Id` with `OrdinalIgnoreCase`.
- **Last record with a given Id wins.** Assignments are `Definitions[def.Id] = def`
  in file order, so duplicate ids silently shadow everything earlier.
- `ForceSaveDatabase()` queues a rewrite with `WriteIndented = true`; see
  [Saving](#saving) for how the write reaches disk.

State after the 2026-12-05 pruning and the 2026-12-08 reconciliation (a dated
snapshot, not the file today):

| Metric | Value |
| --- | --- |
| Definitions | 6,418 |
| Spawn entries | 24,203 |
| Total ceiling | 45,745 spawn units (after the 2026-12-08 reconciliation; it was 24,371) |
| Duplicate ids | 0 |
| Exact duplicate records | 0 |

Measured 2026-12-12, `Spawns/all_spawns.json` holds **6,539 nodes** and **25,138
entries**, an entry ceiling of **127,612**, and **6,533 node totals summing
64,361**; 1,880 of those totals sit below the sum of their entries' maxima, so
they are pools. Respawn delays run from `00:00:00` to `40.00:00:00`. The 2026-12-05
delay rewrite no longer describes the file.

The four proximity nodes added on 2026-12-08 are included; five nodes were
corrected in place rather than added, so the count moved by four, not nine.

"Ceiling" is `GetMaxPopulation(entry)` summed over every entry: the most the
database can hold at once. How it rose from 24,371 to 45,745, and how the result
compares with ModernUO's spawn set, is
[Spawn counts and the ModernUO comparison](#spawn-counts-and-the-modernuo-comparison).

## Spawn counts and the ModernUO comparison

### The problem

`XmlToNativeJsonConverter.ParseObjects2` builds every entry as
`new SpawnEntry(template, 1, 1, 0)` and truncates each `Objects2` chunk at its
first `:` — which is exactly where XMLSpawner keeps the object's metadata. The
migration therefore dropped both numbers the authors had written:

- `MX=<n>` on each object inside `<Objects2>` — that object's own cap.
- `<MaxCount>` on the `<Points>` node — the spawner's total, XMLSpawner's own cap.

Measured before the fix: **24,179 of 24,203 entries had `MaxCount == 1`**, and
6,406 of 6,418 nodes were 1/1 throughout. The world ceiling was 24,371 spawn
units, roughly one creature per authored object.

ModernUO is the yardstick. Its spawn data lives in
`Distribution/Data/Spawns/shared/<facet>/*.json` in `modernuo/ModernUO` (loaded
with `[ImportSpawners Data/Spawns/shared/**/*.json`; `uoml/` and `post-uoml/`
are era alternatives, not additions). It carries the same two numbers under
different names — `count` per spawner, `maxCount` per entry — and totals 5,155
spawners and **54,533 spawn units** across Felucca, Trammel, Ilshenar, Malas and
Tokuno. Those files are reference material, not content: they were not copied in.

### What the XML still holds

The 21 `Spawns/*.xml` exports contain 7,047 unique `<UniqueId>` values, 25,620
objects, `MX` sum 113,097 and `<MaxCount>` sum 46,504. Two numbers per node, and
they disagree: `MX` is per object, `<MaxCount>` is the whole spawner, and
XMLSpawner spawns until the *spawner* total is reached, choosing among the
objects. So `min(MaxCount, sum MX)` is the population the author asked for;
`sum MX` alone would put 107,966 units in the world, more than twice the XML's
own intent.

### Method

1. **Match on identity, not geometry.** A node's `SpawnDefinition.Id` is the
   XML `<UniqueId>`: 6,329 of 6,418 nodes matched. The other 89 have no XML
   record (the four proximity triggers, web-authored nodes, manual ones) and were
   left alone. In the other direction 718 XML ids never became nodes, because
   migration skipped every template it could not resolve.
2. **Resolve duplicates by fit.** 423 ids appear in more than one file — the
   revamp exports (`WrongRevamped.xml`, `ShameRevamped.xml`, …) re-export spawners
   that `AccurateSpawn.xml` also holds, and some files repeat themselves. The
   record whose object list overlaps the node's entry list most wins, so the
   revamp version is used where the node came from the revamp.
3. **Node target** = `max(entry count, min(<MaxCount>, sum MX))`. The floor is
   structural: `SpawnEntry.Validate()` and `GetMaxPopulation()` cannot express
   zero, and a node has no total of its own — `FillPopulation` fills entries
   independently, so node population is always at least one per entry.
4. **Distribute** the target across the entries in proportion to `MX - 1`
   (largest remainder), each entry capped at its own `MX`. A node with
   `MX = [1,1,1,3]` and `<MaxCount> 6</MaxCount>` therefore ends 1/1/1/3, not
   1/1/1/1.
5. **Raise only.** `MaxCount = max(current, planned)`; `MinCount` untouched
   (nothing needed lowering). The five nodes hand-corrected on 2026-12-08 and the
   three nodes already above their XML cap keep their values.

Script: `%LOCALAPPDATA%\Temp\mx_apply.js` (`--write` to apply). Backup before the
write: `%LOCALAPPDATA%\Temp\all_spawns.backup-before-mx.json`.

### Result

3,045 nodes and 6,526 entries changed; entry count, `EntryId`s and every
node-level field are unchanged.

| Map | Nodes | Before | After | × |
| --- | --- | --- | --- | --- |
| Trammel | 2,570 | 10,616 | 19,408 | 1.83 |
| Felucca | 2,250 | 9,917 | 17,254 | 1.74 |
| TerMur | 286 | 787 | 2,876 | 3.65 |
| Tokuno | 474 | 1,275 | 2,419 | 1.90 |
| Ilshenar | 543 | 1,060 | 2,266 | 2.14 |
| Malas | 295 | 716 | 1,522 | 2.13 |
| **Total** | 6,418 | 24,371 | 45,745 | 1.88 |

### Comparison with ModernUO

The interesting result is not the total but the agreement by area: restoring the
XML authors' caps lands almost exactly on ModernUO's numbers, which means the two
data sets describe the same density and the flattening — not the content — was
the defect.

| Area | NexusUO after | ModernUO | Ratio |
| --- | --- | --- | --- |
| Outdoors | 9,877 | 6,606 | 1.50 |
| WildLife | 7,634 | 6,574 | 1.16 |
| SeaLife | 4,272 | 4,250 | 1.01 |
| LostLands | 4,236 | 4,238 | 1.00 |
| TownsLife | 2,182 | 2,134 | 1.02 |
| Vendors | 1,435 | 1,174 | 1.22 |
| Sanctuary | 478 | 476 | 1.00 |
| PalaceOfParoxysmus | 352 | 356 | 0.99 |
| Covetous | 341 | 422 | 0.81 |
| Shame | 335 | 564 | 0.59 |
| TerathanKeep | 260 | 272 | 0.96 |
| Despise | 243 | 340 | 0.71 |
| Hythloth | 226 | 336 | 0.67 |
| Deceit | 198 | 294 | 0.67 |
| Fire | 190 | 230 | 0.83 |
| Ice | 179 | 214 | 0.84 |
| TownsPeople | 169 | 210 | 0.80 |
| OrcCaves / BritainSewer / SolenHive | 138 each | 138 each | 1.00 |
| PrismOfLight | 128 | 130 | 0.98 |
| Destard | 121 | 186 | 0.65 |
| Graveyards | 111 | 99 | 1.12 |
| BlightedGrove | 102 | 96 | 1.06 |
| Khaldun | 71 | 71 | 1.00 |
| TrinsicPassage | 60 | 66 | 0.91 |
| Wrong | 59 | 100 | 0.59 |
| PaintedCaves | 41 | 42 | 0.98 |

Areas are matched by name (the XML node name before `#`, e.g. `WildLife#167`),
and both facets are summed on each side. ModernUO's `Reagents.json` (9,600
units on its own) has no counterpart area name here and is excluded, as are item
entries inside other areas on both sides, so the table compares like with like
but not creature-only.

Per facet, after the pass: Trammel 19,408 against 24,484, Felucca 17,254 against
24,960, Tokuno 2,419 against 2,418, Ilshenar 2,266 against 2,009, Malas 1,522
against 662. Malas and TerMur sit far above ModernUO because its shared set for
those facets is thin (8 Malas files; no shared TerMur at all, only
`post-uoml/termur` at 1,534); that is a gap in the reference, not in NexusUO.

### Decisions

- **Restore the authored XML counts rather than copy ModernUO's spawners.**
  ModernUO's points are a different lineage with different geometry (Covetous:
  46 ModernUO spawners against 72 NexusUO nodes), so a proximity match would have
  moved populations between rooms and dungeons. ModernUO is the check, not the
  source.
- **`min(MaxCount, sum MX)` as the target.** Using `sum MX` per entry is the
  literal reading of the XML and gives 107,966 units, which contradicts the same
  file's `<MaxCount>`. XMLSpawner never exceeded the spawner total, so the
  smaller of the two is what the author asked for.
- **Per-node restoration, not a global multiplier.** Scaling everything by the
  ModernUO total (×2.24) would have inflated areas already at parity (OrcCaves,
  BritainSewer, SolenHive, Khaldun at 1.00) and overridden per-node authorship.
- **Raise only.** Pool nodes (many entries, few alive) already exceed their XML
  cap under this engine's one-entry-one-creature model; cutting them was not
  part of "underspawned" and would have shrunk content the shard may depend on.

### Verification status

- **Run:** the reconciliation script (dry run, then `--write`), then a separate
  verifier over the written file: parses; 6,418 nodes; 0 duplicate ids; 24,203
  entries; `sumMax` 45,745; 0 non-ASCII bytes; 414,438 CRLF pairs and 0 bare LF;
  no trailing newline; every node-level field byte-identical to the backup and
  only `MaxCount` changed inside entries (0 max lowered, 0 min lowered).
- **Not run:** no build (data only), no shard load, no `[JsonReload`, no in-game
  count. The 45.7k-unit boot fill has not been timed, and nothing has confirmed
  the new populations in a running world.

### Known gaps and next step

- **Node totals are authored, not migrated.** 6,533 of the 6,539 nodes carry a
  `TotalCap`, and 1,880 of those are pools. A node with a total of 0 keeps the old
  independent fill, so the entry ceiling still describes those nodes.
- **The matrix layout is checked by arithmetic, not by eye.** A scratch script
  parsed every `Add*` call out of `JsonSpawnerControlGump.cs`, treated each
  label's width as 6 pixels per character, and compared the 35 boxes against
  each other and against the 830 by 600 background: no clash and nothing off the
  background. A label whose text is built from string interpolation is measured
  by its literal, so the estimate errs wide, but the real rendering has still
  not been seen.
- **The converter is tested in isolation, not on the real tree.**
  `Server.Tests/XmlConverterTests.cs` runs `RunPrioritizedLayeredMigration` on a
  scratch folder and reads the JSON back. `[MigrateSpawns` itself is still
  unrun, because it would rewrite `all_spawns.json` and flatten the 3,045 nodes
  the 2026-12-08 pass reconciled; a full test needs a scratch copy of `Spawns/`
  and a scratch destination, which the command cannot be pointed at yet.
- **`[AddJsonSpawn`** still creates a node with no total, which is the right
  default.
- **Areas still under ModernUO:** Shame 0.59, Wrong 0.59, Destard 0.65, Deceit
  0.67, Hythloth 0.67, Despise 0.71, TownsPeople 0.80, Covetous 0.81, Fire 0.83,
  Ice 0.84, TrinsicPassage 0.91. ModernUO holds more spawners in those places
  than the XML does, so closing the gap means authoring density, not restoring
  it. **Outdoors is 1.50× ModernUO** and should be looked at before anything else
  is raised.
- **Next step:** a GM runs `[JsonReload`, then `[SpawnAudit`; to see a pool,
  put `"TotalCap": 3` on node `a1e3f83d-fe64-4611-9eb8-bf108796472c` first and
  the audit should print `ceiling=3` for it. Then a walk through Covetous,
  Deceit and Shame to judge the density, recording the boot fill time and peak
  mobile count while doing it.

## Node totals and weighted pools

### The problem

`FillPopulation` filled each entry to its own `MaxCount`, so a node's population
was at least one per entry and no node could hold a pool smaller than its object
list. The XML says otherwise: `<MaxCount>` on the `<Points>` node is the
spawner's own total, the number XMLSpawner never passed, and an `<Objects2>` list
of 19 objects with `<MaxCount>3` means three alive chosen from nineteen. Three
nodes still ran above their authored total for that reason, and the shape could
not be written at all.

### What changed

- **`SpawnDefinition.TotalCap`** (`SpawnDefinition.cs`). 0 means no total, which
  is every node written before the field existed, so their behaviour is
  unchanged. A positive value makes the node a pool.
- **`SpawnEntry.Weight`** (`SpawnEntry.cs`). XMLSpawner's `PR`. 0 means
  unweighted and counts as 1; `Validate()` clamps a negative to 0.
- **`JsonSpawnerEngine.FillCappedPool`, `GetNodePopulation`, `PickWeighted`.**
  A capped node is filled by the node, not by the entry: `FillPopulation` hands
  over as soon as it sees a cap. `GetNodePopulation` counts live plus queued
  across every entry, `PickWeighted` draws one free slot by weight, and the loop
  stops at the cap, at `MaxSpawnAttempts` failures, or when every entry is at its
  own `MaxCount` (which is exhaustion, not a failure). The pool reuses the
  existing abandonment rule and the existing per-entry ceiling, so a weight can
  never push one template past its authored `MaxCount`.
- **`[SpawnAudit`** reports the cap as the node ceiling when one is set.
- **Both editors carry the fields.** `JsonSpawnerControlGump` has a `Node Total`
  box (control 7) and a `Weight` column per row (control `600 + i`); the room
  came from narrowing the template column. `SpawnWebApi.NodeDetail.TotalCap` and
  `EntryDetail.Weight` round-trip through `/api/spawn/node`, and the page has a
  Node Total field and a Weight column. Both save paths rebuild the node, so a
  new total takes effect at once.
- **`JsonSpawnerEngine.CopyNode`** carries `TotalCap` and `Weight`.

### Converter

`XmlToNativeJsonConverter` no longer discards the metadata block:

- `ParseObjects2` keeps the part after the first `:` (`MX=1:SB=0:...:PR=-1`) and
  reads `MX` and `PR` from it with the new `ParseMetadataInt`. Entry `MaxCount`
  is the object's own `MX`, `MinCount` stays 1, and `Weight` is `PR` when it is
  positive.
- `ParsePointsNode` reads `<MaxCount>` and sets
  `TotalCap = min(MaxCount, sum MX)`, or 0 when the node has no `<MaxCount>`.

Distribution is gone on purpose. The 2026-12-08 reconciliation had to spread
`min(MaxCount, sum MX)` across entries because an entry's `MaxCount` was the only
thing that could limit the node; with `TotalCap` the entries keep their authored
`MX` and the node holds the total. A re-migration therefore produces 19 entries
of max 1 under a cap of 3, not three entries of max 1.

A full run of the current folder, into a scratch file, gives 6,092 nodes and
23,972 entries: 17,286 entries carry `MaxCount` above 1, 6,088 nodes carry a
`TotalCap`, and the caps sum to 43,391 against an entry-maximum sum of 106,465.
Two numbers matter before anyone runs it for real:

- **162 nodes have a cap below their entry count.** They become pools: the old
  data holds one per entry, the migrated data holds the cap. That is the XMLSpawner
  reading, but it is a visible drop. The count is 162 unique ids, not 206: the
  migration output holds 6,092 records for 6,030 ids, and a duplicate id is a
  record the shard never keeps. Their 1,161 entries become 676, a drop of 485
  creatures. The list is in `Logs/SpawnAudit/pool-candidates.txt` (git-ignored),
  with id, area, name, entry count, cap, gap, map and point.
- **Only 4 of 23,972 entries carry a weight.** `PR` is `-1` in almost every
  export, so a real pool is even-handed almost everywhere. The weight column is
  for authors who set it by hand, not something the XML supplies.

### Decisions

- **The cap lives on the node, the weight on the entry.** The alternative, a
  one-off migration that spawns `min(MaxCount, sum MX)` entries and leaves the
  node flat, loses `PR`, cannot be changed afterwards without another migration,
  and still cannot express a pool someone edits by hand.
- **0 means "no cap", not a nullable.** 0 is what an absent JSON field
  deserialises to, so every existing file loads as uncapped with no migration
  step and no change in behaviour. `int?` or `-1` would have made the same point
  with a field every reader then has to null-check.
- **One weighted draw per free slot, not a roll per entry.** A roll per entry
  decides each entry on its own and lets the cap truncate whichever entry the
  loop reaches last, which is an order artefact, not the author's weighting.
  Drawing one slot at a time keeps the weights meaningful at every population.
- **The engine enforces the cap; the converter only supplies it.** Data edits
  stay reversible and a cap can be authored on a node that never came from XML.

### Verification status

- **Run:** `dotnet build NexusUO.sln -c Debug` after the change: 0 errors, 0
  warnings. The shard was restarted on the new binaries and serves HTTPS on
  5001; the boot log has no exception and no `[JsonSpawner]` error line.
- **Run, then reverted:** `"TotalCap": 3` was inserted by hand into the 19-entry
  Trammel node `a1e3f83d-fe64-4611-9eb8-bf108796472c` (wildlife at 2583, 993,
  radius 50) after a backup, to watch the pool fill. The reload could not be
  issued: the server console (`Scripts/Misc/ConsoleCommands.cs`) handles
  `crash`, `save`, `shutdown`, `restart`, `online`, `bc`, `sc`, `hear`, `ban`,
  `kick`, `pages` and `help` and nothing else, so `[JsonReload` typed
  there prints the console help and does nothing. The backup was restored
  afterwards and the file is byte-identical to before the test.
- **Run, 2026-12-11, through the web API.** With a backup taken, a script signed
  in as `BuffyStaff`, read node `a1e3f83d-fe64-4611-9eb8-bf108796472c` (19
  entries, `totalCap` 0), posted the same node back with `totalCap: 3`, and the
  response reported `respawned: 19`. Posting it again with `totalCap: 0`
  reported **`respawned: 3`**, which is the pool: the node was holding three of
  its nineteen entries, and the read-back confirmed `totalCap` 3 and then 0. The
  served `/spawn-manager` page contains `fTotalCap` and the Weight column. This
  is the first run of `FillCappedPool` in a world. The backup was restored
  afterwards and the shard restarted, so `all_spawns.json` has no `TotalCap`
  line again.
- **Run, 2026-12-11, the converter.** Five tests in
  `Server.Tests/XmlConverterTests.cs`, all passing: `MX=3:PR=80` gives an entry
  of Max 3 and Weight 80, `MX=2:PR=20` with an argument gives Max 2, Weight 20
  and one argument, `PR=0` and a missing `PR` give Weight 0, `<MaxCount>4</MaxCount>`
  over a pool summing 6 gives `TotalCap` 4, a total of 10 over a pool of 3 gives
  3, and no `<MaxCount>` gives 0. The test sets `ScriptCompiler.Assemblies` so
  template names resolve as they do in the shard; the entries come back
  non-empty, which is the proof that `ParseObjects2` kept the metadata block it
  used to truncate.
- **Run, 2026-12-11, the matrix geometry.** The coordinate script above found one
  clash, and it was not new: the progressive node's `Tier X: p/r kills` label sat
  at y=118 and ran under the Radius row at y=130, so part of it was hidden. It
  now sits on its own line at y=154. After the move the same check reports 0
  problems over 35 elements.
- **Run, 2026-12-11, the whole folder through the command.**
  `JsonSpawnerAdmin.ExecuteMigrationSequence(null, <repo>/Spawns, <temp>/full-migration.json)`
  wrote a 10.9 MB file in about a second and returned true; the figures above
  come from that run. `all_spawns.json` was not touched. This is the command's
  own body, not a copy of it; the only untested part is the two-argument parsing
  in `MigrateSpawnsCommand.Execute`.
- **Not verified:** the weight distribution (only an unweighted pool has run),
  the new ceiling line in `[SpawnAudit`, a migration actually applied to the live
  database, and the matrix as a picture: the boxes are arithmetic, not pixels.

## Reload and rebuild commands

| Command | Effect |
| --- | --- |
| `[JsonReload` | **Reload only.** `LoadDatabaseStreaming()` + `ReconcileWorld()`, then mirrors the new definition set into the content registry. Never touches XML, never rewrites the JSON. Staff only, in game: the server console does not run `[` commands (see [Node totals and weighted pools](#node-totals-and-weighted-pools)). |
| `[MigrateSpawns [<sourceFolder> <destinationFile>]` | XML -> JSON migration only. With no arguments it **rewrites `all_spawns.json`** from `Spawns/*.xml`; with two paths it writes there instead, so a full run can be tested against a scratch copy. A relative path is taken from the shard's own folder (`JsonSpawnerAdmin.ResolvePath`). |
| `[BuildWorld` | Migration, then reload, then `[CreateWorld nogump`. **Rewrites `all_spawns.json`.** |
| `[JsonSave` | Writes the shard's in-memory set over `all_spawns.json`, discarding any edit made to the file. The override for the external-change guard. |
| `[JsonResetNode <id>` | Clears a node's abandonment flag and failed-fill count so it retries without a restart. Runtime only. |
| `[SpawnAudit [nodeId]` | **Read-only.** Per node: authored ceiling beside the counted population; then every mobile whose attachment names a node the database no longer defines. See [Population audit](#population-audit). |
| `[SpawnPurge [confirm]` | **Dry run by default.** Lists the probe mobiles left at `Map.Internal, 0,0,0` and writes them to `Logs/SpawnAudit/spawn-purge-<stamp>.txt`; with `confirm` it deletes exactly those. See [Internal probe purge](#internal-probe-purge). |
| `[SpawnRespawnAll [confirm]` | **Dry run by default.** Rebuilds every node's population where it stands: despawn, reset tier progression, refill. Sliced across timer pulses. See [Global respawn](#global-respawn). |

Anything that runs the migration regenerates the duplicates that were pruned, and
restores the original delay values. `[JsonReload` is the only safe way to pick up
hand-edited definitions on a running shard.

`[BuildWorld` is the long one, and it holds the game thread for its whole duration.
The command prints a report when it finishes:

| Stage | Raspberry Pi 5 (16 GB), 2026-12-11 |
| --- | --- |
| XML migration | 1.763 s |
| JSON reload | 7.601 s |
| `[CreateWorld nogump` | 63.550 s |
| Ownership rebuild | 0.049 ms |
| Population validation | 0.032 ms |
| **Total** | **72.915 s** |

The world build is 87 % of the time. The `[Core]` minute that held the run read
`95 passes in 73.9 s (1.3/s); work median 0.05 ms, p95 0.05 ms, worst 72918.73 ms;
cpu 111.14%; delta 0.00, timer 0.00, pump 767.57, flush 0.00, web 0.00 ms/pass;
gc 15/5`. A worst pass of 72,918.73 ms beside a total of 72.915 s says the pipeline
ran inside one pass: `pump` carries the time because a command typed in the game is
handled in `MessagePump.Slice`. The other 94 passes in that window are the loop
getting control before and after the command. The process read 111.14 % of one core
over the window, so GC and the world work used other threads as well.

**Two stages are stubs.** `Ownership Rebuild` and `Population Validation` call an
empty action in `BuildWorld.cs`, so their figures are the wrapper's own overhead and
not a rebuild. A 0.049 ms reading is not a fast rebuild.

No stage is architecture-specific, and the pipeline takes no shortcuts on ARM64; the
stages are the same code. No x64 timing exists for comparison, so "slower" is an
impression on the board for now, not a measured ratio.

## Population audit

`[SpawnAudit [nodeId]` (Administrator, read-only) answers why a world can hold far
more creatures than its definitions allow. It walks `ActiveStates` and prints one
line per node:

| Column | Meaning |
| --- | --- |
| `ceiling` | `GetMaxPopulation(entry)` summed: `MaxCount` per entry, or `1` for a stack entry |
| `counted` | `entry.CurrentCount` summed — the cached figure `FillPopulation` obeys when it refills |
| `alive` | `CountAlive(state, entry)` summed — the same question answered from `Ownership` |
| `tracked` | `state.ActiveEntityCount` — everything the state holds, resolved or not |
| `queued` | `CountQueued(state, entry)` — respawns waiting in `RespawnQueue`, which also occupy capacity |

`ceiling`, `counted` and `alive` are each printed twice: as a total and split into
`mobiles=` and `items=` by `IsItemEntry(entry)`. A node that spawns both creatures
and loot therefore compares creature population against creature ceiling instead of
against a number that also counts spawned items. A filtered run adds
`kind=mobile|item` to every entry line.

`OVER` marks a node whose live creatures exceed its ceiling. `GAP` marks one where
`tracked` and `alive` disagree, meaning the state holds entities that resolve to
no entry — invisible to the refill maths, which is how a node can fill to its
ceiling beside creatures it already has. Given a node id, or part of one, it also
prints every entry of the matching nodes as
`template [min-max] ceiling counted alive queued`.

The world sweep has two halves.

- **Orphans.** Every creature whose `JsonSpawnerAttachment.SpawnerId` is not a key
  in `Definitions`: no node can count, refill against, or despawn one. The report
  lists every node id by how many creatures claim it, then every creature
  (serial, type, map, location, node, template).
- **Unattached.** Every creature with no `JsonSpawnerAttachment` at all. These are
  the invisible ones: the orphan sweep cannot see them because there is nothing to
  read a node id from. The report prints the count against the world total, the
  top 20 types, then every creature (serial, type, map, location).
- **Unattached on `Map.Internal`.** The same finding, but the creature is not in
  the world at all: `mob.Map == null || mob.Map == Map.Internal`. These are built
  and never placed. They have their own count, their own type summary and their
  own listing, because mixing them in buried the 2,513 real facet orphans under
  34,736 lines of `Internal 0,0,0`. `worldMobiles` counts both halves, so the
  split is explicit: the parent line reads
  `… of 62,406 in the world (2,513 on a facet, 34,736 on Map.Internal)`.

Both creature lists are written in full — a capped list cannot be cross-referenced
against the world, which is the point of running it — so a world with 37,000
unattached mobiles produces a 3.1 MB report (measured: 44,278 lines,
`spawn-audit-20261207-141733.txt`). Only the type summaries are capped, at 20.
`... N more` lines no longer exist.

### Where the internal mobiles came from

A mobile is in the world as soon as it is constructed: `Mobile()` calls
`World.AddMobile(this)` and `DefaultMobileInit()` sets `Map = Map.Internal`, so a
creature that is built and never moved sits at `Map.Internal, 0,0,0` forever and
saves with the world. `TileValidator.GetSpawnSurface` built exactly such a probe —
`Activator.CreateInstance(t) as BaseCreature` (or a `DefinitionSpawner` build) — to
read `CanSwim`/`CantWalk`, and never deleted it. `FindValidSpawnTile` calls it once
per spawn attempt, so every creature the engine ever placed also left one probe
behind, plus another on every respawn.

That is the 34,736, and the report's shape is the proof: serials spread evenly
across the whole allocated range (about 2,500 per 5,000 serials, min 69, max
62,813) rather than in one burst, 805 distinct types matching the spawn templates,
and `counted == alive` on every node — nothing was ever lost from a node's count,
so the extra population was never the engine's. The staging theory does not hold:
`RespawnQueue` holds `PendingRespawnNode` (a state and an entry, never a mobile),
and `Audit` reported `queued=0` on every node of that run.

Fixed in `TileValidator`: `GetSpawnSurface` caches the surface per template name
(`SurfaceCache`) and `ProbeSpawnSurface` deletes the probe in a `finally` block.
`JsonSpawnerEngine.ResetAndReload` calls `ClearSurfaceCache()` because a reload can
change a definition's base type. Deleting a mobile in the tick it was built also
trips `BaseCreature.OnCreate`, which the `Mobile` constructor defers; that runs
`GenerateLoot(LootStage.Spawning)` on an already-deleted creature, so
`GenerateLoot(LootStage)` now returns early when `Deleted`. The fix stops new
probes; the ones already saved are removed by [SpawnPurge](#internal-probe-purge).

### Internal probe purge

`[SpawnPurge [confirm]` (Administrator) sweeps `World.Mobiles` for the same shape
the audit files under *unattached on Map.Internal*:

| Condition | Why |
| --- | --- |
| `Map == null` or `Map == Map.Internal` | never placed |
| `X == 0 && Y == 0 && Z == 0` | the exact point a fresh `Mobile` is parked at; an internalised pet keeps its real location |
| no `JsonSpawnerAttachment` | a node that still owns it must not lose it |
| not `Player`, no `Account`, no `NetState` | never a player |
| not `EffectMobile`, `GalleonPilot`, `PetParrot`, `GenericBuyInfo.IsDisplayCache` | internal by design |
| `BaseVendor` only when `Home == Point3D.Zero`; no `PlayerVendor` with an `Owner` | placement sets `Home`, so a shopkeeper that was later internalised keeps its shop point and is spared |
| not `IsStabled`, `Controlled`, `Summoned`, no `ControlMaster`, no `Owners` | a pet is not a probe |

The dry run is the default and is the only mode that runs without the word
`confirm`. Both modes write `Logs/SpawnAudit/spawn-purge-<yyyyMMdd-HHmmss>.txt`
through the same writer as the audit (`WriteSpawnReport`): the mode, the count
against `World.Mobiles.Count`, the top 20 types, then one line per candidate. The
delete pass re-checks `IsInternalProbe` per mobile, so anything that became a pet
between the sweep and the delete survives.

**Run, 2026-12-07 14:51.** Dry run reported 32,156 candidates of 62,456 mobiles;
the delete reported `deleted 32140 of 32156` in 110 ms and the following `Save`
wrote 162,984 items (from 200,146 before), the difference being the probes' own
loot packs. `[SpawnAudit` after the save: internal 34,735 → **2,579** and
unattached 2,558, while `counted`, `alive`, `over-ceiling`, `gaps` and
`orphan-mobiles` were identical to the run before it — no live creature was
touched. World mobiles went 62,456 → 30,300. The 16 skipped were caught by the
second `IsInternalProbe` check at the point of deletion.

The 2,579 that survive are the vendor half of the same leak: `BaseVendor` was
excluded outright on the first run, and the residue is 276 types of named NPCs —
`WanderingHealer` 437, `Alchemist` 70, `Mage` 59, `Healer` 58, `InnKeeper` 57,
`Banker` 50, `Minter` 50, guildmasters, `AgentOfTheCrown`, and a long tail of
quest NPCs — all at `Map.Internal, 0,0,0`, serials spread evenly across the
whole allocated range, which is the signature of one probe per spawn attempt
rather than of a townsperson pool created at boot. The `Home == Point3D.Zero`
rule above is what lets the next run take them without touching a vendor that
was actually placed. **That rule has not been run yet.**

Both counts come back through `out` parameters — `Audit(filter, out reportPath,
out unattachedCount)` — so the command can report them in-game while the detail
stays in the file.

First full run, 2026-12-07 06:34: 6,414 nodes, 24,198 entries, ceiling 24,315,
counted 24,949 (mobiles and spawned items together), alive 24,949, tracked 24,950;
227 nodes over ceiling, 1 gap node; 324 orphan mobiles on 20+ deleted node ids. In
that run `counted` equalled `alive` for every node, so the ownership rebuild and
the runtime counters agreed — the live counter was not missng anything it could
see. What the same run makes visible is the size of the part nothing owns: the
nodes accounted for about 24.9k of the 62.3k mobiles in the world, 324 more pointed
at a node that no longer exists, and roughly 37k carried no attachment at all.

Second full run, 2026-12-07 14:17 (`spawn-audit-20261207-141733.txt`), first with
the mobiles/items split: 6,414 nodes, 24,198 entries, ceiling 24,315 (mobiles
24,207, items 108), counted 24,946 (24,838/108), alive 24,940 (24,832/108),
tracked 24,947; 226 nodes over ceiling, 3 gap nodes; 324 orphan mobiles; 37,249
unattached of 62,406 world mobiles, of which 2,513 are on a facet and 34,736 on
`Map.Internal` at `0,0,0`. Facet orphans are Trammel 328, Felucca 627,
Ilshenar 458, Malas 72, Tokuno 238, TerMur 790.

The command fixes nothing; it names which node is over and which creatures are
owned by a node that no longer exists. It exists because the two halves disagreed
on 2026-12-07: the save held 62,319 mobiles against a summed ceiling of 24,327,
and 6,682 `JsonSpawnerProxy` items against 6,415 definitions.

It sweeps `World.Mobiles` only. Orphaned proxies are items, so the item-side check
is `JsonSpawnerProxy` count against `Definitions.Count`.

**The report is a file, not console output.** One line per node is 6,415 lines on
the current database and a node detail run is more than that, so `Audit` collects
the lines and `WriteAuditReport` writes them with `File.WriteAllLines` to
`Core.BaseDirectory/Logs/SpawnAudit/`:

| Run | File |
| --- | --- |
| `[SpawnAudit` | `spawn-audit-<yyyyMMdd-HHmmss>.txt` |
| `[SpawnAudit <nodeId>` | `spawn-audit-<yyyyMMdd-HHmmss>-<nodeId>.txt` |

The file starts with a `# SpawnAudit <timestamp>` line carrying the filter, so two
runs can be compared side by side. The directory is created on first use, and
`Logs/` is git-ignored, alongside the shard's command, chat and auction logs.

After a run the console gets two lines — the summary totals and the path — and the
GM who typed the command gets the orphan count plus the filename, which is why
`Audit` takes `out string reportPath` rather than returning only the count.

**Verification.** Built: `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-audit`
and rebuilt again for the report file → 0 errors (the usual `NETSDK1194` warning for
an out-of-tree build).

**Run:** yes — full sweeps on 2026-12-07 06:34 and 14:17 on the live shard, written
to `spawn-audit-20261207-063423.txt` and `spawn-audit-20261207-141733.txt`. The node
totals, the `OVER` and `GAP` flags, the orphan breakdown, the mobiles/items split
and the file write all behaved as designed. The `Map.Internal` split, the
`TileValidator` probe fix, the water placement fix and `[SpawnPurge` were added
after the 14:17 run, so all four are **built only** — nothing below has been seen
running.

## Global respawn

`[SpawnRespawnAll [confirm]` (Administrator) runs what the web editor does to a
single node — `RespawnNode(id)` — against every active node:

1. `DespawnNode(id)` retires every entity `Ownership` lists for the node through
   `RetireEntity` (ownership record and attachment first, so the retirement hook
   does not read it as a kill and queue a replacement), clears the state's entity
   list, drops that node's queued respawns and zeroes `entry.CurrentCount`.
2. `ResetProgression(state)` puts the node back at its first tier, because a
   rebuild must not leave it stuck in a later one.
3. `FillPopulation(state, entry)` per entry spawns the new population where the
   node stands, through the same tile validation, ownership and attachment path
   as any other spawn.

**Pacing.** ~24,900 creatures cannot be rebuilt in one world-thread call without
a multi-second freeze, so `RespawnAll(millisecondsPerPass, report)` slices the work
by `Core.TickCount`: it keeps taking nodes until the slice budget (100 ms from the
command) is gone, then `Timer.DelayCall(TimeSpan.FromMilliseconds(10), tick)`, and
continues. A node that throws is traced and skipped rather than abandoning the
remaining nodes. `_globalRespawnRunning` makes it single-flight; a second
`[SpawnRespawnAll confirm` is refused with "already running".

**Reporting.** The dry run prints the node and creature counts and changes nothing.
The confirmed run prints a start line and, when the last slice finishes, one line —
`rebuilt N node(s), removed R, population now P` — to the console and to the
mobile that issued the command, if it is still around.

**What it does not do.** It does not touch proxies (the `JsonSpawnerProxy` items),
the database file, or nodes that are not in `ActiveStates`. Removed nodes' leftover
creatures are the audit's orphan list, not this command's business. Invasion nodes
are rebuilt like any other and get their routes back from `InvasionRoute.Apply` as
they spawn.

**Verification.** Built: `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-respawn`
→ see the session log. **Not run**: no global pass has been executed on a shard, so
the slice timing, the end-of-pass line and the rebuilt population count are
unverified. The first run should be watched: if the console is silent for more than
a few seconds at a time, the slice budget is too large for that machine.

## Tile validation

`TileValidator.FindValidSpawnTile(map, center, radius, templateName)` decides where
a creature lands. It asks `GetSpawnSurface(templateName)` whether the template is
`Land`, `Water` or `Amphibious` — by building one creature and reading `CanSwim`
and `CantWalk` (`SeaSerpent` and `Dolphin` set both; `WaterElemental` sets only
`CanSwim`), which is also where the probe leak lived. Then it draws up to 50
random points inside `radius` and keeps the first that passes `TrySurfaceTile`.

**The water bug.** Water candidates were validated with `ResolveSurfaceZ`, which
asks `map.CanSpawnMobile(x, y, z)` — `CanFit(..., requireSurface: true)`. A water
land tile is `Impassable`, so `CanFit` reports no surface at every `z` and the call
returns `int.MinValue`. Every water candidate was therefore rejected, the loop
exhausted its 50 draws, and the method returned `center`: the node point, exactly.
Because a creature does not move until its sector activates near a player, the
pile never spread, so sea nodes looked like one dense clump per node. Amphibious
creatures (`WaterElemental`) hit the same rejection on water tiles.

**The fix.** `IsWaterTile` now reads `TileFlag.Wet` from `TileData.LandTable` for
the land tile and `TileData.ItemTable` for statics instead of three hard-coded id
ranges — the same flag `Map.CanFit` consults for a swimming creature. On a water
tile the surface to stand on is the tile's own `map.GetAverageZ(x, y)`, used for
both `Water` and `Amphibious`; `ResolveSurfaceZ`/`CanSpawnMobile` stays for land.
When all 50 random draws miss — a small pond, a thin shoreline —
`TryScanSurface` walks rings outward (capped at 4,096 tiles, four candidates per
ring, one picked at random so the answer is not fixed) before the node point is
used, and that last case writes a `SpawnTrace` line naming the surface, radius,
map and template.

Rejected alternative: stop creatures idling so they wander apart on their own.
Sector activation is what keeps a 25k-creature world affordable, and the placement
was wrong regardless — a creature spawned off its node does not need to be awake
to be in the right place. Idle behaviour is a separate question.

**Verification.** Built: `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-water1`
→ 0 errors, 1 `NETSDK1194` warning (out-of-tree build). **Not run.** To check it,
watch a water node after `[JsonReload`: its creatures should be spread across the
radius rather than stacked on the node point, and `WaterElemental` should sit on
water rather than at `center`. No spawn attempt was observed with `SpawnTrace`
enabled, so the `No <surface> tile within …` line is also unverified.

### Items on the node point

`FindValidItemTile` had the mirror-image bug. It checked the centre tile first and returned it
whenever `map.CanFit` said yes — which is almost always — so `radius` was only ever consulted when
the node's own tile was blocked. Every item landed on the node point whatever `Radius` said, and a
node with twenty item entries put all twenty on one tile.

The centre is now the fallback: 50 random tiles inside `radius` are tried first, each requiring the
same surface as the node and room for the item's own height, and only then is `center` used.
`SpawnItem` already passed `def.Location` and `def.Radius` on both of its paths; the short-circuit
was the whole of the bug.

### Stacking, and where the switch lives

`SpawnEntry.SpawnAsStack` decides item quantity:

- **on** — one stack of `Utility.RandomMinMax(MinCount, MaxCount)` items;
- **off** — one item of amount 1 per count, so `MaxCount` becomes the number of separate items on
  the ground and a looted item is replaced on its own.

`SpawnItem` requires both `item.Stackable` and the flag, so the switch is inert for a template that
cannot stack. The population maths originally read the raw flag, though, so a non-stackable entry
with the tick set still aimed for a single entity: a sword node ticked `Stack` kept exactly one
sword. `JsonSpawnerEngine.CanStack` now probes the template once - builds one entity through
`CreateEntity`, reads `Item.Stackable`, deletes it - and caches the answer per template name in
`StackableTemplates`. `UsesStack` is the only reader the ceiling (`GetMaxPopulation`) and the fill
target (`RollPopulationTarget`) use. The gump draws the box from `UsesStack` and stores
`IsSwitched(...) && CanStack(entry)`; `SpawnWebApi` writes `item.Stack && CanStack(entry)`. Both
editors therefore drop a tick that would do nothing, and a stale page cannot save one. The cache is
cleared in `Reload()` because a definition can be repointed at a different base type. The flag is
per entry and serialized in `SpawnEntry`.

It was authorable from the web editor (`SpawnWebApi` maps it to `Stack`) but not from the in-game
proxy matrix. `JsonSpawnerControlGump` now draws a `Stack` checkbox per row at x=700 (`AddCheck`,
switch id `8000 + i`), with the background widened from 730 to 830 to hold it. The value is read in
`HandleApplySettings` alongside the row's text entries, so ticking it does not discard typing, and
it is applied only to rows on the current page: a switch absent from the relay packet reads false
and would otherwise clear the flag on every other page.

**Verification.** Built: `dotnet build Scripts/Scripts.csproj -v q -o <temp>` — Build succeeded, 0
errors, 0 warnings, the stackability guard included. **Not run:** neither the spread, the checkbox
nor the probe has been exercised in game. To check: `[JsonReload` an item node with a radius and
confirm its items land across the radius rather than on the point; open a proxy, tick `Stack` on a
stackable entry, Apply, and confirm one stack of Min-Max instead of N single items; clear it and
confirm the reverse; tick `Stack` on a non-stackable item, Apply, reopen, and confirm the box is
clear and the node holds Min-Max separate items; repeat from the web editor, whose save must drop
the tick too. A definition repointed at a different base type keeps its cached answer until
`[JsonReload`.

## Saving

The database is one 11.1 MB indented array (6,539 nodes). A full rewrite measured
**36-66 ms** at the earlier 9.8 MB size for the indented serialize plus write, and a bare 10 MB copy 24-57 ms,
so any save is a world-thread stall. Three guards wrap it:

- **Atomic swap.** `WriteAtomically()` serializes to
  `Path.ChangeExtension(DatabasePath, ".tmp.json")` (the `.json` extension
  keeps the repository's ignore rule covering it), then
  `File.Move(temp, path, true)`. A crash, a full disk or a sync client can no
  longer leave a truncated database — the previous file survives until the move
  succeeds. The move is retried up to `DatabaseWriteAttempts` (3) times with a
  150 ms pause, because OneDrive and scanners can hold the target briefly.
- **Coalesced writes.** `ForceSaveDatabase()` no longer writes; it marks
  `_savePending` and returns. `SaveWatcher` (a `Timer` at one tick per second)
  calls `WatchDatabase()`, which flushes once at least
  `SaveCoalesceMilliseconds` (1000) have passed since the first edit in the
  burst. Dragging a pin across the map or saving several entries is therefore one
  rewrite, not one per action. `EventSink.Shutdown` flushes a pending save.
- **External-change guard.** `_lastDefinitionWriteTime` records the file's mtime
  as this shard last saw it (set after a load and after our own write).
  `DatabaseChangedOnDisk()` compares against it; `CheckDefinitionChanges()` sets
  `_externalChangeDetected` and logs once, and the same check runs again inside
  `SaveDatabaseNow()`, because a save can land inside the watcher's one-second
  window. A newer mtime is not enough on its own — this tree lives in OneDrive,
  and a sync client touches the file without changing a byte — so the check then
  hashes the file (`_lastKnownHash`, SHA-256) and treats an identical hash as our
  own file. That full-file read happens only when the mtime moved. While the guard is up, writes are refused (`DatabaseWriteBlocked`)
  instead of overwriting the other editor. Two exits: `[JsonReload` adopts the
  file, `[JsonSave` replaces it with the in-memory set.

`SaveDatabaseNow(true)` is the only path that ignores the guard, and only
`[JsonSave` calls it. `Reload()` flushes a pending save *before* reading, unless
the file changed on disk — that ordering is what keeps `[BuildWorld` (migration
writes the file, then reloads) from flushing a stale in-memory set over the fresh
migration.

**Verification.** Build only: `dotnet build NexusUO.sln` into a temp output, 0
errors and 0 real warnings (`NETSDK1194` is the `-o` flag). The temp-then-move step
was exercised on its own — a 9 MB probe replaced its target in 1 ms with no temp
file left behind — but none of this has run inside a shard: no coalesced save has
been timed, no external edit has been detected, `[JsonSave` has not been typed, and
the shutdown flush has not been observed.

Concurrency, stated plainly: there is no lock and no version token. Two people on
the same shard's web editor are safe for different nodes, because both edits go
through `GameThread.Run` onto the game thread and into the one `Definitions`
dictionary; they conflict only
on the same node, where the last save wins and no one is told. Any second *writer*
of the file (a second shard, a copy, a hand edit) is caught by the guard above and
is no longer silently erased.

## Content registry mirror

`SpawnContentSource` (`Scripts/Crucible/Frameworks/Definitions/SpawnContentSource.cs`)
indexes each node as a `spawn:<Id>` descriptor whose references are the
`SpawnEntries[].TemplateName` values. The engine keeps that index current:

- `CreateManualSpawnDefinition`, `CreateNode`, `UpdateSpawnDefinition` and
  `DeleteNode` refresh or remove the node's descriptor;
- `SpawnWebApi`'s node save and move paths refresh it after editing the
  definition in place;
- `Reload()` (used by `[JsonReload` and `[BuildWorld`) replaces the whole spawn
  slice from the engine's in-memory `Definitions`.

`ForceSaveDatabase()` alone does not touch the registry; every mutation path above
runs before it, so a saved file and the index agree.

## Console output

The engine used to narrate every success to the console: one line per respawn,
per consumed item, per template resolution. With 6,419 nodes that buries the
shard's own output, so those lines now go through `CrucibleLog.Detail`
(`Scripts/Crucible/Frameworks/Diagnostics/CrucibleLog.cs`) and are **off by
default**. `[CrucibleVerbose on]` (or `[CrucibleVerbose` to toggle) turns them back
on for a session; it is not persisted, so a restart returns to quiet.

| Always printed | Printed only when verbose |
| --- | --- |
| Database load failure, `Respawn failed for …`, the capacity warning after `MaxSpawnAttempts`, `Recovered … from its attachment` recovery that leads to a real respawn | `Respawned … xN (alive/max)`, `Consumed … respawn queued`, `Template 'x' -> …`, `<item> left the world without a spawn entry`, `Respawned node …` |

The `[JsonSpawner] … left the world without a spawn entry` line is expected for
quest items that decay and are respawned by their own system: it means the item
carried a node marker but no matching entry, so no respawn was queued.

## Entity creation path

`CreateEntity(SpawnEntry)` in `JsonSpawnerEngine`:

0. `DefinitionSpawner.TryCreateDefinitionEntity(entry.TemplateName, …)` — if
   `Encyclopedia/creatures/<id>.json` or `Encyclopedia/items/<id>.json` exists, the definition is built instead: base type,
   overrides, capabilities, suppressions, full stats and authored loot. Returns
   `false` when the name is not a definition, so class names fall through.
1. `ScriptCompiler.FindTypeByName(entry.TemplateName)` — compiled assemblies only.
2. Special-cased constructors: `TribeWarrior` / `TribeShaman` / `TribeChieftan`
   (Eodon tribe argument) and `GreatApe(bool)`.
3. Otherwise `Activator.CreateInstance(type)`.
4. `ApplyProperties(entity, entry)` — for each key, `GetProperty` +
   `Convert.ChangeType(string, propertyType)` + set. Failures are written to
   `SpawnTrace` and ignored.
5. `SpawnMobile` / `SpawnItem`, then `AttachOwnership`, which adds a
   `JsonSpawnerAttachment(SpawnerId, SpawnEntryId, TemplateName)`.

Consequences worth remembering:

- `TemplateName` may be a **compiled class name or an encyclopedia definition
  id**. Definitions win when both could match, which is why they are lowercase
  and class names are not; a definition that fails to build is reported as an
  error rather than silently falling back to a class.
- Because a definition already sets capabilities and loot, `ApplyProperties`
  (step 4) runs afterwards and its `Properties` therefore override the
  definition's values for the same property. Keys accept a dotted path
  (`Attributes.SpellChanneling`, `AosElementDamages.Fire`) and go through
  `PrototypeApi.TrySetProperty`, which is how an item-only attribute set can be
  set from a spawn node at all.
- `IsItemEntry` asks `DefinitionSpawner.IsItemDefinition` for definitions and
  caches the answer in `ItemTemplates`, so changing a definition's `kind` needs a
  restart before spawn placement treats it differently.
- Property injection only handles primitives, strings and enums.
  `AbilityProfile`, for example, cannot be set this way.
- Ownership reconciliation finds entities by attachment, not by comparing types,
  so the template key can be changed without touching respawn logic.
- **Live counts must go through ownership as well.** The control gump's `Live`
  column asks `JsonSpawnerEngine.CountAlive(state, entry)`, which resolves each
  spawned entity to its entry by `SpawnEntryId` (falling back to the
  attachment's template). Comparing `entity.GetType().Name` against
  `TemplateName` instead reads 0 for every definition-backed entry - `orcbrawler`
  builds an `Orc`, `orcishnecromancer` an `AncientLich` - and cannot separate two
  entries of one node that share a template.
- **Both template kinds stay valid.** A name that resolves to a definition is
  built from the encyclopedia; anything else falls through to the compiled class,
  so existing nodes need no migration. The first resolution of each name is
  logged once (`[JsonSpawner] Template 'Orc' -> compiled type Orc.`,
  `… 'ubersquirrel' -> encyclopedia definition.`), and `[PrototypeInfo <template>`
  (GameMaster) reports which path a name takes, with its kind.

## Pruning rules applied to the database

Exact duplicates (same map, XYZ, radius, home range, delays, progressive flag and
identical entry lists including counts/tier/args/properties, differing only in
generated `Id`/`EntryId` GUIDs) were removed, keeping the first occurrence and
preserving file order.

Then records sharing an `Id` were collapsed to the record that actually loads —
the last one in file order.

Deliberately **not** removed: 339 locations holding multiple nodes with genuinely
different content, and 230 nodes listing the same entry twice inside one entry
list (that doubles the count and may be intentional).

## Respawn queue

A killed (or otherwise removed) spawner child calls `QueueRespawn`, which adds a
`PendingRespawnNode` with
`ExecutionTime = UtcNow + RandomMinMax(MinDelay, MaxDelay)` unless the entry is
already queued or at its population target. `ProcessRespawnQueue` runs on a **one
second** tick: it fills everything that is due through `FillPopulation` (which
retries a blocked tile) and reschedules itself.

- Delays are authored, edited and parsed in **seconds**. `SpawnWebApi` maps
  `MinDelaySeconds` / `MaxDelaySeconds` through `TimeSpan.FromSeconds`, and the
  in-game `JsonSpawnerControlGump` labels and parses seconds as well.
- `SpawnDefinition.MinDelay` / `MaxDelay` remain `TimeSpan`s and the JSON
  database stores them as `"00:00:30"` strings, so the file is unit-agnostic -
  only the editors and the defaults changed.
- Defaults for a newly created node are 30 s min, 60 s max
  (`JsonSpawnerEngine`, `JsonSpawnerProxy`).
- The existing database **was** migrated once, by a text rewrite that touched only
  the two values: every record's `MinDelay` became `00:00:30` and every
  `MaxDelay` became `00:02:00` (6,419 records, 2026-12-05). Formatting, CRLF line
  endings and ASCII were preserved; the edit was not a re-serialisation. Anything
  produced by `[MigrateSpawns` / `[BuildWorld` afterwards still honours the source
  XML `DelayInSec` flag, so a regenerated file may be minute-scale again.
- The queue is compared against `UtcNow`, so a slow tick delays a respawn but can
  never spawn one early.

### Counts and capacity

- `GetMaxPopulation(entry)` is the ceiling: `MaxCount`, or 1 for a stack spawn
  (the range is the stack amount there).
- `RollPopulationTarget(entry)` picks what a fill aims for inside
  `[MinCount, MaxCount]`. Min 5 / Max 10 therefore seeds anywhere between five
  and ten instead of always five, and a later refill may aim at a different
  point in the same band.
- A fill spawns `min(rolled - alive - queued, max - alive - queued)`, where
  `queued` is `CountQueued(state, entry)`. A pending respawn reserves its slot,
  so a second death cannot push the entry past the ceiling when both land.
- `QueueRespawn` reserves one node per death while `alive + queued < MaxCount`.
  There is no longer a per-entry dedupe - that is what lets the queue hold
  several pending respawns for the same entry, each of which is counted when
  deciding how many creatures the others may restore.
- When a queued node fires, its own slot is free again (it is removed before the
  fill), so the fill brings back **at least one** creature and may take any spare
  capacity up to the ceiling: 6 alive with 1 queued and a max of 10 can come back
  as 1 creature or as 4 (alive 10), never 11.
- The delay is drawn per node as `RandomMinMax(MinDelay, MaxDelay)` from the
  moment it is queued, so a 30-120 second band spreads respawns across that
  window rather than pinning them to one value.

## Tier advancement in the web spawn manager

`Server/Crucible/Pages/spawn-manager.html` edits a node's entries with Template,
Min, Max, Tier, Stack and **Kills**. Kills is the number of kills needed to leave
that entry's tier, stored once per tier in `SpawnDefinition.TierAdvancementKills`
- the same map the in-game spawner control gump edits - and consumed by
`GetRequiredKills`. `0` (or no entry at all) means the node stays in that tier.

- `GET /api/spawn/node?id=` fills `EntryDetail.Kills` from the map for each
  entry's tier and also returns the whole `TierAdvancementKills` map.
- `POST /api/spawn/node` rebuilds the map from the saved entries: every entry
  with `kills > 0` writes `map[entry.Tier] = kills`, tiers without a count are
  dropped, so clearing the column switches advancement off for that tier.
- The field is disabled unless Progressive is ticked, because a non-progressive
  node keeps every entry and never changes tier.
- **The Args column is gone from the web editor.** `SpawnArguments` still exists
  in the schema, is still serialized, still feeds the special constructors
  (`GreatApe(true)`, `TribeWarrior(Barrab)`) and is still round-tripped by the API
  and settable in the gump; the web editor just no longer edits it.

## Copying a node

**Copy Node** in the web editor makes a second node from the open one. The
page stays in copy mode after each click, so one source can be laid over a
wide area; the mode ends at the button again, or at the first refusal.

The case it was built for: the database holds the eight classic reagents in
one node and nowhere else (`4f092d3c-ee76-437f-961b-561f6b9ecd49`, Trammel
4339,1092, radius 50, 5-10 of each), while ModernUO's reagent set is 9,600
units. One authored node plus copies is how that kind of gap closes without
retyping eight entries at every spot.

`POST /api/spawn/node/copy` takes `{ "id": sourceId, "map": "Trammel",
"x": …, "y": …, "z": … }` and returns the new node's id.
`SpawnWebApi.CopyNode` resolves the map, clamps the point, runs it through
`TileValidator.ResolveSurfaceHeight` (the check a dragged pin gets) and
calls `JsonSpawnerEngine.CopyNode(sourceId, id, location, map)`.

`CopyNode` builds a new `SpawnDefinition` with a fresh `Id` and the
source's `Radius`, `HomeRange`, `HomeRangeIsRelative`, `MinDelay`,
`MaxDelay`, `IsProgressive`, `Kind`, `Route` (copied, with
`RoutePatrol`), `TriggerRange`, `SchemaVersion` and
`TierAdvancementKills` (copied, not shared). Then it rebuilds every
`SpawnEntry` field by field. Each new entry takes the `EntryId` its own
initializer generates, and that is the load-bearing part:
`JsonSpawnerAttachment` names the node by id and the entry by `EntryId`,
while `CountAlive` and `QueueRespawn` key on the entry, so a shared entry
id would let one node read the other's counts and restock its losses.

Registration is the same as `CreateNode`: `Definitions[id]`,
`ActiveStates[id] = new ActiveSpawnState(copy)`, `MoveProxyObject`,
`SpawnContentSource.Refresh(def)` and `ForceSaveDatabase()`. The copy is
not filled at once, for the same reason a new pin is not: it fills when a
player is near it.

Decisions:

- **Clone, not share.** Tier progress, live counts and the respawn queue
  live in the runtime state, and the copy starts with none of them. A copy
  is a template for another place, not a second life of the same node.
- **New `EntryId` for every entry.** Reusing them would put two nodes under
  one entry identity, which the live count and the queue both read.
- **The source is untouched.** No save, no respawn, no tier reset on the
  source, so a node can be copied during a progressive run.
- **The copy lands on a surface, not at z = 0.** A pin placed by hand gets
  that check, and a copy that skipped it would bury nodes below hills.

**Verification.** Built: `dotnet build NexusUO.sln --no-incremental` wrote
the shard root at 18:43 on 2026-12-08 with 0 errors and 4 warnings, all of
them the existing CA2022 pair in `Server/ArtData.cs` and
`Server/FileIndex.cs` (fixed 2026-12-10, so a build is now warning-free). The assemblies hold the route, the engine method and
the page, so the feature loads with the next shard start. Not run: no copy
has been made from the page, so the endpoint, the button, the end of copy
mode and the cloned fields are unverified. To check: open a node with two
or three entries, press **Copy Node**, click twice in different places and
confirm three nodes with different ids; then confirm in
`Spawns/all_spawns.json` that the copies hold fresh `Id` and `EntryId`
values; then kill one creature at each copy and confirm the two restock
independently.

## Map navigation (mouse and tablet)

`spawn-manager.html` drives the map from **pointer events**, one stream for
mouse, touch and pen, so the same code serves a desktop and a tablet:

| Gesture | Effect |
| --- | --- |
| Left-drag / one finger | Pan |
| Wheel | Zoom at the cursor |
| Two-finger pinch | Zoom at the midpoint; moving both fingers pans at the same time |
| Drag a pin | Move the node |
| Click / tap a pin | Select |
| Double-click / double-tap a pin (450 ms) | Open the node editor |

The viewport is `touch-action: none`, which is what stops the browser from
turning a drag into page scroll and a pinch into page zoom before the map sees
them. The cost is that the map itself cannot scroll the page, so under 900px the
viewport drops to `min(70vh, 640px)` to leave room for swiping the editor into
view.

A pan or pinch ends with `markPanned()`, which swallows the `click` the browser
fires afterwards so a drag never places a spawn node. Touch has no `dblclick`,
so the second tap is detected by node id and timestamp (`lastPinTap`); keyboard
activation still selects through the `click` listener (`event.detail === 0`).

## Proximity nodes

A node with `"Kind": "proximity"` and a non-negative `TriggerRange` is inert
until a player is within that many tiles of its `Location`. `FillPopulation()`
returns before it rolls a target, so a trigger nobody has walked past spawns
nothing. `ProximityWatcher` — one timer, two-second period, started beside
`SaveWatcher` and idempotent across `ResetAndReload()` — walks the states and
refills every entry of a triggered node.

`TriggerRange` defaults to `-1`, meaning no gate, which is what every node
written before the field existed deserializes to. The XML attributes this
replaces are `ProximityRange` and `SpawnOnTrigger=True`; `TriggerProbability` and
the trigger sound have no JSON equivalent, and the queued-respawn path in
`ProcessRespawnQueue()` keeps a gated node's respawn in the queue instead of
firing it while nobody is close.

The four Twisted Weald triggers are the nodes that need this; see [XML
retirement](#xml-retirement).

## Schema version

`SpawnDefinition.SchemaVersion` is per node. Records predating the field load as
`0`, and `MigrateNode()` stamps `CurrentSchemaVersion` (`1`) inside
`LoadDatabaseStreaming()`. The v0→v1 step clamps `TriggerRange` below `-1` back to
`-1`: no earlier node had a gate, and any other negative means nothing.

Bump `CurrentSchemaVersion` and add a branch when a new field cannot mean the
right thing for old content by default. It is deliberately not a file header:
`all_spawns.json` stays a bare array, so the web editor, `SpawnContentSource` and
the converter keep reading it unchanged.

## Fill health and abandonment

`ActiveSpawnState` carries `ConsecutiveFillFailures` and `Abandoned`. A fill that
completes resets the counter; a fill that exhausts `MaxSpawnAttempts` increments
it, and ten in a row (`AbandonAfterFailedFills`) sets `Abandoned`, which stops
every later fill on that node and logs one line naming the node id. The point is
that a node underwater or aimed at a deleted template stops burning attempts
every respawn cycle. The flag is runtime-only — a restart gives the node a fresh
chance — and `JsonSpawnerEngine.ResetAbandoned(id)` clears it without one.

## Spawn position cache

`TileValidator` keeps two caches. `SurfaceCache` remembers what a template *is*
(land, water, amphibious) per name, probed once per boot. `PositionCache`
remembers *where* a spawn was already proven: a `bool[512]` per 16×16 sector per
map, the first 256 bits land and the second 256 water, indexed with
`(x & 15) + ((y & 15) * 16)`.

A cached position is a candidate, never an answer. `FindValidSpawnTile()` runs
the same `TrySurfaceTile()` checks on it, which is also the invalidation path: a
house or blocker placed over an old spawn point fails the check, that bit is
cleared, and the call falls back to the 50 random draws and then the outward
scan. `ClearSurfaceCache()` clears both caches, so `Reload()` starts cold. The
cache is capped at 50,000 sectors and cleared wholesale beyond that.

## Spawner hooks

`SpawnerHooks` maps a `Kind` to an `ISpawnerHook`; it is the surface the engine
calls into, so an invasion, event or quest spawn can influence a node without
editing `JsonSpawnerEngine`.

| Call | Called from | Contract |
| --- | --- | --- |
| `BeforeSpawn` | `SpawnEntity`, before construction | `false` skips the attempt; it does not count as a failure |
| `GetSpawnPosition` | `SpawnMobile`, after `TileValidator` | return the suggested point to accept |
| `OnSpawned` | `RegisterOwnership`, after the count | entity is in the world and owned |
| `OnSpawnedDeath` | `HandleMobileDeath`, after `QueueRespawn` | slot released, respawn queued |

No hook for a kind means no change: every wrapper is a null check. A second
registration for the same kind throws, because two hooks answering the same
question would make behaviour depend on load order. Invasions still run through
`InvasionRoute` rather than a hook; moving them onto one is a separate change,
as is a hook for region-level spawning.

## XML retirement

### Done 2026-12-08

The ten `SpawnerPersistence.LoadFromXmlSpawner(...)` calls are gone. The nine
spawners they created live in `all_spawns.json`:

| Source | Nodes | Shape |
| --- | --- | --- |
| `Spawns/twistedweald.xml` | 4, new (`b3f1c0a1-6d1e-4a51-9a10-2b7c9e00000{1..4}`) | `Kind: proximity`, `TriggerRange: 2`, radius and delays from the XML |
| `Spawns/termur.xml`, prefix `LifeStealer` | 3, existing ids | template corrected to `Lifestealer`, max 2, 1–2 min |
| `Spawns/trammel.xml`, `felucca.xml` | 2, existing ids | template `Paladin`, max 20, zero respawn delay |

Five of the nine already existed: `[MigrateSpawns` used the XML `UniqueId` as the
node id, so the runtime calls were creating duplicates — but the converter had
flattened `MX` to 1 and stamped the 30 s–2 min default over the XML delays.
Those five were corrected in place rather than duplicated. `EntryId` and
`CurrentCount` were preserved, because they are the ownership keys for creatures
already in the world.

`Data/SpawnDefinitions.xml` was deleted: three `spawnGroup` entries, no reader
outside its own static constructor, and no `spawndef` reference from
`Data/Regions.xml`. `SpawnGroup`'s static constructor already returns when the
file is missing.

### Before the remaining 21 files in `Spawns/` can go

1. **World-generation commands read them.** `[XmlLoad` is issued by
   `Scripts/Quests/TheExodusEncounter/Generate.cs`
   (`Spawns/TheExodusEncounterQuest.xml`), `Scripts/Services/ExploringTheDeep/Generate.cs`
   (`Spawns/GravewaterLake.xml`), and the revamped-dungeon generators
   (`BlackthornDungeon/Generate.cs` twice, `ShameRevamped/Generate.cs`,
   `WrongDungeon/Generate.cs`). Each needs its content as JSON nodes and its
   `[XmlLoad` line removed, or those dungeons generate empty on a fresh world.
2. **The revamped-dungeon paths are already wrong.** They ask for
   `RevampedSpawns/<file>.xml`; `XmlSpawner.LocateFile` tries `Spawns/RevampedSpawns/`
   and then the raw path, and neither exists — the files sit flat in `Spawns/`.
   Those calls currently load nothing.
3. **`[MigrateSpawns` loses its only source.** `[BuildWorld` runs migration and
   then `[CreateWorld`, so with the folder empty it would rewrite
   `all_spawns.json` from nothing. Guard migration on a file count before the
   folder is deleted.
4. **Converter losses need an inventory first.** `ParseObjects2` drops entries
   whose template does not resolve and still ignores `KL` and embedded
   `/warmode/true`-style arguments; `MX` and `PR` now become `MaxCount` and
   `Weight`. Diff XML point names against JSON `Id`s and
   resolve every template before deleting the only remaining copy.
5. **`CreateWorld` category 116 counts spawner items.** It treats more than 1,000
   `XmlSpawner`/`Spawner`/`JsonSpawnerProxy` items as "already built". That still
   works through proxies, but the XML half becomes dead code.
6. **Region-level spawning is a separate system.** `Data/Regions.xml` holds about
   50 `<spawning>`/`<spawn>` entries read by `BaseRegion` through
   `SpawnDefinition`; retiring `Spawns/*.xml` does not touch them. Doing that
   needs a `"kind": "region"` node.
7. **Operator utilities still point at the folder.**
   `SpawnerPersistence.LoadFromXmlSpawner`, `ReplaceSpawnersByRegionName` and
   `RemoveSpawnsFromXmlFile` are used by `Scripts/Commands/DecorateSA.cs` and
   `ExploringTheDeep/Generate.cs`. They keep working after deletion but should be
   retired with it.

## Taming

### Release on tame

A creature leaves its node once it becomes controlled. `ReleaseTamedCreature` is the only
implementation; the sweep, `ReleaseControlledCreatures`, walks each node's own
`ActiveSpawnState.LiveEntities` and picks out the `BaseCreature.Controlled` entries.
`LiveEntities` is per node, so nothing the engine did not spawn is ever considered.

It runs from two places:

- **`TameWatcher`**, a `Timer` on a `TameScanSeconds` (5 s) interval, in the same idempotent
  start block as the proximity and save watchers. Taming fires no `EventSink` event in this tree,
  so it has to be polled: delaying a release by a few seconds costs nothing, because the
  replacement is queued on the node's own delay anyway.
- **`ValidatePopulation`** at load/reload, which is what releases pets tamed under the old
  behaviour when a restart re-adopts them through `RebuildOwnershipGlobal`.

**Rejected: hooking taming where it happens.** `SetControlMaster`, stabling and the GM
`controlmaster` command are separate paths, and subscribing them is not worth putting framework
code in `Server/` for one rule. The watcher reads a property and a per-node set the engine
already owns.

What is released, in this order:

1. `Ownership.Remove(mob)` and `state.UnregisterEntity(mob)`.
2. The entry resolves from the ownership record's `EntryId` **before** the attachment is deleted,
   because `ResolveEntry` uses the attachment as its last fallback.
3. `entry.CurrentCount--`.
4. The `JsonSpawnerAttachment` is deleted.
5. `QueueRespawn(state, entry)` — the replacement arrives on the node's `MinDelay`/`MaxDelay`,
   exactly as after a kill.

Deliberately withheld: `SpawnerHooks.OnSpawnedDeath` and `HandleProgressiveKill`. The slot comes
back; the kill credit does not. A tamed creature that later dies therefore hits the "ownership not
found" branch in `HandleMobileDeath`, which now returns quietly with a trace line instead of
reporting a missing record.

Why release at all: a tamed pet used to keep its attachment and its count. It occupied node
capacity for the rest of its life, `RebuildOwnershipGlobal` re-adopted it at every restart (it
resets each `CurrentCount` to 0 and re-counts from attachments), and `DeleteNode` — which retires
everything in `Ownership` under the node's id — **killed the pets** when a node was deleted or
recreated.

Deleting the attachment rather than marking it is deliberate: a kept marker would let
`RebuildOwnershipGlobal` and `DeleteNode` find the pet again, which is exactly what release exists
to prevent.

**Rejected: OSI's "tamed and left the region" rule.** `Data/Regions.xml` defines 460 regions but
only 50 `<spawn>` entries, and those are small named parcels (fields, farms). The overland between
them is one catch-all region or none, so a region-exit test would either never fire or fire on
stabling. `Controlled` alone is the trigger.

**Accepted consequence:** tame → release is uncounted. The slot is freed at tame time and the node
refills it, so the released pet is a wild creature no node accounts for. Repeated cycles add
creatures the node does not count. `[SpawnAudit` can count unowned wild creatures if that ever
needs measuring.

### Progressive nodes are untamable

`SpawnMobile` sets `Tamable = false` on every creature it places for a node with `IsProgressive`,
after the template's properties are applied. The node wins over a definition's `tamable` field
(`PrototypeGraph.cs:836`) and over any spawn argument that set it.

Reason: tiers advance on kills (`HandleProgressiveKill`), and a tamed creature has left the node,
so taming one would advance a tier on a path that is not a kill.

`Tamable` (`BaseCreature.cs:3661`) is per-mobile and serialized, so it survives a restart. Both
taming gates read it: `AnimalTaming.cs:141` on the first attempt and `:287` on a re-tame.

Not retroactive: creatures spawned by a progressive node and tamed before this change stay tamed.

### Verification

- **Built:** 2026-12-08, `dotnet build Scripts/Scripts.csproj -v q -o <temp>` — succeeded, 0
errors, 0 warnings in `Scripts`. The first run also reported four pre-existing `Server/` warnings
(`HashUtility.cs` CS8632 ×2, `ArtData.cs` and `FileIndex.cs` CA2022); this change adds none. Those
four were fixed on 2026-12-10.
- **Not run:** neither rule has been exercised on the shard. What would confirm them:
  tame a standard-node creature and watch `CurrentCount` drop and a respawn queue on the node's
  delay; `[props` the creature to confirm the `JsonSpawnerAttachment` is gone; restart and confirm
  the count does not come back; delete a node a pet was tamed from and confirm the pet survives;
  attempt to tame a progressive node's creature and be refused at the skill check.

## A consumer in game: the Moonglow Zoo

The community collections system is the one shipped feature whose content is
spawn data. Its own page is
`Documentation/Engineering/community-collections.md`; the interface is short:

- **No code link.** `Scripts/Services/CommunityCollections/` names no spawner,
  node or definition type. The zoo's donation list is C# (`CollectionItem`) and
  its tier animals are `new` plus `MoveToWorld`.
- **The cages are nodes.** Nineteen Trammel nodes sit inside the zoo footprint
  and carry the converted XML contents unchanged, with `TotalCap` holding the
  XML `<MaxCount>`: the ice cage keeps 6 of 6, the bear cage 5 of 10.
- **The donated pets must exist as spawns.** All 12 donation types are in the
  database (measured 2026-12-11: 1,022 dire wolves, 315 white wolves, 14 kirin,
  5 fire steeds, 29 swamp dragons, 4 fire beetles, 8 reptalons), and only one
  slime entry of 61 sits in a progressive node, so every donation type stays
  tameable.
- **Taming and donating cost one respawn delay, not one creature.**
  `ReleaseTamedCreature` frees the slot when the pet is tamed, so the cage
  refills even if the pet is then destroyed at the donation box.
- **Tier animals appear in `[SpawnAudit` as unattached.** They have no
  `JsonSpawnerAttachment`, so nothing owns them and nothing deletes them. That
  is expected and is not a leak.

One gap belongs to that page and to this one: five zoo nodes (and six Malas
vendor nodes) store `Radius` 0 where the XML `<Range>` is 10 or 15, so their
creatures start on the node's centre tile and only spread out by walking. See
"Gap: five zoo nodes have `Radius` 0" in `community-collections.md`.

## Known limitations

- The external-change guard blocks writes but cannot merge: an operator has to
  pick `[JsonReload` (file wins) or `[JsonSave` (shard wins). There is no
  three-way merge and no per-node conflict report; the web editor only reports
  `queued: false` on the save, move and create responses.
- The watcher detects within a second, and `SaveDatabaseNow()` rechecks, but two
  shards sharing the folder can still interleave a read and a write; the guard
  narrows that window, it does not close it.
- `WriteAtomically()` retries on the world thread; a pathological lock (an editor
  holding the file open) costs three 150 ms pauses and then fails the save. The set
  stays pending and is retried each tick, with the failure log throttled to one
  line per 10 s, and the web editor reports `queued: false`.
- `LoadDatabaseStreaming()` clears `Definitions`, `ActiveStates`, `Ownership` and
  `RespawnQueue` *before* it parses, so a missing or unparseable file leaves the
  engine with an empty set, and the next save would persist that emptiness. The
  atomic write protects against a torn file, not against this; fixing the
  clear/parse order is the next piece of save safety.
- Nodes removed from the file leave their proxies and creatures behind until a
  restart, because `ReconcileWorld` walks `Definitions` and a reload only re-reads
  them. `[SpawnAudit` lists the creatures this leaves behind — those whose
  `JsonSpawnerAttachment.SpawnerId` is no longer in `Definitions` — but it does not
  remove them. Delete Node in the control matrix is the one path that also deletes
  the proxy item (`HandleDeleteNode` deletes the definition and then the proxy).
- Migration and hand edits are not idempotent against each other; re-run the
  pruning after any migration. The five nodes corrected on 2026-12-08 are an
  example: `[MigrateSpawns` would flatten their counts back to 1.
- **The converter carries `MX` and `PR`, not `KL`.** An XML point that stored
  `MX=7` becomes an entry with max 7, and `PR` becomes `Weight`, so a migrated pool
  keeps the authors' odds. `KL` and embedded `/warmode/true`-style arguments are
  still dropped.
- **Eleven nodes have `Radius` 0 against an XML range of 4–15** (five in the
  Moonglow Zoo, six Malas vendor nodes). `HomeRange` is right, so the creatures
  wander normally once placed; only the initial spread is lost. `[MigrateSpawns`
  would restore them and rewrite everything else, so set the radius per node in
  the spawn manager instead. Listed in
  `Documentation/Engineering/community-collections.md`.
- `[SpawnAudit` reports accumulate in `Logs/SpawnAudit/` one file per run and
  nothing prunes them; a full report is 3.1 MB at the current population.
- The `TileValidator` probe leak is fixed for new spawns. `[SpawnPurge` removed
  32,140 of the 34,735 probes already in the save on 2026-12-07 14:51; the
  remaining 2,579 are vendor-class probes, which the `Home == Point3D.Zero` rule
  now covers. That rule is built, not run: run `[SpawnPurge` (dry run) and read
  the `home=` column before confirming.
- `SurfaceCache` is cleared by `Reload()`/`ResetAndReload()`, not when an
  `Encyclopedia/**/*.json` definition is edited in the Prototyping Lab. A definition
  whose base type changes water-to-land keeps its old surface until the next
  reload; the classification is cached per template name, and the probe behind it
  is built once per boot. A name that does not resolve at all is not cached, so a
  definition written later is picked up on the next spawn attempt.

## Next direction

The engine is now a **consumer of Prototyping Lab definitions** for entity
creation:

- done: `DefinitionSpawner.TryCreateDefinitionEntity` is the resolver checked
  before `FindTypeByName`, for creatures and items,
- done: spawner keeps ownership of counts, tile validation, retries, delays and
  attachments; definitions only describe what to make (`[JAddMob` and
  `TileValidator.GetSpawnSurface` understand definitions too, and the spawn
  node's template picker lists definition ids),
- remaining: the spawn database becomes a projection of authored definition
  content rather than a second source of truth.

See `Documentation/Engineering/prototyping-framework.md` for the definition side.

Spawner-side next steps:

- `"kind": "region"` nodes, so the `<spawn>` entries in `Data/Regions.xml` can
  move into `all_spawns.json` and region spawning stops needing XML,
- `ISpawnerHook` implementations for the kinds that keep their own logic now
  (invasion first), so `Kind` means one thing,
- measure the position cache: count failed fill attempts before and after, and
  record it here — the benefit is inferred from the retry loop, not measured.
