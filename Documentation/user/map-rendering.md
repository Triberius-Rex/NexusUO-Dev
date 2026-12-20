# The spawn map

**Who this is for:** staff planning or checking spawns on the web map, and anyone
wondering why its colours do not match the game.

## What the map is

The spawn manager draws a map of one facet with every spawn node pinned on it. The
pins, the radius rings and the editor beside them all come from the live spawn
database, so what you see is what the shard is running.

Open it at `/spawn-manager` (the address `/spawn` also works), from **Creation** in
the navigation. It needs a game account at **GameMaster** or above.

## Choosing a facet and reading the header

The **Map** drop-down at the top left lists the facets the shard offers. Picking
one loads its image, its nodes and its region outlines, and the status line ends at
`<facet> loaded.`. The node count sits to the right of the filter box.

## Navigating

| Action | Gesture |
| --- | --- |
| Pan | Drag the map |
| Zoom | Wheel on a mouse, or pinch on a touch screen |
| Open a node | Double-click (or double-tap) its pin, or single-click it to select |
| Move a node | Drag its pin to a new place, then check X/Y in the editor |
| Recentre | **Reset View** |
| Move your character | **Goto**, then click the map |

The hint under the map lists the same gestures. Pins are drawn at a fixed size, so
they stay readable when you zoom out; the radius rings scale with the map.

## The overlay legend

| Marker | Meaning |
| --- | --- |
| Spawn node | A normal node |
| Progressive node | A node whose tiers advance as its creatures are killed |
| Spawn radius | The circle the node spawns inside |
| Your character | Where your in-game character is standing |
| Other players (live) | Other characters currently in the world |

## Density

**Density** toggles a heat map. Each cell is weighted by how many spawn entries the
nodes in it carry, so the bright areas are where the most spawn work is concentrated
rather than simply where the most nodes are. It follows the filter: narrow the list
and the heat map redraws to match. Toggle it off when you want to see the terrain
underneath.

## Regions

**Regions** outlines the shard's own region boundaries, labelled where they sit, and
the status line reports `<n> regions, <m> nodes outside any region`. A node outside
every region is worth a look: region-based content, quests and collections will not
find it.

If the lookup fails the status says `Regions unavailable: <reason>` rather than
showing an empty overlay, so you can tell "no regions" from "could not read them".

**Export Regions** writes the nodes of the current facet into per-region files under
`Spawns/regions/<map>/` (for example `Spawns/regions/trammel/`) and reports how
many nodes went into how many files. It is a write to the project folder, not a
download.

## Goto

**Goto** arms a click-to-move mode: the next click on the map moves your in-game
character to that point. It refuses with `No character is in game to move.` when you
have no character logged in, so sign in to the game first if you want to use it.

## Filter, Add Pin, Refresh

- **Filter by spawn...** narrows the pins, the node count and the density map to
  matching nodes.
- **Add Pin** arms placement; the next click on the map creates a spawn node there
  with a radius of 10 and opens it in the editor. The empty node is written to the
  spawn database at once.
- **Refresh** re-reads the node list for the current facet.

## Loading and caching

The base image is rendered by the shard the first time it is asked for and written to
a cache file, so the first load of a big facet is slow: Trammel is roughly 7 MB and
takes 8-16 seconds. Later loads are served from that cache and are quick. The image
address carries the map's width, so a facet whose render changes size is fetched
again instead of showing a stretched copy.

An empty map is a rendering problem, not a permissions one: the shard log records the
cache directory it tried, the exact per-facet path, and a line saying no image could
be rendered.

## Why the colours differ from the game

The map follows the client's **minimap** colouring, not its world view. Each tile
takes its colour from the client's colour table for the land or static the tile
actually holds, which is why a forest reads green and a dungeon floor reads grey.

Two consequences worth knowing:

- Hued statics are drawn in their base colour. The client applies hue tables on top;
  the spawn map does not, so a dyed item or a hued wall looks unremarkable here.
- The portable radar render and the Windows art render do not draw the same
  picture: the radar render follows the client's minimap colour table, the art
  render draws from the game art, so fine detail differs between them. Only the flat
  terrain fallback, used when no client colours can be read, departs from both.

Operators can force a renderer with `NEXUSUO_MAP_RENDERER=art`, `radar` or `terrain`
before starting the shard. `terrain` needs no client data at all and is the flat
fallback for a host with none.

## When something looks wrong

| Symptom | Check |
| --- | --- |
| Blank map area | The shard log: cache path, per-facet path, "no image could be rendered" |
| Map loads but no pins | The filter box, then **Refresh**; then the node count |
| Regions empty | The status line says whether the lookup failed and why |
| Colours unlike the game | Expected for hued statics; see above |
| Pins in the wrong place | The facet's map size; a node's X/Y is in game coordinates |

## Need the internals?

Renderer selection, cache file names and the pixel-level history are in
`../Engineering/map-rendering.md`. The node editor beside the map is covered in
`spawn-engine.md`.
