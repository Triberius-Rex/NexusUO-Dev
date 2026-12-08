# Configuration files (`Config/`)

## Purpose

Everything the shard reads from `Config/**/*.cfg` goes through `Server/Config.cs`.
Two properties of that reader have bitten us, both silently:

- a key is stored under a **scope prefix** derived from its file name, so the name
  used in code is not the name written in the file;
- an entry prefixed with **`@`** is parsed and then deliberately discarded.

Neither is a bug. Both are documented in `Config/README.md` for operators, in
different words, and neither was obvious enough from reading a `.cfg` file.

## File map

| Path | What lives there |
| --- | --- |
| `Server/Config.cs` | `Load`, `LoadFile`, `InternalGet`, `Get<T>` overloads, `Set`, `Save`, `SaveFile`, `Entry`, `_Entries`, `_Path` |
| `Config/README.md` | Operator-facing format: `#` description, `Key=Value`, the `@` prefix, and the scope rule |
| `Config/*.cfg` | One file per area — `Server.cfg`, `Accounts.cfg`, `AutoSave.cfg`, … |

## How a key resolves

1. `Load()` enumerates `Config/**/*.cfg` (`SearchOption.AllDirectories`) and calls
   `LoadFile` once per file. It runs lazily, on the first `Get`, and only once
   (`_Initialized`).
2. `LoadFile` builds the scope: the directory path below `Config/` with `\`
   replaced by `.`, then the file name without extension. Files at the root of
   `Config/` therefore get just the file name.
3. Each entry is stored as `_Entries[$"{e.Scope}.{e.Key}"]` in a
   case-insensitive dictionary.
4. `InternalGet(key)` does an exact lookup. A miss prints
   `Config: Warning, using default value for <key>` and returns null, so the
   caller's own default applies.

| File | Key used in code |
| --- | --- |
| `Config/Server.cfg` | `Config.Get("Server.Port", 2595)` |
| `Config/AutoSave.cfg` | `Config.Get("AutoSave.Enabled", true)` |
| `Config/Accounts.cfg` | `Config.Get("Accounts.RestrictDeletion", true)` |

A subdirectory extends the scope: `Config/Server/Network.cfg` yields
`Server.Network.<Key>`.

## The `@` prefix

`LoadFile` strips a leading `@` and sets `Entry.UseDefault`. `InternalGet` then
returns null for that entry **without printing a warning**, so the code default
applies and the value on disk is ignored. `SaveFile` writes the `@` back out for
any entry still flagged.

The intent is "this option is at its default, the value is kept for reference".
The trap is an operator editing the value and leaving the `@` alone: the file
looks configured, the shard ignores it, and no warning appears. This is the
opposite failure to a bare key, which is ignored *loudly*.

`Entry.ToString()` renders the `@` back. With `Core.Debug` set, `Load()` prints
every entry, so `@`-prefixed ones can be spotted in the startup dump.

## Incidents, 2026-12-08

**`SectorActiveRange` never applied.** `Server/Map.cs` asked for
`Config.Get("SectorActiveRange", 2)` — no scope. The key in `Config/Server.cfg`
is stored as `Server.SectorActiveRange`, so the lookup missed, the shard logged
`using default value` at every boot and ran on 2 regardless of the file. It was
the only bare key in the tree. Fixed to `Server.SectorActiveRange`; a sweep for
other unscoped `Config.Get` calls now returns none.

**The port was a placebo.** `Config/Server.cfg` carried `@Port=2595`. It was
parsed, discarded, and logged nothing, so the listener bound the code default
(2593) while the file appeared to say 2595. The default was edited in code to
2595 to compensate, which is why `SocketOptions.cs` shipped with
`Config.Get("Server.Port", 2595)` next to a comment claiming 2593. The `@` was
removed, so the file now drives the port and the code value is a fallback only.

**`@RestrictDeletion=True` is still inert.** `Config/Accounts.cfg` has the same
defect. Its default is `!TestCenter.Enabled`, which is true on a normal shard, so
nothing changes today. Left as-is deliberately — it is a security setting and the
decision to make the value explicit belongs to the shard owner.

## Decisions

- **Fix the caller and the file, not the reader.** The `@` semantics are
  documented and intentional; changing `InternalGet` to warn on `@` entries would
  defeat their purpose.
- **A shard-specific default hides the next mistake.** The `2595` fallback in
  `SocketOptions.cs` was added when the file was inert, to force the port the
  shard wanted. The file is now authoritative and says 2593, so the fallback is
  the odd value out: a deleted key would start the shard on 2595. Restoring the
  stock 2593 is the remaining tidy-up; not done yet because it needs another
  build cycle.
- **Document the contract in both directions.** `Config/README.md` is the
  operator's view; this file is the engineer's, and names the members.

## Verification status

- **Build:** `dotnet build Scripts/Scripts.csproj -o %LOCALAPPDATA%\Temp\nexusuo-build-socket`
  → 0 warnings, 0 errors; `Server/Server.csproj` → 0 errors, 4 pre-existing
  warnings.
- **Runtime, both fixes, 2026-12-08.** After a restart the shard logs no
  `Config: Warning, using default value for SectorActiveRange`, so
  `Server.SectorActiveRange` now resolves where the bare key never did.
- **The port check came out stronger than planned.** The intended test was a
  temporary `Port=2596`; instead `Config/Server.cfg` was set to `Port=2593`
  while the fallback in `SocketOptions.cs` is still `2595`, and `netstat -ano`
  showed `NexusUO.exe` (PID 33844) listening on `0.0.0.0:2593`. A listener on
  2593 can only come from the file, so the file is authoritative and removing
  the `@` is what made it so. (Listener and file value checked here; the absent
  warning is the operator's observation from the console.)
- **Not verified:** the `@RestrictDeletion` entry in `Config/Accounts.cfg`
  (untouched), and any option whose value differs from its code default other
  than the port — those still need a change-and-restart to prove.

## Gaps

- There is no diagnostic for "key present in the file but not applied". The only
  signal is the startup warning, which `@` suppresses.
- Nothing validates that a `.cfg` key has a reader. A typo in a key name is
  indistinguishable from an unused option.
- `@RestrictDeletion=True` in `Config/Accounts.cfg` remains unresolved.

## Next step

Decide on the `2595` fallback in `SocketOptions.cs` (restore 2593, or leave it)
and on `@RestrictDeletion=True` in `Config/Accounts.cfg`. Both are one-line
changes; the first needs a build, the second does not.
