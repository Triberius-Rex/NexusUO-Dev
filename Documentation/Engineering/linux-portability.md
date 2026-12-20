# Linux Portability

Goal: the shard builds and runs natively on Linux with no Windows-only API calls,
so hosting does not require Windows.

## Rules

- No Windows API call without an equivalent POSIX path for `*nix`.
- Platform checks use `OperatingSystem.IsWindows()` (the platform-compatibility
  analyzer recognises this pattern and will not flag the guarded block).
- Anything GDI+ based must either degrade gracefully or be replaced by a portable
  path that produces the same result.

## Where this is handled

| Area | File | Behaviour |
| --- | --- | --- |
| Shutdown signals | `Server/Main.cs` | `PosixSignalRegistration` for SIGINT, SIGTERM, SIGQUIT and SIGHUP; Windows keeps its console control handler. No libc call needed. |
| Game loop pacing | `Server/Main.cs` | Managed only: `Stopwatch` and `AutoResetEvent.WaitOne` on a fixed schedule. The loop used to hold `timeBeginPeriod(1)`, a `winmm.dll` call that Linux skipped; it is removed, so the loop now has no platform branch and no P/Invoke. `game-loop.md` has the schedule and the readings. |
| Data directory discovery | `Scripts/Misc/DataPath.cs` | Windows drives vs. Unix path probing (`GetUnixPath`), then `Core.DataDirectories`. |
| Art / item images | `Server/ArtData.cs`, `Server/Item.cs` | GDI+ guarded; non-Windows returns no bitmap instead of throwing. |
| Bounds generation | `Scripts/Commands/GenBounds.cs` | Guarded off Windows. |
| Spawn map | `SpawnMapRenderer` / `RadarMapRenderer` / `PngWriter` | Radar renderer is the non-Windows default and needs no GDI+. |
| Flat fallback | `TerrainMapRenderer` | No client data, no GDI+. |
| Character paper doll | `PaperDollRenderer` / `PaperDollArt` / `PngWriter` | Reads client gump art, `tiledata.mul` and `hues.mul` directly and writes the RGBA PNG without GDI+; same path on Windows and Linux. |

## Build and publish

```
dotnet build NexusUO.sln

dotnet publish Application/NexusUO.csproj -c Release -r linux-x64 --self-contained false
```

`-r linux-x64` is the example. No project pins an architecture, so `-r linux-arm64` builds the
same source for an ARM board, and a plain `dotnet build` follows the host. ARM64 built and ran on
2026-12-11 on a Raspberry Pi 5 (16 GB) with no source change.

Target framework is `net10.0`; build output is written to the repository root
(`OutputPath ..\`), which is why the shard and the build share a directory. Files
in use by a running `NexusUO.exe` are locked, so the shard must be stopped with
`shutdown nosave` before rebuilding.

`Ultima.dll` is required at build time via the `Scripts.csproj` hint path
(`Crucible/Frameworks/SpawnEngine/Ultima.dll`, assembly version 4.3.2.0). The
same hint path serves the Windows build, so both platforms read the same file
and the same missing-file failure applies to both.

The `*.dll` rule in `.gitignore` used to ignore it too, so any tree that came
from a clone, or from a copy that passed through git, did not have it. The first
build then failed in `Scripts` only, with this pair and no line number pointing
at the file:

```
SpawnMapRenderer.cs(232,52): error CS0246: The type or namespace name 'Ultima' could not be found
SpawnMapRenderer.cs(235,23): error CS0246: The type or namespace name 'Ultima' could not be found
```

It is now **tracked**: `.gitignore` carries an exception,
`!/Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll`, below `*.dll`. The
binary is 208,896 bytes (blob `c781a34`), so a clone builds `Scripts` on
**Windows and Linux** without a manual copy step. Tracking only helps a tree
that has the commit: a host that pulls an older `main` still fails with the
pair above. Check before changing code:

```
git ls-tree -r --long HEAD -- Scripts/Crucible/Frameworks/SpawnEngine/Ultima.dll
```

No line of output means the DLL is not in that commit, so no source change can
fix the build. Pull the commit that adds it, and `ls -l` the file to confirm. Before that, a clone on either platform failed with
the pair above until someone put the DLL in by hand. Its provenance (below) is
why tracking it is acceptable. The backslash `HintPath` is fine on Linux:
MSBuild resolves it there as it does on Windows, tested on Ubuntu under WSL2
with the .NET 10 SDK.

It is the **Ultima SDK**: the Ultima Online file-format library. The tracked
copy was built from `polserver/UOFiddler`'s vendored `Ultima` project at
commit `5146bcff60cf69c469797165279b340ef3e0a6a8` ("Update change log and
version.", 2026-06-01), assembly version 4.3.2, targeting .NET 10. Its
`ProductVersion` carries that commit hash (`1.0.0+5146bcff…`) and its types
(`Ultima.Caching`, `Ultima.Helpers`, `LruBitmapCache`, `MythicDecompress`,
`UopUtils`) match UOFiddler's `Ultima/` source. UOFiddler publishes its source
under the **Beerware** license (`README.md`; each `Ultima/` file carries the
`$Author: Turley` Beerware header), which is permissive and GPLv3-compatible;
keep the notice. The older upstream trail is the original CodePlex UltimaSDK
project (`ultimasdk.codeplex.com`, whose archived page declares GNU Library
General Public License (LGPL), version 2.0); the GitHub mirror
`necr0potenc3/UltimaSDK` has no license file. UOFiddler's `Ultima/` project is
derived from it but is published under Beerware. `licensing.md` records that
caveat and the notice text; no legal review has tested the relicensing. Replace
the tracked copy only when the SDK itself is updated, and do it in its own
commit so the binary swap is readable in the history. `make clean` still
deletes any copy in the repository root; that is a leftover Mono build artifact
and not the tracked file under `Scripts/Crucible/Frameworks/SpawnEngine/`.

That binary was compiled against `System.IO.Hashing` 10.0.0.8, so
`Server/Server.csproj` pins the package at 10.0.11 (the newest 10.0.x servicing
release, with a `net10.0` asset). Pinning 9.0.x instead makes the compilers
pick the older assembly as primary and report MSB3277 conflicts in `Scripts` and
`NexusUO`; bump the pin rather than suppressing the warning, and keep it at or
above the version the DLL expects.

## Baseline compiler warnings

`dotnet build NexusUO.sln` reports no errors. Every warning it used to report
came from the vendored scripts rather than the Crucible frameworks, and they
were cleared so that a full (non-incremental) rebuild is quiet:

| Warning | Where | Cause and fix |
| --- | --- | --- |
| CS0108 (23) | vendor and quest NPCs, `HouseFoundation`, `HeritageQuester` | A static `Initialize()` registration method hides the inherited `BaseVendor.Initialize()`. Marked `new`, which leaves member resolution exactly as it was. |
| CS0108 (2) | `LeverPuzzleController.RockTimer`, `PlagueBeastLord.DecayTimer` | The timer subclass keeps its own `Count` over `Timer.Count`. Marked `new`; the timer wheel still reads the base property. |
| CS0105 | `Scripts/Custom/Toolbar_XmlAtt/Toolbar_XmlAtt/ToolbarEdit.cs` | `System.Collections.Generic` was imported twice. Duplicate removed. |
| CS0219 | same file | `const int buffer = 2` was unused. Removed. |
| CS8632 | `Scripts/Crucible/Frameworks/SpawnEngine/Web/SpawnWebApi.cs` | `object?` annotations in a file with no `#nullable` context. Annotations dropped; they carry no runtime meaning. |
| CS0162 | `Scripts/Crucible/Frameworks/SpawnEngine/JsonSpawnerEngine.cs` | `DebugEnabled` was `const false`, so the guarded `SpawnTrace.Write` was unreachable. Now `static readonly`: the switch survives but is no longer a compile-time constant. |
| CS0414 | `Scripts/Services/XmlSpawner/BaseXmlSpawner.cs` | `CommandMobileName` was assigned `null` and never read. Field and its comment block removed; nothing referenced it. |
| CA2022 | `Scripts/Commands/Statics.cs` | The `FileStream.Read` result was ignored. Now `ReadExactly`, so a short read surfaces through the existing `catch` instead of parsing stale buffer bytes. |
| SYSLIB0014 | `Scripts/Misc/ServerList.cs` | `FindPublicAddress` used `WebClient`. Replaced by one shared `HttpClient` with the same blocking `GET`; failures still fall through to the existing `catch`. |

`NETSDK1194` ("the `--output` option is not supported when building a
solution") appears only when the solution is built out of tree with `-o <dir>`
to avoid file locks. It belongs to that build command, not to the project.

## Restart

`Core.Kill(true)` used to start `Core.ExePath`, which on Linux is
`NexusUO.dll`. The kernel does not run a `.dll` as a program, so the start threw
and the process exited anyway: `AutoRestart`, `[Restart` and the console's
`restart` left the shard down on Linux while working on Windows. `Core.StartSelf()`
now starts `Environment.ProcessPath` - the apphost, or `dotnet` with the
assembly as its first argument - with `Core.BaseDirectory` as the working
directory and the flags the shard was started with. `Core.Kill(true)` also
skips `StartSelf()` when `INVOCATION_ID` is set, so under a `systemd` unit with
`Restart=always` the exit lets systemd restart the service instead of spawning
a second child. On Windows, `-service` takes the same exit-without-child path for
the Service Control Manager. `auto-restart.md` has the table, the decisions and
the verification; the `INVOCATION_ID` branch was exercised on a Windows copy
with the variable set, but not yet under a real systemd unit.

## Verification status

- `dotnet build NexusUO.sln`: 0 errors, 0 warnings (the baseline set above is
  cleared; an out-of-tree `-o` build additionally reports `NETSDK1194`).
- `dotnet publish -r linux-x64`: succeeds.
- **Restart supervisor branches, 2026-12-18.** On Windows scratch copies,
  `auto-restart.md` records a scheduled self-restart, a `-service` exit without
  a child, and an `INVOCATION_ID` exit without a child. All three branches ran;
  no real systemd unit or SCM service was available, so the supervisor restarts
  themselves were not observed. The build printed `0 Warning(s), 0 Error(s)` and
  `Server.Tests` passed 154 of 154.
- Static checks: no unguarded Windows-only calls reported by the analyzer. The
  game loop no longer makes any Windows call at all.
- Build on Linux (Ubuntu, WSL2, kernel 5.15, SDK 10.0.115): the `Ultima`
  reference resolves from the backslash `HintPath` once the DLL is in place. A
  probe project using `typeof(Ultima.Map)` built against that DLL on Linux; the
  same project without the DLL fails with the CS0246 pair above.
- **ARM64 built and ran, 2026-12-11.** A Raspberry Pi 5 (16 GB) built this tree with
  no source change and started the shard. `[BuildWorld` took 72.915 s there, 63.550 s
  of it `[CreateWorld`; the stages and the game-thread block are in
  `spawn-engine.md`. An x64 Linux VPS ran the same pipeline in 38.373 s on
  2026-12-13, so the board took 1.9 times longer overall and 2.67 times longer in
  `[CreateWorld`; the two stages before the world build were longer on the VPS. The idle minutes after it read `100.0/s` at `cpu 2.15%` to
  `2.43%`, with timer 0.18 to 0.21 ms a pass and one quiet minute at 1.30%; the
  steady state is still cheaper than any Windows idle minute in `game-loop.md`. So the loop, the native library resolver and the `libz` path all
  work on ARM64, and that host has now read the `cpu` field that the x64 Linux host
  still had not at the time. Two loaded minutes there, `[CoreLoad 1000` held by the probe, read
  `90.5/s` at `cpu 15.74%` and `88.1/s` at `cpu 17.72%`, with median 0.05 ms, p95
  0.45 and 0.35 ms, and timer work 1.27 then 1.62 ms a pass. So the creature cost is
  the same order as on the other two hosts, and the CPU needed no outside tool. The
  board also keeps the lowest pass rate of the three hosts under load.
- Windows build after the DLL was tracked: `dotnet build NexusUO.sln -c Debug`
  reports 0 warnings and 0 errors, and the staged blob hash equals the hash of
  the file on disk (`c781a34…`), so the file that builds is the file git stores.
- **Not verified:** no commit of the tracked DLL has been pushed or cloned back
  from a remote. The exception is checked against `git check-ignore` and `git
  status` only, so the first clone is the real test.
- **The loop ran on Linux.** A Linux host ran this build and printed
  `[Core] 5983 passes in 60.0 s (99.7/s); work median 0.05 ms, p95 0.95 ms, worst
  184.31 ms; delta 0.00, timer 0.24, pump 0.01, flush 0.00, web 0.01 ms/pass;
  gc 2/1`. The rate matches Windows (100.0/s there) and timer work is lower (0.24
  ms a pass against 0.92), so the pacing change is a run on both platforms, not
  only an argument from the code path. The same minute had one 184.31 ms pass,
  which is still unexplained; `game-loop.md` carries the parsing of the numbers.
- **CPU now has its own field.** `[Core]` prints `cpu <n>%`, the process's share
  of one core from `Process.TotalProcessorTime` over the same minute, so Windows
  and Linux are read the same way and `top` and `ps` are no longer needed for the
  comparison. Observed on Windows: the field read `9.19%` for a minute whose
  external `TotalProcessorTime` delta over the same 59.97 s window read `9.2%`.
  The x64 Linux host read it for the first time on 2026-12-13: the minute that
  held `[BuildWorld` printed `cpu 76.51%` for a 38.4 s stall, so the field reports
  a stalled minute too (`spawn-engine.md`). The lines quoted below are older and
  still lack it: a restarted process on 2026-12-11
  printed two loaded minutes after `[CoreLoad 1000` with no `cpu` value, so that
  host is running a binary older than this tree. External readings there are all
  that exist, and the clock question is settled: that host's shell prints EST
  while the shard log prints UTC, five hours apart, so the `top` minute 21:09:45
  to 21:10:45 covers the loaded minute that read 92.8 passes a second. The
  loaded Linux figure is therefore 13.9% of one core, against 25.4% and 30.0% on
  Windows for the same 1,000 creatures. The window itself is
  `Environment.TickCount64`, so zones and daylight saving cannot move it. An external reading there, `top -b -n 2 -d 60 -p 428229`, took `TIME+`
  from `3:44.33` to `3:53.96`: 9.63 s in 60 s, so 16.0% of one core. A later
  minute on a restarted process, PID `430510`, took `0:51.26` to `0:59.58`: 8.32
  s in 60 s, 13.9% of one core, with that snapshot's own `%CPU 13.9` agreeing
  over the same window. Both minutes are unlabelled by the shard: nothing in
  either record says what the world held.   The shard log of that session ties a 1,000-creature
  minute to this window through the UTC-against-EST offset, so the 13.9% is a
  loaded minute and not an idle one. `ps -o
  etimes=,time= -p 428229` on the same process read 5,342 s of life against
  238 s of CPU, 4.5%. The two external tools still differ threefold, one reading
  a working minute and the other the whole life, so they still cannot settle the
  cost. The field exists because of that.
- **Why that field exists:** external tools disagreed on that host. `top`
  printed `%CPU 0.0` with `TIME+ 1:19.43` on one attempt and `%CPU 20.0` with
  `TIME+ 1:28.48` on the next; `ps -o etimes=,time=` gave 1,392 s of life against
  85 s of CPU, a 6.4% average, and two reads 12 s apart showed no growth. Those
  numbers cannot be reconciled after the fact, so the shard now measures itself.
- **The Linux binary carries one file this tree does not have.** The same console
  printed `[Federation] Heartbeat tick`, `Advertising <ip>:<port>`, `Entering
  heartbeat` and `Online=1`. The operator compiles a separate source file into the
  Linux binary. That file sends a heartbeat over the network to an application on
  a different host, which acts as their login multiplexer and server list
  aggregation provider; those lines are its proof that the link is up. No
  `Federation` file, class or string exists in this tree. Consequence: the
  Linux readings in `game-loop.md` describe this code plus that file, so the
  6.4% CPU average includes it, and that host cannot be used to check a clean
  build of this tree alone.
- **Linux runtime was exercised, but not by this build.** An earlier Linux host
  was in use during the spawn-map work, and it is where the wrong-colour problem
  appeared: the old renderer tinted tiles by height, which does not reproduce
  client colours, and the fix — reading `radarcol.mul` and replicating the client
  block rule — was arrived at and checked against renders from that host (see
  `map-rendering.md` §History). So "no Linux host has ever run this code" is
  wrong, and an earlier version of this section said it.
- **What is still unverified** is the portability work in section 1 as it stands
  today: the POSIX signal handlers, the GDI+ fallbacks and the stdin guards have
  been built and published for `linux-x64`, not observed. The native library
  resolver and the `libz` path did work on ARM64 (above). This machine has no Linux host, so the radar path
  (`NEXUSUO_MAP_RENDERER=radar`) was confirmed on Windows instead. It is the code
  Linux takes by default, which is why the colour fix carries over — an argument
  from the code path, not a run.
- **Portable paper doll, 2026-12-20.** `PaperDollArt.cs` replaced the
  `Ultima.dll`/GDI+ path for `/api/myrunuo/paperdoll`: it reads
  `gumpartLegacyMUL.uop` (or the MUL fallback), `tiledata.mul` and `hues.mul`
  directly and writes the PNG through `PngWriter`. The solution built with 0
  warnings and 0 errors. On Windows, the new renderer matched the old GDI+
  renderer pixel-for-pixel for a body snapshot and a full outfit snapshot
  (0 differing pixels), and the live route returned a 260x237 RGBA PNG. The
  route was also exercised on Linux by the user: the paper doll shows on their
  Linux build after this update (reported 2026-12-20; this chat did not run
  Linux). On Windows, six bodies (human, elf and gargoyle, male and female),
  body hues and full outfits matched the old GDI+ renderer with 0 differing
  pixels (18 snapshots), and the `gumpidx.mul`/`gumpart.mul` fallback matched
  the old renderer and the UOP output on a generated MUL fixture;
  `my-characters.md` has the details. **Not verified:** the MUL directory was
  a generated fixture, not a full pre-UOP client install.
