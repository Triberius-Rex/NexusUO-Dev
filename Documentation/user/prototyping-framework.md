# Encyclopedia definitions (prototyping)

**Who this is for:** content authors and staff who add creatures or items to the shard
without recompiling it. You need Seer access or above to open the editor, and GameMaster
for the in-game commands.

## What a definition is

A definition is a JSON file under `Encyclopedia/` that describes one creature or item: which
compiled class it is built from, then what it changes about that class. The compiled class
is still the creature - its AI, its death behaviour, its loot hooks all still run. The
definition layers name, stats, resistances, capabilities, loot and optional scripted
behaviour on top.

That is the point: a new orc variant, a named boss, a stocked merchant or a quest giver is
a file edit, not a build. Existing scripts that reference the base class keep working,
because the base class is still what is instantiated.

The editor is the **Prototyping Lab** at `/prototyping-lab` on the web UI (default
`http://localhost:5000`), under **Creation** in the navigation. You can read and hand-edit
the JSON, but the Lab is what validates and saves it, and its save protection is what keeps
two authors from overwriting each other.

## The id and the file

| Rule | Detail |
| --- | --- |
| File | `Encyclopedia/creatures/<id>.json` or `Encyclopedia/items/<id>.json`, one definition per file |
| Id | 2-64 characters of `a-z`, `0-9`, `_` and `-`, starting with a letter or digit |
| Defaults to | The id is the file name and the name other content uses to refer to it |
| Kind | `creature` or `item`, and the base type has to match it. The kind also picks the folder |

A `creature` is saved in `Encyclopedia/creatures/` and an `item` in `Encyclopedia/items/`.
Quests and events have their own folders beside them, so each kind keeps its own list. A file
saved before this split still loads from `Encyclopedia/` itself, and its next save moves it
into the right folder and removes the old copy.

Because the id is lower-case and punctuation-free, `Orcish Necromancer` is
`orcish-necromancer`. Pick the id before saving: renaming later means a delete and a
re-save, and every spawn node, vendor line or quest that names the old id stops resolving.

`*.json` is git-ignored in this repository, so `Encyclopedia/**/*.json` is **not** in version
control. Keep your own copy of anything you care about; the shard's own backups cover
`Encyclopedia/` and `Data/`.

## Filling the definition panel

The left panel is the definition. Fields show the inherited value as a placeholder; typing
in one creates an override, clearing it returns to inherit.

| Field | What it does |
| --- | --- |
| `id` | The file name. Lower-case, as above |
| `name` | Display label. See the name rule below - it is not automatically the creature's name |
| `kind` | `creature` or `item` |
| `baseType` | The compiled class, e.g. `Orc`, `Dragon`, `PrototypeVendor`, `RingmailChest` |
| `overrides` | Property values applied on top of the class, as strings; only properties on the safe override list are accepted |
| `capabilities` | Stock ability ids granted to the instance, e.g. `DragonBreath`, `DoubleStrike` |
| `suppress` | Ability ids the base class grants that you want removed |
| `unique` | Creatures only: keep exactly one of these alive in the world |
| `uniqueMaps` | Facets for the unique copy, comma separated; empty means all six standard facets |
| `uniqueDelay` | Seconds between a unique's death or deletion and its replacement; `0` means on the next timer tick |
| `nodes` / `connections` | Optional behaviour graph |

**Load inherited fields** fills the panel with what the base type currently carries, so you
can see a value before overriding it. Every field it shows is an ordinary property of the
compiled class; changing it here does not touch the class.

### Overrides are strings

Property values are written as text and parsed into the property's own type:

- `"Hits": "580"`, `"Hue": "1160"` - numbers and hues
- `"Female": "true"`, `"QuestItem": "true"` - booleans
- `"Name": "Bloodfang Chieftain"` - strings
- `"Delay": "00:03:00"` - time spans as `hh:mm:ss`
- Enum properties take the enum member name

Item attribute sets have no flat property, so they are addressed by a dotted path:

```json
"overrides": {
  "Attributes.SpellChanneling": "1",
  "Attributes.CastSpeed": "1",
  "AosElementDamages.Fire": "100"
}
```

The Lab lists these leaves under their dotted names, so you normally click rather than type
them.

Only property names on the shard's safe override list can be saved. The list covers
identity and display fields (`Name`, `Title`, `TribeOverride`, `AI`, `CorpseNameOverride`,
`BodyValue`, `Female`, `Hue`, `NameHue`), stats (`Hits`, `Stam`, `Mana`, `HitsMaxSeed`, `StamMaxSeed`,
`ManaMaxSeed`, `Str`, `Dex`, `Int`, `Karma`, `Fame`, `VirtualArmor`), damage and resists
(`DamageMin`, `DamageMax`, `PhysicalResistanceSeed`, `FireResistSeed`, `ColdResistSeed`,
`PoisonResistSeed`, `EnergyResistSeed`, `ChaosDamage`, `PoisonDamage`), `QuestIds`, basic
item fields (`Amount`, `Weight`, `LootType`, `ItemID`, `Stackable`, `QuestItem`) and the
attribute groups `Attributes`, `WeaponAttributes`, `ArmorAttributes`, `SkillBonuses`
and `AosElementDamages`. A property outside the list is refused when you save, with an
error that names it.

### The name rule

A name is either **assigned** or **drawn**, never both:

- Assigned: a `Name` override, or the **Name** field of a `creature.identity` node. Written
  exactly as typed, and it also drives the corpse label (`an orcish necromancer's corpse`).
- Drawn: with no assigned name, a human, elf or gargoyle body picks a random name from
  `Data/names.xml` at spawn.
- Neither: any other body (a cow, a dragon) keeps the definition's `name`.

So `name` alone is a label. To make "Junk Merchant" the shopkeeper's actual name, assign it
through an override or an identity node.

## A complete example

`Encyclopedia/creatures/orcbrawler.json`, trimmed to its shape:

```json
{
  "version": 2,
  "id": "orcbrawler",
  "name": "Orc Brawler",
  "kind": "creature",
  "baseType": "Orc",
  "overrides": {
    "Hits": "580",
    "Stam": "120",
    "Mana": "120",
    "Hue": "1160",
    "PhysicalResistanceSeed": "60",
    "ChaosDamage": "70",
    "PoisonDamage": "30"
  },
  "capabilities": ["PoisonSpit", "ExplosiveGoo", "DoubleStrike"],
  "suppress": [],
  "nodes": [
    { "id": "n2", "type": "loot.pack", "props": { "pack": "FilthyRich", "amount": 2, "chance": 100 } },
    { "id": "n4", "type": "loot.gold", "props": { "min": 500, "max": 1500 } }
  ]
}
```

Nothing is wired: `loot.pack` and `loot.gold` are **build-pass** nodes, which run against
the instance as it is created. Dropping them in is the whole step.

## The behaviour graph

The palette holds 53 entries in eleven families (one of them, Summon Undead, is an old name
for Summon Adds). It is read from the shard when the page opens, so it always lists the nodes
that shard can actually run. There are two ways a node can run, and the difference is the
whole authoring model.

**Build pass** - these describe the instance and run in graph order with no wiring at all:
`creature.stats`, `creature.skills`, `creature.resist`, `creature.ai`, `creature.identity`,
`creature.taming`, `creature.tribe`, `creature.faction`, `creature.mount`, `creature.equipment`,
`loot.pack`, `loot.item`, `loot.gold` and `vendor.catalogue`. Drop one in and it applies to
the entity being built.
`creature.ai` sets the AI type (`AI_Melee`, `AI_Mage`, `AI_TribeHealer` and the rest
of the list), the fight mode and the perception range. `AI_TribeHealer` makes a
caster heal and cure members of its own tribe; see [tribes.md](tribes.md).
`creature.faction` (`Set Faction Alignment`) chooses the creature's faction: None, Council of
Mages, Minax, Shadowlords or True Britannians. The choice is saved with the creature.
`creature.mount` (`Mount Creature`) mounts the NPC on the mount picked in its **Mount**
dropdown, which lists every mount the shard can create, normal and ethereal. It works on
human and elf bodies. The body must already be set when the node runs, so if the base type
is not a human or elf, put `creature.identity` before `creature.mount` in the node list. An
NPC that already rides a mount is left alone and reports a warning.
`creature.equipment` (`Set Equipment`) wears a table of items on the creature. Each row has
a **Layer** dropdown (Helm, InnerTorso, Cloak, OneHanded and so on), an **Item type** and a
**Hue** (0 keeps the item's own colour). The item goes on the chosen layer and replaces
whatever the creature wore on that layer. If **Layer** is empty, the item uses its own
normal layer. Every worn item on the creature is marked blessed and non-lootable,
including gear it inherited from its base type. An item that cannot be worn reports a
warning and is removed.

**Event pass** - `event.onDeath`, `event.onThink`, `event.onDoubleClick`,
`event.onProximity`, `event.onDamaged`, `event.onSpellDamaged` and `event.onGaveMelee`
start a chain when the event fires. Everything after the event has to be wired, pin to
pin, or it never runs.

| Family | Nodes | What they are for |
| --- | --- | --- |
| Events | `onDeath`, `onThink`, `onDoubleClick`, `onProximity`, `onDamaged`, `onSpellDamaged`, `onGaveMelee` | Start a chain; proximity speaks a random line and passes the mover, the damage events pass the attacker and the amount |
| Creatures | `creature.spawn`, `creature.group` | Create a class or definition nearby; the output feeds later nodes |
| Creatures | `creature.identity`, `creature.taming`, `creature.tribe`, `creature.faction` | Same setters, on a wired target; `creature.faction` sets the faction alignment |
| Items | `item.create`, `item.resource`, `item.container`, `item.fill`, `item.give`, `item.equip`, `item.artifact` | Create, fill, hand over, equip or set artifact rarity |
| Stats | `creature.stats`, `creature.skills`, `creature.resist` | Stats again; `creature.ai` is in the build pass |
| Equipment | `weapon.config`, `armor.config` | Weapon damage, skill and slayer; armour rating and durability |
| Loot | `loot.pack`, `loot.item`, `loot.gold` | A loot pack, one named item, or coins on the creature |
| Abilities | `ability.castSpell`, `ability.powerWordKill`, `ability.summonAdds`, `ability.fireColumn`, `ability.meteorShower`, `ability.gaze`, `ability.statusEffect` | Cast one named spell; radius kill with FX; summon a pool of adds; a line of fire; a meteor shower; a petrifying look; paralyze, freeze or poison |
| World | `world.door`, `world.trap`, `world.sign`, `world.fireField`, `world.teleport`, `region.damage` | Locked door with a key, a trap, a sign, a line of burning tiles, a move to a fixed point, a rectangle that damages what stands in it |
| Flow | `flow.branch`, `flow.delay`, `flow.chance`, `flow.foreach` | True/false pins, delayed continuation, percent gate, loop |
| Values | `value.random`, `value.constant`, `value.list` | Pure inputs read when something is wired to them; `value.list` turns lines of text into a list |
| Vendors | `vendor.catalogue` | The stock and buy tables of a `PrototypeVendor` |

Pins are typed: a corpse pin will not accept a creature. Data inputs are pull-based, so a
wired input reads its source and an unwired one falls back to the node's own field, the
entity just created, then the event subject.

Nodes do not cover each other. A new node from the palette goes to a free slot beside
the existing nodes. Dragging a node stops before it overlaps another node. When an older
definition loads with missing or shared positions, the Lab spreads the nodes out; save
the definition to keep that layout.

Graphs are capped at 512 steps per chain and six levels of definition-spawning-definition,
so a cycle fails with a message instead of hanging the shard.

Cautions that catch people:

- A build-pass node placed *inside* an event chain runs **again**. `onDeath -> loot.pack`
  adds a second pack after the corpse was already made. Saving such a definition is
  refused with an error naming each build-pass node reachable from an event. Remove the
  extra connection, or use a node that is not build-pass inside the chain, before you save.
- `ability.*` nodes only run from an event chain; on their own they do nothing.
- An item definition runs `event.onDoubleClick` when a player double-clicks the item, and `event.onThink` on its timer. It never runs `event.onDeath`: an `event.onDeath` placed on an item stays silent.
- `flow.foreach` needs a list. `creature.group`, `world.fireField`, `ability.fireColumn`
  and `ability.summonAdds` produce lists, and `value.list` makes one from lines of text.
- A definition whose base class already does something on think (`LordSoth`, for one) plus
  the same ability as a graph node runs it **twice**.

## Damage and casting

Three event nodes start a chain from combat. Wire them like any other event.

| Node | Fires when | What it passes |
| --- | --- | --- |
| `event.onDamaged` | The creature takes damage from anything: a weapon, a spell, poison, a field, a trap | Attacker (can be empty), Damage, Creature |
| `event.onSpellDamaged` | A spell damages the creature | Caster, Damage, Creature |
| `event.onGaveMelee` | The creature's own melee attack lands | Target |

`Damage` is the number the hit asked for, before the creature's own resistances. A
field that ticks every second fires `event.onDamaged` every second, so gate a
reactive chain with `flow.chance` or a cooldown. A fatal hit fires `event.onDamaged`
first and `event.onDeath` after the kill, so put anything that must run once per
death on `event.onDeath`.

A chain that damages its own creature would fire `event.onDamaged` again, and again
with no end. The shard stops that: while one chain runs on a creature, a combat
event caused by that same chain is skipped. Two creatures that hit each other are
covered too. `onDeath`, `onThink`, `onDoubleClick` and `onProximity` are not held
back. You can see the refusal in the shard's console:
`[Definition] <id>: event.onDamaged skipped; the chain that caused it is still
running.` The first one prints at once, and later ones come as a count, so a busy
fight does not fill the console with one line per hit.

A **Delay** step starts a new chain after it fires, so the first guard no longer
covers it. That is why `flow.delay` never waits less than one second: a 0-second
delay would run the same step again and again as fast as the shard ticks. With the
floor, a chain that damages its own creature through a delay still repeats, but
once a second at most. The Delay field says so in its label.

`ability.castSpell` casts one named spell as the creature, on a cooldown. Write the
spell as `Fireball` or `FireballSpell`; a name that does not resolve reports a
warning. The node only starts the cast: a spell that needs a target asks the
creature for one after the cast delay, and the creature's AI chooses it on its next
think. That makes the AI the deciding factor: a base `Mage` is a town vendor with
the vendor AI, so its cast waits forever and spends no mana, while `OrcishMage`, or
any creature given a mage AI with `creature.ai`, casts and hits. Damage follows the
spell and the creature's skills, so `creature.skills` is where you scale a caster,
not the node. When a think lands while a cast is still running, the log says the
spell did not start; that is the cooldown meeting the cast delay, not an error.

## Fire fields

`world.fireField` lays a line of fire tiles from the creature's feet: `length` tiles
(default 3) towards the `direction` you pick, `south` or `east` (default `south`). Each
tile burns what stands on it once a second for `duration` seconds (default 25), and once
more for every step onto it. `damageMin` and `damageMax` are that hit: 2 to 4 fire damage
by default.

`Targets` is `players` by default, which covers players and player-owned pets and leaves
other creatures alone, the way the Stygian Dragon's floor does. Set it to `all` for a
hazard that hurts anything the creature can harm. The creature that laid the field is
always safe: the tile belongs to it.

The tiles are not saved, and they clean themselves up when the time runs out. A chain that
fires again lays a new line on the same spot, and the copies stack: three lines on one tile
burn three times a second. Use a longer think interval or a `flow.chance` gate if that is
too much. The `Fields` output hands the tiles on, so a later node can delete them.

A creature burning in the field takes damage every second, so it fires `event.onDamaged`
every second too. Put anything expensive behind a gate.

`ability.fireColumn` lays the same tiles as a line towards the creature's target, the way
the Stygian Dragon does. It aims at whatever the creature is fighting; with nothing to
fight it uses the way the creature faces. `length` (default 8), `duration` (default 28),
`damageMin`, `damageMax` and `Targets` work as they do on the field, `flash` sends a white
flash to nearby players, and `cooldown` (default 30 seconds) stops it repeating. The line
starts one tile away from the creature, so the creature never burns itself.

## Teleporting

`world.teleport` moves a creature to a fixed point: `map` (empty keeps the facet the
creature is on), then `x`, `y` and `z`. Wire a mobile into `Target` to move something other
than the creature that runs the chain.

The point is used as written. It does not look for a floor, so a wrong `z` drops the
creature inside the ground or into the air, and a wrong `map` name only reports a warning
in the console. Test the point by walking to it first.

## Status effects and the gaze

`ability.statusEffect` applies one timed condition to a target: `paralyze` (cannot move
or attack), `freeze` (cannot move), or `poison` with a `poison` level from `lesser` to
`lethal`. `duration` is in seconds, `chance` is a percentage, and `cooldown` stops it
repeating. Wire a mobile into `Target`; with nothing wired it uses the creature's
combatant. Poison ignores the creature's Poisoning skill, and a freeze does not stop the
target from hitting back.

`ability.gaze` is Medusa's look: a target in sight is frozen in stone for `duration`
seconds, with the stone hue and Medusa's stone icon on the buff bar, and then it thaws. It
needs line of sight, so a wall or a corner blocks it. `chance` and `cooldown` work as
above. The thaw is a plain timer: if something else froze the same target, the gaze's
timer still clears that freeze.

Gorgon lenses stop it, the way they stop Medusa: a worn helm, shield, neck item or
earring with lens charges blocks the gaze at the rate of its grade (enhanced always,
regular half the time, limited rarely) and spends one charge. Your lenses crumble when the
charges run out, and then the gaze lands again.

## Meteor shower

`ability.meteorShower` calls down the Stygian Dragon's crimson meteor over a target: one
strike every quarter second for `ticks` ticks (default 25, about six seconds), then it
stops. `radius` sets the box around the target (2 is a 4x4 box), `damageMin` and
`damageMax` are the one damage pulse at the halfway tick, and `fieldChance` is the chance
per strike to leave a fire tile for `fieldDuration` seconds.

The targets are fixed when the shower starts: running out of the box does not save you,
and running in late is safe. The fire tiles are the same tiles as `world.fireField`.

## Damage regions

`region.damage` marks a `width` by `height` rectangle around the creature and damages what
stands in it every `interval` seconds for `duration` seconds, then removes itself. `message`
is said to each victim on every hit; leave it empty for silence.

The rectangle is a real region while it lasts, so the shard's own enter and exit hooks
drive it. It is not saved: after a restart it is gone. A rectangle placed inside a town or
a guard zone can lose to that zone's region, so put it in open ground.

## Unique definitions

Tick **Unique** on a creature to keep exactly one instance alive:

```json
"unique": true,
"uniqueMaps": "Felucca,Trammel",
"uniqueDelay": 300
```

At world load one is spawned at a random valid land point on one of the listed facets; an
instance already in the world is adopted instead, so a hand-placed copy counts. If the
save holds extra copies of the same unique, they are removed and one stays. When it dies
or is deleted another appears after `uniqueDelay` seconds, re-reading the definition.

- A pending `uniqueDelay` timer is saved on each successful world save, so a restart
  during the delay waits the remaining time. A unique lost before a save has no saved
  timer and is replaced as soon as the world loads.
- A spawn while a copy is already in the world is refused, and the error names the
  existing serial. **Spawn in world**, `[PrototypeSpawn`, quest ambush spawns and JSON
  spawn nodes all go through the same check. Only the unique respawner places the next
  copy after a death or deletion.

## Merchants

`PrototypeVendor` is a merchant whose stock is data. Use it as the base type and add one
`vendor.catalogue` node carrying a stock table (what it sells: type, price, amount, stack)
and a sell table (what it buys: type, price):

```json
{ "id": "n1", "type": "vendor.catalogue",
  "props": {
    "buy":  [ { "type": "IronwoodCompositeBow", "price": 100, "amount": 10, "stack": "500" } ],
    "sell": [ { "type": "OrcMask", "price": 3 } ]
  } }
```

The merchant spawns stocked. `Encyclopedia/creatures/junk-merchant.json` is a working example, with a
proximity node that greets players.

### Editing a merchant in game

| Command | Access | What it does |
| --- | --- | --- |
| `[VendorStock add <itemType> <price> [amount] [stack]` | GameMaster | Adds a stock line, then target the vendor |
| `[VendorStock sell <itemType\|*> <price>` | GameMaster | Adds a buy line (`*` buys anything), then target the vendor |
| `[VendorStock remove <n>` | GameMaster | Removes line `n` as `list` numbers it |
| `[VendorStock clear` | GameMaster | Empties both tables |
| `[VendorStock list` | GameMaster | Prints the current stock and buy lines |
| `[VendorStock reload [definitionId]` | GameMaster | Re-reads the catalogue from the definition file |
| `[VendorStock why` | GameMaster | Target a vendor: lists what you carry and whether a sell line accepts it |

Sell lines match by type, so a `Longsword` line does not buy a katana while a `BaseWeapon`
line buys any weapon; the closest line wins, and `*` at the bottom buys everything else.
Blessed and insured items never sell. "You have nothing I would be interested in." means no
line matched anything in your pack - `why` shows each item and whether it matched.

The catalogue is stored **on the merchant**, so editing a definition restocks future
vendors only. An existing one keeps its old copy until `[VendorStock reload`.

## Using a definition in the world

| Command | Access | What it does |
| --- | --- | --- |
| `[PrototypeSpawn <id> [x y [z]] [facet]` | GameMaster | Spawns the definition; no coordinates targets like `[add` |
| `[JAddMob <template>` | GameMaster | Spawns at your feet; accepts a class name or a definition id |
| `[PrototypeInfo <template>` | GameMaster | Tells you whether a name is a definition or a compiled class, and which group the creature fights in |
| `[Add <id>` | GameMaster | Builds the definition when no compiled type has that name, then target a spot |
| `[Tile <id>` / `[Outline <id>` | GameMaster | The same fallback, for a box or its border; every point gets its own copy |

A spawn node's template can be a definition id too, so the Lab and the spawn database can
both place the same creature.

`[Add`, `[Tile` and `[Outline` accept a definition id in place of a type name. A compiled
type with that name still wins. Every point of the box gets its own copy; `Outline` keeps
the border and `Avg` uses the map average Z, the same as for a type name. The `set ...`
list does not apply to a definition and is refused with a note, because the definition
sets its own properties.

`[Add` aimed at a container does not fill it: the object lands on the ground where the
container stands. To put an item inside, use `[AddToPack <id>` and target the container.
A creature always lands on the ground, because a creature cannot go in a pack.

The Spawn button in the Lab puts the definition beside the character you are playing. Log a
character in first, or the button refuses and says so.

## Checking your work

Save validates the document and refuses with a red toast naming the problem: unknown base
  type or a base type of the wrong kind, unknown or read-only property, a value
  that will not parse, an unknown capability or suppressed id, an unknown node type,
  malformed connections, or a definition with neither a base type nor nodes. It also
  rejects an unknown property on any node, a choice or table value outside its list
  (for example a skill name), and an item or creature type name that matches neither a
  compiled class nor a definition. At run time, a node that sets a property its target
  type does not have (for example a trap whose class exposes no writable damage field)
  prints a warning instead of failing silently.

After the shape checks, references are resolved across both authoring paths - a definition
id and a compiled class are equally valid as a base type or spawn template - and unresolved
optional template names come back as warnings rather than a refusal, so a definition can
save while a loot type it names does not exist. Read the warnings.

Two people editing the same definition is refused rather than silently overwritten: the
second save gets `409` and the current file, meaning reload and re-apply your change.

Graph edits reach creatures already in the world without a respawn - the graph is re-read
when the file's write time changes. Everything else (name, stats, catalogue) is applied at
spawn, so it needs a new instance.

## Traps

- **A definition that fails to resolve.** A base type that is abstract, takes constructor
  arguments, is internal, or was deleted after the definition was saved. `[PrototypeInfo`
  answers this before a spawn node fails at runtime. It also prints the group the
  creature ends up in and where that group came from, so a definition that names a
  group you did not mean shows it before you spawn.
- **An id that collides with a class.** Prefer ids that are clearly content, not type
  names. One compiled simple name is already ambiguous (`DawnsMusicBox` exists twice), so a
  definition built on it may pick either.
- **Kind and base type must agree.** Use `creature` for `Mobile` types and `item` for
  `Item` types; validation refuses the mismatch.
- **Editing files under a running shard** is safe for the graph and for saves, and unsafe
  for anything already spawned: those keep the values they were built with.
- **A slot with nothing in it does nothing.** An event node with no connection after its
  `Out` pin passes silently. If a death chain does nothing, check that the event's `Out`
  pin is wired to the first node of the chain.
- **Where a created item goes.** An `item.create` node has a `Drops into` field. `ground`
  (the default) puts the item within a few tiles, so look at the floor around the spot.
  `corpse` puts it inside the body, with the stock loot. On a chain that has no corpse,
  `corpse` falls back to the ground and reports a warning rather than losing the item.
  `node-corpse-test` in the encyclopedia is a working example: `onDeath` to `item.create`
  with `Drops into` set to `corpse`.
Need the internals? `../Engineering/prototyping-framework.md` covers the document
version, every node's implementation, the API routes and the save-protection protocol.
