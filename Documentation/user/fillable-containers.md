# Fillable containers

Some chests, crates, boxes, barrels and bookcases fill themselves with goods.
A player opens one, takes what is inside, and the container fills again later.
These are called fillable containers. You can tell one from a plain chest by
looking at it with `[props`: it has a `ContentType`, a `MaxSpawnCount` and a
`NextRespawnTime`, and a plain chest has none of those.

## What changed

A fillable container used to take its goods from the nearest shopkeeper within
60 tiles of it: a mage's chest held potions and scrolls, a provisioner's held
food, a smith's held armour. That works in a town. A dungeon has no
shopkeepers, so a fillable chest in a dungeon stayed empty for ever, and
`[CheckFillables` could not repair it.

Now, when no shopkeeper is within 60 tiles and the container is inside a
dungeon, the container rolls one of the trades in the table below at random and
fills with that trade's goods. It locks itself, it is usually trapped, and it
refills after a player empties it. The trade is rolled once and stays with that
chest.

Besides its trade goods, a dungeon chest holds a loot pack. The loot lies loose
in the chest, not in a bag, so you pick up one item at a time. First pick the
lock, then disarm the trap, then take what you want while the dungeon attacks
you. Each restock takes the old loot away and puts fresh loot in, so the loot is
rolled again every time. A chest restocks two or three times and then stays full
until someone empties it; empty it, and the timer starts again.

| Loot pack | Chance | Gold |
| --- | --- | --- |
| Rich | 1 in 2 | 275 to 650 |
| Average | about 1 in 4 | 125 to 245 |
| Meager | about 1 in 8 | 50 to 98 |
| Poor | 1 in 15 | 25 to 49 |
| Filthy Rich | 1 in 30 | 706 to 1300 |

Every pack also carries its own chance of a magic item and of an instrument:
Rich gives up to five magic items, Filthy Rich up to six, and Poor one at about
1 in 84. Loot left in a chest is cleared when the chest restocks; take what you
want before you empty the trade goods, or it is lost.

## What you do

Nothing, if the container is already a fillable one in a dungeon. It fills on
the next shard start. To fill the ones already standing in the world without a
restart, run either:

- `[CheckFillables` (Administrator), or
- the world menu's **Fillable Containers** entry, which runs the same command.

The command prints `Fixed N fillable containers, while M failed.` `M` counts the
containers that are not in a dungeon and had no shopkeeper near them; they are
left empty on purpose.

## Setting the goods by hand

Select a fillable container and run `[props`. Set `ContentType` to one of these
names:

| Trade | Level | What it holds |
| --- | --- | --- |
| `Alchemist` | 1 | Potions, mortar and pestle |
| `Armorer` | 2 | Shields, helms, gorgets |
| `Blacksmith` | 2 | Smith tools, ingots, dull copper |
| `FighterGuild` | 3 | Armour, weapons, shields, arrows |
| `Healer` | 1 | Bandages, cure and heal potions |
| `Mage` | 2 | Scrolls, reagents, robes |
| `Provisioner` | 1 | Food, drink, torches |
| `ThiefGuild` | 1 | Lockpicks, daggers, disguise kits |

A higher level means a harder lock, a harder trap and better goods. Level 1
chests have a weak lock and are trapped 4 times in 5. Level 2 and 3 chests are
always trapped, and level 3 wants about 60 skill points to pick the lock.

Changing `ContentType` empties the container and fills it again at once. In a
decoration file the same is written as `FillableWoodenChest 0x0E43
(ContentType=Mage)`.

### Converting the dungeon chests

`[ConvertFillableChests` (Administrator) turns the plain, empty chests, crates
and barrels that decoration places in dungeons into fillable containers. Each
one keeps its place and colour and gets a random trade and a loot pack. The
command leaves alone a chest that a player can pick up, a chest that holds
something, a chest outside a dungeon, and the bookcases. It prints
`Converted N dungeon chests to fillable chests, skipped M.`

## Limits

- Only fillable containers fill. The chests that decoration places in Covetous,
  Despise, Destard, Hythloth, Shame, Deceit and Wrong are plain chests until you
  run `[ConvertFillableChests`; the decoration files are not changed, so
  `[Decorate` adds plain chests again.
- Outside a dungeon, a fillable container still needs a shopkeeper within 60
  tiles or a `ContentType` set by hand.
- Re-running `[Decorate` over a world that already has these containers adds a
  second copy on each spot instead of replacing the first.

Need the internals? See `../Engineering/fillable-containers.md`.
