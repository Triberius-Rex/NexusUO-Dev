# The Ultima Store and promo codes

**Who this is for:** shard operators and GMs who price, stock and promote store
items. Players only need the first two sections.

## What the store is

The Ultima Store is an in-game shop opened from the client. Everything it sells
lives in a JSON catalogue on disk, so stocking it is a file edit plus a reload,
not a build. Prices are paid in the shard's configured currency (Sovereigns by
default), and purchases land in the buyer's backpack.

The stock store is already in place: 239 entries across `Featured` (6),
`Character` (23), `Equipment` (62), `Decorations` (109), `Mounts` (7) and `Misc`
(32). Those six names are the shop's tabs.

## Opening it

| Command | Access | What it does |
| --- | --- | --- |
| `[Store` | Player | Opens the store gump. |
| `[StoreReload` | Administrator | Re-reads `Data/UltimaStore.json` and confirms it to you in game. |

The gump refuses to open, with a message to the player, in three cases: the
store is turned off (`Store.Enabled` false), no currency is configured
(`Store.CurrencyImpl` set to `None`), or a non-staff character is somewhere with
a logout delay - in combat, for example. Staff at Counselor and above skip that last
check, which is useful while testing in a fight.

## The catalogue file

There is no stock count and no quantity per entry: an entry is either in the file
and therefore unlimited, or absent and unsellable. "Restocking" means adding an
entry or raising its `Cost`; "running out" is not a state the store has.

`Data/UltimaStore.json` is one array of entries. A real entry:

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

| Field | Meaning |
| --- | --- |
| `ItemType` | The item type to create. A name that does not resolve is logged and skipped, so one typo cannot empty the store. |
| `NameNumbers` | Display name as cliloc numbers; plain strings are accepted too. Never leave it empty - name-driven entries then fail to build. |
| `Tooltip` | Cliloc number for the hover text. |
| `ItemID` | Graphic shown in the gump. |
| `GumpID` | Optional gump graphic; `0` for none. |
| `Hue` | Colour of the graphic. |
| `Cost` | Price in the configured currency, before `Store.CostMultiplier`. |
| `Category` | One of `Featured`, `Character`, `Equipment`, `Decorations`, `Mounts`, `Misc`. Anything else is filed under `Misc`. |
| `Constructor` | Optional. Names one of the special build routines below. Omit it for a plain item. |

`Constructor` exists because several entries share a type but differ in
contents or quality: hair dye colours, Tokuno pigments, soulstone kinds, house
deeds, forged metal charges, order covers. If you name a routine that does not
exist, the loader warns and falls back to the routine matched on `ItemType`,
and the entry sells as a plain item when there is none.

Point `Constructor` at one of: `ConstructHairDye`, `ConstructHaochisPigment`,
`ConstructPigments`, `ConstructEarrings`, `ConstructRobe`,
`ConstructMiniHouseDeed`, `ConstructRaisedGarden`, `ConstructLampPost`,
`ConstructForgedMetal`, `ConstructSoulstone`, `ConstructMerchantsTrinket`,
`ConstructBOBCoverOne`, `ConstructBOBCoverTwo`, `ConstructHitchingPost`.

## Changing what the store sells

1. Edit `Data/UltimaStore.json` with the shard running or stopped; the file is
   only read into memory.
2. Run `[StoreReload` as an Administrator. Nothing picks up the file on its own.
3. Open `[Store` and check the entry appears under the right tab with the right
   price.

`Data/UltimaStore.json` is tracked in Git, so a fresh checkout has the catalog.
If the file is removed, the built-in seed writes exactly one Soulstone entry.

## Buying

- The cart holds `Store.CartCapacity` different entries (10 by default).
- Search is available from the gump, and the list sorts by name, price either
  way, and newest or oldest.
- A bought item is built, then placed in the buyer's backpack. If the buyer has
  no backpack, is not alive, or the pack is full, the item goes to the buyer's
  bank box instead.
- If the backpack and the bank box both refuse the item, the purchase is
  cancelled. The item is not created, no currency is taken, and the entry stays
  in the cart so the buyer can try again after freeing space. The buyer sees
  "There is no room in your backpack or your bank box. The purchase was
  cancelled and you were not charged."
- A constructor that throws or returns nothing fails the purchase with a message
  instead of charging for an item that does not exist.

## Settings

All are keys in the shard configuration file:

| Key | Default | Meaning |
| --- | --- | --- |
| `Store.Enabled` | `true` | Master switch for opening the store. |
| `Store.CurrencyImpl` | `Sovereigns` | `Sovereigns`, `Gold`, `PointsSystem` or `Custom`. `None` closes the store. |
| `Store.CurrencyName` | `Sovereigns` | The word shown for the currency. |
| `Store.CurrencyDisplay` | `true` | Show the balance in the gump. |
| `Store.PointsImpl` | `None` | Which points system backs the balance, when using points. |
| `Store.CostMultiplier` | `1.0` | Multiplies every price; `1.5` is a 50 percent markup. |
| `Store.CartCapacity` | `10` | Different entries one cart may hold. |
| `Store.Website` | `https://uo.com/ultima-store/` | Link the gump offers to the real-money store. |

## Promo codes

Codes live in `Data/PromoCodes.json`, in two tracks plus a milestone list:

```json
{
  "StandardCodes": { "StarterPack": ["FORGE-START-2026"] },
  "TimedCodes": {
    "FoundersPack": [
      { "Code": "FORGE-START-2027",
        "ValidFrom": "2026-11-06T00:00:00Z",
        "ValidTo": "2026-12-06T00:00:00Z" }
    ]
  },
  "MilestoneCodes": ["FORGE-MILESTONE-2026"]
}
```

- The key under `StandardCodes` or `TimedCodes` is the **category**, and the
  category decides the reward. Only three are implemented: `StarterPack`
  (a starter pack in the backpack), `SoulStoneTokens` (a soulstone token) and
  `FoundersPack` (a commemorative gift box). Any other category redeems but
  tells the player to contact staff, so check the spelling before a campaign.
- Standard codes are permanent entries and are consumed on redemption: the code
  is removed from the file so nobody else can use it.
- Timed codes carry `ValidFrom` and `ValidTo` in UTC; outside that window the
  player is told the campaign has not opened or has expired.
- `MilestoneCodes` changes how a code is locked, not what it gives. A milestone
  code stays in the file after redemption and is locked per account, so every
  account can claim it once. A code missing from that list is ordinary, even if
  it sits in the timed track - a typo there silently leaves it ordinary.

| Command | Access | What it does |
| --- | --- | --- |
| `[PromoReload` | Administrator | Re-reads the code file and milestone list, clearing what it had. |
| `[PromoSave` | Administrator | Writes the current code state, including codes consumed since the last save. |

Players redeem in the gump's promotional-code panel, by typing the code and
confirming.

**Locks.** An ordinary code is locked per category and account: one account can
claim one starter pack and one founder pack, not several of either. Milestone
codes are locked per code and account, and do not touch the category tags, so a
milestone and an ordinary code never block each other. All locks persist on the
account.

**Failed attempts.** Five unknown codes within ten minutes block redemption for
ten minutes, and the player is told how long is left. The block survives a shard
restart. A valid code clears the record, including one that is already claimed
or outside its window, so typos from earlier do not pile up.

## Common mistakes

- **Empty `NameNumbers`.** The entry loads, but name-driven constructors return
  nothing and the purchase fails. The loader warns about it.
- **Translated or replaced names.** Hair dye, pigment, house deed and forged
  metal entries match on the catalogue's names. Renaming them breaks those
  entries.
- **A category that is not one of the three reward categories.** The code
  redeems and the player gets an error instead of a reward.
- **Editing the loaded file and expecting it live.** Nothing changes until
  `[StoreReload` or `[PromoReload`.
- **A block that seems to last too long.** The ten-minute block and its window
  survive a restart; a valid code clears the block.

Selling items for **gold from a vendor** is a different system: `[VendorStock`
authoring belongs with prototype vendors, not this catalogue. See
`commands.md` and `prototyping-framework.md`.

Need the internals? `../Engineering/ultima-store.md` covers the constructor map,
the lock tags and the exact redemption order.
