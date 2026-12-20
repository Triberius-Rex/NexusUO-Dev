# Tribe Tools

**Who this is for:** staff who decide which creature groups fight which. Players
never see this page - they only meet the result.

## What it is and where it lives

Tribes are the opposition table behind creature hostility. The shard reads it
from `Data/Tribes.json`, and **Tribe Tools** is the web page that edits that
file, checks it the way the shard will, and reloads the shard's view on save.

- URL: `/tribe-tools` on the web UI, also in the sidebar under **Creation**.
- Sign in with a game account holding **Seer** or above. Below that the page and
  its API answer `403`, and the sidebar link is hidden.
- The rank is deliberate: one save changes hostility for every creature in the
  world. It sits with the other content builders, not with player pages.

## The file it edits

```json
{
  "version": 1,
  "groups": [
    { "name": "Orcs", "notes": "Greenskin camp",
      "enemies": ["Savages", "Player"] }
  ]
}
```

Two things surprise people. **Hostility is mutual**: naming Y as an enemy of X
also makes X an enemy of Y. And a **group that is named but never defined** is
created on save, because the shard invents one anyway - better to see it.

## The page

- **Groups** - filterable list. Each row shows the group name, who it fights and
  how many enemies it has. Pick one to edit it.
- **Compiled tribes with no group** - creature tribes the shard already knows
  that the file does not name yet, offered as one-click additions. This is how
  you give an existing tribe type a group entry.
- **Editor** - group name, notes, and enemies as chips you add from the input
  and remove with the chip's cross.
- **Used by** - the encyclopedia definitions whose override or creature tribe
  refers to this group. Read-only, and the only membership information the page
  can offer: it cannot tell you which creature *classes* use a group.
- **File preview** - what Save will write, minus the reverse entries the server
  fills in for you.
- **Save Data/Tribes.json** - replaces the whole file. There is no partial
  apply.
- **Reload from disk** - throws away your browser copy and pulls the file again.
  It asks before discarding unsaved edits.
- **History** - lists the kept versions of `Data/Tribes.json` with their time,
  revision and size. **Restore** re-applies a chosen version through the same
  save path; the version in use is kept in history before it is replaced.

## Doing a change

1. Open `/tribe-tools` and find the group, or start a new one.
2. Set the **group name**, optional **notes** (up to 400 characters), and add
   each enemy.
3. Read the **file preview**. It is the sorted file Save will write, without the
   reverse entries the server fills in for every pairing.
4. Press **Save Data/Tribes.json**. The server trims names, drops empty and
   self enemies, folds groups that differ only in case, creates missing groups,
   writes hostility both ways, sorts groups and enemies, writes the file, then
   reloads the registry.
5. Check it in game: `[TribeList` lists the groups and who each fights;
   `[TribeSet <group>` on a creature applies a group for testing.

## What refuses a save

These are errors: nothing is written and the file stays as it was.

- A group with no name.
- An unusable name: it must start with a letter, then letters, digits, spaces,
  apostrophes, hyphens or underscores, up to 32 characters.
- More than 64 groups, or more than 32 enemies on one group.
- Notes over 400 characters.
- A group listing itself as an enemy.
- The reserved names `clear` and `none` - both already mean something else to
  the shard.

These are warnings: the save goes through.

- A group that fights nobody.
- A group no definition names yet.
- An enemy that is not a group yet; it gets created.

## What a save changes on a live shard

Immediately, for every creature that takes its tribe from the file: definition
overrides, the `creature.tribe` node and anything set with `[TribeSet`. There is no
restart and no staged rollout - the file the tool just wrote is the file the
shard uses. One save can flip hostility across the whole world, which is why the
page needs Seer.

## The safe procedure

1. **One editor at a time.** The page sends the revision it loaded and a save
   from a stale tab is refused with `409` and the current revision - reload and
   redo the edit rather than forcing it through.
2. **Read the preview before Save.** It is the cheapest way to see what
   normalisation will do to a name or an enemy.
3. **Check in game, not just on the page.** `[TribeList` is the authority.
4. **Keep the previous file.** The previous version is copied to
   `Saves/Crucible/history/tribe/tribes/` before every write; there is no in-page
   undo, so that copy is your rollback.
5. **Renaming is not global.** Renaming a group rewrites the enemies of other
   groups, but a definition's override or a spawn node that names the old group
   keeps naming it, and that becomes an empty group. Grep the encyclopedia and
   spawn data after a rename.
6. **Hand edits race the page.** A save overwrites the file; a hand edit made
   between loading the page and pressing Save is lost without a warning.

## Known limits

- Membership shows **definitions only**, never creature classes - a class declares
  its tribe in code, so the file cannot list it.
- Every save is recorded in the journal at `/journal` under the `tribe` kind,
  and that page needs GameMaster. The page's **History** button lists the kept
  versions and restores one through the same save route; the copies stay under
  `Saves/Crucible/history/tribe/tribes/`.
- The compiled tribe vocabulary is fixed at eight named tribes plus `None`. A brand-new group is
  reachable only through an override or `[TribeSet` until it is used that way.
- The page is not reachable from the Prototyping Lab; it is its own page.

Need the internals? `../Engineering/tribe-tools.md` covers the routes, the
revision token and the normalise/validate order, and
`../Engineering/tribes.md` covers how the shard reads a group at runtime.
