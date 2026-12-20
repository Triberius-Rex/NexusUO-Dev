# Void creatures (TerMur)

## Purpose and the problem it solves

The TerMur void creatures are a small evolving creature family. A `Korpre`
(stage 0) mutates along one of three paths, two more stages each:

| Evolution | Stage 0 | Stage 1 | Stage 2 | Stage 3 |
| --- | --- | --- | --- | --- |
| Killing | `Korpre` | `Betballem` | `Ballem` | `UsagralemBallem` |
| Grouping | `Korpre` | `Anlorzen` | `Anlorlem` | `Anlorvaglem` |
| Survival | `Korpre` | `Anzuanord` | `Relanord` | `Vasanord` |

`BaseVoidCreature.OnThink` checks `m_NextMutate` every think while the AI is
awake, and after 30 to 120 seconds (`MutateCheck`) tries `MutateGrouped`, then
`Mutate(VoidEvolution.Survival)` if no group changed it first. `Mutate` creates
the next stage with `Activator.CreateInstance`, moves it to the old creature's
place, copies `Home`, `RangeHome` and `BuddyMutate`, and deletes the old mobile.
A mutation calls `SpawnOrtanords` twice, once before and once after the new
creature is placed, each time with a 5% chance. The bonus `Ortanord` takes a
slot on the same spawn node and entry as the creature that produced it, so it
is counted and replaced like the node's other creatures.

Two defects on 2026-12-17 made this family expensive and growing on TerMur
(map 5):

1. **Stage-3 creatures never slept.** `BaseVoidCreature.PlayerRangeSensitive`
   returned `Evolution != VoidEvolution.Killing && Stage < 3`. That is false
   for stage 3 (`Anlorvaglem`, `UsagralemBallem`, `Vasanord`) and also for the
   Killing stages 1 and 2 (`Betballem`, `Ballem`). `BaseAI`'s constructor and
   `AITimer.OnTick` read `PlayerRangeSensitive` before the sector check, so
   those creatures kept an AI timer on inactive sectors for the life of the
   shard. The save held **1,472 void mobiles on map 5**: 724 `Anlorvaglem`,
   382 `UsagralemBallem`, 292 `Ortanord`, 39 `Korpre`, 18 `Anlorlem`, and
   smaller counts of the rest, in clusters around `(1174, 3316)` and
   `(1072, 3127)`. With no player on TerMur the `[Core]` line read
   **4,650–4,900 passes in 60 s** (target is 6,000), with worst passes of
   **1,067–1,344 ms**, timer work of **3.0–3.4 ms/pass**, and CPU of
   **21–27%** of one core. The player then online was at Trammel `(5458, 1158)`.
   Stack samples showed `AITimer.OnTick` → `BaseAI.Think` → `MeleeAI` /
   `AcquireFocusMob` → `Map.LineOfSight` as well as `TileMatrix.GetLandBlock`.
2. **Mutants were not owned by their spawner.** The JSON spawn engine gives
   every spawned mobile a `JsonSpawnerAttachment` and an `Ownership` record.
   `Mutate` did not copy either to the new creature, and the old creature's
   `Delete()` is not a death (`BaseCreature.OnDeath` is the only caller of
   `JsonSpawnerEngine.HandleMobileDeath`). The node saw its old creature gone
   and queued a replacement after its normal delay, while the new creature
   stayed in the world unowned. Repeating mutations left **1,404** unowned void
   creatures in the save (723 `Anlorvaglem`, 380 `UsagralemBallem`, 287
   `Ortanord`, 14 `Anlorlem`).

## File map

| File | Owns |
| --- | --- |
| `Scripts/Mobiles/Void Creatures/BaseVoidCreature.cs` | `PlayerRangeSensitive`, `OnThink`, `MutateGrouped`, `Mutate`, `SpawnOrtanords`, `m_EvolutionCycle`, save fields |
| `Scripts/Mobiles/Void Creatures/{Anlorvaglem,UsagralemBallem,Vasanord,Anlorzen,Anlorlem,Anzuanord,Relanord,Ballem,Betballem,Korpre}.cs` | Each stage's `Evolution`, `Stage` and AI stats |
| `Scripts/Mobiles/Normal/Ortanord.cs` | The bonus creature created by `SpawnOrtanords`; it derives from `BaseCreature`, not `BaseVoidCreature` |
| `Scripts/Mobiles/AI/BaseAI.cs` | `BaseAI` constructor and `AITimer.OnTick`: sector check only when `PlayerRangeSensitive` is true; `Deactivate` |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | `Ownership`, `TransferOwnership`, `AttachBonusOwnership`, `CleanupLeakedVoidCreatures`, `IsLeakedVoidCreature`, `HandleVoidCleanupAfterWorldSave`, `HandleMobileDeath` |
| `Saves/Misc/void-leak-cleanup.txt` | The one-time cleanup marker and its type counts |
| `Documentation/Engineering/void-creatures.md`, `Documentation/user/void-creatures.md` | This page and its user counterpart |

## How it works

### Sleeping with the sector

`BaseVoidCreature.PlayerRangeSensitive` is now `true` for every stage and
evolution. The normal sector rules in `Documentation/Engineering/sector-activation.md`
then apply: an inactive sector stops the `AITimer` through `BaseAI.Deactivate`,
and `OnSectorActivate` starts it with zero delay when a player brings the sector
back. Stage-3 creatures on TerMur now cost nothing while no player is near them,
and the same rule stops the Killing stages 1 and 2 that the old expression also
kept awake.

### Mutation keeps the node slot

`BaseVoidCreature.Mutate` calls `JsonSpawnerEngine.TransferOwnership(this, bc)`
after moving the new creature and copying `Home`, `RangeHome` and `BuddyMutate`,
and before `Delete()`:

1. The old mobile's `JsonSpawnerAttachment` is read (`FindAttachment`).
2. A new attachment with the same `SpawnerId`, `SpawnEntryId` and `TemplateName`
   is attached to the new mobile with `XmlAttach.AttachTo`; the old attachment is
   deleted.
3. The old `Ownership` record is moved from the old mobile to the new one, and
   the node's `ActiveSpawnState` unregisters the old entity and registers the new
   one.
4. `entry.CurrentCount` is **not** changed. One creature became one creature, so
   the node keeps its full population and does not queue a replacement.
5. `Delete()` on the old mobile is a plain delete, not a death, so
   `HandleMobileDeath` is not called and no respawn is queued.

The attachment still names the entry's original template; the entry is resolved
by `SpawnEntryId`, and `HandleMobileDeath` resolves it from the ownership record
first. `BaseVoidCreature` no longer overrides `Delete`; the old `XmlSpawner`
branch and its `_MutateTo` field were removed because this shard uses the JSON
spawn engine and does not use `XmlSpawner`. `Mutate` calls the normal
`Mobile.Delete` after `TransferOwnership`, and `HandleMobileDeath` is not called
by that delete.

A creature with no attachment (for example one released from a node by taming)
gets no ownership from `TransferOwnership`; it stays a wild creature and a
wild kill does not queue a node respawn.

### Bonus Ortanords take a node slot

`BaseVoidCreature.SpawnOrtanords` builds an `Ortanord`, picks a free tile within
5 tiles, and moves it to the world. It then calls
`JsonSpawnerEngine.AttachBonusOwnership(ortanords, this)`. If the source
creature has a `JsonSpawnerAttachment` whose `SpawnerId` resolves to an
`ActiveSpawnState` and an entry (`ResolveSpawnEntry`), the engine:

1. Attaches a new `JsonSpawnerAttachment` to the `Ortanord` with the source's
   `SpawnerId` and the entry's `EntryId` and `TemplateName` `Ortanord`.
2. Adds an `Ownership` record for the `Ortanord` and registers it in the
   node's `LiveEntities`.
3. Increments `entry.CurrentCount`.

If any step fails (no attachment, unknown node, no entry), `SpawnOrtanords`
deletes the `Ortanord` and returns without the bolt effect. A creature with no
node, such as a wild or released one, therefore leaves no bonus at all.

When the `Ortanord` dies, `HandleMobileDeath` decrements its entry and queues a
replacement of that entry on the node's delay. If the node has room, the queued
respawn brings a normal creature, not another `Ortanord`: on a non-capped node
`FillPopulation` refills the parent's entry (`Korpre`, `Anlorlem`, and so on),
while on a `TotalCap` node `FillCappedPool` picks any entry with room by weight
(all current TerMur void nodes use `TotalCap`). A progressive node counts the
kill toward tier advancement like any other kill. At a restart,
`RebuildOwnershipGlobal` counts each attached creature through its attachment,
so the slot is still counted after the world loads.

The count stays bounded. A bonus can push `entry.CurrentCount` above
`GetMaxPopulation(entry)` by one, and `FillPopulation` then finds `room <= 0`
and fills nothing while the count is above the ceiling, including for a queued
respawn. When the node is already at its `TotalCap`, as every TerMur void node
was on 2026-12-18, the bonus makes the node count one above the cap and its
death drops the count back to the cap; the queued respawn then finds no room and
clears with no new creature. The node fills again only after later deaths bring
the count below the ceiling. Each creature mutates at most three times and each
mutation calls `SpawnOrtanords` twice, so one lineage adds at most six
`Ortanord`s before it reaches stage 3 and stops mutating.

### Cleanup of the leak

`JsonSpawnerEngine.Initialize` calls `CleanupLeakedVoidCreatures()` after
`ReconcileWorld()` has rebuilt ownership. If `Saves/Misc/void-leak-cleanup.txt`
does not exist, it sweeps `World.Mobiles.Values` for a mobile that is:

- a `BaseVoidCreature` or an `Ortanord`,
- not deleted and not a player,
- with no `JsonSpawnerAttachment` and no `Ownership` record,
- with no `Spawner` (a legacy XML spawner still owns its creatures),
- not `Controlled`, `Summoned`, `IsStabled`, with no `ControlMaster` and no
  `Owners` (pets are spared). `Owners` is `BaseCreature`'s saved list of
  tamers. A released pet has no master but keeps that list
  (`ConfirmReleaseGump` and `BaseAI.DoOrderRelease` clear the master only), and
  `AnimalTaming` reads it: each previous owner adds 6.0 to the taming skill
  needed, up to `BaseCreature.MaxOwners = 5`. So a previously tamed, released
  void creature is spared too; the sweep only matches one that no player ever
  tamed and that also lost its node link.

Each match is deleted, and the record holds the UTC time, the deleted total and
a per-type count. The marker is plain text and is **not** written at boot. The
`HandleVoidCleanupAfterWorldSave` handler (subscribed to `EventSink.AfterWorldSave`)
writes it only when `World.LastSaveSucceeded` is true, so the marker reaches
disk only beside a saved world that no longer has the leak. `AutoSave` moves
the whole `Saves/` tree into the backup rotation before `World.Save` writes the
new tree, so the handler rewrites the marker into the live tree after each
successful save. Without that, the marker was moved into
`Backups/Automatic/Most Recent/Misc/` on the first save and the sweep would run
again on the next boot.

A marker therefore travels only with a cleaned world. A save that fails, or a
stop before the first successful save, leaves no marker in `Saves/`, and the
next boot sweeps the saved leak again. A backup taken before the cleanup has no
marker and is swept once after it is restored. On a boot that finds the marker
(the cleaned world), `CleanupLeakedVoidCreatures` loads the record and skips the
sweep without a console line; the next successful save writes it back.

## Decisions

- **Make all void creatures range-sensitive instead of only stage 3 or only
  `Anlorvaglem`.** The old expression excluded Killing stages 1 and 2 as well
  as every stage 3, and all of them are ordinary wandering creatures that have
  no reason to think while their sector is inactive. A per-type override would
  have kept the same trap for the next stage added.
- **Transfer ownership instead of letting the node replace the mutant.** The
  node already counts the slot. If `Mutate` left the old creature in
  `Ownership` while deleting it, the count would overstate the population; if it
  released the slot, the node would replace it and the mutant would remain an
  extra creature. Moving the record and attachment keeps one creature per slot
  with no count arithmetic.
- **Do not call `HandleMobileDeath` when an evolution replaces the old
  creature.** That path decrements `CurrentCount`, queues a respawn and advances
  progressive tiers. None of that should happen for an evolution, so `Mutate`
  removes the old mobile with a plain `Mobile.Delete`.
- **A file marker and a boot sweep, not a staff command.** The shard has no
  game console input in this environment, and the leaked creatures cost CPU
  until they are deleted. Writing a marker in `Saves/Misc`, and only after a
  saved world holds the cleanup, keeps the sweep tied to the world it cleaned:
  a restored backup from before the fix has no marker and is swept on its next
  start, and a failed or skipped save does not mark an uncleaned world as clean.
  The earlier version wrote the marker at boot and on `WorldSave`, which ran
  even when `World.Save` returned false; a crash before the first save, or a
  backup taken during it, could then pair the marker with a world that still
  had the leaked creatures. A marker outside `Saves/` would survive a backup
  restore and leave the restored leak in place. The alternative of a
  `[SpawnPurge`-style command (dry run then `confirm`) was rejected for this
  change because nothing could type it; the sweep still logs to the shard
  console (`[VoidCleanup] deleted …`).
- **Include `Ortanord` in the sweep.** It is not a `BaseVoidCreature`, but every
  `Ortanord` in the save came from `SpawnOrtanords` or a spawn node; the 287
  without an attachment were part of the same mutation leak.
- **Tie a bonus `Ortanord` to its node's slot instead of capping the number a
  mutation can add.** A cap of one per mutation would only remove the second of
  the two 5% rolls; it would not stop growth, because every new creature the
  node spawns can mutate and add another unowned `Ortanord`. A separate
  per-node bonus counter would need its own saved state and cap rule. Using the
  existing `CurrentCount`, attachment and `Ownership` record makes the node
  count the bonus, keep the count across a restart, and queue a replacement on
  its death through the same path as every other creature. The cost is that,
  when the node has room, a killed bonus comes back as the node's own template,
  not as an `Ortanord`, and its kill can count toward a progressive node's
  tier; both follow from treating it as a normal occupant of that slot.

## Verification

- **Built:** `dotnet build NexusUO.sln -v q` on 2026-12-17, 0 warnings,
  0 errors. This was the second build; the first build before the WorldSave
  handler was also 0 warnings, 0 errors.
- **Cleanup ran, observed in the shard output.** The old shard was stopped with
  `shutdown.request` (gone in 4 s), rebuilt and started with stdout redirected
  to a temp log. The first boot printed:
  `[VoidCleanup] deleted 1404 leaked void creature(s): Anlorvaglem=723,
  UsagralemBallem=380, Ortanord=287, Anlorlem=14`.
  `Saves/Misc/void-leak-cleanup.txt` held `version=1`, `utc=2026-12-17T23:09:48.8567818Z`,
  `deleted=1404` and those four type counts.
- **Loop rate recovered.** The first `[Core]` minute (includes world load) read
  `5,334 passes in 60.0 s (88.9/s); work median 0.05 ms, p95 0.45 ms, worst
  167.01 ms; cpu 17.58%; timer 0.17 ms/pass; gc 25/6`. The next minute read
  `6,001 passes in 60.0 s (100.0/s); work median 0.05 ms, p95 0.45 ms, worst
  24.22 ms; cpu 1.61%; timer 0.14 ms/pass; gc 2/1`. Before the fix the same
  shard read 4,650–4,900 passes, worst 1,067–1,344 ms, timer 3.0–3.4 ms/pass
  and 21–27% CPU. The player was not in TerMur in either reading, so this
  measures the idle-sector cost the leak created.
- **Persistence, observed after a save and restart.** The first `shutdown.request`
  save finished in 0.31 s and moved the marker to
  `Backups/Automatic/Most Recent/Misc/void-leak-cleanup.txt`; the marker was
  copied back and the WorldSave handler was added. The boot after that had no
  `[VoidCleanup]` line and the marker was still in `Saves/Misc`. A further
  `shutdown.request` save finished in 0.32 s and left the marker in
  `Saves/Misc/void-leak-cleanup.txt` (version 1, deleted=1404); the boot after
  that save also had no `[VoidCleanup]` line and served `127.0.0.1:2593`.
- **Marker save timing, observed after the change.** Before this change the
  marker was written at boot and on `WorldSave`; `World.Save` invokes
  `WorldSave` even when `LastSaveSucceeded` is false, so a failed save or a
  backup taken just before the save could pair the marker with a world that
  still held the leak. On 2026-12-17 the handler moved to `AfterWorldSave` with
  a `World.LastSaveSucceeded` check and boot writing was removed. Built with 0
  warnings, 0 errors. Restarted the shard (PID 39680): the boot had no
  `[VoidCleanup]` line (the existing marker was read), a save through
  `shutdown.request` finished in 0.26 s, and `Saves/Misc/void-leak-cleanup.txt`
  was rewritten at 19:00 with the same record while the marker also travelled
  in `Backups/Automatic/Most Recent/Misc/`. The next boot (PID 18592) had no
  `[VoidCleanup]` line, kept the marker, and listened on `127.0.0.1:2593`. The
  clean-boot-after-failed-save path was not exercised: no save was made to fail
  on purpose.
- **Live mutation on TerMur, observed 2026-12-18 in a copy world.** A copy of
  `Backups/Automatic/Most Recent` without `Saves/Accounts` ran on port 2594 while
  the live shard stayed on 2593, with disposable Owner account and characters
  created in the copy only. TerMur node
  `ee60a136-6d67-46de-9d2a-d15505bb5d9c` at `(456,3243,-17)` had four `korpre`
  and three `anlorlem` alive. A test character attacked an `Anlorlem` (stage 2,
  serial `0x6E2`); the `Anlorlem` killed the character, so `PlayerMobile.OnDeath`
  saw `LastKiller` as a `BaseVoidCreature` and called `Mutate(VoidEvolution.Killing)`.
  The creature's own `Evolution` is `Grouping` at stage 2, so it became an
  `Anlorvaglem` at `(456,3243,-17)`. `[XmlFind Anlorvaglem` on TerMur found two:
  the pre-existing one at `(1146,3642,-38)` and the new one at
  `(456,3243,-17)`. `[XmlFind Anlorlem` on TerMur found five; the saved spawn
  database listed six across TerMur before the run, and the baseline audit
  confirmed three at this node.
- **Node count stayed the same, observed before and after that mutation.**
  `[SpawnAudit ee60a136` at 20:18:48Z (before) and 20:20:28Z (after) both
  reported `counted=7 (mobiles=7 items=0) alive=7 (mobiles=7 items=0)
  tracked=7 queued=0`, `korpre [10-25] ceiling=25 counted=4 alive=4 queued=0`
  and `anlorlem [10-15] ceiling=15 counted=3 alive=3 queued=0`. The mutated
  `Anlorvaglem` therefore still fills the old `anlorlem` slot, and the node
  count is unchanged.
- **The new creature kept its spawner attachment, observed in the same run.**
  The full-world audit after the mutation still counted `2254` unattached mobiles
  on a facet (the same as before), and no `Anlorvaglem` appeared in its
  unattached or orphan lists. The new `Anlorvaglem` exists on TerMur and is not
  unattached, and the node's `alive` count stayed at 3 under the `anlorlem`
  entry, so it carries the `JsonSpawnerAttachment` and `Ownership` record for
  node `ee60a136`. The only other audit change was one extra `PlayerMobile` on
  `Map.Internal` (`44` vs `43`), from the dead character.
  The headless client stops on server packet `0x89` (`CorpseEquip`), so the dead
  character could not log back in while its corpse was in view; a second staff
  character in the copy ran the `[XmlFind` and `[SpawnAudit` checks. Only this
  stage 2 to stage 3 change, triggered by player death, was observed; a stage 0
  or 1 change and the natural `OnThink` timer were not waited out.
- **Bonus `Ortanord` on a copy world, observed 2026-12-18 (unmodified node).**
  A copy of `Backups/Automatic/Most Recent` without `Saves/Accounts` ran on port
  2594 with a disposable owner account and `Void Tester` character. The test
  build had temporary, test-only administrator commands `[VoidBonus`,
  `[VoidKillBonus` and `[VoidRoom` added to `JsonSpawnerGMTools.cs`; the file was
  restored and the temporary output was never built into the repository root.
  Node `ee60a136-6d67-46de-9d2a-d15505bb5d9c` on TerMur started at
  `ceiling=7 counted=7 alive=7 tracked=7 queued=0` (`korpre` 4, `anlorlem` 3).
  All eight TerMur void nodes were at their `TotalCap` in this copy.
  `[VoidBonus` called `SpawnOrtanords` on `Korpre` serial `0x6DE`; it added
  `Ortanord` `0x178` with `entry=korpre`, `entry.CurrentCount` went 4 -> 5, and
  `[SpawnAudit` then showed `counted=8 alive=8 tracked=8 queued=0 OVER`. Killing
  `0x178` gave `counted=7 alive=7 tracked=7 queued=1` (`korpre` `counted=4
  queued=1`); after the 59-60 s delay `[SpawnAudit` showed `counted=7 alive=7
  tracked=7 queued=0`, with no new creature. `FillCappedPool` found the pool at
  `TotalCap` 7 and placed nothing, so a killed bonus on a full node returns the
  count to the cap and queues no visible replacement.
- **Replacement with the parent's template, observed on a copy-only free slot.**
  `[VoidRoom` then set the same copy node's `TotalCap` to 8 and the non-parent
  `anlorlem` entry's `MinCount`/`MaxCount` to its current 3, all in memory only;
  the copy's `Spawns/all_spawns.json` was not changed. `[SpawnAudit` showed
  `ceiling=8 counted=7 alive=7 tracked=7 queued=0`, `korpre [10-25]`, `anlorlem
  [3-3]`. `[VoidBonus` on `Korpre` `0x6DE` added `Ortanord` `0x16A` and moved
  `korpre` `CurrentCount` 4 -> 5 at `counted=8 alive=8 tracked=8`. Killing
  `0x16A` gave `counted=7 alive=7 tracked=7 queued=1`; after the 59-60 s delay
  `[SpawnAudit` showed `counted=8 alive=8 tracked=8 queued=0` with `korpre`
  `counted=5 alive=5 queued=0`. The replacement was a `Korpre` (`korpre` is the
  parent's entry template), not an `Ortanord`. The orphan and unattached counts
  stayed `183` and `2254` in every audit, so the bonus and the replacement both
  carried valid node attachments.
- **Count after restart, observed in the same copy world.** The copy was stopped
  with `shutdown.request` (save finished in 0.24 s) and started again on port
  2594. `[SpawnAudit ee60a136...]` then showed `ceiling=7 counted=8 alive=8
  tracked=8 queued=0 OVER`, `korpre [10-25] counted=5 alive=5`, `anlorlem
  [10-15] counted=3 alive=3`. The count of 8 survived the restart and was
  rebuilt from the saved attachments; the copy's `Spawns/all_spawns.json` still
  held `TotalCap=7`, `korpre CurrentCount=4` and `anlorlem CurrentCount=3`, so
  `RebuildOwnershipGlobal` counted the saved mobiles and did not use the stale
  file counts.
- **Built, 2026-12-18 (final):** `dotnet build NexusUO.sln -v q` after the
  running shard was stopped through `shutdown.request`; 0 warnings, 0 errors.
  This build removes the unused `BaseVoidCreature.Delete` `XmlSpawner` branch
  and `_MutateTo` field. The shard was started again (PID 9532) and listens on
  `127.0.0.1:2593`.
- **One roll per mutation, 2026-12-19 (not yet built or tested).**
  `BaseVoidCreature.Mutate` had two 5% `SpawnOrtanords()` rolls; the second one
  after the replacement was placed was removed, so one mutation adds at most one
  `Ortanord`.
- **Not verified:** the saved void count after the cleanup was not re-parsed from
  `Saves/Mobiles`; the proof of cleanup is the boot log, its marker and the loop
  rate. The failed-save path for the cleanup marker was not forced. Taming and
  releasing a void pet in a live shard was not run; the tamed and released cases
  were checked in code only.

## Known gaps and next step

- **The sweep is one-time.** After the marker exists, a void creature placed on
  purpose with `[add` or spawned by another script is not removed on later
  boots. Deleting `Saves/Misc/void-leak-cleanup.txt` makes the next boot sweep
  again (and would remove those creatures too).
- **Bonus `Ortanords` use the parent's entry.** A tamed or killed bonus
  `Ortanord` frees a slot on the parent's entry; on a non-capped node the queued
  respawn refills that entry with its own template, while on a `TotalCap` node
  `FillCappedPool` picks any entry with room by weight. Every current TerMur
  void node is a `TotalCap` node at its cap, so a killed bonus there returns the
  node to its cap and the queued respawn places nothing. One mutation now rolls
  once, so it adds at most one `Ortanord`.
- **No legacy XML spawner handling.** `BaseVoidCreature` no longer overrides
  `Delete` and has no `XmlSpawner` branch. The shard uses the JSON spawn engine;
  a void creature on a legacy `XmlSpawner` would mutate without keeping its
  spawner slot and would get no bonus `Ortanord`, because it has no
  `JsonSpawnerAttachment`.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
