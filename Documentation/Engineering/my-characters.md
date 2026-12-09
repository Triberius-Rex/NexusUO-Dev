# MyRunUO character profiles

## Purpose

RunUO's MyRunUO published characters on a website. The shard wrote five MySQL
tables every thirty minutes, a separate ASP.NET site read them, and a player had
to sign in again on the site to see their own characters.

NexusUO already serves a web panel from inside the shard, signed in with the game
account. So the copy is not needed at all: the profile is built from the live
world when a page asks for it. There is no database, no timer, no second login
and no out-of-date row.

The page has two jobs, and the second one decided the design:

- show a player their own characters, with stats and skills;
- publish **every** player character's build, so a player can read a finished
  template before spending a skill scroll on it, and staff can compare the builds
  that are popular this month and put a balance pass where it is needed.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/MyRunUO/CharacterProfile.cs` | The profile model, `Listed`, `Select` and `Build` |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOApi.cs` | `IKestrelApi` for `/api/myrunuo/*`, the routes, the ordering and the JSON |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOCommands.cs` | `[PublicChar`, `[PrivateChar`, the console line |
| `Scripts/Mobiles/PlayerMobile.cs` | `PrivateMyRunUO` property over the existing `PlayerFlag.PublicMyRunUO` |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/my-characters` serves the page |
| `Server/Crucible/Pages/my-characters.html` | The page, its two lists and the search box |
| `Config/MyRunUO.cfg` | `MyRunUO.Enabled` |
| `Server.Tests/MyRunUOTests.cs` | The skill selection rules and the listing guard |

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
| `listed` | `!PlayerMobile.PrivateMyRunUO` |
| `own` | the viewer's account owns the character |
| `skills` | `Skills`, filtered and sorted (below) |

`Select` is a pure function on a list of `(id, name, value)` triples:

- skill value `0` is dropped, so a new character is an empty table;
- the list is sorted by value, ties by skill id;
- every trained skill is kept at its exact value, rounded to one decimal place.

There is one shape, not two. The page, the directory and `/me` all carry the
full list.

**Who is listed.** `Listed` is true for any `PlayerMobile` that is not deleted,
has `AccessLevel < Counselor`, and has not been set private. A player who does
not want to be in the directory types `[PrivateChar`; `[PublicChar` clears the
flag again.

The flag is `PlayerFlag.PublicMyRunUO = 0x00000100`, which has been in the engine
since RunUO, and the old save format carries it. The name belongs to the core
enum, so the script-side property is called `PrivateMyRunUO` and reads the same
bit **inverted**: set means hidden. A character saved while the earlier opt-in
rule was in place keeps the bit, so it would arrive hidden; that rule never
shipped in a commit, which is why the inversion cost nothing.

### Routes

All routes need a web session; the host refuses a request without one before the
handler runs, so there is no token and no anonymous address. `Enabled=False`
makes every route answer `404` with `{"ok":false,...}`.

| Route | Answers |
| --- | --- |
| `GET /api/myrunuo/me` | `{ok, account, characters}` for every character on the session's account, with full skills, sorted by name |
| `GET /api/myrunuo/directory?q=` | `{ok, query, characters}` for listed characters whose name contains `q` (case-insensitive), full skills, strongest first, at most 200 |
| `GET /api/myrunuo/character?serial=` | `{ok, character}` for one character: any owned by the session's account, otherwise a listed one |

The web session carries only `Username`; the handler maps it back with
`Accounts.GetAccount(username)`. A serial that is not a `PlayerMobile`, a deleted
one, and a private one that is not yours all answer the same `{"ok":false}`, so
the reply does not say whether a character exists.

`World.Mobiles.Values` is walked for the directory. That is a `Dictionary`, so
the walk happens inside `GameThread.Run` like every other read of world state.
Writes set `application/json` and `Cache-Control: no-store`; a profile is live
data, and an online flag from a minute ago is wrong.

The directory is ordered by total skill points, highest first, then by name.
That is what the 200 entry cap is for: it drops the weakest characters, not the
end of the alphabet, and a busy shard still opens on the builds people are
actually playing.

### The page

`/my-characters` is served like the other pages and sits in the **Hello World**
group after **Status**, so its access level is the default player one. The page
holds two sections:

- **Your characters** - every character on the account, with a visibility line
  and the hint that names the command to change it;
- **Who else plays** - the directory, its full skills and a name search.

Both lists are filled by `fetch` from the two routes, and the directory loads on
open, so the builds are there before anyone types a name. The page renders with
`textContent` only, so a character name that contains markup is shown as text.

## Decisions

- **No MySQL, no ODBC, no copy.** The shard's own state is the source. The old
  `DatabaseCommandQueue`, the five tables and the `_status` row have no
  counterpart, because none of them were needed to answer the question.
- **No ASP.NET site.** The panel is already the site, and it already knows the
  game account. A second application would mean a second login, a second
  deployment and a second set of credentials.
- **Listed by default.** The build is the content people want to read. Opt-in
  listing hides exactly the characters worth studying, and the player who most
  needs a template never ticks a box. The cost is that privacy is now a command,
  `[PrivateChar`, instead of silence. Rejected: the old opt-in rule, which made
  the directory empty on a new shard and useless as a balancing tool.
- **Every trained skill, exact.** Rejected: the old site's "three best skills,
  rounded down to ten". A rounded, truncated list cannot be read as a template
  and cannot be compared with another character, so it defeated both reasons the
  directory exists.
- **Strongest first.** Rejected: alphabetical order, which with a 200 entry cap
  hides most of the shard and says nothing about which builds are popular.
  Total skill points are a rough measure of a finished character and push mules
  and bank characters to the bottom.
- **Signed in only.** There is no anonymous profile page. The directory is
  visible to every player with a game account and password, not to the open
  internet, which keeps the scraping and the load off the panel.
- **Staff are never listed.** The old `HiddenAccessLevel` rule, because a
  counselor's test character is not a player build and should not appear in the
  comparison.
- **The switch ships as `True`.** The page shows nothing to anyone who is not
  signed in. The old system was off in `Config` because it needed a database and
  a timer; this one needs neither.
- **Its own folder.** Deleting `Scripts/Crucible/Frameworks/MyRunUO/` and the
  config file removes the feature; the page case in the host then serves a
  missing file, so remove the case and the nav entry with it.

## Verification

- **Build, 2026-12-09:** `dotnet build NexusUO.sln -v q
  -p:OutputPath="$TEMP/nexusbuild-myrunuo2/"` -> **0 errors, 4 warnings** (the
  baseline `CS8632` x2 and `CA2022` x2). Built to a temp folder because a shard
  the operator started holds `Server.dll` and `Scripts.dll` in the repository
  root; a root build fails with `MSB3021`/`MSB3027`.
- **Tests, 2026-12-09:** `dotnet test Server.Tests` -> **22 passed, 0 failed**
  (16 before the feature, 6 in `MyRunUOTests`). The cases cover the full list
  keeping exact values and order, ties by skill id, unused skills dropped, one
  decimal place, the empty and null list, and `Listed(null)` being false.
  The default-listed rule itself is not unit tested: it reads a `PlayerMobile`
  in a world, which the test project does not build.
- **Run:** not done. The shard that was running is not this chat's process, and
  restarting a shard the operator started is not a doc writer's call. So the page
  was never loaded, no `[PrivateChar` was typed and no API answer was read on a
  live shard. A `curl` against the old process would prove nothing, because it
  still has the previous `NexusUO.exe` loaded. The next step is a restart, a
  signed-in visit to `/my-characters`, and one `[PrivateChar` in game.

## Gaps

- The directory is capped at 200 by total skill. A shard with more than 200
  played characters hides the weakest, and there is no paging.
- The page has no per-character history: no deaths, no play time, no account
  age. The old site had none of these either, and each is a new decision about
  what a player may publish.
- Total skill points do not separate a template from a crafter or a bard with
  many cheap skills. The order is a sort key, not a rating.
- The search is a substring match over the in-memory names. There is no index,
  which is fine at shard scale and wrong at a million characters.
- A signed-in player can see the online flag of every listed character, and the
  page reads the shard only when it opens or when a search runs. It is not a
  presence feed.
- Nothing shows guild membership on the page beyond the name and abbreviation,
  and the guild wars that the old `_guilds_wars` table carried are not here.
- The `_status` table the old system wrote for its launcher has no counterpart.
  `/api/discord/status` is the status answer a bot should read.
