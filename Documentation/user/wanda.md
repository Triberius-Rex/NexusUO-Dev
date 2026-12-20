# Wanda decoration scenes

Wanda is the in-client decoration builder. You stage items in the game client,
where only your screen shows them, and save the set as a JSON file. The Wanda
page on the web panel takes that file, keeps a checked copy on the shard, and
places that copy in the world or takes it out again.

A shard may give `Wanda.zip` to its players as a utility for testing home
designs and decorations. `Wanda.zip` holds `Wanda.dll`, which the net472
ClassicUO launcher/bootstrap loads. The plugin is safe to hand out: staged
items stay on the player's own screen and never reach the shard. The Wanda page on the web panel
is for **Seer** and above only, so a player cannot upload, place, remove or
delete a scene, and cannot change shard content.

## Who can use it

The Wanda plugin (`Wanda.dll`) needs no account rank. Anyone who has it can stage items on their own screen, so a shard can
distribute it to players as a home design
test tool. The **Wanda** page in the web panel, and with it uploading, placing
and removing, needs a **Seer** account. Below that rank the sidebar does not show
the entry, and a typed address sends you to the home page. The page and its
routes check the rank again, so a player cannot use them to change shard
content.

## Install the plugin

Wanda has two parts: the plugin for the ClassicUO client, and the Wanda page on
the web panel.

1. In the ClassicUO launcher, choose **Import Plugin** and pick `Wanda.zip` from
   the NexusUO root folder. The launcher installs it into the shard profile you
   have selected. The ClassicUO launcher and bootstrap run on .NET Framework
   4.7.2 and load `Wanda.dll`.
2. If the launcher cannot import the zip, install it by hand: copy `Wanda.dll`
   from `Wanda.zip` into `Documents\ClassicUO\Data\Plugins\Wanda\`, then add
   the full path to the `plugins` list in
   `Documents\ClassicUO\settings_<profile>.json`:

   ```json
   "plugins": [
     "C:\\Users\\you\\Documents\\ClassicUO\\Data\\Plugins\\Wanda\\Wanda.dll"
   ]
   ```

   Do not add other DLLs to that folder; ClassicUO tries every DLL there as a
   plugin. The zip also holds `LICENSE` and `THIRD-PARTY-NOTICES.txt`: Wanda is
   licensed under GPL-3.0-or-later and includes third-party notices.
3. Start ClassicUO and log in. A panel opens near the top right of the game
   window. Press **F10** to hide it, and **F10** again to show it.
4. If the panel does not open, look at the end of `%TEMP%\wanda.log`.

## Build and save a scene

The panel has two tabs, **art** and **hues**. Each tab shows a page of 80 cells,
with `<` and `>` buttons to change the page. The panel, its cells, its buttons and
its text are 10% larger than before, and the item art is larger too. Drag the
strip above the grid to move the panel.

1. On the **art** tab, find the item art. You can also click the number field,
   type the art id (a plain number, or `0x` and hex) and press Enter to jump to
   it.
2. On the **hues** tab, pick a hue. Hue 0 keeps the art's own colours.
3. Press **stage**, then click a tile in the game world. One copy of the art
   appears there and becomes the selected item. Hold **Shift** while you click
   to keep the cursor up: each Shift+click places another copy of the same art
   and hue at that tile. Every copy is a separate item, so select one and move
   it on its own. Release Shift to stop after the next placement.

   Press **Shift+F10** to remove every item you staged in this session. This
   clears your screen only. The shard is not touched, and a saved file is not
   changed.
4. To change a staged item, press **sel** and click it, or press **next** to step
   through the staged items. The **X-/X+**, **Y-/Y+** and **Z-/Z+** buttons move
   the selected item one step. **del** removes the selected item.
5. Press **save** to write the scene to `inclient-staged.json` in the plugin
   folder. **save as** lets you pick another name and folder. **load** adds the
   items of a file to what is already staged; it does not clear first.
6. Press **new session** to start an empty scene in the same game session. If
   the current session has unsaved changes, Wanda asks first:
   - **Yes** opens **Save As**. Save the scene, and the new session starts after
     the save succeeds.
   - **No** starts the new session without saving.
   - **Cancel** stays in the current session.

   The items from the previous session stay on your screen as a guide, but they
   are not counted, selected, saved, moved or deleted with the new session.
   Press **Shift+F10** to wipe all staged items, both old and new, from your
   screen. The chosen art and hue stay selected. This is how you build more than
   2000 items: save each part, press **new session**, build the next part, then
   upload and place each file as its own scene. A scene holds up to 2000 items;
   placed scenes can add up to more.

Staged items are on your screen only. The shard and other players do not see
them. Each item records the facet (map) you were on when you staged it. If you
load items staged on another facet, the client draws them on the map you are on,
but the file keeps the facet each item recorded.

## Upload a scene

1. In the game client, build the scene in the Wanda panel and save it (see
   above). The JSON file is in the plugin folder, or wherever you chose with
   **save as**.
2. Sign in to the web panel and choose **Wanda** under **Creation**.
3. Under **Upload a Scene**, click the **Scene file** box and pick the JSON file
   Wanda saved.
4. The **Scene id** field fills from the file name. Edit it if you want another
   name. It may use `a-z`, `0-9`, `-` and `_`, 2 to 64 characters, and it is the
   file name on the shard.
5. The **Name** field is optional. Leave it empty to use the id.
6. Press **Upload**. The status line says what was saved, for example
   `Saved midsummer-fair: 12 items on facet 1.`

An id that is already in the list replaces that scene. If the scene changed
since the list was loaded, the upload is refused and the list reloads; press
Upload again.

## Saved scenes

**Saved Scenes** has a **Scene** dropdown that lists every scene on the shard by
name and id. You must choose a scene; the page shows one scene at a time. The
line above the dropdown says how many scenes are stored.

The card for the chosen scene shows its name, id, the number of items and the
facets it uses, who uploaded it and when, and whether it is placed in the world.

**View** opens the scene in the **Scene Viewer** below the card. It shows the
JSON file the shard keeps, exactly as it is stored, with the scene name, id,
item count and facets above it. Press **Close** to hide it. This is the shard's
copy, not the file you uploaded.

**History** lists the kept versions of the chosen scene with the time each was
kept, its revision and its size. Press **Restore** on a version to put it back
after a confirmation. The version in use is kept in the history first, as with
any other save. A scene that is placed in the world must be removed before a
version is restored.

**Delete** removes a scene after a confirmation. If the scene changed since the
list was loaded, the delete is refused and the list reloads. A scene that is
placed in the world cannot be deleted or replaced: remove it first. After a
delete the dropdown goes back to **Choose a scene...**.

## Place a scene

1. Under **Place a Scene**, choose the scene in the **Scene** list.
2. To place it now and keep it until you remove it, leave the window fields
   empty and press **Place**.
3. To give it a date range, tick **Scheduled** and pick **Window starts** and
   **Window ends** in your local time. Press **Place**. The items go in at the
   start and are deleted automatically when the window ends.
4. The scene card then says either `In the world: N items ...` or
   `Scheduled: ...`. To take the items out, press **Remove** on the card and
   confirm. Removing a scheduled scene before its start cancels it.

The items go into the world on the facet each item records, so one placement
covers every map the scene uses. Facet 0 is Felucca, 1 Trammel, 2 Ilshenar,
3 Malas, 4 Tokuno and 5 TerMur. You do not pick a map, and you can be anywhere
when you place a scene.

## Commands

These do the same thing from inside the game client. They need a **Seer**
account.

| Command | What it does |
| --- | --- |
| `[Wanda list` | Lists every stored scene with its placement state and window. |
| `[Wanda place <id>` | Places the scene now and keeps it until removed. |
| `[Wanda place <id> <start> <end>` | Places the scene in that window. Both times are your local time, for example `2026-12-20T18:00`; a date alone means midnight. |
| `[Wanda remove <id>` | Deletes the items the placement created and drops it. |

## What the shard refuses

An upload is refused, and nothing is saved, when:

- the file has no `Items` list or is not valid JSON,
- the scene has no items or more than 2000,
- the file is larger than 512 KB,
- an item has a graphic outside 1 to 65535, a hue outside 0 to 65535, an `x` or
  `y` outside 0 to 65535, or a `z` outside -128 to 127,
- an item has no facet, or a facet outside 0 to 255. Wanda writes `-1` when the
  client did not know the map; log in, stage the item again and save the scene,
  so every item records its facet.

The message names the item and the value that failed.

A placement is refused, and nothing is put in the world, when:

- the scene id is already placed,
- a scheduled placement has no start or no end, ends before it starts, or its
  end has already passed,
- an item's facet has no map on this shard,
- an item's x or y is outside its map,
- an item's height is more than 20 tiles below the ground, or more than 60 tiles
  above the highest surface at that tile.

## Limits

Placed items are ordinary items in the world and behave like the art they use.
They cannot be picked up, and they are removed only by **Remove**, by a
scheduled window ending, or by deleting them in game. An item whose art blocks
movement blocks it; a walkable item stays walkable. The shard checks the facet,
the map bounds and a height band for every item: it may be at most 20 tiles
below the ground and 60 tiles above the highest surface at that tile. The band
leaves room for house floors, so it does not promise that an item's art fits
where it lands.
A placed scene saves with the world, and its placement state is kept in
`Saves/Wanda/placements.json`. The automatic save keeps this file, so the scene
stays listed as placed after a restart. If the file is lost while the scene's
items are still in the world, the shard matches the stored scene to those items
at the next start and lists the scene as placed again, so **Remove** works. If
an item was moved or deleted, the match fails and the scene stays not placed.
One scene can be placed once at a time. A scheduled placement runs once: it is
not repeated every day or every week.

## Need the internals?

See `../Engineering/wanda.md` for the file format, the validation, the routes and
the access rule.
