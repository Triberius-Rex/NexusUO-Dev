# Ethics

**Who this is for:** players in the faction war, and staff who run it.

## What the system is

Ethics is the old faction loyalty system. Members of the two good factions -
True Britannians and Council of Mages - can join the **Hero** side. Members of
Minax and Shadowlords can join the **Evil** side. Each side has eight spoken
powers and a shared pool of Power, the number that pays for them.

Ethics has no separate switch. It runs only while Factions runs. If Factions is
off, or Vice vs Virtue is on, Ethics is off too. See
[factions.md](factions.md) for the one switch.

## Joining

Stand within two tiles of an ankh and say the join phrase in local chat:

| Side | Say | Who can join | Name suffix |
| --- | --- | --- | --- |
| Hero | `I will defend the virtues` | a non-murderer in True Britannians or Council of Mages | `(Hero)` |
| Evil | `I am evil incarnate` | a member of Minax or Shadowlords | `(Evil)` |

A new member starts with 5 Power and 5 History. Your name shows the suffix
while the side is active. Joining gives no text message.

There is no leave phrase. If you leave your faction, or you are a Hero who
becomes a murderer, the side stops working the next time the shard checks your
membership.

## Power and phrases

Type a power's exact phrase in local chat. You must be alive and have enough
Power. The cost is taken only when the power works.

### Hero

| Power | Cost | Phrase | What it does |
| --- | --- | --- | --- |
| Holy Sense | 0 | `Drewrok Erstok` | Counts living Evil members in range and points to the strongest |
| Holy Item | 5 | `Vidda K'balc` | Marks a worn, unnamed spellbook, clothing, armor or weapon as Hero; it turns the Hero hue |
| Summon Familiar | 5 | `Trubechs Vingir` | Summons a silver wolf for one hour; takes one follower slot |
| Holy Blade | 10 | `Erstok Reyam` | No effect yet - an inherited placeholder, and it costs nothing |
| Bless | 15 | `Erstok Ontawl` | Target the ground: you and allies within 6 tiles of you get +10 to all stats for 30 minutes |
| Holy Shield | 20 | `Erstok K'blac` | A one-hour shield; normal creatures that do not see you as an enemy leave you alone (faction guards use their own rules) |
| Holy Steed | 30 | `Trubechs Yeliab` | Summons a silver steed for one hour; takes one follower slot; only a Hero can ride it |
| Holy Word | 100 | `Erstok Oostrac` | No effect yet - an inherited placeholder, and it costs nothing |

### Evil

| Power | Cost | Phrase | What it does |
| --- | --- | --- | --- |
| Unholy Sense | 0 | `Drewrok Velgo` | Counts living Hero members in range and points to the strongest |
| Unholy Item | 5 | `Vidda K'balc` | Marks a worn, unnamed spellbook, clothing, armor or weapon as Evil; it turns the Evil hue |
| Summon Familiar | 5 | `Trubechs Vingir` | Summons a dark wolf for one hour; takes one follower slot |
| Vile Blade | 10 | `Velgo Reyam` | No effect yet - an inherited placeholder, and it costs nothing |
| Blight | 15 | `Velgo Ontawl` | Target the ground: enemies within 6 tiles of you get -10 to all stats for 30 minutes |
| Unholy Shield | 20 | `Velgo K'blac` | A one-hour shield; normal creatures that do not see you as an enemy leave you alone (faction guards use their own rules) |
| Unholy Steed | 30 | `Trubechs Yeliab` | Summons a dark steed for one hour; takes one follower slot; only an Evil member can ride it |
| Unholy Word | 100 | `Velgo Oostrac` | No effect yet - an inherited placeholder, and it costs nothing |

Bless and Blight use a ground target, but the effect checks creatures within 6
tiles of you rather than around the target point. A character can hold only one
benefit from Bless and one curse from Blight at a time.

### Marked items

Holy Item and Unholy Item only work on an item you are wearing. The item must
be a spellbook, clothing, armor or weapon with no custom name, and it must not
already carry an ethic mark. The mark changes the item's hue and binds it to
that side.

If an item's hue is changed so it no longer matches the mark, the mark clears.
If you wear an item marked for the other side, it goes back to your backpack on
the next equipment check (login, race change, stat change or leaving a
faction). Marked items cannot be imbued a second time; the refusal keeps the
old spelling "That has already beem imbued."

### Shields

A shield lasts up to one hour. While it is up, normal creatures that have no
ethic side of their own, or share your side, do not treat you as an enemy. A
creature of the other ethic side still treats you as an enemy. Faction guards
override the enemy test and do not use the shield. The shield ends early if you
attack a creature that does not treat you as an enemy.

## Gaining and losing Power

- **Killing an enemy player in the faction war.** A valid cross-faction player
  kill in Factions moves Power when both players are ethic members and the
  victim has Power above 0. The killer gains `max(1, victim Power / 5)`, capped
  so the killer never passes 100 Power. The victim loses half that amount,
  rounded up. The killer's History goes up by the amount gained. The victim's
  recent-victim timer blocks both silver and Power from a repeat kill.
- **History.** History goes up when you gain Power. It does not go down when
  you lose Power.
- **Creature kills.** On Felucca, killing a faction-aligned creature gives 30
  silver. At the default 50% tithe, 15 silver goes to your backpack and 15 to
  your faction treasury, and the message names the 15 you receive. If you are an
  ethic member and the creature is of the opposing ethic side, the kill has a
  chance to give 1 Ethic Power and 1 History. The chance is your missing Power
  as a percentage: 100% at Power 0, 1% at Power 99, and 0% at Power 100.

## Faction-aligned creatures

Several standard creatures are aligned to a faction and an ethic side on their
own:

| Creature | Faction | Ethic side |
| --- | --- | --- |
| Arch Daemon, Daemon, Pit Fiend | Shadowlords | Evil |
| Ogre Lord | Minax | Evil |
| Silver Serpent | True Britannians | Hero |
| Wisp | Council of Mages | Hero |

On Felucca, a faction member who kills a faction guard, an enemy faction pet or
an aligned creature of another faction earns 30 silver: at the default 50%
tithe, 15 goes to the killer's backpack and 15 to the faction treasury, and the
killer sees "Thou hast earned ... silver for vanquishing the vile creature."
with the amount received. An aligned creature treats rival faction members and
rival faction creatures as enemies and attacks them, and same-faction members
as allies. A tamed or summoned creature follows its master's faction first,
before its own alignment.

Content authors can also align a creature to a faction with the **Set Faction
Alignment** node in the Prototype Lab: drop the node on a creature definition and
choose **Faction** - None, Council of Mages, Minax, Shadowlords or True
Britannians. See
[prototyping-framework.md](prototyping-framework.md). A creature aligned only
this way has no ethic side, so killing it gives silver but no Ethic Power.

## Commands

Ethics adds no commands. Joining and powers use local speech only.

## What does not work yet

- **Holy Blade, Holy Word, Vile Blade and Unholy Word do nothing.** They are
  inherited placeholders with no effect and no cost when you have enough Power
  for their listed cost. Below that cost they still answer "You lack the power
  to invoke this ability."
- **Two messages keep old spellings.** The sense message says "presense" and
  the second mark refusal says "beem".
- **A full creature-kill Ethic Power test is not done yet.** Six standard
  creatures now have an ethic side and can give 1 Power on a Felucca kill, but
  that path has not been played through in a test. Creatures aligned only with
  the Prototype Lab faction node still give silver only.
- **Power moves only through valid faction kills.** Killing outside the faction
  war, or killing the same player victim again while their timer runs, moves no
  Power. Opposing-ethic creature kills use the separate creature rule above.
- **Ethics has no leave phrase, gump or command of its own.** Leaving your
  faction at the faction stone is the way to stop being a member.
- **An old member entry can stay in the side's list after the member becomes
  ineligible.** Sense powers can still count that stale entry for a while. This
  is inherited behaviour; leaving your faction stops your own powers and suffix
  on the next check.

## Need the internals?

The port, the adaptations to this core and the verification status are in
[../Engineering/ethics.md](../Engineering/ethics.md).
