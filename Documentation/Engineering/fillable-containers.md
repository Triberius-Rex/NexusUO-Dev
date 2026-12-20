# Fillable containers

## Purpose and the problem it solves

A `FillableContainer` is a chest, crate, box, barrel or bookcase that fills
itself: it picks a trade, puts that trade's goods inside, locks and traps
itself, and refills itself later when a player has emptied it. The trade it
picks comes from `FillableContent.Acquire(loc, map)`, and that method used to
read one thing only — the nearest vendor. It walked every mobile within 60
tiles and took the trade of the first vendor whose class it knew (`Mage`,
`Alchemist`, `Provisioner`, `Armorer` and so on).

That rule works in a town and fails everywhere else. A dungeon has no vendor, so
`Acquire` returned null, `m_Content` stayed null, `Respawn()` returned on its
first line, and `CheckRespawn()` could not start a refill timer because it also
needs the trade. A fillable chest dropped in a dungeon was empty for ever, and
`[CheckFillables` — the repair tool — failed on it for the same reason.

This change adds a region fallback: when no vendor is in reach, a container
inside a dungeon takes its trade from the region, so the chest fills as soon as
it enters the world.

**This does not fill the dungeon chests that decoration places today.** Those
are `WoodenChest`, `MetalChest`, `MetalGoldenChest`, `LargeCrate`, `Barrel` and
`FullBookcase`, which are plain `LockableContainer` classes with no fill code at
all (see "The decoration chests" below). The fallback fills `Fillable*` classes.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Items/Containers/FillableContainers.cs` | `FillableContainer`, its subclasses (`FillableWoodenChest`, `FillableBarrel`, ...), `FillableContent`, `FillableContentType`, `Acquire`, `AcquireByRegion`, `Respawn`, `GenerateContent` |

Nothing else is touched. `DungeonRegion` (`Scripts/Regions/DungeonRegion.cs`),
`Region.Find` and `FillableContentType` already existed.

## How it works

### Choosing a trade

`FillableContent.Acquire(Point3D loc, Map map)` is called from
`FillableContainer.AcquireContent()`, which runs on `OnMapChange`,
`OnLocationChange`, from `[CheckFillables` and, since this change, from
`CheckRespawn()`.

The method now has two steps:

1. **Vendor scan, unchanged.** `map.GetMobilesInRange(loc, 60)`, nearest vendor
   wins, `m_AcquireTable[mob.GetType()]` maps the vendor class to its trade. A
   chest in a town keeps the trade of the shop it stands in.
2. **Region fallback, new.** Only when the scan found nothing:
   `AcquireByRegion(loc, map)` runs `Region.Find(loc, map)` and, when the region
   `IsPartOf<DungeonRegion>()`, returns one random entry of `m_ContentTypes` —
   all 35 stock trades, chosen by `RandomContentType()`. Any other region
   returns null, which is the old behaviour. The three-argument overload
   `Acquire(loc, map, out bool fromRegion)` says which path answered; the
   two-argument one stays for callers that do not care.

`IsPartOf<DungeonRegion>()` walks up the region tree, so a named sub-region
inside a dungeon (`WrongLevel3`, `BlackthornDungeon`, `ExodusDungeonRegion`,
`MondainRegion` and the other `DungeonRegion` subclasses) matches too.
`Data/Regions.xml` declares 68 `DungeonRegion` entries.

### Refilling

`CheckRespawn()` used to require a trade to be present already:

```csharp
bool canSpawn = m_Content != null && !Deleted && ...;
```

It now calls `AcquireContent()` first when `m_Content` is null. `AcquireContent`
sets the trade and runs `Respawn()`, which generates the items, sets the lock and
the trap, and calls `CheckRespawn()` again — that inner call sees the trade and
starts the refill timer. If the fallback finds nothing either, the method removes
any timer and returns, as before.

The three callers that reach this path with no trade:

- `CheckPostLoad()`, run from `Initialize()` after `World.Load()`, for every
  container that was saved without a running timer — so a dungeon chest that has
  been empty since before this change fills on the next start,
- `OnItemRemoved` — a player empties a chest and the refill check comes back,
- `Respawn()` itself.

### What a filled chest looks like

`Respawn(all)` generates `MaxSpawnCount` (3 to 5, rolled in the constructor)
items when `all` is true and `AmountPerSpawn` — one item — when it is false,
locks the container from `m_Content.Level`, and gives it a poison or explosion
trap on level 2 and above. `AcquireContent()` takes the one-item path, so a
fresh chest starts with one trade item, and each refill adds one more. The
level comes from the rolled trade:

| Level | Trades | LockLevel / Max | RequiredSkill | Trapped |
| --- | --- | --- | --- | --- |
| 1 | 25 of them | -10 / 20 | 0 | 4 in 5 |
| 2 | 8 of them | 20 / 60 | 30 | always |
| 3 | 2 of them | 50 / 90 | 60 | always |

An always-trapped chest gets one trap, with a 25% chance of a second and a
further 25% of a third.

### The loot pack

A chest that took its trade from the region also gets a loot pack. `Respawn()`
calls `RerollLoot()`, so the pack is rolled on the first fill and again on every
refill. The pack lies **loose in the chest**, not in a bag: the player has to
pick the lock and disarm the trap, and then takes one item per pick instead of
opening a bag first.

```csharp
private void RerollLoot()
{
    ClearLoot();

    if (!m_DungeonLoot || Deleted)
    {
        return;
    }

    var pack = new Bag(); // never enters the world

    RollLootPack().Generate(this, pack, LootStage.Death, 0, false);

    var rolled = new List<Item>(pack.Items);

    for (int i = 0; i < rolled.Count; ++i)
    {
        Item item = rolled[i];

        if (item.Deleted)
        {
            continue;
        }

        DropItem(item);

        if (!item.Deleted)
        {
            m_LootItems.Add(item);
        }
    }

    pack.Delete();
}
```

`LootPack.Generate` needs a container, so the roll goes into a temporary `Bag`
that never enters the world; each item is then moved into the chest and its
reference is kept in `m_LootItems`. `ClearLoot()` deletes the tracked items
first, but only while `item.Parent == this`, so an item a player has carried off
is left alone and a chest never keeps the loot a player left behind.

`GetItemsCount()` skips `m_LootItems`, so the pack does not count towards
`SpawnThreshold`. It counts only the trade goods, and that is what keeps the
restock timer running: a `Rich` pack adds up to six entries and a gold stack,
which would otherwise fill the chest on its own.

A version 4 chest still holds its pack in one bag. `Deserialize` keeps that bag
in `m_LegacyLootBag` and adds the chest to `_PostLoadUnpack`; `CheckPostLoad()`
— called from `Initialize()` after `World.Load()` — runs `UnpackLegacyLoot()`,
which moves the bag's items into the chest, tracks them, and deletes the bag. A
bag a player carried off has `Parent != this` and is left alone.


`RollLootPack()` picks the tier on one roll of 10,000:

| Roll | Tier | Chance | Gold |
| --- | --- | --- | --- |
| 0 – 4999 | `Rich` | 50.00% | 275 to 650 |
| 5000 – 7666 | `Average` | 26.67% | 125 to 245 |
| 7667 – 8999 | `Meager` | 13.33% | 50 to 98 |
| 9000 – 9666 | `Poor` | 6.67% | 25 to 49 |
| 9667 – 9999 | `FilthyRich` | 3.33% | 706 to 1300 |

The chest is passed as the source and the bag as the container, so the pack's
magic items are rolled against the chest's own map for their Tokuno, Mondain and
Stygian variants. A null source would throw inside `LootPackEntry.IsStygian`.
`UltraRich` and `SuperBoss` are never rolled.

`m_DungeonLoot` and the `m_LootItems` list are written to the save at
`FillableContainer` version 5; a version 4 save still has its old `m_LootBag`,
which the post-load unpack lays out as loose items, and a version 2 save reads
the flag as `false` and has no loot. A chest restocks until `GetItemsCount()`
passes `SpawnThreshold` — two or three refills with one trade item each — and
starts again once a player has emptied the trade goods.

## Decisions

- **Vendor scan first.** A chest inside a shop must keep that shop's goods.
  The fallback only runs when the scan fails, so no town chest changes its
  contents.
- **Dungeons only.** A town chest with no vendor within 60 tiles is usually a
  mistyped decoration line, and the fix is the `ContentType=` parameter, which
  sets the trade directly and needs no vendor. Giving every region a silent
  default would hide that mistake. Wilderness and house regions keep the old
  behaviour.
- **A random trade from all 35.** A dungeon has no shop of its own, so no
  single trade is more right than another, and one fixed trade makes every
  dungeon chest hold the same goods. The roll covers the whole `m_ContentTypes`
  array, so a chest can hold potions, food, tools, armour or books. Rejected: a
  fixed `FighterGuild` (uniform loot in every dungeon, and the earlier
  version of this change), a hand-kept dungeon shortlist (a second list to
  maintain, with no data to justify which trades belong), and a weight by
  dungeon depth (no depth data exists per chest).
- **The trade rolls once.** `m_Content` is serialised with the container, so
  the trade is written once and kept. The roll runs only while the trade is
  null — a fresh container, or one saved before this change — so a chest does
  not change its goods between reloads.
- **A weighted loot pack, not one tier.** Trade goods are a shop's stock, so
  on their own a dungeon chest holds potions or bread and no coin at all. A
  pack gives it gold and a chance at a magic item. `Rich` is the anchor at
  half the chests because it is the tier a dungeon chest is worth; the rest
  falls away on a halving curve so `Average` is second, `Poor` and `Meager` are
  uncommon, and `FilthyRich` is the rare find at 1 in 30. Rejected: `Poor`
  only (an earlier version of this change — too little to be worth opening),
  an even roll over all seven tiers (`Poor` and `SuperBoss` would be equally
  likely, which is neither useful nor fair), and `UltraRich` or `SuperBoss`
  inside the roll (1,600 to 3,000 gold every ten minutes from one chest).
- **The tier is rolled again on every refill.** A chest that refills for ever
  would otherwise hold its first pack until someone took it, and the tier is
  invisible to the player anyway. Rolling again keeps the odds live: empty a
  chest and the next restock is a new roll. Rejected: keeping the first roll (a
  chest that paid out `Poor` stays cheap for ever), and re-rolling the trade too
  (the trade sets the chest's goods and its lock level; changing it between
  refills would change the lock out of nowhere).
- **Loose goods, not a bag.** The chest is opened under attack: the player
  picks the lock, disarms the trap, and takes the best item first. A bag adds an
  extra open and a second window, and it hides what is worth taking. Rejected: a
  bag (the earlier version of this change), and a bag the chest opens by itself
  (still one extra window, and the player cannot see the items in the chest
  window).
- **Track the loot items in a list.** A loose pack has no single item to delete
  on the next refill, so `m_LootItems` holds the serials of the items this chest
  rolled. `ClearLoot()` deletes a tracked item only while it is still inside the
  chest, so a player's pickings are never destroyed in their pack. Rejected:
  tagging each loot item with an attachment (one attachment per item, and the
  save grows), and deleting the whole chest on refill (it would lose its lock,
  trap and trade).
- **The pack does not count towards fullness.** `GetItemsCount()` skips
  `m_LootItems`, so the restock timer follows the trade goods only. Without
  that, one `Rich` pack pushes the count past `SpawnThreshold` and ends the
  restock cycle. Rejected: raising `MaxSpawnCount` to make room for the pack
  (the trade goods would grow too, and the lock level would no longer match the
  contents).
- **No per-region table.** Nothing in the data justifies a different trade for
  each of the 68 dungeon regions. A table can be added in `AcquireByRegion`
  later without touching the containers.

## The decoration chests

The containers a player sees in Covetous, Despise, Destard, Hythloth, Shame,
Deceit and Wrong come from `Data/Decoration/Britannia/_covetous.cfg`,
`_despise.cfg`, `_destard.cfg`, `_hythloth.cfg`, `_shame.cfg`, `_deceit.cfg`,
`_wrong.cfg` and their Felucca and Ilshenar counterparts. The lines name the
plain classes — for example `MetalGoldenChest 0x0E40` in `_despise.cfg` — and
give only points under it. Those classes have no fill code, so those chests are
empty by design, and this change does not touch them.

Making them hold items is a data change: replace the class name with a
`Fillable*` one and give the line a `ContentType=`, then regenerate the
decoration. `[Decorate` adds items, it does not replace them, so re-running it
over a world that already has the chests leaves a second chest on each spot.

### Converting the existing decoration chests

`[ConvertFillableChests` (Administrator) is the command the data change would
otherwise need. It scans every item in the world and replaces a plain
`WoodenChest`, `MetalChest`, `MetalGoldenChest`, `LargeCrate`, `SmallCrate` or
`Barrel` when all of these hold:

- the item is not inside another container and is on a real map,
- `Movable` is false (a chest a player can pick up is left alone),
- the container holds nothing (`TotalItems == 0`),
- the item stands inside a `DungeonRegion`.

The replacement is the fillable class with the same graphic
(`FillableContainer.FillableReplacement` maps the pair), placed at the same
location with the old hue. Its `OnMapChange` roll then picks a trade from the
region and rolls the dungeon loot pack, so the new chest fills at once. The old
chest is deleted only after the replacement got a trade. A chest outside a
dungeon, a movable chest and a chest with contents are counted as skipped and
left in place. `FullBookcase` has no fillable counterpart, so it is not offered.
The command is additive: run it once, and read the `Converted N ... skipped M.`
line.

## Verification status

- **Added 2026-12-19; built and the mapping unit test passed (see the build
  check below):** `[ConvertFillableChests` and `FillableContainer.FillableReplacement`
  were added; the mapping has a unit test, the world scan does not and has not
  been run.
- **Built:** `dotnet build NexusUO.sln --no-incremental`, 2026-12-09, 0 errors
  for the loose-loot change, written to a temporary `OutputPath` because the
  shard was running and holds the root binaries locked. The root build has not
  been run. The earlier fallback and tier work built on 2026-12-08. The 4
  warnings are the existing CA2022 pair in `Server/ArtData.cs` and
  `Server/FileIndex.cs`; both were fixed on 2026-12-10, so a build now reports 0
  warnings.
- **Not run:** nothing here has been seen at runtime. No chest has been
  watched filling from the fallback, no loose loot pack has been taken item by
  item, the load-time fill has not been observed, no refill timer has been seen
  firing, no refill has been seen replacing its pack, and no tier distribution
  has been measured over a sample of chests. Treat the lock, trap, refill and
  tier numbers above as what the code says, not as what was measured. The
  version 5 save has not been round-tripped, and the version 4 bag has not been
  seen being unpacked.

## Known gaps and the next step

- The dungeon decoration chests now have a conversion command
  (`[ConvertFillableChests`); the decoration data files themselves still name
  the plain classes, so a fresh `[Decorate` run adds plain chests again.
- Only dungeons have a fallback. Wilderness chests still need a vendor or an
  explicit `ContentType=`.
- `CanSpawnRefinement()` hands out refinement components only on Felucca, so
  Felucca fallback chests can contain one and Trammel ones cannot.
- The conversion command skips `FullBookcase` (no fillable class), movable
  chests and non-empty chests; there is no report file or dry-run switch.
- **Built 2026-12-19** after the conversion command was added
  (`FillableContainer.FillableReplacement`, `[ConvertFillableChests`,
  `Server.Tests/FillableReplacementTests.cs`); see the build and test check
  below. The test covers only the class mapping, and the world scan has not
  been run.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
