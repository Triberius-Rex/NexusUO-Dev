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
in, no packets, no password cache. It reads and nothing else.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Agent/AgentApi.cs` | `IKestrelApi` for `/api/agent/*`, the five routes, their JSON shapes, the game-thread crossing |
| `Scripts/Crucible/Frameworks/Agent/AgentAccess.cs` | `Enabled`, the token read, the loopback check, the constant-time compare, the startup console line |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `IsPublic` lets `/api/agent/` past the session check; the path is handled by `AgentAccess` instead |
| `Scripts/Crucible/Frameworks/Events/EventAwards.cs` | `Snapshot` and `AwardSnapshot`, the read-only view of the award file |
| `Config/Agent.cfg` | `Agent.Enabled`. Tracked |
| `Config/Agent.token` | The token. Ignored by `.gitignore` |

## How it works

### The request order

`KestrelHost.AuthorizeAsync` asks `IsPublic` first. `/api/agent/` is listed
there because the caller has no game account, so the session check cannot pass
it. `AgentApi.HandleAsync` then runs four checks in this order, and the order is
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
3. `GET` only. Anything else gets `405` and the body
   `{"ok":false,"error":"Use GET. This bridge is read-only."}`.
4. The route. An unknown one gets `404` with the list of routes.

The token travels in the `X-Agent-Token` header and nowhere else. A token in a
query string lands in shell history, in a proxy log and in any redirect that
copies the address; the Discord route offers both forms because a hosted bot
builds one URL, and this bridge has no such caller. `X-Forwarded-For` is
ignored: only the socket address decides the loopback check, so no header can
claim to be local.

### The routes

Every route is a read. The world work runs inside `GameThread.Run`, one
crossing per request, because `NetState`, a backpack and the award file all
belong to the game thread.

| Route | Answers |
| --- | --- |
| `/api/agent/status` | `shard`, `playersOnline` (`NetState.Instances.Count`), `events`, `eventsRunning` (phase `running`), `awards`, `awardsHeld` (awards with no `givenUtc`), `started`, `uptime`, `checkedUtc` |
| `/api/agent/events` | `EventEngine.DescribeAll()` - every document with `id`, `name`, `phase`, `enabled`, `manual`, the four timestamps, `durationMinutes`, `repeatMinutes`, `stepCount`, `stepsFired`, `outcome`, `objectives` |
| `/api/agent/log?count=N` | `EventEngine.LogSnapshot(N)`, newest first, `N` clamped to 1..200, default 40: `atUtc`, `eventId`, `message`, `ok` |
| `/api/agent/awards` | `EventAwards.Snapshot()`: `eventId`, `occurrenceStartUtc`, `rank`, `name`, `serial`, `points`, `item`, `givenUtc`, `heldUtc`. A null `givenUtc` is a prize still waiting |
| `/api/agent/players` | `NetState.Instances`: `name`, `serial`, `account`, `map`, `x`, `y`, `alive`, `packItems`, `packMax`, `bankItems`, `bankMax` |

`packItems`/`bankItems` are `Container.TotalItems` against
`Container.MaxItems`. The weight is not reported, so the counts say whether the
item limit is reached, not whether a heavy item would also be refused. The bank
is read with `FindBankNoCreate`, because a read must not create a container, so
`bankItems` and `bankMax` are both `0` until that character's bank box exists.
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

- **Read-only, no actions.** A token that can start a run, end one, move an item
  or send a message is remote administration over HTTP. The panel already offers
  start and stop behind a staff account, and this bridge exists to look, not to
  act. UOAdmin's staff command line is the third idea in the backlog, not this
  page.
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
  file `.gitignore` holds; and no route writes, so even a method that slipped
  past the check could not change the world.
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

## Gaps and next step

- The `players` answer does not carry weight or free kilograms, so it cannot say
  "this character will refuse a plate chest". Adding `packWeight`/`packMaxWeight`
  would close that.
- Nothing here hands over a held prize or starts a run; the next item on the
  panel backlog (`hello-world-webux.md`) is a narrow, allowlisted command box,
  which would need its own token check and a way to capture the reply.
- There is no live feed of the shard's own console lines. `CrucibleLog` warnings
  still reach only the console and `Logs/Exceptions`, so a diagnostic that is not
  an event log line is still read from disk.
- No rate limit: a loop on the same machine can call `players` as fast as it
  likes. Each call crosses to the game thread once, so the cost is bounded by the
  crossing, not by a counter.
- Call it over HTTPS. The plain HTTP port answers `308` and a redirect drops the
  `X-Agent-Token` header, so a tool that starts on `http://127.0.0.1:5000` never
  reaches the bridge.
