# Command box

The command box runs one Crucible command from the web panel and shows you the
reply, without the game client. Use it when you want to check a run or reload a
document and the game is not open.

The page is `/console`, and it needs **GameMaster** access. It appears in the
sidebar under **Operations**, after **Shard Feed**.

## Run a line

1. Open `/console`.
2. Type the command, for example `Events status top-prize-test`.
3. Press Enter. The reply appears below the field.

The bracket is optional: `Events list` and `[Events list` are the same line. The
up and down arrows walk through the lines you typed, and **Clear** empties the
output.

The list under **What This Box Runs** shows every line your account may use. To
fill the field from it, click a card. A card leaves out the id, because only you
know which document you want.

## What it runs

| Line | Access | What it answers |
| --- | --- | --- |
| `Events list` | Seer | Every event document with its phase, duration and step count |
| `Events status <id>` | Seer | One run: phase, steps fired, outcome, participants, per-player progress and turn-ins, objectives, next start, validation issues |
| `Events start <id> [force]` | Seer | Starts the run now; `force` starts past validation errors |
| `Events stop <id>` | Seer | Stops the run and pays the top donors |
| `Events reload` | Seer | Re-reads `Encyclopedia/events/` |
| `Quests list` | GameMaster | Every quest document with its objective and reward counts |
| `Quests info <id>` | GameMaster | One document: title, restart rule, chain, requirements, validation issues |
| `Quests chain <chainId>` | GameMaster | Every step of a chain, in order |
| `Quests validate` | GameMaster | Checks every quest document for missing definitions, regions or classes |
| `Quests reload` | GameMaster | Clears the quest cache so edited files are read again |

`PrototypeQuest` also works in place of `Quests`, so a line you know from the
client can be pasted as it is.

The page itself needs GameMaster, so the quest rows are open to anyone who can
open it; the event rows need Seer, which is above GameMaster. The ranks are the
ones the game commands ask for, and the shard checks them again.

The reply is what the command would send to your character, and it goes to the
page instead, not to your client.

## What it does not run

- **Nothing else.** Stock commands such as `[save`, `[shutdown` and `[add` are
  refused, even for an Owner account. So is any word that is not in the table.
- **No target commands.** `[TribeSet`, `[PlaceDoor` and the rest need you to
  click something, and a browser cannot.
- **No spawn commands.** `[SpawnAudit`, `[JsonReload` and the rest are not in the
  table yet; keep using the client for those.

A start or a stop asks for confirmation first. The page shows one question
before it sends the line, and the shard refuses `Events start` or `Events stop`
without the confirmation flag.

## Limits

- A line is 200 characters at most.
- A reply that runs past 200 lines ends with `[more lines cut]`.
- A refused line, or one above your access level, shows in red and does not run.
- One account can run 20 lines in 10 seconds. After that the reply is red and
  says to wait a few seconds.
- The box keeps your last 25 lines in this browser only. They are not sent
  anywhere and not kept on the shard.

## Safe use

- `Events start` and `Events stop` change the running shard. Check the id with
  `Events list` first.
- `Events reload` and `Quests reload` only re-read the files; they do not save.
- A box line is not written to the content audit. It is recorded in the panel
  audit with who, address, outcome and line, shown under **Panel actions** on
  `/journal`. It also appears in **Shard Feed** as a `Command:` line. Tell the
  other staff what you changed.

Need the internals? See `../Engineering/command-box.md`.
