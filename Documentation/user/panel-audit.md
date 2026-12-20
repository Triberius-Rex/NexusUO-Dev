# Panel action audit

**Who this is for:** the owner and staff who need to know who did what in the web
panel.

## What is now recorded

A line is written to `Saves/Crucible/panel-audit.jsonl` every time somebody:

- signs in, or fails to sign in;
- creates an account on the Create Account page;
- changes their own password from the Account page;
- runs a line in the command box;
- saves a value on the settings page;
- keeps a backup or queues a restore;
- sends a signed-in change without the right page token, which is refused.

Each line says the time (UTC), the account, the address it came from, the route,
whether it worked, and a short description. A failed sign-in records the name
that was typed and the reason, and never the password. A refused registration
or password change records the reason, and never the password. A refused page
token is recorded as `Missing or invalid CSRF token.`; the token itself is never
written down.

The sign-in and Create Account forms have no page token, because they run before
a session exists. They are checked by their origin instead, and a refusal there
(such as a cross-site request) is still recorded.

## What it does not record

- **Page views.** Opening a page is not an action, and the feed alone would fill
  the file.
- **The value you saved into a setting.** Only the file and the key are written,
  because a config file sits beside the Discord token.
- **The old content trail.** Definition, quest and event saves still go to
  `Saves/Crucible/content-audit.jsonl`, which the Journal page reads.

## How to read it

Open `/journal` and look at the **Panel actions** section. It shows the newest
15 rows: when, who, from where, the route, whether it worked, and the short
description. The page refreshes when you press **Refresh**.

The file is one JSON object per line. The last few lines are the newest:

```
tail -3 Saves/Crucible/panel-audit.jsonl
```

When the file reaches 5 MB it is moved to `panel-audit.jsonl.1` and a new file
starts. The older rotated copy is replaced, so only the newest records are
kept. The Journal section and the file reader show both files together.

A line looks like this:

```json
{"at":"2026-12-14T05:53:18Z","actor":"no-such-account","from":"::ffff:127.0.0.1","method":"POST","path":"/api/auth/login","outcome":"refused","summary":"Invalid account or password."}
```

`outcome` is `ok`, `refused` or `failed`.

Need the internals? See
[../Engineering/panel-audit.md](../Engineering/panel-audit.md).
