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
- A route is a list of waypoints on the node's own facet. No route means the
  creatures simply wander around the node.

## Build one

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

   That prints kind, map, position, radius, entry count, live count, patrol state
   and every waypoint. `[Invasion list` shows every invasion node at once.

5. Start it:

       [Invasion start britain-orc-invasion

   This despawns whatever the node already owned and spawns the entries fresh, so
   starting twice does not double the force. The reply tells you how many old
   creatures were removed.

## The panel

Double-clicking the proxy of an invasion node that has at least one waypoint opens
the **Invasion Spawner** panel instead of the ordinary spawn matrix; a node whose
route is still empty opens the matrix. `[Invasion gump <id>` opens the panel
either way.

It shows the node id, map, kind, live count, waypoint count, patrol state, and the
first six waypoints numbered (a longer route reads `... N more`). Its buttons are:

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
- A **waypoint that cannot be reached** (a sealed room, a locked door, a cliff) is
  given up after about fifteen seconds without the creature changing tile, and it
  moves on to the next point.
- **The end of the route depends on patrol:**
  - patrol **off** - the force stops where it stands and holds that ground. It
    becomes an ordinary spawn there: it defends, can be killed, and is counted.
  - patrol **on** - the force walks back to the first waypoint and forward again,
    repeating.
- **A restart mid-march** resumes at the nearest waypoint, so the creature is not
  sent back to the node, but the current leg restarts.
- Waypoints are positional only: a route cannot use a ladder, a teleporter or a
  different facet. Keep the route on ground the creatures can walk.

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
timing in the event; see `event-engine.md`.

## Cautions

- `[MigrateSpawns` and `[BuildWorld` regenerate `Spawns/all_spawns.json` from the
  XML files, which know nothing about invasions. Both now **refuse** a live run
  while any node has a route or invasion kind and name the nodes in the refusal,
  so a route is protected; a scratch `[MigrateSpawns <folder> <file>` still writes
  a copy elsewhere.
- The web spawn manager has no route editor. It can move the node and save it, and
  a web save keeps the route, but author waypoints in game.
- There is no arrival message and no timeout: nothing announces that the column
  reached its destination, and an invasion cannot "fail". Time the finale from the
  event, not from the march.
- An abandoned waypoint is silent: nothing appears in the console, and the only
  trace is an overhead line on the creature when its debug AI is switched on.
  Watch the column if a route is not behaving.

Need the internals? `../Engineering/invasion-spawners.md`.
