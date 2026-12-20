# Running events

**Who this is for:** event staff. The editor page, the `/api/events/` routes it
calls and the `[Events` commands are all gated at **Seer**.

An event is a **timeline document**: a start time, a duration, and steps that
each say "at minute N, do this". Documents live in `Encyclopedia/events/<id>.json`,
which is content data - hand-edit a file and the shard reads it on the next save,
start or `[Events reload`.

## Getting to the editor

Open the shard's web UI and go to `/event-engine` (alongside `/spawn-manager` and
`/quest-engine`). The left side is a filterable list of documents with their
phase, the right side is the document you are working on, and the bottom panel is
Recent activity, the last 25 lines the engine wrote. The list and the log refresh
every 15 seconds; **Refresh** forces it now.

In game the same five things are commands, all at Seer:

| Command | What it does |
| --- | --- |
| `[Events list` | Every document with its phase, duration and step count |
| `[Events status <id>` | One run: phase, steps fired, outcome, participants' names, per-player progress and turn-ins, each objective's progress, the next start time and any validation issues |
| `[Events start <id> [force]` | Starts now, ignoring the schedule; refuses on validation errors unless you add `force` |
| `[Events stop <id>` | Stops the run and removes what it placed |
| `[Events reload` | Re-reads `Encyclopedia/events/` from disk |

## Creating an event

**New event** clears the form, then:

1. **Id** is what the commands and the file name use: lowercase letters, digits,
   `-` and `_`, 2-64 characters, starting with a letter or digit. `orc-invasion`
   is a good id; `Orc Invasion` is not.
2. **Name** and **Description** are for staff; players never see them.
3. **Starts (UTC, empty = manual)**. Empty means the document never runs by
   itself: only **Start now** or `[Events start` begins it. Set it and the run
   starts at that moment, in UTC rather than your local time.
4. **Duration (minutes)**, 1 to 10080 (seven days), win or lose.
5. **Repeat (minutes, 0 = once)**. Above zero the timeline runs again every
   `duration + repeat` minutes, which is how a document becomes a nightly fixture.
   **Reward repeats** sets a **Reward participants** step across repeats:
   `Once per player` (default) pays each player one time for each step id;
   `Every repeat (farming allowed)` pays on every repeat and keeps no payout
   record for that step; `Manual cap` pays up to the number in **Max payouts
   per player per reward step**. Validation adds a note about the choice; it
   does not block the save.
6. **Enabled**. Unticked, the document is never scheduled, and any run it left
   behind is closed.
7. **Completion line** is broadcast when the last objective is met; empty means
   only the console and the activity log record the win.
8. **Save** writes the file, unless the event is running; stop the run before
   saving. If validation fails, no file is written: the errors appear above the
   buttons and the toolbar shows **Document has errors.**

## Adding steps

**Add step** appends a timeline row. Each row carries every field the kinds can
use; only the fields its kind needs do the work, and switching kind keeps what you
already typed in the others.

| Field | Meaning |
| --- | --- |
| At | Minutes from the start of the run, not from the previous step |
| Kind | What happens (table below) |
| If missed | `Skip if missed` (default) or `Run if missed` when the step is more than five minutes late |
| Announcement text | The line players see. Required for Announce, optional for Fail the run |
| spawn node id | The node to refill or empty; the box offers the ids the shard knows |
| event id | Run, Stop and Wait: the id of another event; the box offers the documents the shard knows |
| event list | Run a sequence: the event ids in the order they run, separated by commas |
| definition id | An Encyclopedia item or creature definition |
| amount | Rewards: how many each participant receives. Spawners: how many creatures the spawner keeps alive, 1-100 |
| radius | Spawner only: the tiles around the point the spawner fills, 1-30; leave empty for 12 |
| respawn seconds | Spawner only: two boxes for the shortest and longest delay before a killed creature is replaced, 5-3600 each. Fill both or leave both empty; empty keeps 30-60 seconds |
| objective | Reward only: objective number (1-based) whose contributors are paid; 0 or empty pays all participants |
| minProgress | Reward only: minimum personal progress on that objective, 1-100, default 1 |
| `x,y` or `x,y,map` | A location; the map defaults to Felucca |

| Kind | Needs | What it does |
| --- | --- | --- |
| Announce | text | One broadcast line to every online player |
| Activate spawn group | node id | Refills the node now instead of waiting for its timer; an invasion node also sends its force marching |
| Place a spawner | definition + amount + location; optional radius and respawn seconds | Creates a temporary spawner for that creature or item definition at the location. It keeps the amount alive and replaces each one killed after the respawn delay (30-60 seconds by default) within the radius (12 tiles by default). The event deletes the spawner and its creatures when the run stops or ends |
| Clear spawn group | node id | Despawns everything the node currently owns |
| Run another event | event id | Starts that event now. It runs on its own timeline. If this run ends for any reason while that event is still running, that event stops too. That includes Stop, Disable, Restart, Delete, Fail, its duration ending and being won. The step does nothing if that event is already running |
| Stop another event | event id | Stops that event now, with the same cleanup as pressing Stop. The step does nothing if that event is not running |
| Wait for another event | event id | Pauses later steps until that event is no longer running. Steps before it still run. The wait finishes at once if that event is not running. A run still paused here ends when the event's duration ends; later steps do not run. A wait step is skipped when the run is won |
| Run a sequence of events | event list | Starts each named event in order. The next event starts only after the previous one stops. If this run ends for any reason while one of them is still running, that event stops too. The shard remembers which event in the list is next, so a restart continues the list |
| Fail the run | optional text | Ends the run now as *failed*. The text, if set, is broadcast first. Later steps do not run, and gates, spawners and sub-events are removed. A won run skips fail steps |
| Open a gate | definition + location | Places the creature or item there for the length of the run |
| Place a collector | location + an enabled collection | Places the NPC that takes the collection's tokens |
| Reward participants | item definition + amount; optional objective + minProgress | Gives each eligible player who took part in the run that many. With objective and minProgress set, only participants whose own progress on that objective reaches the minimum are paid. An online player gets it in the backpack, then the bank box; an offline player, or one whose backpack and bank box are both full, gets it held until there is room or on their next sign-in |

A `Run another event` step starts the named document the same way **Start now**
does, so the target must pass its own validation checks. An event still named
by a `Run another event` step cannot be deleted. A cycle between event
references is refused when you save, and the error shows the loop. A
`Run another event` step still does nothing when its target is already
running, for example in a hand-edited file.

A sub-event started this way stops with its parent when the parent run ends
for any reason. This includes Stop, Disable, Restart, Delete, Fail, the
duration ending and being won. The sub-event's own spawners, gates and
collectors are removed too.

A `Wait for another event` step pauses the timeline at its row while the named
event is running. Put a `Run another event` step before it to start a child and
wait for that child. Steps after the wait step do not fire until the child is
no longer running. The wait step fires when the child stops, even if that is
more than five minutes late. Later steps keep their normal minute from the run
start, so put them at minute 0 or account for the wait. A wait step is skipped
when the run is won. If the run's own duration ends while it is still paused on
a wait, the run ends as expired and its children stop.

A `Run a sequence of events` step does the same job as one `Run another event`
step and one `Wait` step for each child, for a list of events in one row. Write
the ids in order, separated by commas. The first starts when the step's minute
arrives; the next starts after the first is no longer running, and so on. Every
child started this way stops when the parent run ends for any reason. A cycle
through a sequence list is refused when you save.

A `Stop another event` step stops the named document the same way **Stop**
does. It does nothing if that event is not running. If that event was started
by this run, this run forgets it, so its own end does not stop it again.

A `Place a spawner` step uses the definition as the Encyclopedia defines it. A
unique creature can exist only once in the world, so a spawner for one does
nothing while that creature is already alive, and the activity log says why.
Leave radius empty for 12 tiles and the respawn boxes empty for 30-60 seconds.
Fill both respawn boxes together and keep the longest at least as large as the
shortest; a lone box, a radius outside 1-30 or a longest below the shortest
stops the save with an error.

A step fires when its minute arrives. When several are due at once - minute 0, or
the catch-up pass after a restart - they fire in list order, so keep the list
sorted by minute. Each step also saves a stable id with its row, so inserting or
reordering steps during a live run does not move an already-fired step.

If a step is found more than five minutes late, for example after a restart,
**If missed** decides what happens: `Skip if missed` marks it done without
running, and `Run if missed` runs it now. A step less than five minutes late
runs normally. A cleanup or payout that must happen after downtime should use
`Run if missed`.

## Who takes part

A run records each player who takes part, with their name and their own
progress on each objective, until the next occurrence of the run starts. A
player takes part by doing any of these while the run is live:

- killing a creature that counts for a slay objective; that player's counter
  for the objective rises by one. A kill by the player's pet or summon counts
  as that player's kill;
- killing a creature in a collection's area, on a run that drops tokens (a
  donation event has no drops, so hand something to the collector instead);
- standing in a visit objective's place; that player's counter for the
  objective becomes 1;
- being online with the quest finished for a quest objective; that player's
  counter for the objective becomes 1;
- handing an item or a pet to the collector; that adds one turn-in and the
  item's points to the player's run totals.

The list and the per-player counters survive a restart and are shown in
`[Events status <id>` and the editor's status block. A **Reward participants**
step pays only the players on that list. By default it pays every participant.
Set **objective** to an objective number and **minProgress** to a minimum to
pay only participants whose own progress on that objective reaches the
minimum. An online participant gets the item at once, in the backpack or, if
it is full, the bank box. An offline participant gets it when they next sign
in: it goes to their backpack, then their bank box. Any part that fits in
neither stays held, and they get it as soon as they make room. The hold list is written before the step is marked done, so a crash does not
pay the same reward twice. If the handover cannot be written to the hold file,
the newly placed item is removed and the reward stays held for a later try. If
the handover is written but the next world save does not finish, a restart puts
the reward back in the hold and delivers it once, so it is not lost or given
twice. A handed-out reward is locked until the next world save confirms it. While it is locked, a player cannot move, drop, store, trade, equip, merge, use or consume it; trying shows the message "Your event reward is not confirmed yet. Wait for the next world save." A reward left in the backpack or bank box unlocks after the next successful world save. If the shard stops before that save, the restart removes the saved item and hands the reward over once more, so nothing is lost or given twice (see **Before you promise a reward**). If the same reward step runs again, the hold is not added twice and the
activity line does not report a new held reward. On a repeating document the
**Reward repeats** choice decides later repeats: once per player, every repeat,
or up to a manual cap. `Every repeat` keeps no payout record for that step, so
the record file does not grow. A held reward that nobody claims expires after
30 days and is removed. If nobody has taken part yet, the step pays nobody. If an objective filter is set and nobody reaches the minimum, the
step pays nobody and the activity log says so.

## Objectives (how a run is won)

Without objectives the duration alone ends the run. With them, meeting the last
one **ends it early**: the completion line is broadcast, every step that has not
fired runs immediately in order, and the run finishes as *won*. That is why the
payout and the cleanup belong at the end of the timeline - they still happen when
the event is won at minute 20 of 120.

A `Fail the run` step is the failure condition: if the run is still live when
its minute arrives, the run ends early as *failed*, not *expired*. Later steps
do not run, and the stop cleanup applies: gates, spawners and sub-events go.
When the run is won instead, fail steps are skipped in the finale, so a later
failure deadline cannot turn a win into a failure. There is no other automatic
failure: no creature death, place or objective failure triggers it by itself.

**Add objective** gives a row with a kind and only the fields that kind uses:

| Kind | You supply | It counts |
| --- | --- | --- |
| slay | a creature definition (or compiled class) and an amount | kills of that creature by players during the run |
| visit | a region name, or a location and a radius; amount is fixed at 1 | one online player standing there |
| quest | a quest document and an amount of players | online players who have finished that quest |

A slay counts by definition, so "kill the Orcish Necromancer" cannot be satisfied
by another creature on the same base class. Tamed and summoned creatures never
count, and neither do kills outside the run's window.

The run's own objective counters decide when the run is won. Each participant
also has a personal counter for each objective, so a reward step can filter on
one player's contribution.

## Collections (a treasure season)

Tick **Enabled** in the Collection panel to turn the run into a treasure hunt:
kills drop tokens, and a **Place a collector** step puts the NPC that trades them.

- **Facet (Any = the whole shard)** scopes the season; **Regions** (none selected
  = the whole facet) narrows it to those places.
- **Items per reward** is the flat ratio of this shape: this many counted items
  buy one reward. Ten is the usual number.
- **Allow crafted items** decides whether a player-crafted item counts as a token
  named by class; a token named by definition has no crafted form, so the flag
  only bites on class names.
- **Drops** are up to ten entries of item, chance per kill (0.1%-100%, default 5%)
  and a **counts** tick. Ticked, the drop is currency the collector takes; clear,
  it is loot the player keeps. Each drop rolls separately on every kill. There is
  no price here: every counted item is worth one.
- **Drop limits** sets the per-character kill-drop limits: `On` uses the
  default 30-second cooldown and 200 items per UTC day, `Off` removes both, and
  `Manual values` lets you edit the two numbers. The cooldown is the wait after
  a kill that dropped something before the same character can get another kill
  drop; the daily cap is the most drop items one character can get in one UTC
  day. Both count every dropped item, including loot the player keeps, and do
  not apply to a donation event because it rolls no kill drops. Zero in a manual
  value turns that limit off.
- **Rewards** is up to ten item or class names, comma separated, for example
  `tot-major-robe, Robe`. A price written after a name is ignored, because this
  shape has no prices. This shape takes no pets, so the Pets rows are hidden and
  are not saved.

A stack counts once for each item in it, so 10 gold coins count as 10 and a pile
of boards counts once per board. Points are counted per character, per event.
The turn-in list shows your balance in its title, and a **Spend N points**
button appears when you can afford the cheapest prize. Nothing is spent until
you press that button, so you can keep handing things in and save for a bigger
prize.

## Run a donation event

This is the same collection panel, set up so that nothing falls from kills and
players hand goods in for points.

1. Fill the document as usual: a name, a start, a duration, and a **Place a
   collector** step at minute 0.
2. Tick **Collection**, then tick **Donation only (kills do not drop these
   items)**. The panel changes to this shape: the number becomes **Default prize
   price (points)**, each drop row gets a **points** box, and the field becomes
   **Prizes**. Leave the chance at 0.1% on every row; it no longer matters.
3. In **Drops**, list what you accept and what one is worth, for example
   `Gold` 1 point, `Board` 3 points, `Ingot` 5 points. A stack pays for each item
   in it: 5,000 gold at 1 point is 5,000 points.
4. In **Prizes**, list what players can buy and its price, for example
   `tot-major-robe:500`. A name with no price takes the default price.
5. To take pets as well, press **Add pet** and fill a row: the creature class
   or definition id, then what one of them pays. For example `Horse` for 100
   points. Ten rows at most. Leave the list empty if the event takes goods only.
6. To reward the biggest donors, fill **Top donor prizes** with item names in
   rank order: the first name is the 1st prize, the second the 2nd prize, and
   so on. Five names at most. Leave it empty when no top prize is paid.
7. Validate, then start. The collector appears at the location in the step.

A player who walks up to the collector gets a greeting. The list opens by
itself when there is something to hand in or spend, and closes when the player
walks away. A double-click also opens it. The player picks the item and gets
its points. The title of the list shows the running total. When the total
reaches the cheapest prize, a **Spend N points** button appears at the end of
the list: press it to see the prizes.

Each prize shows its price, for example `Robe (10 pts)`. The title of the list
shows your total, so compare the two. Choosing a prize takes its price off your
balance and puts the item in your backpack. The collector tells you what is
left, and the prize list stays open while you can still afford something.
Close it to hand more things in.

**Top donor prizes** are paid when the run ends: at its duration, or when you
press **Stop**. The biggest donors are ranked by everything they handed in, so
buying a prize does not cost rank. The 1st name goes to the 1st donor, the 2nd
name to the 2nd donor, and so on. A rank with no donor is skipped. The run and
its prizes are written to `Saves/Events/awards.json` before any prize is handed
over, so a crash does not pay the same run twice. A prize handover is recorded
with the item's serial and is closed only after a successful world save. If
that record cannot be written, the placed item is removed and the prize stays
pending. If the record is written but the world save does not finish, a restart
removes any saved copy, returns the prize to pending, and hands it over once,
so the prize is not lost or duplicated. A placed prize is locked until the next world save confirms it, like any event reward: while it is locked, it cannot be moved, dropped, stored, traded, equipped, merged, used or consumed. If the shard stops before that save, the restart removes the saved copy and hands the prize over once, without a second copy (see **Before you promise a reward**). A winner who
is online gets the item in their backpack at once. If the backpack is full, the
item goes to their bank box. A prize that fits in neither is held until they
make room. A winner who is offline, including one who logged off before the run
ended but whose character is still loaded in the world, is held in
`Saves/Events/awards.json` and gets the item on their next sign-in with the
usual prize message. No message is sent at payout. If `awards.json` cannot be
written when the run ends, no prize is placed: the shard keeps the run pending
in the event state and tries the payout again each second, including after a
restart, until the write succeeds. A world save keeps that file: the 15-minute
save moves the save folder into a backup, and the bridge copies the event files
back, so a held prize survives both the save and a restart. A restart does not pay
the same run twice, and a later run of the same event does not throw away a prize that is still held from
an earlier run.

A player gives a pet the same way. The turn-in list has a **Hand me a pet**
button, with the number of their own pets this event takes. The next page shows
one button per pet, with what it pays. Choosing one asks for a confirmation,
because the pet is deleted and cannot be returned. The points are added when
that player confirms, and the turn-in list returns with the new total. Only pets the player controls and brings to the collector
can be given: a pet left in the stable, a summon and another player's pet are
refused, and so is a pet more than ten steps away. A pet you are riding is
refused too, and it is left off the list: get off it first. A pet row matches
the exact creature: a `Horse` row does not take a `WarHorse`. Untick **Donation only** to go back to the flat ratio: the prices,
the drop points and the pet rows go away. When the run ends, the collector is removed with the
rest of the run's placements, and leftover points cannot be spent.

A kill by your pet or summon counts as your kill, so it can drop for you.
A drop you cannot carry goes to your bank box, then the ground at your
feet. Turn-ins are counted per character, per event.

## Running it on the night

1. Check the status block, or `[Events status <id>`, for the phase, the last
   outcome, who has taken part, each player's progress and turn-ins, and each
   objective's progress.
2. **Start now** (or `[Events start <id>`). Validation errors refuse the start;
   the page asks whether to start anyway and the command takes `force`. A forced
   start writes `manual start forced past N validation error(s)` to the log, so it
   is never mistaken for a clean one.
3. Watch Recent activity - every step it fires is a line there.
4. **Stop** (or `[Events stop <id>`) at the end of the night.

## Stopping and cleanup

**Stop** despawns every spawn node the run actually activated, removes every gate
and collector it placed, deletes every spawner a `Place a spawner` step created,
and marks the run *stopped*. It also stops every sub-event this run started with
a `Run another event` step, with the same cleanup for each of them. Every
other ending of the parent stops them too: Disable, Restart, Delete, Fail,
reaching its duration and being won. You do not need a `Clear spawn group` step for that; the stop
does it. Gates, collectors and `Place a spawner` spawners are cleaned up the same
way when the run is won, reaches its duration, is failed or is disabled; a plain
`spawn` node is not despawned by those endings. A `Clear` step is for emptying a
node part-way through while the event carries on.

A run that reaches its duration, is won, is stopped, is failed or is disabled
always takes its placements with it, including after a restart, because the
placed serials and the spawner ids are saved. `[Events reload` re-reads the folder
after a hand edit.

Saving goes through a revision check: if someone else saved the same document
while you had it open, your save comes back as a conflict and you reload the page
rather than overwrite them. Saving also refuses while the run is live; stop it
first. A history restore uses the same save path, so it also refuses while the
run is live. Delete refuses while the run is live and while other content depends
on the document.

## When it does not work

| Symptom | Cause |
| --- | --- |
| Start refused with errors | A definition, region, quest or class named in the document no longer resolves. Fix it, or force past it |
| A scheduled event never started | It is `Enabled: false`, or the validation gate refused that occurrence; the console says `not started: N validation error(s)` and the run is recorded as *invalid* |
| A step did not fire after a restart | Steps more than five minutes overdue are skipped unless the step's **If missed** is `Run if missed` |
| Collector is missing | No `Place a collector` step, or the collection is not enabled |
| Reward paid nobody | No player had taken part in the run before the step fired, or no participant reached the step's objective and minProgress |
| A participant got no reward | They took part after the step fired, or their own progress on the step's objective was below minProgress. A player who was offline gets it on their next sign-in, not when the step fires |
| Reward paid only some participants | The step has an objective and minProgress; only participants whose own progress meets it are paid |
| A reward step paid nobody on a later repeat | Each player reached the repeat payout cap; check the **Reward repeats** choice |
| A reward paid on every repeat | **Reward repeats** is set to `Every repeat (farming allowed)` |
| A held reward did not arrive | The backpack and bank box are both full; make room and the reward is handed over within a second. A hold that nobody claims expires after 30 days |
| Save refused while the event is running | Stop the run before saving, restoring history, or editing the document in the page |
| A visit objective will not validate | Remove and re-add the visit objective; its amount must be 1. One online arrival completes a visit |
| A `Run another event` step did nothing | That event was already running, does not exist, or has validation errors. Stop it first or fix its document and try again |
| Later steps did not run after `Run another event` | A `Wait for another event` step is still waiting for that event. Check that event's status or stop it |
| Save refused with an event cycle error | A `Run another event`, `Stop another event` or `Wait for another event` step makes a loop back to this event. Remove one link in the loop |
| A sub-event stopped early | Its parent run ended: it was stopped, disabled, restarted, deleted or failed, or it reached its duration or was won. Start the sub-event again if it should continue |
| A run ended as failed | A `Fail the run` step reached its minute before the objectives were met. Later steps did not run; stop cleanup applied |
| A `Stop another event` step did nothing | That event was not running. Check its status first |
| Steps reordered after a hand edit | Stable step ids keep fired steps in place, but changing or removing an id makes the step look new. Stop the run before hand-editing step ids |

**Times.** The document stores UTC; the editor's date input is your local time
(the browser converts), and the status block prints UTC, so the two read oddly
side by side.

**Before you promise a reward:** failure is a `Fail the run` step on the
timeline only, with no condition tied to a creature, place or objective, and
per-player progress covers objective contributions only: there is no accept
step, completion flag, task cooldown or quest-log entry.
The activity log is in memory, so a restart loses it. The participant list,
per-player progress and turn-in totals are saved with the run; finished runs
are cleared from the state file after 24 hours. A reward held for an offline
participant waits in `Saves/Events/reward-holds.json` until sign-in, and
deleting the event drops its holds. A hold that nobody claims expires after
30 days. On a repeating event **Reward repeats** sets how often each reward
step pays a player: once (default), every repeat, or up to a manual cap;
renaming the step id starts that step's cap again. `Every repeat` writes no
payout rows for that step.

**Unconfirmed reward items:** a reward from a reward step or a top-donor prize
is a normal item as soon as it is handed over. The shard confirms it only after
its next world save. In that time a player can move, trade, merge or use it. On
restart the shard removes a saved copy by its serial and pays the reward again,
so a moved or traded item is not duplicated. In the 2026-12-17 real shard
tests, a crash before the save after moving, merging or using a potion undid
that change, restored the saved world, and handed over one reward; no second
copy appeared. A saved merge stayed merged and a saved potion stayed used after
a clean save and restart. If using the item changed something kept outside the
world save files, that change can stay while the reward is handed over again.
There is no way to lock a new reward item. Tell winners to keep a new prize
unchanged until the next world save when this matters.

Need the internals? `../Engineering/event-engine.md`.
