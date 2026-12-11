# Node and ability survey of `Scripts/`

## Why this file exists

`Documentation/Engineering/prototyping-framework.md` grew its ability set one pack at a time:
`ability.powerWordKill` and `ability.summonAdds` arrived because a DeathKnight
pack had them, not because anyone walked the tree asking what else was
extractable. This file answers that question once, before more nodes are built:
**of everything in `Scripts/`, what is behaviour that generalises, what already
is data-addressable, and what should never become a node?**

The answer changes the plan. Most boss abilities in this fork are *not* the
candidate: a large part already lives in three registries the definition system
wires by name, and a second large part is per-boss state machines that the graph
cannot express. The genuinely missing pieces are few and specific.

## Method, and what "complete" means here

`Scripts/` holds **6,213 `.cs` files**. This survey does not claim to have read
them line by line. It enumerates by *mechanism* instead, which is what matters
for node extraction:

- every base class that produces behaviour (`BaseCreature`, `BaseChampion`,
  `BasePeerless`, `BaseTrap`, `BaseDoor`, `Timer`, `Item`),
- every override that is an event hook (`OnThink`, `OnActionCombat`, `OnDeath`,
  `OnMoveOver`, `OnDamage`, `OnGotMeleeAttack`, `OnDoubleClick`),
- every ability registry (`WeaponAbility`, `SpecialAbility`, `AreaEffect`),
- then a read of the files where those mechanisms concentrate.

Counts below are file counts from `grep -rl` over the working tree. They count
*files that contain a pattern*, not behaviour instances: one file can carry five
abilities, and one boss can contain three timers. Treat them as an index into the
tree, not as a census of features.

## The tree in numbers

| Area | Files | What it holds |
| --- | ---: | --- |
| `Scripts/Items/` | 2,827 | Weapons, armour, consumables, addons, decorative. `Item` appears in 910 files |
| `Scripts/Services/` | 1,402 | Dungeons 311, Seasonal Events 204, quests, vendors, loot, point systems |
| `Scripts/Mobiles/` | 952 | 563 files derive from `BaseCreature`; 16 from `BaseChampion`; 9 from `BasePeerless`; 37 from `BaseMount` |
| `Scripts/Spells/` | 212 | Magery, necromancy, chivalry, spell fields, masteries |
| `Scripts/Quests/` | 173 | Quest engine content |
| `Scripts/Abilities/` | 40 | `WeaponAbility` subclasses plus slayer data |
| `Scripts/Crucible/` | 83 | The framework itself: prototyping, spawn engine, tribes, web |
| `Scripts/Custom/` | 47 | Shard content, DeathKnight among it |
| `Scripts/Regions/` | 17 | `DamagingRegion`, `GuardedRegion`, `TeleportRegion`, `Jail`, spawning regions |
| `Scripts/Gumps/`, `Commands/`, `Multis/` | 66 / 69 / 66 | UI, admin commands, house and boat multies |

Behaviour hooks, by number of files that override them:

| Hook | Files | Extraction value |
| --- | ---: | --- |
| `OnDoubleClick` | 857 | Low: almost all are gump openers or consumables |
| `OnDeath` | 117 | Medium: drops and reward handling |
| `OnThink` | 85 | High: this is where per-tick combat behaviour lives |
| `OnDamage` | 63 | High: reactive abilities (mirror image, gaze triggers) |
| `OnMoveOver` | 62 | High: hazards, teleporters, spawners |
| `OnGotMeleeAttack` | 37 | High: reactive melee abilities |
| `OnActionCombat` | 9 | Low: this fork routes combat through abilities instead |

`Timer` appears in 230 files. That number is the real obstacle, and it is
explained under **State machines**.

## Three registries already are the ability system

The most important finding: this fork did not leave boss abilities as
hand-written code in each class. It moved them into registries, and
`DefinitionSpawner` already exposes all three to definitions **by class name**
(`ApplySpecial`, `ApplyWeapon`, `ApplyArea`, around `DefinitionSpawner.cs:848-891`).

| Registry | File | Contract | Count |
| --- | --- | --- | --- |
| `WeaponAbility` | `Scripts/Abilities/WeaponAbility.cs` | `OnHit`, `OnMiss`, `OnBeforeSwing`, `OnBeforeDamage`, plus `BaseMana`, `AccuracyBonus`, `DamageScalar`, `ConsumeAmmo` | 32 implementing files, 40 in the folder |
| `SpecialAbility` | `Scripts/Services/Pet Training/SpecialAbility.cs` | `DoEffects(BaseCreature, Mobile, ref int damage)` with `ManaCost`, `MaxRange`, `TriggerChance`, `CooldownDuration`, `RequiredSchool`, `NaturalAbility` | Registry `SpecialAbility.Abilities` |
| `AreaEffect` | `Scripts/Services/Pet Training/AreaEffects.cs` | `DoEffect(BaseCreature, Mobile)` with `CooldownDuration`, `MaxRange`, `EffectRange`, `ManaCost` | 7: `AuraOfEnergy`, `AuraOfNausea`, `EssenceOfDisease`, `EssenceOfEarth`, `ExplosiveGoo`, `PoisonBreath`, `AuraDamage` |

Two consequences follow, and they are the spine of this survey:

1. **Wrapping these in graph nodes would duplicate them.** A node called
   `ability.dragonBreath` that sets `SpecialAbility.DragonBreath` is a second
   path to the same registry, with its own name table to keep in sync. The
   definition property is the correct seam; it already exists.
2. **`SpecialAbility` already models more combat events than the graph does.**
   Its trigger flags are `TriggerOnGotMeleeDamage`, `TriggerOnDoMeleeDamage`,
   `TriggerOnGotSpellDamage`, `TriggerOnDoSpellDamage`, `TriggerOnThink` and
   `TriggerOnApproach`. The graph dispatches four: `event.onThink`,
   `event.onDeath`, `event.onDoubleClick`, `event.onProximity`. The shard's own
   ability framework is the better-designed event vocabulary, and the graph
   borrowed less of it than it should have.

## Where the graph stands today

38 node descriptors in `Scripts/Crucible/Frameworks/Definitions/NodeContentSource.cs`,
dispatched in `PrototypeGraph.Execute`. The count is 38 rather than 37 because
`ability.summonUndead` is a legacy alias of `ability.summonAdds` that the palette
now lists as an alias; the survey counts real mechanisms, so 37 is the working
number. Of those, the "ability" category has two entries:
`ability.powerWordKill` and `ability.summonAdds`. Everything else is build-time
(`creature.*`, `item.*`, `loot.*`, `vendor.*`), world placement (`world.door`,
`world.trap`, `world.sign`) or flow (`flow.branch`, `flow.delay`,
`flow.chance`, `flow.foreach`).

That is a deliberately thin ability layer, and the survey supports keeping it
thin: the useful growth is in **events and flow**, not in more named attacks.

## What is already covered, and must not be rebuilt

| Behaviour | Where it already exists | Why no node |
| --- | --- | --- |
| On-hit procs (bleed, mortal strike, paralyzing blow, whirlwind) | `Scripts/Abilities/` | `WeaponAbility` + `DefinitionSpawner.ApplyWeapon` |
| Triggered creature specials (breath, aura, poison, area effects) | `SpecialAbility`, `AreaEffect` | `ApplySpecial`, `ApplyArea` |
| Radius kill with FX | `ability.powerWordKill` | Already a node |
| Summon a pool of creatures | `ability.summonAdds` | Already a node, now generic |
| Summon adds by boss | `LordSoth.SpawnUndeadArmy`, `PrimevalLich.SpawnShadowDwellers`, `LadyMelisande.SpawnSatyrs`, `Travesty.SpawnNinjaGroup`, `Neira`, `Barracoon` | All are the same shape as `ability.summonAdds`; nothing new to invent, only definitions to author |
| Fire/meteor/fireball set | `StygianDragon.cs` (and its copy, `GreatestMongbat`) | Not a node yet, but see below: it is the best remaining candidate |

`GreatestMongbat` is rejected as a creature and as an ability node. A
whitespace-blind diff of its ability regions against
`Scripts/Mobiles/Bosses/StygianDragon.cs` shows the same code with cosmetic
edits; the mob is a re-skin with a dragon's `Meat`/`Hides`/`Scales`/
`DragonBlood` still attached.

Its one genuinely new mechanism was kept, because it is not an ability at all:
the class was a **world singleton**. `EventSink.ServerStarted` spawned one
unless a live one existed, and `EventSink.CreatureDeath` spawned a replacement
immediately, at a random valid point on a random facet. That is now a definition
flag (`unique`, `uniqueMaps`, `uniqueDelay`, implemented by `UniqueSpawns`)
rather than a node: it has to outlive the creature it is respawning, and it has
to run at world load before any instance exists, neither of which a graph node
can do. See `prototyping-framework.md`.

## Candidate extraction, grouped by axis

### A. Stateless actions that generalise

These read the world, act, and return. They fit the current execution model
without new primitives.

| Candidate | Source | Behaviour | Props it would need |
| --- | --- | --- | --- |
| `ability.meteorShower` | `StygianDragon.CrimsonMeteorTimer` | 250 ms ticks for ~6 s, strikes inside a 4×4 box at the target, one damage pulse at the halfway tick, 33% chance per tick to leave a short-lived fire tile | `radius`, `ticks`, `damageMin/Max`, `fieldChance`, `fieldDuration` |
| `ability.fireColumn` | `StygianDragon.DoFireColumn` | Line of hazard tiles along the bearing to the target, plus a screen flash to nearby clients | `length`, `damage`, `duration`, `flash` |
| `world.fireField` | `StygianDragon.FireField` (nested), `FireColumnTrap` in `Services/Dungeons/Doom/GauntletSpawner.cs:625` | Unsaved, self-expiring damage tile: damages on `OnMoveOver` and once per second, targets players and player-owned pets | `art`, `duration`, `damage`, `targets` |
| `ability.gaze` | `Medusa.DoGaze`, `Medusa.CheckBlockGaze`, `m_GazeDelay` | Reactive melee trigger with a line-of-sight/blocked check and a status effect | `cooldown`, `range`, `effect`, `blockedBy` |
| `ability.mirrorImage` | `Travesty.OnDamage` | On taking damage, a chance to cast an existing spell, gated by its own timer | `chance`, `spell`, `cooldown` |
| `ability.castSpell` | `Scripts/Spells/` (212 files) | Cast any registered spell by name from a creature | `spell`, `power`, `targets` |
| `ability.statusEffect` | `Paralyze`, `ParalyzeField`, `AuraOfNausea` buff/debuff | Apply a timed condition with visual and buff info | `effect`, `duration`, `chance` |
| `region.damage` | `Scripts/Regions/DamagingRegion.cs` | Per-tick damage inside a rectangle, with a message and FX | `bounds`, `damage`, `interval`, `message` |
| `world.teleport` | `Scripts/Regions/TeleportRegion.cs`, `PeerlessTeleporter` | Move a mobile that steps on a tile/region | `dest`, `map`, `message` |

`ability.castSpell` is the highest-leverage entry in the whole table: 212 spell
classes already exist, are already balanced, and are already registered by name.
One node with a `spell` property exposes all of them to definitions, which is a
larger vocabulary than every hand-written boss ability in the tree combined.

### B. State machines — build nothing yet

These are the bosses that do not fit the graph, and the reason `Timer` appears
in 230 files. Counts are `new *Timer` / `Timer.DelayCall` / nested `: Timer`
mentions per file.

| File | Timer refs | Signature |
| --- | ---: | --- |
| `PrimevalLich.cs` | 6 | Phase transitions across `OnThink`, `OnGotMeleeAttack`, `OnGaveMeleeAttack`, `SpawnShadowDwellers` |
| `StygianDragon.cs` | 5 | Three-way random on `OnThink` sharing one 30–60 s gate |
| `AbyssalInfernal.cs` | 5 | Timed area sequence |
| `DragonTurtle.cs` | 4 | Timed sequence with spawned adds |
| `CrimsonDragon.cs` | 3 | Breath plus timed adds |
| `Neira.cs` / `Barracoon.cs` | 2 each | Champion-level-scaled spawns |
| `Medusa.cs` | 2 | Gaze delay, statue handling, `OnBeforeSpawn`/`OnAfterDelete` |
| `Travesty.cs` | 1 | Mirror-image chance on `OnDamage`, `SpawnNinjaGroup` |
| `SlasherOfVeils.cs`, `OsiredonTheScalisEnforcer.cs`, `MonstrousInterredGrizzle.cs`, `LadyMelisande.cs` | 1 each | Ritual/phase behaviours |

Reproducing any of these from data needs a primitive the graph does not have: a
scoped, multi-tick sequence with state that survives between `onThink` calls.
`flow.delay` continues a chain but carries no state, and `TryCooldown` is per
node, so the dragon's "one of three, every 30–60 s, shared gate" cannot be
expressed — three nodes with independent cooldowns is a different cadence.

**Recommendation:** leave these alone until a sequence/phase primitive is
designed on its own merits. Attempting them now produces nodes with eight
properties that fit exactly one boss.

### C. Encounter and event structure — event engine, not nodes

| Area | Files | Why it is not a node |
| --- | ---: | --- |
| `Services/Seasonal Events/` | 204 | Event classes with date windows, world content generation, reward tables (`KrampusEvent`, `RisingTideEvent`, `TreasuresOfDoomEvent`) |
| `Services/Dungeons/` | 311 | Dungeon content, gauntlets, spawn controllers |
| `Services/ChampionSystem/` | 13 | Altar progression, skulls, champion-level scaling |
| `Services/InstancedPeerless/`, `Services/Peerless/` | 26 | Instancing, keys, altar/teleporter plumbing |
| `Services/XmlSpawner/` | 17 | Legacy spawner, still the basis of several dungeons |
| `Regions/Spawning/`, `Services/PointsSystems/`, `Services/LootGeneration/` | — | World structure and reward plumbing |

These are the raw material for the Event Engine, not for graph nodes. A node that
opens an instance or awards event points would put encounter lifecycle into a
per-creature script, which is the wrong owner.

### D. Not node material

857 `OnDoubleClick` overrides (gumps, consumables, vendors), `Scripts/Multis/`,
`Scripts/VendorInfo/` and the bulk of `Scripts/Items/` decorative content. These
are content, and content belongs in the spawn database and the catalogue, which
is where it already is.

## Ranked backlog

Ordered by how many existing sources would use the node, which is the only
ordering that matters for a vocabulary.

| # | Node | Reuse | Effort |
| ---: | --- | --- | --- |
| 1 | `ability.castSpell` | 212 spell classes, every caster boss | Low: resolve by name, set power, cast |
| 2 | `event.onDamaged` / `event.onSpellDamaged` / `event.onGaveMelee` | 63 `OnDamage`, 37 `OnGotMeleeAttack` files, plus `SpecialAbility`'s six triggers | Low: hook dispatch, no new semantics |
| 3 | `world.fireField` | StygianDragon twice, `FireColumnTrap`, every field spell | Low: one item class, unsaved like the original |
| 4 | `ability.gaze` / `ability.statusEffect` | Medusa, `Paralyze`/`ParalyzeField`, `AuraOfNausea` | Medium: status plumbing |
| 5 | `ability.meteorShower` | StygianDragon, `GreatestMongbat`, Doom gauntlet | Medium: needs a tick sequence |
| 6 | `ability.fireColumn` | StygianDragon, `FireColumnTrap` | Low once the hazard tile exists |
| 7 | `region.damage` / `world.teleport` | `DamagingRegion`, `TeleportRegion`, peerless teleporters | Low |
| 8 | `ability.mirrorImage` | Travesty only, until `castSpell` exists | Becomes a `castSpell` + `flow.chance` composition |
| 9 | sequence/phase primitive | 14 boss files with timers | High: new execution model, design separately |

Note what happens at #8: once `ability.castSpell` and the damage events exist,
Travesty's mirror image stops being a candidate node and becomes a two-node
definition. That is the shape to aim for — small orthogonal primitives that
compose, not one node per boss.

## Decisions and rejected alternatives

- **Registries are not wrapped.** `SpecialAbility`, `WeaponAbility` and
  `AreaEffect` stay reachable through `DefinitionSpawner.Apply*` by class name.
  A node layer over them would need a second name table and would drift.
- **`GreatestMongbat` is not imported.** It duplicates `StygianDragon.cs`; only
  its world-singleton respawn was kept, as the `unique` definition flag.
- **No node per boss.** A node whose properties are meaningful for exactly one
  creature is a class wearing a costume; the framework's value is composition.
- **State machines wait for a primitive.** Marketing a per-boss timer chain as a
  node would promise reuse the execution model cannot deliver.
- **Encounter lifecycle stays out of the graph.** Instancing, keys, event
  windows and reward ledgers belong to the Event Engine, which is the next
  system in line after quests.

## Verification status

- **Nothing was built, run or changed outside documentation.** No `.cs` file was
  edited by this survey, so no build was required or performed.
- All counts are `grep -rl` file counts over the working tree on 2026-12-06.
  They index the tree; they are not a census of individual abilities.
- Follow-up: the `GreatestMongbat` world-singleton mechanism became the
  `unique` definition flag (`UniqueSpawns.cs`, `PrototypeApi` validation, Lab
  panel). That change was compiled, not run; see `prototyping-framework.md`.
- The `GreatestMongbat` / `StygianDragon` comparison was a whitespace-blind
  `diff -w` of both ability regions; the differences were `readonly` modifiers,
  target-typed `new`, an indexed loop versus `foreach`, and an object
  initialiser.
- **Not verified:** whether any specific boss's behaviour would survive
  extraction unchanged. No node from this list was prototyped, and no boss was
  fought.

## Known gaps and next step

- The graph has fewer combat events than `SpecialAbility`; this is the largest
  single hole and the cheapest to close (backlog #2).
- `TryCooldown` has no group key, so "shared gate across N abilities" cannot be
  expressed. Needed before any multi-ability rotation is authored from data.
- No pricing exists for the sequence/phase primitive. Until one does, the
  fourteen timer-heavy bosses are read-only examples.
- Next step: build `ability.castSpell` and the three damage/approach events
  first, then re-run this survey's boss table and see how many of the nine
  candidates collapse into compositions. If `ability.mirrorImage` and
  `ability.gaze` both disappear that way, the vocabulary is working and only
  the sequence primitive remains.
