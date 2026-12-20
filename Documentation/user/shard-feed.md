# Shard feed

The shard feed shows the last few hundred lines the shard printed, in a browser tab, in
place of a console window that is not in front of you. It is read-only: the shard writes to
it, the page only reads.

## What you see

Open `/feed`, in the **Operations** group of the navigation, under **Journal**. It needs
**GameMaster** access, because the lines name accounts, web paths and exception text.

The page holds a black console view. Each line has three parts:

| Part | Meaning |
| --- | --- |
| The time | When the shard printed the line, in your own local time |
| The tag | What kind of line it is, in capitals |
| The text | The line, exactly as the console window shows it |

New lines arrive on their own every two seconds. The view stays at the newest line while
you are at the bottom of it, and stops following when you scroll up to read something.

## The tags

| Tag | What it holds |
| --- | --- |
| `INFO` | Everything else: startup, script compilation, the crawl of the world load |
| `WORLD` | Saves and backups: `World: Saving...`, `Save finished in ...`, the auto-save lines |
| `CONNECTION` | Clients: `Login: ...`, `Client: ...`, a client that connects or leaves |
| `COMMAND` | A line that starts with `[Command]` or `Command:`, the staff command log and Command Box or agent-bridge runs |
| `EVENT` | The event engine: a run that starts, a rank that is paid, a held prize |
| `WEB` | The web panel: `[Kestrel]`, `[GameThread]`, the spawn manager's own lines |
| `EXCEPTION` | A failure, with the stack lines under it, in red |

Click a tag button to show or hide that kind. The page remembers nothing across a reload,
so every kind is shown again when you come back.

## Mute a line you are tired of

Type words in **Mute lines that contain** to hide every line that holds them. Separate
several words with commas, for example:

```
World: Saving, Client:, Fast movement
```

The match is not case sensitive and it looks anywhere in the line. Your mute list stays in
this browser, so another staff member is not affected by it. Empty the box to see everything
again.

**Pause** stops the page from asking for new lines while you read. The shard keeps printing,
so nothing is lost: when you press **Resume** the lines that arrived in between appear.
**Clear view** empties the page only; the shard still holds its 500 newest lines.

## What it does not do

- It does not keep anything. A restart starts the feed again, and the newest 500 lines are
  all that exist. For a record that outlives the shard, use the logs on disk:
  `Logs/Exceptions/` for failures and `Saves/Crucible/` for the content audit.
- It does not show in-game speech, gump text or anything the shard does not print to its
  console window.
- It cannot run a command. Use the Command Box at `/console` for the allowlisted
  event and quest commands; the feed only shows what the shard already said.
- One very long line, such as a serialised exception, is cut at 2000 characters and ends
  with `[line cut]`.
- If the page was paused or behind for more than 500 lines, it says so under the console.
  Older lines left the feed before the page read them.

Need the internals? See `../Engineering/shard-feed.md`.
