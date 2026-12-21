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
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeGraph.cs` | Graph parse, build pass and event interpreter; `NodeIds` and `VerifyRegistry` compare that id list with the ledger |
| `Scripts/Crucible/Frameworks/Definitions/NodeContentSource.cs` | The node ledger: every node's id, title, pins, properties, labels and defaults |
| `Server/Crucible/Frameworks/Definitions/NodeModel.cs` | `NodeDescriptor`, `NodePinDescriptor`, `NodePropertyDescriptor` and their types |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeGraphAttachment.cs` | Binds every event node - death, think, double-click, proximity and the three combat events; owns the think timer |
| `Scripts/Crucible/Frameworks/Prototyping/UniqueSpawns.cs` | Keeps one instance of a `unique` definition alive: spawned at world load, replaced after death or delete, extra copies removed |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeVendor.cs` | Data-driven vendor: buy/sell catalogue lives on the instance and is serialized |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeVendorCommands.cs` | `[VendorStock` editor for that catalogue |
| `Scripts/Crucible/Frameworks/Prototyping/CrucibleFireField.cs` | Unsaved line of fire tiles for `world.fireField` and `ability.fireColumn` |
| `Scripts/Crucible/Frameworks/Prototyping/CrucibleDamageRegion.cs` | Timed damage rectangle for `region.damage` |
| `Scripts/Crucible/Frameworks/Prototyping/CrucibleMeteorShower.cs` | Timed meteor strike sequence for `ability.meteorShower` |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeAttachment.cs` | Serialized provenance (definition id and name) on a spawned instance |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeCommands.cs` | `[PrototypeSpawn` and `[PrototypeInfo` at GameMaster |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Routes `/prototyping-lab`, Seer-only access |
| `Server/Crucible/Core/ContentAudit.cs` | Revision tokens, previous-version snapshots and the audit line for every content save |
| `Encyclopedia/creatures/<id>.json`, `Encyclopedia/items/<id>.json` | One file per definition (created on first save), in the folder its `kind` names. `Encyclopedia/quests/` holds quests and `Encyclopedia/events/` events. A document still flat in `Encyclopedia/` is read (`DefinitionSpawner.FindFile`) and moves into its folder on the next save |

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
  `00:03:00`). Only names on `PrototypeApi`'s curated safe-override list are
  accepted: identity, health and stat seeds, damage, resist seeds, `QuestIds`,
  basic item fields, and the item attribute groups `Attributes`,
  `WeaponAttributes`, `ArmorAttributes`, `SkillBonuses` and
  `AosElementDamages`. Anything else is refused at save and skipped with a
  warning at spawn.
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
- **Behaviour graph**: the palette is read from `/api/proto/nodes` when the page
  opens, so it lists exactly the nodes the shard can execute - 53 ids across
  Events / Creatures / Items / Abilities / Stats / Equipment / Loot / Vendors /
  World / Flow / Values - with pan, wheel zoom, draggable nodes, exec/data pins,
  drag-to-wire and node delete. New nodes go to a free grid slot near the viewport
  centre, dragging refuses a position that overlaps another node, and a loaded
  definition with missing or overlapping `x`/`y` values is spread onto free grid
  slots before it is shown. Saving writes the resulting `x`/`y` back. The page
  holds no node table of its own; see **Node registry**.
- **Typed data pins**: refs carry a kind (`corpse`, `mobile`, `creature`) and
  `connect()` refuses a mismatch, e.g. corpse into a creature input. Pins
  without a kind stay wildcards. `event.onDeath` exposes Exec, Corpse, Killer
  **and Creature**, so a death-time node can bind the dying creature itself
  instead of the corpse. Selecting a node
  switches the right panel to that node's inspector; deselecting returns to the
  definition.
- **Toolbar**: kind, name, New, Save, Export JSON, and a list of saved
  definitions to load.

### Node registry

One C# ledger describes every node; nothing else does.

- `NodeContentSource.Contribute` registers one `NodeDescriptor` per id with
  `.WithTitle`, `.In` / `.Out` pins, `.Field`, `.Choice`, `.ChoiceFrom` and
  `.Table`. A descriptor carries the category, a one-line description, the
  build-pass flag (`declarative`), every pin (side, index, kind) and every
  property (name, label, type, default, required, options or a shared
  vocabulary name).
- Pin side is explicit: `NodePinDirection.Input` / `Output`, with `Kind`
  carrying `exec`, `ref`, `corpse`, `mobile`, `creature`, `number` or `bool`.
  The enum used to hold `Exec`/`Data` instead, which conflated what a pin
  carries with which side of the node it sits on, so the API could not tell
  the editor where to draw it.
- `GET /api/proto/nodes` returns the ledger: `title`, `category`,
  `description`, `declarative`, `pins[]`, `properties[]` with `label`,
  `type`, `required`, `defaultValue`, `source`, `options` and `columns`, and a
  `coverage` block. `type` names the widget - `text`, `number`, `bool`,
  `select`, `rows`, `textarea`, `creature`, `item` - so the page maps a type to
  a control and never to a node id.
- The page turns each descriptor into a palette entry, a node header and the
  inspector rows. `value.constant` and every future node need no page change.
- `PrototypeApi.Validate` checks a saved node against its descriptor: an unknown
  property, a missing required value and a value of the wrong shape are save
  errors. Every descriptor is a closed schema, including the event nodes that
  take no properties: a prop on `event.onDeath` or `flow.foreach` is an error.
  `ability.summonUndead` declares the same eight fields as `ability.summonAdds`.
- Eight choices read a shared vocabulary - `SKILLS`, `SLAYERS`, `AI_TYPES`,
  `FIGHT_MODES`, `LOOT_PACKS`, `RESISTANCES`, `MOUNTS` and `LAYERS` - through
  `source`. The lists live in `NodeContentSource` beside the descriptors;
  `FillVocabulary` copies them into the registered property's `options` before
  the API serves the ledger, so save validation checks `Choice` values and table
  cells (a skill row, a resistance row, an equipment layer row) against the same
  lists the page draws. `MOUNTS` is built by reflection from the loaded
  `BaseMount` and `EtherealMount` types (concrete, public, parameterless
  constructor), so the `creature.mount` dropdown offers every compiled mount.
  `LAYERS` is the `Layer` enum from `Layer.FirstValid` to `Layer.LastUserValid`
  without the `FirstValid` / `LastUserValid` alias names, so table rows offer
  every wearable layer and never backpack, mount, bank or vendor layers. In the
  Lab, a table column whose type is `select` draws a dropdown, matching the
  validator. A type field (`NodePropertyType.Item` / `Creature`) is also checked
  at save: the value must be a compiled class of that kind or a definition id of
  that kind.
- `NodeRegistry.ValidateNode` reports an undeclared property as an `Error`; the
  earlier warning escaped the check when a descriptor declared no properties.
- `PrototypeGraph.NodeIds` is the executor's list. `VerifyRegistry()` compares
  it with the ledger in both directions - "Implementation exists without a
  descriptor" and "Descriptor exists without an implementation" - and runs
  from `PrototypeCommands.Initialize` once the registry is built and on every
  `/api/proto/nodes` request. Its result is the `coverage` block the page
  shows. It reports instead of throwing, because a palette mismatch must not
  stop a live world.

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
| `creature.ai` | `AI`, `FightMode` and `RangePerception` from the `aiType`, `fightMode` and `perception` props; build pass since 2026-12-20 (it was event-only and did not apply to the definition itself) |
| `creature.identity` | name, title, body, hue |
| `creature.taming` | `Tamable`, `ControlSlots` |
| `creature.tribe` | `TribeOverride` from the group name; empty keeps the compiled tribe |
| `creature.faction` | `FactionAllegiance` from the `faction` choice (`None` clears it); serialized with the creature at save version 34 |
| `creature.mount` | Mounts the creature on the mount chosen from the `MOUNTS` dropdown (a `BaseMount` or `EtherealMount` type, set through `Rider`); needs a human or elf body (`Body.IsHuman` and not `Body.IsGargoyle`), so a `creature.identity` node that changes the body must run first; warns when the creature is already mounted |
| `creature.equipment` | Wears the rows of `items` (`layer`, `type`, `hue`): creates each item, sets its layer (the row's `Layer` choice, or the item's own layer when empty) and hue, removes any item already on that layer, equips it with `EquipItem`, then sets `LootType.Blessed` on every worn item in a user-valid layer - both the node's items and any base-class gear - so the clothing is blessed and non-lootable. An item with no wearable layer, or one that cannot be equipped, warns and is deleted |
| `loot.pack` | pack generated into the backpack at death stage |
| `loot.item` | item rolled into the backpack (chance, min-max amount) |
| `loot.gold` | `Gold` rolled into the backpack |
| `vendor.catalogue` | A whole `PrototypeVendor` catalogue: a table of stock lines (type, price, restock, stack) and a table of buy-backs |

**Event pass** - `event.onDeath`, `event.onThink`, `event.onDoubleClick`,
`event.onProximity`, `event.onDamaged`, `event.onSpellDamaged` and
`event.onGaveMelee` start an exec chain when the event fires. Every node works
in a chain:

| Family | Nodes | Behaviour |
| --- | --- | --- |
| Events | `onDeath`, `onThink`, `onDoubleClick`, `onProximity`, `onDamaged`, `onSpellDamaged`, `onGaveMelee` | Seed Corpse/Killer/Creature, Self, User/Mover, Attacker/Damage or Target, then follow exec pin 0; `onProximity` also says one of its own lines |
| Creatures | `creature.spawn`, `creature.group` | Create a class or definition id and place it near the subject; the creature(s) become the output ref and `Current` |
| | `creature.identity`, `creature.taming`, `creature.tribe`, `creature.faction` | Same as the build pass, but on the wired target |
| Items | `item.create`, `item.resource` | Type, amount, hue, name; `item.create` also chooses where it lands, within three tiles or in the corpse |
| | `item.container`, `item.fill` | Container creation and chance/min-max content |
| | `item.give`, `item.equip` | Backpack/bank, or `EquipItem` |
| | `item.artifact` | Sets `ArtifactRarity` (or `Rarity`) when the item has one; warns when the type exposes neither |
| Stats | `creature.stats`, `creature.skills`, `creature.resist` | Same setters as the build pass; `creature.ai` moved to the build pass |
| Equipment | `weapon.config`, `armor.config` | `MinimumDamage`/`MaximumDamage`, `Skill` and `Slayer` on a `BaseWeapon`; `BaseArmorRating` and durability on a `BaseArmor` |
| Loot | `loot.pack`, `loot.item`, `loot.gold` | Against the wired creature, or the current one |
| Abilities | `ability.castSpell`, `ability.powerWordKill`, `ability.summonAdds`, `ability.fireColumn`, `ability.meteorShower`, `ability.gaze`, `ability.statusEffect` | Cast one named spell as the creature, plus boss abilities lifted from the bosses: a radius kill with FX, a summon of any creature pool, the Stygian Dragon's lava line and meteor shower, and Medusa's petrifying gaze, plus the timed conditions (paralyze, freeze, poison) the spells and fields apply. See **Abilities** below. |
| World | `world.door`, `world.trap`, `world.sign`, `world.fireField`, `world.teleport`, `region.damage` | `BaseDoor` (locked, key value), `BaseTrap` (damage, passive, reset; warns when the trap type has no writable property), sign type and text (falls back to `Name`), a line of unsaved fire tiles (`CrucibleFireField`) that burn once a second then delete themselves, `MoveToWorld` to a fixed point, and a timed damage rectangle (`CrucibleDamageRegion`) |
| Flow | `flow.branch`, `flow.delay`, `flow.chance`, `flow.foreach` | True/False pins, `Timer.DelayCall` continuation (never under one second), percent gate, Body/Done over an enumerable |
| Values | `value.random`, `value.constant`, `value.list` | Pure; `value.list` turns lines of text into a list for `flow.foreach` or another list input |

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

Three nodes, and only three. Two were extracted from
`Scripts/Custom/DeathKnight/LordSoth.cs` so the behaviour is authorable instead
of living inside one boss class; the third is the survey's first ranked
candidate. They run in the event pass only - a definition reaches them from
`event.onThink`, `event.onDeath` or `event.onDoubleClick` - and all three are
gated by a per-creature, per-node cooldown kept on `PrototypeGraphAttachment` (a
`Dictionary<string, DateTime>` saved as UTC deadlines in serialization version
1, pruned at 64 entries; expired entries are not saved and are dropped on load).

| Node | Props | Effect |
| --- | --- | --- |
| `ability.castSpell` | `spell`, `cooldown`, `hitsPercent` | Resolves the named spell through `SpellRegistry` and casts it as the creature. `FireballSpell` and `Fireball` both resolve, the second through a scan of `SpellRegistry.Types` when the full-name lookup misses. A name that does not resolve, or a cast that does not start (mana, a busy cast), warns instead of failing silently. |
| `ability.powerWordKill` | `radius`, `damageMin`, `damageMax`, `cooldown`, `hitsPercent`, `targets`, `hue`, `message` | Skips staff and, unless `targets` is `all`, non-players; sends `message` to each victim, `DoHarmful`, head particles, `Damage(RandomMinMax(min, max))`. |
| `ability.summonAdds` | `types`, `min`, `max`, `radius`, `cap`, `cooldown`, `hitsPercent`, `sound` | Raises `min`-`max` creatures from a comma list of class names and/or definition ids, sets `Team` from the summoner, gives them `Combatant`, and does nothing while `cap` matching creatures are already within 10 tiles. An empty list warns instead of summoning a default; an entry that resolves to an item or nothing is skipped. The old `ability.summonUndead` id is still accepted. |

- `hitsPercent` reproduces the pack's `Hits < 250` / `Hits < 500` guards: the
  ability only fires while the creature is below that percentage of its hits.
  `0` disables the gate.
- `types` entries go through `CreateEntity`, so an encyclopedia definition id
  works as well as a class name.
- `hue` and `sound` accept `0x` hex or decimal through `GetHue`.
- `castSpell` starts the cast and nothing more. A targeted spell asks its caster
  for a target after the cast delay, and the creature's AI supplies it on its
  next think (`MageAI.ProcessTarget`); a definition whose AI never processes a
  target leaves the cursor on the creature, so a caster wants a mage AI from
  `creature.ai`. Nothing here scales the spell: damage follows its circle, its
  formula and the caster's skills, which is what `creature.skills` is for.
- These nodes are not in `_declarative`, so placing one without wiring an event
does nothing.

Three abilities is the whole vocabulary on purpose. **`node-survey.md`** is
the survey behind that choice: it walks `Scripts/` and sorts every behavioural
mechanism into already-data-addressable (`SpecialAbility`, `WeaponAbility`,
`AreaEffect` - reached by name through `DefinitionSpawner.Apply*`), worth a node
(`ability.castSpell`, hazard tiles, gaze/status, meteor shower, fire column,
region damage, teleport), and per-boss state machine (fourteen timer-heavy boss
files that the graph cannot express yet). Read it before adding an ability node:
the most common mistake is wrapping a registry that definitions can already
reach.

### Damage and melee events

Three event nodes observe combat the graph does not own, through hooks added
beside the engine's own virtuals:

| Node | Raised from | Pins |
| --- | --- | --- |
| `event.onDamaged` | `Mobile.Damage`, right after `OnDamage(amount, from, willKill)`, so every source counts: a weapon, a spell, poison, a field, a trap | Attacker (can be null), Damage, Creature |
| `event.onSpellDamaged` | Every place `SpellHelper.Damage` calls `BaseCreature.OnDamagedBySpell`: the instant path in both overloads, and `SpellDamageTimerAOS` | Caster, Damage, Creature |
| `event.onGaveMelee` | `BaseWeapon.OnHit`, beside `BaseCreature.OnGaveMeleeAttack` | Target |

- The hooks are `EventSink.MobileDamaged`, `MobileSpellDamaged` and
  `MobileGaveMelee`. They fire for every mobile in the world, so each handler
  leaves after one dictionary lookup when the mobile carries no graph;
  `PrototypeGraphEvents` reads its own registry, which `OnAttach` fills.
- `Damage` is the number the engine raised, before the target's own modifiers,
  not the hit points the mobile lost. A field that ticks every second raises
  `event.onDamaged` every tick, so a reactive chain has to gate itself with
  `flow.chance`, a cooldown, or `hitsPercent`.
- `onSpellDamaged` mirrors the engine exactly. The plain `SpellDamageTimer`
  damages without calling `OnDamagedBySpell`, so that path raises only
  `onDamaged`.
- `onGaveMelee` fires for the creature that swung, so its graph is the
  attacker's and the defender is the pin. A player's swing raises the hook too
  and is ignored, because a player carries no graph.
- A fatal hit raises `onDamaged` first and `onDeath` after the kill, so a
  chain that must run once per death belongs on `onDeath`, not on
  `onDamaged`.
- **A chain cannot re-enter itself through damage.** Damage raised inside a
  chain starts a brand new `GraphContext`, so `MaxChainSteps` cannot see the
  loop: the new context begins at step 0, and a chain that damages its own
  creature would recurse until the stack died. `PrototypeGraphAttachment`
  therefore runs one chain at a time: a combat event (`onDamaged`,
  `onSpellDamaged`, `onGaveMelee`) raised while that attachment's own chain is
  still running is skipped, and the skip is reported on the console rather
  than at detail level: the first one prints at once, later ones are batched
  into one line per five seconds with a count, so a fight does not print a line
  per hit. The line is
  `[Definition] <id>: event.onDamaged skipped; the chain that caused it is
  still running.` Two creatures that
  answer each other's damage are covered by the same rule, because each raise
  arrives while its own chain runs. Death, think, double-click and proximity
  are not gated, because they cannot loop through damage. Chains can still
  nest across creatures (A damages B, B's chain damages C), so a static depth
  cap of 32 stops that with one console line. The guard is in memory only, so
  restarts and unloads need nothing.
- **A delayed step is a new event, not part of the chain that scheduled it.**
  `flow.delay` hands its output to `Timer.DelayCall`, which runs after the
  current chain has ended, so the guard is already released and a zero delay
  would turn a self-damaging chain into a loop that runs once per timer tick,
  with a fresh `GraphContext` each time. The delay therefore has a floor of one
  second (`PrototypeGraph.MinDelaySeconds`), the same floor `event.onThink`
  applies. The floor bounds the rate; it does not stop the repetition, so a
  chain that damages its own creature through a delay keeps going once a second
  until the creature dies or the definition changes.
- Raising from `Mobile.Damage` rather than from `OnDamage` overrides was the
  decision: six dozen classes override `OnDamage` and some do not call the
  base, so a hook there would miss exactly the creatures with custom damage
  code. `Damage` is the one method every source passes through.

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
| `GET /api/proto/query?kind=&origin=&q=&references=&relation=&source=&limit=` | One read across every descriptor, with optional type-catalog inclusion |
| `GET /api/proto/impact?id=&depth=` | Every dependant within `depth` levels (default 4, max 8, at most 500), with field and relation |
| `GET /api/proto/properties?type=X` | Property groups for a base type, with the value a fresh instance carries and the abilities its constructor grants |
| `GET /api/proto/entries` | Saved definitions with name, kind, base type, capability count. Quest documents are left out |
| `GET /api/proto/entry?id=` | Full definition document |
| `POST /api/proto/entry` | Validate and save (atomic temp-file write); reference `warnings` come back in the response |
| `POST /api/proto/delete?id=` | Delete, refusing while the content graph or another definition references it |
| `GET /api/proto/export?id=` | Download the JSON |
| `POST /api/proto/spawn?id=` | Instantiate a creature or item definition in the world (proof of concept; needs an online character or coordinates) |

`[PrototypeSpawn <id> [x y [z]] [map]` (GameMaster) is the client-side
counterpart to the spawn route; both go through `DefinitionSpawner`.

The spawn route needs a place. It stands the creature beside the online
character of the signed-in account, or at `x` / `y` / `z` / `map` when the query
gives them. With neither it answers **400** and says so. It used to fall back to
Felucca 0,0, where the creature was invisible and unreachable and the spawn
looked like a silent failure.
`[PrototypeInfo <template>` answers the other half of the question - whether a
spawn template resolves to an encyclopedia definition or to a compiled class -
so a spawner entry can be checked without looking in `Encyclopedia/`. It also
prints the opposition group the creature ends up in: the document's
`overrides.TribeOverride`, a `creature.tribe` node's `group` in document order,
or the base class's own `Tribe`, read from one temporary instance that is deleted
at once. `TribeDeclaration` reads the document; `tribes.md` owns the group
model.

`[Add`, `[Tile`, `[Outline` and their `RXYZ` / `XYZ` / `Z` / `Avg` forms share
one walker, `Add.Walk`, and one placement rule, `Add.Place`. `Add.Build` hands
`Walk` a factory that builds a compiled class; `AddDefinition` hands it a factory
that builds from a definition. `Walk` owns the box, the border (`outline`), the
map average Z, the pack list and the serial log; `Place` owns "into the pack when
there is one, otherwise on the ground". A change to any of those is one edit, in
one method, and `Tile` needed no second command.
Only `[AddToPack` and `[AddToCont` pass a pack list: `AddToPackCommand` collects
a `List<Container>` and calls `Add.Invoke` with it. `[Add` cannot, because
`Add.AddTarget` turns the target into a bare point and calls `Invoke` with
`packs` null - aimed at a container it places the object on the ground where the
container stands, for an item and a mobile alike. That is also why `Place` sends
a mobile to the ground even when a pack list exists: a mobile has no container
placement here.
`Add.Invoke` falls through to the encyclopedia only when
`ScriptCompiler.FindTypeByName` finds no entity, so a compiled class always wins.
`AddDefinition` asks `DefinitionSpawner.TryFind` first, which only checks that the
file exists, so a name that is neither class nor definition builds nothing and
`Invoke` reports "No type with that name was found." The count in the message is
the number of objects actually placed, not the size of the box.
`AddCommand.ValidateArgs` had its own type gate and answered "No type with that
name was found." before `Invoke` ran; it now also accepts a name that
`DefinitionSpawner.TryFind` resolves, so a rejected request builds nothing.
`set ...` does not apply to a definition and is refused with a note.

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
- `PrototypeApi.IsSafeOverride` checks a curated list in `PrototypeApi`
  (`SafeOverrides` for top-level names, `SafeOverrideGroups` for one dotted
  level). `Validate` refuses an unlisted override with
  `Property '<name>' is not in the safe override list.`, and
  `DefinitionSpawner.ApplyOverrides` skips the same key with a warning. The list
  covers identity and display fields (`Name`, `Title`, `TribeOverride`,
  `AI`, `CorpseNameOverride`, `BodyValue`, `Female`, `Hue`, `NameHue`), stats (`Hits`, `Stam`, `Mana`,
  `HitsMaxSeed`, `StamMaxSeed`, `ManaMaxSeed`, `Str`, `Dex`, `Int`, `Karma`,
  `Fame`, `VirtualArmor`), damage and resists (`DamageMin`, `DamageMax`,
  `PhysicalResistanceSeed`, `FireResistSeed`, `ColdResistSeed`,
  `PoisonResistSeed`, `EnergyResistSeed`, `ChaosDamage`, `PoisonDamage`),
  `QuestIds`, basic item fields (`Amount`, `Weight`, `LootType`, `ItemID`,
  `Stackable`, `QuestItem`) and the groups `Attributes`, `WeaponAttributes`,
  `ArmorAttributes`, `SkillBonuses`, `AosElementDamages`. Graph property nodes
  and JSON spawn entries are not filtered by this list; they set fixed names
  from their own props. `TribeOverride` was added to `SafeOverrides` on
  2026-12-20 so a definition's `overrides` can set the tribe; before that a
  Tribe Lab save was refused with `Property 'TribeOverride' is not in the safe
  override list.` even though the tribes page documented the key. `AI` is accepted
  the same way, so `"AI": "AI_TribeHealer"` picks the tribe healer AI (`tribes.md`).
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
  a random valid point on a random listed facet. If the save holds more than one
  copy of the same definition, the extra copies are deleted with a console line,
  so an older save with duplicates ends with one instance.
- On `EventSink.MobileDeath` or `EventSink.MobileDeleted` the instance this
  system owns is cleared and, after `uniqueDelay` seconds, another is spawned.
  A death deletes a non-player mobile before `MobileDeath` is raised, so
  whichever event arrives first clears the live entry and the other one does
  nothing. The replacement always waits for the next timer tick, even with a
  zero delay. The definition is re-read then, so an edited facet list or delay
  applies to the next appearance rather than the one that just died.
- Placement uses `Map.GetRandomSpawnPoint` inside the facet's bounds, rejecting
  water (`Spawner.IsValidWater`) and tiles `CanSpawnMobile` refuses, for up to
  200 attempts. Finding no valid point is a console line, not a silent nothing.
- A spawn while an instance already exists is refused. `DefinitionSpawner`
  checks `UniqueSpawns.IsUnique` and `UniqueSpawns.TryGetExisting` in both
  `Spawn` (the Lab route, `[PrototypeSpawn` and quest ambush) and
  `TryCreateDefinitionEntity` (JSON spawn nodes and event placements); the
  error names the existing serial. `UniqueSpawns` passes `allowUnique: true`
  only for its own world-load and replacement spawn. The check searches the
  live table and the world's mobiles by `PrototypeAttachment.DefinitionId`, so
  a hand-made copy from before the guard also blocks a new one.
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
  definition's `vendor.catalogue` node, read through
  `DefinitionSpawner.FindFile`, so from whatever folder the document is in.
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

### One folder per kind, not one flat folder

Creatures, items and quests all sat flat in `Encyclopedia/`, so the folder was a
mixed list and every reader had to open a document to learn what it was. Events
had already taken a subfolder. Every kind that has a writer now has a folder of
its own - `creatures/`, `items/`, `quests/` and `events/` - and
`DefinitionSpawner` owns the rule in `FolderForKind`, `KindDirectory`,
`DocumentDirectories`, `DocumentFiles` and `FindFile`.

Only the kinds with a writer get a folder. Encounters have no editor yet, so
there is no `encounters/` folder, and the Lab's kind menu offers only **Creature**
and **Item**: `PrototypeApi.Kinds` refuses anything else, so a document of
another kind cannot be saved into a folder that nothing reads.

`DocumentFiles` reads the kind folders and then `Encyclopedia/` itself, so a
document written before the split still loads, and one id that exists in two
places resolves to the kind folder. A save writes to the kind folder and deletes
the older flat copy, so the layout heals one document at a time instead of
needing a migration step.

Rejected alternatives:

- **One flat folder, filtered by `kind` in every reader.** Every reader already
did that, and every new reader had to remember to. The folder is the cheapest
place to put the rule.
- **No legacy read.** The Linux box was pulled with the old layout, so its flat
  files would have stopped resolving, silently. Reading the flat folder costs
  one extra directory check per lookup.
- **A migration script.** It would have to run on every machine and cannot run
  while the shard is up; the save path already rewrites a document, so it can
  move it at the same time.

`events/` is left out of `DocumentDirectories()` on purpose: the event engine
owns that folder and its documents are not definitions.

### One ledger, not three

Node metadata used to live in three places: the `Execute` switch in
`PrototypeGraph`, the `NodeContentSource` ledger and a `NODE_SPECS` table inside
`prototyping-lab.html`. Adding one node was a three-file edit. A property the
executor ignored was saved in silence, the page could offer a node the executor
did not run, and only six nodes declared enough for a check.

The descriptor now owns the title, category, pins, properties, labels, defaults
and options. The API serves it and the page renders from it.

Rejected alternatives:

- **Keep the page table and test the two lists against each other.** That treats
  duplication as a test instead of removing it, and still costs two edits per
  node.
- **Generate the page table at build time.** A generated file in the page is a
  second copy that goes stale whenever the shard is not rebuilt.
- **Fail the build on a mismatch.** The executor and the ledger sit in
  different assemblies, so the comparison can only run at startup. Startup
  reports the mismatch and keeps running; a live world is not worth stopping
  over a palette entry.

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

### Death arrives after the creature is deleted

`EventSink.MobileDeath` fires at the end of `Mobile.Kill`, after `OnDeath` and
after the corpse exists - and by then the creature is flagged `Deleted`.
`XmlAttach.FindAttachments` returns `null` for a deleted object, so a graph
looked up through it found nothing at the one moment it mattered: the death
chain of a spawned creature never ran, silently, while the attachment was still
in XmlAttach's table (`HasAttachments` confirmed it).

`PrototypeGraphEvents` now keeps its own `Dictionary<Mobile,
PrototypeGraphAttachment>`, filled in `PrototypeGraphAttachment.OnAttach` and
emptied in `OnDelete`, so an attachment restored from a save is in it too.
XmlAttach still owns storage and serialisation; the registry is only the lookup.
`Run` also allows a deleted subject when a corpse is present, and `Place`
anchors on `context.Corpse`, because a deleted creature has no map - without
that the item was moved to Felucca 0,0.

Rejected: attaching the graph to the corpse instead. The corpse is an `Item`
made by the kill, and item graphs have no event binding.

### Mirror Image is the spell, and there is no sequence node

Decided 2026-12-12, at the author's request, after the survey's ranked list was
built out.

`ability.mirrorImage` (survey #8) is **not** a node. Travesty's `OnDamage`
(`Scripts/Mobiles/Bosses/Travesty.cs:121-128`) rolls 10 %, then casts
`Spells.Ninjitsu.MirrorImage` on itself. `ability.castSpell` casts that spell on a
creature already, so a definition writes `event.onDamaged -> flow.chance ->
ability.castSpell` with `spell: MirrorImage` and gets relatively the same
behaviour. What the composition does not copy is the random 20-45 s gap; the node
takes one cooldown number.

The sequence/phase primitive (survey #9) is **left alone by decision**. The
survey's reasons stand: `flow.delay` carries no state between steps,
`TryCooldown` has no group key, and the fourteen timer-heavy bosses need both.
Nothing is scheduled for it, and no boss behaviour is blocked by its absence
that a definition could not approximate.

## Verification

- **Graph node spacing and overlap guard, 2026-12-19.** Twelve saved creature
  definitions under `Encyclopedia/creatures/` had nodes with no `x`/`y`, so the
  Lab loaded every node on `0,0` and only the top one was clickable. Those 12
  files now carry grid positions (`x` 60 / 348, `y` 50 / 210 / 370, two
  columns), and `prototyping-lab.html` now normalises loaded positions, places
  palette additions in a free grid slot at the visible top-left and refuses
  overlapping drag moves.
  The page's two inline scripts passed a Bun `new Function` parse. In headless
  Edge, signed in as a Seer against the running shard at
  `https://127.0.0.1:5001/prototyping-lab`:
  - opened `terathan-brood-mother`: all **5** nodes appeared at distinct,
    non-overlapping boxes that fit inside the canvas;
  - intercepted `GET /api/proto/entry?id=juka-warlord` and returned its three
    nodes without `x`/`y`: the page placed them at `(60,50)`, `(348,50)` and
    `(60,210)`;
  - clicked three palette entries on a new definition: **3** nodes at distinct,
    non-overlapping positions that fit inside the canvas;
  - dragged one node toward another: it stopped **20 px** short of the other
    node and did not overlap it; dragging to empty space still moved it;
  - clicked Save with `POST /api/proto/entry` intercepted: every node in the
    payload had numeric `x`/`y` values and distinct positions; no file was
    written by the test, and the page logged no runtime error.
- **Node registry unification, 2026-12-11.** `NodeModel.cs` gained the node
  title and the property label, help, options, vocabulary source and table
  columns; `NodeContentSource.cs` declared all 38 ids at that time (50 today) with pins and
  properties; `/api/proto/nodes` emits the full schema and a `coverage` block;
  `prototyping-lab.html` lost its 411-line `NODE_SPECS` table and builds the
  palette from that route. Built with the shard stopped, to the repository
  root: **0 errors, 0 warnings**.
- The same change was checked against the table it replaced. A harness called
  `NodeContentSource.Contribute` against the built `Server.dll` and
  `Scripts.dll`, then mapped the descriptors through the page's own conversion
  and compared them with the old `NODE_SPECS` table: all 37 old entries match in
  title, category, input and output count, pin type and kind, field keys, field
  types, labels and defaults. The one addition is `ability.summonUndead`, which
  the page now offers as "Summon Undead (alias)".
- The page's inline script passed a Bun parse (`bun build`) after the table was
  removed.
- **Node registry in a running shard, 2026-12-11.** Started `NexusUO.exe` from
  the repository root and read the console:
  `[ContentRegistry] 6967 descriptor(s), 25887 reference(s), 38 node(s), 0 error(s),
  0 warning(s) from 7 source(s).`, with no `[NodeRegistry]` line after it, so
  `VerifyRegistry` found no mismatch at startup.
- `GET /api/proto/nodes` without a session answered `401 {"ok":false,"error":
  "Not signed in.","login":"/login"}`, and `http://127.0.0.1:5000` answered
  `308` to HTTPS. Signed in as a Seer through `/api/auth/login` (200) and called
  the route again: **200, 27,995 bytes, `count` 38**, `coverage`
  `{"ok":true,"problems":[]}`, every node has a title, and the payload carries
  the shapes the page needs - `creature.spawn` pins `In` (input, exec), `Out`
  (output, exec) and `Creature` (output, `creature`), its four properties with
  `type` required and `count` defaulting to `1`; `creature.skills` table column
  `skill` carrying `source: "SKILLS"`; `ability.powerWordKill` `targets` with
  `options: ["players","all"]`.
- The page's own mapping functions were run against that live payload outside
  the browser: 38 specs built, with the pins, field widgets, resolved
  vocabularies and two-table vendor rows shown above.
- Save path, against the running shard:
  - a `creature.spawn` node with a misspelled `copunt` property was refused
    **400** with `Node 'n1' (creature.spawn) does not declare a property named
    'copunt'.`, and no file was written;
  - the same node without its required `type` was refused **400** with
    `needs a value for 'type'`;
  - a valid two-node definition saved **200** with a revision token;
  - deleting it without the token was refused **409** (stale revision), and
    with `X-Content-Revision` it returned **200** and removed the file.
  The test definition was `node-api-test`; it is gone, and its save left the
  usual `Saves/Crucible/history/definition/` snapshot and audit line.
- **The Lab in a browser, 2026-12-11.** The Local browser refuses the
  self-signed `Config/crucible.pfx` (`ERR_CERT_AUTHORITY_INVALID`), so the page
  was tested over plain HTTP on loopback: `HttpsPort` was set to `0` in
  `Config/Kestrel.cfg` for the test and restored afterwards, and the shard was
  restarted both times. `git status Config/Kestrel.cfg` is clean, so the file
  matches HEAD. Observed, signed in as a Seer:
  - the network log shows `GET /api/proto/nodes -> 200` and no console error;
  - the palette drew **38 buttons in 11 groups**, with the descriptors' titles
    (`Power Word Kill`, `Summon Undead (alias)`, `Spawn Creature`);
  - **Spawn Creature** drew its three pins - `In` (input, exec), `Out` (output,
    exec) and `Creature` (output, ref) - and an inspector with Creature type
    (text, bound to the creature datalist), Count `1` (number), Name override
    (text) and Hue `0` (number);
  - **Power Word Kill** drew all eight rows, `Targets` as a select of
    `players` / `all`, and the message default;
  - saving was refused with `NOT SAVED - A creature definition must inherit a
    base type.` until a base type was set, then saved.
- That first successful save showed a real bug: the toast printed
  `undefined nodes, undefined connections`, because the page read counts the
  save reply does not carry. The page now counts `state.nodes` and
  `state.connections`; re-tested, it prints `Saved "Node API UI Test" - 1 nodes,
  0 connections.`
- The two test documents (`node-api-test`, `node-api-ui-test`) were deleted
  through the API with their revision tokens; no test content remains in
  `Encyclopedia/`. Their history snapshots stay under
  `Saves/Crucible/history/definition/`.
- **Still not verified at that point:** a spawned creature or item from one of
  these definitions, and a graph event in the world. Both were exercised later
  the same day; see the graph death chain below.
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

- **Graph death chain, live shard, 2026-12-11.** The definition
  `node-spawn-test` (base `Orc`) carried `creature.identity`,
  `creature.stats` (`hits 70-90`), `loot.pack` (`Average`), `loot.gold` and
  `event.onDeath -> item.create` (`Longsword`, name "Lab Bounty Blade"). It was
  spawned with `POST /api/proto/spawn` and killed by a Seer character:
  - the corpse, its authored name, its stock loot and the gold node appeared;
    the sword did not, and nothing was printed;
  - with `[CrucibleVerbose on`, the spawn printed
    `[Graph] node-spawn-test: events bound to Orc` and the death printed
    `[Graph] death on 0x00002D32 ('Buffy Test Orc'): 0 graph attachment(s),
    deleted=True` - the attachment was there and the lookup refused the deleted
    creature;
  - after the registry, the `Run` guard and the corpse anchor, the same
    definition dropped a "Lab Bounty Blade" on the ground beside the corpse.
    The player saw it in the client.
- **`item.create` into a corpse, live shard, 2026-12-11.** `item.create` gained
  a `place` choice (`ground` or `corpse`, default `ground`), declared in
  `NodeContentSource` and read in `RunItemCreate`. When the value is `corpse`
  and `context.Corpse` is a live `Container`, the item is
  `DropItem`-ed into it; when the chain has no corpse, `Warn` reports the
  fallback and the item goes on the ground instead of being lost. Built with the
  shard stopped: **0 errors, 0 warnings**.
- The definition `node-corpse-test` (base `Orc`, `event.onDeath -> item.create`,
  `Longsword`, name "Corpse Blade", hue 33, `place: corpse`) saved **200**
  through `POST /api/proto/entry`, so the new property passes save validation.
  It spawned as serial 11589 at 3503,2571 Trammel and a Seer character killed
  it. Opening the corpse showed **Corpse Blade** inside it - "Weight: 7 Stones,
  Weapon Damage 14 - 18" - with nothing on the ground beside the body.
  `node-corpse-test` is kept in `Encyclopedia/` on the author's request as a
  working example of a corpse drop.
- The earlier test definition `node-spawn-test` was deleted through the API with
  its revision token, and the orcs it spawned were killed and their corpses left
  to decay.
- **Definitions through `[Add` and `[Tile`, 2026-12-11.** Built with the shard
  stopped: **0 errors, 0 warnings**. In the live shard a Seer typed
  `[add node-corpse-test` and got the definition's orc at the target, and
  `[tile node-corpse-test` over a 2x2 box and got a copy at each point. Before
  the `ValidateArgs` change, the same `[add` answered "No type with that name
  was found." and the definition path never ran.
- **The shared walker, live shard, 2026-12-11.** `Add.Walk` and `Add.Place`
  replaced the two copies of the box walk; the shard was rebuilt (**0 errors, 0
  warnings**) and restarted, and the command log recorded five runs by Cron949:
  `[add node-corpse-test` placed **1** object (`0x2D35`); `[tile` over a 1x10 box
  placed **10** (`0x2D36` to `0x2D7B`); `[outline` over a 34x19 box placed
  **102**, the whole border, which is `(34 + 19 - 2) * 2`, with every serial in
  the log; `[add Orc` placed **1** through the compiled-class path; and
  `[add zzznotathing` wrote its command line but no "building" line and no
  serials, so `ValidateArgs` refused it before `Invoke` ran. No exception log
  was written that day.
- **Small box, `RXYZ` form and a pack target, live shard, 2026-12-11.** Three
  more runs by Cron949, minutes after the five above:
  `[outline node-corpse-test` over a 2x2 box - the case where the border falls
  back to the whole box - placed **4** (`0x2DFA` to `0x2DFD`);
  `[OutlineRXYZ 2 0 2 2 0 node-corpse-test`, the relative-coordinate form with
  no target, placed **4** in the box it computed (`0x2DF6` to `0x2DF9`); and
  `[AddToPack ringofthecircle`, targeted at a container, put **one item** in it
  (`0x400F2BFC`), so `Place`'s pack branch also runs for a definition. The
  serial range says which branch ran: `0x2D..` is a mobile, `0x400F..` an item.
  `[AddToPack` is the only command in this family that reaches the pack branch.
- **`XYZ`, `Z` and `Avg` with a definition, live shard, 2026-12-11.** Cron949
  ran the three remaining forms straight after the runs above:
  `[TileXYZ 5450 1115 2 2 0 node-corpse-test` built a 2x2 box at fixed Z 0 and
  placed **4** (`0x2DFE` to `0x2E01`); `[TileZ 10 node-corpse-test` built a
  picked 2x2 box at fixed Z 10 and placed **4** (`0x2E02` to `0x2E05`), with the
  Z 10 shown in the "building" line; and `[TileAvg ringofthecircle`, after a
  `[M Tele` to a hill, built the box (4585, 1289, 0) to (4593, 1291, 8) - the
  corners differ by 8 Z, so it is a slope - and placed **27** rings, one for
  each tile of the 9x3 box (`0x40121CA7` to `0x40121CC1`). The Z of each point is
  not in the log, so the player looked at the result: the rings **followed the Z
  contour of the land**, which is `map.GetAverageZ` at work and not a flat Z.
- **A mobile in the pack list, live shard, 2026-12-11.** `[addtopack orc`
  logged a "building at (4597, 1284, 0)" line and one mobile serial (`0x2E07`),
  and the author saw the orc on the ground beside the character, not in a
  container. A mobile has no container placement, so `Place` uses the ground
  even when a pack list was passed.
- **Refusal for a name that is neither, 2026-12-11.** The author read the
  screen after `[add zzznotathing`: **"No type with that name was found."** It
  is the same sentence `AddCommand.ValidateArgs` sent before the definition
  fallback existed, and the log has no "building" line and no serials after the
  command, so nothing was built.
- **`[Add` aimed at a container, observed by the author, 2026-12-11.** The
  object lands on the ground at the container's spot, for an item and a mobile
  alike; only `[AddToPack` puts an item inside. This matches `AddTarget`'s
  `packs` argument being null; the check was not repeated after `Walk` was
  extracted.
- **Quest documents kept out of the Lab list, running shard, 2026-12-12.**
  `Encyclopedia/` held 14 flat documents, before the kind split: 10 `creature`,
  1 `item` and 3 `quest`
  (`circle-of-rot-1-bones`, `-2-writ`, `-3-site`). `GET /api/proto/entries`
  answered **200, 1,636 bytes, 11 entries - 10 `creature` and 1 `item`**, with no
  `"kind":"quest"` among them, so the "Load definition..." menu no longer offers
  a quest. `GET /api/quests/list` still returned the three quests, so the quest
  page is unchanged, and `/prototyping-lab` answered **200**. The menu itself was
  not opened in a browser; the list above is the payload it builds from.
- **One folder per kind, 2026-12-12.** The 14 documents were moved by hand - 10
  to `Encyclopedia/creatures/`, 1 to `Encyclopedia/items/`, 3 to
  `Encyclopedia/quests/`; the 2 event documents were already in `events/`, and
  the flat folder then held no `.json`. Built with the shard stopped: **0
  errors, 0 warnings**. Restarted, `[ContentRegistry]` reported **6885
  descriptor(s), 25203 reference(s), 49 node(s), 0 error(s), 0 warning(s)**, the
  same numbers as before the split, so no document was lost or counted twice.
  Signed in as a Seer, `GET /api/proto/entries` answered **11 entries - 10
  `creature`, 1 `item`** and `GET /api/quests/list` **3 quests**.
  - Legacy read, running shard: a creature document with a new id, placed flat
    in `Encyclopedia/`, was read by `GET /api/proto/entry?id=legacy-probe`
    (**200**, with a revision), and saving it answered **200**: the file
    appeared at `Encyclopedia/creatures/legacy-probe.json` and the flat copy was
    gone. A quest copy did the same through `/api/quests/entry` (**200**,
    `Encyclopedia/quests/legacy-quest.json`, flat copy gone). Both probes were
    deleted through the API (200); the folders then held 10 / 1 / 3 / 2 with no
    flat `.json`.
  - **Not verified:** no page was opened in a browser for this change, and
    `[PrototypeSpawn` and `[PrototypeQuest` were not run.
- **Double-run save warning, 2026-12-17.** Built with the shard stopped: 0
  errors, 0 warnings. `PrototypeApi` appends
  `PrototypeGraph.DoubleRunWarnings(root)` to the save response's `warnings`
  array; the Lab already shows that array in its status line.
  `GapFixTests.BuildPassNodeReachedFromEventIsWarned` passes: a wired
  `event.onDeath -> creature.stats` warns, while an unwired `loot.gold` does not.
  No live definition was saved through the Lab after the change; the warning
  display in a browser was not seen. (Superseded 2026-12-18: the warning became
  the save-refusing `DoubleRunErrors` check below.)
- **Graph save refusal and unique spawn guard, 2026-12-18.** Built with the
  shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; full
  `Server.Tests` run -> 150 passed, 0 failed, 0 skipped. `GapFixTests` now checks
  `DoubleRunErrors` refuses a wired `event.onDeath -> creature.stats`, and
  `UniqueFlagIsReadFromTheDefinitionFile` reads `unique: true` and `false` from
  temporary definition files. On a temporary world copy at
  `%LOCALAPPDATA%\Temp\nexusuo-p1-6-check` (ports 2594/5000, HTTPS off, agent
  and auto-save off, `Saves` copied without `Accounts`), a temporary definition
  `unique-probe` with `unique: true` was spawned once at world load:
  `[Definition] Unique 'unique-probe' spawned at (1705, 2723, 10) on Felucca.`
  Signed in as a disposable Owner, `POST /api/proto/spawn?id=unique-probe` with
  coordinates answered **400** with
  `Definition 'unique-probe' is unique and already exists in the world (serial 0xFC).`
  and the log still held one unique spawn. An ordinary definition
  (`circle-keeper`) spawned through the same route answered **200**. A
  `POST /api/proto/entry` for `gap-double-run` (`event.onDeath -> creature.stats`)
  answered **400** with
  `Node 'n2' (creature.stats) is a build-pass node reached from an event chain; ...`
  and `Encyclopedia/creatures/gap-double-run.json` was not written. The copy
  was stopped with `shutdown.request` and deleted, and the live shard was
  restarted on the workspace world. **Not verified:** `[PrototypeSpawn` in a
  client and the Lab page in a browser; both go through the same
  `DefinitionSpawner.Spawn` guard and save route tested above.
- **Not verified:** double-click, think and proximity chains after the registry
  change (they read the same table, but no run has exercised them), and the
  no-corpse fallback warning, which needs a chain that asks for a corpse outside
  a death event.
- **P1 item 6 remaining gaps, 2026-12-18.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; full `Server.Tests`
  run -> 152 passed, 0 failed, 0 skipped. New tests:
  `GapFixTests.SafeOverrideListRefusesUnlistedWritableProperties` validates a
  creature definition with `Name`, `Hits` and a refused `Blessed` override, and
  checks `IsSafeOverride` for top-level, dotted and unknown names;
  `GapFixTests.GraphAttachmentCooldownsSurviveSerialize` writes a
  `PrototypeGraphAttachment` with an active `n1` cooldown through
  `BinaryFileWriter`, reads it back through `BinaryFileReader`, and confirms
  `n1` stays on cooldown while `n2` starts. The live shard was restarted on the
  workspace world after the build.
- **Unique duplicate cleanup and deletion respawn, live check on a temporary
  copy, 2026-12-18.** A temporary world copy at
  `%LOCALAPPDATA%\Temp\nexusuo-p1-6c-check` (ports 2594/5000, HTTPS off, agent
  and auto-save off, `Saves` copied without `Accounts`, disposable Owner
  `TempOwner`) started with `unique-dup-probe` and `unique-del-probe` both set
  to `unique: false` and `uniqueDelay: 2`. Two `unique-dup-probe` copies were
  spawned through `POST /api/proto/spawn` at Felucca (1706, 2723) and
  (1706, 2721) (serials 1716 and 1718). A manual event `delete-probe` with one
  `gate` step placed `unique-del-probe` at (1706, 2723, 0) on Felucca; the
  console logged `[Events] delete-probe: opened gate 'unique-del-probe': Orc
  at (1706, 2723, 0) (Felucca)` and `Saves/Events/state.json` recorded
  `"Placed": [1721]`. The world was saved from the server console (`Save
  finished in 0.32 seconds`), the copy was stopped, both definition files were
  changed to `unique: true`, and the copy was started again.
  - **Duplicate cleanup:** world load logged exactly one removal,
    `[Definition] Unique 'unique-dup-probe': removed duplicate instance at
    (1706, 2721, 10) on Felucca.` The first copy stayed at (1706, 2723, 10).
  - **Deletion respawn:** the event resumed from saved state
    (`[Events] Resuming 'delete-probe' from 2026-12-18 09:59:51Z (1 step(s)
    already fired).`). After `POST /api/events/stop?id=delete-probe`, the log
    showed `[Events] delete-probe: stop removed 1 gate placement(s)` followed
    by `[Definition] Unique 'unique-del-probe' spawned at (5528, 2582, 1) on
    Felucca.` The delete came from `RemovePlaced` calling `Mobile.Delete`, not
    from a kill, so the `EventSink.MobileDeleted` path was exercised. A later
    `POST /api/proto/spawn?id=unique-del-probe` answered **400** with
    `Definition 'unique-del-probe' is unique and already exists in the world
    (serial 0xFC).`
  - The copy was stopped with `shutdown.request` and deleted, along with the
    temporary files; the live shard was restarted on the workspace world.
- **Not verified at runtime:** no live creature was saved and reloaded while
  an ability cooldown was running, and no API save was sent through the Lab.
  The death-triggered respawn path was not run again in the live copy check;
  the delete path above exercised the shared `Replace` helper and the
  `MobileDeleted` raise in `Mobile.Delete`.

- **Gap closure, 2026-12-19 - not yet built or tested at the time of writing.**
  `NodeContentSource` gained the six shared vocabularies filled into the
  descriptors, the `ability.summonUndead` schema, the `world.sign` `type` field
  and the `value.list` node; `PrototypeGraph` added `value.list`, strict
  property setting and the writable property names (`BaseArmorRating`,
  `MinimumDamage`/`MaximumDamage`); `PrototypeApi.Validate` now rejects unknown
  props on every node, validates vocabulary choices and table cells, and
  resolves item/creature type names; `NodeRegistry.ValidateNode` reports
  undeclared props as errors; `UniqueSpawns` persists pending respawns; and
  `orcishnecromancer`/`ubersquirrel` no longer wire build-pass nodes from an
  event chain (`ubersquirrel`'s spawn now names its own definition;
  `ragingbull`/`ubersquirrel` skill rows say `Parrying`).
  New `Server.Tests/PrototypeGapTests.cs` covers closed schemas and filled
  vocabularies, prop-less event nodes, the summon alias schema, table/type
  validation, the `value.list` doc, pending respawn round-trip, and both fixed
  creature files. **Build, tests and a live shard run are still to be done.**
- **Item double-click hook, 2026-12-19 - not yet built or tested.**
  `EventSink.ItemDoubleClick` is raised from `Mobile.Use` just before the
  item's `OnDoubleClick`, and `PrototypeGraphEvents.EnsureHooked` subscribes
  `NotifyItemDoubleClick`. `Server.Tests/RewardLockTests.cs` checks that the
  event reaches a subscriber. Item death events remain unsupported. **Build,
  tests and a live run are still to be done.**

## Known gaps

- Only `item.create` offers `place`. `item.resource` and `item.container` always
  land on the ground, and no node can target an arbitrary container yet.
- `POST /api/proto/spawn` accepts `map`, `x`, `y`, `z` and `aggro` query
  values, but the Lab's spawn button sends only `id`. With no online character
  and no coordinates the route refuses, so the Lab button still needs a
  character of the signed-in account online.
- Runtime consumption is the proof-of-concept spawn path (`DefinitionSpawner`
  behind the Lab button, `[PrototypeSpawn` and `[JAddMob`) plus `JsonSpawnerEngine`,
  where a spawn node template may now be a definition id for creatures and items.
  Encounters and the spawn database are still edited independently, so the two
  stores can drift.
- Build-pass nodes win over a same-field `overrides` entry, since the graph is
  applied second.
- **Item double-click binding is wired to the shard.** **Closed 2026-12-19:**
  `EventSink.ItemDoubleClick` is raised from `Mobile.Use` just before the
  item's `OnDoubleClick` (whatever the item class), and `PrototypeGraphEvents`
  subscribes it to `NotifyItemDoubleClick`. `PrototypeGraphAttachment` keeps
  item graphs in their own table and runs `event.onDoubleClick` with the item as
  `Current`. Item graphs still do not receive a death event.
- `value.list` turns lines or a string array into `List<string>` for
  `flow.foreach`. It carries text only; there is no typed list of mobiles or
  items yet.
- The old `orcishnecromancer` and `ubersquirrel` double-run wiring is gone:
  `orcishnecromancer` keeps its loot pack as a build-pass node and
  `ubersquirrel`'s death spawn now names the `ubersquirrel` definition, which
  rebuilds the stats, skills, AI and loot pack automatically. Save validation
  (`PrototypeGraph.DoubleRunErrors`) still refuses any new build-pass node
  reached from an event chain.
- Property setting is strict now: `SetProperty` warns on a missing or
  read-only property, the fallback pairs (`ArtifactRarity`/`Rarity`,
  `DamageLevel`/`Damage`, `Passive`/`PassivelyTriggered`,
  `ResetDelay`/`Reset`) report once when neither works, and the writable names
  are used (`BaseArmorRating`, `MinimumDamage`/`MaximumDamage`).
  `BaseTrap` exposes its trigger settings as read-only virtual overrides, so a
  `world.trap` that asks for damage, passive or reset warns unless the trap
  class adds a writable property.
- `ability.gaze` copies Medusa's gorgon-lens deflection: a worn helm, shield,
  neck or ear item with `GorgonLenseCharges` blocks the gaze at its grade's rate
  (enhanced 100 %, regular 50 %, limited 15 %), spends one charge and sends
  Medusa's own messages. A shield is a `BaseArmor` in this tree, so its
  `TwoHanded` slot is read by the armour case. One difference: Medusa sends
  "your lenses crumble" to every mobile whose charges reach zero, including one
  that never had lenses; this sends it only when a lens deflected or failed.
- `ability.gaze` still thaws its victim with a plain `Timer.DelayCall`, so it
  cannot tell a mobile it froze from one another system froze: the timer clears
  `Frozen` either way. It adds and removes `BuffIcon.MedusaStone`, as Medusa does
  for a player, but no client was online to see the icon.
- `ability.statusEffect`: the paralyze buff icon is not this node's work.
  `PlayerMobile.Paralyzed` adds and removes `BuffIcon.Paralyze` itself, so a
  paralysed player sees it the same way the spell does; `Poison`'s own timer adds
  `BuffIcon.Poison`; a plain `Freeze` shows no buff, because the shard has none
  for it. Poison still ignores the caster's Poisoning skill, and freeze does not
  stop attacks.
- `region.damage` builds a real `Region` at run time, so it is not saved and it
  loses to a higher-priority region (a town, a guard zone) in `Region.Find`: the
  constructor's scan covers whoever is already inside, but a mobile that walks in
  later depends on that region priority. Nothing removes it early except its own
  duration, which is the only handle the node gives back.
- `ability.meteorShower` fixes its victim list at the first tick, like the boss's
  version: walking out does not save you and walking in late is safe. Its fire
tiles are `CrucibleFireField`, so they stack with a fire field on the same tile.
- `ability.fireColumn` aims at the creature's `Combatant` and falls back to the way
  it faces, so a creature with no combatant lays the line in whatever direction
  its AI left it facing. It takes its tile list from `CrucibleFireField`, so the
  stacking rule above applies to it too. Its `flash` was not seen on a client:
  the probe had none.
- `world.teleport` moves the mobile and nothing else: it does not check that the
  point has a floor, does not touch the region, and does not send the teleport
  effect a spell does. `x`, `y` and `z` are world coordinates on the named facet,
  and an unknown facet name is a warning, not a save error.
- `world.fireField` has no art choice: `direction` only picks between the two
tile ids the Stygian Dragon's floor uses (`0x398C` running south, `0x3996`
running east). Fields laid on the same tile stack, and every copy burns on its
own timer, so a chain that fires twice on one spot doubles the damage there.
The tiles are never saved; a copy restored from an old save deletes itself in
`Deserialize` instead of burning forever without a timer.
- Think is a fixed interval per attachment with no throttling across creatures.
- Capabilities are id-only; the parameter schema (threshold, cooldown, radius,
  damage, message, particles) is not implemented.
- Reference checks run on save and on registry load, but a class deleted after a
  definition was saved is only reported by `[ContentRegistry validate`; spawning
  still fails at resolution time.
- Every node descriptor is a closed schema, so an unknown property is a save
  error everywhere. Seven nodes take no properties by design
  (`event.onDeath`, `event.onDoubleClick`, `event.onDamaged`,
  `event.onSpellDamaged`, `event.onGaveMelee`, `item.equip`, `flow.foreach`);
  `ability.summonUndead` now declares the same eight fields as `ability.summonAdds`.
  The eight shared vocabularies are copied into the descriptors by
  `NodeContentSource.FillVocabulary`, so choice values and table cells are
  checked at save. `MOUNTS` is generated from the compiled mount types and
  `LAYERS` from the `Layer` enum, so a new mount class or layer appears in the
  dropdown without a list edit. The page's `NODE_VOCAB` mirrors the fixed lists,
  but the Lab uses the descriptor's `options` first, so it needs no copy of
  `MOUNTS` or `LAYERS`. Table columns of type `select` now draw a `<select>`
  instead of a text input, which also turns the skill and resistance rows into
  real pickers.
- `creature.mount` mounts the NPC at spawn and does not delete the mount when
  the rider dies. The stock `BaseMount` / `MountItem` path drops the mount to
  the world on death, so a mounted NPC can leave its mount behind.
- `creature.equipment` changes only the layers named in its rows. It replaces an
  item already on a named layer and blesses every worn item, but leaves items on
  other layers alone (they are blessed too), and it does not touch pack contents.
  `LootType.Blessed` is the engine's "unstealable, unlootable" state; the node
  does not set `Insured` or `BlessedFor`, so a GM can still take the item.
- Property reads instantiate types; classes with side-effecting constructors may
  create transient objects. `[PrototypeInfo` builds one temporary creature to
  report a tribe and deletes it in a `finally`, so a heavy constructor is
  reported as an unknown group rather than taking the command down. The `Mobile`
  constructor registers that instance with `World` and `Delete()` removes it, so
  a report that lands during a save queues behind the save.
- `*.json` is git-ignored (`.gitignore:78`) with an exception for
  `Encyclopedia/**` (`.gitignore:91`), so authored definitions are tracked while
  the spawn database is not.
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
- `ability.*` cooldowns are saved on the attachment as absolute UTC deadlines
  (version 1), so a restart keeps an ability on cooldown; a shard restart while
  the clock is set back extends the deadline. Proximity cooldowns stay runtime
  only. `ability.summonAdds` matches its `cap`
  by class name or by `PrototypeAttachment.DefinitionId`, so a
  definition-backed add counts once its own definition id is in `types`; two
  definitions sharing a class still count separately unless both ids are listed.
- Crafting a definition whose `baseType` already acts on think (`LordSoth`, for
  one) and adding the same ability as a graph node runs it twice. The graph is
  the second trigger, not a replacement for the compiled class.
- A pending `uniqueDelay` timer is saved in `Saves/Crucible/unique-respawn.json`
  on each successful world save (definition id and UTC due time) and read at
  world load, so a restart during the delay waits the remaining time. A unique
  lost before a save has no pending entry and is replaced at the next load, as
  before. The file is written atomically and is never read when the file is
  missing or unreadable.
- `uniqueDelay` is whole seconds: no time-of-day window, no per-facet point, and
  no announcement when the unique appears.

- **Damage events and `ability.castSpell`, 2026-12-12.** `EventSink` gained
  `MobileDamaged`, `MobileSpellDamaged` and `MobileGaveMelee`; the raises are in
  `Mobile.Damage`, in the three `SpellHelper.Damage` sites that call
  `OnDamagedBySpell`, and in `BaseWeapon.OnHit`; `PrototypeGraph` gained four
  node ids and `PrototypeGraphAttachment` three runners and three handlers.
  Built with the shard stopped (`shutdown.request`, save then exit), to the
  repository root: **0 errors, 0 warnings** in 35.6 s. Started the shard again
  and read `[ContentRegistry] 6887 descriptor(s), 25205 reference(s), 42
  node(s), 0 error(s), 0 warning(s) from 7 source(s).` with no `[NodeRegistry]`
  line after it, so `VerifyRegistry` found no drift. Signed in as a Seer and
  read `GET /api/proto/nodes`: **200, 30,125 bytes, `count` 42,
  `coverage {"ok":true,"problems":[]}`**; `ability.castSpell` carried `spell`
  as a required text field with `cooldown` 10, `event.onDamaged` and
  `event.onSpellDamaged` carried Attacker/Caster (`mobile`), Damage (`number`)
  and Creature (`creature`), and `event.onGaveMelee` carried Target (`mobile`).
  A definition that used the new nodes (`event.onDamaged -> item.create` and
  `event.onThink -> ability.castSpell` with `spell: Heal`) saved **200** with no
  warnings and deleted **200** with its revision token, so validation reads the
  new descriptors; the file is gone and only its history snapshot remains.
- **Not verified at run time (superseded the same day; see the next block):**
  no creature was spawned, hit, or made to cast when that line was written.
- **In a running world, 2026-12-12.** A temporary probe script ran on the dev
  shard with no player online. It activated the sector around Trammel
  3503,2569 first (creatures only think in an active sector), spawned three
  definitions, and deleted them and their corpses afterwards. Two Orcs each
  carried `event.onDamaged` chains (`ability.powerWordKill` and `item.create`),
  a `event.onSpellDamaged` chain and a `event.onGaveMelee` chain, and were set
  to fight each other; a third creature carried
  `event.onThink -> ability.castSpell` with `MagicArrow`. In 40 s:
  - `event.onDamaged` created 19 items, from sword hits and from the radius
    kills the chains fired;
  - `event.onGaveMelee` created 10, one per landed melee hit in the duel;
  - `event.onSpellDamaged` created 5: one from a direct `SpellHelper.Damage`
    call and four from arrows the caster's node landed;
  - `ability.castSpell` started the cast (`state Casting`), spent mana
    (185 -> 169 -> 166) and its arrow damaged the target. A think that landed
    while a cast was running printed
    `[Definition] ability.castSpell: MagicArrow did not start (mana, a busy
    cast or a dead caster).`, so the failure path was seen too;
  - the re-entrancy guard held: the two Orcs answered damage with damage for
    the whole run, and the shard neither crashed nor looped. In that build the
    skip was a `CrucibleLog.Detail` line, so nothing was printed; the next block
    made it visible and proved it fires.
  - **The first attempt showed why the AI rule matters.** With `Mage` as the
    caster's base type the cast stayed in `Sequencing` with the cursor waiting:
    `Mage` is a town vendor (`AI_Vendor`), so no AI processed the target and no
    mana was spent. The same node on `OrcishMage` (`AI_Mage`) cast, spent mana
    and hit.
  - **Not measured:** the hook cost. No timing was taken with and without the
    three subscriptions, and no run had more than three graph creatures.
- **The guard's skip, seen on the console, 2026-12-12.** The skip is a console
  line now, not a detail line: the first prints at once, later ones are batched
  to one line per five seconds with a count. Built with the shard stopped: **0
  errors, 0 warnings**. A temporary probe spawned two Orcs that each carried
  `event.onDamaged -> ability.powerWordKill` and `-> item.create`, then damaged
  one of them once. With no verbose flag the console printed exactly:
  `[Definition] nx-probe-a: event.onDamaged skipped; the chain that caused it
  is still running.` The run made exactly **two** items, one from each chain,
  and the game thread did not stall, so the second creature's chain came back
  to the first one and was refused there. The probe and its two definitions
  were deleted afterwards, and the world was left without them.
- **Delay floor, 2026-12-12.** `flow.delay` now raises any value below one
  second to `PrototypeGraph.MinDelaySeconds` (1.0), and the descriptor's label
  reads `Seconds (minimum 1)`. Built with the shard stopped: **0 errors, 0
  warnings**; the running shard reported `42 node(s), 0 error(s)` and
  `GET /api/proto/nodes` still answers with the new label. No definition in
  `Encyclopedia/` uses `flow.delay`, so no chain was run through the floor:
  **nothing was timed at run time.**
- **Fire field in a running world, 2026-12-12.** `world.fireField` places a line
  of tiles whose item is new: `CrucibleFireField` in
  `Scripts/Crucible/Frameworks/Prototyping/`. `StygianDragon.FireField` was the
  model but it only hurts players and player-controlled pets, which is right for
  a boss and wrong for a general hazard, so the new item hurts whatever its
  owner can harm and keeps that narrow mode behind `targets: players`. Both are
  unsaved; the new one deletes itself in `Deserialize`, so a save that catches a
  field down cannot leave a silent tile burning forever.
  Built with the shard stopped (`shutdown.request`, save then exit): **0 errors,
  0 warnings** in 10.4 s. The running shard printed
  `[ContentRegistry] 6887 descriptor(s), 25205 reference(s), 43 node(s), 0
  error(s), 0 warning(s) from 7 source(s).` and no `[NodeRegistry]` line, so
  `VerifyRegistry` found no drift. Signed in as a Seer and read
  `GET /api/proto/nodes`: **200, 31,458 bytes, `count` 43,
  `coverage {"ok":true,"problems":[]}`**, with `world.fireField` in the World
  family carrying `length`, `duration`, `damageMin`, `damageMax`, a `targets`
  choice of `players`/`all`, a `direction` choice of `south`/`east` and a
  `Fields` ref output.
  A temporary probe (no player online) activated the sector around Trammel
  3499,2567 and spawned one definition: an `Orc` with 5,000 hits carrying
  `event.onThink` (3 s) -> `world.fireField` (`length` 3, `duration` 25,
  `damageMin` 2, `damageMax` 4, `targets` all). A plain `Orc` with 5,000 hits,
  frozen, stood one tile south of it, on the line. Over 24 s:
  - the field count went 6, 6, 9, 9, 12, 15, 15, 18, 21, 21, 24, 27, so the think
    node laid a new three-tile line every three seconds;
  - the standing Orc's hits fell **5000 -> 4708** (about 14 a second, more than
    one tile's 2-4 because the lines overlap), and **4656** by the last sample at
    31 s;
  - tiles began to expire after their 25 s: the count was 27 at 24 s and 24 at
    31 s, and the probe's own lookup through `GetMobilesInRange(0)` found a
    mobile on the tile it stood on;
  - the damage came from the item's timer, not from a direct call: an earlier
    probe iteration that stood the Orc one tile outside the line took no damage
    at all while the same tiles were alive.
  The probe definition and its `.json` were deleted afterwards, the tree was
  rebuilt and the shard started again: 43 nodes, no drift, no leftover tile.
  - **Not measured:** what `SpellHelper.AdjustField` does when the line lands on
    a wall or a staircase, the cost of many fields at once, and the `players`
    mode, which the run did not use (it had no player character).
  - **Not verified:** that a player standing in the field sees the same damage
    and the fire sound, and that a client renders the tiles; the probe read hits
    and item counts only.
- **Fire column and teleport in a running world, 2026-12-12.** Two more nodes
  from the survey's ranked list: `ability.fireColumn` (#6, low once the hazard
  tile existed) and `world.teleport` (half of #7). Built with the shard stopped:
  **0 errors, 0 warnings** in 11.8 s; the running shard printed
  `[ContentRegistry] 6889 descriptor(s), 25211 reference(s), 45 node(s), 0
  error(s), 0 warning(s) from 7 source(s).` with no `[NodeRegistry]` line.
  A temporary probe spawned two definitions beside a frozen `Orc` with 5,000
  hits, three tiles south of the first:
  - `nx-probe-col` (`Orc`, `event.onThink` every 4 s -> `ability.fireColumn`
    with `length` 6, `duration` 20, damage 2-4, `targets` all, `flash` on,
    `cooldown` 0) was frozen and given the target as its `Combatant`, so it
    could not walk over and hit it. Its direction read `South`, the column
    steps off its own tile first, and the target's tile carried 2, then 4, then
    6 tiles as columns piled up; the target fell **5000 -> 4887** hits in 23 s
    and 4868 at 29 s, about 5 a second from tiles alone.
  - the first attempt aimed at the wrong creature: the caster's AI picked a
    second NPC as its combatant and laid the line `Left`, away from the target,
    which took 185 damage from melee instead. Freezing the caster and moving the
    other NPC away made the tile damage the only source, and the second run is
    the one above.
  - `nx-probe-tp` (`Orc`, `event.onThink` every 2 s -> `world.teleport` with
    `map: Trammel`, 3520/2560/0) moved from 3520,2600 to **3520,2560,0** within
    the first think and stayed there, so the facet lookup, the coordinate props
    and the move all work.
  - the screen flash ran with no client in range (`GetClientsInRange` returned
    an empty set) and the shard logged no error, but **no client saw it**.
  Probe script and both definitions were deleted, the tree rebuilt, the shard
  started again: `6887 descriptor(s), 25205 reference(s), 45 node(s), 0
  error(s)`, no drift, no leftover tile, and `GET /api/proto/nodes` answered
  **200, 33,781 bytes, `count` 45** with both new ids in   the World and Abilities
  families.
- **The rest of the backlog in a running world, 2026-12-12.** Four more nodes:
  `ability.statusEffect` (#4), `ability.gaze` (#4), `ability.meteorShower` (#5)
  and `region.damage` (#7). Two new files back them: `CrucibleMeteorShower.cs`
  (the tick sequence) and `CrucibleDamageRegion.cs` (a `Region` subclass).
  Built with the shard stopped: **0 errors, 0 warnings** in 11.9 s; the running
  shard printed `[ContentRegistry] 6891 descriptor(s), 25217 reference(s), 49
  node(s), 0 error(s), 0 warning(s) from 7 source(s).` with no `[NodeRegistry]`
  line. A temporary probe spawned four casters on one sector row, each with a
  frozen `Orc` with 5,000 hits one tile away, and drove each node from
  `event.onThink`:
  - `region.damage` (4x4, 5 damage, 1 s interval, 8 s): the region count went
    0 -> **1** on the think that made it, the victim fell **5000 -> 4994 -> 4985
    -> 4976** on one-second ticks, and `regions left=0` after the 8 s, so the
    region unregistered itself;
  - `ability.meteorShower` (radius 1, 8 ticks, 100-200 damage, no fire tiles):
    the victim fell **5000 -> 4918 -> 4783 -> 4645**, one pulse per shower at the
    halfway tick;
  - `ability.statusEffect` with `paralyze` and `cooldown` 30: the victim's
    `Paralyzed` flag went False -> **True** at 3 s and 5 s -> **False** at 7 s, so
    the four seconds ran out;
  - `ability.gaze` (4 s, chance 100, `cooldown` 30): the victim's `HueMod` went
    -1 -> **737** (0x2E1) and `Frozen` true at 3 s and 5 s, then back to **-1** and
    `Frozen` false at 7 s, so the thaw ran;
  - no exception reached the console in 30 s, and the probe deleted its mobiles,
    its tiles and its region afterwards. The tree was rebuilt and the shard
    started again without the probe: `6887 descriptor(s), 25205 reference(s), 49
    node(s), 0 error(s)`, no drift, and `GET /api/proto/nodes` answered **200,
    39,005 bytes, `count` 49** with all four new ids listed.
  - **Not verified:** poison from `statusEffect`, a region inside a town, a
    meteor shower over a moving crowd, and the on-screen meteor particles and
    buff icons (no client was online).
- **Gorgon lenses and the gaze buff, 2026-12-12.** The rest of survey #4: the
  lens deflection and the stone buff. Built with the shard stopped: **0 errors, 0
  warnings**; the running shard reported 49 nodes with no drift.
  A temporary probe spawned three casters with one `Orc` victim each:
  - victim 1 wore nothing: the gaze landed, `HueMod` **737** and `Frozen` true at
    3 s and 5 s, back to **-1** and false at 7 s;
  - victim 2 wore a `PlateHelm` with `GorgonLenseCharges` 2 and
    `LenseType.Enhanced`: `HueMod` stayed **-1** while the charges fell **2 -> 1
    -> 0**, so both gazes deflected; the third gaze at 9 s landed (`HueMod` 737,
    `Frozen` true), and the victim thawed again by 13 s;
  - the paralyze victim went `Paralyzed` **True** then **False** again.
  `BuffInfo.AddBuff` on a clientless creature raised no exception, and the probe
  deleted its creatures and the helm afterwards. The tree was rebuilt and the
  shard started again: 49 nodes, no drift.
  - **Not verified:** the lens messages on screen, the stone icon on a player's
    buff bar, a lens on a neck or ear item (only the helm path was worn), and a
    limited-grade lens, whose 15 % rate would need many attempts to see.
  - **Not measured:** the cooldown path (`cooldown` was 0, so `TryCooldown`
    always allowed), a column that runs into a wall, and a teleport across
    facets.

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
6. Exercise the remaining event chains in a live shard: double-click, think and
  proximity. The palette, the inspector, the save path and the property
  refusals were seen on 2026-12-11, and the first death chain ran the same day.

## Build and test check (2026-12-20)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 285 passed, 0 failed, 0 skipped.
- `creature.faction` (`Set Faction Alignment`) was added on 2026-12-20. `PrototypeGapTests.CreatureFactionNodeIsDeclaredAndValidatesChoices` checks that the node is declared as build-pass and that `Minax` and `None` are accepted while an unknown faction is refused. Applying it at spawn was exercised in the 2026-12-20 scratch-world Ethics check: an `Orc` definition with the node set to `Shadowlords` spawned with `[PrototypeSpawn`, reported `Spawned Ethics Lab Sentry ...`, and was killed on Felucca by a True Britannians character for the 15-silver backpack share of the 30-silver reward (15 to the faction treasury); it gave no Ethic Power. Saving and reloading the aligned creature across a world save were still not exercised.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
- **Tribe healer AI, 2026-12-20.** Added `AIType.AI_TribeHealer` / `TribeHealerAI`, the `AI` safe override, `AI_TribeHealer` in `AI_TYPES` and moved `creature.ai` to the build pass (`_declarative` plus its descriptor). Built to a temp output path while the shard ran: 0 warnings, 0 errors; `PrototypeGapTests` 7 pass and `TribeDeclarationTests` pass. **Not run in the world:** no healer spawned, no heal or cure observed, and the Lab's AI picker was not opened.
- **Mount node, 2026-12-20.** Added `creature.mount` (build pass) with a `MOUNTS` choice filled from the compiled `BaseMount` and `EtherealMount` types. Built to a temp output path while the shard ran: 0 warnings, 0 errors; `PrototypeGapTests` 7 pass and `TribeDeclarationTests` pass. **Not run in the world:** no mounted NPC spawned, no mount seen, and the Lab's Mount dropdown was not opened.
- **Equipment node, 2026-12-20.** Added `creature.equipment` (build pass) with the `items` table (`layer`, `type`, `hue`), the `LAYERS` vocabulary and dropdown rendering for `select` columns in the Lab's tables. Built to a temp output path while the shard ran: 0 warnings, 0 errors; `PrototypeGapTests` 7 pass and `TribeDeclarationTests` pass. **Not run in the world:** no equipped NPC spawned, no item blessed in game, and the Lab's Worn items table was not opened in a browser.
