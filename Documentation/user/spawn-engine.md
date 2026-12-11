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
`invasion-spawners.md`.

## The control matrix

The matrix opens on the node and shows the node's own settings at the top.

| Field | What it does |
| --- | --- |
| Min Delay [Secs] / Max Delay [Secs] | The band a replacement is queued in after a death, in seconds. A 30/120 node brings its creatures back somewhere between thirty seconds and two minutes. |
| Progressive Mode | Turns the node into a tiered node. See "Progressive nodes" below. |
| Spawn Radius | How many tiles around the node point the node may place creatures and items. |
| Home Range | How far a creature may wander from the tile it spawned on. |
| Node Total | The most the node holds at once. 0 keeps one per entry, which is the old behaviour. A number turns the node into a pool: that many alive, chosen from the entries by their Weight. |
| Relative | Tick it to add Spawn Radius on top of Home Range, so the creature roams the spawn circle plus the range instead of the range alone. |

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
`0` means "no total", which is what every node has today. A positive number is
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
| `[MigrateSpawns [<folder> <file>]` | Administrator | **Destructive** with no arguments: rebuilds `Spawns/all_spawns.json` from the XML files in `Spawns/`, undoing hand edits. With a folder and a file it writes to that file instead, so you can read the result before touching the live database. |
| `[BuildWorld` | Administrator | **Destructive.** Migration, then reload, then `[CreateWorld`. |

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
- **Copy Node**, in the editor under the entry table, copies the node you have open.
  After you press it, each click on the map makes one new node with the same entries,
  radius, delays and kind. Each copy has its own id, keeps its own creatures and
  restocks on its own. The mode stays on, so you can cover a whole area one click at a
  time; press Copy Node again, or close the editor, to stop. The node you copied does
  not change.
- **Density** toggles a heat map of where nodes are concentrated, **Regions**
  draws the region boundaries, and **Export Regions** writes the per-region node
  files under `Spawns/regions/`. `spawn-regions.md` covers what those mean.
- Clicking a pin selects it, double-clicking opens the node editor.

Map gestures work with mouse, touch and pen: drag to pan, wheel or pinch to zoom,
drag a pin to move the node. A pan or pinch never places a node by accident.

The editor sets the node's radius, node total, delays in seconds and the
progressive flag, and edits the entry table with Template, Min, Max, Weight, Tier,
Stack and Kills columns.
Kills is the same number as the Advance column in the gump. **Save** writes the
node and rebuilds it, so its tier progress starts again; **Delete** removes the
node and everything it spawned, after a confirmation. Saves are queued and land a second or so later, so
pressing Save twice in a hurry is harmless.

## Cautions

- `[JsonReload` and `[JsonSave` point in opposite directions. Reload takes the
  file's version; Save takes the shard's version. Pick deliberately.
- `[MigrateSpawns` and `[BuildWorld` replace the database with the XML migration's
  output. Everything hand-authored since the last migration - entry counts,
  added nodes, tuned delays - is lost.
- To see a migration without that risk, add two paths:
  `[MigrateSpawns Spawns scratch/migrated.json` writes the result to the second
  path and leaves `Spawns/all_spawns.json` alone. A relative path starts at the
  shard's own folder. A folder typo fails the command and prints the reason; it
  does not fall back to the live database.
- `[BuildWorld` stops the world while it works. The shard does not tick until the
  command ends, so nothing moves and no timer fires. On a Raspberry Pi 5 it took
  73 s, and 64 s of that was the world build. Run it when nobody is playing.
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
