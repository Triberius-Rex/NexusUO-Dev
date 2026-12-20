# Agent bridge

The agent bridge lets a tool on the shard machine read what the running shard
knows: how many players are online, which events are running, the last event
lines, every top-donor prize and whether it was handed over, and who is online
with how full their backpack and bank box are.

It reads, and eight of its addresses are read-only. One more address, `run`, runs
a short line from a fixed list of event and quest commands and gives you the
reply as text. Nothing else can be run, and no item is moved.

You do not need a game account, and you do not sign in. The bridge answers on the
machine the shard runs on, and only to a caller that gives the token.

## Turn it on

1. Open `Config/Agent.cfg` and check `Enabled=True`.
2. Put the token in `Config/Agent.token`: one long random line, nothing else.
   That file is kept out of the repository on purpose. If you would rather keep
   the token in the environment, set `NEXUSUO_AGENT_TOKEN` instead; it wins over
   the file.
3. Restart the shard. The console shows
   `Agent: read-only bridge at /api/agent/ (loopback and token).`
   With no token it shows a warning and the bridge stays closed.

## Call it

Send the token in the `X-Agent-Token` header. Keep it out of addresses: a token
in an address is copied into your shell history and into logs.

```
curl -sk -H "X-Agent-Token: YOUR-TOKEN" https://127.0.0.1:5001/api/agent/status
```

The read addresses:

| Address | Read this |
| --- | --- |
| `/api/agent/status` | Shard name, player count, how many events run, how many prizes wait, start time and uptime |
| `/api/agent/events` | Every event document with its phase, its end time, its steps and its objectives |
| `/api/agent/log?count=40` | The last event activity lines, newest first, between 1 and 200 |
| `/api/agent/awards` | Every top-donor prize: rank, winner, item, points, and the time it was given or is still held |
| `/api/agent/players` | Who is online: name, serial, account, place, and the item count and weight of the backpack and bank box against their limit. A bank box that the character has not opened this session reads `0` |
| `/api/agent/journal?count=40` | The content audit trail, newest first: what changed, when, and which account did it. Between 1 and 500 rows |
| `/api/agent/history?kind=event&id=<id>` | The kept versions of one event, quest, definition, tribe or decoration document: when each was replaced, its revision and its size, newest first. Add `&revision=<rev>` to read one version's JSON |
| `/api/agent/feed?count=40` | The newest console lines the shard printed: the same ring `/feed` shows, between 1 and 500 |

Use `https://127.0.0.1:5001`. The plain HTTP port answers these token routes with
`426` and a message to use HTTPS, so a token never crosses plain HTTP.

A prize with no given time is still held for its winner. That is the quickest way
to see why someone did not receive a prize after a run ended: look at
`/api/agent/awards`, find the rank, and read `heldUtc`.

## Run a command

The one address that acts is `/api/agent/run`, and it is a `POST`:

```
curl -sk -X POST -H "X-Agent-Token: YOUR-TOKEN" \
     -H "Content-Type: application/json" \
     -d '{"line":"Events status top-prize-test"}' \
     https://127.0.0.1:5001/api/agent/run
```

The answer holds the reply in `lines`, one string per line, plus `ok`,
`usage`, `line` and `error`. A body that is only the line, with no JSON around
it, also works.

`Events start` and `Events stop` change the running shard. They need
`"confirm": true` in the JSON body beside the line; without it the answer is
`428` and nothing runs:

```
-d '{"line":"Events start top-prize-test","confirm":true}'
-d '{"line":"Events stop top-prize-test","confirm":true}'
```

What it runs is the fixed list in `command-box.md`: `Events list|status|start|
stop|reload` and the five quest lines. The token counts as the machine's owner,
so it reaches every row. Anything else is refused with `ok` false and a message,
and the HTTP status is still `200`, because the request was answered.

## The answers

| Answer | Means |
| --- | --- |
| `200` | The answer follows |
| `401` | The token is wrong, missing, or the bridge is off |
| `403` | The call did not come from the shard machine. The token does not matter here |
| `405` | The wrong method for that address: `run` needs `POST`, every other address needs `GET` |
| `404` | The address is not one of the routes above |
| `428` | `Events start` or `Events stop` without `"confirm": true` in the body |
| `429` | Too many calls: 120 reads or 20 runs in 10 seconds from one address. Wait a few seconds |
| `426` | The plain HTTP port was called with a token. Use the HTTPS port |

A prize that goes to the bank box, or is held, is reported in the event activity
log, which is the same list `/api/agent/log` returns.

## Safe use

- Keep `Config/Agent.token` private. Anyone who reads it can read this state and
  run the event and quest lines, which includes starting and stopping an event.
- Each call is limited by address: 120 reads and 20 runs in 10 seconds. A run
  also prints a `Command: agent ran ...` line to the console feed.
- A new token needs a shard restart, because the token is read once.
- To close the bridge, set `Enabled=False` in `Config/Agent.cfg` and restart. The
  addresses then answer `401` like a wrong token.

Need the internals? See `../Engineering/agent-bridge.md`.
