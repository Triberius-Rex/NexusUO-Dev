# Death Knight (Lord Soth) content pack

Goal: bring the "DeathKnight" player-made pack (Lord Soth, his Black Rose
equipment, the undead knight, and the Horror of Krynn champion spawn) into the
shard as maintainable content, and lift the two reusable abilities out of the
boss class so the prototyping engine can put them on any definition.

## Source

`C:\Users\tribe\OneDrive\Desktop\Triberius-ServUOCustoms-main\DeathKnight`
(RunUO 2.0-era, last edited 2008/2024). It ships scripts plus a `Distro Mods`
folder with modified Champion System files and a replacement `names.xml`.

The pack was **not** copied wholesale. It targets the old RunUO property set
(`AosStrReq`, `OldStrReq`, `OldDexBonus`, `ArmorBase` override, `AosSpeed`) which
no longer exists here, and its `Distro Mods/ChampionSpawn.cs` is an older copy of
a file this shard has since rewritten (timer registry, `ConfinedRoaming`,
`Creatures`), so merging it would have been a downgrade. Only the semantic
additions were merged.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Custom/DeathKnight/LordSoth.cs` | `LordSoth : BaseChampion`, the boss and its two abilities |
| `Scripts/Custom/DeathKnight/UndeadKnight.cs` | `UndeadKnight : BaseCreature`, a mounted plate knight |
| `Scripts/Custom/DeathKnight/UnHolysword.cs` | `UnHolysword : BaseSword`, Soth's blade |
| `Scripts/Custom/DeathKnight/HellishSightLenses.cs` | `HellishSightLenses : Glasses`, earring-layer lenses; non-player parents keep them, players drop them like glasses |
| `Scripts/Custom/DeathKnight/BlackRose*.cs` | Six plate pieces: arms, chest, gloves, helm, legs, shield |
| `Scripts/Services/ChampionSystem/ChampionSkullType.cs` | `ChampionSkullType.Lust` |
| `Scripts/Services/ChampionSystem/ChampionSkull.cs` | Hue and name for the Lust skull |
| `Scripts/Services/ChampionSystem/ChampionSpawnType.cs` | `ChampionSpawnType.HorrorofKrynn` and its table row |
| `Scripts/Services/ChampionSystem/ChampionSpawn.cs` | Includes Horror of Krynn in the random-type cycle |
| `Data/names.xml` | `Undead Knights` name list |
| `Documentation/Engineering/champion-system.md` | The champion pieces of the change |

## What changed relative to the pack

- **Armour and weapon properties.** `AosStrReq`/`OldStrReq` → `StrReq`,
  `OldDexBonus` → `AosDexBonus`. `ArmorBase` is computed from material and
  resistances here, so the pack's `ArmorBase` override was dropped rather than
  faked; `MaterialType = Plate` carries the rating. The blade's
  `AosStrengthReq`/`AosMinDamage`/`AosMaxDamage`/`AosSpeed` became
  `StrengthReq`/`MinDamage`/`MaxDamage`/`Speed` (`3.50f`, the same as a
  longsword).
- **Body.** `Body = 744` is a Human body in `Data/bodyTable.cfg`, so both Soth
  and the undead knight keep it. `Hue = 0x4001` on Soth was dropped: it is above
  the 15-bit hue range and renders wrongly, and his colour already comes from the
  Black Rose armour.
- **Damage types.** `SetDamageType(Physical, 75, 85)` plus `Cold, 60` (135-145%)
  was replaced with a 50/50 split of physical and energy, so the percentages add
  up.
- **Naming.** `UndeadKnight` drew from a namelist the shard did not have, and
  `NameList.RandomName` returns `""` for a missing list, which would have left
  every knight nameless. The `Undead Knights` list from the pack's `names.xml`
  was added to `Data/names.xml`, with a fallback name in code.
- **Loot.** `UnHolysword` was `LootType.Blessed`. Soth wears one and also drops
  one from `GenerateLoot`, so a blessed drop could never be lost once looted. It
  is `Regular` now.
- **Soth's think.** The pack's `OnThink` never called `base.OnThink()`, which
  would suppress the creature's AI while the override was installed. It does
  now.
- **Time and collections.** `DateTime.Now` → `DateTime.UtcNow`; `ArrayList` →
  `List<Mobile>`.
- **Legacy weight migration.** The `if (Weight == 1.0) Weight = …` blocks in
  `Deserialize` were removed; they only restored weights for saves from a
  different weight system.

Kept as authored: the Nightmare mount, the 1-in-25 spare blade in his loot,
`UniqueList = FangOfRactus`, and the `MonsterStatuetteType.Slime` decoration.
His hits and damage were not kept; see the next section.

## Champion comparison

Measured against the champions in `Scripts/Mobiles/Bosses/` on 2026-12-11:

| Champion | Hits | Damage | Str | Dex | Int |
| --- | --- | --- | --- | --- | --- |
| Barracoon | 12,000 | 29-38 | 283-425 | 72-150 | 505-750 |
| Mephitis | 12,000 | 21-33 | 505-1,000 | 102-300 | 402-600 |
| Neira | 4,800 | 25-35 | 305-425 | 72-150 | 505-750 |
| Rikktor | 15,000 | 28-55 | 701-900 | 201-350 | 51-100 |
| Semidar | 10,000 | 29-35 | 502-600 | 102-200 | 601-750 |
| Lord Oaks | 12,000 | 21-33 | 403-850 | 101-150 | 503-800 |
| Lord Soth, before | 12,000-15,000 | 10-20 | 488-620 | 121-170 | 498-657 |
| Lord Soth, now | 12,000 | 25-35 | 488-620 | 121-170 | 498-657 |

- **Hits.** The pack gave him a random band whose top, 15,000, was Rikktor's
  ceiling and above every other champion's single value. Four of the six
  champions use a flat 12,000, so he uses 12,000.
- **Damage.** 10-20 was below all six (21-55). 25-35 is Neira's and Semidar's
  band and sits in the middle of the champion range.
- **Attributes.** Strength, dexterity and intelligence were already inside the
  champion spread and are unchanged; so are stamina (102-300) and the resistance
  block (60-70 on all five), which is on the high side of the pack but within it.
- **Skills.** They were flat 150, with `MagicResist 250.0` and
  `Chivalry 500.0`, where the champions sit at 90-160. Now: Swords, Tactics and
  Parry at 120, Magery and Eval Int at 120, Magic Resist at 150 (Neira's value,
  and under Rikktor's 160 ceiling), Chivalry at 120 (above Lord Oaks's 100, still
  in the pack), and Anatomy, Spirit Speak and Healing at 100. That keeps him at
  the top of the champion band without the runaway numbers.
- **Power Word Kill stays a one-shot, on purpose.** 50,000-60,000 damage below
  250 hits, once every 15 minutes, is an author's decision, not an outlier to
  normalise; it is the mechanic that makes him the Death Knight. No champion has
  it, and none is meant to.

## Abilities

Both abilities exist twice on purpose: as methods on `LordSoth` so
`[add LordSoth` behaves exactly like the pack, and as prototyping graph nodes so
any definition can use them.

| Node | Properties | Behaviour |
| --- | --- | --- |
| `ability.powerWordKill` | `radius` (1), `damageMin`/`damageMax` (50000/60000), `cooldown` (900 s), `hitsPercent` (0 = always), `targets` (`players`/`all`), `hue`, `message` | Collects valid targets in radius, skips staff, sends the message, `DoHarmful`, head particles, `Damage`. Cooldown per creature and per node. |
| `ability.summonAdds` | `types` (`"Skeleton,Wraith"`), `min`/`max`, `radius`, `cap` (1), `cooldown` (30 s), `hitsPercent`, `sound` | Raises `min`-`max` creatures from the list, sets `Team` from the summoner, faces the killer or the summoner's combatant, `cap` stops it while that many pool members are already within 10 tiles. |

- `types` entries go through `CreateEntity`, so **anything the creation path
  knows** works: a creature class name or a definition id. Nothing about the
  node is undead-specific; an empty list is a warning rather than a silent
  default, and an entry that resolves to an item or to nothing is skipped so the
  rest of the pool still spawns.
- `cap` counts a nearby creature when its class name **or** its
  `PrototypeAttachment.DefinitionId` matches a `types` entry.
- `hitsPercent` is the replacement for the pack's hard-coded `Hits < 250` /
  `Hits < 500` checks. `0` means "no gate"; Soth's methods keep the literal
  thresholds.
- Cooldowns live on `PrototypeGraphAttachment` in a `Dictionary<string, DateTime>`
  keyed by node id, pruned at 64 entries. The attachment saves them as UTC
  deadlines in serialization version 1, so a restart keeps an ability on
  cooldown; expired entries are skipped on save and dropped on load. The
  proximity cooldown table stays runtime-only.
- Both nodes are **event-pass only** (they are not in `_declarative`), so a
  definition uses them from `event.onThink`, `event.onDeath` or
  `event.onDoubleClick`. The Lab palette lists them as new **Abilities**
  category.

## Registering them as prototyping bases

There is no registry to edit: `/api/proto/catalog` walks every loaded type and
`PrototypeApi.IsAuthorable` accepts a type when it is a non-abstract,
non-generic, visible class assignable to `BaseCreature` with a public
parameterless constructor. Both classes satisfy that by construction -
`UndeadKnight` lands in **Creature**, `LordSoth` in **Boss** (the `BaseChampion`
check comes before `BaseCreature` in `CategoryOf`).

Consequences worth knowing: a definition whose `baseType` is `LordSoth` inherits
his Nightmare, equipment, loot and abilities, and overriding him with
`creature.stats` / `creature.identity` nodes layers on top. Adding
`ability.summonAdds` to that definition would run the ability twice on
`onThink` (once from his `OnThink`, once from the graph) unless the graph is the
only trigger - the same caution that applies to any compiled creature whose
class already acts on think.

## Verification

- `dotnet build Scripts/Scripts.csproj --no-incremental` - **Build succeeded, 0
  errors, 38 warnings**, the same warning baseline as before the change (none in
  `Scripts/Custom/DeathKnight/`).
- `dotnet build NexusUO.sln` after the final edit - **Build succeeded, 0 errors,
  35 warnings** (the solution's own baseline).
- Reflection harness against the built `Scripts/bin/Debug` assemblies:
  `LordSoth: authorable=True base=BaseChampion creature=True boss=True
  publicCtor=True`; `UndeadKnight: authorable=True base=BaseCreature
  creature=True boss=False publicCtor=True`; `ChampionSkullType.Lust defined:
  True`; `ChampionSpawnType.HorrorofKrynn defined: True`;
  `ChampionSpawnInfo table rows: 14`; `GetInfo(HorrorofKrynn).Champion` resolves
  to `Server.Mobiles.LordSoth`.
- **Hits, damage and skills, 2026-12-11.** `SetHits(12000, 15000)` became
  `SetHits(12000)`, `SetDamage(10, 20)` became `SetDamage(25, 35)`, and the ten
  `SetSkill` lines came down to 100-150 (see the comparison above). The solution
  was built with the shard stopped: **0 errors, 0 warnings**. Not fought: none
  of the new values has been seen in a shard, because no Soth was spawned after
  the change. A creature saved before the change keeps the hits, damage and
  skills it was created with; only new ones get the new numbers.
- **Hellish Sight Lenses, 2026-12-17.** Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 errors, 0 warnings. The class now derives
  from `Glasses` (repairable by tinkering, leather armor, same item id 0x2FB8,
  name, hue, weight, +20 defend chance, Magic Resist +120%, fire 40 / cold 20),
  keeps `Layer = Layer.Earrings`, and sets `LootType.Regular`. `OnParentDeath`
  and `OnInventoryDeath` return `RemainEquiped` / `MoveToBackpack` for a
  non-player parent, so Soth's pair stays with him and is removed with his
  body; a `PlayerMobile` parent falls through to `Glasses` and the pair drops on
  the corpse like ordinary glasses. A binary search of `Saves/` found neither
  `HellishSightLenses` nor `LordSoth`, and the pack has never been spawned on
  this shard, so no BaseHat-era instance was expected. **Not verified:** no
  Soth was spawned and no lens was dropped by a player after this change; the
  old-base-class save compatibility is therefore reasoned from that empty save
  search, not observed.
- **Not verified:** nothing was spawned. No one has fought Soth, seen the Power
  Word Kill or the undead army, mounted him, looted the armour, or advanced a
  Horror of Krynn altar. The champion spawn's art (platform, Z offset +20 in the
  pack's readme) has not been placed. The Lab page was not opened, so the new
  palette entries are compiled-adjacent (static HTML) but unseen.

## Known gaps and next steps

- The Lust skull has no brazier on `ChampionSkullPlatform` (that platform is the
  six-skull Harrower ritual), so it is a trophy only. It also has no cliloc; the
  item is named in its constructor and falls back to the generic label number.
- `HellishSightLenses` is a `Glasses` subclass on the `Layer.Earrings` slot, as
  the pack had it, and Soth's pair is visual-only: it does not appear on his
  corpse. Any copy a player holds is ordinary glasses that drops on death and is
  repairable by tinkering. Because the base class changed from `BaseHat` to
  `Glasses`, a `HellishSightLenses` saved before 2026-12-17 would not deserialize
  cleanly; no such instance was found in `Saves/` and Soth has never been
  spawned here. If that assumption is ever wrong, a legacy `BaseHat` type would
  be needed to read the old record.
- The Black Rose pieces are only wearable loot; they are not in Soth's
  `GenerateLoot`, so they drop from his corpse equipment only.
- `ChampionSpawn.EndRestart` only rolls for Horror of Krynn when the spawner's
  `AllowHorrorOfKrynn` property is on (default off, serialization version 9), so
  ordinary altars keep the five-type rotation and Soth stays a seasonal
  appearance. Pinning an altar to him is still `Type = HorrorofKrynn` with
  `RandomizeType` off.
- The two graph nodes are untested in a live shard; neither has a "target is a
  player" refinement beyond `targets`. Their cooldowns are saved on the
  attachment in version 1, as recorded above.
