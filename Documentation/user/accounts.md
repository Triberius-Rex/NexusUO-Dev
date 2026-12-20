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

## Creating an account

With the default settings, the game client does not make an account for an
unknown name. To create one, open the web panel's sign-in page and select
**Create an account**, or open `/register`. Choose an account name and a
password of at least **8 characters** that is not the account name itself, type
the password twice, and select **Create Account**. You are signed in to the web panel after the account is
made, and the same name and password work in the game client.

An operator can turn this off with `Kestrel.WebAccountCreation=False` in
`Config/Kestrel.cfg`. Then `/register` is off and the game client creates an
account on first sign in again, as it did before.

The account name may not contain spaces or any of `< > : " / \ | ? *`, and it
may not end with a dot. The `AccountsPerIp` setting in `Config/Accounts.cfg`
limits how many accounts one address may create.

One address may make three account creation attempts in one hour. After that,
the panel refuses more for the rest of the hour and says how many minutes are
left to wait. A successful creation counts as one of the three attempts.

## If a sign in stops working

The change was made with a way back. If nobody can sign in after an update:

1. Open `Config/Accounts.cfg`.
2. Find the line `ProtectPasswords=Pbkdf2` and change it to
   `ProtectPasswords=NewCrypt`.
3. Restart the shard.

Everyone can sign in again with their old password. An account that did sign in
once under the new setting is already rewritten and keeps working either way.

## Changing a password

- On the web panel, open **Account** in the sidebar under **Session**. Enter your
  current password, then the new password twice, and select **Change Password**.
  The new password must be at least **8 characters**, must use printable
  characters, and must not be the account name itself. Changing the password
  signs out every web panel session for the account and disconnects the account
  from the game client. Sign in again with the new password on every device.
- The `[password` command lets a player change their own password. It is off in a
  fresh install. To turn it on, set `PasswordCommandEnabled=True` in
  `Config/Accounts.cfg` and restart.
- The command takes the new password twice: `[password newpass newpass`. Your
  connection must come from the same IP range as the one that created the
  account.
- A new password must be at least **8 characters** and must not be the account
  name itself. Shorter ones and the account name are refused
  when a player changes a password, when staff add an account or set a password,
  when an account is created on the web panel, and in the server console and
  Remote Admin tools.
- A staff member can set an account's password from the admin gump.
- There is no password reset by email. A forgotten password is replaced by
  staff.

## The account list (Owner only)

An account with Owner rank sees **Accounts** in the sidebar under
**Operations**, at `/accounts`. The page lists each account's name, its rank
and whether a character is in the game. It does not show passwords or
addresses.

Select **Sign out everywhere** beside an account to end every web panel
session for that account. The answer says how many sessions ended. A character
that is in the game stays connected; only the web panel sign-ins end.

## Too many wrong passwords

Five wrong passwords from one internet address stop sign-in from that address
for ten minutes, in the game client and on the web panel. A wrong current
password on the web Account page counts toward the same five. A correct password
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
- New passwords need at least 8 characters, but there is no rule about letters,
  numbers or symbols. An account created before this rule keeps working with a
  shorter password until someone changes it, so choose a long one.
- The web panel and the game share one account, so a password used here should not
  be the one you use on another site.
- Changing the password disconnects a character that is in the game. Save or
  finish what you are doing before you change it.

Need the internals? See [../Engineering/accounts.md](../Engineering/accounts.md).
