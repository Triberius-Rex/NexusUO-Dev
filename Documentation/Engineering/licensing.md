# Licensing

## Purpose

The repository is published under GPL v3, but its files do not all carry the same grant. Of 6,533
scanned source files: 218 NexusUO-authored files carry an SPDX GPL-3.0-or-later notice, 8 carry
GPL v3-or-later (ModernUO), 20 carry GPL v2-or-later (RunUO), 13 carry LGPL v3-or-later (X-RunUO),
1 carries MIT (Vita-Nex), and 6,273 carry no header at all. This document is the provenance and
licensing record: what is in the tree, where it came from, what permission applies, which
exceptions exist, and which questions are still open. It is an engineering inventory, not legal
advice. `divergence-audit.md` is its pair: that page records what NexusUO changed, this page records
where the inherited material came from and what permissions apply.

## File map

| Path | What it is |
| --- | --- |
| `LICENSE` | GPL v3 text (674 lines), downloaded from gnu.org on 2026-12-09; its appendix names NexusUO and grants "version 3 … or any later version" |
| `README.md` | The public statement: GPL-3.0, the reason for the bump, plus what is not covered |
| `Server/**`, `Scripts/**` | The copyrighted work — see the matrix below |
| `Spawns/*.xml` | Spawn databases, provenance traced below |
| `Documentation/Engineering/license-scan.mjs` | The read-only scan that produces the counts in this page |
| `Documentation/Engineering/divergence-audit.md` | The paired page: what NexusUO changed against the import and TrueUO |
| `Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll` | Tracked Ultima SDK binary, built from UOFiddler Beerware source; license note below |
| `Wanda.zip` | ClassicUO plugin release; holds `Wanda.dll`, `LICENSE` and `THIRD-PARTY-NOTICES.txt`; license note below |
| `Spawns/AccurateSpawn.rar` | Archive beside the shard's own spawn export |

## What is in the tree

Counted on 2026-12-20 with `bun Documentation/Engineering/license-scan.mjs` over `Server`, `Scripts`,
`Headless`, `Server.Tests` and `Application` `.cs` files, excluding `bin` and `obj` (6,533 source
files):

| Origin | Files | Header says |
| --- | --- | --- |
| NexusUO-authored code (`Server/Crucible/**`, `Scripts/Crucible/**`, `Headless/**`, `Server.Tests/**`, and five new helper files: `Server/RewardHoldLock.cs`, `Server/RegistrationThrottle.cs`, `Scripts/Misc/SaveTreeMover.cs`, `Scripts/Multis/Houses/Idoc/IdocPlotCooldown.cs`, `Scripts/Services/Factions/Items/Equipment/FactionGargishArtifacts.cs`) | 218 | SPDX `GPL-3.0-or-later`, Copyright (C) 2026 NexusUO |
| RunUO-era gumps (`Server/Gumps/*`) | 20 | GPL **v2 or later** |
| ModernUO (`Server/HashUtility.cs`, `Server/Logging/{ILogger,LogFactory,SerilogLogger}.cs`, `Server/Timer/{Timer,Timer.DelayCall,Timer.DelayStateCall,Timer.TimerWheel}.cs`) | 8 | GPL **v3 or later** |
| X-RunUO `InstancedPeerless` (`Scripts/Services/InstancedPeerless/**`) | 13 | LGPL **v3.0 or later** |
| Vita-Nex `SpawnArea` (`Scripts/Services/Spawner/SpawnArea.cs`) | 1 | **MIT** |
| Everything else | 6,273 | no header; provenance and permission recorded in this page |

The NexusUO headers carry the SPDX GPL-3.0-or-later identifier and Copyright (C) 2026 NexusUO;
the scan counted 218 on 2026-12-20. `Server/AssemblyInfo.cs` contains the word
"copyright" in an empty assembly attribute; it is not a license header and stays in the unheadered
count.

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

### ServUO's own file headers (checked 2026-12-20)

Checked against `ServUO/ServUO` `pub57` at `d76bf4443cf76d081ddaf8f57c87ff33749256af` (tarball
downloaded, then counted with `grep`). The repository has 6,323 `.cs` files. Only 23 carry a GNU
GPL header: the same 20 RunUO-era gumps as here, plus three persistence writers
(`Server/Persistence/{BinaryMemoryWriter,QueuedMemoryWriter,SequentialFileWriter}.cs`). All 23 say
GPL v2-or-later. Our 20 gump headers have the same text; the three persistence writers are not in
our tree.

ServUO's `LICENSE` is the plain GPL v2 template: 339 lines, with the stock "Gnomovision" appendix
left as a template. It carries no "or any later version" notice, and GitHub reports the repository
as GPL-2.0. So ServUO gives no v2-or-later grant for its ~6,300 unheadered files either. TrueUO
did not strip a full set of headers: it inherited the headerless bulk from ServUO. The written
confirmation from TrueUO is still the only way to remove the doubt about the bulk.

Two smaller groups in ServUO do carry a license header that our copies lacked. TrueUO's copies
lack them too:

- **13 files under `Scripts/Services/InstancedPeerless/`** carry a header from X-RunUO, Copyright
  (C) 2015 Pedro Pardal, granting the GNU **Lesser** General Public License, version 3.0 or later.
  Our 13 files are the same code as TrueUO's, which is the ServUO code reformatted; the header was
  already absent in TrueUO. The LGPL v3-or-later header from ServUO was restored to all 13 files on
  2026-12-20. LGPL v3-or-later is compatible with GPL v3: LGPL v3 §3 lets a recipient turn a copy
  into GPL v3, and §4 covers combined works.
- **One MIT file, ServUO's `Server/SpawnArea.cs`**, has a Vorspire / Vita-Nex header marked MIT.
  Our `Scripts/Services/Spawner/SpawnArea.cs` is a modified copy of the same class
  (`SpawnValidator`, `SpawnArea`, `Stride`, the cache and filters), and TrueUO's copy also has no
  header. The Vorspire copyright line and the MIT notice were added to our file on 2026-12-20. MIT
  is compatible with GPL v3.

Other ServUO headers found were credit lines, not licenses: "ServUO - Paladin.cs" in
`Scripts/Mobiles/NPCs/Paladin.cs` and "Exodus Encounter by Redmoon" in `Scripts/Services/Revamped
Dungeons/TheExodusEncounter/Mobiles/ExodusArchZealot.cs`. Files with ordinary copyright or license
words in code text (`LibraryBooks.cs`, `AssemblyInfo.cs`) were ignored.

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

## Upstream repositories

Checked on 2026-12-20 unless a date says otherwise. This is the evidence behind the categories.

| Repository | Revision checked | License evidence | What it shows |
| --- | --- | --- | --- |
| [runuo/runuo](https://github.com/runuo/runuo) | `master` `71b2794f12eb6f948b1c5598ae8b350401a22d4d` | GPL v2 `LICENSE`; original source files carry the RunUO Software Team copyright and "GNU General Public License … version 2 of the License, or (at your option) any later version" | GPL-2.0-or-later is explicit for the original engine files that carry that notice. It should not be extended automatically to every script or contribution without checking its origin |
| [ServUO/ServUO](https://github.com/ServUO/ServUO) | `pub57` `d76bf4443cf76d081ddaf8f57c87ff33749256af` | GitHub reports GPL-2.0; `LICENSE` is the plain GPL v2 template with the sample appendix unfilled; 23 of 6,323 `.cs` files carry a GPL v2-or-later header (20 RunUO gumps and 3 persistence writers) | ServUO inherited RunUO code and some of its notices were lost: ServUO `Server/Mobile.cs` begins with `#region References`, while RunUO's copy has the GPL-2.0-or-later header. The repository declaration alone does not grant "or later" for ServUO's independent contributions |
| [TrueUO/TrueUO](https://github.com/TrueUO/TrueUO) | `master` `7827f45` (2026-12-09); README fetched 2026-12-20 | GitHub reports GPL-2.0; `LICENSE` is the GPL v2 text with its appendix filled in with "TrueUO Repository / Copyright (C) 2021 TrueUO … or (at your option) any later version"; 8 ModernUO files say GPL v3-or-later; 20 gumps say GPL v2-or-later; the rest have no header | TrueUO's README says it began as a ServUO testing branch and is "heavily based and influenced by ServUO and ModernUO", and that it "uses the timer wheel system from ModernUO". Its inheritance is documented by its own authors |
| [modernuo/ModernUO](https://github.com/modernuo/ModernUO) | the eight files listed below, as carried by TrueUO | The eight file headers say GPL v3-or-later, Copyright ModernUO Development Team | The timer wheel, logging and hashing components require v3 or later |

The two documents fit together: `divergence-audit.md` explains what NexusUO changed; this page
explains where the inherited material came from and what permissions apply to it.

### The compatibility question

Three license positions matter here:

| License | Result in a combined GPLv3 work |
| --- | --- |
| GPL-2.0-only | Generally incompatible with GPLv3 in the same combined derivative work |
| GPL-2.0-or-later | GPLv3 may be selected |
| GPL-3.0-or-later | GPLv3 may be selected |

The eight ModernUO files are GPL-3.0-or-later. The 20 RunUO gumps are GPL-2.0-or-later, and RunUO's
original engine files carried the same grant (RunUO `Server/Mobile.cs`). LGPL v3-or-later and MIT
are compatible with GPLv3. The GPLv2 license document of ServUO or TrueUO does not by itself grant
"or later": that permission must come from an applicable licensing grant. If every inherited
contribution is GPL-2.0-or-later, combining it with the ModernUO components under GPLv3 is
permitted. If some independently authored ServUO or TrueUO material is GPL-2.0-only, GPLv3 is not
compatible with that part. The public evidence does not establish that every independently authored
contribution is GPL-2.0-or-later.

**Position:** NexusUO keeps GPLv3 as its intended distribution license. The strongest reading of
the lineage (RunUO explicit v2-or-later, ServUO inheritance, TrueUO's documented ServUO and
ModernUO sources, and ModernUO's v3-or-later files) makes GPLv3 the natural target. The
uncertainty around independently authored GPL-2.0-only contributions is recorded, not declared
settled. Do not guess that a file is "or later" because a neighbour is.

## Component provenance inventory

| Component | Original project and evidence | NexusUO location | License statement | Notices survive | Open question |
| --- | --- | --- | --- | --- | --- |
| Engine core and scripts | RunUO, then ServUO, then TrueUO; imported at `edebd10` | `Server/**`, `Scripts/**` | GPL v3 project license; upstream grants as stated above | RunUO gump headers and ModernUO banners survive; most files have no header | Whether TrueUO's unheadered contributions are intended as v2-or-later (request below) |
| Ethics | ServUO/ServUO `pub57` `d76bf4443cf76d081ddaf8f57c87ff33749256af`, `Scripts/Services/Ethics` (28 `.cs` files; `Core/Ethic.cs` adapted) | `Scripts/Services/Ethics/**` | GPL v3 project license; ServUO declares GPL-2.0 and none of these 28 files has a header | No per-file header; upstream provenance recorded here | ServUO's independent contributions and the "or later" grant (same open question as TrueUO) |
| Factions | ServUO/ServUO `pub57` `d76bf4443cf76d081ddaf8f57c87ff33749256af`, `Scripts/Services/Factions` (89 upstream `.cs` files) and `Scripts/Mobiles/Factions` (5 upstream war horse `.cs` files, adapted to this core); `Scripts/Services/Factions/Items/Equipment/FactionGargishArtifacts.cs` added by NexusUO; alignments and hooks adapted in existing engine and creature files | `Scripts/Services/Factions/**` (90 files), `Scripts/Mobiles/Factions/**` (5 files); existing files under `Scripts/Mobiles/Normal/`, `Scripts/Mobiles/PlayerMobile.cs`, `Scripts/Skills/Stealing.cs` and `Scripts/Commands/` | GPL v3 project license; ServUO declares GPL-2.0 and none of the 94 upstream Factions files has a header; the NexusUO-added `FactionGargishArtifacts.cs` carries SPDX GPL-3.0-or-later | No per-file header on upstream Factions files; `FactionGargishArtifacts.cs` has the NexusUO SPDX header; upstream provenance recorded here | ServUO's independent contributions and the "or later" grant (same open question as TrueUO) |
| RunUO gump files | RunUO Software Team | `Server/Gumps/*` (20 files) | GPL-2.0-or-later | Yes | None; text matches ServUO's copies |
| ModernUO timer, logging, hashing | ModernUO Development Team via TrueUO | `Server/Timer/*`, `Server/Logging/*`, `Server/HashUtility.cs` (8 files) | GPL-3.0-or-later | Yes | None |
| X-RunUO InstancedPeerless | X-RunUO, Copyright (C) 2015 Pedro Pardal, via ServUO; TrueUO copies lost the header | `Scripts/Services/InstancedPeerless/**` (13 files) | LGPL-3.0-or-later | Restored 2026-12-20 from the ServUO header | None; keep the headers |
| Vita-Nex SpawnArea | Vorspire / Vita-Nex via ServUO; modified copy; TrueUO copy has no header | `Scripts/Services/Spawner/SpawnArea.cs` | MIT | Copyright line and MIT notice added 2026-12-20 | None; it is used by the Honesty virtue |
| NexusUO Crucible, web panel, headless client, tests | NexusUO | `Server/Crucible/**`, `Scripts/Crucible/**`, `Headless/**`, `Server.Tests/**`, `Scripts/Services/Factions/Items/Equipment/FactionGargishArtifacts.cs`, plus the four helper files named above | GPL-3.0-or-later, Copyright (C) 2026 NexusUO | SPDX headers on all 218 files counted on 2026-12-20 | None |
| Modified inherited files | RunUO / ServUO / TrueUO | files listed as diverged by `divergence-audit.md` | Inherited upstream license | Original notices are never removed; NexusUO changes are in git history, not claimed as ownership of the whole file | Same TrueUO question as the engine core |
| Spawn databases | ServUO (20 XML files), shard export (`AccurateSpawn.xml`, `AccurateSpawn.rar`), unrecorded (`OverlandRegs.xml`) | `Spawns/*.xml` | ServUO files: GPL-2.0 under ServUO's license; the shard export is the owner's own content | No per-file header; provenance traced below | None for the 20; OverlandRegs.xml origin is recorded as unrecorded |
| Generated content | UnityEngine definitions and spawn database | `Spawns/all_spawns.json`, `Encyclopedia/**/*.json` | Shard content, not upstream code; the owner's own definitions | Git-ignored (spawns) or explicitly allowed (Encyclopedia); no header | None |
| Engine data tables | engine import (RunUO / ServUO / TrueUO); NexusUO additions such as `Data/UltimaStore.json` and `Data/PromoCodes.json` are recorded in their engineering pages | `Data/**` | Follows the engine import; NexusUO additions are the owner's own | No per-file header; covered by this record | None |
| Ultima SDK binary (repository copy) | Built from `polserver/UOFiddler` `Ultima` project at commit `5146bcff60cf69c469797165279b340ef3e0a6a8`, version 4.3.2 | `Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll` | Beerware, as published by UOFiddler (README and `Ultima/` file headers) | `ProductVersion` embeds commit `5146bcff…`; Beerware notice recorded below | Keep the Beerware notice; original SDK lineage caveat recorded below |
| Wanda plugin | NexusUO ("The Forging"); source outside this repository in `Desktop/Seer Plugin/InClient/`; single net472 build embeds `Ultima.dll` rebuilt from `polserver/UOFiddler` Beerware source (commit `5146bcff…`, version 4.3.2) | `Wanda.zip` (`Wanda.dll`, `LICENSE`, `THIRD-PARTY-NOTICES.txt`) | Plugin: GPL-3.0-or-later with SPDX headers and `LICENSE`. Embedded SDK: Beerware. Bundled .NET libraries: MIT. `PluginHeader` declaration from ClassicUO: BSD-2-Clause | SPDX headers on six `.cs` files and csproj; `LICENSE` and `THIRD-PARTY-NOTICES.txt` in the source and `Wanda.zip`; Beerware, BSD-2-Clause and MIT texts in the notices file | net472 build loaded, drew and handled F10 in the installed ClassicUO net472 bootstrap on 2026-12-19 21:57 (`%TEMP%\wanda.log`); panel look and rebuilt DLL not checked in the client GUI |
| Legacy excluded scripts | personal or legacy code removed or kept out by `.gitignore` | outside the tracked tree | Not part of the distribution inventory | Not applicable | Record here if any of their code is later moved into a released file |

## Header policy

- **Preserve surviving notices.** Never remove an inherited copyright or license header.
- **Do not recreate historical headers from guesses.** Where a file has no notice, record its
  known provenance in this page instead of inventing a copyright holder. This applies to the bulk:
  no guessed headers were added to the 6,273 unheadered inherited files.
- **Existing inherited files** keep their notices. LGPL and MIT notices that existed upstream were
  restored on 2026-12-20 because the upstream text showed the exact holder and terms.
- **New NexusUO files** carry two lines at the top: `SPDX-License-Identifier:
  GPL-3.0-or-later` and `Copyright (C) 2026 NexusUO`. That covers the Crucible code, the web panel,
  the headless client, the tests and new helper files (218 files on 2026-12-20).
- **Modified inherited files** preserve inherited attribution and record NexusUO modifications in
  git history and `divergence-audit.md`; do not claim ownership of the entire original file.

## Request to TrueUO

Send TrueUO's maintainers one narrow question (operator action; not yet sent):

> Are TrueUO's original contributions intended to be distributed under GPL version 2 or any later
> version?

This asks which GPL versions the copyright holders intended to permit, not permission to use the
code, which is already published under GPL terms. Ask them to record the answer in the repository
if possible. Limitation: a maintainer can clarify the project's intended license but cannot
necessarily relicense contributions owned by other copyright holders. If written confirmation is
not available, keep this uncertainty recorded and have a qualified open-source licensing attorney
review the affected contributions before making an unconditional GPLv3 compatibility claim.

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

### Redistributed binaries and external assets (audit 2026-12-20)

Three binary files were tracked (`git ls-files`) before this change:

- **`Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll`** — the Ultima SDK file-format library,
  208,896 bytes. It is tracked on purpose because the build needs it (`Scripts.csproj` HintPath).
  Research on 2026-12-20 found its source: assembly version 4.3.2, `ProductVersion`
  `1.0.0+5146bcff60cf69c469797165279b340ef3e0a6a8`, and types (`Ultima.Caching`,
  `Ultima.Helpers`, `LruBitmapCache`, `MythicDecompress`, `UopUtils`) match the `Ultima` project in
  `polserver/UOFiddler` at commit `5146bcff60cf69c469797165279b340ef3e0a6a8` ("Update change log
  and version.", 2026-06-01). That commit's `Ultima/Ultima.csproj` targets `net10.0-windows`,
  assembly version 4.3.2. UOFiddler's source files carry the Beerware notice (`$Author: Turley`)
  and its README says "Source code is released under the Beerware license." Beerware is permissive
  and GPLv3-compatible; keep the notice. The notice text is:
  > "THE BEER-WARE LICENSE": As long as you retain this notice you can do whatever you want with
  > this stuff. If we meet some day, and you think this stuff is worth it, you can buy me a beer
  > in return. — Turley

  The older upstream trail is different: the original CodePlex page (`ultimasdk.codeplex.com`,
  archived 2013-12-30) declared "GNU Library General Public License (LGPL)" = LGPL-2.0, and the
  GitHub mirror `necr0potenc3/UltimaSDK` has no license file. UOFiddler's `Ultima/` project is
  derived from that SDK but published under Beerware. No legal review has tested that
  relicensing; record the attribution and raise it with counsel if the lineage matters.
  `linux-portability.md` records the provenance. The portable paper-doll reader in
  `Scripts/Crucible/Frameworks/MyRunUO/PaperDollArt.cs` reimplements the same UOFiddler
  gump UOP/MUL, `tiledata.mul` and `hues.mul` format rules and hue application; the
  Beerware notice above covers that code as well.
- **`Wanda.zip`** — the ClassicUO plugin release for net472 x64, repacked on 2026-12-20 with three files:
  `Wanda.dll` (450,560 bytes, SHA-256 `4aca5377…`), `LICENSE` (GPL-3.0 text) and
  `THIRD-PARTY-NOTICES.txt` (4,764 bytes, SHA-256 `d55fb98a…`); the archive is
  208,441 bytes, SHA-256 `1468a170…`.
  Its source is outside this repository (`Desktop/Seer Plugin/InClient/`: six
  `.cs` files, `InClient.csproj`, `LICENSE`, `THIRD-PARTY-NOTICES.txt` and
  `lib/` with the SDK binaries). Changes on 2026-12-20:
  - **Plugin license:** all six `.cs` files and the csproj carry SPDX
    `GPL-3.0-or-later` and `Copyright (C) 2026 NexusUO`; the csproj also sets
    `<Copyright>`. `LICENSE` holds the repository GPL-3.0 text.
  - **Notices:** `THIRD-PARTY-NOTICES.txt` holds the Wanda GPL statement, the
    UOFiddler Beerware notice, the ClassicUO BSD-2-Clause text (Copyright (c) 2025,
    andreakarasho) for the `PluginHeader` declaration in `Engine.cs`, and the MIT
    text for the bundled .NET libraries. `LICENSE` and the notices file are in the
    source folder and in `Wanda.zip`.
  - **Embedded SDK rebuilt:** `Assistant.Ultima.dll` is no longer the unlicensed
    `uoinfusion/ultimasdk` build. `InClient/lib/Ultima.dll` (196,608 bytes,
    SHA-256 `cb8f3882…`) was built for net472 from `polserver/UOFiddler` commit
    `5146bcff60cf69c469797165279b340ef3e0a6a8` (version 4.3.2, Beerware). The
    net472 build adapts the source: csproj targets net472 with System.Memory
    4.6.3; `Hash128` returns `Guid` (MD5) instead of `UInt128`; object locks
    replace `System.Threading.Lock`; `ReadExactly` helpers; zlib via
    `DeflateStream` with header and Adler-32; span `GetString` uses `ToArray()`;
    `Math.Clamp`, `Random.Shared` and `Dictionary.TryAdd` have helpers. The build
    and the three support DLLs (`System.Memory` 4.6.3, `System.Buffers` 4.6.1,
    `System.Runtime.CompilerServices.Unsafe` 6.1.2) travel inside `Wanda.dll` as
    `Assistant.*` resources; `Bundled.cs` resolves and loads them from memory, so
    the plugin folder still holds only one DLL (`Wanda.dll`). In the plugin, `Art.Ramp` and
    its callers use `ushort[]` to match UOFiddler's `Hue.Colors`. The old
    `uoinfusion` copy is no longer in `Wanda.zip`; it remains only in the
    dev-only Spike prototype (`Desktop/Seer Plugin/Spike/lib/Ultima.dll`) and the
    temp clone `%TEMP%\uoUltimaSDK`.
  - **Check:** net472 plugin build 0 warnings, 0 errors. A net472 harness with only
    `Wanda.dll` in its folder registered `Bundled` and called `Art.Load(0x0E40, 0)`
    through reflection: 12,400 bytes, 50x62 pixels. A direct SDK harness read
    `artLegacyMUL.uop`: `Art.IsValidStatic(0x0E40)` true, `Art.GetStatic` 50x62
    `Format16bppArgb1555`, `Hues.GetHue(0)` 32 `UInt16[]` colours. In ClassicUO, the net472 build loaded and drew in the installed net472
    bootstrap on 2026-12-19 21:57 (`%TEMP%\wanda.log`); the panel's look was not
    reviewed visually. The installed
    `Documents/ClassicUO/Data/Plugins/Wanda/Wanda.dll` was not replaced at that
    earlier moment because ClassicUO held it open (it was replaced after the
    client closed). The rebuilt single-target DLL (SHA-256 `4aca5377…`) and
    updated notices were copied to the installed folder on 2026-12-20.
- **`Spawns/AccurateSpawn.rar`** — the archive beside the shard's own spawn export
  (`AccurateSpawn.xml`); same provenance as that export below.

`Data/**` (259 tracked files) is engine data tables and NexusUO JSON catalogs; the JSON catalogs
added for NexusUO systems are recorded in their engineering pages. `Encyclopedia/**/*.json` are
the shard's authored content definitions and `Spawns/all_spawns.json` is generated, git-ignored
content. Legacy or personal scripts excluded by `.gitignore` stay outside the distribution
inventory; record them here if their code is ever moved into a released file.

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
- **ServUO headers checked, 2026-12-20:** downloaded `ServUO/ServUO` `pub57` at `d76bf44` (6.6 MB
  tarball, 6,323 `.cs`). 23 files carry a GNU GPL header: 20 gumps and 3 `Server/Persistence`
  writers, all v2-or-later; `LICENSE` is the unfilled GPL v2 template. Other headers: 13 LGPL
  v3-or-later `InstancedPeerless` files (X-RunUO, Pedro Pardal) and 1 MIT file `Server/SpawnArea.cs`
  (Vorspire / Vita-Nex). Compare: our tree has the 20 gumps with the same header, lacks the 3
  Persistence files, and had the 13 LGPL and 1 MIT file without their headers (also absent in
  TrueUO's copies). Restored those 14 headers with a comment-only change on 2026-12-20. Recounted
  after the change: 6,439 `.cs` files (excluding 2 generated `obj/**` files), 28 GPL (20 v2-or-later,
  8 v3-or-later), 13 LGPL v3-or-later, 1 MIT, 6,397 without a license header. No build or runtime
  check was needed for comment-only edits.
- **Licensing pass, 2026-12-20:** checked `runuo/runuo` `master` `71b2794` — `Server/Mobile.cs`
  carries the RunUO Software Team copyright and the GPL v2-or-later notice (RunUO's `LICENSE` is
  GPL v2). Fetched TrueUO's README: it states TrueUO began as a ServUO testing branch and is
  heavily based on ServUO and ModernUO, and uses ModernUO's timer wheel. Added SPDX
  GPL-3.0-or-later / Copyright (C) 2026 NexusUO headers to the 216 NexusUO-authored files (comment
  only; no build needed). Updated README licence counts. Ran
  `bun Documentation/Engineering/license-scan.mjs`: 6,499 source files scanned at that point
  (excluding `bin` and `obj`), 216 NexusUO SPDX, 8 ModernUO GPL v3-or-later, 20 RunUO
  GPL v2-or-later, 13 X-RunUO LGPL v3-or-later, 1 Vita-Nex MIT, 6,241 without a header; 3 tracked
  binaries (`Ultima.dll`, `Wanda.zip`, `Spawns/AccurateSpawn.rar`). A later scan on 2026-12-20
  after the day's last commits counted 6,500 source files and 217 NexusUO SPDX headers (6,241
  without a header). After the Factions/Ethics change later that day the scan counted 6,528
  source files and 217 NexusUO SPDX headers, with 6,269 without a header (28 new Ethics `.cs`
  files). After the Factions mobile import and the SPDX header on `FactionGargishArtifacts.cs`,
  the scan counted 6,533 source files and 218 NexusUO SPDX headers, with 6,273 without a header
  (5 upstream war horse `.cs` files added under `Scripts/Mobiles/Factions/`). Audited tracked
  binaries and data. Not done: the TrueUO
  request was not sent; Wanda plugin license and Ultima SDK status were still open then (the
  binary license research below updates the Wanda and Ultima SDK items).
- **Binary license research, 2026-12-20:** confirmed the repository `Ultima.dll` came from
  `polserver/UOFiddler` commit `5146bcff60cf69c469797165279b340ef3e0a6a8` (version 4.3.2,
  Beerware) by its `ProductVersion` hash and types. Confirmed the Wanda plugin source has no
  license file or headers and that `Wanda.zip` holds only the DLL; confirmed the embedded SDK came
  from `uoinfusion/ultimasdk` commit `c8d482d` (fork of `cuongvo/ultimasdk`, no license file or
  headers) via its PDB path and the temp clone. Found the archived original CodePlex page declared
  "GNU Library General Public License (LGPL)". Checked `ClassicUO/ClassicUO` license:
  BSD-2-Clause. No build needed.
- **Wanda license and SDK rebuild, 2026-12-20:** added GPL-3.0-or-later SPDX
  headers and copyright to all six Wanda `.cs` files and `InClient.csproj`; added
  `LICENSE` and `THIRD-PARTY-NOTICES.txt` to the plugin source and to the repacked
  `Wanda.zip` (208,348 bytes, SHA-256 `40cebcc5…`). Rebuilt the embedded SDK for
  net472 from UOFiddler `5146bcff…` (Beerware) with the three .NET support
  libraries embedded; `dotnet build InClient.csproj -c Debug` gave 0 warnings and
  0 errors and produced `Wanda.dll` (450,560 bytes, SHA-256 `60f89a70…`). Two
  net472 harnesses ran: the SDK read `artLegacyMUL.uop` (`Art.GetStatic(0x0E40)`
  50x62 `Format16bppArgb1555`, `Hues.GetHue(0)` 32 colours), and `Wanda.dll`
  alone in a clean folder loaded its embedded resources and returned 12,400 pixel
  bytes for the same art. The plugin was not run inside ClassicUO; the installed
  copy under `Documents/ClassicUO/Data/Plugins/Wanda/` stayed at the old DLL
  because ClassicUO had the file open.
- **Single-target Wanda build, 2026-12-20:** the earlier dual target was dropped
  because the ClassicUO launcher/bootstrap is net472. `InClient.csproj` targets
  only `net472`; the net10 code and DNNE package were removed from `Engine.cs`,
  `Bundled.cs` and the csproj; `lib/net10/Ultima.dll` and `Wanda-net10.zip` were
  deleted; the notices lost the net10 and DNNE text. NexusUO and Wanda were
  built separately with the shard stopped. `dotnet build NexusUO.sln -v q` gave
  0 warnings and 0 errors after restoring the 13 `InstancedPeerless` files from
  `HEAD` with their X-RunUO LGPL headers; `git diff --check` is clean. Wanda
  `dotnet build "../Seer Plugin/InClient/InClient.csproj" -f net472 -c Debug -v q`
  gave 0 warnings and 0 errors. Current files: `Wanda.dll` 450,560 bytes,
  SHA-256 `4aca5377…`; `Wanda.zip` 208,441 bytes, SHA-256 `1468a170…`;
  `THIRD-PARTY-NOTICES.txt` 4,764 bytes, SHA-256 `d55fb98a…`. The net472
  `Wanda.dll` loaded and drew in the installed ClassicUO net472 bootstrap
  (`%TEMP%\wanda.log`, 2026-12-19 21:57: `install, header at ...`, `first draw
  with commands`, `draw calls: 1800`, `F10: the panel is off`); the panel's look
  was not reviewed. The new `Wanda.dll`, `LICENSE` and notices were copied to
  `Documents/ClassicUO/Data/Plugins/Wanda/`; the installed DLL matches the build
  output, and `settings_Local.json` points at that `Wanda.dll`. The shard was
  restarted after the build (PID 24968, port 2593).
- **No legal review.** This is an engineering inventory, not advice.

## Gaps and next step

1. **Operator action:** send TrueUO the request in "Request to TrueUO" above and record the answer
   in this page. The v3 label rests on the appendix notice and on RunUO's explicit v2-or-later
   files; a written statement removes the doubt. If TrueUO confirms v2-or-later, record it here. If
   they refuse or do not answer, keep the uncertainty and get a qualified open-source attorney to
   review the affected contributions before an unconditional GPLv3 compatibility claim. The ServUO
   header check on 2026-12-20 does not change this: ServUO gives no v2-or-later notice for its own
   unheadered bulk either. If the worst case is confirmed (GPL-2.0-only contributions), the
   fallback would be to separate or replace that material; the 8 ModernUO files would still require
   v3, so the parts would have separate licenses rather than one v3 label.
2. `Spawns/AccurateSpawn.xml` needs no identification. Keep the four-command check above as a
   drift check: it tells you whether the file changed since this record.
3. ~~Credit the UltimaStore author if it also came from ServUO resources.~~ — **closed
   2026-12-11.** It did not come from a ServUO resource. The import took TrueUO's
   `Scripts/Services/UltimaStore/` unchanged, and the current service is the owner's own partial
   rewrite of it, so there is no ServUO resource author to credit. The TrueUO credit in
   `README.md` covers the stock parts that remain; the bullet under "What the license does not
   cover" has the detail.
4. SPDX identifiers are now on the 218 NexusUO-authored files; keep the convention for new files.
   Keep the restored LGPL headers on the 13 `InstancedPeerless` files and the MIT notice on
   `SpawnArea.cs` if those files are moved or split. Run
   `bun Documentation/Engineering/license-scan.mjs` after upstream merges so the counts stay
   current.
5. ~~`UltimaStoreGump.cs.bk`~~ and ~~`minijsonparser.cs`~~ — **done 2026-12-10.** Both were
   deleted: the `.bk` was 955 lines of committed backup, and `MiniJson` had no caller anywhere
   in the tree. If the parser is ever wanted again, note what it does not do: strings are read to
   the next `"` with no `\` escapes or `\uXXXX`, numbers accept only digits, `.` and `-` (no
   exponent) and are parsed with `double.Parse` on the current culture, and truncated input throws
   `IndexOutOfRangeException`.
6. ~~Wanda and SDK licence decisions~~ — **done 2026-12-20.** The Wanda plugin is
   GPL-3.0-or-later with SPDX headers; `LICENSE` and `THIRD-PARTY-NOTICES.txt`
   are in the source and in `Wanda.zip`; the embedded SDK was rebuilt from
   UOFiddler's Beerware `Ultima` source (commit `5146bcff…`) for net472. The
   net10 target and `Wanda-net10.zip` were removed on 2026-12-20. The net472
   build was seen loading and drawing in the installed ClassicUO net472
   bootstrap (`%TEMP%\wanda.log`, 2026-12-19 21:57); the panel look is not
   verified. The installed client uses `Wanda.zip`
   (`Data\Plugins\Wanda\Wanda.dll`). The dev-only Spike
   prototype still carries the old `uoinfusion` SDK in `Spike/lib/`; rebuild or
   remove it if Spike is ever distributed. The repository `Ultima.dll` keeps the
   Beerware notice; counsel should confirm the UOFiddler-to-original-SDK lineage
   if an unconditional statement is needed.
7. Add the license scan to the upstream merge routine (run it after a TrueUO merge and update the
   counts here).
