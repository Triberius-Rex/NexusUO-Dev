# Spawn Map Rendering

The spawn manager shows a per-facet map image with spawn nodes overlaid. This
document covers how that base image is produced, and why the colours changed.

## Files

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnMapRenderer.cs` | Renderer selection, cache paths, diagnostics |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/RadarMapRenderer.cs` | Portable renderer using `radarcol.mul` |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/TerrainMapRenderer.cs` | Flat HSL fallback (no client data needed) |
| `Scripts/Crucible/Frameworks/SpawnEngine/Web/PngWriter.cs` | Dependency-free PNG encoder |

## What clients do

Ultima Online's own map display does not tint terrain by height or art; it reads a
per-tile colour table, `radarcol.mul`, indexing land tiles by id and statics by
`0x4000 + id`. `RadarMapRenderer` replicates that rule:

- choose the highest static; land wins when its Z is above the static top,
- 16-bit entries from `radarcol.mul` are 5 bits per channel, expanded to 8 with
  `(v << 3) | (v >> 2)`,
- write through `PngWriter` to a temp file, then `File.Move(..., overwrite)`.

`radarcol.mul` is located with `Core.FindDataFile`, so any configured data
directory works. If it is missing the renderer reports it and returns null.

## Renderer selection

`SpawnMapRenderer.SelectedRenderer` picks, in order:

1. `NEXUSUO_MAP_RENDERER=art|radar|terrain` — explicit override.
2. Windows: the original GDI+ art renderer.
3. Everything else: the radar renderer.

The flat terrain renderer remains as a fallback for hosts with no client data at
all, and is the only one that needs nothing from `radarcol.mul`.

## Caches

Both renderers write into `SpawnMapRenderer.CacheDirectory`:

- art: `<facet>.v2.png`
- radar: `<facet>.v1.radar.png`

`Report()` logs the cache directory, the full per-facet path it is trying and a
"no image could be rendered" line when every renderer declines, which is what to
check first when a map is blank. A Trammel radar render is roughly 7 MB and takes
8-16 s on first request; later requests hit the cache.

## Known divergences

- Hued statics are not hue-shifted in the radar render. The client applies hue
  tables on top; the spawn map does not, and this is accepted.
- The art renderer (Windows) and the radar renderer are not pixel-identical by
  design; the radar output matches the client's minimap colouring instead.
- `/api/spawn/map.png` requires an authenticated session, so render diagnostics
  are only visible in the shard log while signed in.

## History

The Linux/wrong-colour issue was not a channel-order or pipeline bug (a pixel
comparison matched the old pipeline at 99.93%). The old renderer tinted tiles by
height, which does not reproduce client colours at all. Reading `radarcol.mul`
and replicating the block rule fixed it.
