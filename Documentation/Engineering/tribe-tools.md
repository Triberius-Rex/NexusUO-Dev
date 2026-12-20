# Tribe Tools (WebUX authoring)

The opposition groupings in `Data/Tribes.json` could only be edited by hand:
the registry reads the file and hot-reloads it, there were two commands in game,
and adding a faction that the file did not name yet meant knowing the format,
knowing that hostility is mutual, and restarting nothing but hoping the loader
agreed with you. This is the missing half: a Crucible framework and a WebUX page
that author the same file, validate it the way the loader will, and reload the
registry on save.

## Files

| Path | Role |
| --- | --- |
| `Scripts/Crucible/Frameworks/Tribes/TribesFramework.cs` | Registers the framework with Crucible (`Id = "tribes"`) |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsModule.cs` | Loads the registry at startup so its summary line appears with the other frameworks |
| `Scripts/Crucible/Frameworks/Tribes/TribeEditor.cs` | Document model, parse, normalise, validate, canonical JSON, the only writer of the file |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsApi.cs` | `/api/tribes/` routes (`IKestrelApi`) |
| `Server/Crucible/Core/ContentAudit.cs` | Revision token, previous-version snapshot and the audit line for the tribe file |
| `Server/Crucible/Pages/tribe-tools.html` | The page: group list, editor, compiled-tribe suggestions, preview |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/tribe-tools` route and the access rule for page and API |
| `Scripts/Crucible/Frameworks/Tribes/TribeRegistry.cs` | Unchanged: still the runtime's only reader |
| `Scripts/Crucible/Frameworks/Tribes/TribeCommands.cs` | Unchanged: `[TribeList`, `[TribeSet` |

The sidebar gained a **Tribe Tools** entry under Creation on every page that
carries that group; `HideInaccessibleLinks` removes it for accounts below the
page's rank, the same way it hides the other builders.

## Routes

All under `/api/tribes/`, JSON, `no-store`, camel-cased.

| Route | Method | Body | What it does |
| --- | --- | --- | --- |
| `state` | GET | – | The file, its groups (with enemies, notes and the definitions that name them), the compiled `TribeType` vocabulary, which compiled tribes have no group, and the warnings a save would report |
| `save` | POST | `{ "version": 1, "groups": [ … ] }` | Normalise, validate, write, reload. Errors come back as `issues` and nothing is written |
| `reload` | POST | – | Re-read the file (the hot-reload throttle is five seconds; the button does not wait for it) |

Writes are POST only and capped at 128 KB. Page and API both sit at
`WebSessions.LabMinimumAccess`, alongside the Lab, quest builder and event
builder, because the file is shard-wide authored content.

## Save protection

`/api/tribes/state` returns a `revision` field in its JSON body (a hash of
`Data/Tribes.json`), and `/api/tribes/save` expects it back in the
`X-Content-Revision` header. A missing or stale token is refused with `409` and
the current revision in the body, so a second tab cannot silently replace the
first. A successful save returns the new revision in the response header and in
`state.revision`. The previous file is copied to
`Saves/Crucible/history/tribe/tribes/` before the write. See `content-audit.md`.

## What a save does

1. **Parse** the posted document. `groups` must be an array of objects; unknown
   keys are ignored so an older page keeps working.
2. **Normalise.** Trim names, notes and enemies; drop empty enemies and
   self-hate; fold groups that differ only by case; materialise every named
   enemy as an explicit group; write hostility both ways; sort groups and
   enemies.
3. **Validate.** Errors block the write: no name, an unusable name (start with
   a letter, then letters, digits, space, apostrophe, hyphen, underscore, up to
   32 characters), a duplicate group, more than 64 groups, more than 32 enemies
   on one group, notes over 400 characters, a group fighting itself, a reserved
   name (`clear` is a `[TribeSet` keyword, `none` means no tribe). Warnings do
   not block: a group that fights nobody, a group no definition names yet, an
   enemy that is not a group (it is created by normalisation).
4. **Write** canonical JSON: `version`, then `groups` sorted by name, each with
   `name`, optional `notes` and a one-line `enemies` array, CRLF, UTF-8 without
   a BOM — the same shape the file already had.
5. **Reload** `TribeRegistry`, so the file the tool just wrote is the file the
   shard uses. The registry stays the runtime's single view.

## The page

- **Groups** — filterable list, each row showing who it fights and how many
  enemies it has. Selecting one opens the editor.
- **Compiled tribes with no group** — `TribeType` values the shard already knows
  that the file does not name, as one-click buttons. This is the answer to "add
  a tribe type that is not in the JSON yet": a compiled tribe gets its group
  entry back.
- **Editor** — name, notes, enemies as chips (add via the input, remove with
  the chip's ×), and a **Used by** panel listing the encyclopedia definitions
  whose `overrides.TribeOverride` or `creature.tribe` node names the group.
  Renaming rewrites every group that fights it; deleting strips those
  references too.
- **File preview** — exactly what Save will write, minus the reverse entries the
  server fills in.
- **Reload from disk** discards the browser copy after a confirmation; Save
  replaces the whole document on the server, so there is no partial apply.
- **History** — lists the kept versions of `Data/Tribes.json` and restores one
  through `/api/history/versions` and `/api/history/version`. A restore posts the
  kept bytes through the same save route, so it is audited and a stale tab is
  refused.

The page is a normal HTML file served on every request (no build step, no
client framework) and talks to `/api/tribes/` for the file and to
`/api/history/versions` and `/api/history/version` for the History panel.

## Decisions

- **A framework, not a loose static class.** The registry already existed with
  no seat in the Crucible module pass, so its tooling had no startup hook and no
  owner. `TribesFramework` + `TribeToolsModule` give it both and put its
  "[Tribes] N groups, M hostile pairs" line with the other frameworks' lines.
- **The module does not register the commands.** `ScriptCompiler.Invoke("
  Initialize")` already calls `TribeCommands.Initialize`, and
  `CommandSystem.Register` refuses a duplicate, so calling it from the module
  would throw at boot.
- **Whole-document save, not add/rename/delete endpoints.** One POST cannot
  interleave half a file with another tab or with a hand edit, and the
  validator sees the complete result (symmetry is a property of the whole
  document, not of one group).
- **Normalise on the server, before validating and writing.** Rejected: write
  what was typed and let the loader fix it on read. Then the file says one thing
  and the shard behaves another, and the author has no way to see the
  difference. The page's preview is therefore "what you typed, plus what the
  server will add".
- **One reader, one writer.** `TribeRegistry` still parses for the runtime; the
  editor never parses for itself at runtime, it reads `Registry.Groups`. Two
  parsers would drift.
- **Materialise implicit groups.** The loader invents a group for an enemy name
  that has no entry, so such a group exists at runtime but could not be selected
  or edited in the tool. Saving makes it explicit, which is also what an author
  expects to see.
- **Canonical ordering.** Groups and enemies are sorted. Rejected: preserve
  author order — every save would produce a whole-file diff the moment someone
  moved a row.
- **Reserved names.** `clear` and `none` are refused as group names; both mean
  something else to the runtime, and a group nobody can target or that shadows
  "no tribe" is a support ticket.
- **Lab rank.** Proposals to open it to any signed-in account were rejected:
  one save changes hostility for every creature in the world.

## Verification

- `dotnet build NexusUO.sln` → **0 errors**, 36 pre-existing warnings, none from
  the new files. Built to
  `%LOCALAPPDATA%\Temp\nexusuo-tribetools-build1` because the shard holds the
  real output directory.
- `Data/Tribes.json` was **not** modified: no save was performed.
- **Not verified in a running shard or browser.** Nothing below has been
  observed:
  - `/tribe-tools` loading, the list rendering, or any button working;
  - `/api/tribes/state` answering (including the undefined-route response);
  - a save round-trip: page → normalise → validate → file → registry → page;
  - the 403 and link-hiding behaviour for an account below Seer;
  - `[TribeList` reporting a group created in the browser;
  - a creature honouring a group authored here through `TribeOverride` or
    `[TribeSet`.

Runtime checklist for the next start:

1. Sign in as Seer or above, open **Creation → Tribe Tools**: the eleven shipped
   groups, 6 hostile pairs, no warnings.
2. **New group** → name it `TestTribes` → add enemy `Orc` → Save. Expect the
   file to gain `TestTribes` with `["Orc"]` and `Orc` to gain `TestTribes`.
3. `[TribeList` in game lists it; `[TribeSet TestTribes` on an orc makes it
   fight the savage camp and lose the orc camp.
4. Delete the group, Save, and check both sides of the pairing are gone.
5. Add a compiled tribe that has no group (if any is missing): the button appears
   in the left panel and Save writes it.
6. Sign in as a GM: the entry is gone from the sidebar and `/tribe-tools` answers
   `302` to `/`.
7. Save a document with a self-enemy and with a duplicate name: the write is
   refused, `Data/Tribes.json` is untouched.
8. Reload the shard: no errors from `TribeRegistry`, and the file survives a
   `[TribeList`.

## Gaps

- **Membership is still not listed.** "Used by" counts encyclopedia definitions;
  it cannot say which creature *classes* report a group, because `Tribe` is an
  instance property — knowing it needs an instance per class. `TribeType` values
  are shown, nothing more.
- **Renaming does not touch other stores.** The page rewrites the browser copy's
  enemies, but a definition's `TribeOverride`, a spawn node's override or a
  graph node that names the old group keeps naming it; after a save that becomes
  an empty group again. There is no "rename everywhere" pass.
- **Warnings re-run on every `state`.** `DefinitionUsage` reads every file in
  the `creatures/`, `items/` and `quests/` folders under `Encyclopedia/` per
  request (41 documents on 2026-12-19; `events/` and `decorations/` are not
  read). Fine at that size, not a pattern to copy at a thousand.
- **Nothing improves `TribeType`.** The compiled enum still has eight named tribes (plus `None`), so
  a brand-new group is reachable only through an override or `[TribeSet`; the
  page explains this, it cannot lift it.
- **Not reachable from the Lab.** The original note suggested a `/api/proto/tribes`
  route inside Prototyping Lab; this page is separate and the Lab has no tribe
  tab.

## Next step

Half closed 2026-12-10: `[PrototypeInfo` now reports the resolved tribe for a
definition and for a compiled class (see `tribes.md`), so a group authored here
can be checked in game without spawning. Remaining: a "tribe" field in the
definitions' overrides picker that offers the group list this page owns and
writes `TribeOverride`. That closes the loop: a group authored here, attached
there, visible in game.
