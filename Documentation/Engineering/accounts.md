# Account passwords

## Purpose

An account password must be expensive to guess from the account file. Before
this change the shard stored a single fast hash of the password, so a stolen
`Saves/Accounts/accounts.xml` could be attacked at billions of guesses per
second on a graphics card, and two accounts with the same password stored the
same value.

The shard now stores a salted, stretched hash: PBKDF2-SHA256, 210,000
iterations, a 16 byte random salt per password. The salt makes every stored
value unique. The iteration count makes each guess cost about 70 ms of CPU
instead of one hash.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Accounting/Account.cs` | `PlainPassword`, `_MD5Password`, `_SHA1Password`, `_SHA512Password`, `_Pbkdf2Password`; `SetPassword`; `CheckPassword`; `HashMD5`, `HashSHA1`, `HashSHA512`, `HashPbkdf2`, `CheckPbkdf2`; the `password` / `cryptPassword` / `newCryptPassword` / `newSecureCryptPassword` / `pbkdf2Password` XML elements in the load switch and in `Save` |
| `Scripts/Accounting/AccountHandler.cs` | `enum PasswordProtection` and `ProtectPasswords`, read once at start up from `Accounts.ProtectPasswords` |
| `Config/Accounts.cfg` | the `ProtectPasswords` setting and its comment |
| `Server.Tests/*.cs` | the tests that pin this behaviour: `AccountPasswordTests`, `LoginThrottleTests`, `WebSessionCookieTests` |

Callers of `SetPassword` and `CheckPassword`:

- `AccountHandler` lines 165, 281 and 363: game client login and account creation.
- `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs:221`: web sign in.
- `Scripts/Services/RemoteAdmin/PacketHandlers.cs:170` and `Network.cs:190`.
- `Scripts/Gumps/AdminGump.cs:2369`: a staff member sets another account's password.
- The `[password` command, only when `PasswordCommandEnabled=True`.

## How it works

`PasswordProtection` has five values: `None`, `Crypt`, `NewCrypt`,
`NewSecureCrypt`, `Pbkdf2`. `AccountHandler.ProtectPasswords` is the one the
shard writes. An account stores exactly one password field, the one for the mode
it was written in, and `Save` writes only the field that is not null.

The load switch picks a field in the order the configured mode prefers. Under
`Pbkdf2` an account is read as `pbkdf2Password`, then `newSecureCryptPassword`,
then `newCryptPassword`, then `cryptPassword`, then a plain password. An account
written under any older mode therefore still loads.

`CheckPassword` tries the fields in the order: plain, PBKDF2, MD5, SHA1,
SHA-512. It records which mode answered, and if that mode is not the configured
one it calls `SetPassword` with the plain password. That is the migration: an
account moves to the current mode on its next successful sign in, because a
successful sign in is the only moment the plain password exists.

The PBKDF2 record is one string:

```
pbkdf2-sha256$210000$<salt base64>$<hash base64>
```

The iteration count lives in the record, so `Pbkdf2Iterations` can be raised for
new passwords without invalidating old ones: `CheckPbkdf2` uses the count it
reads, not the constant.

## Decisions

- **PBKDF2-SHA256 rather than bcrypt or Argon2.** Both are better choices on
  paper, but neither ships with .NET; both need a package, and the project does
  not carry one for hashing today. PBKDF2 is in the base class library, is
  approved by NIST, and 210,000 iterations is the current OWASP figure for
  PBKDF2-SHA256.
- **A salt per password, not the account name.** The older modes hash
  `Username + password`, which keeps two accounts with one password apart but
  does nothing against a rainbow table built per account name. A random salt
  does both jobs, and it does not break when a name changes.
- **Parameters inside the record.** A bare hash would pin the iteration count
  forever. Carrying them lets a later change stay compatible.
- **Migration on sign in, not a batch rewrite.** A rewrite needs every plain
  password, and the shard does not have them. Sign-in migration needs nothing
  and needs no downtime.
- **The 256 character cut stays.** `HashMD5`, `HashSHA1` and `HashSHA512` cut the
  password at 256 characters before hashing, so a long password already means
  its first 256 characters. `HashPbkdf2` cuts at the same place, so a password
  keeps its meaning across the switch and a migrating account still verifies.
- **Constant time compare.** `CheckPbkdf2` ends in
  `CryptographicOperations.FixedTimeEquals`, so a wrong password cannot be
  narrowed down by timing.
- **Config left able to roll back.** `Config/Accounts.cfg` ships `Pbkdf2`. Setting
  `NewCrypt` and restarting restores the old behaviour for any account that has
  not signed in since the switch, because its old field is still in the file.

Rejected: batch rehash of `accounts.xml` (no plaintext), salted SHA-512 (one
fast iteration, still cheap to attack), and leaving the mode at `NewCrypt` with
a note (nothing changes for a shard owner who never reads the note).

## Verification

- Built: `dotnet build NexusUO.sln --no-incremental -v q` -> 0 errors, 4
  warnings (the baseline `CS8632` x2 and `CA2022` x2).
- Round-trip check: `HashPbkdf2` and `CheckPbkdf2` were copied out of
  `Account.cs` by line range (791-868) into a scratch console project, so the
  text under test is the shipped text. Twelve checks, all pass:
  the record starts with `pbkdf2-sha256$210000$`; `secret` verifies; `wrong`
  fails; an empty password fails; two hashes of `secret` differ; a tampered
  hash fails; `not-a-record`, an empty string and a broken salt each return
  false without throwing; a record written with 1000 iterations verifies (the
  count comes from the record); a 300 character password verifies; and a 260
  character password also verifies against it, which is the 256 cut.
- Run on 2026-12-09: an existing account signed in first in the game client and
  then on the WebUX panel, both accepted, with the shard running throughout.
  That is the migration end to end. The first sign in loaded the account from its
  `newCryptPassword`, verified SHA-1, and `SetPassword` rewrote it as a PBKDF2
  record in memory. The second sign in verified that new record through
  `CheckPbkdf2`, so both the old-hash path and the PBKDF2 path answered for a
  real account.
- On disk: a manual world save at 03:25 rewrote `Saves/Accounts/accounts.xml`.
  `Accounts.Save` is subscribed to `EventSink.WorldSave`, so a manual save and an
  autosave both write every account through `Account.Save`, which writes the
  `pbkdf2Password` element for a migrated account. The file itself was not read,
  per the rule that account data stays out of the tooling; the element was for
  the owner to confirm.
- Tests, 2026-12-09: `dotnet test Server.Tests/Server.Tests.csproj` -> 7 passed,
  0 failed, 250 ms. `Server.Tests` is a new project in `NexusUO.sln`. It
  references `Scripts` (and through it `Server`) and never `Application`, so a
  test run does not write `NexusUO.exe` in the repository root and the shard may
  keep running. What the seven check:
  - PBKDF2 accepts its own password and rejects `Correct horse`, a trailing
    space and an empty string; the record splits into four parts titled
    `pbkdf2-sha256` with `210000` iterations.
  - The 256 character cut: a 266 character password verifies against the same
    first 256 and 270 characters, and fails when character 256 differs.
  - Migration: an account written under `NewCrypt` holds `_SHA1Password`; after a
    successful `CheckPassword` under `Pbkdf2` that field is null,
    `_Pbkdf2Password` holds a record, and the record answers for the same
    password.
  - Five failures lock an address and report more than nine minutes left; more
    tries do not unlock it; a second address stays free; a good password clears
    it; four failures, then a success, then four failures still do not lock.
  - The session cookie carries `Secure` over `https`, not over `http`, and not
    for a client that sends `X-Forwarded-Proto: https` while
    `Kestrel.TrustForwardedProto` is off.
  The tests run with no `Config/Accounts.cfg` beside them, so the values they
  check are the shipped defaults: five failures and ten minutes.
- On disk, confirmed: the repository owner opened
  `Saves/Accounts/accounts.xml` on 2026-12-09 and found the `pbkdf2Password`
  element on the signed-in account. That closes the loop: the record the shard
  wrote in memory is the record in the file. The tooling still does not read the
  file.

## Gaps and next step

- An account that never signs in again keeps its old hash. That is by design;
  a shard owner who wants them all moved can set each password once.
- The web sign in sets its cookie with `Secure` only when the request arrived
  over TLS (`WebSession.IsSecure`). `Config/Kestrel.cfg` now names
  `Config/crucible.pfx`, so the pages are served over TLS on port 5001 and plain
  port 5000 answers only with a redirect. The certificate is self-signed, so a
  browser warns until it is trusted on that computer, and port 5000 still accepts a
  connection: close it at the firewall when no plain request should arrive. See
  `../Engineering/hello-world-webux.md`.
- Failed sign-ins are limited per address by `Server/LoginThrottle.cs`, which
  `AccountHandler` and `WebAuthApi` both call: five failures lock the address
  for ten minutes (`Accounts.LoginFailureLimit`, `Accounts.LoginFailureCooldown`
  in `Config/Accounts.cfg`), and a successful sign in clears the count. The
  class is covered by `LoginThrottleTests` and the web route was seen to answer
  429 on the sixth try; the game client's own sixth attempt was never tried, and
  the class is the only thing the two paths share.
- The limit is per address, so a school, a cafe or a household behind one NAT
  can lock its neighbours out for the cooldown. Counting per account instead
  would let one script rotate names and never trip the limit.
- A password has no minimum length and no complexity rule; `[password` and the
  admin gump accept anything.
- The tests do not cover the game-thread hand-off: its timeout is a fixed 30
  seconds, so a test of it would have to wait that long or the shipping code
  would need an injectable clock.
- A merge from TrueUO can still remove the tests themselves. The protection is
  that `Server.Tests` now sits in `NexusUO.sln`, so a solution build compiles them and
  `dotnet test` runs them.
- The certificate is trusted on one computer at a time. The step and its undo are
  in `../user/config.md`; it ran on 2026-12-12, so `https://localhost:5001` opens
  without a warning here. A new computer still warns until the same step runs
  there.
- Next step: replace the certificate with one from a real certificate authority
  if the panel is reachable from outside the local network.
