# Wanda decoration scenes

## Purpose and the problem it solves

Wanda is a ClassicUO plugin that stages decorations in the client only: the
items appear in the world on that one screen, the shard never hears of them, and
the plugin saves the set as a JSON file. Wanda has one build: `Wanda.zip` for
the `net472` x64 launcher/bootstrap (`Wanda.dll`). The plugin is the design
tool; it is described in **The plugin** below. The rest of this page is the server half.
`seer-plugin.md` keeps the older Spike plugin and the history of the hook and
packet work that led to Wanda.

The problem it solves is the shelf between the two. A scene built in the client
must reach the shard as checked data, and the shard must not trust the file as
it arrives, because the client and the plugin are on the player's machine.

The answer is one upload page. A Seer account signs in to the WebUX, opens
**Wanda**, picks the JSON file the plugin saved, and uploads it. The shard
parses it, checks every number, writes its own canonical copy to
`Encyclopedia/decorations/<id>.json`, and records the change in the content
audit. The upload is the gate for the whole feature: the plugin checks no access
level, and a leaked copy of `Wanda.dll` lets a player build to their heart's
content on their own screen and do nothing more.

Because of that split, a shard can distribute `Wanda.zip` to players as a
utility for testing home designs and decorations. The plugin is client-only and
safe to hand out. The WebUX page and `/api/wanda/` stay at Seer and above
(`WebSessions.LabMinimumAccess`), so a player who has the plugin still cannot
upload, place, remove or delete a scene, and cannot change shard content.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Wanda/WandaScene.cs` | `WandaItem` and `WandaScene` models; `WandaScenes.TryParse` (reads the Wanda file), `Validate` (range checks), `Serialize` (the stored shape), `Save`, `Delete`, `All`, `Load`, `Facets`, `IsValidId`, `PathOf` |
| `Scripts/Crucible/Frameworks/Wanda/WandaApi.cs` | `IKestrelApi` for `/api/wanda/`: `list`, `document`, `save`, `delete`, `place`, `remove` |
| `Scripts/Crucible/Frameworks/Wanda/WandaPlacements.cs` | `WandaPlacement` (one placement and its window) and `WandaPlacements`: `TryPlace`, `TryRemove`, `Initialize` (load, adopt orphaned items, reconcile, 5-second scan), `AdoptOrphans`, `MapForFacet`, `Overview`, `Describe` |
| `Scripts/Crucible/Frameworks/Wanda/WandaCommands.cs` | `[Wanda list\|place\|remove` at Seer |
| `Server/Crucible/Pages/wanda.html` | The upload page: file picker, scene id and name fields, Place a Scene form with an optional window, a required scene dropdown that shows one saved scene at a time with its placement state, View, History with Restore, Remove and Delete, and the read-only Scene Viewer |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `case "/wanda"` maps the page; `RequiredAccess` names `/wanda` and `/api/wanda/` at `WebSessions.LabMinimumAccess` |
| `Server/Crucible/Core/ContentAudit.cs` | `Kinds` gains `decoration`, so a save keeps a history snapshot and writes an audit line |
| `Server/Crucible/Frameworks/Kestrel/Modules/CrucibleJournal/HistoryApi.cs` | Its kind list message names `decoration` |
| `Server/Crucible/Pages/*.html` | The sidebar entry **Wanda** under Creation, in the 18 pages that carry the sidebar |
| `Desktop/Seer Plugin/InClient/` (outside this repo) | The plugin source, built for net472 as `Wanda.dll`: `Engine.cs`, `Stage.cs`, `Batch.cs`, `Art.cs`, `Packets.cs`, `Bundled.cs`, `InClient.csproj` |
| `Encyclopedia/decorations/<id>.json` | The stored scenes (the folder is created on the first upload) |
| `Saves/Wanda/placements.json` | Placement state: scene id, who and when, schedule window, `Active` flag, item serials |

## How it works

### The file Wanda saves

Wanda writes version 2 of its own format (`Stage.Write` in the plugin):

```json
{
  "Version": 2,
  "Saved": "2026-12-14 20:30:31",
  "Items": [
    {
      "Facet": 1,
      "Serial": 400000001,
      "Graphic": 3648,
      "Hue": 1150,
      "X": 1000,
      "Y": 2000,
      "Z": -5
    }
  ]
}
```

`WandaScenes.TryParse` matches field names without case, so the plugin's
`Graphic` and the stored shape's `graphic` both read. `Serial` is the plugin's
staging id and is ignored. `Version` and `Saved` are ignored; the shard stamps
its own upload time. Trailing commas and comments are accepted so a hand-edited
file still reads.

### The stored document

The shard never copies the upload. `WandaScenes.Serialize` writes one canonical
shape, indented, CRLF, ASCII, one line per item, and that is what lands in
`Encyclopedia/decorations/`:

```json
{
  "version": 1,
  "kind": "decoration",
  "id": "midsummer-fair",
  "name": "Midsummer Fair",
  "uploadedAt": "2026-12-15T03:00:00Z",
  "uploadedBy": "account-name",
  "items": [
    { "facet": 1, "graphic": 3648, "hue": 1150, "x": 1000, "y": 2000, "z": -5 }
  ]
}
```

It follows the other Encyclopedia documents: lower camel case, a `kind` tag of
its own, the id repeated inside the file.

### The limits the upload is held to

| Rule | Limit |
| --- | --- |
| Items per scene | 1 to 2000 (`WandaScenes.MaxItems`) |
| Document size | 512 K characters, checked before parsing |
| Request body | 1 MiB (`WandaApi.MaxBodyBytes`) |
| Scene id | `^[a-z0-9][a-z0-9_-]{1,63}$` (`WandaScenes.IsValidId`) |
| Name | 80 characters; the id when left out |
| `facet` | 0 to 255, required; `-1` is refused |
| `graphic` | 1 to 65535 |
| `hue` | 0 to 65535 (`Hue` may be left out and reads as 0) |
| `x`, `y` | 0 to 65535 |
| `z` | -128 to 127 |

A refused upload answers `400` with one sentence naming the item and the value,
for example `Item 3: facet -1 is out of range (0-255). Save the scene again in
Wanda so each item records the facet.` Nothing is written and nothing is
snapshotted on a refusal.

### The routes

- `GET /api/wanda/list` returns every stored scene: `id`, `name`, `items`,
  `facets` (sorted, for example `1, 4`), `uploadedAt`, `uploadedBy` and
  `revision` (the `ContentAudit.Revision` hash of the file).
- `GET /api/wanda/document?id=<id>` returns the stored file as text, with its
  `name` and `revision`, for the page's viewer. It reads the file and nothing
  else, so it stays on the web thread.
- `POST /api/wanda/save` takes `{ "id": "...", "name": "...", "document": "..." }`
  where `document` is the text of the Wanda file. The id is lowered and trimmed.
  The file path is `Path.Combine(WandaScenes.Directory, id + ".json")`; the id
  pattern has no `.`, `/` or `\`, so the name cannot leave the folder.
- `POST /api/wanda/delete?id=<id>` removes a scene. Like save, it needs the
  `X-Content-Revision` header to match the file on disk.

Both writes check the revision first with `ContentAudit.Matches`: a new id must
arrive with an empty revision, and an existing id must arrive with the revision
the list showed. A mismatch answers `409` with the current revision, and the
page reloads its list. The page sends the revision of the scene it found in its
list under the same id, which is what makes "upload again to replace" work
without a separate confirm.

After `WandaScenes.Save`, the route takes a `ContentAudit.Snapshot` (taken
before the write), writes the audit line with kind `decoration` and action
`create` or `save`, and answers with the new revision in `X-Content-Revision`.
Delete snapshots, deletes and records `delete`.

`save` and `delete` both refuse with `409` while the scene is placed in the
world, so the stored document and the placed items cannot drift apart: remove
the scene first.

- `POST /api/wanda/place` takes `{ "id": "...", "start": "", "end": "" }`.
  Both timestamps empty places the scene now with no expiry. Both set (UTC,
  ISO from the page's local picker) schedules a one-off window. One set and the
  other empty is refused.
- `POST /api/wanda/remove?id=<id>` deletes every item the placement created and
drops the placement record. A scheduled scene that has not opened yet is
cancelled the same way.
- `GET /api/wanda/list` adds `placement` to each row that is placed:
`state` (`placed` or `scheduled`), `scheduled`, `start`, `end`, `items`,
`placedBy`, `placedAt`; it is `null` for a scene that is not placed.

### The page

`wanda.html` reads the picked file in the browser with `File.text()`, fills the
id from the file name (lower case, runs of other characters become `-`), and
shows a preview line from a client-side parse (`N items on facet ...`). That
preview is a convenience only; the server validates the document again.

**Saved Scenes** is a required dropdown filled from `/api/wanda/list`, with one
option per scene, `Name (id)`, and a placeholder `Choose a scene...`. The page
shows the card of the chosen scene only: name, id, item count, facets, upload
line, placement state, and the View, Remove and Delete buttons. Nothing is
rendered until a scene is chosen, so the page stays the same size with 5 scenes
or 500. A count line above the dropdown says how many scenes are stored. After
a delete the selection resets to the placeholder; after a remove it stays on the
scene, which still exists. Delete asks for a browser `confirm` first.

Each scene card also has **View**. It fetches `/api/wanda/document?id=<id>` and
shows the stored file in the read-only **Scene Viewer** panel below the list,
with the scene name, id, item count and facets above it. The text is set with
`textContent`, so the document is shown as it is and never rendered as HTML.
**Close** hides the panel. The viewer reads the shard's copy, not the file the
browser uploaded.

### The gate

`RequiredAccess("/wanda")` and `RequiredAccess("/api/wanda/*")` return
`WebSessions.LabMinimumAccess` (Seer), beside the Lab, quest and event
builders. `HideInaccessibleLinks` then removes the sidebar entry for a lower
rank, and a typed address gets a `302` to `/` (the API gets `403`).
`WandaApi.HandleAsync` repeats the level check, like `ScriptIndexApi`, so the
endpoint is not open if it is reached another way.

### Placing a scene

`WandaPlacements` turns a stored scene into world items and takes them out
again. It reads only the shard's copy: `WandaScenes.Load(id)` opens
`Encyclopedia/decorations/<id>.json` and validates it again before anything is
built. No route or command accepts item data, and none takes a map.

**The facet picks the map.** `WandaItem.Facet` is the number the client sends in
the `0xBF 0x08` map-change packet, which is the map's `MapID`: 0 Felucca,
1 Trammel, 2 Ilshenar, 3 Malas, 4 Tokuno, 5 TerMur. `MapForFacet` scans
`Map.Maps` for a non-`Internal` map whose `MapID` matches. One scene can hold
items on several facets, so one command or button places all of them, wherever
the caller is standing.

**All or nothing.** Before an item is created, every item's facet must have a
map on this shard and its x and y must fall inside that map's width and height.
One refusal cancels the whole placement and names the item, for example
`Item 3: facet -1 has no map on this shard (0 Felucca, 1 Trammel, ...)`. If an
exception occurs mid-creation, the items already built are deleted before the
refusal returns.

**Ground and height.** `WandaPlacements.CheckGround` compares each item's z
with the tile beneath it: the land's average z and the highest land or static
surface at that tile. An item may sit up to `MaxBelowGround` (20) tiles below
the land and up to `MaxAboveSurface` (60) above the highest surface; outside
that range the whole placement is refused and names the item and the surface
values. The ceiling leaves room for several house floors, because a house
floor is not a static tile.

**Items.** Each item is a plain `Item(graphic)` with the scene's `Hue` and
`Movable = false`, moved to `(x, y, z)` on the facet's map. It saves with the
world like any other item. The serials of the items a placement created are
kept in `Saves/Wanda/placements.json`, so removal deletes exactly those items
after a restart or a world save without scanning the world. `AutoSave.HeldFolders`
keeps `Saves/Wanda` across the save rotation, so the file survives every
automatic save and restart. If the file is missing while the scene's items are
still in the world, `AdoptOrphans` at boot matches every stored item to a plain,
immovable, visible ground item with the same facet, position, graphic and hue; a
complete match recreates the placement record and writes it back, so the page
lists the scene as placed and Remove works. A partial match is left alone.
`AdoptOrphans` runs only when `placements.json` is absent, so a normal boot
with the file present skips the world scan.

**Windows.** An unscheduled placement is created immediately and stays until it
is removed. A scheduled placement carries a start and an end in UTC, the same
shape as a one-off spawn node's window: the items go in when the window opens,
and when it ends the scan deletes them and drops the placement record, so a
dated scene cleans itself up with no follow-up command. A window that starts in
the future records `Active = false` and no serials; the scan fills it at the
start. A placement whose window ended while the shard was down is cleaned up at
boot without putting anything in the world.

**The scan.** `WandaPlacements.Initialize` runs at `[CallPriority(1600)]`: it
loads the state file, adopts any scene whose items are in the world without a
record, reconciles the state against the world, then starts a timer that
checks the wall clock every five seconds (`ScanSeconds`, the same interval as
the spawn engine's `ScheduleWatcher`). Reconcile drops serials that no longer
resolve to a live item; when none of a placement's items are left (a restored
save, for example) it places the scene again. Each tick handles an open window
that has no items yet, an unscheduled placement that lost its items, and an
expired window (delete items, drop record, write state, log one line).

**Threading.** The world work runs on the game thread. `place` and `remove`
use `GameThread.Run`; `list` reads the placement state through it as well;
`[Wanda` commands already run there. `save` and `delete` use it for the placed
check.

**Commands.** `[Wanda list` prints every stored scene with its placement state
and window. `[Wanda place <id> [start end]` places a scene; `start` and `end`
are local time in one token each, for example `2026-12-20T18:00` or just
`2026-12-20`, converted to UTC before the call. `[Wanda remove <id>` takes it
out. All three are registered at `AccessLevel.Seer`, the same rank as the page.

**Page.** The **Place a Scene** form picks a stored scene and optionally a
window with two local-time fields (converted to ISO UTC in the browser, the
same as the spawn manager). Each saved scene card states whether it is placed
or scheduled, and a placed scene offers **Remove** beside **Delete**.

State file shape:

```json
{
  "Version": 1,
  "Placements": [
    {
      "SceneId": "testscene",
      "SceneName": "Test-Scene",
      "PlacedBy": "account-name",
      "PlacedAt": "2026-12-15T04:00:00Z",
      "Scheduled": true,
      "ScheduleStart": "2026-12-20T18:00:00Z",
      "ScheduleEnd": "2026-12-27T23:59:00Z",
      "Active": false,
      "Serials": []
    }
  ]
}
```

## The plugin: Wanda.dll

The plugin is the client half: one `net472` x64 build, a single managed
`Wanda.dll` loaded by the net472 bootstrap `ClassicUO.exe`. It draws the panel
through the `OnDrawCmdList` hook using delegates resolved by reflection. The
newer client's `cuo.dll` is .NET 10 (NativeAOT), but when the native `Install`
lookup fails it falls back to that same net472 bootstrap loader
(`Assembly.LoadFile` plus `Assistant.Engine.Install`), so `Wanda.dll` runs there
too. The plugin draws inside the game window, not as a gump or overlay; staged
items are injected into the client's own inbound packet queue, so only that
client draws them and nothing is sent to the shard.

### Source layout

The source sits outside this repository in `Desktop/Seer Plugin/InClient/`.

| File | Owns |
| --- | --- |
| `InClient.csproj` | single target `net472`, x64; assembly and file name `Wanda`, version 0.0.1; company `The Forging`; SPDX GPL-3.0-or-later, Copyright (C) 2026 NexusUO; embeds the UltimaSDK and its three .NET support libraries from `lib/` inside `Wanda.dll`; `<None Remove="lib\**" />` keeps SDK DLLs out of assembly candidate files; no reference to `cuoapi.dll` or the client |
| `Engine.cs` | `Install` (namespace `Assistant`, the entry the bootstrap calls), the 33-field `PluginHeader` copy, reflection hooks for `OnDrawCmdList`, `OnWndProc`, `OnPlayerPositionChanged` and `OnPacketSendRecv`, `WndCallback` (mouse and keys), `PollKeys` (F10), `DrawCallback`, `Inject` / `OnPacketOut` / `OnPacketRecv` (facet from `0xBF 0x08`), `Search` for the number field, `Log` to `%TEMP%\wanda.log` |
| `Stage.cs` | the staged item list, target cursor requests, add / move / delete / next, save and load, `SaveFolder`, the default file `inclient-staged.json` |
| `Batch.cs` | the panel drawn as a command list: 10 by 8 grid of 53 pixel cells (the old 48 pixel layout scaled up 10%), tabs, footer buttons, number field, labels, hit tests, drag, show / hide |
| `Art.cs` | `Files.SetMulPath`, `Hues.GetHue` and `Ultima.Art.GetStatic` through the embedded UltimaSDK; art pixels for the grid |
| `Packets.cs` | the injected packets: `0x1A` below `0x4000`, `0xF3` at and above it, `0x1D` delete, `0x6C` target cursor |
| `Bundled.cs` | loads the embedded `Assistant.Ultima.dll` and the three support libraries (`System.Memory`, `System.Buffers`, `System.Runtime.CompilerServices.Unsafe`) from memory, so each plugin folder stays free of loose SDK DLLs |
| `lib/` | `Ultima.dll` built for net472 from UOFiddler commit `5146bcff…` (version 4.3.2, Beerware), plus `System.Memory.dll` 4.6.3, `System.Buffers.dll` 4.6.1 and `System.Runtime.CompilerServices.Unsafe.dll` 6.1.2 |
| `LICENSE`, `THIRD-PARTY-NOTICES.txt` | GPL-3.0 text and the Beerware, ClassicUO BSD-2-Clause and .NET MIT notices; both files are in `Wanda.zip` |

**Licensing:** the plugin is `GPL-3.0-or-later` (Copyright (C) 2026 NexusUO).
The six `.cs` files and `InClient.csproj` carry SPDX headers; `LICENSE` and
`THIRD-PARTY-NOTICES.txt` ship in the source folder and in `Wanda.zip`. The
embedded `Assistant.Ultima.dll` was rebuilt from `polserver/UOFiddler` commit
`5146bcff60cf69c469797165279b340ef3e0a6a8` (version 4.3.2, Beerware) and no
longer comes from the unlicensed `uoinfusion/ultimasdk` fork. The three support
libraries are MIT. The `PluginHeader` declaration follows ClassicUO's
`Plugin.cs` (BSD-2-Clause). The notices file carries all four notices.

### Install

Use `Wanda.zip`. The ClassicUO launcher and its bootstrap `ClassicUO.exe` run on
.NET Framework 4.7.2, and that bootstrap loads plugins with `Assembly.LoadFile`
and `Assistant.Engine.Install`. The newer client's `cuo.dll` is .NET 10
(NativeAOT), but it falls back to the same net472 bootstrap loader when the
native `Install` lookup fails, so `Wanda.dll` runs there too. There is no net10
package; the net10 target and `Wanda-net10.zip` were removed on 2026-12-20.

1. **Normal install:** in the ClassicUO launcher, choose **Import Plugin** and
   pick `Wanda.zip` from the NexusUO root folder. The launcher unpacks
   `Wanda.dll` into the selected shard profile's plugin folder and adds it to
   that profile.
2. Manual fallback: copy `Wanda.dll` from `Wanda.zip` to
   `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll`, then add the full path to
   the profile's `plugins` array in
   `Documents/ClassicUO/settings_<profile>.json`, or use **Add Plugin** in the
   launcher.

```json
"plugins": [
  "C:\\Users\\you\\Documents\\ClassicUO\\Data\\Plugins\\Wanda\\Wanda.dll"
]
```

Put no extra DLL in that folder: the launcher tries every DLL in `Data/Plugins`
as a plugin. That is why the SDK travels inside `Wanda.dll`, with no loose
SDK DLLs. **Import Plugin** rejects a bare DLL (`seer-plugin.md` records that
failure for Spike), so the manual path uses the folder and the profile entry.

3. Restart ClassicUO. `%TEMP%\wanda.log` should show `install, header at 0x...`,
   `OnDrawCmdList type Plugin+OnDrawCmdList` and `bundled: Ultima 4.3.2.0 loaded
   from resources`.

The plugin has no access check. A copy of the plugin lets a player stage items
on their own screen only; the upload page is the door to the shard (see **The
gate**).

### Panel and controls

- The panel opens near the top right and is shown by default. **F10** toggles
  it; the key is read from SDL's keyboard state once a frame while the game
  window has focus, because key events and the hotkey callback do not reach the
  plugin in this client.
- The title strip above the grid is a drag handle. The panel is kept inside the
  window and rebuilt only when the window size changes.
- Two tabs: **art** (10 by 8 cells, 53 pixels each, one page of 80 art ids from
  `0x0E00` to `0xB55F`, skipping ids with no art) and **hues** (80 hues per page,
  0 to 2999). Hue 0 keeps the art's own colours.
- The whole panel is scaled 10% from the first layout: cells are 53 pixels instead
  of 48, the panel is 530 by 569 pixels (was 480 by 516), and the footer buttons,
  gaps and footer strip labels scale with it (`TitleHeight` 26, `ControlHeight` 119,
  label font 13.2 pixels). `Bake` scales each art sprite up by 1.1 with nearest
  neighbour pixels into its 53 by 53 cell, so the art is larger as well as the box.
  Grid borders stay one pixel wide so the cells stay crisp.
- The footer has the page arrows, a number field, **stage**, **next**, **del**,
  **sel**, the six move buttons **X- X+ Y- Y+ Z- Z+**, and **save**, **save as**,
  **load**, **new session**. Click the number field, type a decimal id or `0x`
  hex id and press Enter to jump to it.
- Clicking the panel takes the press and its release, so a panel click cannot
  answer a game target; the rest of the screen passes through to the game.

### Staging and the facet

**stage** asks for a target cursor (`0x6C`, injected into the client's inbound
queue). The click reply comes back on the outgoing hook and `Stage.Add` puts the
item at that tile with the chosen art and hue. The new item becomes selected. Each
item gets a serial from `0x40000001 + 100` upward and is shown by injecting
`0xF3` (art `0x4000` and above) or `0x1A` (below `0x4000`) into the same queue.

**Shift+F10 wipes the set.** `Engine.PollKeys` reads F10 once a frame; with
Shift down it calls `Stage.Wipe`, which injects one delete per staged item,
empties the list, clears the selection and drops a waiting cursor. The panel
redraws with `staged 0`. Nothing goes to the shard, and no file is written.

**Shift keeps the cursor up.** When a placement lands while either Shift key is
down (`Engine.ShiftHeld`, read from `SDL_GetModState`), `Stage.Target` calls
`Engine.WantStageCursor`, so the same art and hue cursor comes up again on the
next mouse move. Each click calls `Stage.Add` and gets a new serial, so every
copy is a separate staged item and the move buttons act on the selected one
only. Without Shift the cursor closes after one placement, as before.

**sel** asks for a target cursor again; the click picks the staged item by
serial, or the nearest staged item within two tiles. **next** steps through the
list without the shard. **del** injects `0x1D` for the selected serial only.
**X / Y / Z** move the selected item; the client is told the old serial is gone
and the same serial is at the new tile.

**The facet is recorded per item.** `Engine` watches the shard's `0xBF 0x08`
map-change packet and keeps the map id as `0..5` (Felucca, Trammel, Ilshenar,
Malas, Tokuno, TerMur) or `-1` before the first one arrives. Each staged item
stores that facet. The injected item packet has no facet field, so the client
draws every staged item on the map it is on; an item staged on another facet is
drawn on the current map anyway, and the file keeps the recorded facet. A file
read by **load** gets the current facet only when it has no `Facet` line (an
older file); otherwise it keeps the number in the file.

### Save, load and new session

**save** writes the default file `inclient-staged.json` in the plugin folder
(`Data/Plugins/Wanda/`), with no dialog. **save as** opens `SaveFileDialog` and
**load** opens `OpenFileDialog`; both run on their own STA thread so the game
keeps running, and the chosen path is handled by `Stage.Pump` on the game
thread. **load** adds the items to the set and does not clear it first; every
loaded item gets a fresh serial, because each client run hands out the same
serial numbers again.

**new session** calls `Stage.NewSession`. When the active set has unsaved
changes (`Stage._dirty`, set by `Add`, `Move`, `Delete` and `Load`, cleared by a
successful `Write`, `Wipe` and `StartNewSession`), a `MessageBox` on its own STA
thread asks Yes/No/Cancel through `PromptNewSession` and `Pump`. **Yes** opens
Save As; a successful save starts the new session, while cancel or a failed
write stays in the current session. **No** starts the new session without
saving. **Cancel** does nothing. A session that is already saved starts the new
session at once.

`StartNewSession` moves the current items to a private `Retained` list. They
stay on screen, but they are no longer counted, selected, saved, moved or
deleted with the active session. The active set becomes empty, the selection
clears and a waiting cursor is dropped. The chosen art and hue stay, so the next
part can start at once. The button writes no file itself. **Shift+F10**
(`Stage.Wipe`) still deletes every item on screen, both active and retained. A
scene holds at most 2000 items, so a larger build is split into parts: save
part 1, press **new session**, build part 2, and repeat. Upload and place each
file as its own scene; together they can exceed 2000 items.

`Stage.Write` writes version 2 (see **The file Wanda saves** above): CRLF, two
spaces in, one object per item with `Facet`, `Serial`, `Graphic`, `Hue`, `X`,
`Y`, `Z`. The footer line says `saved N to <file>` or `loaded N from <file>`,
and any change to the staged set clears that note.

The plugin does not upload. The saved file goes to the Wanda page by hand, and
the page checks it again before storing it.

## Decisions

- **One scene card at a time, behind a required dropdown.** Rejected: a list of
  every stored scene. The list grows with the content, so a shard with hundreds
  of scenes would send a page of hundreds of cards, each with buttons, for a
  task that touches one scene. The dropdown keeps the page the same size, and
  the placeholder makes the choice explicit instead of showing an arbitrary
  first scene.

- **The upload is the gate, not the plugin.** Rejected: a level check in the
  plugin, or a server packet that tells the client the character's level. A
  client-side check cannot be trusted, and it would put a new packet in the
  protocol for nothing: a copy of Wanda is harmless while nothing it builds can
  reach the shard, and the only door to the shard is this page. That is also
  why the plugin can be given to players as a home design test tool while the
  page stays at Seer and above.
- **The shard writes its own copy.** Rejected: store the uploaded bytes as
  sent. The stored shape carries `kind`, the uploader and a UTC stamp, and one
  serializer owns the bytes, so a hand edit, an upload and a future editor all
  read and write the same document.
- **The id comes from a form field, checked by pattern.** Rejected: use the
  uploaded file's name. A name from the client is how a write leaves the folder;
  the pattern leaves no character for a path in it.
- **`facet` is required and `-1` is refused.** Rejected: default a missing facet
  to "wherever the item is placed". The shard does not know which map the scene
  is for, and the facet recorded at staging time is the whole reason the plugin
  writes one per item.
- **Ranges are checked before the write.** Rejected: let the placement code
  clamp or skip bad values. Placement should read a document the shard wrote,
  so every value is in range once the upload has passed.
- **No `GameThread.Run` in the document routes.** `list`, `save` and `delete`
  work on files and the audit log; only the placed checks and the placement
  routes cross the queue, where the world is read or changed.
- **`decoration` is a `ContentAudit` kind.** Rejected: write the file with no
  audit line. Every other content save goes through `ContentAudit`; the kind
  gives the upload a history copy and the Journal a row, and `/api/history`
  accepts `kind=decoration` for free.
- **One route, one API prefix, named like the others.** `/wanda` and
  `/api/wanda/` sit beside `/event-engine` and `/api/events/`; the sidebar
  entry is the only menu change.
- **The facet is the map key, not a placement parameter.** Rejected: a map
  argument on place, or dropping the scene near the staff member. The plugin
  already records the facet per item, and that number is the map's client
  `MapID`; one scene can span facets and one command works everywhere. A facet
  with no map is refused rather than guessed.
- **Serials in a state file, not an item subclass or a world scan.** Rejected:
  a custom `Item` type and a sweep over `World.Items`. A plain `Item` saves with
  the world; the serial list survives restarts and lets removal delete exactly
  what placement created, even after players drop other things nearby. The
  boot-time `AdoptOrphans` scan is only a recovery path for a lost state file;
  normal removal still uses the stored serials.
- **One-off windows, not repeats.** Rejected: the spawner's repeat rules. The
  ask is a date range with cleanup at the end, which is the spawner's one-off
  case with the same start/end semantics. A repeat could be added later without
  changing the state file, because the window is already a pair of fields.
- **Save and delete refuse while placed.** Rejected: silently removing a
  placement on delete, or leaving old items in the world after a re-upload.
  The stored document and the world stay in step; removing is explicit.
- **Refuse the whole scene on one bad item.** Rejected: skip bad items and place
  the rest. Placement is all or nothing, and the upload validation already
  holds ranges, so a refusal here means the map layout does not fit the scene.
- **New session keeps the old items on screen and out of the count.** Rejected:
  delete the old items or hide them. The old items stay visible as a guide for
  the next part, held in `Stage.Retained` and left out of the count, save, load
  and selection. Only Shift+F10 wipes them with the active set. The button
  keeps the chosen art and hue and drops a waiting cursor. The 2000-item scene
  limit stays: larger builds are split into scenes and placed together.
- **Unsaved sessions prompt before a new session.** Rejected: save silently or
  always ask. A clean session starts at once. An unsaved one gets a Yes/No/Cancel
  message box: Yes opens Save As and starts only after a successful save, No
  starts without saving, Cancel stays. The message box and Save As run on their
  own STA thread like the other file windows, and `Stage.Pump` acts on the
  answer on the game thread.
- **Placed items are plain world items.** They are not static tiles; they keep
  the movement flags of their own art, so an impassable graphic blocks
  movement and a walkable one does not. They cannot be picked up
  (`Movable = false`) and are removed only by Remove, expiry or deleting them
  in game.

## Verification status

- **A stored scene exists, 2026-12-15.** `Encyclopedia/decorations/testscene.json`
  is on disk in the stored shape: 8 items on facet 1, name `Test-Scene`,
  `uploadedBy` `Cron949`, uploaded at `2026-12-15T03:27:13Z`. That is the shape
  `WandaScenes.Serialize` writes, so the upload route produced it; the upload
  itself was not watched.
- **Built, 2026-12-14.** The shard was stopped through `shutdown.request`
  (saved, exited, request file removed), then `dotnet build NexusUO.sln` gave
  0 warnings, 0 errors. The shard was started again afterwards and was listening
  on 2593, 5000 and 5001.
- **Parsing and validation, run against the built `Scripts.dll`.** A throwaway
  net10 console in `%TEMP%` (deleted after the run) called `WandaScenes` and
  passed all 21 checks: a Wanda v2 file parses with its `Facet`, `Graphic`,
  `Hue`, `X`, `Y`, `Z` values intact; the stored document re-parses, is CRLF and
  is ASCII; `Facets` gives `1, 4`; facet `-1`, graphic `0`, hue `70000`,
  `z 200`, an empty `Items`, a missing `Items`, non-JSON text and a string
  graphic are all refused; the id rules refuse `../x`, `Bob` and `a`; `PathOf`
  stays inside the folder.
- **Run, unauthenticated, against the restarted shard.** `/wanda` answered `302`
  to `/login?next=%2Fwanda`; `/api/wanda/list` answered `401` with
  `{"ok":false,"error":"Not signed in.","login":"/login"}`; `/login` answered
  `200`. After an API call that builds the discovered API list, the shard's
  output had no `[Kestrel] Could not create API [WandaApi]` line.
- **User-run check, 2026-12-15:** the user reported that save and load in the
  client and import (upload) and load on the WebUX page work. That run covers
  the upload flow, the stored document and the page's file flow; this session
  did not watch it and read no log from it.
- **Scheduled placement from the page, user-run, 2026-12-15:** the user loaded
  a scene JSON on the page, scheduled a future run with a five-minute
  duration, saw the items appear in the world at the start of the window and
  saw them gone after five minutes. This covers the page's Place form and the
  scheduled start and expiry path, not only the command route.
- **Not verified:** a replace, a delete and the 403 for a lower rank were not
  seen. The selection reset after a delete, the Remove button on a placed
  scene and History restore for `kind=decoration` are untested.
- **Placement, 2026-12-15.** See the placement build and run notes below.

### Placement

- **Built, 2026-12-15:** `dotnet build NexusUO.sln` after `WandaPlacements.cs`,
  `WandaCommands.cs`, the API routes and the page change gave 0 warnings and
  0 errors; the shard was restarted and its log showed no `[Wanda]` error. No
  `[Wanda] ... placement(s) restored` line appeared because
  `Saves/Wanda/placements.json` does not exist yet, which is the expected
  state before the first placement.
- **Run, unauthenticated:** `/api/wanda/place`, `/api/wanda/remove` and
  `/api/wanda/document` answer `401` without a session; `/wanda` still answers
  `302` to `/login`.
- **Viewer, 2026-12-15:** the `document` route and the View button were added
  and built with 0 warnings and 0 errors. The route was only checked
  unauthenticated (`401`); the panel, the button and the text it shows have not
  been opened in a browser.
- **Scene dropdown, 2026-12-15:** the saved-scene list became a required
  dropdown with one card. This is HTML and JavaScript only, so no build was
  needed and the running shard serves it per request. The user replied "Much
  better" after the dropdown and Viewer change, so the page was seen by the
  user. This session did not open a browser itself; the selection reset after a
  delete is still unchecked.

### Plugin

- The plugin source was read on 2026-12-15 to write **The plugin**: `Wanda.dll`
  is `net472` x64, assembly `Wanda` 0.0.1, and `Engine.cs`, `Stage.cs` and
  `Batch.cs` hold the hooks, panel and file code described above.
- Earlier runs recorded in `seer-plugin.md` show the plugin loading in the
  client, the panel drawing, stage, move and delete working, and a second client
  seeing none of the staged items. The `Wanda` rename (DLL, install folder, log
  file) is recorded there as built and copied to `Data/Plugins/Wanda/Wanda.dll`.
- **User-run check, 2026-12-15:** the user reported that **save** and **load**
  work in the client. This session did not watch the launcher's **Import
  Plugin** step with `Wanda.zip` or the **save as** dialog itself; `Wanda.zip`
  is the owner's release copy in the root folder.
- **Shift repeat and Shift+F10 wipe, 2026-12-15:** `Stage.Target`, `Stage.Wipe`
  and `Engine` gained the Shift checks and the deferred cursor request, and the
  plugin built with 0 warnings and 0 errors. The user confirmed in the client on
  2026-12-15 that Shift+click repeat and the Shift+F10 wipe both work. The new
  `Wanda.dll` (209,920 bytes) was copied to `Data/Plugins/Wanda/Wanda.dll` and
  packed into `Wanda.zip` in the root folder.
- **New session button and unsaved prompt, 2026-12-17:** `Batch.cs` adds
  `ControlNew`, the **new session** button in row 2 after **load**, its quad and
  label; `Engine.cs` calls `Stage.NewSession`. `Stage.NewSession` prompts through
  `PromptNewSession` when `Stage._dirty` is set, then `StartNewSession` moves the
  active items to `Stage.Retained`; `Stage.Wipe` clears both lists.
  `dotnet build "../Seer Plugin/InClient/InClient.csproj"` gave 0 warnings, 0
  errors and produced `Wanda.dll` (212,480 bytes). The built DLL was copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` (same SHA-256), and
  `Wanda.zip` in the root folder was repacked with that DLL. The button, the
  message box, the Save As path, the retained items and Shift+F10 were **not
  seen in ClassicUO** in this session.
- **Grid and panel scaled 10%, 2026-12-15:** `Batch.cs` changed `CellSize` 48 to
  53, `TitleHeight` 24 to 26, `ControlHeight` 108 to 119, the footer button sizes
  and gaps to rounded 1.1x values, the label font 12 to 13.2 pixels and `Bake` to
  resample art at 110%. `dotnet build "../Seer Plugin/InClient/InClient.csproj"`
  gave 0 warnings and 0 errors. The built `Wanda.dll` (209,920 bytes) was copied
  to `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` (same SHA-256 as the build
  output) and packed as the only entry in `Wanda.zip`. The shard was not rebuilt
  because only the plugin source changed. The panel was **not opened in
  ClassicUO** in this session, so the new size, label fit and art pixels are not
  visually verified yet; restarting ClassicUO is needed to load the new DLL.
- **License headers, notices and Beerware SDK rebuild, 2026-12-20:** the Wanda
  plugin is now GPL-3.0-or-later. The six `.cs` files and `InClient.csproj` carry
  SPDX headers; `LICENSE` and `THIRD-PARTY-NOTICES.txt` were added to the source
  folder and packed into `Wanda.zip`. `InClient/lib/Ultima.dll` (196,608 bytes,
  SHA-256 `cb8f3882…`) was built for net472 from `polserver/UOFiddler` commit
  `5146bcff60cf69c469797165279b340ef3e0a6a8` (Beerware), with its three .NET
  support libraries. Local net472 adaptations: csproj retarget and System.Memory
  4.6.3; `Hash128` returns `Guid` (MD5) instead of `UInt128`; object locks;
  `ReadExactly` helpers; zlib via `DeflateStream` with header and Adler-32;
  span `GetString` uses `ToArray()`; `Math.Clamp`, `Random.Shared` and
  `Dictionary.TryAdd` helpers; `Art.Ramp` and its callers use `ushort[]` to match
  UOFiddler's `Hue.Colors`. `Bundled.cs` now embeds and resolves Ultima,
  System.Memory, System.Buffers and System.Runtime.CompilerServices.Unsafe from
  resources. `dotnet build "../Seer Plugin/InClient/InClient.csproj" -c Debug`
  gave 0 warnings and 0 errors; `Wanda.dll` is 450,560 bytes, SHA-256
  `60f89a70…`; `Wanda.zip` is 208,348 bytes, SHA-256 `40cebcc5…`, and holds
  `Wanda.dll`, `LICENSE` and `THIRD-PARTY-NOTICES.txt`. A net472 harness ran the
  new SDK directly on `artLegacyMUL.uop`: `Art.IsValidStatic(0x0E40)` true,
  `Art.GetStatic` 50x62 `Format16bppArgb1555`, `Hues.GetHue(0)` 32 `UInt16[]`
  colours. A second net472 harness with only `Wanda.dll` in its folder registered
  `Bundled` and called `Art.Load(0x0E40, 0)` through reflection: 12,400 bytes,
  50x62 pixels. **Not verified in ClassicUO:** the panel, hue colours and all
  client actions were not seen with the new build.
  `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` could not be replaced at
  that moment because ClassicUO had the file open; it was replaced after
  ClassicUO closed (see the next bullet).
- **Single-target net472 build, 2026-12-20:** the earlier dual target was
  dropped because the ClassicUO launcher/bootstrap is net472. `InClient.csproj`
  now targets only `net472`; the net10 branches and DNNE package were removed
  from `Engine.cs`, `Bundled.cs` and the csproj; `lib/net10/Ultima.dll` and
  `Wanda-net10.zip` were deleted; the notices lost the net10 and DNNE text.
  The shard was stopped through `shutdown.request`. Wanda
  `dotnet build "../Seer Plugin/InClient/InClient.csproj" -f net472 -c Debug
  -v q` gave 0 warnings, 0 errors. `Wanda.dll` is 450,560 bytes, SHA-256
  `4aca5377…`; `Wanda.zip` (repacked with `Wanda.dll`, `LICENSE` and the updated
  notices, 4,764 bytes, SHA-256 `d55fb98a…`) is 208,441 bytes, SHA-256
  `1468a170…`. The new `Wanda.dll`, `LICENSE` and notices were copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/`; the installed DLL matches the
  build output and `settings_Local.json` points at it. The shard was restarted
  (PID 24968, listening on port 2593). The 2026-12-19 21:57 session in
  `%TEMP%\wanda.log` shows the earlier net472 `Wanda.dll` loaded in the
  installed ClassicUO net472 bootstrap (`install, header at
  0xBF6C1FD9F0`, `OnDrawCmdList type Plugin+OnDrawCmdList`, `bundled:
  System.Memory`), built and drew its grid (`grid built for 2560x1369, setup 493
  commands`, `first draw with commands, call 1335`, `draw calls: 1800`) and
  handled `F10: the panel is off`. The panel's look was not reviewed visually,
  and the rebuilt DLL was not reloaded into a running ClassicUO yet.
- **Run in process:** a throwaway net10 harness against the built `Scripts.dll`
  passed 18 of 18 checks: `testscene.json` re-parses as 8 items on facet 1 and
  passes `Validate`; `FormatUtc` gives `2026-12-15T04:00:00Z` and `TryParseUtc`
  round-trips it and refuses empty and non-date text; `WandaPlacementState`
  round-trips through JSON with its `Serials` list; after
  `MapDefinitions.Configure`, `MapForFacet` returns Felucca, Trammel, Ilshenar,
  Malas, Tokuno and TerMur for 0-5 and `null` for 9, 255 and 127 (`Internal`).
  The world half (`Item` creation, serials, expiry delete) needs a live world
  and was not run from the harness.
- **Run, 2026-12-15, in the live world:** `Cron949` placed `testscene` with a
  window of 04:00 to 04:05 UTC. The log shows `scheduled ... by Cron949`, then
  `placed 8 item(s) for the open window` at the start, and at 04:05
  `window ended; removed 8 item(s) and dropped the placement`.
  `Saves/Wanda/placements.json` now holds an empty `Placements` list. The user
  saw the scene appear at the selected time and saw the items gone after the
  window ended, so the whole scheduled path is verified in the live world.
- **Items block movement as their art does, user-run, 2026-12-15.** While
  testing a placed scene, the owner saw that items whose art is normally
  impassable could not be walked through and behaved as they normally do in
  the client. This corrects an earlier note that said plain placed items never
  block movement.
- **Lost placement record recovered, 2026-12-17.** The owner reported that
  `jaildeco` (52 items on facet 1) stayed in the world but the Wanda page showed
  `Not placed.` after a restart. The cause was `AutoSave.HeldFolders` holding
  only `Crucible` and `Events`: the save rotation moved `Saves/Wanda` into the
  backup and did not copy it back, so `placements.json` was gone after the first
  save. `Wanda` was added to `HeldFolders`, and `AdoptOrphans` was added to
  recover a scene whose items are still in the world. `dotnet build NexusUO.sln
  --no-incremental -v q` gave 0 warnings, 0 errors. On the next boot
  `Saves/Wanda/placements.json` was recreated with `jaildeco`, `Active = true`
  and 52 serials; `/api/wanda/list` returned `placement.state = placed` and
  `placement.items = 52` for `jaildeco` and `null` for `testscene`. A
  `shutdown.request` save kept `Saves/Wanda/placements.json` live and in
  `Backups/Automatic/Most Recent/Wanda/`, with `Backups/Temp` empty; the next
  boot kept the file. The page's Remove button was not clicked in this session.
  A later review simplified `AdoptOrphans` to run only when the state file is
  missing and to use one count map per scene; it was rebuilt (0 warnings,
  0 errors) and the same boot check was run again: with `Saves/Wanda` removed,
  boot recreated `placements.json` (1411 bytes) and `/api/wanda/list` reported
  `jaildeco` as `placed` with 52 items; a `shutdown.request` save kept the file
  byte for byte and put a copy in `Most Recent/Wanda/`, and the next boot left
  the file byte for byte and the API state unchanged.
- **Not yet verified in the world before 2026-12-20:** `[Wanda list` and
  `[Wanda remove` output in game, the page's Remove button, and the
  save/delete `409` while placed. These needed a character in game or a
  signed-in Seer session; the live check below closes part of this list.
- **Live Seer check, 2026-12-20.** The shard was started on the current
  binaries and restored `jaildeco` as `placed` with 52 items. Signed in through
  `/api/auth/login` as `BuffyStaff` (`accessLevel` `Seer`). `/api/wanda/list`
  showed `testscene` with 8 items, `placement: null` and revision
  `8ddd2240951ff6d5`. `POST /api/wanda/place` with
  `{"id":"testscene","start":"","end":""}` and the page's `X-CSRF-Token`
  answered `200` with `placed: 8`, `state: placed` and `placedBy: BuffyStaff`;
  `Saves/Wanda/placements.json` gained the placement with 8 serials
  (`1073786313`-`1073786318`, `1073786323`, `1073786324`). A headless `probe`
  as Buffy Staff after `[go 1073786313` stood at `5448,1095` and the item list
  showed all 8 serials as plain ground items with the scene graphics and hues;
  the journal reply to `[Wanda list` read
  `testscene - Test-Scene [placed] 8 item(s) on facet 1`.
  `POST /api/wanda/delete?id=testscene` with the scene revision and CSRF token
  answered `409` with `This scene is placed in the world. Remove it before
  deleting it.` and `testscene.json` stayed on disk; without the revision
  header delete answered `409` with `This scene changed since the list was
  loaded...`. `POST /api/wanda/remove?id=testscene` (the route the page's
  **Remove** button calls) answered `200` with `removed: 8`; the shard log read
  `[Wanda] testscene: removed 8 item(s).`. After that `placements.json` held
  only `jaildeco`, `/api/wanda/list` showed `testscene` with `placement: null`,
  the headless probe at `5448,1095` listed `items in the update range (0)` with
  none of the 8 serials, the world item count fell from `171763` to `171755`,
  and `[Wanda list` read
  `testscene - Test-Scene [not placed] 8 item(s) on facet 1`. **Not verified:**
  the page was not clicked in a browser (the routes behind **Remove** and
  **Delete** were called with the page's CSRF token); the `[Wanda remove`
  command in game, a save refused with `409` while placed, and History restore
  were not run.
- **Ground check and history restore, 2026-12-19 (ground check run
  2026-12-20; history restore not tested).** `CheckPlaceable` now also calls
  `CheckGround` for each item (the height band above); the 2026-12-20
  placement of `testscene` passed it. The Wanda page has a **History** button
  per scene: it lists `kind=decoration` versions from
  `/api/history/versions`, and **Restore** reads the kept version through
  `/api/history/version` and posts it to `/api/wanda/save` with the scene's
  current revision. A placed scene must be removed before a restore, since the
  save route refuses it with `409`. Not seen in a browser or on a running
  shard.

## Known gaps and next step

- **A scheduled window is one-off.** There is no repeat rule or date rule yet;
  the window is placed once and cleaned up at its end. The state file already
  carries a start and an end, so a repeat field can be added without a
  migration.
- **The ground check is a height band, not an art fit.** `CheckGround` accepts
  the tile when the z lies between 20 tiles below the land and 60 above the
  highest land or static surface. It does not judge whether the item's art fits
  on that tile or whether a house floor exists there; a scene can still place
  an item where its art looks wrong.
- **Re-uploading a placed scene is refused.** Remove it, upload the new file,
  then place it again. The same goes for deleting it.
- **One placement per scene.** Placing the same id twice is refused; a scene
  cannot be shown in two places at once without a second saved copy under
  another id.
- **The list reads every file on each request.** Fine for scenes up to 2000
  items and tens of files; there is no index or cache.
- **Adoption needs every item to match.** If any item of a lost placement was
  moved or deleted, `AdoptOrphans` leaves the scene not placed; the remaining
  items then need to be deleted in game.
- **No paging or search** on the scene list.
- **Next check:** the `[Wanda remove` command in game, a save refused with
  `409` while a scene is placed, and the page's **History** and **Restore**
  buttons in a browser remain untested. The Seer place-and-Remove flow with
  `testscene` and the delete `409` passed on 2026-12-20; the scheduled window
  was seen working end to end before that.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.

## Build check (2026-12-20)

- The shard was stopped through an empty `shutdown.request`; `NexusUO.exe`
  exited and the request file was removed.
- `dotnet build NexusUO.sln -v q` gave 0 warnings, 0 errors.
- Wanda was built separately, not through `NexusUO.sln`: after removing the
  net10 target, `dotnet build "../Seer Plugin/InClient/InClient.csproj" -f
  net472 -c Debug -v q` gave 0 warnings, 0 errors.
- No unit tests or ClassicUO GUI runs were done for this check. The shard was
  started again after the build.
- The new net472 `Wanda.dll` and notices were copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/` (SHA-256 `4aca5377…`); `Wanda.zip`
  was repacked with the same three files (SHA-256 `1468a170…`).
