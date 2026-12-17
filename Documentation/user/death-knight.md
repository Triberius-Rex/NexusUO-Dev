# The Death Knight (Lord Soth)

**Who this is for:** players who meet him, and staff who need to place or test him.

Lord Soth, the Knight of the Black Rose, is the champion of the **Horror of Krynn**
altar - a seasonal import from a player-made content pack, with his Black Rose plate
armour, his blade and an escort of mounted undead knights.

## Where he appears

Only as a champion. He does not roam and is not part of any wilderness spawn.

- An altar pinned to Horror of Krynn (`Type` set to Horror of Krynn, `RandomizeType`
  off) will raise him at the end of its stages.
- An altar with `AllowHorrorOfKrynn` turned on can roll his type when it restarts.
  That switch is off by default, which is why most altars never show him.
- Staff can place him directly: `[add LordSoth`, `[JAddMob LordSoth`, or a
  `[PrototypeSpawn` of any definition whose base is Lord Soth.

## In a fight

| | |
| --- | --- |
| Hits | 12,000 |
| Str / Dex / Int | 488-620 / 121-170 / 498-657 |
| Damage | 25-35, split physical and energy |
| Resists | 60-70 in every element, immune to lethal poison |
| Weapon skills | Swords, Tactics and Parry at 120; Anatomy at 100 |
| Magic | Magery and Eval Int at 120; Spirit Speak and Healing at 100; Magic Resist 150; Chivalry 120 |
| Fame / Karma | 25,000 / -25,000 |
| Mount | Always rides a Nightmare |
| Flagged | Always a murderer; auto-dispels summons |

He is immune to bards: you cannot provoke him, peace him or discord him, and he
cannot be tamed or controlled.

## His two set-piece attacks

| Attack | When | What happens |
| --- | --- | --- |
| Power Word Kill | Once he is below 250 hits, then no more than once every 15 minutes | Every **player** within one tile is told what he just said, then takes 50,000-60,000 damage. It is a real one-shot; staff are skipped |
| The undead army | While he is below 500 hits, each time he trades a melee blow | He calls 0-12 undead - a mix of mounted undead knights and wailing banshees - around himself. He only does it when no undead of his are already within ten tiles, so clearing his escort is what lets him call another |

## What he drops

- **Worn equipment**, which falls on his corpse: the six Black Rose plate pieces
  (arms, chest, gloves, helm, legs, shield), thigh boots and the UnHolysword. The
  Hellish Sight Lenses stay with him as visual gear and do **not** drop; the blade
  is ordinary loot now - it is not blessed, so it can be lost once taken.
- **A spare UnHolysword**, one corpse in twenty-five.
- **Gold**, 200-250 pieces, plus two ultra-rich and two filthy-rich loot packs and
  two medium scroll packs.
- **An artifact roll.** His unique is the Fang of Ractus; the shared list is the
  Embroidered Oak Leaf Cloak, Djinni's Ring, Detective Boots and Gauntlets of Anger;
  the decorative list is a swamp tile or a monster statuette (a slime).
- **The Lust skull**, on Felucca: one of the players who beat him is handed it, or it
  is left on the corpse when nobody has a right to it.

## His undead knights

The knights he summons, and the ones the altar spawns at its third rank, are the
same creature: 400-600 hits, bone armour over a hooded shroud, a kite shield and a
viking sword, mounted on a Nightmare, around 3,000 fame. They are immune to bards.
Their names come from a name list added with the pack, with a fallback so a missing
name never leaves a blank one.

## For staff

- To see him on demand, `[add LordSoth` somewhere open. He arrives mounted and
  armoured, and fights exactly as he does on the altar.
- To test the altar version, place a champion spawn (`[add ChampionSpawn`) and set
  its `Type` property to Horror of Krynn. Turn `RandomizeType` off, or it will
  reroll to another champion at the next restart.
- `AllowHorrorOfKrynn` only governs the random roll. Setting the type by hand works
  whether it is on or off.
- The two attacks are also available to the prototyping engine as **abilities**, so
  a custom definition can carry Power Word Kill or a summon pool without using
  Lord Soth himself. That is for builders, not players; see the engineering note.

## What is new here versus the original pack

Player-visible differences worth knowing, all of them fixes rather than redesigns:

- He now runs normal monster AI. The pack's version never handed control back to
  the base creature, which would have left him standing there.
- His colour comes from the Black Rose armour. The pack set a hue outside the
  client's range, which rendered wrongly.
- His damage split adds up to 100%, where the pack's percentages did not.
- The UnHolysword is no longer blessed, so a looted blade can be lost like any
  other sword.
- Undead knights always have a name.
- The Hellish Sight Lenses are visual gear for Soth on the earring slot: they stay
  on him instead of falling to his corpse. A pair held by a player behaves like the
  shard's glasses - repairable by tinkerers and dropped on death.

His hits and damage now match the other champions: 12,000 hits, which is what
Barracoon, Mephitis and Lord Oaks use, and 25-35 damage, which is Neira's and
Semidar's band. The pack gave him 12,000-15,000 hits and only 10-20 damage. The
Nightmare mount and the one-in-twenty-five spare blade are the pack's own and
were kept as authored.

His skills now sit at the top of the champion band, 100 to 150, where they used
to be flat 150 with Magic Resist 250 and Chivalry 500.

Power Word Kill is unchanged on purpose. Below 250 hits he can kill any player
within one tile with one word, for 50,000-60,000 damage, at most once every 15
minutes. That one shot is his design, not a leftover.

## Limits

- He has never been fought on this shard. The hits, attacks and loot are the code's
  values, not observations.
- The Lust skull is a trophy. The six-brazier skull platform is the Harrower ritual
  and has no slot for it, and there is no client label for it.
- The Hellish Sight Lenses occupy the earring slot, so they collide with real
  earrings. Soth's pair is visual only and is not loot.

Need the internals? `../Engineering/death-knight.md`.
