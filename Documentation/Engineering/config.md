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
| `Documentation/user/config.md` | Operator reference: every file, every key, its built-in default and whether a reader exists |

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
| `Config/Server.cfg` | `Config.Get("Server.Port", 2593)` |
| `Config/AutoSave.cfg` | `Config.Get("AutoSave.Enabled", true)` |
| `Config/Accounts.cfg` | `Config.Get("Accounts.RestrictDeletion", true)` |
| `Config/Idoc.cfg` | `Config.Get("Idoc.Enabled", true)`, `Config.Get("Idoc.Raffle.StartingTicketPrice", 5000)` |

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

## File inventory

Thirty-four files. The counts are entries in the file, including `@` entries and keys
that no code reads; the last column names the ones that do nothing.

| File | Area | Keys | Dead or inert |
| --- | --- | --- | --- |
| `Server.cfg` | identity, address, port, awake range | 5 | `Address` (inert, `@`) |
| `Client.cfg` | allowed clients | 5 | — |
| `DataPath.cfg` | client data folder | 0 | — (both example lines are commented out) |
| `Links.cfg` | sidebar links | 2 | — |
| `Kestrel.cfg` | web panel TLS and account registration | 6 | — |
| `Discord.cfg` | Discord status address | 1 | — |
| `Agent.cfg` | agent bridge | 1 | — |
| `MyRunUO.cfg` | character profiles on the web panel | 1 | — |
| `Accounts.cfg` | accounts and sign-in | 10 | `RestrictDeletion` (inert, `@`) |
| `Staff.cfg` | `[GMbody` and level hues | 11 | — |
| `PlayerCaps.cfg` | stat and skill caps | 11 | — |
| `TestCenter.cfg` | test-centre mode | 1 | — |
| `General.cfg` | help text, decay, reds | 5 | — |
| `AutoSave.cfg` | world save | 9 | — |
| `AutoRestart.cfg` | scheduled restart | 4 | — |
| `Housing.cfg` | house limit | 1 | — |
| `Idoc.cfg` | condemned houses, loot barrels and plot raffle | 23 | — |
| `Loot.cfg` | loot budgets | 8 | — |
| `Vendors.cfg` | restock and economy | 7 | — |
| `DailyRares.cfg` | daily rares | 1 | — |
| `TreasureMaps.cfg` | map drops | 2 | — |
| `Honesty.cfg` | Honesty virtue | 4 | — |
| `Champions.cfg` | champion spawns | 19 | — |
| `CityLoyalty.cfg` | city loyalty | 10 | — |
| `CityTrading.cfg` | trade orders | 4 | — |
| `Factions.cfg` | faction war | 2 | — |
| `VvV.cfg` | Vice vs Virtue | 3 | — |
| `Siege.cfg` | siege ruleset | 2 | — |
| `Shadowguard.cfg` | Shadowguard rooms | 2 | — |
| `Store.cfg` | Ultima Store | 9 | — |
| `VetRewards.cfg` | veteran rewards | 5 | — |
| `Tracking.cfg` | Tracking skill | 9 | — |
| `Chat.cfg` | chat system | 3 | — |
| `Email.cfg` | SMTP | 8 | — (read, but the connection is never built; see below) |

## The system switches

Eighteen keys end in `Enabled` across seventeen files. Sixteen files hold one;
`AutoSave.cfg` holds two (`Enabled` and `BackupsEnabled`). An earlier
note on `upstream-review.md` said seventeen; the count below comes from
`Config/*.cfg` on 2026-12-17. Other booleans exist (`Accounts.AutoCreateAccounts`,
`Kestrel.WebAccountCreation`, `Staff.UseColoring`, `Kestrel.RedirectHttpToHttps`), but they are settings, not
whole-system switches, so they are not in this list. The per-key detail is in
`Documentation/user/config.md`.

Every one of the eighteen is read once, at start, into a static field or
property, so a change takes effect at the next start. `Config.Get` reads the
in-memory table loaded at boot, never the file again.

| Switch | File (shipped) | On means | Off means |
| --- | --- | --- | --- |
| `Agent.Enabled` | `Agent.cfg` (True) | The `/api/agent/*` addresses answer a tool on the same machine, with the token from `Config/Agent.token`: eight read routes and the allowlisted `run` route | The addresses answer nothing; a missing token does the same |
| `Accounts.PasswordCommandEnabled` | `Accounts.cfg` (False) | `[password` is registered at Player rank, so a player can change their own password | The command is never registered; staff can still set a password |
| `AutoSave.Enabled` | `AutoSave.cfg` (True) | The save timer writes the world every `Frequency` (15 minutes) after a warning | The timer writes nothing. A save asked for by `shutdown`, `restart` or `shutdown.request` still runs; `[SetSaves` changes the value in the running shard |
| `AutoSave.BackupsEnabled` | `AutoSave.cfg` (True) | A due save copies `Saves/`, `Encyclopedia/` and `Data/` into the three-slot rotation | The world is saved and no snapshot is taken, so the disk holds only the live world |
| `AutoRestart.Enabled` | `AutoRestart.cfg` (False) | The shard saves and starts itself again at `Hour`:`Minute`, every `Frequency` hours | No timed restart; the shard runs until somebody stops it |
| `Champions.Enabled` | `Champions.cfg` (true) | Champion spawns work and rotate between Felucca and T2A | All champion spawns are removed at start |
| `Chat.Enabled` | `Chat.cfg` (True) | The chat system answers; `Help` and the other channels work | Chat packets are refused, and a chat attempt says the system is disabled |
| `CityLoyalty.Enabled` | `CityLoyalty.cfg` (True) | Elections, citizenship, banners and trade deals work | Nothing starts the system. A loyalty system that already ran is not undone by this key; the stones have to be removed by hand |
| `DailyRares.Enabled` | `DailyRares.cfg` (True) | At start, each daily rare is placed unless one already exists at that spot | No daily rares are placed |
| `Discord.Enabled` | `Discord.cfg` (True) | `/api/discord/status` answers a bot with the token from `Config/Discord.token` | The address answers nothing; a missing token does the same |
| `Factions.Enabled` | `Factions.cfg` (True) | The faction war runs: join stones, sigils, elections | Neither the faction war nor VvV runs. While `VvV.Enabled=True` this key is ignored and the console says so, because only one of the two may run |
| `Honesty.Enabled` | `Honesty.cfg` (True) | The Honesty virtue works; up to `MaxGeneration` (1000) items are placed | No Honesty items are placed and the virtue does nothing |
| `Idoc.Enabled` | `Idoc.cfg` (True) | A condemned house collapses into barrels behind a fence, and its plot enters the raffle | The old behaviour: the house is deleted and its contents are left on the ground. No barrels, no raffle |
| `MyRunUO.Enabled` | `MyRunUO.cfg` (True) | The profile pages and the character directory answer a signed-in web account | The page still opens, its API routes answer `404` with `Character profiles are off on this shard.`, and the two commands are not registered |
| `Store.Enabled` | `Store.cfg` (True) | The Ultima Store opens and spends its currency | The store does not open |
| `TestCenter.Enabled` | `TestCenter.cfg` (False) | The shard runs in test-centre mode; the `@` default of `Accounts.RestrictDeletion` follows it | Normal play |
| `VetRewards.Enabled` | `VetRewards.cfg` (True) | Veteran rewards are granted by account age, one level per `RewardInterval` (30 days) | No veteran rewards |
| `VvV.Enabled` | `VvV.cfg` (false) | Vice vs Virtue runs on Felucca, with Silver and the sigil rules | VvV is off. This is also what lets `Factions.Enabled` take effect |

What the list shows, and why candidate 6 of `upstream-review.md` differs: every
one of these eighteen removes a whole subsystem, and each needs a restart. None
of them can stop a single item, spell or skill. That per-type switch is the
feature-flag candidate, deferred on 2026-12-14.

## Keys that do nothing

Found by searching every key against its `Config.Get` call site on 2026-12-09. The first
three were then removed from their files; see the cleanup entry under Verification.

- **`AutoSave.cfg` `Archives*` (5 keys) - deleted.** `ArchivesEnabled`, `ArchivesAsync`,
  `ArchivesExpire`, `ArchivesMerging` and `ArchivesPath` had no reader, and the word
  `Archive` appeared nowhere outside their own file and the docs. The block was left over
  from an older save format. The comments went with the keys, so an operator is no longer
  asked to tune five settings that cannot act.
- **`PlayerCaps.StatCap` - deleted.** The file itself marked it deprecated, and no
  `Config.Get` named it.
- **`VetRewards.AgeCheckOnUse` - deleted.** The file said "broken right now", and no
  `Config.Get` named it.
- **`Accounts.RestrictDeletion`.** Deliberate: `@`-prefixed, so the built-in default
  (`!TestCenter.Enabled`) runs. Unchanged here; removing the `@` is an owner decision.
- **All eight `Email.*` keys are read.** `Email.Configure()` builds the `SmtpClient` and
  `CrashGuard.Initialize` calls it at start. `Email.Send` prints one warning and returns
  false when `Email.EmailServer` is empty, so crash reports and page-help mail
  (`PageQueue.SendEmail`) then do nothing. With a server and sender set, both paths can
  send. **Not observed:** a real crash or page-help mail.

## Mismatches found while documenting

Each of these is a real difference between the file and the code fallback. The file
wins, so none of them is a live fault; each is a trap for the next editor.

| Key | File | Code fallback |
| --- | --- | --- |
| `AutoSave.Frequency` | 15 minutes in the file and its comment | 5 minutes |
| `AutoSave.WarningTime` | 15 seconds | 0 |
| `Champions.Rank4RedSkulls` | 13 | 10 |
| `General.RestrictRedsToFel` | `True` | `False` |
| `Client.AllowGod` | `True` | `False` |
| `CityTrading.CrateDuration` | comment says minutes | used as hours |
| `Vendors.BribeDecayMaxTime` | `30 ` with a trailing space | parsed as 30, harmless |

`Tracking.cfg` pads its keys with spaces (`Tracking. RegionTracking=False`); the reader
trims the key, so those keys are live and were checked, not assumed dead.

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
removed, so   the file now drives the port and the code value is a fallback only.
- **The fallback came back to 2593 on 2026-12-09.** The `2595` value had been put there
  only to work around the inert `@Port`. With the file authoritative it was a trap: delete
  the key and the shard would move to a port no client expects. `SocketOptions.Port` is
  `Config.Get("Server.Port", 2593)` again, so the file and the fallback agree.

**`@RestrictDeletion=True` is still inert.** `Config/Accounts.cfg` has the same
defect. Its default is `!TestCenter.Enabled`, which is true on a normal shard, so
nothing changes today. Left as-is deliberately — it is a security setting and the
decision to make the value explicit belongs to the shard owner.

## Decisions

- **Fix the caller and the file, not the reader.** The `@` semantics are
  documented and intentional; changing `InternalGet` to warn on `@` entries would
  defeat their purpose.
- **A shard-specific default hides the next mistake.** The `2595` fallback in
  `SocketOptions.cs` was added when the file was inert, to force the port the shard
  wanted. Once the file was authoritative it became the odd value out: a deleted key
  would have started the shard on 2595. The stock 2593 is restored, so the two agree.
- **Delete a dead key, not just document it.** A `.cfg` key with no reader is a trap in
  its own right: it is advice to set something that cannot act. The five `Archives*`
  keys, `PlayerCaps.StatCap` and `VetRewards.AgeCheckOnUse` were removed rather than
  listed as "ignored", and the user reference no longer carries rows for them.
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
  while the fallback in `SocketOptions.cs` was still `2595` on that day, and `netstat -ano`
  showed `NexusUO.exe` (PID 33844) listening on `0.0.0.0:2593`. A listener on
  2593 can only come from the file, so the file is authoritative and removing
  the `@` is what made it so. (Listener and file value checked here; the absent
  warning is the operator's observation from the console.)
- **Not verified:** the `@RestrictDeletion` entry in `Config/Accounts.cfg`
  (untouched), and any option whose value differs from its code default other
  than the port — those still need a change-and-restart to prove.

## Reference pass, 2026-12-09

`Documentation/user/config.md` was rewritten with a full reference: 30 files and 167
keys at the time of that pass, each with its built-in default, what it does, and whether
a reader exists. A count of 167 was the live entries in the files; the commented
`CustomPath` example in `DataPath.cfg` is documented too, so the tables had one row more
than the counter. The cleanup below removed seven of those keys, which leaves 160.

- **How it was checked:** every key was searched against its scoped `Config.Get`,
  `Config.GetEnum` or `Config.GetDelegate` call site. The defaults in the tables are the
  fallbacks from those calls, not the values in the file. Seven mismatches are listed
  above. Docs only on that pass - no code or `.cfg` file changed, so no build and no
  restart.
- **What the tables say:** live keys, `@`-inert keys, and keys with no reader are marked
  separately, so an operator is not asked to tune something that cannot act.
- **Not verified at runtime:** no setting was changed and no shard was started for this
  pass, so the reference states what the readers do and what the defaults are. It does
  not claim that a changed value was seen to work. Where a value would cost a restart to
  prove (loot budgets, champion pacing, vendor economy), the page describes the reader
  and leaves the trial to the operator.
- **Recounted, 2026-12-17:** 34 `.cfg` files and 190 live keys
  (`grep -h '^[^#@[:space:]]' Config/*.cfg | grep -c '='`, which leaves out comments and `@`
  entries). `Kestrel.WebAccountCreation` is the addition since 2026-12-13; `Config/Idoc.cfg` and
  the backup-retention keys in `Config/AutoSave.cfg` were the additions at the 2026-12-13 pass.
  All are listed in `Documentation/user/config.md`.
- **Recounted, 2026-12-18:** 34 `.cfg` files and 192 live keys.
  `Config/Accounts.cfg` gained `Accounts.RegistrationLimit` and
  `Accounts.RegistrationCooldown` (10 keys in that file); both are listed in
  `Documentation/user/config.md`.
- **Cleanup, 2026-12-09:** the five `Archives*` keys, `PlayerCaps.StatCap` and
  `VetRewards.AgeCheckOnUse` are deleted from their files, and `SocketOptions.Port` is
  back to a `2593` fallback. The three files now hold 3, 11 and 5 keys; the tree is 160
  keys over 30 files; `Config/Discord.cfg` added one more (161 keys over 31 files) and
  `Config/MyRunUO.cfg` added one more again (162 keys over 32 files). The Discord
  token lives in `Config/Discord.token`, which is not a `.cfg` file and
  is in `.gitignore`. Build: `dotnet build NexusUO.sln -v q -o
  %LOCALAPPDATA%/Temp/nexusuo-build-cfgcleanup` -> **0 errors, 1 warning** (the
  solution-output `NETSDK1194`), 28 s. The root binaries were left alone because the
  shard was running; the build proves the code compiles, not that the new binary ran.
  **Not run**: no shard was restarted with it, so the `2593` fallback was not seen at
  start up. The three removed keys were read by nothing, so their absence cannot change
  behaviour.
- **Rechecked, 2026-12-19:** `Scripts/Misc/SocketOptions.cs` has
  `Config.Get("Server.Port", 2593)`, and the root `Scripts.dll` and `NexusUO.exe`
  were rebuilt on 2026-12-19 15:31 and the shard started on them at 15:31:50, so
  the running binary carries the `2593` fallback. A missing-key start-up test was
  still not run.

## Gaps

- **Closed in code 2026-12-19 (built and unit-tested in the check at the end; the command's live report was not observed):** `[ConfigAudit`
  (Administrator, `ConfigAuditCommands` + `ConfigAudit`) lists every `@` key the
  shard ignores and every active key no `Config.Get` call has read since start.
  `Config.InternalGet` records each key it asks for, and `Config.UnreadFrom` is
  the testable filter (`ConfigAuditTests`). The report is a runtime check: a
  lazily loaded system shows as "not read yet" until its type loads, so it says
  that rather than "unused". A static map of readers would be needed to catch a
  typo before start.
- **`@RestrictDeletion=True` is resolved, no change needed.** The `@` makes
  `Config.Get("Accounts.RestrictDeletion", ...)` fall back to its built-in
  default, `!TestCenter.Enabled`, which is `true` on a normal shard, so the value
  shown and the value in force match. Remove `@` to take the file value instead.
- **`Email.Configure()` now has a caller.** `CrashGuard.Initialize` calls it at
  start, so crash reports can send when `Email.EmailServer` and the addresses
  are set. `Email.Send` returns `false` with one warning when no server is
  configured instead of throwing inside `lock (_Client)`. Page-help mail goes
  through `PageQueue.SendEmail` to `Email.AsyncSend` when `Email.FromAddress` and
  `Email.SpeechLogPageAddresses` are set. **Not observed:** a real crash mail or
  page-help mail.

## The config page in the web panel, built 2026-12-14

A page at `/config`, for an Owner account only, that edits the settings in
`Config/**/*.cfg` in the browser, so an operator starts a shard, sets its options
there and restarts. Thirty-four files and 192 live keys are the scope; seventeen of
those live keys stay file-only.

| Path | What lives there |
| --- | --- |
| `Server/ConfigEditor.cs` | `ConfigEditor.Read`, `Find`, `TryWrite`, `ConfigDocument`, `ConfigValue`, `LockedFiles`, `LockedKeys`, `Backup` |
| `Scripts/Crucible/Frameworks/Configuration/ConfigApi.cs` | `/api/config/files` (GET) and `/api/config/save` (POST); the Owner check, repeated |
| `Server/Crucible/Pages/config.html` | The page: file list, one row per key, the `@` tick, a Save per row |
| `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | `/config` route; `RequiredAccess` returns `OwnerMinimumAccess` for `/config` and `/api/config/` |
| `Server/Crucible/Frameworks/Kestrel/WebSession.cs` | `WebSessions.OwnerMinimumAccess`, the only rule above Seer |
| `Server.Tests/WebAccessRulesTests.cs` | `ConfigPageIsOwnerOnly` |
| `.gitignore` | `/Config/Backups/`, where a save puts its copy |

The namespace is `Server.Crucible.Frameworks.Configuration`, not `...Config`: a
namespace called `Server.Crucible.Frameworks.Config` shadows `Server.Config` for
every file under that tree, and `Config.Get` stops resolving (`CS0234`, measured on
the first build).

What it does:

- List every file under `Config/`, then every `Key=Value` in the file, with the
  `#` comment above the key as its help text.
- Write only the files that changed, and only the bytes of the value. Comments,
  blank lines, key order and the `@` prefix stay exactly as they were found.
- Show the `@` state as its own tick ("use the built-in default"), because an
  `@` line looks configured and is ignored without a warning.
- Omit every key in the table below. Those stay in the files for the operator to
  set by hand, before the first start.
- Say on the page that a change needs a restart.

### Excluded from the page, 2026-12-13

Evaluated key by key against the code that reads it. A key is excluded when a
wrong value can stop the shard from starting, stop the panel from serving, or
lock the owner out of both. Everything else stays editable.

| Key | Reader | What a wrong value does |
| --- | --- | --- |
| `Server.Port` | `Scripts/Misc/SocketOptions.cs`, `static readonly int Port` | An invalid or already bound port makes the listener fail at start; a changed port also leaves the shard outside the router and firewall rules other people set |
| `DataPath.CustomPath` | client data lookup, before the world loads | A wrong path leaves the shard without the client files at load. The whole file is omitted; it is one key |
| `AutoRestart.Enabled`, `Hour`, `Minute`, `Frequency` | `Scripts/Misc/AutoRestart.cs`, `Initialize` | The whole file is omitted. `new DateTime(..., Hour, Minutes, 0)` throws on an hour above 23 or a minute above 59, and `Frequency=0` with `Enabled=True` restarts at once on every boot, so the shard never stays up |
| `Kestrel.HttpsPort`, `CertificatePath`, `CertificatePassword`, `RedirectHttpToHttps` | `Server/Crucible/Frameworks/Kestrel/KestrelHost.cs` | A missing certificate only logs and falls back to HTTP, but a wrong password or a corrupt PFX throws when the host starts, and with `RedirectHttpToHttps=True` the plain port answers every request with a redirect to that dead HTTPS port. The panel is then unreachable |
| `Accounts.ProtectPasswords` | `Scripts/Accounting/AccountHandler.cs`, `Config.GetEnum` | A mode the stored hashes cannot satisfy refuses sign-in to the game and to the panel. `Documentation/user/accounts.md` carries the rollback |
| `AutoSave.Frequency` | `Scripts/Misc/AutoSave.cs`, `Timer.DelayCall(m_Delay - m_Warning, m_Delay, Tick)` | `00:00:00:00` with `WarningTime` at zero turns the save timer into a per-pass job, so the shard saves constantly and stops being playable |
| `Client.AllowRegular`, `AllowUOTD`, `AllowGod`, `AllowEC` | client join check | All four at false refuse every game client while the shard and the panel keep running. `KickDelay` in the same file stays editable; it only delays a refused boot |
| `Kestrel.TrustForwardedProto` | `Server/Crucible/Frameworks/Kestrel/WebSession.cs`, `static readonly bool TrustForwardedProto` | Marks the session cookie Secure from a header any client can send, so a plain HTTP client can claim an encrypted link. With the other five `Kestrel` keys, all six are out and the file is set by hand |

Seventeen of the 192 live keys are excluded and the other 175 stay editable.
`AutoRestart.cfg` (4 keys) and `Kestrel.cfg` (6 keys) are excluded whole,
`DataPath.cfg` has no active key (its one documented example is commented out), and
the other seven are locked keys across four files. The whole-file omission of
`Kestrel.cfg` includes `Kestrel.WebAccountCreation`, added 2026-12-17. Each omission
is deliberate: the page will not offer a field whose typo needs a file edit and a
restart to undo.

**`Config.Save()` is not the write path.** `SaveFile` rebuilds each file from
`_Entries`: it re-wraps `Entry.Desc` at 100 columns, writes a blank line before
every entry, and drops every comment that is not attached to an entry, which
includes the file header in `Config/Idoc.cfg` and its section comments. A page
that calls it would reformat all 34 files on its first save. The page has to
edit text.

Hard parts, in order:

1. **Restart.** `Config.Load()` runs once (`_Initialized`) and each reader keeps
   the value it asked for, so nothing running picks up a new value. The page can
   write the file and nothing more; the operator restarts, or the existing
   `AutoRestart` path does.
2. **The file carries no types.** `True`, `1` and `true` are strings until a
   `Config.Get` asks for one. Phase one can only refuse an empty value; a type
   map built from the user reference's 195 key rows would give real validation and
   belongs in a second pass.
3. **A wrong value can stop the boot.** `Server.Port` and the `Kestrel` keys
   decide whether the shard and the panel come back. The page needs a backup of
   each file before its first write, one atomic replace per file, and a warning
   on the two files that can lock the operator out.
4. **Access: Owner only.** The user asked for this on 2026-12-13. `/commands` and
   `/spawn-manager` sit at `WebSessions.MinimumAccess` (GameMaster) and the lab
   pages at `LabMinimumAccess` (Seer); this page takes a new constant at
   `AccessLevel.Owner`, the top of the eleven-level enum, so Developer and CoOwner
   are refused as well. `RequiredAccess` is the one place the level lives, so the
   page and its API share it. Two consequences to state on the page: an account
   must hold Owner to open it at all, and a bad write can lock that same account
   out of the panel, which is why the backup comes first.

### Verification, 2026-12-14

- **Built:** `dotnet build NexusUO.sln --no-incremental -v q` -> 0 warnings, 0 errors.
  `dotnet test Server.Tests/Server.Tests.csproj --filter "ConfigEditorTests|WebAccessRulesTests"`
  -> 20 passed.
- **The editor, run against a copy of the real `Config/` folder** in the test output, so the
  repository's files are untouched. Six tests cover: 30+ files read with `Loot.MaxProps` editable
  and `Server.Port` locked with a reason; `Kestrel.cfg` carries a count and no values; a save
  changes one line and leaves every other line byte-identical, including the comment count and the
  line count; the `@` tick adds and removes the sign and reads back as a default; each save leaves
  `Config/Backups/Loot.cfg.<stamp>.bak` holding the old value; and a locked file, a locked key, a
  line break, a 513-character value, `../Config/...` and an unknown file are all refused with a
  message.
- **Run:** the shard was restarted on that build. Signed out, `/config` answers `302` to
  `/login?next=%2Fconfig`, and `/api/config/files` answers `401` with `Not signed in.`.
- **Test correction, 2026-12-18:** `ConfigEditorTests.ReadListsEditableAndLockedKeys`
  expected 5 keys in `Config/Kestrel.cfg`; the file has 6 keys, including
  `WebAccountCreation`. The assertion now expects 6. That test passes alone, and
  the full `Server.Tests` suite then passed: 143 of 143.
- **Not verified:** the page in a browser as an Owner account. No Owner sign-in was made for this
  pass, so the rendered list, the Save button and the tick were not seen, and the JSON round trip
  from the page to `ConfigApi` was not exercised.

### Gaps

- **No type check.** A value is refused only when it is too long or holds a line break.
  `True`, `1` and `true` are all accepted, and a key that wants `dd:hh:mm:ss` takes anything.
  The file carries no types; the 195 key rows in `Documentation/user/config.md` are the map a
  second pass would need.
- **A saved value does not reach the running shard.** `Config.Load()` runs once and each
  reader keeps the value it asked for, so the page writes the file and the operator restarts.
- **The page's POST carries the session CSRF token.** `KestrelHost.AuthorizeAsync` checks
  `X-CSRF-Token` on every signed-in state-changing request, and the injected fetch wrapper
  adds it; `SameSite=Lax` and the Owner gate remain the second layer.

## Next step

Sign in as an Owner and walk the page once: change one value, check the line and the copy in
`Config/Backups`, then restart and watch the key apply. After that, decide on
`@RestrictDeletion=True` in `Config/Accounts.cfg`. `Email.Configure()` runs at start from
`CrashGuard.Initialize`; whether a failed send should log once per send or once at start up
is still open.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
