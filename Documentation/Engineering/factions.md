# Factions

**Purpose:** the classic guild-faction war - four factions, eight contestable
towns, sigils and monoliths - running as an alternative to Vice vs Virtue. The
switch keeps one of the two systems on at a time, because both own the same
kill, skill-loss and reward rules.

The code is a port of ServUO `pub57` `Scripts/Services/Factions` (89 upstream
files, about 680 KB) into this tree; `Items/Equipment/FactionGargishArtifacts.cs`
is the one file added on top, so the folder holds 90. It is not a reimplementation, and it is not an
"era" mechanism: the shard is TrueUO based, so the toggle is one on/off pair of
switches with a veto, and nothing else.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Services/Factions/Core/Faction.cs` | `Faction` (abstract), `Settings` (`Enabled`, `NewCoMLocation`), join/leave rules, kill and silver rules, `ApplySkillLoss`, the five `[Faction*` commands |
| `Scripts/Services/Factions/Core/Persistence.cs` | `FactionPersistence`, the hidden `Item` that serializes every `FactionState` and `TownState` |
| `Scripts/Services/Factions/Core/PlayerState.cs` | one member's state (`KillPoints`, rank, sheriff, finance, leave timer); `Attach()` writes it to `PlayerMobile.FactionPlayerState` |
| `Scripts/Services/Factions/Core/FactionState.cs`, `TownState.cs` | serialization of faction and town state, including sigil and town ownership |
| `Scripts/Services/Factions/Core/Town.cs` | a contestable town, its stone, monolith, vendors and income tick |
| `Scripts/Services/Factions/Core/Generator.cs` | `[GenerateFactions`, `[DeleteFactions`, world placement of stones, monoliths and collection boxes |
| `Scripts/Services/Factions/Core/Election.cs` | commander election and its timer |
| `Scripts/Services/Factions/Core/Keywords.cs`, `GuardList.cs`, `MerchantTitles.cs`, `Reflector.cs`, `StrongholdRegion.cs`, `SilverGivenEntry.cs`, `FactionItem.cs` | speech keywords, guard lookup, titles, instance discovery, stronghold region, silver cooldown, faction item base |
| `Scripts/Services/Factions/Definitions/` | the shape of a faction, stronghold, town, guard, rank and vendor (7 files) |
| `Scripts/Services/Factions/Instances/Factions/` | Council of Mages, Minax, Shadowlords, True Britannians |
| `Scripts/Services/Factions/Instances/Towns/` | Britain, Magincia, Minoc, Moonglow, Skara Brae, Trinsic, Vesper, Yew |
| `Scripts/Services/Factions/Items/` | sigil, monoliths, faction stone, join stone, town stone, silver, equipment (`Equipment/`), traps (`Traps/`) |
| `Scripts/Services/Factions/Mobiles/` | `FactionWarHorse`, guards (`Guards/`), vendors (`Vendors/`) |
| `Scripts/Services/Factions/Gumps/` | join, leave, stone, election, finance, sheriff, town stone, vote, horse breeder, imbue (12 files) |
| `Config/Factions.cfg` | `Enabled`, `NewCoMLocation` |
| `Server.Tests/FactionToggleTests.cs` | the switch: default follows VvV, veto holds |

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
| `BaseCreature.FactionAllegiance`, `GetEthicAllegiance`, `Ethics.Player` | creature faction taken from `Faction.Find(bc, true, true)`; the three Ethics regions are deleted | this tree has no Ethics engine. Porting it as well was rejected: it is a second service, not part of the faction war |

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

- `dotnet build NexusUO.sln` (output redirected away from the running shard):
  0 errors, 0 warnings.
- `dotnet test Server.Tests/Server.Tests.csproj`: 10 passed, 0 failed. Three are
  new: `VvVOnKeepsFactionsOff`, `VvVOffTurnsFactionsOn`, `FactionsConfigOffStopsBoth`.
  They call `Settings.Configure()` against the real `Config.Get` path with no
  `Config/` beside the test binaries, so they exercise the default and the veto,
  not an operator's file.
- **The system loads in a running shard.** The solution was built to the
  repository root with the shard stopped, then started once. The console printed
  `Factions: enabled.` (from `Config/Factions.cfg` `Enabled=True` and
  `VvV.Enabled=False`), the game port listened on `2593`, the web host on
  `0.0.0.0:5000`, and the log held no unhandled exception. The shard was stopped
  again straight after.
- **Not verified in game.** No join stone, sigil, election, guard, trap, vendor,
  war horse or `[GenerateFactions` has been exercised, because no faction object
  was generated in that run. The first real test is a scratch world with
  `[GenerateFactions` run.

## Known gaps and next step

- No Ethics power transfer on kills. Gains and losses of `Ethics.Player.Power`
  are gone; silver and kill points still move.
- Creature faction allegiance covers guards and pets only. A plain monster can
  never be faction aligned, so the "silver for vanquishing the vile creature"
  path only fires for faction guards and controlled pets.
- `Settings.Serialize`/`Settings.Deserialize` have no caller in this tree, and
  the notice list is not saved on its own. `Settings.AddDisabledNotice` is
  called from `FactionState.Deserialize` for saved members when Factions is off,
  and `Settings.OnLogin` is called from `PlayerMobile.OnLogin` and shows
  `BasicInfoGump(1155489)`. On this shard no saved faction members exist, so the
  list stays empty and the "factions were replaced" gump does not show. Left in
  place for a future migration.
- Switching VvV off leaves VvV silver, silver traders and VvV items in the
  world. Our `ViceVsVirtueSystem` has no `Server.Factions.Generator.RemoveFactions()`
  call, and wiring one in would delete faction objects on a VvV shard.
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
- Next step: restart on a scratch world with `VvV.Enabled=False`, run
  `[GenerateFactions`, and walk a character through join stone, sigil corruption
  and election before any of this goes near a live world.
