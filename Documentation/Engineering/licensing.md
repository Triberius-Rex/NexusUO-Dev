# Licensing

## Purpose

The repository describes itself as GPL, but "GPL" is three different things across this tree:
relicensed v2 code, v3 code, and files with no header at all. This document records what is
actually in the tree, where the unlabelled content came from, and which questions are still open.

## File map

| Path | What it is |
| --- | --- |
| `LICENSE` | GPL v2 text (339 lines) — the license the tree is distributed under, matching upstream TrueUO |
| `README.md` | The public statement: GPL-2.0, plus what is not covered |
| `Server/**`, `Scripts/**` | The copyrighted work — see the matrix below |
| `Spawns/*.xml` | Spawn databases, provenance traced below |

## What is in the tree

Counted with `grep -rl 'GNU General Public License' --include='*.cs' Server Scripts`:

| Origin | Files | Header says |
| --- | --- | --- |
| RunUO-era gumps (`Server/Gumps/*`) | 20 | GPL **v2 or later** |
| ModernUO (`Server/HashUtility.cs`, `Server/Logging/{ILogger,LogFactory,SerilogLogger}.cs`, `Server/Timer/{Timer,Timer.DelayCall,Timer.DelayStateCall,Timer.TimerWheel}.cs`) | 8 | GPL **v3 or later** |
| Everything else | ~6,250 | no header; covered by the root `LICENSE` |

## Upstream: what TrueUO licenses

Checked against `github.com/TrueUO/TrueUO` on 2026-12-08. It is public, actively pushed (last push
2026-12-06), and GitHub reports its license as **GPL-2.0**. The `LICENSE` file is the standard
GPL v2 text; the only "or any later version" wording in it is inside the *appendix* boilerplate
("How to Apply These Terms to Your New Programs"), which is a template, not a grant for the
program. TrueUO's own source files carry no license header at all.

Consequence: **TrueUO-derived files are GPL v2 only.** The 20 RunUO gumps are the exception — their
headers say "or later" — but the ~6,250 unheadered files are v2, full stop.

### TrueUO ships the ModernUO components itself

Verified against `TrueUO/TrueUO@master` on 2026-12-08:

- `Server/Timer/{Timer,Timer.DelayCall,Timer.DelayStateCall,Timer.TimerWheel}.cs`,
  `Server/Logging/{ILogger,LogFactory,SerilogLogger}.cs` and `Server/HashUtility.cs` all carry the
  **ModernUO** banner — "Copyright 2019-2024 - ModernUO Development Team" on the timer files,
  2019-2023 on the rest. TrueUO took ModernUO's timer wheel and logging wholesale.
- Seven of the eight are **byte-identical** to TrueUO's copies. The eighth, `Timer.TimerWheel.cs`,
  differs by exactly one comment line: TrueUO's reads "Seemed to fix an issue on TrueUO with world
  saves and timers", ours reads "on NexusUO" — the import renamed the project. The file itself is
  untouched by us: `git diff edebd10 -- Server/Timer/Timer.TimerWheel.cs` is empty.

So the v2/v3 mix is **inherited, not introduced here.** Every one of those files arrived with the
engine import, and NexusUO's posture now matches the upstream it came from: a GPL-2.0 `LICENSE`
sitting next to GPL-3.0-or-later ModernUO files.

### The conflict, and why it is still open

GPL v2 and v3 are not interchangeable in one distribution, so neither label is fully honest about
this tree:

- **v2** does not cover the eight ModernUO files;
- **v3** does not cover the TrueUO-derived bulk, whose authors never granted "or later".

Matching upstream is therefore the *least wrong* position rather than a correct one: TrueUO has the
same inconsistency, so NexusUO is no worse than the tree it forked — but inheriting a problem does
not solve it. The realistic paths remain:

1. **Ask.** TrueUO is active and is the party that adopted the timer wheel; a v2-or-later grant, or
   their own statement of how they treat the mix, settles it and keeps the component.
2. **Replace the eight files** with v2-compatible equivalents. The timer wheel is the hard one —
   every spawn and AI timer depends on it.

Recorded state: `LICENSE` was switched to GPL v3 earlier on 2026-12-08 on the assumption that
upstream allowed later versions. That assumption was wrong, and it has been reverted to v2. The
repository now states what the bulk of its code actually permits, and the ModernUO dependency is
recorded here as an inherited blocker rather than papered over with a license file.

**Rejected alternative:** shipping as v3 anyway and hoping nobody asks. It would put the public tree
out of compliance with the engine it is built on, which is the one claim this project cannot afford
to get wrong.

## Spawn data: where `Spawns/*.xml` came from

`Spawns/AccurateSpawn.xml` was the only file in the tree with no recorded origin. The owner has
since said what it is: an export of this shard's own spawn data, started from the stock
XMLSpawners spawn set, edited by hand and written out as a single file. So there is no upstream
file to match and no single author to credit for it. The rest of the directory is settled.

### The other 20 files are ServUO's

`Spawns/WrongRevamped.xml` is **byte-identical** to
`github.com/ServUO/ServUO/pub57/RevampedSpawns/WrongRevamped.xml` (md5 `749351bb…`), and every other
file name in the directory matches ServUO's `Spawns/` or `RevampedSpawns/` listing: `felucca`,
`trammel`, `ilshenar`, `malas`, `tokuno`, `termur`, `solenhives`, `Eodon`, `GravewaterLake`,
`TheExodusEncounterQuest`, `TreasuresOfKotl`, `twistedweald`, `underworld`, `doom`,
`BlackthornDungeonAgent`, `BlackthornDungeonCreature`, `DespiseRevamped`, `ShameRevamped`,
`WrongRevamped`, `Destard`. They are covered by ServUO's GPL-2.0 repository license. Some differ
from the current `pub57` bytes (`trammel.xml`, `termar.xml`, `tokuno.xml` all differ), which means
they were taken from an older snapshot — that is normal for spawn data and does not change the
license, but it does mean they are not the newest revision.

### `AccurateSpawn.xml` is not in either upstream repo

| Check | Result |
| --- | --- |
| In ServUO git history (`commits?path=Spawns/AccurateSpawn.xml`) | **no commits** |
| Any path containing "accurate" in ServUO `pub57` tree | **none** |
| Any path containing "accurate" in TrueUO `master` tree | **none** |
| `Spawns/` in our tree | not covered by the byte-match that identified the others |

So it did not arrive with either engine checkout, and it never could: the file is an export of
the shard's own spawn data, so it is **expected** not to match anything upstream. It began as the
stock XMLSpawner set (the ArteGordon lineage) and took hand edits after that.

### What the file is

| Property | Value |
| --- | --- |
| Size | 10,111,435 bytes (9.7 MB), 261,017 lines |
| md5 | `dfcfa3f3a684b814c79512741dfa5397` |
| Format | XMLSpawner2 (`<Spawns><Points>…`), the ArteGordon lineage |
| Spawners | **6,366** |
| Per facet | Felucca 2,309 · Trammel 2,591 · Ilshenar 516 · Malas 292 · Tokuno 476 · TerMur 182 |
| First spawner | `Wrong#7`, Trammel 5716,553, GUID `1bd52b50-c0a0-4145-8aa6-08495450e50c` |
| Comments / credits inside | **none** — no header, no author, no generation marker |

`Wrong#0`…`Wrong#7` are the Wrong dungeon's spawners, not an author's tag, so the names carry no
signature. The TerMur coverage dates the content to the Stygian Abyss era or later.

### Shortlist (retired)

These were the candidates for an upstream original, found before the owner stated the origin.
The question they were meant to answer is closed: the file is an export, not a release.

- **Ravenwolfe, "OSI Spawn (Mostly accurate) - XML"**, ServUO resources #118, 11 Feb 2014 — "a
  (mostly) accurate OSI spawn map for all maps including TerMur". The description matches the shape
  of the file exactly, and it is the only pre-2016 release that covers all six facets.
- **"Accurate XML Spawns", 2016** — referenced in a 2020 ServUO thread as "a release called
  'Accurate XML Spawns' dating back to 2016". No resource page was found for it.

Neither could be downloaded anonymously: the ServUO resource requires an account ("No permission to
download" for guests), so the comparison could not be completed here.

### What the four commands are for now

They detect drift, not an author. Run them when a save seems to have changed the spawn set:

```bash
md5sum AccurateSpawn.xml            # ours: dfcfa3f3a684b814c79512741dfa5397
wc -c AccurateSpawn.xml             # ours: 10111435
sed -n '1,6p' AccurateSpawn.xml     # ours: Wrong#7 / Trammel / <X>5716</X> / <Y>553</Y>
grep -c '<UniqueId>' AccurateSpawn.xml  # ours: 6366
```

A match against this record means the file has not changed since 2026-12-08. A difference means
it has: re-export the spawn data and update the numbers here.

## What the license does not cover

- **Ultima Online client data.** Maps, art, sounds and the client itself are Electronic Arts'
  property and are not distributed here. `DataPath.cs` locates *your* installation; a clone without
  one will not start.
- **`Spawns/AccurateSpawn.xml`.** The shard's own spawn data, exported from the stock XMLSpawner
  set after hand edits. It is content, not code: the entries it derives from are the ArteGordon
  XMLSpawner2 set, and spawn XML carries no license text of its own. Do not credit a release
  author for the file as a whole.
- **`Spawns/all_spawns.json` and `Encyclopedia/*.json`.** Git-ignored by design: shard content,
  not repository content.
- **`Scripts/Services/UltimaStore/*`.** ServUO-lineage store system; `ReadMe.txt` is operational
  documentation with no license statement. No header, so it inherits the repository license, but
  the original author should be credited.
- **`Scripts/Services/UltimaStore/minijsonparser.cs`.** NexusUO's own code, written for the
  UltimaStore service — no third-party notice is owed. The `MiniJson` class name echoes a
  well-known MIT-licensed library of that name, which is why an earlier version of this document
  flagged it as stripped attribution. That inference was wrong: a similar file name is not
  provenance. The file is a 116-line recursive-descent reader over `_json`/`_index` and shares no
  classes or structure with that library.
- **`Scripts/Custom/HeritageSovereign.cs`.** Credits "reworked elements from the Heritage Sovereign
  System by Dan Tasar at TrueUO.com" in its first line. The system was published by its author in
  the ServUO resources repository (project owner, 2026-12-08); no separate license text travels
  with it. The credit line is load-bearing — keep it if the file is ever split up, moved or
  republished, and do not relicense the borrowed elements as if they were NexusUO's own.

## Verification status

- **Checked by inspection**, 2026-12-08: every `.cs` file's license header enumerated; the two
  header variants counted (20 v2-or-later, 8 v3-or-later); `LICENSE` restored to the v2 text.
- **Checked against upstream**, same day: `TrueUO/TrueUO` is public with GitHub reporting GPL-2.0 and
  a standard v2 `LICENSE`; `ServUO/ServUO` is public with GPL-2.0, and its `Spawns/` and
  `RevampedSpawns/` listings match our file names.
- **Proven by checksum, same day:** the eight ModernUO files came from TrueUO — seven are
  byte-identical to `TrueUO/TrueUO@master`, and the eighth differs only in the project name inside
  one comment. TrueUO's copies carry the same ModernUO banners.
- **Proven by checksum:** `WrongRevamped.xml` matches ServUO byte-for-byte. **Settled by the
  owner, 2026-12-08:** `AccurateSpawn.xml` is an export of the shard's own spawn data, derived
  from the stock XMLSpawners set plus hand edits, so a checksum match was never available. The
  shortlist above was inference from format, coverage and naming, and it is retired.
- **Corrected by the author, same day:** `minijsonparser.cs` had been recorded here as MIT MiniJSON
  with its header stripped. It is NexusUO's own parser; nothing in the file supported the claim.
  `HeritageSovereign.cs` had been marked "permission is not recorded"; it was published in the
  ServUO resources repository. Where a file does not state its own provenance, this document asks
  rather than inferring from a name.
- **Reverted, same day:** the GPL v3 swap described above, after the TrueUO check.
- **No legal review.** This is an engineering inventory, not advice.

## Gaps and next step

1. Resolve the ModernUO v3 files: ask TrueUO for a v2-or-later grant, or replace the timer, logging
   and hashing components.
2. `Spawns/AccurateSpawn.xml` needs no identification. Keep the four-command check above as a
   drift check: it tells you whether the file changed since this record.
3. Credit the UltimaStore author if it also came from ServUO resources.
4. Optionally add SPDX identifiers to new files so the next inventory is a grep.
5. `Scripts/Services/UltimaStore/UltimaStoreGump.cs.bk` is a committed backup file — 955 lines of
   dead code, no license problem.
6. `minijsonparser.cs` is referenced by nothing in the tree. Wire it back into the loader or delete
   it. If it is wired back in, note what it does not do: strings are read to the next `"` with no
   `\` escapes or `\uXXXX`, numbers accept only digits, `.` and `-` (no exponent) and are parsed
   with `double.Parse` on the current culture, and truncated input throws
   `IndexOutOfRangeException`.
