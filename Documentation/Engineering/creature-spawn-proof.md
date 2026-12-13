# Creature Spawn Proof of Concept

The smallest end-to-end loop the prototyping framework needs: author a creature
in the WebUX, put it in the world, fight it.

This is deliberately narrow — creatures only, no items, no capability
parameters, no respawn management — but every step goes through the real
pipeline, so widening it means adding cases, not replacing scaffolding.

## The loop

1. Open `http://<shard>:<port>/prototyping-lab` while logged into the game
   (Seer or above; `/prototyping-lab` and `/api/proto/*` follow
   `WebSessions.LabMinimumAccess`).
2. In the Definition panel pick a base type (e.g. `Orc`), press
   **Load inherited fields**. Set kind to `item` and an item base type (e.g.
   `Longsword`) if you want an item instead.
3. Name it, override `Name` / `Hue` / `HitsMax` / `Fame` / `Karma`, add a
   capability such as `DragonBreath`, suppress one you do not want.
4. **Save** — the definition is written to `Encyclopedia/creatures/<id>.json`, or
   `Encyclopedia/items/<id>.json` when the kind is `item`.
5. **Spawn in world** — the creature appears within three tiles of your
   character, hostile, and attacks. From the client, `[PrototypeSpawn <id>`
   does the same thing.
6. Fight it. It is an ordinary `BaseCreature`: melee, spells, loot, AI, death,
   all unchanged.

## In-game command

```
[PrototypeSpawn <definition id> [x y [z]] [facet]
```

GameMaster and above. The id is the file name inside the kind folder (lower case,
`-`/`_`), e.g. `[PrototypeSpawn bloodfang-chieftain`.

- No coordinates: opens a target cursor, like `[Add`. Click the ground, an
  item or a creature and the definition lands within three tiles of that point
  (the placement probe finds a tile that fits). Esc cancels. Passing only a
  facet name targets a spot on that facet instead of the one you are on. The
  creature is hostile to you; items are just placed.
- `x y`: must both be whole numbers. One number, a word, or anything
  unparseable is rejected with the usage line — it never falls back to your
  position.
- Optional `z`, then an optional facet name (`trammel`, `felucca`, `ilshenar`,
  `malas`, `tokuno`, `termur`). A non-numeric third token is read as the facet,
  so `[PrototypeSpawn orc_chief 1000 1000 trammel` works with or without `z`.
- Success prints name, position, facet, hit points and serial; property
  conversion problems print as warnings instead of aborting the spawn.

The command runs on the game thread already, so it calls `DefinitionSpawner`
directly; the HTTP route is the one that needs the thread hop.

## What the server does

`POST /api/proto/spawn?id=<id>[&map=&x=&y=&z=&aggro=0]`

1. Validates the id and that a document with it exists in one of the kind
   folders under `Encyclopedia/` (`creatures/`, `items/`, `quests/`), or in
   `Encyclopedia/` itself for a file written before the split. `x`, `y` and `z`
   are optional, but when present they must parse as integers; an unparseable
   value returns 400 rather than quietly spawning at the character. `x` without
   `y` (or the reverse) is also a 400.
2. Hops to the game thread (`Timer.DelayCall` + `TaskCompletionSource`, the same
   pattern `SpawnWebApi` uses) — Kestrel handlers run on pool threads, and
   creating or moving mobiles from one is a crash waiting to happen.
3. Resolves the sign-in's online character for "next to me", or uses the given
   coordinates.
4. `DefinitionSpawner.Spawn`:
   - `ScriptCompiler.FindTypeByName(baseType)`, requiring a non-abstract
     `BaseCreature` with a parameterless constructor;
   - `Activator.CreateInstance` — the compiled constructor runs, so everything
     `Orc.cs` sets up in its constructor is present;
   - applies `overrides` through the same `FindProperty` + `TryConvert` path the
     editor's validation uses, so a value that saves also spawns;
   - applies `creature.stats` nodes as ranges (`SetHits`, `SetStam`,
     `SetMana`, `SetDamage`) after the overrides;
   - adds `capabilities` by matching class names in `SpecialAbility.Abilities`,
     `WeaponAbility.Abilities` and `AreaEffect.Effects` and calling
     `SetSpecialAbility` / `SetWeaponAbility` / `SetAreaEffect`;
   - removes `suppress`ed abilities from the instance's `AbilityProfile`;
   - finds a fit location within three tiles (`Map.CanFit`, 16 height);
   - `MoveToWorld`, sets `Combatant` to the requesting character (aggro defaults
     on, `aggro=0` disables);
   - attaches `PrototypeAttachment` carrying the definition id and name.
5. Returns serial, name, map, position, hits/hit cap, stamina, mana, damage
   range and loot count; per-property conversion problems come back as
   `warnings` instead of failing the spawn.

## Stats

Definitions set *seeds*, not current values. `HitsMaxSeed` is a raw setter —
`public int HitsMaxSeed { get => m_HitsMax; set => m_HitsMax = value; }`
(`BaseCreature.cs:1824`) — so overriding it raises the cap while `Hits` keeps the
number the base constructor rolled (`SetHits(42, 50)` in `Squirrel`). The same
holds for `StamMaxSeed` and `ManaMaxSeed`.

A `creature.stats` node is the range form of the same thing, executed by
`PrototypeGraph` during the build pass: `hitsMin`/
`hitsMax`, `stamMin`/`stamMax`, `manaMin`/`manaMax` and `damageMin`/
`damageMax` call `SetHits`, `SetStam`, `SetMana` and `SetDamage`, which roll
inside the band. One side alone is a fixed value, and keys are matched without
case. Nodes are applied **after** `overrides`, so a node saying `hitsMax: 200`
wins over an inherited `HitsMaxSeed` of 440; a definition with no stats node
keeps its seed overrides. A range below 1 is refused with a warning rather than
handing `SetHits` a zero.

After overrides and nodes the spawner tops the creature up: `Hits = HitsMax`,
`Stam = StamMax`, `Mana = ManaMax`. A fresh spawn starts full; a definition that
wants a wounded spawn cannot express that yet.

Every build logs what it applied — `[Definition] Stats: hits 100-200 -> 173,
mana 1000-2000 -> 1402, damage 10-15.` — and the result carries `hits`/`hitsMax`,
`stam`/`stamMax`, `mana`/`manaMax` and `damageMin`/`damageMax`, so the spawn
message and the Lab response show the real numbers instead of assuming the
override landed. Warnings from a definition built by a spawn node (where no
command user is present) are written to the console as
`[Definition] <file>: <warning>`.

Spawning also logs the definition file it read and that file's save time
(`[PrototypeSpawn] 'ubersquirrel' from …\Encyclopedia\ubersquirrel.json (saved
02:34:35), base=AlbinoSquirrel.`), which separates a stale definition from a
stale shard.

## Loot

`loot.pack` nodes in the graph are honoured at spawn. Each node contributes its
pack (`Meager`, `Average`, `Rich`, `FilthyRich`, `UltraRich`, plus `Poor` and
`SuperBoss` if a definition names them), `amount` times, with `chance` percent
odds per roll.

Two details that matter:

- Loot is generated at **death stage** (`LootStage.Death`), not at spawn stage.
  Most `LootPackEntry`s are death-only, so `AddLoot` at spawn time would silently
  add nothing — the pack machinery would skip every entry.
- Graph topology is ignored for loot. Every `loot.pack` node in the definition
  applies, whether or not something is wired into it, because there is no graph
  runtime yet. The intended wiring is `On Death` -> `Creature` into the loot
  node's `Creature` input; `On Death`'s `Corpse` output is a corpse, and the
  editor now rejects wiring it into a creature input.

Every spawn reports how much was packed: the `[PrototypeSpawn` message includes
"N loot items", the Lab's status line shows the same number, and the shard
console logs one line per node (`[PrototypeSpawn] Loot: Average x1 at 100% -> 3
item(s)`) plus a summary. A node that packs nothing adds the warning `Loot pack
'X' produced no items.` — that is the fastest way to tell an unfilled pack from a
missing corpse.

The base type's own `GenerateLoot` still runs on death, so authored loot is
additive: a definition inheriting `Orc` drops orc loot plus whatever its
`loot.pack` nodes add. A definition inheriting something with no loot (for
example `AlbinoSquirrel`, used by `ubersquirrel.json`) drops only the authored
pack.

## Persistence

The spawned creature is a normal mobile: the world save stores it with its
concrete values, so it survives a restart with no encyclopedia lookup. The
attachment only records provenance, which is what makes "which definition is
this?" answerable and gives a future respawn/refactor path a key to work from.

Deleting a definition does not affect creatures already in the world — by
design, edits are snapshots for future spawns.

## Files

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/Prototyping/DefinitionSpawner.cs` | Read a definition, build and place the creature |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeAttachment.cs` | Serialized provenance (definition id + name) |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | `spawn` route, game-thread hop, character lookup |
| `Server/Crucible/Pages/prototyping-lab.html` | **Spawn in world** button |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeCommands.cs` | `[PrototypeSpawn` command |
| `Encyclopedia/<kind>/<id>.json` | The definition being spawned |

## Verification

- `dotnet build NexusUO.sln` — 0 errors.
- The WebUX button and the API cannot be exercised from the static preview
  page, so the HTTP path is unverified at runtime until it is tried on a running
  shard with a staff session. Expected first-run failures are reported as plain
  JSON errors: missing shard session, unknown base type, or a definition saved
  by an older editor version without `baseType`.
- `[PrototypeSpawn` is unverified at runtime: not compiled into a running shard
  yet, and no client session was used. Its argument handling (rejecting a
  non-numeric `x`/`y`, unknown facets, too many arguments) is code inspection
  plus compilation, not an executed check.
- The stat top-up is compiled but unverified in world; whether a spawned
  `UberSquirrel` now shows 440/440 hits has not been seen.
- Loot generation (`loot.pack` nodes) is compiled but unverified in world. The
  last build was `dotnet build Scripts/Scripts.csproj` because the shard was
  running and holding the root `Scripts.dll`; a full `dotnet build NexusUO.sln`
  and a kill test are still needed. Whether the loot count reported by a spawn
  matches what appears on the corpse has not been observed.
- A loot count of 0 with a `loot.pack` node present would mean generation ran and
  produced nothing; a positive count with an empty corpse would mean the pack is
  not reaching the corpse. The two are distinguished by the new spawn message and
  console lines; neither has been seen yet.

## Known limits

- Definitions with `kind: "item"` spawn as items from the Lab button,
  `[PrototypeSpawn` and the JSON spawn engine. Capabilities and authored loot
  apply to creatures only; item definitions are just base type + overrides.
- Capabilities are id-only, so a spawned creature gets the stock parameters.
- Every palette node is interpreted by `PrototypeGraph`, but only what has
  been exercised in world counts as verified; the graph section of
  `prototyping-framework.md` lists the per-node behaviour and the best-effort
  nodes (`item.artifact`, `armor.config`, `world.trap`, `world.sign`).
- Build-pass nodes (`creature.stats`, `creature.skills`, `creature.resist`,
  `creature.identity`, `creature.taming`, `loot.*`) run when the creature is
  built; wiring one of them into an event chain makes it run a second time when
  that event fires.
- No despawn/respawn, no ownership or spawner bookkeeping — the creature is
  simply placed.
- `suppress` only affects abilities granted in the constructor, not ones added
  by `OnSpawn` hooks in a class.
- The definition id is not checked for a live base type beyond the spawn call.
