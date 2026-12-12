# Agent bridge

The agent bridge lets a tool on the shard machine read what the running shard
knows: how many players are online, which events are running, the last event
lines, every top-donor prize and whether it was handed over, and who is online
with how full their backpack and bank box are.

It reads only. Nothing here starts a run, stops one, moves an item or sends a
message. Use the **Event engine** page for that.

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

Four addresses do everything:

| Address | Read this |
| --- | --- |
| `/api/agent/status` | Shard name, player count, how many events run, how many prizes wait, start time and uptime |
| `/api/agent/events` | Every event document with its phase, its end time, its steps and its objectives |
| `/api/agent/log?count=40` | The last event activity lines, newest first, between 1 and 200 |
| `/api/agent/awards` | Every top-donor prize: rank, winner, item, points, and the time it was given or is still held |
| `/api/agent/players` | Who is online: name, serial, account, place, and the item count of the backpack and bank box against their limit. A bank box that the character has not opened this session reads `0` of `0` |

Use `https://127.0.0.1:5001`. The plain HTTP port only redirects, and a redirect
drops your token header, so nothing is answered there.

A prize with no given time is still held for its winner. That is the quickest way
to see why someone did not receive a prize after a run ended: look at
`/api/agent/awards`, find the rank, and read `heldUtc`.

## The answers

| Answer | Means |
| --- | --- |
| `200` | The answer follows |
| `401` | The token is wrong, missing, or the bridge is off |
| `403` | The call did not come from the shard machine. The token does not matter here |
| `405` | You used something other than `GET`. The bridge is read-only |
| `404` | The address is not one of the five above |

A prize that goes to the bank box, or is held, is reported in the event activity
log, which is the same list `/api/agent/log` returns.

## Safe use

- Keep `Config/Agent.token` private. Anyone at the shard keyboard who reads it can
  read this state, and nothing else.
- A new token needs a shard restart, because the token is read once.
- To close the bridge, set `Enabled=False` in `Config/Agent.cfg` and restart. The
  addresses then answer `401` like a wrong token.

Need the internals? See `../Engineering/agent-bridge.md`.
