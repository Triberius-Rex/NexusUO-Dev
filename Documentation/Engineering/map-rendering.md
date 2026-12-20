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
2. Windows with client data: the original GDI+ art renderer.
3. Everything else: the radar renderer.

The flat terrain renderer remains as a fallback for hosts with no client data at
all, and is the only one that needs nothing from `radarcol.mul`.

## Caches

The renderers write into `SpawnMapRenderer.CacheDirectory`:

- art: `<facet>.v2.png`
- radar: `<facet>.v1.radar.png`
- terrain: `<facet>.v2.terrain.png`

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

## Verification

- **Run on a Linux host:** the wrong colours appeared there, and the
  `radarcol.mul` block rule was checked against renders from that machine. This is
  one of the parts of the Linux port with runtime evidence attached to it;
  `linux-portability.md` records the others.
- **Run on Windows:** the radar path (`NEXUSUO_MAP_RENDERER=radar`) reproduces the
  same output here, and it is the path Linux selects by default, so the two
  agree by code path as well as by observation.
- **Not recorded:** which client data set or facet the Linux comparison was
  rendered from, and no date — so this cannot be re-run from this document alone.
  The art renderer is Windows-only by construction (`ArtData` returns "no art"
  elsewhere), so it has never been exercised on Linux and never will be.
- **Changed 2026-12-10:** both art readers now loop on the read result instead of
  trusting one `Stream.Read`. `ArtData.LoadStatic` closes the stream and returns
  `null` when the entry is shorter than its index length says, which the caller
  already treats as "no art". `FileIndex` stops at end of file and leaves the
  rest of the index zeroed, as before; it does not throw. This removed the two
  `CA2022` warnings. Built, not rendered: no truncated `.mul` has been fed to the
  renderer to see the `null` path, so that branch is untested at runtime.
