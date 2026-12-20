# Quest engine

## Purpose and the problem it solves

Quests in this fork are **classes**. `BaseQuest` subclasses live under
`Scripts/Services/MondainsLegacyQuests/` and `Scripts/Quests/`, and a quester is
a `MondainQuester` whose `Quests` property returns `Type[]`. Adding a quest
means writing a class, a quester class, and rebuilding the shard.

This engine makes a quest a **document** in `Encyclopedia/quests/`, the same
store the
Prototyping Lab uses for creatures, so a quest can be authored and tested
without a compiled class. It does not replace the stock engine: the existing
quests keep running exactly as they did, and a data quest uses the stock gumps,
objectives, rewards and `PlayerMobile.Quests` log.

The hard part was not the document format. It was identity:

- `QuestHelper.CanOffer`, `Delayed`, `GetRestartInfo`, `CheckDoneOnce` and
  `InProgress` all compare `quest.GetType()`.
- `PlayerMobile.DoneQuests` stores a `Type` and serialises it with
  `WriteObjectType`.
- `BaseQuest.RemoveQuest` calls `QuestHelper.Delay(Owner, GetType(), ...)`.
- `QuestChains.BaseChain.Chains` is a static `Type[][]`.
- `QuestReader.Construct` calls `Activator.CreateInstance(type)` with no
  arguments, then `BaseQuest.Deserialize` walks the objective list.

A single data-driven `PrototypeQuest` class would collide with itself in every
one of those places, and `BaseQuest.Deserialize` reads the objective list before
any per-quest definition id in the stream could be read. The design below works
around all five without editing `PlayerMobile`'s save format or the stock
engine.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/Quests/QuestDefinition.cs` | Document model, the `Encyclopedia/quests/` loader (`DefinitionSpawner.FindFile`), validation |
| `Scripts/Crucible/Frameworks/Quests/PrototypeQuest.cs` | `BaseQuest` subclass that builds objectives/rewards from a document and saves itself |
| `Scripts/Crucible/Frameworks/Quests/SlayDefinitionObjective.cs` | `SlayObjective` that matches a definition id, not a CLR type |
| `Scripts/Crucible/Frameworks/Quests/ObtainTypeObjective.cs` | `ObtainObjective` that counts carried items on the quest slice and optionally takes them on completion |
| `Scripts/Crucible/Frameworks/Quests/DeliverDefinitionObjective.cs` | `DeliverObjective` that accepts any mobile, by class or definition |
| `Scripts/Crucible/Frameworks/Quests/DefinitionReward.cs` | `BaseReward` subclass for an item definition reward, with optional hue and item name |
| `Scripts/Crucible/Frameworks/Quests/DocumentReward.cs` | `BaseReward` subclass for a class reward, applying the document's optional hue and item name in `CreateItem` |
| `Scripts/Crucible/Frameworks/Quests/VisitObjective.cs` | Location objective: a region, or a point within a radius, with optional on-foot and night conditions |
| `Scripts/Crucible/Frameworks/Quests/AmbushObjective.cs` | Proximity trigger: arrival spawns the guardians, their deaths complete the step |
| `Scripts/Crucible/Frameworks/Quests/PrototypeQuester.cs` | `BaseQuester` that offers documents listed in `QuestIds` |
| `Scripts/Crucible/Frameworks/Quests/PrototypeQuestState.cs` | Side-state file for restart and done-once history |
| `Scripts/Crucible/Frameworks/Quests/PrototypeQuestCommands.cs` | `[PrototypeQuest` admin/test command |
| `Scripts/Crucible/Frameworks/Quests/QuestApi.cs` | JSON API behind the WebUX builder |
| `Server/Crucible/Core/ContentAudit.cs` | Revision tokens, previous-version snapshots and the audit line for every quest save |
| `Server/Crucible/Pages/quest-engine.html` | The Quest Engine builder page |
| `Encyclopedia/quests/<id>.json` | The documents (`"kind": "quest"`) |
| `Saves/Quests/PrototypeQuests.bin` | Runtime history, written on world save |

## Save protection

Every save and delete goes through `ContentAudit`. `GET /api/quests/entry`
returns an `X-Content-Revision` header (a hash of the file bytes); the builder
sends it back as `X-Content-Revision`, and a missing or stale token is refused
with `409` and the current token. The previous file is copied to
`Saves/Crucible/history/quest/<id>/` before the write. See `content-audit.md`.

## Quest document

A file is a quest only when `"kind"` is `"quest"`, and quests live in
`Encyclopedia/quests/` beside the other kind folders. `QuestDefinitions.All`
reads every definition document (`DefinitionSpawner.DocumentFiles`) and keeps
the quests, so a quest written before the split is still offered. `id` comes
from the file name, as it does for creatures.

```json
{
  "version": 1,
  "id": "hunt-orcish-necromancers",
  "name": "The Circle of Rot",
  "kind": "quest",
  "title": "The Circle of Rot",
  "description": "Orcish necromancers have been raising the dead ...",
  "offer": "Will you break the circle?",
  "refuse": "Then the woods will keep their dead.",
  "inProgress": "The circle still stands.",
  "complete": "The circle is broken. Take this.",
  "restartDelaySeconds": 3600,
  "doneOnce": false,
  "chain": "circle-of-rot",
  "requires": ["circle-of-rot-1-bones"],
  "next": "circle-of-rot-3-site",
  "objectives": [
    { "kind": "slay", "definition": "orcishnecromancer", "amount": 5 }
  ],
  "rewards": [
    { "kind": "gold", "amount": 500 },
    { "kind": "item", "type": "GoldRing", "amount": 1,
      "name": "a ring of the circle" }
  ]
}
```

- `definition` names an Encyclopedia definition; `type` names a compiled
  `BaseCreature`. `definition` wins when both are present. The objective's
  `name` defaults to the referenced definition's `name`, then to the type name;
  it is what the quest log prints.
- `region`, `label` and `seconds` are passed straight to `SlayObjective`, so a
  timed or region-locked kill objective works the same way it does in a
  compiled quest. `seconds` above zero makes the quest timer run.
- `chain`, `requires` and `next` are optional and described under
  [Chains](#chains).
- `restartDelaySeconds`: `0` means no delay, positive is a lockout after
  completion, `-1` means "cannot be taken again" (`TimeSpan.MaxValue` in
  `BaseQuest` terms) - after quitting *and* after completion. A `-1` is stored as
  a permanent `RestartTime` of `DateTime.MaxValue` rather than "now plus the
  delay", because nothing can be added past `DateTime.MaxValue`.
- `doneOnce` records completion permanently, independently of the delay.
- Rewards are `BaseReward` instances: `gold` is `typeof(Gold)` with the amount,
  `item` is the named type. `name` is the display line in the reward gump, not
  a rename of the produced item; `itemName` (item rewards only) renames the
  produced item, and `hue` (0-65535, 0 = unchanged) tints it. Both are applied
  in `CreateItem` by `DocumentReward` or `DefinitionReward` before the stock
  reward path places the item.
- An `item` reward may also name an encyclopedia **item definition**
  (`{ "kind": "item", "type": "circle-blade" }`). It becomes a
  `DefinitionReward`, which builds the item through `DefinitionSpawner`, so the
  reward carries the document's overrides, capabilities and loot instead of a
  bare class instance. The display name defaults to the definition's `name`; a
  creature definition is refused by both `QuestDefinitions.Validate` and
  `BuildReward`.
- `BaseReward.CreateItem()` is the seam. `BaseQuest.GiveRewards` used to call
  `Activator.CreateInstance(reward.Type)` itself, which is why a definition id
  could never be a reward at all; the virtual method keeps the class path
  unchanged and lets a definition reward build its own item.
- `BaseReward.HasItem` is the second half of the seam: `QuestHelper.AnyRewards`
  used to answer "is there a reward" from `Type != null`, which a definition
  reward cannot satisfy, so a quest whose only reward was a definition would
  have completed with no reward screen. `AnyRewards` now asks `HasItem`, and
  `DefinitionReward` overrides it.
- A running quest stores a definition reward as `definition:<id>` in its own
  save stream - still one string per reward, so no version bump - and
  `DefinitionReward.TryParse` rebuilds it on load.
- The quest text is copied onto the running quest, so editing the document does
  not rewrite quests a character already has. This matches the prototyping
  framework's "live instances are snapshots" rule.

## How it works

### Loading

`QuestDefinitions.Load(id)` asks `DefinitionSpawner.FindFile` for the document -
`Encyclopedia/quests/<id>.json` first, then the other kind folders and the flat
`Encyclopedia/` - and caches the parsed document against the file's
`File.GetLastWriteTimeUtc`, exactly like `PrototypeGraph.Load`. A changed file is
re-read on the next offer; `[PrototypeQuest reload` clears the cache explicitly.
Non-quest files are cached as `null` so every `All()` scan does not re-parse the
creature documents.

`Validate` checks the id, at least one objective, positive amounts, supported
kinds, `restartDelaySeconds >= -1`, that a `definition` exists and has a
`BaseCreature` base type, that a `type` resolves to a `BaseCreature`, and that
an item reward resolves to an `Item`. It also checks each objective against its
kind (an `obtain`/`deliver` type must be an `Item`, a delivery needs a
recipient, a visit needs a region or a location, an ambush needs one of those
plus a `definition` or `type` it can spawn as a `BaseCreature`, a radius is
1-64, and a named region must be loaded), and walks `requires`/`next` for id
shape, self-reference and existence. `[PrototypeQuest validate` prints it as a
report. Web saves run the same checks through `QuestApi.ValidateDocument` and
refuse non-warning errors; warning lines, such as `restartDelaySeconds: -1`,
still save.

`restartDelaySeconds: -1` is valid but `Validate` adds a non-blocking
`warning: ...` line. `QuestApi.ValidateDocument` skips `warning:` entries when
building its blocking error list, so such a quest still saves and its save
response `issues` carries the warning; `/api/quests/entry`, `[PrototypeQuest
info` and the list's issue count show it as well.

## Objective kinds

Five kinds share one objective shape. `kind` defaults to `slay` when omitted,
so every document written before the others existed still parses.

| Kind | Fields | Matches |
| --- | --- | --- |
| `slay` | `definition` or `type`, `amount`, `region`, `seconds`, `label` | a kill reported through `QuestHelper.OnKilledBy` |
| `obtain` | `type` (an `Item`), `amount`, `consume`, `seconds` | what is in the backpack, recounted once a second |
| `deliver` | `type` (an `Item`), `amount`, `destination` or `destinationDefinition`, `destinationName`, `seconds` | talking to the recipient |
| `visit` | `region`, or `location` + `radius`, `onFoot`, `night`, `seconds` | standing in the region, or within `radius` of the point, while every condition holds |
| `ambush` | `definition` or `type`, `region` or `location` + `radius`, `amount`, `message`, `spawnAtPlayer`, `alone`, `seconds` | the death of a creature the step spawned itself |

- `obtain` uses `ObtainTypeObjective`, which overrides `UpdateTime` to count
  `Backpack.FindItemsByType` instead of waiting for the quest-item toggle.
  Stock `ObtainObjective` only advances from `QuestHelper.CheckItem`, which is
  called by the "toggle quest item" context menu and by crafting, so a data
  objective built on it would sit at zero during normal play. Progress is
  recomputed rather than accumulated, so dropping items takes it back off.
  `consume` (default `false`) makes the objective take up to `amount` matching
  ordinary items from the backpack when the quest is turned in. `QuestHelper`
  skips the stock quest-item count for this objective: a non-consuming obtain
  never blocks completion, and a consuming one checks the ordinary backpack
  count and deletes through `ObtainTypeObjective.ConsumeItems`. Two consuming
  objectives can name the same item, so `ObtainTypeObjective.CanConsumeAll`
  sums the required amount per item type across every unconsumed consuming
  objective before anything is deleted. `PrototypeQuest.ConsumeObtainItems`
  and `QuestHelper.TryDeleteItems` both refuse to take items unless the
  backpack holds that total, and `ConsumeItems` returns `false` without
  deleting when the count is below `MaxProgress`. The flag is opt-in so
  existing documents such as `circle-of-rot-1-bones` keep their current
  behaviour. Rejected alternative: always consuming would silently change
  every existing obtain quest and break the "show me what you carry" use.
- `deliver` uses `DeliverDefinitionObjective`, which accepts any `Mobile`
  rather than only a `BaseVendor`, and compares a `destinationDefinition`
  against the `PrototypeAttachment` the spawner stamps. `PrototypeQuester.OnTalk`
  calls `PrototypeQuest.TryDeliver` before it offers anything, so a writ can be
  handed back to the same NPC that gave it; a vendor delivery still runs
  through stock `QuestHelper.DeliveryArrived` because the subclass is still a
  `DeliverObjective`.
- `visit` uses `VisitObjective`. `PlayerMobile.OnLocationChange` and
  `OnMapChange` call `PrototypeQuest.OnPlayerMoved`, which completes a visit
  on the crossing itself, so a player who steps in and out inside one second
  is still counted. Two optional conditions are checked inside `IsThere`:
  `onFoot` refuses while `owner.Mount != null`, and `night` refuses unless the
  game hour at the player's position is 22:00 to 03:59
  (`VisitObjective.IsNightHours`). `OnPlayerMoved` returns early while
  `MondainQuestData.QuestData` is null, which covers early startup and test
  construction before the quest store exists. The one-second `BaseQuest`
  slice remains as the fallback
  for a player already inside the area when the quest starts and for the
  countdown; the class sets `Timed` so `HasTimer()` is true and the slice
  starts, and owns its own countdown because `BaseObjective.UpdateTime` treats
  `Timed` with `Seconds` 0 as an instant failure. `location` is `"x,y"` or
  `"x,y,map"` and defaults to Felucca. Rejected alternative: hooking every
  mobile's movement would add a callback to every creature step for a check
  only player quests need.
- `ambush` uses `AmbushObjective`, a `SlayObjective` that springs on the same
  movement hook (`TrySpring`) and is still polled once a second as a fallback.
  Entering the region, or coming within `radius` of the point, builds
  the named `definition` through `DefinitionSpawner` (or constructs `type`)
  at the site, records the serials it spawned, and says `message` to the
  owner. The step completes only when `amount` of those serials die: a copy
  of the same creature elsewhere, or another player's copy, does not count.
  The spawn, the trigger flag and the serials are part of the quest save, so
  a reloaded ambush still matches its own kill. If the guardians vanish
  without dying the step re-arms, and a resigned quest deletes them rather
  than leaving them standing.

  Two optional fields tune the encounter. `spawnAtPlayer` places the guardians
  at the owner's tile on the owner's map instead of the document point.
  `alone` holds the ambush shut while another living player stands at the site
  (inside the region, or within the radius - at least 8 tiles - of the point).
  The step still counts only the serials it spawned; `type` guardians carry no
  `PrototypeAttachment`, which does not matter because the serial match is the
  check.

  ```json
  { "kind": "ambush", "definition": "circle-keeper", "amount": 1,
    "location": "600,880,Felucca", "radius": 5,
    "spawnAtPlayer": true, "alone": true,
    "message": "The circle closes. Something wearing its bones stands up." }
  ```

- `seconds` above zero is a time limit on all five kinds. A timed command
  objective fails the whole quest when it runs out, which is the stock
  behaviour. On an `ambush` the countdown starts when the ambush springs, not
  when the player arrives.

### Offer, accept, progress

`PrototypeQuester.OnTalk` is the whole flow, because deriving from
`BaseQuester` avoids `MondainQuester.Quests` and
`QuestHelper.InProgress(player, quester)`, both of which are type-keyed:

1. A delivery addressed to this NPC is checked first (`TryDeliver`), before
   any offer, mirroring the vendor order in `MondainQuester.OnTalk`.
2. An active `PrototypeQuest` on the player whose `DefinitionId` is in
   `QuestIds` (and whose `Quester` is this NPC or null) is shown as
   in-progress, or as a reward/complete gump when `BaseQuest.Completed`.
3. Otherwise `QuestHelper.QuestLimitReached` enforces the stock ten-quest cap.
4. The first document that `PrototypeQuestState.MeetsRequirements` and
   `CanOffer` accept is built with `new PrototypeQuest(definition)`, given
   `Owner` and `Quester`, and offered through the stock `MondainQuestGump(quest)`.
   A document whose `requires` are unfinished is skipped, and if that was the
   only reason nothing was offered the giver says so by name instead of the
   generic refusal.

Accepting goes through `BaseQuest.OnAccept`, so the accept sound, the quest log
message, the `PlayerMobile.Quests` entry and the objective timer are all stock.
Completion goes through `BaseQuest.GiveRewards`, so `BaseReward` construction,
backpack placement, the reward gump and `PointsSystem.CompleteQuest` are stock
too. The only stock behaviour replaced is `RemoveQuest`.

### Objective matching

`SlayObjective.IsObjective` is `type.IsInstanceOfType(mob)`. Every definition
built on `AncientLich` therefore counts for an `AncientLich` objective, and no
objective can name one definition. `SlayDefinitionObjective` overrides
`IsObjective` to read the `PrototypeAttachment` the spawner stamps on a
definition-backed creature and compare `DefinitionId`, with the same
`Controlled` and `Region` checks the base class applies.

Kill notification is already wired: `BaseCreature` calls
`QuestHelper.OnKilledBy`, which walks `player.Quests` and calls
`SlayObjective.Update` on each `SlayObjective`, including this subclass.
The other kinds use the slice plus the player movement hook.
`ObtainTypeObjective`, `VisitObjective` and `AmbushObjective` override
`UpdateTime`, which `BaseQuest.Slice` already calls once a second for every
objective; `PrototypeQuest.OnPlayerMoved` also completes a visit and springs
an ambush from `PlayerMobile.OnLocationChange` and `OnMapChange`.
`DeliverDefinitionObjective` is called from `PrototypeQuester.OnTalk` and from
stock `QuestHelper.DeliveryArrived`. An ambush reuses the slay hook: its
`IsObjective` matches only the serials the step spawned, which is why the
guardian's death arrives through the same `SlayObjective.Update` call.

## Chains

A chain is three fields rather than a container, so every step stays an
independent document with its own text, objectives, rewards and restart rules:

- `chain` - a label (`circle-of-rot`) used for grouping, `[PrototypeQuest
  chain` and the builder. It does not gate anything on its own.
- `requires` - quest ids that must be **completed** by this character first.
  Completion comes from `PrototypeQuestState`, so a required step counts even
  if it is repeatable and even if its restart delay has expired.
- `next` - the step offered automatically when this one is rewarded.

`PrototypeQuest.GiveRewards` calls `base.GiveRewards()` (stock rewards,
`RemoveQuest`, the completion record) and then offers `next` to the same owner
from the same giver, subject to the quest cap, `MeetsRequirements` and
`CanOffer`. A chain therefore reads as one conversation instead of a walk back
to the NPC.

Both links are copied onto the running quest when it is accepted, like the rest
of the document, so a chain accepted from an older file still finishes the way
it started. Cycles are not rejected: `requires` is checked when offering and
`InChain` falls back to name order for anything a `next` walk cannot reach,
which keeps a half-written chain listable while it is being authored.

`Encyclopedia/quests/circle-of-rot-1-bones.json`, `-2-writ.json` and
`-3-site.json`
are a worked example: obtain ten bones, deliver a sealed writ back to the giver,
then stand in the old grave field and break the circle by killing the keeper it
raises. The second step requires the first; the third
requires both.

### Saving a running quest

`PrototypeQuest` overrides `Serialize`/`Deserialize` wholesale. It writes:

- the definition id and the text snapshot (title, description, refuse,
  in-progress, complete);
- `RestartDelaySeconds` and `DoneOnce`, so a loaded quest knows its own lockout
  rules even if the document changed;
- the chain snapshot (`chain`, `next`, `requires`);
- owner, quester type and quester reference;
- each objective's own kind byte and fields: `slay` (`definition`/type, name,
  max, progress, seconds, region, label), `obtain` (item type, name, max,
  progress, seconds, consume, consumed), `deliver` (item type, delivery name, max, progress,
  seconds, destination type, destination definition, recipient name), `visit`
  (name, region, point, map, radius, progress, seconds) and `ambush` (name,
  site region, point, map, radius, spawn definition and type, message, trigger
  flag, max, progress, seconds, spawned serials);
- each reward's type, amount, display name, hue and item name.

The stream version is now 3. Version 2 records load with `onFoot`/`night` and
`spawnAtPlayer`/`alone` false and reward hue 0 / empty item name; version 1
records load with `consume` and `consumed` false on obtain objectives; a version 0 record - a quest saved
before chains and the new kinds existed - still loads: the chain block and any
objective kind above 2 are simply absent from it. A loaded quest with a
polling objective restarts its slice in `Deserialize`, because `BaseQuest` only
starts the timer in `OnAccept`.

`BaseQuest.Serialize` is not called, and `BaseObjective.Serialize` is not used,
because both assume a compiled constructor rebuilt the same list in the same
order. A running quest is therefore self-contained: deleting or editing the
document does not corrupt a quest that is already in the log. Quest-level
framing still comes from `QuestWriter.Quests`, and `QuestReader.Construct`
still finds the class by full name.

### Restart and done-once history

`PrototypeQuestState` owns `Saves/Quests/PrototypeQuests.bin`, a versioned
`Persistence` file keyed by `PlayerMobile.Serial` and definition id. It holds
only records that mean something:

- `Completed` - the character finished the quest, so `doneOnce` refuses it;
- `RestartTime` - a live lockout, or `DateTime.MaxValue` for a permanent one.

`PrototypeQuest.RemoveQuest` writes the record: completed quests record their
`RestartDelay`/`DoneOnce`, a quit records a lock only when the document says
`-1`, and everything else leaves no trace. `MarkFinished` writes
`DateTime.MaxValue` directly for a `-1` delay or a `doneOnce` completion, and
`RestartAt` clamps every other addition, so a lockout can never overflow the
clock. Expired lockouts are pruned on save
and on `CanOffer`. `[PrototypeQuest clear` removes one by hand for testing.

A permanent lock is only kept while the document still justifies it. `CanOffer`
clears a `DateTime.MaxValue` restart when the document no longer asks for one
(its delay is not `-1` and it is not `doneOnce`), keeping `Completed` so the
next link's `requires` still counts the step. Without that, editing a `-1`
document back to a repeatable one would leave every character who finished it
locked out of it, which is exactly how a chain stops at its second step.

The file is loaded in `EventSink.WorldLoad` and written in
`EventSink.WorldSave`, both subscribed from `Configure()`, which the script
compiler invokes before the world loads.

## Commands

```
[PrototypeQuest list
[PrototypeQuest info <id>
[PrototypeQuest chain <chainId> [player]
[PrototypeQuest validate
[PrototypeQuest reload
[PrototypeQuest give <id> [player]
[PrototypeQuest state [player]
[PrototypeQuest clear <id> [player]
```

`give` sends the normal offer gump, so accepting is the same path a player
takes. `info` prints the chain links and one line per objective in its own kind
(`obtain`, `deliver`, `visit`, `slay`). `chain` walks `next` from the head and
prints each step with `completed`, `available` or `locked (needs ...)` for the
named player, which is the fastest way to see why a giver is refusing. `state`
prints completion and restart time per document; `clear` removes the record so
a test does not wait out a delay.

To place a quest giver, author a creature definition with
`"baseType": "PrototypeQuester"` and an override:

```json
"overrides": { "QuestIds": "hunt-orcish-necromancers" }
```

`DefinitionSpawner` applies string overrides reflectively, so `QuestIds`
survives the spawn, and `PrototypeQuester` serialises it with the NPC.

## WebUX builder

`/quest-engine` authors the same documents in the browser. It is not a second
store: a save writes `Encyclopedia/quests/<id>.json` and then calls
`QuestDefinitions.Reload()`, so a quester offers the edit on its next offer. A
document saved before the split is rewritten into `quests/` on that save, and
the flat copy is removed.

| Route | Method | Role |
| --- | --- | --- |
| `/api/quests/list` | GET | Every `"kind": "quest"` file, with objective/reward counts, an issue count and a `broken` flag |
| `/api/quests/entry?id=` | GET | The raw document text, so a file the model rejects is still openable for repair (a file that is not valid JSON is skipped by `list`) |
| `/api/quests/entry` | POST | Validate through `QuestDefinitions.Parse`/`Validate`, write atomically (`.tmp` then replace), reload |
| `/api/quests/delete?id=` | POST | Delete, unless a definition's `QuestIds` override still names the quest |
| `/api/quests/catalog` | GET | Definition ids and names an objective can target, the objective and reward kinds, and the field limits |
| `/api/quests/types?kind=creature\|item&q=&limit=` | GET | Class-name suggestions from the loaded assemblies, same authorable-type rule as the Lab |
| `/api/quests/validate?id=` | GET | Re-run the runtime validator against a saved document |

Both the page and the API sit at `WebSessions.LabMinimumAccess` (Seer) in
`KestrelHost.RequiredAccess`, because they write the same authoring store the
Prototyping Lab writes. The sidebar entry is removed below that rank by the
normal nav filter, and a direct request is sent back to `/` (`302`) while the API
answers with its refusal body.

The editor keeps document keys it does not understand (for example `meta`) and
writes them back, shows a live JSON preview, and locks the id of an existing
document: the id is the file name, so renaming would leave the old file behind.
An objective row starts with a kind and shows only the fields that kind uses: a
`slay` row targets an encyclopedia definition or a class name (exactly one of
`definition` and `type` is sent), an `obtain`/`deliver` row takes an item class,
a `deliver` row adds a recipient class or definition, a `visit` row takes a
region or a location with a radius, and an `ambush` row takes the same place
fields plus the definition or class to spawn and the line spoken when it
springs. A `visit` row has **Must be on foot** and **Must be at night**
checkboxes; an `ambush` row has **Spawn at the player** and **Only when no
other player is there**; a `slay` row has a **Quest log label (cliloc)**
number. A reward row has **Hue** and **Item name**. The Chain section writes
`chain`, `next` and the comma-separated `requires` list as those document
fields.

## Decisions and rejected alternatives

- **Side-state file instead of widening `DoneQuests`.** Adding a definition id
  to `PlayerMobile`'s saved quest history would need a PlayerMobile
  save-version bump and changes to every stock read of `DoneQuests`. The side
  file leaves existing saves and the legacy engine untouched. Rejected
  alternative: a dynamic CLR type per document, which would keep `Type`
  identity but cannot be resolved by `ScriptCompiler.FindTypeByFullName` or by
  `QuestReader` at load.
- **Self-describing quest save instead of rebuild-from-document.** Rebuilding
  objectives from the document at load would make an edited or deleted document
  corrupt a running quest, and would require the document to be readable during
  `WorldLoad`. Writing the objective fields keeps a live quest independent of
  the store.
- **A `SlayObjective` subclass instead of an id list on the stock class.**
  `SlayObjective` is serialised by constructor and is used by hundreds of
  compiled quests; teaching it definition ids would change their behaviour and
  their constructors. The subclass is additive.
- **`BaseQuester`, not `MondainQuester`.** `MondainQuester` requires `Type[]
  Quests` and matches in-progress quests by quester type, which collapses every
  prototype quester into one. `BaseQuester` only requires `OnTalk`.
- **Quest documents, not graph nodes.** A quest is its own document kind with
  its own lifecycle and save record. A behaviour-graph node lives on a
  creature and dies with it, which is the wrong lifetime.
- **The stock gumps and rewards.** `MondainQuestGump`, `BaseReward`,
  `QuestHelper.QuestLimitReached` and `PointsSystem` are reused rather than
  reimplemented, so a data quest looks and behaves like a normal quest.

## Verification

- Built on 2026-12-06 with the shard running (`NexusUO.exe` was alive, so the
  binaries are locked), to a temporary output directory:

  `dotnet build NexusUO.sln -v q -nologo -o %LOCALAPPDATA%/Temp/nexusuo-quest-build`

  **Build succeeded, 0 errors, 36 warnings.** The warnings are the existing
  baseline plus `NETSDK1194` for the solution-level `--output`; none are in
  `Scripts/Crucible/Frameworks/Quests/`. A first attempt failed with one error
  (`SlayObjective` needed `using Server.Engines.Quests;`); the successful build
  is the one after that fix.
- Rebuilt after adding `QuestApi.cs`, the builder page and the Seer gate:
  **Build succeeded, 0 errors, 36 warnings** (the same baseline). The page's
  inline script also passed a syntax-only Bun parse (`bun build`).
- **Correction.** An earlier draft of this section said the engine had never
  been started. That was wrong. The shard has run the slay path end to end,
  verified by its own save state:
  `Saves/Quests/PrototypeQuests.bin` holds one record for
  `hunt-orcish-necromancers` with a `DateTime`, which is only written by
  `PrototypeQuestState.OnWorldSave` after a character took the quest; and
  `Encyclopedia/test-quest.json` is a `PrototypeQuester` document saved by the
  Prototyping Lab (`"editor": "hello-world/prototyping-lab"`) with
  `QuestIds = hunt-orcish-necromancers`, which is the spawn path the whole
  design depends on.
- Chains and the `obtain`, `deliver` and `visit` kinds were built on 2026-12-06
  after that run, with the shard still holding the old binaries, and were first
  run in a shard later the same day - where they crashed (below).
- **First shard run of the chain work, 2026-12-06: it crashed.** The shard wrote
  `Crash 6-12-2026-20-19-59.log` with
  `ArgumentOutOfRangeException: The added or subtracted value results in an
  un-representable DateTime`, thrown from `PrototypeQuestState.MarkFinished`
  (`record.RestartTime = DateTime.UtcNow + restartDelay`) and reached by pressing
  the reward button: `MondainQuestGump.OnResponse` ->
  `PrototypeQuest.GiveRewards` -> `BaseQuest.GiveRewards` ->
  `PrototypeQuest.RemoveQuest`.
- Cause: a completed document with `restartDelaySeconds: -1` arrives at
  `MarkFinished` as `TimeSpan.MaxValue`, and no `DateTime` exists that far ahead.
  The report names no quest id; by elimination it is
  `Encyclopedia/circle-of-rot-2-writ.json`, the only chain document with `-1`
  *and* `doneOnce: false` (the third step's `-1` is never added, because
  `doneOnce` short-circuits first).
- Fixed the same day: `MarkFinished` now writes `DateTime.MaxValue` for any `-1`
  delay, as it already did for `doneOnce`, and `RestartAt` clamps the remaining
  additions instead of trusting the clock not to overflow. Rebuilt with the
  shard still running, to a temporary output directory: **0 errors, 36
  warnings**, the same baseline. **The reward path has not been re-run since**,
  so the fix is compiled, not seen working.
- **Chain re-run, 2026-12-06: the giver stopped offering the second step.**
  `Saves/Quests/PrototypeQuests.bin` was decoded by hand for the test character
  (serial `0xB8C0`, `Demo Dummy`). It holds four records:
  `hunt-orcish-necromancers` and `circle-of-rot-1-bones` completed with a dated
  restart, and `circle-of-rot-2-writ` and `circle-of-rot-3-site` completed with
  `DateTime.MaxValue`. Only `PrototypeQuestState.MarkFinished` writes those, so
  the chain was offered, accepted, completed and rewarded in a shard from the
  first step to the third, and the giver was never the thing that broke. The
  step-2 record is the cause: `circle-of-rot-2-writ.json` said
  `restartDelaySeconds: -1`, and a completed `-1` document is a permanent lock.
  `CanOffer` refused it, and `OfferNext` returns silently when `CanOffer`
  refuses, so the giver said nothing at all.
- Fixed the same day: the writ step now uses `restartDelaySeconds: 0`, and
  `CanOffer` drops a permanent lock once the document no longer asks for one
  (not `doneOnce`, delay not `-1`) while keeping `Completed` so step three's
  `requires` still counts it. Rebuilt to the temporary output directory with the
  shard running (PID 5664): **0 errors, 36 warnings**, the same baseline. **The
  re-offer has not been seen in a shard**; the stale `DateTime.MaxValue` record
  on `0xB8C0` is exactly what the change is meant to clear, so taking step two
  again with that character is the test.
- What that crashed run does establish: a chain step reached `Completed`, its
  rewards were handed out, and the steps before it had been offered in order, so
  `requires` gating and the `next` auto-offer both ran in a shard. Which
  objective kind ticked to get there is not recorded in the report.
  `Saves/Quests/PrototypeQuests.bin` holds four records for serial `0xB8C0`,
  written by the chain run.
- **Still not verified:** a `visit` completion, a version 1 quest stream round
  trip, and any `[PrototypeQuest chain` or `[PrototypeQuest validate` output.
  Serialisation is additive over version 0 by inspection, not by test.
- The three `circle-of-rot-*.json` documents have been JSON-parsed and read
  through the same code paths by inspection only; the validator has not been
  run against them in a shard, and `[PrototypeQuest chain circle-of-rot` has not
  been executed.
- Proximity triggers were added on 2026-12-06 with the shard running (PID
  32256, so the binaries are locked), to the temporary output directory:
  **Build succeeded, 0 errors, 36 warnings** (the same baseline), and the
  builder page's inline script passed a syntax-only `bun build`. A first attempt
  failed with four errors (`new Serial(int)` does not exist in this fork, and a
  local named `type` shadowed `SlayObjective.Type()`); both were fixed before
  that build. **No ambush has been run in a shard**: the spawn, the serial
  match, the re-arm and the reward path are compiled, not seen working.
- The WebUX builder was included in that build (0 errors) and its inline script
  passed a syntax-only Bun parse after the new objective and chain fields were
  added, but **nothing was opened in a browser**. Its list, load, save, delete,
  suggestion and validation paths have not been called against a running shard,
  and the Seer gate has not been observed returning 403.

- **Nested item properties and definition rewards, 2026-12-06.** Built with the
  shard running, to `%LOCALAPPDATA%/Temp/nexusuo-spawn-build`: **0 errors, 36
  warnings** (baseline). A first attempt failed with three `CS0234` errors from
  `Server.Point3D` / `Server.Point2D` / `Server.Map` inside the Prototyping
  namespace; the group guard now rejects value types generically instead of
  naming those three. **Not verified at runtime:** no quest has been completed
  with a definition reward since, and its reward gump has not been opened.
- **One folder per kind, 2026-12-12.** Quests moved to `Encyclopedia/quests/`
  with the rest of the split (the decision is in `prototyping-framework.md`),
  and `QuestDefinitions` now finds a document through
  `DefinitionSpawner.FindFile` instead of joining `Encyclopedia/<id>.json`.
  Built with the shard stopped: **0 errors, 0 warnings**. Running,
  `GET /api/quests/list` returned the **3 quests** and `GET /api/quests/catalog`
  **17** definitions an objective can target.
  - A copy of a quest placed flat in `Encyclopedia/` was read through
    `/api/quests/entry?id=legacy-quest` (**200**) and saved (**200**): the file
    appeared at `Encyclopedia/quests/legacy-quest.json` and the flat copy was
    gone. The probe was deleted through the API (**200**).
  - The first attempt at that save answered **400** with `objective 1:
    definition 'circle-keeper' does not exist.`, which found one path still
    joined by hand in `QuestDefinitions.TryResolveDefinition`. It now uses
    `FindFile`, and the same save answered 200.
  - **Not verified:** `/quest-engine` was not opened in a browser, and no
    `[PrototypeQuest` command was run against the new layout.

- **Restart delay warning, 2026-12-17.** Built with the shard stopped: 0 errors,
  0 warnings. `GapFixTests.QuestMinusOneRestartDelayIsAWarning` checks that
  `QuestDefinitions.Validate` returns the warning and `IsWarning` identifies it.
  `QuestApi.ValidateDocument` filters warning lines out of its blocking error
  list; no live quest save was made after the change.

- **Obtain consumption and movement hook, 2026-12-18.** Built with the shard
  stopped through `shutdown.request`: `dotnet build NexusUO.sln -v q` -> 0
  warnings, 0 errors. A temporary xUnit file ran 3 focused tests, all passed,
  then was deleted: `consume: true` parses on an obtain objective and validates
  cleanly; `consume: true` on a slay objective is rejected with `consume only
  applies to an obtain objective.`; and a `PrototypeQuest` with a consuming
  obtain objective survives a version 2 serialize/deserialize round trip with
  `Consume` true. The builder page's inline script passed a syntax-only `bun
  build`. The shard was restarted on the new build afterwards.
- **Under-consume fix and live checks, 2026-12-18.** `ObtainTypeObjective.CanConsumeAll`
  now sums the required amount per item type across all unconsumed consuming
  objectives before any deletion; `ConsumeItems` returns `false` and deletes
  nothing when the backpack holds fewer than `MaxProgress`. The new permanent
  test `Server.Tests/QuestConsumeTests.cs` passed. `TwoConsumingObtainsOfSameItemRequireTheTotal`
  checks the combined total with fake counts. `TurnInWithShortTotalDeletesNothing`
  runs `QuestHelper.TryDeleteItems` with a real player, backpack and 4 bones and
  checks that nothing is deleted. `TurnInWithFullTotalRemovesAllBones` does the
  same with 5 bones and checks that both objectives are marked consumed and all
  5 bones are removed.   The full `Server.Tests` suite ran with 142 of 143
  passing. The one failure, `ConfigEditorTests.ReadListsEditableAndLockedKeys`,
  expected 5 keys in `Config/Kestrel.cfg` but the file has 6; the assertion was
  corrected to 6, and the full suite rerun passed 143 of 143. Built with the shard
  stopped through `shutdown.request`:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors, and the shard was
  restarted. Live checks on the running shard used temporary quest and creature
  documents, a temporary `PrototypeQuester`, and Buffy Staff:
  - A consuming obtain quest for 2 Bones was accepted, turned in, and rewarded.
    The pack held 2 Bones before the turn-in and none after; the 1 gp reward
    appeared.
  - A visit quest at `5450,1105,Trammel` was accepted, then Buffy Staff walked
    onto the tile. Talking to the quester showed the complete gump with
    `You reached the tile.`
  - An ambush quest at `5450,1106,Trammel` was accepted, then Buffy Staff walked
    into the site. The scenario printed `PASS qa-ambush-walk in 0.5 s` and the
    journal held `The test guardian rises.`; the guardian spawned and was
    removed when the quest was completed.
  All temporary quest and creature files were deleted, the temporary questers,
  guardian, and reward gold were removed, the QA quest history was cleared, and
  Buffy Staff was moved back to `5283,1186`. **Not verified live:** two consuming
  objectives of the same item in one running quest (covered by the real turn-in
  tests), and the new checkbox was not opened in a browser.

## Known gaps

- `restartDelaySeconds: -1` is a permanent lock: the step can be completed once
  and never offered again, even without `doneOnce`. A one-time chain step reads
  better as `doneOnce: true`, which says the same thing without relying on the
  delay field. `circle-of-rot-2-writ.json` used `-1` and was changed to `0` for
  that reason: a mid-chain step cannot be taken a second time. The validator now
  reports `-1` as a non-blocking warning so authors see that consequence while
  still being able to save such a document.
- `escort` and `apprentice` objectives have no document form. `EscortObjective`
  needs a `BaseEscort` to lead and is not a property of a document; apprentice
  objectives are tied to a `MondainQuester`'s teaching.
- `visit` is checked on movement and still polled once a second as a fallback.
  **Closed 2026-12-19:** optional `onFoot` and `night` conditions are checked
  in `IsThere`, exposed in the builder, validated (`onFoot`/`night` only on
  `visit`) and saved. The radius is still capped at 64; raising the cap is the
  remaining part.
- `ambush` springs on movement and still shares the one-second poll. **Closed
  2026-12-19:** `spawnAtPlayer` places guardians at the player's tile, and
  `alone` refuses to spring while another living player is at the site; both
  are validated, saved and in the builder. Still open: no cooldown and no
  de-spawn timer, and all `amount` guardians spawn together. Kill credit
  follows the stock `SlayObjective` rule, so a pet's kill does not count and a
  guardian killed by someone else only re-arms the step.
- A chain has no shared state beyond the label: there is no chain-level reward,
  no branch on failure, and `requires` only understands "completed". A chain
  cannot require that a step be *in progress*, or that a character has not done
  something.
- Rewards support type, amount, display name, hue (0-65535) and item name
  (`itemName`, item rewards only). **Closed 2026-12-19** through
  `DocumentReward.CreateItem`/`DefinitionReward.CreateItem`; the stream is
  version 3. A reward property set (arbitrary item properties) is still not
  supported.
- `PrototypeQuest` still reports `ChainID = QuestChain.None` and
  `NextQuest = null`, so `BaseChain.Chains` and `PlayerMobile.Chains` are not
  used by documents at all. Chains are document links (`requires`/`next`), which
  means the stock chain gump markers and `QuestHelper.InChainProgress` do not
  apply to them.
- The builder edits the document format only. It cannot spawn a quester,
  offer a quest, or watch progress; `[PrototypeQuest give` remains the runtime
  test path. There is no raw-JSON editing mode (the preview is read-only). The
  JSON accepts a numeric cliloc `label` on an objective and slay passes it to
  `SlayDefinitionObjective`; **closed 2026-12-19** - the builder now has a
  **Quest log label (cliloc)** input on `slay` rows. It is still not a
  free-text description. Chain links are plain id inputs rather than pickers,
  and the page does not draw a chain as a sequence.
  `PrototypeApi.Kinds` still does not accept
  `"quest"`, so the Lab's save path cannot write one.
- `PrototypeQuester` offers the first offerable document in `QuestIds`; there is
  no random choice, no level/flag requirement beyond `DoneOnce` and the restart
  delay, and no conversation.
- The quest log renders `PrototypeQuest` through the stock slay branch, which
  shows `name` and counts. There is no authored objective description.
- `PointsSystem.CompleteQuest(Owner, GetType())` records every prototype quest
  under the single `PrototypeQuest` type, so point systems cannot tell two
  documents apart.
- `QuestContentSource` contributes quest documents as `quest:<id>` descriptors, so
  `[ContentRegistry dependants` can answer "which quest targets this creature".
  Chain links resolve through `DefinitionSpawner.FindFile`, and the source
  reports `next` and `requires` as quest references.
- A `PrototypeQuester` spawned by a definition gets its name and body from the
  normal spawner path, but the stock vendor body/outfit may not be what the
  author expects; there is no quester-specific appearance handling.
- `PrototypeQuestState` is keyed by player serial only. Nothing prunes records
  for characters whose accounts are deleted, though they are bounded by the
  number of quests a character ever finished.
- The legacy `QuestSystem` (one `PlayerMobile.Quest`, 0.5 s `TimerRegistry`) is
  not involved and is not planned to be.

## Verification (2026-12-19, quest-gap pass)

- Not yet built or tested when this block was written: the main agent builds
  with the shard stopped and runs `Server.Tests` afterwards. Changes: visit
  `onFoot`/`night`, ambush `spawnAtPlayer`/`alone`, reward `hue`/`itemName`,
  quest stream version 3, builder inputs for those fields and the slay cliloc
  label, new test file `Server.Tests/QuestGapTests.cs`.

## Next steps

1. Extend the builder with the first runtime slice: a "spawn a quester here"
   and "offer this quest to me" action, so authoring and testing stop needing
   two windows.
2. Add ambush tuning still open (cooldown, de-spawn timer), a document form for
   `escort`/`apprentice`, and chain shared state if authors need them.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
