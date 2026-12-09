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

Callers of `SetPassword` and `CheckPassword`:

- `AccountHandler` lines 164, 259 and 324: game client login and account creation.
- `Scripts/Crucible/Frameworks/Kestrel/WebAuthApi.cs:219`: web sign in.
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
- On disk, confirmed: the repository owner opened
  `Saves/Accounts/accounts.xml` on 2026-12-09 and found the `pbkdf2Password`
  element on the signed-in account. That closes the loop: the record the shard
  wrote in memory is the record in the file. The tooling still does not read the
  file.

## Gaps and next step

- An account that never signs in again keeps its old hash. That is by design;
  a shard owner who wants them all moved can set each password once.
- The web sign in sets its cookie with `Secure` only when the request arrived
  over TLS (`WebSession.IsSecure`). Until a certificate is set in
  `Config/Kestrel.cfg` the pages are served over plain HTTP on every interface,
  so a password still crosses the local network in clear text. See
  `../Engineering/hello-world-webux.md`.
- Failed sign-ins are limited per address by `Server/LoginThrottle.cs`, which
  `AccountHandler` and `WebAuthApi` both call: five failures lock the address
  for ten minutes (`Accounts.LoginFailureLimit`, `Accounts.LoginFailureCooldown`
  in `Config/Accounts.cfg`), and a successful sign in clears the count. Verified
  on the web route only; the game login calls the same class but no client has
  tried a sixth bad password.
- The limit is per address, so a school, a cafe or a household behind one NAT
  can lock its neighbours out for the cooldown. Counting per account instead
  would let one script rotate names and never trip the limit.
- A password has no minimum length and no complexity rule; `[password` and the
  admin gump accept anything.
- Next step: step 5 of the plan, a test project that pins this behaviour, so a
  later merge from TrueUO cannot restore the fast hash without a failed test:
  the PBKDF2 round trip, the 256 character cut, migration on sign in, the
  throttle, the `Secure` cookie flag and the game-thread timeout.
- After that, a certificate for `Config/Kestrel.cfg` is the next security item.
