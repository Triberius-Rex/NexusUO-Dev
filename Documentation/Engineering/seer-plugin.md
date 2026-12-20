# Seer plugin — client-side decoration staging

**Status:** spike, not shipped. Source lives outside this repository, at
`C:\Users\tribe\OneDrive\Desktop\Seer Plugin\Spike\` (project `Spike.csproj`,
assembly `Spike.dll`), with the working plan in `spike-plan.md` beside it.

## Purpose and the problem

Staff place decorations with the normal game client. That writes statics, so a
mistake is a shard change, and a preview costs a world save. This plugin stages
decorations **client-only**: the items exist in the player's own client, carry
one EventID, save to local JSON, and only "Commit" sends them to the shard's
`Encyclopedia/decorations/`.

## File map

| File | Owns |
| --- | --- |
| `Engine.cs` | plugin entry `Assistant.Engine.Install`, header binding, hotkeys, staging and moving items, `SaveAll` / `LoadAll` for the JSON file |
| `Packets.cs` | packet builders and readers: `WorldItem` (`0x1A` and `0xF3`), `Delete` (`0x1D`), `TargetCursor` (`0x6C`), `ReadTargetReply` |
| `Overlay.cs` | the WinForms window that hosts the browser |
| `Browser.cs` | the art grid, the hue strip and every button, drawn with GDI+ |
| `Bundled.cs` | loads the embedded UltimaSDK from memory; registers the assembly resolver |
| `lib/Ultima.dll` | UltimaSDK built for net472; reads `artLegacyMUL.uop`, `hues.mul`. Embedded in `Spike.dll`, not shipped beside it |
| `Hook.cs` | `FindDelegate`, `FromPointer`, `ToPointer`, `Signature` for the callbacks the client calls |

The newer, separate `InClient` project became the **Wanda** plugin. It lives
outside this repository, in `Desktop/Seer Plugin/InClient`, and builds
`Wanda.dll`, installed at `Data/Plugins/Wanda/Wanda.dll`. `wanda.md` is its
current reference, including the single net472 build and the license files. The
table below keeps the earlier InClient file map; the source file names are
unchanged and `InClient.csproj` is still the project file:

| File | Owns |
| --- | --- |
| `InClient/Engine.cs` | `Install`, the header binding and the hooks, `WndCallback` (mouse and keys), `PollKeys` (F10), `DrawCallback` (the command lists), `Inject` / `OnPacketOut`, `Search`, `Key`, `Focus`, `Log` |
| `InClient/Batch.cs` | the drawn panel: layout constants, the quad chain, labels and their uploads, `ControlAt` / `InPanel` / `HitTest`, page and hue state, `SetField` / `SetFieldFocus` / `SetCaret`, `Shown` / `Toggle` |
| `InClient/Stage.cs` | the staged item list and its packets, target and select cursors, save / save as / load with their Windows file windows, `Info()` for the footer |
| `InClient/Art.cs` | the art grid: page, cell size, the texture of one cell |
| `InClient/Packets.cs` | the injected packets: world item, delete, target cursor |
| `InClient/Bundled.cs` | the embedded UltimaSDK, loaded from memory |
| `InClient/InClient.csproj` | net472, x64, and the `System.Windows.Forms` reference the file windows need |

## How it works

### Loading

Install: copy `Spike.dll` to `Data/Plugins/Spike/` and list it by **full path** in
the profile's `plugins` array in `Documents/ClassicUO/settings_<profile>.json`::

```json
"plugins": [
  "C:\\Users\\tribe\\OneDrive\\Documents\\ClassicUO\\Data\\Plugins\\Spike\\Spike.dll"
]
```

The launcher's **Import Plugin** button does not accept a bare DLL: it reports
`Failed to import plugin: undefined` and, on 2026-12-14, left the `Spike` folder
missing from `Data/Plugins`. Use **Add Plugin** with the DLL path, or the profile
entry above. Assembly metadata (`AssemblyTitle`, `Product`, `Description`,
`Version` 0.2.0) is set because a metadata reader reported `undefined` without it.

The client loads `Spike.dll` from `Data/Plugins/Spike/`.

### Where the header comes from

`cuoapi.dll` is not a black box and it is not the primary system. It is a tiny
helper assembly that holds the header struct and the delegate types, compiled by
assistant authors so that several plugins share one CLR identity. The real
definition is public source in the ClassicUO repository, and a plugin needs
neither the helper DLL nor a reference to the client.

| Source | What it is | Fields |
| --- | --- | --- |
| `src/ClassicUO.Bootstrap/src/Plugin.cs`, `struct PluginHeader` | the struct the bootstrap fills and hands to a plugin | 33 |
| `src/ClassicUO.Client/Network/Plugin.cs` | the same struct, private to the client; it reads `header.OnDrawCmdList` | 33 |
| `cuoapi.dll` shipped here, `CUO_API.PluginHeader` | the old helper assembly; 23 fields and a stop | 23 |
| `src/ClassicUO.Client/PluginHost.cs`, `HostBindings` and `ClientBindings` | the newer boundary: two structs of function pointers for a bridge plugin | 15 and 9 |

The file name moves between versions: the repository path for the loader is
`src/ClassicUO.Client/Game/Plugin.cs` in some trees and
`src/ClassicUO.Client/Network/Plugin.cs` in the copy on this machine. The struct
is the same in both.

The installed client is a bootstrap plus a client, not one program:

| File | Size | Runtime |
| --- | --- | --- |
| `ClassicUO.exe` | 213 KB | .NET Framework 4.7.2 (`ClassicUO.exe.config` says `v4.7.2`) |
| `cuo.dll` | 14.9 MB | .NET 10 (`TargetFrameworkAttribute`: `.NETCoreApp,Version=v10.0`) |
| `cuoapi.dll` | 30 KB | the 23-field helper |

Upstream `src/Directory.Build.props` sets `net10.0` for the client and the
bootstrap stays `net472`. **The plugin is loaded into the bootstrap**, so it runs
on .NET Framework and cannot see a single type from `cuo.dll`: that is why
`GameController` and `TargetManager` are out of reach, and why an earlier
paragraph here that said otherwise was wrong.

Three ways exist to talk to the header, and this plugin uses the third:

| Route | Suits | Used here |
| --- | --- | --- |
| Reference `CUOAPI.dll` at compile time | the old helper assembly, breaks with the header size | no |
| Declare the struct in the plugin, from the repository source | any plugin; no external DLL, no reflection | no, but it is the natural next step |
| Reference `ClassicUO.Client.dll` and build for `net8`/`net10` | a fork that loads the plugin inside `cuo.dll`; not this install | no |
| Read the header by field name, no external DLL | released clients, any `cuoapi` build | **yes** |

`Spike.csproj` names `cuoapi` only in a comment; it has no reference to it.
`Engine.FindHeaderType` scans the loaded assemblies for `CUO_API.PluginHeader`,
and `Engine.GetPointer` / `SetPointer` read and write fields by name. The
delegate types come from `Hook.FindDelegate(headerType, "OnPacketSendRecv")` and
`"OnHotkey"`, because a pointer cast to the wrong delegate type throws
`InvalidCastException`.

**The draw field exists.** Both repository copies of the struct list the same 23
fields as the old `cuoapi.dll`, then four more, then a draw slot:

```
OnRecv_new, OnSend_new, Recv_new, Send_new,
OnDrawCmdList, SDL_Window, OnWndProc, GetStaticData, GetTileData, GetCliloc
```

The bootstrap reads `header.OnDrawCmdList` and calls it through a
`[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int
OnDrawCmdList([Out] out IntPtr cmdlist, ref int size)`, and the client does the
same when it drives a bridge plugin. So the slot is public and documented, not a
mystery bit inside `cuo.dll`.

A plugin that reads by field name cannot see it, because the `cuoapi.dll` it is
handed stops after 23 fields. `Engine.DumpTail` therefore reads all 33 slots by
offset and logs each one, read only. The offsets come from
`Marshal.OffsetOf(typeof(FullHeader), name)`, measured 2026-12-14 on `net472`
x64 with a 264-byte struct:

| Slot | Offset |
| --- | --- |
| `ClientVersion` | `0x000` |
| `HWND` | `0x008` |
| `SetTitle`, the 23rd and last field of the old helper | `0x0B0` |
| `OnRecv_new`, `OnSend_new`, `Recv_new`, `Send_new` | `0x0B8`, `0x0C0`, `0x0C8`, `0x0D0` |
| `OnDrawCmdList` | `0x0D8` |
| `SDL_Window` | `0x0E0` |
| `OnWndProc` | `0x0E8` |
| `GetStaticData`, `GetTileData`, `GetCliloc` | `0x0F0`, `0x0F8`, `0x100` |

The log line per slot names the module a pointer falls in, or says `zero`,
`small number`, `window handle`, or `outside every module`.

**Read in a running client, 2026-12-14 08:55** (33 lines, `slot ...` in
`%TEMP%\spike.log`). The offsets fit exactly, and every slot holds what its name
says:

| Slot | Offset | Value | What it is |
| --- | --- | --- | --- |
| `ClientVersion` | `0x000` | `0x0700762E` | the version word |
| `HWND` | `0x008` | `0` | the bootstrap sets `HWND = hwnd_TODO`, an empty field in its source |
| `OnRecv`, `OnSend`, `OnHotkeyPressed` and the other plugin callbacks | `0x010` to `0x060`, `0x0B8`, `0x0C0` | `0` | slots the plugin fills; the dump runs before `SetPointer`, so they are still empty |
| `Recv`, `Send`, `GetPacketLength`, `GetPlayerPosition`, `CastSpell`, `GetStaticImage`, `RequestMove`, `SetTitle`, `Recv_new`, `Send_new`, `GetStaticData`, `GetTileData`, `GetCliloc` | `0x070` to `0x100` | `0x2B481AB3...` | real functions; they sit outside every module because they are `GetFunctionPointerForDelegate` thunks in heap memory |
| `Tick` | `0x0A0` | `0` | the bootstrap leaves it empty |
| `OnDrawCmdList` | `0x0D8` | `0` | **the plugin's own slot, so it is ours to fill** |
| `SDL_Window` | `0x0E0` | `0x2B4BE925820` | the real pointer the client passes; it is an `SDL_Window*`, not an HWND, which is why `IsWindow` said no |
| `OnWndProc` | `0x0E8` | `0` | the plugin's own slot |

So `SDL_Window` is real and usable, and `OnDrawCmdList` is not a host pointer to
read but a **callback slot to write**. `ClassicUO.Bootstrap` `Plugin.Load` builds
the struct with `SDL_Window = sdlWindow`, calls `Install`, and then reads back
`header.OnDrawCmdList`; `GetCommandList` calls it every frame, and the client's
`ProcessDrawCmdList` passes the returned list to `HandleCmdList`.

The cost of drawing is the format, not the slot. The list is a flat buffer of
commands with integer opcodes: `CMD_VIEWPORT` 0, `CMD_SCISSOR` 1, blend and
rasterize state 2 and 3, `CMD_SET_VERTEX_BUFFER` 6, `CMD_CREATE_TEXTURE_2D` 11,
`CMD_INDEXED_PRIMITIVE_DATA` 13, `CMD_SET_VERTEX_DATA` 15, and so on, with
resources kept in the host's `GfxResources` map. That is weeks, not days, and it
is the reason the overlay window came first.

**Can the panel live inside the client?** Yes, and the pieces are all in the
header we already hold:

| Need | Where it comes from | State |
| --- | --- | --- |
| paint into the frame | `OnDrawCmdList` at `0x0D8`, called by `GetCommandList` every frame | slot confirmed, format not written |
| art tiles as textures | `CMD_CREATE_TEXTURE_2D` (11) and `CMD_SET_TEXTURE_DATA_2D` (12) | not written |
| mouse position and clicks | `OnWndProc` at `0x0E8`: the bootstrap forwards every `SDL_Event`, which carries the coordinates; `OnMouse` only carries button and wheel | not written, not yet seen firing |
| window bounds | `SDL_Window` at `0x0E0` | confirmed filled |
| keys | `OnHotkeyPressed` | works today |

What changes is the panel itself: `Browser` paints with GDI+ and takes WinForms
mouse events, so both halves would be rewritten against the command list and the
SDL event. The art would go in as uploaded textures, not `System.Drawing`
bitmaps. Clicks must be answered with a non-zero return from the SDL event, or the
game also acts on them and the character walks.

A sensible first milestone is one filled rectangle in the game's top-left corner,
plus one log line per mouse click with its coordinates. That proves drawing,
placement and input together, before any of the grid is ported.

### Staging items client-only

The client is fed packets through the header's `Recv`, never `Send`: an
incoming `0x1A` with `0x40000000 | amount` as the count and bit 15 of `y` set
for hue creates an item, and an incoming `0x1D` removes it. Nothing reaches the
shard, so the world is untouched by construction.

The browser's **place** button asks for a target cursor (`0x6C`, 19 bytes,
position type). The client's reply is an outgoing `0x6C`, caught in the send
hook, and the item is placed on the clicked tile with the same serial for each
move.

### Interface: the overlay window only

Decided 2026-12-14, after the draw route was ruled out; the gump went away on
2026-12-14 once every control had a home in the browser window.

- **`Overlay.cs`**: a borderless WinForms window on its own STA thread,
  `TopMost`, `WS_EX_TOOLWINDOW`, fuchsia as `TransparencyKey`. A 500 ms timer
  places it against the client area's right edge using `GetClientRect` +
  `ClientToScreen`.
- **The browser holds every control**: the two pages, the paging buttons, the
  hue strip, place, select, del, next and the six X/Y/Z buttons.
- **Hotkeys** stay because a click on the game screen is easier than reaching
  for the window: F7 selects, F8 opens the browser and closes it on a second
  press (`Overlay.Toggle`), F9 deletes the selected item, F10 deletes every
  staged item.
- **No gump, and no `0xB1` reading.** The client disposed a gump on every button
  press (`Gump.OnButtonClick` ends with `Dispose()`), so a client-side toolbar
  had to be re-sent after each press. That whole layer is gone: `Gump.cs` was
  deleted, and nothing draws over the game from the client side any more.
- **Nothing is placed on login.** The early probe drew a line of five items to
  the north three seconds after login and removed it six seconds later. Login
  now only records the player position; an item exists only when the user
  places it.

### Art and hue source: UltimaSDK from `uoinfusion/ultimasdk`

Art and hues come from UltimaSDK, built from source for **net472** and shipped as
`lib/Ultima.dll` next to `Spike.dll`. `Browser.EnsureData` calls
`Files.SetMulPath(<UO folder>)` once, then `Art.IsValidStatic`, `Art.GetStatic`
and `Hues.GetHue`.

Why this fork and not the others (all tried, 2026-12-14):

| Source | Why not |
| --- | --- |
| `necr0potenc3/UltimaSDK` (`trunk`, `high-seas`) | No UOP support anywhere in the repo: `Art.cs` opens only `Artidx.mul`/`Art.mul`, and this client install has neither. |
| Prebuilt copies on this machine (UOFiddler 4.22.1, SeerSuite, `Scripts/Crucible/Frameworks/SpawnEngine/`) | .NET 10 builds referencing `System.Drawing.Common` 10, so a 4.7.2 plugin cannot load them. |
| ServUO `Ultima.dll` 2.0.0.0 | .NET Framework, but reads `.mul` art only, no `artLegacyMUL.uop`. |
| `uoinfusion/ultimasdk` **chosen** | Targets `netstandard2.0`, and `Art.cs` passes `artLegacyMUL.uop` to `FileIndex`, so it reads this install. |

**Shipping: one file.** The launcher opens every DLL in `Data/Plugins/Spike/` as a
plugin, so a loose `Ultima.dll` was reported as "not a valid plugin". The SDK is
now an embedded resource (`Assistant.Ultima.dll`, `Private=false` on the
reference) and `Bundled.Register()` loads it with `Assembly.Load(byte[])` from a
static call at the top of `Engine.Install`, before any method that names an
Ultima type is jitted. `AppDomain.AssemblyResolve` answers the same request if
the first load fails. The plugin folder holds `Spike.dll` and nothing else.

Build recipe (the clone sits in `%TEMP%`, it is not vendored): change
`Ultima.csproj` to `net472` and make the `System.Drawing.Common` package
netstandard-only, otherwise the net472 build still wants
`System.Drawing.Common 4.0.0.2` for its `Bitmap`. The result references only
`mscorlib`, `System`, `System.Drawing`.

**Rejected alternative:** a hand-written reader (UOP index, `CreateHash`, static
run decoding) was built and dropped once the SDK was proven. It disagreed with
the SDK on which art lives at an id (`0x4334` was 46x105 for the reader and
44x44 for the SDK), and the SDK is the code staff already trust.

### Why 0x1A is not used above 0x3FFF

`PacketHandlers.UpdateItem` (the `0x1A` handler) does this:

```csharp
if (graphic >= 0x4000)
{
    //graphic -= 0x4000;
    type = 2;
}
```

and `UpdateGameObject` turns `type == 2` into `item.IsMulti = true` plus
`item.Graphic = (ushort)(graphic & 0x3FFF)` (the `0x20` path even adds
`graphic_inc` for the same reason). So a `0x1A` with graphic `0x407D` draws the
**multi** `0x7D`: a whole structure, not art `0x407D`. That was the "art index is
off" bug of 2026-12-14, and it also explained a colour that did not match the
grid, because multis shade their pieces through their own flags.

### The whole art range, to 0xB55F: view only above 0x3FFF

Item art in the archive runs to `0xB55F`, so the browser lists ids
`0x0000`–`0xB55F` and searches the same range. The page keeps only the ids
`Art.IsValidStatic` accepts, so the empty stretches are skipped and the last page
can hold one tile. Harness: searching `46431` (`0xB55F`) draws that tile, and the
page shows the `art 0xB55F` title. When the chosen art is `0x4000` or above the
title adds `view only`, and `Engine.PlaceAt` refuses it with a log line.

**The `0xF3` route: copied from the shard's own packet.** `Packets.HighItem`
sends `0xF3`, 26 bytes. The layout is not invented: it is `WorldItem : Packet(0xF3,
26)` in `Server/Network/Packets.cs`, the packet this shard sends for every item,
including items of `0x4000` and above:

```
0  0xF3
1  0x00, 2  0x01     the two bytes ClassicUO's UpdateItemSA skips
3  type: 0x00 normal, 0x03 damageable, 0x02 multi
4  serial (4), 8 graphic (2, no mask), 10 graphic increment
11 amount (2), 13 amount again (2)
15 x (bit 15 clear), 17 y (bit 14 clear), 19 z
20 light, 21 hue (2), 23 flags, 24 zero (2)
```

ClassicUO reads byte 3 as the item type and only type `0x02` becomes a multi, so
`0x00` keeps the whole graphic and leaves `Item.IsMulti` false.

Two attempts failed first. The first sent 25 bytes: one short of the length
`PacketsTable` gives `0xF3` (`0x1A`, 26, from client 7.0.9.0), so the client took
a byte from the next packet and stopped answering. The second sent 26 bytes but
had the type byte at 2 and every field one byte early, so the client read a
serial and a graphic that were not ours, made an item nobody could see, and
logged no error: `08:04:10 0xF3(26) 0x4000006A graphic 0x9CBF`, nothing on screen,
no crash file.

**Verified in the game, 2026-12-14:** art of `0x9CBF` and `0x9CBC` placed, the
log line read `0xF3(26)`, and both tiles drew at the clicked spot. `tiledata.mul`
here holds 65,536 item
entries (`3,188,736` bytes, 2,048 groups) and `Art.GetArt` adds `0x4000` to the
graphic inside an archive of 0x14000 entries, so both the data and the art are
present for `0x9CBF`.

### Hue table, checked

The client applies `hue -= 1` in `ShaderHueTranslator.GetHueVector`, then maps
each pixel through `ColorTable[(colour >> 10) & 0x1F]`, where the table is record
`index / 8`, entry `index % 8` of `hues.mul`. The picker does `hue - 1` and the
same red-bit index. A probe compared `Hues.GetHue(id - 1).Colors[10]` with the
raw `hues.mul` record: identical for `0x021`, `0x0D7`, `0x481` (only bit 15
differs, which the mask ignores).

### Placing the chosen art

`Packets.WorldItem` builds the packet for the chosen art: `0x1A` below `0x4000`
and `0xF3` at and above it. Only graphic 0 is refused, because it has no art.

Hue ids: `0` means no hue and keeps the art's own colours; hue ids in
`hues.mul` are `id - 1`, so the picker shows ids from 0.

### One item in hand at a time

Every staged item is kept in a list (`Engine.Staged0`) with its serial, art, hue and
x/y/z. The last placed item is selected; F7 (or the panel's **select (F7)** button)
asks for a target cursor and picks the staged item nearest the clicked tile, two
tiles at most. The X/Y/Z buttons then move **that** item, **del (F9)** sends `0x1D`
for that serial only, and F10 (`Engine.ClearAll`) sends `0x1D` for every staged item
and empties the list.

`Engine.NextSelected` (panel **next**) walks the list without the shard, so an item
can always be reached even if a click brings nothing back. The panel prints
`SelectedInfo()` under the title: serial, x/y/z, and the position in the list.

The first select attempt failed and the reason was the 0x6C shape. ClassicUO's
`TargetManager` sends byte 1 `0x01` for a ground click and `0x00` for an object click;
`Packets.ReadTargetReply` accepted only `0x01`, so every click on an item was dropped,
no `CLICK` line appeared in the log, and the selection stayed on the last item placed.
Both shapes are read now: the object shape also carries the clicked serial at offset 7,
and `SelectAt` matches that serial first, then falls back to the nearest staged item
within two tiles.

### The panel must take the keyboard

The overlay window was created with `WS_EX_NOACTIVATE`, so it could never focus and
the search box could never take typing. The flag is gone: the window still opens
without stealing focus (`ShowWithoutActivation`), but a click activates it. Click the
game afterwards to give the keyboard back.

### Saving and loading a session

Three buttons at the bottom of the panel: **save**, **save as**, **load...**
(`Engine.SaveAll`, `Engine.LoadAll`). The default file is:

```
Documents\ClassicUO\Data\Plugins\Spike\spike-staged.json
```

The path comes from `Engine.SaveFolder`: the folder the assembly was loaded from
(`Path.GetDirectoryName(typeof(Engine).Assembly.Location)`), which is the plugin
folder inside the client's `Data` tree. If that location is empty the same
folder is built from `MyDocuments`.

```json
{"Version":1,"Saved":"2026-12-14 09:12:00",
 "Items":[{"Serial":1073741930,"Graphic":40127,"Hue":0,
           "X":5447,"Y":1145,"Z":0}]}
```

- **Save** writes every staged item to the default file and overwrites it. No
  dialog, so one click keeps the session.
- **Save as** opens the Windows save box (`SaveFileDialog`) on the plugin folder,
  with `spike-staged.json` already in the name. A chosen name writes that file, so
  one piece of work can keep several versions, or several pieces can keep
  separate files.
- **Load...** opens the Windows open box (`OpenFileDialog`) on the plugin folder
  and reads the chosen file. Each entry becomes one `WorldItem`, and each loaded
  item takes a **fresh serial** from `_nextSerial`: a new client run hands out
  serials from `0x40000000 | 100` again, and two items with one serial cannot
  both exist.
- Load **adds** to what is already staged; it does not clear first, so two files
  can be stacked.
- Both boxes are owned by the panel form (`ShowDialog(FindForm())`), or they open
  behind the game window, which is `TopMost`.
- `System.Web.Extensions` (`JavaScriptSerializer`) does the writing and the
  reading. It is part of .NET Framework 4.7.2, so no package was added. A probe
  outside the client wrote and read back the same two items, graphic `0x9CBF`
  and hue `0x0021` included.

### Hue shown must equal hue sent

Two bugs sat between the swatch and the tile:

- **Channel order.** `Format32bppArgb` memory is BGRA. Writing red first turned every
  blue hue red: hue `0x003` (ramp `0,0,6` to `0,0,29`) painted the tiles red while its
  swatch was blue. Blue is written first now.
- **One colour is not a hue.** The swatch used `Colors[10]`, but art takes any of the
  rams's 32 entries through its red bits, so a single colour can look unrelated. The
  swatch now draws the whole ramp (gradient from `Colors[0]` to `Colors[31]`), and
  hue 0 is a flat grey meaning "no hue".

### Art must be copied back into the bitmap

`Browser.ApplyHue` reads the SDK bitmap through `LockBits`, builds 32 bpp pixels in a
managed `byte[]`, then writes them back with `Marshal.Copy(dst, 0, to.Scan0,
dst.Length)`. Without that copy the bitmap stays blank and every tile paints as
nothing, while the log still reports correct sizes. That was the blank-grid bug of
2026-12-14.

`..\Picker` beside the plugin is a small WinForms harness that hosts `Browser` with a
stub `Engine` and saves `picker.png`, so the panel can be checked without starting
the client.

### Client handle

`CUO_API.PluginHeader.HWND` is 0 in the installed build (log line
`client width 0`), because the bootstrap owns no game window: the SDL window
belongs to `cuo.dll`. The 33-field layout has an `SDL_Window` slot for exactly
this, and the slot is filled: `0x2B4BE925820` on 2026-12-14. It is an
`SDL_Window*`, so a move to `SDL3.dll` (`SDL_GetWindowPosition`,
`SDL_GetWindowSize`) would give exact bounds without any guessing. Until that is
built, the plugin enumerates its process's visible top-level windows with
`EnumWindows` and takes the largest client area. `Process.MainWindowHandle` is only the last
fallback, because it is not reliable for an SDL window. With no handle at all
the panel goes to the screen's right edge instead of the top-left corner.

## Decisions and rejected alternatives

- **Target `net472`.** The plugin is loaded into `ClassicUO.exe`, the bootstrap,
  and that file is .NET Framework 4.7.2. `cuo.dll`, the client, is .NET 10, but a
  plugin never enters that process. A `net8` build would not load here; it would
  load only in a host built for it, or as a NativeAOT bridge that exports C
  functions for `HostBindings`.
- **No compile-time `cuoapi` reference.** Field-name reflection needs no helper
  DLL, and the helper is old on this install. The price is the tail fields: a
  by-name read stops at the 23 the helper knows. Declaring the 33-field struct in
  the plugin, copied from the repository source, is the cheaper alternative and
  also needs no DLL; it only has to be right about the tail.
- **Nudge keys return `false` from the hotkey hook.** `true` lets the game act
  too, so the key would also walk or open a menu.
- **In-client drawing parked, not rejected.** The slot is real: `OnDrawCmdList`
  at `0x0D8` is the plugin's callback, the bootstrap reads it after `Install` and
  calls it every frame. Nothing is built on it yet, because the command list has
  its own binary format (`HandleCmdList`, opcodes 0 to 18 and more), which is the
  expensive half. The panel could move inside the game on this build; the table
  above lists what each part needs.
- **Layered OS window chosen over a gump for the browser.** A gump carries no
  alpha and no free drawing, so it cannot show an art grid.

## Verification status

Built: `dotnet build` succeeds, 0 errors; `Spike.dll` copied to
`Documents/ClassicUO/Data/Plugins/Spike/`.

Seen in the running client (released 1.1.0.347):

- plugin loads through the launcher, staged items draw, hue applies, delete
  works, relog is clean, the shard is untouched;
- a target cursor and click-to-place (`CLICK x=5446 y=1146 z=0 graphic=0x0000`);
- art of `0x9CBF` and `0x9CBC` placed with `0xF3(26)` and drawn at the clicked
  tile on 2026-12-14, once the packet was copied from the shard's `WorldItem`;
- the overlay window opens on the game's right edge and paints its red probe
  rectangle over the game;
- the move buttons move a staged item, and the client redraws it at the new tile.

Verified outside the client, with the `Probe` console project beside the plugin
(`..\Probe`, not in this repository): `Files.SetMulPath` accepts the UO folder,
`Art.GetStatic` returns 43x43 for `0x4000`, 44x44 for `0x4334` and 50x62 for
`0x0E40` as PNGs that look like real UO art, and `Hues.GetHue(0x20)` returns 32
colours. So the SDK reads this install's UOP art.

The embedded copy was checked separately in Windows PowerShell: `Spike.dll` has
one resource, `Assistant.Ultima.dll`, which loads as `Ultima, Version=0.0.0.0`
with `Ultima.Art.IsValidStatic` present. **Not verified:** that the running
client resolves the types through it (the launcher load is the next run).

Verified in the `Picker` harness (art grid rendered with hue `0x21` and with hue
`0x0000`, which keeps the art's own colours) after the `Marshal.Copy` fix.

Seen in the running client after the browser work (2026-12-14, reported by the
owner):

- the art page shows art in the picked hue, and the hue page opens as its own page;
- the search box takes typing (the `WS_EX_NOACTIVATE` removal) and a decimal id
  jumps both pages;
- select picks an existing staged item, and the X/Y/Z buttons then move **that**
  item, not the last one placed; delete removes only the selected item.
- **Client-only proved.** A second client was logged in on the same shard with the
  plugin not enabled: it saw no staged item at all, while the plugin client showed
  them. The shard never received the `0x1A` stream, so a staged decoration cannot
  reach another player.

**Not verified:** whether the hue shading matches the game pixel for pixel for every
hue (the ramp and the tile were compared by eye, not measured), the panel tracking
the window when it moves or is resized, and the overlay after the client loses and
regains focus. Neither the gump removal, the F7/F8/F9/F10 keys, nor the **save json**
and **load json** buttons have been run in the client yet: it builds, the panel was
checked in the `Picker` harness, and only the JSON write-and-read was run as a probe
outside the client. So an in-game save, then load in a second session, is unproven.

## Known gaps and next step

- **Nothing is read on start.** A relog keeps the staged set only if **load...**
  is pressed again, or the default file is read at login; the second is not built.
- **Load never clears.** Two loads of the same file stage the items twice, at two
  serials on the same tiles.
- **Commit is not built.** Nothing sends a staged item to the shard, so a saved set
  is still only local. `Encyclopedia/decorations/` is the target the plan names.
- The JSON model (`EventLogFile`, `PlacedItemData`) and commit are not built;
  `EventSessionModel.cs` and `StandAloneForm.cs` in SeerSuite are the reference.
- Two pages in the window: **art** (10 by 8 tiles, ids `0x0E00` up) and **hues** (10
  by 8 ramps, ids 0 to 2999). Both pages step one whole grid at a time, 80 ids, so the
  buttons read `-80` / `+80`. F8 calls `Overlay.Toggle`: the art page the first
  time, hidden the next.
- The panel takes **a quarter of the game window's width**, kept between 320 and 720,
  so it is 480 wide at 1920, 320 at 1280, and 720 on a very wide game. `Overlay.Follow`
  sets `Width` and `Height` on every tick, so a resized game resizes the panel too.
  `Browser.HeightFor(width)` is the height the content needs, and the panel never grows
  past the client area.
- `Browser.CellFor(width)` keeps the ten columns inside any width: cell 46 at 480,
  62 at 640. The art is 44 pixels, so cells of 48 and up show it unscaled and a
  480 wide panel is a little under full size.
- The simple `const Cell` became the `CellSize` property for the same reason, and the
  search box follows the right edge in `OnResize`.
- The quick hue strip on the art page is two rows of 24 swatches whose width follows the
  panel, and its buttons still step 48. The button block sits 10 pixels below the strip;
  it used to cover the strip's last swatch row.
- The panel carries its own X / Y / Z buttons, minus in one row and plus in the row
  below, so an item can be nudged without a key. They call `Engine.MoveBy`, which
  is `MoveSelected`, so every button moves the same selected item.
- The search box takes a **plain decimal id** on both pages and selects it: an art
  id jumps the art grid to that page, a hue id jumps the hue grid. `0x` is accepted
  as well, because UO ids are written that way elsewhere.
- A page move reads every art on it once, and there is no name search yet.
- No separate user page: the runner workflow is on `Documentation/user/wanda.md`;
  this page is the plugin reference.
- Next step: read `spike-staged.json` on start, so a relog keeps the set without
  pressing **load...**, then build commit. The file boxes have not been tried
  inside the game yet, and the panel is `TopMost` over the game, so the order of
  the windows is the first thing to check.
- **Linux is out of scope for now.** Nothing in the plugin runs there; the plan is
  in the last section and no part of it is built.

## Linux plan (not built, 2026-12-14)

Written on request and parked. No line of it exists in the source. It is here so
that a later session starts from a plan, not from a guess.

### What blocks it

| Part | Why it fails on Linux |
| --- | --- |
| `net472` target | Linux has .NET (Core), not .NET Framework. The bootstrap is `net472`; the client beside it is `net10.0`. |
| `Overlay.cs` | `System.Windows.Forms` window, plus `user32.dll` calls `GetClientRect`, `ClientToScreen`, `EnumWindows`. |
| `Browser.cs` | `System.Drawing` grid painting. |
| save as / load... | `SaveFileDialog` and `OpenFileDialog` are WinForms. |
| `SaveAll` / `LoadAll` | `JavaScriptSerializer` lives in `System.Web.Extensions`. |
| `Browser.Candidates` | Hard-coded `C:\Program Files (x86)\...` folders. |

### The plan, in order

1. **Split the plugin in two.** `Core` keeps `Engine`'s packet hooks, `Staged0`,
   `SaveAll`/`LoadAll` and `Packets`, with no UI at all: it only needs the header
   reflection, which is already platform-free. `Panel` keeps the drawing. Only
   `Core` has to work on both systems, and it is the small half.
2. **Move `Core` to `netstandard2.0`** (`net472` consumes that) and write the JSON
   by hand, or use `System.Text.Json` on a `net8` build. The file is ten fields;
   a hand-written writer and a small reader are ~60 lines and need no package.
3. **Drop the OS file windows on both systems.** A text box for the file name plus
   a list of the `.json` files in the save folder replaces `SaveFileDialog` and
   `OpenFileDialog`. That is one code path, no WinForms, and it also removes the
   `TopMost` z-order question that the Windows build still has to prove.
4. **Choose the Linux panel.** Three options, in the order they were weighed:
   - **A local web page** (recommended): `Core` starts a tiny `HttpListener` on
     `127.0.0.1`, serves the grid as HTML and canvas, and takes the clicks back
     over the same port. Works on both systems, no WinForms, no window tracking,
     and the page opens in the user's browser. Cost: the grid is redrawn once in
     HTML/JS, about 400 lines, and a port has to be free.
   - **Avalonia window**: closest to the current look, but a new UI framework and
     a second drawing path, and the art still comes through `System.Drawing`.
   - **Client-drawn** (`OnDrawCmdList`): now the cheapest long-term answer, and
     first in line for a test. The slot is in the public struct; what is missing
     is the offset in this build, nothing more. If it works, the panel moves into
     the game and the Linux question becomes the client's own answer, because the
     drawing happens inside `cuo.dll` on whatever system runs it.
5. **Window tracking without `user32`.** Only the Avalonia route needs it, and
   `SDL_GetWindowPosition` replaces `GetClientRect` there. The web page needs no
   tracking at all.
6. **Art and hue paths.** Add the save folder's parent and the folder typed into
   the panel to `Browser.Candidates`, and accept a `mul` install as well as a
   `uop` one. The SDK copy in `lib/Ultima.dll` is built for `net472`; a `net8`
   build needs its own `uop` reader or a `netstandard` build of the same source.
7. **Test order.** On Windows first, with `Picker`: the core save/load, then the
   name box and file list. Then the panel on Linux with no client, then the whole
   plugin inside a Linux client. A second client on the same shard is again the
   proof that nothing reached the server.

### Cost and the decision to make first

Steps 1 to 3 are small and make the Windows build simpler too: one shared file
path, no dialogs. Step 4 is the real work, and it has to be chosen before any
code is written, because the web page and the Avalonia window share nothing.

**Unchanged by all of this:** staging stays client-only, `0x1A` and `0xF3` do not
change, and the shard still never hears from the plugin.

## Probe build: `InClient` (2026-12-14)

A second, separate plugin beside `Spike`, for the in-client drawing route. Spike
is untouched and still the working tool.

| Item | Value |
| --- | --- |
| Project | `C:\Users\tribe\OneDrive\Desktop\Seer Plugin\InClient\InClient.csproj` |
| Output | `bin/Debug/InClient.dll`, 172 KB, `net472`, x64 (UltimaSDK is inside) |
| Source | `Engine.cs` (hooks, log, click), `Batch.cs` (command lists), `Art.cs` (art pixels), `Stage.cs` (staged set, client only), `Packets.cs` (item, delete and target packets), `Bundled.cs` (embedded SDK) |
| Log | `%TEMP%\spike-inclient.log` |
| Entry | `Assistant.Engine.Install(IntPtr)`, the same contract the bootstrap uses |

**Why a second project.** It has no reference to `cuoapi.dll` and none to the
client: it declares the 33-field `PluginHeader` from the ClassicUO source, and
that is the build the document said was missing. If it loads, the "declare the
struct, no helper DLL" row in the table above is proven.

**Delegate identity, the crash of 2026-12-14.** The first build stopped the client
from starting. `Logs/2026-12-14_09-05-00_crash.txt`:

```
System.InvalidCastException: Unable to cast object of type
'DrawCmdListDelegate' to type 'OnDrawCmdList'.
   at Marshal.GetDelegateForFunctionPointer[TDelegate]
   at Plugin.Load(...) Plugin.cs:line 208
```

`Plugin.Load` turns the pointer back into a delegate with
`Marshal.GetDelegateForFunctionPointer<OnDrawCmdList>(header.OnDrawCmdList)`, and
the CLR refuses that when the pointer came from a delegate of a **different**
type. The plugin's own `[UnmanagedFunctionPointer]` delegate is a different type,
even with the same signature.

The fix is what `Hook.ToPointer` already does in Spike: find the bootstrap's own
delegate types by reflection (they are private nested types inside its `Plugin`
class) and build the delegate from that type with `Delegate.CreateDelegate`, so
the thunk carries the type the bootstrap expects. `Engine.RoundTrip` then performs
the very cast the bootstrap will perform and logs the result before `Install`
returns, so a mismatch is a log line, not a dead client.

**What stage 1 does, and only this:**

- logs `ClientVersion`, `SDL_Window` and the old `OnDrawCmdList` it was given;
- writes its own `OnDrawCmdList` at `0x0D8` and `OnWndProc` at `0x0E8` into the
  header, then logs the two thunk addresses it wrote;
- the draw callback returns an empty list (size 0), which the client ignores, so
  nothing can be disturbed; it counts the calls and logs the first one and then
  every 300th;
- the event callback logs the type and the first ten 32-bit words of the first 40
  SDL events, then returns 0 so the game still gets them.

**How to load it.** Either put `InClient.dll` in `Data/Plugins/InClient/` and add
its full path to the profile's `plugins` array, or point the existing array entry
at it. Both plugins can run together: `InClient` hooks no packets and sends
nothing.

**Verification status, run in the client 2026-12-14 09:07.** Stage 1 works:

```
OnDrawCmdList type Plugin+OnDrawCmdList, round trip ok, the bootstrap will accept it
OnWndProc     type Plugin+OnWndProc,     round trip ok, the bootstrap will accept it
ready. Stage 1: count draw calls and log SDL events. Nothing is drawn.
09:07:32.332  first draw call          <- 168 ms after install
09:07:32.731  event type 0x0400 ... x 0x441DC000 y 0x43B70000
```

So the draw slot is called, and the SDL events arrive. The event words decode as
SDL3's `SDL_MouseMotionEvent`:

| Word | Bytes | Field |
| --- | --- | --- |
| 0 | 0 | `type`, `0x0400` = `SDL_EVENT_MOUSE_MOTION` |
| 0-1 | 0-7 | `type`, `reserved` |
| 2-3 | 8-15 | `timestamp` |
| 4 | 16 | `windowID` (`3` here) |
| 5 | 20 | `which` |
| 6 | 24 | `state`, the button flags |
| 7, 8 | 28, 32 | `x`, `y` as **floats**: `0x441DC000` is 631.0, `0x43B70000` is 366.0 |
| 9, 10 | 36, 40 | `xrel`, `yrel` as floats |

A button event (`0x0401` down, `0x0402` up) puts `button`, `down` and `clicks`
packed into word 6, and `x`/`y` stay at words 7 and 8, so one decoder covers both.
No button event has been logged yet: the run above only moved the mouse.

**Swallowing a click, confirmed in the source.** `GameController.HandleSdlEvent`
does this before its own switch:

```csharp
if (_pluginsInitialized && Plugin.ProcessWndProc(sdlEvent) != 0)
{
    if ((SDL_EventType)sdlEvent->type == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
        UO.GameCursor.AllowDrawSDLCursor = false;

    return true;
}
```

So a return of `1` for an event inside the panel stops the client and the game
from seeing it, and for motion it also hides the game's own cursor. That is the
click-capture route the panel needs, and it is a single return value.

**Stage 2, 2026-12-14: clicks and one rectangle.**

The event decode now prints one line per button event:

```
click button=1 down x=512 y=300 clicks=1
click button=1 up   x=512 y=300 clicks=1
```

Mouse movement is counted but not logged, apart from the first one. Everything
still returns `0`, so the game keeps every event.

The rectangle is `Batch.cs`. It builds a command list once per window size in
unmanaged memory and hands the same pointer back every frame.

| # | Command | Type | What it sets |
| --- | --- | --- | --- |
| 0 | `CMD_VIEWPORT` | 0 | full window |
| 1 | `CMD_SCISSOR` | 1 | full window, so the game's scissor cannot clip it |
| 2 | `CMD_CREATE_TEXTURE_2D` | 11 | a 1x1 texture, id 4 |
| 3 | `CMD_SET_TEXTURE_DATA_2D` | 12 | four white bytes |
| 4 | `CMD_CREATE_VERTEX_BUFFER` | 8 | 4 vertices of 16 bytes, two declarations |
| 5 | `CMD_SET_VERTEX_DATA` | 15 | position and colour, one colour for all four |
| 6 | `CMD_CREATE_INDEX_BUFFER` | 9 | 6 sixteen-bit indices |
| 7 | `CMD_SET_INDEX_DATA` | 16 | two triangles |
| 8 | `CMD_CREATE_BASIC_EFFECT` | 14 | id 1: allocates the effect on the first frame |
| 9 | `CMD_CREATE_BASIC_EFFECT` | 14 | id 1: matrices, texture 4, vertex colour on |
| 10 | `CMD_SET_VERTEX_BUFFER` | 6 | bind 2 |
| 11 | `CMD_SET_INDEX_BUFFER` | 7 | bind 3 |
| 12 | `CMD_INDEXED_PRIMITIVE_DATA` | 13 | triangle list, 4 vertices, 2 primitives |

That is the **first frame**. The client runs the whole list again on every
frame, so the plugin hands back a second, shorter list from frame 2 on:

| # | Command | Type |
| --- | --- | --- |
| 0 | `CMD_VIEWPORT` | 0 |
| 1 | `CMD_SCISSOR` | 1 |
| 2 | `CMD_CREATE_BASIC_EFFECT` | 14 |
| 3 | `CMD_SET_VERTEX_BUFFER` | 6 |
| 4 | `CMD_SET_INDEX_BUFFER` | 7 |
| 5 | `CMD_INDEXED_PRIMITIVE_DATA` | 13 |

Both lists live in one block: 13 commands then 6, `Batch.Steady` points at the
seventh slot of the second run. The create commands must not run twice: each run
would make a new texture and two new buffers and never free them.

The rectangle is red, from pixel 20,20 to 220,120, in screen space. The projection
is `Matrix.CreateOrthographicOffCenter(0, w, h, 0, 0, 1)` written as floats: `2/w`
at 0, `-2/h` at 5, `-1` at 10, `-1` at 12, **`+1` at 13**, `1` at 15. The 13 slot is
the y translation, so `y' = -2y/h + 1`: pixel 0,0 is the top left corner and pixel
`h` is the bottom edge. `Batcher2D`'s own starting matrix carries the same pair
(`M41 = -1`, `M42 = +1`), which is where the sign was checked.

**Three traps, all now avoided in code:**

- **The effect command has two forms, and the second one runs again every frame.**
  `CMD_CREATE_BASIC_EFFECT` only allocates a `BasicEffect` when its id is new. When
  the id is already in the dictionary it sets the matrices and ends with
  `be.Texture = resources[texture_id]`, which throws when the id is 0. An
  "allocate only" command with `texture_id` 0 was safe on the first frame and on the
  second threw `KeyNotFoundException: Arg_KeyNotFoundWithKey, 0` and killed the
  client before login -- the crash of 2026-12-14 09:34, before its shard line. Both
  effect commands now carry every field, texture id included, and the create half
  is sent once.
- **The slot is 232 bytes, not 216.** `BatchCommand` says
  `[StructLayout(LayoutKind.Explicit, Size = 216)]`, but
  `CreateBasicEffectCommand` is 232 bytes (three 64-byte matrices and two 1-byte
  bools), and the CLR takes the larger size. Measured with the same declarations on
  `net472` x64: `sizeof(BatchCommand)` is 232. A plugin that steps 216 bytes per
  command reads the list one byte pattern out of step and crashes or draws nothing.
- **Vertex colours are red first here.** `VertexElementFormat.Color` took the bytes
  as red, green, blue, alpha, so writing blue first (the bitmap habit from
  `Browser`) drew a blue rectangle on 2026-12-14 09:47. The bitmap path is the other
  way round, so the two writers do not share a helper.
- **The first run drew outside the screen.** The first list used `-1` at slot 13,
  so `y' = -2y/h - 1` put pixel 20 at NDC `-1.06` and pixel 120 at `-1.5`: the whole
  rectangle sat above the top edge, and the client drew nothing and said nothing.
  The value is `+1` now. The same run also showed that the window is 640x480 on the
  first frame and grows later (clicks came in at x 1274), so the projection has to
  be rebuilt when `SDL_GetWindowSizeInPixels` changes. `DrawCallback` now checks the
  size every frame and sends the full list after a rebuild.
- **`resources[texture_id]` is read even when `texture_enabled` is false.**
  `CMD_CREATE_BASIC_EFFECT` ends with
  `be.Texture = resources[texture_id] as Texture2D` in both branches, so a zero
  texture id throws `KeyNotFoundException` inside the client. A 1x1 white texture
  has to exist first. `texture_enabled` itself is 0 here on purpose: with a texture
  on, `BasicEffect` wants a texture coordinate in the declaration, and this one has
  position and colour only.

**Seen in the client, 2026-12-14 09:43 (the build before the projection fix).** The
crash is gone: the client starts, login works, and the log runs on to 4800 draw
calls. `command list built for 640x480` and `steady list in use, 6 commands from
call 2` both appear, and clicks log as `click button=1 down x=317 y=381 clicks=1`,
with x up to 1274, so the window was wider than the 640x480 the list was built for.
No rectangle was visible.

**Seen in the client, 2026-12-14 09:47.** The rectangle draws, at the top left,
from pixel 20,20 to 220,120, in a 2560x1369 window. The run also shows the rebuild:
the list was built for 640x480 at 09:47:30 and again for 2560x1369 at 09:47:36, once
the window grew. The rectangle was **blue**, not red: the colour bytes were written
blue first and this path reads them red first. The byte order in `Batch.Vertex` is
now red, green, blue, alpha, the opposite of `Browser`'s `Format32bppArgb` bitmap.

**Seen in the client, 2026-12-14 09:50.** The rectangle is red, at the top left,
20,20 to 220,120. It also drew on the **login screen**, over the shard list, because
the client calls the draw hook on every scene and the plugin had no idea whether a
world existed. That is the next paragraph.

**Only in the world, 2026-12-14 09:50.** The plugin now writes the
`OnPlayerPositionChanged` slot too: `FindDelegate("OnUpdatePlayerPosition")`, checked
by `IsPositionDelegate` (three ints, `void` or `bool` return), then
`Delegate.CreateDelegate` onto `PlayerMovedVoid` or `PlayerMovedBool`, whichever
matches the return type the bootstrap declares. The first call sets `_inWorld` and
logs `player at x,y,z: drawing starts`; `DrawCallback` returns an empty list while
`_inWorld` is false. The login screen and character select are behind that gate. If
the delegate type cannot be found the gate is skipped and the log says so, so a
missing hook cannot stop the probe from drawing.

**Limitation:** the flag never resets. After a logout the rectangle keeps drawing on
the character and login screens until the client restarts. A reset needs a scene or
logout signal, and the header has none.

**Verified offline, 2026-12-14 09:48.** A small program loaded `InClient.dll` by
reflection, called `Batch.Build(1280, 720)` and read the slots back. The first list
runs 0, 1, 11, 12, 8, 15, 9, 16, 14, 14, 6, 7, 13; the second starts 3016 bytes
(13 slots) later and runs 0, 1, 14, 6, 7, 13; the effect projection holds
`0.001563`, `-0.002778`, `-1`, `-1`, `+1`, `1`; vertex 0 is `20, 20, 0` with the
draw's 4 vertices and 2 primitives.

**Stage 3, 2026-12-14: the art grid as textures.**

The rectangle is gone. The panel is a 10 by 8 grid of 48 pixel cells at 20,60, one
texture per item art id, over a dark background quad.

| File | Owns |
| --- | --- |
| `Art.cs` | `Files.SetMulPath` and `Ultima.Art.GetStatic`; returns 32-bit RGBA pixels |
| `Bundled.cs` | the embedded `Assistant.Ultima.dll`, loaded from memory |
| `Batch.cs` | the command lists, the vertex and index buffers, the hit test |
| `Engine.cs` | the hooks, the log, and the click that turns into a selection |

Two lists again, and for the same reason:

- **setup**, 335 commands, sent once: viewport, scissor, the 1x1 white texture,
  one texture per cell, the vertex and index buffers, the binds, then one effect
  and one draw for the background, for the selection box and for every cell.
- **frame**, 170 commands, sent after that: viewport, scissor, the vertex data
  again, the two binds, then one effect and one draw per quad.

Every cell is a quad in one vertex buffer: position, texture coordinate and
colour, 24 bytes. The background is quad 80 and the selection box is quad 81. A
draw names its quad through `StartIndex`, so one bind serves the whole frame. The
effect is a single resource id, called once per texture, because
`CMD_CREATE_BASIC_EFFECT` sets the texture of the current effect on every call.

The page is the first 80 ids that have art, from `0x0E00` to `0xB55F`; the archive
has gaps and a grid with holes is hard to read. The panel holds a click: the first
blue button press inside a cell selects it, logs
`grid: cell 7 graphic 0x0E07 at pixel 200,60` and returns `1`, so the game never
sees the click. Anywhere else the event passes through untouched.

**The selection is a box, not a tint, 2026-12-14 15:25.** In game the grid drew
and the clicks logged the right cells, but nothing changed on screen. The tint went
into the vertex colour bytes, and the frame list uploads those same bytes every
frame, so the likely cause is that the client's `SetDataPointerEXT` with
`SetDataOptions.None` (hard-coded in `Plugin.cs`) does not rewrite a buffer that
was created as static. Rather than depend on that, the selection is now a separate
unit quad, quad 81, with a yellow vertex colour. Its effect carries a world matrix
that scales the quad to 48 pixels and moves it onto the cell:
`[0]=48 [5]=48 [10]=1 [12]=x [13]=y [15]=1`. A click rewrites those 16 floats in
the frame list the client already holds, so no upload is involved. With no
selection the scale is zero and the quad collapses. The tint of the art's own
vertex colour is still written, and does no harm.

A second finding: `ProcessWndProc` returns `1` for a click on a cell and
`GameController` skips its own handling when the result is not zero, so the game
does not get that press.

Click coordinates are SDL window points and the grid is built in pixels, so
`Engine.ToPixels` applies the pixel/logical ratio before the hit test, and logs the
ratio once if it is not 1.

**Panel position and the drag handle, 2026-12-14 15:45.** The panel used to sit at
a fixed 20,60, over the play area. It now opens on the right edge, 20 pixels in:
`_originX = width - 480 - 20`, `_originY = 40`.

Moving the panel cannot move the vertex data, because the client's
`SetDataPointerEXT` does not rewrite the static buffer. So the geometry is built at
0,0 and every effect carries a world matrix that adds `_originX`, `_originY`:
`[0]=1 [5]=1 [10]=1 [12]=x [13]=y [15]=1`. The frame list records every effect
command in `_effects`, and `RefreshMatrices` rewrites them. A drag is one matrix
write per quad, not an upload.

A drag starts on a 24 pixel handle strip above the grid (`TitleHeight`), which is
part of the background quad (`0,-24` tall 408) so it needs no extra draw. The
`0x0400` mouse move carries the same x and y at bytes 28 and 32, so `Engine` moves
the panel by the pixel delta while `_dragging` is set. `Batch.Move` clamps the
panel to `0..width-480` and `24..height-416`, so it cannot be lost off screen.

Rejected: dragging by any part of the panel. Every cell is covered by art, so a
press inside the panel is always a click on a cell; a strip is the only area that
can take a drag without a modifier. Also rejected: moving the panel by rewriting
the vertex positions, for the reason above.

**Cell borders, a control row and the first page buttons, 2026-12-14 15:52.** The
art alone does not show where one cell ends and the next begins, so 20 one pixel
quads draw the borders: 11 vertical at `col * 48` and 9 horizontal at
`row * 48`, in 62,62,72 over the panel's 24,24,28. They sit in the vertex buffer as
quads `FirstLine` to `FirstLine + Lines - 1`, under the art, and they move with the
panel like everything else.

The panel is now 24 pixels taller at the bottom (`ControlHeight`): the background
runs from `-24` to 416, and the row at 384..416 holds two buttons, each a box
(`ButtonX` 8 and `NextX` 44, 32 by 20 at `ButtonY` 390) with a white arrow drawn as
a triangle. `Triangle` writes a quad whose last two corners are the same point, so
the second triangle has no area. There is no text drawing in a command list, so the
arrows are the only label the buttons can have.

`Engine` asks `Batch.ControlAt` for -1 or 1 before the cell hit test, and a press on
a button turns the page.

**How a page turn works without a rebuild.** A new page cannot reuse the vertex
data path, for the same `SetDataOptions.None` reason as the drag. It also cannot
create textures, because the setup list runs once at startup. Two facts solve it:

- every cell texture is now a fixed 48 by 48, and `Bake` centres the art in it, so
the quad set and the texture set never change with the page; art larger than a cell
is cropped at the edges;
- `ProcessDrawCmdList` takes the count of the frame list from our own delegate every
frame, so the block we keep can carry extra commands for exactly one frame.

So `LoadPage` frees the old pixel buffers, bakes the 80 art of the new page, and
`QueueUploads` writes 80 `CMD_SET_TEXTURE_DATA_2D` commands into the free slots after
the frame list. The next draw reports `FrameCount + 80`, and `FrameConsumed` drops
the extra count again. The pixels then live in the client's textures, and the art
shows from the following frame because the upload commands are at the end of the
list.

All 80 cells are drawn every frame, even an empty one, so the draw set is the same
on every page. A page with fewer than 80 art ids fills the rest with a transparent
48 by 48 buffer instead of keeping the art of the page before it.

The scan for a page counts art ids from `0x0E00` with `Art.IsValid`, so page 0 is
`0x0E00..0x0E4F`, page 1 is `0x0E50..0x0E9F`, and a page past the end returns false
and leaves the current page alone.

Rejected: one texture per page at setup. That is one texture per cell for every
page in the archive, which is thousands of textures and tens of megabytes at
startup. Rejected too: rebuilding the command lists on a page turn, because the
setup list would not run again for the new textures.

**Verified offline, 2026-12-14 09:59** with a throwaway net472 harness that called
`Bundled.Register`, then `Batch.Build(1280, 720)`:

- `build returned True`, setup 333 at one pointer, frame 168 at that pointer plus
  77256 bytes (333 slots of 232);
- setup types start `0 1 11 12 11 12 ...` and end `14 13 14 13 14 13`; frame types
  start `0 1 15 6 7 14 14 13 ...`;
- `grid: 80 cells, art 0x0E00 to 0x0E4F` and `art: SDK reading C:\Program Files
  (x86)\Electronic Arts\Ultima Online Classic`, so the SDK reads this install;
- `HitTest` gives cell 0 at 25,65 and at 30,82, and -1 outside the panel.

**Verified offline, 2026-12-14 15:26**, the harness again, with the selection box:

- `build returned True`, setup 335, frame 170 at 2560x1369;
- the selection slot is recorded, and its world matrix is `[15]=1` with no
  selection (a zero scale, so the quad draws nothing);
- `Select(63)` writes `[0]=48 [5]=48 [10]=1 [12]=164 [13]=348 [15]=1`, which is
  column 3 and row 6 of the grid, and `Select(0)` writes `[12]=20 [13]=60`;
- `HitTest 25,65` is 0, `HitTest 5,5` is -1.

**Seen in game, 2026-12-14 15:19:** the grid drew in the world, 10 columns by 8
rows, with the item art on a dark panel, and the log recorded clicks as
`grid: cell 63 at pixel 204,362` and neighbours.

**Seen in game, 2026-12-14 15:25:** the yellow selection box. The user reported
"yellow tinting is working" and sent a screenshot of a chest cell with the box
behind it. The log for that run ends with `grid: cell 66 graphic 0x0E42 at pixel
328,361`, and cell 66 is the boxed cell in the screenshot, so the box follows the
click. One limit of the box: the art's own tint is still not confirmed, because
the box covers the cell whether the vertex colour reaches the GPU or not.

**Verified offline, 2026-12-14 15:44**, the harness again, for the position:

- `build True` at 2560x1369 gives `origin 2060,40`, which is the right edge less
  20 pixels, and 82 effects with the selection at index 1;
- `InTitleBar 2100,25` is true and `InTitleBar 2100,60` is false;
- `HitTest 2065,45` is cell 0, and `Select(5)` puts the box at `[12]=2300`;
- `Move(-120,-20)` gives `1940,24` and every matrix follows, effect 0 at `1940,24`
  and the box at `2180,24`;
- `Move(9999,9999)` stops at `2080,985`, which is `2560-480` and `1369-384`.

**Seen in game, 2026-12-14 15:47:** the drag. The user reported "drag works".

**Verified offline, 2026-12-14 15:50**, the harness again, for the borders, the
buttons and the page turn:

- `build True` at 2560x1369: `quads 106`, setup 383, frame 218, origin 2060,40;
- `ControlAt` at the left button is -1, at the right button 1, on the grid 0;
- page 0 is `0x0E00 to 0x0E4F`; `Page(1)` gives `0x0E50 to 0x0E9F`, `_page` 1, and
  `FrameCount` 298 for one frame, then 218 after `FrameConsumed`;
- the baked cell buffers hold art: cell 0 of page 0 has 108 pixels with a non-zero
  alpha, cell 0 of page 1 has 752, and their checksums differ;
- `Page(-1)` twice returns to page 0, `Page(-1)` on page 0 does nothing, and 60
  forward presses stop at page 60 (`0x20C0`), the last page with art;
- `Select(12)` puts the box at `[12]=2156 [13]=88`, which is origin plus column 2,
  row 1.

**Not seen on screen yet:** the cell borders, the two buttons and a page turn,
because they need a client restart to load this build. The check is: every cell has
a visible edge, the row under the grid shows two buttons with white arrows, a click
on the right arrow shows the next 80 item graphics, and the yellow box clears.

**Defect found in game, 2026-12-14 15:54: the grid went blank and stayed blank.**
The user saw the art go empty after a page turn and a press of back, while a click
still highlighted a cell. The log held the reason: `art 0x0E28: ArgumentException:
Parameter is not valid`, then the same for every id after it.

`Ultima.Art.GetStatic` caches the bitmap it builds and hands the *same instance*
back on a later call for that id. `Art.Load` wrapped that bitmap in `using`, so it
disposed the SDK's own cached object; the next load of the id found a dead bitmap
and `art.Width` threw. A page turn always re-loads ids the scan has just touched,
and page 0 is reloaded when the user pages back, so a single turn was enough to
blank the grid. A throw-away harness proved it in one run: before the fix, the
second `Load(0x0E00)` returned `null` and a third did too, while a fresh id still
loaded.

The fix: `Art.Load` no longer disposes the bitmap from `GetStatic`; only the clone
is disposed. `Cache()` in `Art.cs` calls `Ultima.Art.SetCacheCapacity(512)` by
reflection when the SDK build has it. This build does not: the log says
`no cache cap in this SDK build`, so its cache keeps every art it has shown and
memory grows with every page visited. That is the price of a correct load until the
plugin reads the art files itself.

**Verified offline, 2026-12-14 16:00:** `Load(0x0E00)` twice returns 8096 bytes,
44x46 both times; pages 0 to 3 and back to 0 give the same cell 0 checksum as the
first build (`86F30953`), with no empty cells.

**Also fixed:** the right page button had no arrow. The right triangle was wound
the other way round from the left one, so the client culled it as a back face;
the corners now run in the same order.

**Not seen on screen yet:** the fixed page turn and the right arrow, because they
need a client restart. The check is: page forward and back several times, with art
on every page, and a white arrow on both buttons.

**Seen in game, 2026-12-14 16:35:** the user reported "it is working as it should
now": a page turn forward and back keeps the art on every page, and the right button
shows its arrow.

**Controls and the hue page, 2026-12-14 16:38.** The panel now has two pages and two
tabs, so the user asked for "more controls and the hue picker page".

- Two tabs sit in the handle strip: `TabArtQuad` at x 8..64 and `TabHueQuad` at
  68..124, 56 by 18 at `TabY` -21..-3. `ControlAt` now returns codes:
  `ControlBack` -1, `ControlNext` 1, `ControlArtTab` 2, `ControlHueTab` 3. The
  caller checks a control before `InTitleBar`, because the tabs are inside the
  strip: a press on a tab must switch page, not start a drag.
- The active tab has a blue marker (`TabMarkQuad`, a unit quad moved onto the tab by
  `TabMatrix`), not a brighter tab box, because vertex colour cannot change after
  the first upload.
- `Show(mode)` switches page. Each mode keeps its own page number (`_page[2]`), so
  art page 2 and hue page 2 stay where the user left them. The cell textures keep
  their ids, so a switch, like a page turn, is 80 cell uploads for one frame.
- The hue page holds 80 hues in a row: page 0 is 0..79, page 37 is 2960..2999 with
  the last 40 cells empty and not clickable. A hue cell is 48 by 48 with a three
  pixel clear edge and the hue's 32 ramp colours as bands across it, so the yellow
  selection box shows around a chosen hue. Hue 0 ("no hue") is flat grey.
- With a hue chosen, the art page bakes every cell in that hue. `Art.Load` takes the
  hue and uses Spike's rule: the art is cloned to 16bpp ARGB1555 and the red five
  bits of each opaque pixel index `hues.GetHue(hue - 1).Colors`. Hue 0 leaves the
  art plain. Picking hue 33 on the hue page and going back bakes all 80 cells.
- The info label is a 240 by 16 texture (id 90) at 84,392 in the panel, drawn on
  `InfoQuad`. The art page reads `art 0x0E42   hue 0x021`, the hue page
  `hue 0x021 (33)`. A command list cannot draw text, so the three labels are baked
  with `System.Drawing` at one bit per pixel into textures (ids 90, 91, 92) and the
  text is white on a clear background. A pick re-bakes the info text and puts one
  upload in the free slots; the cells are not re-uploaded for it.

The count grew to 112 quads: setup 401, frame 230. With 800 slots that leaves 169
free, enough for the 81 uploads of a page switch.

**Defect found offline and fixed, 2026-12-14 16:37:** a page press past the end used
to clear the cell arrays before it found the page empty, which would blank the grid
on the last page. `HasPage` now checks the page first, so a refused press leaves
the cells and the page number alone.

**Verified offline, 2026-12-14 16:37**, the throwaway harness again, 2560x1369:

- `build returned True`, setup 401, frame 230, origin 2060,40; setup tail and frame
  tail are effect and draw pairs;
- `ControlAt` art tab 2068,25 is 2, hue tab 2130,25 is 3, strip 2300,25 is 0, prev
  2070,432 is -1, next 2116,432 is 1; `InTitleBar` on the strip is true;
- `Show(1)` gives mode 1 and frame count 311 (230 + 80 cells + info label), then 230
  after `FrameConsumed`; cell 0 holds hue 0, cell 79 holds hue 79, 80 cells filled;
  hue cell 33 has 1764 opaque pixels, which is 42 by 42 inside the edge;
- `Select(33)` sets the chosen hue to 33, puts 1 upload in the slots (info only),
  and the info buffer holds 704 non-zero bytes (text was drawn);
- `Show(0)` bakes the art page in hue 33: cell 0 checksum `8B03FB4E`; with hue 0
  again the checksum is `2945A53B` with 108 opaque pixels, the same pixel count as
  the 15:50 check, and the two differ;
- art paging is unchanged: forward gives `0x0E50`, back gives `0x0E00` and frame 230;
- hue paging: 40 forward presses stop at page 37 (hues 2960 to 2999, 40 filled), an
  extra press keeps page 37 and its cells, `HitTest` on cell 39 is 39 and on the
  empty cell 40 is -1, one back press gives page 36 (first hue 2880);
- after `Move(-120,-20)` the hue tab hit at its new place is still 3.

The checksum here is this harness's CRC32 and differs from the algorithm of the
16:00 run, so the plain `2945A53B` against `86F30953` is not a change in the pixels:
the 108 opaque pixels match.

**Seen in game, 2026-12-14 16:50:** the user reported "this works as it is supposed
too", so the tabs, their labels, the info label, the hue page and the hued art all
work in the client.

**A footer strip and the first staging controls, 2026-12-14 16:52.** The user asked
for "a strip below the main window the navigation arrows sit on and the labels, so
they contrast better", and to "begin adding additional controls".

The control row had no background at all: the panel background ends at the grid's
bottom edge (`0,-24` to 480 by 408), so the two page buttons and the info label sat
directly on the game. The footer fixes that:

- `ControlHeight` is now 40 and `FooterQuad` fills `0,384` to `0 + 480` by 40 in
  44,44,54, which is lighter than the grid's 24,24,28 and darker than the buttons'
  72,72,88. The strip is drawn in the same white group as the borders, so it is
  over the background and under the buttons and the words.
- The two page buttons moved down to `ButtonY` 394 (10 pixels into the strip) and
  are lighter than before, so the arrows read against the strip.
- The label is now two lines, 196 by 36 at `InfoX` 84, `InfoY` 386. Line one is the
  chosen art and hue (`art 0x0E42   hue 0x021`, or the hue on the hue page), line
  two is the staged set. `Text` bakes both lines in one pass, because `DrawString`
  breaks at the `\n`.

**The first staging controls.** Three buttons sit on the right of the strip, 56 by
20 at `StageX` 284, `CycleX` 344 and `DeleteX` 404, labelled "stage", "next" and
"del" with the same baked text as the tabs. `ControlAt` returns `ControlStage` 4,
`ControlCycle` 5 and `ControlDelete` 6 for them; `Engine` handles 4, 5 and 6 before
the cell hit test and refreshes the label with `Batch.Changed`.

`Stage.cs` is new and holds the set in this client only, with no packet at all:

| Member | Does |
| --- | --- |
| `Stage.Add(graphic, hue, x, y, z)` | adds one item at the player's tile, serial from `0x40000001 + 100` up; refuses graphic 0 |
| `Stage.Next()` | steps to the next item, wrapping |
| `Stage.Delete()` | removes the selected item and selects the last one left |
| `Stage.Info()` | the second label line: `staged 3/3 0x0E42 100,200,0` |

`Engine` keeps the player's tile from the last `OnPlayerPositionChanged` call
(`_playerX`, `_playerY`, `_playerZ`), so stage places at the player, not at a
target cursor: this panel cannot take one yet. The item shape matches Spike's
`Staged` (serial, art, hue, tile), which keeps a later save and Commit simple.

**Verified offline, 2026-12-14 16:52**, the harness again, 2560x1369:

- `build returned True`, setup 421, frame 244, so 135 slots are free against the 81
  uploads a page switch needs; setup and frame both end in effect and draw pairs;
- `ControlAt` gives -1 at the left button (2070,439), 1 at the right (2116,439), 4
  at stage (2352,439), 5 at next (2412,439), 6 at del (2476,439), and 0 on the
  label (2150,430) and on the art tab (2068,25);
- `Call("Changed")` reports frame 245 for one frame, then 244 after `FrameConsumed`,
  so the new label rides in the free slots and the cells are not uploaded;
- the label buffer holds 1020 non-zero bytes with one line and 2056 with two, and
  `InfoText` reads `art ----   hue none` then `staged 1/1 0x0E42 100,200,0`;
- stage, next, delete and delete-on-empty give `1 staged`, `1 of 2`, `1 staged` and
  `staged 0`, the log lines carry serials `0x40000065` and `0x40000066`, and
  `Add(0, ...)` is refused with `stage: no art chosen`;
- after `Move(9999,9999)` the panel stops at 2080,945 and the stage button is still
  hit at 2370,1344, so the footer stays inside the window.

**Target cursor, and the items drawn in the world, 2026-12-14 16:56.** The user asked
for a target cursor on **stage**, and for the staged items to be drawn in the world
"so I can see where each one will go before anything is committed".

The plugin does not draw the items. `Engine` hands an item packet to the client's
own inbound queue (`header.Recv`, the client's `OnPacketSendRecv` type, the same
pointer Spike calls), so the client reads it as a packet from the shard and draws the
art at its tile with its own depth sort, zoom and hue. Three packets, copied field
for field from Spike, which was verified in game:

| Packet | Used for |
| --- | --- |
| `Packets.WorldItem` | 0x1A for art below 0x4000, 0xF3 for art of 0x4000 and above |
| `Packets.Delete` | 0x1D for one staged serial |
| `Packets.TargetCursor` | 0x6C, ground point, so the client shows its own cursor |

The flow:

1. A press on **stage** calls `Stage.Request(graphic, hue)`. It injects 0x6C with
   cursorTarget 1 and a fresh cursor id and remembers the art and hue; the label
   reads `click a tile`.
2. The client shows its target cursor. The click returns as the client's outgoing
   0x6C, which `Engine.OnPacketOut` reads with `Packets.ReadTargetReply` (serial at
   7, x at 11, y at 13, z at 16, graphic at 17), then `Stage.Target` stages the art
   and hue at that tile.
3. `Stage.Add` takes a serial from `0x40000001 + 100` up and injects the item packet,
   so the art appears on that tile at once. `Stage.Delete` injects 0x1D for the same
   serial.

If the client does not take a packet (`Engine.Inject` returns false, which is what
happens outside the client), nothing is staged: the log says which packet was
refused, so the set can never hold an item the user cannot see.

`Engine` finds the `OnPacketSendRecv` delegate type by reflection, builds `_recv`
from `header.Recv` for injection and writes its own `OnPacketOut` into
`header.OnSend`, logging the round trip as it does for the draw hook. `OnRecv` is
left alone. Only one plugin can own `OnSend`, so Spike and InClient must not both be
enabled when a target click has to arrive.

**Verified offline, 2026-12-14 16:56**, the harness again:

- `1A 0x0E42` is 18 bytes `1A 00 12 C0 00 00 65 0E 42 00 01 00 64 80 C8 00 00 21`:
  serial with the amount bit, graphic, amount, x 100, y with the hue bit, z, hue
  0x21;
- `F3 0x4E42` is 26 bytes `F3 00 01 00 40 00 00 65 4E 42 00 00 01 00 01 00 64 00 C8
  05 00 00 21 00 00 00`, type byte 0 so the client keeps it a plain item;
- `1D` is `1D 40 00 00 65` and `6C` is 19 bytes with cursorTarget 1 and id 7;
- `ReadTargetReply` reads a ground reply as x 100, y 200, z -16, reads an object
  reply with serial `0x40000065`, and refuses a 0x6C whose byte 1 is not 0 or 1;
- with no client attached, `Request` logs `the client did not take the target
  cursor`, `Add` logs `the client did not take the item packet`, and the set stays
  empty, so the guard around `Inject` holds;
- the waiting label reads `click a tile`, and the footer still builds with the
  stage button answering 4 at 2352,439.

**Defect found in game, 2026-12-14 17:02: the stage cursor fired at once.** The user
reported "the Cursor fires immediately and the object winds up placed on the screen
directly under where the stage button is".

Cause, read from the client source: ClassicUO answers a target in
`GameSceneInputHandler.OnLeftMouseUp`, not on the press. The plugin raised the 0x6C
during the press on the stage button and returned 1, which does take that press out
of the SDL queue (`GameController.HandleSdlEvent` returns true into
`SDL_SetEventFilter`), but the *release* still reached the client, and it answered
the fresh target at the button's own screen point. That answer is a tile under the
panel.

Two changes:

- The panel takes the release as well as the press. A press inside `Batch.InPanel`
  sets `Engine._swallowRelease`, and the next release returns 1, so no half of a
  panel click can answer a game target. `InPanel` covers the handle strip, the grid
  and the footer.
- The cursor comes up on the next mouse move: the press only sets `_stageWanted`, and
  `Engine.RaiseCursor` runs from the 0x0400 handler, never from the press or its
  release. `Stage.Request` then sets `_waiting`, and the label reads `click a tile`.

Also fixed: a press on an empty part of the panel (between cells, or on the label)
used to fall through to the game. Every press inside the panel is now taken.

**Not seen on screen yet:** the fixed stage flow, the target cursor, an item drawn at
the clicked tile, `next` cycling, and `del` removing the art. The check is: pick art,
press stage, move the mouse (the cursor comes up), click a tile in the world, the art
appears on that tile, the label counts it, del makes it vanish, and nothing new
appears in the shard.

## The rest of the Spike controls, and the number field, 2026-12-14 17:31

The footer now carries the whole Spike set. It is 108 pixels high, in three rows
under a full width info label:

- row 0 at `PanelHeight + 40`: page back (8), page next (44), the number field
  (84, 88 wide), stage (180), next (240), del (300), sel (360);
- row 1 at `+62`: X- (8), X+ (68), Y- (128), Y+ (188), Z- (258), Z+ (318);
- row 2 at `+84`: save (8), save as (100), load (192), each 88 wide.

The info label is 464 wide now (`PanelWidth - 16`) instead of 196, so the staged
line fits.

### What each control does

- **stage** and **sel** raise their cursor on the next mouse move, never on the
  click: `_stageWanted` and `_selectWanted`, then `Engine.RaiseCursor`.
- **sel** picks a staged item to work on again: `Stage.RequestSelect` injects the
  same 0x6C, `Stage.Target` takes the serial the client sends, and `SelectAt`
  matches it, or takes the nearest item within two tiles.
- **X/Y/Z** move the selected item one tile: `Stage.Move` sends a 0x1D for the
  serial and then the same serial at the new tile, so the client reads one item
  that moved. If the client refuses the second packet, the item is dropped from the
  set: an item that is not drawn cannot be found again.
- **del** removes the selected item and **next** steps the selection, both as
  before.
- **save** writes `inclient-staged.json` beside the plugin DLL
  (`Data\Plugins\InClient`); **save as** wrote the next free
  `inclient-staged-2.json`, `-3` and so on; **load** read the default file, or the
  newest numbered copy when the default was missing. Load adds to the set, and every
  loaded item takes a fresh serial.
- No file dialog, on purpose: a modal `SaveFileDialog` runs on the game's own
  thread and stops the game while it is open. Spike could show one because its
  boxes belong to the overlay window's own thread. **Changed on 2026-12-14 19:23:**
  save as and load open a real file window on a thread of their own; see the last
  section.

### The number field

The field takes the keyboard on a press. `Engine` reads SDL key events (0x0300
press, 0x0301 release, keycode at byte 28), and while the field has the keyboard
every key returns 1 into the event filter, so the game never sees a digit. Digits,
the letters a to f and the x of `0x` append, up to six characters; backspace
deletes, Enter searches, Escape drops the field. A press anywhere else gives the
keyboard back.

`Engine.Search` takes a **plain decimal** number, which is the shortcut staff asked
for, and also `0x`, because that is how a UO id looks everywhere else.
`Batch.Jump` opens the page that holds the id: on the hue page that is `value / 80`;
on the art page it is the count of ids with art below the value divided by 80,
because the art page skips gaps. The cell with that id is then selected, which sets
the chosen art and hue the stage button uses.

The field's label is rebaked on every key, and its pixels ride in the free slots
after the frame list, like a page turn.

### Verification, offline

Throwaway net472 x64 harness against the built DLL, `Batch.Build(2560, 1369)` at
origin 2060,40, then removed:

- setup 487 commands, frame 288, 425 of the 1200 slots free, so the 80 uploads of a
  page turn still fit. `MaxSlots` went from 800 to 1200 for that reason; a page
  turn took the frame count to 370;
- every control resolves: back -1, next 1, field 8, stage 4, next 5, del 6, sel 7,
  X- 9, X+ 10, Y- 11, Y+ 12, Z- 13, Z+ 14, save 15, save as 16, load 17, and 0 on
  the empty end of a row;
- `InPanel` is true on the footer's last pixel row and false one pixel under it;
- `SetField("3648")` reads back, `Jump(3648)` selects art 0x0E40, `Jump(0x4000)`
  selects 0x4000, and `Jump(70000)` and `Jump(1057)` are refused;
- the JSON reader finds two items in a Spike shaped file and reads graphic 3584
  hue 33 at 1234,567,-3 and graphic 3699 hue 0 at 1235,567,0;
- `Stage.SaveFolder` is the folder of the DLL.

The first harness run caught a real defect: the minus and the plus box of each axis
were drawn and hit-tested on the same six positions, so X+ answered 11 and the Z
pair answered nothing. The pairs sit side by side now (`AxisPairStep`), and the
second run answered every control.

**Not seen on screen yet:** the whole new footer, the field taking the keyboard, the
select cursor, a moved item, and a save and load round trip in the game. The check
is: press the field, type `3648`, Enter, the art page opens on `0x0E40`; stage an
item; press sel and click the item, the label names it; X+ moves the art one tile
over; save, del, then load, and the item comes back.

**Known limits:** the items exist only in this client, so an area refresh or a relog
removes them and the shard never hears of them; the staged set is memory only until
save is pressed; the click point is the tile the client reports, and the art is
drawn where the client would draw that tile, not where a real item would sit on it;
a window resize rebuilds at the art page, page 0, keeping the chosen hue and the
staged set; the one-frame upload assumes the draw callback runs once per frame; the
labels use the Segoe UI font of Windows and `System.Drawing`; the SDK art cache
grows with every page visited; save as leaves numbered files in the plugin folder
until someone deletes them; the field opens on an empty text, so the number must be
typed again for each jump; a jump to an art id costs one scan of the art table to
count the ids below it.

**Next:** Commit, the step that names the staged items to the shard, with its
EventID written into the saved file.

## Keys through the hotkey callback, and save feedback, 2026-12-14 19:17

Seen in the game: the page arrows, the tabs, `stage`, `next`, `del`, `sel`, the six
axis buttons, `save`, `save as` and `load` all answer. The number field took the
press (`field: has the keyboard` in the log) but no typed digit ever reached it.

### Why the field stayed empty

`Engine.WndCallback` read the SDL key events (type `0x0300`, keycode at byte 28,
down flag at byte 36). The client does not pass key events to `OnWndProc`: in
`GameController.HandleSdlEvent` the plugin filter is asked first, and the keyboard
work is done after it, but the key events themselves never arrived. There is no key
line in the log between the press that focused the field and the next click, and no
`field: ...` line either, so `Key` was never called.

The client does hand every key press to the plugin hotkey callback:
`Plugin.ProcessHotkeys` calls each plugin's `OnHotkeyPressed` and a `false` return
stops the game from acting on the key (`_ignoreNextTextInput = true`, and `Keyboard`,
`UIManager` and `Scene` are skipped). That is the path the Spike plugin already uses
for F7 to F10, and it works in this client.

So the field reads keys from `OnHotkeyPressed` now:

- `Engine.Hotkey(int key, int mod, bool pressed)` returns `true` for a release, and
  `true` for every press while the field has no keyboard, so the game keeps the key;
- while `_fieldFocused` is set it calls `Engine.Key`, then returns `false`, so the
  field takes the key and the game does not see it;
- the SDL key branch is gone from `WndCallback`, so a key can never be read twice.

`Key` itself is unchanged in what it accepts: digits, `a` to `f`, `x`, backspace
(0x08), Enter (0x0D) and keypad Enter, Escape (0x1B), six characters at most. Each
accepted character logs `field: '...'`, so the next test shows exactly how far the
typing got.

### Save, save as and load now say what they did

The three file buttons wrote and read their files during the same test —
`inclient-staged.json` plus `-2` to `-8`, and `load: 3 items from ...` — but nothing
on the panel changed, so they looked dead. `Stage` keeps a `_note` line now and
`Stage.Info` returns it in place of the staged line:

- `saved 6 to inclient-staged.json`, `loaded 3 from inclient-staged.json`,
  `no file to load`, `save failed`, `load failed`;
- any change to the staged set (`Add`, `Delete`, `Move`, `Next`) clears the note, so
  the usual `staged 2/6 0x0E40 ...` line comes back on the next action.

File names only, not full paths: the footer label is two lines of 480 pixels and the
folder is long.

### Verification status

Built: `dotnet build -v q` in `Seer Plugin/InClient`, 0 warnings, 0 errors. The DLL
`204288` bytes was copied to `Documents/ClassicUO/Data/Plugins/InClient`. The hotkey
setup sits in its own `try`, so a refused delegate leaves the drawing and the packet
hooks in place.

**Not verified in the game:** that typing now fills the field, that Enter jumps, and
that the note line appears. Nothing here is a runtime check. The next test is: press
the field, type `3648`, Enter, and the art page should open on `0x0E40`; then stage an
item, press `save`, and the label should read `saved 1 to inclient-staged.json`.

If it fails, the log tells which part: `hotkey: keys arrive here (first keycode ...)`
means the callback is installed at all; a `field: '3'` line means the digit reached
the field; no `field:` line at all means the callback did not fire, and `OnHotkey
hook not created` in the install lines says the delegate was refused.

### Known limits

- `OnHotkeyPressed` is one header slot, like `OnSend`: Spike and `InClient` cannot
  both own it, and the last plugin to load wins. They must not be enabled together.
- The client skips the hotkey callback while a text box other than the system chat
  box has the keyboard focus (`Plugin.ProcessHotkeys`), so the field takes no keys
  while a gump text box is focused. Press the field again after closing the gump.
- Keys reach the field only in the world: `ProcessHotkeys` returns early when
  `World.InGame` is false.

## Save as and load get real file windows, 2026-12-14 19:23

Both buttons did the same thing in practice: `save` wrote `inclient-staged.json` and
`save as` wrote the next numbered copy next to it, with no way to choose a name or a
folder, and `load` always read the default file. The numbered copies went as far as
`inclient-staged-8.json` in one test.

Now:

- **save** is unchanged: `inclient-staged.json` in the plugin folder, one click.
- **save as** opens the Windows save window (`SaveFileDialog`, filter
  `Staged items (*.json)|*.json|All files (*.*)|*.*`), starts in the plugin folder,
  and offers `inclient-staged.json` as the name. The file goes wherever the window
  says.
- **load** opens the Windows open window (`OpenFileDialog`, same filter,
  `CheckFileExists` on) and reads the file that is picked.

### Why the window is not opened on the game's thread

A modal window opened from `WndCallback` runs its own message loop on the thread
that is drawing the game, and the game stops until the user closes it. That was the
reason the earlier build had no window at all.

The window now opens on its own background STA thread (`Stage.Ask`):

```
WndCallback  ->  Ask(save)  ->  new Thread(Choose).SetApartmentState(STA)
Choose       ->  SaveFileDialog / OpenFileDialog, one path out
              ->  _dialogPath, _dialogSave, _dialogDone under DialogGate
DrawCallback ->  Stage.Pump(): takes the path on the game's thread
              ->  Write(path) or Read(path), then Batch.Changed()
```

Only the window runs on the second thread. `Write` and `Read` stay on the game's
thread, because `Read` calls `Add`, which injects item packets into the client, and
no client call may come from another thread. The hand-over is one string and two
bools behind a lock, so no window code ever touches the staged set.

A window that is already open blocks a second one (`_dialogOpen`), and a cancel is
not silent: it sets the footer note `no file chosen`.

### Verification status

Built: `dotnet build -v q`, 0 warnings, 0 errors, with the new
`System.Windows.Forms` reference in `InClient.csproj`. The DLL `205824` bytes was
copied to `Documents/ClassicUO/Data/Plugins/InClient`.

**Not verified in the game:** that the save window and the open window appear, that
the game keeps running behind them, and that a file picked in another folder is
written and read. Nothing here is a runtime check.

What the log will say: `file: save to <path>` or `file: load from <path>` when the
window closes, `file: cancelled` for a cancel, `file window failed: ...` if the
window itself throws, and then the usual `save: ...` or `load: ...` line
from `Pump` on the next frame.

### Known limits

- The window has no owner window, so a full screen game can draw over it. If that
  happens, use windowed mode, or the `save` button, which needs no window.
- The window is a WinForms window on its own thread and uses the classic Windows
  look, because the client never calls `Application.EnableVisualStyles`.
- The plugin still needs the .NET Framework on the machine for
  `System.Windows.Forms`; the client already loads it from the GAC.
- `load` no longer falls back to the newest numbered file. The old numbered files
  from the earlier test are still in the plugin folder; delete them by hand.

## The field is a real text box now, and F10 hides the panel, 2026-12-14 19:31

Two things from the 19:19 build did not work, and both had the same cause: no key
reached the plugin at all.

- The log for the 19:24 and 19:26 sessions has the install line `OnHotkeyPressed
  hook ... round trip ok` but not one `hotkey:` line, so `Plugin.ProcessHotkeys`
  never called us. `Engine.Hotkey` was removed, and the header slot is left to the
  client again.
- The typed digits never arrived through the window events either, as the 19:12
  session already showed.

So the panel no longer asks the client for keys.

### The label is a text box, but in its own window

The drawn box inside the panel is not a Windows control: the panel is a command
list the client runs inside its own frame. It can only show pixels, so it can hold
no caret, no selection and no paste, and it cannot take typing without key events.
`Field.cs` opens one small Windows text box instead:

- `TextBox` filled with what the panel shows, `OK` and `Cancel` buttons, Enter as
  `AcceptButton`, Escape as `CancelButton`, `MaxLength` 16;
- it opens on its own STA thread, the same arrangement as the save window, so the
  game keeps running behind it and the game's thread never blocks;
- `Field.Pump`, called from the draw callback, takes the text on the game's thread,
  sets the footer field, and calls `Engine.Search(text)`; a cancel changes nothing;
- the footer still shows the id that is in use, which is now a mirror of what was
  typed in the box rather than the thing you type into.

`Engine.SetField` is still what the footer shows; the old `Engine.Key`, the digit
filter and `_fieldFocused` are gone.

### F10 shows and hides the panel

No key event and no hotkey callback means the key has to be read, not received.
`Engine.PollKeys` reads SDL's own keyboard state once per frame from the draw
callback:

- `SDL_GetKeyboardState` gives one byte per SDL scancode; `ScancodeF10` is 68;
- `SDL_GetKeyboardFocus` must be our window, so F10 in another program is ignored;
  a zero answer is treated as "no other window", because the call can return nothing
  before the first frame;
- the press is edge detected (`_f10Down`), so one press is one toggle;
- `Batch.Shown` is false while hidden: the draw callback returns no commands, and
  `InPanel`, `InTitleBar`, `HitTest` and `ControlAt` all answer no, so a hidden panel
  cannot eat a click meant for the game;
- the staged items stay in the world while the panel is hidden, and nothing is lost.

### Verification status

Built: `dotnet build -v q`, 0 warnings, 0 errors. The new types were read back from
the built assembly: `Assistant.Field` exists, and `Engine.PollKeys` is there.

**Not verified in the game.** The copy was blocked at first: the client was running
and held `Data\Plugins\InClient\InClient.dll`, so `cp` failed with `Device or resource
busy`. A retry loop waited for the file to be free and copied it at 19:35; the built
and the installed DLL are the same file (`207360` bytes, md5
`9d3f28fbea33f7c22195bb31977d577e`). Nothing in the game has run this DLL yet.

What the log will say: `field: box opened`, then `field box: '3648'` when the box
closes, then `field: jumped to 3648 (0x0E40)`; `F10 watch: state ..., focus ...,
window ...` once after the first frame, and `F10: the panel is off` or `on` for each
press.

### Known limits

- The id box is a separate window, not a box inside the panel. That is the only way
  to get a caret, a selection and Ctrl+V without key events.
- The box has no owner, so a full screen game can draw over it.
- F10 is read only while the game is the window with the keyboard, and only while a
  player is in the world.
- If SDL3 does not export `SDL_GetKeyboardState` or `SDL_GetKeyboardFocus`, the poll
  logs `key poll failed` once and F10 does nothing; nothing else is affected.

## Why F10 did nothing, and the key events, 2026-12-14 19:41

The 19:31 build ran in the game. Its log answers both questions.

### F10: the wrong scancode

```
19:36:33.941  F10 watch: state 0x7FFB01D3AA5A, 512 keys, focus 0x2C724603E40, window 0x2C724603E40
```

So `SDL_GetKeyboardState` works, and the game window does hold the keyboard. The
defect was one number: `ScancodeF10` was 68. SDL numbers the function row from F1 =
58, so F10 = 67 and 68 is **F11**. `PollKeys` therefore watched a key that was never
pressed. It is 67 now, with the arithmetic written down beside it.

The rest of the F10 code was sound: the edge flag makes one press one toggle, a zero
focus answer counts as "no other window", and the poll runs before the hidden check,
so F10 still works while the panel is hidden.

### F10 works: confirmed in the game, 19:58

The 19:41 build ran. The log has `F10: the panel is off` / `F10: the panel is on` in
pairs, and the user confirmed that F10 opens and closes the panel. The scancode 68 was
the whole fault.

### Key events do reach the plugin

The same session answered the other question. The first key event logged was the F10
press:

```
19:58:46.718  event type 0x300
19:58:46.719  key event 0x300 code=1073741891 bytes=43 00 00 00 43 00 00 40 00 10 44 00 01 00 00 00
```

Read against the SDL3 layout, the sixteen bytes start at offset 24:

| bytes | value | meaning |
| --- | --- | --- |
| 24 | `43 00 00 00` = 67 | scancode, F10 |
| 28 | `43 00 00 40` = `0x40000043` | keycode, F10 |
| 32 | `00 10` = `0x1000` | modifiers, Num Lock on |
| 34 | `44 00` = `0x44` | raw key |
| 36 | `01` | down |
| 37 | `00` | repeat off |

So keys do reach `OnWndProc`, and the down flag really is byte 36 with the value 1. The
earlier build's byte 36 test was therefore not the fault, and the guess that it was
is written down here to be corrected: the old code would have called `Key` for a digit.

No `field: '...'` line came from that session either. The field did take the click
(`field: focused; ...`), and the first press after it was a second press on the same
field, which opens the Windows box. So the panel asked for typing but showed no sign
that it was ready: a drawn label looks the same before and after a click. That is the
defect that was left.

### The field shows that it has the keyboard, 20:03

- The field label now ends with a caret `|` while the field has the keys, and the
  caret blinks twice a second (`Batch.SetCaret`, called from the draw callback) so a
  click on the field is visibly different from a click on a word.
- Every key that arrives while the field has the keys is logged as
  `field: key 0x<type> code=<keycode>`, up to twelve lines, then the accepted keys log
  `field: '...'` as before. A session that types into the field and shows no such
  line is proof that the key did not arrive.
- The caret and the field focus are cleared by a press on any other control, by Enter
  and by Escape.

### The earlier byte-36 guess, corrected

The 19:12 build tested the key press like this:

```csharp
if (type == 0x0300 && *(at + 36) != 0)   // 0x0300 is key down, byte 36 the down flag
{
    Key(*(int*)(at + 28));
}
```

The guess that this byte was the fault is wrong: the event measured above has `01` at
byte 36. The paragraph stays here as a correction. The real order was: the keys
arrived, the field took the press and returned 1 (so the game never saw the key
either), and the panel gave no sign that it was waiting, so the next press opened the
Windows box. The press is now read from the event type alone (`0x0300` press, `0x0301`
release), which needs no flag byte.

### The hotkey path is closed by the client

The 19:19 and 19:24 builds installed `OnHotkeyPressed` and the client accepted it
(`round trip ok`), but the callback never ran. The client gates it in
`Plugin.ProcessHotkeys`: it returns early unless the system chat text box holds the
keyboard focus. It is not something a plugin can turn on, so the hook is gone.

### Direct typing in the field, 20:08

`Field.cs` and its Windows box are deleted. One press on the field is enough:

- the label ends with a blinking caret while the field has the keys (`Batch.SetFieldFocus`
  bakes the caret, `Batch.SetCaret` blinks it from the draw callback);
- the digits `0`-`9`, the keypad digits, the hex letters, `x`, backspace, Enter and
  keypad Enter are taken by the panel, and the game does not see them;
- Enter searches for the id and drops the focus; Escape empties the field and drops it;
- a press on any other control drops the focus; a press on the focused field again
  only empties it, and no window opens.

The keypad keys hide their number under the `0x40000000` mark: scancode 89 to 97 are
1 to 9 and 98 is 0. `Engine.Key` turns those into the plain digits, so a number typed
on either part of the keyboard lands the same way.

The save and load windows are still read before the F10 hidden check, so a save or a
load lands even while the panel is hidden. The field needs no such step: it has no
window, so its text is in the panel as it is typed.

### Verification status, 20:08

Built: `dotnet build -v q`, 0 warnings, 0 errors, with `Field.cs` removed from the
project. The DLL `207360` bytes (md5 `398b034b6a2314522e9f51105fd2276e`) is installed
in `Documents/ClassicUO/Data/Plugins/InClient`; the client has to be started again to
load it.

Confirmed in the game, 19:58 session on the 19:41 build: F10 opens and closes the
panel, the panel stages and draws items, save, save as and load work from the Windows
file windows, and the id box jumps to the typed id.

**Not verified in the game: direct typing into the panel field.** That is the one test
left. Click the field once, look for the blinking caret, type `3648`, press Enter. The
log prints `field: key 0x300 code=…` for the keys, then `field: '3'`, `field: '36'`, …
as they land, then `field: jumped to 3648 (0x0E40)`. A session with `field: focused`
but no `field: key` line means the key never reached the panel.

## Readable saves, and the facet in the file, 2026-12-14 20:26

### What changed

- `Stage.Write` now writes one field per line, two spaces in, CRLF line ends, and the
  file version is 2. A person can read and hand-edit it, and a spawner can read one
  item per block without a parser that ignores whitespace.
- Every item carries `Facet`, the map it was staged on: 0 Felucca, 1 Trammel,
  2 Ilshenar, 3 Malas, 4 Tokuno, 5 TerMur. One spawner can then place and remove the
  whole set on every map, which is the point of the field.
- The footer line for the selected item ends with `facet <n>`, and the `stage:` log
  line carries the facet too.
- Loading a file whose facet is not the one you are on is allowed and logged
  (`load: N of M items are for facet 4, you are on 1; they are drawn here until the
  file is used elsewhere`), because an injected item packet has no facet field and the
  client draws it wherever you are.

The shape:

```json
{
  "Version": 2,
  "Saved": "2026-12-14 20:26:37",
  "Items": [
    {
      "Facet": 1,
      "Serial": 1073741925,
      "Graphic": 3648,
      "Hue": 33,
      "X": 1234,
      "Y": 567,
      "Z": -3
    }
  ]
}
```

### Where the facet comes from

No packet the plugin sees carries the map, and `ProcessWndProc` gets no world state, so
the facet is read from the character with reflection. The character knows its map: in
this client every game object holds the world it belongs to (`BaseGameObject.World`),
so the player leads to the world, and the world leads to its index:

```
ClassicUO.Client.Game          static property, GameController
  .UO                          GameController.UO, an UltimaOnline
    .World                     UltimaOnline.World, the live World
      .Player                  the character
        .World                 the world the character walks on
          .MapIndex            public int, answers Map?.Index ?? -1
```

This was the user's point on 2026-12-14 20:28, and it is the right one: the map is a
fact about the character, so the read starts there. The client's own `World` is used
only when no `Player` object exists yet (the moment before the world is up).

`Engine.Facet` walks that chain over every loaded assembly that has a
`ClassicUO.Client` type, and accepts an answer only when the walked `World` type really
has a `MapIndex` property. That test skips the bootstrap's stub types in
`CuoInternal.cs`, which have a `World` but no map. `Engine.Member` and `Engine.Int`
read one public property or field, so the walk needs no cast to the client's internal
types.

The log proves the chain in one line, once per session:

```
facet: 1 for the character at 1234,567,-3 (OnPlayerPositionChanged said 1234,567,-3)
```

The first pair is the character inside the world that was found by reflection, the
second pair is what the client sent to `OnPlayerPositionChanged`. When the two agree,
the reflected world is the live world and the facet belongs to the character. A `-1`
is written as `-1` and never guessed, so a file tells the truth about an unknown facet.

`Engine.ClientWorld` still logs the winning type once (`facet: the client world
answered from ...`), or `facet: no client world found; a saved file will say -1`.

Rejected alternative: reading the facet from the `0xBF` map-change subcommand alone.
It only arrives when the map changes, so a session that starts on Trammel would never
see it and every item would be saved as facet 0.

Rejected alternative: asking the user to pick the facet. The client already knows it,
and a wrong click would put the whole set on the wrong map.

### Reading an old file

A file written by an earlier build, or by Spike, has no `Facet` line. `Stage.Read`
passes `-1` for that item and `Stage.Add` fills it with `Engine.Facet`, so an old file
loaded on the map it was saved on is correct. The reader is still the same item
pattern, `\{[^{}]*\}`, with `Number` for each field; the pretty layout has no nested
braces, so the pattern still matches one item per block.

### Verification

- `dotnet build -v q`: 0 warnings, 0 errors. DLL `210432` bytes (md5
  `ffb1a74bb0629c4d59a5359f6fdb526d`) copied to
  `Documents/ClassicUO/Data/Plugins/InClient`; start the client again to load it.
- The save format was checked off-line, not in the game: a throwaway harness in
  `nexusuo-dev - Copy/harness` loaded `InClient.dll`, filled the private `Stage.Items`
  list with two items (facet 1 and facet 4, one with `Z = -3`) and called the private
  `Stage.Write`. PowerShell `ConvertFrom-Json` read the result back as `version=2`,
  `items=2`, `facets=1,4`. The harness and its temp file are deleted.
- **Not verified in the game:** that `Engine.Facet` answers at all. Read the log after
  the next save for `facet: <n> for the character at <x>,<y>,<z> (...)` and check that
  `<n>` is the map you were on and that the two tiles agree. If the log says
  `facet: -1` or `no client world found`, the walk needs another look at the live
  client.
- Not verified: the reading of a pretty file in the game, and the cross-facet warning
  line, which needs a save on one map and a load on another.

### Next step

Save once on Trammel (facet 1) and once on another map if one is reachable, then open
the two files and confirm the `Facet` numbers. That is the last unknown in the file
format before Commit and the spawner work.

## The facet comes from the shard's map change, 2026-12-14 20:36

### What the 20:30 session showed

`Test3.json` (saved at 20:30:31 from the 20:28 build) is in the new readable shape,
four items, and every one of them says `"Facet": -1`. The log says why:

```
20:29:52.040  facet: no client world found; a saved file will say -1
```

So the reflection walk of 20:28 never found the client's world, and the
`World.Player.World.MapIndex` chain written above never ran. That section describes a
chain that exists in the ClassicUO **source**, but this client cannot answer it.

### Why reflection cannot work in this client

`Documents/ClassicUO/cuo.dll`, the game itself, is a 14 MB **native** PE32+ library,
not a .NET assembly. Loading it with `Assembly.LoadFrom` answers
`BadImageFormatException: Bad IL format`. The install is a NativeAOT build:

- `ClassicUO.exe` (213 KB) and `cuoapi.dll` (30 KB) are the .NET Framework side: the
  bootstrap and the plugin API;
- `cuo.dll` is the game, published to machine code, so its `World`, `Player` and
  `MapIndex` have no metadata and no `ClassicUO.Client` type exists to find.

`cuoapi` exposes only what the plugin header carries: `GetPlayerPosition` gives x, y, z
and no map. So the facet cannot be read out of the running client at all. The
reflection code (`Engine.ClientWorld`, `Engine.Member`, `Engine.Int`,
`Engine.LogFacetOnce`) is deleted.

### Where the facet comes from now

From the shard, in the packet the shard already sends. In `Server/Network/Packets.cs`:

```csharp
public sealed class MapChange : Packet
{
    public MapChange(IEntity m) : base(0xBF)
    {
        EnsureCapacity(6);
        m_Stream.Write((short)0x08);                        // big endian: 00 08
        m_Stream.Write((byte)(m.Map == null ? 0 : m.Map.MapID));
    }
}
```

`Server/Mobile.cs` sends `new MapChange(this)` whenever a mobile's map is set, which
covers the login and every facet change. `Map.MapID` is the server's own facet number:
0 Felucca, 1 Trammel, 2 Ilshenar, 3 Malas, 4 Tokuno, 5 TerMur, the same number a
spawner uses.

On the plugin side:

- `Engine.Install` now also fills `header.OnRecv` with a new `Engine.OnPacketIn`, using
  the same `OnPacketSendRecv` delegate type as the `OnSend` hook that was already
  there. `Network/Plugin.cs` calls `_onRecv` for every incoming packet and keeps the
  packet when the plugin returns true.
- `Engine.OnPacketIn` looks for `data[0] == 0xBF`, `data[3] == 0x00`,
  `data[4] == 0x08` in a packet of at least six bytes, and keeps `data[5]` as the
  facet. `Engine.Facet` is now just that number, `-1` until a map change has been
  seen.
- A change is logged once: `facet: 1 from the shard's map change`.
- The `facet: -1` in `Test3.json` was written before any of this; save again to get
  the number.

Rejected: keeping the reflection as a first try and the packet as a fallback. The
reflection cannot succeed on this client, so it would only add a failing walk and a
misleading log line to every save.

### Verification

- `dotnet build -v q`: 0 warnings, 0 errors. DLL `208896` bytes (md5
  `6cc14868304493a723ed3463147008d4`) copied to
  `Documents/ClassicUO/Data/Plugins/InClient`; start the client again to load it.
- Off-line: `cuo.dll`   was inspected with a throwaway project (`cuo-probe`, deleted);
  `file cuo.dll` reports `PE32+ executable (DLL) x86-64` and `Assembly.LoadFrom`
  fails with `BadImageFormatException`. The packet layout was read from
  `Server/Network/Packets.cs` (`MapChange`) and `Server/Network/PacketWriter.cs`
  (`Write(short)` is big endian) and from `Network/Plugin.cs` (`header.OnRecv` →
  `_onRecv`, called for each incoming packet).
- **Not verified in the game.** The next save should log
  `OnRecv hook 0x..., round trip ok, the bootstrap will accept it` at install and
  `facet: <n> from the shard's map change` at login, and the file should carry that
  number. If the hook line is missing, look for `OnRecv hook not created; the facet
  stays unknown`.

### Known gap

A facet number is only known after the shard's map change has been seen. The plugin
is loaded at client start, so the login packet is normally seen. If the plugin is
reloaded while the character is already in the world, `Facet` stays `-1` until the
character changes facet once.

## The plugin is called Wanda, 2026-12-14 20:47

The panel works, so it gets a name. The shipped plugin is **Wanda**.

### What changed

| Thing | Before | Now |
| --- | --- | --- |
| Assembly and file | `InClient.dll` | `Wanda.dll` |
| Install folder | `Data/Plugins/InClient/` | `Data/Plugins/Wanda/` |
| Profile entry | `...\Plugins\InClient\InClient.dll` | `...\Plugins\Wanda\Wanda.dll` |
| Log file | `%TEMP%\spike-inclient.log` | `%TEMP%\wanda.log` |
| Fallback save folder | `Documents\ClassicUO\Data\Plugins\InClient` | `...\Data\Plugins\Wanda` |
| Assembly metadata | `InClient` | `Wanda`, description "Wanda: an in-client panel that stages decorations" |

The profile entry was changed in `Documents/ClassicUO/settings_Local.json`, the only
profile that listed the plugin.

### What deliberately did not change

- **The namespace stays `Assistant`.** The client looks for the public class `Engine`
  in namespace `Assistant` (`Network/Plugin.cs` says so in a comment), so a namespace
  rename would stop the plugin loading. `RootNamespace` in the project file is
  `Assistant` for the same reason.
- **The source folder stays `Desktop/Seer Plugin/InClient`.** Only the built file and
  its install path carry the new name; moving the project would break the build paths
  in this document and in the harness notes.
- Every class name (`Engine`, `Batch`, `Stage`, `Art`, `Packets`, `Bundled`) is
  unchanged.

### Old files left in place

`Data/Plugins/InClient/` still holds the old `InClient.dll` and the saves made so far
(`test.json`, `Test2.json`, `Test3.json`). Nothing loads from there now. The new
default save folder is `Data/Plugins/Wanda/`, so the first save from Wanda writes
there; the old files can be moved or deleted by hand.

### Verification

- `dotnet build -v q`: 0 warnings, 0 errors. `bin/Debug/Wanda.dll`, 208896 bytes, md5
  `d797826b71cba65c7cda5781b35bfe16`, copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` with the same hash.
- `settings_Local.json` reads back as
  `plugins=C:\Users\tribe\OneDrive\Documents\ClassicUO\Data\Plugins\Wanda\Wanda.dll`
  after a `ConvertFrom-Json` parse, so the file is still valid JSON.
- **Not verified in the game:** that the client loads `Wanda.dll` from the new folder
  and that the panel still appears. Start the client and check `%TEMP%\wanda.log` for
  `install, header at 0x...` and `OnRecv hook 0x..., round trip ok`. If the client
  writes its settings on exit, check the `plugins` entry again after the first close.

## Server half: the Wanda page, 2026-12-14 22:21

The plugin saves its scenes as JSON; the WebUX page `/wanda` uploads them and
keeps a checked copy in `Encyclopedia/decorations/<id>.json`. That half is
described in `wanda.md`. The plugin itself still checks no access level: the
upload page (Seer) is the gate.

## Wanda: final plugin changes, 2026-12-15

Two client-side changes finished the plugin: Shift+click repeat and the Shift+F10
wipe. `wanda.md` describes both under **The plugin**.

- `Stage.Target` checks `Engine.ShiftHeld` (`SDL_GetModState`) after a placement
  and asks for the stage cursor again through `Engine.WantStageCursor`, so the
  cursor comes up on the next mouse move and each click places another copy.
- `Engine.PollKeys` reads F10 once a frame. With Shift down it calls
  `Stage.Wipe`, which deletes every staged item from the client, empties the
  list, clears the selection and drops a waiting cursor. Nothing goes to the
  shard.

Verification:

- `dotnet build -v q` in `Desktop/Seer Plugin/InClient`: 0 warnings, 0 errors.
  `bin/Debug/Wanda.dll`, 209920 bytes, copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` and packed into `Wanda.zip`
  in the NexusUO root folder.
- The user confirmed on 2026-12-15 that both controls work in the client.
- The user reported on 2026-12-15 that **save** and **load** work in the
  client, that the WebUX **import** (upload) and **load** work with the saved
  file, and that all plugin controls work as expected.
