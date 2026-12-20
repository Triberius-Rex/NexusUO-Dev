# Headless client: check a change without logging in by hand

The headless client is a small program that plays the shard like a player, without a screen. It logs in, walks, speaks, opens windows and reports what the shard sent back. It is for staff and developers: it proves that a command, a gump or an effect actually happens.

It is not a player tool and it is not a client: it draws nothing.

## Before you start

- A GameMaster account with at least one character, or use `create-character` to make one. Most checks speak a command, so a GameMaster is the usual account.
- The shard running. The client connects to the game port, `2593` on `127.0.0.1`.
- A **copy of the world**, not the live one, for anything that spawns, breaks or burns. A check is a real connection and a real event.

## Running a check

From the repository root:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll run login --account MyGM --password secret
```

Connection options (every command accepts them):

| Option | Meaning |
| --- | --- |
| `--host` | shard address, default `127.0.0.1` |
| `--port` | game port, default `2593` |
| `--account` | account name |
| `--password` | account password |
| `--version` | client version to claim, default `7.0.90.4` |
| `--character` | character name to play, or the name to create, default the first slot |
| `--slot` | character slot to play |
| `--trade-spacing-ms` | wait between trades of the same kind in milliseconds, default `150` (0 to 5000) |

`matrix` also takes `--player-account` (Player account name), `--player-password`
(Player account password), `--player-character` (character on the Player
account, default the first slot) and `--kick-wait` (seconds the Player pass waits
per version, default 22).

## The commands

| Command | What it does |
| --- | --- |
| `create-character --character name [options] --confirm` | Makes one character on the account and enters the world with it. Without `--confirm`, or with a name or option the shard will not accept, it sends nothing and exits 1. Options choose race, gender, city, profession, stats, skills and looks; see below. |
| `stand [--seconds N]` | Logs in and stays in the world doing nothing, so you can act on the character from your own client. It sends only a ping every 20 seconds, which is what keeps the shard from closing an idle connection. Prints each journal line, effect and window as it arrives, and says why the connection ended. Default one hour, or `Ctrl+C`. |
| `list` | Lists the built-in checks with a sentence each. |
| `run [name or file.json]` | Runs one or more checks. With no name it runs `login`. `--repeat N` runs each N times. `--item selector` changes the item the built-in `vendor` check trades (name, graphic or `*`; default `0xF6B`). |
| `probe [--seconds N] [--use serial] [--say text] [--walk dirs] [--menu serial [--sell]] [--tooltip serial] [--war] [--pack] [--all]` | Logs in, reads for a few seconds, and prints what the stream says: your name, serial, map, position, facing, hits, mana, stamina, the item worn on each body layer, the mobiles and items in range, the items inside open containers, the journal, any open window with its buttons and strings, a vendor window with its prices, and a count of every packet id. `--use` uses one serial first, `--say` speaks a line first, `--walk` walks a comma-separated list of directions first, `--menu` opens a context menu (`--sell` presses its Sell line), `--tooltip` asks for a serial's tooltip, `--war` toggles war mode, `--pack` opens your own backpack first, and `--all` lists every item in range with its tile instead of the nearest twelve. Use it to check a client-visible fact against what the server believes. |
| `census --seconds N` | Logs in and prints every packet the shard sent, with a count and its size. The first thing to run on a new build. |
| `sniff --seconds N` | Sends the account login and prints whatever comes back, expecting nothing. For when a login fails. |
| `fuzz --rounds N [--random]` | Sends broken input on purpose, then proves the shard still serves a fresh login. |
| `soak --clients N --seconds N` | Opens many sessions at once and reports how many logged in and how many packets each got. |
| `matrix [--player-account name --player-password pass] [--player-character name] [--kick-wait N]` | Logs in once per client version and says which entered the world. With a Player account it runs a second pass and waits `--kick-wait` seconds (default 22) on each version to see whether the shard disconnects the character. |
| `template MyCheck --out my-check.json` | Writes a check file to edit. |
| `golden --image gump.png --golden gump.golden.png` | Waits for the next window, draws its text into a PNG, and compares it with a stored one. |

## Making a character

Use a **copy of the world** for this: the character is real and stays on the
account.

```text
dotnet Headless/bin/Debug/NexusUO.Headless.dll create-character --character "New Name" \
  --account MyAccount --password secret --port 2594 --confirm
```

Without `--confirm`, the command sends nothing. It prints the account, the shard,
the name and the chosen settings, and exits with code 1. With `--confirm`, it
makes the character and enters the world with it. The account may have no
characters yet.

The defaults are a human male in the first city (New Haven), profession 0, with
30/30/30 stats, Swords 50, and Tactics 50, with no hair and plain shirt and
pants colors. These options change them:

| Option | Meaning |
| --- | --- |
| `--race human\|elf\|gargoyle` | race, default `human` |
| `--gender male\|female` or `--female` | gender, default male |
| `--profession 0..7` | 0 uses your stats and skills; 1 to 7 make the shard use a preset |
| `--stats S,D,I` | strength, dexterity and intelligence, each 10 to 60, adding up to 90 |
| `--skills Name:Value,...` | up to four skills, each value 0 to 50, adding up to 100 or 120 |
| `--city N\|name` | city index or name from New Haven, Yew, Minoc, Britain, Moonglow, Trinsic, Jhelom, Skara Brae, Vesper, Royal City |
| `--skin-hue N` | skin hue, 0 to 65535 |
| `--hair N` | hair style item id, 0 for none |
| `--hair-hue N` | hair hue, 0 to 65535 |
| `--beard N` | beard style item id, 0 for none |
| `--beard-hue N` | beard hue, 0 to 65535 |
| `--shirt-hue N` | shirt hue, 0 to 16383 |
| `--pants-hue N` | pants hue, 0 to 16383 |

The command checks these values against the shard's own limits before it
connects, and refuses bad values with a message and exit code 1. A Siege shard
offers only two cities, so a city index above 1 there fails at creation. Hair,
beard and skin values the race does not allow are ignored or adjusted by the
shard.

Only `create-character` can make a character. Checks and scenario files never
make one.

A name must have 2 to 16 letters. It may have a space, dash, period or
apostrophe, but not at the start and not two in a row. Digits
and other marks are refused. The shard also blocks some words and titles, such
as Lord, Lady, GM, Admin, Seer, Counselor, Mage and Tailor. The command checks
the name before it connects. A bad name sends nothing and leaves no character
behind; the command prints why and exits with code 1.

If the shard still does not accept a name that passed the check, it replaces
it with `Generic Player`. The command then fails and prints the name the
character got.

The built-in checks:

| Check | What it proves |
| --- | --- |
| `login` | A fresh session reaches the world. |
| `walk` | Two steps north and back arrive, and the shard reports the new position. |
| `flame-text` | `[FlameText` replies and a flame pillar appears near you. |
| `flame-text-word` | `[FlameText TEST` echoes the word it was given. |
| `shard-answers` | A spoken line comes back in the journal. |
| `vendor` | A vendor within 8 tiles answers its context menu: the check buys a Torch from the buy window, opens the sell window and sells a Torch back. |
| `house` | The nearest house sign within 5 tiles opens the house window, as owner or friend, with its Information button. |

## Testing the client version rule

A staff account is exempt from the shard's client version check. To test the rule, give `matrix` a Player account as well:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll matrix --account MyGM --password secret \
  --player-account HeadlessPlayer --player-password pass2
```

The main account is tried once per version with a short wait. The Player account is tried with a wait of `--kick-wait` seconds (default 22), longer than the shard's 20-second kick delay. On a version below the required one, `matrix` adds `out-of-date warning gump` when the warning arrives. `disconnected after N s` is a kick; `stayed connected for N s` is not.

What a Player below the required version sees:

- **Warning gump.** A character younger than 10 days, or with less than 25 hours of play time, gets the out-of-date window with the required version, the current version and the patch note. Its OK button sends two chat lines: a reminder line and the character age and play time needed before old clients are kicked.
- **Kick for an old character.** A character older than 10 days with more than 25 hours of play time gets two chat lines (`This server requires your client version be at least ...` and `You will be disconnected in ...`) and is disconnected after 20 seconds. `matrix` reports this as `disconnected after N s`.

Staff accounts are exempt and see no warning.

On this machine the shard takes the required version from the installed client (`7.0.118.46`), so all five versions in `matrix` are below it. The test Player account is `HeadlessPlayer` with character `Headless Player`; its password is in the local, git-ignored `.env.player`.

## Talking to a vendor

An NPC vendor opens two ways. Right-click it and take `Buy` from the context
menu, which is what a real client does, or stand within one tile and say
`vendor buy`, or say its name and `buy`, as in `Winthrop buy`. `vendor sell` asks
what it will buy from your pack, and works only within one tile of the vendor.
A spoken line carries its keyword: a line without its keyword is heard but does
nothing. The client adds the keyword for you.

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --say "vendor buy" --account MyGM --password secret
```

A buy window prints as `vendor window 0x0000633A: 38 for sale, 0 wanted` followed
by one `buy <name> <price> gp` line per good.

To run the scripted vendor check, stand within 8 tiles of a vendor:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll run vendor --account MyGM --password secret
```

It opens the buy window and buys one Torch, then opens the sell window from the
vendor's context menu and sells one Torch back. The nearest vendor must sell a
Torch, and your character needs at least 8 gold in the pack or bank to pay for
it; a staff account of GameMaster rank or higher buys without paying. Add
`--item` to trade another item instead, for example
`run vendor --item 0x0E76` or `run vendor --item *`.

To see the sell window, use the vendor's context menu and press `Sell`:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --menu 25402 --sell --account MyGM --password secret
```

A sell window prints as `vendor window 0x0000633A: 0 for sale, 1 wanted` followed
by one `sell <name> <price> gp` line per item. `--sell` makes `--menu` click the
menu's Sell line instead of Buy.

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

## Checking a house sign

Stand within five tiles of a house sign that you own or are a friend of, then
run:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll run house --account MyGM --password secret
```

It uses the nearest house sign and expects the house window with its Information
button. It does not change the house. A sign of a stranger opens a window with no
page buttons, so the check fails there.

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
prints the map id the shard sent, so run it first. `[go <serial>` moves you onto
the map of that serial, and the world appears.

To see the map id change, move to another facet and back:

```
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --say "[go Felucca" --account MyGM --password secret
dotnet Headless/bin/Debug/NexusUO.Headless.dll probe --say "[go Trammel" --account MyGM --password secret
```

On this shard Felucca is map 0 and Trammel is map 1. Each `probe` starts a new
session. The first command moves the character, and the second moves it back.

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

Fields you can use in a step: `Say`, `Command`, `Walk`, `Use`, `Attack`, `Cast`, `GumpButton`, `GumpSwitches`, `Prompt`, `OpenVendor`, `VendorRange`, `SellWindow`, `Buy`, `BuyAmount`, `Sell`, `SellAmount`, `SellItems`, `UseHouseSign`, `HouseRange`, `WaitMs`, `WaitJournal`, `WaitEffect`, `WaitForGumpMs`, `ExpectJournal`, `ExpectMissingJournal`, `ExpectEffect`, `ExpectEffectNearRange`, `ExpectGumpText`, `ExpectGumpButton`, `ExpectMobile`, `ExpectMobileRange`, `ExpectMobileCount`, `ExpectMobileCountRange`, `ExpectVendorStock`, `ExpectVendorWanted`, and `Note`.

`OpenVendor` opens a vendor near you: give a name fragment, or `*` for the
nearest vendor within `VendorRange` (default 8). `SellWindow` clicks Sell on the
open vendor's menu; it needs at least one item in your pack that the vendor
wants, because the vendor sends no sell window when it wants nothing. `Buy` buys
from the open buy window: give a name fragment, a graphic such as `0xF6B`, or `*`
for the cheapest good. Add `BuyAmount` to buy more than one unit (default 1).
Some vendors send a number instead of a word for a good's name, so a graphic
always works. `Sell` sells a wanted item from the open sell window: give a name
fragment, a graphic, or `*` for the first wanted line. Add `SellAmount` to sell
more than one unit (default 1). On a stack, the shard takes up to the number of
units in the stack. Items that do not stack each have their own line in the sell
window; with a name or graphic, `SellAmount` sells up to that many matching
items, one at a time, and sells fewer if you hold fewer. `*` still takes only
the first wanted line, so it sells one item that does not stack. `SellItems`
takes a list of selectors and sells each one in turn in the same step, with
`SellAmount` applied to each entry. `Buy` still names one item. The shard
trades only what it has in stock or what you hold. If you ask to buy more than
the stock, you get the rest and pay for that amount. The shard drops a Buy or
Sell sent less than 0.1 s after the previous one of the same kind, with no
reply, so the client waits about 0.15 s between repeated trades itself. A
`WaitMs` step between trades is allowed but not needed while the shard keeps
its default delay. `Buy` and `Sell` fail if
the shard does not finish the trade, if the amount is outside 1 to 32767, if
`Buy` gets an end packet but the pack neither loses gold nor gains the item, and,
for `Sell`, if the gold in your pack does not rise. `UseHouseSign` uses the nearest
house sign within `HouseRange`
(default 5). `ExpectVendorStock` and `ExpectVendorWanted` expect at least that
many lines in the buy or sell window.

`GumpButton` matches the button id in the window layout. This includes tile-art buttons, whose id comes before the item, hue, width and height.

Run it with `run my-check.json`.

A `Walk` step is a list of directions: `0` north, `1` north-east, `2` east, `3`
south-east, `4` south, `5` south-west, `6` west, `7` north-west. The first refused
step stops the list, and if the first step itself is refused, the check fails:
that is a wall or a missing acknowledgement, not a move. `probe` and a check's
passed-step list print the step number and the reason where a walk stopped
(`rejected` or `no ack`).

## Reading the result

A pass prints `PASS <name> in <seconds> s, <packets> packets`. A failure prints the sentence that failed, the journal, and the steps that passed. The exit code is 0 for a pass.

Exit codes: `0` ok, `1` error, `2` the shard sent a packet the client does not know, `3` the fuzz could not log in, `4` the shard stopped answering after fuzzing, `5` no client version worked, `6` some soak sessions failed, `7` a check failed, `8` no window arrived, `9` the picture differs from the stored one.

## When something goes wrong

- **"Unknown server packet 0xNN"** - the shard sends something the client has never seen. That is deliberate: a guessed length would corrupt everything after it. Note the id and ask for it to be taught.
- **"Account has no characters"** - this account has no character to play. Make one in a client, or run `create-character --character Name --confirm` on a copy.
- **"create-character will not use the name ..."** - the name breaks the shard's name rules. The command sent nothing and made no character. Change the name and run it again.
- **A timeout while waiting for the character list** - the password, the account name or the login throttle. Try `sniff` to see what the shard answers.
- **A check that passes alone and fails in a crowd** - the shard is busy; give the check its own window `--wait` or run it on a quieter copy.
- **A Buy or Sell step timed out and the shard said nothing** - the shard drops a trade sent too soon after the last trade of the same kind. The client waits about 0.15 s between them, which covers the default delay and a raised delay up to 0.15 s. If an operator raised the shard's trade delay above 0.15 s, run with `--trade-spacing-ms` above that delay, or add a `WaitMs` step of at least that delay between trades. For example, a 0.3 s delay needs `--trade-spacing-ms 300` or a `WaitMs` step of 300 or more.

## Limits

- It never renders: a check says an effect was sent, not that it looks right. Looking still needs a real client.
- It logs in as a normal connection, so the shard's logs, feed and journal show it. Say so in the feed, or use a private port.
- It creates characters only with `create-character --confirm`; you can choose race, gender, city, profession, stats, skills and looks, and the defaults are human male, first city, 30/30/30 stats, Swords 50 and Tactics 50. It checks the name and options before it connects. It cannot delete characters, move items it does not own, or answer a window it never received.
- A walk is a list of directions; the client has no map data and does no pathfinding. It stops at the first refused step or missing acknowledgement and prints where it stopped and why.
- A scripted `Buy` step names one item type. `Sell` names one and `SellItems` takes a list, so one sell step can name several item types. For an item that does not stack, a sell step with `SellAmount` sends one item at a time, spaced by the trade spacing; `*` sells one item.
- A staff account is exempt from the shard's client version check; use `--player-account` to test it. A young Player below the required version gets the out-of-date warning gump and stays connected; only a character older than 10 days with more than 25 hours of play time gets the two chat lines and the kick.
- The client reads the shard's healthbar status packets `0x16` and `0x17`. A staff access change, such as using the Staff Orb, no longer stops a check. Other unknown packets still stop it.
- The test accounts on this machine are `nobody-here` (unused) and `HeadlessPlayer` (character `Headless Player`, used by the matrix; password in `.env.player`). Delete them with the admin gump when you are done.

Need the internals? See `../Engineering/headless-client.md`.
