# Spawn regions

## Purpose and the problem it solves

On OSI a region was easy to identify: server lines stitched the map together, and
you felt the hand-off as you crossed one. NexusUO has no such lines, so "where is
this spawn?" was answered by guessing at coordinates or remembering where a
boundary happened to be. That guess is exactly what a content creator has to get
right, because a spawn node, a quest's visit objective, an event's collection
scope and a spawn step's location all ask for the same thing: a place with a
name the shard agrees on.

This system makes the shard's own answer visible and gives it to the editor:

- the spawn manager draws every region boundary on the map, with the region name
  and the bottom-left corner's `x,y` on the outline, so an author reads the
  number instead of estimating it;
- the spawn database can be split into one file per region, so a facet's content
  can be read, reviewed and handed over region by region instead of as one
  macro-level file.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnRegions.cs` | Region geometry (`Shape`), per-region node counts (`Snapshot`), the regional export (`Export`) and the slug rule |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnWebApi.cs` | `GET /api/spawn/regions` and `POST /api/spawn/regions/export` |
| `Server/Crucible/Pages/spawn-manager.html` | The `Regions` and `Export Regions` buttons, the overlay canvas, the boundary and label drawing |
| `Server/Region.cs` | The authority being read: `Region.Find`, `Region.Area`, `Name`, `Parent`, `Priority`, `IsDefault`, and the `Region.Regions` registry |

## How it works

### The authority

A node is filed under the region the shard itself reports for the node's centre:
`Region.Find(definition.Location, map)`. That is the same call a visit objective,
a quest's region check and an event's collection scope resolve through, and the
same parent-chain walk `IsPartOf` uses, so the boundary on the map and the region
a document validates against cannot drift apart.

Nothing is recomputed from geometry here. `Region.Area` is a `Rectangle3D[]`, so
a region with several rectangles is drawn as several rectangles, and a region
whose area is empty (a script-registered region that only overrides behaviour)
is not offered as a boundary at all - no point can resolve into it, so drawing it
would be a lie.

The geometry is authored in `Data/Regions.xml`: one `<Facet>` per map, with
`<region>` elements carrying `<rect x y width height>` areas (and nested regions
for child areas). `Region.Load()` reads that file during `Core.Setup`,
`LoadRegions` builds each `Region` from its XML element (so `Region.Area` is the
`Rectangle3D[]` the file declares), and `Region.Register()` puts the region into
`Region.Regions`, into `Map.Regions` and into its sectors' `RegionRects`. That
last step is what `Region.Find` answers from, and `Region.Find` is also what
`Region.cs:1174` uses to raise `EventSink.OnEnterRegion` - the hook
`Scripts/Custom/RegionBanner/RegionBannerCore.cs` listens to. Overlay, quest region
checks and the in-game region banner therefore read one set of regions; if the
banner fires, the registry is populated, and if the registry is empty the banner
cannot fire either.

Outlines come from the `Region.Regions` registry - every `Region` adds itself there
in `Register()` - filtered by `region.Map == map`. That is the same set a map's own
`Map.Regions` dictionary holds, without depending on that dictionary having been
filled for the facet. The registry is then filtered again by empty area and by
`IsDefault`, and node counts are assigned with `Region.Find`.

### The per-map cache

`Describe` walks `Region.Regions` - the shard-wide registry, a few thousand
entries once houses, quest regions and event regions register - and builds a
bounding box per region. That walk does not depend on the spawn database, and the
page asks again on every map select and page load, so the result is cached per
map in `SpawnRegions.Cache`.

A cached snapshot is served only when both of its inputs still match:

- `Region.Regions.Count` at build time. A house, a quest region or an event
  region registering or leaving changes the count, which retires the entry
  without a hook in each of those systems.
- a signature of the map's node positions (`Signature`): the node's `x` and `y`,
  which is all `Describe` reads off a definition to file it. A save, move, create
  or delete changes it, so a node moved across a boundary cannot leave a stale
  count behind.

The cache holds the whole `Snapshot`, node counts included, so a hit does no
`Region.Find` per node either. `Snapshot.Cached` marks a hit; it drives the
console line only and is not part of the response. The handler prints its
`[SpawnWebApi] Regions ...` line on a build and stays quiet on a hit, so a page
left open does not fill the console.

The page does **not** poll this endpoint. Its four second `window.setInterval`
(`spawn-manager.html:2598`) refreshes the character and player markers only;
`loadRegions` runs from `loadMap`, so picking a facet or reloading the page is
what asks the shard again. The **Regions** button redraws from `state.regions`
and never sends a request, so clicking it is not a way to see a new line.

A region that changes shape without changing the registry size is not seen, which
is the one case the two keys cannot cover: no such path exists in the tree today -
`Region.Load` runs during `Core.Setup` and `Register`/`Unregister` are the only
writers - and a restart clears the cache anyway.

### `/api/spawn/regions?map=<name>`

Answers a `Snapshot` for one map:

```
{ map: { name, width, height },
  defaultRegion: "Felucca",
  unnamed: 29,
  wilderness: 412,
  regions: [ { name, parent, priority, isDefault, nodes,
               x, y, width, height, rects: [ [x, y, w, h], ... ] } ] }
```

- `x, y, width, height` is the bounding box of every rectangle, which is what the
  label is anchored to.
- `nodes` is how many of that map's definitions report the region, using the same
  rule the export uses, so the number in the label and the number of nodes in
  the file agree.
- The map's default region is reported once as `defaultRegion` and left out of
  `regions`. Its area is the whole facet, so drawing it would only put a border
  around the map.
- `wilderness` counts nodes whose region is the default one (or nothing), i.e.
  the nodes that land in `_wilderness.json`.
- `unnamed` counts regions that declare an area but no `name` attribute - 29 under
  Trammel, e.g. `<region type="CrystalField">`. They are skipped: there is nothing
  to label and no file to file them under, and `region.Name` as a dictionary key
  threw `ArgumentNullException`, which failed the whole request with
  `Regions Trammel failed` until they were filtered out. Nodes whose `Region.Find`
  answers an unnamed region count as `wilderness` and export to
  `_wilderness.json`.
- The handler logs one line per request,
  `[SpawnWebApi] Regions <map>: N shapes, W unregioned nodes, default '<name>'`,
  so an empty overlay can be told apart from a failed request without a debugger.
  The line is printed when the snapshot is built and not on a cached answer; see
  "The per-map cache" above.
  An exception inside `SpawnRegions.Describe` is caught, logged with its stack and
  returned as `{ error }` rather than a bare 500, and the page shows that message.

### `POST /api/spawn/regions/export?map=<name>`

Writes `Spawns/regions/<map>/`:

- one `<region-slug>.json` per region, holding that region's `SpawnDefinition`
  records in the same shape and indentation the database uses
  (`JsonSerializerOptions { WriteIndented = true }`, PascalCase members, no
  naming policy - the settings `JsonSpawnerEngine.ForceSaveDatabase` uses);
- `_wilderness.json` for nodes in no named region;
- `_index.json` naming the map, the write time, the node total and every file
  with its region name and node count.

The export is regenerated, not merged: every `*.json` in the target directory is
deleted before writing, so a renamed or removed region cannot leave yesterday's
file behind looking current.

### The overlay

`spawn-manager.html` keeps the boundary drawing in viewport space, exactly like
the density heat map: `applyView` sets the stage transform and then calls
`drawHeat()` and `drawRegions()`, and both redraw from `state.view`
(`translate(x, y) scale(scale)`), so panning and zooming move the outlines with
the map image without re-rendering them server-side.

`drawRegions` strokes each region's rectangles with a dashed amber line, and
draws the label at the bounding box's bottom-left corner:
`"<name>  <x>,<y>"`, clamped into the viewport so a corner that has scrolled off
screen still shows a readable label. The label carries the bottom-left corner's
world coordinates, because that is the pair an author types into a step, a quest
or a collection region.

The same endpoint feeds the event editor's **Facet** and **Regions** picker, so
the names a season can be scoped to are the names this map draws: an author picks
a region off the map and gets the string `Region.IsPartOf` will match later. The
picker asks per facet, because a region belongs to exactly one map. See
`Documentation/Engineering/event-engine.md` section Collection.

## Decisions

- **The split is a derived mirror, not a second database.** Making
  `Spawns/regions/*.json` authoritative was rejected: `[BuildWorld` and
  `[MigrateSpawns` regenerate `Spawns/all_spawns.json` from XML and undo hand
  pruning by design, and every node save, move and delete in the spawn manager
  would have to lock and rewrite the region file it belongs to. A mirror keeps
  one writer, keeps those commands honest, and is regenerated on demand.
- **Region.Find on the node centre, not the nearest region or radius overlap.**
  A node near a border must belong to exactly one file, and the shard must agree
  with the file; `Region.Find` is that answer. Nearest-region and
  overlaps-several-regions rules were rejected because they disagree with what
  the shard reports for a player standing on the node.
- **The default region is not drawn.** It covers the facet, so its "boundary" is
  the map edge and it would hide the regions that matter. Its nodes are still
  counted, as `wilderness`.
- **Slug filenames.** `Britain Sewers` becomes `britain-sewers.json`, so the path
  is safe on every platform and stable across renames of case and punctuation.
  The original name lives in `_index.json`.
- **Labels are drawn at a fixed size.** Scaling text with the map made labels
  unreadable when zoomed out and gigantic when zoomed in; the outline carries the
  scale, the text carries the name.

## Verification status

- **Built, not run.** `dotnet build NexusUO.sln` to
  `%LOCALAPPDATA%\Temp\nexusuo-regions-fix`: **0 errors, 0 warnings** (the only
  warning is `NETSDK1194`, which the out-of-tree `-o` flag itself emits).
  `spawn-manager.html`'s inline script was extracted and bundled with
  `bun build` - it parses, which is a syntax check only.
- **The first live run drew nothing.** With `Regions` active on Trammel at a
  whole-facet zoom the overlay was blank: no outlines, no labels. Ruled out by
  reading, not by running: the drawing transform is the same
  `state.view.x + world * scale` the density heat map uses; the canvas paints
  above the stage (no `z-index` anywhere in the page, and the canvas follows the
  stage in DOM order); `Data/Regions.xml` does carry a Trammel facet with `rect`
  areas; and the running shard's binaries (`Scripts.dll`, 03:14) postdate
  `SpawnRegions.cs` (02:25), so the route was compiled in. What was **not**
  established is what the endpoint answered: `/api/spawn/regions` returns
  `401 Not signed in` to an unauthenticated probe, so the response has never been
  read.
- **What changed in response.** The enumeration moved from `map.Regions.Values` to
  the `Region.Regions` registry filtered by `region.Map`; the handler logs its
  shape count and returns `{ error }` instead of a bare 500; and the page reports
  the outcome instead of swallowing it - an empty answer reads "No region
  boundaries for <map> (the shard returned none)", a failed request reads
  "Regions unavailable: <message>". The page change is live on refresh (the markup
  is read per request); the rest needs a rebuild and restart.
- **The loader's guard did not look where the loader looked.**
  `Region.Load()` tested `File.Exists("Data/Regions.xml")` relative to the process
  working directory, then loaded
  `Path.Combine(Core.BaseDirectory, "Data/Regions.xml")`. Nothing in the tree sets
  the process directory, so a shard started from any folder other than its own
  returns early and registers **no** regions for **every** facet, while everything
  else keeps working because it resolves paths from `Core.BaseDirectory`. That is
  consistent with `regions: []` from a shard that plainly has region definitions.
  `Load()` now builds the path once and uses it for both the check and the load,
  and prints `done (N registered)` - or `none - region lookups will fall back to
  the map default` - so the console states whether the file was read and what came
  out of it. This has not been run; the console line is the check.
- **The overlay is confirmed drawing.** The real cause of the empty overlay was
  the null region name described below: `Data/Regions.xml` carries 29 Trammel
  regions with no `name` attribute, `Region.Load` reads the name as non-mandatory,
  and `byName[region.Name]` threw `ArgumentNullException`, so the handler never
  built a snapshot and the page was told there were no regions. With unnamed
  regions skipped, the outlines and labels draw on Trammel (reported after the
  fix). **Still unverified:** no label's `x,y` has been walked in game, **Export
  Regions** has not been run, and the 29 unnamed regions are confirmed only by the
  endpoint's `unnamed` count, not by looking at the places they cover.
- **Run on 2026-12-10, after the per-map cache.** The shard was rebuilt to the
  root (0 errors, 0 warnings), restarted, and the owner signed in with the spawn
  manager open on Trammel with **Regions** on. It printed
  `[SpawnWebApi] Regions Trammel: 389 shapes, 31 unnamed regions skipped, 1085
  unregioned nodes, default '(none)'` and one line for Malas, then nothing for
  twenty-one minutes while the page stayed open - the page then polled
  `/api/spawn/regions` every four seconds and every one of those requests was a
  cache hit. `[GameThread]` read
  26 crossings and 45.1 ms for the first minute (the cold build of both facets)
  and `30 crossings, 0.2 ms` for five of the refresh minutes, with one
  `24 crossings, 5.3 ms` and one `12 crossings, 1.4 ms` in between.
  **Not verified:** no per-request timing exists, so the 0.2 ms is the whole
  minute of crossings - `/status` tokens, regions, nodes, character and player
  polls - not the regions request alone; and no node was moved or saved during
  the run, so the signature check that retires the cache on a node change never
  took its miss path.
- **Run on 2026-12-10, the invalidation path.** The page does not poll this
  endpoint: `loadRegions` runs from `loadMap` only, and the **Regions** button
  redraws from `state.regions` without a request. So the owner moved pins and
  then picked the facet again. Four pins moved on Trammel, and the next line read
  `Regions Trammel: 389 shapes, 31 unnamed regions skipped, 1085 unregioned
  nodes` - the same counts, because all four landed in the open map, but a fresh
  line, so the cache had retired the old answer and rebuilt. One more pin was
  dropped inside a named region on Tokuno and the facet was picked again, and the
  handler printed `Regions Tokuno: 7 shapes, 2 unnamed regions skipped, 426
  unregioned nodes` against 427 for the same map before the move: one node left
  the wilderness and now counts under its region, and the cache served the new
  numbers. That is the miss path taking both of its keys. `[GameThread]` read
  48.5 ms over 48 crossings for the minute that held the moves and the rebuild;
  each move also respawns its node and queues a spawn database save, so that
  minute is not the region walk alone. The Tokuno pin was moved back afterwards
  (`Moved node '1a377508-e6d1-44c3-a0ab-41f037c6795f' to (295, 476, 32)`) and the
  four Trammel pins were kept. The Tokuno entry in the cache still holds 426
  until the next Tokuno request, which is how the cache is built: invalidation is
  a comparison on read, not a push on write, so nothing is rebuilt until someone
  asks. That next request was not made, so the return to 427 has not been seen.
- Two mistakes were made and repaired during the build and are recorded here
  because they shaped the file: an editing pass ran twice and duplicated every
  inserted block in `spawn-manager.html` and the `REGIONS` section of
  `SpawnWebApi.cs`; the duplicates were removed and the build above is what
  proves the files are now single-copy and consistent.

- **Region list panel, 2026-12-19 (not yet built or tested).** Turning
  **Regions** on now shows a panel under the map that lists every region on the
  current facet with its node count, highest first, plus the count outside any
  region. It reads the same `/api/spawn/regions` answer as the overlay. Not
  seen in a browser.

## Known gaps

- **The mirror is read-only.** There is no per-region edit or save path: nodes are
  still edited in the spawn manager, which writes `all_spawns.json`. Loading a
  regional file back would need the same write path the database uses and a rule
  for moves across a boundary.
- **Export is one map at a time.** There is no "export every facet" button and no
  scheduled regeneration, so a mirror goes stale the moment a node moves.
- **Overlapping regions all draw.** Child and parent regions are stroked
  together; there is no hide-by-priority or click-a-region-to-isolate control,
  and a map dense with sub-regions (dungeon levels, house regions) reads busy.
- **A region with no area is never drawn and never matches.** A script-registered
  region that only overrides behaviour carries no rectangles, so there is nothing
  to stroke; and because `Region.Find` reads the sector rectangles, it can never
  return such a region for a point either. A node there files under the region
  that encloses it, or `_wilderness` - which is what the shard would report too.
- **A region with no name attribute is skipped too.** It has geometry, but there is
  no label to put on it and no file name to give it; its nodes are counted as
  wilderness. Showing it would mean inventing a name from the type and area index.
- **Region names are not unique across facets.** `Moongates` exists on more than
  one facet and the API answers per map, so a season that names a region without
  a `map` matches every facet with that name. `Documentation/Engineering/event-engine.md`
  records the consequence for collections.
- **The event editor's facet list is fixed** to the six playable facets in
  `event-engine.html`. A new map means editing that list as well as this system's
  `MapNames`, and the picker would otherwise offer a facet with no regions.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
