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

## Build and publish

```
dotnet build NexusUO.sln

dotnet publish Application/NexusUO.csproj -c Release -r linux-x64 --self-contained false
```

Target framework is `net10.0`; build output is written to the repository root
(`OutputPath ..\`), which is why the shard and the build share a directory. Files
in use by a running `NexusUO.exe` are locked, so the shard must be stopped with
`shutdown nosave` before rebuilding.

`Ultima.dll` is git-ignored but required at build time via the `Scripts.csproj`
hint path (`Crucible/Frameworks/SpawnEngine/Ultima.dll`, assembly version
4.3.2.0).

It is the **Ultima SDK**: the Ultima Online file-format library created by RunUO
core developer krrios as part of that SDK, and since maintained by the community
(`github.com/necr0potenc3/UltimaSDK`, a mirror of the original CodePlex
project). UOFiddler is one of its consumers — it vendors the SDK as its own
`Ultima/` project — not its owner, so the DLL is not a UOFiddler component and
is not proprietary to it. It ships inside UOFiddler's Beerware release; the
upstream mirror declares no license file of its own, so this document records
the provenance instead of relying on a header inside the binary. When building
from a fresh clone, supply the DLL from the SDK source or from a UOFiddler
release.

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
directory and the flags the shard was started with. `auto-restart.md` has the
table, the decisions and the verification.

## Verification status

- `dotnet build NexusUO.sln`: 0 errors, 0 warnings (the baseline set above is
  cleared; an out-of-tree `-o` build additionally reports `NETSDK1194`).
- `dotnet publish -r linux-x64`: succeeds.
- Static checks: no unguarded Windows-only calls reported by the analyzer. The
  game loop no longer makes any Windows call at all.
- The loop pacing change was built and run on Windows only. It uses managed
  types, and the `timeBeginPeriod` call it removes was skipped on `*nix` anyway,
  so Linux takes the same schedule; that is an argument from the code path, not a
  run.
- **Linux runtime was exercised, but not by this build.** An earlier Linux host
  was in use during the spawn-map work, and it is where the wrong-colour problem
  appeared: the old renderer tinted tiles by height, which does not reproduce
  client colours, and the fix — reading `radarcol.mul` and replicating the client
  block rule — was arrived at and checked against renders from that host (see
  `map-rendering.md` §History). So "no Linux host has ever run this code" is
  wrong, and an earlier version of this section said it.
- **What is still unverified** is the portability work in section 1 as it stands
  today: the POSIX signal handlers, the native library resolver, the GDI+
  fallbacks and the stdin guards have been built and published for `linux-x64`,
  not observed. This machine has no Linux host, so the radar path
  (`NEXUSUO_MAP_RENDERER=radar`) was confirmed on Windows instead. It is the code
  Linux takes by default, which is why the colour fix carries over — an argument
  from the code path, not a run.
