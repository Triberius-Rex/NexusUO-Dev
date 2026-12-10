# Game loop

## Purpose and the problem it solves

Every mobile, every timer, every packet and every spawn decision happens in one
loop, `Core.Run` in `Server/Main.cs`. That loop is what keeps the world
consistent, and it is also where an idle shard spends its CPU. This page records
how one pass works, how the loop paces itself, what that pacing cost before it was
changed, and how the cost is measured now.

The original problem: the loop spent the rest of every pass spinning on a clock.
On an idle shard it held one core at 100% for the life of the process, so a five
minute trace read as a busy shard when almost nothing was happening.

## File map

| File | Owns |
| --- | --- |
| `Server/Main.cs` | `Core.Run` (the loop and its schedule), `Core.WaitUntil` (pacing), `Core.Set` (the wake signal), `Core.RecordPass` / `ReportPasses` (the `[Core]` line), `Core.Slice` (the web queue drain) |
| `Server/Timer/Timer.TimerWheel.cs` | `Timer.Slice`, called once per pass |
| `Server/Network/MessagePump.cs` | `MessagePump.Slice`: accepted sockets and received packets, once per pass |
| `Server/Network/NetState.cs` | `FlushAll` and `ProcessDisposedQueue`, once per pass |
| `Server/Mobile.cs`, `Server/Item.cs` | `ProcessDeltaQueue`, once per pass |
| `Scripts/Crucible/Diagnostics/CoreLoadCommands.cs` | `[CoreLoad` / `[CoreLoadClear`: creatures that exist only for a measurement run |
| `Scripts/Gumps/AdminGump.cs` | Shows `Core.CyclesPerSecond` as "Current:" on the admin page |

## How it works

### One pass

`Core.Run` targets 100 passes a second, a 10 ms budget each. One pass runs, in
this order, and each stage is timed:

1. `Mobile.ProcessDeltaQueue()` and `Item.ProcessDeltaQueue()` — movement and
   property changes collected since the last pass.
2. `Timer.Slice(TickCount)` — the timer wheel, one wheel for the whole shard.
3. `MessagePump.Slice()` — new sockets, then every state with data waiting:
   packet decode and the handler, inline on this thread.
4. `NetState.FlushAll()` and `NetState.ProcessDisposedQueue()` — queued writes
   and closed clients.
5. `Core.Slice?.Invoke()` — the web queue (`GameThread.Drain`) and anything else
   subscribed.

### Pacing

The loop keeps a fixed schedule: `nextPass` advances by exactly one interval per
pass, and the loop waits until that timestamp. It does not wait "10 ms from
whenever this pass ended".

`Core.WaitUntil` waits on `_Signal`, the `AutoResetEvent` that `Core.Set` sets,
in a loop until the target passes. Two things are deliberate:

- **The signal does not shorten a pass.** `Core.Set()` is called when a packet
  arrives (`MessagePump.OnReceive`) and when a client connects (`Listener`). The
  wait consumes the signal and holds the deadline, so the pass rate does not
  follow traffic. `Packet.OnSend` used to call it for **every** packet the shard
  sent; that call is gone, because each one woke the game thread for nothing.
- **A late pass is not made up by spinning.** If a wake lands after its target,
  the next passes run without waiting until the schedule is caught up, which is
  what keeps the average at 100 a second on a coarse clock. A stall longer than
  ten passes (a save, a world load) resets the schedule instead of replaying it
  as a burst.

`Core.Run` asks for no timer resolution. It used to hold `timeBeginPeriod(1)`
for the life of the process. That call did not shorten the shard's waits, which
still landed on the 15.6 ms clock, and the fixed schedule reaches 100 a second
without it. On Windows before version 2004 the call also raised the timer
resolution for every process on the machine; since version 2004 the benefit
stays in the process that asks, and the power cost stays on the machine. So it is
removed, with `timeEndPeriod` and the two P/Invokes.

### The `[Core]` line

One line a minute, always, because the pass rate is the reading that says whether
the loop keeps its target:

```
[Core] 6000 passes in 60.0 s (100.0/s); work median 0.25 ms, p95 5.05 ms,
worst 32.15 ms; delta 0.01, timer 0.80, pump 0.00, flush 0.00, web 0.00
ms/pass; gc 154/1.
```

- `work` is the pass without its wait, from a histogram with 0.1 ms buckets that
  cover 0 to 51.2 ms, so it costs no allocation and no sort on the game thread.
  A pass over 51.2 ms is counted in the overflow; the `worst` figure is exact.
- The stage figures are per-pass averages for the same minute.
- `gc` is the gen0 and gen2 collection count for the minute.

### `[CoreLoad` for measured runs

`[CoreLoad <count>` spawns that many orcs on random walkable tiles within 40 tiles
of the caller and keeps them in one list; `[CoreLoadClear` deletes exactly that
list. That is how a run measures the loop against a known creature count without
borrowing a second shard. They are ordinary creatures while they live: they keep
their AI timers and they are saved with the world if the shard saves mid-run.

## Decisions

- **A wait, not a spin.** The spin existed to hold every pass to 10 ms. It cost a
  full core to do it, measured at 279.2 s of a 300 s window — 93% of the game
  thread — against 19.8 s of timer work.
- **Wait on `_Signal`, not `Thread.Sleep`.** It is the primitive the loop already
  owns and `Core.Set()` already exists to signal it.
- **A fixed schedule with catch-up, not a per-pass wait.** This is the decision
  the measurements forced. A per-pass wait of about 8 ms ran at 55.8 to 63.9
  passes a second: Windows held each short wait until its next clock, even though
  `timeBeginPeriod(1)` returned 0 (success). A fresh console app on the same
  machine measured `Thread.Sleep(8)` at 8.4 ms and `AutoResetEvent.WaitOne(8)` at
  8.4 ms after the same call, so the call works in principle and the shard's
  process still rounded to the clock. On a fixed schedule a late pass is followed
  by passes that do not wait, and the rate came back to 100.0 a second.
  Rejected: accepting about 60 passes a second (a 40% change to the cadence every
  timer and throttle in the tree is sized against), and spinning to stay exact
  (the fault being fixed).
- **The signal is consumed, not obeyed.** See above: the wait never ends a pass
  early, so a busy client cannot raise the pass rate.
- **A stall resets the schedule rather than replaying it.** After a 1 s pass
  (world load, a save), running a hundred immediate passes would burst timers and
  packets. Ten missed passes is the threshold for a reset.

## Verification status

- **Built and run.** `dotnet build NexusUO.sln -c Debug -v q`: 0 errors,
  0 warnings, on every build in this sequence.
- **CPU, before:** `TotalProcessorTime` on the idle shard rose 10.2 s in 10 s —
  **102% of one core**.
- **CPU, after:** the shard is stopped with `shutdown.request` (2–5 s), rebuilt to
  the root and started detached (listening after 5 s). Readings with an owner in
  world: 9.2% of a core for the first build of the wait, 11% for the capped build,
  and **12.6%** for the fixed schedule, measured over 20 s while it held 100
  passes a second.
- **The spin is gone from the profile.** A five minute trace of the older build
  put 93% of the game thread in `Core.WaitForInterval` →
  `Stopwatch.get_ElapsedTicks`. A ten second trace of the wait build does not show
  `WaitForInterval` in the thread's top frames at all.
- **Pass rate, now measured every minute:** 87.4/s in the minute that followed the
  restart (the schedule catching up from world load), then **100.0/s**, with work
  median 0.23 ms, p95 5.08 ms, worst 36.26 ms, and GC 167 gen0 / 2 gen2.
- **Checked against the rest of the tree.** `_Signal` has no other waiter — only
  `Core.Set()` sets it. No other spin exists: no `SpinWait`, `Thread.Yield` or
  clock loop in `Server/` or `Scripts/`. Nothing counts passes to measure time —
  `Core.TickCount` is the stopwatch, `Timer.Slice` takes it as an argument and
  `TimerRegistry` compares against it, so every timer, throttle and registry entry
  is an absolute deadline. The smallest timer in the tree is 10 ms
  (`JsonSpawnerEngine.cs:2779`). `Closing` is read once per pass and `HandleClosed`
  never waits for the loop.
- **Loaded, 1,000 creatures.** `[CoreLoad 1000` spawned 1,000 orcs on Trammel in
  an 80 by 80 area around the caller. The minute that followed read
  `[Core] 5490 passes in 60.0 s (91.5/s); work median 0.68 ms, p95 14.98 ms,
  worst 809.78 ms; delta 0.06, timer 3.76, pump 0.08, flush 0.00, web 0.00
  ms/pass; gc 970/3`, against `100.0/s`, median 0.28 ms, p95 5.33 ms, timer 0.94
  in the idle minute before it. CPU over 20 s of the loaded minute was **53.8% of
  one core**, against 12.6% idle.
  - Timer work rose from 0.94 to 3.76 ms a pass, so 1,000 creatures cost about
    40% of a core on top of idle.
  - The p95 pass of 14.98 ms is the first reading over the 10 ms budget, and the
    rate slipped to 91.5/s with it. The catch-up schedule kept 5,490 passes in
    the minute rather than the 6,000 the target asks for.
  - The 809.78 ms worst pass is the command itself: 1,000 `MoveToWorld` calls in
    one pass, not shard load.
  - These 1,000 creatures were clustered in one small area with a player among
    them, and `BaseAI.AcquireFocusMob` scans nearby mobiles for line of sight, so
    this is a dense worst case rather than 1,000 creatures spread over a facet.
  - **On the new build the same command read 25.4% and then 30.0%** of one core
    over 30 s each, with the player in world: `93.7/s`, work median 0.55 ms, p95
    7.25 ms, timer 2.11 ms a pass. That is about half the old 53.8%, and the
    `[CoreLoadClear` that followed deleted 951 of the 1,000.
- **Population context from `[SpawnAudit`.** Same shard, same session: 6,623
  nodes, ceiling 53,867 (45,237 mobiles + 8,630 items), counted 53,614, over
  ceiling 0, gaps 1, orphan mobiles 1, audit time 157 ms. Those 45,142 mobiles
  cost the 12.8% idle reading rather than a core because `BaseCreature` starts AI
  on `OnSectorActivate` and stops it on `OnSectorDeactivate`
  (`BaseCreature.cs:7239`): a creature no player is near is not thinking. Active
  density, not total population, is the budget the loop lives inside.
- **The clear found 62 of the 1,000.** `[CoreLoadClear` deleted 62 creatures, so
  938 had already been deleted when it ran. Deaths are not logged, and a dead
  creature's mobile is deleted while its corpse remains as an item, so kills are
  the likely cause and the log cannot confirm it. The loaded minutes were read one
  and two minutes after the spawn, so most should have been alive then, but the
  population at that moment is unrecorded.
- **The audit costs the loop one pass.** The idle minute that contained
  `[SpawnAudit` had a worst pass of 163.72 ms against the usual 22–35 ms; the
  command itself reported 157 ms. It walks 6,623 nodes and 53,614 entities on the
  game thread without slicing.
- **After the cuts, re-measured.** `timeBeginPeriod` and `timeEndPeriod` are
  removed, `Packet.OnSend` no longer calls `Core.Set()`, and the histogram uses
  0.1 ms buckets. The rebuilt shard held **100.0/s for three minutes in a row**:
  `[Core] 6000 passes in 60.0 s (100.0/s); work median 0.25 ms, p95 4.35 ms,
  worst 24.34 ms`, then p95 5.05 and 5.35 ms, then timer work 0.72 to 0.81 ms a
  pass. The first minute after the restart read 88.6/s with a 919 ms worst pass,
  which is the world load. So the schedule does not need the 1 ms timer, and the
  readings above still hold.
- **CPU after the cuts, client in world: 10.3% of one core**, over 60 s of
  `TotalProcessorTime` (18:04:51 to 18:05:51) with one player stood still and no
  load creatures. That minute read `[Core] 6000 passes in 60.0 s (100.0/s); work
  median 0.25 ms, p95 6.35 ms, worst 26.07 ms; delta 0.01, timer 0.92, pump 0.00,
  flush 0.00, web 0.00 ms/pass; gc 570/2`. So 10.3% against the 12.6% for the
  fixed schedule before the timer and signal cuts, at the same 100 a second.
- **CPU after the cuts, no client: 6.4% of one core**, over 20 s. One player in
  world therefore costs about 4 points of one core on top of the idle loop.

## Known gaps

- **The schedule makes a jitter trade.** On a coarse clock the loop alternates
  between a wait and a pass without one, so the average is 100 a second while
  individual passes are not exactly 10 ms apart. Nothing in the tree reads the
  spacing, but a future code that assumes uniform spacing would be wrong. The
  `[Core]` line does not yet report the worst gap; that is the cheapest next
  reading to add if spacing ever matters.
- **The `[Core]` line prints every minute, forever.** It is one line; the
  `[GameThread]` line beside it stays quiet when there is nothing to say.
- **`timeBeginPeriod` is gone.** It did not shorten the shard's own waits. On
  Windows before version 2004 it raised the timer resolution for every process;
  since version 2004 the benefit stays in the process that asks, while the power
  cost stays on the machine. The waits now round to the default 15.6 ms clock,
  and the fixed schedule carries the rate instead.
- **`[CoreLoad` creatures are saved if the shard saves mid-run.** Clear them
  before the run ends; the command records exactly what it made.
- **A load run cannot hold its population still.** Creatures die, wander off and
  are sent home when their sector sleeps, so a minute's reading carries the
  spawning count, not a verified live count. A run that needs a known number
  should spawn and read inside the same minute.
- **The loop is still one thread.** Every stage above runs on the same thread, so
  one long timer handler (a line-of-sight walk, a spawn fill) delays packets and
  the web queue alike.
