# Champion System

The altar-driven champion spawn is upstream's - four levels of spawns, a
champion, a skull trophy, power scrolls and a random restart - driven by one
table rather than one class per champion.

This document records only what this tree added to that system through the
DeathKnight import. It does not re-document the spawn engine itself.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Services/ChampionSystem/ChampionSpawn.cs` | The spawner item: levels, kills, altar, restart, champion pop |
| `Scripts/Services/ChampionSystem/ChampionSpawnType.cs` | `ChampionSpawnType` enum and `ChampionSpawnInfo.Table` |
| `Scripts/Services/ChampionSystem/ChampionSkull.cs` | Trophy item, hue per type |
| `Scripts/Services/ChampionSystem/ChampionSkullType.cs` | `ChampionSkullType` enum |
| `Scripts/Services/ChampionSystem/ChampionSkullPlatform.cs` | Six-brazier skull platform |
| `Scripts/Mobiles/Bosses/BaseChampion.cs` | Shared champion behaviour, skull drop, artifact lists |

## How it works

`ChampionSpawnInfo.GetInfo(type)` reads `m_Table[(int)type]`, so **the enum value
is the table index**: entries must be appended, never reordered, or existing
spawners answer with the wrong champion and level list.

`ChampionSpawn.EndRestart` re-rolls the type when `RandomizeType` is true, using
a hard-coded switch over the five classic T2A altars.

`BaseChampion.OnDeath` drops `new ChampionSkull(SkullType)` when the skull type
is not `None` and the map is Felucca, and `GetArtifact` picks from
`UniqueList` / `SharedList` / `DecorativeList`.

## Custom additions

- `ChampionSpawnType.HorrorofKrynn` appended after `Khaldun`, with a
  `ChampionSpawnInfo` row: champion `LordSoth`, level names
  `Bane` / `Challenger` / `Slayer`, and spawns `Skeleton`+`Wraith`,
  `Spectre`+`BoneMagi`, `UndeadKnight`+`Lich`, `LichLord`+`SkeletalDragon`.
- `ChampionSkullType.Lust` appended after `Death`, hue `0x455`.
- `ChampionSpawn.AllowHorrorOfKrynn` (GameMaster command property, default
  `false`): the spawner's rotation is `Utility.Random(5)` as before, and becomes
  `Utility.Random(6)` with `case 5: HorrorofKrynn` only when an admin turns this
  on. It is written as serialization version 9, read first in
  `Deserialize` (`case 9` then `goto case 8`), so version-8 saves load with the
  setting off. Setting `Type` directly to `HorrorofKrynn` works regardless; the
  toggle only governs the random roll.

### Decisions

- **Table row appended, not merged file.** The pack's `Distro Mods` copy of
  `ChampionSpawn.cs` predates this shard's timer-registry rewrite, so it was
  rejected as a replacement; only the enum, the row and the random case were
  taken.
- **Seasonal behind a switch, not in the default rotation.** Soth is a holiday
  centrepiece, so he should not turn up on ordinary altars year-round. A
  per-spawner toggle was chosen over a shard-wide static because it serializes
  with the spawner (no extra save file), is visible in `[props` next to
  `RandomizeType`, and lets one season's altar differ from another's. The
  rejected alternative was a global config flag, which would need its own
  persistence and could not express "this altar, this year".
- **Lust names itself.** `ChampionSkull.LabelNumber` is
  `1049479 + (int)type`, and there is no cliloc past `Death`. The Lust skull
  therefore sets `Name` in its constructor and `LabelNumber` falls back to the
  generic number instead of asking the client for a missing string.
- **No seventh brazier.** `ChampionSkullPlatform` builds the six skull ritual by
  hand, so a Lust skull is a trophy and cannot be placed there.

## Verification

- Build: `dotnet build Scripts/Scripts.csproj --no-incremental` - 0 errors, 38
  warnings.
- Reflection harness on the built assemblies: `ChampionSkullType.Lust defined:
  True`; `ChampionSpawnType.HorrorofKrynn defined: True`; `ChampionSpawnInfo`
  table now has 14 rows; `GetInfo(HorrorofKrynn).Champion` is
  `Server.Mobiles.LordSoth`.
- **Not verified in game:** no altar was placed, advanced or popped, and no
  skull was dropped.
- **Guard added 2026-12-10, built only:** `ChampionSpawnInfo.Validate()` checks
  that the table has one row per enum value, that each enum value equals its
  index, and that no row is missing a name, champion, level name or spawn level.
  `ChampionSpawnInfo.Initialize()` calls it, which `ScriptCompiler.Invoke` runs
  at startup, so a drift stops the shard with a message naming the row instead
  of quietly answering with the wrong champion. The table held 14 rows for 14
  enum values when the guard was added. The guard has not been seen rejecting a
  bad row, because no bad row exists to try it with, but it has been seen
  **passing at startup**: the shard was started once on 2026-12-10 with the
  current build, booted through script initialisation (where the guard runs) and
  reached `Listening: 127.0.0.1:2593`, the Kestrel hosts on 5000 and 5001, and
  `Initialized 751 Teleporter Regions.` with no exception in 278 log lines. A
  failing guard would have thrown there and stopped the boot.

## Known gaps

- Skull labels for the six shipped types are unchanged; only Lust needed the
  fallback, and it is the only custom type so far.
- Skull labels, the missing brazier and the `Layer.Earrings` lenses are carried
  in `../Engineering/death-knight.md`; this page does not repeat them.
- **Closed 2026-12-10:** the enum and table are now checked at startup (see
  Verification). `GetInfo` still clamps an out-of-range value to row 0, so a
  wrong enum value from a save file answers with the Abyss champion rather than
  throwing; the new guard catches a table that drifted, not a corrupt save.
