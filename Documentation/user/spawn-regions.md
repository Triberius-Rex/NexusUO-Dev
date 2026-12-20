# Spawn regions

A region is the shard's own name for a place on the map. You need one whenever
something has to be scoped to an area: a spawn node's home, a quest's visit
objective, an event's collection scope, a spawn step's location. Guessing
coordinates is how that goes wrong; reading the boundary is how it goes right.

**Who this is for:** GameMaster and above. The region overlay and the export live
on the spawn manager page, which requires GameMaster.

## Where regions come from

Regions are loaded at startup from `Data/Regions.xml`: one facet per section, with
`<region>` entries carrying one or more `<rect x y width height>` areas. A region
can be nested inside another and can cover several separate rectangles. Nothing in
the overlay is recomputed - the outlines are the rectangles that file declares, and
the shard answers "which region is this point in?" from the same registry, so the
map, a quest and an event cannot disagree.

If the overlay comes up empty, check the shard console at startup. The region
line reads `Regions: Loading...done (N registered)`, or
`done (0 registered, none - region lookups will fall back to the map default)`
when nothing registered, or `Error: <path> does not exist` when the file is
missing.

## Reading the overlay

1. Open the spawn manager at `/spawn-manager` and sign in with an account at
   GameMaster or above.
2. Press **Regions**. The button toggles the overlay; press it again to turn it
   off.
3. Boundaries draw as dashed amber rectangles that pan and zoom with the map. Each
   one carries a label of the form `RegionName  x,y` at its bottom-left corner -
   that pair is the number you type into a step, a quest or a collection scope.
   Labels stay a fixed size and are kept on screen when their corner scrolls out of
   view.
4. A panel under the map lists every region on the current facet with its node
   count, highest first, and the count of nodes outside any region. Press
   **Regions** again to hide the overlay and the panel.

Three kinds of region are deliberately **not** drawn:

- the map's **default region** - it covers the whole facet, so its "boundary" is
  the map edge and it would hide everything that matters. Its nodes are counted as
  wilderness instead;
- regions with **no `name` attribute** - there is no label to put on them and no
  file name to give them (29 of these exist under Trammel);
- regions whose **area is empty** - behaviour-only regions registered by script,
  which no point can resolve into.

If the overlay is blank, or the page says "No region boundaries for <map>" or
"Regions unavailable: <message>", the shard returned nothing or the request failed;
the page says which.

## Counting nodes per region

While the overlay is on, a panel under the map lists every region on the current
facet with its node count, highest first, and the count of nodes outside any
region. The status line also reads `N regions, M nodes outside any region`. A
node counts for the region that `Region.Find` reports for its **centre** - the
same answer a player standing on the node gets - so a node just inside a border
counts for that side only and never twice. The same per-region counts are
written by **Export Regions** into `_index.json`.

## Exporting the database per region

**Export Regions** writes a copy of the current map's spawn database split by
region, to `Spawns/regions/<map>/`:

- one `<region-slug>.json` per region, for example `britain-sewers.json` for
  `Britain Sewers`;
- `_wilderness.json` for every node in no named region - the map's default
  region, or a region that was registered without a name;
- `_index.json` naming the map, the write time, the node total, and every file with
  its region name and node count.

The files are in the same shape and indentation as `Spawns/all_spawns.json`, so a
reviewer can read one region without opening a 10 MB file.

**The export is regenerated, not merged.** Every `*.json` in the target directory
is deleted before writing, so a renamed or removed region cannot leave a stale file
behind. Export one map at a time; there is no "all facets" button.

**It is a mirror, not a second database.** Editing a file under `Spawns/regions/`
changes nothing in game. The shard reads `Spawns/all_spawns.json`; edit nodes in
the spawn manager or in game, then export again if you need a fresh copy.

## Using region names in authoring

The names the overlay draws are the strings to use:

- a quest `visit` objective's region;
- an event collection scope's facet and regions (the event editor's picker is fed
  by the same endpoint);
- an event step's `x,y` location: read the numbers off the label rather than
  estimating them.

A region belongs to exactly one facet, and region names are **not unique across
facets** - `Moongates` exists on more than one map. When a scope names a region,
name its map too, or the scope matches every facet with that name.

## Limits worth knowing

- The mirror is read-only and goes stale the moment a node moves.
- Overlapping regions all draw at once; there is no isolate-by-region control, and
  a dungeon dense with sub-regions reads busy.
- There is no filtering of pins by region yet.

Need the internals? `../Engineering/spawn-regions.md`.
