# Quests for authors

**Who this is for:** staff who write quests and staff who place the NPCs that hand them out. The
browser builder needs Seer; the in-game commands need GameMaster.

A quest here is a **document**, not a compiled class. You write it in the Quest Builder at
`/quest-engine`, it is saved as `Encyclopedia/quests/<id>.json`, and any quest giver whose `QuestIds` names
it will offer it. Nothing needs rebuilding and the shard does not need restarting.

## What you are editing

- `Encyclopedia/quests/<id>.json` - one file per quest, with `"kind": "quest"`. The **file name is
  the quest id**, so `circle-of-rot-1-bones.json` is quest `circle-of-rot-1-bones`. Every kind has
  its own folder under `Encyclopedia/`; a quest saved before the split still loads from
  `Encyclopedia/` itself and moves into `quests/` on its next save.
- `Saves/Quests/PrototypeQuests.bin` - the shard's record of who finished what and who is locked out
  and until when. You never edit this; two commands read and clear it.
- `/quest-engine` - the builder. It writes the same files, so a hand edit and a browser save are the
  same thing.

Data quests run on the stock quest machinery: the same offer gump, quest log, objective list and
reward screen as the compiled quests. The stock quests are untouched and keep working.

One rule explains most surprises: **a running quest is a snapshot**. A character who already has the
quest keeps the text, objectives and rewards it was accepted with. Editing the document only changes
what is offered next time.

## Building a quest in the browser

Open `/quest-engine` (Seer or above; below that the page is refused). Pick a quest on the left to
edit, or press **New quest**.

1. **Id** - the file name. Locked once the document exists, because renaming would leave the old
   file behind. Two to 64 characters, lowercase `a-z`, `0-9`, `-` and `_`, starting with a letter or
   digit: the validator refuses anything else.
2. **Name** and **Title** - the name is the document's label; the title is what the quest log shows.
3. **Text** - Description (what the player is asked to do), Offer (spoken when offered), Refuse
   (spoken when declined), In progress (spoken while it runs), Complete (spoken when it ends).
4. **Rules** - Restart delay (seconds) and the One-time quest checkbox. See below; this is the field
   that causes the most confusion.
5. **Chain** - optional. Leave blank for a standalone quest.
6. **Objectives** - press **Add objective** per step. Choose a Kind and the row shows only that
   kind's fields.
7. **Rewards** - press **Add reward**. Gold, or an item by class name or encyclopedia item
   definition. Display name is the line in the reward gump, not a rename of the item. **Hue**
   (0-65535, 0 leaves the item as it is) tints the item, and **Item name** gives the item itself a
   name; **Item name** applies to item rewards only.
8. **Save**. The document is validated first; anything wrong is listed under the editor. A save also
   reloads the store, so the next offer a giver makes already has your change.

**Show JSON** shows the exact document that will be written, **Export JSON** copies it out, and
**Delete** removes the file. Delete is refused while a quest giver's `QuestIds` still names the
quest, which stops you stranding an NPC that offers nothing, and while another document - an event
step, say - names it.

The quest list marks documents with an issue count: they still parse, but they name a type or
definition the shard cannot find. An issue is not always fatal - you may be authoring ahead of the
creature - but a slay objective pointing at a missing definition will never tick.

## Rules: restart delay and one-time

| Setting | Meaning |
| --- | --- |
| `0` | No delay. The quest can be taken again immediately after finishing. |
| positive number | Lockout after completion, in seconds. `3600` is one hour. |
| `-1` | A permanent lock: it can never be taken again, by that character, after quitting or completing. |
| One-time quest ticked | Completion is recorded permanently, whatever the delay says. |

Use **One-time quest** for a step that must happen once. `-1` says almost the same thing but also
locks a character who merely *quits* the quest, and a mid-chain step that is locked can never be
retaken, which is how a chain appears to stall at its second step. Validation shows a warning
when you use `-1`; it is a note, not a refusal, so the quest still saves.

The lockout is per character, and it survives restarts.

## Objective kinds

Every objective shares Name (the line in the quest log) and Seconds; all but a Visit also have an
Amount. A **Seconds** above zero
is a time limit: when it runs out the quest fails. Leave it at 0 for no timer.

| Kind | Use it for | Fields it uses |
| --- | --- | --- |
| `Slay` | Kill N of a creature. | Mode (Definition or Class), Amount, optional Region, optional Quest log label (cliloc) |
| `Obtain` | "Bring me N of these": counts what the player is carrying. | Class (an item), Amount, Take items on completion |
| `Deliver` | Carry an item to an NPC and hand it over. | Class (an item), Amount, Deliver to (class or definition), Recipient name |
| `Visit` | Stand in a place. | Region, **or** Location plus Radius (1-64); optional Must be on foot and Must be at night |
| `Ambush` | Arriving raises guardians; killing them finishes the step. | Definition or Class to spawn, Region or Location plus Radius, Amount, Trigger message; optional Spawn at the player and Only when no other player is there |

Notes that save time:

- **Mode** picks between an encyclopedia definition and a compiled class name. Prefer the
  definition: it counts only creatures spawned from that definition, so ten kinds of lich do not all
  count as the one you named. Class mode counts every creature of that class.
- **Location** is `x,y` or `x,y,map` and defaults to Felucca. **Region** must be a region the shard
  has loaded; check the spelling against `Data/Regions.xml`.
- **Obtain counts what the player carries.** Tick **Take items on completion** to remove that many
  items from the backpack when the quest is turned in. Unticked (the default) leaves them with the
  player. Existing documents stay unticked until you change them. If two consuming objectives need
  the same item, the shard checks the total before it takes anything, so the first step cannot use
  items the second step also needs. A `Deliver` objective always takes its item, because it goes
  through the stock delivery path.
- **Deliver** accepts any mobile, so a writ can be handed back to the same NPC that gave it. Fill in
  either Deliver to (class) or Deliver to (definition), plus a Recipient name for the log.
- **Visit** and **Ambush** are checked when the player moves and once a second as a fallback, so a
  player who steps in and out quickly is still counted. An ambush springs as soon as the player
  crosses into the area.
- **Visit** can require **Must be on foot** (the player must not be mounted) and **Must be at
  night** (game time 22:00 to 03:59). Both must hold for the visit to count; leave them unticked
  for no condition.
- **Ambush** spawns its guardians at the document's location by default. Tick **Spawn at the
  player** to place them on the player's tile instead. Tick **Only when no other player is
  there** to keep the ambush shut while another living player stands at the site. It counts only
  the ones it spawned. A guardian killed by another player re-arms the step instead of completing
  it, and a pet's kill does not count.

## Chains

A chain is three fields on independent documents, not a container:

- **Chain** - a label such as `circle-of-rot`. It groups documents in the builder and in
  `[PrototypeQuest chain`. It gates nothing by itself.
- **Requires** - comma-separated quest ids this character must have **completed** first.
- **Next quest** - offered automatically, on the spot, when this quest is rewarded.

The worked examples in `Encyclopedia/quests/` are `circle-of-rot-1-bones` (obtain ten bones),
`circle-of-rot-2-writ` (deliver the sealed writ back to the giver) and `circle-of-rot-3-site` (stand
in the old grave field and kill the keeper the ambush raises). Step two requires step one; step three
requires both.

Completion is recorded by quest id, so a `Requires` step counts even if it is repeatable and even
after its restart delay expires. Editing a document does not rewrite a chain a character is already
partway through.

## Placing the quest giver

Author a creature definition with `PrototypeQuester` as the base type and the quest ids as an
override:

```json
"baseType": "PrototypeQuester",
"overrides": { "QuestIds": "circle-of-rot-1-bones" }
```

Spawn it with the Prototyping Lab or `[PrototypeSpawn`. On talk it offers the first document in
`QuestIds` that the player can take, using the normal offer gump. A delivery addressed to that NPC is
checked before any offer, which is what makes handing the writ back work.

A player may hold ten quests at once (stock limit). A giver with nothing offerable says so by name
when the only obstacle is an unfinished `Requires` step, and otherwise says "I'm sorry, I have nothing for you at this time"
- the chain report is where to find out why.

## Commands

| Command | Access | What it does |
| --- | --- | --- |
| `[PrototypeQuest list` | GameMaster | Every quest document and chain. |
| `[PrototypeQuest info <id>` | GameMaster | One document: objectives, rewards, chain links. |
| `[PrototypeQuest chain <chainId> [player]` | GameMaster | Walks a chain and prints each step as completed, available or locked (needs ...). Defaults to you; the fastest way to see why a giver is silent. |
| `[PrototypeQuest validate` | GameMaster | Checks every document for missing definitions, regions or classes. |
| `[PrototypeQuest reload` | GameMaster | Clears the definition cache so edited files are read again. |
| `[PrototypeQuest give <id> [player]` | GameMaster | Opens the normal offer gump; accepting takes the same path a player does. |
| `[PrototypeQuest state [player]` | GameMaster | A player's running quests and completion history, with restart times. |
| `[PrototypeQuest clear <id> [player]` | GameMaster | Removes one history record so a test does not wait out a delay. |

## A first quest, end to end

1. `/quest-engine`, **New quest**, Id `gather-firewood`.
2. Title "Firewood for the Widow", Description "Winter is coming. Bring the widow ten logs." Offer
   "Chop me ten logs and I will pay." Complete "That will keep the fire in. Here."
3. Rules: restart delay `0`, One-time quest unticked.
4. Add objective: Kind `Obtain`, Class `Log`, Amount `10`, Name "Logs". Tick **Take items on
   completion** if the widow should take the logs.
5. Add reward: Gold, `500`.
6. **Save**, then `[PrototypeQuest give gather-firewood` to test it on yourself. Walk through the
   offer, collect ten logs, watch the log tick, and take the reward. The logs stay in your pack.
7. Place the giver: a `PrototypeQuester` definition with `QuestIds` set to the id, then
   `[PrototypeSpawn <definition id>`.

`[PrototypeQuest state` afterwards shows the completion and its restart time;
`[PrototypeQuest clear gather-firewood` puts you back to never having done it.

## Quests or events?

Quests and Event Engine documents are different tools. Use a quest when one
character talks to a giver, accepts a task and gets a reward under a one-time
or cooldown rule. Use an event for a shared, scheduled activity: announcements,
spawns, a boss, a turn-in collector, prizes for top donors.

An event cannot replace a quest for one player. Events now record who took
part, keep each player's own progress and turn-ins, and a reward step can pay
only participants who took part or reached a progress minimum. An event still
has no per-player accept, completion, cooldown or quest-log entry, and no
escort, skill training, dialogue or puzzle steps. A quest objective can check
that online players finished a quest document, but the event does not start or
finish quests. A collection can take listed items at a collector for points
and prizes, which is the closest event shape to a fetch quest, but it has no
accept, completion or one-time limit.

The full comparison, with counts from the stock quests, is in
`../Engineering/quest-themes-and-event-gaps.md`.

## When something is wrong

- **The giver offers nothing.** Run `[PrototypeQuest chain <chain> <your character>`. `locked (needs
  ...)` is an unfinished `Requires` step; `completed` with a one-time flag is history. Check the
  giver's `QuestIds` spelling too.
- **The giver says the quest is not available but the chain says available.** You are probably at the
  ten-quest cap. Finish or drop a quest.
- **A document refuses to save.** The issues list under the editor names the field. The usual causes
  are a missing definition (`Slay` definition misspelled), a `Visit` with neither region nor
  location, a `Deliver` with no recipient, or a radius outside 1-64.
- **A slay objective never ticks.** The definition id must be the one on the creature actually
  spawned; class mode is broader and will tick on things you did not intend.
- **An objective stays at 0.** `Obtain` counts the backpack once a second, so items in a container
  inside the pack count but a bank box does not. `Visit` needs a loaded region.
- **A change did not take effect for a character.** They already have the quest; a running quest is
  a snapshot. `[PrototypeQuest clear` plus giving it again is the test.
- **Save reports the document changed underneath you.** Someone else saved it - the page refuses to
  overwrite. Press **Refresh** and reapply.
- **Delete is refused.** A quest giver's `QuestIds` still names the quest, or another document
  names it. Change or remove that reference first.
- **You land back on the home page.** `/quest-engine` needs Seer, the same rank the Prototyping Lab
  needs, because both write the authoring store. A page above your level sends you back to the home
  page; the API behind it answers `403`.

Need the internals? `../Engineering/quest-engine.md`.
