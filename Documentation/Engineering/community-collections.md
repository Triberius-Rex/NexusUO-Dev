# Community collections

## Purpose and the problem it solves

The shard carries RunUO's community collections: donation boxes that turn goods
into shard-wide points, and points into tiers, titles and wearable rewards. The
Moonglow Zoo is the one players notice, because each tier it reaches puts another
animal in the zoo cages.

The collections code and the spawn engine do not call each other. They meet in
content: the zoo's cages *are* spawn nodes, and the pet-donation list names
creature types that must exist as tameable wild spawns somewhere in the world.
This page records that interface, measures whether the JSON spawn set still
supplies it, and names the one gap found.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Services/CommunityCollections/ICollection.cs` | `Collection` enum, `IComunityCollection` (spelling is upstream's) |
| `Scripts/Services/CommunityCollections/BaseCollectionItem.cs` | `BaseCollectionItem`: points, tier maths, `Donate`, `Reward`, `DonatePet`, `DecreaseTier`, decay timer start |
| `Scripts/Services/CommunityCollections/RoyalZooDonationBox.cs` | `MoonglowDonationBox`: the zoo's donation table, reward table, and `IncreaseTier` placements |
| `Scripts/Services/CommunityCollections/MuseumDonationBox.cs` | `VesperDonationBox`: the museum's donation and reward tables |
| `Scripts/Services/CommunityCollections/CollectionItem.cs` | `CollectionItem`, `CollectionHuedItem`, `CollectionTitle`, `CollectionTreasureMap`, `CollectionSpellbook` |
| `Scripts/Services/CommunityCollections/CommunityCollectionGump.cs` | The gump: donation pages, reward pages, hue pages, the amount prompt |
| `Scripts/Services/CommunityCollections/ConfirmRewardGump.cs` | Confirms a reward purchase |
| `Scripts/Services/CommunityCollections/ConfirmTransferPetGump.cs` | Confirms that a pet is destroyed for points |
| `Scripts/Services/CommunityCollections/SelectTitleGump.cs` | The title picker behind the paperdoll's titles list (upstream code in this folder) |
| `Scripts/Services/CommunityCollections/CollectionDecayTimer.cs` | One tick a day: `Points -= DailyDecay` |
| `Scripts/Services/CommunityCollections/CommunityCollectionNPCs/` | `BaseCollectionMobile` and the 12 Britain Library curators |
| `Scripts/Services/CommunityCollections/CollectionsSystem.cs` | `Saves/CommunityCollections.bin` for the NPC collectors only |
| `Scripts/Mobiles/AI/AIControlMobileTarget.cs` | The only place that knows a donation box accepts a transferred pet |
| `Scripts/Items/Artifacts/*`, `Scripts/Items/Resource/ZoogiFungus.cs` | The reward items themselves |

The box is placed by `Data/Mondain's Legacy/Trammel/Moonglow.cfg` and the Felucca
twin at `4538 1375 31`. `Data/objects.xml` also carries a catalogue entry for the
class. No command is registered for the system.

## How it works

### One interface, two kinds of collector

`IComunityCollection` holds the state and the two lists: `Donations` and
`Rewards`, both `List<CollectionItem>`. It has two implementations.

- **`BaseCollectionItem`** — an item you double-click. `MoonglowDonationBox`
  (graphic `0x9AA`, hue `0x48D`) and `VesperDonationBox` (`0xE7D`). Its state is
  serialized with the item, so it is part of the world save.
- **`BaseCollectionMobile`** — a frozen, non-walking vendor. These are the 12
  **Britain Library** sections, one curator each: Arabella the samurai (Folded
  Steel), Bonnie the master of trades (Trades), Corey the paladin (Light and
  Might), Enrico the thief (Skeleton Key), Filbert the mage (Wizard's
  Compendium), Joy the treasure hunter (Past Treasures), Margo the animal trainer
  (Understanding Animals), Odell the necromancer (Oil and Oubliette), Sam the
  fisher (Britannia Waters), Talbart the warrior (Mace and Blade), Xanthe the
  musician (Songs of Note), Zorda the artist (Arts Section). They hand their state
  to `CollectionsSystem`, which writes `Saves/CommunityCollections.bin` on world
  save. That file exists because a mobile's own save path was not enough to keep
  tier and title state across the original conversion.

Both open `CommunityCollectionGump` within two tiles.

`CanDonate` is the gate on who may give. The two boxes do not override it, so
anyone alive and in range may donate. Every library curator does override it and
requires `PlayerMobile.LibraryFriend`, which is set by speaking to Librarian
Verity; until then the curator refuses with cliloc 1074273, "You must speak with
Librarian Verity before you can donate to this collection."

### Points, tiers and decay

`CollectionItem.Points` is a `double` per donated unit; `Donate` multiplies by the
amount, rounds to `int`, calls `player.AddCollectionPoints(CollectionID, points)`
(the player's own reward balance) and adds the same number to the collector.

`BaseCollectionItem.Points` is the only setter that matters. It clamps at zero,
then runs `DecreaseTier()` while `Points < PreviousTier` and `IncreaseTier()` while
`Points > CurrentTier`.

| Field | Zoo | Museum |
| --- | --- | --- |
| `StartTier` | 1,000,000 | 10,000,000 |
| `NextTier` | 500,000 | 5,000,000 |
| `DailyDecay` | 100,000 | 100,000 |
| `MaxTier` | 10 | 12 |

For the zoo the opening thresholds are 1,000,000 for tier 1, 2,000,000 for tier
2, 3,500,000 for tier 3, 5,500,000 for tier 4, 8,000,000 for tier 5 and
28,000,000 for tier 10 — `PreviousTier` for tiers above 2 is
`StartTier * 2 + sum(i + 3 for i in 0..tier-3) * NextTier`, and `CurrentTier` adds
`(tier + 1) * NextTier` to it.

`CollectionDecayTimer` ticks once a day and subtracts `DailyDecay`. A zoo at
exactly tier 1 (1,000,000 points) falls back to tier 0 after ten days without a
donation, and `DecreaseTier` deletes the creatures of the tier it leaves.

### The zoo's two tables

Donations, 13 rows: gold at `0.06666` points (one point per 15 coins), the four
wolves at 30, slime and polar bear at 45, kirin, fire steed and swamp dragon at
250, fire beetle at 300, drake at 400, reptalon at 550.

Rewards run from 5,000 points (`ForTheLifeOfBritanniaSash`, a quest item) through
100,000 for the member wearables and the first title, 200,000 for the seven
statues, 350,000 for the eight statuettes, 550,000 for the three royal armour
sets, and 800,000 for `SpecialAchievementZooStatuette` and the top two titles.
`CollectionHuedItem` rows send the player to a hue page first; `CollectionTitle`
rows call `PlayerMobile.AddRewardTitle`, which refuses a title the player already
has.

### Pet donation

1. The player commands the pet to transfer (the `LastOrderType.Transfer` order)
   and targets the box. `AIControlMobileTarget.OnTarget` is the only code that
   turns that order into `new ConfirmTransferPetGump(box, location, pet)`.
2. `ConfirmTransferPetGump` re-checks that the pet is still alive, still belongs
   to the player and that the player is within two tiles, then calls
   `DonatePet`.
3. `BaseCollectionItem.DonatePet` accepts an exact type match, or one of three
   pairs through `MoonglowDonationBox.HasGroup`: `Dragon`/`Drake`,
   `Kirin`/`Nightmare`/`Unicorn` and `FireBeetle`/`Beetle`/`RuneBeetle`. The
   donated mob is deleted, then the table row's points are awarded. Anything else
   gets cliloc 1073113, "This Collection is not accepting that type of creature."

`BaseCollectionMobile.DonatePet` has no group pairs: it only matches the exact
type, and neither the museum nor the library has a pet in its table.

### Tier displays

`MoonglowDonationBox.IncreaseTier` builds 18 creatures over the ten tiers:
crane; five wolves; quagmire, bog thing, plague beast; two polar bears; yamandon;
changeling; wyvern; dragon and drake; reptalon; silver steed. Each is
`MoveToWorld`-ed to a fixed point inside the cages on the box's own `Map`, has
`Blessed = true` and `Tamable = false`, and is appended to `Tiers`, which the box
serializes. `DecreaseTier` deletes the mobiles of the last tier and drops the
list.

## Where the spawn system touches it

**In code: nowhere.** Grep for `XmlSpawner`, `JsonSpawner`, `SpawnDefinition` or
`TileValidator` across `Scripts/Services/CommunityCollections/` returns no
matches. The folder does not know that a spawn engine exists.

**In content: four places.**

### 1. The cages are ordinary nodes

Nineteen Trammel nodes fall inside the zoo footprint (4489–4539 by 1356–1397).
Their types and caps are the XML `<Points>` records unchanged, because the JSON
database was converted from those records. Six of them:

| Node | At | `Radius` | `TotalCap` | Entries |
| --- | --- | --- | --- | --- |
| `c4c1d755` | 4500,1382 | 10 | 5 | cat, chicken, dog, pig, sheep |
| `18c9c6b2` | 4506,1358 | 10 | 5 | brown/grizzly/black bear, dire wolf, timber wolf, grey wolf, cougar, panther, giant serpent, great hart |
| `78956263` | 4485,1387 | 15 | 7 | alligator, bullfrog, corpser, swamp tentacle |
| `7a6c4682` | 4519,1358 | 15 | 5 | alligator, bullfrog, gorilla, giant serpent, giant toad |
| `5d586ea8` | 4498,1394 | 10 | 5 | bears, wolves, cats, rabbits, birds |
| `6e350a72` | 4511,1394 | **0** | 6 | ice serpent, ice snake, polar bear, snow leopard, white wolf, frost ooze |

The cap is `min(<MaxCount>, sum of MX)` from the XML, so the ice cage keeps six
creatures out of a pool of six and the bear cage keeps five out of ten — the
"3 alive from a pool of 19" shape XMLSpawner had, now a node-level `TotalCap`.

### 2. Every donation type still exists in the spawn set

Measured over the 6,540 nodes and 25,140 entries of `Spawns/all_spawns.json` by
summing `MaxCount` per template name:

| Donated | Max creatures | Facets |
| --- | --- | --- |
| Dire wolf | 1,022 | Trammel, Felucca, Ilshenar, Malas, Tokuno |
| Timber wolf | 2,254 | Trammel, Felucca, Ilshenar, Malas, Tokuno, Ter Mur |
| Grey wolf | 2,070 | Trammel, Felucca, Ilshenar, Malas, Tokuno |
| White wolf | 315 | Trammel, Felucca, Malas |
| Slime | 254 | Trammel, Felucca, Ilshenar, Ter Mur |
| Polar bear | 320 | Trammel, Felucca, Ilshenar, Malas, Tokuno |
| Kirin | 14 | Malas, Ilshenar |
| Fire steed | 5 | Trammel, Felucca |
| Swamp dragon | 29 | Trammel, Felucca, Ilshenar |
| Fire beetle | 4 | Trammel, Felucca, Malas |
| Drake | 142 | Trammel, Felucca, Malas, Ilshenar |
| Reptalon | 8 | Malas |

The four expensive rows are the rare tames and are meant to be rare: kirin has no
Trammel or Felucca spawn, reptalon exists only on Malas, and fire steed has five
entries in the world.

### 3. None of them is locked against taming

`SpawnMobile` forces `Tamable = false` only on progressive nodes (see
`spawn-engine.md`, "Progressive nodes are untamable"). Of the 61 slime entries
exactly one sits in a progressive node; every other donation-type entry belongs
to a standard node, so the zoo's list is reachable by taming.

### 4. Taming and donating do not starve a cage

`ReleaseTamedCreature` removes a tamed creature from its node, drops
`CurrentCount` and queues a replacement on the node's own delay. A player who
tames the bear cage's dire wolf and donates it therefore costs the cage one
creature for one respawn delay, not one creature for ever. The donated pet is
already released, so `DonatePet`'s `Delete()` frees no node slot a second time.

### What this means for the zoo

The JSON spawn set is adequate for the collections system: the cages keep their
contents and caps, and all 12 donation types are present and tameable. Two
consequences are worth knowing:

- The tier animals are not owned by any node. `[SpawnAudit` lists them under
  "unattached mobiles (no JsonSpawnerAttachment at all)" — that is expected, not
  a leak, and nothing deletes them.
- Because they are `Tamable = false`, a player cannot donate the zoo's own
  display animals back to the zoo. There is no point loop.

## Decisions

- **Donation tables stay in C#, not in spawn data.** A spawn node can say "spawn
  a dire wolf"; it cannot carry the point value, the tooltip cliloc, the display
  graphic and the hue. Rejected: generating the zoo's list from the nodes in the
  zoo footprint, which would couple a reward economy to spawn editing.
- **The cages stay nodes, the display animals stay script-managed.** A node
  cannot be gated on tier, and a tier animal must appear and disappear with a
  points total, not a respawn delay.
- **The donated pet is destroyed.** That is the OSI behaviour and the confirm
  gump says so ("no possibility of recovery"); returning the pet would make the
  reward repeatable for one tame.
- **Group pairs only for the zoo box.** `HasGroup` lets a dragon count as a drake
  and a nightmare as a kirin, which is the upstream table. It lives on
  `MoonglowDonationBox` rather than on `BaseCollectionItem` because the museum
  has no pets.
- **Box state on the item, NPC state in a `.bin`.** Two collectors, two save
  paths; `CollectionsSystem` exists only because the NPC path needed one.

## Radius 0 nodes: zoo and Malas set

Of the 5,896 nodes that have an indexed XML record, 5,877 match the `<Range>`
exactly and eight differ for other reasons (mostly a hand-widened Ter Mur radius).
Eleven stored `Radius` 0 while the source record had a range, and `HomeRange`
kept the right number in every case. Five were in the zoo:

| At | XML `Range` | JSON `Radius` on 2026-12-19 | JSON `HomeRange` |
| --- | --- | --- | --- |
| 4512,1372 | 10 | 10 | 10 |
| 4531,1363 | 15 | 15 | 15 |
| 4512,1380 | 10 | 10 | 10 |
| 4530,1387 | 10 | 10 | 10 |
| 4511,1394 | 10 | 10 | 10 |

Checked on 2026-12-19 in `Spawns/all_spawns.json`: all five zoo coordinates now
carry the XML range, so the zoo part is closed. The six Malas vendor nodes at
976,512 / 976,527 / 1004,527 / 993,511 / 1003,513 / 989,519 now carry `Radius`
equal to their `HomeRange` (4, 4, 5, 5, 5, 4).

Effect: `TileValidator.FindValidSpawnTile` draws within `Radius`, so with 0 every
creature of the node starts on the node's single centre tile and only walks out
afterwards, because `RangeHome` still holds the right number. The cages stay
populated and stay tamable — this is a spread and look difference, not a broken
cage, and the creatures can still leave a blocked centre tile through their own
movement.

The six Malas radii were set in `Spawns/all_spawns.json` on 2026-12-19 to their
source ranges (`HomeRange` values 4/5); nothing else in the file changed.

## Verification status

Read, parsed and measured on 2026-12-11, with no shard session:

- **Read:** every file in the file map, plus `AIControlMobileTarget.cs`,
  `TileValidator.cs`, `SpawnDefinition.cs`, the taming section of
  `spawn-engine.md`, and both `Moonglow.cfg` placements.
- **Measured:** `Spawns/all_spawns.json` (6,540 nodes, 25,140 entries) and the
  `<Points>` records of `trammel.xml`, `felucca.xml`, `ilshenar.xml`, `malas.xml`,
  `tokuno.xml`, `termur.xml`, `doom.xml` and `AccurateSpawn.xml` (6,366 records),
  matched by `UniqueId`. Donation-type counts are the sum of `MaxCount`; facet
  lists are the distinct maps of the entries.
- **Not run:** no donation, no pet transfer, no tier change, no restart and no
  gump. The refill-after-tame behaviour is read from `ReleaseTamedCreature` and
  was already recorded as **built but not exercised** in `spawn-engine.md`.
- **Checked 2026-12-19:** `Spawns/all_spawns.json` has `Radius` 10 (15 at
  4531,1363) for the five zoo nodes at 4512,1372 / 4531,1363 / 4512,1380 /
  4530,1387 / 4511,1394, and `Radius` 4 or 5 for the six Malas vendor nodes at
  976,512 / 976,527 / 1004,527 / 993,511 / 1003,513 / 989,519.
- **Not verified:** whether the zoo cages now spread their creatures in game,
  and whether the zoo's NPC curators and the `.bin` file load cleanly on this
  shard. Nothing here has been seen at the keyboard.

## Known gaps and next step

- The zoo and Malas radii are set in the data; their look in game has not been
  checked.
- The zoo's tier points sit on the box, so a rebuilt world places a tier-0 box.
  Preserving the total across `[BuildWorld` is not implemented; a GM has to set
  `Points` in `[props` after a rebuild.
- Nothing here is visible to a player as a command. If an operator wants to audit
  a collection, the only surface is `[props` on the box or the curator.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
