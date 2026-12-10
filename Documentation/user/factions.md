# Factions

**Who this is for:** operators who want the old faction war instead of Vice vs
Virtue, and staff who run it.

## What the system is

Four factions - Council of Mages, Minax, Shadowlords and True Britannians -
fight over eight towns: Britain, Magincia, Minoc, Moonglow, Skara Brae, Trinsic,
Vesper and Yew. Members earn silver from kills, climb ranks, elect a commander
and carry a town's sigil from its monolith to their own stronghold. The faction
that holds a town's sigil controls that town.

## The one switch

Factions and Vice vs Virtue cannot run at the same time. Both own the same kill
rules, so the shard keeps one.

`Config/Factions.cfg`:

```
Enabled=True
NewCoMLocation=True
```

- `Enabled` defaults to the opposite of `VvV.Enabled`. If you turn VvV off, you
  get Factions on without editing this file.
- While `VvV.Enabled=True`, `Enabled` in this file is **ignored**. The console
  says so at startup: `Factions: Factions.Enabled=True is ignored because
  VvV.Enabled=True. Only one of the two systems can run.`
- Set `Enabled=False` to run neither system.
- The value is read at startup. Change it, then restart the shard.

At startup the console prints one line: `Factions: enabled.` or
`Factions: disabled.` Read it before you look for stones that are not there.

## Placing the faction objects

Turning the switch on does not place anything. The strongholds have no join
stone, no faction stone and no monolith until you run the generator.

1. Set `VvV.Enabled=False` in `Config/VvV.cfg`, leave `Factions.Enabled=True`, and
   restart.
2. Log in as an Administrator and run `[GenerateFactions`.
3. The message is `Factions generated!`. If you see "You must enable factions
   first by disabling VvV before you can generate.", the switch is not on - read
   the startup line again.

The command places, on Felucca, per faction: a join stone, a faction stone, one
stronghold monolith per town, and a silver collection box. Per town: a town
monolith with its sigil and a town stone. It checks for an existing object first,
so running it twice does not make duplicates.

`[DeleteFactions` removes every stone, monolith, sigil, stronghold rune, shrine
gem, enchanted bandage and powder of perseverance the system made. It is
destructive and has no confirmation step.

## Joining and leaving

A player joins at a faction's join stone in its stronghold. Joining is refused,
in the player's own words, when:

- the character is young,
- the character is still serving the delay after quitting another faction,
- another character on the same account already declared for a faction,
- the account is banned from the system,
- the character leads a guild that has active wars,
- the character leads a guild that is in an alliance with non-factioned guilds,
- the faction is at its member limit.

A guild leader who joins takes the whole guild with him. A player who is in a
guild but not its leader cannot join.

Leaving is done from the faction stone. The delay after quitting is three days,
and while it runs the stone refuses the character with "You cannot use the
faction stone until you have finished quitting your current faction".

Death costs a faction member a share of every skill for a short time. That is
the old faction death penalty, not a bug.

## Silver, ranks and rewards

- Silver won from kills goes to the faction's treasury, not to the player.
  The collection box in a stronghold takes donations straight into the town
  treasury instead.
- Kill points set your rank; the top of the list hold commander, sheriff and
  finance offices.
- From the faction stone, a faction can spend its treasury on a town, 10,000
  silver at a time.
- The horse breeder at a stronghold sells the faction war horse for 500 silver
  and 3,000 gold.
- A vendetta timer stops a player farming the same victim: the death brings no
  honor for a while, and the player is told so.
- Reward points belong to one faction. Silver given to a faction's box buys that
  faction's rewards only.

## Rewards for gargoyles

A gargoyle cannot wear a human artifact. The graphic decides, not the stats, so a
matching chest piece does nothing for a gargoyle.

The collection box in each stronghold now lists a gargoyle version beside the
human version. Both cost the same reward points, need the same rank, and come
with the same hue, label and faction marking. A reward taken this way is bound to
the character that took it and cannot be traded.

| Reward, human and gargoyle | Points | Rank |
| --- | --- | --- |
| Fey Leggings | 1,000 | 1 |
| Rune Beetle Carapace | 1,000 | 1 |
| Stormgrip | 1,000 | 1 |
| Heart of the Lion | 2,000 | 4 |
| Crimson Cincture | 2,000 | 4 |
| Wizard's Crystal Glasses | 3,000 | 7 |
| Inquisitor's Resolution | 5,000 | 10 |
| Folded Steel Glasses | 4,000 | 9 |
| Vesper Order Shield | 4,000 | 9 |
| Mace and Shield Glasses | 5,000 | 10 |

What to expect on a gargoyle:

- **Legs.** The gargoyle Fey Leggings sit on the legs like any gargish leg armor.
- **Chest.** The gargoyle Heart of the Lion and Rune Beetle Carapace are gargish
  plate chests.
- **Gloves slot.** A gargoyle wears a kilt where a human wears gloves, so the
  gargoyle Stormgrip and Inquisitor's Resolution are kilts. Put them on the same
  way you put on a kilt; they will not go on the feet or hands.
- **Head area.** A gargoyle has no helm. The three pairs of glasses sit on the
  earrings slot instead, so they fit a gargoyle and leave the head free.
- **Shield.** The gargoyle Vesper Order Shield is a gargish shield.

The ring, bracelet, talisman and spellbook rewards are open to every race, so
those already worked and have no gargoyle version.

Still human and elf only:

- **Kasa of the Rajin, Hunter's Headdress, Spirit of the Totem.** All three are
  helms, and this shard has no gargoyle helm. A gargoyle sees them in the box but
  cannot wear them.
- **Morph Earrings.** A gargoyle cannot wear the human earring graphic, and the
  item only lifts the elf-only rule on other gear, so a gargoyle version would do
  nothing. Vice vs Virtue ships a gargoyle earring for the same reward.

## Commands

| Command | Access | What it does |
| --- | --- | --- |
| `[GenerateFactions` | Administrator | Places every faction object listed above. Refuses when the switch is off. |
| `[DeleteFactions` | Administrator | Deletes every object the generator made. Destructive, no prompt. |
| `[FactionElection` | GameMaster | Then target a faction stone to open its election properties. |
| `[FactionCommander` | Administrator | Then target a member to make that character the commander. |
| `[FactionItemReset` | Administrator | Resets the faction hue on world items and reports how many it reset. |
| `[FactionReset` | Administrator | Clears every sigil, then puts towns back to no owner and no treasury. |
| `[FactionTownReset` | Administrator | Clears every sigil and town ownership; member lists are left alone. |
| `[GrantTownSilver <amount>` | Administrator | Adds silver to the treasury of the town you stand in. |

## What does not work yet

- There is no Ethics power transfer. Kill power, the number the Ethics system
  moved between killers and victims, is gone; silver and kill points still move.
- Only faction guards and controlled pets count as faction creatures. A plain
  monster is never faction aligned, so the "silver for vanquishing the vile
  creature" message only comes from guards and pets.
- Switching VvV off does not clean up VvV objects. Silver, silver traders and
  VvV reward items stay in the world.
- A player who was in a faction, then played through a VvV period, does not get
  the old "factions were replaced" notice. That path is not wired in this tree.

## Need the internals?

The port, the adaptations to this core and the verification status are in
[../Engineering/factions.md](../Engineering/factions.md).
