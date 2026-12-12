# Ghost site client

## Purpose

The NexusUO website (`https://nexusuo.dev`) runs on Ghost, self-hosted behind
Cloudflare. News posts there fall behind the shard work, because writing one
means opening Ghost Admin in a browser and typing it by hand.

`Tools/Ghost/ghost.mjs` lets an assistant on the shard machine read and write
posts over the Ghost Admin API: list what is published, read one, make a draft
from a Markdown file, publish it. It is a tool beside the repository, not part of
the shard: the game server and the website are separate programs, and nothing in
`Server` or `Scripts` calls it.

Ghost 6.78 answered `GET /ghost/api/admin/site/` on 2026-12-12, so the API is
`/ghost/api/admin/` with no version prefix, which is how Ghost 5 and later
address it.

## File map

| Path | Role |
| --- | --- |
| `Tools/Ghost/ghost.mjs` | The whole client: argument parsing, key file read, token signing, the seven commands, the Markdown conversion |
| `Tools/Ghost/README.md` | The operator page: where the key comes from, where it goes, the commands, the limits |
| `Tools/Ghost/posts/2026-12-12-shard-update.html` | The body of the December 2026 update, kept as the file a later `update --file` re-sends |
| `Tools/Ghost/pages/hub.html` | The body of `/hub/` ("NexusUO Ecosystem"), the file `update hub --page --file` re-sends |
| `Tools/Ghost/pages/<slug>.html` | One body per page written through the client, so a later edit is a file change and one `update --page` |
| `Tools/Ghost/theme/index.current.html` | The landing page as the theme serves it today, kept as the before copy |
| `Tools/Ghost/theme/index.new.html` | The refactored landing body, ready to paste into the theme's `index.hbs` |
| `Tools/Ghost/theme/preview.html` | That body in a bare document with the site's own stylesheet, for a local look before it goes live |
| `%USERPROFILE%\.nexusuo\ghost.env` | The Admin API key. Outside the repository on purpose, so git never holds it |

`Tools/` is ignored by git (`.gitignore`), so the client, the page sources and the
theme zips live on this machine only. A fresh clone gets these documents and none
of the tool.

## How it works

### The key

A Ghost **custom integration** carries two keys. The Content API key is read
only over public data; the Admin API key reads and writes drafts, posts, images
and tags, and can delete. Only the Admin key is used here.

The Admin key is `id:secret`, both halves hex. Ghost does not accept it as it
is. Every call signs a JWT: header `{alg:HS256, typ:JWT, kid:<id>}`, payload
`{iat, exp: iat+300, aud:"/admin/"}`, signed with the **hex-decoded** secret,
sent as `Authorization: Ghost <token>`. Signing the hex text instead of its 32
bytes produces a signature Ghost refuses, and it is the usual integration bug;
`_check.mjs` proved the two forms differ before the key existed.

`loadConfig` reads `GHOST_URL`, `GHOST_ADMIN_API_KEY` and `GHOST_API_VERSION`
from the environment first, then from `%USERPROFILE%\.nexusuo\ghost.env`, so a
service can pass them and a person can keep one file. The integration screen
shows an API URL that already ends in `/ghost/api/admin`; that suffix and any
trailing slash are stripped, because the base is built from the site address.

### The request

`request` signs a token per call, sets `Accept-Version`, and reads the answer as
JSON. It uses `redirect: 'manual'`: a redirect costs the `Authorization` header,
so following one silently would turn the next request into an anonymous one and
the caller would read `401` for a key that is fine. A `3xx` is reported with its
`Location` instead. A failure is raised as `Ghost answered <status> to <method>
<path>` plus Ghost's own `errors[].message`, so a wrong scope or a stale
`updated_at` names itself.

`--dry-run` prints the method, the URL and the body and sends nothing. Every
write command takes it. `new` makes a draft unless `--publish` is given.

### The commands

| Command | Endpoint |
| --- | --- |
| `check` | `site/` and `posts/?limit=1&status=all&fields=id`, to prove the key and read the version |
| `list` | `posts/?limit=&status=&order=updated_at desc&fields=...` |
| `get <id\|slug>` | `posts/<id>/` for a 24-hex id, `posts/?filter=slug:...` otherwise |
| `new` | `POST posts/?source=html` |
| `update` | `GET` then `PUT posts/<id>/?source=html`, carrying the `updated_at` it just read |
| `publish` | the same `PUT`, with `status: published` |
| `image` | `POST images/upload/`, multipart field `file` and `purpose=image` |
| `tags` | `GET tags/?limit=all&include=count.posts` |
| `tags rename` | `GET tags/?filter=slug:...`, then `PUT tags/<id>/` with the new name |

`update` and `publish` read the post first on purpose: Ghost refuses a write
without the `updated_at` it last answered with, so a client that invents one
gets a collision error instead of an edit.

`--page` swaps `posts/` for `pages/` on `list`, `get`, `new`, `update` and
`publish`. Ghost's page API has the same shape, so the difference is the
collection in the path and the key in the body, and the page commands share
every other line with the post commands.

A tag has a **name** and a **slug**. The slug is the address, `/tag/<slug>/`,
and the name is what the archive shows as its heading, so a tag created as
`development` reads `development` at the top of its own page. `tags rename`
sends only the name, which leaves the slug alone; the address a hub card points
at therefore survives the rename.

### The Markdown conversion

Ghost takes HTML with `source=html`. A `.md` body is converted by
`markdownToHtml` before it is sent: headings, paragraphs, ordered and unordered
lists, links, images, bold, italic, inline code, fenced code blocks, quotes and
rules. Text is HTML-escaped first, so a stray `<b>` in a post shows as text.
Tables and footnotes are not converted; those go in as HTML in a `.html` file.

## Decisions

- **A client, not a shard feature.** The website belongs to Ghost and runs
  elsewhere. Wiring it into the shard would put a second network client and a
  second secret inside the game process for no game reason, and every change
  would need a rebuild and a restart. A script can change while the shard runs.
- **A custom integration, not an owner account.** A staff account would hand the
  script a person's session and reach the whole admin UI. An integration key
  reaches posts and images, is named on the Integrations screen, and is revoked
  there in one click.
- **The Admin key, not the Content key.** The Content key reads public posts and
  nothing else, which cannot make a draft.
- **The key outside the repository.** Same rule as `Config/Agent.token` and
  `Config/Discord.token`: `Tools/` is tracked, so a key beside the script would
  be committed on the first `git add`. It lives in the user profile instead,
  which also keeps it out of a clone, a backup of the tree and this chat.
- **Sign per call, not once.** Ghost caps a token at five minutes, so a client
  that signs once and waits fails in the middle of a session. Signing costs one
  HMAC and no round trip.
- **Draft is the default.** The Admin key can delete posts. `new` writes a draft
  unless `--publish` is asked for, so a mistyped command cannot reach a live
  page. `publish` is its own command, and `publish` on an already published post
  changes nothing.
- **No delete.** Deleting stays in Ghost Admin, where a person sees the post and
  a confirm. It is the one write that a typo must never reach.
- **No version prefix in the URL.** Ghost 5 and later answer `Accept-Version`
  instead, so the base stays `.../ghost/api/admin/` and the version travels in a
  header, defaulting to `v6.0`.
- **Bun, no dependencies.** The machine already runs Bun for other scripts, and
  the client is `node:crypto` plus `fetch`. An npm tree for five calls would be
  more to install than to write.

## Verification

2026-12-12, local checks before the key existed. `Tools/Ghost/_check.mjs` ran 17
checks with a fake key and all passed: three token parts; header `HS256`, `JWT`
and the key id; audience `/admin/` with a 300 second life; the signature
recomputed from the hex-decoded secret matching; the same secret as hex text
producing a different signature; four malformed keys refused; the Markdown
cases (heading, paragraph with bold and link, `ul`, `ol`, fenced code with
escapes, quote, rule, image); `--help`; the missing-key error and its exit code
1; `--dry-run` printing a `POST .../posts/?source=html` with `"status": "draft"`
and the tags; an unknown command refused. The test files were deleted after the
run.

2026-12-12, against the live site with the real key:

- `check` read

  ```
  site     NexusUO  https://nexusuo.dev/
  version  6.78
  api      v6.78 (asked v6.0)
  posts    2 in total
  ```

  so the key signs, the token is accepted, and the site runs Ghost 6.78.
- `list --limit 25` read both posts, `published`, ids
  `6b04b142b1ee0d000144386d` and `6afce62c644c9c00012f67b6`, dated 2026-11-23
  and 2026-11-20 with their slugs. At that moment there were no drafts.
- Public check before the key: `https://nexusuo.dev/` answered `200` from
  Cloudflare with `<meta name="generator" content="Ghost 6.78">`, and `/ghost/`
  answered `200`.

- **The first write, a draft:** `new --file
  Tools/Ghost/posts/2026-12-12-shard-update.html --title "NexusUO Shard
  Development Update, December 2026" --tags development,shard` answered
  `Created draft.` with slug `nexusuo-shard-development-update-december-2026`
  and id `6b1d183cb1ee0d00014439be`. `list` then showed three posts with that
  one as `draft`, so the key is accepted for a write and not only for a read.
  `get` returned the body with one blank line before and one after the HTML
  card, which is how Ghost stores a card: the 8,488 bytes of the file came back
  as 8,490, with no other difference.

- **The first edit:** after a wording change in the post, `update
  6b1d183cb1ee0d00014439be --file
  Tools/Ghost/posts/2026-12-12-shard-update.html` answered `Updated.` and moved
  the `updated` stamp to `2026-12-12T09:50:21Z`. `get` then returned 8,602
  bytes for an 8,600 byte file, the same two card blank lines and no other
  difference, so a `PUT` carrying the `updated_at` it just read is accepted.

- **The first live page edit:** `update hub --page --file
  Tools/Ghost/pages/hub.html` after a Development Notes card joined the Project
  Status grid answered `Updated.` and moved the page stamp to
  `2026-12-12T09:53:24Z`. `GET https://nexusuo.dev/hub/` then answered `200` with
  17,490 bytes against 17,062 before, holding `Development Notes`, its
  `Read Development Notes` action and the link
  `https://nexusuo.dev/tag/development/`. The card count in the page rose from 11
  to 12. So a published page can be rewritten through the client, which is the
  write with no draft to fall back on.

- **A tag rename:** `tags` read four tags - `development` with 1 post, `news`
  with 0, `release` with 2 and `shard` with 1. `tags rename development
  Development` answered `Renamed "development" to "Development".` and `GET
  https://nexusuo.dev/tag/development/` then answered `200` with
  `<title>Development - NexusUO</title>` and `<h2>Development</h2>`, at the same
  address and under the same `Archive` label. The one post on the tag was listed
  under the new heading.

- **Eight drafts, 2026-12-12:** `new --page` created `Trees and Leaves`
  (`/trees-and-leaves/`), `Creatures and Items` (`/creatures-and-items/`),
  `Spawn Design` (`/spawn-design/`), `Events` (`/events/`), `Quests`
  (`/quests/`), `Content Safety` (`/content-safety/`), `Running a Shard`
  (`/running-a-shard/`) and `The Shard` (`/the-shard/`), one call each, and
  `list --page --status draft` returned all eight under those slugs. Ghost
  changed none of them. Each body follows the `hub-container` shape the site
  already uses, and each was read and corrected for claims the shard does not
  support before it was sent. Nothing is public: no browser has rendered any of
  the eight, and no card on `/hub/` points at them yet.

- **The landing page, 2026-12-12:** `https://nexusuo.dev/` is served by the
  theme, not by a page. Its body holds `<main>`, `product-name`, the two shape
  divs and no Ghost card, and the site's own `nexusuo.css` carries both the
  landing classes and the `hub-*` classes, so a landing section can reuse the
  hub grid without a new stylesheet. `GET /ghost/api/admin/themes/` answered
  `403 NoPermissionError`, so an integration key cannot read or write a theme;
  the refactor was therefore prepared and previewed, not deployed. In the
  preview at 1440 pixels the ecosystem row is two columns and both card rows
  are four, and at 390 pixels every row is one column with no sideways scroll
  from the content; the only overflow is the existing blurred `shape` circles,
  which `overflow-x:hidden` on `body` already hides on the live site.

- **Published by the owner, 2026-12-12:** all eight pages were published from
  Ghost Admin, and each one answers `200` with 16.8 to 17.8 kB of HTML. One
  `update hub --page` then added two sections to `/hub/`, **Creator Tools** with
  five cards and **Inside The Shard** with three. The live page went from 17,490
  to 22,212 bytes, holding 20 `hub-card` links, and every new card points at a
  page that answers `200`.

- **The theme zip, 2026-12-12:** the owner downloaded `nexusuo-theme.zip`
  (8,157 bytes, 12 entries, `package.json` name `nexusuo-theme`) into
  `Tools/Ghost/theme/`, and `bash Tools/Ghost/theme/patch.sh` wrote
  `nexusuo-theme-20261212-0529.zip` (8,363 bytes, 9 files). `index.hbs` went
  from 2,270 to 8,813 bytes, with `{{!< default}}` still first and `</main>`
  still closing the page. `unzip -p` confirmed the new body, the four creator
  links and the absence of the old typo. The new zip drops the empty folders
  `assets/` and `assets/js/` and holds every file the old one did. It has not
  been uploaded, so `/` is still the old landing.

**Not verified:** the client has not published or deleted anything. The post
went live from Ghost Admin at `updated 2026-12-12T09:55:32Z`, after the client
had left it as a draft, so `publish` has run only under `--dry-run`. An image
upload has never been sent; a `401` from a revoked key, the `3xx` redirect guard,
the `--env` override, a body read from standard input and the collision error
from a stale `updated_at` were coded and not exercised. The Markdown converter
was proven on the sample only, and tables are not converted at all. No browser
opened the post or its archive, so the layout of both is unverified: only the
HTML was read.

## Gaps and next step

- No delete, no scheduled publish, no unpublish, no members, newsletters, tiers,
  redirects or webhooks.
- A post is written by hand: HTML for the site's `hub-*` card layout, or
  Markdown for plain text. There is no link from the shard's own changelog
  (`Documentation/`) to a post, so the decision to write one is still manual.
- A webhook could announce a published post in Discord or in game. That needs a
  route on the shard and a webhook on the integration, and it is not started.
- A tag archive exists only while a published post carries the tag, so the hub
  card for Development Notes pointed at a `404` from the moment it was added
  until the post went live. The card and the post have to arrive together.
- The site's tag names are not consistent: `release` and `shard` are lower case,
  `news` is `News`. The archive heading is the name, so each archive reads the
  way its name was typed.
- A theme cannot be changed through the integration. A new landing page needs
  the theme zip from Ghost Admin, an edit to `index.hbs`, and an upload, or a
  signed-in browser session; the key alone reaches content only.
- A page and its link still have to arrive together. The eight pages were
  published before their hub cards were added, and `/hub/` had no route to them
  until then. The tag archive and the Development Notes card forced the same
  order twice already.
- `/` still runs the old body, so the four creator cards in `index.new.html`,
  which now point at the published pages, are not live. The patch script is
  tested only on the theme zip and never on Ghost's own upload check, so a
  theme that Ghost refuses would be the first sign of a problem.
- Next step, theme: upload `nexusuo-theme-20261212-0529.zip` in Settings,
  Design, Change theme, then open `/` on a phone and a desktop and check the
  four creator cards reach their pages.
- Next step: review the eight drafts in Ghost Admin, publish the ones that
  pass, then add their cards to `/hub/` in one `update hub --page` edit. After
  that, open the post and its archive in a browser on a phone and on a desktop,
  and upload one image, which is the last write the client has never sent.
