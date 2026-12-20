# Ultima Store and promo codes

## Purpose

The shard's Ultima Store is JSON-driven: the catalog lives in
`Data/UltimaStore.json`, not in a hard-coded registration table. This document
covers the catalog pipeline, the per-entry constructor mapping, and the
promotional-code redemption rules, including the per-account code lock and the
failed-attempt cooldown.

The catalog was previously unusable because every `NameNumbers` array was empty
and the constructors were stubs that returned `null`. It has been regenerated
from TrueUO's stock registration table so names, tooltips, item IDs,
gump IDs, hues, costs and categories all match the stock store.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Services/UltimaStore/UltimaStore.cs` | Catalog load/seed, constructor map, registration list, point spending, pending deliveries. |
| `Scripts/Services/UltimaStore/StoreEntry.cs` | One catalog entry: display data, price, category, `Construct` and the backpack / bank box / cancel delivery rule. |
| `Scripts/Services/UltimaStore/UltimaStoreGump.cs` | Store UI, search/sort/cart, promo-code entry field. |
| `Scripts/Services/UltimaStore/PlayerProfile.cs` | Per-account cart persistence. |
| `Scripts/Services/UltimaStore/SystemConfig.cs` | Store configuration, including `CostMultiplier`. |
| `Scripts/Services/UltimaStore/PromoCodeSystem.cs` | Promo JSON load/save, redemption, account locks, attempt cooldown, reward mapping. |
| `Data/UltimaStore.json` | Content data (tracked in git): 239 catalog entries. |
| `Data/PromoCodes.json` | Content data (tracked in git): standard and timed campaigns plus the milestone list. |

## Catalog format

Each entry is:

```json
{
  "ItemType": "SoulstoneToken",
  "NameNumbers": [1078835],
  "Tooltip": 1158405,
  "ItemID": 13044,
  "GumpID": 0,
  "Hue": 2721,
  "Cost": 1000,
  "Category": "Misc",
  "Constructor": "ConstructSoulstone"
}
```

- `ItemType` is resolved with `ScriptCompiler.FindTypeByName`. A missing type is
  logged and skipped; it must not take the whole catalog down.
- `NameNumbers` accepts cliloc numbers; the loader also accepts strings for
  hand-authored entries. Empty arrays now log a warning.
- `Constructor` is optional. When present it names a method in the
  `Constructors` dictionary in `UltimaStore.cs`. When absent, the loader falls
  back to `GetConstructorMapping` (type-name table), then to the type's
  parameterless constructor.
- An entry whose type has neither a mapped constructor nor a parameterless
  constructor is logged as an error and skipped, so the store cannot sell an
  item that will always fail to construct.

`StoreEntry.Construct` runs the delegate or `Activator.CreateInstance` inside a
`try/catch`. A constructor that throws or returns `null` logs the item type and
fails the purchase instead of crashing the gump or charging for nothing.

### Constructor fidelity

The constructor bodies are ported from stock `UltimaStore.cs` and use
`NameAt(entry, index)`, which returns `0` for a missing name instead of throwing
`IndexOutOfRangeException`. This matters for hand-edited catalogs.

| Constructor | Entries | Selection |
| --- | --- | --- |
| `ConstructHairDye` | 13 | `NaturalHairDye.Table[i].Localization == Name[1]` |
| `ConstructHaochisPigment` | 15 | `HaochisPigment.Table[i].Localization == Name[1]` |
| `ConstructPigments` | 19 | `PigmentsOfTokuno.Table[i][1] == Name[1]`, cast index to `PigmentType` |
| `ConstructEarrings` | 5 | `Name[0]` chooses the `AosElementAttribute` |
| `ConstructRobe` | 5 | `new HoodedBritanniaRobe(entry.ItemID)` |
| `ConstructMiniHouseDeed` | 20 | `Name[1]` matches `MiniHouseInfo.Info[i].LabelNumber`, with the two stock special cases first |
| `ConstructRaisedGarden` | 1 | Bag containing three `RaisedGardenDeed`s |
| `ConstructLampPost` | 1 | Movable, blessed `LampPost2` |
| `ConstructForgedMetal` | 2 | `Name[1]` selects 10-use or 5-use `ForgedMetalOfArtifacts` |
| `ConstructSoulstone` | 8 | `Name[0]` selects the `SoulstoneType` |
| `ConstructMerchantsTrinket` | 2 | `Name[0]` selects greater/lesser trinket |
| `ConstructBOBCoverOne` / `Two` | 2 | `BagOfBulkOrderCovers(12, 25)` / `(1, 11)` |
| `ConstructHitchingPost` | 1 | `new HitchingPost(false)` |

Per-entry `Constructor` avoids the ambiguity of type-only mapping:
`BagOfBulkOrderCovers` has two entries with different contents, and
`SpecialHairDye` entries are constructed as `NaturalHairDye` exactly as stock
does.

### How the catalog was rebuilt

The catalog was derived from the stock registration calls (upstream TrueUO base
commit `4e1c89f6a1892dc483e1cc1fbbec75077808e106`) rather than hand-edited.
The result is 239 entries, 152 unique item types, across `Featured` (6),
`Character` (23), `Equipment` (62), `Decorations` (109), `Mounts` (7) and `Misc`
(32). The stock file's two commented `DeluxeStarterPackToken` registrations are
not included because that type does not exist in this fork.

This JSON is content data and is tracked in git. Regenerating it from a later
upstream stock file should repeat the same parse: track the active
`cat = StoreCategory.*` assignment, split registration arguments on top-level
commas, convert decimal/hex literals, and keep the optional trailing constructor
name. Do not hand-write empty `NameNumbers`; constructors that read `Name[1]`
will return `null` and the purchase will fail.

## Delivery

`StoreEntry.Construct` builds the item, then decides where it lands:

1. **Backpack** — `m.Backpack.TryDropItem(m, item, false)`, only while the buyer
   has a backpack and is alive.
2. **Bank box** — `StoreEntry.TryBankBox` uses `m.BankBox`. The buyer is told the
   item went to the bank (`0x35`).
3. **Neither** — the item is `Delete()`d, the buyer gets `0x22` "There is no room
   in your backpack or your bank box. The purchase was cancelled and you were not
   charged.", and `Construct` returns `false`.

`UltimaStore.TryPurchase` adds an entry to `subtotal` only when its `Construct`
returned `true`, and calls `DeductCurrency` once at the end with that total. A
refused delivery therefore costs nothing: no currency is withdrawn,
`PlayerProfile.RemoveFromCart` is not called for the entry, and the item stays in
the cart so the buyer can retry after freeing space. The charge was already
correct before this rule (it only counted successful constructs); the change is
what counts as success.

`BankBox` carries unlimited weight (`DefaultMaxWeight` is `0`) but keeps the
container item limit, `Container.GlobalMaxItems` = 125, so a bank box does refuse
once its 125 slots are used.

The older pending-delivery path (`UltimaStore.AddPendingItem`, `PendingItems`,
`CheckPendingItem`) is kept only to drain items saved before this rule existed.
`Construct` no longer queues anything there, and `PlayerMobile` still calls
`CheckPendingItem` at login when a queue exists.

## Promo codes

### Data

`Data/PromoCodes.json` has two code tracks plus the explicit milestone list:

```json
{
  "StandardCodes": {
    "StarterPack": ["FORGE-START-2026", "FORGE-MILESTONE-2026"]
  },
  "TimedCodes": {
    "FoundersPack": [
      {
        "Code": "FORGE-START-2027",
        "ValidFrom": "2026-11-06T00:00:00Z",
        "ValidTo": "2026-12-06T00:00:00Z"
      }
    ]
  },
  "MilestoneCodes": ["FORGE-MILESTONE-2026"]
}
```

`[PromoReload` reloads the code tracks and milestone list; `[PromoSave` writes
the current in-memory state. Reload clears the collections first so a removed
file does not leave stale codes behind.

`MilestoneCodes` is the explicit marker. A code that is not listed there keeps
its ordinary behavior, even if it appears in `StandardCodes` or `TimedCodes`.
The milestone list only changes lock behavior; the code's category and reward
still come from its normal track.

### Locks

There are two lock types, and milestones use only the first:

1. **Per code (milestones only)** — `PromoClaimed_<sanitized code>`, for example
   `PromoClaimed_FORGE_MILESTONE_2026`. Once an account redeems a milestone, that
   account cannot redeem the same code again. The code stays in the catalog, so
   other accounts can still redeem it.
2. **Per category (ordinary codes)** — `StandardClaimed_<category>` or
   `TimedClaimed_<category>`. This is the existing category-wide gating, so one
   account cannot claim multiple starter packs or multiple founder packs.

Milestone codes do **not** check or set category tags. That means a category
lock earned by an ordinary code cannot block a separate milestone code, and a
milestone redemption cannot block ordinary codes in the same category. Ordinary
timed codes keep only the category lock; ordinary standard codes keep the
global single-use removal as well.

All tags are written to `Account` and persist with the account. A recognized
code resets the failed-attempt counter, including a code that is already claimed
or outside its timed window.

Ordinary standard codes are still removed from `StandardCodes` on redemption and
the JSON is saved, preserving the original global single-use behavior. Milestone
codes are never removed. `Save()` writes the current `StandardCodes`,
`TimedCodes` and `MilestoneCodes` sets; `[PromoSave` does the same on demand.

### Failed-attempt cooldown

Unknown codes are counted per account:

- 5 failed attempts inside a 10-minute window block redemption for 10 minutes.
- The records are saved to `Saves/Crucible/promo-attempts.json` (`LoadAttempts`
  / `SaveAttempts`), which the backup rotation keeps, so a restart no longer
  clears a block. Entries past both their window and their block are dropped at
  load.
- A blocked player gets the remaining minutes in a message and the gump does not
  add its generic "not recognized" message because `RedeemCode` returns `true`
  for a throttled attempt.
- A recognized code clears the account's record, so a legitimate player is not
  punished for earlier typos.

The threshold and windows are private constants in `PromoCodeSystem.cs`
(`MaxFailedAttempts`, `AttemptWindow`, `AttemptCooldown`). They are deliberately
not in `Data/PromoCodes.json` or `SystemConfig` yet; per-account throttling is a
security guard, not a campaign setting.

## Verification

- `dotnet build NexusUO.sln --no-incremental -v q` completed with **0 errors**
  and 4 warnings: CS8632 twice in `Server/HashUtility.cs`, CA2022 in
  `Server/ArtData.cs` and `Server/FileIndex.cs`. All four are pre-existing and
  were fixed on 2026-12-10; a build now reports 0 warnings.
- The regenerated catalog was checked programmatically: 239 entries, 152 unique
  types, all six categories, zero empty `NameNumbers`, 94 entries with named
  constructors and zero unknown constructor names.
- **Attempt records, 2026-12-19 (built; see the check below).** `AttemptRecord`
  is now serializable and `PromoCodeSystem.Configure` calls `LoadAttempts`;
  every change to the dictionary calls `SaveAttempts`. Not yet seen on a
  running shard.
- **Not runtime-verified.** The shard was not restarted, no store purchase was
  made, and no promo code was redeemed. The cooldown, account tags, milestone
  marking and each constructor's in-game result still need a live check.
- The bank-box fallback and the cancel-on-full rule build clean but have not been
  run: no purchase was made with a full pack, or with a full pack and a full
  bank box.

## Known gaps / next step

- `Data/UltimaStore.json` is tracked in Git, so a fresh checkout has the
  catalog. The default seed in `UltimaStore.cs` (`GenerateDefaultJsonTemplate`)
  writes one Soulstone entry if the file is removed.
- Milestones are marked by exact code string in `MilestoneCodes`; there is no
  admin command or per-code flag in the standard/timed arrays. A typo in the
  list silently leaves the code ordinary.
- `DeluxeStarterPackToken` is absent from this fork; its stock registrations
  remain commented out. Restore the type before re-enabling them.
- Constructor selection depends on the catalog's localized names. If names are
  translated or replaced with strings, the name-driven constructors
  (`HairDye`, `HaochisPigment`, `Pigments`, `MiniHouseDeed`, `ForgedMetal`) will
  return `null` and the entry will fail to purchase.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
