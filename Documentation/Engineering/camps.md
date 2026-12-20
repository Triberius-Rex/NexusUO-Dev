# Camps

## Purpose

A raidable camp is a small enemy site: a tent, a fire, a few guards and two
treasure chests, built around one tile when the camp is placed. A GM places one
with `[add`, and a spawn node can place one too. Players who find it take the
chests; the camp then removes itself, so the world does not fill with camps
nobody looted.

The gap this fills is candidate 2 of `upstream-review.md`: ServUO has raidable
camps and this tree had none. ServUO is GPL-2.0-only and this shard is
GPL-3.0-or-later, so nothing was copied: the behaviour was read and the code is
ours. See `licensing.md` and `upstream-review.md`.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Multis/Camps/BaseCamp.cs` | `BaseCamp : Item`, the shared item and mobile placement, the chest rule, the decay clock and the serialization |
| `Scripts/Multis/Camps/OrcCamp.cs` | `OrcCamp`, the orc camp and its contents |
| `Scripts/Multis/Camps/BrigandCamp.cs`, `RatCamp.cs`, `LizardmanCamp.cs`, `MageCamp.cs`, `HealerCamp.cs` | the other camps, one class each, with their own guards |
| `Documentation/user/camps.md` | the player and GM side of the same system |

There is no camp command. `[add <class name>` places a camp, and so does a spawn
node entry with the class name as its template.

## How it works

### The camp item

`BaseCamp` is a plain `Item` with `Visible = false` and `Movable = false`: the
camp draws nothing itself, and the tent, the fire and the chests are ordinary
statics and containers it places around its tile. It was a `BaseMulti` first,
and the client drew an `UNUSED` placeholder at the camp tile for multi `0x1F6D`:
that art is not on this client, and the multi packet drew anyway although the
camp was `Visible = false`. A plain item sends the ordinary item packet with the
invisible flag, which is what the shard's other hidden controllers rely on.

`BaseCamp.AddComponents` is called once, the first time the camp has a real map.
The hook is `OnMapChange`, not `OnLocationChange`: `Item.MoveToWorld` calls
`OnLocationChange` before it writes `m_Map` (`Server/Item.cs`), so a build from
there would find no map and place nothing. `Build` guards on `m_Built` and on
`Map == null`, so a camp that loads before its facet is ready is built on its
next move.

`AddItem(item, xOffset, yOffset, zOffset)` and `AddMobile(...)` place a child at
an offset from the camp, raising z one step at a time until
`Map.CanFit` or `Map.CanSpawnMobile` accepts the spot. Items are made
`Movable = false` and kept in a list, so a camp moved or deleted takes them with
it. A creature child gets the spot as `Home` with `RangeHome = 6`, so the guards
stay at the camp.

### The chests and the decay rule

`AddCampChests` places a `WoodenTreasureChest` with `Locked = false` at `+2, +2`
and a locked `MetalTreasureChest` at `-2, -2`. Both are `BaseTreasureChest`, so
they generate gold and follow the lock rules that already exist; no new loot
table was written for camps.

A `CampClock` timer runs every ten seconds over `BaseCamp.All` and calls
`CheckDecay`. While `TimeOfDecay` is empty, a camp whose two chests are both
empty starts the clock: `TimeOfDecay = DateTime.UtcNow + DecayDelay`, and
`DecayDelay` is 30 minutes. When the moment arrives the camp deletes itself, and
`OnAfterDelete` deletes the items and mobiles it placed.

`TimeOfDecay` is an absolute date and is saved with the camp as a delta time, so
a restart inside the 30 minutes continues the camp instead of starting a new
countdown. This is the same rule the IDOC fence barrels use.

Two GM properties change the rule: `RestrictDecay` stops the clock entirely, for
an event or a town camp, and `ForceDecay` sets the clock now, so a GM can watch
the cleanup without emptying both chests.

### The camp kinds

`BaseCamp` places the parts every camp shares. `AddTent()` puts the tent walls
`0x02EB` on the camp tile and `0x02EC` one tile east and one north, in
`CampHue` (`0x33`, the hue the shard's own orc camps use in
`Data/Decoration/Britannia/cove.cfg`). `AddCampfire()` puts the campfire `0x0DE3`
four tiles south with the cauldron `0x0974` on it, and `AddCampChests()` puts the
chest pair.

Each camp is one short file with the same shape: a `[Constructable]` public `()`
constructor, a public `(Serial)` constructor, `AddComponents` calling the three
helpers and placing three guards, and a `Serialize` and `Deserialize` pair that
the boot check wants.

| Camp | Class | Guards |
| --- | --- | --- |
| orc | `OrcCamp` | three `Orc` |
| brigand | `BrigandCamp` | three `Brigand` |
| rat | `RatCamp` | three `Ratman` |
| lizardman | `LizardmanCamp` | three `Lizardman` |
| mage | `MageCamp` | three `EvilMage` |
| healer | `HealerCamp` | three `Healer` |

A killed guard respawns in the same spot after 60 seconds while the camp stands
(`BaseCamp.CheckGuards`); the camp itself is one placement, not a spawner.

### Placement

There is one way to place a camp by hand and one way to place it with a node:

- `[add OrcCamp` targets a location and builds a camp there. The class name is
  the argument; any of the six works.
- A spawn node entry whose template is the class name goes through
  `JsonSpawnerEngine.CreateEntity`, which calls the public `()`
  constructor, then `SpawnItem`, which moves it to a free tile and attaches a
  `JsonSpawnerAttachment`. `Build()` runs from `OnMapChange` on that move, so a
  spawned camp is a full camp.

Two things make the spawner path work instead of half work:

- The clock starts in the `BaseCamp` constructor (`EnsureClock`), not only in
  `Deserialize`, because a camp made at runtime is never deserialized. Without
  that, a spawned camp would never run `CheckDecay`.
- `OnAfterDelete` removes the items and mobiles the camp placed, so a node that
  is turned off, purged or reloaded does not leave a tent behind.

A node keeps its population, so it replaces a camp that decays itself. Set
`RestrictDecay` to true in the entry's properties when the node should own the
camp and the camp should stay until the node takes it away.

## Decisions

- **A re-implementation, not a port.** ServUO's camp files are GPL-2.0-only and
  this tree is GPL-3.0-or-later. The files were read for behaviour only.
- **Invisible item, visible statics.** The camp is a plain `Item` with
  `Visible = false`, and the tent, the fire and the chests are statics it places.
  The layout is ours to tune and nothing depends on camp multi art. Rejected: a
  `BaseMulti`, the first shape, which the client drew as an `UNUSED` placeholder
  at the camp tile. Rejected too: draw the multi and place nothing, which needs
  art this client does not have.
- **No camp command.** A camp is an ordinary item with a public `[Constructable]`
  constructor, so `[add` places it, and the spawn engine already places items.
  A `[Camp <kind>` command was the first way to place a camp and was removed
  once the spawner and `[add` covered it. Rejected: keep the command as a second
  placement path that needs its own kind list and its own docs.
- **Properties through `[XmlFind`.** The camp is not drawn, so a GM cannot click
  it. `[XmlFind OrcCamp` lists the camps with a Props button, and
  `[props <serial>` works too, which keeps `ForceDecay` and `RestrictDecay`
  reachable. Rejected: keep a command only to print the serial.
- **One tent art for every camp.** Every camp places the same wall pair and the
  same fire, and differs in its guards. Rejected: art per camp, which needs ids
  that are on this client and a look at each one; the camps exist to test the
  system first.
- **The clock starts in the constructor.** A spawner and `[add` never
  deserialize, so `EnsureClock` is called from the constructor as well as from
  `Deserialize`. Rejected: starting it only on deserialize, which left a spawned
  camp that never decays.
- **`BaseTreasureChest` for the chests.** It already fills gold, locks, and
  refills on a timer. Rejected: plain containers with a camp loot table, which
  is a bigger feature than the first camp needs.
- **Decay follows the chests, not the clock since placement.** A camp must live
  while it still has loot, or a camp nobody found deletes itself in front of the
  first player who arrives. Rejected: a fixed lifetime from placement.
- **One shared ten-second clock.** The cost does not grow with the number of
  timers, and an empty list costs nothing. Rejected: one `Timer` per camp.
- **An absolute date, not a countdown.** A restart keeps the time that is left,
  the same decision as the IDOC fence. Rejected: a remaining `TimeSpan`, which a
  save would restart.
- **`ForceDecay` and `RestrictDecay` as GM properties.** They make the cleanup
  and a permanent camp observable and settable without a code change.
- **The serialization shape the boot check wants.** `Server/Main.cs`
  `VerifyType` looks for a public `(Serial)` constructor and for `Serialize` and
  `Deserialize` declared on the type itself. `BaseCamp`'s serialization
  constructor is therefore `public` and `OrcCamp` declares both methods, even
  though it has nothing to add. The first boot printed
  `Warning: Server.Multis.BaseCamp - No serialization constructor` and the same
  for `OrcCamp`; that is what the shape fixes.

## Verification

- **Built, 2026-12-13.** `dotnet build NexusUO.sln --no-incremental -v q`
  finished with 0 warnings and 0 errors after a `shutdown.request` stop.
- **Booted, 2026-12-13.** The shard started on that build and reached
  `Listening: 127.0.0.1:2593` with no exception in the log. The first boot of
  this build printed the two serialization warnings above; the second boot
  printed neither.
- **Seen in game, 2026-12-13.** The operator ran `[Camp orc` on open ground.
  The campfire, the cauldron, both chests and the three orcs drew correctly. The
  tent did not: the client drew its `UNUSED` placeholder tile for `0x10EE`, an id
  the shard's own decoration data calls "garbage", so the tent is now the
  `0x02EB`/`0x02EC` pair below. The gold in the chests, the 30-minute cleanup,
  `ForceDecay` and a restart inside the 30 minutes are still unverified.
- **Second look, 2026-12-13.** The new tent pair drew correctly, and the
  `UNUSED` placeholder was still there, under the tent. It was the hidden multi
  `0x1F6D`, whose art is not on this client. The camp is now a plain invisible
  item: players are not sent it at all, and staff are sent it with the invisible
  flag.
- **Seen the same day.** The operator reported that the camp looks correct after
  the multi was dropped.
- **Built again, 2026-12-13.** The other five camps and the spawner path were
  added, and the build was clean.
- **Seen in game, 2026-12-13, as reported by the operator.** `OrcCamp` and
  `RatCamp` were added to a spawn node and both work when the node places them.
  This is the report that made the `[Camp` command unnecessary; it is the
  spawner path, not the command path, that was seen.
- **`[Camp` removed, 2026-12-13.** The command file was deleted, the
  `CampName` property that only the command used was deleted with it, and the
  docs, the commands page and `upstream-review.md` now point at `[add` and spawn
  nodes. The build and boot are checked; `[add OrcCamp` itself has not been run
  in game yet.

- **Guard respawn, added 2026-12-19 and built (see the check below):**
  `BaseCamp` records each guard's type and offset in `m_GuardSpawns`, and
  `CheckGuards` puts a new guard in the same spot 60 seconds after one dies. A
  camp saved before this change rebuilds its slots from each guard's saved
  `Home` on load. Not seen in game.

## Known gaps and next step

- The camp has no art of its own, so it cannot be clicked. A GM reaches it with
  `[XmlFind OrcCamp` and the Props button, or with `[props <serial>`. A camp
  saved before 2026-12-13 was a multi; `BaseCamp.Deserialize` puts its item id
  back to `CampItemID` so that such a camp does not keep the multi id.
- `[add OrcCamp` uses the same constructor and the same `OnMapChange` build as a
  spawned camp, but only the spawned path has been seen in game.
- Guards now respawn: `BaseCamp.CheckGuards` replaces a dead guard after 60
  seconds while the camp stands (`GuardRespawnSeconds`); the slot data is in
  `BaseCamp` serialization version 1. Not yet seen in game.
- The unlocked wooden chest refills itself 10 to 60 minutes after it is first
  opened (`BaseTreasureChest.StartResetTimer`), which can hold off the decay
  clock. ServUO has the same behaviour.
- Camps do not stop house placement and do not block movement. A spawner does
  not place them by itself: a GM adds a node entry with the class name.
- Six camps exist. There is no prisoner camp, no banker camp, no elf or human
  brigand camp, and no per-camp tent art.
- Next step: empty both chests of one camp and watch the 30 minutes with
  `[XmlFind OrcCamp` and the Props button, restart the shard inside them, and
  run `[add OrcCamp` once to confirm the hand placement path.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
