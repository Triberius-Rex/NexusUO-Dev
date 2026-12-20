# Discord shard status

## Purpose

A Discord community wants to show whether the shard is up and how many players
are on it. The bot that answers `!status` lives in Discord, not in the shard. So
the shard needs to answer one question over HTTP, safely, and the answer must be
readable without a game account.

`/api/discord/status` is that answer: a small JSON body with the shard name, an
`up` flag, the player count and the uptime. A bot polls it, or calls it when
someone types a command.

## File map

| Path | Role |
| --- | --- |
| `Server/Crucible/Frameworks/Discord/DiscordStatus.cs` | The switch reads, the token read and comparison, and `Build`, which shapes the body |
| `Server/Crucible/Frameworks/Discord/DiscordApi.cs` | `IKestrelApi` for `/api/discord/*`, the route, the console line, the `version` field |
| `Server/Crucible/Frameworks/Discord/DiscordThrottle.cs` | `IsBlocked`, `RecordFailure`, `Reset`: ten wrong tokens per address per minute |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `IsPublic` lets `/api/discord/` past the session check |
| `Config/Discord.cfg` | `Discord.Enabled`, and the comment that says where the token lives |
| `Config/Discord.token` | The token itself, one line, never committed (`Config/Discord.token` in `.gitignore`) |
| `Server.Tests/DiscordStatusTests.cs` | The token cases and the body shape |

## How it works

`KestrelHost.IsPublic` decides which paths reach a handler without a session. It
already carried `/api/auth/*`; `/api/discord/` joins that list, and the reason is
the same: the caller has no account. Everything the endpoint gives away is
decided by `DiscordApi`, not by the host.

`DiscordStatus.Token` reads the secret, in this order:

1. the environment variable `NEXUSUO_DISCORD_TOKEN`, for a hosted bot;
2. the first line of `Config/Discord.token` that is not blank and does not start
   with `#`, trimmed.

The file wins nothing over the variable: if both are set, the variable is used.
The file is cached with its last write time and re-read when that changes, so a
rotated token takes effect on the next request without a restart. The
environment variable is read on every call; on Windows a changed variable still
needs a restart of the process. A missing file is not an error: the token is
empty, and an empty token keeps the endpoint closed.

`DiscordApi.HandleAsync` does these checks in order:

1. The caller's address is checked against `DiscordThrottle`. After ten wrong
   tokens in one minute the address gets `429 Too many wrong tokens. Try again
   later.` until the minute passes, before the token is even compared. Another
   address is not affected, and a good token calls `Reset` and clears the count.
2. `DiscordStatus.Allows(DiscordStatus.Enabled, DiscordStatus.Token, supplied)`,
   where the supplied token comes from `?token=` or the `X-Discord-Token`
   header. Anything but a match is `401` and records one failure against the
   address. The token check runs before the method check, like the agent
   bridge, so a stranger does not learn from a `405` that the route exists.
3. `GET` only. Anything else with a good token is `405` with a JSON body.
4. The route must be `status`; another `/api/discord/...` path is `404`.
5. The body is built inside `GameThread.Run`, because `NetState.Instances` and
   `Core.StartTime` are world state. `VersionText` adds the assembly's
   `major.minor.build.revision` as `version`, so a bot can name the build it is
   talking to.
6. `WriteJson` sets `application/json` and `Cache-Control: no-store`.

The plain HTTP port does not redirect these token endpoints. A `308` redirect
drops `X-Discord-Token`, so `KestrelHost` answers `426` with a JSON error that
names HTTPS, and no token crosses plain HTTP.

`Allows` fails closed on every input that is not a real secret: the feature is
off, the configured token is empty, the configured token is only whitespace, the
caller sent nothing, or the values differ. A token that is only spaces is a
configuration mistake, and the first test run caught the version that accepted
it: `TokenMatches` used `IsNullOrEmpty`, and `Allows(true, "   ", "   ")` came
back true. It now uses `IsNullOrWhiteSpace`.

`TokenMatches` compares every byte with `difference |= left[i] ^ right[i]` rather
than exiting at the first mismatch, so the reply time does not report how much of
a guess was right. Length is compared first, which does reveal a token's length;
that is the usual trade in a byte comparison and it tells an attacker nothing
useful about a long random token.

The body:

```json
{
  "ok": true,
  "shard": "NexusUO Dev",
  "up": true,
  "playersOnline": 7,
  "uptime": "01.02:03:04",
  "started": "2026-12-09T05:00:00Z",
  "checked": "2026-12-10T07:03:04Z",
  "version": "0.5.0.0"
}
```

`up` is always true in a body that exists: only a running shard can write it. A
bot reads "down" from a refused connection or a timeout, which is also why there
is no `"shuttingDown"` value - the process that would report it is the process
going away. `uptime` uses the same `dd.hh:mm:ss` shape as the status page.

`DiscordApi.Initialize` runs at `CallPriority(2100)`, after the Kestrel host
starts at 2000, and prints one of three console lines:

```
Discord: status endpoint off.
Discord: enabled but no token; create Config/Discord.token or set NEXUSUO_DISCORD_TOKEN. The status endpoint stays closed.
Discord: status endpoint at /api/discord/status.
```

## Decisions

- **Inbound poll, not an outbound webhook.** A Discord webhook is one way: the
  shard can post into a channel, but nothing can ask it a question. `!status`
  needs an answer, so the shard serves one.
- **Not a gateway bot.** Running the bot inside the shard would need the Discord
  gateway, a bot token, a WebSocket client and a library, all inside the game
  process, and every command change would mean a shard restart. The bot belongs
  outside, where it can be restarted on its own.
- **A shared token, not a session.** A bot has no game account, and handing a
  bot a game password would give it the account. The token is a separate secret
  and it can be changed with one restart.
- **The token is not in `Config/Discord.cfg`.** That file is tracked, and this
  tree is published: a token there would be committed on the first `git add`.
  The switch stays in the tracked file and the secret goes to a file `.gitignore`
  covers, the same arrangement as the HTTPS certificate (`*.pfx`). The
  environment variable comes first because a hosted bot already has one.
- **A missing token file is not an error.** It means "no token yet", which is
  the state of a fresh checkout, and the endpoint stays closed. A warning on
  every start would train an operator to ignore the warning that matters.
- **Fail closed.** Off, empty token, whitespace token, no token from the caller
  and a wrong token all answer the same `401`. The endpoint cannot be opened by
  forgetting a setting.
- **No player names.** The count is what the community asked for. Names would be
  a privacy decision, and the page that does show them stays behind a session.
- **Its own framework folder.** `Server/Crucible/Frameworks/Discord/` is
  discovered like every other `IKestrelApi`, so the feature is one folder, one
  config file and one line in `IsPublic`. Deleting the folder and the config file
  removes it; the stale `IsPublic` line then matches nothing.
- **`Enabled` defaults to `False`; this install sets `True`.** A new install
  does not publish an endpoint by accident. The operator sets two lines when they
  want it.
- **The token check precedes the method check, and wrong tokens are counted.**
  A stranger gets the same `401` for any method, and ten failures in a minute
  from one address get `429` until the window passes. The rejected alternative
  was an unbounded byte compare per guess with no counter.
- **The token file is re-read when its timestamp changes.** A rotation no longer
  needs a shard restart; the file check is one `GetLastWriteTimeUtc` per request.
  The rejected alternative was keeping the `Lazy<string>` cache and requiring a
  restart for every rotation.

## Verification

- **Tests:** `dotnet test Server.Tests` -> **16 passed, 0 failed**. The first run
  was 15 passed and 1 failed: `EnabledWithoutTokenAnswersNothing`, because a
  whitespace-only token was accepted. The cause was `IsNullOrEmpty` in
  `TokenMatches`, the fix is `IsNullOrWhiteSpace`, and the rerun passed. The six
  new tests cover disabled, empty and whitespace token, wrong and right token,
  and the body's fields, including a clock that would go backwards.
- **Build into the repository root, 2026-12-09:** `dotnet build NexusUO.sln -v q`
  -> **0 errors, 4 warnings** (the baseline `CS8632` x2 and `CA2022` x2). The
  shard was stopped first, so the root binaries were replaced; `Server.dll` in the
  root matches the build output byte for byte.
- **Run, 2026-12-09, with `Config/Discord.token` holding a 64-character hex token:**
  start up printed `Discord.Enabled=True` and
  `Discord: status endpoint at /api/discord/status.` over HTTPS on 5001. Against
  `https://127.0.0.1:5001/api/discord/status`:

  | Request | Answer |
  | --- | --- |
  | no token | `401` |
  | wrong token, `X-Discord-Token: wrong` | `401` |
  | right token, header | `200`, `{"ok":true,"shard":"NexusUO Dev","up":true,"playersOnline":0,"uptime":"00.00:00:07",...}` |
  | right token, `?token=` | `200` |
  | `POST` with the right token | `405` |
  | `/api/discord/other` with the right token | `404` |
  | headers on a `200` | `Content-Type: application/json`, `Cache-Control: no-store` |

- **Not run:** the `Discord.Enabled=False` path on a live shard; the
  `no token` start up line was seen only in the earlier build, before the message
  named the token file. A player count above zero was not seen, because nobody was
  connected. `NEXUSUO_DISCORD_TOKEN` was not exercised; only the file path was.

## Gaps

- Nothing announces a stop or a start in Discord. A channel that should say "the
  shard is up" needs an outbound webhook, which is a second, write-only path and
  a webhook URL from the operator; it is not built.
- ~~**The method check runs before the token check.**~~ **Closed 2026-12-19:** the
  throttle and token check now run before the method check. Built and
  unit-tested 2026-12-19; not run live.
- ~~**A wrong token is not counted or delayed.**~~ **Closed 2026-12-19:**
  `DiscordThrottle` counts failures per address and answers `429` after ten in a
  minute (`DiscordThrottleTests`). Built and unit-tested 2026-12-19; not run
  live.
- ~~**The body has no version or build identifier.**~~ **Closed 2026-12-19:** the
  body carries `version` from the assembly version (`BodyReportsTheBuildVersionWhenGiven`).
- ~~**The token is cached for the life of the process.**~~ **Closed for the file
  path 2026-12-19:** the file is re-read when its timestamp changes; the
  environment variable still needs a restart.
- A token in the query string appears in a reverse proxy's access log. The
  `X-Discord-Token` header avoids that; both are accepted.
- The environment variable path was not run; only the file was.
- The bot is not in this tree. `Documentation/user/discord-status.md` carries a
  Node.js sample that reads the JSON by field name, so a change to the body means a
  change to that page as well. Nothing checks the sample against the endpoint: it
  was syntax-checked, not run against Discord.
- **2026-12-19 changes.** The reordered check, throttle, version field, token
  refresh and `426` answer were written with tests; the 2026-12-19 build and
  full test check at the end of this page passed, and no live request was made.

## Next step

The 2026-12-19 build and `DiscordStatusTests`/`DiscordThrottleTests` passed. Next,
enable `Config/Discord.cfg` on a scratch install and call the address with no
token, a wrong token (eleven times to see `429`) and the right one. Confirm the
three console lines by flipping the two keys. A start and stop
announcement needs an operator-supplied webhook URL and is left open.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
