# Account passwords

The shard no longer stores your password in a form that is quick to guess. It
keeps a salted hash: a value that is built from your password and a random
number, and that takes real work to check. If someone copies the account file,
turning the hash back into a password is now slow instead of instant.

## What you do

Nothing. Sign in the way you always do, in the game client or on the web panel.
The first time you sign in, the shard rewrites your stored password in the new
form and forgets the old one.

Your account name and password are the same on the web panel as in the game.

## If a sign in stops working

The change was made with a way back. If nobody can sign in after an update:

1. Open `Config/Accounts.cfg`.
2. Find the line `ProtectPasswords=Pbkdf2` and change it to
   `ProtectPasswords=NewCrypt`.
3. Restart the shard.

Everyone can sign in again with their old password. An account that did sign in
once under the new setting is already rewritten and keeps working either way.

## Changing a password

- The `[password` command lets a player change their own password. It is off in a
  fresh install. To turn it on, set `PasswordCommandEnabled=True` in
  `Config/Accounts.cfg` and restart.
- The command takes the new password twice: `[password newpass newpass`. Your
  connection must come from the same IP range as the one that created the
  account.
- A staff member can set an account's password from the admin gump.
- There is no password reset by email. A forgotten password is replaced by
  staff.

## Too many wrong passwords

Five wrong passwords from one internet address stop sign-in from that address
for ten minutes, in the game client and on the web panel. A correct password
clears the count, so two typos followed by a good sign-in change nothing.

The count is per address, not per account. If you share a connection with other
people, one of them can use up the five tries and you wait with them. The
message on the web panel says how many minutes are left; the game client can
only say the password is wrong, so ask a staff member if a sign-in refuses you
for no clear reason.

Both values live in `Config/Accounts.cfg`: `LoginFailureLimit` (5) and
`LoginFailureCooldown` (`00:00:10:00` for ten minutes, in `dd:hh:mm:ss`).

## Limits to know

- The shard reads the first 256 characters of a password. Anything past that is
  ignored, so make sure the first 256 characters are the part you will type.
- There is no minimum length and no rule about letters and numbers. Nothing stops
  a weak password, so choose a long one.
- The web panel and the game share one account, so a password used here should not
  be the one you use on another site.

Need the internals? See [../Engineering/accounts.md](../Engineering/accounts.md).
