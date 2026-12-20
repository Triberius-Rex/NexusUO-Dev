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

At the 2026-12-06 survey, `Scripts/` held **6,258 `.cs` files**. This survey does not claim to have read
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
| `Scripts/Crucible/` | 103 | The framework itself: prototyping, spawn engine, tribes, web |
| `Scripts/Custom/` | 47 | Shard content, DeathKnight among it |
| `Scripts/Regions/` | 17 | `DamagingRegion`, `GuardedRegion`, `TeleportRegion`, `Jail`, spawning regions |
| `Scripts/Gumps/`, `Commands/`, `Multis/` | 66 / 73 / 84 | UI, admin commands, house and boat multies |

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

   **2026-12-12:** the three combat triggers now exist as `event.onDamaged`,
   `event.onSpellDamaged` and `event.onGaveMelee`, raised beside the engine's own
   virtuals. `TriggerOnApproach` is still closer to `event.onProximity` (a
   radius around the creature) than to this list, so it has no separate node.

## Where the graph stands today

50 node descriptors in `Scripts/Crucible/Frameworks/Definitions/NodeContentSource.cs`,
dispatched in `PrototypeGraph.Execute`. The count is 50 rather than 49 because
`ability.summonUndead` is a legacy alias of `ability.summonAdds` that the palette
now lists as an alias; the survey counts real mechanisms, so 49 is the working
number. Of those, the "ability" category has seven entries:
`ability.castSpell`, `ability.powerWordKill`, `ability.summonAdds`,
`ability.fireColumn`, `ability.meteorShower`, `ability.gaze` and
`ability.statusEffect`, and the "event" category has seven. Everything else is
build-time (`creature.*`, `item.*`, `loot.*`, `vendor.*`), world placement
(`world.door`, `world.trap`, `world.sign`, `world.fireField`,
`world.teleport`, `region.damage`) or flow (`flow.branch`, `flow.delay`,
`flow.chance`, `flow.foreach`).

**The ranked list below was built out on 2026-12-12**: items 1-7 are done. Item 8
is closed by decision (the Mirror Image spell does the job) and item 9, the
sequence primitive, is left alone by decision - it was always the design question
rather than a node.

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
| `ability.meteorShower` | `StygianDragon.CrimsonMeteorTimer` | 250 ms ticks for ~6 s, strikes inside a 4×4 box at the target, one damage pulse at the halfway tick, 33% chance per tick to leave a short-lived fire tile. **Built 2026-12-12** as `CrucibleMeteorShower` | `radius`, `ticks`, `damageMin/Max`, `fieldChance`, `fieldDuration`, `targets`, `cooldown` |
| `ability.fireColumn` | `StygianDragon.DoFireColumn` | Line of hazard tiles along the bearing to the target, plus a screen flash to nearby clients. **Built 2026-12-12** on top of `CrucibleFireField`, aimed at the combatant | `length`, `duration`, `damageMin/Max`, `targets`, `flash`, `cooldown` |
| `world.fireField` | `StygianDragon.FireField` (nested), `FireColumnTrap` in `Services/Dungeons/Doom/GauntletSpawner.cs:625` | Unsaved, self-expiring damage tile: damages on `OnMoveOver` and once per second, targets players and player-owned pets. **Built 2026-12-12** as a line of tiles with its own `CrucibleFireField` item, which can also target anything the owner can harm | `length`, `duration`, `damageMin/Max`, `targets`, `direction` |
| `ability.gaze` | `Medusa.DoGaze`, `Medusa.CheckBlockGaze`, `m_GazeDelay` | Reactive melee trigger with a line-of-sight/blocked check and a status effect. **Built 2026-12-12** with the sight check, the petrify/thaw, the stone buff and the gorgon-lens deflection | `duration`, `chance`, `cooldown`, `targets` |
| `ability.mirrorImage` | `Travesty.OnDamage` | On taking damage, a chance to cast an existing spell, gated by its own timer. **Closed 2026-12-12 by decision:** `ability.castSpell` with `MirrorImage` does the same thing on any creature, so no node | `chance`, `spell`, `cooldown` (all on the composition) |
| `ability.castSpell` | `Scripts/Spells/` (212 files) | Cast any registered spell by name from a creature | `spell`, `power`, `targets` |
| `ability.statusEffect` | `Paralyze`, `ParalyzeField`, `AuraOfNausea` buff/debuff | Apply a timed condition with visual and buff info. **Built 2026-12-12** for paralyze, freeze and poison; the paralyze buff icon comes from `PlayerMobile` itself, so nothing was missing | `effect`, `duration`, `poison`, `chance`, `cooldown` |
| `region.damage` | `Scripts/Regions/DamagingRegion.cs` | Per-tick damage inside a rectangle, with a message and FX. **Built 2026-12-12** as `CrucibleDamageRegion`, a runtime `Region` with a duration | `width`, `height`, `duration`, `interval`, `damageMin/Max`, `targets`, `message` |
| `world.teleport` | `Scripts/Regions/TeleportRegion.cs`, `PeerlessTeleporter` | Move a mobile that steps on a tile/region. **Built 2026-12-12** as a node-driven move to a fixed point, not as a step-on region: the trigger is the wiring, so an `event.onProximity` or a `world.trap` has to supply the step | `map`, `x`, `y`, `z`, plus a mobile input |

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
| 3 | `world.fireField` | StygianDragon twice, `FireColumnTrap`, every field spell | Low: one item class, unsaved like the original. **Built 2026-12-12**, run in a live shard |
| 4 | `ability.gaze` / `ability.statusEffect` | Medusa, `Paralyze`/`ParalyzeField`, `AuraOfNausea` | Medium: status plumbing. **Built 2026-12-12**, run in a live shard |
| 5 | `ability.meteorShower` | StygianDragon, `GreatestMongbat`, Doom gauntlet | Medium: needs a tick sequence. **Built 2026-12-12**, run in a live shard |
| 6 | `ability.fireColumn` | StygianDragon, `FireColumnTrap` | **Built 2026-12-12**, run in a live shard |
| 7 | `region.damage` / `world.teleport` | `DamagingRegion`, `TeleportRegion`, peerless teleporters | Both **built 2026-12-12**; `region.damage` is a real `Region` that unregisters at the end of its duration |
| 8 | `ability.mirrorImage` | Travesty only, until `castSpell` exists | **Closed 2026-12-12:** cast the `MirrorImage` spell through `ability.castSpell`; no node |
| 9 | sequence/phase primitive | 14 boss files with timers | **Left alone by decision, 2026-12-12.** New execution model, design separately if ever |

**Items 1 to 7 are built (2026-12-12).** `ability.castSpell` closes #1 and the
three damage/approach events close #2; items 3 to 7 were built on the same day,
as the list and `prototyping-framework.md` record. Item 8 is closed by decision
because `ability.castSpell` can cast `MirrorImage`, and item 9 is left alone by
decision. What #2 promised was right and cheap: the events took three
`EventSink` hooks and four node ids, and no engine behaviour changed.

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

- ~~The graph has fewer combat events than `SpecialAbility`.~~ **Closed
  2026-12-12:** `event.onDamaged`, `event.onSpellDamaged` and `event.onGaveMelee`
  are raised beside `Mobile.Damage`, `OnDamagedBySpell` and
  `OnGaveMeleeAttack`. Still missing from the graph: a damage-type filter
  (`onDamaged` reports every source) and any notion of a sequence.
- `TryCooldown` has no group key, so "shared gate across N abilities" cannot be
  expressed. Needed before any multi-ability rotation is authored from data.
- No pricing exists for the sequence/phase primitive, and none is planned: the
  author's decision on 2026-12-12 was to leave it alone, so the fourteen
  timer-heavy bosses stay read-only examples.
- **`world.fireField` (#3) is built**, 2026-12-12: a line of unsaved tiles from
  a new `CrucibleFireField` item, with `length`, `duration`, `damageMin/Max`,
  `targets` and `direction`. A live-shard probe laid lines every three seconds
  under a frozen Orc and took it from 5,000 to 4,708 hits in 24 s, then watched
  the tiles expire after 25 s; the run is written up in
  `prototyping-framework.md`.
- **`ability.fireColumn` (#6) and `world.teleport` (half of #7) are built**,
  2026-12-12. The column reuses `CrucibleFireField`, aims at the caster's
  combatant and sends the boss's screen flash; a probe took a frozen Orc from
  5,000 to 4,887 hits with tiles alone in 23 s, and a second probe moved a
  creature from 3520,2600 to 3520,2560 on `world.teleport`. Both runs are in
  `prototyping-framework.md`.
- **The rest of the ranked list is built**, 2026-12-12: `ability.statusEffect`
  and `ability.gaze` (#4), `ability.meteorShower` (#5) and `region.damage`
  (#7). A second probe run showed the paralyze flag set and cleared, the gaze
  hue set and cleared, a meteor pulse take 100-200 hits off a victim, and a
  damage region tick 5 a second and then unregister. Both runs are written up in
  `prototyping-framework.md`.
- **#8 `ability.mirrorImage` is closed by decision**, 2026-12-12: Travesty's
  reaction is `MirrorImage` on itself, and `ability.castSpell` already casts that
  spell on a creature, so a definition composes `event.onDamaged -> flow.chance
  -> ability.castSpell` instead. The random 20-45 s gap of the boss becomes one
  fixed cooldown number.
- **#9 is left alone by decision**, 2026-12-12. Nothing is scheduled, and the
  reasons in "Bosses that would need a sequence" still hold.
- **The gorgon-lens deflection and the stone buff are in**, 2026-12-12, so the
  last two parts of #4 are done: a lens on a helm, shield, neck item or earring
  spends a charge and blocks the gaze, and a petrified target gets
  `BuffIcon.MedusaStone` until it thaws. A probe spent both charges of an
  enhanced lens with no petrification, then watched the third gaze land. The run
  is in `prototyping-framework.md`.
- Nothing is left on the ranked list.
- Next step: re-run the boss table against the eleven built nodes and see how
  many of the nine candidates collapse into compositions. `ability.mirrorImage`
  and `ability.gaze` both did, which is the case the survey said would mean the
  vocabulary is working.
- Verified in a running world: the three combat events and `ability.castSpell`
  (40 s duel, items created per hit, mana spent, arrow landed),
  `world.fireField` (tiles laid, damage ticked, tiles expired),
  `ability.fireColumn` (line laid at the combatant, tile damage alone),
  `world.teleport` (a creature moved to the authored point),
  `ability.statusEffect` (paralyze flag true then false),
  `ability.gaze` (stone hue then thaw), `ability.meteorShower` (one damage
  pulse, 118-135 a pulse) and `region.damage` (5 damage a second, region
  unregistered); see `prototyping-framework.md` for the runs. Still not verified: the hook cost,
  and any fight with more than three graph creatures.
