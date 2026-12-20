# Agent bridge

## Purpose

`/api/agent/*` answers the running shard's live state as JSON, for a tool on the
same machine: an assistant, a test script, a diagnostic.

The staff panel needs a game account, a password and a session cookie, and it
answers in the editor's shapes. That is right for a person. It is awkward for a
script, and some of what a test needs is in no answer at all: which prizes are
still held for an offline winner, and how full a character's backpack and bank
box are. Reading `Saves/Events/awards.json` directly proves the file, not what
the shard has loaded.

The bridge is the read-only half of what a remote admin client such as
`Luke-Tomasello/UOAdmin` offers, without the game protocol: no character logs
in, no packets, no password cache, and eight read routes. It reads, and one allowlisted route, `run`,
acts on an event or a quest through the same table the command box uses; see
`command-box.md`.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Agent/AgentApi.cs` | `IKestrelApi` for `/api/agent/*`: the eight read routes and `run`, their JSON shapes, the game-thread crossing |
| `Scripts/Crucible/Frameworks/Agent/AgentCommands.cs` | The allowlist `run` executes, shared with the command box (`command-box.md`) |
| `Scripts/Crucible/Frameworks/Agent/AgentHttp.cs` | The method test, the bounded body read and the JSON reply both doors use |
| `Scripts/Crucible/Frameworks/Agent/CommandBoxApi.cs` | `/api/console/*`, the session door onto the same allowlist |
| `Scripts/Crucible/Frameworks/Agent/AgentAccess.cs` | `Enabled`, the token read, the loopback check, the constant-time compare, the startup console line |
| `Scripts/Crucible/Frameworks/Agent/AgentRateLimit.cs` | Per-address limits: 120 read calls and 20 run calls per ten seconds |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `IsPublic` lets `/api/agent/` past the session check; the path is handled by `AgentAccess` instead |
| `Scripts/Crucible/Frameworks/Events/EventAwards.cs` | `Snapshot` and `AwardSnapshot`, the read-only view of the award file |
| `Server/Crucible/Core/ContentAudit.cs` | `History`, `ReadVersion` and `IsKind`, the kept content versions `history` serves |
| `Config/Agent.cfg` | `Agent.Enabled`. Tracked |
| `Config/Agent.token` | The token. Ignored by `.gitignore` |

## How it works

### The request order

`KestrelHost.AuthorizeAsync` asks `IsPublic` first. `/api/agent/` is listed
there because the caller has no game account, so the session check cannot pass
it. `AgentApi.HandleAsync` then runs its checks in this order, and the order is
the point: who is calling comes before what they asked for, so a stranger learns
nothing about the route from a `405`.

1. `AgentAccess.IsLoopback`. The panel listens on every address
   (`KestrelHost` calls `options.ListenAnyIP(HttpPort)` and the same for HTTPS),
   so a local port is not a local caller. A request from any other address gets
   `403` and reads nothing.
2. `AgentAccess.Allows` - the bridge must be enabled and the token must match.
   A missing token, a wrong token and a disabled bridge all answer
   `401 {"ok":false,"error":"This shard does not answer that token."}`, so a
   caller learns nothing from the difference.
3. The method, per route: the eight read routes take `GET`, `run` takes `POST`. A
   `GET` on `run` answers `405 Use POST to run a command. The other routes are
   GET.`; a `POST` on a read route answers `405 That route is read only. Use run
   to act, with POST.`
4. The rate limit. Read calls share 120 per ten seconds per caller address and
   `run` allows 20 per ten seconds; past either the answer is `429 Too many
   requests. Wait a few seconds and try again.` The key is the socket address,
   after the loopback and token checks, so a refused caller never consumes
   another caller's budget.
5. The route. An unknown one gets `404` with the list of routes.

The token travels in the `X-Agent-Token` header and nowhere else. A token in a
query string lands in shell history, in a proxy log and in any redirect that
copies the address; the Discord route offers both forms because a hosted bot
builds one URL, and this bridge has no such caller. `X-Forwarded-For` is
ignored: only the socket address decides the loopback check, so no header can
claim to be local.

### The routes

The eight read routes are reads; `POST /api/agent/run` acts through the
allowlist in `command-box.md`. The world work runs inside `GameThread.Run`, one
crossing per request, because `NetState`, a backpack and the award file all
belong to the game thread.

| Route | Answers |
| --- | --- |
| `/api/agent/status` | `shard`, `playersOnline` (`NetState.Instances.Count`), `events`, `eventsRunning` (phase `running`), `awards`, `awardsHeld` (awards with no `givenUtc`), `started`, `uptime`, `checkedUtc` |
| `/api/agent/events` | `EventEngine.DescribeAll()` - every document with `id`, `name`, `phase`, `enabled`, `manual`, the four timestamps, `durationMinutes`, `repeatMinutes`, `stepCount`, `stepsFired`, `outcome`, `objectives` |
| `/api/agent/log?count=N` | `EventEngine.LogSnapshot(N)`, newest first, `N` clamped to 1..200, default 40: `atUtc`, `eventId`, `message`, `ok` |
| `/api/agent/awards` | `EventAwards.Snapshot()`: `eventId`, `occurrenceStartUtc`, `rank`, `name`, `serial`, `points`, `item`, `givenUtc`, `heldUtc`. A null `givenUtc` is a prize still waiting |
| `/api/agent/players` | `NetState.Instances`: `name`, `serial`, `account`, `map`, `x`, `y`, `alive`, `packItems`, `packMax`, `packWeight`, `packMaxWeight`, `bankItems`, `bankMax`, `bankWeight`, `bankMaxWeight` |
| `/api/agent/journal?count=N` | `ContentAudit.Recent(N)`, the same trail the Journal page reads, `N` clamped to 1..500, default 100: `at`, `kind`, `id`, `action`, `actor`, `oldRevision`, `newRevision`, `summary`, plus `auditFile`, `auditDirectory`, `historyDirectory` |
| `/api/agent/feed?count=N` | The console feed ring (`ShardFeed.Snapshot(0, N)`): `capacity`, `oldest`, `newest` and the newest `lines` (`id`, `at`, `kind`, `text`), `N` clamped to 1..500, default 100 |
| `/api/agent/history?kind=event&id=<id>` |   `ContentAudit.History`: one row per kept revision of an event, quest, definition, tribe or decoration file, newest first, as `at`, `revision`, `bytes` and `times` (every time that revision was kept). With `&revision=` it serves that version's bytes instead - see `content-audit.md` |
| `POST /api/agent/run` | One allowlisted line, answered with `ok`, `usage`, `line`, `lines`, `error`. The table is `command-box.md`; `Events start`/`stop` need `"confirm": true` beside `line` or the answer is `428` |

`packItems`/`bankItems` are `Container.TotalItems` against
`Container.MaxItems`, and `packWeight`/`packMaxWeight` and `bankWeight`/
`bankMaxWeight` are `TotalWeight` against `MaxWeight`, so a caller can see both
limits. The bank is read with `FindBankNoCreate`, because a read must not create
a container, so the bank fields are `0` until that character's bank box exists.

A successful `run` also prints `Command: agent ran <line>` to the console, so
it appears in `/api/agent/feed` and `/feed` beside the game commands.
The payout path uses `player.BankBox`, which creates it, so a real fallback is
unaffected; the bridge simply cannot see a box that has never been opened.

### The token and the switch

`AgentAccess.Enabled` reads `Agent.Enabled` from `Config/Agent.cfg`. The token
is `NEXUSUO_AGENT_TOKEN` when that environment variable is set, otherwise the
first non-comment line of `Config/Agent.token`. It is read once, like every
other setting, so a new token needs a restart. `Config/Agent.token` is listed in
`.gitignore` beside `Config/Discord.token`.

`AgentAccess.Initialize` runs at `CallPriority(2100)`, after the Kestrel host
starts, and prints one line: either `Agent: bridge off.`, or a warning when it
is enabled with no token, or
`Agent: read-only bridge at /api/agent/ (loopback and token).`

## Decisions

- **One acting route, behind a table.** The first version was read-only on
  purpose: a token that can start a run, end one, move an item or send a message
  is remote administration over HTTP. `run` keeps that bounded instead of
  removing it: a fixed table of five event and five quest rows, each with the
  rank its game command asks for, and no way to reach a stock command, a target
  command or a line that is not in the table. The token is the machine's
  credential, so it runs as `Owner`; `/console` is the same table behind a staff
  session, so the two doors cannot drift apart.
- **No game protocol.** UOAdmin logs a staff character into the shard and sends
  `[...` commands. This panel runs inside the shard, so every value the client
  would ask for is already in memory: a protocol client would add a login, a
  packet parser and a password store to read what `EventEngine.DescribeAll()`
  already returns.
- **Loopback is checked in code, not trusted from the port.** The measured
  server listens on `0.0.0.0:5000` and `0.0.0.0:5001`, so any address on the
  network reaches the socket. A second Kestrel host bound to `127.0.0.1` was
  rejected: it is a second listener, its own certificate and its own shutdown in
  one process, against one address check.
- **Token beside the config, not in it.** `Config/Agent.cfg` is tracked, so a
  token there would be committed. A separate ignored file matches the Discord
  route, and an environment variable wins for a service that prefers one.
- **A separate token from the Discord status.** Revoking one must not close the
  other: a bot's token is meant for a remote poller, this one for a local tool.
  The constant-time compare is therefore duplicated (about fifteen lines) with a
  comment rather than moved into a shared helper in `Server`, which would mean
  editing the Discord code for one new caller.
- **No page.** A page would need a session, and the caller is a tool. The panel's
  own pages are where a person looks.
- **JSON with camelCase names**, the same policy the Discord route uses. The
  field is `checkedUtc` because `checked` is a C# keyword.

## Verification

2026-12-12, first build and first requests:

- **Built:** `dotnet build NexusUO.sln` - 0 warnings, 0 errors.
- **Console:** the shard log held
  `Agent: read-only bridge at /api/agent/ (loopback and token).`
- **The session check was in the way first.** The first build answered every
  route with `{"ok":false,"error":"Not signed in.","login":"/login"}` and `401`,
  because `KestrelHost.IsPublic` did not list `/api/agent/`. After that line was
  added, the same calls reached `AgentApi`. This is the one change outside the
  new folder, and it is why the first build's `401`s prove nothing about the
  token.
- **Refusals, measured with `curl -sk` against `https://127.0.0.1:5001`:**
  no token `401`; wrong token `401`; `POST /api/agent/status` `405` with
  `Use GET. This bridge is read-only.`; `GET /api/agent/nope` `404` with the
  route list; and a request to the machine's own LAN address,
  `https://192.168.1.227:5001/api/agent/status?token=...`, `403` with
  `This bridge answers the machine the shard runs on only.` So the loopback
  check runs before the token check, and a token alone is not enough from
  another machine.
- **Answers with the right token:** `status` read
  `"shard":"NexusUO Dev","playersOnline":0,"events":2,"eventsEnabled":2,"eventsRunning":0,"awards":0,"awardsHeld":0,"uptime":"00.00:00:08"`.
  `events` listed both documents with their phases. `log?count=3` returned `[]`
  while idle, then the three `top-prize-test` start lines after a start through
  the panel, and `status` moved to `"eventsRunning":1`, which shows the route
  reads the same engine the panel does.
- **Not run:** `players` answered `{"ok":true,"players":[]}` because no character
  was online at any check, so the per-character fields (`account`, `packItems`,
  `bankMax`, ...) have not been seen with a real character.
  `/api/agent/awards` answered `{"ok":true,"awards":[]}` because nothing has paid
  out yet, so a real award row, held or given, has not been seen either. The
  LAN `403` was measured from the same machine through its network address, not
  from a second computer. Neither rate limiting nor a long-running polling loop
  was tried.

2026-12-12, review before commit:

- **Cut as noise:** `up` (an answer over HTTPS already proves the shard is up),
  `eventsEnabled`, and from `players` `access` and `z`. A prize test needs a
  place, not a height, and no caller acted on the two counts.
- **Cut as a leak:** the `?token=` form. The plain HTTP port answers an
  `/api/agent/` request with `308` before any handler runs and copies the
  address, query included, into `Location`, so a token sent that way is written
  into a response header. The header form costs one flag.
- **Fixed, and it was a hole:** the method check ran first, so any address on
  the network could send a `POST` and read `405 Use GET. This bridge is
  read-only.` That told a stranger the route existed and what it does. Loopback
  and token now run before the method.
- **Checked and found sound:** the loopback test reads
  `Connection.RemoteIpAddress` only, so `X-Forwarded-For` cannot claim to be
  local; an IPv4-mapped IPv6 address is mapped to IPv4 before
  `IPAddress.IsLoopback`; a null address is refused; the host lowercases `path`
  before the prefix match; the token compare does not stop at the first
  different byte, whitespace never matches, and the token is read once from a
  file `.gitignore` holds; and at that point no route wrote, so even a method that slipped
  past the check could not change the world; `POST /api/agent/run` was added later.
- **Measured after the edits:** build 0 warnings, 0 errors. No token `401`; a
  `?token=` in the address `401` (the form is gone); `POST` with the right token
  `405`; `POST` from the LAN address `403`; `status` now reads
  `{"ok":true,"shard":"NexusUO Dev","playersOnline":0,"events":2,"eventsRunning":0,"awards":0,"awardsHeld":0,...}`
  with no `up` and no `eventsEnabled`; `players` answered
  `{"ok":true,"players":[]}`. A plain HTTP call to `:5000` answered `308`.
- **`players` seen with real characters** at 01:51:58Z, two online:
  `{"name":"Triberius","serial":116,"account":"Cron949","map":1,"x":4529,"y":1379,"alive":true,"packItems":21,"packMax":125,"bankItems":0,"bankMax":0}`
  and the same shape for `Buffy Staff` on `BuffyStaff`. `status` agreed with
  `"playersOnline":2`. The bank zeros are the unopened-box case above, not a
  broken field: neither character had opened a bank box in that session.
- **`awards` seen with real rows** at 02:34:19Z, from a two-rank payout:
  `1st Triberius FancyShirt 50000 pts given` and
  `2nd Buffy Staff Robe 1000 pts given`, with `heldUtc` null on both, and
  `status` agreed with `"awards":2,"awardsHeld":0`.
- **Still not run:** a held award (`givenUtc` null) through this route, and a
  `players` entry for a character with an open bank box.

2026-12-12, the action route and the journal read:

- **Built:** `dotnet build NexusUO.sln --no-incremental -v q` - 0 warnings,
  0 errors, and the shard restarted on that build.
- **The history read** answered `200` with the one kept version of
  `donation-test`, `{"at":"2026-12-12T00:23:04Z","revision":"51f0d07c99453857","bytes":1213}`,
  and `&revision=` returned that version's document. An unknown kind answered
  `404`, and an id with no folder answered an empty list.
- **The journal read** answered `200` with the two newest audit rows, e.g.
  `{"at":"2026-12-12T00:47:40Z","kind":"event","id":"top-prize-test","action":"create","actor":"BuffyStaff",...}`,
  and the three paths. It is the same `ContentAudit.Recent` the Journal page calls.
- **The action route, measured with the token:** `Events list` returned the two
  documents, `Events status top-prize-test` returned `phase: finished`,
  `steps fired: 2/2`, `outcome: stopped`, `Quests list` returned three documents,
  `Quests validate` returned `3 quest document(s), 0 issue(s).`, and
  `Events reload` returned `Reloaded 2 event document(s).` A plain-text body was
  accepted as a line, so a caller does not have to send JSON.
- **Refused:** `shutdown nosave` is not in the table and answered `ok` false with
  the route hint; the HTTP status stayed `200`, because the request was answered.
- **Methods:** `GET /api/agent/run` `405`, `POST /api/agent/status` `405`,
  `GET /api/agent/nope` `404` with the new list. The loopback check still runs
  before the token and both run before the method.
- **Not run:** no `Events start` or `Events stop` through the token, because both
  change the running world; the rows are the same handlers `/console` calls, and
  those are listed in `command-box.md`. The page itself was not rendered (no staff
  password here), so an authenticated `/api/console/commands` answer was never
  read.

## Gaps and next step

- ~~**The `players` answer does not carry weight.**~~ **Closed 2026-12-19:**
  `packWeight`/`packMaxWeight` and `bankWeight`/`bankMaxWeight` were added.
  Built and unit-tested in the check below; not seen live.
- `run` covers events and quests. Spawn commands are still client-only, and a
  held prize still cannot be handed over without the game client or a staff
  page.
- ~~**No route onto the console feed ring.**~~ **Closed 2026-12-19:**
  `GET /api/agent/feed?count=N` serves `ShardFeed.Snapshot`, and each bridge
  `run` prints `Command: agent ran <line>` into the ring. Built and unit-tested
  in the check below; not seen live.
- ~~**No rate limit.**~~ **Closed 2026-12-19:** 120 reads and 20 runs per ten
  seconds per caller address (`AgentRateLimit`, `CommandBoxTests`). Built and
  unit-tested in the check below; not seen live.
- ~~**The plain HTTP redirect drops the token header.**~~ **Closed 2026-12-19:**
  `/api/agent/` and `/api/discord/` now answer `426` with a JSON error naming
  HTTPS instead of redirecting. Built and unit-tested in the check below; not
  seen live.
- `Events start` and `Events stop` now need `"confirm": true` in the JSON body
  on `/api/agent/run` too; a plain-text body only reads and runs safe rows.
- **2026-12-19 changes built and unit-tested (see the check below); not run live.**
  The weight fields, feed route, rate limits, confirmation rule and `426` answer
  were written with tests; no live call was made.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
