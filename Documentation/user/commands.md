# NexusUO commands

Every command is typed in the game client and starts with a bracket: `[JsonReload`.
Arguments are separated by spaces.

- `<angle brackets>` mean required, `[square brackets]` mean optional.
- `a|b|c` means pick one.
- Some commands ask you to **target** something after you press Enter; those say
  "then target" in the description.
- Access level is the minimum a character needs. A command refuses silently or
  with "you do not have access" below that level.
- The stock RunUO/ServUO commands (`[add`, `[props`, `[help` and the rest of the
  original shard) are still there; `[help` lists everything your access level
  allows. This page covers the commands NexusUO adds.

The same list is served in the web UI at `/commands`, for GameMaster and above.
The page is a hand-kept copy of this file, so an edit here wants the same edit
there.

| Level | Typical account |
| --- | --- |
| Player | a normal player |
| Counselor | junior staff |
| GameMaster | staff who build and run content |
| Seer | event staff |
| Administrator | shard operators |
| Developer / Owner | code owners |

## Spawn engine

The spawn database is `Spawns/all_spawns.json`, holding every spawn node. See
[spawn-engine.md](spawn-engine.md) for how it works.

| Command | Access | What it does |
| --- | --- | --- |
| `[JsonReload` | Administrator | Re-reads `Spawns/all_spawns.json` into the running shard and reconciles the world. It never runs the XML migration, and it does not overwrite a file that changed on disk; a save the shard still had pending is written first only when the file is untouched. This is the safe command after editing the JSON or pasting in a new database. |
| `[JsonSave` | Administrator | Writes the shard's in-memory spawn set over `Spawns/all_spawns.json`, discarding any edit made to the file since it was loaded. Use it deliberately, for example to clear the "file changed on disk" block when you mean to keep the shard's copy. |
| `[JsonResetNode <nodeId>` | Administrator | Clears one node's "abandoned" flag and failed-fill count so it starts trying again without a restart. Runtime only; the database is not changed. |
| `[SpawnAudit [nodeId]` | Administrator | Read-only audit. Per node: authored ceiling, counted population and actually alive. With a node id (or part of one) it prints that node entry by entry. It also lists creatures whose node is no longer in the database. |
| `[SpawnRespawnAll [confirm]` | Administrator | Rebuilds every node where it stands: despawns what it owns, resets tier progression and refills. Dry run unless you add `confirm`. The work is spread over timer pulses, so the shard keeps running. |
| `[SpawnPurge [confirm]` | Administrator | Finds the stray probe creatures left at internal map `0,0,0` by the old tile validator, lists them and writes the list to `Logs/SpawnAudit/`. Dry run unless you add `confirm`, which deletes them. |
| `[AddJsonSpawn` / `[AddJSpawn` | Administrator | Target a location to create an empty spawn node there. It gets an id like `manual_spawn_1a2b3c4d`; configure it by double-clicking the invisible proxy or from the spawn manager page. |
| `[MigrateSpawns` | Administrator | **Destructive.** Rebuilds `Spawns/all_spawns.json` from the XML files in `Spawns/`. It undoes hand edits, including per-entry counts and added nodes. A live run keeps route, patrol, named route and arrival fields on matching nodes on the same map, and keeps route nodes that XML does not name; with a folder and a file it writes XML-only output to that scratch copy. |
| `[BuildWorld` | Administrator | The full setup pipeline: XML migration, JSON reload, then `[CreateWorld`. Destructive for the same reason as `[MigrateSpawns`; its live migration keeps route data the same way. |

## Spawn node tools

| Command | Access | What it does |
| --- | --- | --- |
| `[JAddMob <template>` | GameMaster | Spawns a creature at your feet by class name or encyclopedia definition id. |
| `[JAddItem <itemID>` | GameMaster | Spawns a raw item by graphic id, for example `[JAddItem 3822`. |
| `[JAddTier <spawnerId> <tier>` | GameMaster | Adds an empty tier to a progressive node, starting at 0 kills, and saves the database. |
| `[JDebug` | GameMaster | One-screen summary: definitions, active states, ownership entries, queued respawns. |
| `[JDebugNode <spawnerId>` | GameMaster | Prints one node's definition: map, location, radius, delays, progressive flag and every entry with its Min/Max/Tier. |
| `[JDebugState <spawnerId>` | GameMaster | Prints one node's live state: current tier, kills in tier, last activity and every entity it currently owns. |
| `[JDebugQueue` | GameMaster | Lists pending respawns with their node, entry and due time. |
| `[JDebugOwnership` | GameMaster | Lists every creature and item the engine currently counts as spawned, with its node. |

## Invasions

An invasion is a spawn node whose creatures march a route. The panel is
`[Invasion gump <id>`; the commands do the same things. Node ids are 2-64
characters of `a-z`, `0-9`, `-` and `_`, and the first character must be a letter or
a digit.

| Command | Access | What it does |
| --- | --- | --- |
| `[Invasion list` | GameMaster | Every invasion node with map, position, live count and route length. |
| `[Invasion show <id>` | GameMaster | One node's kind, map, position, radius, entry count, live count, patrol state and route points. |
| `[Invasion create <id>` | GameMaster | Creates an invasion node where you stand. |
| `[Invasion add <id> <template> [count]` | GameMaster | Adds a creature to the node's spawn list (default count 1). |
| `[Invasion point <id>` | GameMaster | Then target a location: appends it to the route. |
| `[Invasion undo <id>` | GameMaster | Removes the last route point. |
| `[Invasion march <id>` | GameMaster | Then target a location: **replaces** the whole route with that one waypoint, turns patrol off, and redirects every creature the node owns. |
| `[Invasion patrol <id>` | GameMaster | Toggles whether the force walks the route again after the last point. |
| `[Invasion start <id>` | GameMaster | Spawns the force and starts it marching. |
| `[Invasion stop <id>` | GameMaster | Despawns what the node owns. |
| `[Invasion gump <id>` | GameMaster | Opens the invasion panel. |

## Events

Event documents live in `Encyclopedia/events/`. The browser editor is the
authoring surface; these are the in-game controls.

| Command | Access | What it does |
| --- | --- | --- |
| `[Events list` | Seer | Lists every event document with its phase, duration and step count. |
| `[Events status <id>` | Seer | Shows one run: phase, steps fired, outcome, participants, per-player progress and turn-ins, objectives, next start and any validation issues. |
| `[Events start <id> [force]` | Seer | Starts the event now, ignoring its schedule. Refuses while the document has validation errors; `force` starts anyway. |
| `[Events stop <id>` | Seer | Stops a running event. |
| `[Events reload` | Seer | Re-reads the event documents from disk. |

## Wanda

Stored decoration scenes live in `Encyclopedia/decorations/<id>.json`. The
browser page at `/wanda` uploads, places and removes them; these are the in-game
controls. A scene is placed on the facet each item records, so no command takes
a map.

| Command | Access | What it does |
| --- | --- | --- |
| `[Wanda list` | Seer | Lists every stored scene with its placement state and window. |
| `[Wanda place <id>` | Seer | Places the scene in the world now and keeps it until removed. |
| `[Wanda place <id> <start> <end>` | Seer | Places the scene in a window of your local time, for example `2026-12-20T18:00 2026-12-27T23:59`. The items go in at the start and are removed when the window ends. |
| `[Wanda remove <id>` | Seer | Deletes the items the placement created and drops it. |

## Quests

Quest documents live in `Encyclopedia/quests/<id>.json`.

| Command | Access | What it does |
| --- | --- | --- |
| `[PrototypeQuest list` | GameMaster | Lists the quest documents and chains. |
| `[PrototypeQuest info <id>` | GameMaster | Prints one document: objectives, rewards, chain links. |
| `[PrototypeQuest chain <chainId> [player]` | GameMaster | Walks a chain and reports each step; defaults to you. |
| `[PrototypeQuest validate` | GameMaster | Checks every document for missing definitions, regions or classes. |
| `[PrototypeQuest reload` | GameMaster | Clears the definition cache so edited files are read again. |
| `[PrototypeQuest give <id> [player]` | GameMaster | Offers the quest to a player; defaults to you. |
| `[PrototypeQuest state [player]` | GameMaster | Prints a player's running quests and completed history. |
| `[PrototypeQuest clear <id> [player]` | GameMaster | Removes a quest from the player's restart history so it can be given again. |

## Prototypes (encyclopedia definitions)

| Command | Access | What it does |
| --- | --- | --- |
| `[PrototypeSpawn <definition id> [x y [z]] [facet]` | GameMaster | Spawns a creature or item from `Encyclopedia/creatures/<id>.json` or `Encyclopedia/items/<id>.json`. With no coordinates it targets like `[add`; with coordinates it spawns there directly. |
| `[PrototypeInfo <template>` | GameMaster | Reports whether a name resolves to a compiled class or an encyclopedia definition, which kind it is, and which opposition group the creature fights in. |
| `[VendorStock add <itemType> <price> [amount] [stack]` | GameMaster | Adds a line to what the vendor sells (`amount` defaults to 10), then target the vendor. |
| `[VendorStock sell <itemType\|*> <price>` | GameMaster | Adds a line to what the vendor buys (`*` means any item), then target the vendor. |
| `[VendorStock remove <n>` | GameMaster | Removes line `n` (its index in `[VendorStock list`) from the vendor you target. |
| `[VendorStock clear` | GameMaster | Empties the vendor's catalogue. |
| `[VendorStock reload [definitionId]` | GameMaster | Re-reads the catalogue from the definition file. |
| `[VendorStock list` | GameMaster | Prints the vendor's current buy and sell lines. |
| `[VendorStock why` | GameMaster | Then target the vendor: lists everything you carry with its type and whether one of the vendor's sell lines accepts it. |

## Tribes (opposition groupings)

| Command | Access | What it does |
| --- | --- | --- |
| `[TribeList` | GameMaster | Re-reads `Data/Tribes.json` and prints every group with who it fights. |
| `[TribeSet <group\|clear>` | GameMaster | Then target a creature: puts it in that group, or `clear` returns it to its compiled tribe. For testing a pairing before authoring it. |

## Doors, banners and attachments

| Command | Access | What it does |
| --- | --- | --- |
| `[PlaceDoor` | GameMaster | Opens the door placement tool; see [door-placer.md](door-placer.md). |
| `[ToggleRBanner` | Player | Turns the region banner on or off for the character you run it on. |
| `[GetAtt` | GameMaster | Lists the XML attachments on the item or creature you target. |
| `[AddAtt` | GameMaster | Then target an object: adds an XML attachment by type name. |
| `[AvailAtt` | GameMaster | Lists the attachment types you can add. |
| `[XmlGetAtt` | GameMaster | Attachment browser gump for the object you target. |

## Content generators

These build or remove fixed world content. Several are one-way in practice: run
the delete command first if you want to regenerate.

| Command | Access | What it does |
| --- | --- | --- |
| `[GenWrongRevamp` | Administrator | Builds the revamped Wrong dungeon. |
| `[GenBlackthorn` | Administrator | Builds Blackthorn's dungeon spawns. |
| `[GenerateNewShame` / `[DeleteShame` | Administrator | Builds / removes the revamped Shame. |
| `[SetupNewCovetous` / `[DeleteCovetous` | Administrator | Builds / removes the void Covetous spawns. |
| `[SetupDespise` / `[DeleteDespise` | GameMaster | Builds / removes the revamped Despise. |
| `[CheckSpawnersVersion3` | Administrator | Re-checks Despise's spawner versions. |
| `[GenKhaldun` / `[DeleteKhaldun` | Administrator | Builds / removes the Khaldun generation. |
| `[GenGauntlet` / `[DeleteGauntlet` | Administrator | Builds / removes the Doom gauntlet spawner. |
| `[GenLeverPuzzle` / `[LampPuzzleDelete` | Administrator | Builds / removes the Doom lever puzzle. |
| `[GenNavrey` | Developer | Builds Navrey's lair. |
| `[FixNavreyPillars` / `[NavreyStatus` | GameMaster | Repairs / reports Navrey's pillars. |
| `[GenToK` | Developer | Builds the Tomb of Kings generation. |
| `[ArisenGenerate` / `[ArisenDelete` | Owner | Builds / removes the Arisen invasion. |
| `[GenExodusQuest` / `[GenExodusNexus` | Administrator | Builds the Exodus encounter quest and nexus. |
| `[TomeAltarGump` | Administrator | Opens the Exodus tome altar setup. |
| `[ExodusArchZealotGump` | GameMaster | Opens the Arch Zealot control gump. |
| `[GenBlackGate` / `[DelBlackGate` | Administrator | Builds / removes The Black Gate quest content. |
| `[GenSutek` | Developer | Builds the Mad Scientist quest content. |
| `[AddController` / `[CompleteAllRooms` | Administrator / GameMaster | Adds the Shadowguard controller / marks every room complete. |
| `[NewTargetOfTheDay` | GameMaster | Rerolls the Eodon target of the day. |
| `[FishMongerStatus` | Player | Shows your standing with the Fish Mongers. |

## Factions

The classic faction war, as an alternative to Vice vs Virtue. See
[factions.md](factions.md) for the switch and the operator steps.

| Command | Access | What it does |
| --- | --- | --- |
| `[GenerateFactions` | Administrator | Places join stones, faction stones, monoliths, town stones and collection boxes on Felucca. Refuses while VvV is enabled. |
| `[DeleteFactions` | Administrator | Removes the faction system: generated objects, guards, vendors, war horses, traps, faction items, membership, towns, elections and Ethics state. Destructive, with no prompt. |
| `[FactionElection` | GameMaster | Then target a faction stone to open its election management panel. |
| `[FactionCommander` | Administrator | Then target a member to make that character the commander. |
| `[FactionKick` | GameMaster | Then target a player to remove them from their faction. They can join again. |
| `[FactionBan` | GameMaster | Then target a player to ban their account from factions and remove every character on the account. |
| `[FactionUnban` | GameMaster | Then target a player to lift the account's faction ban. |
| `[FactionItemReset` | Administrator | Resets the faction hue on world items and reports how many it reset. |
| `[FactionReset` | Administrator | Clears every sigil, removes every faction member, and resets towns and traps. |
| `[FactionTownReset` | Administrator | Clears every sigil and town ownership; member lists are left alone. |
| `[GrantTownSilver <amount>` | Administrator | Adds silver to the treasury of the town you are standing in. |

## Ultima Store

Catalogue layout, pricing and promo codes are covered in
[ultima-store.md](ultima-store.md).

| Command | Access | What it does |
| --- | --- | --- |
| `[Store` | Player | Opens the store. |
| `[StoreReload` | Administrator | Re-reads the store catalogue from its data file so an edit reaches players. |
| `[PromoReload` | Administrator | Re-reads the promo code state from disk, discarding unsaved in-memory changes. |
| `[PromoSave` | Administrator | Writes the in-memory promo code state to disk. |

## Character profiles

The web page at `/my-characters` shows a player their own characters as small
cards, with a detail view and paper doll when a card is clicked. A search box
finds listed player characters by character name, guild name or guild
abbreviation. See [my-characters.md](my-characters.md) for the page and what
it shows.

| Command | Access | What it does |
| --- | --- | --- |
| `[PrivateChar` | Player | Hides your character from the directory. Other signed-in players no longer see it; you still see it on your own page. |
| `[PublicChar` | Player | Puts your character back in the directory after `[PrivateChar`. |

## Backups

| Command | Access | What it does |
| --- | --- | --- |
| `[KeepBackup <reason>` | Administrator | Copies the world, `Encyclopedia/` and `Data/` into `Backups/Kept/kept-<reason>-<utc>/`. The rotation never deletes it. |
| `[RestoreSetup` | Administrator | Lists every folder a restore may name, and says whether one is already queued. |
| `[RestoreLater <folder>` | Administrator | Queues a restore of that folder for the next start. The world it replaces is kept first as `kept-before-restore-<utc>`. |

See [content-backups.md](content-backups.md).

## Diagnostics

| Command | Access | What it does |
| --- | --- | --- |
| `[CoreLoad <count>` | Administrator | Spawns up to 5,000 creatures around you, spread over 40 tiles, and keeps the list, to load the core for a measurement. |
| `[CoreLoadClear` | Administrator | Deletes the creatures `[CoreLoad` spawned and reports how many. |
| `[CrucibleVerbose [on\|off]` | GameMaster | Turns the frameworks' per-entity console chatter (respawns, loot rolls, definition builds) on or off. With no argument it toggles. Warnings always print. |
| `[ConfigAudit` | Administrator | Read-only report of config keys that are not acting: keys set to `@` (ignored, using the built-in default) and active keys no code has read since startup. |
| `[ContentRegistry list\|validate\|reload\|orphans` | Administrator | Prints what the registry found, or checks every definition's references. `reload` rebuilds the registry from disk, then validates. |
| `[ContentRegistry nodes\|dependants <id>\|dependencies <id>\|impact <id> [depth>` | Administrator | Lists the behaviour-graph nodes, or names what needs an id, what an id needs, and what breaks if it changes. |
| `[Kestrel` | GameMaster | Opens the shard's web UI at `http://localhost:5000/` in your browser. With HTTPS on, the browser then moves on to `https://localhost:5001/`. |

## Stock commands you will need

| Command | Access | What it does |
| --- | --- | --- |
| `[add <type or definition id>` | GameMaster | Adds an item or creature by class name, or by an encyclopedia definition id when no class has that name, then target a spot. A container target does not fill the container; see `[AddToPack`. |
| `[Tile <type or definition id>` / `[Outline <type or definition id>` | GameMaster | Then pick a box: `[Tile` puts one copy on every tile, `[Outline` only on the border. |
| `[TileRXYZ <x> <y> <w> <h> <z> <name>` / `[TileXYZ ...` / `[TileZ <z> <name>` / `[TileAvg <name>` | GameMaster | The same without the box picker. `RXYZ` counts from your position, `XYZ` is absolute, `Z` fixes the height, `Avg` uses the map's average height at each tile. `[Outline` has the same four forms. |
| `[AddToPack <type or definition id>` / `[AddToCont <type or definition id>` | GameMaster | Then target a container or a creature you can access: an item goes inside its backpack. This is the only command that fills a container; `[Add` at a container leaves the object on the ground. A creature always lands on the ground beside you. |
| `[props` | Counselor | Opens the property list on the object you target. |
| `[go [x y [z]]` / `[go <serial>` | Counselor | With no argument it opens a destination gump; with three arguments it teleports you to those coordinates on your current map; with one argument it treats it as an entity serial and goes there. |
| `[move` | GameMaster | Then target a location: moves you there. |
| `[where` | Counselor | Prints your position and map. |
| `[help` | Player | Lists the commands your access level allows. |
| `[save` | Administrator | Saves the world. |
| `[SetSaves <true\|false>` | Administrator | Turns automatic saving on or off for the running shard. It does not save; use `[save` for that. |
| `[Shutdown` | Administrator | Announces, saves, then stops the shard about ten seconds later. If the save fails, the shard stays up and prints a warning. To stop without a save, type `shutdown nosave` in the shard console; there is no in-game command for that. |
| `[Restart [true]` | Administrator | Announces, saves, then restarts the shard about ten seconds later; `true` rebuilds first (on Windows it runs the rebuild script, on Linux and macOS it runs `dotnet build NexusUO.sln` in place). If the save fails, the shard stays up and prints a warning. |
| `[createworld [nogump]` | Administrator | Generates the standard world content. `nogump` skips the confirmation gump, which is how `[BuildWorld` calls it. |
| `[decorate` | Administrator | Applies the decoration data. |
| `[xmlload <file>` | Administrator | Loads an XmlSpawner file, for example `[XmlLoad Spawns/Destard.xml`. The command's own name is `XmlLoad`; the file path is the argument. |
| `[xmlunload <file>` | Administrator | Unloads the spawners a file created. |
| `[xmlsave <file>` | Administrator | Saves every XmlSpawner on your current map to a file. |
| `[xmlfind` | GameMaster | Searches spawners, items and creatures by type, name and properties. |
| `[xmlset <property> <value>` | Administrator | Then target: sets a property by name on the object you target. |
| `[Unfirewall [address]` | Administrator | With no argument it lists the firewall entries. With an address, a range (`10.0.0.0/24`) or a pattern (`10.0.0.*`), it removes that entry so the address can connect again. |

## Housing

| Command | Access | What it does |
| --- | --- | --- |
| `[Condemn` | Administrator | Then target a house sign. The house is condemned (made private, friends and co-owners cleared) and collapsed at once, through the same path the decay tick uses. The contents are packed into barrels, the fence goes up and the plot raffle starts. **Destructive:** the house is gone. Use it on a test house. |
| `[IdocStage [time]` | Administrator | Then target a house sign. With no time the house moves one decay stage forward, and the use past In Danger of Collapsing collapses it. With a time such as `2h`, `45m` or `30s` the house goes to In Danger of Collapsing with that much time left and falls when it runs out. The command condemns the house and makes it decay even for an active owner. The countdown shows on mouse over. |
| `[IdocDraw` | Administrator | Then target the Plot Broker's Ledger. The raffle draws at the next clock tick, at most a minute later, so the draw and the claim can be tested without waiting out the 24 to 48 hours. It refuses a ledger with no ticket, because a draw with no tickets releases the plot at once. |

## Fun, effects and encounters

| Command | Access | What it does |
| --- | --- | --- |
| `[EchoOfMondain [arena\|start\|stop\|status]` | GameMaster | Places the Echo of Mondain statue, or runs and inspects a solo encounter. |
| `[FireCircle [radius] \| FireCircle stop` | Owner | Sends a closed ring of fire spreading out from you, one tile per step, up to the given radius (20 unless told otherwise). A segment that meets an impassable tile is put out; the rest carry on. |
| `[MovingFireWall <north\|south\|east\|west> [width] \| MovingFireWall stop` | Owner | Sends a wall of fire of the given width (20 unless told otherwise) walking in one direction. A segment that meets an impassable tile is put out; the rest carry on. |
| `[FlameText [word]` | GameMaster | Sends up pillars of flame three tiles north of you, spelling the word one letter at a time. With no word it spells NEXUSUO. Letters, digits, a space, a hyphen and a full stop, up to 12 characters. Nothing is damaged and nothing is spawned; the flames are an effect and go out on their own. |

## Cautions

- `[MigrateSpawns`, `[BuildWorld` and `[JsonSave` all overwrite
  `Spawns/all_spawns.json`. The first two replace it with the XML migration's
  output; the third replaces it with what the shard holds in memory. The first
  two keep route, patrol, named route and arrival fields on matching nodes on the
  same map, and keep route nodes that XML does not name; other hand edits are
  lost. A map change skips the old route and prints a console notice.
- `[JsonReload` is the only command that picks up a hand-edited database without
  overwriting a file that changed on disk.
- `[SpawnRespawnAll confirm` resets tier progression on every node, so a
  progressive dungeon under way starts again from tier 1.
- `[SpawnPurge confirm` deletes world entities. Read the dry-run list first.
- Generator commands add content; run their delete counterpart before generating
  again or the world ends up with two copies.

## Need the internals?

This list has no engineering page of its own. Each command is described in its system's page under
`../Engineering/`, and the copy served at `/commands` is built from this file by hand - see
`../Engineering/hello-world-webux.md`.
