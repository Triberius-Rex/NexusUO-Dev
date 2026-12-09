# Echo of Mondain

## Purpose

The Echo of Mondain is the instanced boss encounter from Ultima Online's
Shardfall event (Publish 124). This is the **solo, single-arena first pass**: one
challenger, one fight at a time, no party queue, no difficulty modes. It exists so
the fight, its phases and its loot can be played and tuned before any of the
group machinery is built.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Services/EchoOfMondain/MondainEncounter.cs` | The encounter: state machine, arena bounds, hazards, damage ledger, rewards, timers |
| `Scripts/Services/EchoOfMondain/EchoArenaRegion.cs` | Runtime region that blocks recall/gate/mark and reports the challenger leaving |
| `Scripts/Services/EchoOfMondain/MondainEcho.cs` | The boss creature and its base stats |
| `Scripts/Services/EchoOfMondain/MondainEchoStatue.cs` | The entrance item; double-click opens `EchoEnterGump` |
| `Scripts/Services/EchoOfMondain/EchoEnterGump.cs` | "Will you step into the echo?" confirmation |
| `Scripts/Services/EchoOfMondain/MondainRitualHorn.cs` | Horn Of The Champion: the horn that starts the countdown |
| `Scripts/Services/EchoOfMondain/EchoChampionCache.cs` | The reward cache and its loot table |
| `Scripts/Services/EchoOfMondain/EchoResultsGump.cs` | Encounter Results panel, laid out like the official gump |
| `Scripts/Services/EchoOfMondain/SingedScroll.cs` | Event collectible |
| `Scripts/Services/EchoOfMondain/BlackCompendium.cs` | Normal-difficulty spellbook reward |
| `Scripts/Services/EchoOfMondain/MondainOrb.cs` | The final-phase orb that gates his death |
| `Scripts/Services/EchoOfMondain/MondainOrbPlatform.cs` | Runtime stone platform under the orb |
| `Scripts/Services/EchoOfMondain/MondainFireGate.cs` | The killing ring of fire that guards the orb until the last phase |
| `Scripts/Services/EchoOfMondain/MondainFireWallTile.cs` | One tile of a moving fire wall |
| `Scripts/Services/EchoOfMondain/StaffOfMondain.cs` | Rare reward weapon |
| `Scripts/Services/EchoOfMondain/EchoOfMondainCommands.cs` | `[EchoOfMondain` command and `Initialize()` |
| `Scripts/Services/EchoOfMondain/MondainArenaLayout.cs` | Arena coordinates and bounds arithmetic (instance 0) |

**Repository status:** the whole folder `Scripts/Services/EchoOfMondain/` is
git-ignored (`.gitignore`, "Personal systems"). The encounter is a personal
project, not part of the shared shard, so its files live on the author's machine
only and a fresh clone does not contain them. Nothing outside the folder
references it, so a clone without it still builds.

## How it works

### Entering

`[EchoOfMondain arena` places a `MondainEchoStatue` at the targeted point.
Double-clicking it sends `EchoEnterGump`; on "yes" `MondainEchoStatue.TryEnter`
calls `MondainEncounter.TryBegin`.

`TryBegin` refuses if the challenger is dead or another encounter is running
(`MondainEncounter.Active`). **The statue no longer defines the arena**: the
encounter always runs in the first of the twelve arena instances, at
`MondainArenaLayout.FirstArenaCenter` = (6502, 3107, -20) on Trammel, read from
the shard's map. Everything else is derived from that centre:

- `MondainArenaLayout.BoundsFor` builds a 31x31 main arena around the centre, plus a **`HoldingDepth` staging corridor of six rows to its north**, so the region is 31x37 (Y decreases northwards);
- the challenger is teleported to the arena from wherever the statue is, pets included (`BaseCreature.TeleportPets`), and lands in the staging corridor (`HoldingLocation`);
The horn is named `Horn Of The Champion`, is insured, weighs one stone and is locked down (immovable), matching its in-game tooltip. Its art is `0x2DB7`, borrowed from the Abyssal Infernal horn because the event's own graphic id is not in this repository; swap the `base(...)` value in `MondainRitualHorn` when the correct one is known. Note this is not the reward vendor's *Horn of the Champion* luck statue, which is a different item.

- `MondainRitualHorn` is placed four tiles east of the arrival point — the right-hand side of the staging floor, matching the screenshots — **in the corridor**, not in the arena.

So the sequence matches the real encounter's shape: statue → staging area → horn → ten-second countdown, then the challenger is dropped into the arena (`ArenaEntryLocation`) at the moment the fight starts. The fire walls only travel the arena proper, so the corridor stays safe for final preparation.

Note that the region is a rectangle, while the real arena is an irregular crystal-walled chamber in a starfield (see the reference screenshots); the shape, walls, carpet and red crystal formations are not built.

The region (`EchoArenaRegion`) is registered for the life of the encounter and
unregistered in `End`. It blocks `MarkSpell`, `GateTravelSpell`, `RecallSpell` and
`SacredJourneySpell` with the same messages `MondainRegion` uses.

### The fight

`MondainRitualHorn.OnDoubleClick` → `MondainEncounter.UseHorn` starts a ten second
countdown (`CountdownSeconds = 10`, with a "Five seconds." reminder at the
halfway point), then `StartFight` moves the challenger down into the arena and
spawns `MondainEcho` six tiles below the arena's north edge, onto the challenger.

The boss has 8,000 hit points, physical/fire/energy damage, 70-80 fire resistance
and legendary Magery/Evaluate Intelligence. Its behaviour beyond melee and spells
comes from `MondainEncounter.TickPhases`, which runs on the one-second slice:

| Health | Change |
| --- | --- |
| 60% | Phase 2 (the last phase in Normal): the fire gate around the Gem drops, walls start arriving from two directions at once, energy bombs unlock |
| 10% | Enrage: `SetDamage(34, 46)` and faster hazard cadence |
| 4% | One-time final stand: two bombs and a fire wall at once |

### Moving fire walls

`SpawnWallWave` builds a wall as a row of `MondainFireWallTile` items (a `Static` on art `0x398C`) that spans the whole arena along one axis, with a **three-tile gap** at a random position (`SpawnWall` picks `Utility.Random(ArenaSize - 3)` and skips those lanes). A dedicated 300 ms timer, `StepWalls`, walks the wall one tile per tick, so a crossing takes about nine seconds. The direction alternates at random per wave: north to south, or west to east.

From phase 2 onward a wave brings **both directions at once** — one wall entering at the north edge and one at the west edge — which is the "after the first phase" rhythm. Waves start 17 seconds into the fight and repeat every 18 seconds in phase 1, every 14 in phase 2 and every 10 once enraged. Standing in a wall tile burns for 30-42 fire damage, at most once a second (`m_NextWallHit`), and a wall deletes itself tile by tile once its leading edge passes the far side of the arena.

`SpawnBomb` telegraphs at the challenger's current position, then after 1.5 seconds hits everything within two tiles for 34-46 energy damage. **Hazards only test the challenger**, not pets or other mobiles — deliberate, because this pass is solo only.

`SpawnOrb` runs when the fight starts, not at a phase change: the Gem of Immortality is visible on its platform from the first second. It lays a 3x3 platform of `MondainOrbPlatform` (a `Static`, art `0x0709`) at the arena's **west edge** and puts `MondainOrb` on top of it, five tiles up (`MondainEncounter.OrbLocation`): a `DamageableItem` with 3,000 hit points, 40 in every resistance, art `0x573E` and hue `0x8A5`. It is attackable with an ordinary weapon, shows hit points in the status bar and has no AI. **While it exists Mondain cannot die**: `MondainEcho.OnBeforeDeath` refuses death and `MondainEncounter.GuardBoss` holds him at one hit point once a second. `MondainOrb.OnAfterDestroyed` calls `MondainEncounter.OnOrbDestroyed`, which announces that he can now be slain.

### The fire gate

Access to the Gem is gated by fire rather than by damage. `SpawnOrbGate` lays a ring of `MondainFireGate` items (a `Static` on art `0x398C`, one tile deep, radius 2) around the platform at floor height. While `MondainEncounter.FinalPhase` is false:

- `MondainFireGate.OnMoveOver` calls `MondainEncounter.OnFireGateTouched`, which kills the challenger outright — the gate is not a damage-over-time hazard, it is a wall;
- `MondainOrb.CanDamage` returns false, so the Gem refuses damage from any source that gets past the ring (teleport, pet, area effect), returning an early break impossible by construction rather than by geometry alone.

`OpenOrbGate` runs on the phase-2 transition: it deletes the ring, plays the gate's death sound and announces that the Gem is exposed. `End` deletes any remaining gate tiles, and a saved gate tile deletes itself on load.

`OnSlice` ends the fight when the challenger dies, leaves the region (the region's
`OnExit` also reports it), deletes the boss, or when
`FightTimeoutMinutes` (30) runs out.

### Victory and rewards

`MondainEcho.OnDeath` also drops 400-800 gold on the corpse and, a quarter of the time, one or two Singed Scrolls, so an echo spawned directly (or killed without a running encounter) never leaves an empty body. The cache and the backpack scrolls remain the real rewards.

The reward path is deliberately belt-and-braces, because a first test produced neither cache nor scrolls:

- `OnDeath` captures the encounter, the killer and the location **before** calling the base death path, which can delete the creature and clear the link.
- A free-spawned echo (`Encounter == null`) drops its own `EchoChampionCache` and two to four Singed Scrolls to the killer, so the reward can be tested without a full run.
- `OnSlice` treats `!m_Boss.Alive` as a reward trigger, so a missing creature hook still produces the cache within a second.
- The cache uses the metal chest art (`0x9AB`), the same graphic as `MetalChest`; the previous `0x0E7C` appeared nowhere else in the shard and could not be confirmed to render.

Victory is two steps: push him into his final phase, break the orb that rises there, then kill him. `MondainEcho.OnDeath` calls `MondainEncounter.OnBossDeath`, which:

- drops `EchoChampionCache` at the boss's location;
- puts 2-4 `SingedScroll` into the challenger's backpack;
- shows `EchoResultsGump`;
- ends the encounter after five minutes if the cache is untouched.

Double-clicking the cache grants 750-1,500 gold, one random gem
(Ruby/Sapphire/Emerald/Diamond) and a 15% chance of `BlackCompendium` (the
full-spellbook Normal-difficulty drop), then ends the encounter. The official drop
list puts the Staff of Mondain behind Avatar difficulty, so `StaffOfMondain` is
defined but deliberately not dropped in this Normal-mode pass.

The results gump reports damage dealt, damage taken, time in the arena and the
boss's remaining health percentage. Both damage figures are **sampled once a
second from the health bars** in `TrackDamage`, so they are close but not exact:
overkill is not counted and healing done to the boss is not subtracted. Damage
healed by the player is not tracked at all and the gump says so.

### Commands

| Command | Effect |
| --- | --- |
| `[EchoOfMondain arena` | Target a spot and place the statue there |
| `[EchoOfMondain start` | Begin an encounter where you stand (skips placing a statue) |
| `[EchoOfMondain stop` | Dismiss the running encounter |
| `[EchoOfMondain status` | State and boss health percentage |

All four are `AccessLevel.GameMaster`.

### Persistence

Encounters live only in memory. `MondainRitualHorn.Deserialize` deletes itself and
`MondainEcho.Deserialize` schedules `Delete`, so a world save taken mid-fight
cannot leave a boss or horn behind. The statue, cache, scroll and staff are
ordinary items and persist normally.

## Reference

Sources used for this build, newest first:

- [Shardfall Echo of Mondain](https://uo.com/wiki/ultima-online-wiki/seasonal-events/annual-events/shardfall-autumn-2026/shardfall-echo-of-mondain/) — entry room and horn, "beware the fire, beware the ice, beware the bombs", the ~4% vicious streak, cache/backpack/satchel loot and the reward-vendor list.
- [Publish 124 notes](https://uo.com/wiki/ultima-online-wiki/publish-notes/publish-124) — two modes, party-size scaling, results screen, the TC1 hotfixes (10 second grace period, teleport near edges, no recall, exit option, ankh).
- [UOGuide: Shardfall](https://www.uoguide.com/Shardfall) — Mondain's Satchel contents, mode-specific rewards, points per mode.
- [UOGuide: Five on Friday, 28 August 2026](https://www.uoguide.com/Five_on_Friday_-_August_28,_2026) — Staff of Mondain and Steed of the White Light are Avatar-only; Black Compendium and Storm of Akalabeth are Normal-only.
- ["God Compress" TC - Echo of Mondain](https://0755ultima.blog.fc2.com/blog-entry-4420.html) — Mondain's Satchel contents: Singed Scrolls, Crates of Combustibles, large gems, the decorative pieces with their hues, Black Compendium (full mage spellbook, hue 2076), Staff of Mondain (Avatar only, hue 2734), Storm of Akalabeth (hue 1373, DEX 180, 80 energy resist, 100% energy damage, 2 pet slots) and Steed of the White Light (Avatar only, 12% mounted damage reduction).
- Owner's tooltip screenshot (this conversation): **Horn Of The Champion** — Insured, Weight 1, Locked Down, a horn resting on a stone plinth.
- Owner's tooltip screenshot (this conversation): **Staff of Mondain** — Insured, damage 13-16, speed 2.75s, weight 6, hue 2734, durability 254/255, strength requirement 35, Brittle, Spell Channeling, +80% Spell Damage Increase, +2 Faster Cast Recovery, +1 Faster Casting, 100% Chaos Damage, two-handed, Mace Fighting.
- Owner's screenshots (this conversation), staging area: a small stone-flagged platform ringed by lava, rock spires and dead trees, with the horn lying on its right-hand side. The floor looks roughly eight tiles wide, far narrower than this build's 31-wide corridor.
- Owner's screenshots of the arena map and interior (this conversation): twelve circular stone arenas in a staggered grid in a starfield, the first highlighted on the map at 6502, 3107, its floor read in game as "6498 3102 -20" in Trammel.
- Shard owner's notes: the encounter is instanced and always runs in one of **twelve** identical circular arenas near the bottom-right of the Trammel and Felucca maps, one per group of up to ten; the first is at (6502, 3107) with its floor at z = -20 on Trammel, confirmed by a player readout of "6498 3102 -20" inside it; the statue moves you to that arena's holding area for final preparation, and the horn starts a ten-second countdown before you are moved into the main arena. Normal is two phases and Avatar four; both end with his defeat, and the fire wall guarding the Gem is present in every phase except the last, killing anyone who crosses it. Separately, fire walls travel across the arena from north to south or west to east with a three-tile gap, and after the first phase they come from both directions at once.
- [Arena screenshot (video thumbnail)](https://i.ytimg.com/vi/lRBQuosdPaI/maxresdefault.jpg) — the fight proper: an irregular crystal-walled chamber floating in a starfield, red crystal growths along the walls, a green cloud at the south end, Mondain centre.
- [Arena screenshot](https://blog-imgs-184.fc2.com/0/7/5/0755ultima/2026y08m17d_234523774.jpg) — a carpeted rectangular arena walled in stone, fire along one wall, a brazier at the side, and the orb standing on a raised platform on the **west** side.
- [数字で巡るEcho of Mondain](https://welyew.blog.fc2.com/blog-entry-305.html) — four phases and an **orb** (宝珠) that is destroyed to end the fight and can be broken as early as phase 1; void mires that Mondain drops under players *and pets*; psychic shock in Avatar Mode; a ten-minute "pedestal reset" strategy; Encounter Results reporting healing; dying after the kill counts as a loss but keeps the rewards.
- Stratics "Guide to Echo of Mondain" thread — the second stage: lava pooling toward Mondain, a radiating pulse with a safe corner, and a gem that must be broken late because breaking it early gives him damage reflect and tainted lifesteal.

Fidelity, mechanic by mechanic:

| Mechanic | Real encounter | Here |
| --- | --- | --- |
| Entry area and horn countdown | Yes | Yes |
| Fire walls that cross the arena with a three-tile gap, both directions after phase 1 | Yes | Yes (`SpawnWallWave`, `StepWalls`) |
| Ice hazard | Yes | **No** |
| Energy bombs | Yes | Yes |
| Vicious streak at ~4% | Yes | Yes |
| Normal two phases, Avatar four, both ending in his defeat | Yes | Two phases (Normal); Avatar's four are not built |
| Gem stands on a west-side platform behind an instantly lethal fire wall in every phase but the last | Yes | Yes (`MondainFireGate` ring, `FinalPhase` gate) |
| Gem must be destroyed in the final phase before he can die | Yes | Yes (undamageable before the last phase; he is held at one hit point until it breaks) |
| Breaking the orb early gives reflect and tainted lifesteal | Reported by players | **No** (there is no early orb) |
| Void mire under players and pets | Yes | **No** |
| Psychic shock (Avatar Mode) | Yes | **No** |
| Ten-minute pedestal reset | Yes | **No** |
| Dying after the kill is a loss but keeps the rewards | Yes | **No** (the fight has already ended) |
| Second stage: lava toward Mondain | Yes | **No** |
| Second stage: radiating pulse, safe corner | Yes | **No** |
| Gem with reflect/tainted lifesteal if broken early | Yes | **No** |
| Twelve identical arenas, one instance per group of up to ten | Yes | One instance wired: `FirstArenaCenter` on Trammel; the other eleven are unmapped |
| Staging area with a pre-fight countdown | Yes (ten seconds) | Yes (six-row corridor, `CountdownSeconds`) |
| Party queue, party-size scaling | Yes | **No** (solo) |
| Avatar Mode, unlocked by Normal | Yes | **No** |
| Champion's Cache | Yes | Yes (gold, gem) |
| Singed Scrolls straight to the backpack | Yes | Yes |
| Extra scrolls under Potion of Glorious Fortune | Yes | **No** |
| Mondain's Satchel (second reward container) | Yes | **No** |
| Black Compendium (Normal drop) | Yes | Yes (15% of caches) |
| Staff of Mondain (Avatar only) | Yes | Built to the tooltip (`StaffOfMondain`); not dropped, since this is Normal |
| Storm of Akalabeth mount (Normal) | Yes | **No** |
| Shardfall points (200 Normal / 1000 Avatar) and trader | Yes | **No** |
| Leaderboard of best times per party size | Yes | **No** |
| Results: damage dealt / healed / taken | Yes | Dealt and taken sampled; healed not tracked |
| Teleport near the arena edges allowed, recall blocked | Yes | Recall/gate/mark blocked; teleport not blocked |
| 10 second grace period after a wipe | Yes | **No** (fight ends at death) |

## Decisions

- **A runtime region, not a map or an `XmlSpawner` region entry.** The arena must
  be creatable anywhere with one command so the fight can be tested before any
  map work exists, and world files stay untouched.
- **One encounter at a time (`MondainEncounter.Active`).** Solo scope; the peerless
  `PeerlessInstance` machinery is the eventual home for multiple arenas, and its
  `InstanceState` already models Reserved/Fighting/Looting.
- **Health-bar sampling for the ledger instead of hooking `AOS.Damage`.** It needs
  no core changes and captures melee, spells and pets alike; the cost is that
  per-source attribution and healing are unavailable.
- **Own hazard timers instead of spell fields.** `FireFieldSpell.FireFieldItem`
  persists and restarts its timer on load, which would leave burning tiles after a
  restart; `MondainFireWallTile` and `MondainFireGate` are ordinary `Static`s that delete themselves on load, so the walls and the gate die with the encounter too.
- **The orb is a `DamageableItem`, not a creature.** It must take weapon damage and show hit points, but must not move, fight back or award loot; `DamageableItem` already provides the status bar, resistances and the destroy hook, and his death is simply refused while the orb exists. A frozen creature would have needed an AI, a following/aggro model and a corpse.
- **Death refusal instead of an invulnerability flag.** `OnBeforeDeath` returning false plus a one-second clamp keeps him at one hit point whatever the damage, which is exactly the "cannot be killed yet" rule without touching core `AOS.Damage`.
- **Stock art only, and the results panel copies the official gump.** The first
  in-game test drew `EchoEnterGump` on `0x2456`, a partial parchment piece whose
  left edge is a dithered fade: stripes covered the prompt and both buttons.
  `EchoEnterGump` now follows `NoticeGump`/`ConfirmHeritageGump` (`0x13BE`,
  `0xA40` inset bars, `0xFB7`/`0xFB1` labelled buttons). `EchoResultsGump` copies
  the official Encounter Results panel from the owner's screenshot: `0x24AE`
  ornate frame, black inner field, gold title, three labelled stat columns with
  bars, a totals line and a footer bar for Mondain's health. Tiled gump images
  cannot be hued, so the reference's red/green/blue lives in the column labels
  and values while the bars themselves are silver on black.
- **Human body for the echo.** No dedicated Mondain artwork exists here, so the
  boss is a robed, hatted human (`Body 0x190`, `Robe`, `WizardsHat`).

Rejected for now: party queue and `Party` integration, party-size scaling, Avatar
Mode gating, a persisted leaderboard, event points and a Shardfall trader,
per-source damage attribution, healing tracking, arena walls or a custom map, an
ankh/grace period after a wipe, and recall/looting rules beyond the spell block.
Each of those is real behaviour in Publish 124 and belongs in the next pass.

## Verification

- `dotnet build Scripts/Scripts.csproj` → **Build succeeded, 0 errors, 34 warnings**,
  none of them in `Scripts/Services/EchoOfMondain/`.
- **Not built into the running server.** `NexusUO.exe` was running during this
  change, so the root `Scripts.dll` the shard loads was not replaced (a
  single-project build writes `Scripts/bin/Debug/Scripts.dll` only). Stop the shard
  with `shutdown nosave` and run `dotnet build NexusUO.sln` before testing.
- **Only the entrance gump has been seen in game.** It opened, but on `0x2456`
  its prompt was unreadable. Both gumps were restyled afterwards - the entrance
  in the standard stone frame, the results panel after the official Encounter
  Results screenshot - and neither restyle has been looked at yet. No fight was
  started, no statue placed, no loot taken. The phase timings, hazard damage,
  ledger numbers, region banner and boss AI are all unverified at run time.
- **Item artwork is unverified visually:** cache `0x0E7C`, horn `0x0EB1`, scroll
  `0x1F4E`, statue `0x139A`. These are guesses at suitable graphics; adjust `base(...)`
  in the item constructors if they look wrong.

## Known gaps

- Solo only: no party, no queue, no second arena, no rejoin gump.
- No ice hazard, no lava, no radiating pulse, no early-orb reflect, and no Avatar Mode phases 3-4.
- Hazards hit only the challenger; pets and party members would be immune.
- Damage healed is not recorded; dealt/taken are sampled once per second.
- No difficulty modes, no scaling, no Avatar Mode.
- No Singed Scroll value, event points, trader, satchel, decor or leaderboard.
- The staging corridor is derived, not observed: it is six rows north of the arena
  centre, which may fall outside the chamber's wall. The staging room's real
  coordinates are still needed.
- Only arena instance 0 is wired up; the offsets of the other eleven are not
  recorded.
- No decoration: the arenas' carpet, red crystal growths, green cloud and void
  backdrop are the shard's own map art, and the encounter adds none of it beyond
  the orb platform and the runtime fire.
- No wipe handling beyond ending the fight; no ankh, no grace period.
- Leaving the region during the fight is a forfeit with no relief for reconnect.

## Next step

Restart, place a statue with `[EchoOfMondain arena`, and play one fight to check
the phase switches, hazard damage, cache loot and results numbers. Then choose
between a real arena (walls, entry room, art) and the party queue, which is the
`PeerlessPlatform`/`PeerlessInstance` path.