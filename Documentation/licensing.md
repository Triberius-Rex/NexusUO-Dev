# Licensing

## Purpose

The repository describes itself as GPL, but "GPL" is three different things across this tree:
relicensed v2 code, v3 code, and files with no header at all. This document records what is
actually in the tree, why the distribution is now GPL-3.0-or-later, and what is deliberately
outside the license.

## File map

| Path | What it is |
| --- | --- |
| `LICENSE` | GPL v3 text, fetched verbatim from `https://www.gnu.org/licenses/gpl-3.0.txt` (674 lines) |
| `Documentation/licenses/GPL-2.0.txt` | The inherited GPL v2 text, kept for reference (339 lines) |
| `README.md` | The public statement: GPL-3.0-or-later, plus what is not covered |
| `Server/**`, `Scripts/**` | The copyrighted work — see the matrix below |

## What is in the tree

Counted with `grep -rl 'GNU General Public License' --include='*.cs' Server Scripts`:

| Origin | Files | Header says |
| --- | --- | --- |
| RunUO-era gumps (`Server/Gumps/*`) | 20 | GPL **v2 or later** |
| ModernUO (`Server/HashUtility.cs`, `Server/Logging/{ILogger,LogFactory,SerilogLogger}.cs`, `Server/Timer/{Timer,Timer.DelayCall,Timer.DelayStateCall,Timer.TimerWheel}.cs`) | 8 | GPL **v3 or later** |
| Everything else | ~6,250 | no header; covered only by the root `LICENSE` |

## The conflict, and the decision

GPL v2 and GPL v3 are **not** interchangeable in one distribution: v3 code cannot be shipped under
a v2-only license. With eight v3-or-later files holding up the timer wheel, logging and hashing, a
v2-only `LICENSE` was already wrong — and had been since those files landed.

The reconciliation is **GPL-3.0-or-later**:

- the 20 v2-era files say "or any later version", so v3 covers them;
- the 8 ModernUO files require v3, and v3 satisfies them;
- NexusUO's own code is the project's to license, and it is licensed the same way.

Done on 2026-12-08: `LICENSE` replaced with the canonical v3 text, the old text preserved at
`Documentation/licenses/GPL-2.0.txt`, and the README states GPL-3.0-or-later.

**Rejected alternative:** stay on v2 and replace the eight ModernUO files. It would have meant
rewriting the timer wheel — the component every spawn and AI timer depends on — to satisfy a
license header, which is a far larger risk than moving the distribution to v3.

## What the license does not cover

- **Ultima Online client data.** Maps, art, sounds and the client itself are Electronic Arts'
  property and are not distributed here. `DataPath.cs` locates *your* installation; a clone without
  one will not start.
- **`Spawns/AccurateSpawn.xml`** (31 MB, 261,018 lines). Spawn data imported from another shard;
  its provenance is not recorded in the file. Treated as content, not code, but it should be
  traced to its author before any public release.
- **`Spawns/all_spawns.json` and `Encyclopedia/*.json`.** Git-ignored by design: shard content,
  not repository content.
- **`Scripts/Services/UltimaStore/*`.** ServUO-lineage store system; `ReadMe.txt` is operational
  documentation with no license statement. No header, so it inherits the repository license, but
  the original author should be credited.
- **`Scripts/Services/UltimaStore/minijsonparser.cs`.** A `MiniJson` port with its attribution
  header stripped. Almost certainly Calvin Rien's MIT MiniJSON; the MIT notice must be restored or
  the file replaced before release.
- **`Scripts/Custom/HeritageSovereign.cs`.** Credits "reworked elements from the Heritage Sovereign
  System by Dan Tasar at TrueUO.com" in its first line. Attribution is present; permission is not
  recorded.

## Verification status

- **Checked by inspection**, 2026-12-08: every `.cs` file's license header was enumerated, the two
  header variants counted, and `LICENSE` compared to the canonical text by line count (674) and
  first lines.
- **Not checked:** whether TrueUO's own unheadered files were ever published as "v2 only". The 20
  headers that exist say "or later"; the bulk of the tree carries no statement, so the root
  `LICENSE` is their only claim. If upstream is v2-only for those files, the v3 move needs their
  permission — worth confirming before the repository is made public.
- **No legal review.** This is an engineering inventory, not advice.

## Gaps and next step

1. Confirm TrueUO's licensing for the unheadered engine files.
2. Restore the MIT notice in `minijsonparser.cs`, or replace it.
3. Trace `Spawns/AccurateSpawn.xml` to its author.
4. Optionally add SPDX identifiers (`GPL-3.0-or-later`) to new files so the next inventory is a
   grep instead of a reading exercise.
5. `Scripts/Services/UltimaStore/UltimaStoreGump.cs.bk` is a committed backup file; it carries no
   license problem, but it is 955 lines of dead code.
