# Factions

**Purpose:** the classic guild-faction war - four factions, eight contestable
towns, sigils and monoliths - running as an alternative to Vice vs Virtue. The
switch keeps one of the two systems on at a time, because both own the same
kill, skill-loss and reward rules.

The code is a port of ServUO `pub57` `Scripts/Services/Factions` (89 upstream
files, about 680 KB) into this tree. `Items/Equipment/FactionGargishArtifacts.cs`
is the one file added on top, so the folder holds 90. Five more imported files
sit under `Scripts/Mobiles/Factions/`: `BaseWarHorse.cs`, `CoMWarHorse.cs`,
`MinaxWarHorse.cs`, `SLWarHorse.cs` and `TBWarHorse.cs`. It is not a
reimplementation, and it is not an "era" mechanism: the shard is TrueUO based,
so the toggle is one on/off pair of switches with a veto, and nothing else.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Services/Factions/Core/Faction.cs` | `Faction` (abstract), `Settings` (`Enabled`, `NewCoMLocation`), join/leave rules, kill and silver rules, `ApplySkillLoss`, `ProcessTick` (sigil state and online leave checks), `HandleDeath`, the five `[Faction*` commands; `FactionKickCommand` (Kick, Ban, Unban) is registered in `Scripts/Commands/Generic/Commands/Commands.cs` |
| `Scripts/Services/Factions/Core/Persistence.cs` | `FactionPersistence`, the hidden `Item` that serializes every `FactionState` and `TownState` |
| `Scripts/Services/Factions/Core/PlayerState.cs` | one member's state (`KillPoints`, rank, sheriff, finance, leave timer); `Attach()` writes it to `PlayerMobile.FactionPlayerState` |
| `Scripts/Services/Factions/Core/FactionState.cs`, `TownState.cs` | serialization of faction and town state, including sigil and town ownership |
| `Scripts/Services/Factions/Core/Town.cs` | a contestable town, its stone, monolith, vendors and income tick |
| `Scripts/Services/Factions/Core/Generator.cs` | `[GenerateFactions`, `[DeleteFactions`, world placement of stones, monoliths and collection boxes, and `RemoveFactions()` (complete removal for switching to VvV) |
| `Scripts/Services/Factions/Core/Election.cs` | commander election and its timer |
| `Scripts/Services/Factions/Core/Keywords.cs`, `GuardList.cs`, `MerchantTitles.cs`, `Reflector.cs`, `StrongholdRegion.cs`, `SilverGivenEntry.cs`, `FactionItem.cs` | speech keywords, guard lookup, titles, instance discovery, stronghold region, silver cooldown, faction item base |
| `Scripts/Services/Factions/Definitions/` | the shape of a faction, stronghold, town, guard, rank and vendor (7 files) |
| `Scripts/Services/Factions/Instances/Factions/` | Council of Mages, Minax, Shadowlords, True Britannians |
| `Scripts/Services/Factions/Instances/Towns/` | Britain, Magincia, Minoc, Moonglow, Skara Brae, Trinsic, Vesper, Yew |
| `Scripts/Services/Factions/Items/` | sigil, monoliths, faction stone, join stone, town stone, silver, equipment (`Equipment/`), traps (`Traps/`) |
| `Scripts/Services/Factions/Items/Equipment/CollectionBox.cs` | `FactionCollectionBox`: one per stronghold; silver donation table (1 point per silver) and 36 `FactionCollectionItem` rewards (consumables and artifacts, human and gargoyle versions) with minimum rank; `LoadData()` fills both lists and `Deserialize` also calls it |
| `Scripts/Services/Factions/Mobiles/` | `FactionWarHorse`, guards (`Guards/`), vendors (`Vendors/`) |
| `Scripts/Mobiles/Factions/` | five imported war horse classes: `BaseWarHorse` and the Council of Mages, Minax, Shadowlords and True Britannians variants |
| `Scripts/Services/Factions/Gumps/` | join, leave, stone, election, finance, sheriff, town stone, vote, horse breeder, imbue (12 files) |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | `GetFactionAllegiance` / `GetEthicAllegiance` and `IsEnemy`; `FactionAllegiance` serialized at creature save version 34 |
| `Scripts/Mobiles/Normal/{ArchDaemon,Daemon,PitFiend,OgreLord,SilverSerpent,Wisp}.cs` | compiled faction and ethic alignments (see below) |
| `Scripts/Mobiles/PlayerMobile.cs` | faction login, logout, death and equipment hooks; `FactionPlayerState` |
| `Scripts/Skills/Stealing.cs` | sigil theft checks: free hands and Stealing skill |
| `Scripts/Services/Ethics/` | the Hero and Evil ethic ported with Factions (28 files); see [ethics.md](ethics.md) |
| `Config/Factions.cfg` | `Enabled`, `NewCoMLocation` |
| `Server.Tests/FactionToggleTests.cs` | the switch: default follows VvV, veto holds, and `Ethic.Enabled` follows `Settings.Enabled` |

## How the switch works

`Server.Factions.Settings.Configure()` runs at startup through
`ScriptCompiler.Invoke("Configure")` (`Server/Main.cs`), after the config files
are loaded and before any `Initialize()`.

```csharp
bool requested = Config.Get("Factions.Enabled", !Server.Engines.VvV.ViceVsVirtueSystem.Enabled);

if (requested && Server.Engines.VvV.ViceVsVirtueSystem.Enabled)
{
    requested = false;
    Console.WriteLine("Factions: Factions.Enabled=True is ignored because VvV.Enabled=True. Only one of the two systems can run.");
}

Enabled = requested;
Console.WriteLine("Factions: {0}.", Enabled ? "enabled" : "disabled");
```

- `Config/Factions.cfg` holds a bare `Enabled`, which the loader stores as
  `Factions.Enabled` (same scoping rule as `VvV.Enabled`).
- The default is the opposite of `VvV.Enabled`, so the two files cannot drift
  into a state where both systems are on with no message.
- VvV wins a conflict. The operator sees the console line, and the shard keeps
  one system.
- `Enabled` gates the join stone, the faction gump, sigil handling, guard AI,
  the login and logout hooks, the death handler and every command handler that
  checks it. `Settings.Enabled` is checked in the deserializers too, so a shard
  that starts with Factions off does not load membership, which is the upstream
  behaviour and the reason turning it back on does not restore old members.

## What had to change from upstream

This core is TrueUO/ModernUO lineage, not ServUO, so the port needed six kinds
of adaptation. Each one is a decision, not a preference:

| ServUO | This tree | Why |
| --- | --- | --- |
| `EventSink.Login += OnLogin` (`LoginEventArgs`) | `Scripts/Mobiles/PlayerMobile.cs` `OnLogin()` calls `Server.Factions.Settings.OnLogin(this)` | there is no `EventSink.Login` in this core; every system hooks in through `PlayerMobile.OnLogin()` |
| `EventSink.Logout += EventSink_Logout` (`LogoutEventArgs`) | `Faction.OnLogout(Mobile)` called from `PlayerMobile.OnLogout(Mobile)` | same reason; the core calls the virtual, not an event |
| `EventSink.PlayerDeath` (`PlayerDeathEventArgs`) | `EventSink.MobileDeath(Mobile, Container)` in `ShrineGem` | the only death event this core has |
| `OnSingleClick(Mobile)` | `OnAosSingleClick(Mobile)` | the core removed the classic label path; `Scripts/Network/PlayerPackets.cs` calls `OnAosSingleClick` for every click |
| `Core.ML`, `Core.SE`, `Core.AOS`, `Core.SA` | `Core.Expansion >= Expansion.ML` and so on | the booleans do not exist; `Core.Expansion` is fixed at `Expansion.EJ` |
| `new TimerCallback(x)`, `new TimerStateCallback(x)` | `Action` and lambdas | the Timer API takes `Action` |
| `Guild.NewGuildSystem`, `Guild.Type`, `GuildType.Regular` | the `Enemies` and `Alliance` checks only | this core has one guild system; `Guild` has no `Type` and no `NewGuildSystem` |
| `OrderType.Follow` | `LastOrderType.Follow` | the pet order enum was renamed here |
| `NetState.SupportsExpansion(Expansion.ML)` | `Core.Expansion < Expansion.ML` | `NetState` has no `SupportsExpansion` |
| `BaseCreature.FactionAllegiance`, `GetEthicAllegiance`, `Ethics.Player` | restored with the full Ethics port; `BaseCreature.FactionAllegiance` is a serialized property (creature save version 34), and the three `#region Ethics` blocks run in `Faction.HandleDeath` | Ethics is now part of the faction system instead of a rejected second service; see [ethics.md](ethics.md) |
| Creature hate checks used `Faction.Find(mob)` only | `GetFactionAllegiance` and `IsEnemy` call `Faction.Find(mob, true, true)` | without `creatureAllegiances: true`, one faction-aligned creature did not see another faction-aligned creature as an enemy; this is the fix for the reported missing auto-attack |
| Leave timer checked only on `OnLogin` and the `*what is my faction term status*` speech keyword | `Faction.ProcessTick` also checks online members who are leaving, with `CheckLeaveTimer` on a reverse pass | a player who stayed online past the 3-day `LeavePeriod` now leaves at the next 30-second tick instead of waiting for a relogin |
| `Election(Faction)` left `m_LastStateTime` at `DateTime.MinValue` | constructor sets `m_LastStateTime = DateTime.UtcNow` | upstream bug: the first `Pending` period expired at the first 1-minute election tick, so the 5-day pending period never ran. Saved elections still deserialize their stored timestamp |
| No compiled creature class set `FactionAllegiance` or `EthicAllegiance` | Arch Daemon, Daemon and Pit Fiend -> Shadowlords / Evil; Ogre Lord -> Minax / Evil; Silver Serpent -> True Britannians / Hero; Wisp -> Council of Mages / Hero | gives the shard standard faction creatures that fight rival factions and can award creature-kill Ethic Power; the Prototype Lab faction node still works for content-authored creatures |
| `FactionCollectionBox(Faction)` did not call `LoadData()`; only `Deserialize` did. Its base constructor also called `Init()` before `DailyDecay` was set | constructor calls `LoadData()` then `Init()` after setting `DailyDecay` | upstream bug: a freshly generated box opened an empty collection gump with no donation rows and no reward rows, so silver could not be donated and no faction equipment was listed until the box was saved and reloaded; the second `Init()` starts the daily decay timer that the base constructor ran too early to start |
| `Generator.RemoveFactions` removed only the `factions` weak collection and the five carried item types (`StrongholdRune`, `ShrineGem`, `EnchantedBandage`, `PowderOfPerseverance`, `Sigil`) | `RemoveFactions` also clears members, Commanders, town ownership, officials, treasuries, taxes, hired guards and vendors, war horses, traps and trap deeds, faction silver, faction item state, elections, Ethics players and collection-box points; `[DeleteFactions` reports the deleted count and `CreateWorld` shows the Factions delete entry while items remain | `[DeleteFactions` is the opposite of `[GenerateFactions`: switching to Vice vs Virtue left faction members, owned towns, guards, vendors, war horses and traps behind. `ViceVsVirtueSystem.Deserialize` already calls `RemoveFactions()` when VvV turns on after being off, so it now performs the full cleanup |

`Faction.HandleDeath` now has callers: `PlayerMobile.OnDeath` and once per credited
killer in `BaseCreature.OnDeath` (inside the normal `!Summoned && !m_NoKillAwards`
path). The handler starts with `if (!Settings.Enabled || victim == null) return;`.
For a creature victim it resolves `Faction.Find(bc, true, true)`, which covers
faction guards, controlled or summoned pets, and a creature's own
`FactionAllegiance`, so all of them take part in the 30-silver reward path. In
the 2026-12-20 scratch check, the default 50% tithe split the 30 silver into 15
for the killer's backpack and 15 for the faction treasury, and the reward
message named 15.

`PlayerMobile.FactionPlayerState` did not exist here and was added to
`Scripts/Mobiles/PlayerMobile.cs`, which is already a partial class. It is
deliberately **not** serialized: `FactionPersistence` owns the state and
`PlayerState.Attach()` re-links it on load. Serializing it in two places would
give two sources of truth.

`MovementType` in `BaseFactionGuard.cs` and `GuardAI.cs` is aliased to
`Server.Factions.AI.MovementType`; the name also exists in `Server.Mobiles`, so
the two would otherwise be ambiguous.

The ported files keep the upstream GPL-2.0 header and provenance. Licensing is
recorded separately in `licensing.md`.

## Verification status

- `dotnet build NexusUO.sln --no-restore -v:minimal` with all `NexusUO.exe`
  stopped on 2026-12-20: **0 warnings, 0 errors**.
- `dotnet test Server.Tests/Server.Tests.csproj --no-build` on 2026-12-20:
  **285 passed, 0 failed, 0 skipped**. `FactionToggleTests` adds
  `EthicsFollowsFactionsSwitch` beside the three switch tests; they call
  `Settings.Configure()` against the real `Config.Get` path with no `Config/`
  beside the test binaries, so they exercise the default and the veto, not an
  operator's file.
- **Scratch-world check, 2026-12-20.** A scratch copy ran on port 2594 with its
  own `Saves` folder and AutoSave off. The live shard and live `Saves/` were not
  touched. Observed with the build before the final `ProcessTick` and `Election`
  constructor edits unless stated otherwise:
  - `[GenerateFactions` printed `Factions generated!` and placed the True
    Britannians join stone at `1419,1622,20`, faction stone at `1330,1621,50`,
    Britain sigil at `1592,1680,28`, and town monolith/stone at `1592,1680,10`
    and `1588,1676,10`.
  - Join at the join stone worked: the join gump button, messages
    `cliloc=1010374` and `1005058`, and the faction stone gump opened for the
    joined member. The faction stone opened `ElectionGump` with Cancel only in
    Pending, and opened `LeaveFactionGump`. `[FactionElection` targeted at the
    faction stone opened `ElectionManagementGump` showing `Campaign` and
    transition `00:22:29:01`; that Campaign state had begun on the first timer
    tick because of the constructor timestamp bug.
  - Leave flow: `LeaveFactionGump` button 1 set the leaving state and printed
    `cliloc=1005065`; reopening the faction stone gave `cliloc=1005051`
    ("cannot use until finished quitting"). `[FactionKick` on self removed
    membership and allowed a rejoin. The full 3-day expiry was not waited out.
  - Creature auto-aggro: spawned an Ogre Lord (Minax) and a Silver Serpent (True
    Britannians) near each other on Felucca. Both were war flagged, the Ogre Lord
    attacked, and the Silver Serpent died in about 5 seconds (Ogre Lord had 24
    hits).
  - Sigil theft, corruption and town capture on Britain: with free hands and
    `Stealing 100`, using the skill on the Britain sigil gave `cliloc=1010586`;
    placing it on the True Britannians stronghold monolith for Britain was
    accepted; `[Set CorruptionStart 01/01/2020` and a 33-second wait let
    `ProcessTick` mark it corrupted; stealing it again and using it on the
    Britain town monolith captured the town for True Britannians (monolith hue
    1254). The town stone opened `TownStoneGump` with hire Sheriff, hire Finance,
    fire Sheriff, fire Finance and exit buttons.
  - Town finance and hired spawns: the faction stone transfer button moved
    10,000 silver from True Britannians to Britain (faction silver 10,000 -> 0).
    In Britain, `*i wish to access the city treasury*` opened `FinanceGump`;
    buying a Potion Bottle vendor hired one at the player tile (5,000 silver).
    `*i am sheriff*` opened `SheriffGump`; hiring a Henchman guard spawned one
    at the player tile (5,000 silver). Town silver went 0 -> 10,000 after the
    transfer, then 0 after both hires. The headless connection closed after the
    silver transfer; the state change was correct and the server exception log
    was not traced.
  - The two fixes made after this scratch session (online leave check in
    `ProcessTick` and `m_LastStateTime` in `Election(Faction)`) are covered by
    the final build and test run above, not by a fresh scratch session. The
    election Pending period was not re-observed on a fresh faction state.
- **Earlier scratch session, 2026-12-20:** the good-side and evil-side faction
  joins, player Power transfer, all eight powers per side and a Lab-aligned
  creature's 30-silver reward were exercised (details and GM aids in
  [ethics.md](ethics.md)); that session ran before the six compiled creature
  alignments and the fixes above.
- **Full removal, 2026-12-20:** `[DeleteFactions` now calls the widened
  `RemoveFactions()` in `Generator.cs`. It clears towns and their hires, faction
  members and state, the `factions` weak collection and loose faction items, all
  faction guards, vendors and war horses, Ethics players and collection-box
  points, then prints the deleted count. `PlayerMobile.ClearFactionCollectionPoints`
  drops the four faction collection entries. `CreateWorldData.HasGenerated(111)`
  now reports `WeakEntityCollection.HasCollection("factions")`, and the CreateWorld
  delete gump shows the Factions row while those objects remain even with Factions
  off. `ViceVsVirtueSystem.Deserialize` already called `RemoveFactions()`. The
  cleanup method was not run on a live shard in this pass. Build: 0 warnings,
  0 errors. `dotnet test` on the same build: 285 passed, 0 failed, 0 skipped.
- **Collection box fix, 2026-12-20:** a temporary harness against the built
  `Scripts.dll` created `new FactionCollectionBox(Minax.Instance)` with an
  initialised timer wheel and empty world tables. Result: `donations=1
  rewards=36 factionCollection=Minax nextTier=5000000 decay=100000`, the one
  donation was `Silver points=1`, all 36 rewards had `Faction == Minax.Instance`
  (0 null, 0 wrong) and ranged from 50 points (Greater Stamina Potion) to 5,000
  points (Ornament of the Magician, Inquisitor's Resolution, Mace and Shield
  Glasses, rank 10). The gump itself was not opened in a client, and a full
  donate-then-claim flow was not run on a shard after this fix. Build: 0
  warnings, 0 errors. The full test suite on the same build gave 283 passed and
  2 failed, both in `RewardLockTests` (`Mobile..ctor` and `Region.Find` throw
  `NullReferenceException` because that fixture has no world or map set up); the
  same two fail on a filtered rerun and are unrelated to Factions.
- **Still not verified in game:** 3-day leave expiry, a complete election
  candidate/vote/winner cycle, war horse purchase, trap placement/damage/silver,
  guard combat and vendor trade, `[FactionBan`/`[FactionUnban`, a save/reload of
  faction, election or town state, the collection box gump flow after this fix,
  and anything in the VvV notes below.

## Faction spawns, elections and leave flow

`[GenerateFactions` places no guards, vendors or war horses. Guard and vendor
spawns are created only from the town finance flow after a faction captures a
town:

1. The Commander moves 10,000 silver from the faction treasury to an owned town
   at the faction stone (Commander Options -> Transfer Silver).
2. The Commander appoints a player Sheriff and/or Finance Minister at the town
   stone.
3. The Finance Minister speaks `*i wish to access the city treasury*` inside the
   town and hires vendors from `FinanceGump`; the Sheriff speaks `*i am sheriff*`
   and hires guards from `SheriffGump`. Hires appear at the official's feet and
   cost town silver plus daily upkeep.
4. `*you are fired*` targets a hire for dismissal; `*i wish to resign as finance
   minister*` and `*i wish to resign as sheriff*` clear the posts. A town capture
   deletes all of that town's hired guards and vendors.

The horse breeder vendor opens `HorseBreederGump`, which sells `FactionWarHorse`
for 500 silver and 3,000 gold from the player's backpack. `Scripts/Mobiles/Factions/`
holds five imported spawnable war horse classes; they are not placed by the
generator.

Upstream `pub57` has no NPC that sells faction equipment; the five
`BaseFactionVendor` classes sell bottles, boards, iron ore, reagents and the war
horse only. Faction equipment comes from the `FactionCollectionBox` rewards
(`FactionCollectionItem` in `FactionEquipment.cs`) paid with collection points
from silver donated to the box, or from crafting an item and imbuing it with
faction properties through `FactionImbueGump` (needs a controlled town, silver
in the backpack and a nearby blacksmith, bowyer, tailor or mage). Both sources
are upstream behaviour; nothing was added.

Elections use `Election`: Pending 5 days, Campaign 1 day, Election 3 days, with a
1-minute timer (`Slice`). `CandidateRank` is 5, `MaxCandidates` is 10. Campaign
with no candidate returns to Pending; Campaign with one candidate appoints that
candidate; Election counts `Voter` entries and appoints the winner. Each faction
has its own `Election` inside `FactionState`. Staff can target a faction stone
with `[FactionElection` for `ElectionManagementGump` (button 1 has an empty
handler upstream, so the panel only shows state/candidates and can remove a
candidate or voter); `[FactionCommander` sets `Faction.Commander` directly.

## Known gaps and next step

- Creature faction allegiance covers guards, controlled or summoned pets, and
  creatures with `BaseCreature.FactionAllegiance`. Six standard classes now set
  it: Arch Daemon, Daemon and Pit Fiend (Shadowlords), Ogre Lord (Minax), Silver
  Serpent (True Britannians) and Wisp (Council of Mages). The Prototype Lab
  `creature.faction` node sets the property for content-authored creatures. The
  auto-hate fix in `BaseCreature.IsEnemy` compares those creatures through
  `Faction.Find(mob, true, true)`.
- The same six standard classes now set `EthicAllegiance` (Evil for Arch Daemon,
  Daemon, Pit Fiend and Ogre Lord; Hero for Silver Serpent and Wisp), so the
  creature-kill Power branch in `Faction.HandleDeath` can fire on Felucca for an
  opposing ethic member. This was added after the earlier scratch session and has
  not been re-tested at runtime. Content-authored Prototype Lab creatures still
  have no ethic side; see [ethics.md](ethics.md).
- **No automatic guard/vendor/war horse spawner exists.** This matches upstream
  `Generator`: town spawns come from the hire gumps only. A shard that expects
  `[GenerateFactions` to populate towns with guards or vendors will see none. The
  requested leave flow, cast/elect UI, town capture and hire flow are present;
  the remaining verification is listed under Verification status above.
- `Settings.Serialize`/`Settings.Deserialize` have no caller in this tree, and
  the notice list is not saved on its own. `Settings.AddDisabledNotice` is
  called from `FactionState.Deserialize` for saved members when Factions is off,
  and `Settings.OnLogin` is called from `PlayerMobile.OnLogin` and shows
  `BasicInfoGump(1155489)`. On this shard no saved faction members exist, so the
  list stays empty and the "factions were replaced" gump does not show. Left in
  place for a future migration.
- Switching VvV off leaves VvV silver, silver traders and VvV items in the
  world. `ViceVsVirtueSystem.Deserialize` calls `Server.Factions.Generator.RemoveFactions()`
  when VvV turns on after being off, so it now removes the faction system once at
  that switch. The two systems still cannot run together, and turning VvV off
  still leaves VvV objects in place.
- The switch is read at startup only. Changing it needs a restart, which is also
  what `[GenerateFactions` needs to place the stones.
## Gargoyles and the collection box

A gargoyle can only wear an item whose graphic is in `RaceDefinitions.GargoyleOnlyIDs`,
so a human-graphic artifact is out of reach even when its stats fit. The gargoyle
item for each slot in this tree:

| Slot (layer) | Human / elf item | Gargoyle item |
| --- | --- | --- |
| Chest | `PlateChest`, `PlateDo` | `GargishPlateChest`, `GargishStoneChest` |
| Legs | `ChainLegs` | `GargishPlateLegs`, `GargishStoneLegs`, `GargishLeatherLegs` |
| Gloves | `PlateGloves`, `LeatherNinjaMitts` | the kilt: `GargishPlateKilt`, `GargishStoneKilt`, `GargishLeatherKilt`, `GargishClothKilt` (all on `Layer.Gloves`) |
| Helm | `Kasa`, `DeerMask`, `BearMask` | none in this tree |
| Waist | `HalfApron` | `GargoyleHalfApron` |
| Cloak | `Cloak` | wing armor: `GargishLeatherWingArmor`, `GargishClothWingArmor` (on `Layer.Cloak`) |
| Earrings | `GoldEarrings` | `GargishEarrings` |
| Head area | glasses | `GargishGlasses` (on `Layer.Earrings`, not `Layer.Helm`) |
| Neck | `GoldNecklace` | `GargishNecklace` |
| Bracelet | `GoldBracelet` | `GargishBracelet` (rings and bracelets are open to all races anyway) |
| Shield | `OrderShield` | `GargishOrderShield` |

The collection box now lists ten gargish twins beside the human artifact, at the
same point and rank cost, and `FactionEquipment.CheckProperties` applies the same
faction overrides to both versions:

- already in the tree and only listed: `GargishCrimsonCincture`,
  `GargishFoldedSteelGlasses`, `GargishMaceAndShieldGlasses`,
  `GargishWizardsCrystalGlasses`;
- new in `Items/Equipment/FactionGargishArtifacts.cs`: `GargishHeartOfTheLion` and
  `GargishRuneBeetleCarapace` (plate chest), `GargishFeyLeggings` (leather legs),
  `GargishInquisitorsResolution` (plate kilt) and `GargishStormgrip` (leather
  kilt) for the gloves slot, `GargishVesperOrderShield`.

Still without a gargoyle version:

- **Kasa of the Rajin, Hunter's Headdress, Spirit of the Totem.** They are helms,
  and this tree has no gargoyle helm. The only head-area item a gargoyle can wear
  is glasses on the earrings layer, which already holds three rewards. A twin
  needs a chosen base and art first.
- **Morph Earrings.** A gargoyle cannot wear the human earring art, and the item's
  effect only lifts the elf-only rule on other gear, so a twin would do nothing.
  VvV ships `VvVGargishEarrings` for the same reward slot.
- Next step: on a fresh scratch world with `VvV.Enabled=False`, check the new
  election Pending timer, run a complete Campaign and vote cycle, test a 3-day
  leave expiry and a save/reload of faction and election state, then visually
  check the gargoyle reward items before any of this goes near a live world.
- **Collection box next step:** on a scratch world, double-click a fresh box as a
  faction member, donate silver through the prompt, and claim one reward; confirm
  the points move, the reward is imbued and bound, and the box survives a save
  and reload.
