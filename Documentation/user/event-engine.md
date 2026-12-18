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
   If the document has a **Reward participants** step, validation adds a note that
   the reward can be claimed every repeat; it does not block the save.
6. **Enabled**. Unticked, the document is never scheduled, and any run it left
   behind is closed.
7. **Completion line** is broadcast when the last objective is met; empty means
   only the console and the activity log record the win.
8. **Save** writes the file, unless the event is running; stop the run before
   saving. Validation issues appear above the buttons.

## Adding steps

**Add step** appends a timeline row. Each row carries every field the kinds can
use; only the fields its kind needs do the work, and switching kind keeps what you
already typed in the others.

| Field | Meaning |
| --- | --- |
| At | Minutes from the start of the run, not from the previous step |
| Kind | What happens (table below) |
| If missed | `Skip if missed` (default) or `Run if missed` when the step is more than five minutes late |
| Announcement text | The line players see |
| spawn node id | The node to refill or empty; the box offers the ids the shard knows |
| definition id | An Encyclopedia item or creature definition |
| amount | How many each participant receives, 1-100 |
| objective | Reward only: objective number (1-based) whose contributors are paid; 0 or empty pays all participants |
| minProgress | Reward only: minimum personal progress on that objective, 1-100, default 1 |
| `x,y` or `x,y,map` | A location; the map defaults to Felucca |

| Kind | Needs | What it does |
| --- | --- | --- |
| Announce | text | One broadcast line to every online player |
| Activate spawn group | node id | Refills the node now instead of waiting for its timer; an invasion node also sends its force marching |
| Clear spawn group | node id | Despawns everything the node currently owns |
| Open a gate | definition + location | Places the creature or item there for the length of the run |
| Place a collector | location + an enabled collection | Places the NPC that takes the collection's tokens |
| Reward participants | item definition + amount; optional objective + minProgress | Gives each eligible player who took part in the run that many. With objective and minProgress set, only participants whose own progress on that objective reaches the minimum are paid. An online player gets it in the backpack, then the bank box; an offline player, or one whose backpack and bank box are both full, gets it held until there is room or on their next sign-in |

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
  for the objective rises by one;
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
twice. A handed-out reward is a normal item at once. Tests of moving, merging
and using a potion before the next world save showed that a crash rolls back the
world and hands the reward over once, with no second copy, but the move, merge
or use is undone (see **Before you promise a reward**). If the same reward step runs again, the hold is not added twice and the
activity line does not report a new held reward. If nobody has taken part yet, the step
pays nobody. If an objective filter is set and nobody reaches the minimum, the
step pays nobody and the activity log says so.

## Objectives (how a run is won)

Without objectives the duration alone ends the run. With them, meeting the last
one **ends it early**: the completion line is broadcast, every step that has not
fired runs immediately in order, and the run finishes as *won*. That is why the
payout and the cleanup belong at the end of the timeline - they still happen when
the event is won at minute 20 of 120.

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

A player double-clicks the collector, picks the item, and gets its points. The
title of the list shows the running total. When the total reaches the cheapest
prize, a **Spend N points** button appears at the end of the list: press it to
see the prizes.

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
so the prize is not lost or duplicated. A placed prize is a normal item at
once; tests of moving, merging and using a reward showed that a crash before the
next world save rolls the change back and hands the prize over once, without a
second copy (see **Before you promise a reward**). A winner who
is online gets the item in their backpack at once. If the backpack is full, the
item goes to their bank box. A prize that fits in neither is held until they
make room. A winner who is offline is meant to get it on their next sign-in from
`Saves/Events/awards.json`, but in the 2026-12-17 test a winner who had just
logged off still got the prize placed silently in their backpack at payout, with
no prize message; see **Before you promise a reward**. A world save keeps that file: the 15-minute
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

A drop the player cannot carry goes to their bank box, then the ground at their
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
and collector it placed, and marks the run *stopped*. You do not need a
`Clear spawn group` step for that; the stop does it. A `Clear` step is for
emptying a node part-way through while the event carries on.

A run that reaches its duration, is won, is stopped or is disabled always takes
its placements with it, including after a restart, because the placed serials are
saved. `[Events reload` re-reads the folder after a hand edit.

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
| A held reward did not arrive | The backpack and bank box are both full; make room and the reward is handed over within a second |
| Save refused while the event is running | Stop the run before saving, restoring history, or editing the document in the page |
| A visit objective will not validate | Remove and re-add the visit objective; its amount must be 1. One online arrival completes a visit |
| Steps reordered after a hand edit | Stable step ids keep fired steps in place, but changing or removing an id makes the step look new. Stop the run before hand-editing step ids |

**Times.** The document stores UTC; the editor's date input is your local time
(the browser converts), and the status block prints UTC, so the two read oddly
side by side.

**Before you promise a reward:** there is no failure condition (the clock running
out is the only one), and per-player progress covers objective contributions
only: there is no accept step, completion flag, cooldown or quest-log entry.
The activity log is in memory, so a restart loses it. The participant list,
per-player progress and turn-in totals are saved with the run; finished runs
are cleared from the state file after 24 hours. A reward held for an offline
participant waits in `Saves/Events/reward-holds.json` until sign-in, and
deleting the event drops its holds.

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

**Known issue, offline top-donor winner:** if a top-donor winner disconnects
before the run ends but their character is still loaded in the world, the prize
is placed in their backpack or bank box at payout without the usual prize
message. It is not held for sign-in. A world save still keeps the prize, and a
restart does not pay it twice.

Need the internals? `../Engineering/event-engine.md`.
