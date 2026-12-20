# Bans, IP bans and firewalling

## Purpose

Three different locks can keep a player out, and at the keyboard they look
almost the same: the client will not get in. They are not the same thing, they
live in different places, and each has its own way out:

- an **account ban**, a flag on one account;
- an **IP firewall entry**, a blocked address that stops the connection before
  any password is asked for;
- **temporary refusals**, which the shard makes by itself after a burst of failed
  sign-ins or too many connections from one address.

This page says which file owns each one, how to clear it, and what is still
unverified. It exists because a self-inflicted firewall entry cost the owner a
session on 2026-12-11, and the fix was not written down anywhere.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Accounting/Account.cs` | `Banned` (flag 0), `SetBanTags`, `GetBanTags`, `SetUnspecifiedBan`; the `BanDealer`, `BanTime` and `BanDuration` tags; the `flags` and `tags` elements in the account file |
| `Scripts/Accounting/AccountHandler.cs` | the ban check at login and at reconnect, `ALRReason.Blocked`, the console line `Banned account '...'`, and the `LoginThrottle` check before the password is verified |
| `Scripts/Commands/Generic/Commands/Commands.cs` | `KickCommand` (registers both `[Ban` and `[Kick`) and `FirewallCommand` (`[Firewall`) |
| `Scripts/Commands/Unfirewall.cs` | `Unfirewall`: removes an entry by address, range or pattern, or lists what is blocked |
| `Scripts/Gumps/BanDurationGump.cs` | the ban duration dialog: Infinite, D:H:M:S, or a single unit, plus a comment |
| `Scripts/Gumps/AdminGump.cs` | the "Ban Account" and "Unban Account" buttons, the Firewall page, each entry's `Remove` button, "Firewall all addresses" on an account's Client Addresses page, and the "Firewalled:" count |
| `Scripts/Accounting/Firewall.cs` | the blocked list, the three entry kinds, `firewall.cfg`, `Save` |
| `Scripts/Accounting/AccessRestrictions.cs` | the connect-time check: `Firewall.IsBlocked` and `IPLimiter.Verify` |
| `Scripts/Accounting/IPLimiter.cs` | the per-address connection cap, `ipLimits.log` |
| `Server/LoginThrottle.cs` | failed-password counting per address, shared by the game and the web sign in |
| `Scripts/Accounting/AccountAttackLimiter.cs` | the packet-level throttle for invalid login attempts, `throttle.log` |
| `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs` | the web sign in and registration firewall check, `account.Banned`, and `LoginThrottle` for sign-in and password change |

Nothing here reads `Saves/Accounts/accounts.xml`; the account file is named only
so a reader knows where the ban persists.

## How it works

### Account ban

`Account.Banned` is flag 0 of the account's `flags`. The *duration* is not a
field: it is three account tags, `BanTime`, `BanDuration` and `BanDealer`, set by
`SetBanTags` and read by `GetBanTags`. `BanDuration` holds `Infinite` or a
`TimeSpan` string. The getter of `Banned` checks the tags: when the moment has
passed it calls `SetUnspecifiedBan(null)` and returns `false`, so an expired ban
clears itself at the next read, with no timer and no job.

`[Ban` (`KickCommand(true)`) needs an online target whose access level is lower
than yours. It disconnects the target first, sets `Banned`, then opens
`BanDurationGump`. Infinite stores `TimeSpan.MaxValue`; a time stores
`DateTime.UtcNow` plus the value; the optional comment becomes an
`AccountComment` reading `Duration: ..., Comment: ...`. Closing the dialog
(button 0) calls `SetUnspecifiedBan`, which leaves the account banned with an
unspecified duration, so it stays banned until someone unbans it.

At login `AccountHandler` checks the password first and the ban after it, so a
wrong password on a banned account still answers `ALRReason.BadPass`. A correct
password on a banned account is rejected with `ALRReason.Blocked` and the console
line `Login: <state>: Banned account '<name>'`; the client shows its own message
for that reason. The web sign in refuses the
same account at `WebAuthApi.ValidateAccount`, but answers the generic
`Invalid account or password.`, so the page does not tell a visitor that the
account exists and is banned.

To unban: the admin gump's account details page shows "Unban Account" in place
of "Ban Account"; the handler calls `SetUnspecifiedBan(from)` and sets
`Banned = false`, and the action is written to the command log. `Banned` is also
a `[CommandProperty` with Administrator access, so it can be set from the
account's property gump.

A manual unban leaves a trace. `SetUnspecifiedBan(from)` with a staff member
stores a `BanDealer` tag and removes `BanTime` and `BanDuration`, while
`Banned = false` clears flag 0. An expired ban goes through
`SetUnspecifiedBan(null)`, which removes the tag as well, so an expiry leaves
nothing behind.

A ban reaches the disk only at a world save: `Accounts.Initialize` subscribes
`Accounts.Save` to `EventSink.WorldSave`, so the account file is written by an
autosave or by `[save`. Banning therefore creates no file of its own. The
firewall is the opposite: `Firewall.Add` rewrites `firewall.cfg` at once.

### IP firewall

`Firewall` holds a static `List<IFirewallEntry>`. An entry is one of three
things, decided by `ToFirewallEntry`:

| Written as | Entry |
| --- | --- |
| `10.0.0.5` | `IPFirewallEntry`, one address |
| `10.0.0.0/24` | `CIDRFirewallEntry`, a range |
| `10.0.0.*` | `WildcardIPFirewallEntry`, a pattern |

The list is filled once, in the static constructor, from `firewall.cfg` in the
process working directory - the folder the shard is started in, which is the
repository root when `NexusUO.exe` is launched from there. Every `Add` and
`Remove` rewrites the whole file through `Save`, one entry per line. Editing the
file while the shard runs changes nothing until the next start.

`AccessRestrictions` runs on `EventSink.SocketConnect`, before any login packet:
a blocked address gets `e.AllowConnection = false` and the console prints
`Client: <ip>: Firewall blocked connection attempt.` The client is refused
without a password prompt, so a blocked player sees a connection failure, not a
wrong-password message.

`[Firewall` (`FirewallCommand`, Administrator) adds the connection address of
the mobile you target. It does not kick: the target keeps playing until it
reconnects.

`[Unfirewall` (`Unfirewall`, Administrator) removes an entry. A plain address,
a range and a pattern all work, because the typed text is converted by the same
`ToFirewallEntry` the file loader uses and every entry is compared with
`Equals`; `ToString` is compared without regard to case as well, so a pattern
written differently still matches. Each removal goes through
`Firewall.RemoveAt`, which rewrites the file, and removing the last entry leaves
`firewall.cfg` at zero bytes, which the loader reads back as an empty list. With
no argument the command lists the entries, which is the only way to see them
without the admin gump.

The admin gump's Firewall page also removes, one entry at a time - pick the
entry, then `Remove`. The file itself is the third way, with the shard stopped. The gump also shows, for an entry, which known accounts have
that address in their `LoginIPs` history, under "Potentially Affected Accounts".
An account's Client Addresses page offers "Firewall all addresses", which blocks
every address in that history after one confirmation, and the Access page's
"Firewall" button runs `[Firewall` so you can target a player.

The web panel consults the same firewall. `WebAuthApi.HandleLoginAsync`
normalises an IPv4-mapped IPv6 address to IPv4, then checks `Firewall.IsBlocked`
before `LoginThrottle` and before the password. A blocked address receives HTTP
403 with `{"ok":false,"error":"This address is blocked."}`, a `refused` line in
`Saves/Crucible/panel-audit.jsonl` reading `firewall blocked this address`, and
no failed-password count; the `[Web Auth]` console line is not printed. The
order in `HandleLoginAsync` is firewall, throttle, password/Banned.
Registration checks the same firewall in `HandleRegisterAsync`, with the same
`403`, audit line and no account created; a request that passes the firewall
then meets `RegistrationThrottle` before the game thread. The signed-in password
change route checks `LoginThrottle` for the address and records a wrong current
password as a failure.

### Temporary refusals

These are not bans. They are the shard defending itself, and all of them clear
on their own or on a restart, because none is written to a file except a log
line.

- `LoginThrottle` counts failed passwords per address. Five failures refuse the
  address for ten minutes (`Accounts.LoginFailureLimit` and
  `Accounts.LoginFailureCooldown` in `Config/Accounts.cfg`). The game reports
  `Too many failed sign-ins; refused for N more minutes` to its console and
  answers `ALRReason.BadPass`; the web answers `Too many failed sign-ins. Try
  again in ...`. A successful sign in clears the count. The game, the web sign
  in and the web password change share the count.
- `RegistrationThrottle` counts web account registration attempts per address.
  Three attempts are allowed in an hour (`Accounts.RegistrationLimit`, `Accounts.RegistrationCooldown`),
  and a successful registration also counts. The fourth try answers `429` with
  `Too many account registrations from this address. Try again in ...` and
  writes a `refused` panel-audit line. The counts are in memory and clear on
  restart.
- `AccountAttackLimiter` drops the three login packets (`0x80`, `0x91`, `0xCF`)
  after invalid accesses from one address. The wait grows: 2 s after the first,
  10 s at 3, 20 s at 5, one minute at 10, five minutes at 15. The address is
  remembered for an hour from its last attempt, and the counts never go down
  while the log lives. It prints nothing to the console, so the client just
  waits - the symptom that looks most like a firewall. From the third count it
  appends a line to `throttle.log`.
- `IPLimiter` refuses a new connection when one address already holds
  `MaxAddresses` (10) connections. `127.0.0.1` is exempt. With
  `SocketBlock = true` the refusal happens at the socket, and the attempt is
  written to `ipLimits.log`.

### Order at connect

1. `AccessRestrictions`: firewall, then `IPLimiter`.
2. `AccountAttackLimiter` on each login packet.
3. `AccountHandler`: `LoginThrottle`, then the password, then `Banned`.

That order is why a firewall entry hides everything else: the connection never
reaches step 2 or 3.

### Checking which lock it is

| What the client shows | What the console shows | The lock |
| --- | --- | --- |
| cannot connect, no password prompt | `Firewall blocked connection attempt.` | firewall entry |
| cannot connect | `Past IP limit threshold` | `IPLimiter`, or its `ipLimits.log` line |
| waits, then nothing | nothing | `AccountAttackLimiter` |
| "wrong password" after a few tries | `Too many failed sign-ins; refused for N more minutes` | `LoginThrottle` |
| "blocked" or "banned" | `Banned account '<name>'` | account ban |

## Decisions

- **The firewall is a separate list, not a field on an account.** A ban punishes
  one account; a firewall entry punishes an address. They are kept apart so a
  shared address can be blocked without touching the account that happens to log
  in from it, and so an account ban does not block the owner's neighbours.
- **Ban duration as tags, not columns.** The account file already carries a tag
  table, so a duration needs no format change, and a missing or unreadable tag
  degrades to "banned with no end", which is the safe direction. The expiry
  check in the getter needs no timer that could stop running.
- **The firewall check runs on the socket, not on the login request.** A blocked
  address costs one comparison and no password hash, and it cannot try passwords
  in a loop.
- **The web sign in consults the same firewall.** A firewall entry is about an
  address, not a port, so the panel now refuses a blocked address instead of
  leaving the browser route as a bypass. It is checked before the throttle and
  password hash, so a blocked address costs one comparison and no password
  attempt; a separate web-only list was rejected as two sources of truth.
- **Temporary refusals are held in memory.** A restart is the recovery path the
  owner actually has, and nothing about a count of failed passwords is worth
  writing to disk.

## Verification

- Documentation only on 2026-12-11: no code changed, so nothing was built and
  nothing was run. These behaviours are read from the source named in the file
  map, member by member.
- Seen on 2026-12-11: the owner deleted `firewall.cfg` to clear a self-inflicted
  block. At that moment no `NexusUO.exe` was running, no `firewall.cfg` and no
  `throttle.log` existed in the repository root, no `[Firewall` line was in
  `Logs/Commands/Friday, December 11, 2026.log`, and no `Firewall blocked` line
  was in that day's shard output. `ipLimits.log` holds entries from 2026-11-14;
  they predate this work.
- **`[Unfirewall`, live shard, 2026-12-11.** Added
  `Scripts/Commands/Unfirewall.cs`; built with the shard stopped, **0 errors, 0
  warnings**, and the shard then started with no script error, so the command
  registered. End to end, in order:
  - 9:13:33, Cron949 ran `[Firewall` on their own character. The log records
    `firewalling 0x6215 "Triberius" ('Cron949')`, and `firewall.cfg` appeared at
    the repository root (11 bytes) holding the single line `127.0.0.1`.
  - A raw TCP connection to the game port from 127.0.0.1, made outside the
    client, was accepted at the socket and then dropped: the shard printed
    `Client: 127.0.0.1: Firewall blocked connection attempt.` So the entry does
    block a connect, and the check runs where the code says it does.
  - 9:14:33, `[Unfirewall` with no argument listed the entry; 9:14:54,
    `[Unfirewall 127.0.0.1` removed it, and the log records `unfirewalling
    127.0.0.1`.
  - `firewall.cfg` was then 0 bytes. The same raw connection printed no block
    line and stayed open for the second it was held.
  - The author then logged the character out and back in, with no error, and
    the shard printed `Client: 127.0.0.1: Entered World (0x6215 "Triberius")`
    after the disconnect. The account is back in normal use.
  - The author read the removal confirmation on screen. The exact wording of the
    list and removal messages was not read here; the command log and the file are
    what prove those two runs.
- **Account ban and unban through the admin gump, 2026-12-11.** At 9:16:44 the
  command log records `banning account BuffyStaff`, and at 9:17:27
  `unbanning account BuffyStaff`, both by Cron949. Both came from the gump's
  Ban Account and Unban Account buttons, which log the account name; the `[Ban`
  command would log a mobile serial instead. No new file appeared, as expected:
  `Saves/Accounts/accounts.xml` writes on a world save, and its modification
  time stayed at the moment of the last save, before the ban.
  After the unban the author watched the account details page: it showed the
  account active again rather than banned, and the button back in its Ban form.
  At 9:18:30 the same button banned `BuffyStaff` again, and at 9:18:35 `[save`
  ran: the console shows `World: Saving...` and `Save finished in 0.25 seconds`.
  `Saves/Accounts/accounts.xml` was rewritten in that minute and grew from 1127
  to 1338 bytes, which is the ban reaching the disk. The file's contents were
  not read, as the project rule requires; the size and the time are the evidence.
  At 9:19:25 the author unbanned `BuffyStaff` and saved twice (9:19:37 and
  9:19:38; the console shows two `World: Saving...` blocks, 0.22 s and 0.24 s).
  The file became 1199 bytes, between the two earlier sizes, and the author read
  it: the ban was gone, but the account still carried the tag that names who
  unbanned it, which is the `BanDealer` trace described above.
  At 9:22:52 `BuffyStaff` was banned a third time, and the author then tried to
  sign in: the client refused with its message and the console printed
  `Login: 127.0.0.1: Banned account 'BuffyStaff'`.   The unban followed at 9:23:31,
  and `accounts.xml` was still 1199 bytes from the 9:19 save, because no save ran
  during those 39 seconds. That is the refusal at login, seen for real.
  After that unban the author signed in again and the console printed
  `Login: 127.0.0.1: Valid credentials for 'BuffyStaff'` and then
  `Client: 127.0.0.1: Entered World (0x2D34 "BuffyStaff")`. So the whole chain - ban,
  refusal, unban, normal login - ran in one sitting on this build.
- **Web firewall check, live shard, 2026-12-17.** Built with the shard stopped:
  0 errors, 0 warnings. With `firewall.cfg` temporarily holding `127.0.0.1` and
  `::1`, the shard was restarted and `POST /api/auth/login` from the local
  machine returned **403** with `{"ok":false,"error":"This address is blocked."}`.
  `Saves/Crucible/panel-audit.jsonl` recorded `"outcome":"refused"` and
  `"summary":"firewall blocked this address"` from `::1`. `firewall.cfg` was
  restored to its original 0 bytes, the shard restarted, and the same sign-in
  returned **200** again. The IPv4-mapped normalization branch was not separately
  exercised in this run; previous panel audit lines show `::ffff:127.0.0.1`.
- **Not verified:** a ban surviving a restart (no saved ban was left in place
  across a restart), and the `AccountAttackLimiter` and `IPLimiter` temporary
  refusals, which no run has produced. `LoginThrottle` was seen live: five
  failed web sign-ins returned 401 and the sixth returned 429 (see
  `hello-world-webux.md` and `accounts.md`). The firewall rows, the ban and
  unban rows and the login refusal are proven above.
- **Registration rate limit, 2026-12-18.** `RegistrationThrottle` was added to
  `HandleRegisterAsync` after the firewall check. On a temporary copy, three
  valid registration posts answered 200 and the fourth answered 429 with
  `Too many account registrations from this address. Try again in 60 minute(s).`;
  `panel-audit.jsonl` recorded the refused line. See `accounts.md` for the
  sequence.

## Gaps and next step

- `[Unfirewall` cannot be used by the address it is meant to free: it needs a
  signed-in Administrator, so a blocked address still needs another account or
  the file.
- The firewall list has no expiry, no comment and no record of who added an
  entry; the command log line is the only trace.
- `firewall.cfg` is read from the working directory. Starting `NexusUO.exe` from
  another folder (a shortcut with a different start-in, a scheduler task) reads
  and writes another file, and the block appears to vanish or to persist for no
  reason.
- `[Ban` needs the target online. The admin gump's account page can ban an
  absent account and opens the same `BanDurationGump`, so the gap is only in the
  command, not in the gump.
- A ban is lost if the shard stops before a world save, for example with
  `[shutdown nosave` a minute after banning. A firewall entry does not have this
  weakness, because its file is written on the spot.
- Next step: none for the web bypass; the same firewall entry now covers the
  game connect and the web sign in, and the removal side is covered by
  `[Unfirewall`.
