# Door placer

## Purpose and the problem it solves

Placing a door meant knowing its class name, remembering that every door
constructor takes a `DoorFacing`, and getting the right value by hand —
`[Add IronGate WestCW`. The class name is not the thing a builder sees in the
client, and the facing names (`WestCW`, `EastCCW`, `SouthSW`) carry the
distinction between a door that swings one way and the door that looks the
other way, so a wrong choice is only visible after the door is in the world.

`[PlaceDoor` replaces that with three clicks: pick the door or gate from a
gump, pick its facing from the facings that type actually accepts, then target
the ground.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Custom/DoorPlacer.cs` | `DoorPlacer` (type discovery, facings, placement, `[PlaceDoor`), `DoorTypeGump`, `DoorFacingGump`, `DoorPlacementTarget` |

Nothing else is touched: the doors themselves are unchanged, and no core file
learns about the tool.

## How it works

### The type list

`DoorPlacer.BuildTypes()` runs when the static field initialises, again in
`Initialize()`, and at the start of every `[PlaceDoor`, and walks
`typeof(BaseDoor).Assembly.GetTypes()`:

- skip abstracts and anything that is not a `BaseDoor`,
- keep a type only when it has a constructable `(DoorFacing)` constructor **or**
  a constructable parameterless one,
- `Add.IsConstructable(ctor, AccessLevel.GameMaster)` is the test for both,
- sort by name.

That is every door and gate in `Scripts/` today — `Doors.cs` (iron, wood and
metal doors and gates), `SecretDoors.cs`, `SlidingDoors.cs`, both portcullises
(parameterless), `HouseDoors.cs` and `WrongBarredMetalDoor` — and it is also any
door added later, with no edit here.

`DoorPlacer.NeedsFacing(type)` decides whether a type goes through the facing
page; a parameterless door such as `PortcullisNS` skips straight from the list
to the target cursor.

The filter is also why `GenericHouseDoor` (needs a base item id and two sound
ids) and `CraftableStoneHouseDoor` (needs a `DoorType`) are absent: a gump
cannot invent those parameters, so they are left out rather than offered and
failed.

### Facings

`DoorPlacer.FacingsFor(type)` returns the eight stock facings for every type
except the sliding doors, which get the four sliding values. The sliding
constructors index their art from `(int)facing` starting at `0x2A05`, so the
stock values are the wrong frame range for them; the category is recognised by
the type name containing `Sliding`, which is the only signal the class exposes.

`DoorPlacer.SplitName` turns `IronGateShort` into `Iron Gate Short` and
`SecretStoneDoor1` into `Secret Stone Door 1`, because the gump is listing
world objects, not classes.

### Pages

`DoorTypeGump` is one page, two columns, so the whole set fits without paging.
`DoorFacingGump` holds the chosen type and lists its facings; a `Back` button
returns to the type list without closing the gump.

Choosing a facing sets `from.Target = new DoorPlacementTarget(type, facing)`.
On a successful target, `DoorPlacementTarget.OnTarget` places the door and then
re-sends `DoorFacingGump` for the same type and facings, so a corridor of
identical doors is one facing click per door.

`DoorPlacementTarget` copies the `[Add`/`[Tile` rule for the placement point: a
ground target uses the point the client picked (already the surface Z), while
targeting an item uses `item.GetWorldTop()` and targeting a mobile uses its
location.

### Placement

`DoorPlacer.Place` builds with `Activator.CreateInstance(type, facing)`, calls
`door.MoveToWorld(point, map)`, refuses to continue if the door came back
deleted or on another map, writes a `CommandLogging` line with the serial, and
tells the builder what was placed.

Access is `AccessLevel.GameMaster` through `CommandSystem.Register`, so the
command and the gump are both staff-only.

## Decisions and rejected alternatives

- **Reflection, not a hand-kept table.** A list of 25 type names in this file
  would go stale the first time someone adds a door, which is exactly the drift
  the Crucible frameworks were built to stop. The constructor signature is the
  definition of "a door a tool can place", so it is the filter.
- **Two extra constructor kinds are excluded, not guessed.** House doors want a
  base item id and sound pair; the craftable stone door wants a `DoorType`.
  A gump page for those parameters is a different tool, and adding one here
  would make the default path worse for every other door.
- **Facings are per type, not one global list.** Offering the sliding values on
  a stone door (or the standard eight on a sliding door) produces wrong art,
  which is the failure this tool exists to prevent.
- **The facing page comes back after each placement.** Building a corridor is
  the common case; returning to the type list every time would be one extra
  click per door for no benefit.
- **No preview art.** A gump image would need the door's closed ID and a
  per-facing lookup that duplicates what the constructor already encodes, and
  the result is visible the moment it is placed.

## Verification

- `dotnet build NexusUO.sln` → **0 errors** on both passes (after the first
  filter and after the portcullis fix), with no warning from
  `Scripts/Custom/DoorPlacer.cs`; built to
  `%LOCALAPPDATA%\Temp\nexusuo-doors-build2` because the running shard locks
  the repository output directory. **Build only.**
- **Used in the client** (operator report): `[PlaceDoor` opens, the type list
  renders in both columns, and doors are placed as expected. The first render
  showed the names in hue `0`, which is black on the dark background; that was
  changed to `1153` (the plain-white hue `CommunicationCrystal`, `Justice` and
  `BodyGuard` use) and the columns became readable. The list and hint lines are
  the parts confirmed by eye.
- **Rebuild on command, built only (2026-12-10):** `dotnet build NexusUO.sln`
  → 0 warnings, 0 errors. Not run: no door has been compiled while the shard
  was up, so the "appears without a restart" path has not been seen; the gump
  copy has not been exercised by a refresh either.
- Not individually recorded: whether a stone door on `West CW` swings the way
  its label says, whether a sliding door shows the sliding frame range, and
  whether `Portcullis NS` skips the facing page and returns to the type list
  after a placement. Those paths exist but the operator's report did not cover
  them one by one.

## Known gaps and the next step

- ~~The list is built once per process.~~ **Closed 2026-12-10:**
  `DoorPlacer.BuildTypes()` now runs in `Initialize` and again at the start of
  every `[PlaceDoor`, so a door compiled after startup appears the next time the
  command opens. `DoorTypeGump` keeps the list it rendered and answers replies
  against that copy, so a refresh in the middle of an open gump cannot make a
  click land on a different door. The refresh is a whole `GetTypes()` walk per
  command: a few milliseconds, and only when a builder asks for the list.
- **One door per target.** `[Tile` still exists for a run of doors in a box;
  this tool places at a point.
- **No link, lock or key.** `[Link` and `[ChainLink` already handle double and
  chain doors, and `Locked`/`KeyValue` are command properties; wiring a
  "place a double door" step would be the next useful addition.
- **House and craftable doors are absent.** `MetalHouseDoor` and
  `DarkWoodHouseDoor` are listed, but `GenericHouseDoor` (base item id and two
  sound ids) and `CraftableStoneHouseDoor` (`DoorType`) are not, because their
  constructors need parameters a gump cannot supply.
- **Wrong-barred-metal door is listed as a door.** It is a `BaseDoor` with a
  `(DoorFacing)` constructor, so it passes the filter; its lockpick and
  magery-unlock behaviour is dungeon-specific but harmless to place.
