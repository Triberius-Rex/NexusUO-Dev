# Headless client: check a change without logging in by hand

The headless client is a small program that plays the shard like a player, without a screen. It logs in, walks, speaks, opens windows and reports what the shard sent back. It is for staff and developers: it proves that a command, a gump or an effect actually happens.

It is not a player tool and it is not a client: it draws nothing.

## Before you start

- A GameMaster account with at least one character. Most checks speak a command, so a GameMaster is the usual account.
- The shard running. The client connects to the game port, `2593` on `127.0.0.1`.
- A **copy of the world**, not the live one, for anything that spawns, breaks or burns. A check is a real connection and a real event.

## Running a check

From the repository root:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll run login --account MyGM --password secret
```

Options that every command accepts:

| Option | Meaning |
| --- | --- |
| `--host` | shard address, default `127.0.0.1` |
| `--port` | game port, default `2593` |
| `--account` | account name |
| `--password` | account password |
| `--version` | client version to claim, default `7.0.90.4` |
| `--character` | character name to play, default the first slot |
| `--slot` | character slot to play |

## The commands

| Command | What it does |
| --- | --- |
| `stand [--seconds N]` | Logs in and stays in the world doing nothing, so you can act on the character from your own client. It sends only a ping every 20 seconds, which is what keeps the shard from closing an idle connection. Prints each journal line, effect and window as it arrives, and says why the connection ended. Default one hour, or `Ctrl+C`. |
| `list` | Lists the built-in checks with a sentence each. |
| `run [name or file.json]` | Runs one or more checks. With no name it runs `login`. `--repeat N` runs each N times. |
| `probe [--seconds N] [--use serial] [--say text] [--walk dirs] [--pack] [--all]` | Logs in, reads for a few seconds, and prints what the stream says: your name, serial, map, position, facing, hits, mana, stamina, the item worn on each body layer, the mobiles and items in range, the items inside open containers, the journal, any open window with its buttons and strings, a vendor window with its prices, and a count of every packet id. `--use` uses one serial first, `--say` speaks a line first, `--walk` walks a comma-separated list of directions first, `--pack` opens your own backpack first, and `--all` lists every item in range with its tile instead of the nearest twelve. Use it to check a client-visible fact against what the server believes. |
| `census --seconds N` | Logs in and prints every packet the shard sent, with a count and its size. The first thing to run on a new build. |
| `sniff --seconds N` | Sends the account login and prints whatever comes back, expecting nothing. For when a login fails. |
| `fuzz --rounds N [--random]` | Sends broken input on purpose, then proves the shard still serves a fresh login. |
| `soak --clients N --seconds N` | Opens many sessions at once and reports how many logged in and how many packets each got. |
| `matrix` | Logs in once per client version and says which reached the world. |
| `template MyCheck --out my-check.json` | Writes a check file to edit. |
| `golden --image gump.png --golden gump.golden.png` | Waits for the next window, draws its text into a PNG, and compares it with a stored one. |

The built-in checks:

| Check | What it proves |
| --- | --- |
| `login` | A fresh session reaches the world. |
| `walk` | Two steps north and back arrive, and the shard reports the new position. |
| `flame-text` | `[FlameText` replies and a flame pillar appears near you. |
| `flame-text-word` | `[FlameText TEST` echoes the word it was given. |
| `shard-answers` | A spoken line comes back in the journal. |

## Talking to a vendor

An NPC vendor opens two ways. Right-click it and take `Buy` from the context
menu, which is what a real client does, or stand within one tile and say
`vendor buy`, or say its name and `buy`, as in `Winthrop buy`. `vendor sell` asks
what it will buy from your pack. A spoken line carries its keyword: a line without
its keyword is heard but does nothing. The client adds the keyword for you.

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --say "vendor buy" --account MyGM --password secret
```

A buy window prints as `vendor window 0x0000633A: 38 for sale, 0 wanted` followed
by one `buy <name> <price> gp` line per good.

## Reading a tooltip

A house sign's decay line, `Collapse in: 30 minute(s)`, lives in the sign's
tooltip and nowhere else. Ask for it by serial:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --tooltip 1073785518 --account MyGM --password secret
```

Each line prints with its cliloc number. A line that is only `cliloc 1061638` is
a line whose text the client's own cliloc file supplies; the shard sent the
number and no words. `stand` also prints every tooltip the shard pushes, which
is how the sign countdown can be watched without a screen.

To see the menu itself, pass the serial:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --menu 25402 --account MyGM --password secret
```

It prints each line with its cliloc and flags, then clicks `Buy` and prints the
window. A line marked `(disabled)` is there but cannot be chosen.

## Reading your backpack

The shard sends your backpack's contents only when a client opens it. `--pack`
does that, so each item prints with the pack that holds it. This is how the loot
from a broken IDOC barrel becomes visible.

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --pack --account MyGM --password secret
```

It prints `using backpack 0x40006365`, then one line per item under `items inside
containers`, with its graphic, hue and parent. Every item the shard puts in the
pack, or takes out, also arrives on its own and is listed.

**Nothing in range? Check the facet.** A character on map 0 at the house's
coordinates sees no mobile and no item, because the house is on map 1. `probe`
prints the map it was told, so run it first. `[go <serial>` moves you onto the map
of that serial, and the world appears.

## Writing your own check

Run `template MyCheck --out my-check.json`, then edit the file. A step does what it lists, in this order: act, then wait, then expect.

```json
{
  "Name": "my-check",
  "Description": "One sentence about the thing this proves.",
  "Steps": [
    { "Command": "FlameText HELLO", "Note": "run the command" },
    { "ExpectJournal": "HELLO", "Note": "the reply names the word" },
    { "ExpectEffect": 14089, "ExpectEffectNearRange": 12, "Note": "a pillar appeared" }
  ]
}
```

Fields you can use in a step: `Say`, `Command`, `Walk`, `Use`, `Attack`, `Cast`, `GumpButton`, `GumpSwitches`, `Prompt`, `WaitMs`, `WaitJournal`, `WaitEffect`, `WaitForGumpMs`, `ExpectJournal`, `ExpectMissingJournal`, `ExpectEffect`, `ExpectEffectNearRange`, `ExpectGumpText`, `ExpectGumpButton`, `ExpectMobile`, `ExpectMobileRange`, `ExpectMobileCount`, `ExpectMobileCountRange`, and `Note`.

Run it with `run my-check.json`.

A `Walk` step is a list of directions: `0` north, `1` north-east, `2` east, `3`
south-east, `4` south, `5` south-west, `6` west, `7` north-west. The first refused
step stops the list, and if the first step itself is refused, the check fails:
that is a wall or a missing acknowledgement, not a move.

## Reading the result

A pass prints `PASS <name> in <seconds> s, <packets> packets`. A failure prints the sentence that failed, the journal, and the steps that passed. The exit code is 0 for a pass.

Exit codes: `0` ok, `1` error, `2` the shard sent a packet the client does not know, `3` the fuzz could not log in, `4` the shard stopped answering after fuzzing, `5` no client version worked, `6` some soak sessions failed, `7` a check failed, `8` no window arrived, `9` the picture differs from the stored one.

## When something goes wrong

- **"Unknown server packet 0xNN"** - the shard sends something the client has never seen. That is deliberate: a guessed length would corrupt everything after it. Note the id and ask for it to be taught.
- **"Account has no characters"** - make a character in the client first; the tool never creates one.
- **A timeout while waiting for the character list** - the password, the account name or the login throttle. Try `sniff` to see what the shard answers.
- **A check that passes alone and fails in a crowd** - the shard is busy; give the check its own window `--wait` or run it on a quieter copy.

## Limits

- It never renders: a check says an effect was sent, not that it looks right. Looking still needs a real client.
- It logs in as a normal connection, so the shard's logs, feed and journal show it. Say so in the feed, or use a private port.
- It cannot create characters, move items it does not own, or answer a window it never received.
- `probe` prints map 0 whatever map you are on, because the shard's map change packet is not read yet. If the area looks empty, use `[go <serial>` and look again.
- A staff account is exempt from the shard's client version check, so `matrix` on a staff account says nothing about what players may use.
- The test account the login attempt made is `nobody-here` on this machine; delete it with the admin gump when you are done.

Need the internals? See `../Engineering/headless-client.md`.
