# Invasion spawners

## Purpose and the problem it solves

An invasion is not a different kind of spawning. It is a normal spawn node
whose creatures have somewhere to go. The spawn engine already owns the hard
parts — entries, delays, tiers, ownership, death accounting, despawn, and an
event's `spawn`/`clear` steps — so the missing piece was not a second spawner,
it was a **route**.

This adds six things on top of the JSON spawn engine:

1. a node kind (`invasion`) with an ordered list of waypoints,
2. the runtime that gives each spawned creature its route and keeps it
   marching after a restart,
3. an in-game surface (`[Invasion` and a node panel) to author the route,
   start and stop the force, and redirect a force that is already walking,
4. named routes stored in `Spawns/routes.json`, a web route editor, and an
   optional `RouteId` on every spawn node so a node can reuse a route and
   creatures keep their place along it across a restart,
5. an optional `ArrivalEvent` event document on a node, started once when a
   non-patrol column settles at its destination,
6. an optional `FailureEvent` and `FailureTimeout` pair, started once when a
   routed force abandons a waypoint or stops making route progress for the
   timeout.

An invasion event is therefore an ordinary event document whose `spawn` step
names an invasion node: the step spawns the force, the force marches, and the
event's `clear` step or `[Events stop` despawns it through the ownership the
engine already tracks.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnDefinition.cs` | The node itself, plus `Kind`, `Route`, `RoutePatrol`, `RouteId`, `ArrivalEvent`, `FailureEvent` and `FailureTimeout` |
| `Scripts/Crucible/Frameworks/SpawnEngine/SpawnRoute.cs` | `SpawnRoute`, `SpawnRoutePoint` and `SpawnRouteStore`: named routes with optional per-point `MapName`, one-point edits, validation, load and save of `Spawns/routes.json` |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionRoute.cs` | Resolving an inline or named route into same-facet legs, applying a leg to a creature, resuming saved leg and waypoint progress after a load, facet boundary holds, arrival, the arrival and failure event hooks, the failure timeout, patrol and abandoned-waypoint reporting |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionCommands.cs` | `[Invasion` and the actions the gump calls |
| `Scripts/Crucible/Frameworks/SpawnEngine/InvasionGump.cs` | The in-game panel for one invasion node |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | Spawn hook (`SpawnMobile`), route reapply after load and reload, route store load |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerAttachement.cs` | Ownership attachment, now version 6 with the passed `RouteId`, saved route leg and waypoint index, `RouteProgressSeq`, `ArrivalEventFired` and `FailureEventFired` markers |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerControlGump.cs` | Node panel with the `Route ID` field; rebuild carries every route field, including `ArrivalEvent`, `FailureEvent` and `FailureTimeout` |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerProxy.cs` | Double-click on an invasion node opens the invasion panel; other routed nodes open the matrix |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnWebApi.cs` | Node `routeId`, `arrivalEvent`, `failureEvent` and `failureTimeoutSeconds`, plus `/api/spawn/routes` (including `all=1` and per-point `map`), `/api/spawn/route`, `/api/spawn/route/point` and `/api/spawn/route/delete` |
| `Scripts/Crucible/Frameworks/SpawnEngine/Modules/CommandModule.cs` | Registers `InvasionCommands.Initialize()` |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | `NavPathfinding`, the per-creature opt-in for pathing and stuck handling |
| `Scripts/Mobiles/AI/BaseAI.cs` | Nav-point walking for opted-in creatures: blocked steps path around, unreachable points are abandoned, a living creature on the next step gets 60-second crowd patience instead of 15 seconds |
| `Scripts/Services/Pathing/MovementPath.cs` | `IsSameSpot`: same-tile check; routed-creature teleporter hop selection and cost helpers |
| `Scripts/Services/Pathing/PathFollower.cs` | `Reached`, `IsSameTileOtherFloor`, `KeepsPathAcrossZ`: shared 16-Z floor band, stair Z advance, teleporter wait and exposed next path point |
| `Server.Tests/PathingTests.cs` | Focused regression tests for stair Z handling, same-tile floor detection, teleporter hops, lane skip range and cached goal refresh |
| `Server/Crucible/Pages/spawn-manager.html` | Route Pins toggle, numbered route pins and lines for the current facet with original pin numbers, per-point facet tags, drag, double-click continuation, route panel, node `Route ID`, `Arrival Event`, `Failure Event` and `Failure Timeout (sec)` fields |
| `Spawns/all_spawns.json` | Where `Kind`, `Route`, `RoutePatrol`, optional `RouteId`, optional `ArrivalEvent`, optional `FailureEvent` and optional `FailureTimeout` are stored with the node |
| `Spawns/routes.json` | Named routes: an array of `{ Id, MapName, Points }`; `MapName` is the route start facet and a point adds `MapName` only when it differs from the start facet |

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
  "RoutePatrol": false,
  "ArrivalEvent": "britain-arrival-finale",
  "FailureEvent": "britain-attack-failed",
  "FailureTimeout": "00:05:00"
}
```

- `Kind` is `"standard"` by default; `"invasion"` is a label, not a different
  class. Nothing about spawning, delays, tiers or cleanup changes.
- `Route` is walked in order and must be on the node's own `Map`. An empty
  route means "an invasion label with nowhere to go", and `InvasionRoute`
  treats it as a normal spawn.
- `RoutePatrol` walks back to the first waypoint after the last and repeats.
- `RouteId` is an optional named route from `Spawns/routes.json`. It is only
  written to a node when set, so nodes without one keep the old file shape.
  The named route wins when it exists, has at least one point and its start
  facet matches the node's map; otherwise an inline `Kind: "invasion"` route is
  used. A node pointed at a missing route, or a route that starts on another
  facet, behaves like a normal spawner. The route's other facets do not have to
  match the node; they are walked as later legs.
- `ArrivalEvent` is an optional event document id in `Encyclopedia/events/`.
  It is only written when set, so nodes without one keep the old file shape.
  `SpawnWebApi.SaveNode` refuses an id that is not a valid event document,
  `SpawnContentSource` records it as a required `event:<id>` reference,
  `CopyNode` copies it, and `JsonSpawnerControlGump` carries it across its
  rebuild. The web node editor has an **Arrival Event** box for it.
- `FailureEvent` is the matching optional event id for a failed route. It is
  written only when set and is validated and referenced the same way.
  `FailureTimeout` is a `TimeSpan` written only when non-zero; zero uses
  `InvasionRoute.DefaultFailureTimeoutSeconds` (300 seconds). The web node
  editor sends it as `failureTimeoutSeconds`; the API stores zero as the default.

A node is routed when `InvasionRoute.ResolveRoute` returns a plan: a non-empty
`RouteId` naming a stored route with points on the node's map wins; otherwise
an inline invasion route (`Kind == "invasion"` and a non-empty `Route`) is
used. The spawn hook, the watcher and route edits all go through that resolver.
`InvasionRoute.IsInvasion` still answers the narrower "inline invasion with a
route" question used by the proxy and the inline-route checks in `[Invasion`
commands. `[Invasion show` and the `[Invasion start` empty-route reminder use
`ResolveRoute` and `HasRoute` so a named-route node reports its real route.

### Named routes

`SpawnRouteStore` keeps routes in a case-insensitive dictionary keyed by id.
`Load()` clears and re-reads `Spawns/routes.json` at shard start and on
`[JsonReload`; `Save()` writes the routes sorted by id, indented, using a
temporary file and replace. Ids follow the node id rules except that the
minimum is one character: `[A-Za-z0-9][A-Za-z0-9_-]{0,63}`. A route has one
start facet in `MapName`. Each point may carry its own `MapName`; when that is
omitted, or equals the start facet, the point is stored with `MapName = null`
and is omitted from JSON, so single-facet route files keep their old shape.
`SpawnRoutePoint` holds `X`, `Y`, `Z`, optional `MapName` and a `[JsonIgnore]`
`Location`. `SpawnRouteStore.Load` normalizes known map names, drops unknown
route/point maps with a console line, and drops a route whose pin 1 is not on
its start facet. Unknown or alias map names are normalized through
`SpawnRouteStore.NormalizeMapName` (`Tokuno Islands` to `Tokuno`, `Ter Mur` to
`TerMur`).

A route starts on `MapName`; pin 1 must stay on that facet. Later pins may be
on any other facet, in any order. `InvasionRoute.RoutePlan` splits the points
into contiguous same-facet `RouteLegPlan` legs, each with its own map name,
original start index and point list. A route with points `Trammel, Trammel,
Felucca, Felucca, Trammel` has three legs, and `RoutePlan.IsMultiFacet` is true.

`SpawnWebApi` exposes the routes:

| Endpoint | Does |
| --- | --- |
| `GET /api/spawn/routes?map=<name>` | routes with a point on that map or as start facet, with `id`, `map` (start facet), `maps` and `points`; each point has `x`, `y`, `z`, `map` |
| `GET /api/spawn/routes?all=1&map=<name>` | every route for the editor, regardless of facets |
| `POST /api/spawn/route` | saves `{ id, previousId?, map, points }`; `map` is the start facet, each point may carry `map`; clamps x/y per point facet, snaps z with `TileValidator.ResolveSurfaceHeight`, maximum 1000 points, refuses pin 1 on another facet |
| `POST /api/spawn/route/point` | applies one `append`, `move`, `insert` or `delete` to one pin; `map` is the edited pin's facet and `point.map` is optional; returns the full saved point list with effective `map` |
| `POST /api/spawn/route/delete?id=<id>` | deletes an unused route; refuses and names the nodes while any node has its `RouteId` |

`TryEditRoutePoint(route, action, index, point, mapName, out error)` is the
multi-facet editor used by the API. Append and insert store `MapName` only when
it differs from the route start facet; move refuses a point whose stored facet
does not match `mapName`; insert at 0 and delete of pin 0 refuse when the next
pin would leave pin 1 on another facet; append to an empty route refuses a
facet other than start; the 1000-point cap and last-pin rule remain. The older
`TryEditPoint(List<Point3D>, ...)` stays for pure point-list callers and tests.

A save with `previousId` different from `id` renames the route and updates
every node's `RouteId`, calls `InvasionRoute.SetRouteIdForNode` so owned
creatures' attachments carry the new id, then queues `ForceSaveDatabase()`. A
geometry or facet change calls `InvasionRoute.ApplyNode` for each live node
using the route so a marching column takes the new points without a respawn.
`SameRoutePoints` compares X, Y, Z and effective point facet. A route start
facet change is refused while a node on another map still names it.

`SaveNode` validates the node's `routeId`: an unknown or empty route is
refused, and a route whose start facet is another map is refused with both map
names. `MoveNode` also refuses a cross-map move that would leave the node's
route start behind. `CopyNode` copies `RouteId` only when the source route's
start facet matches the copy's map. `JsonSpawnerControlGump` shows a `Route ID`
box, accepts an existing route whose start facet is the node's map, and carries
`RouteId` across its rebuild. The route editor loads all routes with `all=1`,
draws only pins and line segments on the current facet with their original pin
numbers, keeps the selected/active route across a map switch, and suggests only
routes whose start facet is the current map in the node Route ID list. Adding
a pin on another facet switches the map first; dropping a pin appends it on the
current facet.

### Marching

The movement is the engine's, not a second AI. Every `BaseCreature` already
has a waypoint mechanism that the AI walks before it ever wanders home:

- `Mobile.NavPoints` is a `Dictionary<Map, List<Point3D>>`, `CurrentNavPoint`
  is the index being walked to, and `BaseAI.DoActionWander` follows it when the
  creature has no combatant (`CheckNavPoint` skips ahead when the next point is
  within 15 tiles and, for a routed creature, on the same height band).
- A creature with nav points is not **player-range-sensitive**
  (`BaseCreature.PlayerRangeSensitive` is false when `NavPoints` is non-empty),
  so a column keeps moving while no player is near it.
- A fight interrupts the march (`MeleeAI` switches to Combat), and the walk
  resumes when the creature returns to Wander.

`InvasionRoute.Apply(creature, definition)` is called from `SpawnMobile` as
each creature is placed, after its attachment is attached. It:

1. refuses a controlled, dead or off-map creature;
2. resolves the node's named or inline route and refuses when there is none;
3. checks that the route starts on the node's map and finds the leg for the
   creature's current facet, preferring the saved `RouteLeg` when resuming;
4. sets `creature.NavPathfinding = true` — the opt-in that turns on both the
   pathing fallback and stuck handling for this creature only;
5. copies that leg's points into `creature.NavPoints[creature.Map]` as `Point3D`,
   with the waypoint height included;
6. sets `CurrentNavPoint` to the saved leg-local index when one is valid,
   otherwise to the **nearest** waypoint in the leg, comparing X, Y and Z;
7. writes the resolved route id (or null for an inline route) to
   `JsonSpawnerAttachment.RouteId`, writes the chosen leg and index to
   `RouteLeg` and `RouteIndex`, and calls `AIObject.Activate()`.

A routed creature counts a waypoint as reached only when X and Y match and its Z
is within 16 of the waypoint's Z (`BaseAI.SameNavHeight`). `PathFollower` and
`MoveTo` use the same 16-Z band. When the waypoint is on another floor of the
same tile, the creature does not step in a random direction or stop because the
tile's X and Y match: `BaseAI.DoActionWander` hands every step to `MoveTo` with
waypoint range 0, and `MoveTo` keeps one `PathFollower` while a path is active.
The pathfinder follows the goal's X, Y and Z. `MovementPath` no longer returns
early when start and goal share X/Y but differ in Z, and `PathFollower` accepts
a stair or ramp step whose Z changes by less than 16 while it drops the path on
a floor jump. `MovementPath` also treats an active `Teleporter` item that
accepts creatures (`Creatures = true`) and lands on the same map as a hop for a
routed creature: it searches teleporters within 38 tiles of the creature, keeps
ones whose landing is nearer to the goal, and picks the cheapest hop when the
creature has a direct path (the hop must be shorter) or no direct path. The
path ends on the teleporter tile and `PathFollower` waits there for the
teleporter to fire; `OnTeleported` then repaths from the landing, so a route no
longer needs a waypoint on the teleporter tile. A teleporter that refuses
creatures, has a zero or other-map destination, or is a scripted lift is not an
edge. If no path exists to the height, the pathfinder does not step back and forth on the tile; the creature stays put and the 15-second stuck rule gives up
the point. If a living creature blocks the next step, the stuck rule uses a 60-second
crowd patience limit instead, so a dense column does not skip a reachable point; a
pile-up that never clears still gives the point up after 60 seconds. `NavPathfinding` gates the Z checks, the teleporter hop and the
waypoint goal, so a lane walker without the flag keeps the old X/Y direct-step
behaviour, including `CheckNavPoint` using a 2D range check.

`NavPoints` is memory-only — it is not serialized on the mobile — so a restart
would leave every marcher standing where it was saved, and the AI would start
walking it back home. Each owned creature also carries the route id passed
from its spawn node on `JsonSpawnerAttachment.RouteId`; `AttachOwnership` sets
it when the creature is placed and `InvasionRoute.Apply` keeps it aligned with
the resolved named route. The watcher resolves from the attachment's route id
first and falls back to the node's `RouteId` if the attachment id is stale.
`JsonSpawnerAttachment` version 6 stores `RouteId`, `RouteIndex`
(`RouteIndexUnknown = int.MinValue`, `RouteIndexSettled = -1` for a finished
non-patrol route, or the 0-based leg-local waypoint index being walked),
`RouteLeg` (0 for the start-facet leg in old saves, or `RouteLegWrap = -1` after
a multi-facet patrol finishes its last leg), and `RouteProgressSeq`. Version 5
files read `RouteLeg = 0` and `RouteProgressSeq = 0`; old versions still read
as before. `BaseAI` calls `InvasionRoute.SyncProgress` when the current waypoint
changes. With `CurrentNavPoint < 0` it increments `RouteProgressSeq` — this
makes a single-point patrol count a completed lap as progress even though its
local index stays 0 — then advances `RouteLeg` to the next leg, wraps a patrol
to `RouteLegWrap` (or leg 0 for a single-leg patrol), or writes
`RouteIndexSettled` for a finished non-patrol route. The two-second watcher
still reconciles `CurrentNavPoint` into the attachment as a fallback.

When a creature reaches the end of a leg on a multi-facet route, the watcher
holds it in place: it removes `NavPoints` for that facet, clears
`CurrentNavPoint` and `NavPathfinding`, sets `Home = Location` and raises
`RangeHome` to at least 8. `RouteLeg` already points at the next leg with
`RouteIndex = 0`, or at `RouteLegWrap` for a patrol after the last leg. On the
next watch tick the previous leg's facet still matches the creature, while the
attachment's leg map differs, so the watcher recognizes the boundary wait and
keeps counting the creature as pending. No automatic facet transfer is used; a
fixed-destination moongate, teleporter or GM move that puts the creature on the
next leg's facet makes `Apply(creature, definition, resumeSaved: true)` pick up
that leg at index 0. `Moongate.OnMoveOver` now also accepts a non-player creature
when `InvasionRoute.IsRoutedCreature` is true (attached to a live node with a
resolved route; a settled non-patrol creature returns false). `Moongate.DelayCallback`
calls `EndConfirmation` directly for a routed creature, so confirmation prompts
are skipped, and its client-expansion flag checks in `UseGate` apply only to
players. `PublicMoongate` still opens a destination picker for players
only and does not move creatures. A
patrol waits on its last facet in `RouteLegWrap` and restarts at leg 0 when it is
back on the start facet. `RouteProgressSeq` is saved with the attachment, so a
restart still has a stable progress key.

`ActiveSpawnState.ResetRouteOutcome()` clears `ArrivalHandled`,
`FailureHandled`, `FailureFired`, failure progress key/set state and resets
`FailureProgressSinceUtc`. Both `DespawnNode` and the scheduled-window
`EndWindow` call it, so a later force never inherits a hook latch or an old
timeout window. The watcher starts the window when it first samples a live
force (`FailureProgressSinceUtc = now` when `FailureProgressSet` becomes true),
not when the state was constructed. The progress token includes creature
serial, leg, leg-local index, `RouteProgressSeq` and map id.
`JsonSpawnerEngine.Initialize` calls
`InvasionRoute.ApplyAll()` after `ReconcileWorld()` has rebuilt ownership, and
`Reload()` calls it again after the file is re-read. `ApplyAll` passes
`resumeSaved: true`, resumes the saved waypoint index instead of restarting
from the nearest point, and leaves a settled non-patrol creature holding its
ground instead of sending it back out. Legacy versions 1 and 2 have
`RouteIndexUnknown` and/or no `RouteId` and fall back to the nearest waypoint.

`TransferOwnership` carries the attachment's `RouteId`, `RouteIndex`,
`RouteLeg` and `RouteProgressSeq` to the mutated creature;
`AttachBonusOwnership` copies `RouteId` and starts with an unknown index.
Patrol restarts
and route edits use `InvasionRoute.ApplyNode(id)` with `resumeSaved: false`,
which re-applies to every live creature of one node and puts it at the nearest
new point.

### Pathfinding (opt-in)

Nav-point walking alone is breadcrumb following. The AI had a fallback for a
blocked step, but it only skipped to the next waypoint (`CheckNavPoint`) — it
never went around the wall.

`BaseAI.DoActionWander` now does more, but only for a creature whose
`BaseCreature.NavPathfinding` is set:

1. every step goes to `MoveTo` (range 0, so the creature reaches the waypoint's
   exact tile), which walks straight when the way is clear and keeps one
   `PathFollower` (`MovementPath` + `FastAStarAlgorithm`, repathing every two
   seconds or when the goal moves) while a path is active; only if that fails is
   the next waypoint taken (`CheckNavPoint`);
2. the goal is held as one boxed reference per waypoint, because `MoveTo` only
   reuses its `PathFollower` when the goal is the same object — a fresh
   `Point3D` each tick would run A* from scratch every time. The cached goal is
   refreshed when the index or the waypoint's X, Y or Z changes, so a route
   edit that moves the current point takes effect. When a `PathFollower` is
   active and its goal differs from the refreshed waypoint, `MoveTo` replaces
   the follower with one for the new goal at the same index instead of
   dropping the path for a direct step;
3. the goal keeps the waypoint's Z, not the creature's current Z. FastAStar has
   height planes and `Movement.CheckMovement` validates each step, so the
   pathfinder can use stairs and ramps to reach a different height. `MoveTo`
   does not take the direct step when the goal shares the creature's tile but is
   on another floor, `MovementPath` does not return early for that case, and
   `PathFollower` advances across a stair Z change instead of dropping the path.
   If the path cannot be found, `PathFollower` also refuses the direct step on
   the same tile, so the creature stands still and `AbandonNavPoint` gives the
   point up after 15 seconds instead of pacing between two tiles;
4. `MovementPath` may route through an accessible creature teleporter. The hop
   is a separate leg because A* is local: the path ends on the teleporter tile,
   `PathFollower.WaitingForTeleport` stops the AI from skipping the waypoint
   while the teleporter delay runs, and `OnTeleported` clears the path so the
   next tick repaths from the landing. A teleporter is used only when the
   creature is routed (`BaseCreature.NavPathfinding`), the teleporter is active
   and accepts creatures, the destination is non-zero and on the same map, and
   the creature is not holding an item, carrying a trade order, a criminal when
   the teleporter checks criminals, or in combat when it checks combat.

Nothing else changes. A creature with the flag off behaves exactly as before:
direct step, skip on block. That is deliberate — the ships' nav points and the
Myrmidex battle spawner's lanes were tuned against the old movement, and the
fallback is an invasion feature, not a global change. `InvasionRoute.Apply` is
the only code that sets the flag, and it clears it again when a column settles.

### Stuck waypoints

A waypoint inside a sealed room, behind a locked door or on the far side of a
cliff cannot be reached by any amount of pathing. Left alone the creature would
push against the wall for the rest of the event and the column would lose it.

For an opted-in creature, `BaseAI.AbandonNavPoint` uses the creature's own tile
and height as the progress signal: if its X, Y and Z have not changed for
`NavStuckMs` (15 seconds) while wandering, the current waypoint is abandoned and
`CurrentNavPoint` advances — or becomes `-1` at the end of the route, which the
watcher reads as "this creature is done". The timer resets on any movement, on
a fight (a gap much longer than the check is not being stuck) and whenever a
point is abandoned: only a creature that genuinely cannot change tile for
fifteen seconds loses the point, and one that eventually moves keeps it.

The skip is reported on the shard console and in the event activity log.
`AbandonNavPoint` calls `InvasionRoute.ReportAbandoned`, which reads the node
id and template name from the creature's `JsonSpawnerAttachment` (falling back
to `unknown node` and the class name), prints one line on the console, and adds
the same detail to `EventEngine.LogActivity` under the node id as a failed
entry:

```
[Invasion] britain-orc-invasion: Orc abandoned waypoint 2 at 1450,1700 on Trammel after 15s without changing tile.
```

The event editor's **Recent activity** list shows
`Orc abandoned waypoint 2 at 1450,1700 on Trammel after 15s without changing tile.`
beside the node id. `LogActivity` adds only the ring entry, so the console does
not print the line twice. The waypoint number is 1-based, and the timeout is
`NavStuckMs / 1000`. The existing `DebugSay` line remains. A whole column stuck
on the same point writes one entry per creature.

### Arrival and patrol

When the AI reaches the end of `NavPoints` it sets `CurrentNavPoint = -1` and
falls through to its ordinary wander, whose anchor is `Home` — the spawn point.
Left alone, the column would turn around and walk back to the camp.

`InvasionRoute` watches for exactly that state, on a two-second timer over the
routed nodes that have live creatures:

- a multi-facet leg end holds the creature on the previous facet until it
  reaches the next leg's facet, as described under Marching; the creature stays
  pending for arrival and failure while it waits;
- `RoutePatrol` true at the end of the last leg → a multi-facet patrol enters
  `RouteLegWrap` and holds on the last facet until back on the start facet; a
  single-facet patrol sets `CurrentNavPoint = 0` and `RouteIndex = 0`, and a
  single-point patrol increments `RouteProgressSeq` when a lap completes, so
  the column walks the route again without looking stalled. (The AI walks a list
  forward only, so patrol is "walk the list from the start", not a reversed
  copy.)
- otherwise → a non-patrol column at the end of its last leg removes its nav
  points, clears `NavPathfinding`, marks `RouteIndex = RouteIndexSettled`,
  raises `RangeHome` to at least 8, and moves `Home` to **where the creature
  stopped**. Its own tile, not the last waypoint: a creature that reached the
  end is already there, and one that had a waypoint abandoned holds the ground
  it took instead of turning around towards a point it cannot reach. Arrival
  still requires every living creature to be settled, so a column waiting at a
  facet boundary does not start the arrival event.

A settled column is a normal spawn again: it defends the ground it holds and
is counted, killed and despawned like anything else the node owns.

#### Arrival event

When `ArrivalEvent` is set, the same watcher starts that event document once,
after every living creature the node owns has settled on a non-patrol route
and at least one living creature is settled. A dead creature is ignored, and
a creature that abandoned an unreachable waypoint counts as settled where it
stopped, so one stuck point cannot hold the event for ever.

The one-shot state is held in two places:

- `ActiveSpawnState.ArrivalHandled` stops the two-second watcher from starting
  the event again for this force.
- `JsonSpawnerAttachment.ArrivalEventFired` is written to every live owned
  creature when the event is started or attempted. A shard restart reads that
  marker and does not fire the same arrival again for a persisted column;
  creatures spawned while the node is already handled also carry it, and the
  watcher copies the marker to every live creature when it reads it on load.

`DespawnNode` clears `ArrivalHandled`; `RespawnNode` calls `DespawnNode`, so
`[Invasion start`, a web **Save** and an event `spawn` step reset the latch for
the next force. A patrol route never fires the event. If the event document
is missing or invalid at runtime, the watcher still latches and logs one line:

```
[Invasion] britain-orc-invasion: arrival event 'britain-finale' did not start: ...
```

A successful start logs:

```
[Invasion] britain-orc-invasion: arrival event 'britain-finale' started.
```

If the event is already running, the arrival leaves that run alone and logs one
line:

```
[Invasion] britain-orc-invasion: arrival event 'britain-finale' did not start: it is already running.
```

The event is started with `EventEngine.TryStartFromHook`, so it passes the same
validation gate as a manual start and the event log says `started by invasion
'<node>' arrival`.

#### Failure event and timeout

When `FailureEvent` is set on a routed node, the same watcher and
`ReportAbandoned` start that event document once when the force fails. A node
with no `FailureEvent` keeps the old behavior.

A failure starts in either of these cases:

- Any living owned creature abandons a waypoint. `ReportAbandoned` looks up its
  `JsonSpawnerAttachment.SpawnerId` and calls `TryFailNode` with the reason
  `waypoint <n> abandoned`, after the usual abandoned-waypoint console and
  activity lines.
- The living route positions make no waypoint progress for `FailureTimeout`.
  The watcher builds a `progressKey` from each living creature's attachment
  `RouteIndex` (updated from `CurrentNavPoint`, or `RouteIndexSettled` when a
  non-patrol column settles). A change in that key resets
  `ActiveSpawnState.FailureProgressSinceUtc`; no change for the timeout calls
  `TryFailNode` with `no route progress for <n>s`. This covers a patrol route,
  which never settles, and a non-patrol force stalled without an abandonment.

A non-patrol force that settles before the timeout is a success: the watcher
sets `FailureHandled` and `ArrivalHandled` and starts no failure event. Arrival
success sets `FailureHandled`, and a failure sets both `FailureHandled` and
`FailureFired` plus `ArrivalHandled`, so the arrival and failure events cannot
both start for one force. `FailureFired` is separate from `FailureHandled` so a
new creature spawned after a failure carries the failure marker, while one
spawned after a successful arrival carries only the arrival marker.

The one-shot state is held in the same two places as arrival:

- `ActiveSpawnState.FailureHandled`, `FailureFired`, `FailureProgressKey`,
  `FailureProgressSet` and `FailureProgressSinceUtc` stop the watcher for this
  force. `ResetRouteOutcome()` clears them, and both `DespawnNode` and scheduled
  `EndWindow` call it, so `[Invasion start`, a web **Save**, an event `spawn`
  step and a closed schedule window reset the latch and the timer.
- `JsonSpawnerAttachment.FailureEventFired` (attachment version 6) is written
  to every live owned creature when the failure starts or is attempted. A shard
  restart reads that marker, sets `FailureFired`, `FailureHandled` and
  `ArrivalHandled`, and does not start the same failure or a later arrival
  again. `AttachOwnership`, `TransferOwnership` and `AttachBonusOwnership` carry
  the arrival and failure markers.

`TriggerFailure` uses `EventEngine.TryStartFromHook` with source
`invasion '<node>' failure` and logs the reason on a successful start:

```
[Invasion] britain-orc-invasion: failure event 'britain-failed' started (waypoint 2 abandoned).
```

It logs `did not start` when the event is invalid or already running, and still
latches so the watcher does not retry it. The timeout counts seconds without
waypoint progress, not total time since the force started, so a long single leg
can trigger it while creatures are still walking; the author raises the timeout
or adds a waypoint.

### In-game management

`[Invasion` (GameMaster):

| Command | Does |
| --- | --- |
| `[Invasion list` | every invasion node with map, location, live count, waypoints, patrol |
| `[Invasion show <id>` | the same for one node, plus its arrival event, failure event, failure timeout and every waypoint of the resolved route (named or inline; multi-facet points show their facet) |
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
spawn control matrix: status (including the arrival and failure events), up to
six waypoints, Start, Stop, Add waypoint, Undo waypoint, March to…, Patrol, Spawn
editor and Refresh. Every button is an
`InvasionCommands` call, so the gump and the command cannot drift, and the gump
reopens itself after an action so the route list stays current.

`InvasionCommands.Save` is `UpdateSpawnDefinition` + `ForceSaveDatabase`, the
same pair every other in-game node edit uses. A node with a named route opens
the ordinary control matrix, which has the `Route ID` box; the invasion panel
still edits only inline routes.

### Web route editor

The spawn manager's **Route Pins** toggle turns on route authoring on the
current map:

- all routes on the map draw as coloured numbered pins joined by a polyline of
  the same colour; route pins keep a constant size while lines pan and zoom with
  the map;
- each route with at least one pin also shows its id as a label beside pin 1,
  in the route colour with a dark outline, so two routes with the same hash
  colour stay distinguishable;
- dropping a pin appends the next number to the active route and posts one
  `append` point change to `POST /api/spawn/route/point` on a serialized client
  queue, so quick clicks cannot overwrite each other;
- a route pin can be dragged to move its point, using the same surface-height
  check as a node pin; the drag posts one `move` point change for that pin; it
  can also be double-clicked (or double-tapped) to choose that route for
  continuation;
- clicking a route pin selects that pin and highlights it; `state.selectedPointIndex`
  tracks the selected point, and the Route panel shows its number; **Delete Pin**
  removes the selected point, refuses when only one point remains, increments
  `route.rev`, redraws and posts one `delete` point change through the same
  serialized queue; the server applies that one point change, saves the route
  and calls `ApplyNode` for live nodes that use it;
- **Undo Delete Pin** restores the most recently deleted pin at its old index
  and posts one `insert` point change through the same queue. It is one level: another delete
  replaces it, while a route reload, map change or route delete clears it; a
  rename keeps it by updating the stored route id; the button is disabled when
  there is nothing to restore;
- **New Route** in the Route panel starts a new route with an id like
  `route-trammel-1` at any time; switching **Route Pins** off and on also starts
  a new route; a new route is only kept after its first pin or an explicit Save
  Route; toggling off after a double-click clears the continuation and the next
  toggle starts a new route;
- a route pin selected while Route Pins is off opens the Route panel, where the
  id can be renamed (nodes pointing at the old id are updated with it) or the
  route deleted when no node uses it;
- the node editor's **Route ID** field assigns a route from the current map,
  with a datalist of the map's routes; the server validates that the route exists,
  has points and matches the node's map;
- the node editor's **Arrival Event** field names an optional event document to
  start when the force settles; the server validates that the id exists in
  `Encyclopedia/events/` and records it as a required event reference.

A selected route panel also shows the map, point count and selected pin number.
Deleting a pin saves the route through the same queue as drag and drop; the
server applies the new geometry to live nodes. Checked 2026-12-18 in Edge against
the live shard: **New Route** created a second route while the first stayed;
**Delete Pin** removed a selected point and saved; **Delete Pin** refused the
last point; temporary routes were deleted afterwards. The same checks were
repeated after the route editor cleanup on 2026-12-18 in Edge against the live
shard: **Route Pins** opened the Route panel and started a draft route,
**New Route** made `route-trammel-2` while `route-trammel-1` stayed, **Delete
Pin** removed pin 2 of `route-trammel-2` and saved the route, the last-pin
refusal held, and toggling **Route Pins** off showed the route-editing-off
message. The temporary routes were deleted and `Trammel12` was left with its 12
points.

### Events

The Event Engine gained one small entry point for non-event systems:
`EventEngine.TryStartFromHook(source, id, out error)`. It runs the same
validation gate as `TryStart` and writes the hook source to the event log. A
node's `ArrivalEvent` uses it when the watcher sees the column settle.

An event step `{ "kind": "spawn", "node": "britain-orc-invasion" }` calls
`JsonSpawnerEngine.RespawnNode`, which now spawns routed creatures; `clear` and
`[Events stop` despawn them through the same ownership table. Put the route and
optional arrival event in the node, the timing in the event.

## Decisions and rejected alternatives

- **An invasion is a spawn node, not a new spawner class.** Ownership, death
  accounting, despawn, the web editor, the proxy item, and the event system's
  `spawn`/`clear` steps are all keyed by node id. A separate class would have
  had to reimplement every one of them, and the event system would have grown a
  second kind of thing to name.
- **Routes live in their own store, referenced by `RouteId` on the node.**
  Storing points beside every node would duplicate shared routes and make a
  dragged pin a write across every node using it. `Spawns/all_spawns.json` stays
  a bare array and existing inline routes remain valid; a node picks the named
  route when present, otherwise its inline one. Rejected: putting a route id on
  mobile definitions or C# mobile attributes, because a route belongs to the
  spawn node that hands it out, not to the creature type.
- **Validity is checked where the routes meet nodes.** `SaveNode`, `MoveNode`,
  route rename and route delete all reject a mismatch instead of silently
  leaving a node pointed at another map's route. An unused route can be deleted;
  a used one is protected until the nodes are cleared.
- **Route progress is stored on the spawner attachment.** `JsonSpawnerAttachment`
  already names the node and template and is saved with the mobile, so version 3
  adds the passed route id, the 0-based waypoint index and a settled sentinel.
  The node owns the route id; each creature receives a copy through the
  attachment, so the route it follows is visible on the creature itself and
  does not depend on re-reading the node at every watch tick. `SyncProgress`
  writes each waypoint change at once, so a save between watcher ticks keeps the
  new index. Rejected:
  serializing `NavPoints` on the mobile, which would change the core mobile save
  format and all nav-point users, and re-deriving only the nearest point, which
  restarted the current leg on every restart.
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
- **Waypoints keep their height, but only routed creatures read it.**
  `BaseCreature.NavPoints` now stores `Point3D`, so a waypoint on the upper floor
  of the same tile is not treated as reached from below, and `PathFollower` gets
  the waypoint's Z as its goal. The Z checks and that goal are behind
  `NavPathfinding`, so the Myrmidex lanes and other lane walkers keep the old
  X/Y behaviour.
- **Report an abandoned waypoint on the console and in the activity log, not
  only in `DebugSay`.** A silent skip gave an event operator no signal that a
  route was broken. The line names the node from the attachment, so an author
  can fix the route while the event is still running. The activity entry uses
  the node id because the attachment does not know which event started the
  node; several events or a manual command can activate the same node.
  Rejected alternatives: keeping the overhead message alone, because it needs
  debug AI on for every creature and is easy to miss; adding an event id to the
  attachment, which goes stale when another event starts the node.
- **Stuck separates a crowd wait from a broken route.** `MoveTo` reports
  failure for a normal step too (it means "not arrived"), so the failure return
  value cannot tell a wall from progress. The creature's own position remains
  the progress signal: no tile change while wandering means the point is
  stuck. To tell patience from failure, `BaseAI` reads the next step from
  `PathFollower.NextPoint` or from the direction to the waypoint and checks
  that tile for a living mobile with `HasBlockingMobile`. A living mobile on
  the next step gets a 60-second limit; any other block keeps 15 seconds. Both
  cases still abandon eventually, and the report gives the elapsed seconds.
  Rejected: raising every timeout, which would delay a broken route, and
  waiting forever in a crowd, which would hold a non-patrol arrival open.
- **Start at the nearest waypoint for a new creature; resume the saved index on
  load.** Nearest is right for the first application (the spawn point is at or
  near waypoint 1) and for a route edit; the saved attachment index is right for
  a restart mid-march. Rejected: using nearest only, which turned a saved column
  back to the start of its current leg.
- **A watcher over routed nodes, not one timer per creature.** Arrival needs
  a decision after the AI has finished a route, and only routed nodes with
  live creatures are visited. One node-wide pass every two seconds is cheap and
  still reconciles progress as a fallback; `BaseAI` writes the index at each
  waypoint change.
- **A route label shows the route id beside pin 1.** Hash colours collide when
  there are more routes than palette entries, and the id is the name nodes
  already store. Drawing the label in the same SVG pass as the lines keeps it
  attached through pan, zoom and edits without another overlay layer. Rejected:
  a separate editable display name, which nodes would not reference and which
  would need its own field in `Spawns/routes.json`.
- **March replaces the route; point appends.** Appending is authoring, and
  replacing is an order — redirecting a marching force to a new destination
  should not make it walk back through the old waypoints first.
- **Pin delete undo is one level and lives in the browser.** The server keeps no
  point history; undo sends one `insert` point change at the old index. A
  reload clears the undo, and another delete replaces it.
- **A pin edit posts one point change, not the whole route.** Dropping,
  dragging, deleting and restoring a pin post `{ id, map, action, index, point? }`
  to `POST /api/spawn/route/point` with `action` `append`, `move`, `insert` or
  `delete`. `map` is the edited point's facet; the server loads the stored
  route, applies one change with `SpawnRouteStore.TryEditRoutePoint`, clamps and
  snaps the one point on that facet, saves `Spawns/routes.json` and redirects
  live nodes only when geometry or facets changed. The full
  `POST /api/spawn/route` remains for **Save Route** and rename. Rejected:
  posting every point on each drag, because the body grows with route length
  and a stale browser copy can overwrite unrelated points.
- **Migration preserves route data instead of refusing.** Live `[MigrateSpawns`
  and `[BuildWorld` pass loaded definitions to `XmlToNativeJsonConverter`,
  which copies `Kind`, `Route`, `RoutePatrol`, `RouteId`, `ArrivalEvent`,
  `FailureEvent` and `FailureTimeout` onto matching nodes on the same map and
  keeps loaded route, invasion or hook nodes that XML does not name. A map
  change skips the old route and prints a notice. A scratch `[MigrateSpawns
  <folder> <file>` stays XML-only. Rejected: keeping the refusal, which blocked
  live migrations once any invasion node existed.
- **Default route fields are omitted from JSON.** `SpawnDefinition.Kind` stays
  "standard" and `Route` stays a non-null list for code, but the JSON shim
  properties `SerializedKind` and `SerializedRoute` write them only when they
  differ from "standard" and empty; `RoutePatrol` uses `WhenWritingDefault`. A
  normal node save no longer adds `Kind`, `Route` and `RoutePatrol`, while an
  invasion node writes only the fields it uses.
- **Arrival is an optional event hook, not an inline message.** The Event Engine
  already authors announcements, rewards and finales, so starting a document
  reuses its validation and log instead of inventing a second message format.
  A node without `ArrivalEvent` behaves exactly as before.
- **Failure is a second optional event hook with its own one-shot latch.**
  `FailureEvent` reuses the same event documents, validation, content reference
  and hook start path as `ArrivalEvent`; a node without it behaves as before.
  `FailureTimeout` is omitted when zero and defaults to five minutes. Arrival
  success suppresses failure, and failure suppresses a later arrival, so a
  force cannot start both. Rejected: an inline failure announcement, which
  would duplicate the Event Engine, and one shared marker, which would make
  arrival and failure indistinguishable after a restart.
- **A failure fires on the first abandoned waypoint and on no progress.** An
  abandoned point is proof that the route is broken, so `ReportAbandoned`
  starts the failure event at once. The watcher also starts it when the live
  route positions make no waypoint progress for `FailureTimeout`; that covers a
  patrol route, which never settles, and a non-patrol force that stalls without
  abandoning a point. A non-patrol force that settles before the timeout is a
  success and clears the failure latch. Rejected: firing only when a non-patrol
  column settles, because a stalled patrol has no settlement and a broken route
  could otherwise look like success.
- **The timeout counts time without waypoint progress, not total runtime.** The
  watcher compares a progress key built from the live route indexes and resets
  the window when it changes. A long single leg can therefore hit the timeout
  while the creatures are still walking; the author raises `FailureTimeout` or
  adds a waypoint. This was chosen over a total clock so a long valid patrol is
  not failed just by running. Rejected: measuring from `[Invasion start` only,
  which would fail long patrols and would not notice a patrol that stopped
  moving early.
- **One route can span facets by splitting into contiguous legs.** A named
  route's `MapName` is its start facet and pin 1 must stay on it; later points
  may set `MapName`. `RoutePlan` groups consecutive same-facet points into
  `RouteLegPlan` legs, so the creature walks one leg per facet and the existing
  `NavPoints` pathing stays facet-local. Omitting a point `MapName` when it
  matches the start facet keeps old single-facet `Spawns/routes.json` files
  unchanged. Rejected: a separate route id per facet, which would multiply
  node data and make one invasion harder to author and resume.
- **Facet handoff is a hold, not an automatic teleporter search.**
  `Teleporter.CanUseForCreaturePath` rejects other-map destinations, and
  `MovementPath` provides no cross-facet route edge. A creature that finishes a
  leg waits on its facet with `RouteLeg` pointing at the next leg until a
  fixed-destination moongate, teleporter or GM move puts it on that facet, then
  `Apply(..., resumeSaved: true)` takes over. A routed creature can trigger a
  `Moongate`; `PublicMoongate` destination pickers remain player-only. The wait
  counts as pending for arrival and failure, but the failure timeout still runs
  if the wait exceeds `FailureTimeout`; authors add
  enough timeout for the handoff. Rejected: silently teleporting a creature
  across facets, because it would bypass doors, gates, moongates and event
  scripts that authors expect to carry the force.
- **A single-point patrol counts a lap as progress.** `RouteProgressSeq` on the
  attachment increments whenever `CurrentNavPoint < 0` ends a leg or lap. The
  failure watcher includes it in its progress key, so a one-point patrol does
  not reset its index to 0 and look permanently stalled. Rejected: excluding
  one-point patrols from the failure timeout, which would hide a genuinely stuck
  patrol.
- **Route outcome resets in one place.** `ActiveSpawnState.ResetRouteOutcome()`
  clears both hook latches and the failure window on both `DespawnNode` and
  scheduled `EndWindow`. The watcher starts the failure window on its first
  live sample, and the progress token includes leg, index, `RouteProgressSeq`
  and map. Rejected: clearing fields ad hoc in one caller, which let a closed
  schedule window keep old latches or an old timeout timestamp.
- **The proxy opens the invasion panel for an inline invasion.** The route is
  what an operator needs at the node during an event; the full spawn matrix is
  one button away. A node using a named route opens the matrix directly, where
  the `Route ID` box lives.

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

- **Route-loss guard, 2026-12-17 (replaced 2026-12-19 by route preservation).**
  Built with the shard stopped: 0 errors, 0 warnings; the then-current
  `GapFixTests.RouteGuardFindsAnInvasionNodeAndFormatsItsWarning` passed. Not run
  end-to-end in game because no live route node exists.
- **Abandoned-waypoint line, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`, and the
  full `Server.Tests` run passed 155 of 155. On a temporary world copy (ports
  2594/5000, HTTPS off, auto-save and agent off, no `Accounts` copied, a
  disposable owner account), a node `p1-9-stuck-probe` used template
  `GargoyleGuardian` (frozen and unable to walk) with one waypoint at
  `5734,561` on Trammel. After 15 seconds the console printed exactly:
  `[Invasion] p1-9-stuck-probe: GargoyleGuardian abandoned waypoint 1 at 5734,561 on Trammel after 15s without changing tile.`
  The temporary copy was then stopped and deleted, and the live shard was
  restarted. `GapFixTests.AbandonedWaypointMessageNamesNodeAndPoint` covers the
  message text only; the attachment lookup is covered by the temporary run.
- **Named routes and route progress, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`, and the
  full `Server.Tests` run passed 158 of 158. New tests cover named-route
  resolution (`NamedRouteResolves`), `RouteId`
  being omitted when unset (`RouteIdIsWrittenOnlyWhenSet`) and attachment
  version 3 round-tripping `RouteId` and `RouteIndex`
  (`SpawnerAttachmentRouteIndexSurvivesSerialize`). On a temporary world copy
  the web API created `gap-route-1` on Trammel (three points snapped to z
  -15/-15/19), wrote `Spawns/routes.json`, assigned it to a new node, renamed
  it to `gap-route-renamed` (node `routeId` followed), refused to delete it
  while used, refused a Felucca node save against the Trammel route, then
  cleared the node, deleted the route and wrote `[]`. A node with one `Orc`
  entry and that route survived a save and restart; the new shard logged
  `[SpawnRoute] Loaded 1 route(s).` and
  `[Invasion] 1 creature(s) resumed their route.` The temporary copy was
  stopped and deleted. That temporary check was repeated after the passed route
  id moved to attachment version 3: build 0 warnings / 0 errors, 158 tests
  passed, and the restarted temporary shard again logged
  `[SpawnRoute] Loaded 1 route(s).` and
  `[Invasion] 1 creature(s) resumed their route.`   The web page script itself was
  not driven in a browser; the endpoints it calls were exercised directly.
- **Arrival event hook, 2026-12-19.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`, and the
  focused `GapFixTests` plus `EventCompositionTests` run passed 22 of 22. The
  tests cover `ArrivalEvent` being omitted when unset, its required
  `event:<id>` content reference, attachment version 4 round-tripping
  `ArrivalEventFired`, and `EventEngine.TryStartFromHook` logging the hook
  source. On a temporary world copy (ports 2594/5000, HTTPS off, auto-save and
  agent off, no accounts copied) node `gap-arrival-node` used one `Orc`, node
  point `3500,2574` and one waypoint at `3505,2574` on Trammel, with
  `ArrivalEvent: gap-arrival-event`. The console printed exactly:
  `[Events] gap-arrival-event: started by invasion 'gap-arrival-node' arrival`
  and `[Invasion] gap-arrival-node: arrival event 'gap-arrival-event' started.`
  The count stayed at one after six more seconds. `shutdown.request` saved the
  copy, and the restarted copy resumed `gap-arrival-event` from its saved state
  with no second `started by invasion` line after startup and twelve seconds.
  The temporary copy was stopped and deleted, and the live shard was restarted.
  The web node editor's **Arrival Event** box and the web `SaveNode` validation
  were not driven in a browser; both inline script blocks of
  `spawn-manager.html` passed a Bun parse, and the API round-trip was not run.
- **Arrival hook review, 2026-12-19.** Removed the redundant `routedLive`
  counter, copied the persisted marker to every live creature when the watcher
  reads it after a load, and skipped starting an arrival event that is already
  running. Built with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `GapFixTests` plus
  `EventCompositionTests` run passed 22 of 22. The marker-sync edge and the
  already-running skip were checked by code review and build, not by another
  temporary-world run; the main one-shot and restart path was observed in the
  run above.
- **3D waypoints, 2026-12-19.** `BaseCreature.NavPoints` now stores `Point3D`
  with the waypoint height. A routed creature needs X, Y and a Z within 16 to
  count a waypoint as reached, `CheckNavPoint` needs the same height band, the
  `MoveTo` goal uses the waypoint's Z, the stuck timer also notices a Z change,
  and `NearestIndex` compares X, Y and Z. `BattleSpawner` converts its 2D lanes
  to `Point3D` with Z 0 and keeps `NavPathfinding` off; `CheckNavPoint` uses the
  2D range check for that flag-off path. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`, and the
  focused `GapFixTests` run passed 15 of 15, including
  `NavPointHeightDecidesReachedAndSkip` and `NearestRouteWaypointUsesHeight`.
  Runtime check on a temporary world copy (ports 2594/5000, HTTPS off,
  auto-save and agent off, no `Accounts` copied, disposable owner account): on
  Trammel, node `nav-stairs-check` spawned one `Orc` at `(1300,1560,30)` with
  its only waypoint at `(1300,1560,52)` on the same tile one floor above, with
  the real stairs at `1306..1309,1560`. The logged positions climbed
  `(1306,1560,34)`, `(1307,1560,39)`, `(1308,1560,44)`, `(1309,1561,49)`,
  then `(1309,1562,52)` and `(1305,1563,52)`; 25 seconds later the Orc was at
  `(1300,1560,52)` with `CurrentNavPoint=-1` and `NavPathfinding=False`, and no
  abandonment line. A second node, `nav-unreachable-check`, with one waypoint
  at `(1300,1560,90)` stayed put and after 15 seconds printed
  `[Invasion] nav-unreachable-check: Orc abandoned waypoint 1 at 1300,1560 on Trammel after 15s without changing tile.`
  The Myrmidex lanes were then spawned through `BattleSpawner.SpawnWave`
  (`Allegiance.Myrmidex`) on TerMur: 15 `MyrmidexDrone` creatures spawned with
  `NavPathfinding=False` and Z 0 waypoints. All 15 changed position over 12
  seconds, several advanced `CurrentNavPoint` (for example serial `0x5F3` went
  from `(975,1856,0)` at index 2 to `(979,1848,0)` at index 3), and Z stayed
  0. The first draft of the 3D path was found broken in this run and fixed: the
  `MoveTo` reach check treated the same tile on another floor as reached,
  `MovementPath` returned early when start and goal shared X/Y, `PathFollower`
  dropped its path on every stair Z change, and direct steps could pace
  between two tiles; the fixes are in `BaseAI.cs`, `MovementPath.cs` and
  `PathFollower.cs`. The temporary script and copy were removed, the live
  shard was restarted, and the focused `GapFixTests` were re-run after the
  final build. **Not tested:** a ladder teleporter was not needed because the
  real stairs route passed; a teleporter walk was not repeated in this run.
- **3D pathing review and regression tests, 2026-12-19.** Fresh review moved the
  shared 16-Z floor rule into `PathFollower.FloorZRange` with internal helpers
  used by the runtime path: `PathFollower.Reached` (reused by `BaseAI.MoveTo`),
  `PathFollower.IsSameTileOtherFloor`, `PathFollower.KeepsPathAcrossZ`,
  `MovementPath.IsSameSpot` and `BaseAI.CanSkipNavPoint`. The review also fixed
  a stale cached waypoint goal when a route edit changes the point at the same
  index (`BaseAI.NavGoalNeedsRefresh`). Added `Server.Tests/PathingTests.cs`
  with five focused regression tests for stair Z steps (15 keeps the path, 16
  drops it), same-tile other-floor reach checks, `MovementPath` same-spot
  detection, legacy lane skip range with Z ignored, and cached goal refresh.
  Built with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`. The focused `PathingTests` plus `GapFixTests` run
  passed 20 of 20 (5 new, 15 existing). These tests are unit checks of the
  shared helpers; no runtime world test was repeated after the helper refactor.
- **Cached waypoint goal refresh, 2026-12-19.** A temporary world copy on
  TerMur (ports 2594/5000, HTTPS off, auto-save/backups/agent/Discord off, no
  `Accounts` copied, disposable owner account) spawned one Orc at
  `(986,1860,0)` with a single inline waypoint at index 0, `(996,1860,0)`.
  Logs showed the Orc walked east to `(988,1860,0)` with
  `CurrentNavPoint=0`, cached goal `(996,1860,0)`. The probe then changed
  `Route[0]` to `(976,1860,0)` and called `InvasionRoute.ApplyNode`, the same
  route-edit path the commands use. `ApplyNode` returned `updated=1`, reset
  `CurrentNavPoint=0`, and kept the old cached goal for one AI tick. At
  t=3.1s the log showed `GOAL_UPDATED pos=987,1860,0 cp=0 goal=976,1860,0`;
  the Orc walked west through `(986,1860,0)` and at t=19.2s reached
  `(976,1860,0)` with no arrival at the old point. The probe printed
  `RESULT PASS goalUpdated=True goalIndex=0 reachedNew=True finalPos=976,1860,0`
  and `finalCp=-1 elapsed=20.7`. The walk was direct, so `pathGoal` stayed
  `none`; this run verified the cached nav goal and direction change at the
  same index, not an active `PathFollower` goal. The temporary probe and world
  copy were removed, the clean build printed `0 Warning(s), 0 Error(s)`, the
  focused `PathingTests` plus `GapFixTests` run passed 20 of 20, and the live
  shard was restarted.
- **Active PathFollower goal replacement, 2026-12-19.** A temporary world copy
  on TerMur used five `Blocker` items around the spawn tile at `(986,1860,0)`
  to force a real path, with one Orc, waypoint index 0 at `(992,1860,0)`, and
  the route point moved to `(994,1860,0)` by `InvasionRoute.ApplyNode`.
  The first run found a gap: at t=0.1s the Orc at `(985,1859,0)` had an active
  `PathFollower` with goal `(992,1860,0)`, and after `ApplyNode` returned
  `updated=1` with `CurrentNavPoint=0`, the next tick dropped the path
  (`pathGoal=none`) and took direct steps; `MoveTo` only reused a path when
  the goal reference matched. `BaseAI.MoveTo` was fixed to replace an active
  `PathFollower` whose goal differs from the new waypoint goal. The rerun
  logged `BEFORE_EDIT pos=985,1859,0 cp=0 goal=992,1860,0
  pathGoal=992,1860,0`, then `EDIT updated=1 route0=(994,1860,0) cp=0`, then
  `PATH_REPLACED t=1.5 pos=986,1858,0 cp=0 goal=994,1860,0
  pathGoal=994,1860,0`. The Orc followed the new path through `(987,1858,0)`,
  `(990,1860,0)` and `(992,1860,0)`, reached `(994,1860,0)` at t=13.3s, and
  printed `RESULT PASS oldPathGoal=992,1860,0 newPathGoal=994,1860,0
  pathReplaced=True pathIndex=0 reachedNew=True finalPos=994,1860,0
  finalCp=-1 elapsed=14.8`. The temporary probe and world copy were removed;
  this run verified the active path goal replacement at the same index.
- **MoveTo path-goal review, 2026-12-19.** Fresh review found that the replacement
  check compared references, so a caller that passes a fresh `Point3D` every
  tick (`BaseFamiliar`, `TalismanSummons`) would replace an active `PathFollower`
  every tick even when the coordinate did not change. `PathFollower.SameGoal`
  now treats a same-coordinate `Point3D` as the same goal, while a different
  point or a different mobile still replaces the follower. Added
  `PathingTests.SameGoalKeepsActivePathForFreshPoint`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`,
  and the focused `PathingTests` plus `GapFixTests` run passed 21 of 21. The
  fresh-`Point3D` caller path was unit-checked only, not repeated in a temporary
  world.
- **Undo Delete Pin, 2026-12-19.** Added the **Undo Delete Pin** button to the
  web route panel. It restores the last removed pin at its old index and saves
  through the same serialized route queue, so a delete followed immediately by
  undo leaves the route with the pin back. Renaming the route updates the
  stored undo route id; reloading routes, changing map, deleting the route or
  deleting another pin clears it. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`; both
  inline script blocks of `spawn-manager.html` passed a Bun parse; focused
  `PathingTests` plus `GapFixTests` run passed 21 of 21. **Not verified:** the
  button was not clicked in a browser against a running shard.
- **Default route fields omitted, 2026-12-19.** `SpawnDefinition` now writes
  `Kind` and `Route` through serialization shims only when they differ from
  "standard" and empty, and `RoutePatrol` only when true. Added
  `GapFixTests.DefaultRouteFieldsAreOmittedFromSavedNodes`, which also checks
  the round trip and the default values after loading `{}` route fields. Built
  with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `PathingTests` plus `GapFixTests`
  run passed 22 of 22. Runtime check on a temporary world copy (port 2594,
  HTTP 5000, HTTPS off, auto-save, agent and Discord off, `Saves` copied without
  `Accounts`, disposable owner `TempOwner`): `Spawns/all_spawns.json` contained
  ordinary node `verify-ordinary` and invasion node `verify-invasion` with
  `Kind` `invasion`, one route point and `RoutePatrol` true. Headless character
  `SaveProbe` said `[JsonSave`; the server logged `[JsonSpawner] JsonSave: wrote
  2 definitions.` and the saved file had no `Kind`, `Route` or `RoutePatrol` on
  `verify-ordinary`, while `verify-invasion` kept `"Kind": "invasion"`,
  `"Route"` with its point and `"RoutePatrol": true`. The temporary copy was
  stopped with `shutdown.request` and deleted, and the live shard was restarted.
- **Immediate route progress, 2026-12-19.** `BaseAI` now calls
  `InvasionRoute.SyncProgress` when `CheckNavPoint` skips ahead, when the
  creature reaches a waypoint, and when `AbandonNavPoint` gives one up.
  `SyncProgress` resolves the route from the attachment and stores the new
  waypoint index, `0` at the end of a patrol, or `RouteIndexSettled` at the end
  of a non-patrol route. The watcher copy remains as a fallback. Added
  `GapFixTests.RouteProgressIndexMatchesWaypointBoundary`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`,
  and the focused `PathingTests` plus `GapFixTests` run passed 23 of 23.
  Runtime check on a temporary world copy (port 2594, HTTPS off, auto-save,
  backups, agent and Discord off, `Saves` copied without `Accounts`, disposable
  owner `TempOwner`): a temporary probe on TerMur ran two Orcs over a two-point
  route from `(986,1860,0)` to `(988,1860,0)`, called `AutoSave.Save()`
  immediately after the waypoint-change write in `SyncProgress`, and copied
  `Saves/Mobiles` and `Saves/Attachments` right after each save. In the patrol
  case the last watcher tick was at 08:06:27.430, `SyncProgress` changed the
  index from `1` to `0` at 08:06:28.181, the save wrote `RouteIndex = 0` at
  08:06:28.414 and finished at 08:06:28.476, and the next watcher tick was at
  08:06:29.431. In the non-patrol case the last watcher tick was at
  08:06:39.429, `SyncProgress` changed the index from `1` to `-1` at
  08:06:39.443, the save wrote `RouteIndex = -1` at 08:06:39.610 and finished
  at 08:06:39.642, and the next watcher tick was at 08:06:41.426. Each saved
  snapshot was loaded into a second temporary shard: the patrol snapshot
  loaded an `Orc` at `(988,1860,0)` with `RouteIndex = 0`; the non-patrol
  snapshot loaded an `Orc` at `(988,1860,0)` with `RouteIndex = -1`. The
  temporary copies were stopped with `shutdown.request` and deleted, and the
  live shard was restarted.

- **Route labels on the map, 2026-12-19.** `spawn-manager.html` now draws each
  route id beside its first pin in the route colour with a dark outline, in the
  same SVG pass as the route lines, including one-point routes. HTML-only
  change, read per request; no build was needed. Both inline script blocks
  passed a Bun parse. **Not verified:** the page was not opened in a browser,
  so the label drawing was not viewed.

- **Abandoned waypoint in activity log, 2026-12-19.** `EventEngine.LogActivity`
  adds a ring entry without a second console echo, and
  `InvasionRoute.ReportAbandoned` writes the abandoned-waypoint detail there
  under the node id after the existing `[Invasion]` console line. Added
  `GapFixTests.AbandonedWaypointIsWrittenToActivityLog`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`,
  and the focused `PathingTests` plus `GapFixTests` run passed 24 of 24.
  Runtime check on a temporary world copy (port 2594, HTTP 5000, HTTPS off,
  auto-save and Discord off, agent on with a temporary token, `Saves` copied
  without `Accounts`, disposable owner `TempOwner`): node `verify-abandon-log`
  on Trammel spawned one frozen `GargoyleGuardian` at `3500,2574,14` with one
  waypoint at `3505,2574,14`, and character `AbandonProbe` logged in at
  `3503,2574,14`. After 15 seconds the temp shard log held one
  `[Invasion] verify-abandon-log` line and no `[Events] verify-abandon-log`
  line. `GET /api/agent/log?count=20` returned one entry with
  `eventId: "verify-abandon-log"`,
  `message: "GargoyleGuardian abandoned waypoint 1 at 3505,2574 on Trammel
  after 15s without changing tile."` and `ok: false`. The temporary copy was
  stopped with `shutdown.request` and deleted, and the live shard was restarted.
  **Not verified:** the line was not viewed in the event editor page in a
  browser; the bridge read the same `EventEngine.LogSnapshot` the page reads.

- **One-point route save, 2026-12-19.** `SpawnRouteStore.TryEditPoint` applies
  one `append`, `move`, `insert` or `delete` change to a route point list and
  enforces the 1000-point cap and the last-pin rule. `POST /api/spawn/route/point`
  loads the stored route, applies one change, clamps and snaps the one point,
  saves `Spawns/routes.json`, redirects live nodes only when the geometry
  changed, and replies with the full saved point list. The web route editor now
  uses this endpoint for pin drop, drag, delete and undo; **Save Route** still
  uses `POST /api/spawn/route` for the full list and rename. Added
  `GapFixTests.RoutePointEditTouchesOnlyOnePoint` and
  `GapFixTests.RoutePointEditRefusesBadIndexLastPinAndCap`; the route save cap
  now uses `SpawnRouteStore.MaxPoints`, and `SameRoutePoints` compares Z too.
  Built with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, both inline script blocks of
  `spawn-manager.html` passed a Bun parse, and the focused `PathingTests` plus
  `GapFixTests` run passed 26 of 26. Runtime check on a temporary world copy
  (port 2594, HTTP 5000, HTTPS off, auto-save, backups, agent and Discord off,
  no `Accounts` copied, disposable owner `TempOwner`): signed in as owner,
  `POST /api/spawn/route/point` appended two pins to `gap-point-1`, moved pin 1
  to `(1455,1705,5)` with surface snap, inserted pin 2 at `(1458,1702,5)`,
  deleted pin 2, and created `gap-point-single` with one pin. Each accepted
  change replied `ok: true`, `saved: true` and the updated point list; the temp
  `Spawns/routes.json` held both routes with two points and one point. The
  endpoint refused deleting the last pin, a Felucca map mismatch, a missing
  route and an out-of-range index. The console printed six
  `[SpawnWebApi] Edited route ...` lines. The temporary copy was stopped with
  `shutdown.request` and deleted, and the live shard was restarted. **Not
  verified:** the route pin buttons were not clicked in a browser against a
  running shard; the page scripts were parsed and the endpoint was exercised
  directly.

- **Route preservation in live migration, 2026-12-19.** Removed the live-write
  refusal from `JsonSpawnerAdmin` and `BuildWorld`. A live `[MigrateSpawns` and
  `[BuildWorld` pass `JsonSpawnerEngine.Definitions.Values` to
  `XmlToNativeJsonConverter.RunPrioritizedLayeredMigration`, which calls
  `PreserveRouteData` to copy `Kind`, `Route`, `RoutePatrol`, `RouteId` and
  `ArrivalEvent` onto matching same-map nodes and keep loaded route, invasion or
  arrival nodes missing from XML. A map change skips the old route and counts it
  in the console line. Removed `HasLiveRouteNodes` / `LiveRouteWarning` and their
  test; renamed `NamedRouteResolvesAndIsGuarded` to `NamedRouteResolves`. Added
  `XmlConverterTests.Live_migration_preserves_route_fields_and_route_only_nodes`
  and `XmlConverterTests.Migration_skips_route_data_on_a_map_change_but_keeps_arrival_hook`.
  Built with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `PathingTests` plus `GapFixTests`
  plus `XmlConverterTests` run passed 33 of 33. Runtime check on a temporary
  world copy (port 2594, HTTP 5000, HTTPS off, auto-save, backups, agent and
  Discord off, no `Accounts` copied, disposable owner `TempOwner`): headless
  character `MigrationAdmin` ran `[Invasion create gap-mig-node`,
  `[Invasion add gap-mig-node Orc 1`, `[Invasion create gap-mig-extra`,
  `[Invasion add gap-mig-extra Orc 1` and `[JsonSave`. Then
  `[Self MigrateSpawns` (the `Self` accessor for the target command) printed
  `XML -> JSON migration: ...` and `Migration complete. JSON written to ...` in
  the journal with no refusal. The console printed
  `[JsonSpawner] Found 22 XML files.`,
  `[JsonSpawner] Preserved route data on 0 node(s) and kept 2 route node(s) not in XML.`
  and `[JsonSpawner] Wrote 12060 definitions.` The temp `Spawns/all_spawns.json`
  held both nodes with `Kind: invasion` and their `Orc` entry after migration.
  The temporary copy was stopped with `shutdown.request` and deleted, and the
  live shard was restarted. **Not verified:** `[BuildWorld` was not run
  separately (it calls the same `ExecuteMigrationSequence`); a matching-id merge
  and a map-change skip were not run in the temporary world because the unit
  tests cover both.

- **Crowd patience for stuck routes, 2026-12-19.** Routed creatures now tell a
  living creature on the next step from a fixed block. `BaseAI.NavStuckMs`
  stays 15000 for a normal block; `NavCrowdStuckMs` is 60000 when
  `BaseAI.HasBlockingMobile` finds a living, non-staff-hidden mobile on the
  next step, read from `PathFollower.NextPoint` or the direction to the
  waypoint. Added `GapFixTests.NavCrowdGetsLongerPatienceThanABlock`. Built
  with the shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `PathingTests` plus `GapFixTests`
  plus `XmlConverterTests` run passed 37 of 37. On a temporary world copy
  (port 2594, HTTP 5000, HTTPS off, auto-save, agent and Discord off, `Saves`
  copied without `Accounts`, owner `TempOwner`), after `[Go Felucca` the owner
  character `CrowdProbe` stood at `5275,1163,0` on Felucca. Eight frozen,
  blessed `GargoyleGuardian` blockers filled all eight tiles around node
  `crowd-edge-check` at `5279,1163,0` with waypoint `5280,1163,0`. At about
  22 seconds the console had no abandonment line; the Orc stayed on
  `5279,1163`. At about 68 seconds the console printed
  `[Invasion] crowd-edge-check: Orc abandoned waypoint 1 at 5280,1163 on Felucca after 60s without changing tile.`
  A second node, `hard-frozen-check`, spawned a frozen `GargoyleGuardian` at
  `5290,1163,0` with waypoint `5295,1163,0` and printed
  `[Invasion] hard-frozen-check: GargoyleGuardian abandoned waypoint 1 at 5295,1163 on Felucca after 16s without changing tile.`
  That run confirms the non-crowd path still gives up near 15 seconds while
  the crowd path waits for 60. The temporary copy and scenario files were
  stopped with `shutdown.request` and deleted, and the live shard was
  restarted.
- **Teleporter path edges and migration review, 2026-12-19.** Fresh review of
  live route preservation found that map aliases (`Tokuno Islands` vs `Tokuno`,
  `Ter Mur` vs `TerMur`) were treated as a map change. `SameMigrationMap` now
  compares with `SpawnRouteStore.NormalizeMapName` and trims unknown names;
  added `XmlConverterTests.Migration_compares_normalized_map_names`. Routed
  creatures now use a creature-accepting same-map `Teleporter` as a path hop:
  `Teleporter.TryGetCreaturePathDestination` / `CanUseForCreaturePath`,
  `MovementPath.FindTeleporterPath`, `TeleportMovesCloser`,
  `TeleportEstimateSteps`, `MovementPath.AwaitsTeleport`,
  `PathFollower.WaitingForTeleport`, and the waiting guard in
  `BaseAI.DoActionWander`. Added
  `PathingTests.TeleporterEdgeNeedsCreaturesSameMapAndNoBlocker` and
  `PathingTests.TeleporterHopMustMoveCloserToGoal`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`,
  and the focused `PathingTests` plus `GapFixTests` plus `XmlConverterTests`
  run passed 36 of 36. Temporary-world check, 2026-12-19: on a disposable copy
  with owner character `TeleProbe` at `5280,1163,0` on Felucca, a
  `Teleporter` at `5276,1163,0` was created with `Creatures=true`,
  `SourceEffect=true`, `DestEffect=true` and `PointDest (5290,1163,0)`. Node
  `tele-edge-check` spawned one `Orc` at `5279,1163,0` with one waypoint at
  `5290,1163,0`, across the blocked tile at `5281,1163`. In two fresh starts
  (`tele-edge` PASS 14.6 s, `tele-confirm` PASS 12.9 s), the headless client
  saw effect `0x3728`; the stronger `tele-confirm` run required it within 4
  tiles of the character, which matches the source tile `5276,1163,0` and not
  the landing tile. The Orc then appeared at `5290,1164,0` in the first run
  and `5290,1161,0` after settling around the waypoint in the second; the
  shard console printed no `[Invasion]` abandoned-waypoint line. No path or
  timing issue needed a fix. The temporary copy and scenario files were
  removed; the live shard stayed up on PID `12480`, ports `2593`, `5000` and
  `5001`.

- **Failure event and timeout, 2026-12-19.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0 Error(s)`; the
  focused `GapFixTests` plus `XmlConverterTests` plus `PathingTests` run passed
  40 of 40. The tests cover `FailureEvent` and `FailureTimeout` JSON omission,
  the required `event:<id>` content reference, the five-minute default,
  attachment round-tripping `FailureEventFired` (version 5 in that check, now
  version 6 with leg fields), and migration preserving both failure fields. Temporary-world check on a copy with ports
  2594 and HTTP 5000, HTTPS off, auto-save/agent/Discord off and no `Accounts`
  copied (owner `TempOwner`, character `FailProbe`, temporary event
  `gap-failure-event`): node `gap-fail-node` with one `Orc` at `5275,1163` on
  Trammel, one waypoint at `5340,1163`, `FailureEvent: "gap-failure-event"` and
  `FailureTimeout: "00:00:06"` printed:
  `[Events] gap-failure-event: started by invasion 'gap-fail-node' failure`,
  `[Events] gap-failure-event: announced: Gap failure event started.` and
  `[Invasion] gap-fail-node: failure event 'gap-failure-event' started (no route progress for 6s).`
  The start count stayed at one after ten more seconds. After
  `[Events stop gap-failure-event`, the node was changed to Felucca `5290,1163`,
  one `GargoyleGuardian` with `Properties: { "Frozen": "True" }`, waypoint
  `5295,1163`, `FailureTimeout: "00:05:00"`, reloaded and started. After 20
  seconds the console printed `[Invasion] gap-fail-node: GargoyleGuardian
  abandoned waypoint 1 at 5295,1163 on Felucca after 16s without changing
  tile.` followed by the same failure event start lines, ending `started
  (waypoint 1 abandoned).` The temporary copy and helper files were stopped
  with `shutdown.request`, deleted, and the live shard restarted. **Not
  verified:** the web node editor's new fields were not viewed in a browser, a
  patrol timeout was not run separately at runtime, and a live restart with a
  saved failure marker was not run (the attachment round-trip test covers the
  marker).

- **Failure review fixes and multi-facet routes, 2026-12-19.** Built with the
  shard stopped: `dotnet build NexusUO.sln -v q` printed `0 Warning(s), 0
  Error(s)`; the focused `GapFixTests` plus `XmlConverterTests` plus
  `PathingTests` run passed 44 of 44; both inline scripts of
  `spawn-manager.html` passed a Bun parse. New tests cover single-facet JSON
  shape including omitted `StartMapName`, multi-facet leg splitting and start
  facet resolution, per-point map edits preserving pin 1 on the start facet,
  attachment version 6 round-tripping `RouteLeg` and `RouteProgressSeq`, and
  `ResetRouteOutcome` clearing both latches and the progress window.
  Temporary-world check on a copy with ports 2594 and HTTP 5000, HTTPS off,
  auto-save/agent/Discord off and no `Accounts` copied (owner `TempOwner`):
  `POST /api/spawn/route` saved `gap-multi-api` on Trammel with a Felucca pin,
  `POST /api/spawn/route/point` appended a second Felucca pin while the start
  facet stayed Trammel, `GET /api/spawn/routes?all=1&map=Felucca` and the default
  `?map=Felucca` both returned it with `maps: ["Trammel","Felucca"]` and
  per-point `map`, and `?map=Malas` returned none. A node `gap-facet-node` on
  Trammel was assigned the multi-facet route `gap-facet-walk`
  (Trammel points `5446,1153` and `5452,1153`; Felucca points `5290,1163` and
  `5295,1163`), started, and the spawned Orc was seen at `5453,1155,0` on
  Trammel beside the first leg's end; after a temp-shard restart it resumed on
  Trammel and was seen at `5452,1151,0` then `5452,1150,0`, wandering around
  the held leg end rather than walking back to the node or across to Felucca.
  Moving a Felucca pin through the point endpoint saved the route with start
  `MapName: Trammel`, point `MapName: Felucca` only on the two Felucca points,
  and no `StartMapName` field. **Not verified:** the changed page was not opened
  in a browser, no cross-facet handoff was run at runtime, a failure timeout
  during a boundary wait was not run live, and the scheduled-window reset and
  delayed scheduled-spawn start were not run in a temporary world.

- **Facet-boundary resume and patrol wrap check, 2026-12-19.** Built with the
  shard stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `GapFixTests` plus
  `XmlConverterTests` plus `PathingTests` run passed 44 of 44. On a temporary
  world copy (port 2594, HTTP 5000, HTTPS off, auto-save, backups, agent and
  Discord off, no `Accounts` copied, owner `TempOwner`) a named route
  `gap-gm-route` on Trammel had points `5446,1153,0` and `5452,1153,0`, then
  Felucca `5279,1163,0` and `5280,1163,0`, and node `gap-gm-node` stood at
  `5445,1153,0`. With patrol off, the spawned Orc walked to `5452,1153` and
  was held at the Trammel leg end (`5452,1153` and `5451,1154` across probes).
  A GM move (`[Set Map Felucca Location (5279,1163,0)` targeted at the Orc)
  put it on Felucca; it was then seen at `5280,1161,0` and `5280,1160,0` beside
  the Felucca leg end, and the console printed no `[Invasion]` abandonment
  line. For patrol wrap, `Teleporter` B at `5280,1163,0` led to Trammel
  `5446,1153,0` and `Teleporter` A at `5452,1153,0` led to Felucca
  `5279,1163,0`, both with `Creatures=true`. With patrol on, the new Orc walked
  the Trammel leg to `5452`, crossed to Felucca `5279`, crossed back to Trammel
  `5446`, and was seen walking `5446` to `5451` again on three cycles over 12
  probes, with no abandonment line. During the run, `[Invasion start` printed
  "The route is empty" and `[Invasion show` printed "route: empty" for the
  named-route node even while its Orc walked the route. Fixed
  `InvasionCommands.Start` to use `InvasionRoute.HasRoute` and
  `InvasionCommands.Show` to list the resolved route (with a route id header
  and facet suffix for multi-facet points); added `HasRoute` assertions to
  `GapFixTests.NamedRouteResolves`. After rebuilding and copying the rebuilt
  binaries into the temp copy, `[Invasion show gap-gm-node` printed
  `route: gap-gm-route (4 point(s), 2 leg(s))` with all four points and facets,
  and `[Invasion start` printed no empty-route warning. No boundary hold or
  patrol wrap code needed a fix. **Not verified:** a moongate handoff was not
  run separately (the GM move and teleporter handoffs were both run), the
  changed in-game command output was checked through headless journal text and
  not in a graphical client, and the web page was not opened.

- **Moongate handoff check, 2026-12-19.** On the temporary copy with the
  existing `gap-gate-node` and `gap-gate-route` (Trammel `5446,1153` and
  `5452,1153`, then Felucca `5279,1163` and `5280,1163`), the Orc was held at
  the Trammel leg end. A fixed-destination `Moongate` placed at `5452,1153,0`
  with target Felucca `5279,1163,0`, plus nine moongates in the 3x3 around
  `5462,1150`, did not move it: the Orc was seen on a gate tile at `5462,1150`
  on Trammel (map 1). Fixed `Moongate.OnMoveOver` to call `CheckGate` for a
  non-player creature when `InvasionRoute.IsRoutedCreature` is true
  (`InvasionRoute.IsRoutedAttachment` resolves the route and rejects a settled
  non-patrol creature), made `Moongate.DelayCallback` call `EndConfirmation`
  directly for a routed creature so confirmation prompts are skipped, and
  limited the `UseGate` client-expansion flag checks to players. Added
  `GapFixTests.RoutedCreatureGateEligibility`. Built with both
  shards stopped: `dotnet build NexusUO.sln -v q` printed
  `0 Warning(s), 0 Error(s)`, and the focused `GapFixTests` plus
  `XmlConverterTests` plus `PathingTests` run passed 45 of 45. After copying the
  rebuilt binaries into the temporary copy and starting it, the same held Orc
  was found at `5279,1163,0` on Felucca (map 0), matching the moongate target,
  then seen at `5280,1164` through `5280,1166` beside the Felucca leg end
  (`5280,1163`), with no `[Invasion]` abandonment line. The temporary copy and
  helper files were stopped with `shutdown.request` and deleted, and the live
  shard was restarted on PID `31876`, ports `2593`, `5000` and `5001`.
  **Not verified:** a non-routed wild creature was not walked over a moongate in
  a client, `PublicMoongate` destination pickers were not tested with creatures,
  and the change was checked through headless probes rather than a graphical
  client.

## Known gaps and the next step

- **Cross-facet handoff needs transport.** A route now spans facets, but the
  shard does not move a creature between facets for it: the creature holds at
  the leg boundary until a fixed-destination moongate, teleporter or GM move
  puts it on the next leg's facet. A `PublicMoongate` destination picker is
  player-only. While the creature waits it counts as pending for arrival, and
  the failure timeout still runs. There is no automatic cross-facet teleporter
  search; a same-facet teleporter is still the only teleporter path edge.
