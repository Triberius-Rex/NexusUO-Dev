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

- show a player their own characters as small cards, opening a full detail
  card with a paper doll when one is clicked;
- publish **every** listed player character's build, so a player can search by
  character name, guild name or guild abbreviation to read a finished template
  before spending a skill scroll on it, and staff can compare the builds that
  are popular this month and put a balance pass where it is needed. A guild or
  abbreviation search returns every listed member of that guild.

## File map

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/MyRunUO/CharacterProfile.cs` | The profile model, `Listed`, `Matches`, `Select` and `Build` |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOApi.cs` | `IKestrelApi` for `/api/myrunuo/*`, the routes, the ordering, the guild-aware search and the JSON/PNG answers |
| `Scripts/Crucible/Frameworks/MyRunUO/PaperDollRenderer.cs` | Captures appearance on the game thread and picks the body gump |
| `Scripts/Crucible/Frameworks/MyRunUO/PaperDollArt.cs` | Reads the client gump archive, `tiledata.mul` and `hues.mul` directly and draws the RGBA PNG without GDI+ |
| `Scripts/Crucible/Frameworks/MyRunUO/MyRunUOCommands.cs` | `[PublicChar`, `[PrivateChar`, the console line |
| `Scripts/Mobiles/PlayerMobile.cs` | `PrivateMyRunUO` over `PlayerFlag.PublicMyRunUO`, daily play-time buckets and save version 43 |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/my-characters` serves the page |
| `Server/Crucible/Pages/my-characters.html` | Compact character cards, the detail dialog with paper doll, and the search box |
| `Config/MyRunUO.cfg` | `MyRunUO.Enabled` |
| `Server.Tests/MyRunUOTests.cs` | The skill selection rules, history format helpers, the listing guard and the name/guild search rules |
| `Server.Tests/DailyPlayTimeTests.cs` | UTC midnight split, same-day addition, 30-day pruning and empty sessions |
| `Server.Tests/PlayTimeFlushTests.cs` | The `FoldPlayTime` rules used when play time is saved and at logout |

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
| `deaths` | `Mobile.Deaths` |
| `playTimeSeconds` | `CharacterProfiles.WholeSeconds(player.GameTime)`, including the current session while online |
| `accountAgeDays` | `CharacterProfiles.WholeDays(player.Account.Age)`, zero without an account |
| `lastOnline` | `CharacterProfiles.FormatUtc(player.LastOnline)`, null when never recorded |
| `dailyPlayTime` | `PlayerMobile.GetDailyPlayTime()`, newest 7 UTC days with time as `date` and `seconds` |
| `guild`, `guildAbbreviation` | `Mobile.Guild` |
| `online` | `NetState != null` |
| `listed` | `CharacterProfiles.Listed(player)`, so staff and private characters are false |
| `staff` | `AccessLevel >= AccessLevel.Counselor` |
| `own` | the viewer's account owns the character |
| `skills` | `Skills` using `skill.NonRacialValue`, filtered and sorted (below) |

`Select` is a pure function on a list of `(id, name, value)` triples:

- a skill value below `0.1` is dropped, so a new character is an empty table;
- the list is sorted by value, ties by skill id;
- every skill at `0.1` or above is kept at its exact value, rounded to one decimal place.

`Build` reads `skill.NonRacialValue`, not `skill.Value`. `Skill.Value` raises
low skills to the racial bonus, so a Human's Jack of All Trades puts 20 on every
skill; the client's skill update packets use `NonRacialValue`, and the page does
the same. Gargoyle's Throwing/Imbuing racial bonus is filtered out by the same
property, and non-Human skills are unchanged.

There is one shape, not two. The page, the directory and `/me` all carry the
full list. The small card on the page shows only `name`, `title` and `guild`
(with `guildAbbreviation`), and clicking it fetches `/api/myrunuo/character` for
the full detail card and `/api/myrunuo/paperdoll` for the portrait.

**Who is listed.** `Listed` is true for any `PlayerMobile` that is not deleted,
has `AccessLevel < Counselor`, and has not been set private. A player who does
not want to be in the directory types `[PrivateChar`; `[PublicChar` clears the
flag again. Both commands answer a staff character with one line saying staff
characters are never listed, so the reply matches the directory.

`Build` sets `listed` from `CharacterProfiles.Listed(player)` and also carries
`staff`. An own staff character's card therefore says it is hidden and shows
"Staff characters are never shown to other players." instead of a command hint.

**Per-day play time.** `PlayerMobile.m_DailyPlayTime` keeps at most 30 UTC-day
buckets, keyed by day number (`DailyPlayTimeKey`) with a `TimeSpan` value.
`OnDisconnected` passes the session's `m_SessionStart` and logout time to
`RecordDailyPlayTime`, which adds the elapsed time and splits chunks at UTC
midnight; buckets older than 30 days are removed. `Serialize` writes the bucket
count and pairs as the first field after the save version, and `Deserialize`
reads them in `case 43`; older saves start with an empty dictionary. The profile
sends the newest 7 recorded days with time as `dailyPlayTime`, and the card
prints each UTC date with its duration.

The flag is `PlayerFlag.PublicMyRunUO = 0x00000100`, which has been in the engine
since RunUO, and the old save format carries it. The name belongs to the core
enum, so the script-side property is called `PrivateMyRunUO` and reads that same
bit: set means hidden. A character saved while the earlier opt-in
rule was in place keeps the bit, so it would arrive hidden; that rule never
shipped in a commit, which is why the polarity cost nothing.

### Routes

All routes need a web session; the host refuses a request without one before the
handler runs, so there is no token and no anonymous address. `Enabled=False`
makes every route answer `404` with `{"ok":false,...}`.

| Route | Answers |
| --- | --- |
| `GET /api/myrunuo/me` | `{ok, account, characters}` for every character on the session's account, with full skills, sorted by name |
| `GET /api/myrunuo/directory?q=&page=` | `{ok, query, page, pageSize, total, hasMore, guilds, characters}` for listed characters whose name, guild name or guild abbreviation contains `q` (case-insensitive), full skills, strongest first, at most 200 per page; `guilds` carries `{name, abbreviation, website}` for each matching guild that has a listed member in the results |
| `GET /api/myrunuo/character?serial=` | `{ok, character}` for one own or listed character; `400` without a valid serial, `404` for an unknown/private character |
| `GET /api/myrunuo/paperdoll?serial=` | A `260x237` PNG of the character's paper doll for one own or listed character; `400` without a valid serial, `404` for an unknown/private character, `503` when the client gump, tiledata or hues files are unavailable |

The web session carries only `Username`; the handler maps it back with
`Accounts.GetAccount(username)`. `Character` and `PaperDoll` both use
`FindAccessiblePlayer`; a serial that is not a `PlayerMobile`, a deleted one,
and a private one that is not yours all answer the same `404` `{"ok":false}`, so
the reply does not say whether a character exists. A missing or non-numeric
serial answers `400`.

`World.Mobiles.Values` is walked for the directory. That is a `Dictionary`, so
the walk happens inside `GameThread.Run` like every other read of world state.
Writes set `application/json` and `Cache-Control: no-store`; a profile is live
data, and an online flag from a minute ago is wrong.

The directory is ordered by total skill points, highest first, then by name.
It is served in pages of `CharacterProfiles.DirectoryLimit` (200). `page` is
1-based; a missing or invalid value is page 1. `total` is the number of listed
characters left after the search filter, and `hasMore` says whether a later page
exists. Ordering happens before the slice, so later pages carry the weaker
characters and the client can walk the whole directory.

**Guild-aware search.** `CharacterProfiles.Matches` checks the trimmed query
against `player.Name`, `player.Guild?.Name` and `player.Guild?.Abbreviation`
with `OrdinalIgnoreCase`. Every member of a guild carries the same guild name
and abbreviation, so searching by a guild name or abbreviation returns all of
that guild's **listed** members. Hidden characters and staff stay excluded by
`CharacterProfiles.Listed`; the search does not bypass privacy. A blank query
still returns every listed character, as before.

**Guild card.** When the query matches a guild's name or abbreviation, the
directory answer also carries `guilds`. A guild is included only when it is not
`Disbanded`, its name or abbreviation contains the trimmed query
(`CharacterProfiles.GuildMatches`), and at least one listed member of it matched
the same query, so a search never shows a guild card with no visible members.
A blank query returns an empty `guilds` list. Each entry carries `name`,
`abbreviation` and `website`; the website comes from `Guild.Website` through
`CharacterProfiles.SafeWebsite`, which accepts only absolute `http`/`https`
links and puts `https://` in front of a bare host. Any other scheme, a value
with whitespace or an unparsable value becomes `null`, so the page shows the
guild name without a link. Guild entries are sorted by name.

**Paper doll route.** `PaperDollRenderer.Capture` runs inside `GameThread.Run`
and copies the race/gender body choice, skin hue, hair/beard and the equipped
layers' item graphics and hues into a plain `PaperDollSnapshot`. `PaperDollRenderer.RenderPng`
runs on a worker task and calls `PaperDollArt.RenderPng`, which reads the local
client files directly with no GDI+ and no `Ultima.dll`. The gump archive is
`gumpartLegacyMUL.uop` when present (zlib and Mythic compressed entries,
move-to-front coding and the UOFiddler hash lookup), with
`gumpidx.mul`/`gumpart.mul` as the legacy fallback. The client `tiledata.mul`
supplies each item's `Animation` and `PartialHue` flag (64-bit flag layout for
the 7.0.9.0 file size, 32-bit otherwise), and client `hues.mul` supplies the
32-colour hue ramps. The renderer reads body gump `0x0C`/`0x0D` (human),
`0x0E`/`0x0F` (elf), `0x29A`/`0x299` (gargoyle), computes item gump
`50000 + Animation` for male and `60000 + Animation` for female, and falls back
to the male gump when the female gump is missing. The server-side
`Server.TileData` copy is not used, because the client table is the one paired
with the gump art. Layers are drawn back to front in the client order (`Cloak`,
`Shirt`, `Pants`, `Shoes`, `InnerLegs`, `Arms`, `InnerTorso`, `MiddleTorso`,
`Ring`, `Bracelet`, `Face`, `Gloves`, `OuterLegs`, `OuterTorso`, `Waist`, `Neck`,
`Hair`, `FacialHair`, `Earrings`, `Helm`, `OneHanded`, `TwoHanded`, `Talisman`);
the backpack is omitted. Skin uses the body gump's grey-only tint, item hues
use the client `PartialHue` flag, and hair/beard fall back to
`HairItemID`/`FacialHairItemID` when no layer item exists. The client directory
comes from the same resolver as the spawn map (`Config/DataPath.cfg` through
`SpawnMapRenderer.ResolveClientDirectory`), so no new art files are added. The
canvas is `260x237` RGBA, encoded with `PngWriter(..., alpha: true)`; the loaded
archive, tile table and hues are cached per client directory, with at most 128
decoded gumps. The route answers `Cache-Control: no-store`, takes the same
own-or-listed access rule as `/character`, and works on Windows and Linux
wherever those client files exist. The UOFiddler (Beerware) format rules are
noted in `PaperDollArt.cs` and `licensing.md`.

### The page

`/my-characters` is served like the other pages and sits in the **Hello World**
group after **Status**, so its access level is the default player one. The
sidebar entry and page heading are **My NexusUO**; the route stays
`/my-characters`. The page holds two sections:

- **Your characters** - every character on the account as a small card with
  **Name**, **Title** and, when present, **Guild** (name and abbreviation).
  Clicking a card opens the detail dialog, which fetches the full profile and
  shows the same information as before (visibility, title, guild, stats, play
  time, daily play time, account age, last online, skills and the own hint) on
  the left, directly opposite the character's paper doll image on the right.
  The two columns share the width equally, with symmetric padding around the
  dialog content so each side gets the same buffer and blank space;
- **Who else plays** - the search box and **Search** for character name, guild
  name or guild abbreviation, a full-width guild card below the search bar and
  before the result cards when the query matches a guild, compact result cards, a
  line saying how many characters are shown out of the total, and **Show more
  characters** to append the next page. A guild card shows the guild name and,
  when the guild has a safe website set, an external link to it that opens in a
  new tab with `noopener noreferrer`. The page builds the link with
  `new URL()` and keeps only `http`/`https`, as a second check beside the API.
  **Show more characters** keeps the guild cards from the original search.

Only the account's own characters load on open; the directory is requested only
when the search form is submitted, so the default page does not expose other
players' characters. **Show more characters** uses the last submitted query, not
the live input text, and a request sequence number ignores stale search
responses. The detail dialog closes with its button, a backdrop click or Escape,
and returns focus to the card that opened it. Both lists and the detail dialog
render with `textContent` only, so a character name or guild name that contains
markup is shown as text.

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
- **History fields.** Deaths, play time, account age and last-online time are already saved on the mobile or its account, so the profile stays live with no new table. Play time uses `GameTime`, which includes the current session while the character is online; account age is whole days since `IAccount.Created`; last-online uses `LastOnline`, stored as UTC seconds (`FormatUtc` keeps the saved ticks as UTC even after the save reader loses the `DateTimeKind`), and the card says **Online now** while online. Rejected: character creation date (not asked for and another privacy choice) and a history log (needs storage this system deliberately does not have).
- **Per-day play time in the character save.** `PlayerMobile.m_DailyPlayTime` holds at most 30 UTC-day buckets, filled in `OnDisconnected` and split at UTC midnight. Old saves load empty; the `PlayerMobile` save version moves from 42 to 43. Rejected: a separate JSON session log (second source of truth and cleanup work), a database table (the system has none), and deriving days from `m_GameTime` (it cannot say which day the time belonged to).
- **Every visible skill, exact.** `CharacterProfiles.Select` keeps skills with
  a value of `0.1` or higher and drops lower values, because a lower skill would
  show as `0.0` at one decimal place. Rejected: the old site's "three best skills,
  rounded down to ten". A rounded, truncated list cannot be read as a template
  and cannot be compared with another character, so it defeated both reasons the
  directory exists.
- **Strongest first.** Rejected: alphabetical order, which says nothing about
  which builds are popular. Total skill points are a rough measure of a
  finished character and push mules and bank characters to the bottom. The page
  size is 200 and later pages continue the same order.
- **Signed in only.** There is no anonymous profile page. The directory is
  visible to every player with a game account and password, not to the open
  internet, which keeps the scraping and the load off the panel.
- **Staff are never listed.** The old `HiddenAccessLevel` rule, because a
  counselor's test character is not a player build and should not appear in the
  comparison.
- **The switch ships as `True`.** The page shows nothing to anyone who is not
  signed in. The old system was off in `Config` because it needed a database and
  a timer; this one needs neither.
- **Compact cards and a detail dialog.** Name, title and guild fit in a small
  card; the full build and paper doll are loaded on demand, which keeps the own
  list and guild search results scannable. Rejected: showing every field and the
  doll on each card, which made a guild search unreadable.
- **Guild-aware substring search.** Characters match by name, guild name or
  guild abbreviation, in any case. Searching by guild or abbreviation naturally
  returns all listed members because they share the guild fields. Rejected: a
  separate guild picker (an extra step) and an exact-match-only guild search
  (misses a partial name).
- **Guild card with the leader's website.** A guild leader sets a website in
  the guild gump; the card repeats the same name/abbreviation match as the
  search and links to that website when it is a safe web address. Rejected:
  putting the link on every character card (noise in the results) and showing a
  card for every guild on a blank search (a wall of cards before the list).
- **Paper doll from client gumps, without GDI+.** The client already has the
  art, so the server composes the same body and item gumps into a PNG and the
  page needs no new asset; it shows the character's current equipment and hues.
  `PaperDollArt.cs` reads the UOP/MUL gump archive, `tiledata.mul` and
  `hues.mul` directly, so the route no longer needs `Ultima.dll` or Windows
  GDI+ and works on Linux; its output was compared pixel-for-pixel with the old
  GDI+ renderer on Windows. The gump animation is read from the client
  `tiledata.mul`, not `Server.TileData`, because the client table is the one the
  gump indices match. Rejected: keeping the Windows-only `Ultima.dll` path
  (Linux answered `503`), adding an image library (the repo already has a
  portable `PngWriter`), and a static placeholder or the in-game paperdoll packet
  (which carries only a serial and title; the client composes the art locally).
- **Non-racial skills on the page.** `Build` uses `skill.NonRacialValue` so a
  Human's Jack of All Trades does not put 20 on every skill. Rejected:
  `skill.Base`, which would also hide stat-based and item skill modifiers that
  the client's own skill list shows.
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
- **Run, 2026-12-09:** not done at that time; the shard was not this chat's
  process and had not been restarted on the feature.
- **Build and tests, 2026-12-17 (history fields):** `dotnet build NexusUO.sln -v q`
  -> **0 warnings, 0 errors**; `dotnet test Server.Tests --no-restore --filter
  FullyQualifiedName~MyRunUOTests -v q` -> **7 passed, 0 failed**. Earlier on
  the same day the paging build was 0 warnings, 0 errors and 6 passed, 0 failed.
- **Live, 2026-12-17:** the shard restarted on the new build. Signed-in calls
  through `https://localhost:5001`: `/api/myrunuo/directory?page=1` answered
  `page` 1, `pageSize` 200, `total` 3, `hasMore` false with **Headless Player**,
  EvtAlpha and EvtBeta; `page=2` answered `characters: []`, `total` 3 and
  `hasMore` false; `page=abc` answered `page` 1. `/my-characters` served the
  **Show more characters** button and the new script. As `BuffyAdmin`,
  `/api/myrunuo/me` answered Demo Dana with `listed: false`, `staff: true` and
  `own: true`. A headless probe as Demo Dana typed `[PublicChar` and
  `[PrivateChar`; each answered `Staff characters are never listed in the My
  Characters directory.` **Not verified:** the page was not rendered in a
  browser (Chromium refuses this shard's self-signed certificate), so the
  **Show more characters** click and the count line were checked only through
  the served page text and the API answers.
- **Live history check, 2026-12-17:** signed-in `/api/myrunuo/me` and
  `/api/myrunuo/directory` carry `deaths`, `playTimeSeconds` and
  `accountAgeDays`; the served `/my-characters` page carries the **Deaths**
  stat and the **Play time** and **Account age** lines. **Not verified:** the
  card was not rendered in a browser (self-signed certificate), so the text
  formatting of play time and account age was checked by reading the page
  script and the JSON values only.
- **Last-online build and check, 2026-12-17:** `dotnet build NexusUO.sln -v q`
  -> **0 warnings, 0 errors**; `dotnet test Server.Tests --no-restore --filter
  FullyQualifiedName~MyRunUOTests -v q` -> **8 passed, 0 failed**. On the
  restarted shard, signed-in `/api/myrunuo/directory` carries `lastOnline` as a
  UTC timestamp for the offline characters; `/my-characters` contains the
  **Last online** line, the `formatWhen` helper and **Online now** text.
  **Not verified:** browser rendering (self-signed certificate) and an online
  card showing **Online now** in a browser.
- **Daily buckets build and tests, 2026-12-17:** `dotnet build NexusUO.sln -v q`
  -> **0 warnings, 0 errors**; `dotnet test Server.Tests --no-restore --filter
  "FullyQualifiedName~MyRunUOTests|FullyQualifiedName~DailyPlayTimeTests" -v q`
  -> **12 passed, 0 failed** (8 profile tests and 4 daily bucket tests covering
  the UTC midnight split, same-day addition, 30-day pruning and empty sessions).
- **Daily buckets live, 2026-12-17:** the shard restarted on the version 43
  build and loaded the old version 42 saves: Headless Player answered
  `dailyPlayTime: []` before any new session. A headless probe entered the world
  for 4 s and disconnected; `/api/myrunuo/me` then answered `playTimeSeconds`
  157 (previously 153) and `dailyPlayTime` `[{"date":"2026-12-17","seconds":4}]`.
  The served `/my-characters` page contains **Daily play time (UTC)** and
  `dailyPlayTime`. The shard was stopped with a save and started again on the
  same build, then `/api/myrunuo/me` answered the same 4 s bucket, so the
  version 43 bucket survived save and load. **Not verified:** a live session
  across UTC midnight (covered by the unit test only), a crash losing the
  current session, 30-day pruning with real saves (unit test only), and browser
  rendering (self-signed certificate).
- **Compact cards, detail and paper doll build and tests, 2026-12-17:**
  `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**;
  `dotnet test Server.Tests --no-restore --filter "FullyQualifiedName~MyRunUOTests|FullyQualifiedName~DailyPlayTimeTests" -v q`
  -> **15 passed, 0 failed** (11 profile/search tests and 4 daily bucket tests;
  the three new cases cover character-name, guild-name and guild-abbreviation
  matches, every member of one guild matching the same guild fields, and query
  trimming/blank/null handling).
- **Live compact cards, search and paper doll, 2026-12-17:** after stopping the
  shard with `shutdown.request` and restarting on the built binaries, signed-in
  `GET /my-characters` served the compact-card script, the detail dialog,
  **Paper doll of** text, the **Who else plays** search section and the new guild
  placeholder; the page script still calls `loadOwn()` on open and does not call
  the directory until the form is submitted. `/api/myrunuo/me` answered one own
  card (**Headless Player**, serial 18134); `/api/myrunuo/directory?q=headless`
  answered 1 character, an unknown query answered `total: 0`, and an empty query
  answered the 3 listed characters. The live characters have no guild, so guild
  matching was checked by the unit tests only. `/api/myrunuo/paperdoll?serial=18134`
  answered `200 image/png` with `Cache-Control: no-store` and a 260x237 RGBA
  PNG with 5716 opaque pixels and 56 distinct colours; the admin's own staff
  character answered `200` with a
  260x237 PNG (4952 opaque pixels, 85 colours); the staff serial as a non-owner
  player answered `404`, an unknown serial answered `404`, and a missing serial
  answered `400`. The shard was left running on the new build. **Not verified:**
  browser rendering (Chromium refuses the self-signed certificate), so the card
  click, dialog close/focus handling and the image inside the dialog were checked
  only through the served page text, API/PNG responses and offline PNG pixel
  analysis.
- **Rename to My NexusUO, 2026-12-17:** the page title, heading and all page
  sidebars then in the tree now read **My NexusUO** (18 pages carry the sidebar
  today; the route remains `/my-characters`), and
  the `[PublicChar`/`[PrivateChar` command descriptions and replies use
  **My NexusUO directory**. `dotnet build NexusUO.sln -v q` -> **0 warnings,
  0 errors**. After a save/stop restart, signed-in `GET /my-characters` served
  `<title>My NexusUO</title>`, the **My NexusUO** heading and sidebar entry, with
  no **My Characters** text left in the page. **Not verified:** browser
  rendering (self-signed certificate).
- **Equipment and racial skills fix, 2026-12-17:** `dotnet build NexusUO.sln -v q`
  -> **0 warnings, 0 errors**; focused tests -> **15 passed, 0 failed**. After a
  save/stop restart, signed-in `/api/myrunuo/me` for **Headless Player** answered
  **2** skills (`Alchemy=50`, `Anatomy=50`) instead of 58 with the Human 20 floor,
  and its paper doll answered `200 image/png` at 7784 bytes with 9056 opaque
  pixels and 87 colours (previously 6321 bytes, 5716 opaque pixels and 56 colours,
  which was the body alone). The captured layers included the equipped robe,
  shirt, pants and shoes, with client TileData animations 469, 434, 430 and 480,
  whose gumps 50469, 50434, 50430 and 50480 are valid 260x237 art. **Not verified:**
  browser rendering of the updated doll (self-signed certificate); the live PNG
  was checked by HTTP headers, dimensions and pixel/colour counts, not by eye.
- **Review fixes, 2026-12-17:** full 16-bit item graphics are kept for client
  `Ultima.TileData` lookup (high-ID clothing is no longer masked to 14 bits), a
  missing body gump returns `503` instead of a blank PNG, `.doll[hidden]` hides
  the failed image beside **Paper doll unavailable**, and **Show more** is bound
  to the submitted query with a stale-response guard. `/character` and
  `/paperdoll` now share `FindAccessiblePlayer` and answer `400`/`404` the same
  way. `PaperDollRenderer` takes `SpawnMapRenderer.SyncRoot` to initialize the
  shared Ultima files once, and unused snapshot fields were removed.
  `dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**. **Not verified:**
  the review fixes were build-checked and the API paths were rechecked live;
  the modal fallback and Show more race were not browser-exercised.

- **Guild search fixture, 2026-12-17:** created the test guild **Nexus Test Guild**
  (`NTG`) with **Headless Player** as leader and **Guild Mate** as a second member
  (a new listed character on the same account). A temporary `[GuildSeed` helper
  created the guild and added the members; it was removed and the solution was
  rebuilt (`dotnet build NexusUO.sln -v q` -> **0 warnings, 0 errors**). After a
  save/stop restart on the final binary, `/api/myrunuo/me` listed both characters
  with guild `Nexus Test Guild` and abbreviation `NTG`. Signed-in
  `/api/myrunuo/directory` returned both listed members for `q=ntg` and
  `q=Nexus Test Guild`; `q=Headless` returned only **Headless Player**, and
  `q=Guild Mate` returned only **Guild Mate**. The shard was left running on the
  final build. **Not verified:** the search results were checked through the API,
  not by viewing the page in a browser (self-signed certificate).
- **Skill threshold and detail layout, 2026-12-17:** `CharacterProfiles.Select`
  now drops skills below `0.1`; the new `Select_drops_skills_below_one_tenth`
  test covers `0.09`, `0.1` and `0.11`, and the focused run passed **16
  passed, 0 failed**. `dotnet build NexusUO.sln -v q` -> **0 warnings, 0
  errors**. After a save/stop restart, the served `/my-characters` page put
  `layout.appendChild(info)` before `layout.appendChild(dollBox)`, uses two
  equal `minmax(0, 1fr)` columns, and has symmetric `1.5rem 2.5rem` dialog
  padding and `2rem` backdrop padding. Live `/api/myrunuo/me` returned only
  skills at `50` for **Guild Mate** and **Headless Player**. **Not verified:**
  browser rendering of the new left/right layout (self-signed certificate), and
  no live character had a skill between `0` and `0.1` to show the filter; that
  case is covered by the unit test only.

- **Guild card, 2026-12-17:** `CharacterProfiles.GuildMatches` and
  `CharacterProfiles.SafeWebsite` were added, `/api/myrunuo/directory` now
  returns `guilds`, and `/my-characters` renders a full-width guild card below
  the search bar and above the result cards. `dotnet build NexusUO.sln -v q` ->
  **0 warnings, 0 errors**; focused tests -> **18 passed, 0 failed** (the two new
  cases cover guild name/abbreviation matches and blank queries, and website
  normalization for a bare host, `http`, `https`, blank, `javascript:`,
  `ftp://` and a value with spaces). After a restart on the new build, signed-in
  `/api/myrunuo/directory` answered `guilds: [{"name":"Nexus Test Guild",
  "abbreviation":"NTG","website":null}]` for `q=ntg` and `q=Nexus Test Guild`,
  `guilds: []` for `q=headless` and for a blank query, and returned the two guild
  members each time. The served `/my-characters` page contains the
  `guild-cards` container between the search form and `results`, and the
  `renderGuilds` and `safeWebsite` functions. **Not verified:** browser
  rendering (self-signed certificate), so the card's look, the link click and
  the new-tab behaviour were not viewed; the live test guild has no website set
  (`website: null`), so a live link was not returned and the website case is
  covered by the unit tests only.
- **Guild card and website live check, 2026-12-17 (reported by the user):** the
  user set a player-access account, formed a guild, set a website for it and
  verified that the guild card and its website link display correctly in the
  browser. This was the user's check on their own session; the chat did not run
  or view it.
- **Review fixes, 2026-12-17.** `PaperDollRenderer.RenderPng` now holds
  `SpawnMapRenderer.SyncRoot` for the whole render, not only initialization, so
  paper-doll and spawn-map rendering cannot call `Ultima.dll`/GDI+ at the same
  time. Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0
  warnings, 0 errors; focused `Server.Tests` run -> 77 passed, 0 failed. **Not
  verified live:** concurrent paper-doll and spawn-map requests on a running
  shard.
- **Portable paper doll renderer, 2026-12-20:** `PaperDollArt.cs` replaced the
  GDI+/`Ultima.dll` path for `/api/myrunuo/paperdoll`, and `PngWriter` gained an
  optional RGBA mode. Built with the shard stopped: `dotnet build NexusUO.sln
  -v q` -> **0 warnings, 0 errors**. A temporary harness in `%TEMP%` (deleted
  after the run) compared the portable output with the old `Ultima.dll`/GDI+
  path for three snapshots: human male body without hue (5,716 opaque pixels,
  0 differing pixels), body with hue 1002 (5,716 opaque, 0 differing), and body
  with robe, shirt, pants, boots, hair and beard (9,059 opaque, 0 differing). On
  the restarted Windows shard, signed in as BuffyAdmin,
  `GET /api/myrunuo/paperdoll?serial=45305` answered `200 image/png`,
  `Cache-Control: no-store`, 12,173 bytes, 260x237 RGBA PNG (colour type 6); the
  image showed Demo Dana with a blue outfit and sword. **Reported by the user,
  2026-12-20:** the paper doll shows on their Linux build after this update; the
  chat did not run Linux.
- **Paper doll body and fallback coverage, 2026-12-20:** a temporary harness in
  `%TEMP%` (deleted after the run) compared the portable renderer with the old
  `Ultima.dll`/GDI+ renderer on Windows for 18 snapshots: human male, human
  female, elf male, elf female, gargoyle male and gargoyle female, each as a
  plain body, a body with skin hue 1002 and a full outfit (robe, shirt, pants,
  shoes, hair, beard). Every snapshot matched with 0 differing pixels on the
  UOP client directory. A second client directory in `%TEMP%` used
  `gumpidx.mul` and `gumpart.mul` generated from the same UOP gumps (the 6 body
  gumps and the 12 item gumps; gump 60801 does not exist in the client, so the
  female fallback to male item gump 50801 ran), with the client's
  `tiledata.mul`, `hues.mul` and `artLegacyMUL.uop` (needed because the old SDK
  picks the 64-bit `tiledata.mul` layout from the art index length). The same
  18 snapshots matched the old renderer there with 0 differing pixels, and the
  portable MUL output was byte-identical to the portable UOP output for every
  snapshot. **Not verified:** the MUL directory is a generated fixture, not a
  full pre-UOP client install; custom body mods and gump patches are not drawn.

- **Daily play time at save, 2026-12-19 (built; rules covered by
  `PlayTimeFlushTests`).** Online players fold the time since the last mark into
  `m_GameTime` and `dailyPlayTime` in `Serialize` (`FlushPlayTime`), and logout
  does the same before clearing the mark. No shard save was watched.

## Gaps

- The history is only totals, daily buckets and the last-online time. There is
  no event log.
- Daily play time is folded in at each world save while the character is online
  (`PlayerMobile.FlushPlayTime` / `FoldPlayTime`) and at logout, so the open
  session is in `dailyPlayTime` before a restart. A crash can lose only the
  time since the last save.
- Total skill points do not separate a template from a crafter or a bard with
  many cheap skills. The order is a sort key, not a rating.
- The search is a substring match over in-memory character and guild names.
  There is no index, which is fine at shard scale and wrong at a million
  characters.
- A signed-in player can see the online flag of every listed character, and the
  page reads the shard only when it opens, when a card is clicked or when a
  search runs. It is not a presence feed.
- Paper dolls need the local client `gumpartLegacyMUL.uop` (or
  `gumpidx.mul`/`gumpart.mul`), `tiledata.mul` and `hues.mul`; the route answers
  `503` without them. Only the standard human/elf/gargoyle body and equipment
  gumps are drawn, so a custom body mod or a shard-specific gump patch is not
  reproduced. The portable renderer works on Linux as reported by the user on
  2026-12-20. The human, elf and gargoyle bodies and the legacy MUL fallback
  matched the old renderer on Windows; the MUL fallback was checked on a
  generated fixture, not a full pre-UOP client install.
- The `_guilds_wars` table the old system carried is still not here.
- The `_status` table the old system wrote for its launcher has no counterpart.
  `/api/discord/status` is the status answer a bot should read.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
