# Web security headers and sessions

**Who this is for:** anyone who signs in to the web panel, and the operator who
restarts the shard.

## The panel cannot be put in another site's frame

Every answer from the panel now says two things to the browser: do not let
another site frame this page, and load nothing from outside this shard. A page an
attacker draws around the panel is refused, so a click on `/config` or `/console`
is always a click on our own page.

You do not have to do anything. If a page ever shows a blank box where a picture
or a table should be, the browser refused something the page asked for, and the
answer is a line in the page's policy rather than a setting you can change.

## A restart no longer signs you out

Before, every rebuild ended every staff member's session, and everybody signed in
again. Now the panel writes each session to
`Saves/Crucible/web-sessions.json` and reads it back at start up, so a restart
leaves you signed in.

- It writes a **fingerprint** of your session, never the session itself. A copy of
  that file cannot be used to sign in as you.
- A session still ends after **12 hours without a request**.
- A session also ends **7 days after you signed in**, however much you use it.
  Signing in again starts a new one.
- The session file keeps at most **128 sessions**. If it is ever full, the
  sessions closest to expiry end first, and those people sign in again.

If the file cannot be read, the start up prints one line and everybody signs in
again. Nothing else changes: the panel works as it did before.

## A demotion or a ban takes effect at the next restart

The panel reads your access level from the account at the next start, not from
the saved session. So if you drop an account's rank, or ban it, its open session
ends at the next restart rather than keeping the old rank until the week is up.

## Another site cannot forge a save from your browser

Every page you open after signing in carries a secret token for your session.
The page adds that token to each save, restore, command, backup, sign-out and
password change it sends. A page on another site does not know the token, so the
panel refuses its request. A refused request changes nothing and gets a line in
the panel audit.

If a page says **The CSRF token is missing or stale. Reload the page and try
again.**, reload the page and send the action again. If a page still refuses after
a reload, sign out and sign in again.

The sign-in form and the Create Account form do not carry a token, because they
run before you have a session. Instead, the panel refuses a sign-in or Create
Account request that comes from another site, and writes a line in the panel
audit.

## An Owner can end every session for one account

An Owner can end every web session for a named account in one step. Open
**Accounts** in the sidebar under **Operations** (or `/accounts`), find the
account, and select **Sign out everywhere**. The page says how many web sessions
ended, and the panel audit gets one line. A character that is in the game stays
connected. A lower rank does not see the page and gets a refusal from the route
behind it.

## What to check after a restart

The boot log prints one line when sessions came back:

```
KestrelHost: 2 web session(s) restored from .../Saves/Crucible/web-sessions.json.
```

No line means nobody had a session to restore, which is normal after a quiet
night.

Need the internals? See
[../Engineering/web-security.md](../Engineering/web-security.md).
