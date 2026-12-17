# Door placer

**Who this is for:** builders who need a door or gate in a precise spot, with the
right swing.

## What it solves

Placing a door the old way meant knowing the class name and hand-typing a facing
value: `[Add IronGate WestCW`. Two problems with that. The class name is not what
the client shows you, and the facing names (`WestCW`, `EastCCW`, `SouthSW`) are
the difference between a door that swings one way and the door that looks the
other way - a wrong choice is only visible once the door is in the world.

`[PlaceDoor` turns that into three clicks: pick the door, pick its facing, target
the ground.

## Starting it

Type `[PlaceDoor`. It needs GameMaster access. On the internal map, or with no
map at all, it refuses with "You cannot place doors from here."

## The type list

The first gump is titled **Door and gate placer** and lists every door and gate
the server can build, in two columns, sorted by name with the words spaced out:
`Iron Gate Short`, `Secret Stone Door 1`, `Wooden Door`, and so on. Portcullises
are in the list too.

Two hints sit under the title:

- "Pick a type, then a facing, then the ground."
- "Right-click the cursor to cancel. [PlaceDoor reopens this."

House doors whose construction needs an item id and two sound ids, and the
craftable stone door, are not listed - a gump cannot supply those parameters. Use
`[Add` for those.

## The facing page

Picking a type opens a second gump titled with that door's name. It says:

- "Facing of the closed door:"
- "The door opens toward the side it names."

Ordinary doors offer the eight stock facings (`NorthCW`, `WestCW`, `SouthCW` and
the rest). Sliding doors offer four sliding values instead, because the stock
names select the wrong frames for them. The portcullises skip this page entirely
- they have no facing - and go straight to the cursor.

**Back to the type list** returns without closing anything, so a wrong pick costs
one click.

## Placing a door

1. `[PlaceDoor`.
2. Click the type you want.
3. Click the facing.
4. Target the ground where the door should stand.
5. Read the confirmation: `Placed Iron Gate Short (WestCW) at (1234, 567, 0).`

After a successful placement the facing page comes back for the same type. That
is deliberate: a corridor of identical doors is one type click and one facing
click per door, with no trip back to the list.

If you target an item instead of the ground, the door is placed on top of it; if
you target a creature, it is placed at the creature's feet. Right-click the
cursor to cancel, and close the gump when you are done.

## When it refuses

- **"Could not build ..."** - the type threw while being constructed. Nothing was
  placed.
- **"... did not build a door."** - the type produced something that was not a
  door. Nothing was placed.
- **"The map refused ... at (x, y, z)."** - the door could not be moved to that
  point, usually a bad height or a blocked tile. Nothing is left behind.

Every placement is written to the command log with the door's serial, so an
audit of who placed what is possible afterwards.

## Removing or changing a door

This tool only places. To undo:

- `[remove` and target the door.
- To re-face a door, remove it and place it again - the facing is set at
  placement and is not a property you can edit.
- For a double door or a chain of doors, place each leaf and then use the stock
  `[Link` or `[ChainLink` on them. There is no "place a double door" step here.
- Locks and keys are properties: target the door with `[props` after placing it.

## Limits worth knowing

- **The list is current, not cached across restarts.** It is rebuilt each time
  you open `[PlaceDoor`, so a door added to the scripts shows up the next time
  you open the gump. A gump you left open keeps the list it was drawn with.
- **One door per target.** To fill a run of tiles, place them one at a time or
  use `[Tile`.
- **House and craftable doors are absent.** `MetalHouseDoor` and
  `DarkWoodHouseDoor` are listed; the generic house door and the craftable stone
  door are not, for the constructor reason above.
- **The wrong-barred-metal door is listed** even though it is a dungeon fixture.
  Placing it outside Wrong is harmless, but its lock behaviour will look odd.

Need the internals? See `../Engineering/door-placer.md` for how the type list is
filtered, why sliding doors get their own facings, and what was rejected.
