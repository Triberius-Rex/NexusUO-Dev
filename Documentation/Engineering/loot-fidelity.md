# Loot fidelity

## Purpose and the problem

Loot is the part of a shard players test hardest and the part an emulator is least
able to justify. "This creature drops what the official game dropped" is currently
unverifiable here, for a structural reason: a creature's drops are not written down
anywhere. A `LootPack` is a *composition* of four independent layers, so no single
file states the outcome.

- `LootPackEntry` — a chance per entry (`Chance = (int)(100 * chance)`, compared
  against `Utility.Random(10000)`) rolled over a weighted `LootPackItem[]`.
- `LootPackItem.Construct` — the entry names a *category* (`typeof(BaseArmor)`,
  `typeof(BaseWeapon)`); the actual item comes from global tables
  (`Loot.RandomArmor`, `Loot.RandomWeapon`, `Loot.RandomJewelry`), filtered only by
  Tokuno/Mondain/Stygian region flags. `BaseArmor` draws become a hat 20% of the
  time, a constant inside that method.
- `LootPackEntry.Mutate` — 1% of non-stackable items become a `FireHorn`;
  `StandardLootItem` weapons/armor/jewels/hats run
  `RandomItemGenerator.GenerateRandomItem(item, killer, creature)`; instruments get
  a random slayer or are deleted.
- Luck — `LootPack.GetLuckChance()` = `pow(luck, 1/1.8) * 100` against
  `Random(10000)`, spent on the first entry that fails its roll only.

On top of that, `BaseCreature.GenerateLoot(LootStage)` makes loot stage-dependent
(`LootStage.Spawning` / `Stolen` / `Death`), and `Core.Expansion` is hardcoded to
`Expansion.EJ` in `Server/Main.cs:146`, so era gates evaluate as a modern shard.

For a preservation/continuation shard this is a correctness problem, not polish:
gold and item membership are the two things a player can measure over weeks.

## Data source

`D:\DBbackups\stratics_uodb.sql\stratics_uodb.sql` — MariaDB dump of the classic
Stratics database (content used with Stratics' permission). 4,107,966 bytes,
sha256 `5d70d436b3444ebc4e05b58f10610b7fa497d53c60d085d5b3fafce1fc963702`.

`item_hunters` (698 rows × 153 columns) holds the per-creature record. The loot
fields are structured, not prose:

| column | filled | meaning |
| --- | --- | --- |
| `GoldMin` / `GoldMax` | 698 | integer gold range (365 with a real range, 333 at 0–0) |
| `Loot` | 426 | standard drops, e.g. `1 Medium Level Scroll, Magic Items` |
| `LootCarved` | 192 | harvest yields, e.g. `4 Raw Ribs` |
| `LootSpecial` | 308 | rare drops, occasionally with explicit rates (`Paragon Chest (10%)`) |
| `LootOld` | 320 | pre-edit legacy text with gold embedded; 214 rows also have `Loot` |
| `Discover` | 662 | era attribution (`Day One`, `The Second Age`, `Age of Shadows`, publishes) |
| `Location` | 594 | comma-separated `item_atlas` IDs; atlas holds game coordinates for 408 of 480 |

`item_gameitem` (1,327 items) carries era gates `NeedsML` 65 / `NeedsSE` 15 /
`NeedsSA` 157, and `item_itemprops` (77 rows) carries Minimum/Maximum/MaxTotal per
property with per-slot applicability. The companion `wikibackup.sql` (613 MB,
~193,400 pages, ~318,400 revisions) is wiki prose, not structured loot; it is not a
loot source.

## Method (creature-first, pack-second)

Packs are a shared ladder, so a mismatch can mean either the creature is on the
wrong tier or the tier is wrong. Comparing packs to packs says nothing; comparing
each creature's record to the pack **it actually calls** does.

1. Walk `Scripts/**/*.cs`, brace-match every `class X : ...BaseCreature`, and collect
   the `AddLoot(LootPack.*)` calls in its body.
2. Parse the dump's `item_hunters` rows; normalise names (lowercase, strip
   non-alphanumerics) to join `OrcBrute` ↔ `Orc Brute`.
3. Compare `GoldMin`/`GoldMax` against the pack's fixed dice.

Pack gold dice, from `Scripts/Misc/LootPack.cs` (`LootPoor` … `LootSuperBoss`,
exposed as `Poor`/`Meager`/`Average`/`Rich`/`FilthyRich`/`UltraRich`/`SuperBoss`):

| pack | dice (current) | range | was |
| --- | --- | --- | --- |
| Poor | `2d13+23` | 25–49 | `2d10+20` / 22–40 |
| Meager | `4d13+46` | 50–98 | `4d10+40` / 44–80 |
| Average | `8d16+117` | 125–245 | `8d10+100` / 108–180 |
| Rich | `15d26+260` | 275–650 | `15d10+225` / 240–375 |
| FilthyRich | `6d100+700` | 706–1300 | `3d100+400` / 403–700 |
| UltraRich | `6d100+1600` | 1606–2200 | `6d100+600` / 606–1200 |
| SuperBoss | `10d100+2000` | 2010–3000 | `10d100+800` / 810–1800 |

## Measured result (2026-12-07)

Report: `Logs/LootAudit/loot-compare-20261207-163234.txt` (536 lines, dump hash
recorded in its header).

- 582 creature classes in code, 689 records, **377 matched by name**, 205 code-only,
  312 record-only.
- 249 matched creatures have a usable gold range: **103 LOW, 125 overlap, 13 HIGH,
  8 with no base pack**.

The ladder is systematically compresses upward:

| pack | n | record gold | median midpoint | dice midpoint | record/dice |
| --- | --- | --- | --- | --- | --- |
| Poor | 18 | 5–50 | 37.5 | 31 | 1.21 |
| Meager | 42 | 10–325 | 75 | 62 | 1.21 |
| Average | 63 | 50–2550 | 174.5 | 144 | 1.21 |
| Rich | 56 | 100–1600 | 450 | 307.5 | 1.46 |
| FilthyRich | 55 | 250–3000 | 900 | 551.5 | 1.63 |
| UltraRich | 7 | 700–3000 | 1800 | 903 | 1.99 |
| SuperBoss | 0 | — | — | — | no matched creature |

Examples: Leviathan (`FilthyRich`, 403–700) records 2600–3000; Ancient Wyrm and
Dragon (`FilthyRich`) record 1600–1800 and 1000–1200; Mistral is on `Average`
(108–180) against a record of 2550. In the other direction, Headless One (`Poor`,
22–40) records 5–10, Rotworm (`Meager`, 44–80) records 30, and Orc Scout (`Rich`,
240–375) records 125–175.

### After the retune (2026-12-07)

New dice were fitted to the **p25 of the record's `GoldMin` .. p75 of its `GoldMax`**
per tier, so each tier covers the middle half of the creatures that use it rather than
its outliers. `SuperBoss` has no matched creature, so it was set to stay above
`UltraRich` and bracket the record's 700–3000 top band.

| measure | before | after |
| --- | --- | --- |
| LOW (pack under record) | 103 | **37** |
| overlap | 125 | **181** |
| HIGH (pack over record) | 13 | **23** |
| no base pack | 8 | 8 |

Post-retune per-pack: Poor 25–49 vs median 37.5, Meager 50–98 vs 75, Average 125–245
vs 174.5, Rich 275–650 vs 450, FilthyRich 706–1300 vs 900, UltraRich 1606–2200 vs
1800.

The 23 HIGH cases are not regressions of the ladder; they are creatures that were
only "correct" while the ladder was too low. Lich Lord, Dread Spider, Elder Gazer,
Meer Mage and Valorite Elemental sit on `FilthyRich` with records of 400–650,
Gremlin/Orc Scout/Verite Elemental sit on `Rich` with 100–200, and Unbound Energy
Vortex sits on `UltraRich` with 700–950. Their tier assignment is the defect; a
shared dice value cannot cover a bimodal tier, so these move to per-creature
`LootGold` rather than prompting another ladder change.

### Item quantities, same retune (2026-12-07)

Every `LootPackEntry` in this file passes a literal `1` as its quantity, and an entry
yields exactly one item — so the quantity a kill produces is the **sum of the entry
chances**, not a per-entry number. Scaling quantity therefore means scaling chances:
saturate any entry at 100% and carry the remainder in a tail entry of the same item
array. Item *types* are untouched, because the `MagicItems*` arrays are unchanged.

Each tier's chances were scaled by the same factor its gold midpoint moved by:

| pack | items/kill before | after | factor | target | delta |
| --- | --- | --- | --- | --- | --- |
| Poor | 0.01 | 0.012 | 1.19 | 1.19 | −0.6% |
| Meager | 0.31 | 0.37 | 1.20 | 1.19 | +0.3% |
| Average | 0.85 | 1.10 | 1.29 | 1.28 | +0.5% |
| Rich | 2.14 | 3.24 | 1.51 | 1.50 | +0.5% |
| FilthyRich | 2.37 | 4.34 | 1.83 | 1.82 | +0.8% |
| UltraRich | 6.00 | 12.69 | 2.11 | 2.11 | +0.3% |
| SuperBoss | 10.00 | 19.04 | 1.90 | 1.92 | −0.8% |

Consequences worth knowing before this ships: an `UltraRich` corpse now carries about
13 magic items and a `SuperBoss` about 19, and a creature that calls a main pack more
than once multiplies that. The secondary packs (`Gems`, `MedScrolls`, `MageryRegs`,
`LootItem<T>` …) were **not** scaled — their quantity comes from the `AddLoot(pack,
amount)` call in each creature, which is a per-creature value and belongs with the
`LootGold` pass rather than a tier-wide change.

Rejected alternatives: raising the per-entry quantity argument (it is `1` by design —
one entry, one item); giving an entry a chance above 100% (the comparison is
`entry.Chance > Utility.Random(10000)` once per entry, so >100% still yields one item).

### Phase 2 worklist: wrong tier, missing packs (2026-12-07)

Generated by a read-only script; the full list is
`Logs/LootAudit/loot-worklist-20261207-170101.txt` (360 lines).

| finding | count | rule |
| --- | --- | --- |
| wrong tier | 59 | record gold does not overlap the pack dice and another tier scores better |
| missing supplementary pack | 57 | record names a drop category that no `AddLoot` call provides |
| no base pack | 8 | record has a gold range, class adds no base pack |
| class with no record | 205 | 38 name variants, 75 helper classes, 92 custom creatures |

Two corrections came out of the first run and are the reason the counts are
trustworthy: **treasure maps are not a loot pack** — they come from the
`TreasureMapLevel` property — and **carving is not a loot pack** — it comes from
`Hides` / `Meat` / `OnCarve` / `Scales`. Treating those as `AddLoot` categories
produced 91 map and 144 carved false positives; the detector now accepts the
property or carve member as satisfying them.

Largest tier moves: Mistral `Average` → `SuperBoss` (record 2550), Leviathan
`FilthyRich` → `SuperBoss` (2600–3000), Fairy Dragon `Rich` → `UltraRich`
(1500–1600), Virulent `FilthyRich` → `UltraRich` (2000–2600), Unbound Energy Vortex
`UltraRich` → `FilthyRich` (700–950), Rock Mite `FilthyRich` → `Rich` (250–320),
Arch Mage `Average` → `Rich` (542–623).

Category gaps across the 57: gems 19, necromancy scrolls 11, scrolls 8, potions 8,
treasure map 7, medium scrolls 4, low scrolls 3, carved 5, high scrolls 1,
necromancy reagents 2.

Caveats that make this a worklist rather than a defect list:

- A suggested tier for an outlier (Mistral at 2550 gold) most likely means
  `LootGold`, not promoting the creature to `SuperBoss` — the script cannot tell a
  mis-tiered creature from a record outlier.
- Subtype flags can be satisfied by specific items: `Lich` is flagged for necromancy
  scrolls while it already adds `LichFormScroll` and friends through
  `RandomLootItem`, so each section B row needs an eyeball.
- The 75 helper classes (`EffectSpawn`, `CreatureBackpack`, `BaseChampion`, …) add no
  base pack and are not creatures; they are listed only so they are not mistaken for
  unmapped content. The 92 custom creatures have no record by design.

## Decisions

- **Compare creature-first, not pack-first.** Accepted because packs are shared
  across 100+ creatures each; only the creatures' records can say what a pack should
  pay.
- **Treat the seven packs as a ladder and measure the ratio.** The measured ratios
  (1.21 → 1.99) are a single, explainable defect: the top of the ladder was compressed
  relative to the record.
- **Retune the shared ladder by percentile, not by the ratio.** Each tier's dice were
  fitted to p25(record `GoldMin`) .. p75(record `GoldMax`) of its own consumers
  (`LootPack.cs:488`, `:497`, `:507`, `:518`, `:531`, `:545`, `:566`). Accepted because
  a flat multiplier would have kept each tier's spread wrong and pushed `Poor` below
  the creatures that use it. Rejected: scaling every tier by its measured ratio
  (preserves the wrong shape); adding an eighth tier (scope, and the bimodal group is
  small enough for `LootGold`).
- **Scale item quantity as entry chance, not as a quantity argument.** Accepted because
  every entry's quantity is the literal `1`, so the only quantity a pack controls is
  how many entries fire; chances were scaled per tier and saturated at 100% with a
  remainder entry. Rejected: editing the quantity argument (no effect), and reusing
  one entry with a chance above 100% (the code compares once, so it still yields one
  item).
- **`SuperBoss` moved on inference only.** No matched creature uses it, so its dice
  (`10d100+2000`) were chosen to remain above `UltraRich` and to bracket the record's
  2000–3000 top band. This one number rests on ordering, not measurement.
- **`LootGold(int)` / `LootGold(int, int)` (`LootPack.cs:735`, `:740`) is the escape
  hatch** for creatures whose record does not fit a tier; 21 call sites already use it
  (e.g. `BlackSolenWorker` `LootGold(100, 180)`).
- **Reports go to `Logs/LootAudit/`** alongside the spawn audits, with the dump hash
  in the header so a report can be reproduced.
- **Read-only analysis.** No pack, creature or config was changed by this work.

Rejected alternatives:

- *Rebuild packs from the record directly.* Rejected before measurement: it would
  change 549 files' worth of behaviour with no baseline to judge it against.
- *Scrape the rendered Hunter's Guide pages.* Rejected once the database dump
  existed — the page composes its Loot line from `Loot` + `LootCarved` +
  `LootSpecial` + `GoldMin`/`GoldMax`, so scraping would reconstruct by guesswork
  what the columns state directly.
- *Use the wiki dump for loot.* Rejected: its infobox loot parameters are narrative
  ("chance at the artifact?").
- *Model rates first.* Rejected: the record carries almost no rates, and the gold
  and membership defects are large, measurable and cheap to fix.

## Audit tool and alias join (2026-12-19)

The join and comparison are now a script: `Tools/LootAudit/loot-audit.mjs`, with
`Tools/LootAudit/aliases.json` holding the curated class-to-record aliases.
Both live under `Tools/`, which `.gitignore` keeps on this machine only (the
same as `Tools/Ghost`), so a fresh clone does not have them. The script reads
the same dump read-only and writes `Logs/LootAudit/loot-audit-<utc>.txt` with
`--write`.

- **Alias table.** `aliases.json` holds 12 confident matches whose names differ
  between the code and the record (`SummonedAirElemental` to
  `Air Elemental (Summoned)`, `Fezzik` to `Fezzik The Ogre Cook`,
  `Navrey` to `Navrey Night-Eyes`, `Harrower` to `The True Harrower`, and so on).
  The tool applies them after the normalized-name join and reports them as alias
  matches.
- **LootOld and LootSpecial.** A record with an empty `Loot` uses `LootOld` as
  its drop list. `LootSpecial` is scanned for explicit `Name (NN%)` rates.
- **Item names to types.** Every class name in `Scripts/` is an index; each
  record drop phrase is normalized and matched to a class name (trying the
  plural forms too, with HTML tags removed first).
- **Supplementary packs.** Supplement pack names (`Gems`, `MedScrolls`, ...) are
  checked against a keyword list for each record, and `AddLoot(LootPack.LootItem<T>)`
  types are compared with the resolved record item types.

Result of the 2026-12-19 run: 581 creature classes, 697 records, **388 matched
(12 by alias)**, 193 classes with no record; 250 matched creatures have a usable
gold range with `LOW 34 / overlap 186 / HIGH 22 / no pack 8`; 106 records fall
back to `LootOld`; 308 records have `LootSpecial` and 3 explicit percentage
rates are found (`Hydra Scales 100%`, `Abcess Tail 100%`, `Paragon Chest 10%`);
293 unique drop phrases, **133 resolved to a class** and 160 not
(top unresolved: `Gems`, the five `Level N Treasure Map` names, `Medium Level
Scroll(s)`); specific `LootItem<T>` matches: 95 covered and 248 not; heuristic
supplementary category gaps: 60; 93 unmatched classes list token-overlap alias
candidates in the report.

Caveats: the pitch of the `missing` counts includes carving yields and category
words that are not item classes; the supplementary check is keyword-based and
not a replacement for a pack-by-pack review; and this is a data comparison,
not a runtime drop sample.

## Verification status

Ran: three read-only Bun scripts against the dump and the source tree (creature→pack
extraction with brace matching, dump parsing, name join, gold comparison, per-tier
percentiles). The numbers above come from those runs; the report file is their
output.

Checked the item retune by summing the entry chances of each base pack in
`LootPack.cs` and comparing against the previous totals times the gold ratio: every
tier landed within ±0.8% of its target (table above).

Built: `dotnet build NexusUO.sln -o <temp>` after both retunes — **Build
succeeded, 0 errors**, with the pre-existing `NETSDK1194` solution-output warning.
The build went to a temp directory because `NexusUO.exe` was running (PID 36400);
nothing was written into the repository root.

Not run: no runtime drop sampling, no in-game observation of a corpse, and
`[LootAudit` does not exist yet. Eleven files invoke a main pack twice (two on
`Rich`, three each on `FilthyRich` and `UltraRich`, two on `SuperBoss`, one on
`Meager`), so those creatures now receive double the new count — pre-existing
behaviour compounding a tier-wide change, not something this retune introduced.
This is a compile plus a static comparison of source and record: it says what the
code *would* drop, not what has been seen dropping.

## Known gaps

- **Alias table started, review queue open.** `Tools/LootAudit/aliases.json`
  holds 12 confident matches (`matched 388`, 193 classes with no record). The
  report lists 93 token-overlap candidates (`UndeadKnight` -> Bone Knight |
  Skeletal Knight | Shadow Knight, and so on); each needs a person to decide
  whether the class and the record are the same creature.
- **Item names mostly not resolved yet.** 133 of 293 unique drop phrases resolve
  to a class name; the unresolved 160 are mostly categories (`Gems`), treasure
  maps (`Level N Treasure Map`), scroll levels and HTML-wrapped names. The
  resolver is name-only and does not check that the class is an `Item` type.
- **Supplementary packs are compared by keyword, not reconciled.** The tool
  checks pack names against a keyword list and `LootItem<T>` types against
  resolved record types (95 covered, 248 not in the 2026-12-19 run); carving
  yields and category words inflate the missing count, and the record's item
  lists are not yet matched pack by pack.
- **`LootOld` is a fallback, not an era layer.** It is used only when `Loot` is
  empty; it is not filtered by era, and `LootSpecial` has only three explicit
  percentage rates to extract (the rest are plain names).
- **`Core.Expansion => Expansion.EJ` remains**, so any era-sensitive loot
  change is currently applied against a modern gate set.
- **Not run at runtime.** The tool is a source/dump comparison; no in-game drop
  sample exists. `[LootAudit` (roll N kills with a fixed seed and write the
  observed distribution) is still the next step after the join is trusted.

## Next step

Work the phase-2 worklist in order: section A (tier moves; use `LootGold` for the
record outliers rather than promoting them), then section B (missing categories).
The curated alias table now exists with 12 confident matches; extend it from the
93 token-overlap candidates listed in the 2026-12-19 report. The 92 custom
creatures and 75 helper classes need a policy decision, not code.

After that, add `[LootAudit`: roll N kills per template with a fixed seed, write the
observed distribution to `Logs/LootAudit/`, and compare it against the record — so the
next measurement is behaviour rather than intent.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
