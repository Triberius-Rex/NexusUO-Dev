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
| `[Events status <id>` | One run: phase, steps fired, outcome, each objective's progress, the next start time and any validation issues |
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
6. **Enabled**. Unticked, the document is never scheduled, and any run it left
   behind is closed.
7. **Completion line** is broadcast when the last objective is met; empty means
   only the console and the activity log record the win.
8. **Save** writes the file. Validation issues appear above the buttons.

## Adding steps

**Add step** appends a timeline row. Each row carries every field the kinds can
use; only the fields its kind needs do the work, and switching kind keeps what you
already typed in the others.

| Field | Meaning |
| --- | --- |
| At | Minutes from the start of the run, not from the previous step |
| Kind | What happens (table below) |
| Announcement text | The line players see |
| spawn node id | The node to refill or empty; the box offers the ids the shard knows |
| definition id | An Encyclopedia item or creature definition |
| amount | How many each online player receives, 1-100 |
| `x,y` or `x,y,map` | A location; the map defaults to Felucca |

| Kind | Needs | What it does |
| --- | --- | --- |
| Announce | text | One broadcast line to every online player |
| Activate spawn group | node id | Refills the node now instead of waiting for its timer; an invasion node also sends its force marching |
| Clear spawn group | node id | Despawns everything the node currently owns |
| Open a gate | definition + location | Places the creature or item there for the length of the run |
| Place a collector | location + an enabled collection | Places the NPC that takes the collection's tokens |
| Reward online players | item definition + amount | Gives every connected player that many, into the backpack |

A step fires when its minute arrives. When several are due at once - minute 0, or
the catch-up pass after a restart - they fire in list order, so keep the list
sorted by minute.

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
| visit | a region name, or a location and a radius | any online player standing there |
| quest | a quest document and an amount of players | online players who have finished that quest |

A slay counts by definition, so "kill the Orcish Necromancer" cannot be satisfied
by another creature on the same base class. Tamed and summoned creatures never
count, and neither do kills outside the run's window.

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
  shape has no prices.

A stack counts once for each item in it, so 10 gold coins count as 10 and a pile
of boards counts once per board. Points are counted per character, per event,
and the collector shows your balance and the reward list as soon as you can
afford the cheapest reward.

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
5. Validate, then start. The collector appears at the location in the step.

A player double-clicks the collector, picks the item, and gets its points. When
their balance reaches a prize price they pick the prize and it goes to their
backpack. Untick **Donation only** to go back to the flat ratio: the prices and
the drop points go away. When the run ends, the collector is removed with the
rest of the run's placements, and leftover points cannot be spent.

A drop the player cannot carry goes to their bank box, then the ground at their
feet. Turn-ins are counted per character, per event.

## Running it on the night

1. Check the status block, or `[Events status <id>`, for the phase, the last
   outcome and each objective's progress.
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
rather than overwrite them. Delete refuses while the run is live and while other
content depends on the document.

## When it does not work

| Symptom | Cause |
| --- | --- |
| Start refused with errors | A definition, region, quest or class named in the document no longer resolves. Fix it, or force past it |
| A scheduled event never started | It is `Enabled: false`, or the validation gate refused that occurrence; the console says `not started: N validation error(s)` and the run is recorded as *invalid* |
| A step did not fire after a restart | Steps more than five minutes overdue at the first check are skipped rather than replayed |
| Collector is missing | No `Place a collector` step, or the collection is not enabled |
| Rewards went to everyone | `Reward online players` pays every connected player, not only those who fought |
| Steps shifted after an edit | Editing a live document moves its fired positions; stop the run before inserting or removing steps |

**Times.** The document stores UTC; the editor's date input is your local time
(the browser converts), and the status block prints UTC, so the two read oddly
side by side.

**Before you promise a reward:** there is no failure condition (the clock running
out is the only one), no record of who took part, and the activity log is in
memory, so a restart loses it.

Need the internals? `../Engineering/event-engine.md`.
