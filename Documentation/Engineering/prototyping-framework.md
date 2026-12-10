# Prototyping Framework

Goal: author new creatures and items as definitions in a Blueprint-style editor,
store them as JSON in an encyclopedia, and let the runtime consume them instead
of requiring a recompile.

The model is **inheritance by reference**, not replacement: a definition names a
compiled base type (`Orc`, `Dragon`, `Balron`) and layers identity, property
overrides, capabilities and suppressions on top. The compiled class stays the
behaviour substrate, so overrides in `Orc.cs` — AI quirks, `OnDeath`, loot hooks —
still run, and every existing script that references `typeof(BoneDragon)` keeps
working.

## Files

| Path | Role |
| --- | --- |
| `Server/Crucible/Pages/prototyping-lab.html` | The editor: definition panel + behaviour graph |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | `/api/proto/*`, storage, validation, catalogues |
| `Scripts/Crucible/Frameworks/Prototyping/DefinitionSpawner.cs` | Builds a definition into a live creature/item |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeGraph.cs` | Graph parse, build pass and event interpreter |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeGraphAttachment.cs` | Binds `onDeath`/`onThink`/`onDoubleClick`/`onProximity`; owns the think timer |
| `Scripts/Crucible/Frameworks/Prototyping/UniqueSpawns.cs` | Keeps one instance of a `unique` definition alive: spawned at world load, replaced after death |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeVendor.cs` | Data-driven vendor: buy/sell catalogue lives on the instance and is serialized |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeVendorCommands.cs` | `[VendorStock` editor for that catalogue |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Routes `/prototyping-lab`, Seer-only access |
| `Server/Crucible/Core/ContentAudit.cs` | Revision tokens, previous-version snapshots and the audit line for every content save |
| `Encyclopedia/<id>.json` | One file per definition (created on first save) |

## Definition document (version 2)

```json
{
  "version": 2,
  "id": "bloodfang-chieftain",
  "name": "Bloodfang Chieftain",
  "kind": "creature",
  "baseType": "Orc",
  "overrides": { "Hue": "1150", "Name": "Bloodfang Chieftain" },
  "capabilities": ["DragonBreath", "ArmorIgnore"],
  "suppress": ["Heal"],
  "editor": "hello-world/prototyping-lab",
  "nodes": [],
  "connections": [],
  "meta": { "updated": "2026-12-05T00:00:00.000Z" }
}
```

- `baseType` is required for `creature` and `item` definitions.
- `overrides` is a string→string map applied reflectively; values are parses of
  the target property's type (enum names, `true`/`false`, time spans such as
  `00:03:00`).
- **A name is either assigned or drawn, never both.** `DefinitionSpawner`
  reads the assignment first, in `AssignedName(root)`: an `"Name"` entry in
  `overrides`, or the `name` field of a `creature.identity` / `item.identity`
  node (the Lab's **Set Identity → Name**). That value is written exactly as
  typed, so an NPC called "Junk Merchant" is called that. Only when no name is
  assigned does the body decide: a human, elf or gargoyle body draws from
  `Data/names.xml` through `NameList.RandomName(string)` - `male` / `female`,
  `Elf Male`, `Gargoyle Female`, matched case-insensitively - and anything that
  is not one of those three bodies (a cow, a dragon) keeps the definition's
  `name`. `TryBodyName` picks the list with `Body.IsGargoyle` /
  `Race.Gargoyle` first, then `Race.Elf`, then `Body.IsHuman`, falling back to
  `male` / `female` when a race list is absent. The definition `name` by itself
  is still only a label, so "Junk Merchant" does not become the shopkeeper's
  name unless it is assigned through one of those two channels. Names are set
  once at spawn; an existing NPC keeps its name until respawned. An authored
  name also drives the corpse label: after the graph runs, `BuildCreature` sets
  `BaseCreature.CorpseNameOverride` to `Corpse.ComposeCorpseName(creature.Name)`,
  so an `AncientLich`-based "Orcish Necromancer" leaves an Orcish Necromancer
  corpse instead of the base type's `an ancient liche's corpse`. A randomly
  drawn body name leaves the base `[CorpseName]` untouched, and an explicit
  `CorpseNameOverride` in `overrides` wins.
- `capabilities` are stock ability identifiers (see below); `suppress` removes
  abilities the base type grants in its constructor.
- `unique` (creatures only) makes a definition a singleton: `UniqueSpawns`
  spawns one at world load and another after each death. `uniqueMaps` is a comma
  list of facets to place it on, empty meaning Felucca, Trammel, Ilshenar,
  Malas, Tokuno and TerMur, and `uniqueDelay` is the seconds between the death
  and the next appearance, `0` meaning immediately. See **Unique definitions**.
- `nodes` / `connections` are optional and only describe behaviour (events,
  sequencing). A definition with no graph is complete. Every node in the editor
  palette is interpreted at runtime - see **Behaviour graph** below.

## Implemented

### Editor

- **Definition panel** (default view): base type with the creature/item type
  catalogue as a datalist, "Load inherited fields", grouped property editors that
  show the inherited value as a placeholder and mark overrides, capability chips
  with an add picker, inherited-ability chips that toggle suppression, and a
  **World presence** group for creatures: unique, facets, respawn delay (see
  **Unique definitions**).
- **Behaviour graph**: the 37-node palette across Events / Creatures / Items /
  Abilities / Stats / Equipment / Loot / World / Flow / Values, with pan, wheel zoom,
  draggable nodes, exec/data pins, drag-to-wire and node delete.
- **Typed data pins**: refs carry a kind (`corpse`, `mobile`, `creature`) and
  `connect()` refuses a mismatch, e.g. corpse into a creature input. Pins
  without a kind stay wildcards. `event.onDeath` exposes Exec, Corpse, Killer
  **and Creature**, so a death-time node can bind the dying creature itself
  instead of the corpse. Selecting a node
  switches the right panel to that node's inspector; deselecting returns to the
  definition.
- **Toolbar**: kind, name, New, Save, Export JSON, and a list of saved
  definitions to load.

## Behaviour graph

The graph is a program over the new instance, executed by `PrototypeGraph`. It
has two entry points, and the distinction is the whole authoring model:

**Build pass** - `ApplyCreature` / `ApplyItem` run the nodes that *describe* the
instance, in graph order, with the new instance as their default target. No
wiring is needed: dropping one of these nodes in is the entire authoring step.

| Node | Effect |
| --- | --- |
| `creature.stats` | `SetHits` / `SetStam` / `SetMana` / `SetDamage` from the min/max props |
| `creature.skills` | `Skills[skill].Base` rolled inside each row's min-max |
| `creature.resist` | `SetResistance(type, value)` per row |
| `creature.identity` | name, title, body, hue |
| `creature.taming` | `Tamable`, `ControlSlots` |
| `creature.tribe` | `TribeOverride` from the group name; empty keeps the compiled tribe |
| `loot.pack` | pack generated into the backpack at death stage |
| `loot.item` | item rolled into the backpack (chance, min-max amount) |
| `loot.gold` | `Gold` rolled into the backpack |
| `vendor.catalogue` | A whole `PrototypeVendor` catalogue: a table of stock lines (type, price, restock, stack) and a table of buy-backs |

**Event pass** - `event.onDeath`, `event.onThink` and `event.onDoubleClick` start
an exec chain when the event fires. Every node works in a chain:

| Family | Nodes | Behaviour |
| --- | --- | --- |
| Events | `onDeath`, `onThink`, `onDoubleClick`, `onProximity` | Seed Corpse/Killer/Creature, Self, User/Mover, then follow exec pin 0; `onProximity` also says one of its own lines |
| Creatures | `creature.spawn`, `creature.group` | Create a class or definition id and place it near the subject; the creature(s) become the output ref and `Current` |
| | `creature.identity`, `creature.taming`, `creature.tribe` | Same as the build pass, but on the wired target |
| Items | `item.create`, `item.resource` | Type, amount, hue, name, placed nearby |
| | `item.container`, `item.fill` | Container creation and chance/min-max content |
| | `item.give`, `item.equip` | Backpack/bank, or `EquipItem` |
| | `item.artifact` | Sets `ArtifactRarity` (or `Rarity`) when the item has one, warns otherwise |
| Stats | `creature.stats`, `creature.skills`, `creature.resist`, `creature.ai` | Same setters as the build pass; `ai` sets `AI`, `FightMode`, `RangePerception` |
| Equipment | `weapon.config`, `armor.config` | Damage/skill/slayer on a `BaseWeapon`; rating and durability on a `BaseArmor` |
| Loot | `loot.pack`, `loot.item`, `loot.gold` | Against the wired creature, or the current one |
| Abilities | `ability.powerWordKill`, `ability.summonAdds` | Boss abilities lifted from `LordSoth`: a radius kill with FX, and a summon of any creature pool. See **Abilities** below. |
| World | `world.door`, `world.trap`, `world.sign` | `BaseDoor` (locked, key value), `BaseTrap` (damage, passive, reset), sign text |
| Flow | `flow.branch`, `flow.delay`, `flow.chance`, `flow.foreach` | True/False pins, `Timer.DelayCall` continuation, percent gate, Body/Done over an enumerable |
| Values | `value.random`, `value.constant` | Pure; evaluated when a wired input reads them |

Data pins are pull-based: a ref/number/bool input with an edge reads the source
node's output (and `value.*` is evaluated on demand), an unwired input falls
back to the node's own props, then to the entity a creation node just produced,
then to the event subject. Chains are capped at 512 steps, and a definition
spawning a definition is capped at six levels of nesting, so a cycle fails
loudly instead of hanging the shard.

Events are bound by `PrototypeGraphAttachment`, which `DefinitionSpawner`
attaches whenever the definition has an event node. Death and double-click are
observed through two new `EventSink` hooks - `MobileDeath` (raised at the end of
`Mobile.Kill`, after `OnDeath(c)`) and `MobileDoubleClick` (raised at the start
of `Mobile.OnDoubleClick`) - and think is the attachment's own timer, started
only when the definition has an `event.onThink` node (1 second minimum). Only
the definition id is serialised; the graph is re-read from disk, cached against
the file's write time, so editing a definition changes what existing creatures
do without a respawn. A tick is skipped while the creature is dead, so a corpse
cannot keep firing graph nodes; the timer itself keeps running and resumes on
resurrection.

Proximity works the same way, through a third hook: `EventSink.MobileMovement`
is raised beside `Mobile.OnMovement`, once per observer per step, so a graph
node can observe a mobile it does not own. `event.onProximity` fires only when
a player *enters* the node's radius (`radius`, default 3), keeps its cooldown
per mover (`cooldown`, default 10 s), ignores staff above `Player`, and then
picks one line at random from the node's `lines` prop - a textarea, one line
per entry, or an array of strings/`{ text }` rows - and speaks it as a public
overhead message in `hue` (`0x35` by default). Pin 0 continues the chain and
pin 1 carries the mover.

### Abilities

Two nodes were extracted from `Scripts/Custom/DeathKnight/LordSoth.cs` so the
behaviour is authorable instead of living inside one boss class. They run in the
event pass only - a definition reaches them from `event.onThink`,
`event.onDeath` or `event.onDoubleClick` - and both are gated by a per-creature,
per-node cooldown kept on `PrototypeGraphAttachment` (a
`Dictionary<string, DateTime>`, pruned at 64 entries, runtime only, so a restart
makes an ability ready again).

| Node | Props | Effect |
| --- | --- | --- |
| `ability.powerWordKill` | `radius`, `damageMin`, `damageMax`, `cooldown`, `hitsPercent`, `targets`, `hue`, `message` | Skips staff and, unless `targets` is `all`, non-players; sends `message` to each victim, `DoHarmful`, head particles, `Damage(RandomMinMax(min, max))`. |
| `ability.summonAdds` | `types`, `min`, `max`, `radius`, `cap`, `cooldown`, `hitsPercent`, `sound` | Raises `min`-`max` creatures from a comma list of class names and/or definition ids, sets `Team` from the summoner, gives them `Combatant`, and does nothing while `cap` matching creatures are already within 10 tiles. An empty list warns instead of summoning a default; an entry that resolves to an item or nothing is skipped. The old `ability.summonUndead` id is still accepted. |

- `hitsPercent` reproduces the pack's `Hits < 250` / `Hits < 500` guards: the
  ability only fires while the creature is below that percentage of its hits.
  `0` disables the gate.
- `types` entries go through `CreateEntity`, so an encyclopedia definition id
  works as well as a class name.
- `hue` and `sound` accept `0x` hex or decimal through `GetHue`.
- These nodes are not in `_declarative`, so placing one without wiring an event
  does nothing.

These two are the entire ability vocabulary on purpose. **`node-survey.md`** is
the survey behind that choice: it walks `Scripts/` and sorts every behavioural
mechanism into already-data-addressable (`SpecialAbility`, `WeaponAbility`,
`AreaEffect` - reached by name through `DefinitionSpawner.Apply*`), worth a node
(`ability.castSpell`, hazard tiles, gaze/status, meteor shower, fire column,
region damage, teleport), and per-boss state machine (fourteen timer-heavy boss
files that the graph cannot express yet). Read it before adding an ability node:
the most common mistake is wrapping a registry that definitions can already
reach.

Every build can report what it applied (`[Definition] Stats: hits 100-200 -> 173.`,
`[Definition] Loot: UltraRich x30 at 100% -> 30 item(s).`), but those lines are
`CrucibleLog.Detail` and therefore silent unless `[CrucibleVerbose on]` - a
respawn tide would otherwise print a paragraph per creature. Every failure still
becomes a console line plus a `warnings` entry on the spawn result, because a
spawn node has no command user to show a message to.

### API

| Route | Purpose |
| --- | --- |
| `GET /api/proto/catalog` | Constructible `BaseCreature` / `Item` subtypes with categories |
| `GET /api/proto/capabilities` | Stock ability families: `special` (`SpecialAbility.Abilities`), `weapon` (`WeaponAbility.Abilities`), `area` (`AreaEffect.Effects`) |
| `GET /api/proto/nodes` | Node registry: ids, categories, pins and declared properties |
| `GET /api/proto/dependencies[?id=]` | Content graph edges, or one id's dependencies and dependants |
| `GET /api/proto/registry` | Content registry counts, sources and validation issues |
| `GET /api/proto/properties?type=X` | Property groups for a base type, with the value a fresh instance carries and the abilities its constructor grants |
| `GET /api/proto/entries` | Saved definitions with name, kind, base type, capability count |
| `GET /api/proto/entry?id=` | Full definition document |
| `POST /api/proto/entry` | Validate and save (atomic temp-file write); reference `warnings` come back in the response |
| `POST /api/proto/delete?id=` | Delete, refusing while the content graph or another definition references it |
| `GET /api/proto/export?id=` | Download the JSON |
| `POST /api/proto/spawn?id=` | Instantiate the definition in the world (proof of concept, creatures only) |

`[PrototypeSpawn <id> [x y [z]] [map]` (GameMaster) is the client-side
counterpart to the spawn route; both go through `DefinitionSpawner`.
`[PrototypeInfo <template>` answers the other half of the question - whether a
spawn template resolves to an encyclopedia definition or to a compiled class -
so a spawner entry can be checked without looking in `Encyclopedia/`. It also
prints the opposition group the creature ends up in: the document's
`overrides.TribeOverride`, a `creature.tribe` node's `group` in document order,
or the base class's own `Tribe`, read from one temporary instance that is deleted
at once. `TribeDeclaration` reads the document; `tribes.md` owns the group
model.

The catalogues are built from every loaded assembly and list a type when it is
concrete, assignable to `BaseCreature` / `Item`, and has a public parameterless
constructor - the same three conditions `DefinitionSpawner` checks - so every
listed type can actually be spawned. Nested classes and concrete `Base*`
classes are included; they used to be filtered out, which hid a handful of
types such as `BaseTalisman`, `BaseQuiver`, `BaseLog` and
`VorpalBunny+BunnyHole`. Measured against `Server.dll` + `Scripts.dll`: 1,209
authorable creatures and 5,375 authorable items (before the DeathKnight import,
which adds `UndeadKnight` as a **Creature** and `LordSoth` as a **Boss**). What stays out is abstract
(19 creatures, 122 items), needs constructor arguments (59 / 588), internal, or
generic. One simple-name collision exists (`DawnsMusicBox` in two namespaces);
the type table resolves one of them, so a definition using that name may or may
not pick the one that was meant.

Validation rejects: unknown or abstract base types, a base type of the wrong
kind, unknown properties, read-only properties, values that do not parse, unknown
capability ids, unknown suppressed ids, unknown node types, malformed graph
connections, and a definition with neither a base type nor nodes.

After the shape checks, the content registry resolves the document's references
across both authoring paths: a definition id and a compiled class are both valid
targets for a base type or template name. Unresolved optional template names are
returned as `warnings` rather than rejecting the save; `[ContentRegistry validate`
reports the whole store. See `Documentation/Engineering/crucible-content-registry.md`.

`GET /api/proto/properties` instantiates the type, reads properties, then deletes
the instance. Types whose constructors have side effects are the known risk of
that approach; failures are reported per request instead of taking the shard
down.
### Save protection

`GET /api/proto/entry` returns an `X-Content-Revision` header — the first eight
bytes of the file's SHA-256, as sixteen hex characters. The Lab stores it and
sends it back on save and delete as `X-Content-Revision`; a missing or stale
token is refused with `409` and the current token instead of overwriting another
author's save. The previous file is copied to
`Saves/Crucible/history/definition/<id>/` before the write, and one line is
appended to `Saves/Crucible/content-audit.jsonl`. See `content-audit.md`.

The outcome is announced in `#protoToast` as well as the `#protoStatus` line,
because the status line sits under the header at `.75rem` and a save is easy to
misread as a no-op. `notify(text, cls)` shows a fixed-position toast: green
`Saved "<name>" - n nodes, m connections.` for 3.5 s, red `NOT SAVED - ...` for
8 s on a refusal or a validation failure. The toast does not replace the status
line, which keeps the longer detail.

### Nested (attribute-set) properties

Properties that live inside one of an item's attribute sets - Spell Channeling,
Cast Speed, the damage types, skill bonuses - have no flat property of their own.
The set is an `AosAttributes` / `AosWeaponAttributes` / `AosElementAttributes` /
`AosArmorAttributes` / `AosSkillBonuses` instance the item already owns, so a key
addresses them with a dotted path:

```json
"overrides": {
  "Attributes.SpellChanneling": "1",
  "Attributes.CastSpeed": "1",
  "AosElementDamages.Fire": "100"
}
```

- `PrototypeApi.TrySetProperty(target, path, raw, out error)` walks the segments,
  reading each intermediate object and writing only the leaf. An intermediate
  does not have to be settable: `BaseWeapon.AosElementDamages` has a no-op setter
  and is mutated in place, which is why the walk reads rather than assigns.
- `PrototypeApi.TryFindProperty(type, path, ...)` is the same walk without an
  instance and is what document validation uses, so a document can be checked
  before anything is built.
- One setter backs all three authoring paths: definition `overrides`
  (`DefinitionSpawner`), behaviour-graph property nodes
  (`PrototypeGraph.SetProperty`) and a JSON spawn node's entry `Properties`
  (`JsonSpawnerEngine.ApplyProperties`).
- `GET /api/proto/properties` lists a group's leaves under their dotted names,
  so the editor offers them as ordinary rows. A type counts as a group only when
  it is a class, is not an `Item` / `Mobile`, and *every* public declared property
  is already a value type the setter understands. That admits the attribute sets
  and rejects everything structural - and rejects structs such as `Point3D`,
  whose properties cannot be written through a boxed copy.
- One level of nesting is exposed: a group whose own properties were objects is
  rejected by the same rule, so there is nothing further to walk into.

## Unique definitions

`UniqueSpawns` keeps exactly one instance of a definition in the world. It is the
mechanism lifted from the Greatest Mongbat pack, where a re-skinned Stygian
Dragon was respawned by code on server start and on death; nothing about it was
mongbat specific, so it is a definition flag instead of a class.

```json
"unique": true,
"uniqueMaps": "Felucca,Trammel",
"uniqueDelay": 300
```

- At world load every definition with `unique: true` is read. An instance that
  already exists - found through `PrototypeAttachment.DefinitionId`, so a
  hand-placed copy counts too - is adopted; otherwise one is built and placed at
  a random valid point on a random listed facet.
- On `EventSink.MobileDeath` the instance this system owns is cleared and, after
  `uniqueDelay` seconds, another is spawned. The definition is re-read then, so
  an edited facet list or delay applies to the next appearance rather than the
  one that just died.
- Placement uses `Map.GetRandomSpawnPoint` inside the facet's bounds, rejecting
  water (`Spawner.IsValidWater`) and tiles `CanSpawnMobile` refuses, for up to
  200 attempts. Finding no valid point is a console line, not a silent nothing.
- `Configure` is the hook point, not `Initialize`: `World.Load` raises
  `EventSink.WorldLoad` before `ScriptCompiler.Invoke("Initialize")` runs, so an
  `Initialize` subscription would miss the load it exists for.
- This is not a graph node. A node lives on a creature and dies with it, while
  the guarantee here is world-scoped - it creates the next creature - and it has
  to run before any instance exists at all.

## Vendors

`PrototypeVendor` is a `BaseVendor` whose catalogue is data instead of a
class. Stock lines (what it sells) and sell lines (what it buys, and for how
much) are serialized with the vendor, and `InitSBInfo` builds a
`PrototypeVendorInfo` from them every time `LoadSBInfo()` runs, so one class
serves every custom merchant.

```
[Add PrototypeVendor
[VendorStock add Spellbook 18 10
[VendorStock add BlackPearl 5 20 stack
[VendorStock sell * 3
[VendorStock reload junk-merchant
[VendorStock list
[VendorStock why
```

- `add <itemType> <price> [amount] [stack]` appends a shelf. The display item
  id is read from a throwaway instance of the type (falling back to the
  backpack `0x0E76` when the constructor fails), and hue is 0.
- `sell <itemType|*> <price>` appends what the vendor will buy back.
- `remove <n>` uses the 1-based order `list` prints; `clear` empties both
  lists.
- `reload [definitionId]` replaces the catalogue with the one in that
  definition's `vendor.catalogue` node, read from `Encyclopedia/<id>.json`.
  Without an id it uses the `PrototypeAttachment.DefinitionId` the spawner
  stamped on the vendor. This exists because the catalogue is serialized with
  the mobile: a merchant placed before its definition had a catalogue (or
  before a line was added) keeps the old copy forever, and a stale, empty copy
  answers "You have nothing I would be interested in." for every item in the
  player's pack - the pack is scanned by `BaseVendor.OnSellItems` with
  `FindItemsByType(ssi.Types)`, so an empty sell table means nothing is looked
  for at all.
- `why` is the diagnostic for exactly that confusion: it prints the sell
  table count, how many items the pack holds, and then up to twenty items as
  `Shamino's Best Crossbow [ShaminoCrossbow] sellable` / `no match` /
  `blessed or insured`. Matching is by CLR type (`item.GetType()` in
  `IsSellable`, `type.IsInstanceOfType(item)` in `FindItemsByType`), so the
  displayed item name is irrelevant; `[ShaminoCrossbow]` is the string a
  catalogue line has to name. Blessed and insured items never sell because
  `BaseVendor.OnSellItems` filters on `item.IsStandardLoot()`.
- Every edit calls `Rebuild()`, which is `LoadSBInfo()` plus `Restock()`.
  `BaseVendor` caches the catalogue in `m_ArmorBuyInfo` / `m_ArmorSellInfo`,
  so without the rebuild a change would not appear until the next restart.

The class is `[Constructable]` and public, so it is reachable through `[Add`,
as a spawner template name, and as a Lab definition base type
(`"baseType": "PrototypeVendor"`). In the Lab a definition gets the base type
plus one `vendor.catalogue` node carrying a table of stock lines and a table of
buy-backs; the build pass applies both to the creature it just created, applies
the whole table with a single `Rebuild()`, and the merchant spawns stocked.
`AddStock` / `AddSell` take `rebuild: false` for that batching, which the
`[VendorStock` commands leave at the default of rebuilding per edit.

### What a sell line matches

The sell side is `PrototypeSellInfo`, not RunUO's `GenericSellInfo`, because
`GenericSellInfo` matches `item.GetType()` exactly: a line for `Longsword`
refused every other sword, and a line for `BaseWeapon` bought nothing at all,
because no item is literally a `BaseWeapon`. Stock vendors tolerate that - each
one lists the exact types it wants - but a data-driven merchant usually wants
"weapons" or "junk", so a line now matches any item assignable to its type.
The closest line wins: an exact type beats a base class, a base class beats the
`*` entry, so a shop can buy weapons at 10 gp and everything else at 2. `*`,
`any` or `all` in the item column (or `[VendorStock sell * 2`) registers
`typeof(Item)` and buys anything, and `[VendorStock list` prints it as "any
item". Prices keep the quality adjustment `GenericSellInfo` applies to armour
and weapons (low 60%, exceptional 125%, minimum 1 gp) but not its durability
bonuses and not the vendor-economy resale discount.

Symptoms worth knowing: "You have nothing I would be interested in." is
`BaseVendor.OnSellItems` (BaseVendor.cs, `Say(true, ...)` at the empty-table
branch) after `FindItemsByType(ssi.Types)` and `IsSellable` both came back
empty. With exact-type matching that is the normal result for a catalogue line
that does not name the item in the pack; with `PrototypeSellInfo` it now only
happens when nothing in the pack is assignable to any line.

Prices then pass through the normal vendor rules - `GetPriceScalar` (100 by
default), the Honesty discount, and the stackable economy drift - while sell
prices feed `GetSellPriceFor`, which still adjusts for item quality,
exceptional quality and weapon/armour durability bonuses.

## Design decisions

### Definitions inherit compiled types; they never replace them

The engine keeps `Orc.cs`, `Dragon.cs` and the other ~460 classes. A definition
is a descendant: base type → overrides → capabilities. This preserves behaviour
(no reimplementation of breath weapons or scripted bosses), avoids a mass
migration of existing content and scripts, and means saved creatures are real
compiled objects whose state survives a restart without the encyclopedia.

### Identity is an attachment, not a new class

A spawned definition-backed creature needs to record which definition produced
it. That belongs in an `XmlAttachment` — the pattern `JsonSpawnerAttachment`
already uses — so no class grows a field and no carrier type is required.

### No carrier type, no rehydration

Earlier drafts proposed `DefinitionMobile : BaseCreature` to materialise
class-free content. With inheritance, that is unnecessary: the runtime
instantiates the base type and applies the overlay. Saved creatures therefore
keep their concrete values across restarts, and a deleted or broken definition
can only affect *future* spawns — the worst case is a loud failure to spawn, not
corrupted existing creatures.

### Live instances are snapshots

A definition edit affects future spawns. Creatures already in the world keep the
values they were created with until explicitly respawned. Editing is therefore
safe and predictable, and "apply to everyone" is an action rather than a
side effect.

### Capabilities are the stock ability families

`SpecialAbility` is already an abstract capability with `MaxRange`, `ManaCost`,
`TriggerChance`, `CooldownDuration`, trigger flags (`TriggerOnThink`,
`TriggerOnApproach`, melee/spell damage variants) and `DoEffects`. Around forty
shipped mobiles mix abilities through `AbilityProfile`, dispatched by
`CheckThinkTrigger`, `CheckApproachTrigger` and `CheckCombatTrigger`.

The engine limit to design around: `AbilityProfile` persists abilities as
**integer indices into fixed arrays**, so a parameterised instance cannot survive
a save as-is. Parameters must live in the definition (re-applied at spawn) or in
a serialized grant record; cooldown can stay runtime-only by choice. A stable
name+version registry is needed before parameterised capabilities ship, because
index-based storage cannot absorb new entries safely.

### Suppression is part of the model

Additive abilities alone make "a dragon that does not breathe" impossible without
a class. `suppress` lets a definition drop what its ancestor grants, which is why
the editor lists the base type's constructor-granted abilities.

### Source of truth

Encyclopedia entries are authored artifacts. `Spawns/all_spawns.json` should
become a projection of authored definitions (encounters included), not a second
store, or the two will drift as XML and JSON did.

### Graph binding belongs to the spawner

`OnDeath` / `OnThink` / `OnSpeech` bindings attach to instances at creation
time, so the spawner owns them. Bind per definition, not per instance, for
high-count spawns.

## Verification

- The corpse-label fix (`Corpse.ComposeCorpseName` and the authored-name path in
  `DefinitionSpawner.BuildCreature`) was built on 2026-12-06: **0 errors, 36
  warnings**. **Nothing was run:** no definition was spawned and killed, so the
  resulting corpse label has not been observed in game. Creatures saved before
  this change keep their old label until they respawn.
- The unique-definition change (`UniqueSpawns.cs`, `PrototypeApi` validation,
  Lab panel) was built on 2026-12-06: **0 errors, 36 warnings**. The one warning
  above the baseline is `NETSDK1194`, because the build used `--output` to a temp
  directory to avoid the running shard's locked DLLs. **Nothing was run:** no
  unique creature has been spawned at world load, killed or replaced, and the
  Lab's new World presence fields were not opened in a browser.
- `dotnet build Scripts/Scripts.csproj` - **Build succeeded, 0 errors, 38
  warnings**. The `Server` project is a `ProjectReference`, so the new
  `EventSink.MobileMovement` hook and its call site in `Mobile.OnMove` compile
  with it. Four of the warnings are CS8632 nullability notes in
  `Server/HashUtility.cs` that appear because this build compiles `Server`;
  none are in `Scripts/Crucible/Frameworks/Prototyping/`.
- The same build was rerun after the DeathKnight import and the ability nodes:
  **0 errors, 38 warnings**, no new warnings. A reflection harness against the
  built assemblies confirmed `LordSoth` and `UndeadKnight` satisfy the exact
  `IsAuthorable` rule (visible, concrete, assignable to `BaseCreature`, public
  parameterless constructor). **The ability nodes themselves were not executed**
  - no shard was started, so no `onThink` chain has fired a Power Word Kill or
  raised an undead army, and the new palette entries were not opened in the Lab.
- **Nothing was run in game.** No vendor has been placed or stocked, no
  proximity NPC has been spawned, no line has been heard. The movement hook,
  the per-mover cooldown, the random line choice and the vendor's
  serialization round-trip are all unverified at run time.
- **`PrototypeSellInfo` was exercised outside the shard** with a reflection
  harness against the built assemblies (uninitialised items, because an `Item`
  constructor needs `World`): empty catalogue refuses everything; a
  `BaseWeapon` line matches `Longsword` and `IronwoodCompositeBow` and not
  `PlateChest`; a `Longsword` line wins over the `BaseWeapon` line for a
  longsword; an `Item` line matches armour and weapons; a `QuestItem` is
  refused. Quality scaling showed up as the expected 60% for low quality.
- **Not verified:** the sell gump itself (`BaseVendor.OnSellItems` to
  `VendorSellListPacket`) with a real `PrototypeVendor`, and the price the
  player is actually offered. That needs a running shard.

- **Nested item properties, 2026-12-06.** Added the dotted-path setter, the
  document-validation walk and the nested rows in
  `GET /api/proto/properties`. Built with the shard running, to
  `%LOCALAPPDATA%/Temp/nexusuo-spawn-build`: **0 errors, 36 warnings** (the
  standing baseline). A first build failed with three `CS0234` errors because
  `Server.Point3D` resolves to `Server.Crucible.Frameworks.Server.*` inside the
  Prototyping namespace; the value-type guard replaced those explicit checks.
  **Not verified at runtime:** no `Attributes.SpellChanneling` override has been
  built and shown on an item since, and the editor's new rows have not been
  opened in a browser.

- **`[PrototypeInfo` tribe line, 2026-12-10.** The command now reports the
  opposition group through `TribeDeclaration` plus one temporary instance for the
  base class. Built to the repo root: 0 warnings, 0 errors;
  `TribeDeclarationTests` 12 pass. Observed in a running shard:
  `[PrototypeInfo orcishnecromancer` printed the definition line and
  `Tribe 'Orc' (from the definition).` The compiled-class path, the base-class
  fallback and the temporary instance's delete have not been observed.

## Known gaps

- Runtime consumption is the proof-of-concept spawn path (`DefinitionSpawner`
  behind the Lab button, `[PrototypeSpawn` and `[JAddMob`) plus `JsonSpawnerEngine`,
  where a spawn node template may now be a definition id for creatures and items.
  Encounters and the spawn database are still edited independently, so the two
  stores can drift.
- Build-pass nodes win over a same-field `overrides` entry, since the graph is
  applied second.
- Item definitions have no event binding yet: death and double-click are
  observed on `Mobile`, so an `event.onDoubleClick` on an item never fires.
  `ApplyItem` exists but item graphs rarely need it.
- `flow.foreach` needs an enumerable, and only `creature.group` produces one;
  there is no generic list node yet.
- Declarative nodes reached from an event chain run *again*, so wiring
  `onDeath -> loot.pack` adds a second batch after the corpse was made.
- `item.artifact`, `armor.config`, `world.trap` and `world.sign` set whichever
  property the type exposes and warn when it does not; they are best-effort
  rather than schema-checked, and the editor does not validate them.
- Think is a fixed interval per attachment with no throttling across creatures.
- Capabilities are id-only; the parameter schema (threshold, cooldown, radius,
  damage, message, particles) is not implemented.
- Reference checks run on save and on registry load, but a class deleted after a
  definition was saved is only reported by `[ContentRegistry validate`; spawning
  still fails at resolution time.
- Node property schemas are declared only for `creature.spawn`, `flow.branch`,
  `flow.chance`, `flow.delay`, `value.random` and `value.constant`, so an unknown
  property on any other node is not reported.
- `FindDependants` prefers the content graph and falls back to matching the id as
  raw text, which can still report a false reference if the id appears as an
  unrelated value and the graph has no entry.
- Property reads instantiate types; classes with side-effecting constructors may
  create transient objects. `[PrototypeInfo` builds one temporary creature to
  report a tribe and deletes it in a `finally`, so a heavy constructor is
  reported as an unknown group rather than taking the command down. The `Mobile`
  constructor registers that instance with `World` and `Delete()` removes it, so
  a report that lands during a save queues behind the save.
- `*.json` is git-ignored (`.gitignore:56`), so `Encyclopedia/*.json` is
  unversioned until an ignore exception is added.
- `PrototypeVendor` stock is instance data applied at spawn: editing a
  definition only restocks *future* vendors, not the ones already standing in
  the world.
- `[VendorStock` cannot set a display name or hue per shelf, has no stack or
  exclusion options on the sell side, and `remove` is the only way to change
  an entry once added.
- `event.onProximity` always speaks publicly; there is no private variant, no
  emote/label message type, and staff above `Player` never trigger it. Its
  cooldown table lives on the attachment and is pruned at 128 movers.
- Quest NPCs are not part of this framework. `PrototypeQuester` and
  `PrototypeQuest` live in `Scripts/Crucible/Frameworks/Quests/` and are
  documented in `Documentation/Engineering/quest-engine.md`; a creature definition can
  spawn one by using `PrototypeQuester` as its base type and setting `QuestIds`
  in `overrides`. The engine exists because quest identity is `GetType()`
  throughout (`QuestHelper.InProgress`, `CanOffer`, `DoneQuests`),
  `QuestHelper.RandomQuest` constructs through `Activator.CreateInstance(type)`
  with no arguments, and `BaseQuest.Serialize` stores no objective list, so a
  quest's constructor must rebuild the objectives it will deserialize.
- `ability.*` cooldowns live on the attachment in memory only, so a shard
  restart makes an ability ready again. `ability.summonAdds` matches its `cap`
  by class name or by `PrototypeAttachment.DefinitionId`, so a
  definition-backed add counts once its own definition id is in `types`; two
  definitions sharing a class still count separately unless both ids are listed.
- Crafting a definition whose `baseType` already acts on think (`LordSoth`, for
  one) and adding the same ability as a graph node runs it twice. The graph is
  the second trigger, not a replacement for the compiled class.
- A `unique` definition can still be duplicated by hand: the Lab's spawn button
  and `[PrototypeSpawn` do not consult the flag, and the next world load adopts
  the first instance it finds and leaves the others alone.
- The unique respawn is driven by death only. A unique creature that is deleted,
  or lost to a crash before a save, is not replaced until the next world load,
  and a pending `uniqueDelay` timer is runtime-only, so a restart during the
  delay spawns the replacement immediately.
- `uniqueDelay` is whole seconds: no time-of-day window, no per-facet point, and
  no announcement when the unique appears.

## Next steps

1. Project the spawn database from authored definitions instead of maintaining
  `Spawns/all_spawns.json` by hand, so a definition change is the only edit.
2. Capability parameters: name+version registry, parameter schema in the
  definition, serialized grant record with the chosen cooldown semantics.
3. Suppression and capability application at spawn time, verified in-world;
   then exercise one graph event (death, think, double-click) in a live shard.
4. Importer: generate definitions from the existing creature classes and spawn
  nodes so the encyclopedia starts populated and the schema is proven against
  real content.
5. A name and hue field per vendor line, and a catalogue summary in the Lab so
  an author can read the stock without spawning the merchant.
