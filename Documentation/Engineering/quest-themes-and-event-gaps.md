# Quest themes and Event Engine gaps

## Purpose and the problem it solves

The Event Engine can schedule a run, place things and pay players. The shard
also carries a large stock quest corpus: hundreds of `BaseQuest` classes, a
second `QuestSystem` family of storylines, quest givers, quest items and quest
regions. Before adding more to either side, the question is: **what do the
existing quests actually do, and where can the Event Engine not follow?**

This document is the survey and the gap list. It does not change the quest or
event systems. It gives the evidence for three conclusions:

- a small set of themes covers most of the quest corpus;
- the Event Engine already covers shared, scheduled activities and token
  collections;
- personal quests - one character accepts a task, carries progress and gets a
  reward - need per-player task state the Event Engine only partly has.

The Event Engine now keeps participants, per-player objective progress and
collection turn-in totals, and a reward step can filter on one objective's
progress; `Documentation/Engineering/event-engine.md` records that build and
leaves full per-player task state as the remaining gap. This document adds the
quest-side count that shows how much of the corpus depends on those pieces.

## Scope and method

The survey was made on 2026-12-15 by reading the files listed below and
counting declarations and constructor uses with ripgrep over `Scripts/`.
Counts are lexical: they show which patterns dominate the code, not the exact
number of quests that use each pattern. One file can hold several quests and
one quest can add several objectives.

No code was built, no shard was started and no event or quest was played for
this survey. Statements about the Event Engine's runtime come from its code
and its engineering document, not from a new test run.

## File map

| Path | What it owns |
| --- | --- |
| `Scripts/Services/MondainsLegacyQuests/BaseQuest.cs` | `BaseQuest`: objectives, rewards, `OnAccept`, `GiveRewards`, `RemoveQuest`, `RestartDelay`, `DoneOnce`, `ChainID`, `NextQuest` |
| `Scripts/Services/MondainsLegacyQuests/BaseReward.cs` | `BaseReward`: reward item construction and the random-item helpers |
| `Scripts/Services/MondainsLegacyQuests/QuestObjectives.cs` | Stock objective kinds: `SlayObjective`, `ObtainObjective`, `DeliverObjective`, `EscortObjective`, `ApprenticeObjective`, `QuestionAndAnswerObjective` |
| `Scripts/Services/MondainsLegacyQuests/MondainQuester.cs` | Standard quest giver: `Quests`, `OnTalk`, ten-quest cap, delivery and in-progress checks, chain offer, random offer |
| `Scripts/Services/MondainsLegacyQuests/HeritageQuester.cs` | Heritage giver with confirmation and question flow |
| `Scripts/Services/MondainsLegacyQuests/QuestChains.cs` | `QuestChain` and `BaseChain.Chains`: the static chain table |
| `Scripts/Services/MondainsLegacyQuests/Helpers/QuestHelper.cs` | `CanOffer`, `Delayed`, `InProgress`, `RandomQuest`, account-wide and restart-delay rules |
| `Scripts/Services/Quests/QuestSystem.cs` | The second quest family: one active `PlayerMobile.Quest`, 0.5 s timer, objectives and conversations |
| `Scripts/Quests/` | 173 source files: stock quest classes, custom objectives, conversations, quest givers, minigames |
| `Scripts/Mobiles/NPCs/QuestNPCs/` | Quest givers and many quest classes defined beside their giver |
| `Scripts/Services/Town Cryer/Quests/` | Town Cryer quests (8 files) |
| `Scripts/Services/Seasonal Events/` | Seasonal quests and fixtures (Jolly Roger, Forsaken Foes, Treasures of Khaldun) |
| `Scripts/Crucible/Frameworks/Events/EventActionKinds.cs` | `EventActionKinds`: the step action kinds and their `Run` functions |
| `Scripts/Crucible/Frameworks/Events/EventObjective.cs` | `EventObjective` and `EventObjectiveKinds`: `slay`, `visit`, `quest` |
| `Scripts/Crucible/Frameworks/Events/EventEngine.cs` | Run state, schedule, objective counters, death handler, step firing |
| `Scripts/Crucible/Frameworks/Events/EventCollection.cs` | Drops, points, prizes, pets, `items`, `rewards`, `topPrizes`, `IsTurnIn`, `PointsFor` |
| `Scripts/Crucible/Frameworks/Events/EventCollector.cs` | Turn-in and prize gumps, pet hand-over, per-character balance use |
| `Scripts/Crucible/Frameworks/Events/EventCollectionState.cs` | Per-character, per-event balance and donated totals |
| `Scripts/Crucible/Frameworks/Events/EventRewardHolds.cs` | Held step rewards for offline participants in `Saves/Events/reward-holds.json` |
| `Scripts/Crucible/Frameworks/Quests/PrototypeQuestState.cs` | Quest-document completion history that the event `quest` objective reads |

## What a quest is in this codebase

Three layers coexist:

1. **`BaseQuest` classes.** The main system. There are **459** distinct direct
   `BaseQuest` subclasses across **207** files, and **197** `MondainQuester`
   givers (plus 25 `BaseQuester` and 2 `HeritageQuester`). A giver offers a
   quest through `MondainQuestGump`; the character holds up to ten active
   quests in `PlayerMobile.Quests` and keeps completion and restart records in
   `PlayerMobile.DoneQuests`.
2. **`QuestSystem` storylines.** **8** long quests derive from `QuestSystem`:
   `CollectorQuest`, `WitchApprenticeQuest`, `SolenMatriarchQuest`,
   `StudyOfSolenQuest`, `TerribleHatchlingsQuest`, `AmbitiousQueenQuest`,
   `TimeForLegendsQuest` and `TheSummoningQuest`. Each holds one active
   `PlayerMobile.Quest`, runs a 0.5 s timer and uses its own offer gump and
   `QuestConversation` classes.
3. **Quest documents.** `Encyclopedia/quests/*.json` as implemented by the
   Quest Engine (`Scripts/Crucible/Frameworks/Quests/`). Eight documents exist
   (the three `circle-of-rot` steps plus `magincia-ruin-shard-quest`,
   `ophidian-brood-cull`, `shadowlords-tear-quest`, `intrinsic-counterattack`
   and `intrinsic-under-siege`). They run on the stock `BaseQuest` gumps and are
   the only quests recorded in `PrototypeQuestState`.

The giver path is worth knowing for the comparison. `MondainQuester.OnTalk`
checks, in order: the ten-quest cap, `QuestHelper.DeliveryArrived`,
`QuestHelper.InProgress`, `QuestHelper.QuestLimitReached`, an active chain in
`PlayerMobile.Chains`, then `QuestHelper.RandomQuest` over the giver's
`Quests`. `QuestHelper.CanOffer` and `Delayed` compare quest types against
`DoneQuests` and block two active quests whose objectives share a type.

## Common themes in the quest corpus

Objective constructor counts are over `Scripts/`. "Custom objectives" are
objective classes declared outside the stock kinds.

| Theme | Evidence | Representative files |
| --- | --- | --- |
| **Kill N of a creature** | **188** `new SlayObjective` uses; variants take a region or a time limit | `Scripts/Quests/TieredQuests/PercolemTieredQuests.cs` (random 15 or 20 Boura), `Scripts/Quests/TerribleHatchlings/Objectives.cs` |
| **Collect N of an item** | **218** `new ObtainObjective` uses | `Scripts/Quests/ALittleSomething.cs` (1 Brilliant Amber), `Scripts/Services/MondainsLegacyQuests/QuestObjectives.cs` |
| **Deliver an item to an NPC** | **33** `new DeliverObjective` uses; `DeliverObjective.OnAccept` creates the item when `StartingItem` is null | `Encyclopedia/quests/circle-of-rot-2-writ.json`, `Scripts/Quests/CloakOfHumility/` |
| **Escort an NPC** | **30** `new EscortObjective` uses; `BaseEscort` and Escortables provide the follower | `Scripts/Quests/EscortToDugan.cs`, `Scripts/Services/Dungeons/WrongDungeon/Quests/EscortToWrongEntrance.cs` |
| **Learn a skill (apprentice)** | **26** `new ApprenticeObjective` uses; accelerated gain in `ApprenticeRegion` | `Scripts/Quests/DiscoveringAnimalTraining/`, Bard Mastery quests |
| **Dialogue, story and questions** | **75** `QuestConversation` classes; `QuestionAndAnswerObjective` and `QAndAGump` | `Scripts/Quests/WitchApprentice/Conversations.cs`, `Scripts/Quests/Collector/Conversations.cs`, `Scripts/Quests/CloakOfHumility/CloakOfHumilityQuest.cs`, `Scripts/Quests/The Ritual/` |
| **Chains** | **28** named chains in `BaseChain.Chains`; **95** `ChainID` overrides, **73** `NextQuest` overrides | `Scripts/Services/MondainsLegacyQuests/QuestChains.cs` (Spellweaving, Blighted Grove, Cloak of Humility, Myrmidex, Ritual and more) |
| **One-time and cooldown rules** | `DoneOnce` in **67** files; **41** `RestartDelay` overrides; tiered repeatable quests (`ITierQuest`) | `Scripts/Quests/EscortToDugan.cs`, `Scripts/Quests/TieredQuests/` |
| **Reward packs** | **440** `new BaseReward` uses; **136** distinct item types; satchels, imbuing bags, talismans, recipe scrolls, title deeds and random-mod items | `Scripts/Services/MondainsLegacyQuests/BaseReward.cs` (`Armor`, `Weapon`, `Jewlery`, `SmithRecipe`, `FletcherRunic`) |
| **Custom one-off gameplay** | **51** distinct custom objective classes in **30** files | `Scripts/Quests/Mad Scientist/MadScientistQuest.cs` (collect 20 ingredients in 15 s), `Scripts/Quests/The Ritual/Puzzle.cs`, `Scripts/Quests/ProfessionFishQuest/`, `Scripts/Quests/ProfessionalBountyQuest/`, `Scripts/Quests/Collector/`, `Scripts/Quests/CloakOfHumility/` |
| **World fixtures tied to a quest** | Generators, spawners, teleporters, custom regions and timers | `Scripts/Quests/TheBlackGate/Generate.cs`, `Scripts/Quests/Eodon/Valley of One Quest/MyrmidexSpawner.cs`, `Scripts/Services/MondainsLegacyQuests/ApprenticeRegion.cs` |

The usual shape is: **one character talks to a giver, accepts a task, does one
of a few recognised tasks (kill, fetch, deliver, escort, train), returns, gets
an item reward, and is held by a one-time or cooldown rule.** The long
`QuestSystem` storylines and the custom minigames are the exceptions.

## What the Event Engine can express today

From `EventActionKinds`, `EventObjectiveKinds`, `EventCollection` and
`Documentation/Engineering/event-engine.md`:

- **Schedule:** a document has `startUtc`, `durationMinutes`, `repeatMinutes`
  and `enabled`; absent `startUtc` means manual only. The run is one global
  clock derived from wall-clock time, not per player.
- **Steps (`EventActionKinds`):** `announce` (broadcast), `spawn` (refill a
  JSON spawn node), `clear` (despawn a node), `spawner` (create an event-owned
  node for one definition and count, radius 12 and 30-60 second respawn
  unless the step overrides them), `gate` (place one definition entity at a fixed point, tracked by
  serial and removed at the end), `collector` (place the turn-in NPC),
  `reward` (give an item to **each recorded participant**, online now or held
  for their next sign-in), `run` (start another event), `stop` (stop one that
  is running), `wait` (pause later steps until a target stops), `sequence`
  (start a list of events in order, waiting for each) and `fail` (end
  the run as failed). A paused run ends on its duration like any other.
- **Participation:** each run records the players who took part (serial and
  name) with one personal progress counter per objective and collection
  turn-in totals. A player takes part when they kill for a slay objective or in
  a collection's scope, stand at a visit place, count for a quest objective, or
  turn an item or pet in at the collector. The list and counters are saved with
  the run, shown in status, and `reward` pays only those players; `objective`
  and `minProgress` on a reward step pay only participants whose own progress
  on that objective reaches the threshold. A participant who is offline gets a
  held reward on sign-in.
- **Objectives (`EventObjectiveKinds`):** `slay` (creature definition or
  compiled class), `visit` (region or location plus radius), `quest` (a quest
  document id). Progress is one counter per objective in `EventRuntime.Progress`,
  shared by the whole run, plus one personal counter per participant per
  objective.
- **Collection (`EventCollection`):** kill drops with `chance` up to 10 rows,
  `turnIn`, optional `points`; facet and region scope; `collector` turn-in on
  `EventCollector` for a per-character balance in `EventCollectionState`;
  prizes or rewards (up to 10), `topPrizes` rank payouts (up to 5),
  `required` 1-100, pet rows (up to 10), and the `donationOnly` shape that
  takes any listed item and skips kill drops.
- **Ending:** when the last objective is met, the remaining steps run at once
  and the run ends as `won`; it ends as `expired` when the clock runs out, or
  as `failed` when a `fail` step fires. A manual stop, a disable or an invalid
  target gives `stopped`, `disabled` or `invalid`. `reward` pays participants,
  and holds the item for an offline participant until their next sign-in.
- **State:** `Saves/Events/state.json`, `collections.json`, `awards.json`,
  `reward-holds.json` and `reward-paid.json`. Editor and API are at Seer.

## Gap analysis against the quest themes

### Fits the Event Engine

- **World hunts and invasions:** announce, open spawn nodes, place a boss,
  count kills, clean up. This is the engine's own design.
- **Seasonal token hunts and treasure seasons:** kill drops, collector
  turn-in, points, prizes, top-donor payout. This matches the
  Treasures-of-Tokuno shape, not a quest giver.
- **Shared "reach this place" goals:** a `visit` objective.

### Partial fit

| Quest theme | What an event can do | What it cannot do |
| --- | --- | --- |
| **Fetch N items** | A collection with `items` and `points` lets a player hand matching items to a collector for prizes; `donationOnly` takes listed items without kill drops. | No accept or completion record per character, no one-time or turn-in cooldown rule, no "reward after exactly N handed in" other than the points price, and the balance repeats with no end. Kill drops do have a per-character cooldown and daily cap. `EventCollection.IsTurnIn` takes only listed items. |
| **Deliver to an NPC** | A collector can take listed items at a fixed spot. | No starting item created on accept, no named delivery target, no per-player delivery step, no return-to-giver step. |
| **Kill task / repeatable bounty** | A `slay` objective plus a step; each participant has a personal kill counter and `reward` can filter on one objective's minimum personal progress. | Run progress is global and personal counters are contribution counts only. No accept or completion record, no per-character cooldown, and no per-player reward amount. `EventObjective.IsSlay` does not read a region. |
| **Tiered repeatable quests** | `repeatMinutes` repeats the run. | No per-character cooldown or tier state, no random variant choice such as the two Boura options in `BouraBouraQuest`, no group tracking. |
| **Chains and prerequisites** | A `quest` objective counts players who finished a quest document. | `EventEngine` reads `PrototypeQuestState.IsCompleted` only, so the 459 compiled quests never count. There is no per-player sequence, no `NextQuest` equivalent, no branch, and no "in progress" or "not done" check. |
| **Quest giver and offer flow** | `gate` can place one NPC for the run. | The NPC cannot offer, accept, decline, log or track a task; there is no quest log and no per-player text. |

### Not possible with the Event Engine

- **Per-player task state and per-player reward choice.** Per-player progress
  now exists for objective contributions and collection turn-ins, and `reward`
  can filter on one objective's minimum progress. There is still no accept or
  completion record, no cooldown, no quest-log entry, no per-player reward
  amount, and no reward tied to more than one objective's contributors. This
  still blocks the personal-quest shape behind most of the corpus.
- **Escorts.** No follower AI, arrival check per player, or failure rule. A
  `gate` places a stationary entity only.
- **Skill and apprentice objectives.** No skill-gain condition and no
  accelerated skill gain. Rewards are item definitions or classes.
- **Conversations, questions and puzzles.** No NPC dialogue, no gumps, no
  `QuestionAndAnswerObjective` equivalent and no puzzle hook.
- **Per-player time limits.** The clock is the run's duration. A timed
  objective (`seconds` on `SlayObjective` and the other kinds) has no event
  form.
- **Custom scripted mechanics.** Steps are the twelve actions above. There are
  no temporary quest items, no scripted NPC or creature behaviour, no
  teleporter or puzzle object built by the event, and no random-mod reward path
  like `BaseReward.Armor` or `Jewlery`.
- **Failure condition.** A `fail` step ends a run as `failed`, but it fires by
  time alone: there is no condition failure, no per-objective timer and no
  branching.
- **Rewards beyond items.** Titles and skill or stat changes are not direct
  rewards; a title deed or scroll can only be given as an item.

### Concrete code-level gaps found

- `EventEngine` counts a `quest` objective from
  `PrototypeQuestState.IsCompleted(player, id)` only. Compiled `BaseQuest`
  completion is not visible to an event.
- Objective progress lives in one `List<int> Progress` on `EventRuntime`
  (run-level) and in each `EventParticipant.Progress` (personal, one counter
  per objective), with `TurnIns` and `TurnInPoints` for collection hand-ins. A
  reward step can filter on one objective's personal progress; there is still
  no accept, completion, per-player task cooldown or quest-log state.
- `EventObjective.IsSlay` matches a creature definition or class; `Region` is
  read only by `IsAt` for `visit`.
- `EventActionKinds` can place one entity per `gate` step and clean it up at
  the end, and a `spawner` step creates an event-owned node for one definition
  and count, with optional radius and respawn seconds (defaults 12 and 30-60).
  It still cannot
  place a mixed group, start an escort, open a dialogue or give a starting item
  to an accepting player.
- A collection is one block per event (`MaxDrops` 10, `MaxRewards` 10,
  `MaxRequired` 100, `MaxTopPrizes` 5, `MaxRegions` 24, `MaxPets` 10), keyed by
  event id in `EventCollectionState`, with paid occurrences in
  `EventRewardPayouts` (`reward-paid.json`). Kill drops have a per-character
  cooldown and daily cap (default 30 seconds and 200 items; the limits allow up
  to 86,400 seconds and 100,000 items); these limit drops, not personal task
  state. Two events still cannot share a wallet. A drop is worth one point
  unless `points` is set on its row.
- `EventEngine.OnMobileDeath` counts a kill for any player or player-owned pet
  during the run, not only for players who joined or contributed. A killer
  enters the participant list only when the kill advances a slay objective or
  is inside a collection's scope; `reward` pays those participants, not every
  online player.

## Decisions and recommendation

- **Keep the two tools separate.** Use the Event Engine for shared, scheduled
  world activity and seasons. Use stock quests or Quest Engine documents for
  personal tasks. Rejected alternative: grow the Event Engine into a full
  quest system. That would duplicate the giver, quest log, reward gump, chain
  and cooldown machinery `BaseQuest` already owns, and it contradicts the
  Event Engine's recorded decision that `obtain` and `deliver` stay in the
  quest framework.
- **If the Event Engine is extended, the order that unlocks the most corpus
  is:** first per-player task state (accept, progress, complete, one-time and
  cooldown flags, quest-log entry), then `obtain` and `deliver` objectives plus
  region-scoped and timed options, then richer quest conditions (`in
  progress`, `not done`, compiled quest completion). Escort, apprentice,
  dialogue, Q&A and puzzles stay in code or in the Quest Engine as new
  objective kinds; they are not document material.
- **The closest event shape to an existing quest is the collection turn-in.**
  It covers fetch-style hand-ins at a fixed NPC for points and prizes. It is
  not a replacement for a quest: it has no accept, no completion, no chain and
  no per-character task limit (kill drops do have a per-character cooldown and
  daily cap).

## Verification status

- The theme counts were reviewed on 2026-12-15 by reading the files in the
  file map and scanning `Scripts/` with ripgrep. No event was authored to
  recreate a quest and no shard run was used to confirm the quest comparison.
- On 2026-12-15 the participation gap below was narrowed: the
  `EventRuntime.Participants` list, participants-only `reward` steps and held
  rewards for offline participants (`EventRewardHolds`) were built to a
  temporary folder (`Scripts.csproj`, 0 warnings, 0 errors) while the shard
  ran, but not restarted or run. See `event-engine.md` for what was and was
  not verified.
- On 2026-12-18 the collection drop gap was narrowed: kills now have a
  per-character drop cooldown and daily cap, and a repeating document has an
  authored `rewardRepeatLimit`: once per participant by default, 0 for every
  repeat with no payout ledger rows (farming allowed), or a manual cap. `dotnet build NexusUO.sln -v q`
  passed with 0 warnings and 0 errors; temporary xUnit harnesses passed tests
  for the payout ledger, hold expiry, collection limits and document
  round-trip. See `event-engine.md` for what was and was not run on a live
  shard.
- On 2026-12-16 per-player event progress was added: `EventParticipant`
  carries `Progress`, `TurnIns` and `TurnInPoints`; `reward` steps accept
  `objective` and `minProgress`; status and the editor show per-player
  progress. `dotnet build NexusUO.sln -v q` passed with 0 warnings and 0
  errors. A live check on the running shard confirmed validation, serialization,
  per-player visit progress `[1, 0]`, state persistence across restart, a
  filtered reward held for the qualifying participant, and explicit no-eligible
  log lines for the other two reward steps. A later live check on 2026-12-16
  confirmed a slay kill, a quest finisher, a collector turn-in and loading an
  old state file without per-player fields; the slay path needed a fix because
  `MobileDeath` fires after the creature is deleted. The browser editor was not
  exercised; see `event-engine.md` for the full verification block.
- On 2026-12-19 the code-level statements were re-checked against current
  source: `fail`, `run`, `stop`, `wait`, `sequence` and `spawner` steps exist,
  collections accept `points` per drop and pet, and six quest documents were
  present then (eight by 2026-12-20, after the two `intrinsic` documents were
  added). The sequence step, wait expiry and spawner radius/respawn options
  were added that day; tests are in `EventGapTests.cs` (build/test state is in
  `event-engine.md`).
- The Event Engine statements are read from `EventActionKinds.cs`,
  `EventObjective.cs`, `EventEngine.cs`, `EventCollection.cs`,
  `EventCollector.cs` and `Documentation/Engineering/event-engine.md`. Runtime
  checks already recorded there are not repeated here.
- Counts are lexical grep results. A helper in one file can account for
  several constructor matches, and some quest classes are nested in a giver's
  file. Treat them as weights of the themes, not exact quest totals.
- No user-facing page was added for this document. The user-facing summary of
  the difference is a section on `Documentation/user/quest-engine.md`.

## Known gaps and the next step

- The survey read the stock objective kinds and the custom objective classes,
  but did not read every one of the 459 quest classes end to end. The
  custom-mechanic theme is counted by class, not by full behaviour review.
- Seasonal and Town Cryer quests were counted by directory only; their full
  offer paths were not traced.
- The gap that will not close by extending the Event Engine is the personal
  quest shape. Decide between: building per-player event tasks, or routing
  personal quests through the Quest Engine and keeping events for shared
  world activity. The recommendation above is the second.

Participation, per-player objective progress, collection turn-in totals and
filtered `reward` steps are built. Next step: decide whether to build full
per-player task state (accept, complete, cooldown, quest-log entry) in the
Event Engine, or keep the shared-activity boundary and add the remaining quest
themes as Quest Engine objective kinds or compiled scripts.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
