# MyRunUO character profiles

## Purpose

RunUO's MyRunUO published characters on a website. The shard wrote five MySQL
tables every thirty minutes, a separate ASP.NET site read them, and a player had
to sign in again on the site to see their own characters.

NexusUO already serves a web panel from inside the shard, signed in with the game
account. So the copy is not needed at all: the profile is built from the live
world when a page asks for it. There is no database, no timer, no second login
and no out-of-date row.

What players get is the part of MyRunUO people used: a page with their own
characters, and a directory of the characters other players chose to show.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/MyRunUO/CharacterProfile.cs` | The profile model, `Listed`, `Coarse`, `Select` and `Build` |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOApi.cs` | `IKestrelApi` for `/api/myrunuo/*`, the routes and the JSON |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOCommands.cs` | `[PublicChar`, `[PrivateChar`, the console line |
| `Scripts/Mobiles/PlayerMobile.cs` | `PublicMyRunUO` property over the existing `PlayerFlag.PublicMyRunUO` |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/my-characters` serves the page |
| `Server/Crucible/Pages/my-characters.html` | The page, its two lists and the search box |
| `Config/MyRunUO.cfg` | `MyRunUO.Enabled` |
| `Server.Tests/MyRunUOTests.cs` | The skill selection and rounding rules |

The feature sits in `Scripts/`, not `Server/`, for one reason: `PlayerMobile` is
in the script assembly, and `Server` cannot reference it. `KestrelHost` discovers
`IKestrelApi` implementations across the loaded script assemblies, and the static
`Initialize` here is found the same way `DiscordApi.Initialize` is.

## How it works

### Data rules

`CharacterProfiles.Build` copies the fields it needs into a plain object **on the
game thread**, so nothing outside the game loop touches a `Mobile`:

| Field | Source |
| --- | --- |
| `serial` | `Mobile.Serial` |
| `name`, `female` | `Mobile.Name`, `Mobile.Female` |
| `title` | `Titles.ComputeTitle(null, player)` |
| `str`, `dex`, `int` | `RawStr`, `RawDex`, `RawInt` |
| `kills` | `Mobile.Kills` |
| `guild`, `guildAbbreviation` | `Mobile.Guild` |
| `online` | `NetState != null` |
| `public` | `PlayerMobile.PublicMyRunUO` |
| `own` | the viewer's account owns the character |
| `skills` | `Skills`, filtered and sorted (below) |

The flag already existed: `PlayerFlag.PublicMyRunUO = 0x00000100` has been in
`PlayerMobile` since RunUO, and the old save format carries it. Only the property
was missing, so an old save that had it set keeps it.

`Select` is a pure function on a list of `(id, name, value)` triples:

- skill value `0` is dropped, so a new character is an empty table;
- the list is sorted by value, ties by skill id;
- **preview** keeps the three best at `Coarse` value: `Math.Floor(value / 10) * 10`,
  so 67.4 shows 60 and 100 shows 100;
- **full** keeps every skill above zero at its exact value, rounded to one
  decimal place.

**Who is listed.** `Listed` is true only for a `PlayerMobile` that is not deleted,
has `PublicMyRunUO` set, and is below `AccessLevel.Counselor`. Opting in is the
default state of nothing: a character is private until its owner types
`[PublicChar`, which is the safe default for a page that did not exist before.
The counselor cut off is RunUO's `Config.HiddenAccessLevel`, kept so a staff
character does not appear because its owner happened to tick the box.

**Preview in the list, full on the page.** The directory answers with the preview
shape, because a list of strangers should say what a character is for, not
publish a template. Opening one character, or looking at your own, gives the
exact skills.

### Routes

All routes need a web session; the host refuses a request without one before the
handler runs, so there is no token and no anonymous address. `Enabled=False`
makes every route answer `404` with `{"ok":false,...}`.

| Route | Answers |
| --- | --- |
| `GET /api/myrunuo/me` | `{ok, account, characters}` for every character on the session's account, full skills |
| `GET /api/myrunuo/directory?q=` | `{ok, query, characters}` for listed characters whose name contains `q` (case-insensitive), preview skills, at most 200 |
| `GET /api/myrunuo/character?serial=` | `{ok, character}` for one character: any owned by the session's account, otherwise a listed one |

The web session carries only `Username`; the handler maps it back with
`Accounts.GetAccount(username)`. A serial that is not a `PlayerMobile`, a
deleted one, and a private one that is not yours all answer the same
`{"ok":false}`, so the reply does not say whether a character exists.

`World.Mobiles.Values` is walked for the directory. That is a `Dictionary`, so
the walk happens inside `GameThread.Run` like every other read of world state.
Writes set `application/json` and `Cache-Control: no-store`; a profile is live
data, and an online flag from a minute ago is wrong.

### The page

`/my-characters` is served like the other pages and sits in the **Hello World**
group after **Status**, so its access level is the default player one. The page
holds two sections:

- **Your characters** - every character on the account, with a visibility line
  and the hint that names the command to change it;
- **Who else plays** - the directory, with a name search.

Both lists are filled by `fetch` from the two routes. The page renders with
`textContent` only, so a character name that contains markup is shown as text.

## Decisions

- **No MySQL, no ODBC, no copy.** The shard's own state is the source. The old
  `DatabaseCommandQueue`, the five tables and the `_status` row have no
  counterpart, because none of them were needed to answer the question.
- **No ASP.NET site.** The panel is already the site, and it already knows the
  game account. A second application would mean a second login, a second
  deployment and a second set of credentials.
- **Signed in only.** There is no anonymous profile page. "Public" means visible
  to other signed-in players, not to the open internet, which is a smaller
  audience than the old site and a smaller risk.
- **Opt in to be listed.** The old site listed whatever was in the table. A page
  that lists every character by default is a privacy change nobody asked for, so
  the flag decides, and `[PrivateChar` takes the character out again.
- **Three skills at a rough level in the list.** This is the old site's rule,
  kept where it still does something: a directory entry says what a character
  does without giving away a finished template.
- **Staff are never listed.** The old `HiddenAccessLevel` rule, because a
  counselor's test character should not appear in a player page.
- **The switch ships as `True`.** The page shows nothing to anyone who is not
  signed in, and the directory starts empty until players opt in. The old system
  was off in `Config` because it needed a database and a timer; this one needs
  neither.
- **Its own folder.** Deleting `Scripts/Crucible/Frameworks/MyRunUO/` and the
  config file removes the feature; the page case in the host then serves a
  missing file, so remove the case and the nav entry with it.

## Verification

- **Build, 2026-12-09:** `dotnet build NexusUO.sln -v q -p:OutputPath` into the
  temp folder -> **0 errors, 0 warnings**. A build to the repository root failed
  with `MSB3021`/`MSB3027`: a running shard (PID 23112) holds `Server.dll` and
  `Scripts.dll`. The compile itself passed; only the copy was refused, which is
  why the temp output is the check that counts here. The first two attempts
  failed and taught the layout:
  the types `PlayerMobile`, `Titles` and the command attributes do not exist in
  the `Server` assembly, so the folder moved from `Server/Crucible/Frameworks/`
  to `Scripts/Crucible/Frameworks/`; `new Serial(int)` is private, so
  `World.FindMobile(serial)` takes the `int` through the implicit operator.
- **Tests, 2026-12-09:** `dotnet test Server.Tests` -> **26 passed, 0 failed**
  (16 before this change). The ten new cases cover the rounding (`100 -> 100`,
  `99.9 -> 90`, `70.4 -> 70`, `9.9 -> 0`, `0 -> 0`, a negative value), the three
  best of a five-skill set with the exact order and rough values, the full list
  keeping exact values, unused skills dropped, and the empty cases.
- **Run:** not done. The shard that was running is not this chat's process, and
  restarting a shard the operator started is not a doc writer's call. So the page
  was never loaded, no character was marked public and no API answer was read on a
  live shard. A `curl` against the old process would prove nothing, because it
  still has the previous `NexusUO.exe` loaded. The next step is a restart, a
  signed-in visit to `/my-characters`, and one `[PublicChar` in game.

## Gaps

- The page has no per-character history: no deaths, no play time, no account age.
  The old site had none of these either, and each is a new decision about what a
  player may publish.
- The directory is capped at 200 and sorts by name. There is no paging; a shard
  with more than 200 listed characters hides the tail of the alphabet.
- The search is a substring match over the in-memory names. There is no index,
  which is fine at shard scale and wrong at a million characters.
- A signed-in player can see the online flag of every listed character, and the
  page polls only on load and on search. It is not a presence feed.
- Nothing shows guild membership on the page beyond the name and abbreviation,
  and the guild wars that the old `_guilds_wars` table carried are not here.
- The `_status` table the old system wrote for its launcher has no counterpart.
  `/api/discord/status` is the status answer a bot should read.
