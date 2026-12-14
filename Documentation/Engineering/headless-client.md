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
| `Headless/Scenarios/BuiltIn.cs` | the five scenarios that ship |
| `Headless/Tools/Diagnostics.cs` | census, fuzzer, soak, version matrix |
| `Headless/Tools/Stand.cs` | `stand`: log in, keep the connection alive, print what arrives |
| `Headless/Tools/Probe.cs` | `probe`: one report of what the stream says about the character and its surroundings |
| `Headless/Tools/Sniffer.cs` | the pre-login dump, for when a census cannot start |
| `Headless/Tools/GumpImage.cs` | gump text drawn to PNG, with a hash and a golden compare |
| `Headless/Program.cs` | the command line and the exit codes |
| `Server/Network/Compression.cs` | gained `Decompress` and `HuffmanDecoder`, the mirror of the encoder |
| `Server.Tests/HeadlessClientTests.cs` | 12 tests over the parts that need no shard |

Commands: `run`, `list`, `stand`, `probe`, `census`, `sniff`, `fuzz`, `soak`,
`matrix`, `template`, `golden`, `help`. Exit codes run 0 to 9 and are listed by `help`.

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
| The client version arrives separately in `0xBD`, as a string; a version below `ClientVerification.Required` is kicked after a delay, but staff are exempt | `PlayerPackets.cs:88`, `:2013`; `Scripts/Misc/ClientVerification.cs:76`, `:84` |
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

The five seed scenarios, chosen for open gaps rather than for coverage:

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
- **Tested without a shard:** 16 tests pass, in `Server.Tests/HeadlessClientTests.cs`
  and `Server.Tests/HeadlessHuffmanLengthTests.cs`. They cover the Huffman decoder
  against our own encoder (every single byte, every length up to the 4096-byte
  buffer, and several regions in one stream), the framer (fixed, variable,
  incomplete, unknown, and one-byte packets), the packet writers against the field
  offsets the shard reads, gump entry parsing, and the PNG renderer being stable
  byte for byte.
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
  `matrix` reported 5 of 5 versions reaching the world, but see the caveat below.
  `golden` wrote the welcome gump's layout text to a PNG twice with the same hash
  and reported a match. `sniff` printed the `0xA8` reply before compression starts.
- **The version matrix does not test the version rule.** A staff account is exempt
  from `ClientVerification`, so every version string reaches the world. Run the
  same command on an ordinary player account to learn which versions are allowed.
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
- **Not verified:** the sell window (`0x9E`). `vendor sell` two tiles from
  Winthrop produced no reply in the journal, so either nothing in the pack is
  something he buys or `BaseVendor.VendorSell` stopped at `CheckVendorAccess`; the
  client sends the line and the keyword, and that is all the stream shows. A
  Player-level login (the version rule), the player vendor's buyer path, an actual
  purchase, and the copy of `golden` in CI are also unexercised.
- **A character can be on another facet.** Buffy Staff stood on map 0 at the
  vendors' coordinates and saw no mobile and no item, because the house and the
  vendors are on map 1 (`/api/agent/players` showed the other character on map 1
  at 5434,1146). `[go <serial>` moved her onto the vendor's map and the world
  appeared. Player level `0xBF 0x08` is not parsed, so `WorldState.MapId` stays 0
  and cannot be trusted.
- **The item list, 2026-12-13:** `probe` printed the nearest twelve items, which
  hid a plot's loot barrels behind its fence of identical barrels. `--all` now
  prints every item in range with its own tile (`at x,y`) and opens the whole
  `items inside containers` list, so a barrel is picked by position, not by
  guessing a serial. It also settled a report that read as no loot: the fence
  barrels and the loot barrels share graphic `0x0E77`, and only the tile tells
  them apart once the arm minute has taken the hue from 946 to 0.
- **Accounts:** the shard creates accounts on first login, so an early probe made
  an account named `nobody-here`, which is unused. `accounts.xml` was read by
  neither the client nor this work.

## Known gaps and next step

- **A character has to exist already.** The client does not create one;
  `CreateCharacter` (`0xF8`) is registered on the shard but not written here,
  because a tool that makes characters belongs behind an explicit confirmation.
- **The plain gump (`0xB0`) is best effort.** The shard sends the packed `0xDD`
  once compression is on, so `0xB0` was read from one class and never seen on the
  wire.
- **A walk stops at the first missing ack or refusal.** That is deliberate, but it
  means an obstacle or a lagging shard ends a long walk early, and the run reports
  fewer steps than were asked for.
- **There is no pathfinding.** A walk is a list of directions. Loops around
  furniture, doors and stairs have to be written by hand.
- **The vendor and housing paths have no scripted check.** `OpenVendor`,
  `VendorStock`, `Buy`, `Sell` and `FindHouseSign` exist and write packets that
  match the handlers, but no live vendor or house sign was found to try them on.
- **The packet table is a census, not a proof.** `PacketLengths` now lists every id
  this shard can send that the client has seen or read out of a packet class. A
  new server packet still stops the client with its id in the message, on purpose.
- Next step: run the vendor and house checks on a copy of the world, and add a
  Player account to the matrix so the version rule is tested.
