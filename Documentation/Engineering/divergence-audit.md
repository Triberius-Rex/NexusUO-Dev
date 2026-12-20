# Divergence audit

*Last measured 2026-12-20 (61 commits; HEAD `e9451f2` plus the uncommitted Factions, Ethics and
documentation edits). The dated passes and the per-area tables were kept in a working note outside
the repository. This page is the method that produced them, and it is what a later pass follows.*

## Purpose and the problem it solves

The README says "**23 C# files in `Server/` differ from upstream** — seventeen modified,
+1,093/−53, and six new, 2,192 lines ... 0.38 %". The licence page
says 6,273 files carry no header. Both statements are measurements, and both are easy to
repeat wrongly, because the answer depends on what you compare against, whether you count files
or lines, and whether untracked work is included.

This page fixes the method so a later pass can produce numbers that are comparable with these:

- the two baselines, and why both are kept,
- the exact commands,
- how each published number is counted, including what is deliberately left out,
- what was verified and what was not.

It also answers the question a file count cannot: is the difference ours, or has upstream moved?

## File map

| Path | Role |
| --- | --- |
| `Documentation/Engineering/divergence-audit.md` | This page: the method, the rules, the constants |
| `Documentation/Engineering/licensing.md` | The pair to this page: where the inherited material came from, what permission applies, and the open questions. This page says what changed; that page says where it came from |
| Working note, outside the repository | The dated passes: sections 1–9 as measured, section 10 current. A clone has the method and the figures in `README.md`, not the pass-by-pass history |
| `README.md` | Quotes the audit in several places: the engine sentence, the "Status at a glance" table,
  the "The distance to TrueUO" section, the merge-cost paragraph and the licence count |
| `.freebuff/divergence.ps1` | Local helper for the upstream comparison. It takes `-Ours`,
  `-Upstream` and `-OutDir`, each with a default, refuses to run when either tree is missing, and
  prints both commits and the working-tree state before the counts. Ignored by git, so a clone
  does not have it |
| `Server/`, `Scripts/`, `Documentation/`, `Spawns/`, `Encyclopedia/` | The trees being counted; nothing here is changed by the audit |

There is no product code behind this page. The audit reads files and runs `git`; it does not build,
start or change the shard.

## The two baselines

| Baseline | What it is | Why it is used |
| --- | --- | --- |
| Import, `edebd10` | "Initial NexusUO import", 2026-11-10. 6,178 `.cs` files | It is in this repository, so the measurement needs no network and can be repeated at any time |
| Upstream, `TrueUO/TrueUO` `master` | `7827f45`, 2026-12-06. 6,436 paths, 6,097 `.cs` | It answers what a merge would cost, and whether a difference is ours |

The two are not the same tree. The import carries 89 files that upstream does not have — the
`Scripts/Custom` shard pack, the first 35 `Server/Crucible` files and 16 spawn-engine files — so a
measurement against the import understates the distance to upstream. That is the reason both are
kept: the import baseline shows what this fork did, the upstream baseline shows where it now
stands.

Since the import, upstream has taken two commits that touch one file
(`Scripts/Services/Pathing/Movement.cs`, one character), so in the 2026-12-10 pass every
difference was ours and none of it was upstream drift. The 2026-12-11 pass found `master` still at
`7827f45` (2026-12-06), and every fresh clone since, including the 2026-12-14, 2026-12-17 and
2026-12-20 passes, found the same commit, so that was true again. Check it again before quoting a
number: if upstream has moved, the new pass must say so.

## How it is counted

### 1. Two path lists

```bash
git ls-files -co --exclude-standard     # ours: tracked plus untracked, ignored files left out
git ls-files                            # in the upstream clone
```

Untracked work must be in the list. The first pass had no untracked half at all in its method, and
most of the Crucible layer and all of the documentation were still in the working tree, so its
counts described an older tree than the one that existed.

### 2. Three buckets, then a byte compare

Each path lands in exactly one bucket: **new here** (in our list, not upstream's), **removed here**
(upstream's, not ours), or **shared**. Every shared path is then compared byte for byte after
normalising CRLF to LF, and read as Latin-1 so a non-UTF-8 file does not fail to load. A path that
differs only by line endings is identical, not modified.

`identical` is the number of shared paths that compare equal. `paths that differ` is new plus
removed plus modified, and is the headline.

### 3. Areas, not folders

Paths are grouped by prefix in one pass, and the groups add up to the total:

`Spawns/`, `Scripts/Crucible/`, `Server/Crucible/`, `Scripts/Services/Factions/`,
`Documentation/`, `Scripts/` (the rest), `Server/` (the rest), `Server.Tests/`, `Encyclopedia/`,
`Data/`, then root files and `Config/`. The first match wins, so `Scripts/Crucible/...` is never
also counted in `Scripts/`.

The **engine core** is `Server/` with `Server/Crucible/` excluded. It is reported as `.cs` files
plus `Server.csproj`, and as a share of upstream's 6,097 `.cs` files.

### 4. Lines

Two different numbers, which is why both are stated:

- **Lines in new files** — the number of LF bytes in each new file, summed. Binaries are not
  special-cased, so `Server/Crucible/Pages/favicon.ico` adds 6,751 to that area's total. Say so
  when quoting an area that holds one.
- **Churn** — `git diff --numstat` against the import, which reports added and deleted lines and
  prints `-` for a binary, so binaries contribute nothing.

`Spawns/AccurateSpawn.xml` is measured both ways: 72.2 % of every line the tracked diff had added
at the 2026-12-10 pass, and 64.7 % of the lines in new files at the 2026-12-13 pass. The two
percentages differ because the denominators do.

### 5. Percentages

"0.25 % of upstream" means counted engine `.cs` files divided by 6,097. Percentages of "the import"
use 6,178 `.cs`. A percentage without its baseline is meaningless, so write the baseline or leave
the percentage out.

## The commands

The 2026-12-10 pass ran these, in this order, on a clean tree:

```bash
git status --porcelain                                   # must print nothing before measuring
git rev-list --count HEAD                                # 29 commits
git diff --numstat edebd10 -- Server/ ':(exclude)Server/Crucible'   # engine core
git diff --numstat edebd10 -- Scripts/                   # script layer, Crucible included
git diff --name-only edebd10 | grep -c '\.cs$'           # .cs touched against the import
git diff --numstat edebd10 | awk -F'\t' '$1!="-" {n++; a+=$1; d+=$2} END {print n, a, d}'
awk 'END {print NR}' Spawns/AccurateSpawn.xml            # 261,017
```

Two traps in that list:

- **Always pass `-F'\t'` to `awk` on `--numstat`.** The default field separator is whitespace, so
  any path with a space (`Scripts/Services/New Magincia/...`) is split and silently dropped. That
  one mistake turned 252 `Scripts/` paths into 231 on the first attempt.
- **Binaries print `-`.** Sum them as zero or skip them, but say which you did.

The upstream side needs the clone:

```powershell
git clone https://github.com/TrueUO/TrueUO $env:TEMP/trueuo
powershell -NoProfile -ExecutionPolicy Bypass -File .freebuff/divergence.ps1
```

The script writes `new.txt`, `removed.txt` and `modified.txt` to `$env:TEMP/div` and prints the
counts. It reads every shared file in full, so it is the slow half of the pass, and it needs both trees on
the same machine.

## Measure names

| Name in the report | Means |
| --- | --- |
| Paths that differ | New plus modified plus removed, against upstream |
| Identical paths | Shared paths whose bytes match after CRLF normalisation |
| `.cs` paths that differ | The same three buckets, filtered to `.cs` |
| Engine core | `Server/` minus `Server/Crucible/`: modified and new `.cs` plus `Server.csproj` |
| Lines in new files | LF bytes summed over new files, binaries included |
| Lines changed in shared files | `numstat` added and deleted over modified paths |
| `.cs` touched against the import | Modified, new and deleted `.cs` in `git diff edebd10` |

## Decisions

- **Two baselines, both reported.** The import is reproducible offline and shows this fork's own
  work; upstream is the tree a merge would reconcile against. Reporting only one of them is what
  made the second pass look better than it was.
- **Byte compare for upstream, `git diff` for the import.** Upstream is not a remote of this
  repository, so there is no commit to diff against; the import is a commit, so `git diff` is exact
  and fast.
- **Normalise line endings before comparing.** The tree is CRLF on disk and upstream is CRLF in the
  clone, but a checkout on another machine may not be; without normalisation a settings change
  looks like 6,000 changed files.
- **Group by area in one pass.** Every published table sums to the total, so a reader can check the
  arithmetic instead of trusting it.
- **Leave the dated passes in place.** The report keeps sections 1–9 as measured and restates only
  where a number moved, so a reader can see what changed and why rather than a number with no
  history.
- **Do not count the eight ignored `Scripts/Custom` scripts.** They are personal shard content,
  deliberately outside version control (see section 10.4 of the report). A clone does not have
  them, so counting them would describe a tree nobody else can check out. The set was ten until
  2026-12-11, when `FounderGiftBox.cs` and `FounderTitleDeed.cs` were tracked: `PromoCodeSystem`
  constructs `FounderPromoBox`, so an ignored definition made a clone fail to compile. A tracked
  file may not reference an ignored type; check that before removing another definition.
- **State the commit when quoting a number.** A measurement belongs to a tree. The 2026-12-10 pass
  measured `040d0d0` and the tree moved one README commit to `e6a8145` with no change to any count.
- **The two large binaries stay as they are.** Decided by the project owner on 2026-12-14.
  `Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll` stays tracked because a fresh clone cannot
  build `Scripts` without it and the spawn-manager page renders its map with it.
  `Spawns/all_spawns.json` stays ignored because players import their own spawn definitions
  during `[BuildWorld`. Neither is a candidate for removal, and neither is a gap.

## Rejected alternatives

- **`git remote add upstream` + `git fetch` + `git diff`.** Fast and incremental, but it puts a
  second history inside `.git` and mixes two histories a reader then has to untangle. A temporary
  clone leaves the repository untouched and is thrown away with `$TEMP`.
- **Comparing only tracked files.** Misses uncommitted work, which was most of the Crucible layer
  and the documentation when the first pass was written.
- **Hashes instead of a byte compare.** A hash says whether two files differ; it does not say by
  how much, and the per-area line tables need the size of the change.
- **Counting files only.** `Spawns/AccurateSpawn.xml` is one file and 261,017 lines; a file count
  would call it noise.
- **Counting lines with `wc -l` on Windows.** Line endings differ between checkouts; counting LF
  bytes in the file is stable and needs no text decoding.
- **A single "divergence score".** A weighted score hides which decision it moves. The audit
  reports the counts and lets the reader weigh them.

## Verification status

**Current, measured 2026-12-20.** These are the only figures on this page that describe the tree
today, and the only ones `README.md` quotes. Every dated record below them is history.

- **Upstream baseline:** `7827f45` (2026-12-06), from a fresh clone made 2026-12-20: 6,436 paths,
  6,097 `.cs`. It still has not moved since the November import, so every difference is ours.
- **Our tree:** `e9451f2` plus the uncommitted Factions, Ethics and documentation edits, 61
  commits: 7,014 paths, 6,502 `.cs`.
- **Paths that differ:** 742 = 11.5 % of upstream's paths — 598 new, 124 modified, 20 removed.
  6,292 identical.
- **`.cs` that differ:** 518 of 6,502 = 8.0 % (408 new, 107 modified, 3 removed).
- **Engine core:** **23 `.cs`** — seventeen modified at **+1,093/−53**, plus six new files
  (`LoginThrottle.cs` 168, `RegistrationThrottle.cs` 156, `ConfigEditor.cs` 557, `BackupStore.cs`
  789, `RewardHoldLock.cs` 75, `WorldLock.cs` 447; 2,192 lines) — and `Server.csproj` (+11/−3)
  with it: 24 paths, **0.38 %** of upstream's `.cs`. `Server/Main.cs` is +517/−32 of the churn,
  `Server/EventSink.cs` +130/−4 for the event hooks, `Server/Network/Compression.cs` +157 for the
  Huffman decoder and `Server/Item.cs` +70 for the item hardening.
- **Lines in new files:** 466,140, of which `Spawns/` is 267,388 and `Spawns/AccurateSpawn.xml`
  alone is 261,017 (56.0 %). `Server/Crucible/Pages/favicon.ico` adds 6,751 and the committed
  `Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll` adds 5,200, and it is tracked on purpose:
  `Scripts.csproj` references it and `Web/SpawnMapRenderer.cs` draws the spawn-manager map with
  it. The rest is code, pages, data and documentation.
- **Outside those trees:** 123 new `.cs` beyond Crucible, factions and tests; 90 modified `.cs`
  outside `Server/`.
- **The 20 removed paths, named.** Every one is accounted for, and no product code was lost:
  - eight vendor `.dll` files: `zlibwapi32.dll`, `zlibwapi64.dll`, the root
    `Microsoft.Win32.SystemEvents.dll` and five copies under `runtimes/`;
  - the TrueUO project files, which this fork replaced: `TrueUO.sln`, `TrueUO.sln.DotSettings`,
    `Application/TrueUO.cs`, `Application/TrueUO.csproj`, `Application/trueuo.ico`,
    `TrueUO.deps.json`, `TrueUO.runtimeconfig.json` and `.travis.yml`;
  - `Data/Binary/Bounds.bin`, which `[GenBounds` writes and `Server/ItemBounds.cs` only reads;
  - `Data/SpawnDefinitions.xml`, 21 lines, retired on 2026-12-08; `SpawnGroup`'s static
    constructor returns when the file is missing;
  - the two Crystal portal gump files, merged into `CrystalPortal.cs` and
    `CorruptedCrystalPortal.cs`.

  The three removed `.cs` are `Application/TrueUO.cs` and those two gump files. `Bounds.bin` is
  absent on this machine too, so boot prints `Warning: Data/Binary/Bounds.bin does not exist`
  (line 225 of the 2026-12-14 boot log) and every tile bound stays empty until `[GenBounds` runs.
- **What moved in the Factions/Ethics change (2026-12-20, after the documentation review):**
  30 new paths — 28 `Scripts/Services/Ethics/**` `.cs` files and 2 documentation pages — took the
  tree from 6,984 to 7,014 files and 6,474 to 6,502 `.cs`. Paths that differ rose 712 → 742, new
  568 → 598, modified stayed 124, removed stayed 20; identical stayed 6,292. `.cs` differing rose
  490 → 518 (new 380 → 408, modified 107, removed 3). New-file lines rose 463,817 → 466,140
  (28 Ethics files 1,966 lines; two documentation pages 357 lines), and the AccurateSpawn share
  fell 56.3 % → 56.0 %. Engine core and the modified-path count are unchanged; the edits to
  Faction, BaseCreature, PlayerMobile, PrototypeGraph, NodeContentSource, tests and existing
  documentation sit inside paths already in the tree, so they add no new paths beyond the 30
  above.
- **What moved since the 2026-12-17 pass:** four commits after `8cc197a`:
  `9b2a318` (void creature spawn leak fix), `d9c3f42` (security hardening and runtime-error
  cleanup), `2052b73` (portable paper doll rendering for Linux) and `e9451f2` (Wanda live-check
  documentation), plus this documentation review pass. Paths that differ rose 622 → 712
  (+90): new 500 → 568 (+68), modified 102 → 124 (+22), removed 20 unchanged; identical paths
  fell 6,314 → 6,292 and `.cs` that differ rose 434 → 490 (+56: new 346 → 380, modified
  85 → 107). The engine went from 19 to 23 `.cs`: fifteen → seventeen modified `.cs` (`Config.cs`
  and `Items/Container.cs` now differ from upstream as well), churn +905/−40 → +1,093/−53;
  `BackupStore.cs` grew 561 → 789 lines, `WorldLock.cs` 321 → 447, and `RegistrationThrottle.cs`
  (156) and `RewardHoldLock.cs` (75) joined the four earlier files, taking new core lines
  1,607 → 2,192. New `.cs` outside Crucible, factions and tests rose 90 → 95 and modified `.cs`
  outside `Server/` rose 70 → 90. Our tree grew 6,916 → 6,984 files and 6,440 → 6,474 `.cs`;
  lines in new files rose 435,243 → 463,817, and the AccurateSpawn share fell 60.0 % → 56.3 %
  because the documentation and Crucible layers grew. This pass also includes the documentation
  review: corrected system pages across both documentation trees, plus README, licensing and
  this page.
- **What moved at the 2026-12-13 pass:** 31 paths — 23 new and 8 that moved from identical to
  modified. The new work is the condemned-housing system (16 files: `Config/Idoc.cfg`, `Condemn.cs`,
  `IdocStage.cs`, ten files under `Scripts/Multis/Houses/Idoc/`, two documentation pages and one
  test), backup retention (`BackupRetention.cs`, its test and the `AutoSave.cfg` keys),
  `Server.Tests/WebAccessRulesTests.cs`, the two `AssemblyInfo.cs` files and
  `Server/Crucible/Pages/mobile-bar.html`. The IDOC work changes `BaseHouse.cs`, `HouseSign.cs` and
  `DynamicDecay.cs`, and the backup retention changes `Scripts/Misc/AutoSave.cs`; `git diff --stat`
  names the rest of the eight.

### Why the engine count reads 13, 14, 15, 16, 19 or 23 in older records

One number was asked of three different measurements, so the history cannot be lined up without
saying which is which:

- **14 paths (2026-12-10) and 15 paths (2026-12-11), import baseline.**
  `git diff --numstat edebd10 -- Server/ ':(exclude)Server/Crucible'` counts modified, added and
  deleted paths together, against the import commit.
- **Thirteen modified plus the throttle (a 2026-12-11 re-check).** The same import diff read as
  14 `.cs`: thirteen modified, +667/−29, and the new `LoginThrottle.cs`.
- **Fourteen modified plus the throttle (2026-12-12 and 2026-12-13).** The byte compare
  against upstream, where a path counts only if its bytes differ. Its 14th file is
  `Server/Timer/Timer.TimerWheel.cs`, one line each way, which the earlier re-check found
  identical: 14 modified `.cs`, 15 `.cs` with `LoginThrottle.cs`, 16 paths with `Server.csproj`.
  The churn rose from +680 to +722 between those two passes, because `Server/EventSink.cs` gained
  the damage and melee events and `Server/Mobile.cs` raises them.
- **Fifteen modified plus the throttle (2026-12-14).** The newest modified file is
  `Server/Network/Compression.cs`, +157/−0: the decode half of the Huffman table, written so the
  headless client can read our own packets. That makes 16 `.cs`, +879/−40, and 17 paths with
  `Server.csproj`, at 0.26 %.
- **Fifteen modified plus four new files (2026-12-17).** The byte compare against upstream
  counts 15 modified `.cs` at +905/−40, plus `LoginThrottle.cs` (168), `ConfigEditor.cs` (557),
  `BackupStore.cs` (561) and `WorldLock.cs` (321) = 19 `.cs`, 1,607 new lines, and 20 paths with
  `Server.csproj`, at 0.31 %. A README snapshot at `73f5699` on 2026-12-14 had 19 `.cs` at
  +894/−40; the extra +11 lines are the systemd guard in `Server/Main.cs`.
- **Seventeen modified plus six new files (2026-12-20, current).** The byte compare counts 17
  modified `.cs` at +1,093/−53, plus `LoginThrottle.cs` (168), `RegistrationThrottle.cs` (156),
  `ConfigEditor.cs` (557), `BackupStore.cs` (789), `RewardHoldLock.cs` (75) and `WorldLock.cs`
  (447) = 23 `.cs`, 2,192 new lines, and 24 paths with `Server.csproj`, at 0.38 %.

Only the current block above describes today. The records that follow are kept as measured, and
none of their engine figures is a measurement of the tree as it stands.

### Past passes

- **2026-12-17, upstream (previous current block).** The clone was still `7827f45`. The tree was
  `8cc197a` plus follow-up fixes, 57 commits: 6,916 files, 6,440 `.cs`. 622 paths differed
  (500 new, 102 modified, 20 removed), 6,314 identical, 434 `.cs` differing; engine 19 `.cs`
  (15 modified at +905/−40 plus four new, 1,607 lines), 20 paths, 0.31 %. New files: 435,243
  lines, of which `Spawns/AccurateSpawn.xml` was 261,017 (60.0 %). New `.cs` outside Crucible,
  factions and tests: 90. Modified `.cs` outside `Server/`: 70. The work since the 2026-12-14
  pass was the config editor, backup store and world lock, the session store and panel audit,
  the Wanda framework, page and `Wanda.zip`, six engineering documents and four user pages,
  `cuo-probe/`, account registration and password change, MyRunUO paperdolls, event reward
  holds, headless scenarios and daily play-time/gap tests.
- **2026-12-14, later README snapshot at `73f5699` (not recorded here at the time):** 598 paths
  differ (480 new, 98 modified, 20 removed), 6,318 identical, 420 `.cs` differing; engine 19 `.cs`
  (15 modified at +894/−40 plus four new, 1,607 lines), 20 paths, 0.31 %. Our tree: 6,896 files,
  6,430 `.cs`. New files: 419,748 lines, of which `Spawns/AccurateSpawn.xml` is 261,017 (62.2 %).
- **2026-12-14, upstream.** The clone was still `7827f45`. 581 paths differ (463 new, 98 modified,
  20 removed), 6,318 identical, 410 `.cs` differing; engine 15 modified at +879/−40 plus the
  throttle, 17 paths, 0.26 %. Our tree: `3263f1e`, 6,879 files, 6,420 `.cs`. New files: 414,851
  lines, of which `Spawns/AccurateSpawn.xml` is 261,017 (62.9 %). New `.cs` outside Crucible,
  factions and tests: 84. Modified `.cs` outside `Server/`: 66.
- **2026-12-13, upstream.** The clone was still `7827f45`. 542 paths differ (425 new, 97 modified,
  20 removed), 6,319 identical, 379 `.cs` differing; engine 14 modified at +722/−40 plus the
  throttle, 16 paths, 0.25 %. Our tree: `8d08792`, 6,841 files, 6,390 `.cs`. New files: 403,552
  lines, of which `Spawns/AccurateSpawn.xml` is 261,017 (64.7 %). New `.cs` outside Crucible,
  factions and tests: 58. Modified `.cs` outside `Server/`: 66.
- **2026-12-10, import baseline.** The commands above ran on a clean tree at
  `e6a8145`, 29 commits: 428 paths differ from `edebd10`, +357,909/−6,824; 312 `.cs` touched; engine
  core 14 paths, +574/−19; `Documentation/` 57 files, +13,870.
- **2026-12-10, upstream.** The clone was `7827f45`; `.freebuff/divergence.ps1`
  produced 472 differing paths (366 new, 86 modified, 20 removed), 6,330 identical, 335 `.cs`
  differing, and that pass counted 14 `.cs` at +412/−26, 0.23 %.
- **2026-12-11, import baseline.** Clean tree at `53ab3f0`, 37 commits:
  438 paths differ from `edebd10`, +361,575/−6,704; 315 `.cs` touched; `Scripts/` 254 paths,
  +56,439/−5,472; engine core 15 paths, +840/−31.
- **2026-12-11, upstream.** The clone was still `7827f45`, 6,436 paths and 6,097
  `.cs`, so upstream had not moved and every difference is ours. The helper produced 486 differing
  paths (377 new, 89 modified, 20 removed), 6,327 identical, 342 `.cs` differing, and that pass
  counted 15 `.cs` at +678/−38, 0.25 %. Our tree then: 6,793 files, 6,360 `.cs`. New files:
  379,829 lines, of which `Spawns/AccurateSpawn.xml` is 261,017 (68.7 %). New `.cs` outside
  Crucible, factions and tests: 44. Modified `.cs` outside `Server/`: 59.
- **2026-12-11, again on `a1f5262`**, with a fresh clone of upstream that was
  still `7827f45`. 489 paths differ (380 new, 89 modified, 20 removed), 6,327 identical, 343 `.cs`
  differing, our tree 6,796 files and 6,361 `.cs`. New files: 387,032 lines; `Spawns/AccurateSpawn.xml`
  is 261,017 of them (67.4 %). The three paths added since the earlier pass are
  `Spawns/AccurateSpawn.rar`, `Spawns/OverlandRegs.xml` and `Server.Tests/XmlConverterTests.cs`.
- **What moved since 2026-12-10.** Paths that differ went 472 → 486, new 366 → 377, modified
  86 → 89, identical 6,330 → 6,327; `.cs` differing 335 → 342. The engine went from 14 files at
  +412/−26 to the 15 paths that pass reported at +678/−38 (its `.cs` half does not reproduce, see
  "Why the engine count reads 13, 14, 15, 16 or 19"): the two "Core Thread Usage Optimizations" commits
  added +261/−10 to `Server/Main.cs` and +5/−2 to `Server/Network/Packets.cs`, and the fifteenth
  path is `Server/Timer/Timer.TimerWheel.cs` (one line).
- **The old engine churn figures do not reproduce.** Re-measuring `e6a8145` file by file gives
  more than the +412 added that pass reported, and the `.cs` half of the 2026-12-11 +678/−38 does
  not match a re-check either. Both numbers belong to trees and file sets that no longer exist:
  history, not a baseline to diff against.
### Scope and limits

- **Nothing was built or started for the audit.** It reads files and `git` only, so no claim here
  depends on the shard running.
- **Not verified:**
  - binary and data assets (`Ultima.dll`, maps, `Saves/`, the client data) were not compared, only
    source and project files;
  - the upstream comparison is case-sensitive path matching on Windows, so a case-only rename
    would be missed;
  - `.gitignore` hides `*.json`, so `Spawns/all_spawns.json` and any other authored JSON outside
    `Encyclopedia/` and the three tracked `Data/*.json` files are invisible to the audit. That is
    deliberate: the shard writes `Spawns/`, and players import their own definitions during
    `[BuildWorld`;
  - the eight ignored `Scripts/Custom` scripts are on disk and in no list;
  - `Tools/` and `Documentation/Engineering/ghost-site.md` are git-ignored, so the website client
    and its page exist on this machine and in no clone, and the audit never sees them;
  - the PowerShell helper was run for the upstream side only; the import figures on this page were
    checked with `git` commands, not with that script.

## Known gaps and next step

- **The method is a page and an ignored script, not a tool.** A committed script would make the pass
  one command, but the upstream clone stays a manual step either way, and a script in the repo
  would be a fourth copy of rules that already live here. Left open deliberately.
- **The dated passes are outside the repository.** A clone can read this page and the summary in
  `README.md`, but not the pass-by-pass tables. If they are lost, the method still reproduces the
  current numbers.
- **Quoted numbers rot.** Several places in `README.md` carry them: the engine sentence, the
  "Status at a glance" table, the distance table, the merge-cost paragraph and the licence count.
  The next step for any pass is to update, in one change: a new section in the report, the
  "Last measured" line here, and those README places.
- **The audit counts size, not meaning.** One XML file dominates every percentage, and a 200-line
  page weighs less than a 261,000-line data file in every table here. Read the names, not only the
  totals.
