# Encyclopedia definitions (prototyping)

**Who this is for:** content authors and staff who add creatures or items to the shard
without recompiling it. You need Seer access or above to open the editor, and GameMaster
for the in-game commands.

## What a definition is

A definition is a JSON file in `Encyclopedia/` that describes one creature or item: which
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
| File | `Encyclopedia/<id>.json`, one definition per file |
| Id | 2-64 characters of `a-z`, `0-9`, `_` and `-`, starting with a letter or digit |
| Defaults to | The id is the file name and the name other content uses to refer to it |
| Kind | `creature` or `item`, and the base type has to match it |

Because the id is lower-case and punctuation-free, `Orcish Necromancer` is
`orcish-necromancer`. Pick the id before saving: renaming later means a delete and a
re-save, and every spawn node, vendor line or quest that names the old id stops resolving.

`*.json` is git-ignored in this repository, so `Encyclopedia/*.json` is **not** in version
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
| `overrides` | Property values applied on top of the class, as strings |
| `capabilities` | Stock ability ids granted to the instance, e.g. `DragonBreath`, `DoubleStrike` |
| `suppress` | Ability ids the base class grants that you want removed |
| `unique` | Creatures only: keep exactly one of these alive in the world |
| `uniqueMaps` | Facets for the unique copy, comma separated; empty means all six standard facets |
| `uniqueDelay` | Seconds between a unique's death and its replacement; `0` means immediately |
| `nodes` / `connections` | Optional behaviour graph |

**Load inherited fields** fills the panel with what the base type currently carries, so you
can see a value before overriding it. Every field it shows is an ordinary property of the
compiled class; changing it here does not touch the class.

### Overrides are strings

Property values are written as text and parsed into the property's own type:

- `"Hits": "580"`, `"Hue": "1160"` - numbers and hues
- `"Tamable": "false"`, `"Blessed": "true"` - booleans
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

`Encyclopedia/orcbrawler.json`, trimmed to its shape:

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

The palette holds 38 entries in eleven families (one of them, Summon Undead, is an old name
for Summon Adds). It is read from the shard when the page opens, so it always lists the nodes
that shard can actually run. There are two ways a node can run, and the difference is the
whole authoring model.

**Build pass** - these describe the instance and run in graph order with no wiring at all:
`creature.stats`, `creature.skills`, `creature.resist`, `creature.identity`,
`creature.taming`, `creature.tribe`, `loot.pack`, `loot.item`, `loot.gold` and
`vendor.catalogue`. Drop one in and it applies to the entity being built.

**Event pass** - `event.onDeath`, `event.onThink`, `event.onDoubleClick` and
`event.onProximity` start a chain when the event fires. Everything after the event has to
be wired, pin to pin, or it never runs.

| Family | Nodes | What they are for |
| --- | --- | --- |
| Events | `onDeath`, `onThink`, `onDoubleClick`, `onProximity` | Start a chain; proximity speaks a random line and passes the mover |
| Creatures | `creature.spawn`, `creature.group` | Create a class or definition nearby; the output feeds later nodes |
| Creatures | `creature.identity`, `creature.taming`, `creature.tribe` | Same setters, on a wired target |
| Items | `item.create`, `item.resource`, `item.container`, `item.fill`, `item.give`, `item.equip`, `item.artifact` | Create, fill, hand over, equip or set artifact rarity |
| Stats | `creature.stats`, `creature.skills`, `creature.resist`, `creature.ai` | Stats again, plus AI, fight mode and perception range |
| Equipment | `weapon.config`, `armor.config` | Damage, skill, slayer; armour rating and durability |
| Loot | `loot.pack`, `loot.item`, `loot.gold` | A loot pack, one named item, or coins on the creature |
| Abilities | `ability.powerWordKill`, `ability.summonAdds` | Radius kill with FX; summon a pool of adds |
| World | `world.door`, `world.trap`, `world.sign` | Locked door with a key, a trap, a sign |
| Flow | `flow.branch`, `flow.delay`, `flow.chance`, `flow.foreach` | True/false pins, delayed continuation, percent gate, loop |
| Values | `value.random`, `value.constant` | Pure inputs read when something is wired to them |
| Vendors | `vendor.catalogue` | The stock and buy tables of a `PrototypeVendor` |

Pins are typed: a corpse pin will not accept a creature. Data inputs are pull-based, so a
wired input reads its source and an unwired one falls back to the node's own field, the
entity just created, then the event subject.

Graphs are capped at 512 steps per chain and six levels of definition-spawning-definition,
so a cycle fails with a message instead of hanging the shard.

Cautions that catch people:

- A build-pass node placed *inside* an event chain runs **again**. `onDeath -> loot.pack`
  adds a second pack after the corpse was already made.
- `ability.*` nodes only run from an event chain; on their own they do nothing.
- An item definition never runs a death or double-click event: both are observed on
  creatures, so an `event.onDeath` or `event.onDoubleClick` placed on an item stays
  silent.
- `flow.foreach` needs a list, and only `creature.group` produces one.
- A definition whose base class already does something on think (`LordSoth`, for one) plus
  the same ability as a graph node runs it **twice**.

## Unique definitions

Tick **Unique** on a creature to keep exactly one instance alive:

```json
"unique": true,
"uniqueMaps": "Felucca,Trammel",
"uniqueDelay": 300
```

At world load one is spawned at a random valid land point on one of the listed facets; an
instance already in the world is adopted instead, so a hand-placed copy counts. When it
dies another appears after `uniqueDelay` seconds, re-reading the definition.

- Only death triggers a replacement. Deleting a unique, or losing one to a crash before a
  save, leaves the world without it until the next restart, and a restart during the delay
  spawns the replacement immediately.
- The **Spawn in world** button and `[PrototypeSpawn` ignore the flag, so you can still
  make a second copy by hand - and the next world load will adopt only one of them.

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

The merchant spawns stocked. `Encyclopedia/junk-merchant.json` is a working example, with a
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

The Spawn button in the Lab puts the creature beside the character you are playing. Log a
character in first, or the button refuses and says so.

## Checking your work

Save validates the document and refuses with a red toast naming the problem: unknown base
type or a base type of the wrong kind, unknown or read-only property, a value
that will not parse, an unknown capability or suppressed id, an unknown node type,
malformed connections, or a definition with neither a base type nor nodes.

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
