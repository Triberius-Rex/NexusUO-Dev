# Factions

**Who this is for:** operators who want the old faction war instead of Vice vs
Virtue, and staff who run it.

## What the system is

Four factions - Council of Mages, Minax, Shadowlords and True Britannians -
fight over eight towns: Britain, Magincia, Minoc, Moonglow, Skara Brae, Trinsic,
Vesper and Yew. Members earn silver from kills, climb ranks, elect a commander
and carry a town's sigil from its monolith to their own stronghold. The faction
that holds a town's corrupted sigil controls that town.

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

The generator does **not** place guards, vendors or war horses. Those are hired
only in a town that your faction controls; see "Faction spawns" below.

## Removing Factions and switching to Vice vs Virtue

`[DeleteFactions` undoes the faction system. It is the opposite of
`[GenerateFactions`. It is destructive and has no confirmation step. It works
whether Factions is on or off, and it reports how many items and creatures it
deleted.

It removes:

- Every join stone, faction stone, town stone, monolith, sigil and collection
  box that `[GenerateFactions` placed.
- Every faction guard, town vendor and war horse in the world.
- Every placed faction trap and every trap deed.
- Every faction Silver, Stronghold Rune, Shrine Gem, Enchanted Bandage and
  Powder of Perseverance, in the world and in containers.
- Every faction member from their faction. Commanders, town officials and
  candidates are cleared.
- Every town's owner, silver and tax; every faction's silver; the election
  state.
- Every player's Ethics membership and collection-box reward points.

Faction properties are removed from carried equipment. The items stay with
their owner.

To change from Factions to Vice vs Virtue:

1. Run `[DeleteFactions` as an Administrator.
2. Set `Factions.Enabled=False` in `Config/Factions.cfg`.
3. Set `VvV.Enabled=True` in `Config/VvV.cfg`.
4. Restart the shard.

If you turn VvV on without running `[DeleteFactions` first, the shard runs the
same cleanup once, when VvV is turned on after being off. Running the command
first shows you the count before the restart.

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

### Leaving a faction

1. Open your faction's faction stone and press **LEAVE THIS FACTION**.
2. The leave panel asks you to continue or cancel. Press **CONTINUE** to start
   your departure.
3. The departure takes **3 days**. While it runs, the stone refuses you with
   "You cannot use the faction stone until you have finished quitting your
   current faction".
4. Say `*what is my faction term status*` in local chat to see the time left.
5. When the 3 days are over, you get "You have now quit your faction". If you
   are offline, this happens at your next login. If you stay online, it happens
   at the next faction check, which runs every 30 seconds.

`[FactionKick` removes a member at once and lets them join again. `[FactionBan`
bans the account and removes every character on that account from its faction.
`[FactionUnban` lifts the ban.

Death costs a faction member a share of every skill for a short time. That is
the old faction death penalty, not a bug.

## Silver, ranks and rewards

- Silver won from kills is split by the faction's tithe rate. The tithe goes to
  the faction treasury; the rest goes to the killer's backpack as silver. The
  default tithe is 50%.
- The Commander can change the tithe from 0% to 100% in 10% steps at the faction
  stone.
- The collection box in a stronghold accepts silver donations and pays for that
  faction's reward items. Reward points belong to one faction only. See "Buying
  faction equipment" below.
- Kill points set your rank. Rank 5 or higher lets you run for Commander during
  an election campaign. The Commander appoints a Sheriff and a Finance Minister
  for each controlled town at the town stone.
- From the faction stone, the Commander can transfer 10,000 silver at a time
  from the faction treasury to a town that the faction owns.
- A town earns daily income and pays daily upkeep for each hired guard and
  vendor. Set the town tax rate from the Finance Minister gump.
- The horse breeder in a controlled town sells the faction war horse for 500
  silver and 3,000 gold carried in your backpack.
- A vendetta timer stops a player farming the same victim: the death brings no
  honor for a while, and the player is told so.
- Killing a faction guard, an enemy faction pet or a faction-aligned creature on
  Felucca earns 30 silver for the killer. The tithe split applies, and the
  message names the amount that goes to your backpack.

## Buying faction equipment

No NPC sells faction equipment. Each stronghold has a collection box near its
faction stone, and the **Rewards** page of that box is the faction equipment
shop.

1. Join the faction.
2. Carry silver in your backpack and double-click the collection box.
3. On the Donations page, press the arrow next to **Silver** and type the
   amount to give. Each silver coin gives 1 reward point for your faction.
4. Press **Rewards**. Choose an item you have enough points and the required
   rank for, then confirm. The item goes to your backpack.

Only members of the box's own faction can use it. Reward points belong to that
faction only. Worn rewards show their minimum rank; a member of too low a rank
cannot select them.

The box sells consumables and artifacts: Stronghold Rune, Shrine Gem, Enchanted
Bandage, Powder of Perseverance, Supernova Potion, Greater Stamina Potion (50 to
300 points), and artifacts such as Crimson Cincture, Stormgrip, Heart of the Lion,
Vesper Order Shield, Inquisitor's Resolution, Spirit of the Totem, Tome of Lost
Knowledge and Ornament of the Magician (1,000 to 5,000 points). Gargoyle versions
are listed beside the human item at the same price and rank.

Faction members can also craft faction items with silver: craft in a town your
faction controls, near a blacksmith, bowyer, tailor or mage, while you carry
silver for the item.

## Faction spawns: guards, vendors and war horses

`[GenerateFactions` does not place any guards or vendors. They are hired in a
town that your faction owns.

1. **Capture a town.** Steal its sigil with the Stealing skill and carry it to
   your stronghold monolith. Wait for it to become corrupted, then carry the
   corrupted sigil back to the town monolith. The faction that places it there
   captures the town and receives a 10,000 silver capture bonus. For details,
   see "Capturing a town" below.
2. **Give the town money.** The Commander opens the faction stone, chooses
   **COMMANDER OPTIONS**, then **TRANSFER SILVER**, and selects the owned town.
   This moves 10,000 silver from the faction treasury to the town treasury.
3. **Appoint town officials.** The Commander uses the town stone in the
   controlled town and chooses **HIRE SHERIFF** or **HIRE FINANCE MINISTER**,
   then targets a faction member. The Commander cannot hold a town post, and a
   member can hold only one post. Use the town stone to fire an official.
4. **Hire vendors.** The Finance Minister stays inside the controlled town and
   is alive, then says `*i wish to access the city treasury*`. In the finance
   gump, open **BUY SHOPKEEPERS**, choose a vendor, and press the buy button.
   The vendor appears at the Finance Minister's feet.
5. **Hire guards.** The Sheriff stays inside the controlled town and is alive,
   then says `*i am sheriff*`. In the sheriff gump, choose a guard and press the
   hire button. The guard appears at the Sheriff's feet.
6. **Dismiss a hire.** The Finance Minister or Sheriff says `*you are fired*`
   and targets the vendor or guard. To resign a post, say
   `*i wish to resign as finance minister*` or `*i wish to resign as sheriff*`.

Vendors and their costs:

| Vendor | Hire cost | Daily upkeep |
| --- | --- | --- |
| Potion bottle vendor | 5,000 silver | 1,000 silver |
| Wood vendor | 3,000 silver | 500 silver |
| Iron ore vendor | 3,000 silver | 500 silver |
| Reagent vendor | 5,000 silver | 1,000 silver |
| Horse breeder | 5,000 silver | 1,000 silver |

Guards cost more by rank: Henchman 5,000 silver (1,000 daily), Mercenary 6,000
silver (2,000 daily), and the top two guards 7,000 and 8,000 silver (3,000 and
4,000 daily). The top two names depend on the faction: Knight and Paladin for
True Britannians, Sorceress and Elder Wizard for Council of Mages, Berserker and
Dragoon for Minax, Death Knight and Shadow Mage for Shadowlords.

Each town can keep a limited number of each vendor and guard type. If the town
treasury would fall below zero on a daily payment, the game deletes guards or
vendors at random until the cost fits. When a town changes hands, all of its
hired guards and vendors are removed and its Sheriff and Finance Minister posts
are cleared.

The horse breeder sells the faction war horse when spoken to or double-clicked.
The horse costs 500 silver and 3,000 gold from your backpack and needs a free
follower slot. Admin can add silver to the town you stand in with
`[GrantTownSilver <amount>`.

### Capturing a town

1. Carry the town's sigil. Stealing a sigil needs free hands and a Stealing
   skill of 80 or more; the skill check is hard at 80.
2. Put the sigil on your faction's stronghold monolith for that town. It stays
   there and begins to corrupt after its grace period.
3. When it is corrupted, pick it up again and use it on the town monolith.
4. If a stolen sigil is not on a monolith for one hour, it returns home. A sigil
   carried by a player who dies or logs out also returns home.

## Faction Commander elections

Each faction elects its own Commander. The election runs on a repeating cycle:

| State | Length | What happens |
| --- | --- | --- |
| Pending | 5 days | No campaign. The election gump shows the days until the campaign starts. |
| Campaign | 1 day | Members of rank 5 or higher can press **CAMPAIGN FOR LEADERSHIP** to run. Up to 10 candidates can run. |
| Election | 3 days | Members press **VOTE FOR LEADERSHIP** to open the vote and pick one candidate. Each member can vote once. |

A new faction starts in Pending with the full 5 days. At the end of the
Campaign, one candidate wins automatically; with no candidates, the faction
returns to Pending. At the end of the Election, the candidate with the most
votes becomes Commander. A member can open the election status at any time from
the faction stone by pressing **VOTE FOR LEADERSHIP**.

The Commander can speak `*message faction*` to send a faction broadcast, with a
cooldown between broadcasts. Members can speak `*i honor your leadership*` to
show support. Admin can use `[FactionCommander` on a member to set the Commander
directly, and `[FactionElection` on a faction stone to open the election
management panel. The panel shows the current state, the time until the next
state, and the candidate list with vote counts.

## Faction alignment and Ethics

Factions also turns on Ethics, the old two-sided loyalty system: True
Britannians and Council of Mages can join the Hero side, while Minax and
Shadowlords can join the Evil side. Joining and powers use spoken phrases near
an ankh; see [ethics.md](ethics.md) for the join phrases, the eight powers on
each side, and how Power moves on faction kills.

Several standard creatures are aligned to a faction on their own:

| Creature | Faction | Ethic side |
| --- | --- | --- |
| Arch Daemon, Daemon, Pit Fiend | Shadowlords | Evil |
| Ogre Lord | Minax | Evil |
| Silver Serpent | True Britannians | Hero |
| Wisp | Council of Mages | Hero |

On Felucca, these creatures treat members and creatures of other factions as
enemies and attack them on sight. Same-faction creatures are allies. For
example, an Ogre Lord (Minax) attacks and kills a Silver Serpent (True
Britannians). Killing one of these creatures as a rival faction member gives 30
silver. If you are an ethic member and the creature is of the opposing ethic
side, the kill also has a chance to give 1 Ethic Power and 1 History. The chance
falls as your current Power rises.

A content author can also align a creature to a faction with the **Set Faction
Alignment** node in the Prototype Lab. An aligned creature counts as a member of
that faction: rival faction members earn silver for killing it on Felucca, and
it treats rival members as enemies. A tamed or summoned creature uses its
master's faction first. The node is on
[prototyping-framework.md](prototyping-framework.md).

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
  earring slot instead, so they fit a gargoyle and leave the head free.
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
| `[DeleteFactions` | Administrator | Removes the faction system: generated objects, guards, vendors, war horses, traps, faction items, membership, towns, elections and Ethics state. Destructive, no prompt. |
| `[FactionElection` | GameMaster | Then target a faction stone to open its election management panel. |
| `[FactionCommander` | Administrator | Then target a member to make that character the Commander. |
| `[FactionKick` | GameMaster | Then target a player to remove them from their faction. They can join again. |
| `[FactionBan` | GameMaster | Then target a player to ban their account from factions and remove every character on the account. |
| `[FactionUnban` | GameMaster | Then target a player to lift the account's faction ban. |
| `[FactionItemReset` | Administrator | Resets the faction hue on world items and reports how many it reset. |
| `[FactionReset` | Administrator | Clears every sigil, removes every faction member, and resets towns and traps. |
| `[FactionTownReset` | Administrator | Clears every sigil and town ownership; member lists are left alone. |
| `[GrantTownSilver <amount>` | Administrator | Adds silver to the treasury of the town you stand in. |

## What does not work yet

- **There is no automatic town spawner.** `[GenerateFactions` places only stones,
  monoliths, collection boxes and sigils. Guards, vendors and war horses appear
  only when hired in a controlled town.
- **A full Commander election has not been played through yet.** The election
  panel, campaign state and management panel respond, and a new faction starts
  in Pending with 5 days. A complete candidate, vote and winner cycle still needs
  a test.
- **A save and reload of faction state has not been tested yet.** This includes
  members, ranks, towns, sigils and an election in progress.
- Switching VvV off does not clean up VvV objects. Silver, silver traders and
  VvV reward items stay in the world.
- A player who was in a faction, then played through a VvV period, does not get
  the old "factions were replaced" notice. That path is not wired in this tree.

## Need the internals?

The port, the adaptations to this core and the verification status are in
[../Engineering/factions.md](../Engineering/factions.md).
