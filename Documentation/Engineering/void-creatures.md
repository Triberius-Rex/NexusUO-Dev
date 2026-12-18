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
A mutation has a 5% chance to call `SpawnOrtanords`, which adds one unowned
`Ortanord` nearby.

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
| `Scripts/Mobiles/Void Creatures/BaseVoidCreature.cs` | `PlayerRangeSensitive`, `OnThink`, `MutateGrouped`, `Mutate`, `SpawnOrtanords`, `Delete`, `m_EvolutionCycle`, save fields |
| `Scripts/Mobiles/Void Creatures/{Anlorvaglem,UsagralemBallem,Vasanord,Anlorzen,Anlorlem,Anzuanord,Relanord,Ballem,Betballem,Korpre}.cs` | Each stage's `Evolution`, `Stage` and AI stats |
| `Scripts/Mobiles/Normal/Ortanord.cs` | The bonus creature created by `SpawnOrtanords`; it derives from `BaseCreature`, not `BaseVoidCreature` |
| `Scripts/Mobiles/AI/BaseAI.cs` | `BaseAI` constructor and `AITimer.OnTick`: sector check only when `PlayerRangeSensitive` is true; `Deactivate` |
| `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | `Ownership`, `TransferOwnership`, `CleanupLeakedVoidCreatures`, `IsLeakedVoidCreature`, `HandleVoidCleanupAfterWorldSave`, `HandleMobileDeath` |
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
first. The legacy `XmlSpawner` branch in `BaseVoidCreature.Delete` stays as it
was; JSON-spawned creatures never set `Spawner` to an `XmlSpawner`.

A creature with no attachment (for example one released from a node by taming)
gets no ownership from `TransferOwnership`; it stays a wild creature and a
wild kill does not queue a node respawn.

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
- **Do not call `HandleMobileDeath` from `Delete`.** That path decrements
  `CurrentCount`, queues a respawn and advances progressive tiers. None of that
  should happen for an evolution.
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
- **Not verified:** no live mutation was observed. No player or staff character
  was on TerMur to watch a creature evolve and check its `JsonSpawnerAttachment`
  and the node's `CurrentCount`; the ownership transfer is built and reviewed,
  not seen in a running shard. The saved void count after the cleanup was not
  re-parsed from `Saves/Mobiles`; the proof of cleanup is the boot log and its
  marker, plus the loop rate.

## Known gaps and next step

- **`SpawnOrtanords` still creates unowned `Ortanord`s.** The 5% bonus on a
  mutation is not tied to the node, is not counted against the node's cap, and
  is not capped directly. The 287 existing ones were removed by the one-time
  sweep, and new ones sleep like other creatures, but they can still accumulate
  slowly. Tying them to the node or capping them per mutation is the next
  decision if they become visible again.
- **The sweep is one-time.** After the marker exists, a void creature placed on
  purpose with `[add` or spawned by another script is not removed on later
  boots. Deleting `Saves/Misc/void-leak-cleanup.txt` makes the next boot sweep
  again (and would remove those creatures too).
- **Legacy XML spawner path is unchanged.** The `XmlSpawner.SpawnedObjects`
  swap in `BaseVoidCreature.Delete` remains, but the current world uses the JSON
  spawn engine, so only `TransferOwnership` applies to live spawns.
