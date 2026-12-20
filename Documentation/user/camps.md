# Raidable camps

A camp is a small site: a tent, a fire, three guards and two treasure chests. A GM places one with the standard `[add` command, or a spawn node places one. Players who find it take the chests, and the camp packs itself away 30 minutes after both chests are empty.

## Add a camp

1. Type `[add OrcCamp` and target the tile the camp should stand on. Pick open ground: the camp does not clear anything under it.
2. The camp builds itself at once.

There is no camp command. A camp is an ordinary item, so `[add` places it, and a spawn node places it too. The class name picks the kind:

| Class | Guards |
| --- | --- |
| `OrcCamp` | three orcs |
| `BrigandCamp` | three brigands |
| `RatCamp` | three ratmen |
| `LizardmanCamp` | three lizardmen |
| `MageCamp` | three evil mages |
| `HealerCamp` | three healers |

## What appears

- a tent on the camp tile, two tiles across: an orc tent wall in its brown hue,
- a campfire with a cauldron on it, four tiles south,
- three guards of the camp's kind,
- a wooden chest two tiles south-east that opens by hand and holds gold,
- a metal chest two tiles north-west that needs a lockpick and holds more gold.

The camp itself has no art, so you cannot click it. To reach its properties, type
`[XmlFind OrcCamp` and use the Props button on the camp you want, or type
`[props <serial>` with its serial.

A killed guard comes back in the same spot about a minute later while the camp still stands. The camp keeps three guards: it does not spawn more than that, and it goes away on its decay clock as before.

## Let the camp clean itself up

- Empty both chests. Thirty minutes later the camp removes itself and
  everything it placed.
- The wooden chest refills itself 10 to 60 minutes after it is first opened, so
  a camp can stay longer than 30 minutes if you leave it alone.
- A GM can start the clock at once: open the camp's properties as above and set
  `ForceDecay` to true. The `TimeOfDecay` line then shows the moment it goes.
- A GM can keep a camp forever: set `RestrictDecay` to true. Nothing sets it by
  itself today.

## Put a camp in a spawner

Add an entry to the spawn node and use the class name as the template:
`OrcCamp`, `BrigandCamp`, `RatCamp`, `LizardmanCamp`, `MageCamp` or
`HealerCamp`.

- The camp builds itself when it lands, exactly as `[add` builds it.
- A node keeps its population, so it puts a new camp back after one decays. Set
  `RestrictDecay` to true in the entry's properties when the node should own the
  camp and the camp should stay until the node takes it away.
- Turning the node off, or `[SpawnPurge`, takes the tent, the fire, the chests
  and the guards away with it.

## Limits

- Six camps are built: orc, brigand, rat, lizardman, mage and healer. There is
  no prisoner camp and no banker camp.
- No spawner places camps by itself: a GM adds the class name to a node by hand.
- Every camp uses the same tent and fire. The kind shows in its guards, not in
  its art.
- The camp does not stop house placement and does not block movement.
- The art comes from the orc camps in the shard's own decoration data. The tent
  was replaced once already, because the client drew an `UNUSED` placeholder for
  the first piece; if a piece looks wrong, that is the first thing to check.

Need the internals? `../Engineering/camps.md`.
