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

It runs six kinds — `announce`, `spawn`, `clear`, `gate`, `collector`, `reward` —
which is enough for the shape the page always described: warn the players, open
the spawn group, put the boss in the world, place the token collector, hand out
the prize, close it again. `EventActionKinds._all` is the list; `collector` was
added with the Treasures-style season and is offered by the page's dropdown even
where the surrounding prose still says five.

A document can also carry a **collection**: a Treasures-of-Tokuno shaped
season where kills drop a token item and an NPC the run places takes the
tokens for a reward. It is the third piece of a data-driven event — a
timeline, a success condition, and a hunt that pays out while it lasts.

A document can also carry **objectives**: kill the general, get the players to
the gate, or have them finish a quest first. The objectives are the success condition and the clock is the
deadline, so an invasion can be won at minute 20 instead of merely running out
at minute 120. Objectives are the second half of the original mock's
objectives/success shape; participation-based rewards are still ahead.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Events/EventDefinition.cs` | `EventStep`, `EventDefinition`, the loader/validator/serializer `EventDefinitions` |
| `Scripts/Crucible/Frameworks/Events/EventActionKinds.cs` | The action vocabulary: `EventActionKind` and the `EventActionKinds` table |
| `Scripts/Crucible/Frameworks/Events/EventObjective.cs` | The objective model: `EventObjective` (slay, visit, quest) and the `EventObjectiveKinds` table |
| `Scripts/Crucible/Frameworks/Events/EventEngine.cs` | Schedule evaluation, step firing, catch-up, run state, activity log |
| `Scripts/Crucible/Frameworks/Events/EventApi.cs` | `/api/events/` routes (`IKestrelApi`) |
| `Server/Crucible/Core/ContentAudit.cs` | Revision tokens, previous-version snapshots and the audit line for every event save |
| `Scripts/Crucible/Frameworks/Events/EventContentSource.cs` | Contributes the document and its references to `ContentRegistry` (`event:` descriptors) |
| `Scripts/Crucible/Frameworks/Events/EventCollection.cs` | The collection block: the drops (`EventCollectionDrop`: item, per-drop chance, turn-in flag), the facet and region list that scope the season, reward price and rewards, plus the drop-matching rule |
| `Scripts/Crucible/Frameworks/Events/EventCollector.cs` | The collector NPC and its turn-in and reward gumps |
| `Scripts/Crucible/Frameworks/Events/EventCollectionState.cs` | Per-character, per-event turn-in counts in `Saves/Events/collections.json` |
| `Scripts/Crucible/Frameworks/Events/EventCommands.cs` | `[Events list\|status\|start\|stop\|reload` |
| `Server/Crucible/Pages/event-engine.html` | The editor page (`/event-engine`) |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | Access gate: page and API sit at `WebSessions.LabMinimumAccess` (Seer) |
| `Encyclopedia/events/<id>.json` | The documents (content data, git-ignored) |
| `Saves/Events/state.json` | Which run is in progress, which steps already fired, objective progress, outcome, and the serials it placed |

## Save protection

Every save and delete goes through `ContentAudit`. `GET /api/events/entry`
returns a `revision` field and an `X-Content-Revision` header (a hash of the
file bytes); the editor sends the token back as `X-Content-Revision`, and a
missing or stale token is refused with `409` and the current token. The
previous file is copied to `Saves/Crucible/history/event/<id>/` before the
write. See `content-audit.md`.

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
    { "atMinutes": 0,   "kind": "announce", "text": "The orcs are marching on Britain!" },
    { "atMinutes": 0,   "kind": "spawn",    "node": "orc-camp" },
    { "atMinutes": 0,   "kind": "gate",     "item": "orcishnecromancer", "where": "1400,1700,Trammel" },
    { "atMinutes": 90,  "kind": "announce", "text": "The orcs are falling back." },
    { "atMinutes": 120, "kind": "clear",    "node": "orc-camp" },
    { "atMinutes": 120, "kind": "reward",   "item": "ringofthecircle", "amount": 1 }
  ]
}
```

- `startUtc` absent means **manual only**: the document never runs by itself,
  and `[Events start` or the page's Start now button begins it.
- `repeatMinutes` > 0 re-runs the timeline every
  `durationMinutes + repeatMinutes`, which turns a document into a daily or
  weekly fixture without a second concept.
- `atMinutes` is relative to the start of the run, not to the previous step.
- `item` names an Encyclopedia definition, `amount` is how many each player
  receives (1–100, written only when it is not 1), and `where` is a location
  as `"x,y"` or `"x,y,map"` with Felucca as the default facet. A step carries
  all four fields whatever its kind; the kind decides which of them it needs
  and the validator says so.
- `objectives` is optional and absent means "the clock decides". `complete`
  is a line broadcast when the last objective is met; empty means only the
  console and the activity log record it.
- An objective uses the quest document's field names: `kind` is `slay`,
  `visit` or `quest`; a slay names a creature `definition` (or a compiled
  `type`) and an `amount`; a visit names a `region` or a `location` with a
  `radius`; a quest names a quest document `quest` and an `amount` of players.
  `name` is an optional display override.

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
has passed and whose index is not in the run's fired set. Fired indexes are
written to `Saves/Events/state.json` immediately, so a restart inside a run
does not re-announce what already happened.

The first evaluation of a **new** occurrence is the catch-up pass: a step that
is already more than `GraceMinutes` (5) stale is marked fired without being
executed. A shard that was down for forty minutes of a two-hour invasion
recovers the run without replaying forty minutes of messages; a step that came
due in the last five minutes still runs.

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
| `visit` | `region` or `location` + `radius` | any online player is there |
| `quest` | quest document `quest`, `amount` | that many online players have finished it |

`EventObjectiveKinds.All` is the vocabulary the validator, the runtime and
`/api/events/catalog` all read, the same shape as the step table.

Kills are pushed: `EventEngine.Initialize` subscribes `EventSink.MobileDeath`
and counts a death only when the dead mobile is a `BaseCreature`, the killer
is a player (or a pet whose control master is one), and the run is inside its
window. A `slay` by **definition** compares the `PrototypeAttachment` the
spawner stamps on definition-backed creatures, so "kill the Orcish
Necromancer" cannot be satisfied by any other creature on the same base type;
a `slay` by **type** uses `IsInstanceOfType`, so it counts subclasses. Tamed
and summoned copies never count, the same rule the quest objectives use.

Arrivals are polled once a second, and only for a document that has visit
objectives and a run that is inside its window. Movement is not pushed because
no global event carries a player's step cheaply enough for every event, and a
run lasts minutes, so one check a second against the online players is the
smaller cost. A visit needs the player on the objective's map as well as inside
the radius.

A quest objective is polled on the same second and reads
`PrototypeQuestState.IsCompleted`, not the player's quest log: a finished quest
leaves the log, and the completion record `MarkFinished` writes outlives it.
That means the count is everybody online who has finished the document,
whenever they did it — which is what lets an event follow a quest line ("three
players who have finished the trail of the necromancer hold the gate"). It also
means a repeatable quest keeps counting for a character who finished it long
ago; an event that must be earned inside its own window needs a quest that
`doneOnce` or a chain step written for the occasion.

Progress is one counter per objective, in document order, persisted with the
run in `Saves/Events/state.json` alongside the fired set. A restart inside a run
keeps the kills that already counted.

When the last counter reaches its amount, the run is **won**:

1. "objectives complete" is logged, and `complete` is broadcast if it is set;
2. every step that has not fired runs **now, in order** — the finale;
3. the run finishes with outcome `won`, which removes its gate placements.

Running the rest of the timeline rather than cutting it off is what lets an
author put the payout and the cleanup at minute 120 and still see them when
the event is won at minute 20. A won run is therefore never left with steps
that never fired.

A run that never meets its objectives ends on its duration as before, with
outcome `expired`. `[Events stop` records `stopped`, and disabling a document
records `disabled`. The outcome is written with the run, shown in `[Events
status`, in the page's status block and after the list entry, and cleared when
the next occurrence begins.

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
| `clear` | spawn node id | `JsonSpawnerEngine.DespawnNode(node)` |
| `gate` | definition id, location | `DefinitionSpawner.TryCreateDefinitionEntity` then `MoveToWorld`; the serial is tracked on the run |
| `reward` | item definition id, amount | one build and `AddToBackpack` per online player |
| `collector` | location | builds `EventCollector` for this document, moves it to the point and tracks its serial |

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

`reward` counts a player as reachable when the mobile is a player, is not
deleted, has a `NetState` (so it is connected) and has a backpack. A stackable
item goes in as one stack; an item that cannot stack goes in as `amount` copies,
because setting `Amount` above 1 on a non-stackable item would describe a pile
the item does not have.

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
`Saves/Events/awards.json` and that record holds a list of paid runs, each with
its occurrence start. A second end for the same run - a restart reading the
state file, a stop after the clock expired - finds the run and pays nothing,
and a later run of the same event adds a run instead of replacing the record.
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
- A winner who is online gets the item in their backpack and a green message.
`Place` tries the backpack, then the bank box, and holds the prize only when
both refuse it; the `BankBox` getter creates the box, so it is never null. A
prize that goes to the bank says so in the player's message and logs
`, backpack full so it went to the bank box`. A winner who is offline has the
award held with no attempt. The item is never left on the ground: the ground is
not the winner. The order is the one `UltimaStore` uses, except that a purchase
is cancelled and an event prize waits.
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
separately. A creature that is tamed, summoned or has owners does not drop, and
neither does one that dies outside the facet, or outside every named region. A drop goes to the killer's
backpack, then their bank box, then the ground at their feet — the fallback
order the stock service uses, so a full pack does not silently eat it. A
turn-in drop is currency; any other drop is ordinary loot the player keeps,
which is what lets one season mix both.

`EventCollector` is a `BaseVendor` that holds only the event id and reads
`EventEngine.LiveCollection(id)` rather than the document, so it stops paying
out the moment the run ends, even in the second before it is removed.
Double-clicking it opens one of two `BaseImageTileButtonsGump`s: the turn-in
drops the player is carrying, or the rewards once their count is paid up. What
it takes is decided by `EventCollection.IsTurnIn`, which matches each
`turnIn: true` entry by definition id, so keepable drops and lookalikes are
both ignored. Reward icons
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

`TryStop(id)` despawns every node that this run actually activated — collected
from the fired indexes whose kind is `spawn`, not from the document's `clear`
steps — so a stop cleans up even when the author wrote no cleanup step. It then
removes everything the run's `gate` steps placed and marks the run finished.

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
| `reward` step `item` | `Item` |
| `gate` step `item` | `Type` — a creature or an item |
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
`PrototypeApi`'s existing delete guard as well.

### Commands

`[Events list` shows every document and its phase. `[Events status <id>` shows
the run, its outcome, one line per objective with its progress, the next start
and every validation issue. `[Events start <id>` and
`[Events stop <id>` drive the engine. `[Events reload` clears the definition
cache. All at `AccessLevel.Seer`.

### Editor page

`/event-engine` keeps the existing shell (sidebar, canvas) and replaces the
former description page with the editor: a filterable list on the left, the
document on the right, a timeline row per step (minutes, kind, and only the
fields that kind needs — text, spawn node, definition, amount, location), the validator's issues inline, Start now / Stop / Delete / Show JSON, a live status
block, and the last 25 log lines. It polls `list` and `log` every 15 seconds.

An Objectives panel sits between the description and the timeline: one row per
objective with the kind, the creature definition (offered from a creature-only
datalist) or type, the quest (offered from the quest documents the catalog
returns), the amount, and for a visit the region or location and the radius. Rows show only the fields their kind uses and keep the others, exactly
like a timeline row. The completion line is a separate one-line input. The
status block prints each objective's progress and highlights the ones already
met.

Changing a row's kind shows the fields the new kind needs without discarding
what is already typed in the others, because a step keeps all four values.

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
- **Skip stale steps, do not replay them.** Replaying an hour of announcements
  after a restart is worse than a run that quietly started without its opening
  line; five minutes is the grace window where a late line still reads as
  current.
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
- **Counters, not per-player records.** Progress is a number per objective, so
  a run is one small state entry. Which player contributed is exactly the
  participation data the next slice needs, and it is not pretended here.
- **Points are spent only when the player says so.** Rejected alternative:
  keeping the automatic jump to the prize list at the cheapest price. It reads as
  a demand to spend now, it hides the total as soon as the list is open, and it
  stops a player from saving for a better prize. The spend tile is one extra
  click and makes the balance and the choice visible.

## Verification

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

## Known gaps and the next step

- **No event to event reference.** Composition does not exist yet (no `run`
  step), so a season container contributes no edges and nothing protects a
  sub-event from being deleted.
- **No participation record.** `reward` is still a flat gift to everyone online
  at that minute; an invasion can now be won, but the people who won it are not
  known, so there is no "only those who fought" and no per-player messaging.
  The objective counters deliberately hold a number, not a list of players.
- **`obtain` and `deliver` stay in the quest framework.** They need an
  inventory receipt and an NPC to hand it to. A slay is counted for any
  player's kill, not only for players who joined the event, and a slay cannot
  be scoped to a region.
- **A `quest` objective counts everyone online who finished it**, not only the
  players who did it during this run. That is deliberate — it is how an event
  follows a quest line — but it means a long-finished repeatable quest still
  counts. A `doneOnce` quest, or a chain step written for the occasion, is the
  way to make the event the only way in.
- **No failure condition.** The clock running out is the only failure, and it
  is not distinguished from "nobody tried"; there is no `fail` outcome, no
  per-objective timer and no branching on success or failure.
- **A gate places one entity.** A group of guardians is still a spawn node. If
  events need their own multi-creature placements, a node owned by the run is a
  better answer than N gate steps.
- **`reward` can be farmed by repeating documents.** An event that repeats and
  pays out every occurrence pays every occurrence; the validator does not warn
  about a `repeatMinutes` document with a `reward` step. It should.
- **Editing a running document can reindex steps.** Fired indexes are positions;
  inserting a step above a fired one shifts it. The safe rule today is to edit
  while idle, or to stop the run first. A step id, or storing fired steps by
  content hash, would fix it.
- **Conditions are run-level, not step-level.** A step always runs when its
  minute arrives; there is no "only if players are online" on an individual
  step and no branching, only the run's own objectives deciding whether it was
  won.
- **One-second tick regardless of document count.** Fine for tens of documents;
  a coarse tick with per-event wake-up times is the fix if this ever grows.
- **No log persistence.** Activity is an in-memory ring (200 entries) plus the
  console; a restart loses it.
- **A collection has no per-player cap.** Every drop rolls for every kill of an
  unowned creature, so a farm spot can outpace a designed hunting ground even
  at a flat chance. Luck, a per-character cooldown and a daily ceiling are the
  obvious next levers.
- **A given pet is gone for good.** There is no receipt and no way back: the
  confirmation is the only warning, and a player who confirms a bonded pet loses
  it. Holding the pet in a stable instead of deleting it would be a kinder
  variant, and the row price would then be the only cost.
- **A pet row is matched by exact type.** A `Horse` row does not take a
  `WarHorse`, so a line of noble steeds needs one row per class; a definition
  row is the way to name a whole authored breed.
- **A turn-in drop is always worth one.** The collector counts items, so a rare
  find cannot be worth three tokens without handing over three copies. A
  per-drop `worth` field is the obvious next change.
- **Keepable drops leave no ledger entry.** They are never counted, so the only
  record that one fell is the activity log line the death handler writes.
- **The collector counts only its own season.** Counts are keyed by event id,
  so two seasons running at once each need their own collector and their own
  tokens; there is no shared wallet.
- **Turn-ins are not recorded per player in the log.** The ledger holds a
  number, so which characters are close to a reward, and who earned one, is
  only visible by asking the collector.
- **The collector must be double-clicked.** It has no context menu entry and no
  proximity greeting, unlike the stock ToT minister.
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

Next step: participation. Record which players took part in a run (a kill they
made that advanced an objective, or an arrival that did), persist it with the
run's state, and let a `reward` step name its audience so the payout goes to
them instead of to everyone online. That is the other half of the success
shape, and it is the only thing standing between this system and a usable
invasion event.
