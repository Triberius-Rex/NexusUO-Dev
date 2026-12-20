# Spawning

**Who this is for:** game masters and administrators who place, tune and repair
spawns. You do not need to read code to use this page.

## What a spawn node is

A spawn node is one place in the world plus a spawn list. The place is a map and a
point; the spawn list is a set of entries, each one a creature or item template with
a minimum and maximum. The node keeps the population up: when one of its creatures
dies or its item is taken, a replacement is queued after a delay.

Every node lives in `Spawns/all_spawns.json`. There is one database and two editors:

- the in-game control matrix, opened from the node's proxy, and
- the web spawn manager at `/spawn-manager`.

Both write the same file, so an edit made in one shows up in the other once the
page is refreshed.

## The proxy

Each node owns an invisible proxy item at its point. As a GameMaster or above,
double-click the proxy to open the control matrix. Below GameMaster you get
"You do not have access to this node."

An invasion node with at least one waypoint is the exception: double-clicking it
opens the invasion panel instead of the matrix. A node whose route is still empty
opens the ordinary matrix, because there is nothing to march yet. See
`invasion-spawners.md`. A node using a named route from the map editor opens the
ordinary matrix, which has the **Route ID** field. Its optional arrival event is
set in the web node editor's **Arrival Event** box.

## The control matrix

The matrix opens on the node and shows the node's own settings at the top.

| Field | What it does |
| --- | --- |
| Min Delay [Secs] / Max Delay [Secs] | The band a replacement is queued in after a death, in seconds. A 30/120 node brings its creatures back somewhere between thirty seconds and two minutes. |
| Progressive Mode | Turns the node into a tiered node. See "Progressive nodes" below. |
| Spawn Radius | How many tiles around the node point the node may place creatures and items. |
| Home Range | How far a creature may wander from the tile it spawned on. |
| Route ID | Optional named route from the Route Pins editor on this map. Leave it empty to remove the route. See `invasion-spawners.md`. |
| Node Total | The most the node holds at once. 0 keeps one per entry, which is the old behaviour. A number turns the node into a pool: that many alive, chosen from the entries by their Weight. |
| Relative | Tick it to add Spawn Radius on top of Home Range, so the creature roams the spawn circle plus the range instead of the range alone. |
| Scheduled Spawn | Tick it to make the node fill only between a start and an end. Pressing the box opens the window editor. See "Scheduled nodes" below. |

When Progressive Mode is ticked, two lines appear beside it: `Tier X of N` and
`Tier X: p/r kills`, so you can see how far the node has got without opening
anything else.

### The entry table

Each row is one entry. Heads up: the table is eight rows per page, and the
**Previous** and **Next** buttons at the top move between pages.

| Column | Meaning |
| --- | --- |
| Del | Removes that entry and queues a save; there is no undo. |
| Template | The creature or item name. A compiled class name or an encyclopedia definition id both work. |
| Min | The least the node will try to keep of this entry. |
| Max | The most it will keep. |
| Weight | How often this entry is chosen on a node with a Node Total. 0 counts as 1, so an unweighted node gives every entry the same chance. Ignored when Node Total is 0. |
| Live | How many of this entry exist right now. Yellow means below Min, red means above Max, green means in band. |
| Tier | Which tier the entry belongs to on a progressive node. |
| Advance | Kills needed in that tier before the node moves on. Leave it at 0 to stay in the tier. |
| Stack | Items only. See "Stack: one pile or many items". |

Below the table:

| Button | What it does |
| --- | --- |
| Apply Config Settings | Saves the node settings and the rows on the page: Template, Min, Max, Tier, Advance and Stack. It then rebuilds the population, which puts the node back on its first tier, so tier progress is lost. |
| Add Entry | Adds a row holding the placeholder template `NewTemplate` at Min 1 / Max 1, turns to the page it landed on, and saves the node. Type over the template, then Apply. |
| Add Tier | Adds the next empty tier with a zero kill requirement. |
| Force Respawn | Despawns everything the node owns, resets its tier kill counter to zero and refills it where it stands. |
| Delete Node (Full) | Deletes the node from the database, removes its proxy, unregisters it and deletes everything it currently owns. There is no undo. |
| Close | Closes the panel. Anything you typed but did not Apply is lost. |

Stack and the text fields are all read when you press Apply, on the rows of the
page you are looking at. Turning to another page without pressing Apply first
loses the edits on the page you left.

## Stack: one pile or many items

The Stack checkbox is per entry and only matters for items that can stack.

- **Ticked**: one item is placed whose amount is a random number between Min and
  Max. Min 20 / Max 40 gives you a single pile of somewhere between twenty and
  forty.
- **Cleared**: each count is its own item. Min 5 / Max 10 places between five and
  ten separate items of amount one, and each one is replaced on its own when
  somebody takes it.

A node therefore reads Min and Max differently depending on the box: on a stack
entry they are the pile size, off they are the number of separate items.

The switch does nothing for a template that cannot stack - a creature, or an item
that is not stackable. Ticking one of those is ignored: Apply and the web Save
clear it, and Min and Max stay a count of separate items. The same flag is the
Stack column in the web spawn manager.

## A node total: three alive from a pool of nineteen

By default each entry fills on its own, so a nineteen-entry node keeps nineteen
creatures. The XML authors often meant something else: a spawner with nineteen
objects and a total of three keeps three, and chooses which three from the
nineteen.

That total is a field in `Spawns/all_spawns.json` called `TotalCap`. Missing or
`0` means "no total": each entry fills on its own. A positive number is
the most the node holds at once; each free slot is then filled from the node's own
entries, and an entry with a bigger `Weight` turns up more often.

- Set it in the matrix's **Node Total** box, or in the web editor's **Node Total**
  field. Both save the node and rebuild it, so the new population is there at once.
- **Weight** is the per-entry column next to Max, in both editors. It is the same
  number as `Weight` in the file. Leave it at 0 for an even chance.
- Each entry still obeys its own Max, so a heavy weight cannot push one creature
  past its own limit.
- A total below the entry count leaves some entries unused at any moment; that is
  the point of a pool.
- `[SpawnAudit <nodeId>` shows the total as the node's ceiling, and the entry
  lines still show each entry's own Max.

## Radius: where things land

Both creatures and items are placed on a random valid tile inside Spawn Radius,
not on the node point itself. The tile has to be the right surface for the thing
being placed - land creatures on land, water creatures in water - and has to have
room for it.

A non-stack entry spreads its separate items over that area instead of stacking
them all on one tile.

If a spot cannot be found, the node falls back to its own point. Nodes that keep
failing to place their population eventually go quiet; see Cautions below.

## Progressive nodes and tiers

A progressive node starts at its first tier and moves up as its creatures are
killed. Each tier needs the number of kills in its Advance column; entries in the
next tier only start spawning once the node reaches it.

- Kills are counted per node, not per creature type.
- An Advance of 0 means that tier never ends, which is how you keep a node at a
  fixed difficulty.
- `[SpawnRespawnAll confirm` resets every node to its first tier. Force Respawn
  on a single node resets that node's kill count too.

**Creatures on a progressive node cannot be tamed.** Taming one would advance a
tier without a kill, so the node refuses it at the skill check. This applies to
the node's creatures, not to the template: the same creature tamed elsewhere is
still tamable. It is not retroactive - a creature tamed before the node was made
progressive stays tamed.

## Scheduled nodes

A scheduled node fills only inside a window, so a dungeon can be open at night
only. Tick the `Scheduled Spawn` box on the node panel to open the editor.

| Field | What it does |
| --- | --- |
| Start / End | When the window opens and closes, in your own local time, as `yyyy-MM-dd HH:mm`. |
| Repeat this window | When ticked, the window comes back. When not ticked, the node deletes itself at the end. |
| Every ... + unit | How often a repeating window comes back. Pick `hour`, `day`, `week`, `month` or `year`, and put the number in the box: `1` with `week` is weekly, `2` with `week` is every other week. An hours number may be a fraction, so `0.25` is a quarter of an hour. |
| Rule, weekday, month | Optional. Instead of a period, the window comes back on the Nth weekday of a month: `3` / `tuesday` / empty is the 3rd Tuesday of every month, and `2` / `weekend` / `november` is the 2nd Saturday of November. Weekday and month take any part of the name, such as `tue` or `nov`. |

A date rule needs a repeating window, so picking a rule turns Repeat on. A rule
sets the gap itself: the period is not used beside it, and neither editor saves
one. On the web page the **Repeat every** box and the unit picker are greyed out
while a rule is picked. In the gump the Every box opens empty beside a rule, and
if you type a number there the save tells you it was ignored. If you clear the rule
on such a node, type a period in Every too, because the box is still empty.

The window you type is the first window. The rule picks the ones after it. A node
starting on a Friday at 20:00 with a `3rd Tuesday` rule opens that Friday first
and then moves to Tuesdays. Both editors say this beside the rule.

`weekend` means Saturday. A whole weekend needs a window that is two days long;
the rule only picks the day it starts.

- The box shows a tick when the node has a window, and the short line beside it
  says `opens ...`, `until ...` or `closed ...`. Green means the node is filling
  now, yellow means it is waiting.
- **Save Window** applies the window at once. A window that is already open
  starts filling straight away.
- **Turn Off** removes the window. The node goes back to filling all the time.
- A node without a window is unaffected.

**One-off node.** At the end of the window the node deletes itself: its
creatures, its entries, its record in `Spawns/all_spawns.json` and its invisible
proxy. Nothing is left behind, and there is no undo. The node also deletes itself
if the window passed while the shard was down; that happens within a few seconds
of the next start.

**Repeating node.** At the end of the window the node removes its creatures and
waits. When the next window opens it fills again, on the same delay rules as any
other node. If the shard was down for one or more windows, the node skips them and
comes back inside the current one.

Dates and days keep their time of day. A window that starts at 20:00 local starts
at 20:00 after the clocks change, and a window on the 15th stays on the 15th. If a
rule asks for a 5th weekday in a month that has only four, that month is skipped
and the next month that fits is used.

A scheduled node that is not open is empty. It is not "paused with its creatures
standing there": when the window closes, its creatures go away.

### The same window on the web page

The node editor at `/spawn-manager` has the same settings: a **Scheduled** tick,
**Window starts** and **Window ends** as `datetime-local` fields, **Repeat the
window**, **Repeat every** with a **Repeat unit** picker, and the three rule
selects **Date rule**, **Rule weekday** and **Rule month**. The two date fields
are in your own local time, and the line under them says when the window opens,
how long is left, or that it has closed, and how the node repeats.

The gump takes the weekday and the month as you type them, so `Sunday`, `sun`
and `2` are the same rule. The web page shows that rule picked in its own list,
so open a node that a rule was typed into and the list already reads `Sunday`.

The node is live only inside its window. A 15-minute window that repeats every
hour is live for 15 minutes and empty for the other 45, which is normal, not a
failure. Set the period to the length of the gap you want between windows.

Unticking **Repeat the window** makes the window one-off, and the rule goes with
it. The line under the dates says the same, so what you read is what is saved.

Ticking Scheduled fills the fields with the next full hour and two hours after
it, so there is something to adjust. The date fields and the repeat tick are
disabled until Scheduled is ticked, and the unit, the period and the rule are
disabled until the window repeats. The weekday and month selects stay disabled
until you pick a rule. **Save** applies the window at once and rebuilds the node,
like any other save on the page.

A scheduled node draws a gold pin on the map when it is open and a dim gold one
while it waits, so a glance at the map shows which nodes are live.

## Taming

A creature that becomes tamed is released from its node:

- the node stops counting it and frees the slot,
- a replacement is queued on the node's own delay, and
- the tamed pet is no longer tied to the node, so deleting or rebuilding the node
  no longer deletes the pet.

The release is noticed within a few seconds rather than instantly, because taming
is checked on a short timer. The replacement arrives on the node's normal delay
either way.

One consequence worth knowing: taming and releasing in a loop adds creatures the
node does not count. The node replaces each tamed creature, and the released one
is just a wild animal.

## Evolved creatures

A creature that changes form keeps its place on its node. The node still counts
it, and killing it frees the same slot for the normal replacement. This is the
rule for the TerMur void creatures; see `void-creatures.md` for their lines and
the one-time cleanup of creatures that evolved before the fix.

## Commands

All of these are typed in game. See `commands.md` for the rest of the shard's
commands.

| Command | Access | What it does |
| --- | --- | --- |
| `[AddJsonSpawn` / `[AddJSpawn` | Administrator | Creates an empty node where you target. It gets an id like `manual_spawn_1a2b3c4d`; configure it by double-clicking its proxy or from the web page. |
| `[JsonReload` | Administrator | Re-reads `Spawns/all_spawns.json` into the running shard. It does not run the XML migration, so a hand edit or a paste from elsewhere is what gets loaded. |
| `[JsonSave` | Administrator | Writes the shard's in-memory set over the file, discarding any edit made to it since it was loaded. |
| `[JsonResetNode <nodeId>` | Administrator | Clears a node's abandoned flag and failed-fill count so it starts trying again without a restart. |
| `[SpawnAudit [nodeId]` | Administrator | Read-only audit. Per node: authored ceiling (the node total when one is set), counted population, alive. With a node id it prints that node entry by entry. Reports land in `Logs/SpawnAudit/`. |
| `[SpawnRespawnAll [confirm]` | Administrator | Rebuilds every node where it stands, resetting tier progress. Dry run unless you add `confirm`. |
| `[SpawnPurge [confirm]` | Administrator | Lists, then with `confirm` deletes, the stray probe creatures left at internal map `0,0,0`. Dry run by default. |
| `[MigrateSpawns [<folder> <file>]` | Administrator | **Destructive** with no arguments: rebuilds `Spawns/all_spawns.json` from the XML files in `Spawns/`, undoing hand edits. A live run keeps route, patrol, named route and arrival fields on matching nodes on the same map, and keeps route nodes that XML does not name. With a folder and a file it writes XML-only output to that file instead, so you can read the result before touching the live database. |
| `[BuildWorld` | Administrator | **Destructive.** Migration, then reload, then `[CreateWorld`; its live migration keeps route data the same way as `[MigrateSpawns`. |

Two commands answer questions about a single node without changing anything:

| Command | Access | What it does |
| --- | --- | --- |
| `[JDebugNode <spawnerId>` | GameMaster | Prints the node's settings and every entry with Min, Max and Tier. |
| `[JDebugState <spawnerId>` | GameMaster | Prints the live state: tier, kills in tier, last activity and everything the node currently owns. |

## The web spawn manager

The page is `/spawn-manager` on the shard's web UI, next to `/commands` and
`/status`. It is the same database as the in-game matrix, drawn on a map.

- **Filter by spawn** hides every pin whose entries do not name a template containing what you typed. It matches template names, not node ids.
- **Refresh** re-reads the database; **Reset View** puts the map back.
- **Goto** turns on a mode where clicking the map moves your in-game character
  to that point.
- **Add Pin** turns on placing mode. One click places one node (radius 10) and ends
  the mode; press the button again before clicking to cancel.
- **Route Pins** turns on route editing. Click the map to drop numbered pins on
  a route; drag a pin to move it; click a pin and press **Delete Pin** to remove
  it; press **New Route** to start another route. Double-click a route pin and
  toggle Route Pins on to continue that route instead of starting a new one.
  Clicking a route pin while the toggle is off opens the Route panel to rename
  or delete it. See `invasion-spawners.md`.
- **Copy Node**, in the editor under the entry table, copies the node you have open.
  After you press it, each click on the map makes one new node with the same entries,
  radius, delays, kind and schedule window. Each copy has its own id, keeps its own creatures and
  restocks on its own. The mode stays on, so you can cover a whole area one click at a
  time; press Copy Node again, or close the editor, to stop. The node you copied does
  not change.
- **Density** toggles a heat map of where nodes are concentrated, **Regions**
  draws the region boundaries, and **Export Regions** writes the per-region node
  files under `Spawns/regions/`. `spawn-regions.md` covers what those mean.
- Clicking a pin selects it, double-clicking opens the node editor. A gold pin is a
  scheduled node that is open now; a dim gold pin is a scheduled node waiting for
  its window.

Map gestures work with mouse, touch and pen: drag to pan, wheel or pinch to zoom,
drag a pin to move the node. A pan or pinch never places a node by accident.
Route pins use the same gestures. Routes draw as numbered pins joined by a
coloured line, so you can see which pins belong to the same route.

The editor sets the node's radius, node total, delays in seconds, the progressive
flag, the optional Route ID, the optional Arrival Event and the schedule window,
and edits the entry table with

Template, Min, Max, Weight, Tier, Stack and Kills columns.
Kills is the same number as the Advance column in the gump. **Save** writes the
node and rebuilds it, so its tier progress starts again; **Delete** removes the
node and everything it spawned, after a confirmation. Saves are queued and land a second or so later, so
pressing Save twice in a hurry is harmless.

## Cautions

- `[JsonReload` and `[JsonSave` point in opposite directions. Reload takes the
  file's version; Save takes the shard's version. Pick deliberately.
- `[MigrateSpawns` and `[BuildWorld` replace the database with the XML migration's
  output. Everything hand-authored since the last migration - entry counts,
  added nodes, tuned delays - is lost. Route, patrol, named route and arrival
  fields are kept on matching nodes on the same map, and route nodes that XML does
  not name are kept; if the XML moves a route node to another map, the old route
  is skipped with a console notice. Map name spellings such as `Tokuno Islands`
  and `Tokuno` count as the same map. A scratch `[MigrateSpawns <folder> <file>`
  still writes XML-only output.
- To see a migration without that risk, add two paths:
  `[MigrateSpawns Spawns scratch/migrated.json` writes the result to the second
  path and leaves `Spawns/all_spawns.json` alone. A relative path starts at the
  shard's own folder. A folder typo fails the command and prints the reason; it
  does not fall back to the live database.
- `[BuildWorld` stops the world while it works. The shard does not tick until the
  command ends, so nothing moves and no timer fires. On a Raspberry Pi 5 it took
  73 s, and 64 s of that was the world build; on an x64 Linux server it took
  38 s, 24 s of it the world build. Run it when nobody is playing.
- If somebody edits the file while the shard is running, saving is blocked rather than silently overwriting it. Read the file and
  decide which copy wins.
- `[` commands do not work at the server console window. `[JsonReload` typed
  there prints the console's own help and does nothing; type it in game as staff.
- `[SpawnRespawnAll confirm` resets tier progression, so a dungeon halfway up its
  tiers starts again from the first one.
- `[SpawnPurge confirm` deletes world creatures. Read the dry-run list first.
- A node that fails to place its population ten times in a row gives up and goes
  quiet, so an underwater node or one aimed at a deleted template stops burning
  attempts. The flag is runtime only: a restart, or `[JsonResetNode <nodeId>`,
  gives it a fresh chance.
- Delete Node (Full) takes the node and everything it currently owns with it.
  Removing a node from the file by hand is the other case: `[JsonReload` leaves
  its proxy and its creatures in the world and says so on the console, and
  `[SpawnAudit` lists those creatures; nothing removes them automatically.

## Need the internals?

How placement, ownership, saving and the respawn queue work is in
`../Engineering/spawn-engine.md`.
