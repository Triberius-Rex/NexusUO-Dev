# Bans, IP bans and firewalling

Three different locks can keep a player out of the shard. At the keyboard they
look alike - the client does not get in - but each one is cleared in its own
way, and clearing the wrong one wastes time.

| Lock | What it stops | Where it lives |
| --- | --- | --- |
| Account ban | one account, for a time or forever | the account, in `Saves/Accounts/accounts.xml` |
| Firewall entry | one address, or a range, before any password is asked for | `firewall.cfg` beside `NexusUO.exe` |
| Temporary refusal | one address, for minutes, made by the shard itself | memory only |

## Commands

| Command | Access | What it does |
| --- | --- | --- |
| `[Ban` | Administrator | Then target a player who is online. Disconnects them, bans their account and opens the Ban Duration dialog. |
| `[Kick` | GameMaster | Then target a player: disconnects them and nothing more. |
| `[Firewall` | Administrator | Then target a player who is online. Blocks the address they connect from. It does not kick them; they are refused the next time they connect. |
| `[Unfirewall` | Administrator | Lists the blocked entries. `[Unfirewall <address>` removes one: a single address (`10.0.0.5`), a range (`10.0.0.0/24`) or a pattern (`10.0.0.*`). |

There is no command to unban an account; that is done in the admin gump.

## Ban duration

`[Ban` opens a dialog with two buttons:

- **Infinite** - the account stays banned until someone unbans it.
- **From D:H:M:S** - type days, hours, minutes and seconds, then press that
  button. Each field also has its own button if you want days only, hours only,
  and so on.

The comment box is optional; the text is added to the account's comments with
the duration.

Closing the dialog without choosing leaves the account banned with no end date.
That is not the same as unbanned: the ban stays, and only the Unban button
clears it.

## Clearing an account ban

Open the admin gump, go to the account, and press **Unban Account** where the
**Ban Account** button was. The account is usable again at once, and the action
is written to the command log.

The unban leaves a note on the account that names who removed the ban, so the
account file still shows that a ban happened. A ban that simply runs out leaves
no note. Like a ban, an unban reaches the file at the next world save.

## Clearing a firewall entry

If you can still get in on another Administrator account, type
`[Unfirewall <address>`. With no argument the command lists the entries, so you
can see what to remove. The admin gump's Firewall page does the same one entry at
a time. After the last entry goes, `firewall.cfg` is empty, and every address can
connect again.

If the entry is your own address and you have no other account, you cannot get
in to type anything, and then the file is the way:

1. Stop the shard: `[shutdown nosave` in the console, or the same in game from an
   account that can still connect.
2. Open `firewall.cfg` in the folder that holds `NexusUO.exe`.
3. Delete the line with your address. The line can be one address (`10.0.0.5`),
   a range (`10.0.0.0/24`) or a pattern (`10.0.0.*`).
4. Save, then start the shard again.

Editing the file while the shard runs does nothing, because the list is read
once at start; stop the shard first, and start it again after the edit.

An account's Client Addresses page has **Firewall all addresses**, which blocks
every address that account has used after one confirmation, and the Firewall
page shows which known accounts used a blocked address. Both help when you are
not sure whose address you are about to block.

## "Did I lock myself out?"

Read the shard console window while the client tries to connect. Each lock
prints something different, and one prints nothing at all.

| What you see | What it is | What to do |
| --- | --- | --- |
| Client cannot connect, and the console says `Firewall blocked connection attempt.` | a firewall entry | remove it, as above |
| Client cannot connect, console says `Past IP limit threshold` | too many connections from one address (10 for anyone but `127.0.0.1`) | close other clients, or wait |
| Client waits, then gets nothing, console stays quiet | repeated bad passwords from your address | wait; the wait is seconds at first, then minutes |
| Client says the name or password is wrong after a few tries, console says `Too many failed sign-ins; refused for N more minutes` | five failed passwords from your address | wait for the count, or restart the shard |
| Web panel says `This address is blocked.` | a firewall entry | remove it, as above |
| Web Create Account page says `Too many account registrations from this address.` | three account creation attempts from your address in one hour | wait for the minutes shown, or restart the shard |
| Client shows a message that the account is blocked or banned, console says `Banned account '<name>'` | account ban | unban the account |

The temporary refusals are held in memory. A restart clears them.

## Limits to know

- A ban is kept in memory until the next world save. If the shard stops with
  `[shutdown nosave` before that, the ban is gone. A firewall entry is written to
  its file at once, so it survives a shutdown without a save.
- A firewall entry blocks an address, not a person. On a home network it blocks
  everyone in the house, and on a shared address it blocks neighbours.
- `[Firewall` does not disconnect the target. They keep playing until they
  reconnect, so the block looks delayed.
- `[Ban` needs the target to be online. To ban an account that is offline, use
  the admin gump's account page.
- The web panel now checks `firewall.cfg` too. A blocked address is refused at
  sign-in and account creation with "This address is blocked.", and the attempt
  is logged in the panel audit without counting as a failed password. A banned
  account is still told only "Invalid account or password."
- A wrong current password on the web Account page counts toward the five-try
  limit.
- The firewall has no expiry and no note. If nobody wrote down why an entry is
  there, the only trace is the command log line from the moment it was added.

Need the internals? See [../Engineering/bans-and-firewall.md](../Engineering/bans-and-firewall.md).
