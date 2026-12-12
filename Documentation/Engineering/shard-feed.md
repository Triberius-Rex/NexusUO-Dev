# Shard feed

The shard feed is `/feed`, a page over the last 500 lines the shard printed to its console.
It is the in-panel version of the console window: tagged by kind, filtered in the browser,
and read-only. It is item 2 of the backlog in `hello-world-webux.md`.

The panel already showed content: `/journal` is the content audit and `/status` is counts.
Nothing showed the shard's own runtime output, which lives on the console and in
`Logs/Console.log` on a Windows service install. A staff member without the console in front
of them had no way to see `World: Saving...`, a failed sign-in or a `[Kestrel]` failure.

## Files

| Path | Role |
| --- | --- |
| `Server/Crucible/Frameworks/Diagnostics/ShardFeed.cs` | The ring, the kind tags, the `TextWriter` the console is copied into |
| `Server/Crucible/Frameworks/Diagnostics/FeedApi.cs` | `GET /api/feed/entries` |
| `Server/Crucible/Pages/feed.html` | The page: console view, kind buttons, mute box, two second poll |
| `Server/Main.cs` | `Console.SetOut` now adds `ShardFeed.Writer` beside the console and the file logger |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/feed` page route; `/feed` and `/api/feed/` at `WebSessions.MinimumAccess` |

## How a line gets in

There is no second logging channel. This core already prints what an operator needs to the
console, and every call site writes there, so the feed taps the console instead of asking
hundreds of sites to log twice.

`Core.Main` already replaces `Console.Out` with a `MultiTextWriter`, so the console is
already one of several streams. `ShardFeed.Writer` is one more stream in that list:

```csharp
Console.SetOut(MultiConsoleOut = new MultiTextWriter(Console.Out, ShardFeed.Writer));
```

`ShardFeedWriter` collects characters until a newline and hands the finished line to
`ShardFeed.Add`. Collecting on the newline matters: `Console.Write` calls arrive in
fragments, and a ring of fragments would be unreadable. One line longer than 2000
characters is cut there and ends with `[line cut]`.

Kestrel's own logging is in the feed too. The host is built after this `SetOut`, and
`AddConsole` takes the current `Console.Out`, which is the tee by then. So a Kestrel warning
reaches the console, `Logs/Console.log` on a service install, and the feed.

The tag is decided once, on the write, by `ShardFeed.KindOf`:

| Kind | Recognised by |
| --- | --- |
| `exception` | the text holds `Exception`, or is an indented line that starts with `at ` |
| `web` | starts with `[Kestrel`, `[GameThread]`, `[SpawnWebApi]`, `[ProtoApi]`, `[QuestApi]` or `[EventApi]` |
| `event` | starts with `[Events` or `[EventEngine]` |
| `connection` | starts with `Login:`, `Client:`, `Client Type:`, `Connect` or `Disconnect` |
| `world` | starts with `World:`, `Closing Save Files`, `Save finished`, `Saving...`, `Snapshot` or `[AutoSave]` |
| `command` | starts with `[Command]` or `Command:` |
| `info` | everything else |

Order matters, and it is the order above: an exception printed by a web route is an
exception first, because that is the line a reader is looking for. The rules read the text
the console already prints, so a line whose wording changes moves to `info` rather than
disappearing.

## The ring

- 500 lines, `Queue<ShardLine>` under one lock, id, UTC time, kind and text. A new line
  drops the oldest once the ring is full.
- Writes come from any thread, reads from a Kestrel thread. Both take the same lock; the
  page's poll takes it once per request for a copy of the lines, not for each line.
- Nothing is written to disk and nothing survives a restart. The records that must outlive
  the process stay where they were: `Logs/Exceptions/` and `Saves/Crucible/`.

## The route

`GET /api/feed/entries?after=<id>&count=<n>`

```json
{
  "ok": true,
  "oldest": 41,
  "newest": 88,
  "capacity": 500,
  "lines": [
    { "id": 87, "at": "2026-12-12T22:04:11.4182Z", "kind": "world", "text": "World: Saving..." }
  ]
}
```

- `after` is the newest id the page already holds; only newer lines come back. `0` means
  "everything held".
- `count` defaults to 200 and is clamped to 1..500.
- `oldest` is the id of the oldest line still in the ring, so the page can tell that its
  last poll was too slow and lines were lost. The page says so under the console instead of
  pretending the stream is unbroken.
- Use `GET` only: any other method answers `405`. An unknown path under `/api/feed/` answers
  `404` with `Use entries.`
- The answer does not cross `GameThread.Run`. The ring holds finished strings and no world
  state, so a request may read it from a Kestrel thread.

Access is `WebSessions.MinimumAccess` (GameMaster) for the page and the route, in
`KestrelHost.RequiredAccess`, beside the journal. The feed names accounts on the login
lines, web paths and exception text, so it is staff information, not player information. A
lower-ranked account is sent back to `/` with a `302`, and the menu entry is
removed by `HideInaccessibleLinks`, because the rule sits in that one function.

## The page

`feed.html` polls `/api/feed/entries` every two seconds with the last id it saw and keeps at
most 500 lines in the browser. It does not cross the queue, holds no token, and needs no
new CSS in `site.css`: its own `<style>` block carries the console colours, as six other
pages already do.

- The kind buttons are a show/hide set. Nothing is stored, so every kind is on again after
  a reload.
- **Mute lines that contain** is a comma-separated list of case-insensitive substrings,
  kept in `localStorage` under `feedMute`. It is per browser, so one staff member's mute
  list does not change another's page. Filtering is client-side, which keeps the route
  read-only and the server out of a preference.
- **Pause** stops the poll on the page only; the shard keeps capturing. **Resume** fetches
  what arrived in between. **Clear view** empties the page's copy, not the ring.
- The view follows the newest line only while the reader is at the bottom.

## Limits and what was rejected

- **A second log sink on `CrucibleLog` and friends.** Rejected: it leaves every
  `Console.WriteLine` in the engine and in the third-party services outside the feed, which
  is most of what a reader wants to see.
- **Reading `Logs/Console.log` from the page.** Rejected: the file only exists on a service
  install, it grows without bound, and a tail of a file says nothing about what just
  happened in the last two seconds.
- **Running a command from the page.** Not in this change: the reply to a staff command
  goes to a character, and capturing it needs a session to attach to. It is item 3 of the
  same backlog.
- **Kind filtering on the server.** Rejected: the mute list is a reading preference, and a
  server-side filter needs a write route and a file for it. The ring is small enough to
  filter in the browser.

## Verification

- Built 2026-12-12: `dotnet build NexusUO.sln -v q -o $LOCALAPPDATA/Temp/nxfeedbuild` →
  **0 errors**, 1 warning (`NETSDK1194`, the solution-level output path). Then stopped the
  shard with `shutdown.request` (save 0.24 s) and built the root:
  `dotnet build NexusUO.sln --no-incremental -v q` → **0 errors, 0 warnings** in 10.8 s.
The incremental root build before it finished in 1.4 s and left `NexusUO.dll` at its old
timestamp, so the shard that started from it ran the previous assembly; a run of
`--no-incremental` after the last source edit is what a restart needs.
- Checked by inspection: the thirteen page files that carry the sidebar gained one `/feed`
  entry after the Journal anchor and nothing else (`git diff --stat` → 43 insertions,
  0 deletions, no line-ending churn), and `feed.html` carries the same block with
  `class="active"` on its own entry.
- **Run on 2026-12-12** against the live shard on the new build (started 22:27, PID 14508):
  `GET https://127.0.0.1:5001/feed` → `302` to `/login?next=%2Ffeed`,
  `GET /api/feed/entries` → `401 {"ok":false,"error":"Not signed in.","login":"/login"}`,
  and `http://127.0.0.1:5000/feed` → `308` to `https://127.0.0.1:5001/feed`. The route and
  its gate exist and the page is behind the same sign-in as `/journal` (`302` for both).
  The shard printed its usual start up and a `[Core]` line a minute with the console tee in
  place, so `Console.SetOut` still drives the console.
- **Ring, tags and paging, run on 2026-12-12** with a throwaway console project that
  compiles this same `ShardFeed.cs`: nine lines covering every kind were tagged as the table
  above says (`World: Saving...` world, `Login:` connection, `[Events]` event,
  `[GameThread]` web, `[Command]` command, an exception and its 3-space and tab stack frames
  exception, two plain lines info), a `Console.Write` plus `WriteLine` pair produced one
  line, 608 lines left 500 in the ring with ids 109..608, and `Snapshot(newest - 2, 500)`
  returned the two newest. The probe found a real bug first: a 3-space stack frame was tagged
  `info` because the rule expected exactly two spaces, and an indented-only check replaced it,
  so `at the end of a sentence` stays `info` while `   at Server.Core.Run()` is `exception`.
- **Not run**: a signed-in GameMaster has not opened `/feed`, so the page's own rendering,
  the two second poll, the kind buttons, the mute box and the pause button have not been seen
  on screen, and no answer of `/api/feed/entries` with a session has been read. The live ring
  inside the shard was never read either: the probe exercises the same file, not the running
  process. The first browser look is the next step, and the first thing to check there is that
  a `World: Saving...` line arrives while a save runs.
