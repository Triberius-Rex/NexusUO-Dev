# Licensing

## Purpose

The repository is published under GPL v3, but its files do not all carry the same grant: 8 say
v3-or-later, 20 say v2-or-later, and about 6,403 carry no header at all. This document records what
is actually in the tree, where the unlabelled content came from, why v3 is the label that covers
it, and which questions are still open.

## File map

| Path | What it is |
| --- | --- |
| `LICENSE` | GPL v3 text (674 lines), downloaded from gnu.org on 2026-12-09; its appendix names NexusUO and grants "version 3 … or any later version" |
| `README.md` | The public statement: GPL-3.0, the reason for the bump, plus what is not covered |
| `Server/**`, `Scripts/**` | The copyrighted work — see the matrix below |
| `Spawns/*.xml` | Spawn databases, provenance traced below |

## What is in the tree

Counted with `grep -rl 'GNU General Public License' --include='*.cs' Server Scripts`:

| Origin | Files | Header says |
| --- | --- | --- |
| RunUO-era gumps (`Server/Gumps/*`) | 20 | GPL **v2 or later** |
| ModernUO (`Server/HashUtility.cs`, `Server/Logging/{ILogger,LogFactory,SerilogLogger}.cs`, `Server/Timer/{Timer,Timer.DelayCall,Timer.DelayStateCall,Timer.TimerWheel}.cs`) | 8 | GPL **v3 or later** |
| Everything else | 6,403 | no header; takes the v2-or-later notice TrueUO shipped |

## Upstream: what TrueUO licenses

Checked against `github.com/TrueUO/TrueUO` on 2026-12-09 (`7827f45`). It is public, actively pushed,
and GitHub reports its license as **GPL-2.0**. The `LICENSE` file is the standard GPL v2 text, 339
lines, byte-identical to ours. Its appendix ("How to Apply These Terms to Your New Programs") is
not left as a blank template: it names "TrueUO Repository / Copyright (C) 2021 TrueUO" and carries
the notice "either version 2 of the License, or (at your option) any later version".

TrueUO's source files are not all unheadered either. 28 `.cs` files carry a GPL header:

| Header in TrueUO | Files |
| --- | --- |
| "version 2 … or any later version" (`Server/Gumps/*`) | 20 |
| "version 3 … or any later version" (the ModernUO files) | 8 |
| no header | ~6,070 |

Consequence: the unheadered bulk does **not** default to v2 only. Two things point the other way:

- **The notice that shipped with it.** A file with no header takes the terms of the `LICENSE` beside
  it, and the `LICENSE` TrueUO shipped at `7827f45` — the v2 file we carried until 2026-12-09 —
  carries the notice "TrueUO Repository / Copyright (C) 2021 TrueUO … version 2 … or (at your
  option) any later version".
- **GPL v2 §9 says it directly:** "If the Program does not specify a version number of this
  License, you may choose any version ever published by the Free Software Foundation."

The 20 RunUO gump headers say the same thing, so the whole TrueUO-derived tree reads as **v2 or
later**. The weak point is where the notice sits: the appendix is the section the Free Software
Foundation describes as instructions for authors, not license terms. If a reader refuses it as a
grant, the unheadered bulk falls back to the v2 text alone.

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
engine import. Upstream still ships a GPL-2.0 `LICENSE` next to GPL-3.0-or-later ModernUO files;
NexusUO now ships a GPL-3.0 `LICENSE`, which covers them.

### Why v3

GPL v2 and v3 are not interchangeable in one distribution. Read against the files, one label covers
everything and one does not:

- **v2 alone** does not cover the eight ModernUO files, which are v3-or-later;
- **v3** covers all three groups: the eight ModernUO files are v3-or-later, the 20 gumps are
  v2-or-later, and the unheadered bulk takes the v2-or-later notice TrueUO shipped.

**Decided by the owner, 2026-12-09: the tree is published as GPL v3.** `LICENSE` now holds the FSF
v3 text, and its appendix names NexusUO and grants "version 3 … or any later version". The reason
is the one above: v3 is the only label that covers all three groups, and a v2-only release left the
eight ModernUO files uncovered. The file headers were not touched — they are grants from their
authors and they already permit v3.

The decision rests on the appendix notice being a grant. If a reader refuses it, the unheadered
bulk is v2 only, and then no single label covers the tree. That is why the ask below is still
open: one sentence from TrueUO — "our code is v2 or later" — removes the doubt.

History: `LICENSE` was switched to GPL v3 on 2026-12-08 on the assumption that upstream allowed
later versions, then reverted to v2 the same day, because that assumption had not been checked.
The check on 2026-12-09 found the assumption was right after all — upstream's notice says "or any
later version", and GPL v2 §9 gives the recipient that choice when no version is specified — so
the bump was made again, this time with the reason written down in `README.md` and here.

**Rejected alternative:** staying at v2. It leaves the eight ModernUO files uncovered, which is
the one claim this project cannot afford to get wrong. **Also rejected:** bumping the label with no
statement of why, which claims more than the files say and settles nothing.

## Spawn data: where `Spawns/*.xml` came from

`Spawns/AccurateSpawn.xml` was the only file in the tree with no recorded origin. The owner has
since said what it is: an export of this shard's own spawn data, started from the stock
XMLSpawners spawn set, edited by hand and written out as a single file. So there is no upstream
file to match and no single author to credit for it. `Spawns/OverlandRegs.xml` has no upstream match
either: it is not in ServUO `pub57` under `Spawns/` or `RevampedSpawns/`, and not in
TrueUO, so its origin is unrecorded. `Spawns/AccurateSpawn.rar` sits beside it, added
in the 2026-12-11 commit. The other twenty files are settled.

### The other 20 files are ServUO's

`Spawns/WrongRevamped.xml` is **byte-identical** to
`github.com/ServUO/ServUO/pub57/RevampedSpawns/WrongRevamped.xml` (md5 `749351bb…`), and every other
file name in the directory matches ServUO's `Spawns/` or `RevampedSpawns/` listing: `felucca`,
`trammel`, `ilshenar`, `malas`, `tokuno`, `termur`, `solenhives`, `Eodon`, `GravewaterLake`,
`TheExodusEncounterQuest`, `TreasuresOfKotl`, `twistedweald`, `underworld`, `doom`,
`BlackthornDungeonAgent`, `BlackthornDungeonCreature`, `DespiseRevamped`, `ShameRevamped`,
`WrongRevamped`, `Destard`. They are covered by ServUO's GPL-2.0 repository license. Some differ
from the current `pub57` bytes (`trammel.xml`, `termur.xml`, `tokuno.xml` all differ), which means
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
- **`Scripts/Services/UltimaStore/*`.** A partial rewrite of TrueUO's stock Ultima Store, not the
  stock files themselves. The NexusUO work is the owner's own: the JSON catalog that replaced the
  hard-coded registration table, the constructor mapping behind it, the gump changes and
  `PromoCodeSystem.cs`. It was published by the owner on ServUO as "Ultima Store Easy Edit
  Edition" (21 June 2026). What remains of the stock service (`StoreEntry`, `SystemConfig`,
  `PlayerProfile`, the gump layout and the constructor bodies) came from TrueUO under the terms
  recorded above, and `SystemConfig.cs`, `PlayerProfile.cs` and `ReadMe.txt` are still
  byte-identical to it. No separate author credit is owed for the rewrite. If those remaining
  files are ever split out and republished alone, credit TrueUO for them. `ReadMe.txt` is
  operational documentation with no license statement.
- **`Scripts/Services/UltimaStore/minijsonparser.cs` (deleted 2026-12-10).** It was NexusUO's
  own code, written for the UltimaStore service, so no third-party notice was owed. Nothing
  referenced it, so it is gone; the record stays because the mis-attribution below is worth
  remembering. The `MiniJson` class name echoes a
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

- **Recounted, 2026-12-17:** `grep -rL 'GNU General Public License' --include='*.cs' Server Scripts`
  lists 6,403 files without a header, out of 6,431 `.cs` in those trees. The 28 with a header are
  still 20 v2-or-later and 8 v3-or-later. (The 2026-12-13 pass had 6,376 out of 6,404.) The bulk
  is the work added since 2026-12-08, so the v2-or-later notice still covers every file in it.
- **Checked by inspection**, 2026-12-08: every `.cs` file's license header enumerated; the two
  header variants counted (20 v2-or-later, 8 v3-or-later); `LICENSE` restored to the v2 text.
- **Checked against upstream**, same day: `TrueUO/TrueUO` is public with GitHub reporting GPL-2.0 and
  a standard v2 `LICENSE`; `ServUO/ServUO` is public with GPL-2.0, and its `Spawns/` and
  `RevampedSpawns/` listings match our file names.
- **Re-checked against upstream**, 2026-12-09 (`7827f45`): 28 `.cs` files in TrueUO carry a GPL
  header — 20 v2-or-later, 8 v3-or-later — and the other ~6,070 carry none. TrueUO's `LICENSE` is
  byte-identical to ours, and its appendix is filled in with "TrueUO Repository / Copyright (C)
  2021 TrueUO" and the "or any later version" notice. Read with GPL v2 §9, that notice makes the
  unheadered files v2-or-later, not v2 only. The earlier "v2 only, full stop" conclusion was wrong
  and is corrected above.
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
- **Reverted, 2026-12-08:** the first GPL v3 swap, made before the TrueUO check.
- **Bumped to v3, 2026-12-09:** `LICENSE` replaced with the FSF v3 text (674 lines, downloaded
  from gnu.org), appendix filled in with "NexusUO Repository / Copyright (C) 2026 NexusUO" and the
  v3-or-later notice. No file header was edited. The reason is stated in `README.md` and above.
- **Dead files removed, 2026-12-10:** `Scripts/Services/UltimaStore/UltimaStoreGump.cs.bk`
  (955 lines, tracked since `6cb4e8e`) and `Scripts/Services/UltimaStore/minijsonparser.cs`
  (`MiniJson`, no caller) were deleted. `grep -rn --include=*.cs MiniJson` returned the file's own
  declaration only. Build: 0 warnings, 0 errors. No license consequence: both were NexusUO's work.
- **UltimaStore provenance checked, 2026-12-11:** the service is the owner's partial rewrite of
  TrueUO's stock one, not a ServUO resource. The import file,
  `git show edebd10:Scripts/Services/UltimaStore/UltimaStore.cs`, is byte-identical to
  `TrueUO/TrueUO@master` (1,151 lines, 242 hard-coded `Register` lines). The
  current file is 685 lines, makes no registration call, and loads `Data/UltimaStore.json`;
  `PromoCodeSystem.cs` (412 lines, added in `6cb4e8e`) is new. `SystemConfig.cs`,
  `PlayerProfile.cs` and `ReadMe.txt` still match TrueUO byte-for-byte; `StoreEntry.cs` and
  `UltimaStoreGump.cs` changed. The owner's ServUO release "Ultima Store Easy Edit Edition"
  (author Triberius, 21 June 2026) describes the same two changes: JSON entries with the
  hard-coded entries removed, plus the promo-code system.
- **No legal review.** This is an engineering inventory, not advice.

## Gaps and next step

1. Ask TrueUO to confirm v2-or-later in writing. The v3 label rests on the appendix notice; a
   written statement removes the doubt. If they refuse, replace the timer, logging and hashing
   components.
2. `Spawns/AccurateSpawn.xml` needs no identification. Keep the four-command check above as a
   drift check: it tells you whether the file changed since this record.
3. ~~Credit the UltimaStore author if it also came from ServUO resources.~~ — **closed
   2026-12-11.** It did not come from a ServUO resource. The import took TrueUO's
   `Scripts/Services/UltimaStore/` unchanged, and the current service is the owner's own partial
   rewrite of it, so there is no ServUO resource author to credit. The TrueUO credit in
   `README.md` covers the stock parts that remain; the bullet under "What the license does not
   cover" has the detail.
4. Optionally add SPDX identifiers to new files so the next inventory is a grep.
5. ~~`UltimaStoreGump.cs.bk`~~ and ~~`minijsonparser.cs`~~ — **done 2026-12-10.** Both were
   deleted: the `.bk` was 955 lines of committed backup, and `MiniJson` had no caller anywhere
   in the tree. If the parser is ever wanted again, note what it does not do: strings are read to
   the next `"` with no `\` escapes or `\uXXXX`, numbers accept only digits, `.` and `-` (no
   exponent) and are parsed with `double.Parse` on the current culture, and truncated input throws
   `IndexOutOfRangeException`.
