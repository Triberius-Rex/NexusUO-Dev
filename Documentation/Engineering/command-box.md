# Command box

## Purpose

The panel could show the shard and edit its content, but it could not run a
command. `commands.html` is a reference table, `[Kestrel` only opens a browser,
and every `[...` line needs the game client. The command box is one text field:
type a Crucible command, read the reply in the browser, all inside the process.

The reply is the problem the box has to solve. Every command handler answers
with `from.SendMessage`, which builds a packet for one character's client. A web
request has no character and no client, so `CommandSystem.Handle` cannot be used
from a page and its output read back. The box therefore holds its own table of
handlers that call the same engines (`EventEngine`, `EventDefinitions`,
`QuestDefinitions`) and return the reply as text.

The same table serves the agent bridge's `run` route, so a token holder and a
signed-in staff member run exactly the same lines.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Crucible/Frameworks/Agent/AgentCommands.cs` | The allowlist, line parsing, the access check, the ten handlers, the reply shape (`AgentCommandRun`, `AgentCommandRow`), `Destructive`, `RequiresConfirmation`, `ReadConfirm` |
| `Scripts/Crucible/Frameworks/Agent/AgentHttp.cs` | The method test, the bounded body read and the JSON reply, shared by both doors |
| `Scripts/Crucible/Frameworks/Agent/AgentRateLimit.cs` | `TryAcquire`: twenty runs per account per ten seconds on the box |
| `Scripts/Crucible/Frameworks/Agent/CommandBoxApi.cs` | `IKestrelApi` for `/api/console/commands` and `/api/console/run` |
| `Scripts/Crucible/Frameworks/Agent/AgentApi.cs` | `POST /api/agent/run`, the token door onto the same table |
| `Server/Crucible/Pages/console.html` | The page: input, output, the list of usages, line history |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `case "/console"` page route; `/console` and `/api/console/` at `WebSessions.MinimumAccess`; the `Command Box` sidebar entry |
| `Documentation/user/command-box.md` | The operator page |

## How it works

### The table

`AgentCommands.BuildTable` holds ten rows: five for events (`list`, `status`,
`start`, `stop`, `reload`, all `AccessLevel.Seer`) and five for quests (`list`,
`info`, `chain`, `validate`, `reload`, all `AccessLevel.GameMaster`). A row is
declared as its usage line, its rank, one sentence for the page and a handler:
the word and the action the box matches are read out of the usage string, so a
row cannot say one thing and match another, and the quest rows answer to
`prototypequest` as well.

The ranks are copied from the game commands: `EventCommands` registers `Events`
at `Seer`, `PrototypeQuestCommands` registers `PrototypeQuest` at `GameMaster`.
A box that was stricter than the client would refuse lines the operator can type
in game; a box that was looser would be a second, weaker door onto the same
engines.

### One line in, lines out

`AgentCommands.Run(line, who)` parses the line with `CommandSystem.Split`, so
quoting behaves as in the client, and accepts it with or without the `[` prefix.
It then finds the row, checks `who >= entry.Access`, and calls the handler on the
game thread. The answer is `AgentCommandRun`:

| Field | Means |
| --- | --- |
| `ok` | The line was in the table, allowed for this caller, and ran without throwing |
| `usage` | `Events status <id>` - what the row takes |
| `line` | The line as it was sent |
| `lines` | The reply, one string per line |
| `error` | Why it did not run, when `ok` is false |

`ok` is about the line, not the world: `Events start no-such-event` is `ok` true
with `No event document named 'no-such-event'.` as its only line,
because the command did run and that is its answer. A refused word, a rank short
of the row, a line over 200 characters and an exception inside a handler are
`ok` false with `error` set. The HTTP status stays `200` for all of these: the
request was understood and answered. `401`, `403`, `404`, `405` and `413` are
about the request itself.

Limits: 200 characters per line, 200 reply lines (then `[more lines cut]`), and a
64-character id passed to a definition loader. A longer id is treated as empty,
which makes the handler answer with its usage line.

`Events start` and `Events stop` carry `Destructive = true`. Both doors check
`RequiresConfirmation(line)` and refuse that row with `428` and a JSON error
unless the body is JSON with `"confirm": true` beside the line; the page asks
`window.confirm` first and sends the flag. The refused call writes a panel audit
row and runs nothing. `ReadConfirm` accepts only a JSON boolean `true`.

`CommandBoxApi` holds one `AgentRateLimit`: twenty `/api/console/run` calls per
signed-in account per ten seconds. Past that the answer is `429 Too many
commands. Wait a few seconds and try again.` and one `refused` audit row.

Each run also prints `Command: <account> ran <line>` to the console, so it
lands in the `/feed` ring beside the game commands; the panel audit keeps the
durable record.

### Two doors, one table

- `/api/console/run` and `/api/console/commands` take a staff session.
  `KestrelHost.RequiredAccess` puts `/console` and `/api/console/` at
  `WebSessions.MinimumAccess` (GameMaster), and `CommandBoxApi` reads
  `WebSessions.FromRequest` and passes that session's rank to `Run`. The list
  route returns only the rows the session's rank reaches, as `usage`, `access`,
  `summary` and `destructive`, so the page never offers a row that would be refused.
- `POST /api/agent/run` takes the loopback address and the token from
  `Config/Agent.token`, and passes `AccessLevel.Owner`, because the token is the
  machine's credential and stands for the operator at the keyboard. It is the
  only acting route on that bridge; see `agent-bridge.md`.

Both hand the work to `GameThread.Run` before touching an engine, for the same
reason the event API does: the runtime state and the definition caches belong to
the game thread.

### The page

`console.html` is one form, one output pane and one list. It loads
`/api/console/commands`, draws one row per usage and fills the input from that
row. The bracket, the id and the arguments are typed by the operator; the row
saves remembering the wording, not the arguments. The last 25 lines are kept in
`localStorage` under `consoleHistory` and recalled with the up and down arrows,
so the page holds no server-side state. An answer is echoed with `> `, its lines
follow, and `error` prints in red.

## Decisions

- **A table of handlers, not `CommandSystem.Handle`.** Every handler there
  answers a `Mobile`; there is no way to read that reply from a request. Capture
  would mean a fake `NetState` or a second console sink, and both are more code
  and more ways to break a character's output.
- **Not `Mobile.OnSendMessage` capture.** `Mobile` raises that event on every
  `SendMessage`, so a box could subscribe, call `CommandSystem.Handle` with an
  online character of the staff member and collect the reply: no table, no
  duplicated text, every command. It was rejected. It needs that character
  signed in, so the box would stop working with nobody online - the case where a
  browser is the only way in. It would also run anything the character can,
  including `[shutdown`, and a target command would open a cursor on that
  character's screen. `SendLocalizedMessage` does not raise the event either, so
  a cliloc answer would come back empty.
- **Events and quests only.** Both are controlled through engine methods that
  take no `Mobile`. Spawn commands are left out: `[SpawnAudit` and `[JDebug`
  print through a character or the console, the rest take a target, and
  `[SpawnRespawnAll`/`[SpawnPurge` reset or delete world entities behind a
  `confirm` word. A box that can do those needs a prompt the page does not have.
- **A confirmation flag, not a second request.** `Events start` and
  `Events stop` need `confirm: true` in the JSON body; the page asks first. The
  rejected alternative was a two-step prompt with server-side state, which the
  page's stateless design cannot hold and a script would find harder than one
  extra field.
- **A small rate limit per account.** Twenty runs per ten seconds stops a
  script loop without getting in a person's way. The rejected alternative was a
  delay per run, which slows every normal use to guard against a case the count
  already covers.
- **A console line per run for the feed.** `Console.WriteLine` with the
  `Command:` prefix reaches the shard feed ring with no second logger; the panel
  audit remains the file that outlives the process.
- **Its own page, not a box on `/feed`.** The feed's promise is that the page
  cannot write to the shard. A write reach beside a read-only log is the wrong
  pairing; `/console` also keeps the staff gate and the layout separate.
- **The table lives in the `Agent` folder.** It first existed for the bridge's
  action route; the page is the second door onto it. One file, one list, so the
  two doors cannot drift apart.
- **The wording is a second copy of the client's.** `EventCommands` and
  `PrototypeQuestCommands` send each line with a hue for one character; a string
  list has no colour. Sharing a producer would mean dropping the hues from the
  client version, so the text is written twice and the box keeps its own.
- **A reply as plain lines, not a per-field JSON shape.** The command's own text
  is the answer, and the operator knows it from the client. Re-shaping each of
  the ten rows into fields would be ten shapes to keep in step with the game
  commands.
- **The bracket is optional.** `Events list` and `[Events list` are the same
  line, because people paste what they type in game.
- **Page at GameMaster.** The box starts and stops events and clears definition
  caches: the journal's rank, not the player pages'. The page gate is below the
  event rows (Seer) and level with the quest rows (GameMaster), so a GameMaster
  can open the page and run the quest rows, while the event rows need Seer; the
  per-row ranks still match the game commands, which is what keeps a later
  Seer-level page or a lower gate from silently widening a row.

## Verification

2026-12-12, after `dotnet build NexusUO.sln --no-incremental -v q` (0 warnings,
0 errors) and a restart of the shard on that build. Calls with `curl -sk` against
`https://127.0.0.1:5001`.

- **Without a session:** `/console` answered `302` to
  `/login?next=%2Fconsole`; `/api/console/commands` answered
  `401 {"ok":false,"error":"Not signed in.","login":"/login"}`; a `POST` to
  `/api/console/run` answered the same `401`.
- **Through the token door, the same `Run`:** `Events list` returned the two
  documents (`2026-12-09 - Test Event [idle] 60m, 1 step(s)` and
  `top-prize-test - Top Prize Test [finished] 180m, 2 step(s)`);
  `[Events status top-prize-test` returned `phase: finished`,
  `steps fired: 2/2`, `outcome: stopped`; `Quests list` returned the three
  `circle-of-rot` documents; `Quests validate` returned
  `3 quest document(s), 0 issue(s).`; `Events reload` returned
  `Reloaded 2 event document(s).`; `[PrototypeQuest reload` returned
  `Quest definition cache cleared.`, which shows the alias works.
- **Refusals:** `shutdown nosave` returned `ok` false with
  `This box does not run 'shutdown'. It runs events and quests.`; `Events start` with no id returned its usage line; a plain-text body
  (`Events list`, no JSON) was accepted as a line.
- **Method checks on the bridge:** `GET /api/agent/run` answered `405`
  `Use POST to run a command. The other routes are GET.`; `POST
  /api/agent/status` answered `405 That route is read only. Use run to act, with
  POST.`; `GET /api/agent/nope` answered `404` with the new route list.
- **Re-run after the 2026-12-12 cleanup:** the same ten lines answered the same
  text. The reply no longer carries `command`, because `usage` already says which
  row ran, and the refusal now reads `This box does not run 'shutdown'. It runs
  events and quests.` `Quests info circle-of-rot-1-bones` was added to the run:
  it returned the title, `restart: 18000s`, the chain, the next step, the
  objective, the reward and `validation: ok`. The build was 0 warnings, 0 errors,
  and the shard restarted on it.
- **Seen with a signed-in session, 2026-12-12.** As `BuffyStaff` (Seer),
  `GET /api/console/commands` answered `access: "Seer"` with every row and its
  own `access` value, and `POST /api/console/run` with `Events list` answered
  `200` with the two event lines and an empty `error`. `Events start` is listed at Seer; a GameMaster session would be refused on that row, but that was not tried. No `Events start` or
  `Events stop` was sent through the box: both change the running world, and the
  read-only rows already prove the table, the auth and the game-thread crossing.
- **Not run:** the page itself. Chromium refuses this shard's self-signed
  certificate (`ERR_CERT_AUTHORITY_INVALID`), so `/console` was never rendered
  on this machine and its cards, history, status line and red error text have
  not been seen. The feed's `/api/feed` answered `200` to the same session.

## Gaps and next step

- Spawn commands are not in the table. `[SpawnAudit` reads the spawn engine but
  prints through `CommandEventArgs` and writes a report file, so it needs a
  method that returns its lines first.
- A box run is recorded in `PanelAudit` and now reaches `/feed` with one
  `Command: <account> ran <line>` console line. It is still not written to the
  content audit, so it does not appear in the Journal's content changes (the
  Journal's **Panel actions** section shows the panel audit rows; see
  `panel-audit.md`).
- ~~**No confirmation prompt for a world-changing row, and no rate limit.**~~
  **Closed 2026-12-19:** `confirm: true` is required for `Events start`/`stop`
  and the box allows twenty runs per account per ten seconds. Built and
  unit-tested in the 2026-12-19 check below; runtime not exercised.
- The reply is text only: colours and message numbers are dropped, so a warning
  from a handler reads like any other line.
- **2026-12-19 changes built and unit-tested (see the check below); not run live.**
  The confirmation rule, rate limit, feed line and page prompt were added with
  `CommandBoxTests`; the page was not opened in a browser.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
