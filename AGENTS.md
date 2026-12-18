# Project instructions

## Documentation is part of the work

Every system we work on gets its own Markdown file in `Documentation/`. Create it
the first time the system is touched, and update it in the same change whenever
behaviour, a decision, or a limitation changes.

Each file should carry:

- purpose and the problem it solves,
- a file map (which file owns what),
- how it works, grounded in the real member names and paths,
- decisions with their reasons, including alternatives that were rejected,
- verification status: what was built, what was run, what was **not** verified,
- known gaps and the next step.

Do not present build-only checks as runtime verification.

Systems documented so far:

- `Documentation/Engineering/prototyping-framework.md`
- `Documentation/Engineering/crucible-content-registry.md`
- `Documentation/Engineering/spawn-engine.md`
- `Documentation/Engineering/ultima-store.md`
- `Documentation/Engineering/map-rendering.md`
- `Documentation/Engineering/echo-of-mondain.md`
- `Documentation/Engineering/moving-fire-wall.md`
- `Documentation/Engineering/linux-portability.md`
- `Documentation/Engineering/hello-world-webux.md`
- `Documentation/Engineering/web-access.md`
- `Documentation/Engineering/creature-spawn-proof.md`
- `Documentation/Engineering/death-knight.md`
- `Documentation/Engineering/champion-system.md`
- `Documentation/Engineering/node-survey.md`
- `Documentation/Engineering/quest-engine.md`
- `Documentation/Engineering/spawn-regions.md`
- `Documentation/Engineering/event-engine.md`
- `Documentation/Engineering/quest-themes-and-event-gaps.md`
- `Documentation/Engineering/invasion-spawners.md`
- `Documentation/Engineering/door-placer.md`
- `Documentation/Engineering/tribes.md`
- `Documentation/Engineering/community-collections.md`
- `Documentation/Engineering/tribe-tools.md`
- `Documentation/Engineering/content-backups.md`
- `Documentation/Engineering/sector-activation.md`
- `Documentation/Engineering/loot-fidelity.md`
- `Documentation/Engineering/fillable-containers.md`
- `Documentation/Engineering/script-index.md`
- `Documentation/Engineering/content-audit.md`
- `Documentation/Engineering/panel-audit.md`
- `Documentation/Engineering/web-security.md`
- `Documentation/Engineering/world-lock.md`
- `Documentation/Engineering/shutdown-request.md`
- `Documentation/Engineering/auto-restart.md`
- `Documentation/Engineering/config.md`
- `Documentation/Engineering/accounts.md`
- `Documentation/Engineering/bans-and-firewall.md`
- `Documentation/Engineering/licensing.md`
- `Documentation/Engineering/factions.md`
- `Documentation/Engineering/discord-status.md`
- `Documentation/Engineering/my-characters.md`
- `Documentation/Engineering/divergence-audit.md`
- `Documentation/Engineering/game-loop.md`
- `Documentation/Engineering/agent-bridge.md`
- `Documentation/Engineering/shard-feed.md`
- `Documentation/Engineering/command-box.md`
- `Documentation/Engineering/idoc.md`
- `Documentation/Engineering/flame-text.md`
- `Documentation/Engineering/camps.md`
- `Documentation/Engineering/headless-client.md`
- `Documentation/Engineering/seer-plugin.md`
- `Documentation/Engineering/wanda.md`
- `Documentation/Engineering/void-creatures.md`

`Documentation/Engineering/upstream-review.md` and
`Documentation/Engineering/ghost-site.md` are local references and the
exception to the list above: `.gitignore` keeps them on this machine only, so a
fresh clone has no copy. Update them like the rest when a decision moves them, and
do not add a link to them from a tracked page.

Event creation and quest creation have both started; their engineering
documents are `Documentation/Engineering/event-engine.md` and
`Documentation/Engineering/quest-engine.md`. Each system gets its own file when work on it
starts, not before — a file describing an unbuilt system is speculation, not
documentation.

Use `Documentation/`, not `docs/`: `.gitignore` line 22 ignores `/Docs`, and Git
matches that case-insensitively on Windows, so a `docs/` folder is silently
untracked.

### Layout: engineering vs. user

Two trees, and a system keeps its file name in both, so each engineering
document has an obvious user counterpart:

- `Documentation/Engineering/` — how the system is built: purpose, file map,
  decisions with rejected alternatives, verification status, gaps and next step.
  Everything the paragraphs above require goes here.
- `Documentation/user/` — how a player, GM, event runner, content author or
  operator uses it: the commands with access levels, the gump labels, the web
  page and route, the safe procedure, the limits that bite at the keyboard. No
  class names, no line numbers, no build or verification talk. Each page ends
  with a "Need the internals?" line pointing at `../Engineering/<same name>.md`.
  `Documentation/user/README.md` is the index and lists, with a reason, any
  system that has no user page.

Do not sanitise an engineering document in place to make a user version: write
the user page separately, or it loses the detail the engineering page exists
for. When behaviour changes, both pages change in the same edit. `AGENTS.md`
stays at the root.

## Repository conventions

- Build: `dotnet build NexusUO.sln`. Output is written to the repository root
  (`OutputPath ..\`), so the shard and the build share a directory.
- Stop the shard with `shutdown nosave` before rebuilding. Never build while
  `NexusUO.exe` is running; the binaries are locked.
- Never read, print or modify `Saves/Accounts/accounts.xml`. Web login uses game
  accounts.
- Only `.cs` changes need a build. `.html` and `.css` are read per request.
- Keep scope tight: fix or build what was asked, no unrequested refactors,
  features or polish.
- The user commits and pushes. Do not commit or push on their behalf.
- `*.json` is git-ignored. `Spawns/all_spawns.json` and `Encyclopedia/*.json` are
  content data, not source; preserve their formatting (indented, CRLF, ASCII).
- Migration commands (`[BuildWorld`, `[MigrateSpawns`) regenerate
  `Spawns/all_spawns.json` from XML and undo hand pruning. Use `[JsonReload` to
  reload definitions without rewriting the database, and `[JsonSave` to write the
  in-memory set over the file when an external edit has blocked saving.
