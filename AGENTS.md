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

- `Documentation/prototyping-framework.md`
- `Documentation/crucible-content-registry.md`
- `Documentation/spawn-engine.md`
- `Documentation/ultima-store.md`
- `Documentation/map-rendering.md`
- `Documentation/linux-portability.md`
- `Documentation/hello-world-webux.md`
- `Documentation/creature-spawn-proof.md`
- `Documentation/echo-of-mondain.md`
- `Documentation/death-knight.md`
- `Documentation/champion-system.md`
- `Documentation/node-survey.md`
- `Documentation/quest-engine.md`
- `Documentation/spawn-regions.md`
- `Documentation/event-engine.md`
- `Documentation/invasion-spawners.md`
- `Documentation/door-placer.md`
- `Documentation/tribes.md`
- `Documentation/tribe-tools.md`
- `Documentation/content-backups.md`
- `Documentation/sector-activation.md`
- `Documentation/loot-fidelity.md`
- `Documentation/script-index.md`
- `Documentation/content-audit.md`
- `Documentation/config.md`
- `Documentation/licensing.md`

Event creation and quest creation have both started; their engineering
documents are `Documentation/event-engine.md` and
`Documentation/quest-engine.md`. Each system gets its own file when work on it
starts, not before — a file describing an unbuilt system is speculation, not
documentation.

Use `Documentation/`, not `docs/`: `.gitignore` line 22 ignores `/Docs`, and Git
matches that case-insensitively on Windows, so a `docs/` folder is silently
untracked.

### Future layout: engineering vs. user

When user-facing documentation is written, split into
`Documentation/engineering/` and `Documentation/user/`. Keep the same file name
for the same system in both trees (`spawn-engine.md`, `prototyping-framework.md`,
...), so every engineering document has an obvious user counterpart and links
between them stay predictable. Do not create a third layout later; do not
sanitise engineering documents in place — write the user version separately.
The current flat `Documentation/*.md` files are the engineering set and move into
`Documentation/engineering/` at that point. `AGENTS.md` stays at the root.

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
