# Script Index

## Purpose and the problem it solves

The shard compiles 6,413 `.cs` files into two assemblies, and nothing could list
them. A creator who heard "there is a `LordSoth` in `Scripts/Custom/DeathKnight`"
had to know the name already, or read the source tree. The Lab could list the
types constructible from one base type (`/api/proto/catalog?type=...`), but not
answer the flat question: *what compiled types exist, what do they extend, what
can I set on one, and what commands do they add?*

This is the librarian for that shelf: a read-only index built from the loaded
assemblies, a JSON endpoint over it, and a search panel in the Prototyping Lab
that can adopt a found type as a definition's base type.

It is **discovery, not extraction**. It cannot turn arbitrary code into
behaviour, capabilities or node types — see "What it deliberately is not".

## File map

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/ScriptIndex/ScriptIndex.cs` | Builds and caches the index; `Search`, `Find`, `All`, `CountMatching` |
| `Scripts/Crucible/Frameworks/ScriptIndex/ScriptIndexApi.cs` | `IKestrelApi` for `/api/scripts/*` |
| `Server/Crucible/Pages/prototyping-lab.html` | "Script index" panel in the definition column, its CSS, and the fetch helpers |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | Unchanged; the panel reuses `/api/proto/properties?type=` through the existing "Load inherited fields" path |

The feature itself changed no file under `Server/`; the one later change there is
`Server/Crucible/Frameworks/Kestrel/KestrelHost.cs`, which gained the Seer gate for
`/api/scripts/`. `ScriptCompiler`, `CommandSystem`, `WebSessions` and `IKestrelApi`
are only read.

## How it works

**Index.** `ScriptIndex.Build` walks `ScriptCompiler.Assemblies` (the loaded
`Scripts.dll` plus the server assembly) once, behind a `Lazy`-style lock, and
keeps:

- type name, namespace, assembly, base type name, `IsAbstract`;
- `Kind`: `creature` (`Mobile` subclass), `item` (`Item` subclass), or `tool`
  (any other type that declares at least one command);
- the public instance properties with a setter, excluding indexers and
  `object`'s own, each with its rendered type and declaring type;
- the commands whose handler `Method.DeclaringType` is that type, with the
  access level and the `[Usage]` / `[Description]` text read by attribute type
  name rather than by reference.

Types without a kind are skipped, as are interfaces, generic definitions and
compiler-generated names (they contain `<`). When two assemblies declare the
same type name the first wins and both are still listed — a duplicate name is a
shard problem the index should not conceal.

`ScriptIndex.Duplicates()` collects every row whose name is declared more than
once, grouped ordinal-ignore-case because `_byName` is, and ordered by name then
assembly. `list` returns it, `stats` counts it, and the panel prints one line
above the results. `Find`, `Details` and `Use as base` still resolve to the first
row, and the line says so.

**Search order** is exact name, then prefix, then anywhere, then shortest name,
so `Orc` outranks `OrcBomber`. The needle matches the type name or its base type,
which is how "everything that extends BaseVendor" works.

**Cost.** One reflection pass over both assemblies on first use, cached for the
life of the process; `[ContentRegistry reload` does not invalidate it because
types do not change while the shard runs. A search is a linear filter over an
in-memory array of a few thousand entries, so the panel's 250 ms debounce is
politeness rather than necessity.

### API

All routes require `Seer` (`WebSessions.LabMinimumAccess`) and are
`Cache-Control: no-store`. The host gates `/api/scripts/` at Seer
(`WebSessions.LabMinimumAccess`) in `RequiredAccess`; `HandleAsync` repeats the
check as a second line — reading type names is harmless, but command names,
their access levels and the writable field list are authoring information.

| Route | Returns |
| --- | --- |
| `GET /api/scripts/list?q=&kind=&limit=` | `{ ok, total, count, duplicates[], scripts[] }` — light rows: `name, ns, assembly, kind, baseType, abstract, properties, commands`; `duplicates[]` carries `name, ns, assembly` |
| `GET /api/scripts/type?name=LordSoth` | `{ ok, script }` — the row plus `properties[]` (`name, type, declaring, canWrite`) and `commands[]` (`name, access, usage, description`) |
| `GET /api/scripts/stats` | `{ ok, total, creatures, items, tools, commands, duplicates }` |

`limit` is clamped to 1–200, default 25. `kind` accepts `creature`, `item`,
`tool`, `all` or empty.

### Lab panel

The definition column gains a **Script index** block under the base type field:
a search box, Search/Clear buttons, and a result list. Each row shows the type,
its kind, its base type, abstract marker, writable field count and command
count. Buttons:

- **Use as base** — sets `state.baseType`, mirrors the value into
  `protoBaseType`, clears the loaded fields and calls the existing `loadFields()`,
  so the type is read through `PrototypeApi` exactly as if it had been typed.
  The button is not offered for `tool` rows, which are not authorable content.
- **Details** — shows the type's commands and its first 60 writable fields.

Search results render straight into `#protoScriptResults` instead of calling
`render()`, so the input keeps focus while typing. The panel searches every kind
(no `kind` filter is sent) because a creator looking for "the script that adds
`[LordSoth`" should not have to guess the definition kind first.

## Decisions

- **Reflection over the loaded assembly, not Roslyn over the source.** The
  assembly is always present — a deployed shard may ship `Scripts.dll` without
  `Scripts/` — and it cannot disagree with what runs. Roslyn would add a 6–20 MB
  dependency, parse about 6,400 files, and buy only *intent*, which is the part that
  cannot be trusted without execution.
- **A separate `/api/scripts/` prefix.** `PrototypeApi` claims all of
  `/api/proto/`, so a new route there would have meant editing a 3,040-line file
  and the Seer gate would have been inherited by accident. A separate prefix
  keeps the feature self-contained and removable.
- **The host owns the level.** `KestrelHost.RequiredAccess` returns
  `WebSessions.LabMinimumAccess` for `/api/scripts/`, beside the Lab page and the
  other Creation prefixes. Until 2026-12-11 the host let the prefix through at
  `Player` and only `HandleAsync` checked Seer, which made this the one Creation
  endpoint whose rank could be lost by deleting a block from the endpoint.
  `HandleAsync` keeps its check as a second line.
- **Writable properties only.** The panel exists to build overrides; a read-only
  property cannot be set from a definition and would only be noise.
- **No defaults, no capability inference, no behaviour.** A default needs an
  instance, and constructing arbitrary types from `Scripts.dll` is not safe
  (constructors touch the world, timers and statics). Inferring capabilities
  from a type means instantiating it or reading method bodies; both are the
  tracer's job, not the index's.
- **`tool` is a kind, not an omission.** Types that only add commands are useful
  to find and useless as base types, so they are indexed and marked rather than
  dropped.
- **Attributes read by type name.** `[Usage]` / `[Description]` are matched on
  `GetType().Name` so a rename in `Server.Commands` cannot break compilation.

## Verification status

- **Reviewed 2026-12-20.** The paths, routes, limits and names above match
  the current code. The solution has been rebuilt many times since 2026-12-11
  and the current binaries include `ScriptIndex`, but this review made no
  request to `/api/scripts/*`; the live 403/200 checks and the browser panel
  remain unobserved.
- **Host gate moved, 2026-12-11.** `KestrelHost.RequiredAccess` now returns
  `WebSessions.LabMinimumAccess` for `/api/scripts/`, so the prefix is gated in
  the same function as the Lab page and the other Creation prefixes. Built:
  `dotnet build NexusUO.sln -c Debug -v q -p:OutputPath=<temp>` → 0 warnings,
  0 errors. **Not run**: no request has reached `/api/scripts/*` since, so a
  GameMaster's 403 and a Seer's 200 are unverified.

- **Built**: `dotnet build NexusUO.sln -v q -o
  %LOCALAPPDATA%/Temp/nexusuo-build-scriptindex` → **0 errors, 1 warning**
  (`NETSDK1194`, the solution-wide `--output` notice). The build compiled the
  two new script files against the existing `Scripts.csproj`, so `ScriptIndex`
  and `ScriptIndexApi` type-check and the `IKestrelApi` implementation resolves.
- **Checked by script**: every inline `<script>` block in
  `prototyping-lab.html` parses (`new Function` in Bun), and the six page edits
  plus the `AGENTS.md` entry applied exactly once each.
- **Not run**: the shard was not restarted, so no request has reached
  `/api/scripts/*`, the index has never been built against a live
  `ScriptCompiler.Assemblies`, and the panel has not been opened in a browser.
  The Seer 403 path, the `Use as base` hand-off into `loadFields()` and the
  debounce are unverified.
- **Duplicate warning, 2026-12-10.** `ScriptIndex.Duplicates`, the `duplicates`
  field on `list` and the count on `stats`, plus the panel line. Built to a temp
  output path (a shard was running): 0 warnings, 0 errors;
  `dotnet test --filter ScriptIndexDuplicatesTests` - 5 tests pass. **Not
  verified in a browser:** no request has reached `/api/scripts/list` since the
  change, so the warning line has not been seen, and the shard that was running
  at that time was built before it.

## Known gaps and next step

- **The property list is still not a safety list.** Reflection offers any
  setter; the panel still lists every writable property. `PrototypeApi` now
  keeps the curated safe-override list for definition `overrides` and refuses
  anything outside it at save, so the panel can show a property that the save
  will reject.
- **No kind guard in the panel.** Adopting an item type into a creature
  definition is refused by `PrototypeApi` with an error message rather than
  filtered out of the list. Filtering would mean the panel knows the definition
  kind at search time; it currently shows everything on purpose.
- **No behaviour.** `Details` shows metadata only. Turning a found script into a
  capability profile means driving it under a harness and recording the result
  (loot, effects, timers) — the tracer described in the design discussion, not
  built.
- ~~**Duplicate type names** are listed twice and the first wins in `Find`.~~
  **Closed 2026-12-10:** `ScriptIndex.Duplicates()` returns every row whose name
  is declared more than once (ordinal-ignore-case, the same rule as `_byName`),
  `list` and `stats` carry it, and the Lab shows one line above the results:
  "N compiled name(s) are declared more than once: LordSoth (Scripts), …".
  `Details` and `Use as base` still take the first row; the warning says so.
- **Removal**: delete `Scripts/Crucible/Frameworks/ScriptIndex/`, the
  "Script index" block and its helpers in `prototyping-lab.html`, the
  `Documentation/Engineering/script-index.md` entry in `AGENTS.md`, and this file. Nothing
  else references the feature.

## Change note (2026-12-08)

Added `ScriptIndex` and `ScriptIndexApi` (new files under
`Scripts/Crucible/Frameworks/ScriptIndex/`), the Lab panel plus seven helpers
(`scriptApi`, `scriptResultsHtml`, `paintScriptIndex`, `searchScripts`,
`scheduleScriptSearch`, `showScriptDetail`, `adoptScript`) and their CSS inside
`prototyping-lab.html`, and the `AGENTS.md` systems entry. The page keeps CRLF;
both of its inline script blocks parse; the six page edits applied once each.
Runtime behaviour is **not** verified: the shard has not been rebuilt into the
repository root or restarted, so `/api/scripts/*` has never answered.
