# Web access for Seer accounts

**Who this is for:** someone whose game account was raised to **Seer** so they can use the web panel.

## The address

Your operator gives you the address. It looks like this:

```
https://<your-shard-host>:5001
```

Use `https://`, not `http://`. The plain port answers with a redirect to the secure one, so a
bookmark with `http` still lands on the right page, but the secure address is the one to save.

If the page does not load at all, the host or the port is wrong, or a firewall is closed. That
is the operator's side, not a sign-in problem.

## How to sign in

1. Open the address.
2. Enter your **game account name** and **game password**. They are the same two things the
   game client uses. There is no separate web account.
3. The panel opens on the Home page. It works on the **account**, so every character on that
   account has the same access.

New to the shard? Select **Create an account** on the sign-in page, or open `/register`.
Choose an account name and a password of at least 8 characters. The account works in the
game client and on the panel. The game client does not create accounts on its own while
this is on. One address may make three account creation attempts in one hour; after that
the panel says how long to wait.

The `Community` group in the sidebar also has a **Website** entry and a **Community**
entry. Your operator sets where they point, and either can be absent.

If sign-in says **"This address is blocked."**, the shard's firewall blocks your
address. Ask the operator to remove it; see `bans-and-firewall.md`.

You stay signed in for **12 hours** without activity, and for at most **7 days** after you sign
in. Each page you open and each save you make renews the 12-hour clock. **Sign Out** in the
sidebar ends it at once, and you should use it on a shared computer.

## Change your own password

Open **Account** in the sidebar under **Session**. Enter your current password,
then the new password twice, and select **Change Password**. The new password
must be at least **8 characters**, use printable characters, and must not be the
account name itself. A wrong current password counts toward the five-try limit. The same password works in the game
client. Changing the password signs out every web panel session for the account
and disconnects the account from the game client. Sign in again with the new
password.

## On a phone or a small screen

The sidebar is hidden until you ask for it. Tap the **☰** button at the top right of the bar to
open it. Tap beside it, or press Escape, to close it again. The sign-in page has no bar, because it
has no menu.

## A level change needs a fresh sign-in

The panel copies your access level **when you sign in** and holds it for the session. So:

- If you were raised to Seer while the browser was already signed in, you will still see the
  old panel. **Sign out and sign in again.**
- If a page sends you back to the **home page**, that page needs a higher level than your session
  holds. Do the same once before you report it: sign out and sign in again, then open the page
  from the sidebar. The sidebar lists only the pages your level can open.

## What Seer unlocks

Seer covers almost everything the panel offers:

| Page | What you do there |
| --- | --- |
| Home | Shortcuts and shard summary |
| Status | Uptime, population, the state of the running shard |
| My NexusUO | Your characters, and the directory other players may appear in |
| Account | Change your own game password |
| Documentation | The in-browser guide articles |
| Commands | The full command reference and the level each command needs |
| **Prototyping Lab** | Creature and item definitions |
| **Spawn Manager** | The spawn map, the node list and the node editor |
| **Quest Engine** | Quest documents and chains |
| **Event Engine** | Event documents and running an event |
| **Tribe Tools** | The opposition table creatures consult |
| **Wanda** | Wanda decoration scenes: upload, place, remove |
| **Journal** | Who changed which piece of content, and when |
| **Shard Feed** | The live console output, in a browser tab |
| **Command Box** | Runs the event and quest commands from the page |

The nine bold entries need more than a plain player's rank, and Documentation and Commands
need GameMaster as well. Seer includes GameMaster and the ranks below it, so all of them
are open to you.

## What Seer does not unlock

- The **account list** (`/accounts`), which needs Owner. You cannot change another account's
  password, change a level or ban an account in game; those need Administrator, and they are
  the operator's to hold. You can change your own password on the **Account** page.
- **Stopping or restarting the shard**, and the world-building commands.
- The **Config** page, at `/config`. It writes the settings files the shard reads at start up,
  so it needs Owner. The page itself says which settings it does not offer.
- Anything in the game client above Seer.

## Four things to know before you build

1. **Everything you save is real.** A spawn node, a quest document and an event document go into
   the live content store. There is no practice copy and no read-only mode.
2. **An event can touch the running world.** Starting one spawns creatures for players who are
   online.
3. **A shard restart does not sign you out.** Your session is saved for the restart. It still
   ends after 12 hours without activity or 7 days after sign-in; nothing you saved is lost.
4. **Two people editing one item can overwrite each other.** If a save is refused because the
   file changed under you, reload the page and re-apply your edit.

## When something looks wrong

Report three things and the operator can find the rest:

- the page you were on,
- what you clicked or typed,
- the time, with your time zone.

The Journal records content saves with the account name, so those three are usually enough.

## Need the internals?

`../Engineering/web-access.md` has the route gates, the session rules, the decisions and what was
and was not verified.
