# Sector activation and creature wake-up

## Purpose

Creatures only think while the sector they stand in is **active**, and a sector
only becomes active when a player is near it. That is what keeps a world of
~25,000 spawner creatures affordable: a creature nobody can see costs nothing.
It is also why a player can walk up to a group of monsters and find them standing
still for a moment — until the sector activates, they are not running at all.

This document records where that range is decided, what was changed, and what it
costs to change it again.

The problem it solves: the wake-up radius was a compile-time constant
(`SectorActiveRange = 2`, i.e. 80x80 tiles), so tuning "how far away can a player
be before the world goes quiet" needed a source change and a rebuild.

## File map

| File | Owns |
| --- | --- |
| `Server/Map.cs` | `SectorActiveRange` (config-backed), `ActivateSectors(cx, cy)`, `DeactivateSectors(cx, cy)`, `PlayersInRange(sect, range)`; `SectorSize = 16`, `SectorShift = 4` |
| `Server/Sector.cs` | `Sector.Activate()` / `Deactivate()`, which call `OnSectorActivate` / `OnSectorDeactivate` on every mobile and item in the sector; `Sector.OnEnter` fires `m_Owner.ActivateSectors(m_X, m_Y)` the first time a player enters |
| `Server/Mobile.cs` | the virtual `OnSectorActivate()` / `OnSectorDeactivate()` hooks |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | `OnSectorActivate` → `m_AI.Activate()` when `PlayerRangeSensitive`; `OnSectorDeactivate` → `m_AI.Deactivate()`, plus the queued "return home" for spawner-bound creatures |
| `Scripts/Mobiles/Void Creatures/BaseVoidCreature.cs` | `PlayerRangeSensitive` override; since 2026-12-17 always `true`, so TerMur void creatures sleep with their sector (see `void-creatures.md`) |
| `Scripts/Mobiles/AI/BaseAI.cs` | `Activate()` (start the AI timer with `Delay = TimeSpan.Zero`), `Deactivate()` (stop it), the private `AITimer` (interval `m_Mobile.CurrentSpeed`), and every `CurrentSpeed = ActiveSpeed/PassiveSpeed` handoff |
| `Config/Server.cfg` | the `SectorActiveRange` key |

## How it works

1. A player enters a sector that held no players. `Sector.OnEnter` calls
   `Map.ActivateSectors(x, y)`.
2. `ActivateSectors` walks the `(2r+1)²` block of sectors centred on that sector
   and calls `Sector.Activate()` on each. With `r = 3` that is a
   112x112 tile box, 49 sectors; the shipped `Config/Server.cfg` sets 2, which is
   80x80 and 25.
3. `Sector.Activate()` sets `m_Active` and calls `OnSectorActivate` on every
   mobile and item it holds. `BaseCreature.OnSectorActivate` calls
   `m_AI.Activate()`, which starts the `AITimer` with **zero delay** — the first
   think happens on the next timer pulse, not after a full interval.
4. `AITimer.OnTick` re-checks `sect.Active` every tick and deactivates the AI if
   the sector went quiet, so a creature that leaves the active box stops on its
   own.
5. When the last player leaves the block, `Sector.OnLeave` →
   `Map.DeactivateSectors` → `Sector.Deactivate()` → `OnSectorDeactivate`, and
   the AI timers stop. Spawner-bound creatures that drifted out of `RangeHome + 5` queue a `GoHome_Callback` instead.

Activation and deactivation use the *same* range through `PlayersInRange`, so the
two cannot drift apart and oscillate.

`PlayerRangeSensitive` is virtual. A subclass that returns `false` opts out of
both the wake rule and the per-tick sector check in `AITimer.OnTick`, so its AI
timer runs for the life of the shard. `BaseVoidCreature` returned `false` for
Killing evolution and for stage 3; on 2026-12-17 that was changed to always
`true`, and the 1,404 creatures it had left awake were cleaned up. See
`Documentation/Engineering/void-creatures.md`.

## The change

`SectorActiveRange` was `private const int SectorActiveRange = 2;`. It is now a
lazily-read property backed by `Config.Get("Server.SectorActiveRange", 2)` — the
default kept at 2 so a missing key preserves the old behaviour:

```csharp
private static int m_SectorActiveRange = -1;

private static int SectorActiveRange
{
    get
    {
        if (m_SectorActiveRange < 0)
        {
            m_SectorActiveRange = Math.Max(0, Config.Get("Server.SectorActiveRange", 2));
        }

        return m_SectorActiveRange;
    }
}
```

The scope prefix is not decoration. `Config.LoadFile` stores every entry as
`"<FileName>.<Key>"`, so a key in `Config/Server.cfg` is `Server.SectorActiveRange`
and a key in `Config/AutoSave.cfg` is `AutoSave.Enabled`. The first version of this
change asked for the bare `"SectorActiveRange"`, which is never found: the shard
logged `Config: Warning, using default value for SectorActiveRange` at startup and
ran on the default, silently ignoring the file. Every other `Config.Get` call in
the tree uses the prefixed form; this was the only bare key.

`Config/Server.cfg` carries the key with the tile sizes written beside it. The
value is read once, on the first player entry, and cached in the field.

**The default is the old constant's value (2), so nothing changed in behaviour.**
The key exists so the value can be tried without a rebuild; no tuning is in
effect today. The slow wake-up that prompted it was observed on a staff
character teleporting between locations, which does not reproduce a player
walking up, so it was not treated as a player-facing problem.

### Cost

The active set is per player and grows with the square of the radius:

| Value | Active box | Sectors per player |
| --- | --- | --- |
| 0 | 16x16 | 1 |
| 1 | 48x48 | 9 |
| 2 (default, unchanged) | 80x80 | 25 |
| 3 | 112x112 | 49 |
| 4 | 144x144 | 81 |

Every awake creature ticks at `Mobile.CurrentSpeed`, which is `PassiveSpeed`
(0.4 s by default) until the AI has a target and switches it to `ActiveSpeed`
(0.2 s). Raising the range therefore raises both AI timer load and the number of
creatures that can wander, decay and run region logic; it is a CPU decision as
much as a gameplay one, which is why it is now a config value. Two players
standing apart each keep their own box awake, so the boxes add up.

### Why the range and not the tick rate

Alternatives considered and rejected:

- **Force `CurrentSpeed = ActiveSpeed` on sector activation.** It would make a
  newly woken creature move sooner, but it doubles the AI tick rate for *every*
  awake creature for as long as any player is nearby, not just during the first
  seconds after waking. The wake latency that actually matters here is "is the
  sector awake at all"; once it is, `BaseAI.Activate()` already starts with zero
  delay.
- **Raise `BaseCreature.DefaultRangePerception` (16).** That is the aggro radius
  — how far a creature will notice and chase a player — not the wake radius.
  Changing it changes combat balance and pathfinding load, and does nothing for
  creatures that are simply out of range of an active sector.
- **Make `PlayerRangeSensitive` false for spawner creatures.** That leaves every
  creature in the world ticking forever; on this population it is the thing the
  sector system exists to prevent. `BaseVoidCreature` did exactly that for
  Killing and stage 3 and was the source of the TerMur CPU load fixed in
  `void-creatures.md`.

Being awake is still not the same as moving: an awake creature wanders on its
own timer at `PassiveSpeed` and only switches to `ActiveSpeed` when the AI
acquires a target. A creature that has just woken will therefore stand still for
a moment before it starts to wander, even inside the box.

## Verification

**Built:** `dotnet build NexusUO.sln -o %LOCALAPPDATA%\Temp\nexus-sectors` → see
the session log; this change was compiled with the spawn-engine changes of the
same day and the build reported 0 errors (1 `NETSDK1194` out-of-tree warning).

**Key resolution verified at runtime, wake box not.** The first version asked
for the bare `Config.Get("SectorActiveRange", 2)`, which could never match the
scoped key `Server.SectorActiveRange`: every boot printed
`Config: Warning, using default value for SectorActiveRange` and the property
fell back to 2 whatever the file said. After the scope fix and a restart on
2026-12-08 that warning is gone, so the value in `Config/Server.cfg` is now the
one being applied.

No creature was watched waking at a different distance, and the file still says
`SectorActiveRange=2`, which is also the code default. So what is proven is that
the key resolves, not that raising it widens the box — that needs a run at 3 with
the AI watched at 90+ tiles.

## Gaps and next step

- Nothing to do unless the symptom is reproduced by a player walking rather than
  a staff character teleporting. If it is, raise `SectorActiveRange` to 3 in
  `Config/Server.cfg` first — that is the whole change — and only then consider
  the tick-rate or `RangePerception` levers above.
- The value is global. A dungeon with dense spawns and a wide-open ocean want
  different ranges; a per-region override is not implemented.
- Deactivation is driven by `PlayersInRange` over the same block, so changing the
  value also changes how long a sector stays awake after the player leaves.
- If the wake range turns out not to be the bottleneck, the next measurement is
  per-creature: how long after `OnSectorActivate` a `BaseCreature` first moves,
  which is `PassiveSpeed` pacing plus its wander timer, not activation.
