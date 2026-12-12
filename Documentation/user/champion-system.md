# Champion spawns

**Who this is for:** players hunting power scrolls and champion titles, and staff who
need to inspect, tune or place an altar.

Champion spawns are the altar rituals: a pentagram, an idol and a ring of skulls,
four ranks of monsters, then the champion itself, then the rewards. They are not part
of the JSON spawn engine and are not managed from `Spawns/all_spawns.json`. An altar
is an object in the world, created and saved like any other item.

## The cycle

An altar does not need starting: the shard switches on every altar that has no
`GroupName` at load, and again on each rotation. It then runs continuously:

1. The altar restarts after a pause (ten minutes by default, and configurable per
   altar), lighting a random number of red skulls: none on one start in four, one
   on one in four, two on one in four, three on three starts in twenty, four on
   one start in ten.
2. Monsters of the current rank spawn around the altar inside its spawn area.
3. **Every creature of the current rank that dies counts**, whoever killed it.
4. White skulls light as the count climbs - one per fifth of the quota.
5. At **90%** of the quota the stage advances: the altar flashes, a red skull is
   lit and the kill count resets. Each rank brings stronger monsters and a tighter
   spawn area, and the quota per stage gets shorter.
6. When the altar already has all sixteen red skulls and the last quota is at ninety
   percent, the champion rises under the altar and the monsters stop.

A cycle that is ignored long enough expires: the white skulls go out and, if none
were lit, the altar drops back one red skull - never below the level it started at.

## Ranks and quotas

| Rank | Red skulls lit | Kills per stage (default) |
| --- | --- | --- |
| 1 | 0 - 4 | 256 |
| 2 | 5 - 9 | 128 |
| 3 | 10 - 12 | 64 |
| 4 | 13 - 16 | 32 |

The boundaries come from `Rank2RedSkulls`, `Rank3RedSkulls` and `Rank4RedSkulls`,
and the quotas from `Rank1MaxKills` to `Rank4MaxKills`, so a shard can retune the
pacing without code. The rank names shown in your title list come from the altar's
type, for example Abyss is `Foe`, `Assassin`, `Conqueror`.

## The altars

| Type | Champion | Rank names |
| --- | --- | --- |
| Abyss | Semidar | Foe, Assassin, Conqueror |
| Arachnid | Mephitis | Bane, Killer, Vanquisher |
| Cold Blood | Rikktor | Blight, Slayer, Destroyer |
| Forest Lord | Lord Oaks | Enemy, Curse, Slaughterer |
| Vermin Horde | Barracoon | Adversary, Subjugator, Eradicator |
| Unholy Terror | Neira | Scourge, Punisher, Nemesis |
| Sleeping Dragon | Serado | Rival, Challenger, Antagonist |
| Glade | Twaulo | Banisher, Enforcer, Eradicator |
| Corrupt | Ilhenir | Cleanser, Expunger, Depurator |
| Terror | Abyssal Infernal | Banisher, Enforcer, Eradicator |
| Infuse | Primeval Lich | Cleanser, Expunger, Depurator |
| Valley | Dragon Turtle | Explorer, Huntsman, Msafiri |
| Khaldun | Khal Ankur | Banisher, Enforcer, Eradicator |
| Horror of Krynn | Lord Soth | Bane, Challenger, Slayer |

## What you get

- **Power scrolls.** Six per champion, shuffled and handed out among the players
  who damaged it, so a group shares them rather than the killer taking all six.
  **Felucca-rules facets only** - the champion gives no scrolls elsewhere.
- **Mastery primers.** Six per champion, handed out the same way, and under the
  same Felucca-rules condition.
- **Scrolls of Transcendence.** A 0.1% chance per monster kill on Felucca, where
  half of those are Transcendence and the rest are +5 power scrolls. Kills on
  Ilshenar, Tokuno and Malas have a straight 0.15% Transcendence chance.
- **Valour and titles.** Every kill awards Valor, and each rank counts towards the
  champion title for that altar's type - see your titles list.
- **The skull.** On Felucca one of the players who fought the champion is handed
  its skull, a trophy item you can place on a skull platform. With no player
  holding a right to the corpse, the skull is left on the body instead.
- **Gold and treasure.** The champion dies into a gold shower and its own loot.

## For staff

- With GameMaster access, `[ChampionInfo` lists every altar with a **Go** button to
  move to it and an **Info** button for a read-only summary: kills and max kills,
  level, rank, active and auto restart.
- `Active` is the on/off switch. An altar you add at run time arrives **inactive**
  and waits for the next rotation or a tick on `Active`. Set it false to stand a
  cycle down; the altar keeps its type and settings.
- `[props` opens the same settings in game, property by property.
- `[add ChampionSpawn` places a new altar. It builds its own platform, altar and
  idol under itself, so place it in open ground with room for the spawn area.
- Turning `Champions.Enabled` off removes every champion spawn on the next start,
  not just the active ones. Do not switch it off for a quick test.

## Settings

All keys live in `Config/Champions.cfg`.

| Key | Default | What it does |
| --- | --- | --- |
| `Enabled` | true | Master switch for the whole system |
| `RotateDelay` | 1 day | How often Felucca altars reroll their type |
| `Rank1MaxKills` - `Rank4MaxKills` | 256 / 128 / 64 / 32 | Kill quota per rank |
| `Rank2RedSkulls` - `Rank4RedSkulls` | 5 / 10 / 13 | Stage at which each rank begins |
| `GoldPiles`, `GoldMin`, `GoldMax` | 50, 4000, 5500 | The champion's gold shower |
| `HarrowerGoldPiles`, `HarrowerGoldMin`, `HarrowerGoldMax` | 75, 5000, 10000 | The Harrower's, which is larger |
| `PowerScrolls` | 6 | Power scrolls per champion |
| `StatScrolls` | 16 | Stat scrolls for the Harrower |
| `ScrollChance` | 0.1 | Percent chance of a scroll per Felucca kill |
| `TranscendenceChance` | 50 | Percent of those that are Transcendence |

## Limits

- The altar cycle has not been verified in game from a cold start on this shard.
- The Lust skull (Horror of Krynn) is a trophy only. The six-brazier skull platform
  is the Harrower ritual and has no seventh slot for it.
- Altar monsters are not tameable, with a whitelist of exceptions: strong mongbats,
  imps, scorpions, giant spiders, snakes, lava lizards, drakes, dragons, ki-rins,
  unicorns, giant rats, slimes, dire wolves, hell hounds, deathwatch beetles,
  lesser hiryu and hiryu can still be herded out of a champion region. Greater
  mongbats are not on the list.

Need the internals? `../Engineering/champion-system.md`.
