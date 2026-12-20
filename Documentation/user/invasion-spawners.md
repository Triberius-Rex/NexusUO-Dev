# Invasions

An invasion is a normal spawn node whose creatures have somewhere to go. The node
holds the force and the route; whatever starts it (a command or an event step)
only decides *when*. Everything else - counts, respawn, ownership, despawn - is
the ordinary spawn engine, so an invasion node appears in the spawn manager and in
`Spawns/all_spawns.json` like any other node.

**Who this is for:** GameMaster. Every `[Invasion` command is GameMaster level.

## Before you start

- You must be standing in the world, on the map the invasion belongs to.
- The node id is 2-64 characters of `a-z`, `0-9`, `-` and `_`, starting with a
  letter or a digit, for example
  `britain-orc-invasion`. It must not already exist.
- Entries are templates: a compiled creature class (`Orc`) or an Encyclopedia
  definition id.
- A route is a list of waypoints. It starts on the node's facet and can continue
  on other facets as later legs. No route means the creatures simply wander
  around the node.
- A route can be inline on the node, or a named route from the spawn manager's
  **Route Pins** editor, assigned to a node with its **Route ID** field.
- An arrival event is optional: an event document id in `Encyclopedia/events/`
  that starts once when the force settles. Leave it empty for no hook.

## Build one in game

1. Stand where the force should appear and type:

       [Invasion create britain-orc-invasion

   The node is created at your feet as an invasion: radius 6, home range 25, and
   a proxy item appears where you stand.

2. Add the creatures, with the number of each to spawn:

       [Invasion add britain-orc-invasion Orc 4
       [Invasion add britain-orc-invasion OrcCaptain 1

   The count is both the minimum and the maximum for that entry, so four means
   four. A count below 1 is treated as 1.

3. Add waypoints, in the order you want them walked. `[Invasion point` asks you to
   target a location each time:

       [Invasion point britain-orc-invasion

   Got one wrong? `[Invasion undo britain-orc-invasion` removes the **last**
   waypoint, so build the route front to back.

4. Check it before spawning anything:

       [Invasion show britain-orc-invasion

   That prints kind, map, position, radius, entry count, live count, patrol state,
   arrival event and every waypoint. For a named route it prints the route id,
   each waypoint and the facet of a route that spans facets. `[Invasion list`
   shows every invasion node at once.

5. Start it:

       [Invasion start britain-orc-invasion

   This despawns whatever the node already owned and spawns the entries fresh, so
   starting twice does not double the force. The reply tells you how many old
   creatures were removed. It warns that the force will wander only when the
   node has no waypoints and no usable named route.

## Build a route on the map

The spawn manager at `/spawn-manager` has a **Route Pins** button that turns the
map into a route editor:

1. Press **Route Pins** to start a new route. The Route panel shows its id,
   which starts as something like `route-trammel-1`.
2. Click the map to drop numbered pins. Pin 1 is the first waypoint, pin 2 the
   second, and so on. Pins in the same route are joined by a line of one colour.
   The route id appears as a label beside pin 1, so routes that share a colour
   are still easy to tell apart.
3. Drag any route pin to move that waypoint. It snaps to the ground surface
   like a spawn pin. Each new, moved, restored or removed pin saves only that
   pin, not the whole route. Switch the map with the map menu to see and edit
   only the pins on that facet. The selected route stays selected across the
   map switch, and route lines break where the route moves to another facet.
4. To start another route, press **New Route** in the Route panel. The panel
   shows the new route id and the map is ready for pin 1. You can also press
   **Route Pins** again to stop, then press it again to start a new route.
5. To continue an existing route instead, double-click (or double-tap) one of
   its pins. Then press **Route Pins** and the next pin is added to the end of
   that route. Double-clicking a pin while Route Pins is already on continues
   that route straight away.
6. Click a route pin to select it. The selected pin is highlighted and the
   Route panel shows its number. Press **Delete Pin** to remove that pin and
   save the change. Press **Undo Delete Pin** to put the last deleted pin back at
   its old place; another delete replaces that undo, and a route reload clears it.
   A route must keep at least one pin; to remove the last pin, press **Delete
   Route** instead. Pin 1 must stay on the route's start facet: the editor refuses
   to insert or delete a pin when that would leave pin 1 on another facet. The
   change is saved at once, and live nodes that use the route take the new
   points.
7. Click a route pin with Route Pins off to open the Route panel. Change the
   id and press **Save Route** to rename the route; nodes that use it are
   updated with the new id. **Delete Route** removes it, but only when no node
   uses it.

To give a spawn node a route, double-click the node's pin, type the route id in
the node editor's **Route ID** box, and press **Save**. The list suggests the
routes whose start facet is the current map. Leave the box empty to remove the
route. The node marches the named route instead of its inline waypoints. Only a
route that starts on the same map as the node can be assigned. If a node moves to
another map, clear its **Route ID** first, or the move is refused.

To add a pin on another facet, switch to that map in the spawn manager. The
route stays selected and its earlier pins stay on their own facets. Drop or drag
pins on the new facet, then press **Save Route** if you renamed the route. A
route shows its start map and its facet list in the Route panel.

Routes are stored in `Spawns/routes.json` and shared: several nodes can point at
the same route, and moving one route pin changes it for all of them. A route is
not usable until it has at least one pin. Pin 1 sets the route's start facet;
pins on another facet are saved with that facet, and old single-facet routes
keep the same file shape. The in-game node panel also has a
**Route ID** box for assigning an existing route; create and edit route pins in
the spawn manager.

The node editor also has an **Arrival Event** box, a **Failure Event** box and
a **Failure Timeout (sec)** box. Type an event id from `Encyclopedia/events/`
and press **Save**. The node refuses an id that does not exist. Leave the event
box empty to clear the hook. Leave the timeout empty or set `0` to use the
default of 300 seconds.

## The panel

Double-clicking the proxy of an invasion node that has at least one waypoint opens
the **Invasion Spawner** panel instead of the ordinary spawn matrix; a node whose
route is still empty opens the matrix. A node that uses a named route opens the
ordinary matrix, which has the **Route ID** box. `[Invasion gump <id>` opens the
invasion panel either way.

It shows the node id, map, kind, live count, waypoint count, patrol state, arrival
event, failure event, and the first six waypoints numbered (a longer route reads
`... N more`).
Its buttons are:

| Button | Does |
| --- | --- |
| Start (spawn the force) | The same as `[Invasion start`. |
| Stop (despawn) | The same as `[Invasion stop`. |
| Add waypoint | Target a location; appends to the route. |
| Undo waypoint | Removes the last waypoint. |
| March to... (replaces the route) | Target a location; see below. |
| Patrol: on / off | Toggles patrol. |
| Spawn editor | Opens the ordinary spawn control matrix for this node. |
| Refresh | Redraws the panel. |

## How a march actually runs

- Creatures walk the waypoints **in order**, starting from the nearest one, so a
  force that spawns half-way along does not walk back to the start.
- **Combat pauses the march, it does not cancel it.** A creature that finishes a
  fight returns to walking the route.
- A **blocked step** is walked around: invasion creatures path around walls and
  houses instead of stalling. This is not true of every creature in the shard -
  only ones on a route.
- If a **route point moves while a creature is already walking around an
  obstacle**, the creature keeps its path and heads for the new point instead of
  cutting straight across.
- A **waypoint that cannot be reached** (a sealed room, a locked door, a cliff) is
  given up after about fifteen seconds without the creature moving, and it
  moves on to the next point. The shard console prints one line for each creature
  that gives up a point, for example
  `[Invasion] britain-orc-invasion: Orc abandoned waypoint 2 at 1450,1700 on Trammel after 15s without changing tile.`
  The event editor's Recent activity list also shows the same detail under the
  node id.
- **The end of the route depends on patrol:**
  - patrol **off** - the force stops where it stands and holds that ground. It
    becomes an ordinary spawn there: it defends, can be killed, and is counted.
  - patrol **on** - the force walks back to the first waypoint and forward again,
    repeating. On a route that spans facets, it finishes the last facet, waits
    there, and starts again from pin 1 when it is back on the start facet.
- **A restart mid-march** resumes each creature at the waypoint it was walking
  to, instead of sending it back to the start or to the nearest waypoint. Each
  owned creature keeps the route id it was given by its spawn node, so it
  continues on the route it was spawned with. A creature that had already
  finished a non-patrol route stays settled where it stands. Progress is saved
  at once when the creature reaches a waypoint or gives one up, so a restart
  resumes at the current leg and waypoint.
- Waypoints keep their **height** as well as their map position. A creature
  does not count a point on another floor of the same tile as reached: it walks
  to the waypoint's exact tile and height, so stairs and ramps can be part of a
  route. An invasion creature can also use a teleporter on the way: it must be
  active, let creatures pass, and land on the same facet. The creature walks to
  the teleporter tile, waits for the teleport, and continues from the landing
  point. You do not need a waypoint on the teleporter tile. A teleporter that
  refuses creatures, changes facet, or a scripted lift is not used. If a wall or
  other fixed obstacle blocks the next step, the creature stays where it is and
  gives up the point after about fifteen seconds. If another living creature
  blocks the next step, it waits up to about sixty seconds for the crowd to
  clear before it gives up the point.
- **A route can continue on other facets.** The route starts on its start facet
  and later pins can be on other facets. Contiguous pins on the same facet form
  one leg. The creature walks the leg for its current facet, then holds at the
  leg boundary until it reaches the facet where the next pin is. The shard does
  not move a creature across facets by itself: use a fixed-destination moongate,
  teleporter or a GM move to hand the force to the next facet, and it continues
  with the next leg. A fixed-destination moongate carries an invasion creature
  that walks onto it to the gate's destination, even if the gate normally warns
  a player or asks a player to confirm. A public moongate that asks a player to
  pick a destination does not move creatures. A creature that finished a
  non-patrol route stays settled and does not use a moongate. A multi-facet
  patrol finishes the last leg, waits for the start facet again, then returns to
  pin 1 on the start facet. A same-facet teleporter rule above still applies; it
  is not a cross-facet route edge.

## Announce or finish on arrival

Give a node an **Arrival Event** in the spawn manager's node editor to start an
event document when the force reaches its destination. Copy the event id from
`Encyclopedia/events/` into the box and press **Save**.

- The event starts when every living creature owned by the node has settled at
  the end of a non-patrol route, and at least one living creature has settled.
  A creature that died is ignored. One that gave up an unreachable waypoint
  counts as settled where it stopped.
- Patrol routes never start the arrival event.
- The event starts once for each force. `[Invasion start`, a web **Save**, or an
  event `spawn` step starts a fresh force and resets the hook. A shard restart
  does not start the same arrival again for a force that is still in the world.
- If the arrival event is already running, the arrival leaves it running and
  does not start it again.
- If the event document is missing or invalid at runtime, the console prints one
  `[Invasion]` line and the node does not retry it until the force is started
  again.
- If a failure event has already started, the arrival event does not start.

An arrival event is an ordinary event document: it can announce to players, pay
a reward, or use a `run` step to start the finale. See `event-engine.md`.

## Start an event when an invasion fails

Give a node a **Failure Event** in the spawn manager's node editor to start an
event document when the force fails. Copy the event id from
`Encyclopedia/events/` into the box. The node refuses an id that does not exist.
Use **Failure Timeout (sec)** to set the allowed time without waypoint progress.
Leave it empty or set `0` to use the default of 300 seconds.

- The failure event starts once when any creature gives up a waypoint, or when
  the force makes no waypoint progress for the timeout. This covers a patrol
  route, which never settles.
- A non-patrol force that settles before the timeout counts as success and does
  not start the failure event.
- The arrival event and failure event cannot both start for one force. A
  successful arrival stops failure; a failure stops arrival.
- The timeout counts time without reaching or giving up a waypoint, not the
  whole time since the force started. Give a long single leg a larger timeout or
  split it into more waypoints. On a route that spans facets, waiting at a leg
  boundary does not count as progress; raise the timeout enough for the handoff
  to the next facet.
- Like the arrival event, the failure event starts once for each force.
  `[Invasion start`, a web **Save**, or an event `spawn` step starts a fresh
  force and resets both hooks. A shard restart does not start the same failure
  again for a force that is still in the world.
- If the failure event is already running, the failure leaves it running and
  does not start it again.
- The console prints one `[Invasion]` line for the failure start or attempt.

## March to a new destination

`[Invasion march <id>` and the **March to...** button ask you to target a
**location**, then send the live force there. Two things to know:

- It **replaces** the entire route with that single point and turns patrol off. It
  is an order, not an addition.
- It only moves creatures that already exist. If nothing is spawned, the reply
  says so; run `[Invasion start <id>` to bring the force in.

## Stopping, and what it leaves behind

`[Invasion stop <id>` and **Stop (despawn)** despawn everything the node owns -
including creatures that finished the march and settled. The node, its entries and
its route survive, so you can start it again later.

## Running one from an event

An event step of kind `spawn` naming the node spawns the force, and the event's
`clear` step (or `[Events stop`) removes it. Put the route in the node and the
timing in the event; see `event-engine.md`. The node's **Arrival Event** can start
a second event, such as the finale, when the column settles, and its **Failure
Event** can start a cleanup or warning event when the force fails.

## Cautions

- Ordinary spawn nodes do not gain route fields when the spawn database is
  saved. Only a node with an invasion kind, a route or patrol writes `Kind`,
  `Route` or `RoutePatrol` in `Spawns/all_spawns.json`.
- `[MigrateSpawns` and `[BuildWorld` regenerate `Spawns/all_spawns.json` from the
  XML files, which know nothing about invasions. A live run now keeps the route,
  patrol, named route, arrival, failure event and failure timeout fields of a
  node with the same id on the same map, and keeps route nodes that XML does not
  name at all. The console prints a line when it preserves route data. If the
  XML moves a route node to another map, the old route is not copied and the
  console says so. A scratch `[MigrateSpawns <folder> <file>` still writes
  XML-only output elsewhere. A named route file in `Spawns/routes.json` is not
  deleted by those commands.
- A route that is assigned to a node cannot be deleted until the node's **Route
  ID** is cleared. A route can be renamed while in use; the nodes and their
  existing creatures follow the new id.
- A route must keep at least one pin, and pin 1 must stay on the route's start
  facet. **Delete Pin** refuses the last pin and refuses a delete that would move
  pin 1 to another facet; to remove the whole route, press **Delete Route** when
  no node uses it. A node's **Route ID** may only name a route that starts on the
  node's map.
- **Failure Timeout** counts seconds without waypoint progress. A long single
  leg can reach the timeout while the force is still walking; raise the timeout
  or add a waypoint. A force that waits at a facet boundary also makes no
  waypoint progress until it reaches the next facet, so include that wait in the
  timeout. A non-patrol force that settles is a success, not a failure.
- An abandoned waypoint is written to the shard console and to the event
  editor's Recent activity list under the node id. It is not sent to players,
  and a whole column stuck on one point writes one line per creature. If the
  node has a **Failure Event**, giving up a waypoint also starts it. Watch the
  console or the Recent activity list if a route is not behaving.

Need the internals? `../Engineering/invasion-spawners.md`.
