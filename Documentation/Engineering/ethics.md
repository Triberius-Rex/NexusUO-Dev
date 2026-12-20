# Ethics

**Purpose:** the Hero and Evil ethics of the ServUO faction era - join at an
ankh, gain Power from enemy kills, and speak short phrases to invoke powers. It
is a port of ServUO `pub57` `Scripts/Services/Ethics`: 28 files and 1,966 lines.
Only `Core/Ethic.cs` differs from upstream; the other 27 files are byte-for-byte
upstream copies.

Ethics runs only while Factions runs. Upstream ships it disabled with
`static readonly bool Enabled = false`; this tree ties it to
`Server.Factions.Settings.Enabled`, so the existing Factions/VvV switch owns
both systems and a VvV shard keeps Ethics off.

## File map

| Path | Owns |
| --- | --- |
| `Scripts/Services/Ethics/Core/Ethic.cs` | `Ethic.Enabled`, `Find`, join and power speech, `Initialize`, serialize/deserialize |
| `Scripts/Services/Ethics/Core/Player.cs` | one member's state (`Power`, `History`, steed, familiar, shield time), `Player.Find`, `Attach`, `Detach`, `CheckAttach` |
| `Scripts/Services/Ethics/Core/Power.cs` | alive and Power-cost checks for a power |
| `Scripts/Services/Ethics/Core/Persistence.cs` | `EthicsPersistence`, the hidden item that saves both ethics and their members |
| `Scripts/Services/Ethics/Definitions/` | `EthicDefinition` (hue, title, suffix, join phrase, powers) and `PowerDefinition` |
| `Scripts/Services/Ethics/Hero/Ethic.cs`, `Evil/Ethic.cs` | the two sides: hue, join phrase, eligibility |
| `Scripts/Services/Ethics/Hero/Powers/`, `Evil/Powers/` | 8 powers each: sense, item, familiar, blade, area buff/curse, shield, steed, word |
| `Scripts/Services/Ethics/Hero/Mobiles/`, `Evil/Mobiles/` | Holy/Unholy familiar (silver/dark wolf) and steed |
| `Scripts/Services/Factions/Core/Faction.cs` | `HandleDeath` guard, the three `#region Ethics` blocks, `Find(..., creatureAllegiances)` fallback |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | serialized `FactionAllegiance`, `EthicAllegiance`, `GetFactionAllegiance`, `GetEthicAllegiance`, enemy checks, shield break, death hook |
| `Scripts/Mobiles/Normal/{ArchDaemon,Daemon,PitFiend,OgreLord,SilverSerpent,Wisp}.cs` | compiled faction and ethic alignments: Evil for Arch Daemon, Daemon, Pit Fiend and Ogre Lord; Hero for Silver Serpent and Wisp |
| `Scripts/Mobiles/PlayerMobile.cs` | `EthicPlayer`, equipment validation, player death hook, name suffix |
| `Server.Tests/FactionToggleTests.cs` | `EthicsFollowsFactionsSwitch` |
| `Server.Tests/PrototypeGapTests.cs` | `CreatureFactionNodeIsDeclaredAndValidatesChoices` |

## How it starts and the switch

`Ethic.Enabled` is `Server.Factions.Settings.Enabled`. There is no second config
file. `Config/Factions.cfg` `Enabled` and the VvV veto decide both systems; a
restart is needed to change the switch.

`ScriptCompiler.Invoke("Initialize")` runs after `World.Load()` and calls
`Ethic.Initialize()`. When disabled it returns and subscribes nothing, so no
speech handler and no new persistence item exist. When enabled it:

1. creates `EthicsPersistence` when no saved one loaded during `World.Load()`;
2. subscribes `EventSink.Speech`.

A saved `EthicsPersistence` still deserializes while Factions is off; its
members are re-linked only by `CheckAttach()` when their old faction membership
makes them eligible. The delayed `CheckAttach` uses `Timer.DelayCall` with an
`Action`, because this core's timer API has no `TimerCallback`.

## Membership and powers

Joining and invoking use local speech, handled by `Ethic.EventSink_Speech`:

| Side | Join phrase | Eligible character | Suffix |
| --- | --- | --- | --- |
| Hero | `I will defend the virtues` | not a murderer, member of True Britannians or Council of Mages | `(Hero)` |
| Evil | `I am evil incarnate` | member of Minax or Shadowlords | `(Evil)` |

Joining needs an ankh item within 2 tiles. A new member starts at Power 5 and
History 5. Joining prints no confirmation text; it plays effect `0x373A` and
sound `0x209` on the character. `Player.Find` clears `PlayerMobile.EthicPlayer` when the character
is no longer eligible, so leaving the faction removes the active ethic state
on the next lookup; there is no leave phrase.

Each power has a spoken phrase and a Power cost. `CheckInvoke` refuses a dead
character or one with too little Power. Costs are deducted by `FinishInvoke`
only after the effect functions.

| Power | Cost | Hero phrase | Evil phrase | Effect |
| --- | --- | --- | --- | --- |
| Sense | 0 | `Drewrok Erstok` | `Drewrok Velgo` | Counts living members of the opposing ethic in range and points to the strongest |
| Item | 5 | `Vidda K'balc` | `Vidda K'balc` | Marks a worn, unnamed spellbook, clothing, armor or weapon with the side's hue and a flag in `SavedFlags`; cannot imbue an already marked item |
| Summon Familiar | 5 | `Trubechs Vingir` | `Trubechs Vingir` | Summons a silver wolf (Hero) or dark wolf (Evil) for one hour; one follower slot |
| Blade | 10 | `Erstok Reyam` | `Velgo Reyam` | Empty `BeginInvoke` upstream: no effect, no cost |
| Bless / Blight | 15 | `Erstok Ontawl` | `Velgo Ontawl` | Target a point; checks creatures within 6 tiles of the caster: +10 (Hero) or -10 (Evil) to all stats for 30 minutes |
| Shield | 20 | `Erstok K'blac` | `Velgo K'blac` | Shield for up to one hour |
| Steed | 30 | `Trubechs Yeliab` | `Trubechs Yeliab` | Summons a silver or dark steed for one hour; one follower slot; only the matching side can ride it |
| Word | 100 | `Erstok Oostrac` | `Velgo Oostrac` | Empty `BeginInvoke` upstream: no effect, no cost |

The shield is stored as a timestamp on the member and checked through
`Player.IsShielded`. In `BaseCreature.IsEnemy`, a shielded character is not an
enemy when the creature has no ethic side or the same ethic side;
`BaseFactionGuard` overrides `IsEnemy` and does not use this shield check. In
`BaseCreature.OnAggressiveAction`, a shielded attacker that the creature does
not treat as an enemy loses the shield.

`ValidateEquipment_Sandbox` in `PlayerMobile` checks worn item flags after login,
race change, stat change and faction removal: a marked item whose hue no longer
matches is unmarked, and a marked item of the other side goes to the backpack.
`Ethic.CheckEquip` and `Ethic.CheckTrade` exist upstream but have no callers in
this tree either, so the equipment validation above is the active restriction.

## Power from kills

The three `#region Ethics` blocks live in `Faction.HandleDeath`, which now has
callers: `PlayerMobile.OnDeath` and once per credited killer in
`BaseCreature.OnDeath` (inside the normal `!Summoned && !m_NoKillAwards` path).
The handler starts with `if (!Settings.Enabled || victim == null) return;`.

- **Creature victim:** when the victim is a `BaseCreature`, the killer has a
  faction membership, the victim is on Felucca, and
  `bc.GetEthicAllegiance(killer) == BaseCreature.Allegiance.Enemy`, the killer
  has a `100 - Power` percent chance to gain 1 Power and 1 History.
- **Player victim, low kill points (`<= -6`):** when killer and victim are both
  ethic members, the victim has Power above 0, and
  `victimState.CanGiveSilverTo(killer)` is true, Power transfers: `transfer` is
  `max(1, victimPower / 5)`, capped by `100 - killerPower`; the victim loses
  `(transfer + 1) / 2`, the killer gains `transfer` and `transfer` History. The
  block then records the kill with `OnGivenSilverTo(killer)`.
- **Player victim, normal kill:** in the cross-faction branch that awards
  silver and kill points, the same transfer runs inside
  `victimState.CanGiveSilverTo(killer)` after the kill-point messages. The same
  vendetta timer that blocks silver also blocks the transfer.

The cap keeps Power at 100. History goes up on every gain and is not reduced
when Power is lost.

## Faction-aligned creatures

`BaseCreature.FactionAllegiance` is now a serialized property backed by
`m_FactionAllegiance`; it defaults to `null`. The creature save version rises
from 33 to 34. Older creatures load with no alignment. `Faction.Find(bc, true,
true)` resolves a creature in this order: controlled pet to its master's
faction, summoned pet to its summoner's faction, faction guard to its own
faction, then `bc.FactionAllegiance`. `GetFactionAllegiance(mob)` compares the
target's faction with this property, so an aligned creature treats rival
members as enemies on Felucca and same-faction members as allies. In
`IsEnemy`, an ally is never an enemy. In `Faction.HandleDeath`, the creature
branch uses `Faction.Find(bc, true, true)` so guards, pets and aligned creatures
all take part in the 30-silver reward path; the message is
`Thou hast earned ~1_AMOUNT~ silver for vanquishing the vile creature.`
With the default 50% tithe, `AwardSilver` splits 30 silver into 15 for the
killer's backpack and 15 for the faction treasury, and the message names the 15
returned to the killer.

The creature branch also restored the Ethics power-gain check. Six standard
creature classes now override `EthicAllegiance`: Arch Daemon, Daemon, Pit Fiend
and Ogre Lord return Evil; Silver Serpent and Wisp return Hero. On Felucca, a
killer in the opposing ethic gets a chance of `(100 - Power)` percent to gain 1
Power and 1 History. Content-authored creatures from the Prototype Lab still
have no ethic side, because the Lab node sets only faction alignment.

## Prototype Lab node

`creature.faction` (`Set Faction Alignment`) is a build-pass node in the
`Creatures` category. Its `faction` choice is `None`, `Council of Mages`,
`Minax`, `Shadowlords` or `True Britannians`. `None` sets
`FactionAllegiance` to `null`; any other value resolves through
`Faction.Parse` (case-insensitive friendly-name match) and sets the property.
An unknown name prints a warning and changes nothing. Because it is
build-pass, dropping the node on a creature definition is enough; it also runs
on the wired target in an event chain only through the build pass, and save
validation refuses a build-pass node reached from an event chain. A saved
aligned creature keeps the alignment because the property is serialized.

## What had to change from upstream

| ServUO | This tree | Why |
| --- | --- | --- |
| `Ethic.Enabled = false` | `Ethic.Enabled => Server.Factions.Settings.Enabled` | Ethics belongs to the faction war; VvV keeps it off and there is one switch |
| `Initialize` only subscribes speech | creates `EthicsPersistence` when missing, then subscribes | joining has no generator step, so the hidden persistence item must exist before the first save |
| `new TimerCallback(pl.CheckAttach)` | `Timer.DelayCall(TimeSpan.Zero, pl.CheckAttach)` | this core's Timer takes `Action` |
| Virtual `BaseCreature.FactionAllegiance` returning null | serialized `FactionAllegiance` property, save version 34 | lets a GM or Lab node align a creature and keeps the alignment across saves |
| Virtual `FactionAllegiance` read in `Faction.HandleDeath` | `Faction.Find(bc, true, true)` | covers guards, controlled pets and aligned creatures with the same lookup |
| Death and faction hooks wired in `PlayerMobile` / `BaseCreature` | `Faction.HandleDeath` called from both `OnDeath` overrides; creature branch once per kill; `Settings.Enabled` guard | the ported faction files had no caller for `HandleDeath` |

Rejected alternatives:

- **Restore only the three Ethics blocks without the service.** The blocks
  reference `Ethics.Player`, `Ethic`, `EthicAllegiance` and creature hate
  checks; they cannot compile or run without the service. Porting the full
  service is 28 files and keeps the restored regions working.
- **Keep Ethics disabled like upstream.** Then the restored power transfer and
  speech handler would never run, and the faction port would still lack the
  feature that prompted the port.
- **Add a second `Ethics.cfg` switch.** It would let Ethics run while Factions
  is off, where eligibility and factions do not exist. Reusing the Factions
  veto keeps one readable switch.
- **Leave `FactionAllegiance` virtual-only.** No compiled class overrides it
  upstream or here, so a Lab node could not persist an alignment. Serializing
  the property is the smaller change than adding an EthicAllegiance or a
  per-creature subclass for every aligned monster.

## Verification status

- `dotnet build NexusUO.sln -v q` with the shard stopped: **0 warnings, 0
  errors**.
- `dotnet test Server.Tests/Server.Tests.csproj --no-build`: **285 passed, 0
  failed, 0 skipped**. New on 2026-12-20:
  `FactionToggleTests.EthicsFollowsFactionsSwitch` checks `Ethic.Enabled` turns
  on and off with `Settings.Configure()`;
  `PrototypeGapTests.CreatureFactionNodeIsDeclaredAndValidatesChoices` checks
  the node is declarative and accepts `Minax` and `None` while refusing an
  unknown faction.
- **Scratch-world check, 2026-12-20.** A scratch copy of the shard ran on port
  2594 with a fresh `Saves` folder and printed `Factions: enabled.`; the live
  shard and live `Saves/` were not touched. The world was prepared with GM
  commands: `[GenerateFactions`, `[TileXYZ` for ankhs and a moongate,
  `[Set Young false` for the scratch evil account, `[Res` and `[Set Hits` to
  revive and heal the test characters, `[Set Str 200` so the good-side
  character could kill quickly, and `[Set EthicPlayer.Power 100` / `200` to pay
  for the power trials. A temporary headless client spoke phrases, used items
  and gumps, attacked, and read `[Get` values.
- **Join at an ankh.** The good-side character read `EthicPlayer` as absent
  before saying `I will defend the virtues` beside `AnkhNorth` and Power 5 /
  History 5 afterward. The evil-side character joined Shadowlords at the
  stronghold join stone (localized messages `cliloc=1010374` and
  `cliloc=1005058`), said `I am evil incarnate` beside a second `AnkhNorth`, and
  had Power 5 / History 5. No join text message appeared; the speech handler
  sets a graphical effect and sound only, and the helper did not record effects
  or sounds.
- **Kill transfer.** Both characters were on Felucca in opposing factions
  (True Britannians and Shadowlords) and both were ethic members at Power 5 /
  History 5. The good-side character killed the evil-side character with melee.
  The journal showed `[cliloc=1019066]` and the faction kill line
  `1 Ethic Evil Ethic Hero [cliloc=1042739]`. Afterward the killer read Power 6 /
  History 6 and the victim read Power 4 / History 5: +1 Power and +1 History to
  the killer, -1 Power to the victim, and victim History unchanged. This
  matches `max(1, 5 / 5) = 1` and `(1 + 1) / 2 = 1`.
- **Hero powers (Power set to 100 for the cost check).** `Vidda K'balc` asked
  `Which item do you wish to imbue?`; targeting a worn robe reduced Power
  100 -> 95 and `[Get Hue` showed `1154 (0x482)`; a second use on it said
  `That has already beem imbued.` and cost nothing. `Drewrok Erstok` said
  `You sense no enemies.` and cost 0. `Trubechs Vingir` summoned a familiar
  (mobile body `0x64`) and reduced Power 95 -> 90; repeat said
  `You already have a holy familiar.` and cost nothing. `Erstok K'blac` said
  `You are now under the protection of a holy shield.` and reduced Power
  90 -> 70; repeat said `You are already under the protection of a holy shield.`
  and cost nothing. `Trubechs Yeliab` summoned a steed (body `0x75`) and
  reduced Power 70 -> 40; repeat said `You already have a holy steed.` and cost
  nothing. `Erstok Ontawl` asked `Where do you wish to bless?`, a ground target
  at the caster's tile answered `You consecrate the area.`, and reduced Power
  40 -> 25. At Power 25, `Erstok Reyam` produced no message and left Power at
  25; with Power set back to 100, `Erstok Oostrac` produced no message and left
  Power at 100. At Power 5 earlier, Hero `Erstok K'blac`, `Erstok Reyam` and
  `Erstok Oostrac` all answered `You lack the power to invoke this ability.`
- **Evil powers (Power set to 200 for the cost check).** `Vidda K'balc` on a
  worn robe reduced Power by 5 and `[Get Hue` showed `1109 (0x455)`; a second
  use said `That has already beem imbued.`. `Drewrok Velgo` with the Hero
  character alive nearby said `You sense 1 enemy, and a strong presense to the
  south-east.` (both characters stood at 969,768,0, so the same-tile direction
  came out south-east) and cost 0. Familiar, shield, steed and blight were
  activated; the final Power read by a GM was 125: 75 spent = item 5 + familiar
  5 + shield 20 + steed 30 + blight 15. Repeat familiar, shield and steed uses
  said `You already have an unholy familiar.` / `You are already under the
  protection of an unholy shield.` / `You already have an unholy steed.` and
  cost nothing. `Velgo Ontawl` asked `Where do you wish to blight?`, a ground
  target at the caster's tile answered `You curse the area.` and completed the
  15-cost blight. `Velgo Reyam` and `Velgo Oostrac` produced no message and cost
  nothing at Power 125. The first familiar, shield and steed activations
  happened in an earlier headless session whose replies did not arrive; their
  active state, repeat messages and the total 75 Power cost show they
  completed. At Power 5 earlier, Evil `Velgo K'blac` and `Velgo Reyam` both
  answered `You lack the power to invoke this ability.`
- **Aligned creature and faction silver.** A scratch definition
  `Encyclopedia/creatures/ethics-lab-sentry.json` (base `Orc`, 30 hits, damage
  1-3, one build-pass `creature.faction` node with `faction: "Shadowlords"`)
  spawned with `[PrototypeSpawn ethics-lab-sentry 971 768 0 Felucca`:
  `Spawned Ethics Lab Sentry at 969,767,0 on Felucca with 30/30 hits, damage 1-3
  and 0 loot items (serial 0xB2F7).` The True Britannians Hero character killed
  it. The journal showed `[cliloc=1042748]` with amount `15`
  (`Thou hast earned 15 silver for vanquishing the vile creature.`), plus
  `[cliloc=1019052]` and `[cliloc=1019061]`. A new `Silver` item (graphic
  `0xEF0`) of amount 15 appeared in the killer's backpack; the True Britannians
  faction stone gump listed `15` silver available. Power stayed 6 and History
  stayed 6, so the creature gave no Ethic Power. That Lab creature had no ethic
  side, because the `creature.faction` node sets only faction alignment. The six
  compiled creature classes now set `EthicAllegiance` as well; that addition has
  not been re-tested at runtime. Applying `creature.faction` at spawn and the
  silver reward worked; saving and reloading the aligned creature was not
  exercised.
- **Still not verified at runtime:** joining away from an ankh or with a wrong
  phrase; Hero eligibility after becoming a murderer; leaving a faction and
  stale member entries in Sense; shield expiration or break in combat; the
  steed riding restriction; equipment validation after login, race change,
  stat change or faction removal; trade and equip checks (`CheckEquip` and
  `CheckTrade` have no callers); the Power 100 gain cap; the low-kill-point
  (`<= -6`) player-victim branch and the repeat-victim timer; persistent
  save/reload of Ethics state, aligned creatures or power state; and
  effects/sounds.

## Known gaps and next step

- **Four powers are placeholders.** Holy Blade, Vile Blade, Holy Word and
  Unholy Word have empty `BeginInvoke` methods upstream; speaking the phrase
  does nothing and costs nothing when Power covers the listed cost. Below that
  cost `CheckInvoke` runs first and answers `You lack the power to invoke this
  ability.`; this was observed at Power 5. Filling them changes gameplay and
  needs a chosen mechanic.
- **Two inherited text typos are visible in game.** The item mark refusal says
  `That has already beem imbued.` and the sense line says `a strong presense`.
  Both were observed in the scratch check; they come from the upstream texts.
- **Six standard creatures declare an ethic side.** Arch Daemon, Daemon, Pit
  Fiend and Ogre Lord are Evil; Silver Serpent and Wisp are Hero. Those overrides
  were added after the scratch check, so the creature-kill Power branch has not
  been re-tested at runtime. Content-authored Prototype Lab creatures still
  have no ethic side; a serialized ethic alignment and a Lab choice are the next
  step if they should have one.
- **Player Power transfer is tied to faction kills.** `Faction.HandleDeath`
  returns early without a factioned killer and a cross-faction player victim, so
  player kills outside the faction war do not move Power. Opposing-ethic creature
  kills use the separate creature branch and give at most 1 Power per kill.
- **The membership list can keep an ineligible member entry.** `Player.Find`
  clears `EthicPlayer` when eligibility fails but does not remove the old
  `Player` from `Ethic.Players` (`Detach()` has no caller). The sense powers
  iterate that list. This is inherited behavior; a cleanup call on ineligibility
  is the next small fix if a player leaves and rejoins a faction often.
- **No dedicated gump, command or leave phrase.** Joining and powers are speech
  only, and leaving the faction is the only way to stop being an ethic member.
- **Equipment checks are not wired to trade.** `Ethic.CheckEquip` and
  `Ethic.CheckTrade` have no callers, matching upstream; restrictions ride on
  `ValidateEquipment_Sandbox` instead.
