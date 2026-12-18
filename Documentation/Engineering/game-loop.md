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

**The wait is not a CPU limitation, and spinning is rejected.** The 10 ms
interval is a UO server convention: the smallest timer in the tree is 10 ms and
the client protocol is coarser than that. A modern core could run the loop far
faster than 100 a second, but the loop is latency bound, not throughput bound.
The measured duty cycle says why: median pass work is 0.05–0.25 ms against the
10 ms interval, so the thread is idle for 97–99% of every pass and the wait is
what keeps the process at 2–10% of a core. Removing the wait would hold one core
at 100%, stop the core entering its low-power states, and buy nothing the timer
wheel or the client can use. If the rate is ever revisited, the saving is in
raising the interval, not lowering it.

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
worst 32.15 ms; cpu 8.10%; delta 0.01, timer 0.80, pump 0.00, flush 0.00, web 0.00
ms/pass; gc 154/1.
```

- `work` is the pass without its wait, from a histogram with 0.1 ms buckets that
  cover 0 to 51.2 ms, so it costs no allocation and no sort on the game thread.
  A pass over 51.2 ms is counted in the overflow; the `worst` figure is exact.
- The stage figures are per-pass averages for the same minute.
- `cpu` is the process's own CPU share across the same window, from
  `Process.TotalProcessorTime` on the cached `_Self`, as a percentage of one
  core. It counts every thread in the process, not only this loop. Because the
  clock is the same on Windows and Linux, this is the figure to compare hosts
  with; it needs no `top`, no `ps` and does not change with core count. It is
  read in `ReportPasses` before the counters reset, so the window it covers is
  the same window as `passes`.
- `gc` is the gen0 and gen2 collection count for the minute.
- **Observed on Windows, 2026-12-11.** The first minute after the restart read
  `cpu 26.51%` with `88.8/s` and a 901.86 ms worst pass, which is the world load.
  The next minutes at `100.0/s` read `9.16`, `7.58`, `8.54`, `9.14` and `9.19%`,
  with timer 0.74–0.85 ms a pass and `gc` 277 to 500 gen0. The `9.19%` minute was
  checked against an external `TotalProcessorTime` delta over the same 59.97 s
  window, which read `9.2%`; the two agree to the printed precision.

### CPU per pass

The `cpu` field and the pass count cover the same window, so they divide into a
per-pass cost: `cpu% × 60 s ÷ passes`. That figure is the cleanest comparison
between hosts, because it does not care how many passes a host managed, only what
one pass cost the process.

| Host and minute | Rate | `cpu` | CPU a pass |
| --- | --- | --- | --- |
| Windows, idle with no client | 100.0/s | 9.19% | 0.92 ms |
| Windows, one client in world | 100.0/s | 10.3% | 1.03 ms |
| Windows, 1,000 creatures | 93.7/s | 25.4% | 2.71 ms |
| Windows, 1,000 creatures, second window | 93.7/s | 30.0% | 3.20 ms |
| x64 Linux, 1,000 creatures | 92.8/s | 13.9% | 1.49 ms |
| x64 Linux, 1,000 creatures, other minute | not recorded | 16.0% | 1.6 to 1.7 ms |
| ARM64, idle, typical minute | 100.0/s | 2.3% | 0.23 ms |
| ARM64, idle, quietest minute | 100.0/s | 1.30% | 0.13 ms |
| ARM64, 1,000 creatures | 90.5/s | 15.74% | 1.74 ms |
| ARM64, 1,000 creatures, next minute | 88.1/s | 17.72% | 2.01 ms |

- **Idle, the fanless-class host is four times cheaper a pass, seven on its best
  minute.** 0.23 ms at 2.3% as the steady state, against 0.92 on the Windows
  desktop at the same 100.0/s, and 0.13 ms in one minute that collected nothing
  (`gc 0/0`). Pass work is median 0.05 to 0.25 ms on both, so the difference is the
  wait and the wake-up: Windows rounds to the 15.6 ms clock, the Pi waits on the
  event. This is the strongest evidence in the page that the idle cost is the
  wait, not the loop.
- **Loaded, the order is Windows, ARM64, x64 Linux.** 2.71 to 3.20 ms a pass on
  Windows for 1,000 creatures, 1.74 and 2.01 on the Pi, 1.49 and 1.6 to 1.7 on the
  x64 VPS. Windows spends about one and a half times the Pi's cost a pass at the same
  rate, so the gap is not the schedule; it is what each host spends per pass.
- **The Pi pays more per pass than the x64 VPS and still keeps the lower rate.**
  14.4 and 16.4 points of one core bought 90.5/s and 88.1/s on ARM64, against
  13.9 points buying 92.8/s on x64. Work costs more on the board, which is the
  honest price of the board and not a fault in the port.

**Limits.** The four Windows idle and loaded rows come from external 30 s windows
inside the minute, so they are ratios and not exact same-window readings; the
`cpu` rows (Windows idle minutes, ARM64) are same-window and exact. The x64 Linux
minutes carry the operator's heartbeat file, so their per-pass cost includes work
this tree does not have. All rows are one shard, one command and one population
of 1,000, so the comparison is closer than any before it, and it is still three
different machines.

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
  (`JsonSpawnerEngine.cs:3152`). `Closing` is read once per pass and `HandleClosed`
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
  - **On Linux the same command read lower per pass and missed more passes.**
    `[CoreLoad 1000` ran at 01:20:22. The minute that followed read `[Core]
    5546 passes in 60.0 s (92.4/s); work median 0.15 ms, p95 0.75 ms, worst
    1234.56 ms; timer 1.14 ms/pass; gc 283/1`, and the next one `5450 passes in
    60.0 s (90.8/s); worst 310.30 ms; timer 1.32; gc 290/2`. The three idle
    minutes before the command held 100.0/s with median 0.05–0.15 ms, p95
    0.55–0.65 ms, worst 7.31–9.85 ms, timer 0.17–0.19 ms and `gc` 17–24.
    - Extra timer work is the same order on both systems: 0.18 to 1.32 ms a pass
      is 6.2 s in the minute, 10.4% of a core, against 0.94 to 2.11 ms over
      5,622 Windows passes, 11.0%. So 1,000 creature updates cost about the same
      on either host.
    - The lost passes differ: 550 on Linux against 378 on Windows. Those 550 are
      5.5 s of the schedule at 10 ms, and 290 gen0 collections in the minute
      means about 19 ms of pause each would account for all of it. The tick work
      does not explain the drop; the collection volume does.
    - The 1234.56 ms worst pass is the command itself, and it is worse than the
      809.78 ms Windows stall for the same 1,000 `MoveToWorld` calls. The spawn
      blocks the loop, so a player in that facet would feel a 1.2 s freeze.
    - `[Federation] Heartbeat tick` kept its 43 s cadence through both loaded
      minutes (01:21:02 and 01:21:45), so the heartbeat neither stalls the loop
      nor follows the load.
    - These lines carry no `cpu` field, so the CPU of the loaded Linux minute is
      still unmeasured by the shard itself. Run `top -b -n 2 -d 60 -p <pid>`
      while the probe holds the creatures, or restart that host onto this build.
    - **Re-run on a restarted process: every one of the 1,000 lived.** `[CoreLoad
      1000` at 02:08:41 put 1,000 orcs on Trammel around (5151, 2069, 0), and
      the probe held all of them. The two minutes after it read `[Core] 5475
      passes in 60.0 s (91.2/s); work median 0.15 ms, p95 0.75 ms, worst 872.58
      ms; delta 0.01, timer 1.27, pump 0.01, flush 0.00, web 0.00 ms/pass;
      gc 116/1`, then `5570 passes in 60.0 s (92.8/s); median 0.15, p95 0.85,
      worst 322.62 ms; timer 1.13; gc 179/0`. The minute that held the spawn for
      its last five seconds read `5943 passes (99.0/s); median 0.05, p95 0.95,
      worst 207.53; timer 0.24; gc 1/0`.
      - **`[CoreLoadClear` removed all 1,000**, so the population of both minutes
        is known this time. The earlier run's clear found 62 and left 938
        unexplained; this one leaves nothing to explain.
      - Median 0.15 ms and p95 0.75 ms repeat the earlier Linux loaded minute to
        the printed precision, so both runs measured the same load.
      - **1,000 creatures lifted timer work from 0.24 to 1.27 ms a pass**: 1.03
        ms a pass, 10.3% of one core at 100 a second. Windows read 0.94 to 2.11
        ms, 11.0%. So one creature costs about the same on either host.
      - **The lost-pass explanation does not survive this run.** The 91.2/s
        minute lost 525 passes on 116 gen0 collections, which needs 45 ms of
        pause per collection to add up, against the 19 ms the earlier run
        implied. Its one 872.58 ms pass is 87 passes of the schedule on its own;
        the other 438 still need 38 ms a collection. So a per-collection pause is
        not the whole story, and the rest of the loss is unnamed.
      - **The spawn stall is not in the minute that held the spawn.** The 1,000
        `MoveToWorld` calls ran before the `[CoreLoad]` line at 02:08:41, inside
        the 207.53 ms minute, and 207.53 ms is far below the 872.58 ms and
        1234.56 ms stalls seen before. The 872.58 ms pass falls in the next
        minute, and the line does not say what caused it.
      - `[Federation] Heartbeat tick` kept its 43 s cadence through the spawn and
        both loaded minutes (02:08:46, 02:09:29, 02:10:12, 02:10:55).
      - **The clock offset is UTC against EST, and it ties the windows.** This
        log prints UTC and the shell that ran `top` prints EST, five hours
        behind, so the log's 02:08:46 is 21:08:46 on that shell. The `top`
        window 21:09:45 to 21:10:45 therefore covers the 92.8/s minute less its
        first second. The 13.9% recorded below belongs to that loaded minute:
        8.32 s over 5,570 passes is 1.49 ms of CPU a pass, of which the 1.13 ms
        timer stage is 76%. The other 0.36 ms is GC, wake-ups and work the five
        stages do not span, against 1.4 ms of the idle minute. So under load the
        timer stage is most of the CPU, while when idle the untimed part is the
        bigger share. Nothing about this depends on the clock: the window is
        `Environment.TickCount64`, which counts from boot and is unaffected by
        zone or daylight saving; UTC only decides how two records are lined up
        by hand.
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
- **First Linux run, after the cuts.** A Linux build ran on a Linux host. That
  binary is this tree plus one local file that sends a heartbeat over the network
  to an application on another host. That application is the operator's login
  multiplexer and server list aggregation provider, and the file's `[Federation]`
  lines are its proof that the link is up. So the CPU figures below include that
  file's work, and the Windows readings of this tree do not:
  `[Core] 5983 passes in 60.0 s (99.7/s); work median 0.05 ms, p95 0.95 ms,
  worst 184.31 ms; delta 0.00, timer 0.24, pump 0.01, flush 0.00, web 0.01
  ms/pass; gc 2/1`. The fixed schedule therefore holds on Linux: 99.7 a second
  against 100.0 on Windows, and timer work 0.24 ms a pass against 0.92.
  - The worst pass of 184.31 ms is well above the 22–35 ms band Windows shows.
    One pass stalled for nearly a fifth of a second, and the minute average
    hides it. The line does not say what caused it, so the cause is unknown.
  - The median and p95 here are not a comparison with Windows. That world was
    light: `gc 2/1` is two gen0 and one gen2 collection in the minute, against
    `570/2` in the Windows reading with a client in world. Little work per pass
    is expected.
  - No CPU percentage was taken on Linux. `[Core]` reports pass work only, so a
    Linux CPU figure needs `top` or `/proc/<pid>/stat` over the same minute.
  - `[GameThread] 13 crossings, 13 items drained, 19.1 ms in the last minute`:
    the web queue finished every crossing it took, at about 1.5 ms each.
  - **Sustained, four minutes later:** `6000`, `6000`, `6001`, `6000` passes,
    each in 60.0 s (100.0/s), with p95 0.55–0.75 ms, worst 6.38–7.33 ms, timer
    0.17–0.19 ms a pass and `gc 18–22/0` (no gen2 collection). So the 184.31 ms
    and 51.88 ms worst passes are single stalls in single minutes, not a trend.
  - **CPU on that host is now read over one minute.** `top -b -n 2 -d 60 -p
    428229` took `TIME+` from `3:44.33` to `3:53.96`, which is 9.63 s of CPU in
    60 s: 16.0% of one core, the same figure the second snapshot printed.
    Resident memory was 854–857 MB, and the host sat at 2.5% user across 8
    vCores, so no other work competed. An earlier `top` snapshot printed 20.0%,
    so those two agree in order.
  - **A second external minute, on a restarted process.** `top -b -n 2 -d 60 -p
    430510` took `TIME+` from `0:51.26` to `0:59.58`, which is 8.32 s of CPU in
    60 s: 13.9% of one core, and the second snapshot printed `%CPU 13.9` over the
    same window, so the two agree. Resident memory was 537 MB, against 855 MB on
    the earlier process. The UTC-against-EST note in the re-run above places a
    loaded minute one second inside this window, so this is the CPU of the
    92.8/s minute. It does settle the order:
    13.9% and 16.0% are within a point and a half of each other, which leaves the
    4.5% lifetime average as the outlier rather than either minute.     Per pass the
    two are 1.5 and 1.7 ms of CPU if the rate was about 92 a second.
  - **That 16.0% minute is a burst, not the norm.** Averages over the process's life
    keep falling as it ages: `ps -o etimes=,time= -p 428229` read `5342` s of
    life against `00:03:58` of CPU, which is 4.5%, where an earlier read of
    `1392` s against `1:28.48` gave 6.4%. Between the two reads the process
    spent 149.5 s of CPU in 3,950 s, 3.8%. So the 16.0% minute ran at more than
    three times the lifetime figure: a player entering, or GC, can lift one
    minute that far above the rest of the hour. A lifetime average therefore
    cannot stand in for a working minute, and no comparison should mix the two.
  - **The timed stages are a lower bound.** They add to 0.19 ms a pass, about
    1.9% of one core at 100 a second. The measured 16.0% minute is 1.6 ms of CPU
    a pass, so about 1.4 ms a pass happens outside delta, timer, pump, flush and
    web: GC, thread wake-ups, and the pass work those five span do not cover.
    Cutting the stage times further therefore has a ceiling; the untimed part is
    the bigger cost.
- **First Linux `cpu` reading, and the first ARM64 run, 2026-12-11.** A Raspberry
  Pi 5 (16 GB) built this tree unchanged and ran it. Three minutes, in order:
  `[Core] 95 passes in 73.9 s (1.3/s); work median 0.05 ms, p95 0.05 ms, worst
  72918.73 ms; cpu 111.14%; delta 0.00, timer 0.00, pump 767.57, flush 0.00, web
  0.00 ms/pass; gc 15/5`, then `5913 passes in 60.0 s (98.6/s); worst 739.92 ms;
  cpu 4.88%; timer 0.17; gc 1/0`, then `6000 passes in 60.0 s (100.0/s); work
  median 0.05 ms, p95 0.35 ms, worst 5.97 ms; cpu 1.30%; delta 0.07, timer 0.17,
  gc 0/0`.
  - **The first minute is `[BuildWorld`.** `pump 767.57 ms/pass` over 95 passes is
    72.9 s, and the worst pass of 72,918.73 ms is the command itself, so the whole
    pipeline ran inside one pass and the 1.3/s is that stall. `spawn-engine.md` has
    the stage times.
  - **The same stall on an x64 Linux VPS, 2026-12-13.** `[BuildWorld` there ran in
    38.373 s inside one pass: `2493 passes in 63.3 s (39.4/s); work median 0.15 ms,
    p95 0.25 ms, worst 38374.72 ms; cpu 76.51%; delta 0.11, timer 0.07, pump 15.40,
    flush 0.00, web 0.00 ms/pass; gc 15/5`. So the freeze is a property of the
    command, not of the host: the loop is held for the whole pipeline on both. The
    stall was 34.6 s shorter on the VPS, the same direction as the stage table. The command's handler runs in `MessagePump.Slice` because it
    was typed in the game, which is why the time appears in `pump`.
  - **1.30% of one core at 100.0/s is the lowest idle reading in this page**, against
    6.4% on the Windows desktop with no client, with timer 0.17 ms a pass against
    0.72–0.92. It was one minute that collected nothing (`gc 0/0`); the ten-minute
    series below settles the typical figure at 2.2 to 2.4%. Same rate, a different
    host and kernel, so this is the first evidence for what the Linux paragraph
    below only suspected: the wait itself costs less off Windows.
  - **Ten idle minutes in a row, then a save.** From 04:13 to 04:23 the board held
    `6000` passes in 60.0 s (100.0/s) every minute at `cpu 2.15` to `2.43%`, timer
    0.18 to 0.21 ms, p95 0.55 to 0.95 ms, worst 6.10 to 8.62 ms and `gc 55` to
    `166`, with `[GameThread]` at 30 crossings and 0.2 ms a minute. So the board
    lives at 2.2 to 2.4% when it allocates a little, and it still costs less than
    half the Windows idle figure.
    - **The save minute is the exception:** `5967` passes (99.4/s), `cpu 3.89%` and
      a 341.88 ms worst pass, while the console printed `Save finished in 0.27
      seconds` for a world of 133,587 items. The printed time is a floor, not the
      stall; `content-backups.md` carries the gap.
  - **The tail is the lowest too.** p95 0.35 ms and a 5.97 ms worst pass, against
    4.35–5.35 ms and 22–35 ms on Windows. The Windows tail was put down to the
    15.6 ms clock, and this agrees with that.
  - **Architecture does not change the pass.** Median 0.05 ms and timer 0.17 repeat
    the x64 Linux idle numbers (0.05 and 0.17–0.19), so ARM64 behaves as x64 Linux.
  - **The 739.92 ms pass is unnamed.** It falls in the minute after the build and is
    not the build itself; nothing in the line says what it was.
  - **Loaded, 1,000 creatures, the same procedure, two minutes.** `[CoreLoad 1000`
    at 03:42:08 put 1,000 orcs on Trammel around (3710, 2100, 5) and the probe held
    all 1,000. The two minutes after it read:
    - `[Core] 5429 passes in 60.0 s (90.5/s); work median 0.05 ms, p95 0.45 ms,
      worst 1805.31 ms; cpu 15.74%; delta 0.01, timer 1.27, pump 0.03, flush 0.00,
      web 0.00 ms/pass; gc 179/0`.
    - `[Core] 5286 passes in 60.0 s (88.1/s); work median 0.05 ms, p95 0.35 ms,
      worst 358.69 ms; cpu 17.72%; delta 0.01, timer 1.62, pump 0.00, flush 0.00,
      web 0.00 ms/pass; gc 584/0`.
    - **The creature cost matches the other hosts, and it grows.** Timer work rose
      0.17 to 1.27 to 1.62 ms a pass, +1.10 then +1.45 ms, which is 11.0% and
      14.3% of one core. Windows read +1.17 (11.0%) and x64 Linux +1.03 (10.3%).
    - **These are the first loaded minutes the shard measured the CPU of itself:**
      15.74% and 17.72%, against 13.9% read externally on x64 Linux and 25.4% and
      30.0% externally on Windows, so the method still differs; the ARM64 numbers
      needed no outside tool.
    - **The tail is the lowest yet, and it shrinks while the rate falls.** p95 0.45
      then 0.35 ms, against 0.75 to 0.85 on x64 Linux and 7.25 on Windows, and a
      358.69 ms worst pass in the second minute against 872 to 1234 on x64 Linux.
    - **The rate is the lowest yet and it drops:** 90.5/s then 88.1/s, against 91.2
      and 92.8 on x64 Linux and 93.7 on Windows. The 1805.31 ms pass is the
      `[CoreLoad` command itself, the longest of the three hosts for the same 1,000
      `MoveToWorld` calls (1234.56 and 809.78 ms).
    - **Lost passes: 571 then 714 of 6,000.** The second minute is the worst in this
      page, and its tail is the smallest, so the shortfall is not a few long passes.
      Its 358.69 ms worst accounts for 36 passes of the schedule; the other 678 are
      unnamed.
    - **GC does not explain the loss.** The two minutes collected 179 and 584 gen0
      with no gen2, and lost 571 and 714 passes, so three times the collections
      bought a third more loss, not a proportional one. The x64 loaded minutes lost
      525 and 430 on 116 to 290 gen0, an even weaker relation. What remains is the
      wait and the wake-up on this board.
    - **The CPU delta closes as on the other hosts.** Against the 1.30% idle
      minute, 1,000 creatures cost 14.4 and 16.4 points of one core, of which the
      timer stage is 11.0 and 14.3. The rest is collections, wake-ups and work
      outside the five stages: the "timed stages are a lower bound" reading above,
      on a third host.
    - **Nothing says how many were alive in the second minute.** The probe held all
      1,000 when it spawned them; deaths are not logged, so the population of the
      later minute is unrecorded, and a rise in timer work is the only sign that
      the count did not drop.

- **TerMur void-creature regression, fixed 2026-12-17.** Before the fix the
  loop read `4,650–4,900 passes in 60 s` (`21–27%` CPU, worst `1,067–1,344 ms`,
  timer `3.0–3.4 ms/pass`) while the player was at Trammel and 1,109 stage-3
  void creatures on TerMur kept their AI timers running on inactive sectors.
  After the fix and the cleanup of 1,404 unowned void creatures, the first
  minute (with world load) read `5,334 passes (88.9/s)`, worst `167.01 ms`, CPU
  `17.58%`, timer `0.17`; the next minute read **`6,001 passes in 60.0 s
  (100.0/s)`**, work median `0.05 ms`, p95 `0.45 ms`, worst `24.22 ms`, CPU
  **`1.61%`**, timer `0.14`, `gc 2/1`. See
  `Documentation/Engineering/void-creatures.md`.

## Known gaps

- **What the three hosts already agree on.** Same command, same 1,000 creatures,
  same one-minute lines, on a Windows desktop, an x64 Linux VPS and an ARM64
  Raspberry Pi 5:
  - **Rate:** 93.7/s on Windows, 91.2/s and 92.8/s on x64 Linux, 90.5/s and
    88.1/s on ARM64, within 6%.
  - **Cost of the creatures:** timer work rose 1.17 ms a pass on Windows, 1.03 ms
    on x64 Linux, and 1.10 then 1.45 ms on ARM64, which is 11.0%, 10.3%, and 11.0%
    then 14.3% of one core.
  - **Median pass under load:** 0.55 ms on Windows, 0.15 ms on x64 Linux, 0.05
    on ARM64. Same order, and all three far under the 10 ms budget.
  - **Lost passes:** 378 on Windows, 525 and 430 on x64 Linux, 571 and 714 on ARM64.
    No host keeps the 100.0/s it holds when idle.
  - **CPU of a loaded minute:** 25.4% and 30.0% on Windows and 13.9% on x64 Linux,
    both read externally, and 15.74% and 17.72% on ARM64 read by the shard itself.
    Both Linux hosts sit near 15% against Windows near 27%, but the methods and the
    hardware still differ. Divided by the pass count, the same readings give 2.71
    to 3.20 ms a pass on Windows, 1.74 and 2.01 on ARM64 and 1.49 and 1.7 on x64
    Linux; the "CPU per pass" table above has the full set.
- **Where the two hosts do not agree.** Three readings separate them, and none
  is explained yet:
  - **The tail.** p95 is 7.25 ms on Windows under load and 0.75 to 0.85 ms on
    Linux, and even idle Windows reads 4.35 to 5.35 ms against 0.55 to 0.75 ms.
    A tenfold gap in both states belongs to the host, not to the creatures. The
    Windows waits round to the default 15.6 ms clock, which fits a tail of that
    size; Linux waits on the event instead.
  - **The worst pass.** Linux stalls harder: 1234.56 ms and 872.58 ms against
    809.78 ms for the same 1,000 spawn calls. Fewer stalls, each longer.
  - **CPU per loaded minute.** 13.9% on Linux against 25.4% and 30.0% on
    Windows for the same 1,000 creatures, about half. The 13.9% is tied to a
    loaded minute by the UTC-against-EST offset, so the reading itself is sound.
    What still separates the pair is workload: that Linux minute collected 179
    gen0 collections and no gen2 against 570 and 2 on Windows, the two worlds
    differ, the Linux binary carries the operator's heartbeat file, and one host
    runs 8 vCores of server GC against a desktop. The CPU is lower on that
    Linux host in this pair, but the pair is not controlled and the gap is not
    attributed to the kernel. **The ARM64 minute agrees from the other side:**
    15.74% and 17.72% on the shard's own `cpu` field, a different board, kernel and
    core count, and the lower two of the three hosts' loaded rates. Two independent Linux hosts near 15% against Windows near 27% is the
    strongest version of this reading so far, and it still is not a controlled
    test: the Windows minutes were read externally over 30 s, not through `cpu`.
- **The controlled comparison is still missing, and neither sign is
  established.** The Windows 10.3% is a 60 s `TotalProcessorTime` delta with one
  player stood still on that desktop; this tree alone read 8.5–9.2% in later
  minutes with no recorded player. The Linux figures are a 4.5% lifetime average
  and external minutes of 13.9% and 16.0%, on the VPS with the operator's
  heartbeat file compiled in. That spread of 4.5 to 16.0 points on one machine
  is wider than any gap
  between the platforms, so no direction is proven. What is still not separated:
  the heartbeat file (Linux only), the population of that world at each read, 8
  vCores with server GC, and a VPS against a desktop. A comparison needs the
  same world, the same player and the same window on each platform. The `cpu`
  field in `[Core]` is the reading that makes this possible; Windows and the ARM64
  board have been read through it, the x64 Linux host has not.
  - **The 3.9-point gap it used to explain no longer exists.** That gap was 10.3
    minus 6.4, and the 6.4 came from a `ps` average over the whole process life.
    Later reads on that host gave 4.5% over its life and 16.0% for one minute. The heartbeat file is
    still a candidate for part of the Linux cost, because it runs only there,
    but a gap of about 7 points against the 8.5–9.2% Windows minutes would need
    about 4.2 s of CPU in every minute from a file whose ticks are 43 s apart.
    Building and sending that payload in seconds is unlikely, and most of a tick
    is waiting for the other host, which is not CPU. A synchronous off-host call
    could still explain a single stalled pass, such as the 184.31 ms one above,
    and that is unmeasured.
  - **A cheaper wait path on Linux** is the operator's other candidate: kernel
    scheduling and clock handling make each wake-up cost less. The `timer` field
    partly supports it and partly hides it, because that field is all of
    `Timer.Slice`, not the wait alone. So 0.92 ms on Windows against 0.18 ms on
    Linux also reflects fewer active timers in the lighter world. One box cannot
    run both systems, and the CPUs differ, so kernel and hardware are
    confounded. The test that isolates the workload is `[CoreLoad 1000` on Linux,
    read in the minute after it, against 25.4% and 30.0% with timer 2.11 ms on
    Windows: same command, same count, same procedure. That run has now happened
    on Linux (`92.4/s` then `90.8/s`, timer 1.14 then 1.32 ms), but the build
    there has no `cpu` field, so it gives the per-pass cost and not the CPU.
  - **Core and RAM counts change contention and GC shape, not the steady
    cost.** The loop is single threaded: one pass needs one core, and the rate
    holds while a core is free, so extra cores cannot lower the per-pass work.
    What they do change is GC. `ServerGarbageCollection` is `true` in
    `Application/`, `Server/` and `Scripts/`, so heap count and GC thread count
    scale with core count, but not one to one: DATAS (dynamic adaptation to
    application sizes) is on by default on .NET 10, so the GC starts with one
    heap and adapts toward the processor count as load rises. The Linux host
    reports 8 vCores and 11.6 GB usable (12 GB nominal), so 8 is its ceiling.
    Memory had room: about 1 GB resident, 2.6 GB free, 7.8 GB in buff/cache, no
    swap. So the mechanism does not explain the gap.
  - **A 56-core, 128 GB host was available and rejected for this comparison.**
    The call was right. The loop needs one core, while server GC would adapt its
    heap count toward 56 and spread threads across NUMA nodes, so the process
    CPU would carry variance the 8-vCore host does not have. If a host with a
    very different core count must be used, `DOTNET_PROCESSOR_COUNT` changes the
    ceiling the GC sees and `DOTNET_GCHeapCount` fixes the heap count; on .NET 10
    the second one also turns DATAS off, so pin both hosts the same way or
    compare only like hardware.
  - **The two minutes did not allocate alike.** The Windows minute collected 570
    gen0 and 2 gen2; the Linux minutes collected 18–22 gen0 and no gen2. Thirty
    times fewer gen0 collections is a much lower allocation rate, so those
    minutes are not the same workload and no gap between them belongs to the
    platform. A fair pair sets `DOTNET_gcServer=0` on both, or runs on hosts with
    the same core count.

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
