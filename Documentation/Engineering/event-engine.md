# Event engine

## Purpose and the problem it solves

An event used to be the one content type that still needed code: a spawner
change, a timer, a broadcast, a reward, each written as a class and compiled
into `Scripts/`. That is the opposite of the project's goal — someone should be
able to schedule world activity from the browser and never open Visual Studio.

The event engine turns an event into a **timeline document**. A document names
a start, a duration, and a list of steps; each step says "at minute N, do this
kind of thing". The kinds are a vocabulary table, not a class per event, so a
new event is a JSON file and no build.

It runs twelve kinds — `announce`, `spawn`, `spawner`, `clear`, `run`, `stop`,
`wait`, `sequence`, `fail`, `gate`, `collector`, `reward` — which is enough for the shape the page
always described: warn the players, open the spawn group, put the boss in the world,
place the token collector, hand out the prize, close it again. `spawner` creates
a temporary spawn node at a location for the run and deletes it when the run
stops or ends. `fail` ends a live run early as failed. `EventActionKinds._all`
is the list, and the page builds its kind dropdown from
`/api/events/catalog`.

A document can also carry a **collection**: a Treasures-of-Tokuno shaped
season where kills drop a token item and an NPC the run places takes the
tokens for a reward. It is the third piece of a data-driven event — a
timeline, a success condition, and a hunt that pays out while it lasts.

A document can also carry **objectives**: kill the general, get the players to
the gate, or have them finish a quest first. The objectives are the success condition and the clock is the
deadline, so an invasion can be won at minute 20 instead of merely running out
at minute 120. Objectives are the second half of the original mock's
objectives/success shape. Each run also records who took part, and a `reward`
step pays only those players.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Events/EventDefinition.cs` | `EventStep`, `EventDefinition`, the loader/validator/serializer `EventDefinitions` |
| `Scripts/Crucible/Frameworks/Events/EventActionKinds.cs` | The action vocabulary: `EventActionKind`, `EventActionContext`, and the `EventActionKinds` table including the run-owned `spawner` step |
| `Scripts/Crucible/Frameworks/Events/EventObjective.cs` | The objective model: `EventObjective` (slay, visit, quest) and the `EventObjectiveKinds` table |
| `Scripts/Crucible/Frameworks/Events/EventEngine.cs` | Schedule evaluation, step firing, catch-up, run state, participant list, per-player progress, activity log, and hook start |
| `Scripts/Crucible/Frameworks/Events/EventApi.cs` | `/api/events/` routes (`IKestrelApi`) |
| `Server/Crucible/Core/ContentAudit.cs` | Revision tokens, previous-version snapshots and the audit line for every event save |
| `Scripts/Crucible/Frameworks/Events/EventContentSource.cs` | Contributes the document and its references to `ContentRegistry` (`event:` descriptors) |
| `Scripts/Crucible/Frameworks/Events/EventCollection.cs` | The collection block: the drops (`EventCollectionDrop`: item, per-drop chance, turn-in flag), the facet and region list that scope the season, reward price and rewards, plus the drop-matching rule |
| `Scripts/Crucible/Frameworks/Events/EventCollector.cs` | The collector NPC and its turn-in and reward gumps |
| `Scripts/Crucible/Frameworks/Events/EventCollectionState.cs` | Per-character, per-event turn-in counts and drop limits in `Saves/Events/collections.json` |
| `Scripts/Crucible/Frameworks/Events/EventRewardHolds.cs` | Held step rewards for offline participants and online participants whose backpack and bank box are full, in `Saves/Events/reward-holds.json`; sign-in and tick delivery, backpack then bank placement, delivery markers finalized by a successful world save, and 30-day expiry |
| `Scripts/Crucible/Frameworks/Events/EventRewardPayouts.cs` | Which occurrences a repeating event's reward step has paid per character, in `Saves/Events/reward-paid.json`; rows are written only for `rewardRepeatLimit` above 0, and the event's repeat cap counts these rows |
| `Scripts/Crucible/Frameworks/Events/EventAwards.cs` | Donation-event prizes for the biggest donors in `Saves/Events/awards.json`, handed over on the winner's next sign-in, with delivery markers finalized by a successful world save |
| `Server/RewardHoldLock.cs` | In-memory locks on unconfirmed reward item serials, checked by the core item and mobile hooks and released after the next successful world save |
| `Scripts/Crucible/Frameworks/Events/EventCommands.cs` | `[Events list\|status\|start\|stop\|reload` |
| `Server/Crucible/Pages/event-engine.html` | The editor page (`/event-engine`) |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Access gate: page and API sit at `WebSessions.LabMinimumAccess` (Seer) |
| `Encyclopedia/events/<id>.json` | The documents (content data, tracked in git) |
| `Saves/Events/state.json` | Which run is in progress, which steps already fired, objective progress, participants (serial, name, per-player objective progress, turn-ins and points), outcome, the target a `wait` or `sequence` step is paused on (`WaitingFor`), the next target index per `sequence` step (`SequencePositions`), the serials it placed, the spawn node ids its `spawner` steps created, and the sub-event ids its `run` and `sequence` steps started (`Children`) |
| `Saves/Events/reward-holds.json` | Rewards held for participants who could not take them at a reward step (offline, or full backpack and bank box), until handed over or expired after 30 days |
| `Saves/Events/reward-paid.json` | Payouts made by a repeating document's reward step with `rewardRepeatLimit` above 0, keyed by event, step id, serial and occurrence; limit 0 writes no rows |
| `Saves/Events/awards.json` | Paid runs and prizes held for offline winners, until handed over |

## Save protection

Every save and delete goes through `ContentAudit`. `GET /api/events/entry`
returns a `revision` field and an `X-Content-Revision` header (a hash of the
file bytes); the editor sends the token back as `X-Content-Revision`, and a
missing or stale token is refused with `409` and the current token. The
previous file is copied to `Saves/Crucible/history/event/<id>/` before the
write. See `content-audit.md`.

A save is also refused with `409` while the event has a live run; stop the
run first. A direct edit to the JSON file on disk is not guarded.

`POST /api/events/save` returns HTTP 200 with `ok: false`, `error` and `issues`
when validation fails. The page's `api()` helper treats `ok: false` as a
failure even when the HTTP status is 200. The save handler then lists `issues`
in `evIssues` and shows `error` in `evNote` instead of a Saved message. A parse
failure returns `error` without `issues`, so the handler shows `error` as one
issue line. A conflict or a running event uses HTTP 409 and takes the same
failure branch.

## How it works

### Loading

`EventDefinitions.Directory` is `Core.BaseDirectory/Encyclopedia/events`.
`All()` reads every `*.json` there and `Load(id)` caches by
`File.GetLastWriteTimeUtc`, the same cache-by-write-time rule the quest store
uses, so a hand edit or a web save is picked up without a restart.

A document is tagged `"kind": "event"` and anything else in the folder is
ignored (and logged as rejected). The tag is belt and braces: after the kind
split, `DefinitionSpawner.DocumentDirectories()` names `creatures/`, `items/`
and `quests/` plus `Encyclopedia/` itself and leaves `events/` out, so the
definition readers never see an event document.

### The document

```json
{
  "kind": "event",
  "id": "orc-invasion",
  "name": "Orc Invasion",
  "description": "The orcs push on Britain for two hours.",
  "startUtc": "2026-12-12T20:00:00Z",
  "durationMinutes": 120,
  "repeatMinutes": 0,
  "enabled": true,
  "complete": "The orcs break and scatter.",
  "objectives": [
    { "kind": "slay", "definition": "orcishnecromancer", "amount": 1 },
    { "kind": "visit", "location": "1400,1700,Trammel", "radius": 6 }
  ],
  "steps": [
    { "id": "march",   "atMinutes": 0,   "kind": "announce", "text": "The orcs are marching on Britain!" },
    { "id": "camp",    "atMinutes": 0,   "kind": "spawn",    "node": "orc-camp" },
    { "id": "gate",    "atMinutes": 0,   "kind": "gate",     "item": "orcishnecromancer", "where": "1400,1700,Trammel" },
    { "id": "retreat", "atMinutes": 90,  "kind": "announce", "text": "The orcs are falling back." },
    { "id": "cleanup", "atMinutes": 120, "kind": "clear",    "node": "orc-camp", "missed": "run" },
    { "id": "reward",  "atMinutes": 120, "kind": "reward",   "item": "ringofthecircle", "amount": 1 }
  ]
}
```

- `startUtc` absent means **manual only**: the document never runs by itself,
  and `[Events start` or the page's Start now button begins it.
- `repeatMinutes` > 0 re-runs the timeline every
  `durationMinutes + repeatMinutes`, which turns a document into a daily or
  weekly fixture without a second concept. `rewardRepeatLimit` (default 1,
  omitted from canonical JSON) sets how many occurrences may pay one
  participant for the same `reward` step: `1` pays once per player across
  repeats, `0` pays on every repeat (farming allowed) and writes no payout
  rows, and a higher number is a manual cap (1-10000). For a limit above 0,
  `EventRewardPayouts` counts the paid occurrences for that event, step id and
  character. Validation adds a `note:` when a repeating document has a reward
  step.
- `id` is the step's stable identity in the run's fired set, 1-64 characters of
  `a-z`, `0-9`, `-` or `_`, starting with a letter or digit. The editor
  generates it and the validator checks it is present and unique. A legacy
  document without step ids gets deterministic `step-1`, `step-2` fallbacks in
  memory; saving it writes them to disk. Changing or removing an id makes that
  step look new to a live run.
- `missed` is `skip` (default, omitted from canonical JSON) or `run`: what to do
  when the step is found more than five minutes late. See "Firing steps and
  catch-up".
- `atMinutes` is relative to the start of the run, not to the previous step.
- `item` names an Encyclopedia definition, `amount` is how many each player
  receives (1–100, written only when it is not 1), and `where` is a location
  as `"x,y"` or `"x,y,map"` with Felucca as the default facet. A `run` step
  carries `event`, the id of another event document to start now; it must
  exist and cannot name the same document. The started id is kept on the run
  in `Children`, so every ending of the parent stops the child. A step carries
  all these fields whatever its kind; the kind decides which of them it needs and the
  validator says so. A `reward` step can also carry `objective`
  (1-based objective number, default 0 = all participants) and `minProgress`
  (minimum personal progress on that objective, default 1, 1–100). Both are
  written only when they differ from the default.
- `objectives` is optional and absent means "the clock decides". `complete`
  is a line broadcast when the last objective is met; empty means only the
  console and the activity log record it.
- An objective uses the quest document's field names: `kind` is `slay`,
  `visit` or `quest`; a slay names a creature `definition` (or a compiled
  `type`) and an `amount`; a visit names a `region` or a `location` with a
  `radius` and must use `amount` 1, because one arrival completes it; a quest
  names a quest document `quest` and an `amount` of players. `name` is an
  optional display override.

`EventDefinitions.Serialize` writes the canonical shape with
`Utf8JsonWriter { Indented = true }`, so the editor, a hand edit and a re-save
all produce the same bytes.

### The schedule

There is no chain of timers per event. One `TickTimer` runs once a second and
derives the current occurrence from wall-clock time:

```
occurrence = startUtc                       (repeatMinutes == 0)
occurrence = startUtc + k*(duration+repeat) (repeatMinutes > 0)
active     = now < occurrence + duration
```

That is what makes a restart safe: nothing depends on a timer having survived a
crash or a `shutdown nosave`. `EventEngine.Initialize` (`[CallPriority(1500)]`)
loads the state file and the same expression picks up the run in progress.

### Firing steps and catch-up

`Evaluate` walks the step list each tick and fires any step whose `atMinutes`
has passed and whose id is not in the run's fired set. Fired step ids are
written to `Saves/Events/state.json` immediately, so a restart inside a run
does not re-announce what already happened, and inserting or reordering steps
in a hand edit does not shift which steps already fired.

State files written before step ids held integer indexes. `LoadState` maps
those indexes to the current document's step ids and the next save writes the
`FiredSteps` string list; the old `Fired` index list is only read. A legacy
document without ids is parsed with `step-1`, `step-2` fallbacks, so its old
state still maps by position until the document is saved with ids.

A step that is found more than `GraceMinutes` (5) late is **missed**. Its
`missed` field decides what happens: `skip` (the default) marks it fired
without executing it, and `run` catches it up now. This rule runs on every
evaluation, not only the first pass of a new occurrence, so a restart in the
middle of a run does not replay old messages either. A shard that was down for
forty minutes of a two-hour invasion recovers the run without replaying forty
minutes of messages; a step that came due in the last five minutes still runs.
A cleanup or payout that must happen after downtime can be marked
`"missed": "run"`. The five-minute grace is global, not per-step; the per-step
choice is only skip or run. A skipped step is logged as `skipped missed step`
and the state is saved at once. When objectives win the run, the finale still
runs every unfired step regardless of its missed rule.

A run whose `now` is past `occurrence + duration` is marked finished. For a
manual run that happens inside `Evaluate`; for a scheduled event `Tick` never
reaches `Evaluate` once the window has closed, so `CloseEndedRun` marks the run
the clock left behind. Marking a run finished is also the moment its gate
placements are removed, and it happens exactly once — a repeat sits in its gap
without logging an ending every second. Disabling a document closes the run it
left behind for the same reason.

The finished marker is pruned after 24 hours, and so is its state entry.
Entries for deleted documents are pruned on the same pass, and anything an
unfinished run of a deleted document had placed is removed as it goes.

### Objectives and winning a run

An objective is a success condition, not a step. Three kinds, because they are
the three the shard can answer with what it already knows:

| Kind | Needs | Met when |
| --- | --- | --- |
| `slay` | creature `definition` (or `type`), `amount` | a player kills that many of them |
| `visit` | `region` or `location` + `radius` (amount 1) | one online player is there |
| `quest` | quest document `quest`, `amount` | that many online players have finished it |

`EventObjectiveKinds.All` is the vocabulary the validator, the runtime and
`/api/events/catalog` all read, the same shape as the step table.

Kills are pushed: `EventEngine.Initialize` subscribes `EventSink.MobileDeath`
and counts a death only when the dead mobile is a `BaseCreature`, the killer
is a player, a controlled pet, or a summon whose control or summon master
leads to a player (`PlayerBehind` follows the control and summon master chain),
and the run is inside its window. `MobileDeath` fires after `Mobile.OnDeath` deletes a non-player mobile,
so the handler accepts the deleted creature. `PrototypeAttachment.Find` reads
the attachment from the mobile table, and collection drops read the corpse's
map and region because the deleted creature has neither. A `slay` by
**definition** compares the `PrototypeAttachment` the spawner stamps on
definition-backed creatures, so "kill the Orcish Necromancer" cannot be
satisfied by any other creature on the same base type; a `slay` by **type**
uses `IsInstanceOfType`, so it counts subclasses. Tamed and summoned copies
never count, the same rule the quest objectives use.

Arrivals are polled once a second, and only for a document that has visit
objectives and a run that is inside its window. Movement is not pushed because
no global event carries a player's step cheaply enough for every event, and a
run lasts minutes, so one check a second against the online players is the
smaller cost. A visit needs the player on the objective's map as well as inside
the radius. A visit always needs amount 1; the validator refuses a larger value
because the first online arrival completes the objective.

A quest objective is polled on the same second and reads
`PrototypeQuestState.IsCompleted`, not the player's quest log: a finished quest
leaves the log, and the completion record `MarkFinished` writes outlives it.
That means the count is everybody online who has finished the document,
whenever they did it — which is what lets an event follow a quest line ("three
players who have finished the trail of the necromancer hold the gate"). It also
means a repeatable quest keeps counting for a character who finished it long
ago; an event that must be earned inside its own window needs a quest that
`doneOnce` or a chain step written for the occasion.

Progress has two layers, both persisted with the run in
`Saves/Events/state.json` alongside the fired set. `EventRuntime.Progress` is
one run-level counter per objective, in document order, and still decides when
the run is won. Each `EventParticipant` also carries a `Progress` list with one
personal counter per objective: a matching slay kill raises the killer's
counter, a visit sets the arriving player's counter to 1, and a quest objective
sets the counter to 1 for each online player who has finished the quest. A
collection turn-in adds to that player's `TurnIns` and `TurnInPoints` instead
of an objective counter. A restart inside a run keeps both layers.

When the last counter reaches its amount, the run is **won**:

1. "objectives complete" is logged, and `complete` is broadcast if it is set;
2. every step that has not fired runs **now, in order** — the finale;
3. the run finishes with outcome `won`, which removes its gate placements.

Running the rest of the timeline rather than cutting it off is what lets an
author put the payout and the cleanup at minute 120 and still see them when
the event is won at minute 20. A won run is therefore never left with steps
that never fired.

A run that never meets its objectives ends on its duration as before, with
outcome `expired`. A `fail` step ends a live run early with outcome `failed`,
separate from `expired`, so a run ended by a failure condition reads
differently from one that merely ran out of time. `[Events stop` records
`stopped`, disabling a document records `disabled`, and a scheduled start
refused by validation records `invalid`. The outcome is written with the run,
shown in `[Events status`, in the page's status block and after the list
entry, and cleared when the next occurrence begins.

### Participation and rewards

Each run keeps `EventRuntime.Participants`, a list of `EventParticipant`
(serial, name, one `Progress` counter per objective, `TurnIns` and
`TurnInPoints`) in the order players first took part. A player is added when
they:

- kill a creature that matches a `slay` objective; the killer's counter for
  that objective rises by one;
- kill an unowned creature inside a collection's scope (not a `donationOnly`
  run), whether or not an item drops;
- stand in a `visit` objective's place when it is checked; that player's
  counter for the objective becomes 1;
- are online and have finished the document a `quest` objective names; that
  player's counter for the objective becomes 1;
- hand an item or pet to the run's collector; `EventCollector` calls
  `EventEngine.RecordTurnIn` after the turn-in is accepted, which adds one
  turn-in and the item's points to that player's run counters.

The list is deduplicated by serial, persisted in `Saves/Events/state.json`
(`Participants`), and reset when the next occurrence begins. Old state without
the per-player fields loads with zeroed progress and turn-ins; `EnsureProgress`
pads each participant's list to the document's objective count. The file is
rewritten with the new fields on the next state save, not on load. `[Events
status`, the page's status block and `/api/events/` responses include the
participants' names and per-player progress and turn-ins.

`reward` pays only players on that list, and only those whose own progress
meets the step's filter when it has one. `objective` (1-based) selects one
objective; `minProgress` (default 1) is the minimum personal progress on it.
With no `objective` (0), every participant is eligible, as before. A step with
an objective and no eligible participant logs `no participants reached
progress N on objective M, so no '<item>' was paid`; a paid step's log line
names the objective and threshold. `EventDefinitions.Validate` rejects an
objective outside `1..Objectives.Count`, a `minProgress` outside 1–100,
`minProgress` without an objective, and either field on a non-reward step.
Each serial is looked up with `World.FindMobile`. A reward step first writes a
pending hold for every eligible participant in `Saves/Events/reward-holds.json`
(`EventRewardHolds.Hold`), saves the run state with the step fired
(`EventEngine.SaveState`), and only then hands items to online participants
through `EventRewardHolds.Deliver(player, false)`. If the state file cannot be
written, nobody is paid at once; the holds stay pending. This order means a
crash before the state save re-runs the step against the existing holds without
adding a second row, and a crash after the save delivers the existing hold once
on the next tick or sign-in instead of paying online participants twice.
Delivery is two-phase. `Deliver` places each item as its own item (not merged
into an existing stack), records its serial in the hold's `Placed` list, and
saves the ledger with the remaining `Amount`. A failed ledger save reports
failure, deletes every item placed in that attempt, restores the previous hold
state, and emits no delivered message or log line. On success the marker stays
in the ledger. `EventEngine` subscribes to `EventSink.WorldSave` and calls
`EventRewardHolds.FinalizeSavedWorld` only when `World.LastSaveSucceeded` is
true. Finalizing clears the marker and removes a hold whose amount is zero; if
the finalizing save fails, the marker is restored to retry on the next world
save. A crash after the delivery save but before a successful world save leaves
the marker behind. On startup `Load` deletes any matching item that is present
in the loaded world (the world-save-without-finalize case), adds the unconfirmed
amount back to the hold, clears the marker, and saves; when the world did not
save, no matching item exists and the full amount is restored the same way. The
reward is then delivered once instead of being lost, and a later world save
cannot duplicate it because the unconfirmed item was removed or was never in
the saved world. While its marker is unconfirmed the placed item is locked in memory by
`RewardHoldLock`: the player cannot lift, drop, store, trade, equip, merge, use
or consume it, and a container skips a locked stack and refuses to drop onto a
locked item. `Mobile.Use` refuses the double-click with
`Your event reward is not confirmed yet. Wait for the next world save.` The lock
is released by `FinalizeSavedWorld` after a successful world save, and by the
failed-ledger and startup rollback paths as they delete the item. Earlier real
shard tests on 2026-12-17 (move, merge and potion use) showed that a crash
before the save restored the saved world and redelivered the reward once, with
no duplicate and the interaction undone; those interactions are now refused
while the item is locked.
Holds are keyed by event, occurrence, step id, serial and item. The occurrence
key is compared and stored to whole seconds, because
`Saves/Events/state.json` stores the occurrence start without fractional
seconds. Holds written before step ids have an empty `StepId` and fall back to
comparing `StepIndex`. `Hold` returns false when an existing hold already
matches by `StepId` or by the legacy `StepIndex`; a refused duplicate adds no
row and does not add to the reward step's `held for next sign-in` line.
`IsHeld` reports whether a hold still waits after delivery. An online
participant receives the item in the backpack, then the bank box, one copy at
a time for a non-stackable item; any part that fits in neither place stays
held. Offline participants keep their hold. The event tick calls
`EventRewardHolds.DeliverPending` while any hold exists, but only for holds
already tried (`ToldUtc` set at sign-in, or when an online participant could
not take the reward). `PlayerMobile.OnLogin` calls
`EventRewardHolds.Deliver(this)` once the login packets are queued, so the
sign-in message reaches the client; delivery at a reward step or an online
retry uses `Deliver(player)` or `Deliver(player, false)`, and the activity line
adds `on sign-in` only for sign-in delivery. If both containers are full the
reward stays held, the player is told once, and the tick delivers it as soon
as there is room. `EventRewardHolds.Remove` drops a deleted event's holds. A
run with no participants pays nobody and logs `no participants took part`.

A repeating document pays each participant according to its
`rewardRepeatLimit`. `EventActionContext.Repeat` is set when
`repeatMinutes > 0`, and `RewardRepeatLimit` carries the event's value.
`ExecuteReward` asks `EventRewardPayouts.PaidBefore` for each eligible
participant before it pays. With the default limit 1, a later occurrence
skips a participant already paid for that step id; limit 0 skips nobody and
never reads or writes the ledger, so an every-repeat farming event cannot grow
`reward-paid.json`; a higher limit allows that many paid occurrences before
skipping. Eligible characters are recorded with
`EventRewardPayouts.MarkPaid` after their holds are written and before the run
state is saved, only when `Repeat` is set and the limit is above 0; a row
carries event id, step id, serial and the occurrence start. A re-run of the
same occurrence after a crash still proceeds, because the existing row and
hold are deduplicated. The ledger lives in `Saves/Events/reward-paid.json`;
deleting the event removes its rows. Changing or removing a reward step id
makes it a new step for this rule, so the payout cap starts again for that
step.

A held reward expires after 30 days (`EventRewardHolds.HoldDays`). `ExpireOld`
runs at startup after `Load` and on each tick through `DeliverPending`. It
skips a row with unconfirmed placed items, removes a row whose `HeldUtc` is
older than the cutoff, writes an activity line, and saves the file.

### The action vocabulary

`EventActionKinds.All` is the single source of truth used by three consumers:
`EventDefinitions.Validate` (what a step must supply), `EventActionKinds.Find`
(the runtime), and `/api/events/catalog` (the editor's kind dropdown). Adding a
kind is one entry in that table — there is no second switch to keep in step,
which is exactly the drift the quest and behaviour vocabularies suffer from.

| Kind | Needs | Runs |
| --- | --- | --- |
| `announce` | text | `World.Broadcast(0x35, true, text)` |
| `spawn` | spawn node id | `JsonSpawnerEngine.RespawnNode(node)` — despawn, reset tier progression, refill; an invasion node hands its creatures their route as they spawn (see `invasion-spawners.md`) |
| `spawner` | definition id, amount, location; optional radius and respawn seconds | `JsonSpawnerEngine.CreateNode` for node `evt-<event id>-<step id>` at the point, one entry of the definition with min = max = amount, then `RespawnNode` and `ForceSaveDatabase`; the node id is added to the run's `Spawners` list and deleted at stop or run end. `radius` is 1-30 (default 12) and `minRespawnSeconds`/`maxRespawnSeconds` must be set together, 5-3600 and max >= min (both absent keeps 30-60 seconds) |
| `clear` | spawn node id | `JsonSpawnerEngine.DespawnNode(node)` |
| `run` | another event id | `EventEngine.TryStartFromEvent` starts that document; it runs on its own timeline, and every ending of this run (stop, disable, restart, delete, fail, expiry or win) stops the child |
| `stop` | another event id | `EventEngine.TryStop` stops that document now with its usual stop cleanup; a target that is not running is skipped with a log line, and this run's `Children` entry for the target is dropped if present |
| `wait` | another event id | pauses the timeline at this step while the target is running; `EventEngine.Evaluate` returns before firing later steps, stores `WaitingFor`, and logs `waiting for event '<id>'` once; when the target is no longer running the wait step fires and later steps resume. A wait step with no running target finishes at once, and a wait step is skipped in a won finale. A run paused on a wait still ends as `expired` when `durationMinutes` is reached: `Evaluate` checks the elapsed time before returning on the pause, so a manual run cannot stay live past its window waiting on an event that never stops |
| `sequence` | an ordered list of event ids (`events`) | starts the first target with `EventEngine.TryStartFromEvent`, tracks it in `Children`, and keeps the step open while it runs; the next tick waits on it through `SequenceWaitTarget` (the same pause and expiry rule as `wait`), then `ExecuteSequence` starts the next target. The next index per step id is stored in the run's `SequencePositions` and in `state.json`, so a restart continues with the next target instead of starting the first again. The last target starting fires the step. In a won finale, remaining targets are started in order and the run then ends normally, stopping them. The validator refuses an empty list, a self-reference, a missing event, and cycles through a sequence |
| `fail` | optional text | broadcasts the text when set, then ends the run as `failed`; later steps do not run, and gates, event spawners and recorded sub-events are removed. A won run skips fail steps in its finale |
| `gate` | definition id, location | `DefinitionSpawner.TryCreateDefinitionEntity` then `MoveToWorld`; the serial is tracked on the run |
| `reward` | item definition id, amount; optional `objective`, `minProgress` | backpack then bank placement per eligible online participant; offline eligible participants, and any part that fits in neither, get a held reward delivered when there is room or on sign-in |
| `collector` | location | builds `EventCollector` for this document, moves it to the point and tracks its serial |

`run` starts the named document through the same validation gate as a
manual start, with the activity line `started by event '<id>'`. A target that is
already running is skipped instead of restarted; this also stops a reference
cycle when it reaches a live run. The parent and child then run on their own
timelines: the child's steps, placements and participants belong to its own run.
The parent records each child it started in `Children` (saved in
`Saves/Events/state.json`), and `StopChildren` stops every recorded child that
is still running. Every ending of the parent calls it: stop, disable, restart,
delete, fail, expiry and win. Each child's `TryStop` removes that child's own
placements, spawners and activated nodes, so no child outlives its parent.
A child that was already
running before the step is skipped and not recorded, so the parent never stops
an unrelated run. Validation refuses a missing target, a self-reference and any
indirect cycle among event references; the error names the step and the loop
(`error: step 1 (run) makes an event cycle: a -> b -> a.`). The content registry
records the edge, and `graph.cycle` remains the backstop for hand-edited files
or other content kinds.

`wait` holds the rest of the timeline until the named event stops running.
`EventEngine.Evaluate` checks a due `wait` step before the missed-step rule: if
the target is running, it records `WaitingFor` in the run state and returns, so
later steps do not fire. When the target stops, the wait step itself fires even
if it is now more than five minutes late; later steps keep the normal wall-clock
minute and five-minute missed rule. A `run` step followed by a `wait` step can
order two or more child events. A wait step in a won finale is skipped because
the finale runs at once and the run ends. `WaitingFor` is shown in status as
`waiting for: <id>` and is persisted in `Saves/Events/state.json`, so a restart
keeps the wait.

`stop` is the other half of composition: it calls `TryStop` on the named
document, so the target's cleanup is the same as an operator pressing Stop. A
target that is not running logs `event '<id>' not stopped: it is not running.`
and does nothing. Validation refuses a missing target, a self-reference and an
indirect cycle through event references. If the target was this run's child,
`ExecuteStop` removes it from `Children`, so a
later end of the parent does not try to stop it again. Unlike a fail step, a stop
step in a won finale runs normally.

`fail` is the failure condition on the timeline. When its minute arrives on a
live run, `ExecuteFail` sets the context's `FailureRequested` flag (and
broadcasts `Text` when it is not empty), and `FireStep` sees the flag and calls
`Finish` with outcome `failed`. `Finish` sets `Finished` before clean-up, so
`Evaluate` returns at once and the later steps in the same tick do not fire.
The finale in `Complete` skips fail steps with the line `skipped fail step ...
on a won run`, because a run that met its objectives cannot be failed by a
later deadline.

`RespawnNode` returns the number it **removed** before refilling, not the number
placed, so the log line reports a rebuild rather than a population count it does
not have. A node marked `invasion` also gives each creature it spawns a route,
so a `spawn` step is how an invasion event sets a marching force in motion; the
`clear` step and `[Events stop` remove it through the same ownership table.
The route lives in the node, the timing in the event.

`gate` and `reward` build through `DefinitionSpawner`, the factory the
Prototyping Lab and the spawn engine already use, so what an event places or
hands out is the authored definition — base class, overrides, capabilities and
loot — rather than a compiled type.

`reward` walks the run's participants only. A participant counts as online
when the mobile is a player, is not deleted, has a `NetState` (so it is
connected) and has a backpack; anyone else gets a held reward instead. An online
participant's item goes into the backpack, then the bank box, and any part that
fits in neither is held like an offline reward. A stackable item goes in as one
stack; an item that cannot stack goes in as `amount` copies, because setting
`Amount` above 1 on a non-stackable item would describe a pile the item does not
have. Held rewards use the same rule when handed over, with the bank box as the
fallback before holding again. Each placed item is added with `DropItem` as its
own item, not merged into an existing stack, so the serial recorded in the
delivery marker stays valid for rollback and startup cleanup.

### Collections (a Treasures-of-Tokuno shape)

A collection turns a run into a treasure season: kills drop one or more item
definitions, and an NPC the run places takes the ones marked for turn-in in
exchange for a reward. It is a document
block rather than an objective, because it is not something the run is *won* by —
a season has winners, but no single moment that ends it.

```json
"collection": {
  "items": [
    { "item": "tot-minor-treasure", "chance": 0.05, "turnIn": true },
    { "item": "tot-lecurocian-mempo", "chance": 0.01, "turnIn": false }
  ],
  "map": "Tokuno",
  "required": 10,
  "rewards": ["tot-major-blade", "tot-major-robe"]
}
```

- `items` is 1-10 drops, each `{ item, chance, turnIn }`. `item` is an item
  definition matched by the `PrototypeAttachment` definition id the spawner
  stamps, so a lookalike item is not accepted.
- `turnIn` (default `true`) splits currency from loot. A turn-in drop is what
  the collector takes toward `required`. A drop with `turnIn: false` still
  falls and is the player's to keep, wear or sell, which is how a season can
  carry pieces like Lecurocian's Mempo of Fortune that are wanted in their own
  right. A season with no turn-in drop is allowed, and the validator notes
  that the collector has nothing to take.
- `chance` is per kill per drop, 0.001-1, default `0.05`, and each drop rolls
  on its own, so a kill can rarely produce two. The stock `TreasuresOfTokuno`
  service scales its chance with luck and the creature's fame; a document says
  a flat number so an author can predict the cost of a season. The stock
  service is untouched and still available.
- `dropCooldownSeconds` (default 30, 0-86400) is the minimum time after a kill
  that dropped at least one item before the same character can get another
  kill drop. `dailyDropCap` (default 200, 0-100000) is the most drop items one
  character can get from kills per UTC day. Zero turns either limit off. Both
  are stored per event and character in `collections.json` (`DropsToday`,
  `DropDay`, `LastDropUtc`) and survive a restart. `RollCollectionDrop` asks
  `EventCollectionState.DropAllowance` before it rolls; each item placed,
  including `turnIn: false` loot, uses one allowance, and a kill that drops
  anything starts the cooldown with `RecordDrop`. `donationOnly` never rolls
  kill drops, so the limits do not apply to it. The fields are written only
  when they differ from the defaults; older documents load with the defaults.
  In the editor the **Drop limits** selector offers `On` (writes 30 and 200),
  `Off` (writes 0 and 0) and `Manual values` (keeps the two number boxes
  editable); a document with any other pair opens as `Manual values`.
- `map` is optional and names a facet: every kill on that facet counts. That is
  the Treasures-of-Tokuno shape - the facet has seven regions and the whole of it
  is valid, so naming one region there would be wrong. `regions` is an optional
  list of region names (up to `MaxRegions`, 24) and narrows the season to those
  places; with `map` set too, only those regions on that facet count. Neither
  set means anywhere. A document written before the list that carries a single
  `"region"` still loads and becomes a one-entry list.
- The scope is one decision, `EventCollection.Covers(mobile)`: the facet check is
  `Map.Name`, the region check is `Region.IsPartOf(name)` - the parent-chain walk
  the visit objective uses - and an empty list leaves only the facet (or nothing).
  The editor's picker offers the names `Region.Regions` reports through
  `/api/spawn/regions`, which is the same set the validator checks, so a name the
  editor offers is a name that can match at runtime. `Documentation/Engineering/spawn-regions.md`
  owns that endpoint and the map drawing; the editor's picker is its second
  consumer, after the spawn manager. The picker drops the `Teleport Region N`
  names `Scripts/Regions/TeleportRegion.cs` creates, in `loadFacetRegions` after
  the response is cached: those mark where a teleporter lands rather than a place
  a season is set in, and there are enough of them to bury the real list. The
  filter is in the page, not the endpoint, so the spawn manager still reports
  every region its nodes fall in and no node becomes unregioned by it.
- `allowCrafted` (default true) decides whether a player-crafted item can
  satisfy a token. It only bites on class-name tokens, because a definition
  token has no crafted form - matching is by the spawner's definition id - and
  it reads `IQuality.PlayerConstructed`, the flag `RunicReforging` and `Imbuing`
  already gate on. It is written to the document only when false, so a season
  that allows crafting keeps the older shape. A class that does not implement
  `IQuality` reports no flag, so a crafted item of such a class is still
  accepted; the check narrows the hole rather than closing it for every type.
- `required` is how many turn-in drops buy one reward (1-100, default 10), and
  `rewards` is 1-10 items the collector offers.
- `items` (the drops) and `rewards` are both item references, and both accept
  an item definition id (`tot-major-robe`) or a compiled item class name
  (`Robe`) - the same two shapes a quest `item` reward accepts, so a season is
  not narrower than a quest. Matching differs by kind: a definition is matched
  by the definition id the spawner stamps on the item, which is what stops a
  lookalike satisfying a token, while a class name is matched by exact type
  equality (`EventCollection.Matches`), which keeps the same strictness - a
  lookalike subclass does not satisfy it. A class name is fungible in a way a
  definition is not: a plain instance of that exact type counts, and preserving
  the classic class-item drop is why the shape is offered at all.

  That is a choice, not a limitation of the engine: `IQuality.PlayerConstructed`
  records a crafted item, and `RunicReforging` and `Imbuing` already gate on it.
  It is exposed as the collection's `allowCrafted` flag, ticked by default so a
  class-name token keeps meaning "any item of this type". Untick it and
  `EventCollection.IsTurnIn` refuses a player-crafted item. The check sits on
  `IsTurnIn` rather than on `Matches`: the name still matches, and it is the
  collector that declines to take it.
  `EventCollection.IsValidItem` checks
  a name without building anything (an editor check must not construct an item
  to find out whether the spelling is right), and
  `EventCollection.TryCreateItem` builds the definition first and falls back to
  the class - the order `TryCreateDefinitionEntity` already reports.
  `EventContentSource` records a drop or reward edge only when the name is a
  definition, because a class name is not a content reference.
- A `collector` step (`{ "atMinutes": 0, "kind": "collector", "where": "x,y,Tokuno" }`)
  places the NPC. It is tracked like a gate, so a stop, the end of the run or
  a restart-and-stop removes it. `where` carries no height, so
  `ExecuteCollector` snaps the NPC to `map.GetAverageZ` before placing it;
  without that a collector inside a building stands in the floor at z = 0.
  Without the step the validator only notes that the turn-in drops have
  nowhere to go; without a `collection` block the step is an error.

#### Points, prizes and donation events

A collection used to price everything the same way: one turned-in item was one
token, and every reward cost `required`. That is enough for a Treasures season,
where the currency is one kind of token, and wrong for a donation drive, where a
pile of gold and a rare treasure cannot be worth the same. Two fields fix it
without a new system:

- `points` on an item is what one unit of it is worth when handed in
(1-1,000,000, default 1). `EventCollection.PointsFor(item)` returns the
best-paying matching row, so a class row and a definition row may name the same
item without the cheaper one deciding the price. The turn-in reads it **before**
deleting the item, because a definition token is recognised by its attachment.
- A stack is one turn-in but pays for every unit in it: 5,000 gold at 1 point is
5,000 points, and the whole pile goes because the turn-in deletes the item.
`PointsFor` multiplies the row's price by `item.Amount` when `item.Stackable`.
A non-stackable item counts as one unit whatever its `Amount` says, because
`Amount` above 1 on such an item describes a pile the item does not have.
- `prizes` replaces the flat `rewards` list: `[{ "item": "tot-major-robe",
"points": 500 }]`. `EventCollection.RewardOptions` yields the priced prizes, or
-for a document that predates the field - the old `rewards` list at `required`
each. `CheapestPrize` is the floor at which the collector offers its spend tile,
and the cheapest price any prize can be bought for.
- `pets` is the other thing a donation event takes: `[{ "type": "Horse",
"points": 100 }]`, up to ten rows, each naming a creature class or a creature
definition id. `EventCollection.PointsForPet` returns the best-paying matching
row; `MatchesPet` compares the definition attachment first and then the exact
type, the strictness the item rows use, so a lookalike subclass is not taken
for the row. A summon pays nothing (`PointsForPet` returns 0 for
`Summoned`), because a summon costs the player nothing to give.

A donation event is the same block with one more flag:

```json
"collection": {
  "donationOnly": true,
  "items": [
    { "item": "Gold", "points": 1 },
    { "item": "tot-minor-treasure", "points": 25 }
  ],
  "prizes": [
    { "item": "tot-major-robe", "points": 500 },
    { "item": "tot-major-blade", "points": 2000 }
  ],
  "pets": [
    { "type": "Horse", "points": 100 }
  ]
}
```

- `donationOnly` (default `false`) skips `RollCollectionDrop` on a kill. The
collector still reads the same `items` list, so a donation event reuses the
matching, the crafted rule, the counters and the gump. The `chance` field stops
mattering, and the editor note that a season needs a drop still applies; a
donation event sets `chance` to `0.001`, the minimum the validator accepts.
- `points` is written only when it is not 1, and `prizes` only when at least one
is configured; a document that uses neither is written back exactly as before.
A `prizes` element may also be a bare string, which costs `required`, so the
three shapes load side by side.
- The collector now speaks in points: "That is worth 25 points. You have 340."
It never spends anything, and never opens a gump, on its own. The turn-in list
carries the balance in its title (`Turn in: Gold - you have 340`), and
`CollectionTurnInGump.FindRedeemable` appends a `Spend 340 points`
(`CollectionSpendButton`) tile once the balance reaches `CheapestPrize`. A player
who crosses that price keeps the points and the turn-in list, which is the point
of a donation drive: saving for a better prize must not be interrupted. The
prize list (`CollectionRewardGump`) shows the balance in its title and each
button carries only its price (`Robe (10 pts)`); the player compares the two. It
refuses a prize the player cannot afford, charges that prize's price rather than
`required`, and
after a purchase says what is left and reopens the list only while another prize
is affordable.
- A pet is handed over alive, so it takes two clicks. When the event has pet
rows, `CollectionTurnInGump.FindRedeemable` appends a "Hand me a pet" tile to
the turn-in gump, with the number of the player's own pets that qualify.
`FindPets` walks `PlayerMobile.AllFollowers` and keeps a `BaseCreature` that is
not deleted, not `Summoned`, is controlled by the player, pays more than zero,
and is not the pet the player is riding. The tile opens `CollectionPetGump`, one
tile per pet with its points; choosing one opens `ConfirmCallbackGump`, and the
confirmation deletes the pet, adds the points and returns to the turn-in list
with the new total in its title, so the player decides when to spend. A pet's name is player-set text and both
surfaces add it as HTML (the tile label through `TextDefinition.AddHtmlText`,
the confirmation through `ConfirmCallbackGump`'s body), so `SafeName` drops
angle brackets. The turn-in header follows the event's shape: an event with only
pet rows says "Hand me a pet", not "Turn in: treasure".
- `CanGive` is the single gate both replies go through, and it names the reason
rather than one generic refusal: the pet is gone, it is not the player's, the
player is riding it, it is more than ten tiles from the collector, or it is a
kind the event does not take. A rider is refused, not dismounted: deleting the
mount would leave the rider in the air, and the dismount itself can fail on
bad ground. Because `FindPets` leaves the mount out, a rider can reach the pet
tile with an empty list; that click names the mounting rather than saying the
player has no pet. The check runs again on the confirmation, so a pet released,
stabled, killed, mounted or transferred while the prompt was open cannot be
taken by a gump built before the change.
- `pets` is written only when at least one row is configured, and the panel
writes it only in the donation shape, so a kill-drop document keeps the shape
it had. A pet row may be a bare string, which pays one point.
- The panel keeps the two shapes apart, because the Treasures shape has no
prices at all. With **Donation only** clear the number is **Items per reward**
(the `required` count) and the field is **Rewards**, bare names. A drop row has
no points box and `points` is not written, so every counted item is worth 1 and
`required` of them buy one reward - the flat 10:1 ratio an older season used.
With the tick set, the same panel shows **Default prize price (points)**, a
points box per drop and **Prizes** holding `item:points`; a bare name takes the
default. The page writes `rewards` in one case and `prizes` with
`donationOnly: true` in the other, never both, so the document shape is the
style. Switching the tick on an existing document drops the other shape's
numbers: a priced prize list flattens to names in the kill-drop shape, and a
classic list is priced at `required` in a donation event. That is deliberate -
a price the server would ignore is not asked for and not written.

#### Top donor prizes

Points buy prizes during the run; these are paid when it ends. `topPrizes` is a
list of item names in rank order - the first entry is 1st place - and the
validator caps it at five (`EventCollection.MaxTopPrizes`). A name is a bare
string; `{ "item": ... }` is accepted too.

```json
"topPrizes": ["tot-major-robe", "FancyShirt", "Robe"]
```

- The ranking is by `Donated`, the total a character has handed in, not by the
balance: buying a prize must not push a donor down the list. `collections.json`
keeps both now. `TurnedIn` is the balance and `Donated` is new; a file written
before the field loads its balance as its total. The character's name is
recorded on each turn-in (`EventCollectionState.Add`) so the payout can name an
offline winner.
- `EventAwards.PayOut` runs from `EventEngine.Finish` (the scheduled end) and
from `TryStop` (an operator ending the run). It does not run when a start
replaces a live run: a restart is not an ending. Each event has one record in
`Saves/Events/awards.json` and that record   holds a list of paid runs, each with
its occurrence start. The occurrence start is compared and stored to whole
seconds, like the reward hold ledger, because `state.json` stores it without
fractional seconds; a manual start has fractional seconds, so comparing them
directly would let a later end pay the same run again after a restart. A second
end for the same run - a restart reading the state file, a stop after the clock
expired - finds the run and pays nothing, and a later run of the same event adds
a run instead of replacing the record.
That last part was a bug: the record used to hold a single run, so the next
payout deleted the previous awards, and a prize still held for an offline
winner went with them. The record keeps the last twenty paid runs, and a run
whose awards were all handed over is the first to go, so pruning can never drop
a prize that is still waiting.
- The ranking is cut to the number of prizes named, so three donors in a
five-prize event pay three prizes and the empty ranks cost nothing.
- The prize is built with `EventCollection.TryCreateItem`, the path a bought
prize takes, so a misspelled 2nd prize logs `2nd prize 'X' is neither ...` and
the other ranks still pay.
- `PayOut` writes the run and all its unpaid award rows to `awards.json` before
it places any prize, then places online prizes and records each one's serial in
the award's `PlacedSerial` (and `PlacedUtc`) marker with a second save. It
returns false only when the first save fails. On that failure it deletes the
built items and restores the event record to its state before the run, removing
a newly created record, so no unsaved run or award stays in memory and
`awards.json` still matches memory. `EventEngine.TryStop` and `Finish` set
`EventRuntime.PayoutPending` from that result and write it to
`Saves/Events/state.json`. `EventEngine.Tick` calls `RetryPendingPayouts` before
the scheduled work each second: for every run with the flag it loads the
event, calls `PayOut` again, clears the flag on success and saves the state.
`Prune` keeps a finished run while the flag is set. A restart loads the flag and
retries on its first tick, so a transient ledger write failure does not lose
the award. The retry ranks from the donation totals in `collections.json`; if
another run of the same event takes more turn-ins before the ledger becomes
writable, the retried ranking uses those new totals instead of a frozen
snapshot. If that delivery save fails, the placed prizes are deleted and the
award fields are restored so no item is left beside a pending row. The marker
is not final yet: `EventEngine` waits for a successful world save
(`World.LastSaveSucceeded`) and then calls `EventAwards.FinalizeSavedWorld`,
which sets `GivenUtc`, clears the marker, and saves; a failed finalizing save
restores the marker to retry on the next world save. On startup `Load` finds
any unconfirmed `PlacedSerial`, deletes the matching item when the world holds
it, clears the marker and saves, and leaves the award pending for delivery
once. `Deliver` uses the same placed-marker and rollback pattern for sign-in
handover. So a failed ledger write leaves no placed prize beside a pending
award, a ledger marker whose world save did not complete is rolled back instead
of losing the prize, `DeliverPending` hands it over once, and a second `PayOut`
for the same occurrence returns without paying. A placed prize is added as its
own item, not merged into an existing stack, so the marker serial remains
valid. While its marker is unconfirmed the placed prize is an ordinary item;
see the unconfirmed-item gap in **Known gaps and the next step**.
- A winner who is online gets the item in their backpack and a green message.
`PayOut` treats a winner as online only when `World.FindMobile` finds a mobile
that is not deleted and has `NetState != null`; `DeliverPending` uses the same
test. A disconnected character still loaded in `World.Mobiles` is therefore
offline: the built prize is deleted, `HeldUtc` is set, no prize message is sent,
and the next tick delivers the prize after the winner signs in again. `Place`
tries the backpack, then the bank box, and holds the prize only when both refuse
it; the `BankBox` getter creates the box, so it is never null. A prize that goes
to the bank says so in the player's message and logs
`, backpack full so it went to the bank box`. The item is never left on the
ground: the ground is not the winner. The order is the one `UltimaStore` uses,
except that a purchase is cancelled and an event prize waits.
- The hold is handed over by the event tick. `EventEngine.Tick` calls
`EventAwards.DeliverPending` while `HasHeld` is true, so the prize arrives on
the winner's next sign-in, within a second of them entering the world. This
core has no `EventSink.Login` (see `factions.md`), and the tick is already
running. A prize that fails to build on delivery is logged once and closed out
rather than nagging the player forever.
- Deleting a document drops its award record with its counters: `EventApi`
calls `EventAwards.Remove` beside `EventCollectionState.Remove`.

The panel field is **Top donor prizes**, a comma list in rank order. It is
written for both shapes, because the ranking counts what the collector took
either way.

The drops are rolled in the same `EventSink.MobileDeath` handler that counts
objectives, but before the objective pass and independent of it: a run with no
objectives still drops, which is what a season is. Every entry in `items` rolls
separately. A kill by a player's controlled pet or summon counts as that
player's kill and rolls the same drops. A creature that is tamed, summoned or
has owners does not drop, and neither does one that dies outside the facet, or
outside every named region. A drop goes to the killer's
backpack, then their bank box, then the ground at their feet — the fallback
order the stock service uses, so a full pack does not silently eat it. A
turn-in drop is currency; any other drop is ordinary loot the player keeps,
which is what lets one season mix both.

`EventCollector` is a `BaseVendor` that holds only the event id and reads
`EventEngine.LiveCollection(id)` rather than the document, so it stops paying
out the moment the run ends, even in the second before it is removed. Its
gumps use the same `BaseImageTileButtonsGump` layout as the stock ToT minister.
Like the minister, `OnMovement` greets a player who walks within 3 tiles (with
the same 16-Z band): `Greet` says the balance and cheapest prize, or `AskLine`,
then the turn-in list opens when `CollectionTurnInGump.FindRedeemable` has a
tile (turn-in items, a pet tile, or an affordable Spend tile) and no collector
gump is open. Walking beyond 7 tiles closes `CollectionTurnInGump`,
`CollectionRewardGump` and `CollectionPetGump`. Double-clicking still opens the
same list directly within 5 tiles. What it takes is decided by
`EventCollection.IsTurnIn`, which matches each `turnIn: true` entry by
definition id, so keepable drops and lookalikes are both ignored. Reward icons
and labels come from building the reward once and deleting it, so the gump
shows the authored item, or the class's own defaults, without a second
description of it existing anywhere.

Turn-ins are per character, per event, in `Saves/Events/collections.json`
(`EventCollectionState`): a name, the balance and the donated total each,
written on every turn-in, and dropped with the document when it is deleted. The
counter is deliberately
neither `PrototypeQuestState` nor `PointsSystem` — the first records quest
history and the second is the stock ToT ledger, and a season should be able to
end without disturbing either.

### Activation

Publish validation proves a document was coherent when it was saved. It cannot
prove the world is still coherent now: a definition can be deleted, a region
renamed, a class removed by a rebuild, and the document stays valid on disk
while being unable to run. `EventEngine.TryStart` therefore validates again
through `EventDefinitions.Errors`, and refuses while any `error:` remains -
the split the save path already uses, with `note:` staying advisory.

The refusal is explicit and it has an override: `[Events start <id> force` in
game, `?force=1` on `/api/events/start`, and the editor's Start now button asks
before retrying with it. A forced start writes
`manual start forced past N validation error(s)` to the event log, so a run that
began despite errors is never mistaken for a clean one.

Scheduled runs get the same gate from a different place. `Tick` checks once as
a new occurrence begins - not every second, because validation reads the file
system - and on errors logs `not started: N validation error(s)`, records the
occurrence as finished with outcome `invalid` and does not run it. No operator
is present at that moment to force past it, which is the point: a season whose
world moved fails loudly in the log instead of dropping nothing.

### Manual runs and stopping

`TryStart(id)` builds the same run structure with `OccurrenceStartUtc = now`
and evaluates immediately, so a manual run and a scheduled run share every
line of code after that point.

`TryStartFromHook(source, id, out error)` lets a non-event system, such as an
invasion arrival, start a document through the same validation gate and writes
`started by <source>` to the log. `TryStartFromEvent` does the same for a `run`
step. Automatic callers check `IsRunning` first: both the `run` step and the
invasion arrival hook leave a live run alone instead of restarting it or
looping back through a `spawn` step.

`TryStop(id)` despawns every node that this run actually activated — collected
from the fired steps whose kind is `spawn`, not from the document's `clear`
steps — so a stop cleans up even when the author wrote no cleanup step. It then
removes everything the run's `gate` steps placed, deletes every spawn node its
`spawner` steps created, and marks the run finished. `Finish` does the same
deleting for a run that ends on its clock, on completion, or because it was
disabled, so a spawner never outlives the event that placed it. A spawner node
uses id `evt-<event id>-<step id>`, so a step that fires again replaces its own
old node instead of stacking a second one. The ids are kept in
`Saves/Events/state.json` under `Spawners`, so a restart in the middle of a run
still deletes the node at the stop or end after it.

A gate placement is remembered by serial in `EventRuntime.Placed`, which is the
list written to `Saves/Events/state.json`. Serials survive a restart and
`World.FindItem`/`FindMobile` resolve them in the new process, so a run that is
stopped after a restart still takes its boss away. The same list is emptied when
the timeline ends, and a manual restart of a live run clears the previous one
before it begins.

### API

All routes are under `/api/events/`, camel-cased, `no-store`, and reachable
only at Seer (`WebSessions.LabMinimumAccess`).

| Route | Method | Returns |
| --- | --- | --- |
| `list` | GET | Every document with its phase, fired count, next start |
| `entry?id=` | GET | The canonical document text, its issues, its status |
| `catalog` | GET | Action kinds, objective kinds, up to 200 spawn node ids, and up to 200 item/creature definitions (each flagged `item` so the reward input can offer only items and the objective input only creatures) |
| `save` | POST | Validates, writes `Encyclopedia/events/<id>.json`, reloads |
| `delete?id=` | POST | Removes the document |
| `start?id=` / `stop?id=` | POST | Starts now / stops and cleans up |
| `log?count=` | GET | Recent activity, newest first |

A save accepts a document without the `kind` tag; the id is lowercased and
must match `^[a-z0-9][a-z0-9_-]{1,63}$`.

### The content registry

An event document is indexed like any other content. `EventContentSource`
contributes one descriptor per document (`event:<id>`) and one reference per
thing the document names:

| Reference | Expected kind |
| --- | --- |
| `spawn`/`clear` step `node` | `Spawn` (`spawn:<id>`) |
| `run` step `event` | `Event` (`event:<id>`) |
| `reward` step `item` | `Item` |
| `gate` or `spawner` step `item` | `Type` — a creature or an item |
| `slay` objective `definition` | `Creature` |
| `visit` objective `region` | `Region` (`region:<name>`) |
| `quest` objective `quest` | `Quest` (`quest:<id>`) |
| each `collection` `items[]` entry and each `rewards` entry | `Item` |
| `collection` `regions[n]` | `Region` (`region:<name>`) |

`ContentValidator` then reports `ref.missing` for a reference that resolves to
nothing and `ref.kind` (an error) for one that resolves to the wrong kind, so a
`spawn` step that names a quest is caught by the registry instead of rebuilding
an empty node during a live event. `EventDefinitions.Validate` still reports the
issues the author sees in the editor; this is the graph's second opinion, and it
is the only one that can see a definition deleted after the document was saved.

The same edges make deletion safe. `/api/events/delete` refuses with **409** when
anything depends on the document (`ContentDependencies.Dependants`) and when the
run is live (`EventEngine.IsRunning`) — a deleted document is cleaned up by
`Prune`, but an operator should stop the run rather than discover it gone. A save
upserts the descriptor immediately, so a new reference is in the graph before the
page gets its response. Because these are ordinary graph edges, deleting a
creature an event slays or places, or a quest it offers, is refused by
`PrototypeApi`'s existing delete guard as well. The same edge protects a
sub-event named by a `run` step: deleting it is refused with the parent event in
the error until the `run` step is removed. Deleting the parent is allowed once
it is not running, so its children were already stopped with it, or it ended by
its clock or was won and stopped them with it.

### Commands

`[Events list` shows every document and its phase. `[Events status <id>` shows
the run, its outcome, its participants by name, one line per participant with
personal objective progress and turn-ins, one line per objective with its
progress, the next start and every validation issue. `[Events start <id>` and
`[Events stop <id>` drive the engine. `[Events reload` clears the definition
cache. All at `AccessLevel.Seer`.

### Editor page

`/event-engine` keeps the existing shell (sidebar, canvas) and replaces the
former description page with the editor: a filterable list on the left, the
document on the right, a timeline row per step (minutes, kind, and only the
fields that kind needs — text, spawn node, event id for a run step, definition,
amount, location, and for a reward objective and minimum progress), the
validator's issues inline,
Start now / Stop / Delete / Show JSON, a live status block, and the last 25 log
lines. It polls `list` and `log` every 15 seconds.

An Objectives panel sits between the description and the timeline: one row per
objective with the kind, the creature definition (offered from a creature-only
datalist) or type, the quest (offered from the quest documents the catalog
returns), the amount, and for a visit the region or location and the radius. Rows show only the fields their kind uses and keep the others, exactly
like a timeline row. The completion line is a separate one-line input. The
status block prints the participants' names, each participant's objective
progress and turn-ins, each objective's progress and highlights the ones
already met.

Changing a row's kind shows the fields the new kind needs without discarding
what is already typed in the others, because a step keeps all its values.

## Decisions and rejected alternatives

- **Wall-clock schedule, not a timer chain.** A `Timer` per step is simpler to
  write and wrong across a restart: the shard would either replay the whole
  timeline or lose it. Deriving the occurrence from `startUtc` makes restarts,
  catch-up and the manual start the same code path.
- **One vocabulary table, not a switch.** The behaviour graph
  (`PrototypeGraph`'s switch over node ids), the quest objective kinds and the editor
  palettes are three separate lists today; that is why adding a node touches
  several files. Events start with one table read by all three consumers.
- **`Encyclopedia/events/`, not the flat root.** At the time, `QuestDefinitions.All`
  read every `*.json` in `Encyclopedia/`; a flat event document would have been
  parsed as a quest and rejected on every load with a console line. Since the
  kind split, `DefinitionSpawner.DocumentDirectories()` keeps `events/` out of
  the definition readers altogether.
- **JSON run state, not the quest store's binary format.** The quest file holds
  player history that must survive; this file holds "which run is in progress",
  which is disposable and easier to inspect during a live event. It lives under
  `Saves/`, which is git-ignored, so it never becomes content.
- **Skip missed steps by default, do not replay them.** Replaying an hour of
  announcements after a restart is worse than a run that quietly started
  without its opening line; five minutes is the global grace window where a
  late line still reads as current. A step that must catch up (a cleanup, a
  payout) opts in with `missed: "run"`; the grace itself is not per-step.
- **Steps carry no implicit cleanup.** The author writes `clear` where they
  want it; only `TryStop` adds automatic cleanup, because an operator stopping
  a run wants the creatures gone regardless of what the document says.
- **A gate belongs to the run, not to the world.** The alternative — place it
  and forget it — leaves a boss standing in Britain after the event and needs a
  second document to remove it. Tracking the serial makes the placement part of
  the run's state, which is the only thing that can be cleaned up safely after
  a crash.
- **Serials, not object references, in the state file.** A reference cannot be
  written to disk; a serial can, and the world restores it with the entity.
- **Objectives are conditions, not steps.** A `slay` step would need a trigger
  the timeline does not have, and a "wait until" step would block the timeline
  behind it. A document-level list of conditions evaluated against the run
  keeps the timeline one-directional and makes "won" a single ending.
- **Two objective kinds at first, not five.** `obtain` and `deliver` need an
  inventory receipt and an NPC to hand it to; neither exists for an event, and
  faking one would put a second quest system inside this one. `slay` and
  `visit` are the conditions an invasion actually has.
- **`quest` reads the quest system, it does not reimplement it.** The receipt
  an event needs already exists: `PrototypeQuestState` records a completion per
  character and keeps it after the quest leaves the log. Reading that is a
  consumer of the quest framework; counting inventory or talking to an NPC here
  would have been a second one.
- **Kills by definition, not by base type.** Every creature built from one
  definition shares a base class, so a type-only match would let a plain
  Ancient Lich satisfy "kill the Orcish Necromancer". The spawner's prototype
  attachment is the identity the world already carries.
- **The finale runs immediately.** The alternative — finish at once and skip
  the rest — would let a won event pay nobody, which reads as a bug to every
  player who fought for it.
- **Failure is a timeline step, not an objective.** A `fail` step ends a live
  run as `failed` when its minute arrives. Rejected alternative: a new failure
  objective kind or an automatic fail when the duration ends, which would blur
  failure into expiry and need a condition model the timeline does not have.
  The step is skipped in a won run's finale, so a later deadline cannot turn a
  win into a failure.
- **Composition is explicit timeline steps.** `run` starts another document,
  `stop` stops one, and `wait` pauses the timeline at its position until the
  named event is no longer running. Rejected alternative: making every `run`
  step wait automatically, which would remove independent child timelines and
  stop an author from running two events side by side. A reference cycle
  between event steps is refused when the document is saved; `run` still skips
  a target that is already running, which breaks a forced start of a
  hand-edited cycle. Every ending of the parent — stop, disable, restart,
  delete, fail, expiry and win — stops the children that parent started.
- **Per-player progress is per objective, not a task system.** Each participant
  carries one counter per objective plus collection turn-in totals, so a reward
  step can filter on one objective's minimum progress without adding accept,
  completion, cooldown or quest-log state. Rejected alternative: full per-player
  task state, which belongs to the quest framework.
- **Reward steps pay participants, not everyone online.** Rejected alternative:
  reading who is online at reward time, which paid bystanders and missed
  players who fought and logged off. An offline participant, or an online one
  whose backpack and bank box are both full, gets a held reward; an offline hold
  is delivered from `PlayerMobile.OnLogin` on the next sign-in, and the event
  tick retries a hold that could not be placed.
- **A failed award ledger write is retried from the run state.** Rejected
  alternative: deleting a failed payout or keeping it only in memory. Deleting
  a failed payout loses the award; keeping it only in memory lets a later
  save write a record that was never acknowledged on disk and loses it on a
  crash. `PayoutPending` in `state.json` makes the retry durable across a
  restart, and restoring the pre-run snapshot on failure keeps memory equal to
  the file.
- **Held step rewards live in their own file.** `EventRewardHolds` follows
  `EventAwards`' sign-in handover but keeps item definition, amount, occurrence
  and step id (plus the old step index for pre-id holds), because a `reward`
  step can run many times in one timeline and top prizes are ranked, not
  repeated. The occurrence key is truncated to whole seconds to match the
  state file; without that, a step re-fired after a restart added a duplicate
  hold. Rejected alternative: adding step rewards to `awards.json`, which
  would mix a ranked payout with general held items and complicate the award
  snapshot.
- **A repeating reward step has an authored payout cap.** The default
  `rewardRepeatLimit` is 1 (once per player per step id), 0 pays on every
  repeat (farming allowed), and a higher number is a manual cap up to 10000.
  Rejected alternative: always paying once, which broke Treasures-style events
  where repeatable farming is the design, and always paying, which let a
  nightly document farm the same character forever. Limit 0 writes no payout
  rows, because it never skips anyone and recording every farming occurrence
  would let `reward-paid.json` grow without limit. The editor's Reward repeats
  selector edits this value; a changed step id starts the cap again.
- **Collection drops have per-character time and daily limits.** The defaults
  are a 30-second cooldown after a kill that dropped something and 200 drop
  items per UTC day. Rejected alternative: luck scaling or a shard-wide cap;
  both are harder to explain to an author. The editor's Drop limits selector
  turns both off, uses the defaults, or edits manual values. Zero in the
  document turns either limit off. Every dropped item counts, including
  keepable loot, and the counters live in `collections.json` so a restart does
  not reset them.
- **A held reward expires after 30 days.** Rejected alternative: keeping a
  never-claimed row forever, which grew the hold file and left old rewards
  pending indefinitely. The expiry skips rows with an unconfirmed placed item
  so a delivery in progress is never removed; the activity log records the
  expiry.
- **Points are spent only when the player says so.** Rejected alternative:
  keeping the automatic jump to the prize list at the cheapest price. It reads as
  a demand to spend now, it hides the total as soon as the list is open, and it
  stops a player from saving for a better prize. The spend tile is one extra
  click and makes the balance and the choice visible.

## Verification

2026-12-18, event editor save error message:

- **Changed:** `Server/Crucible/Pages/event-engine.html` (read per request, no
  build): `api()` now returns `ok: false` when the HTTP status is OK but the
  JSON has `ok: false`; `save()` renders `issues` (or `error` alone) and shows
  the API error. Earlier the page checked only the HTTP status, so a validation
  error took the success branch and showed
  `Saved Encyclopedia/events/undefined.json.` The same helper fix also makes
  delete, start, stop and restore handle HTTP 200 `ok: false` responses as
  failures.
- **Checked in a browser (Microsoft Edge):** signed in at `/event-engine`,
  started a new `ui-invalid-test` event with no name and no announce text, and
  clicked Save. The page showed `Document has errors.` in the toolbar note and
  `error: name is required.` plus `error: step 1 (announce) needs text.` above
  the buttons. It did not say Saved. No event file or audit history was created
  for the failed save. The workspace event folder stayed at the two original
  files.
- **Valid save and history restore checked in the same browser session:**
  filled the Name and Announcement text and clicked Save; the toolbar note
  showed `Saved Encyclopedia/events/ui-invalid-test.json.` and the file was
  written. A second save with a changed name again showed the Saved note and
  kept the earlier version in history. Clicking Restore on that kept version
  and accepting the confirm dialog restored the name and announcement in the
  form and the file; the audit log recorded the restore as a save entry. The
  test event was then deleted through the page Delete button (confirm dialog
  accepted), and its history folder and audit lines were removed. The event
  folder is back to the two original files.

2026-12-18, configurable repeat reward cap and collection limit selector:

- **Built:** live shard stopped with `shutdown.request`; `dotnet build
  NexusUO.sln -v q` -> 0 warnings, 0 errors.
- **Temporary xUnit harness:** a temporary `Server.Tests/EventConfigTempTests.cs`
  redirected `Core._BaseDirectory` and `World.Mobiles` to temp objects and ran
  4 tests, all passed: `PaidBefore` counted distinct paid occurrences and
  survived `Load`; `rewardRepeatLimit` values 0, 1 and 3 validated, produced
  their repeat notes, round-tripped through serialize and parse, and an invalid
  value 10001 produced the cap error; a collection with 0/0 limits round-tripped
  and defaults loaded as 30/200; and `ExecuteReward` paid a manual cap of 2 for
  two occurrences, skipped the third with `reached the repeat cap`, and paid
  again when the limit was set to 0. That harness ran before the limit-0 row
  skip was added, so it did not assert the payout row count. The temp test file
  and temp folder were deleted; the workspace `Saves` folder was not used.
- **Browser check (Microsoft Edge, signed in):** on `/event-engine`, a
  temporary `ui-cap-test` event was created and its controls were saved and
  checked. `Manual cap` with `3` and `Drop limits` `Manual values` with `12`
  and `34` saved `"rewardRepeatLimit": 3`, `"dropCooldownSeconds": 12` and
  `"dailyDropCap": 34`; reopening the event showed the same values.
  `Every repeat (farming allowed)` with `Off (no limits)` saved
  `"rewardRepeatLimit": 0` with `"dropCooldownSeconds": 0` and
  `"dailyDropCap": 0`; the cap box stayed disabled and showed `3` before the
  switch and `0`/`0` under Off. `On (default limits)` showed 30 and 200 and
  saved by omitting both fields, which load as the defaults. A validation error
  during setup showed `Saved Encyclopedia/events/undefined.json.` while the API
  returned HTTP 200 with `ok: false`; a valid save showed
  `Saved Encyclopedia/events/ui-cap-test.json.` That API/UI error-message gap
  was fixed later; see the save error message entry above. The temporary event
  was deleted through the page; the folder again held only `2026-12-09.json`
  and `top-prize-test.json`.
- **Not run:** no live repeating event was played through a reward cap, and
  `reward-paid.json` growth was not observed at runtime for a limit-0 event;
  no Node syntax check was available.

2026-12-18, farming-loop gaps (repeat payouts, collection drop limits, hold expiry):

- **Built:** live shard stopped with `shutdown.request`; `dotnet build
  NexusUO.sln -v q` -> 0 warnings, 0 errors.
- **Temporary xUnit harness:** a temporary `Server.Tests/FarmingGapTempTests.cs`
  redirected `Core._BaseDirectory` to a temp folder and ran 4 tests, all passed:
  the repeat payout ledger blocked a later occurrence, still allowed the same
  occurrence and a new serial, survived `Load` and cleared on `Remove`; a hold
  was still present after 10 days and removed after 31 days; a collection
  returned allowance 2, refused during the 30-second cooldown, kept the
  remaining daily count, blocked after the cap and reset after UTC midnight,
  including across `Load`; and `dropCooldownSeconds` / `dailyDropCap` parsed,
  serialized and defaulted correctly. The temp test file and its temp folder
  were deleted; the workspace `Saves` folder was not used.
- **Not run:** the new cooldown and cap validation errors were compiled and read
  but not run (the validator needs the shard's `ScriptCompiler`); the
  `RollCollectionDrop` integration, `ExecuteReward` repeat skip and the edited
  editor page were not exercised on a live shard or browser.

2026-12-18, event award loss and duplication fixes (temporary harness against the built assemblies):

- **Built:** live shard stopped with `shutdown.request`; `dotnet build
  NexusUO.sln -v q` -> 0 warnings, 0 errors.
- **Offline loaded winner:** a temporary xUnit harness in the test output
  folder created a donor in `World.Mobiles` with `NetState == null`, gave it 50
  points, and called `EventAwards.PayOut` with a manual-start occurrence of
  `2026-12-18T12:00:00.500Z`. The run stored `OccurrenceStartUtc` as
  `2026-12-18T12:00:00Z`; the award had `HeldUtc` set and `GivenUtc` null; the
  built probe item was deleted rather than placed. A second `PayOut` 300 ms
  later left one run and one award (no duplicate).
- **Failed first ledger save:** with `awards.json.tmp` held by a
  `FileShare.None` stream, `PayOut` returned false, left `Snapshot()` empty and
  wrote no `awards.json`. After releasing the lock, a retry returned true and
  wrote one held award. This checks the record restore and retry path; it does
  not exercise `EventEngine`'s `PayoutPending` state flag through a real tick
  or restart.
- **Cleanup:** the temporary test file and its test-output `Saves/Events`
  folder were deleted; the workspace `Saves` folder was not read or written.
- **Not run:** a real shard restart during a locked `awards.json.tmp`, the
  `PayoutPending` tick retry on a loaded state file, and a connected client
  receiving the held prize on sign-in. Those paths were built and read in
  code, not exercised at runtime.

2026-12-17, Event Engine top-donor awards, reward interactions and ledger-write failures (real shard, temp copy):

- **Built:** no code changed; the root binaries from the earlier build were
  used. No workspace save or account file was read or written.
- **Temp copy:** runtime files, `Config`, `Data`, `Encyclopedia`, `Spawns`,
  `Saves` without `Accounts` (and without `Events`/`Crucible`), `Events` and
  `Crucible` went to `%LOCALAPPDATA%\Temp\nexusuo-event-verify\shard`; port
  `2594`, `Kestrel` HTTPS off, web account creation off, `AutoSave.Web` and
  `Agent` off. Only the copy's `Saves/Events` and its own accounts were
  written. `shutdown.request` did clean saves; `taskkill /F` did hard crashes;
  an external PowerShell `FileShare.None` lock on
  `Saves/Events/reward-holds.json.tmp` or `awards.json.tmp` made ledger writes
  fail. The copy, baseline and logs were deleted after the run.
- **Accounts, items and events:** `saveowner` (staff `Save Owner`,
  `0x0000B7E7`), `donorone` (`Donor One`, `0x0000B7E8`) and `donortwo`
  (`Donor Two`, `0x0000B7E9`) were created in the copy through the game login
  prompt or `create-character`, all at Trammel `3503,2574,14`. Test item
  definitions were `savechecktoken` (GoldRing), `savecheckgift`, `savecheckprize1`,
  `savecheckprize2`, `savecheckpotion` (AgilityPotion), `checkgold` and
  `savecheckgold` (Gold). Events were `savecheck-topdonor`,
  `savecheck-topfail`, `savecheck-hold-ledger`,
  `savecheck-token-move-crash`, `savecheck-gold-merge-crash`,
  `savecheck-gold-merge-crash2` and `savecheck-potion-consume-crash`.
- **Top-donor awards, real collector turn-ins:** staff started
  `savecheck-topdonor`; `Donor One` turned in 1000 Gold (1000 points) and
  `Donor Two` turned in a `savecheckgift` (5 points) at the real collector.
  `Donor Two` disconnected before staff stopped the run. The log showed
  `1st prize 'savecheckprize1' given to Donor One (1000 pts)` and
  `2nd prize 'savecheckprize2' given to Donor Two (5 pts)`. `Donor One` got
  prize `0x4000BFE7` and the prize message. `Donor Two`, after reconnect, had
  prize `0x4000C074` in the pack but no prize message. `awards.json` had both
  awards with `GivenUtc: null` and `PlacedSerial` markers (`1073790951` and
  `1073791092`), `HeldUtc: null`. A `shutdown.request` save logged
  `totalItemCount: 173216 original: 173216` and `Save finished in 0.25
  seconds.`; it set `GivenUtc` for both awards and cleared the markers. After
  restart the log again reported held prizes restored, and both donors had
  exactly one prize each with no duplicate. **Defect confirmed:** an offline
  winner loaded in `World.Mobiles` is treated as online by
  `EventAwards.PayOut`; the prize is not held and no message is sent. Not
  fixed in this round (see **Known gaps and the next step**).
- **Top-donor payout with a failing ledger write:** `awards.json.tmp` was held
  with `FileShare.None` while staff started and stopped `savecheck-topfail`
  with `Donor Two` online and 1000 Gold turned in. `PayOut`'s first save failed
  with `could not write held prizes`; the built prize was deleted, `Donor Two`
  received no prize and no message, and `awards.json` had no row for that run.
  While the donor stayed online and the lock remained, the tick attempted
  delivery five times; each attempt logged `could not write held prizes` and
  `could not write prize delivery; the placed item(s) were removed and the
  awards stay pending.` and left no item in the pack. After the lock was
  released and `Donor Two` signed in again, the tick handed over one
  `savecheckprize1` (`0x4000C5CF`) with the prize message, wrote the run and
  `PlacedSerial` to `awards.json`, and a clean world save finalized `GivenUtc`
  and cleared the marker. The run existed only in memory before that later
  save; a crash in between would lose it from `awards.json`.
- **Reward move, crash and save:** `savecheck-token-move-crash` delivered one
  `savechecktoken` to online `Donor Two` (`Placed` marker `1073799806`). The
  token was dropped on the ground at `3504,2574,18` and picked up by `Donor
  One`. The shard was killed before any world save; on restart
  `reward-holds.json` returned to `Amount: 1` with no marker, and `Donor Two`
  received the token on sign-in (`0x4000E27E`, the serial was reused because the
  saved world predated it). `Donor One` had none and there was no duplicate.
  In a second run the token was moved from `Donor Two` to `Donor One`, then a
  clean `shutdown.request` save ran: `reward-holds.json` became
  `Rewards: []`, the token stayed in `Donor One`'s pack after restart, and
  `Donor Two` got no message or second copy.
- **Reward merge, crash and save:** a `savecheckgold` reward stack of 5 was
  delivered to `Donor Two` and merged onto a same-named `Gold` stack of 5
  (serial `1073790914`, amount 5 became 10; the reward serial `1073795664` was
  deleted). A hard crash before save restored the saved stack of 5 and
  redelivered 5 as a new stack on sign-in (`0x4000D250`), total 10 with no
  duplicate. A second merge, then a clean save, left 10 in the saved world and
  `reward-holds.json` empty after restart; no reward was redelivered. A reward
  built from an item definition named `Gold` did not stack with the default
  starting Gold stack (empty `Name`); it stacked with the named `Gold` stack.
- **Reward potion consume, crash and save:** `savecheck-potion-consume-crash`
  delivered one `savecheckpotion` (`0x400073E3`) to `Donor Two`. Using it
  deleted the potion and created an empty bottle (`0x4000C0FC`). A hard crash
  before save restored the world without either item; on sign-in the potion was
  redelivered once (`0x400073E3`) and no bottle remained. A second use followed
  by a clean save left the bottle saved, `reward-holds.json` empty, and after
  restart no potion and no redelivery.
- **Held reward delivery with a failing ledger write:** after an offline
  collector turn-in and logout, `savecheck-hold-ledger`'s minute-1 reward
  saved a pending hold (`Amount: 1`, no `Placed`). With
  `reward-holds.json.tmp` locked, `Donor Two`'s sign-in logged `could not write
  held rewards` (file in use) and `could not write reward delivery; the placed
  item(s) were removed and the reward stays pending.`; the pack had no token,
  no reward message appeared, and the hold file stayed `Amount: 1` with no
  marker. After unlock, sign-in delivered one token (`0x4000E240`) with the
  reward message and wrote the marker.
- **Finalize after a real world save with a failing ledger write:** with the
  marker for `0x4000E240` in place, `reward-holds.json.tmp` was locked during a
  `shutdown.request` save. The world saved and `Save finished in 0.25 seconds.`;
  the log showed `could not write held rewards` and `could not finalize reward
  deliveries after the world save; they stay marked and will retry on the next
  save.` and the marker stayed. After unlock and restart the log showed
  `rolled back 1 unconfirmed reward item(s) from an interrupted delivery.`; the
  saved token was deleted, `reward-holds.json` returned to `Amount: 1` with no
  marker, and `Donor Two`'s sign-in delivered one new token (`1073771495`)
  with no duplicate. A later clean save finalized the hold and the top-donor
  award (both `Rewards: []` and `GivenUtc` set, markers cleared).
- **Not tested:** the offline top-donor hold path (blocked by the
  `NetState` defect), a crash/restart during the failed first top-donor ledger
  save (the missing row was observed, not the restart), a ledger lock during
  top-donor world-save finalization (`awards.json.tmp` was locked for payout
  only), bank-box fallback and full backpacks, trading or mailing an
  unconfirmed reward, a ledger lock on `state.json` or `collections.json`, and
  a fix or regression test for the offline top-donor defect.

2026-12-17, real shard save and restart (temp copy):

- **Built:** no code changed; the root binaries from the earlier build were
  used.
- **Temp copy:** the shard runtime files, `Config` (without token files),
  `Data`, `Encyclopedia` (events folder emptied and a temporary
  `savechecktoken` item definition added), `Spawns`, `runtimes` and a copy of
  `Saves` without `Accounts`, `Events` or `Crucible` went to
  `%LOCALAPPDATA%\Temp\nexusuo-real-save-check`; the copy got an empty
  `Saves/Accounts`. In the copy only: `Server.cfg` `Port=2594`, `Kestrel.cfg`
  `WebAccountCreation=False` and `HttpsPort=0`, `AutoSave.cfg` `Enabled=False`
  and `BackupsEnabled=False`, `Agent.cfg` `Enabled=False`. No workspace save or
  account file was read or written. The copy was stopped and deleted after the
  run.
- **Disposable account and item:** the disposable game account `savecheck` and
  character `Save Check` (`0x0000B7C7`, Trammel `3503,2574,14`) were made
  through the game login and `create-character` on the headless client, which
  also created the copy's account file. The test item was `savechecktoken`
  ("Save Check Token", a `GoldRing` definition) in the copy's
  `Encyclopedia/items`. Two temporary scheduled events (`savecheck-reward` and
  `savecheck-reward2`) each had a `visit` objective at the character's spot
  and a `reward` step at minute 5; the visit won the run at start, so the
  finale paid one token to the online participant. A headless `stand` held the
  connection through the start and printed the reward journal line.
- **Real save finalized the marker:** after `savecheck-reward` delivered one
  token, `Saves/Events/reward-holds.json` held `Amount: 0` with a `Placed`
  marker for serial `0x4000C0FB`, and the world files still had their
  pre-delivery timestamps. A `shutdown.request` ran `AutoSave.Save` ->
  `World.Save` with `ThreadedSaveStrategy`: the log showed
  `totalItemCount: 173119 original: 173119` and
  `Save finished in 0.25 seconds.`; the ledger then held `Rewards: []`. After
  restart, `World.Load` restored the world and a probe of Save Check's pack
  showed the token with the same serial `0x4000C0FB`; no reward message or
  extra token appeared.
- **Real crash before save:** after `savecheck-reward2` delivered a second
  token (marker serial `0x4000E117`), the shard process was killed with
  `taskkill /F` while the world files still had the previous save's timestamps
  and the ledger still held the marker. On restart `EventRewardHolds.Load`
  rewrote the ledger to `Amount: 1` with no `Placed` marker before login.
  Sign-in printed `Your reward from 'Save Check Reward Two' (1 x Save Check
  Token) is in your backpack.` and wrote a new marker for serial `0x4000CC8D`.
  The pack then held exactly two tokens (`0x4000C0FB` and `0x4000CC8D`). A
  `shutdown.request` save logged `totalItemCount: 173146 original: 173146` and
  `Save finished in 0.26 seconds.`, and the ledger held `Rewards: []`. A final
  restart again showed the same two token serials and no reward message.
- **Not tested:** the top-donor `EventAwards.PayOut` path through a real world
  save and restart (this run tested `EventRewardHolds`; `EventAwards` was last
  checked with a stub save), a ledger file write failing inside the real
  shard, and moving, using, trading or merging a reward before the world save.

2026-12-17, reward-delivery crash windows (ledger/world save split):

- **Built:** `dotnet build NexusUO.sln -v q` - 0 warnings, 0 errors, with the
  shard stopped.
- **Temp-copy crash harness passed.** A temporary console project under
  `%LOCALAPPDATA%\Temp\nexusuo-event-crash-check` referenced the built
  `Server.dll` and `Scripts.dll`, copied `Encyclopedia/items/ringofthecircle.json`
  and `Encyclopedia/events/top-prize-test.json` into its own output folder, used
  a zero-filled temporary `Data/tiledata.mul` and temporary `Saves`, and was
  deleted after the run. No workspace save file was touched and no shard process
  was started.
- **Delivery ledger write failure:** the ledger file was held open with
  `FileShare.None` so the save failed. `EventRewardHolds.Deliver` and
  `EventAwards.Deliver` both removed the placed item, kept the hold or award
  pending, reported no delivery, and produced no delivered log line. After the
  lock was released, a retry placed exactly one copy; a failed world save
  (`World.Save` with a stub `ISaveStrategy` returning false) kept the marker,
  and a successful one finalized the ledger. A later delivery added nothing.
- **Ledger saved, world not saved:** a separate harness process placed an item
  and wrote its ledger marker, then exited without calling `World.Save`. A fresh
  process loaded the same temporary `Saves` with no matching world item;
  `EventRewardHolds.Load` and `EventAwards.Load` restored the pending amount or
  award and cleared the marker, then delivery placed exactly one copy and a
  successful stub world save finalized it. No reward was lost and no duplicate
  appeared.
- **World saved, ledger not finalized:** a fresh process pre-seeded the matching
  item serial from the marker in `World.Items`; startup deleted that item,
  rolled the marker back to pending, and redelivery placed exactly one copy.
- **Not tested:** a real shard restart or real `World.Load`/`World.Save` file
  serialization (the harness used a stub save strategy and in-memory world
  containers), and the second ledger save inside `EventAwards.PayOut` when an
  online winner is paid (the harness exercised the same rollback through
  `EventAwards.Deliver` after an offline payout). That PayOut path was tested
  separately in the entry below.

2026-12-17, second ledger save inside `EventAwards.PayOut` (online winner):

- **Temp-copy check passed.** A temporary console project under
  `%LOCALAPPDATA%\Temp\nexusuo-event-payout-check` referenced the built
  `Server.dll` and `Scripts.dll`, used its own output folder with a copied
  `Encyclopedia/events/top-prize-test.json`, a zero-filled temporary
  `Data/tiledata.mul` and temporary `Saves`, and was deleted after the run. No
  workspace files or save files were changed.
- **Setup:** a `PlayerMobile` was in `World.Mobiles` with a hooked `Bag` as its
  backpack. The donor was seeded through `EventCollectionState.Add`; the hooked
  backpack opened `awards.json.tmp` with `FileShare.None` during its `DropItem`
  override, after `PayOut`'s first ledger save and before its delivery save, so
  only that second save failed.
- **Checks passed (25):** `PayOut` placed the `FancyShirt` prize, the second save
  failed with `could not write held prizes`, and `PayOut` removed the item from
  the backpack and `World.Items`, kept the award pending, sent no message
  (captured through `Mobile.OnSendMessage`), and wrote no activity log line.
  `awards.json` kept the first-save row (`GivenUtc` and `HeldUtc` null, no
  `PlacedSerial`/`PlacedUtc`). A second `PayOut` for the same occurrence did
  nothing. `EventAwards.Deliver(player)` then placed one new copy, wrote
  `PlacedSerial`/`PlacedUtc` with `GivenUtc` still null, and sent one prize
  message. A successful stub `World.Save` (`World.LastSaveSucceeded` true) ran
  `EventEngine.OnWorldSave` -> `EventAwards.FinalizeSavedWorld`, which set
  `GivenUtc` and cleared the marker; a later `Deliver` added nothing.
- **Not tested:** a real shard or connected client (the harness was a headless
  console project; the winner had no `NetState` and its messages were captured
  through `Mobile.OnSendMessage`), and real `World.Load`/`World.Save` file
  serialization (the save used a stub `ISaveStrategy`).

2026-12-15, participation record, participants-only reward steps and held rewards:

- **Built:** `dotnet build Scripts/Scripts.csproj -v q -o
  %LOCALAPPDATA%\Temp\nexusuo-participants-build` - 0 warnings, 0 errors, to
  a temporary folder while the shard ran (twice: the participant list, then the
  held-reward store). That build was not loaded into the shard.
- **Changed:** `EventRuntime.Participants` (serial and name) is recorded on
  slay kills, collection-scope kills, visit checks, quest-objective matches and
  collector turn-ins, saved in `Saves/Events/state.json`, and reset with the
  next run. `reward` now loops that list instead of every online player, labels
  the step "Reward participants", and puts an offline participant's item in
  `EventRewardHolds`. `[Events status` and the editor status block show the
  names. Deleting an event drops its holds through `EventRewardHolds.Remove`.
- **Rebuilt and run for the test, 2026-12-15:** the shard was stopped with
  `shutdown.request` (it saved and exited), `dotnet build NexusUO.sln -v q`
  built the repository-root binaries with 0 warnings, 0 errors, and the shard
  was started again. Two test accounts and characters were made through the
  normal login and character-creation packets: `evtpart_a` / `EvtAlpha` in
  Britain (1602, 1591, Trammel) and `evtpart_b` / `EvtBeta` in New Haven
  (3503, 2574, Trammel). A temporary event `participant-reward-test` had a
  `visit` objective at each start and a minute-5 `reward` step of 1 x
  `ringofthecircle`.
- **Run 1, online pay and offline hold:** EvtBeta signed in first and the
  event was started manually. The status showed `participants:["EvtBeta"]` and
  `objective 1/2 met: travel to New Haven start`. EvtBeta signed out; the agent
  players list was empty. EvtAlpha then signed in at Britain: the status showed
  `participants:["EvtBeta","EvtAlpha"]`, both objectives complete, phase
  `finished`, outcome `won`, and the log held `rewarded 1 participant(s) with
  1 x 'ringofthecircle' (1 held for next sign-in)`. EvtAlpha's `packItems` rose
  from 5 to 6, and a pack probe showed the extra `0x108A` (gold ring) item.
  `Saves/Events/reward-holds.json` held serial 10413, `EvtBeta`, `ringofthecircle`,
  1, with `ToldUtc: null`. The next EvtBeta sign-in put the ring in the pack and
  cleared the hold, but the sign-in reward message was missing from the probe
  journal.
- **Bug found in Run 1:** the tick delivered the hold as soon as
  `player.NetState != null`, during the one-second login wait while
  `BlockAllPackets` was true. The item went into the backpack, but the message
  packet was dropped. Fixed by calling `EventRewardHolds.Deliver(this)` from
  `PlayerMobile.OnLogin`, after the login packets are queued, and making
  `DeliverPending` skip holds whose `ToldUtc` is null so the tick only retries a
  hold that sign-in could not fit.
- **Rebuilt and Run 2, after the fix:** the shard was stopped, rebuilt (0
  warnings, 0 errors) and restarted. The same event was started again with
  EvtBeta online, then EvtBeta went offline and EvtAlpha signed in. The log
  again showed `rewarded 1 participant(s)... (1 held for next sign-in)` and the
  hold file held EvtBeta's ring. EvtBeta's next sign-in probe journal showed
  `System: Your reward from 'Participant Reward Test' (1 x RingoftheCircle) is
  in your backpack.`, the pack held a new `0x108A` ring, the hold file was
  empty, and the shard log printed `held reward 'ringofthecircle' (1) given to
  EvtBeta on sign-in` after `Entered World`.
- **Not tested:** an online non-participant staying unpaid, the full-backpack /
  bank-box fallback and its tell-once message, a hold surviving a shard
  restart, and the participant names in the editor page or in game. The two
  test accounts and characters remain in the account saves; the temporary event
  document was removed after the test.

2026-12-11, spare points and visible totals (donation events):

- **Built:** `dotnet build Scripts/Scripts.csproj -v q -o <temp>` - 0 warnings,
  0 errors, to a temporary folder while the shard ran. Only
  `Scripts/Crucible/Frameworks/Events/EventCollector.cs` changed, so the editor
  page was not rebundled.
- **Run in game, 2026-12-12, by the owner.** The shard was rebuilt, the
  `donation-test` event was started through the panel, and the owner walked the
  collector with goods and a pet. The owner reports: the forced prize window is
  gone, the turn-in title shows the balance, the `Spend N points` tile opens the
  prize list, and each prize shows only its price. That is the owner's report;
  the gumps were not seen by the author of this change.
  **Not reported on:** a purchase after the label change, the remaining total
  after a purchase, and the list reopening while another prize is affordable.
- **The test data is gone.** `POST /api/events/delete` for `donation-test`
  answered 200 once the editor's own conflict check was satisfied with the
  `X-Content-Revision: 51f0d07c99453857` header. The file left
  `Encyclopedia/events/`, the panel's list now holds only `2026-12-09`, and
  `Saves/Events/collections.json` has no `donation-test` entry, which is
  `EventCollectionState.Remove` doing its part of the delete. The run had been
  stopped first, so its collector was already off the zoo floor.

2026-12-12, top donor prizes (step 3 of the donation-event build):

- **Built:** `dotnet build Scripts/Scripts.csproj -v q -o <temp>` - 0 warnings,
  0 errors, to a temporary folder while the shard ran.
- **Round trip checked:** a temporary console harness referenced the built
  assemblies and called `EventDefinitions.ParseDocument` and
  `EventDefinitions.Serialize`. A document with
  `"topPrizes": ["Robe", "FancyShirt"]` loaded with both names in order, wrote
  `topPrizes` back as a two-name array, and reloaded with the same order. A
  document without the field wrote no `topPrizes` key and kept its `rewards`
  list, so older documents are untouched.
- **Not run:** no run has ended with donations, so nothing in the payout path
  has been exercised: no ranking was read, no prize was given to an online
  winner, no award was held, and no held prize was handed over on the tick
  after a sign-in. The balance/donated split in `collections.json` has also
  not seen a real file yet, because the test event's counters were deleted
  before this change.
- **Validation not run in the harness:** the new rank checks live in
  `EventDefinitions.Validate`, which needs the shard's `ScriptCompiler` (see
  the 2026-12-11 block), so the five-prize cap and the item check on each rank
  were read, not run, outside the shard.

2026-12-12, held prizes survive a later payout (fix):

- **Bug:** `awards.json` held one run per event, and `PayOut` wrote the new run
  over it. So the second payout of the same event deleted the first run's
  awards, and any prize still held for an offline winner was lost with no line
  in the activity log. Nothing caught it earlier because no file had been
  written: the test event was stopped before this change.
- **Fix:** an event's record now holds a list of paid runs
  (`AwardRecord.Runs`), and the payout adds a run. The duplicate guard walks the
  list for the same occurrence start, so a restart still pays nothing twice.
  `Deliver`, `DeliverPending` and `HasHeld` walk every run, so a hold from an
  older run is handed over like a new one. `Prune` trims the record to
  `MaxRuns` (20) and only ever removes a run whose awards are all given, so a
  waiting prize cannot be pruned away. A file in the first shape still loads:
  `Load` turns its flat fields into the one run the event had.
- **Built:** `dotnet build NexusUO.sln` - 0 warnings, 0 errors.
- **Bank box fallback, added the same day:** the first build of the fix held
  the prize as soon as the backpack refused it, which is not what the owner
  asked for. `Place` now tries the backpack, then the bank box, and only then
  holds. Both the payout and the sign-in handover use it, and both messages and
  log lines say when a prize went to the bank.
- **Not run:** no payout has happened, so the multi-run file has not been
  written, a second run has not been paid beside a held prize, and the handover
  from an older run has not been seen. The legacy-shape load was read, not
  tested against a real first-shape file. The bank fallback is built but not
  seen: no winner with a full backpack has been paid in this session.

2026-12-11, pets (step 2 of the donation-event build):

- **Built:** `dotnet build Scripts/Scripts.csproj -v q -o <temp>` - 0 warnings,
  0 errors, to a temporary folder while the shard ran.
- **Round trip checked:** a temporary console harness referenced the built
  assemblies and called `EventDefinitions.ParseDocument` and
  `EventDefinitions.Serialize`. A document with `pets: [{ "type": "Horse",
  "points": 100 }, { "type": "Cat" }]` loaded with two rows, wrote `pets` back
  with the same two rows, and reloaded with `Horse/100` first; the bare `Cat`
  row loaded at one point. A document with no `pets` wrote no `pets` key and kept
  its `rewards` list, so the older shape is untouched.
- **Run, 2026-12-11, through the web API.** The shard's panel accepted the
  first real `donationOnly` document with pet rows. Signed in as `BuffyStaff`
  (Seer), `POST /api/events/save` for `donation-test` - drops `Gold` 1 and
  `Board` 5, prizes `Robe` 10 and `FancyShirt` 100, pets `Horse` 100 and `Cat` 5,
  a `collector` step at `4538,1376,Trammel`, facet Trammel - answered 200 with
  `issues: []`. That is the first time the pet rows passed `IsValidCreature` and
  the 1-1,000,000 price range inside the shard; the harness could not reach
  those checks. `POST /api/events/start?id=donation-test` answered 200 with
  `phase: running` and `stepsFired: 2`, and the activity log reads
  `placed the collector at (4538, 1376, 23) (Trammel)`. The save rewrote `Gold`
  without the default `points: 1`, which is the writer's normal shape.
  **Not run:** no player has opened that collector, so no item, pet, prize or
  refusal has been exercised through it.
- **Outside the shard the validator was not exercised.** `EventDefinitions.Validate`
  needs the shard's assemblies: in a temporary console harness
  `ScriptCompiler.FindTypeByName` throws a `NullReferenceException` on the first
  item check, before the pet rows are reached. So the pet checks - a row that is
  not a creature class or creature definition, a row over 1,000,000 points, an
  eleventh row - were read, not run, in that harness; the API run above put the
  good rows through them. A parse cannot produce a bad price either: `Parse`
  raises any row below 1 to 1.
- **The riding rule is compiled only.** `FindPets` leaves the mount out of the
  list and `CanGive` refuses it with its own line. The rebuilt change still gave
  0 warnings and 0 errors, and the page still bundles; no rider has been refused
  and no mounted pet has been seen missing from the list.
- **Not run:** no pet has been handed over, no confirmation has been answered,
  and no summon or a second player's pet has been refused. Neither pet gump has
  been opened in the client, and the pet block of the panel has not been opened
  in a browser. The archive round trip and the validator were the only checks;
  the delete-and-pay path is compiled, not exercised. What would confirm it:
  author a `donationOnly` event with a pet row, tame and bring that pet, click
  the collector, give the pet, and read the points and the missing follower;
  then try a summon and a pet released to nobody and read the refusal.

2026-12-11, points and prizes (step 1 of the donation-event build):

- **Built:** `dotnet build Scripts/Scripts.csproj -v q -o <temp>` - succeeded, 0
  warnings, 0 errors. The build wrote to a temporary folder, so the running
  shard's binaries were not touched.
- **Round trip checked:** the saved season `Encyclopedia/events/2026-12-09.json`
  (flat `rewards` list, no prizes) was parsed and written again with the built
  assemblies. It keeps its `rewards` array, introduces no `prizes` array, reloads
  with no error, and each reward costs `required` (10). The shape the page sends
  back - the same two prizes at 10 points each - saves and reloads with the same
  prices. A bare-string prize element was dropped by the page's loader; it now
  loads at `required`, the same price the server gives it. The editor's inline
  script was extracted and bundled with `bun build`, so the Collection panel's
  JavaScript parses.
- **Stack total and style split (same build):** `EventCollection.PointsFor`
  multiplies a stackable item by `item.Amount`, and the panel writes one
  collection shape only. Built to a temporary folder: 0 warnings, 0 errors. The
  inline script was extracted and bundled with `bun build`, so the new panel
  code parses. **Not run:** no stack has been handed in and read back at the
  collector, and neither view of the panel was opened in a browser.
- **Not run:** no donation, no prize purchase, no save through the page in a
  browser and no restart. The points flow, the cheapest-prize gate and the
  `prizes` document shape are compiled and parsed, not exercised in play. What
  would confirm them: author an event with `donationOnly`, hand in two different
  items and read the two different point awards, buy a prize and read the balance
  drop by exactly its price, and reload the document to confirm `points` and
  `prizes` survive the page's save.

- **Collections (Treasures-of-Tokuno shape), 2026-12-07.** Built with the shard
  running (`NexusUO.exe` held the binaries), to
  `%LOCALAPPDATA%\Temp\nexusuo-collect-build`: **0 errors**, the 36-warning
  baseline (68 warning lines in the solution-level log, the same duplicate
  reporting the earlier slices show) and no warning from
  `Scripts/Crucible/Frameworks/Events/`. A first attempt failed with two errors
  — `EventEngine` was missing `using Server.Crucible.Frameworks.Prototyping;`,
  which also broke the flow analysis for the built item — and both were fixed
  before the successful build.
- The editor's inline script was extracted and parsed with `bun build`; it
  bundles, so the new Collection panel's JavaScript parses. That is a syntax
  check only; nothing was opened in a browser.
- **The collection is not verified at runtime.** No token has dropped, no
  collector has been placed or double-clicked, no turn-in has been counted, no
  reward has been handed out, and `Saves/Events/collections.json` has not been
  written. The next shard start with these binaries should check: a kill in
  the region drops a token at roughly the configured rate and one outside it
  does not; a lookalike item is refused; the counter survives a restart inside
  the run; a reward arrives once and the counter drops by `required`; and the
  collector is gone when the run stops.
- The facet and region-list scope is build-verified only: `dotnet build` gave 0
  errors, and the editor's inline script bundles. No kill has been rolled against
  a facet-scoped season or a multi-region one, and no document with `map` or
  `regions` has been saved and read back. The picker itself has never been opened
  in a browser: it fetches `/api/spawn/regions` for one facet at a time, cached
  per facet, when a collection is opened or switched on - sequentially for `Any
  facet`, because each lookup walks the whole spawn database on the world thread
  and fanning them out made closed tabs log Kestrel's
  `application never completed`.
- **The activation gate, 2026-12-07.** Build-verified only: `dotnet build
  NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-gate` gave **0 errors**, and the
  page's script block still parses. **Nothing is runtime-verified.** No start has
  been refused for a missing definition, region or class; no forced start has
  been recorded in the log; no scheduled occurrence has been skipped as
  `invalid`. In particular the scheduled path has not been observed at all: it
  creates a finished runtime with `Outcome = "invalid"` so the next tick does
  not retry, and that behaviour - one log line per occurrence, not one per
  second - is the part to watch first when the shard restarts.
- **A collection drop or reward may be a definition or an item class,
  2026-12-07.** Build-verified only: `dotnet build NexusUO.sln -o
  %LOCALAPPDATA%\Temp\nexus-rewards` gave **0 errors** with the shard running, so
  the real output directory was not written. Nothing about the path is
  runtime-verified: no drop has rolled as a class name, no collector gump has
  offered a `Robe` beside a `tot-major-robe`, no class-name reward has been
  handed to a player, no class-name token has been accepted or refused by a
  collector, and the validator has not been seen rejecting a name that is a
  creature (`Orc`) rather than an item. The `allowCrafted` flag is in the same
  state: the checkbox has never been ticked or cleared in a browser, no document
  has been saved with `"allowCrafted": false` or read back, and no crafted item
  has been refused at a collector. The editor's new label and hint text are live on refresh, because
  the page is read per request; the class-name branch itself is compiled into
  `Scripts.dll` and stays inert until the shard is restarted from a rebuild.
- The endpoint's cost is the same walk both caps already pay for: `Describe`
  iterates every definition once and calls `Region.Find` on each. Trammel reports
  389 shapes and 988 unregioned nodes out of 2,571; Tokuno 7 shapes and 427 out of
  its own set, which is the seven named regions the facet has. `default '(none)'`
  is expected: the map's own default region is created with a null name.

- `dotnet build NexusUO.sln` → **0 errors** on every pass of this slice
  (objectives), with no warning coming from `Events/`; built to
  `%LOCALAPPDATA%\Temp\nexusuo-events-build4` because the shard is running and
  the real output directory is locked.
- `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexusuo-registry-build2`
  → **0 errors, 36 warnings** with `EventContentSource` and the delete guards.
- The registry has not run: no `event:` descriptor was contributed, no
  `ref.kind` was reported and no delete was refused.
- The page's script was extracted and parsed with `cscript //E:JScript`; it
  compiles, so it is ES3/ES5-clean and will parse in a browser. That is a syntax
  check only.
- **Not verified at runtime.** No event has been created, saved, started or
  finished on a running shard. Nothing has been clicked in the editor, no API
  route has been called, and the timer has not ticked. `reward` and `gate` are
  unverified in the same way: no item has been handed out and no definition has
  been placed. No objective has been met: no kill has been counted, no visit has
  been detected, and no run has been won, so the finale and the `won` outcome
  have never executed. The next shard start with these binaries should be the
  first real test:

  1. `[Events list` prints zero documents and the console shows
     `[Events] 0 event document(s) loaded`.
  2. Create one in the page, save, confirm `Encyclopedia/events/<id>.json`.
  3. `[Events start <id>` with an `announce` step → every online player sees the
     line; the page's Recent activity shows it.
  4. With a `spawn` step → the node rebuilds; `clear` empties it.
  5. With a `gate` step → the definition appears at the point; `[Events stop`
     removes it, and its serial is gone from `Saves/Events/state.json`.
  6. With a `reward` step → each connected player finds the item in their
     backpack; a stackable item arrives as one stack.
  7. A **scheduled** (non-manual) event left to run out → the console logs
     `run finished` once, and a gate placement is removed without a stop.
  8. Restart inside a run → the console reports resuming, no step fires twice,
     and a stop after the restart still removes a gate placed before it.
  9. With a `slay` objective on a definition's creature → killing one logs
     `objective 1/1 1/1`, the completion line is broadcast, the remaining steps
     run at once, and the run finishes with outcome `won`; killing the same
     creature type from a *different* definition does not count, and a tamed
     copy does not count either.
  10. With a `visit` objective → a player entering the radius (or the region)
      completes it on the next second; a player standing there while the event
      is idle does not; a won run on a repeating document starts fresh on the
      next occurrence instead of staying finished.
  11. With a `quest` objective on a document a character has finished → the
      counter reaches the amount on the next tick and the run is won; a quest
      that is only in progress does not count, and the count still works after
      the finished quest has left the player's log.

This slice was built with `dotnet build NexusUO.sln -o <temp>` → **0 errors**
with the shard running, and the editor's script parses. None of the runtime
checks above have been run for it: the route and the engine both need a
restart, and the old binary is still the one serving the page.

2026-12-12, the automatic save took `Saves/Events` with it (fixed):

- **What happens:** `AutoSave.Save` calls `RunBackup` before the world save, and
  that backup **moves** the whole `Saves/` tree into
  `Backups/Automatic/Most Recent`; the world save then builds a new `Saves/`
  from memory. So `state.json`, `awards.json` and `collections.json` leave the
  live tree at every automatic save (15 minutes here), and the next restart
  finds them only under `Backups/`. Seen at 21:08 local: `Saves/Events/` was
  gone, while `Backups/Automatic/Most Recent/Events/` held the awards file.
- **What it costs:** prizes held for an offline winner are still handed over by
  a running shard, because the record is in memory. A restart after a save then
  loses them, which is the same loss the multi-run fix was written against, from
  a different cause. An unfinished run's state file also leaves the tree, so the
  run does not resume.
- **Why it was not obvious:** a save copies `Saves/` into the backup before it
  writes the new one, so the file is not lost, only moved, and nothing logs a
  word about a folder changing hands. The earlier test looked like "one run
  vanished" because of this, not a broken `Load`.
- **Fixed the way the owner chose:** `AutoSave` now holds `Saves/Events` across
  the swap and copies it back, beside `Saves/Crucible`. The two names live in
  `HeldFolders`, the one-time `heldCrucible` local became a set of moved folders,
  and `HoldAndRestoreTrail` takes the folder's name so its warnings name the
  folder that failed. `content-backups.md` carries the mechanism.
- **Verified end to end at 21:30 local:** a run was started and stopped (so
  `Saves/Events/awards.json` and `state.json` existed), then the shard was
  stopped with a `shutdown.request`, which saves and therefore runs the backup.
  Both files were still in `Saves/Events/` afterwards, `Backups/Automatic/Most
  Recent/Events/` held the same two files, and `Backups/Temp` was empty, so the
  held copy was put back and then cleaned up. The next boot printed
  `[Events] held prizes: 1 event(s), 1 run(s) restored from
  Saves/Events/awards.json.` - the new boot line - which is the first time a run
  record survived a save and a restart.
- **Also confirmed in the same hour:** a record saved by the build after the
  `JsonIgnore` change holds only `Id` and `Runs`, with no empty
  `OccurrenceStartUtc`/`PaidUtc`/`Awards` at the end.

2026-12-12, two ranks paid on a live shard (runtime):

- A run from 02:33:04 UTC and a **Stop** at 02:34:19 paid both ranks:
  `1st prize 'FancyShirt' given to Triberius (50000 pts)` and
  `2nd prize 'Robe' given to Buffy Staff (1000 pts)`. Both winners were online
  and both packs had room, so both are `GivenUtc` with `HeldUtc: null`, and the
  log lines carry no "backpack full" note: no bank-box fallback and no hold on
  this run.
- The record holds **two runs** for the event, the earlier 02:30:15 one with
  `Awards: []` and this one with both awards, and it holds them in one file
  after a save and a restart. That is the multi-run shape working end to end, not
  a reading of the code.
- `/api/agent/awards` returned the same two rows and `status` read
  `"awards":2,"awardsHeld":0`.
- **Not run:** a winner with a full backpack (bank box), a winner with both full
  (hold), and a rank three or more with five prizes named.

2026-12-16, integrity fixes (roadmap phase 1):

- **Changed:** `EventContentSource` now records `collection.topPrizes` item
  definitions as content references, so deleting a top-prize item is blocked
  while an event still names it. `EventDefinitions.Validate` rejects a `visit`
  objective with `amount` above 1, because the runtime completes a visit on the
  first online arrival and ignores the amount. `EventApi.SaveEvent` refuses a
  save with `409` while the event has a live run; stop it first. A hand edit to
  the file on disk is still outside this guard.
- **Checked live, 2026-12-16:** against the running shard over HTTPS,
  signed in as `BuffyStaff` (Seer) with a temporary local session:
  - A `POST /api/events/save` for a temporary event with a `visit` objective at
    `amount: 2` returned HTTP 200, `ok: false`, `error: "Document has errors."`,
    and `error: objective 1 (visit) needs amount 1; a visit is met by one online
    player.` No event file was created.
  - A temporary manual event saved with revision `18afe27509db4c94` was started
    with `POST /api/events/start?id=phase1-running-save`. A save with the same
    revision then returned HTTP 409
    `{"ok":false,"error":"Event is running; stop it before saving it."}`. The
    entry still reported the same revision, and the file hash was unchanged.
    The event was then stopped and deleted through the API.
  - A temporary item definition `phase1-top-prize-item` (revision
    `38609179839f8cc7`) was named only in a temporary event's
    `collection.topPrizes`. `POST /api/proto/delete?id=phase1-top-prize-item`
    with its revision returned HTTP 409
    `{"ok":false,"errors":["Definition is still referenced by: event:phase1-top-prize-ref."]}`,
    and the item file remained. After the event was deleted, the item delete
    returned HTTP 200.
  - All temporary documents, history snapshots, state entry and session were
    removed afterwards. The original two event documents stayed in place.
- **Checked in a browser, 2026-12-16:** opened `/event-engine` as `BuffyStaff`
  (Seer), selected a temporary running event (`phase1-ui-running`) and clicked
  Save. The page's `POST /api/events/save` returned `409`, and the message
  `Event is running; stop it before saving it.` appeared in red above the Save
  button and again in the toolbar note. The event stayed running and its file
  stayed unchanged. The event was then stopped and deleted through the API.
- **Not run:** loading an old document that already carries a visit amount
  above 1. A hand edit to an event JSON file on disk is still not guarded.
- **Browser note:** the local browser rejected the self-signed HTTPS
  certificate. The browser check temporarily ran the shard with
  `Kestrel.RedirectHttpToHttps=False` over plain HTTP, then restored the config
  and restarted the shard.
- **Environment note:** web-session restore was skipped on this build because
  `WorldLock.Acquire()` reads `Core.BaseDirectory` before `Core.Setup` sets
  `Core.Assembly`, which caches `Core.BaseDirectory` as empty and leaves
  `SessionStore.FilePath` empty. The live checks used a temporary fallback in
  `SessionStore.Root` and boot logging, then those changes were reverted before
  the final build. This is separate from the Phase 1 fixes and still needs a
  fix.

2026-12-16, restart and catch-up safety (roadmap phase 2):

- **Changed:** each step carries a stable `id` in the document, plus a `missed`
  rule (`skip` default, or `run`). `EventEngine` tracks fired step ids instead
  of indexes, applies the missed rule on every evaluation when a due step is
  more than five minutes late, and saves state immediately when it skips a
  step. Old state files with `Fired` indexes are mapped to the current
  document's step ids on load; old documents without ids get `step-N`
  fallbacks. `EventRewardHolds` now records `StepId` and falls back to
  `StepIndex` for old holds. The editor adds the **If missed** select and
  preserves or generates step ids.
- **Build:** `dotnet build NexusUO.sln -v q` succeeded with 0 warnings and
  0 errors after the changes.
- **Checked live, 2026-12-16:** against the running shard over HTTPS, signed in
  as `BuffyStaff` (Seer) with a temporary local session:
  - Two invalid saves were refused with `ok: false`: duplicate step ids gave
    `error: step 2 id 'dup' is used more than once.`, and `missed: "later"`
    gave `error: step 1 missed must be 'skip' or 'run'.` No event file was
    created for either.
  - A temporary scheduled event `phase2-missed` with `startUtc` ten minutes in
    the past had three steps at minute 0 and 30. Its first step had no id and no
    `missed` field, its second had `missed: "run"`, and its third had no id.
    The save serialised fallback ids `step-1` and `step-3`, wrote
    `"missed": "run"` only on the second step, and omitted the default
    `missed` on the first. After the next tick the status was running with
    `stepsFired: 2/3`; the activity log showed
    `skipped missed step 1 (step-1, announce at 0m)` and
    `announced: MISSED-RUN-SHOULD-SHOW`. The default-skip announcement and the
    minute-30 step did not run. `Saves/Events/state.json` held
    `"FiredSteps": ["step-1", "late-run"]`.
  - A temporary manual event `phase2-ids` started with `fired-first` at minute
    0, `later-second` at minute 30 and `late-run-restart` at minute 31 with
    `missed: "run"`. After the minute-0 step fired, the shard was stopped with
    `shutdown.request`; its file was hand-edited to insert `inserted-top` at
    minute 60 above `fired-first`, and `phase2-ids`'s saved occurrence start
    was moved back forty minutes to simulate downtime. After restart the status
    was running with `stepsFired: 3/4`; the log showed
    `skipped missed step 3 (later-second, announce at 30m)` and
    `announced: RESTART-RUN-MARKER`. `STABLE-FIRED-MARKER`, `LATER-MARKER` and
    `INSERTED-MARKER` did not run. The state held
    `"FiredSteps": ["fired-first", "later-second", "late-run-restart"]`, so the
    reordered fired step was not replayed.
  - A temporary legacy document `phase2-legacy` with two steps and no ids was
    paired with an old-format state entry (`"Fired": [0]`, `"Primed": true`).
    After restart only `LEGACY-SECOND-MARKER` was announced, the status read
    `stepsFired: 2/2`, and the next state write changed the entry to
    `"FiredSteps": ["step-1", "step-2"]` with no `Fired` field.
  - The two original documents still listed and loaded. `GET
    /api/events/entry?id=2026-12-09` showed fallback `step-1` in its serialized
    entry and only its existing collection note; neither original file was
    saved or changed.
  - A temporary manual event `phase2-hold` with visit objectives and a
    minute-1 reward step `ring-step` for 1 x `ringofthecircle` started while
    `Buffy Staff` stood in the first objective. The run recorded participant
    `Buffy Staff`; the headless client then signed out. The reward step fired
    with the participant offline and the log read
    `rewarded 0 participant(s) with 1 x 'ringofthecircle' (1 held for next
    sign-in)`. `Saves/Events/reward-holds.json` held one row with
    `StepId: "ring-step"`, `StepIndex: 0`, serial 1658 and the event name.
  - **Bug found and fixed by the hold check:** the first restart re-fired a
    reward step by the same `StepId` after moving it from index 0 to index 1,
    but the hold file gained a second row. The state file writes the occurrence
    start to whole seconds, while the hold stored fractional seconds, so the
    occurrence keys did not match. `EventRewardHolds` now truncates the
    occurrence start to whole seconds before comparing and storing it (old
    holds are truncated for the comparison too). `dotnet build NexusUO.sln -v
    q` then succeeded with 0 warnings and 0 errors.
  - After that rebuild, the same test kept one hold row when `ring-step` fired
    again at index 1 with the same occurrence. The file still read
    `StepId: "ring-step"`, `StepIndex: 0`.
  - The same row was then changed to the legacy shape `StepId: ""`,
    `StepIndex: 1`, and `ring-step` was re-fired at index 1. The hold file still
    held one row, so the empty-`StepId` fallback compared the index as
    intended.
  - After those checks, `EventActionKinds.ExecuteReward` was changed so the
    `held` counter rises only when `EventRewardHolds.Hold` returns true. A
    duplicate refused by `StepId` or by the legacy `StepIndex` is no longer
    counted in the `held for next sign-in` log line. `dotnet build NexusUO.sln
    -v q` passed with 0 warnings and 0 errors, and the shard restarted on that
    build.
  - **Live duplicate re-fire on the new build, 2026-12-16:** a temporary manual
    event `phase2-duplog` with visit objectives and a minute-1 reward step
    `ring-step` for 1 x `ringofthecircle` recorded `Buffy Staff` as a
    participant, then fired with the player offline. The log read
    `rewarded 0 participant(s) with 1 x 'ringofthecircle' (1 held for next
    sign-in)`, and `reward-holds.json` held one row with `StepId: "ring-step"`,
    `StepIndex: 0` and `HeldUtc: 2026-12-16T10:38:26.195454Z`.
  - `ring-step` was removed from `FiredSteps` in `Saves/Events/state.json`, the
    shard was stopped and restarted on the same occurrence, and the step fired
    again at 10:38:48Z with the player still offline. The new log line read
    `rewarded 0 participant(s) with 1 x 'ringofthecircle'` with no
    `(1 held for next sign-in)` suffix, while `reward-holds.json` stayed at one
    row with the same `HeldUtc`. This confirms the log count now follows the
    refused duplicate from `EventRewardHolds.Hold`. The temporary event,
    history snapshot, state, hold file and session were removed afterwards.
  - `Buffy Staff` signed in with the headless client. The journal showed
    `Your reward from 'Phase 2 Hold Check' (1 x RingoftheCircle) is in your
    backpack.`, the player's `packItems` rose from 22 to 23, the event log
    showed `held reward 'ringofthecircle' (1) given to Buffy Staff on sign-in`,
    and `reward-holds.json` ended as `Rewards: []`.
  - All temporary documents, history snapshots, `Saves/Events/state.json`,
    `Saves/Events/reward-holds.json` and the session were removed afterwards.
    Audit log lines were left.
- **Checked in local browser preview, 2026-12-16:** opened
  `Server/Crucible/Pages/event-engine.html` as a local preview, clicked **New
  event**, and clicked **Add step**. Both step rows rendered the **If missed**
  select with `Skip if missed` and `Run if missed`, defaulting to `skip`. The
  page had no JavaScript syntax errors; its API calls returned 404 because the
  file was served without the shard.
- **Not run:** the authenticated `/event-engine` page was not opened against
  the shard in a browser this time. The full-backpack and bank-box fallback
  for a held reward was not part of this hold-key check.

2026-12-16, per-player event progress (roadmap phase 3):

- **Changed:** `EventParticipant` now carries `Progress` (one counter per
  objective), `TurnIns` and `TurnInPoints`. `EventEngine` advances the killer's
  slay counter, sets a visitor's or quest finisher's counter to 1, and records
  accepted collector turn-ins through `EventEngine.RecordTurnIn` (replacing
  `RecordParticipant`). `EventStep` gained reward-only `objective` and
  `minProgress` fields with validation and canonical serialization.
  `EventActionKinds.ExecuteReward` filters participants by the chosen
  objective's personal progress and logs an explicit no-eligible message.
  `[Events status`, the command box and `/api/events/` responses show
  per-player progress and turn-ins. The editor adds the two reward fields and
  shows per-player status lines.
- **Fixed during the live check:** `EventEngine.OnMobileDeath` no longer rejects
  a deleted creature. `PrototypeAttachment.Find` reads the attachment from
  `XmlAttach.MobileAttachments` because `XmlAttach.FindAttachment` refuses a
  deleted object. Collection drops read the corpse's map and region because the
  deleted creature has neither. `EventSink.MobileDeath` fires after
  `Mobile.OnDeath` deletes a non-player mobile, so the old check dropped every
  slay kill. The headless client's `0xA2` packet length was corrected from 6 to
  9 bytes so it can log in after a mana update. On review, `0xAF` was also
  corrected from 11 to 13 bytes: `DeathAnimation` sends two serials and a zero,
  so the old length left two zero bytes that the client read as an unknown
  `0x00` packet after a kill.
- **Build:** `dotnet build NexusUO.sln -v q` succeeded with 0 warnings and
  0 errors after the changes.
- **Checked live, 2026-12-16:** against the running shard over HTTPS, signed in
  as `BuffyStaff` (Seer) with a temporary local session:
  - Two invalid saves were refused with `ok: false`: a reward step with
    `objective: 2` on a one-objective event gave `error: step 1 objective must
    be between 1 and 1.`, and `minProgress: 0` gave `error: step 1 minProgress
    must be between 1 and 100.` No event file was created.
  - A temporary manual event `phase3-progress` with two visit objectives
    (`5450,1100,Trammel` and `1000,1000,Trammel`) and three minute-1 reward
    steps (`pay-obj1` objective 1 minProgress 1, `pay-obj2` objective 2
    minProgress 1, `pay-threshold` objective 1 minProgress 2) saved with
    `objective` and `minProgress` serialized only when non-default. While
    `Buffy Staff` stood at the first place, the status showed
    `participants: ["Buffy Staff"]` and `participantProgress` with
    `progress: [1, 0]`, `turnIns: 0`, `turnInPoints: 0`; `Saves/Events/state.json`
    held the same per-player list and run-level `Progress: [1, 0]`.
  - The headless client signed out before minute 1. The three reward steps then
    logged: `rewarded 0 participant(s) with 1 x 'ringofthecircle' for objective
    1 (progress 1+) (1 held for next sign-in)`, `no participants reached
    progress 1 on objective 2, so no 'ringofthecircle' was paid`, and `no
    participants reached progress 2 on objective 1, so no 'ringofthecircle'
    was paid`. `Saves/Events/reward-holds.json` held one row for `pay-obj1`
    and serial 1658.
  - The event was stopped, the shard was stopped and rebuilt, then restarted.
    `Events status phase3-progress` through the token command route returned
    `participants: 1 - Buffy Staff` and `player: Buffy Staff - objectives
    [1, 0], turn-ins 0 (0 points)`, and the state still held the per-player
    progress after the restart.
  - All temporary documents, history snapshots, state, hold file and local
    cookie file were removed afterwards. The original two event documents
    stayed in place.
- **Checked live, 2026-12-16, remaining per-player paths:** against the same
  running shard, signed in as `BuffyStaff` (Seer) with a temporary local
  session:
  - **Slay:** a temporary `phase3-rabbit` definition (base `Rabbit`, 1 HP,
    frozen) was placed by a gate at `5450,1100,Trammel`. `Buffy Staff` used her
    Staff Orb to become a player, then the headless client attacked the rabbit.
    The status showed `outcome: won`, `participants: ["Buffy Staff"]` and
    `participantProgress` with `progress: [1]`, `turnIns: 0`,
    `turnInPoints: 0`; `Saves/Events/state.json` held `Progress: [1]` and
    `Placed: []`; the log held `objective 1/1 1/1: slay 1 x Phase 3 Rabbit`,
    `objectives complete` and `run finished (won)`. The first headless run
    exited on an unknown packet `0x00`; the shard had already recorded the kill.
    After the `0xAF` length fix, a second run passed in 6.0 s with 63 packets
    and no unknown packet.
  - **Quest:** a temporary `phase3-quest` document with a `visit` objective at
    `5450,1100,Trammel` and a `phase3-giver` `PrototypeQuester` were placed by a
    gate. The headless client opened the quester gump, accepted with button 4,
    waited for the visit, opened the gump again and completed with button 6.
    The status showed `outcome: won`, `participants: ["Buffy Staff"]` and
    `participantProgress` with `progress: [1]`; the log held `objective 1/1
    met: finish 'Phase 3 Quest'` and `run finished (won)`. `[PrototypeQuest
    clear phase3-quest` ran, and `[PrototypeQuest state` then said `Buffy Staff
    has no prototype quest history.`
  - **Collector turn-in:** a temporary `phase3-collector` event placed a
    collector at `5450,1100,Trammel` with `ringofthecircle` as a `turnIn` drop,
    `required: 1` and one reward. The headless client used the collector, waited
    for the collector gump, and clicked button 100. The status showed
    `participants: ["Buffy Staff"]` and `participantProgress` with
    `progress: []`, `turnIns: 1`, `turnInPoints: 1`; `Saves/Events/state.json`
    held the same counters; `Saves/Events/collections.json` held
    `phase3-collector` with `TurnedIn: 1` and `Donated: 1`. Deleting the event
    removed that collection row.
  - **Old state:** the shard was stopped and `Saves/Events/state.json` was
    written with one `phase3-oldstate` participant
    `{ "Serial": 1658, "Name": "Buffy Staff" }` and no `Progress`, `TurnIns`
    or `TurnInPoints`. After restart the status showed `participants: ["Buffy
    Staff"]` and `participantProgress` with `progress: [0]`, `turnIns: 0`,
    `turnInPoints: 0`. The file kept the old shape until the event was stopped;
    that save rewrote it with `Progress: [0]`, `TurnIns: 0` and
    `TurnInPoints: 0`.
  - All temporary documents, events, state, collection rows and local cookie
    file were removed afterwards. The original two event documents stayed in
    place.
- **Reward-farm note, 2026-12-17.** `EventDefinitions.Validate` now adds
  `note: repeat is greater than 0, so reward steps can be claimed on every
  repeat.` when `RepeatMinutes > 0` and at least one step is `reward`.
  `event-engine.html` already renders `issues` from the save response, so the note
  shows with the other issues. Built: 0 errors, 0 warnings.
  `GapFixTests.RepeatingEventWithRewardStepGetsANote` passes; no live event was
  saved with a repeating reward after the change.
- **Review fixes, 2026-12-17.** `EventActionKinds.ExecuteReward` now places each
  reward copy with `TryDropItem` in the backpack, then the bank box, and holds
  any remainder instead of discarding it; an online participant with both full
  gets the hold marked tried at once. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; the focused
  `Server.Tests` run -> 77 passed, 0 failed. **Not verified live:** an online
  participant with a full backpack and bank box receiving the rest of a reward
  after making room.
- **Gap fixes, 2026-12-17.** `EventActionKinds.ExecuteReward` now writes pending
  holds for every eligible participant and saves the fired step before it hands
  any item to an online participant; `EventRewardHolds.Deliver` returns the
  number of copies delivered, and `IsHeld` reports a remaining hold.
  `EventAwards.PayOut` now writes the paid run and all unpaid award rows to
  `awards.json` before it places any prize, then writes the delivery stamps; a
  failed first write deletes the built items and leaves the awards pending for
  the tick. `Application/NexusUO.cs` assigns `Core.Assembly` before
  `WorldLock.Acquire()` so the first `Core.BaseDirectory` read does not cache an
  empty path and `SessionStore` resolves its file. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused
  `Server.Tests` run (`GapFixTests`, `MyRunUOTests`, `WebSessionCookieTests`,
  `WebAccessRulesTests`) -> 35 passed, 0 failed; `git diff --check` -> exit 0.
  **Crash simulation, 2026-12-17, on a temp copy:** a copy of `Server/` and
  `Scripts/` was built in `%TEMP%` with temporary crash switches that killed the
  process at the two boundaries; the temp copy's own `Saves/` was used and the
  workspace was untouched. Reward, crash before `SaveState`: `reward-holds.json`
  had one pending row while `state.json` still had `FiredSteps: []`; after
  restart the step re-ran, the log showed `rewarded 0 participant(s) ...` with
  no second hold, and the row was delivered once (`Deliver` returned 1, then 0;
  backpack stayed at one item; hold file empty). Reward, crash after `SaveState`
  before delivery: restart resumed with `1 step(s) already fired`, left the one
  hold, and the same delivery checks passed. Award, crash after the first
  `awards.json` write before placement: restart loaded `[Events] held prizes:
  1 event(s), 1 run(s) restored from Saves/Events/awards.json.`, one unpaid
  award row remained, delivery put one item in the backpack and cleared the
  hold, a second `Deliver` did not add another, and a second `PayOut` for the
  same occurrence left one award row. This was a headless harness, not the
  running shard: no browser, no real network client and no live `NexusUO.exe`;
  the reward was delivered by calling the same `Deliver` path sign-in uses, not
  through a connected `NetState`. **Still not verified live:** the boot line
  `web session(s) restored from ...` after a real shard restart, and the item
  handover to a genuinely connected client.
- **Hook start, 2026-12-19.** `EventEngine.TryStartFromHook` was added for the
  invasion arrival hook; it passes the same validation gate and logs
  `started by invasion '<node>' arrival`. `EventCompositionTests.HookStartRecordsItsSourceAndStops`
  covers the hook start log, and the focused `GapFixTests` plus
  `EventCompositionTests` run passed 22 of 22. The arrival hook checks
  `EventEngine.IsRunning` and leaves a live run alone, the same rule as a `run`
  step; that skip was checked by build and focused tests, not in a live run.
- **Event composition step, 2026-12-18.** `run` starts a named event through
  `EventEngine.TryStartFromEvent`, the validator requires an existing target
  and refuses a self-reference, and `EventContentSource` adds an
  `event:<id>` reference so the delete guard protects the target. The editor
  shows an event-id input for a `run` step and offers event ids from the
  catalog. Built with the shard stopped: `dotnet build NexusUO.sln -v q` ->
  0 warnings, 0 errors; full `Server.Tests` run -> 149 passed, 0 failed, 0
  skipped. `git -c core.whitespace=cr-at-eol diff --check` -> exit 0.
- **Live `run` step, 2026-12-18, on the running shard.** Two temporary
  documents were added to `Encyclopedia/events/`: `run-step-live-parent` had
  two `run` steps at minute 0, both aimed at `run-step-live-child`; the child
  had one minute-0 `announce`. Started the parent with the agent bridge
  (`Events start run-step-live-parent`). The log, newest first, showed the
  parent `manual start`, the child `started by event 'run-step-live-parent'`,
  the child `announced: Run step live check: child event started.`, the first
  parent step `started event 'run-step-live-child'`, and the second parent
  step `event 'run-step-live-child' not started: it is already running.`
  Status showed both running: parent 2/2 steps fired, child 1/1. Stopped the
  parent: parent finished with outcome `stopped`, child stayed `running` with
  1/1. Then stopped the child. Both temporary documents were deleted, the
  event list returned to the two tracked documents, and `Saves/Events/state.json`
  was reset to `{"Events": []}` because the deleted documents' finished rows
  stay on disk until the next state save.
- **Editor run-step input and delete guard, 2026-12-18, on a temporary world
  copy.** The live shard was stopped and a copy was started at
  `%LOCALAPPDATA%\Temp\nexusuo-run-editor-check` from the built runtime files,
  `Config`, `Data`, `Encyclopedia`, `Spawns`, `Server/Crucible/Pages` and
  `Saves` without `Accounts`; in the copy `HttpsPort=0`, game port 2594, agent
  off and auto-save off. Two temporary event documents were added:
  `run-check-parent` had an `announce` step and a `run` step aimed at
  `run-check-child`; the child had one `announce` step. A disposable Owner
  account `RunTester` was created through the console's first-start prompt and
  signed in at `http://127.0.0.1:5000/login` in an incognito browser tab. On
  `/event-engine`, opening `Run Check Parent` showed two step rows: the
  `announce` row hid its event-id input (hidden, not visible), and the `run`
  row showed its event-id input (`placeholder` `event id to start`,
  `list="evEventList"`, visible, value `run-check-child`); the datalist held
  `run-check-child`, `run-check-parent`, `2026-12-09` and `top-prize-test`.
  Changing the first row's kind select from `announce` to `run` made its
  event-id input visible as well. With `Run Check Child` open, pressing Delete
  sent `POST /api/events/delete?id=run-check-child` and the server answered
  `409`; the page's note showed `Event is still referenced by:
  event:run-check-parent.` and the child's file stayed on disk. A curl call
  with the session cookie and CSRF token got the same `409` body
  `{"ok":false,"error":"Event is still referenced by: event:run-check-parent."}`.
  The preview tool's coordinate clicks did not fire the page's buttons in this
  run; the same DOM `click()` handlers were invoked from the browser tab, and
  the network log still showed the real `/api/events/delete` request. The copy
  was stopped with `shutdown.request` and deleted, and the live shard was
  restarted on the workspace world (`1 web session(s) restored`, 2 event
  documents, 0 running).
- **Start now button id fix, 2026-12-18.** The schedule input and the
  Start now button both used `id="evStart"`, so `el("evStart")` returned the
  input and the click listener never reached the button. The button is now
  `evStartNow` and the listener binds to it; the input keeps `evStart`. Checked
  that the page has no duplicate `id` values and that the page is read per
  request, so no build or restart is needed. Not checked in a signed-in
  browser.
- **Event-owned spawner step, 2026-12-18.** `spawner` added to
  `EventActionKinds` with `EventEngine` cleanup and state persistence. Built
  with `dotnet build NexusUO.sln` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventRunStepTests"`
  -> 13 passed, 0 failed. Live: shard stopped with `shutdown.request`, built and
  started again; `trinsic-invasion` saved with a `spawner` step (`trinsic-invader`,
  15, `1808,2781,Trammel`) and its log showed `placed spawner
  'evt-trinsic-invasion-s2': 15 x 'trinsic-invader' at (1808, 2781, 0)
  (Trammel)`; `Spawns/all_spawns.json` held that node with Radius 12, MinDelay
  00:00:30, MaxDelay 00:01:00 and MinCount = MaxCount = CurrentCount = 15. A
  temporary `spawner-probe` event with one `meer-peacekeeper` spawner was started:
  `/api/spawn/nodes?map=Felucca` listed `evt-spawner-probe-s1`; stop logged
  `stop removed 1 event spawner(s)` and the node was gone from the node list at
  once and from `Spawns/all_spawns.json` after the save. The temporary event was
  deleted and its state entry left no trace. The earlier `shadowlords-return`
  spawner test was stopped with the same log line and the node disappeared; the
  event was put back on its `gate` step after `shadowlord-champion` reported
  `Definition 'shadowlord-champion' is unique and already exists in the world
  (serial 0x178)`. The old permanent node
  `51897e06-306a-4faf-a32a-2f11e119bbfb` was deleted through
  `/api/spawn/node/delete` and `Spawns/all_spawns.json` no longer contains it.
  Not checked live: end-by-duration cleanup, disable cleanup, and in-game
  creature removal; only stop cleanup, document validation, build and the
  focused tests were run.
- **Pet and summon kill credit, 2026-12-18.** `EventEngine.PlayerBehind` used
  to accept only a player or a controlled pet, so a kill by an uncontrolled
  summon (which names its caster in `SummonMaster`, not `ControlMaster`)
  earned no slay progress and rolled no collection drop. It now follows
  `Controlled`/`ControlMaster` and `Summoned`/`SummonMaster` up to a chain
  limit of 8 and returns the player at the end. Built with `dotnet build
  NexusUO.sln` -> 0 warnings, 0 errors; focused tests `dotnet test
  Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventRunStepTests"`
  -> 13 passed, 0 failed. The shard was stopped with `shutdown.request`,
  rebuilt, and started again. Not checked live: no player has yet killed a
  creature with a controlled pet or a summon and observed the drop or slay
  progress.
- **Wait step, 2026-12-19.** Added action kind `wait` (`ExecuteWait`). A due
  wait step with a running target sets `EventRuntime.WaitingFor`, saves it to
  `Saves/Events/state.json`, logs `waiting for event '<id>'`, and returns from
  `Evaluate` before later steps. When the target stops, the wait step fires
  even past the missed-step grace and later steps resume. Status shows
  `waiting for: <id>` in `EventCommands`, the agent bridge and the editor page.
  A wait step is skipped in a won finale. Validation, the catalog and the
  content reference use `NeedsEvent`; the editor hint and event-id placeholder
  now name wait. New tests in `Server.Tests/EventCompositionTests.cs` cover a
  paused timeline that resumes after the child stops, plus wait self-reference,
  missing target and round trip. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests|FullyQualifiedName~EventStopStepTests|FullyQualifiedName~EventCompositionTests"`
  -> 35 passed, 0 failed. On the live shard, temporary events
  `p15-wait-parent` (30 minutes; `run` child, `wait` child and an announce at
  minute 0) and `p15-wait-child` (30 minutes, one announce) were started with
  the agent bridge. After start the parent read `phase: running`, `steps fired:
  1/3` (the wait step does not count until it fires), `waiting for:
  p15-wait-child`, and the child read `phase: running`, `steps fired: 1/1`; the
  log ended with `waiting for event 'p15-wait-child'` and no announce yet.
  `Events stop p15-wait-child` made the parent read `steps fired: 3/3` with no
  waiting line; the log showed `event 'p15-wait-child' is not running; wait
  ended.` then `announced: P1-5 wait released.`. The temporary documents and
  their `state.json` rows were removed and the shard was restarted. **Not
  verified live:** restart while waiting, a wait step skipped in a won finale,
  the editor page, and the in-game `[Events status` line (the agent status line
  was checked).
- **Save-time event cycle refusal, 2026-12-19.** `EventDefinitions.Validate`
  now calls `ValidateEventCycles`: for every step whose kind has `NeedsEvent`
  (`run` or `stop`), it walks loaded event documents through their event
  references and reports `error: step N (kind) makes an event cycle: a -> b ->
  a.` when the chain returns to the document being validated. This makes
  `EventDefinitions.Save` (and the `/api/events/save` path that calls it)
  refuse the save, and the activation gate refuses a hand-edited cyclic
  document. The editor hint and both event docs now state that event cycles are
  refused. New tests in `Server.Tests/EventCompositionTests.cs` cover a
  two-event run cycle, a three-event run cycle, a `stop` step that closes a
  cycle, and an acyclic run chain. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests|FullyQualifiedName~EventStopStepTests|FullyQualifiedName~EventCompositionTests"`
  -> 33 passed, 0 failed. On the live shard, temporary hand-written pair
  `p15-cycle-a` and `p15-cycle-b` (each `run` the other) was loaded with
  `Events reload`. `Events status p15-cycle-a` showed `error: step 1 (run)
  makes an event cycle: p15-cycle-a -> p15-cycle-b -> p15-cycle-a.`; `Events
  start` refused both events with 1 validation error and started neither.
  The temporary documents were removed and `Events reload` returned 5
  documents; no state row was created. The editor was not opened and no
  `/api/events/save` request was sent live; save refusal is covered by the
  tests that call `EventDefinitions.Save`.
- **Parent ending stops its sub-events, 2026-12-19.** `EventEngine.Finish` now
  always calls `StopChildren`; before, only `disabled` and `failed` did, while
  `expired` and `won` cleared `Children` and left the children running. The
  action summary, editor hint and both event docs now say every parent ending
  stops a child. New `Server.Tests/EventCompositionTests.cs` starts a parent
  with a `run` step to an empty child and invokes `Finish` for `expired` and
  `won`; it asserts the child is not running, its outcome is `stopped`, and the
  parent's `Children` list is empty. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests|FullyQualifiedName~EventStopStepTests|FullyQualifiedName~EventCompositionTests"`
  -> 29 passed, 0 failed. On the live shard:
  - Temporary scheduled event `p15-end-parent` (1 minute, `run`
    `p15-end-child` at minute 0, start time 45 seconds in the past) started its
    child (`phase: running`). When the parent expired, the parent read
    `phase: finished`, `outcome: expired`; the child read `phase: finished`,
    `outcome: stopped`; the log showed `stopped sub-event 'p15-end-child'` and
    `run finished (expired)`.
  - Temporary manual event `p15-win-parent` (30 minutes, visit objective at
    `5283,1186,Trammel`, `run` `p15-win-child` at minute 0) started its child.
    Buffy Staff signed in at `5283,1186,0` with the headless probe. The parent
    won (`phase: finished`, `outcome: won`), the child read `outcome: stopped`,
    and the log showed `stopped sub-event 'p15-win-child'` and
    `run finished (won)`.

  The temporary documents and their `state.json` rows were removed and the
  shard was restarted. The editor hint was read in the file, not viewed in a
  browser.
- **Collector proximity greeting and gump close, 2026-12-19.** `EventCollector`
  now matches the ToT minister's proximity behavior, while its gumps already
  use the same `BaseImageTileButtonsGump` layout. `OnMovement` greets at 3
  tiles with the same 16-Z band and opens `CollectionTurnInGump` when
  `FindRedeemable` has buttons and no collector gump is open; leaving 7 tiles
  closes `CollectionTurnInGump`, `CollectionRewardGump` and `CollectionPetGump`.
  `Open` now shares `Greet`. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests|FullyQualifiedName~EventStopStepTests"`
  -> 27 passed, 0 failed. The shard was restarted on the new build.
  **Live check with the headless client, 2026-12-19:** a temporary event
  `p15-verify` placed a collector at `5456,1100` on Trammel. Buffy Staff
  (Seer) walked from `5450,1100` carrying one temporary `FancyShirt`.
  - At `5452,1100` (4 tiles away) no gump arrived.
  - Walking to `5453,1100` (3 tiles) spoke
    `Bring me FancyShirt and I will give you points toward a prize. The cheapest is 10.`
    and opened the turn-in gump (type `0xDAB23038`) with the title
    `Turn in: FancyShirt - you have 0 points` and buttons `0` and `100`.
  - Walking to `5448,1100` (8 tiles) sent a close-gump packet (`0xBF`
    subcommand `0x04`) for type `0xDAB23038`.
  - Walking back to `5453,1100` opened the same turn-in gump again. Pressing
    tile `100` gave `That is worth 10 points. You have 10.`, the refreshed gump
    showed `Spend 10 points`, and pressing that tile opened the reward gump
    (type `0x9C60A0B7`) with `Spend points - you have 10 points`, `Robe (10 pts)`
    and buttons `0` and `100`.
  - Walking to `5448,1100` sent a close-gump packet for type `0x9C60A0B7`.
  - Re-entering with 10 points and no item spoke
    `You have 10 points. The cheapest prize is 10.` and opened the turn-in list
    with only the `Spend 10 points` tile.

  A temporary headless harness read the raw packets; the game-client GUI was
  not viewed. The temporary event, its `state.json` row and its
  `collections.json` row were removed, Buffy Staff was returned to
  `5283,1186,0`, and her pack returned to its 15 items. The shard was
  restarted after the cleanup.
- **Stop step, 2026-12-19.** Added action kind `stop` (`ExecuteStop`) that
  calls `EventEngine.TryStop` for another event, logs a message for a missing,
  non-running or self target, and removes the target id from `Children` when it
  was this run's child. Validation and `EventContentSource` use `NeedsEvent`.
  The editor placeholder and hint were updated. The user doc cleanup wording
  was corrected to separate plain `spawn` nodes (not despawned on natural end,
  fail or disable) from gates, collectors and `Place a spawner` nodes. New
  `Server.Tests/EventStopStepTests.cs` adds 8 tests. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused
  tests `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests|FullyQualifiedName~EventStopStepTests"`
  -> 27 passed, 0 failed. On the live shard, temporary events `p15-stop-parent`
  (`run` then `stop` of `p15-stop-child` at minute 0, later announce) and
  `p15-stop-child` (one `announce`) were started with the agent bridge. The
  parent stayed `phase: running`, `steps fired: 2/3`; the child became `phase:
  finished`, `outcome: stopped`. The log showed `started event
  'p15-stop-child'`, the child `stopped`, and the parent `stopped event
  'p15-stop-child'`; `Saves/Events/state.json` held `Children: []` on the
  parent and `Outcome: stopped` on the child. Temporary documents and state
  rows were removed and the shard was restarted. **Not verified live:** a stop
  step inside a won finale, stopping an unrelated running event by id, and the
  editor field in a browser.
- **Fail step, 2026-12-19.** Added action kind `fail` (`ExecuteFail`), which
  sets `EventActionContext.FailureRequested`; `FireStep` sees the flag and calls
  `Finish` with outcome `failed`; `Evaluate` returns at once so later steps in
  the same tick do not fire, and `Complete` skips fail steps in a won finale.
  `EventActionKind.OptionalText` adds optional broadcast text to the catalog and
  the editor text field, with the 1000-character validator limit. `Finish`
  treats `failed` like `disabled` for sub-events (`StopChildren`). New
  `Server.Tests/EventFailStepTests.cs` covers optional text, the length limit,
  round trip and the failure flag. Built with the shard stopped:
  `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests|FullyQualifiedName~EventFailStepTests"`
  -> 19 passed, 0 failed. On the live shard, temporary event `p15-fail-probe`
  (manual, 30 minutes, `fail` with text at minute 0 and an `announce` after it
  at minute 0) was started with the agent bridge. Its status showed `phase:
  finished`, `steps fired: 1/2`, `outcome: failed`; the log showed `announced
  and failed: P1-5 failure probe: the gate is lost.` then `run finished
  (failed)`, and the later announce did not run. `Saves/Events/state.json` held
  `"Outcome": "failed"` with `FiredSteps: ["s1"]`. The temporary document and
  its state row were removed and the shard was restarted. **Not verified
  live:** a fail step skipped by a won finale, the editor's optional text
  field in a browser, and the text-less fail line.
- **Sub-event stop cleanup, 2026-12-19.** `run` steps now record started
  children in `EventRuntime.Children` (`Children` in `Saves/Events/state.json`),
  and   `StopChildren` stops a still-running child from every parent ending: stop,
  disable, restart, delete, fail, expiry and win. The editor hint and the
  action summary say so.
  `EventRunStepTests` gained `RunContextTracksAChildOnce`. Built with the shard
  stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors; focused tests
  `dotnet test Server.Tests/Server.Tests.csproj --no-build --filter
  "FullyQualifiedName~EventRunStepTests|FullyQualifiedName~EventSpawnerTests"`
  -> 14 passed, 0 failed. On the live shard, temporary events
  `p15-cancel-parent` (`run` at minute 0 to `p15-cancel-child`) and
  `p15-cancel-child` (one `announce`) were started with the agent bridge. After
  start both were `phase: running` (parent 1/2 steps, child 1/1) and
  `Saves/Events/state.json` held `"Children": ["p15-cancel-child"]` on the
  parent. `Events stop p15-cancel-parent` logged `stopped sub-event
  'p15-cancel-child'` on the parent and   `stopped` on both runs (the child first,
  then the parent); both statuses then read `phase: finished` with `outcome:
  stopped`. The temporary documents and their state rows were removed and the
  shard was restarted. **Not verified live:** disable, restart, delete, fail
  and the natural expiry/win path (they call the same `StopChildren` helper).
- **Not run:** the authenticated editor page in a browser, and a collection kill
  drop with a facet or region scope after the death-handler change. The editor
  fields and status lines were read in code and built, not exercised at run
  time; the corpse map/region path was built, not exercised.
- **2026-12-19, sequence step, wait expiry and spawner options (code and tests
  changed, not yet built or run when this block was written):** `sequence` is a
  new kind with an `events` list in the document, validation, cycle check,
  content references and editor field; a run paused on `wait` or `sequence`
  ends as `expired` at `durationMinutes`; a `spawner` step accepts `radius`,
  `minRespawnSeconds` and `maxRespawnSeconds`. New `Server.Tests/EventGapTests.cs`
  covers wait expiry, ordered sequence start and its saved position, sequence
  validation, round trip and references, a sequence cycle refusal, and spawner
  option round trip and validation. The shared build and focused test run
  happen after this edit; the live shard was not exercised for any of these.
  **Not verified:** the browser editor fields for sequence/options, a live
  `sequence` run across a real restart, and a spawner node created with a
  custom radius and respawn delay.

- **Unconfirmed reward lock, 2026-12-19 - not yet built or tested.**
  `Server/RewardHoldLock.cs` keeps the serials of reward items placed by
  `EventRewardHolds.Deliver`, `EventAwards.PayOut` and `EventAwards.Deliver`
  until the next successful world save. `Item.CheckLift`/`CheckEquip`/
  `StackWith`/`OnDropped*`/`DropToItem`/`DropToWorld`, `Mobile.Use`/`Lift`/
  `CheckTrade`, `PlayerMobile.CheckTrade` and `Container.TryDropItem` refuse a
  locked item and show `Your event reward is not confirmed yet. Wait for the
  next world save.`; containers also skip a locked stack and refuse to drop
  onto a locked item. `FinalizeSavedWorld` unlocks after the save; the
  failed-ledger and startup rollback paths unlock as they delete the item. The
  lock is memory only. New `Server.Tests/RewardLockTests.cs` checks the lock on
  lift, equip, trade and stacking and the new item double-click event. **Build,
  tests and a live run are still to be done.**

## Known gaps and the next step

- **Event composition has a list-of-events step, but no shared participants.**
  A `run` step starts another event, a `wait` step pauses later steps until it
  stops, a `stop` step stops one that is running, a `sequence` step is one row
  holding an ordered list of event ids and starts each target after the
  previous one stops (`SequencePositions` keeps the place across a restart),
  and the content registry protects every named target from deletion. Every
  ending of a parent stops the children that parent and its sequence started.
  A reference cycle between event steps, including a sequence list, is refused
  at save time; a forced start of a hand-edited cyclic document still breaks at
  run time when a target is already running. There is still no shared
  participant list between parent and child.
- **An unconfirmed reward item is locked, with a few paths still open.**
  **Closed 2026-12-19:** items placed by `EventRewardHolds.Deliver`,
  `EventAwards.PayOut` and `EventAwards.Deliver` are locked in `RewardHoldLock`
  until the next successful world save finalizes their marker. The lock is
  checked in `Item.CheckLift`/`CheckEquip`/`StackWith`/`OnDropped*`/`DropToItem`/
  `DropToWorld`, `Mobile.Use`/`Lift`/`CheckTrade`, `PlayerMobile.CheckTrade` and
  `Container.TryDropItem`, and a locked item cannot be moved, dropped, stored,
  traded, equipped, merged, used or consumed; rollback still deletes it. It is
  memory only, so a restart clears it and the ledger deletes the item as before.
  Still open: a script or GM command that calls `MoveToWorld` directly, and
  context-menu actions that bypass `Mobile.Use`, are not blocked. The item has
  no visible locked state; only the refusal message shows it.
- **Per-player progress is objective contribution only.** A participant's
  counters record kills, visits, finished quests and collection turn-ins in
  this run. There is no accept step, completion flag, cooldown, quest-log
  entry or per-player reward amount; a `reward` step can filter by one
  objective's minimum progress but still pays the same item and amount to
  every eligible participant.
- **`obtain` and `deliver` stay in the quest framework.** They need an
  inventory receipt and an NPC to hand it to. A slay is counted for any
  player's kill, not only for players who joined the event, and a slay cannot
  be scoped to a region.
- **A `quest` objective counts everyone online who finished it**, not only the
  players who did it during this run. That is deliberate — it is how an event
  follows a quest line — but it means a long-finished repeatable quest still
  counts. A `doneOnce` quest, or a chain step written for the occasion, is the
  way to make the event the only way in.
- **Failure is a timeline step only.** A `fail` step ends a run early as
  `failed`, separate from `expired`, but it fires by time alone: there is no
  condition such as "fail if a creature dies", no per-objective timer and no
  branching on success or failure.
- **A gate places one entity; a spawner places a group.** A `spawner` step
  creates an event-owned node for one definition and count. Since 2026-12-19
  the step takes optional `radius` (1-30, default 12) and
  `minRespawnSeconds`/`maxRespawnSeconds` (set together, 5-3600, default
  30-60); the editor exposes both rows for spawner steps. The author still
  cannot mix several definitions in one step; a mixed group still needs a
  normal spawn node and a `spawn` step, which stays in the spawn database after
  the event. A `spawner` step for a definition with
  `"unique": true` cannot place a copy while `UniqueSpawns` already has one in
  the world: the node stays at 0 of the count and the log reports the unique
  conflict, as a `gate` step does. `shadowlords-return` keeps its `gate` step
  for that reason; no existing event carries a working spawner for a unique
  creature.
- **A changed reward step id resets the repeat payout cap.** A repeating
  document counts paid occurrences per event and step id against
  `rewardRepeatLimit`. Editing or removing a reward step id makes it look new
  to the payout ledger, so the cap starts again for that step. A limit-0 step
  writes no ledger rows, so it has no stored cap to reset. The validation note
  stays advisory and does not block saving.
- **Hand edits during a run are still not guarded.** Web saves and history
  restores are refused while the run is live, but a direct edit to the file on
  disk is not. Step ids keep an already-fired step from shifting when steps
  above it are inserted or reordered; however, changing or removing a step's id
  makes it look new, and adding a historical step can fire it if its missed
  rule allows. The five-minute missed grace is global, not configurable per
  step; the per-step field only chooses skip or run.
- ~~**A manual run waiting on a `wait` step never expires.**~~ **Closed
  2026-12-19:** `Evaluate` checks the elapsed time before returning on a `wait`
  or `sequence` pause and calls `Finish(..., "expired")`, so the run ends on
  its clock and stops its children. `EventGapTests` covers a manual run paused
  on `wait`; the same code path now covers a sequence pause.
- **Conditions are run-level, not step-level.** A step always runs when its
  minute arrives; there is no "only if players are online" on an individual
  step and no branching, only the run's own objectives deciding whether it was
  won.
- **One-second tick regardless of document count.** Fine for tens of documents;
  a coarse tick with per-event wake-up times is the fix if this ever grows.
- **No log persistence.** Activity is an in-memory ring (200 entries) plus the
  console; a restart loses it.
- **Collection drop limits are flat and per event.** The cooldown and daily
  cap are per character and per event, count every dropped item including
  keepable loot, and reset at UTC midnight. Luck scaling and a shared
  account-wide limit are not implemented.
- **A given pet is gone for good.** There is no receipt and no way back: the
  confirmation is the only warning, and a player who confirms a bonded pet loses
  it. Holding the pet in a stable instead of deleting it would be a kinder
  variant, and the row price would then be the only cost.
- **A pet row is matched by exact type.** A `Horse` row does not take a
  `WarHorse`, so a line of noble steeds needs one row per class; a definition
  row is the way to name a whole authored breed.
- **Keepable drops leave no ledger entry.** They are never counted, so the only
  record that one fell is the activity log line the death handler writes.
- **The collector counts only its own season.** Counts are keyed by event id,
  so two seasons running at once each need their own collector and their own
  tokens; there is no shared wallet.
- **Turn-ins are recorded per player in run state and status, but not in the
  activity log.** The ledger holds a number, so which characters are close to
  a reward, and who earned one, is visible in status and state rather than in
  the log.
- **The collector has no context menu entry.** It opens on approach like the
  stock ToT minister, closes on walking away, and still opens on double-click.
- **Times are UTC in the document and local in the editor input**, converted in
  the browser. The page shows the run's UTC timestamps as-is, which is correct
  but reads oddly next to a local input.
- **A region name is matched by name, not by facet.** `Region.IsPartOf` compares
  names, so `"regions": ["Moongates"]` without a `map` matches the Moongates
  region on every facet that has one. Bounding a season to one facet is `map`'s
  job; the validator cannot tell the two apart because both names are valid.
- **Unnamed regions cannot be targeted.** 29 Trammel regions have geometry but no
  `name` attribute, so they are not offered by the picker and cannot be listed in
  a document; a season covering one is scoped by facet instead.
- **The picker's facet list is fixed** to the six playable facets in
  `event-engine.html`; a new map needs that list and the spawn API's `MapNames`
  updated together.
- **Next step:** decide whether to build full per-player task state (accept,
  complete, cooldown, quest-log entry) or keep the shared-activity boundary and
  add the remaining quest themes as Quest Engine objective kinds or compiled
  scripts.


## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
