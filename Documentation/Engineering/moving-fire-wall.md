# Fire walls and circles

## Purpose and the problem it solves

Event staff need a fire wall that crosses a scene on its own, for a chase, a
sweep across a battlefield, or a wall that closes off part of a room. The Echo
of Mondain already walks a wall of flame across its arena, but that wall is
built inside the encounter: it spans a fixed 31-tile arena, always leaves a
three-tile gap, and only exists during a fight.

This is the general tool. An Owner types a direction, a row of fire twenty tiles
wide appears across the character, and the row walks that way one tile at a time.
The row has no gap. When one tile of the row meets something it cannot enter,
that tile alone is put out and the rest keep going, so the wall breaks up on
rock instead of stopping dead or burning through a cliff.

The row burns. A mobile standing on a fire tile takes 30 to 42 fire damage at
most once a second, the same numbers the Echo's wall uses; the character who
typed the command is left alone, because the row is drawn across them.

The second command, `[FireCircle`, is the same wave in every direction: a
closed ring of the same fire grows outward from the character's square, one
ring per step, until the radius is reached. It has no gaps either. A piece of
the ring that meets something it cannot enter is put out for the rest of that
wave, so the circle shows a gap exactly where the rock is and closes nowhere
else.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Commands/MovingFireWall.cs` | `MovingFireWallCommands` (`[MovingFireWall`), `MovingFireWall` (the row, its timer and its checks), `MovingFireWallTile` (one tile of fire, used by both commands), `StaffFireTiles` (the shared step and height rules), `StaffFireDamage` (the shared burn) |
| `Scripts/Commands/ExpandingFireCircle.cs` | `FireCircleCommands` (`[FireCircle`), `ExpandingFireCircle` (the ring, its radius, the degrees that are out) |

Nothing else is touched. The Echo's own fire wall (`MondainFireWallTile`,
`MondainEncounter.SpawnWall`) is separate and unchanged: the Echo wall is part
of the fight's timing, this is a staff toy.

**Repository status:** both files are git-ignored (`.gitignore`, "Personal
systems"), together with the `Scripts/Services/EchoOfMondain/` folder they
borrow their look and damage from. They are a personal tool, not part of the
shared shard, so a fresh clone does not contain them and this page describes
what runs on the author's machine only.

## How it works

### The command

`MovingFireWallCommands.Initialize` registers one command:

```
[MovingFireWall <north|south|east|west> [width]
[MovingFireWall stop
```

Access is `AccessLevel.Owner`. The direction is where the wall travels, not
where it is drawn: `north` means the row walks towards smaller Y. `width`
defaults to 20 and is refused outside 1 to 100. `stop` puts out every running
wall and reports how many it stopped.

The command builds the row from the character's own square: a north or south
wall runs along X, an east or west wall runs along Y, and the row is centred on
the character (`-width / 2` to `width - half - 1`, so 20 tiles covers 10 either
side). `Effects.PlaySound` plays `0x20C`, the same sound the Echo uses when a
wall arrives.

`FireCircleCommands.Initialize` registers the second command:

```
[FireCircle [radius]
[FireCircle stop
```

Also `AccessLevel.Owner`. `radius` defaults to 20 (`DefaultRadius`) and is
refused outside 1 to 60 (`MaxRadius`). `stop` puts out every running circle.
The ring is centred on the character's square and starts at radius 1, so the
fire is already around them on the tick the command is typed.

### The row

`MovingFireWall` holds the map, the travel direction, the owner, the list of
tiles and a 300 ms timer (`StepMilliseconds` → `Timer.DelayCall`), so the row
moves one tile per tick, about three tiles a second, exactly like the Echo's
wall.

Each tick, `Step` walks the tiles from the last to the first:

- a tile that is already gone is dropped from the list,
- `NextPoint` gives the square one step ahead,
- `StaffFireTiles.CanEnter` decides whether the tile may go there,
- the tile either `MoveToWorld`s to that square or is put out.

`StaffFireTiles.CanEnter` refuses in three cases:

1. the square is outside the map,
2. `Map.GetAverageZ` at that square is more than `MaxZJump` (16) away from the
   tile's own Z, which is a cliff face or a roof rather than a floor,
3. `Map.CanFit(x, y, z, 1, false, false)` is false: solid land, a static wall or
   an impassable item. Mobiles are not checked, so a player standing in the fire
   does not put it out.

`Extinguish` plays `0x5C9`, sends a puff of smoke (`0x3709`) and deletes the
tile. The rest of the row is untouched by that.

After the tiles have moved, `Step` calls `StaffFireDamage.Burn`, which is the
damage pass: see "What it burns".

The row ends in three ways: every tile has been put out, `MaxSteps` (2000 ticks,
about ten minutes) is reached, or `stop` is used. The first two send the owner a
message; `Stop` deletes any tile still standing, stops the timer and removes the
wall from the static `m_Active` list.

### The circle

`ExpandingFireCircle` holds the centre, the radius limit, the current radius,
its tiles and the same 300 ms timer. `DrawRing` draws the whole ring for the
current radius with the midpoint circle algorithm, eight symmetric points at a
time, deduplicated through a `HashSet<(int X, int Y)>`; the low resolution of a
small ring would otherwise draw some tiles twice. Redrawing rather than moving
tiles is deliberate: a ring of radius *r* has roughly 8*r* tiles and the next
ring does not map onto it one to one.

`Place` treats one degree of the circle as one segment. `DegreeOf` turns the
ring point into an angle (`Math.Atan2`), rounds it to a whole degree and indexes
`m_Out`, a `bool[360]`. A degree whose square fails `StaffFireTiles.CanEnter` is
set to out and never drawn again for that wave, which is what stops the circle
closing behind a wall of rock on the next radius. A segment that is out costs
nothing after that: `Place` returns before the map is asked again.

The circle ends when the next radius would pass `m_Limit`, or when a whole ring
fails to draw (every degree is out, or the map is gone). Both send the owner a
message. `Stop` deletes the current ring, stops the timer, clears the burn table
and removes the circle from `m_Active`.

### What it burns

`StaffFireDamage.Burn` runs on every tick, after the row or ring has moved. For
each tile it asks `Map.GetMobilesInRange(tile.Location, 0)`, so only a mobile on
that exact square is considered, and passes each one to `TryBurn`. Both
commands use it, each with its own `m_NextBurn` table and prune time.

`TryBurn` skips a mobile that is dead, gone, or the character who made the wall.
Every other mobile is burned at most once a second, guarded by
`m_NextBurn`, one entry per mobile, so two tiles of the same row touching one
body cannot double the damage. The hit is
`mob.FixedParticles(0x3709, ...)` and `mob.PlaySound(0x208)`, then
`AOS.Damage(mob, Utility.RandomMinMax(30, 42), 0, 100, 0, 0, 0)` - all fire, no
attacker. `AOS.Damage` applies the mobile's own fire resistance, so the numbers
above are the amount before resistance.

No attacker is named on purpose: kills by the wall are not credited to the
staff member, so no karma, no murder count and no loot rights move to them.

`m_NextBurn` is pruned once a minute: an entry whose mobile is gone or whose
time has passed is dropped, so a long run cannot grow the table for ever. `Stop`
clears it.

### Height

`StaffFireTiles.FloorZ` places a fresh tile on the floor at its own square,
using `Map.GetAverageZ`. When that floor is on a different height band than the
character (a roof over the street, a pit under a bridge) the tile keeps the
character's Z instead, so a wave placed in a house does not jump to the roof.

### Persistence

`MovingFireWallTile` is a `Static` on art `0x398C` with `LightType.Circle150`,
the Echo's art and light, and the name "fire". `Deserialize` deletes itself on
a delay, so a save taken mid-run cannot leave fire in the world after a restart.
Both waves are memory only and have no save data.

## Decisions

- **A separate tile class, not `MondainFireWallTile`.** The Echo's tile is the
  encounter's: the encounter owns its list, its art choices and its lifetime.
  A staff wall that reuses it would tie two systems together for one graphic,
  and a change to the Echo's fire would change the staff tool. The art, light
  and delete-on-load rule are copied instead.
- **Direction of travel, not facing.** `north` is the way the wall goes, which
  is what the person typing is thinking about ("send it north"). Facing would
  read the same word as the row's own axis and make every command mean the
  other thing.
- **One tile per tick at 300 ms.** The Echo's wall is tuned at this speed and it
  reads well: fast enough to matter, slow enough to run away from. Rejected: a
  per-command speed argument (nothing asked for it, and two numbers to explain
  instead of one).
- **Put out the segment, keep the rest.** This is the request, and it is what
  makes the tool useful in a dungeon or a town: the row folds around a corner
  of rock as a series of shorter walls instead of ending in one line.
- **Mobiles do not block.** A wall that a player can stop by standing still is
  not a hazard; the fire passes over them. Only terrain and items count.
- **A hard step cap.** On open ground the row would otherwise walk to the map
  edge, and on water it could walk for a long time. `MaxSteps` ends the timer
  and says so, instead of leaving a timer running for the life of the shard.
- **A ring, not a filled disc.** The wave is the line of fire that passes over
  a place, so a player is burned for the moment they are on it and the ground
  behind is clear to run through. A filled disc of radius 20 is about 1,250
  items, twenty times a ring, redrawn eight times a second at larger radii, and
  it would kill anyone in a wide area with no way to move. Rejected for now: a
  filled circle (a `[FireCircle fill` argument would be a small change if the
  pool is what is wanted).
- **One degree of the circle is one segment.** The ring is drawn in whole tiles,
  so the natural unit for "this part is out" is an angle bucket, and 360 buckets
  are finer than the tile spacing of any ring that fits on the map. A per-tile
  record would need a radius as part of the key and would let the fire appear
  again at the next radius through the same rock.
- **Redraw the ring each tick.** A ring tile has no stable partner on the next
  ring: radius 6 has 36 tiles around it, radius 7 has 40. Moving tiles would
  leave gaps at every radius; redrawing keeps the circle closed. The cost is
  one delete and one create per ring tile per tick, which at radius 60 is about
  450 items every 300 ms.
- **A radius cap.** The wall can run until it meets terrain, but a circle never
  meets anything on open ground and would grow until the map edge. `MaxRadius`
  (60) and the `[FireCircle [radius]` argument end it where the staff member
  asked, and the wave says so when it stops.
- **The damage pass lives in the row, not in the tile.** A tile is a `Static`
  with no timer of its own; a timer per tile would be twenty timers per wall and
  twenty chances to hit the same body on one tick. One pass over the row, with a
  per-mobile cooldown, gives one hit a second whatever the row's shape. This is
  the same split the Echo uses (`MondainEncounter.ApplyWallDamage`), except that
  the Echo tests its one challenger and this tests every mobile.
- **30 to 42 fire damage, once a second.** The Echo's numbers, so the wall that
  looks the same hurts the same. Rejected: a per-command damage argument (a
  fourth thing to explain when the point of the tool is the movement), and no
  damage at all (the first run showed the wall passing through creatures
  harmlessly, which reads as a bug).
- **The caster is immune.** The row is drawn across the character who typed the
  command, so without the rule staff burn themselves before the wall has moved a
  tile. Rejected: everyone burns (the caster cannot place a wall on their own
  square) and staff-only immunity (a GM would be the one walking through it).
- **No attacker on the damage.** `AOS.Damage` with no source means the fire is
  the killer: no karma loss, no murder count, no loot rights for the staff
  member who made the wall, and no `Killers` entry on a creature it kills.

## Verification status

- **Built:** `dotnet build NexusUO.sln --no-incremental`, 2026-12-09, 0 errors,
  written to a temporary `OutputPath` because `NexusUO.exe` was running and
  holds the root binaries locked. The root build has not been run, so the copy
  the shard loads is still the old one.
- **Seen at run time, by the owner:** a wall was created and moved. That run is
  also the report that the wall did no damage, which is what the damage pass
  above answers. The rest of that run - the extinguishing, the messages, the
  sounds, the smoke, `MaxSteps` and `stop` - has not been reported either way.
- **Not run since the damage pass:** no mobile has been seen burning. The one
  second cooldown, the caster's immunity, the prune and the fire-resistance
  result are all unverified. The height rules (`StaffFireTiles.FloorZ`,
  `MaxZJump`) and the `CanFit` test on slopes, stairs and water have not been
  seen either.
- **The circle has not been run at all.** No ring was drawn, no degree was seen
  going out, and the ring shape at small radii (1 to 3 tiles, where whole tiles
  cannot follow a true circle) has not been looked at.
- **Unverified artwork:** `0x398C` and the light are the Echo's proven fire tile,
  but these tiles have not been looked at next to it.

## Known gaps and the next step

- The damage is fixed at 30 to 42. There is no argument to change it, and no
  message to the victim beyond the particle and the sound.
- Fire only: a cold or poison variant would need the same code with other
  percentages.
- The row does not follow the ground up a cliff; it is put out instead. A wall
  that walks up stairs of 16 Z or less is fine, a wall of two-storey height is
  not.
- Water counts as a floor when `CanFit` allows it, so a wall can cross a river
  where the river bed is shallow enough. Its Z is the river bed, not the water
  surface.
- A running wall is not listed anywhere except through `stop`'s count. A
  `[MovingFireWall status` would show what is out there.
- One wave per command. A second command makes a second wall or circle; they do
  not merge.
- The circle is a ring. The middle is never filled, and there is no argument for
  a filled disc yet.
- Neither wave follows the ground up a cliff, and neither reports its position,
  so a ring that runs away from the caster is only found by looking.
