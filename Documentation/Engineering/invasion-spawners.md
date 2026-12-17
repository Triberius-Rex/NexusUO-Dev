# Invasion spawners

## Purpose and the problem it solves

An invasion is not a different kind of spawning. It is a normal spawn node
whose creatures have somewhere to go. The spawn engine already owns the hard
parts — entries, delays, tiers, ownership, death accounting, despawn, and an
event's `spawn`/`clear` steps — so the missing piece was not a second spawner,
it was a **route**.

This adds three things on top of the JSON spawn engine:

1. a node kind (`invasion`) with an ordered list of waypoints,
2. the runtime that gives each spawned creature its route and keeps it
   marching after a restart,
3. an in-game surface (`[Invasion` and a node panel) to author the route,
   start and stop the force, and redirect a force that is already walking.

An invasion event is therefore an ordinary event document whose `spawn` step
names an invasion node: the step spawns the force, the force marches, and the
event's `clear` step or `[Events stop` despawns it through the ownership the
engine already tracks.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnDefinition.cs` | The node itself, plus `Kind`, `Route` and `RoutePatrol` |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionRoute.cs` | Applying a route to a creature, reapplying after a load, arrival and patrol |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionCommands.cs` | `[Invasion` and the actions the gump calls |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionGump.cs` | The in-game panel for one invasion node |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | Spawn hook (`SpawnMobile`), route reapply after load and reload |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerProxy.cs` | Double-click on an invasion node opens the invasion panel |
| `Scripts/Crucible/Frameworks/SpawnEngine/Modules/CommandModule.cs` | Registers `InvasionCommands.Initialize()` |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | `NavPathfinding`, the per-creature opt-in for pathing and stuck handling |
| `Scripts/Mobiles/AI/BaseAI.cs` | Nav-point walking for opted-in creatures: blocked steps path around, unreachable points are abandoned |
| `Spawns/all_spawns.json` | Where `Kind`, `Route` and `RoutePatrol` are stored with the node |

## How it works

### The node

An invasion node is a `SpawnDefinition` like any other, with three fields:

```json
{
  "Id": "britain-orc-invasion",
  "MapName": "Trammel",
  "Location": { "X": 1400, "Y": 1700, "Z": 0 },
  "Radius": 6,
  "Kind": "invasion",
  "Route": [
    { "X": 1450, "Y": 1700, "Z": 0 },
    { "X": 1500, "Y": 1700, "Z": 0 }
  ],
  "RoutePatrol": false
}
```

- `Kind` is `"standard"` by default; `"invasion"` is a label, not a different
  class. Nothing about spawning, delays, tiers or cleanup changes.
- `Route` is walked in order and must be on the node's own `Map`. An empty
  route means "an invasion label with nowhere to go", and `InvasionRoute`
  treats it as a normal spawn.
- `RoutePatrol` walks back to the first waypoint after the last and repeats.

A node is an invasion when `InvasionRoute.IsInvasion` says so: `Kind` is
`invasion` **and** the route has at least one point. That single predicate is
what the spawn hook, the watcher, the proxy and the commands all test.

### Marching

The movement is the engine's, not a second AI. Every `BaseCreature` already
has a waypoint mechanism that the AI walks before it ever wanders home:

- `Mobile.NavPoints` is a `Dictionary<Map, List<Point2D>>`, `CurrentNavPoint`
  is the index being walked to, and `BaseAI.DoActionWander` follows it when the
  creature has no combatant (`CheckNavPoint` skips ahead when the next point is
  within 15 tiles).
- A creature with nav points is not **player-range-sensitive**
  (`BaseCreature.PlayerRangeSensitive` is false when `NavPoints` is non-empty),
  so a column keeps moving while no player is near it.
- A fight interrupts the march (`MeleeAI` switches to Combat), and the walk
  resumes when the creature returns to Wander.

`InvasionRoute.Apply(creature, definition)` is called from `SpawnMobile` as
each creature is placed, after its `Home`/`RangeHome` are set. It:

1. refuses a controlled, dead or off-map creature;
2. sets `creature.NavPathfinding = true` — the opt-in that turns on both the
   pathing fallback and stuck handling for this creature only;
3. copies the node's `Route` into `creature.NavPoints[map]` as `Point2D`;
4. sets `CurrentNavPoint` to the **nearest** waypoint, so a creature that is
   already half-way along is not sent back to the start;
5. calls `AIObject.Activate()`.

`NavPoints` is memory-only — it is not serialized on the mobile — so a restart
would leave every marcher standing where it was saved, and the AI would start
walking it back home. `JsonSpawnerEngine.Initialize` therefore calls
`InvasionRoute.ApplyAll()` after `ReconcileWorld()` has rebuilt ownership, and
`Reload()` calls it again after the file is re-read. That pass is what the
`JsonSpawnerAttachment` on each creature is for: it names the node, so the
route can be re-derived without guessing.

Patrol restarts and route edits use the same entry point:
`InvasionRoute.ApplyNode(id)` re-applies to every live creature of one node,
which is how `[Invasion march` redirects a column that is already walking.

### Pathfinding (opt-in)

Nav-point walking alone is breadcrumb following. The AI had a fallback for a
blocked step, but it only skipped to the next waypoint (`CheckNavPoint`) — it
never went around the wall.

`BaseAI.DoActionWander` now does more, but only for a creature whose
`BaseCreature.NavPathfinding` is set:

1. a blocked step falls back to `MoveTo`, which uses a `PathFollower`
   (`MovementPath` + `FastAStarAlgorithm`, repathing every two seconds or when
   the goal moves) and steps the creature along the path; only if that fails is
   the next waypoint taken (`CheckNavPoint`);
2. the goal is held as one boxed reference per waypoint, because `MoveTo` only
   reuses its `PathFollower` when the goal is the same object — a fresh
   `Point3D` each tick would run A* from scratch every time.

Nothing else changes. A creature with the flag off behaves exactly as before:\ndirect step, skip on block. That is deliberate — the ships' nav points and the
Myrmidex battle spawner's lanes were tuned against the old movement, and the
fallback is an invasion feature, not a global change. `InvasionRoute.Apply` is
the only code that sets the flag, and it clears it again when a column settles.

### Stuck waypoints

A waypoint inside a sealed room, behind a locked door or on the far side of a
cliff cannot be reached by any amount of pathing. Left alone the creature would
push against the wall for the rest of the event and the column would lose it.

For an opted-in creature, `BaseAI.AbandonNavPoint` uses the creature's own tile
as the progress signal: if it has not changed tile for `NavStuckMs` (15
seconds) while wandering, the current waypoint is abandoned and
`CurrentNavPoint` advances — or becomes `-1` at the end of the route, which the
watcher reads as "this creature is done". The timer resets on any movement, on
a fight (a gap much longer than the check is not being stuck) and whenever a
point is abandoned: only a creature that genuinely cannot change tile for
fifteen seconds loses the point, and one that eventually moves keeps it.

### Arrival and patrol

When the AI reaches the end of `NavPoints` it sets `CurrentNavPoint = -1` and
falls through to its ordinary wander, whose anchor is `Home` — the spawn point.
Left alone, the column would turn around and walk back to the camp.

`InvasionRoute` watches for exactly that state, on a two-second timer over the
invasion nodes that have live creatures:

- `RoutePatrol` true → `CurrentNavPoint = 0`, so the column walks back to the
  first waypoint and forward again. (The AI walks a list forward only, so the
  patrol is expressed as "walk the same list from the start", not a reversed
  copy.)
- otherwise → the nav points are removed, `NavPathfinding` is cleared,
  `RangeHome` is raised to at least 8, and `Home` moves to **where the
  creature stopped**. Its own tile, not the last waypoint: a creature that
  reached the end is already there, and one that had a waypoint abandoned
  holds the ground it did take instead of turning around towards a point it
  cannot reach.

A settled column is a normal spawn again: it defends the ground it holds and
is counted, killed and despawned like anything else the node owns.

### In-game management

`[Invasion` (GameMaster):

| Command | Does |
| --- | --- |
| `[Invasion list` | every invasion node with map, location, live count, waypoints, patrol |
| `[Invasion show <id>` | the same for one node, plus every waypoint |
| `[Invasion create <id>` | creates the node at the GM's feet, `Kind = invasion`, radius 6, home range 25 |
| `[Invasion add <id> <template> [count]` | appends a `SpawnEntry` (a compiled class or an Encyclopedia definition) |
| `[Invasion point <id>` | target a waypoint; appends it and re-applies the route |
| `[Invasion undo <id>` | removes the last waypoint |
| `[Invasion march <id>` | target a destination; **replaces** the route with it and redirects the live force |
| `[Invasion patrol <id>` | toggles patrol |
| `[Invasion start <id>` | `RespawnNode` — despawns the old force and spawns the entries, which then march |
| `[Invasion stop <id>` | `DespawnNode` |
| `[Invasion gump <id>` | the panel |

Double-clicking an invasion node's proxy opens `InvasionGump` instead of the
spawn control matrix: status, up to six waypoints, Start, Stop, Add waypoint,
Undo waypoint, March to…, Patrol, Spawn editor and Refresh. Every button is an
`InvasionCommands` call, so the gump and the command cannot drift, and the gump
reopens itself after an action so the route list stays current.

`InvasionCommands.Save` is `UpdateSpawnDefinition` + `ForceSaveDatabase`, the
same pair every other in-game node edit uses, so a route survives a restart and
shows up in the web editor's node list (which does not offer a route UI).

### Events

Nothing in the event framework had to change. A step `{ "kind": "spawn",
"node": "britain-orc-invasion" }` calls `JsonSpawnerEngine.RespawnNode`, which
now spawns routed creatures; `clear` and `[Events stop` despawn them through
the same ownership table. Put the route in the node, the timing in the event.

## Decisions and rejected alternatives

- **An invasion is a spawn node, not a new spawner class.** Ownership, death
  accounting, despawn, the web editor, the proxy item, and the event system's
  `spawn`/`clear` steps are all keyed by node id. A separate class would have
  had to reimplement every one of them, and the event system would have grown a
  second kind of thing to name.
- **Nav points, not a custom AI.** `BaseCreature.AIObject` is read-only
  (`public BaseAI AIObject => m_AI`), so an AI cannot be swapped onto a
  creature without changing the core and risking two live AI timers. Nav points
  are the engine's own waypoint mechanism, are already used by a real invasion
  (`BattleSpawner` in the Myrmidex event), and make the creature
  range-insensitive for free.
- **Pathfinding as a `MoveTo` fallback in `BaseAI`, behind a flag.** A
  per-creature timer calling `MoveTo` would fight the AI's own wander for
  control of the creature. Putting the fallback in the nav branch reuses
  `PathFollower` and FastAStar without a second driver.
- **Opt-in, not global.** The fallback changes how a blocked step is handled,
  and the ships' routes and the Myrmidex lanes were authored against the old
  direct-step behaviour; changing them silently would have made this feature a
  movement rewrite. `BaseCreature.NavPathfinding` keeps the blast radius to the
  creatures `InvasionRoute` hands a route to.
- **Stuck means "no tile change", not "pathing failed".** `MoveTo` reports
  failure for a normal step too (it means "not arrived"), so the failure return
  value cannot tell a wall from progress. The creature's own position can, and
  it covers every cause at once: a sealed room, a parse-hole, a crowd, a door.
  Fifteen seconds is long enough that a column that moves at all through a
  crowd keeps every waypoint, and short enough that a lost creature rejoins
  before the event ends.
- **Start at the nearest waypoint.** Reapplying a route after a reload must not
  turn the column around. Nearest is the only choice that is right for both the
  first application (the spawn point is at or near waypoint 1) and a reapply
  mid-route.
- **A watcher over invasion nodes, not one timer per creature.** Arrival needs
  a decision after the AI has finished a route, and only invasion nodes with
  live creatures are visited. One node-wide pass every two seconds is cheap and
  is also the natural place for patrol.
- **March replaces the route; point appends.** Appending is authoring, and
  replacing is an order — redirecting a marching force to a new destination
  should not make it walk back through the old waypoints first.
- **The proxy opens the invasion panel.** The route is what an operator needs
  at the node during an event; the full spawn matrix is one button away.

## Verification

- `dotnet build NexusUO.sln` → **0 errors** (36 pre-existing warnings, none
  from the new files), built to
  `%LOCALAPPDATA%\Temp\nexusuo-invasion-build2` because the shard is running and
  the real output directory is locked.
- **Not verified at runtime.** No invasion node has been created, no creature
  has been spawned from one, no waypoint has been walked, no gump has been
  opened, and no restart has resumed a route. The `BaseAI` fallback has not
  been observed pathing around anything. The first shard start with these
  binaries should test:

  1. `[Invasion create test-invasion` → console/db shows the node with
     `Kind: invasion` and a proxy at the GM's feet.
  2. `[Invasion add test-invasion <template> 3` → `[Invasion start
     test-invasion` spawns three creatures at the node.
  3. `[Invasion point test-invasion` twice, several sectors away → the
     creatures walk to the first point, then the second.
  4. Put a wall or a house between two waypoints → the creature paths around
     it (the new `MoveTo` fallback) instead of stalling or walking home.
  5. Let a player attack the column → it fights, then resumes the march.
  6. Arrival → the column holds the last waypoint instead of walking back to
     the node; `[Invasion patrol` and a restart makes it walk back and forth.
  7. Restart mid-march → the console logs `[Invasion] N creature(s) resumed
     their route` and the column continues instead of turning around.
  8. `[Invasion march test-invasion` at a new point → the live force heads
     there and the old waypoints are gone.
  8a. Put one waypoint inside a sealed room → after about 15 seconds the
     creature gives up on it and walks the following waypoint; the rest of the
     column is unaffected.
  8b. A non-invasion nav user still behaves as it did: the Myrmidex battle
     spawner's lanes take direct steps and skip on a blocked step (its
     creatures never get `NavPathfinding`), and ships are unaffected because
     boats are items, not `BaseAI` creatures.
  9. `[Invasion stop test-invasion` → every creature of the node is gone.
  10. Save an invasion node in the web spawn editor **and** from the in-game
      spawn matrix (`InvasionGump` → Spawn editor → Update) → `Kind`, `Route`
      and `RoutePatrol` are still in `Spawns/all_spawns.json`. The spawn
      matrix rebuilds the node from the fields it shows, so it now carries
      the three invasion fields across explicitly.
  11. An event document with `{"kind":"spawn","node":"test-invasion"}` →
      start spawns and marches the force; stop removes it.

- **Route-loss guard, 2026-12-17.** Built with the shard stopped: 0 errors,
  0 warnings; `GapFixTests.RouteGuardFindsAnInvasionNodeAndFormatsItsWarning`
  passes. Not run end-to-end in game because no live route node exists.

## Known gaps and the next step

- **No route UI in the web editor.** Routes are authored in game or by hand in
  `Spawns/all_spawns.json`; the editor lists the node and can move it, and its
  save mutates only the fields it knows, so a route survives a web save. A map
  click-sequence editor is the obvious next surface.
- **Every saved node gains the new fields.** `ForceSaveDatabase` writes `Kind`,
  `Route` and `RoutePatrol` for all nodes, so the first save after this change
  rewrites `Spawns/all_spawns.json` with them (`"standard"`, `[]`, `false`).
- **`[BuildWorld` and `[MigrateSpawns` now refuse a live write while routes exist.**
  Both regenerate `Spawns/all_spawns.json` from XML, which has no invasion
  fields. `JsonSpawnerAdmin.HasLiveRouteNodes` checks loaded definitions for a
  non-empty `Route` or `Kind == invasion`; `[BuildWorld` and the no-destination
  `[MigrateSpawns` return without writing and name the nodes, while
  `[MigrateSpawns <folder> <file>` still writes a scratch copy. Unit-tested on
  2026-12-17; no live route node existed to trigger it in a running shard.
- **Nav points do not persist.** A creature's position along the route is
  re-derived from the nearest waypoint on load, so a column reloaded between
  two distant waypoints restarts that leg, and patrol always resumes forward.
- **Waypoints are 2D for movement.** `Point3D` is stored (and shown), but the AI
  walks `Point2D`; a route cannot climb a ladder or use a teleporter.
- **One facet per route.** A route only applies on the node's map; a creature
  that somehow changes map stops receiving it.
- **Stuck handling cannot tell patience from failure.** A creature pinned in a
  crowd for more than 15 seconds abandons a waypoint it could have reached, so
  a very dense invasion can skip a point. Movement resets the timer, so this
  needs a genuine pile-up rather than a queue.
- **The abandoned point is not reported.** It is a `DebugSay` line, not a
  console line or an event log entry, so an author has to watch the column to
  notice a route that needs fixing.
- **No arrival event, no timeout.** Nothing fires when the column reaches its
  destination and nothing declares an invasion failed. The next step is to give
  the node an optional arrival message or event hook, so the finale of an
  invasion can be authored where the march ends rather than on a clock.
