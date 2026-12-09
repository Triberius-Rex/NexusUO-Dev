# Fire walls and circles

There are two staff fire effects. A **moving wall** is a row of flame twenty
tiles wide that walks across the world by itself. A **fire circle** is a closed
ring of the same flame that spreads out from the character in every direction at
once. Both have no gap in them, both go out piece by piece where they meet
something solid, and both burn what they pass over.

## The moving wall

A moving wall of fire is a row of flame twenty tiles wide that walks across the
world by itself. It is a staff effect for events: a chase, a sweep across a
battlefield, or a fire that closes off part of a room. It looks like the wall of
flame in the Echo of Mondain fight, but it has **no gap** in it, and it can be
used anywhere.

## Create one

Stand where the middle of the wall should appear and type:

- `[MovingFireWall north` - the row walks north (up the map).
- `[MovingFireWall south`, `[MovingFireWall east` or `[MovingFireWall west`.

The direction is the way the wall travels, not the way it is drawn. A north wall
is drawn as an east-to-west row across your square, then walks north. Ten tiles
of the row are to your left and ten to your right.

To change the width, add the number of tiles:

- `[MovingFireWall east 30` - a row thirty tiles wide walking east.

The width must be between 1 and 100. Without a number it is 20.

The wall moves one tile every 0.3 seconds, about three tiles a second. It keeps
moving until every part of it is gone.

## The circle of fire

Stand where the middle of the circle should be and type:

- `[FireCircle` - a ring of fire spreads out from you to 20 tiles away.
- `[FireCircle 35` - the same, stopping at 35 tiles. The limit is 1 to 60.

The first ring appears around your feet at once, and the ring grows one tile
every 0.3 seconds, so it crosses 20 tiles in about six seconds. Every ring is a
closed circle with no gaps in it.

A part of the ring that cannot move into the next square is put out, and that
part stays out for the rest of the wave: the circle gets a hole exactly where
the rock is and does not close up again behind it. The rest of the ring keeps
spreading.

The fire is a ring, not a filled disc. The middle is clear, so a player can be
caught by the passing line and then be standing in clear ground behind it.

## When part of a wall hits something

Each tile of the row moves on its own. When a tile cannot enter the square in
front of it - solid rock, a cliff, a house wall, a door, the map edge - that one
tile goes out with a hiss and a puff of smoke. The other tiles carry on. A row
that meets a boulder folds around it as two shorter walls of fire.

Players and creatures do not put fire out. They burn instead.

## What it burns

Anything alive that is standing on a fire tile takes 30 to 42 fire damage, at
most once a second. That includes players, monsters and pets, and a very strong
fire resistance lowers it. Standing in the wall for three seconds is enough to
kill an ordinary character.

The fire has no attacker, so if something dies in it the kill is not yours: no
karma change, no murder count and no loot rights.

The one character the fire spares is the person who typed the command, because
the row is drawn across them.

## Stop one

- `[MovingFireWall stop` - puts out every wall of fire that is running and tells
  you how many it stopped.
- `[FireCircle stop` - puts out every circle of fire that is running and tells
  you how many it stopped.

A wall also stops by itself: when every tile has gone out, when it has run for
about ten minutes, or when the shard restarts. A circle stops when it reaches its
limit, when every direction is blocked, or on `[FireCircle stop`. Nothing is
saved, so no fire is left standing after a restart.

You get a short message when a wall runs its course or is used up, if you are
still around.

## Limits

- The damage is always 30 to 42 fire damage. There is no argument to change it.
- A circle is a ring only; its middle never fills with fire. The largest circle
  is 60 tiles across from the centre.
- The wall does not blind anyone and gives no warning message; the only sign is
  the flame, the sound and the health bar.
- Only Owner level can run the command.
- A wall does not climb a cliff. It does follow gentle slopes and stairs.
- Fires made by this command are not saved. A restart puts them all out.

Need the internals? See `../Engineering/moving-fire-wall.md`.
