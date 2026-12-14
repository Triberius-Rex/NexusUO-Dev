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

If the file cannot be read, the start up prints one line and everybody signs in
again. Nothing else changes: the panel works as it did before.

## A demotion or a ban takes effect at the next restart

The panel reads your access level from the account at the next start, not from
the saved session. So if you drop an account's rank, or ban it, its open session
ends at the next restart rather than keeping the old rank until the week is up.

## What to check after a restart

The boot log prints one line when sessions came back:

```
KestrelHost: 2 web session(s) restored from .../Saves/Crucible/web-sessions.json.
```

No line means nobody had a session to restore, which is normal after a quiet
night.

Need the internals? See
[../Engineering/web-security.md](../Engineering/web-security.md).
