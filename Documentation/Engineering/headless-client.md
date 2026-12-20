# Headless client (design)

## Purpose and the problem it solves

Almost every page in this tree ends with the same sentence: "not verified in a
client". A system compiles, the shard starts, and then a human has to log in,
walk to the right place and look. That keeps the documentation honest and keeps
the shard slow to change.

A headless client is a program that speaks the real UO protocol, keeps a model of
what the server told it, and can state facts about it: a message arrived, a gump
offered button 2, an effect of id `0x3709` appeared at this tile, a mobile stood
there. It renders nothing, so it needs no client art, and it runs unattended, so
it can run per change.

This page is both: the design, and the record of what was built on 2026-12-13.
  The design sections still explain why; the build sections say what exists and
  what was seen running.

## What was built

A console project at the repository root, `Headless/`, assembly
`NexusUO.Headless`, added to `NexusUO.sln`. It references `Server` only, builds to
its own `bin`, and never touches `NexusUO.exe`.

| File | Owns |
| --- | --- |
| `Headless/Transport/PacketLengths.cs` | the length of every server packet the client knows |
| `Headless/Transport/Framer.cs` | byte readers, the unknown-packet error, packet splitting |
| `Headless/Transport/Connection.cs` | socket, Huffman decode, packet queue, read fault |
| `Headless/Protocol/ClientPackets.cs` | every packet the client sends, built from the shard's own handlers |
| `Headless/Protocol/ServerPackets.cs` | every packet the client parses, into world state |
| `Headless/World/WorldState.cs` | mobiles, items, journal, gumps, effects, sounds, vendor lines |
| `Headless/Session.cs` | the handshake, waiting, and every action a scenario takes |
| `Headless/Testing/Expect.cs` | the facts a scenario can state, each a readable sentence |
| `Headless/Scenarios/Scenario.cs` | the scenario file format, the runner and the result |
| `Headless/Scenarios/BuiltIn.cs` | the seven scenarios that ship |
| `Headless/Tools/Diagnostics.cs` | census, fuzzer, soak, version matrix |
| `Headless/Tools/Stand.cs` | `stand`: log in, keep the connection alive, print what arrives |
| `Headless/Tools/Probe.cs` | `probe`: one report of what the stream says about the character and its surroundings |
| `Headless/Tools/Sniffer.cs` | the pre-login dump, for when a census cannot start |
| `Headless/Tools/GumpImage.cs` | gump text drawn to PNG, with a hash and a golden compare |
| `Headless/Program.cs` | the command line and the exit codes |
| `Headless/CharacterName.cs` | the shard's name rule for a new character, checked before sending |
| `Headless/CreateCharacterOptions.cs` | the 0xF8 character creation options and the shard's limits |
| `Server/Network/Compression.cs` | gained `Decompress` and `HuffmanDecoder`, the mirror of the encoder |
| `Server.Tests/HeadlessClientTests.cs` | 39 tests over the parts that need no shard |

Commands: `run`, `create-character`, `list`, `stand`, `probe`, `census`, `sniff`,
`fuzz`, `soak`, `matrix`, `template`, `golden`, `help`. Exit codes run 0 to 9 and
are listed by `help`.

`stand` is the idle case: log in, send nothing but a `0x73` ping every 20 seconds,
and print the journal, effects and window that arrive. When the connection ends it
prints why (a client fault, or the shard closing it) and the last twelve packet
ids, because a silent "disconnected" is not a diagnosis. It never sends a logout
packet, so a drop always comes from the other end. It exists because the shard
closes a connection that sends it nothing for 90 seconds (`NetState.CheckAlive`
and `m_NextCheckActivity`), so a client that only waits is dropped, and because a
person may want to act on the character from their own client and watch it here.

Everything on the design's discretionary list is built: gump golden images,
packet fuzzing, more than one client (the soak), load runs, the version matrix,
housing and vendor support (a house sign is found by graphic and its window is an
ordinary gump; a vendor is `OpenVendor`, `VendorStock`, `Buy`, `Sell`), and the
scenario file format with a `template` command to start from.

## Non-goals: what we will not build

- **No rendering.** No art files, no terrain, no lighting. Anything visual is
  still a job for ClassicUO and a human.
- **No client-version matrix.** One pinned client version, recorded here, and a
  second only if a packet shape forces it.
- **No encryption and no relay.** Our shard refuses encrypted clients and serves
  one shard from the game port; see the facts below.
- **No pathfinding.** Steps are given as a list. Reaching a point across a house
  is the shard's problem, not the client's.
- **No load or soak testing in the first slice.** One client, deterministic.
- **No gump image comparison in the first slice.** Layout text yes, pixels later
  if ever.

## What our shard actually requires

Read from the code, not remembered; these decide the shape of the client:

| Fact | Where |
| --- | --- |
| Login is plaintext: the first 4 bytes are a seed, or the seed arrives as `0xEF` | `Server/Network/MessagePump.cs:180` |
| An encrypted client is refused outright | `MessagePump.cs:217` (`CheckEncrypted`) |
| `0xEF` is 21 bytes and only marks the connection as seeded; it carries no version | `PlayerPackets.cs:103`, `MessagePump.cs:180` |
| The client version arrives separately in `0xBD`, as a string; a version below `ClientVerification.Required` gets the out-of-date warning after `LoginTimer` starts the world (or the delayed kick for an old enough character), but staff are exempt | `PlayerPackets.cs:88`, `:2013`; `Scripts/Network/LoginTimer.cs:36`; `Scripts/Misc/ClientVerification.cs:74`, `:85` |
| Account login is `0x80`, 62 bytes; answer is `0xA8` with the server list, or `0x82` with a reason | `PlayerPackets.cs:67`, `:2142` |
| Choosing a shard is `0xA0` with a server index; the answer `0x8C` carries the address, the port and the auth id at offset 7 | `PlayerPackets.cs:1613` |
| Game login is `0x91`, 65 bytes: auth id, then 30 + 30 bytes of name and password | `PlayerPackets.cs:70`, `:1409` |
| The auth id must be one `0xA0` just issued | `PlayerPackets.cs:1421`, `NetworkUtility.cs:56` |
| **Game login turns compression on**, then sends `SupportedFeatures` (`0xB9`, 5 bytes) and the character list (`0xA9`) | `PlayerPackets.cs:1461`, `Packets.cs:1595`, `CharacterListPacket.cs` |
| A packet built with only an id carries its total length at offset 1, so its content starts at offset 3. A packet built with a fixed length starts at offset 1 | `Packet.Compile`, and the `0xA8` dump in the census |
| Huffman compression is MSB-first with a terminal code of 4 bits `0xD`, zero padded to a byte | `Server/Network/Compression.cs:64` and `:129` |
| Entering the world is `0x5D`, 73 bytes | `PlayerPackets.cs:57` |

Two consequences matter more than anything else on this page:

1. **A Huffman decoder is mandatory, not optional.** `CompressionEnabled = true`
   is set before the first post-login packet, so every packet from `0xBF` onward
   is compressed. We have the encoding table (`_huffmanTable`) and the encoder;
   the decoder is its mirror, built by inverting the table.
2. **The handshake is our own, and it is short.** No `0x1F` cipher, no `0x8C`
   relay, no second port. Four exchange steps, each a handful of fields.

## Architecture

Four layers, one console process:

| Layer | Owns | Estimate |
| --- | --- | --- |
| Transport | socket, framing by packet length table, Huffman decode, unknown-packet stop | ~250 lines |
| Handshake | `0xEF`, `0x80`, read `0xA8`, `0x91`, `0xBD` with the pinned version, read `0xB9`, `0x5D` | ~250 lines |
| World model | player, mobiles, items (ground and containers), journal, system messages, gumps, targets, prompts, effects, sounds, status | ~500 lines |
| Actions and assertions | walk, say, use, cast, attack, drag and drop, gump and target replies, `WaitUntil`, snapshots | ~500 lines |
| Scenario runner | named scenarios, JSON result, exit code | ~200 lines |

About 1,700 lines in 8 to 10 files, which matches the estimate in
`upstream-review.md`.

One sequencing detail: `0xBF` (supported features) and `0xB9` (character list)
are sent from inside `GameLogin`, so they are the first two compressed packets.
The client must have its decoder ready before it reads a byte of them, not after
it parses the login reply.

**Where it lives.** A new console project beside `Server.Tests`, referencing
`Server` only for `PacketReader`, `PacketWriter` and `Compression`. It must not
reference `Scripts` (the client-to-server packets there are the wrong direction)
and must not reference `Application` (that is the shard itself, with its listener
and its saves). It is `Headless/` at the repository root.

**Why not a test-only library.** The first useful output is a **packet census**:
connect, log in, walk, and print every packet the shard sends, stopping on the
first one the client does not know. That is a tool a person runs and reads, not a
test, and it is the cheapest way to find out what our shard emits that nobody has
parsed.

## Capabilities, in priority order

### P0: the first slice, one session and a census

| Capability | Why first |
| --- | --- |
| Connect, handshake, enter the world | nothing else works without it |
| Huffman decode | every packet after game login depends on it |
| Packet table with an unknown-packet stop | a new server packet must fail loudly, not be skipped |
| Journal and system messages | the most common unverified claim: "the command replies" |
| Own position and map, status (`0x11`) | the base for every assertion about where |
| Packet log to a file with ids, lengths and a hex dump | the census, and the artefact in a failure report |

A P0 run answers the question "does a fresh session still log in and land in the
world on this build", which is worth having on its own.

### P1: observe what systems actually do

| Capability | Verifies |
| --- | --- |
| Gumps: layout lines, button ids, text entries, reply | IDOC ticket and raffle gumps, community collections, Ultima Store, quest gump, vendor rental |
| Effects: location effect id, position, hue, render mode | `[FlameText` pillars, champion spawn animations, moving fire wall |
| Sounds | `[FlameText`, spell casts, champion progression |
| Items on the ground and in containers, with hue and amount | IDOC fence barrels, spawn engine output, fillable containers |
| Mobile add, move, remove, with serial, body and notoriety | invasion routes, spawn counts, pathing failures |
| Target cursor and prompt | spells, barrel breaking, door placer |
| Overhead speech and emotes | NPC scripts, town cryer, tribe behaviour |

P1 is where the "not verified in a client" line starts to fall. Three of these
alone (gumps, effects, items) would have settled the IDOC and flame text pages.

### P2: act like a player

| Capability | Notes |
| --- | --- |
| Walk a list of steps, with client pacing | server enforces step timing; the client must reproduce turn-then-step and the five unconfirmed steps |
| Say, and speak a command (`[FlameText`) | staff commands arrive as speech |
| Use an item by serial | doors, barrels, containers |
| Attack a target | champion spawns, tribes |
| Cast a spell by name or id | event and quest scripts |
| Drag and drop, equip | treasure, gated item pickup |
| Buy and sell | store and vendor checks, if wanted |

### P3: make it a habit

| Capability | Notes |
| --- | --- |
| `WaitUntil(predicate, timeout)` and `Expect` helpers | one place for timeouts, so no test sleeps blindly |
| Named scenarios, runnable from the console | `headless run flame-text` |
| xunit bridge, live category | skipped unless a shard address is set in an environment variable |
| JSON result with a packet trail on failure | what a CI log needs |
| Five seed scenarios | see below |

The original five seed scenarios, chosen for open gaps rather than for coverage.
Only `login` and `flame-text` shipped among them; the seven built-ins are
`login`, `walk`, `flame-text`, `flame-text-word`, `shard-answers`, `vendor` and
`house` (see `BuiltIn.cs`).

1. `login` - fresh session, character list, world entry, clean disconnect.
2. `flame-text` - run `[FlameText`, expect the reply message and a pillar of
   `0x3709` at the expected tile.
3. `idoc-gump` - open the ticket window, expect the price rows and a button.
4. `spawn-node` - stand at a node, expect N creatures of the right type within
   the radius after a fill.
5. `event-run` - start an event document, expect its first phase message.

### Discretionary: build only if a need appears

- Gump golden images (render to a bitmap and compare), the expensive half of
  layout checking.
- Packet fuzzing: send malformed lengths and see the shard survive.
- Two or more concurrent clients: parties, trade, PvP flags, and the "two GMs at
  once" note in `flame-text.md`.
- Soak and load runs (hundreds of clients), which is a different tool.
- Client-version matrix, for testing gated packet shapes.
- Housing and vendor UI, which is a lot of gumps for a little risk.
- A scenario file format. C# in a scenario class is cheaper until there are more
  than about fifteen scenarios.

## Safety

- A dedicated account, not a player's, with the least access the scenario needs.
  Most P1 scenarios need GameMaster for command speech; P0 needs Player.
- Run against a **copy** of the world, never the live `Saves/` folder. A scenario
  that spawns, breaks barrels or burns a house must not touch player data.
- Never read or write `Saves/Accounts/accounts.xml` by hand; create the account in
  game as any staff account is created.
- The client is a normal connection: the shard's own logs, feed and journal see
  it, so a run must be explained in the feed or run on a private port.

## Decisions and rejected alternatives

**Take the idea from UOJS, not the code.** `UOJS/UOJS-Server` has a working
headless client, but it is GPL-2.0-only and we are GPL-3.0
(`upstream-review.md`). The design here is close to theirs on purpose: the
unknown-packet stop and the walker pacing are the two ideas worth having.

**C#, in the solution, not a script.** The client needs the packet reader and
writer types we already have, and the same build. A separate Node or Python
client would re-implement framing and Huffman for no gain.

**Live-shard tests, not an in-process harness.** A RunUO-lineage tree keeps world
state in statics, so two worlds in one process is not a thing we support, and
starting the shard inside a test would write to real saves. The bridge is an
environment variable pointing at a shard already running on a scratch world.

**ClassicUO stays for looks.** A human with a client is still the only way to
answer "is this readable", and `flame-text.md` and `idoc.md` need that. ClassicUO
cannot assert, cannot run per change and cannot report a packet trail.

**Reject: replaying recorded packets.** A recorded session proves the client can
parse old bytes, not that the shard still sends them. The client must ask.

**Reject: driving a real client with synthetic keystrokes.** It needs a window, a
human-scale world and a screenshot to assert anything; it fails on a build server
and cannot state a fact about a serial.

## Verification status

Run on 2026-12-13 against the shard on this machine, as a Seer account with one
character.

- **Built:** `dotnet build NexusUO.sln --no-incremental` gives 0 warnings and 0
  errors with the project in it. The shard was stopped for that build and started
  again on the result; it prints `Listening on https`.
- **Tested without a shard:** the full `Server.Tests` suite passed with 106
  tests on 2026-12-16, including `Server.Tests/HeadlessClientTests.cs` and
  `Server.Tests/HeadlessHuffmanLengthTests.cs`. They cover the Huffman decoder
  against our own encoder (every single byte, every length up to the 4096-byte
  buffer, and several regions in one stream), the framer (fixed, variable,
  incomplete, unknown, one-byte packets and the 19-byte target request), the
  packet writers against the field offsets the shard reads, gump entry parsing,
  healthbar parsing, map-change parsing, the vendor buy and sell list counters,
  the nearest house sign, and the PNG renderer being stable byte for byte.
- **Live, in the world:** `census` enters the world and reports 57 packets over 23
  ids, and reads the shard's welcome message out of the journal. `run login`,
  `run walk`, `run shard-answers`, `run flame-text` and `run flame-text-word` all
  pass. The flame text checks prove a command, a journal reply and a `0x70` effect
  reached the client and were parsed.
- **Live, standing idle:** `stand --seconds 3600` logged in at 5445,1153 and held
the connection open past the shard's 90-second idle limit, printing one journal
line as it arrived. One later run was closed by the shard after 46 seconds with
no reason in the shard log; the client of that build did not say why either, which
is what added the fault and last-packet report. Rebuilt, it stood for over two
minutes through several pings and several arrivals, so the drop was not
reproduced. The operator's own client (`Cron949`) was in the world at the same time,
so a second session is not the cause either.
- **Live, the other tools:** `fuzz --rounds 6` sent 6 broken packets, got 6 answers
  and the shard still served a fresh login. `soak --clients 3` logged in 3 of 3.
  `matrix` reported 5 of 5 versions reaching the world (now with a Player pass;
  see the 2026-12-16 bullet below).
  `golden` wrote the welcome gump's layout text to a PNG twice with the same hash
  and reported a match. `sniff` printed the `0xA8` reply before compression starts.
- **The version matrix and a Player account, 2026-12-16:** `matrix` now takes a
  second account with `--player-account` and `--player-password` (and
  `--player-character`). It runs the main account for a short wait, then the
  Player account with `--kick-wait` seconds per version (default 22, a little
  more than `Client.KickDelay` of 20). The Player account is `HeadlessPlayer`
  with character `Headless Player` (serial `0x000046D6`, Britain). At the time
  of that run the shard still created accounts on first login
  (`Accounts.AutoCreateAccounts=True`; the shipped setting is still `True`, but
  `Kestrel.WebAccountCreation=True` now turns off game-login creation and new
  accounts are made on the WebUX `/register` page), and a temporary `0xF8`
  `CreateCharacter` harness outside the project made the character; the harness
  was removed and `accounts.xml` was not read. Its password is in the local,
  git-ignored `.env.player`. The shard finds `client.exe` through the registry
  `InstallDir` `C:\Program Files (x86)\Electronic Arts\Ultima Online Classic`,
  whose version is `7.0.118.46`, so all five matrix versions are below
  `Required`. Live run: BuffyStaff entered the world for 5 of 5 versions, and
  HeadlessPlayer entered the world for 5 of 5 and stayed connected for the full
  22 s wait on each; 0 disconnected.
  **What the run found:** no Player saw the out-of-date warning. In
  `ClientVerification.ClientVersionReceived`, a version below `Required` calls
  `SendAnnoyGump` or `SendMessage` while `NetState.BlockAllPackets` is true:
  `PlayCharacter` and `CreateCharacter` set it after sending `ClientVersionReq`
  (`0xBD`), and `LoginTimer` clears it only after `state.Version` is set, which
  is after the client's `0xBD` reply. `NetState.Send` returns without sending
  while `BlockAllPackets` is true (`Server/Network/NetState.cs:447`), so the gump
  and the chat lines were dropped. A probe as HeadlessPlayer with version
  `7.0.0.0` got only the `Entering Britain` gump, with no `out of date` text, and
  the journal had no `client version` line.
  **Fixed, 2026-12-16:** `PlayerPackets.ClientVersion` (`:2013`) now calls
  `ClientVerification.ClientVersionReceived` only when `BlockAllPackets` is off
  (`:2022`). During login, `LoginTimer` (`Scripts/Network/LoginTimer.cs:36`) makes
  that call after it clears `BlockAllPackets` and runs `PlayerPackets.DoLogin`,
  so the warning goes out after the world entry and is not dropped. The kick
  timer still starts inside that call, now up to one second later.
  **Live proof on the rebuilt shard:** the shard was stopped with
  `shutdown.request` (save then exit), `dotnet build NexusUO.sln -v q` gave 0
  warnings and 0 errors, and the shard restarted. `probe --version 7.0.0.0` as
  HeadlessPlayer printed the `7.0.118.46` warning gump (button 1) with
  `Your client is out of date. Please update your client.`, the recommended
  version, and `You are currently using version 7.0.0.0.`; two packed gumps
  arrived (`0xDD x2`, the region gump and the warning). A temporary harness
  outside the project then sent gump reply 1 and was removed: two chat lines came
  back, `You will be reminded of this again.` and `Old clients will be kicked
  after 10.00:00:00 days of character age and 1.01:00:00 hours of play time`.
  `probe --version 7.0.118.46` as HeadlessPlayer and `probe` as BuffyStaff
  (`7.0.90.4`, Seer) both showed only the `Entering Britain` gump, so staff stay
  exempt and a current version gets no warning. `matrix --kick-wait 2` reported
  `out-of-date warning gump` on all five Player versions and `entered the world`
  on all five BuffyStaff versions.
  **Not verified:** the kick branch's two chat lines (`This server requires your
  client version be at least ...`, `You will be disconnected in ...`) need a
  character older than 10 days with more than 25 hours of play time. Headless
  Player was made on 2026-12-16, Buffy Staff on 2026-12-11 and BuffyPlayer on
  2026-12-12, so no test character reaches it yet. Headless Player passes the age
  limit after 2026-12-26 and then also needs 25 hours of play time; the matrix
  will print `disconnected after N s` when that happens.
- **What the live run taught us, now written into the code:** the shard reads no
  inbound Huffman stream at all (nothing ever sets `PacketEncoder`), so every
  client packet stays plain even though everything the shard sends is compressed;
  packets the shard registers with length 0 (`0xBD`, `0xAD`, `0xB1`, `0x3B`,
  `0x9A`, `0x9F`, `0xC2`) need their length at offset 1 and their fields at offset
  3; the property list packet is `0xDC` here, not the `0xD6` of other servers, and
  a wrong length for it put every packet after it out of frame; and `0x55` is one
  byte, which a framer that insists on two or more rejects.
- **The status packets, read as raw bytes.** `probe` prints the packets it read for
  hits, mana and stamina, and that is how two more faults showed: `0x11` has hits
  at offset 37 and its maximum at 39 (the first version had them swapped, so a
  character showed 4865 of 32550), and this shard's staff character exceeds the
  signed 16-bit range (mana 65000, stamina maximum 65000), so those fields are
  read unsigned. `0x2D`, `0xA2` and `0xA3` are now parsed as well.
- **The Staff Orb and the healthbar packets, 2026-12-16:** the orb changes the
  staff member's access level and blessed flag. The shard's delta path in
  `Server/Mobile.cs` sends both `0x17` (`HealthbarYellow`, `HealthbarPoison`) and
  `0x16` (`HealthbarYellowEC`, `HealthbarPoisonEC`) to every client. The client
  knew `0x17` but stopped on `0x16`. `PacketLengths` now gives `0x16` 12 bytes,
  and `ServerPackets` reads the serial, kind and value for both ids into
  `MobileState.YellowHealthbar` and `MobileState.Poison`. The orb check now
  finishes without an unknown-packet error. The unit test
  `HealthbarPacketsFrameAndParseForBothIds` in
  `Server.Tests/HeadlessClientTests.cs` frames and parses both ids for the yellow
  bar and poison.
- **Gump button ids, 2026-12-16:** `GumpImageTileButton.Compile()` puts the item
  id, hue, width and height after the button id (`Server/Gumps/GumpImageTileButton.cs`).
  The parser read the last token as the button id, so the collector gump's button
  100 showed as its height 10. `ServerPackets.ParseEntries` now reads token 7 for
  both `button` and `buttontileart`. A new test in
  `Server.Tests/HeadlessClientTests.cs` covers both and rejects the height as a
  button id. **Live check, 2026-12-16:** `top-prize-test` placed collector
  `45310`; `probe --use 45310` moved Buffy Staff there, opened the turn-in
  window and printed `button 0 at 10,374` and `button 100 at 14,44` with the
  string `Spend 1000 points`. It did not print button 10. The event was stopped
  and the character moved back.
- **Walking, and the check that hid it.** The first move must carry sequence 0,
  because `MovementReq` rejects it when `state.Sequence == 0 && seq != 0` and then
  keeps rejecting. `Session.Walk` started at 1, so every step was refused, and
  `run walk` still passed because the scenario ignored how many steps moved. The
  sequence now starts at 0 and rises by one per accepted step, and a step list
  whose first step is refused fails the check. Positions seen after the fix:
  5445,1153 to 5443,1143 (ten north, two of three west), then a square back to
  5443,1143, then 5447,1139 (four of five north and east). A refused step is
  terrain or a wall, not a client fault, and it ends the list.
- **Live, housing and a vendor, 2026-12-13:** a house sign arrived as graphic
  `0xBD2` (`Scripts/Multis/Houses/HouseSign.cs:14`) and `FindHouseSign` found it.
  The house sent a window whose text begins `{ resizepic 25 10 5054 530 220 }` and
  whose strings are `Entering`, `Green Acres`. Using a player-owned vendor
  (`0x5AAB`) opened a 530x220 window with ten buttons and the string `Shop Not Yet
  Named`. That is the owner window, because `PlayerVendor.IsOwner` returns true
  from `GameMaster` up, and `Seer` is one tier above `GameMaster` and one below
  `Administrator` (`Player, VIP, Counselor, Decorator, Spawner, GameMaster, Seer,
  Administrator, Developer, CoOwner, Owner` in `Server/Mobile.cs:425`). Using it
  as this account therefore proves the gump path, not the buyer path. A buyer
  path needs an account below `GameMaster`.
- **Live, the NPC vendor, buy window, 2026-12-13:** the provisioner Winthrop
  answered `vendor buy` and `Winthrop buy` with `0x74` naming vendor serial
  `0x0000633A` and 38 price lines, and `0x3C` carried the stock container. The two
  faults in front of that were both the client's. First, speech carried no
  keywords: the shard hands `_EmptyInts` to `DoSpeech` for unencoded speech
  (`Scripts/Network/PlayerPackets.cs:1728`), so `SpeechEventArgs.HasKeyword` is
  false for every typed line and no vendor keyword branch can fire. A real client
  sends the keyword ids with the line, and `ClientPackets.Speech` now writes them
  in the encoded form, with `ClientPackets.KeywordsFor` mapping `vendor buy` to
  `0x3C`, `vendor sell` to `0x14D`, and a trailing `buy`/`sell`/`browse`/`collect`
  to `0x171`/`0x177`/`0x172`/`0x173`. Second, `0x3C` was read with 19-byte entries
  and its count at the wrong offset, so the stock container threw
  `IndexOutOfRangeException`; the entry is 20 bytes and the count sits after the
  container serial, as `ContainerContent` writes it
  (`Server/Network/Packets.cs:970`). `Session.OpenVendor` now says `vendor buy`
  instead of using the vendor, because `BaseVendor` has no double-click handler.
- **Live, the vendor's context menu, 2026-12-13:** `0xBF` subcommand `0x14`
  arrived for Winthrop with seven lines, `Buy` at index 4 as cliloc `3006103` and
  `Sell` at index 5 as `3006104` (`VendorBuyEntry` and `VendorSellEntry`,
  `Scripts/Mobiles/NPCs/BaseVendor.cs:2695`), plus one disabled line. The shard
  adds 3000000 to UI clilocs, so `ContextMenuState.BuyIndex` matches both `6103`
  and `3006103`. Answering with `0xBF` subcommand `0x15` and index 4 opened the
  same 38-line window that `vendor buy` opens, so both doors are proven and
  `Session.OpenVendor` now tries the menu and falls back to the words.
- **Live, a house sign's tooltip, 2026-12-13:** `0xD6` is parsed from offset 15,
  one entry per line as cliloc (4), byte count (2), UTF-16 text. Asked with
  `0xBF` subcommand `0x10`, the sign `0x4000AAAE` answered `An Unnamed House`,
  `Triberius` and two lines whose only content is a cliloc number, so the text of
  those lives in the client's cliloc file. `probe --tooltip <serial>` asks and
  prints, and `stand` prints every tooltip the shard pushes, which is the only
  way to read a sign's `Collapse in: ...` line without a client.
- **Live, an IDOC collapse, 2026-12-13:** an administrator's `[IdocStage 30s`
  collapsed the house while `stand` watched. The client read the sign's pushed
  tooltips once a second from `Collapse in: 30 second(s)` down to
  `1 second(s)`, then the line went, then 26 items arrived: fence barrels
  `0x0E77` hue 946, one `0x0E75` barrel and the ledger `0x4000C242` `0x33FD`
  hue 262. Using the ledger opened `PlotBrokerGump` with `ACTIVE`, `Plot #1`,
  `7 x 7`, a lifespan and a 5,000 gold ticket price, all read from `0xB0`
  strings. A fence barrel answered no tooltip. This is the first IDOC collapse
  the client watched and the first read of the ledger window anywhere.
- **Live, punching an IDOC barrel, 2026-12-13:** `probe --war --use <barrel>`
  put the character in war mode and used the barrel, which starts the shard's own
  fight. The stream carried 33 swing animations (`0xE2`) and 33 impact sounds
  (`0x54`), then the item left the list; a fence barrel took 30 fight packets
  (`0x2F`) before it went. The item hit was graphic `0x0E75`, which is a
  `Backpack`, not an `IdocBarrel` (`0x0E77`), and the house had been packed empty,
  so this run did not open a barrel of loot. At the time the client could not
  read the contents of any container (next entry), so the pack said nothing.
- **Live, the backpack, 2026-12-13:** two parse offsets were wrong, and both hid
  every container from the client. `0x78` put the worn items at offset 21, but
  they start at 19 (serial 3, body 7, x 9, y 11, z 13, direction 14, hue 15,
  flags 17, notoriety 18), so each layer was garbage and the backpack on layer
  21 was never found. `0x3C` read a count at offset 7 and 20-byte entries from 9;
  the packet is a two-byte length at 1, a two-byte count at 3 and entries from 5
  (`5 + 20 * count` is the length, `Packets.cs ContainerContent`). With both
  fixed, `probe --pack` uses the backpack serial the shard sends (`0x40006365`)
  and printed 13 items, each parented to that pack: graphics `0x0E76` (a bag),
  `0x1F3B`, `0x1F2F`, `0x1517`, `0x13C6`, two `0x1F03` (one hue 1311), `0x1718`,
  `0x1539`, `0x0EFA`, `0x1401` (hue 279), `0x170F` (hue 1711) and `0x1F39`. The equipment line now
  reads layer 8 `0x108A`, 21 `0x0E75`, 22 `0x204F`. **Not seen:** whether those
  13 items came from a barrel; the house was empty, so they are the character's
  own pack.
- **The IDOC test cannot run from this account.** `[IdocStage` and `[Condemn`
  are registered at `Administrator`, and this account is `Seer`, one tier below:
  the shard answered `You do not have access to that command.` for `[IdocStage`.
  So the collapse has still not been watched, and the command has to come from an
  administrator's client while `stand` watches the stream.
- **Vendor sell window, 2026-12-16:** `VendorSellListPacket` (`0x9E`) puts the
  shopkeeper serial at offset 3, but `ServerPackets.VendorSellList` did not save
  it, so `World.OpenVendorSerial` was set only by `0x24` from the buy path.
  `VendorSellList` now stores that serial in `World.OpenVendorSerial` before
  reading the wanted lines. `probe --menu <serial> --sell` clicks the menu's
  `Sell` line (`ContextMenuState.SellIndex`) instead of `Buy`, and the `--say`
  loop stops when the sell list arrives. The test
  `VendorSellListSetsOpenVendorAndReadsLines` in
  `Server.Tests/HeadlessClientTests.cs` covers the serial and line fields.
  **Live check, 2026-12-16:** a temporary Provisioner (`0x0000B114`) was placed
  at Terathan Keep on Trammel. `probe --menu 45332 --sell` printed
  `context menu 0x0000B114: 3 entries, buy at 1, sell at 2`, then
  `vendor window 0x0000B114: 0 for sale, 1 wanted` and
  `sell 1025912 5 gp x1 (0x40006375)`, with no unknown packet. After moving
  within one tile, `probe --say "vendor sell"` printed the same sell window.
  `VendorAI.OnSpeech` accepts `vendor sell` only within one tile; a speech two
  tiles away gets no reply. The temporary Provisioner was deleted and Buffy Staff
  was moved back to `5450,1100,0` on Trammel.
  **Live sale, 2026-12-16:** the shard accepted `0x9F` (`VendorSellReply`), but
  the first sale exposed one more client fault. After the sale the shard sends
  `EndVendorSellPacket` (`0x3B`, 8 bytes). `PacketLengths` listed `0x3B` as 4
  bytes, so the client read half the packet and stopped on unknown packet `0x00`
  after the item had already left the pack and the gold had risen. `0x3B` is now
  8 bytes for `EndVendorSell` and `EndVendorBuy`, with the test
  `FramerSizesEndVendorSellAtEightBytes`. A clean run with a fresh temporary
  Provisioner (`0x0000B160`), a temporary Torch (`0x400060FE`) and a temporary
  100 gp stack (`0x400060FF`) opened the sell window with two wanted lines,
  sold the Torch for 4 gp, stayed connected, and read the pack back with the
  Torch gone and the gold stack at 104 gp. The temporary gold stack and
  Provisioner were deleted, the Torch was already consumed by the sale, and
  Buffy Staff was moved back to `5450,1100,0` on Trammel with the original 15
  pack items.
  **Live buy, 2026-12-16:** a temporary Provisioner (`0x0000B09F`) was placed in
  the Green Acres region at `5449,1098` on Trammel, next to Buffy Staff, and a
  temporary 100 gp stack (`0x400032A3`) was added to her pack. Her Staff Orb
  (`0x40004537`) changed her access level to Player, because
  `BaseVendor.OnBuyItems` makes purchases free for `GameMaster` and above.
  `Session.OpenVendor` opened the buy window; the shard sent 54 goods. The
  `0x74` packet named buy pack `0x40003279`, and the `0x3C` content carried its
  54 display items, including Torch display item `0x400032CB` (graphic `0xF6B`).
  The client sent one `0x3B` buy reply for that display item. The shard answered
  `The total of thy purchase is 8 gold.  My thanks for the patronage.`, the
  client stayed connected, and the pack read back with Torch `0x4000398C` and
  92 gp. The bought Torch, temporary gold stack and Provisioner were deleted,
  the Staff Orb returned Buffy Staff to Seer, and she was moved back to
  `5450,1100,0` on Trammel with the original 15 pack items. The player vendor's
  buyer path and the copy of `golden` in CI are still unexercised; a Player-level
  login is now covered by the version matrix bullet above.
- **Scripted vendor and housing checks, 2026-12-16:** new scenario steps drive
  the vendor and house paths. `OpenVendor` takes a name fragment, or `*` to scan
  nearby mobiles for a context menu with Buy and Sell lines; `SellWindow` clicks
  Sell on the open vendor's menu and waits for a new `0x9E`; `UseHouseSign` uses
  the nearest sign and waits for a new gump after clearing the login region
  banner; `ExpectVendorStock` and `ExpectVendorWanted` assert the minimum line
  counts. `Session.OpenNearbyVendor`, `Session.OpenSellWindow`,
  `Session.UseHouseSign` and `Expect.VendorStock` / `VendorWanted` hold them, and
  `FindHouseSign` now returns the nearest sign rather than the first in
  dictionary order. `WorldState.VendorBuyListCount` and `VendorSellListCount` let
  a wait require a new list instead of passing on a previous vendor's list.
  Built-in scenarios `vendor` and `house` ship in `BuiltIn.All()`.
  **Also fixed:** `0x6C` (`TargetReq` / `CancelTarget`, 19 bytes) was missing
  from `PacketLengths`, so any command that asked for a target stopped the client
  with `Unknown server packet 0x6C`; `FramerSizesTargetRequestAtNineteenBytes`
  covers it. The tests also cover both list counters and
  `FindHouseSignReturnsTheNearestSignInRange`; the suite is 106 tests, 0 failed.
  **Live check, 2026-12-16:** a temporary Provisioner (`0x0000B0CA`) stood in
  Green Acres at `5449,1098` next to Buffy Staff at `5450,1100,0`; `run vendor`
  printed `PASS vendor in 0.1 s, 151 packets` after opening the buy window and
  the sell window from the vendor's context menu. A temporary HousePlacementTool
  placed a SmallOldHouse in Green Acres (house sign `0x4000605B` at
  `5459,1110`), and `run house` printed `PASS house in 0.0 s, 86 packets`; the
  house window carried its Information button (id 2) and the owner string
  `Buffy Staff`. The Provisioner, the house sign and the placement tool were
  deleted, Buffy Staff was moved back to `5450,1100,0`, and the pack was back
  to its 15 items. **Not verified:** the scenario steps do not buy or sell an
  item (that still needs the temporary harness), and `OpenVendor` by a mobile
  name is untested because the client has no mobile-name packet (`0x78` carries
  no name); the `*` form is what the live run used.
- **Scripted vendor trades and copy-world run, 2026-12-16:** scenario steps now
  buy and sell. `Buy` takes a name fragment, an item graphic such as `0xF6B`,
  or `*` for the cheapest line; `Sell` takes the same selectors, with `*`
  picking the first wanted line. `Session.BuyFromVendor` resolves the price
  line to the `0x3C` display item, sends one `0x3B` reply for one unit by
  default, and waits for a new vendor end packet (`0x3B`, counted by
  `WorldState.VendorEndCount`). The buy pack serial now comes from `0x74`
  (`WorldState.VendorBuyPackSerial`); the line at index `i` maps to the stock
  item with `x = i + 1` and `y = 1`, because `VendorBuyListPacket` writes the
  list in order and `VendorBuyContentPacket` sends it in reverse with that x.
  `VendorStock()` now filters by that buy pack serial, not by the vendor serial
  from `0x24` / `0x9E`. `Session.SellToVendor` sends `0x9F` for one unit by
  default and waits for `0x3B`; because `OnSellItems` also returns true when it
  sells nothing, the step then waits for the backpack gold total from item updates to
  rise.
  Buy line descriptions in `0x74` are cliloc numbers on this shard (Torch is
  `1023947`; `probe` printed `buy  1023947 8 gp`), and sell line names can be
  numbers too, so the built-in `vendor` check selects Torch by graphic `0xF6B`
  (`Buy = "0xF6B"`, then `SellWindow = true`, `ExpectVendorWanted = 1`,
  `Sell = "0xF6B"`). A plain `Buy = "torch"` failed on the copy with
  `The buy window has no good matching "torch". The buy list has 54 line(s).`
  The new tests are `VendorBuyLineMapsToItsDisplayItemByStockSlot`,
  `VendorSellLineSelectsByNameAndPackGoldSumsOnlyPackGold` and
  `EndVendorPacketIncrementsItsCounter`; the buy list test also checks the pack
  serial. `dotnet build Headless/NexusUO.Headless.csproj -v q` gave 0 warnings
  and 0 errors; `dotnet test Server.Tests/Server.Tests.csproj -v q` passed 109
  tests, 0 failed.
  **Copy-world run, 2026-12-16:** the shard runtime files, `Config`, `Data`, a
  copy of `Saves`, `Spawns`, `Encyclopedia`, `Application` and `runtimes` went to
  the system temp folder `nexus-world-copy`; its `Config/Server.cfg` used
  `Port=2594`, and the live shard stayed running on `2593`. The live `Saves` was
  not written by these checks. Kestrel in the copy could not bind its HTTP
  port 5000 while the live shard held it; the game listener on 2594 worked and
  the headless client logged in. In the copy's Green Acres: temporary Provisioner
  `0x0000B0FD` (built at `5449,1098`, seen at `5449,1096,0`), a temporary
  HousePlacementTool `0x40005A1D`, a 100 gp stack `0x40005A1C`, and a SmallOldHouse
  placed with the tool whose house sign was `0x40005A30` at `5461,1110`. Buffy
  Staff used the Staff Orb (`0x40004537`) to become Player (`Your access level
  has been changed. You are now Player.`). From `5457,1110,0`, `run house --port
  2594` printed `PASS house in 0.0 s, 87 packets`. From `5450,1100,0`, after the
  graphic selector fix, `run vendor --port 2594` printed `PASS vendor in 0.2 s,
  135 packets`; the pack read back with the gold stack at 96 gp (100 - 8 + 4)
  and no Torch. The copy was stopped with `shutdown.request` (`Save finished in
  0.30 seconds.`, `Exiting...done`), and the copy folder and temporary house
  harness were deleted. **Not verified on the copy:** a textual buy-line name
  match; the copy was discarded.
- **Wildcard and failure-path copy run, 2026-12-16:** a fresh copy of the world
  on port 2594 had a temporary Provisioner `0x0000B4E6` and a 100 gp stack
  `0x40005A74`; Buffy Staff was Player. A scenario file with `OpenVendor = "*"`,
  `Buy = "*"`, `SellWindow = true`, `ExpectVendorWanted = 1` and `Sell = "*"`
  printed `PASS vendor-wildcard in 0.6 s, 124 packets`; the pack read back at
  103 gp (100 - 2 + 5) with 16 items. The first wildcard run failed with
  `The vendor paid no gold for "1025912" (pack gold 98 -> 98)` even though the
  pack later read 103 gp: the gold item update can arrive after the `0x3B` end
  packet. `Session.SellToVendor` now waits for `PackGold()` to rise after `0x3B`,
  with the same timeout, instead of checking once. After the fix,
  `dotnet build Headless/NexusUO.Headless.csproj -v q` gave 0 warnings and 0
  errors and `dotnet test Server.Tests/Server.Tests.csproj -v q` passed 109
  tests, 0 failed. Failure paths were run live with scenario files: after
  removing the gold stack (the bank box was empty: `0x3C` count 0), `Buy = "*"`
  failed in 5.1 s with `The shard did not finish the purchase of "1060834".`;
  `Buy = "no-such-item"` failed in 0.1 s with `The buy window has no good
  matching "no-such-item". The buy list has 55 line(s).`; after buying a Torch
  with `Buy = "0xF6B"`, `Sell = "no-such-item"` failed in 0.1 s with `The sell
  window has no wanted line matching "no-such-item". The sell list has 1
  line(s).` A `SellWindow` step after buying a PlantBowl with `Buy = "*"` failed
  with `The open vendor did not answer with a sell window.` because the
  Provisioner does not want a PlantBowl and `BaseVendor.VendorSell` sends no
  `0x9E` when the wanted list is empty. The copy was stopped with
  `shutdown.request` and deleted; the live shard stayed on 2593. **Not
  verified:** a textual buy-line name match (the shard sends cliloc numbers for
  buy names); the copy was discarded.
- **Scripted vendor amounts, 2026-12-16:** `ScenarioStep` now has `BuyAmount`
  and `SellAmount` (default 1), and `ScenarioRunner` passes them to
  `Session.BuyFromVendor(name, amount, out error, timeout)` and
  `Session.SellToVendor(name, amount, out error, timeout)`; the old one-argument
  overloads call the new ones with 1. The amount goes in the `0x3B` buy reply and
  the `0x9F` sell reply, which the shard reads as `Int16`. Both methods reject an
  amount outside 1 to 32767 before sending: `The buy amount must be between 1
  and 32767.` or `The sell amount must be between 1 and 32767.` The shard clamps
  the trade to the stock in the buy pack (`ProcessSinglePurchase` in
  `Scripts/Mobiles/NPCs/BaseVendor.cs`) or to the amount in the sold stack
  (`OnSellItems`), and the client still checks only the end packet for a buy and
  a rising pack gold total for a sell. The step text shows the count when it is
  not 1, such as `buy 3 of 0xF6B from the vendor`. New tests are
  `ScriptedVendorAmountsDefaultToOneAndParseFromJson`,
  `VendorTradeAmountsMustFitThePacketField` and
  `VendorTradePacketsCarryTheRequestedAmount`.
  `dotnet build Headless/NexusUO.Headless.csproj -v q` gave 0 warnings and 0
  errors; `dotnet test Server.Tests/Server.Tests.csproj -v q` passed 112 tests,
  0 failed.
  **Copy-world run, 2026-12-16:** a fresh copy of the world on port 2594 ran
  while the live shard stayed on 2593. Setup ran as Buffy Staff (`5283,1186,0`,
  map 1): a setup scenario placed a temporary Provisioner (`0x0000B0F9`, seen at
  `5281,1185,0`), added a 1000 gp stack (`0x4000507F`) and used the Staff Orb
  (`0x40004537`) to become Player. The `vendor-amounts` scenario then printed
  `PASS vendor-amounts in 1.0 s, 313 packets`:
  - `OpenVendor = "*"`; `Buy = "0xF6B"`, `BuyAmount = 3` bought 3 Torches for
    24 gp (`The total of thy purchase is 24 gold.`).
  - `Buy = "0xF6B"`, `BuyAmount = 25` asked for 25 Torches when 17 remained in
    stock; the shard clamped the trade to 17 and charged 136 gp (17 x 8 = 136,
    not 200).
  - `Buy = "0xF3F"`, `BuyAmount = 3` bought 3 Arrows as one stack for 6 gp.
  - `Sell = "0xF3F"`, `SellAmount = 2` sold 2 of the 3 Arrows for 2 gp, and
    `SellAmount = 5` with one Arrow left sold 1 for 1 gp.
  - `Sell = "0xF6B"`, `SellAmount = 2` sold one Torch for 4 gp: the sell window
    lists each non-stackable Torch as its own line of amount 1, `Sell` selects
    one line, and the shard clamps the reply amount to that item.
  A `probe --pack --all` after the run read 19 Torches, no Arrows and 841 gp
  (1000 - 24 - 136 - 6 + 2 + 1 + 4), with 35 items in the pack. The copy was
  stopped with `shutdown.request` (`shutdown.request found; saving and
  stopping.`, `Save finished in 0.26 seconds.`, `Exiting...done`) and deleted;
  the live shard stayed on 2593.
  **Throttle:** an earlier run sent the second Buy without a wait and failed
  after 5 s with `The shard did not finish the purchase of "1023947".` although
  the first purchase had finished; the received frames showed the first `0x3B/8`
  and no reply to the second. `Scripts/Network/PacketThrottles.cs` sets 100 ms
  delays on client packets `0x3B` (buy reply) and `0x9F` (sell reply), and
  `HandleThrottle` drops a repeat from a Player inside that delay with no reply.
  A 150 ms `WaitMs` step between back-to-back Buy steps and between back-to-back
  Sell steps made the run pass; Counselor and higher skip the throttle. A first
  attempt as Player also showed that `[TileRXYZ` and `[Self AddToPack` commands
  did not run for a Player, so the fixtures went in as Seer before the orb
  change.
  **Not verified:** the copy was discarded; `[SetThrottle` was not used.
- **Trade pacing and several non-stackable sell lines, 2026-12-16:**
  `Session.Buy` and `Session.Sell` now call `PaceTrade` before they send. Each
  kind has its own last-send time: `0x3B` for a buy and `0x9F` for a sell.
  `Session.TradeSpacingMs` is 150 ms and `Session.TradeWaitMs(lastSendMs, nowMs)`
  returns the remainder; the wait pumps packets and sleeps 10 ms, so packets
  keep arriving. The shard's `PacketThrottles` delay is 100 ms measured from
  receipt, so 150 ms from the client send covers a slow tick. Rejected
  alternative: retry a trade after its 5 s timeout; that hides the dropped
  packet and makes every consecutive trade slow.
  `Session.FindVendorSellLines(selector, max)` returns up to `max` matching
  wanted lines; `FindVendorSellLine` is now its first-result wrapper. `*` or an
  empty selector still returns only the first wanted line. For an explicit
  selector, `SellToVendor` sends the requested amount in one `0x9F` when one
  line matches (the shard clamps a stack), and when several single-item lines
  match it sends one `0x9F` per line with amount 1, waiting for a `0x3B` end
  packet after each send. The 150 ms spacing then keeps the next packet outside
  the throttle. Fewer matching lines than `SellAmount` sells the lines that
  exist, the same clamp rule as buying past stock. One item per packet stays
  under `BaseVendor.MaxSell` (500). The end check and the rising pack gold check
  are unchanged after the last packet. Rejected alternative: put every serial
  in one `0x9F` packet; the shard accepts it (`VendorSellReply` reads a count),
  but one packet per item keeps the per-send spacing and the reply check. New
  tests are `VendorSellLinesSelectStackOrSeveralSingles` and
  `VendorTradePacingWaitsBetweenRepeatedPackets`.
  `dotnet build Headless/NexusUO.Headless.csproj -v q` gave 0 warnings and 0
  errors; `dotnet test Server.Tests/Server.Tests.csproj -v q` passed 114 tests,
  0 failed.
  **Copy-world run, 2026-12-16:** a fresh copy of the world on port 2594 ran
  while the live shard stayed on 2593. `vendor-setup` ran as Buffy Staff
  (`5283,1186,0`, map 1) and printed `PASS vendor-setup in 1.3 s, 365 packets`:
  it placed a temporary Provisioner, added a 1000 gp stack and used the Staff
  Orb (`0x40004537`) to become Player. The `vendor-pacing` scenario then printed
  `PASS vendor-pacing in 1.5 s, 307 packets` with no `WaitMs` step between any
  trades: `Buy = "0xF6B"`, `BuyAmount = 5` bought 5 Torches for 40 gp; the next
  Buy of 3 Arrows (`0xF3F`) for 6 gp followed at once; `SellWindow` opened the
  sell window; `Sell = "0xF3F"`, `SellAmount = 2` sold 2 of the 3 Arrows;
  `Sell = "0xF6B"`, `SellAmount = 3` sold 3 Torches from 3 separate sell lines;
  and `Sell = "0xF6B"`, `SellAmount = 5` with 2 Torches left sold the 2 lines.
  A `probe --pack --all` after the run read 976 gp (1000 - 40 - 6 + 2 + 12 + 8),
  no Torches, 1 Arrow and 17 items in the pack. The copy was stopped with
  `shutdown.request` (`shutdown.request found; saving and stopping.`,
  `Save finished in 0.25 seconds.`, `Exiting...done`) and deleted; the live
  shard stayed on 2593. **Not verified:** `Sell = "*"` with `SellAmount` above 1
  on a non-stackable item (it still sends one line); the copy was discarded.
- **Raised trade throttle copy run, 2026-12-16:** `[SetThrottle` is registered
  at `AccessLevel.Administrator` (`Scripts/Network/PacketThrottles.cs`). Buffy
  Staff (Seer) cannot run it. In the saved world the `.env.admin` account had no
  character, and a character made on it got no reply to `[SetThrottle`. A fresh
  copy of the world on port 2594 was therefore made without `Saves/Accounts`;
  the shard's first-start prompt made an Owner account with the `.env.admin`
  credentials, and a temporary `0xF8` `CreateCharacter` harness outside the
  project made the character `ThrottleAdmin` (`0x0000B0F9`). The harness was
  deleted afterwards, and `accounts.xml` was read by neither the client nor this
  work. As Owner, `[SetThrottle 0x3B 130` and `[SetThrottle 0x9F 130` answered
  `Packet 0x3B throttle is 130ms` and `Packet 0x9F throttle is 130ms`. The
  character placed a temporary Provisioner, added 1000 gp (with the starting
  1000 gp, 2000 gp total) and a `StaffOrb`, then used the orb twice to become
  Player. The `vendor-pacing` scenario printed `PASS vendor-pacing in 1.5 s,
  270 packets` with no `WaitMs` steps, buying 5 Torches and 3 Arrows and
  selling 2 Arrows, 3 Torches and the last 2 Torches. `probe --pack --all` read
  1976 gp (2000 - 40 - 6 + 2 + 12 + 8), no Torches and 1 Arrow. The orb
  returned the character to Owner, and `[SetThrottle` set both delays to
  300 ms, again answered with `Packet 0x3B throttle is 300ms` and
  `Packet 0x9F throttle is 300ms`. Back as Player, a two-Buy scenario with no
  `WaitMs` bought the first Torch, then failed after 5.2 s with `The shard did
  not finish the purchase of "1023947".` The copy was stopped with
  `shutdown.request` (`shutdown.request found; saving and stopping.`,
  `Save finished in 0.29 seconds.`, `Exiting...done`) and deleted, along with
  the temporary harness and prompt input file; the live shard stayed on 2593.
  The result confirms that the 150 ms client spacing still works with a raised
  130 ms throttle, and that a 300 ms throttle is longer than the spacing and
  drops the second trade. **Not verified:** a delay between 130 ms and 300 ms
  (for example 150 ms exactly), and `[SetThrottle` in a world with its own
  Administrator account.
- **Character creation command, 2026-12-16:** `create-character` builds a `0xF8`
  packet of 106 bytes in `ClientPackets.CreateCharacter`, with fixed defaults:
  human male, city index 0, profession 0, stats 30/30/30, Swords 50 and Tactics
  50, hue 0, no hair, shirt and pants hue 0. The layout follows
  `PlayerPackets.CreateCharacter`: name at offset 10, profession at 54,
  gender/race at 70, stats at 71 to 73, skills at 74 to 81, city at 93, shirt
  and pants hues at 102 to 105. `ServerPackets.LoginAnswer.CharacterListReceived`
  is set on every `0xA9`, so an account with zero characters finishes
  `Session.SignIn`; `Session.Enter` is now `SignIn` plus character entry, and
  its empty-list error names `create-character --confirm`.
  `Session.CreateCharacter` checks the name, signs in, sends `0xF8` and then
  `0xBD`, and waits for `World.InWorld` plus `World.PlayerName`. It refuses a
  name that differs from the requested one, because the shard quietly replaces
  an invalid name with `Generic Player`. Packet order matters: the shard rejected
  a `0xBD` sent before a character existed with `Packet (0xBD) Requires State
  Mobile`, so `0xF8` goes first; the shard then asks for the version and enters
  on its next `LoginTimer` tick. `Program.CreateCharacter` sends nothing and
  exits 1 without `--confirm`; only this command reads that flag, and no
  scenario step can send `0xF8`. Rejected alternatives: an interactive prompt
  blocks scripts and unattended runs; a scenario step would let a saved file
  create characters on every run.
  **Name check, 2026-12-17:** the shard's `CharacterCreation.SetName` calls
  `NameVerification.Validate(name, 2, 16, true, false, true, 1,
  NameVerification.SpaceDashPeriodQuote)`, and an invalid name becomes `Generic
  Player` after `0xF8` arrives. `Headless/CharacterName.cs` copies that rule and
  its word lists from `Scripts/Misc/NameVerification.cs`; `Program.CreateCharacter`
  and `Session.CreateCharacter` check the name before connecting, so a bad name
  sends nothing and leaves no character behind. `Session.CreateCharacter` still
  refuses a name that differs after entry as a backstop. The rules are 2 to 16
  letters, a space, dash, period or apostrophe only one at a time and not at the
  start, and no word or title the shard blocks. `CharacterNameMatchesTheShardRules`
  compares both word lists and a set of names (length, marks, case, blocked
  words and titles) with the shard's own `NameVerification.Validate`;
  `CharacterNameExplainsWhyANameIsRefused` checks the reason text. New tests for
  the command are `CreateCharacterIsOneHundredSixBytesWithFixedDefaults`,
  `CharacterListWithNoCharactersStillCountsAsReceived`,
  `CharacterNameMatchesTheShardRules` and `CharacterNameExplainsWhyANameIsRefused`.
  `dotnet build Headless/NexusUO.Headless.csproj -v q` gave 0 warnings and 0
  errors; `dotnet test Server.Tests/Server.Tests.csproj -v q` passed 118 tests,
  0 failed.
  **Command check, 2026-12-17:** against `--host 127.0.0.1 --port 1` (nothing
  listening there, so a connection attempt fails at once), `--character "A"`,
  `--character "Lord Ann"` and `--character "Ann--Lee"` with `--confirm` each
  printed `create-character will not use the name "...": ... Nothing was sent,
  so no character was created.`, exited 1, and gave no socket error: no
  connection was tried. The three reasons were `the name must have 2 to 16
  letters, not 1`, `the name starts with a word or title that the shard does not
  allow`, and `the name can use only one space, dash, period or apostrophe
  in a row`. `--character "Test Hero"` without `--confirm` printed the
  dry-run line and exited 1; with `--confirm` it tried to connect and failed with
  `SocketException`, as a valid name should. The live shard stayed on PID 30424
  at port 2593.
  **Live restart and creation, 2026-12-17:** the live shard was stopped with an
  empty `shutdown.request` (gone after 4 s, game port closed, `Saves/` updated)
  and started again from the repository root as PID 18312, with stdout and
  stderr redirected to `%TEMP%\nexusuo-live-out.log` and `nexusuo-live-err.log`.
  The log showed `Listening: 127.0.0.1:2593` and `Initialized 751 Teleporter
  Regions.`. On the restarted shard, `create-character --character "Demo Dana"
  --confirm` on the `.env.admin` account printed `created Demo Dana
  0x0000B0F9 at 3503,2574,14` and exited 0. The shard log showed `Character:
  Demo Dana (serial=0x0000B0F9)`, `Started: New Haven (3503, 2574, 14) in
  Trammel` and `Entered World (0xB0F9 "Demo Dana")`. A `probe --character
  "Demo Dana" --pack` relog read the name `Demo Dana`, serial `0x0000B0F9`, map
  1 at `3503,2574,14`, and exited 0. The live shard is PID 18312 on port 2593.
  **Copy-world run, 2026-12-16:** a fresh copy on port 2594 was made without
  `Saves/Accounts`; its first-start prompt made an Owner account `CreateTest`
  with no characters, and the live shard stayed on 2593. Without `--confirm`,
  `create-character --character "Test Hero"` printed `No character was created.
  Add --confirm to create "Test Hero" on CreateTest@127.0.0.1:2594: human male,
  city index 0, stats 30/30/30, Swords 50 and Tactics 50.`, exited 1, and made
  no connection (boot log: 0 connections). With `--confirm` it printed
  `created Test Hero 0x0000B0F9 at 3503,2574,14`; the shard log read
  `Character: Test Hero (serial=0x0000B0F9)` and `Started: New Haven (3503, 2574,
  14) in Trammel`. A `probe --pack --all` relog read `Test Hero`, `0x0000B0F9`
  and 1000 gp in the pack. A missing `--character` printed `create-character
  needs --character <name>.` and exited 1. With `--character "A"` and
  `--confirm`, the shard created `Generic Player` and the client exited 1 with
  `The shard named the character "Generic Player" instead of "A".` The copy was
  stopped with `shutdown.request` (`Save finished in 0.30 seconds.`,
  `Exiting...done`) and deleted, along with its account and prompt file; the
  live shard stayed on 2593. **Not verified:** the enhanced-client `0x8D`
  creation path and cities, races, looks, stats or skills other than the fixed
  defaults; the copy was discarded.
- **A character can be on another facet.** Buffy Staff stood on map 0 at the
  vendors' coordinates and saw no mobile and no item, because the house and the
  vendors are on map 1 (`/api/agent/players` showed the other character on map 1
  at 5434,1146). `[go <serial>` moved her onto the vendor's map and the world
  appeared. The map change packet now sets `WorldState.MapId`; see the next
  bullet.
- **Map change packets, 2026-12-16:** `MapChange` sends `0xBF` subcommand `0x08`
  with one map id byte at offset 5 (`Server/Network/Packets.cs:1539`).
  `ServerPackets.Extended` now reads it into `WorldState.MapId` and returns
  before the context-menu branch. The context menu (`0x14`) path is unchanged,
  and short or unknown subcommands are ignored. The test
  `MapChangePacketSetsWorldMapId` in `Server.Tests/HeadlessClientTests.cs` sends
  map id 1 and then 0. **Live check, 2026-12-16:** `probe` printed `map 1` for
  Buffy Staff on Trammel at `5450,1100,0`. A second probe with
  `--say "[go Felucca"` printed `map 0`, a third with
  `--say "[go Trammel"` printed `map 1`, and a final plain probe still printed
  `map 1` at `5450,1100,0`. The character moved to another facet and back.
- **The item list, 2026-12-13:** `probe` printed the nearest twelve items, which
  hid a plot's loot barrels behind its fence of identical barrels. `--all` now
  prints every item in range with its own tile (`at x,y`) and opens the whole
  `items inside containers` list, so a barrel is picked by position, not by
  guessing a serial. It also settled a report that read as no loot: the fence
  barrels and the loot barrels share graphic `0x0E77`, and only the tile tells
  them apart once the arm minute has taken the hue from 946 to 0.
- **Accounts:** at the time of that run the shard created accounts on first
  login (this is now off while `Kestrel.WebAccountCreation=True`), so an
  early probe made an account named `nobody-here`, which is unused. The matrix Player account
  `HeadlessPlayer` (character `Headless Player`) was made the same way on
  2026-12-16; its password is in `.env.player`, which is git-ignored.
  `accounts.xml` was read by neither the client nor this work.
- **Review fixes, 2026-12-17.** The vendor context menu range in the client is
  now 8 tiles to match `VendorBuyEntry`/`VendorSellEntry`; `OpenNearbyVendor`
  continues to the next candidate when one opens no window; `BuyFromVendor`
  requires the pack to lose gold or gain items after the end packet, so a refusal
  end packet is not a purchase; `run --repeat N` no longer treats `N` as a
  scenario name; and the vendor packet and version-matrix comments match the
  current shard. Built with the shard stopped: `dotnet build NexusUO.sln -v q`
  -> 0 warnings, 0 errors; focused `Server.Tests` run -> 77 passed, 0 failed.
  **Not verified live:** a vendor trade or version matrix run on the rebuilt
  client.

- **Options and robustness pass, 2026-12-19:** `create-character` accepts the
  creation options below through `CreateCharacterOptions` and checks them
  against the shard's limits before connecting. The plain `0xB0` framer and
  parser check every length and keep only the bytes that fit. A walk records
  the step where it stopped and why, and `probe` and the runner print it. Trade
  spacing is configurable with `--trade-spacing-ms`. A scenario step accepts a
  `SellItems` list, and `run vendor --item <selector>` changes the item the
  built-in vendor check trades. **Changed on 2026-12-19; not yet built or
  tested at the time of writing.** New tests in
  `Server.Tests/HeadlessClientTests.cs` are
  `CreateCharacterOptionsFillThePacketFields`,
  `CreateCharacterOptionsCheckTheShardLimits`,
  `PlainGumpFramesAndParsesLayoutAndLines`,
  `PlainGumpWaitsForTheRestAndRefusesImpossibleLengths`,
  `TradeSpacingCanBeConfigured`, `SellStepAcceptsSeveralItems` and
  `BuiltInVendorUsesTheChosenItem`.

## Known gaps and next step

- **Character creation sends what the command line gives it.** `create-character`
  now accepts gender, race, city, profession, stats, skills and appearance
  options (`--race`, `--gender`, `--female`, `--profession`, `--stats`,
  `--skills`, `--city`, `--skin-hue`, `--hair`, `--hair-hue`, `--beard`,
  `--beard-hue`, `--shirt-hue`, `--pants-hue`). `CreateCharacterOptions.Validate`
  checks them against the shard's `CharacterCreation.SetStats`, `ValidSkills`
  and `AccountHandler.StartingCities` limits before connecting. The city list
  copies the ten normal cities; a Siege shard offers two, so an index above 1
  there closes the connection and the command reports a create timeout. Hair,
  beard and skin values the race does not allow are ignored or clipped by the
  shard without a reply. The name check copies the shard's rule and word lists;
  `CharacterNameMatchesTheShardRules` fails if the two lists differ, but a shard
  with different rules at run time can still rename a name this client
  accepted. The command then fails after creation and names the new name. The
  enhanced-client `0x8D` path is not built and no scenario step creates a
  character.
- **The plain gump (`0xB0`) is a compatibility path.** The shard sends the packed
  `0xDD` once compression is on, so `0xB0` was read from one class and never seen
  on the wire. Its framer and parser now check every length and keep only the
  bytes that fit; the layout still comes from the old packet shape and is tested
  with synthetic packets only.
- **A walk still stops at the first missing ack or refusal.** It now records the
  step number and reason (`LastWalkStoppedStep`, `LastWalkStopReason`), and
  `probe` and the runner's passed list print them, so an early stop is visible
  instead of a smaller count. It does not continue past a refusal.
- **There is no pathfinding, by design.** The client has no map or tile data;
  it receives only what the shard sends about nearby mobiles, items and its own
  position, and the shard decides whether a step is allowed. Loops around
  furniture, doors and stairs stay hand-written direction lists.
- **The built-in vendor check trades one chosen item.** `run vendor` looks for a
  vendor within 8 tiles (the vendor context menu entry range is 8), buys one
  Torch (graphic `0xF6B`) and sells one Torch back by default;
  `run vendor --item <selector>` trades another name, graphic or `*`. The vendor
  must sell that item and the character needs the price in the pack or bank
  unless it is GameMaster or above, which buys free. `BuyFromVendor` waits for
  the end packet and then for pack gold to fall or the pack's item total to
  rise, so a refusal end packet is not counted as a purchase; `SellToVendor`
  waits for pack gold to rise. `Buy` still names one item;
  `BuyAmount` and `SellAmount` set the unit count (default 1).
- **Trade spacing is configurable.** `Session` spaces two buy packets and two
  sell packets by 150 ms from the last send by default. `--trade-spacing-ms N`
  (0 to 5000) changes it for a run. A raised 130 ms `[SetThrottle` delay passed
  the copy run on 2026-12-16; a 300 ms delay dropped the second Buy, which then
  failed after about 5 s with "The shard did not finish...". An operator who
  raises the shard's delay above 150 ms sets `--trade-spacing-ms` above that
  delay, or adds a `WaitMs` step between trades. Counselor and higher skip the
  throttle and need no wait.
- **A sell step can list several item types and spaces its lines.**
  `VendorSellListPacket` (`0x9E`) sends one line per non-stackable pack item.
  `SellAmount` above 1 sends one `0x9F` packet per matching line, 150 ms apart,
  so selling many items takes time; fewer matching lines than asked sells the
  lines that exist. `SellItems` lists several selectors for one step and the
  runner sells each in turn with `SellAmount`. `*` still selects only the first
  wanted line, so it sells one non-stackable item.
- **`SellWindow` needs a wanted item.** The shard sends no `0x9E` sell window
  when the vendor wants nothing in the pack; the vendor says it is not
  interested and the step fails with "The open vendor did not answer with a
  sell window."
- **The vendor and house checks need something near.** `run house` looks for a
  house sign within 5 tiles. The house window shows its page buttons only to the
  owner or a friend, so `run house` fails with a stranger's sign. Neither check
  places or spawns a fixture; the copy-world run used temporary fixtures.
- **The packet table is a census, not a proof.** `PacketLengths` now lists every id
  this shard can send that the client has seen or read out of a packet class. A
  new server packet still stops the client with its id in the message, on purpose.
- Next step: run the matrix on `HeadlessPlayer` after 2026-12-26 and 25 hours
  of play time to see the kick. The kick-branch chat lines stay unobserved until
  then.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
