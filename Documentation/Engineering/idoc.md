# Condemned houses (IDOC) and the plot raffle

## Purpose and the problem it solves

A house that decays to the last stage used to be deleted, its contents left on
the ground and a few of them taken by grubbers. The plot then opened to anyone
who could place a house there first. The live shard does it differently since
Publish 122: the contents are packed into barrels that players break with their
fists, and the empty plot goes to a raffle on The Plot Brokers Ledger. This
page describes the copy of that system, including the two questions the
operator must be able to answer without a build: which item kinds the collapse
removes, and how fast a raffle ticket gets more expensive.

The decay cycle itself is unchanged: six stages (Like New, Slightly Worn,
Somewhat Worn, Fairly Worn, Greatly Worn, In Danger of Collapsing), at least
five days from Like New to IDOC, then 12 to 24 hours in IDOC. A condemned house
becomes private and loses its friends, co-owners and access list.

## File map

| File | Owns |
| --- | --- |
| `Config/Idoc.cfg` | every key below, with the delete list and the ticket price |
| `Scripts/Multis/Houses/Idoc/IdocSettings.cs` | reads the keys; `ShouldDelete(Item)`; `NextTicketPrice` |
| `Scripts/Multis/Houses/Idoc/IdocCollapse.cs` | packs the plot, removes the listed items, places barrels and fence, starts the raffle |
| `Scripts/Multis/Houses/Idoc/IdocBarrel.cs` | `IdocBarrel` (loot barrel, `IDamageableItem`), `IdocFenceBarrel`, the shared hit rule `IdocBarrelRules` and the effect forwarders `IdocBarrelEffect` |
| `Scripts/Multis/Houses/Idoc/IdocHold.cs` | the overflow crate, its 30-second retry, the login delivery and the `[IdocHolds` GM command |
| `Scripts/Multis/Houses/Idoc/IdocPlotLedger.cs` | the ledger item, ticket sales, the draw, the claim, the one-minute clock |
| `Scripts/Multis/Houses/Idoc/IdocPlotLock.cs` | `IdocPlotLock`, the invisible claim item that holds the plot for the winner after the ledger deletes itself |
| `Scripts/Multis/Houses/Idoc/IdocPlotRegion.cs` | `IdocPlotRegion`, which blocks the plot or names the account that may place |
| `Scripts/Multis/Houses/Idoc/Gumps/PlotBrokerGump.cs` | the ledger window: status, plot, balances, statistics, quantity field |
| `Scripts/Multis/Houses/Idoc/Gumps/PlotBrokerInfoGump.cs` | the Information window behind the ledger's Information button |
| `Scripts/Multis/Houses/Idoc/Gumps/PlotBrokerConfirmGump.cs` | the Confirm Purchase window with Yes and Cancel |
| `Scripts/Multis/Houses/Idoc/Gumps/CondemnedHousingGump.cs` | the Condemned Housing Ledger: the paged list of IDOC house locations |
| `Scripts/Multis/Houses/BaseHouse.cs` | `OnCondemned` clears access; `Decay_Sandbox` calls `IdocCollapse.Collapse` |
| `Scripts/Multis/Houses/HouseSign.cs` | shows "Collapse in: ..." in the IDOC stage, in the tooltip only |
| `Scripts/Multis/Houses/DynamicDecay.cs` | the six stage durations |
| `Scripts/Services/City Loyalty System/Trading/Mobiles/TradeMinister.cs` | the two context menu entries that open the lists |
| `Server.Tests/IdocTicketPriceTests.cs` | guards the ticket price rule |

## The sign countdown

`HouseSign.GetProperties` writes the `Collapse in: ...` line only while the
house is in `DecayLevel.IDOC`, that is, in danger of collapsing. Every earlier
stage shows the condition line and no time. The line goes into the object
property list, so a player sees it on mouse over and nowhere else; no gump
shows it.

`FormatTimeLeft` picks one unit: hours while an hour or more is left, minutes
in the last hour, and seconds in the last minute. Seconds round up and never
show 0. The time comes from `BaseHouse.NextDecayStage`, the date the stage
ends, so the countdown holds across a restart.

A tooltip alone does not count down. The client keeps the property list it was
last sent, so it shows the value from the first mouse over until a new list
arrives. `BaseHouse.SignCountdown_OnTick` runs every second from
`BaseHouse.Configure`. For each house whose `m_CurrentStage` is
`DecayLevel.IDOC` it calls `InvalidateProperties` and then sends the whole list
with `SendPropertiesTo` to every player who can see the sign and is within 18
tiles of it. Every other house costs one check and sends nothing.

The first version only called `InvalidateProperties`, which sends packet `0xDC`,
the hash of the new list. A client that already holds the sign's tooltip did not
ask for the new list: the tester saw one value for a whole 30-second stage. The
full `0xD6` list now goes out every second, so the client gets the new text
without asking for it.

## How a collapse runs

`BaseHouse.CheckDecay` sees `DecayLevel.Collapsed` and calls `Decay_Sandbox`.
`KillVendors` runs first, as before. With `Idoc.Enabled=True`,
`Decay_Sandbox` calls `IdocCollapse.Collapse(this, recs, map)` and then
`Delete()`, so the house structure (sign, addons, doors, teleporters) goes with
the house and is never packed.

`Collapse` walks every rectangle of `house.Region.Area` and collects the
top-level items, that is, items whose `RootParent` is null; a container brings
its contents with it. For each item `IdocSettings.ShouldDelete` decides
between `Delete()` and the barrel pile. `IsGozaMat`, `IsVetReward`,
`IsWaterContainer` and `IsHouseOnly` name the kinds; `Stackable`, `Weight` and
`item is CommodityDeed` / `BankCheck` cover the rest. The full list from the
wiki is in the config file.

The survivors are spread over `IdocBarrel`s, 125 places to a barrel, which is
the client's limit for a container. A place is one top-level item or one item
inside a container, at any depth: `Slots(item)` is `1 + item.TotalItems`. A
chest of 125 items therefore takes 126 places, so it and 124 of its items fill
one barrel and one random item moves to the next barrel with room. The barrels
are counted from that total, then filled in order: an item that does not fit
starts the next barrel, and a container that does not fit on its own keeps its
barrel and gives random items up, one at a time, until the barrel is back at
125. Those items go into the next barrels in the order they were taken out, and
a barrel is added at a reused tile if the spill needs one more.

Each barrel is placed on a random floor tile inside the fence, that is, one
that is not on the outline, so the same house does not put its barrels in the
same place twice; the ledger's tile is left free. A plot too small for that
many free tiles reuses tiles before any barrel is lost. The barrels answer no tooltip (`SendPropertiesTo` and
`OnAosSingleClick` are empty), because a full barrel is meant to be a gamble.

A barrel remembers who hit it and for how much (`m_Damage`). On the last hit,
`Break` splits the contents along those numbers by the creature loot rule: a
damager needs at least a sixteenth of `Idoc.BarrelHits` to have a share, each
item goes to one taker chosen by a damage-weighted roll, and each taker's share
follows the backpack, bank, hold order. A damager short of that share is left
out. The barrel also keeps the last attacker (`m_LastAttacker`), because the
last hit breaks it from the `BarrelHits` setter, where no attacker argument
exists. The damage table is saved too (`IdocBarrel` serialization version 1),
so a restart between hits keeps the shares instead of dropping the load on the
ground. Only a GM who sets `BarrelHits` to 0 by hand, with
nobody having hit the barrel, leaves the items on the ground. The barrels cannot be opened: `OnDoubleClick` attacks the barrel
when the player is in war mode. `CheckHit` refuses a weapon, and refuses an
attacker whose backpack cannot take 50 items and 100 stones. The damage is the
fixed `Idoc.BarrelDamagePerHit`, so skills and weapon types change nothing. On
the last hit, `Break` hands each item over in three steps: the backpack first,
the bank box second, and an `IdocHold` crate when both refuse it. The attacker
is told which step caught the overflow. The live shard deletes
account-bound, house-only, commodity deed, stackable, goza mat, bank check,
heavy (255+), linked attendant, veteran reward and heavy water container items;
each is a separate key here, so an operator can keep any of them.

A grey barrel fence marks the plot. The plot is the set of house floor tiles,
taken from the area rectangles of `house.Region.Area`, so it has the shape of
the house and not of a box drawn around it. `PlotTiles` builds that set and
`OnOutline` marks a tile whose north, south, east or west neighbour is not
floor. `PlaceFence` puts one `IdocFenceBarrel` on every outline tile, so an
L-shaped house gets an L-shaped fence and the notch stays outside it.

`Union` builds the plot box, the smallest rectangle that holds the footprint
rectangles, and that box is what the ledger, its region and the raffle use. A
one-tile step strip is left out of the box, so the size label stays the size of
the house, but it is still fenced: the barrels close the door gap. The barrel
graphic `0x0E77` is impassable in the client data
(`tiledata.mul`, flag `0x40`), which makes the line a solid wall without a
region or an invisible blocker. A fence barrel cannot be broken at first:
`StartLife` calls `Arm`, which clears `Breakable`, and a `Timer.DelayCall` sets
it again after `Idoc.FenceArmMinutes`, one minute. At that moment the barrel's
hue also drops to 0 (`ArmHue`), so players can see which barrels give way. After
that the barrel follows the same unarmed rule as a loot barrel, with the same
fixed damage, and its hits come from the same `Idoc.BarrelHits` key, 300 by
default; a broken one simply disappears, because it carries nothing. The fence
barrel adds one rule of its own: `CheckHit` passes `needsOnFoot`, so a mounted
attacker is refused with "You must be on foot to break the barrel." Every fence
barrel removes itself after `Idoc.FenceHours`.

The two moments are absolute dates, `m_DeleteAt` and `m_ArmAt`, not timer
delays. `Arm` and `ScheduleExpiry` compare them with `DateTime.UtcNow` and
schedule only the time that is left, and both dates are saved with the barrel
(serialization version 2). A restart therefore resumes the fence where it was:
a barrel saved 40 minutes into its hour is deleted 20 minutes after the load,
and one saved before the arm minute stays unbreakable for the rest of that
minute. The item decay system does not apply: `Item.Decays` requires
`Movable`, and a fence barrel is `Movable = false` with `DecayTime` zero, so the
GM window shows `Decays: False` and `DecayTime: 0:00:00` by design. The world
save purges decaying items only at a save (`ThreadedSaveStrategy.ProcessDecay`),
so item decay could never be the one-hour clock anyway.

`IdocCollapse` then creates the `IdocPlotLedger` at the box centre
(`IdocPlotLedger.Create` moves it to `Center`) and blocks the plot with an
`IdocPlotRegion` that has no account. The ledger then moves to `LedgerTile`, the
free floor tile nearest that middle, because the middle of a box around an
irregular house can be grass outside the fence. With the fence solid, a player
reaches the ledger by breaking one fence barrel, which is the live flow.

The region lasts the whole raffle: nobody can place. At the draw,
`RegisterRegion(m_Winner)` swaps it for one that names the winner's account, so
the winner may place during the three claim days while everyone else stays
blocked. `Deserialize` rebuilds one of the three states - no account, winner, or
claimed account - so a restart no longer reopens a running plot. The claim moves
the winner's region to an `IdocPlotLock` and deletes the ledger, so that region
outlives the ledger (see "The claim lock" below).

`m_FenceUntil` is saved with the ledger (serialization version 2) as the moment
the fence barrels remove themselves. While it is in the future, `OnMoveInto`
refuses every controlled mobile: a pet, a summon, a familiar, or any other
`BaseCreature` with a `ControlMaster`, `Controlled` or `Summoned` set. A
follower cannot walk through the gap a broken barrel leaves. A rider is taken
off with `BaseMount.Dismount(m, m, BlockMountType.DismountRecovery, 10s)`, the
same call the dismount special makes, so the rider cannot mount again for ten
seconds. The mount goes to the rider's old tile, or, when that tile is inside
the plot, to a free tile on the ring just outside it (`MountSpot`); the rider
then walks in and is told why. Staff ranks pass the follower block, so a staff
member may bring a pet in, but a mounted staff member is dismounted like
anyone else. The block lifts by itself when the fence deletes itself, so
the loot barrels that still stand can be reached by pets again.

## The overflow crate

`IdocHold` is a container on `Map.Internal`, keyed by the character's serial, so
it saves with the world and nobody can walk up to it. `Hold` drops the item in
the crate and starts a 30-second `Flush` timer. `Flush` calls `Deliver` for each
crate, and `Deliver` retries `Give` (backpack, then bank box) for every item and
deletes the crate when it is empty. `PlayerMobile.OnLogin` calls
`IdocHold.Deliver(this)`, so a character who logs off with items still held
finds them in the backpack or the bank box at the next login when they fit by
then.

When a crate's character is gone, `Flush` stops asking for the owner and the
crate stays on `Map.Internal` with its items. `IdocHold.Initialize` registers
`[IdocHolds` at `AccessLevel.GameMaster`: with no argument it lists the orphan
crates sorted by serial (`#N`, serial, former owner serial, item count); with
`<number> <character>` it resolves an online `PlayerMobile` by name and gives
that crate's items through `Give` (backpack, then bank box) and `Hold` (a new
crate for the character) and deletes the old crate when it is empty. The
command uses the same list numbering as the printout, so it is stable only
while no other crate appears or disappears between the two commands.

## Forcing a collapse for a test

`Scripts/Commands/Condemn.cs` registers `[Condemn` at `AccessLevel.Administrator`.
It targets a `HouseSign` (or a `BaseHouse`), calls `house.OnCondemned()` so the
house loses its access lists, then calls `BaseHouse.ForceCollapse()`.

`ForceCollapse` is the only new member on `BaseHouse`. It sets the private
`m_CurrentStage` to `DecayLevel.Collapsed`, clears `NextDecayStage` and calls
`Decay_Sandbox`, so the test runs the same packing, barrel, fence and raffle
code as a real collapse. The command prints the house name and its location,
and it cannot be undone.

## Stepping the decay stages

`Scripts/Commands/IdocStage.cs` registers `[IdocStage` at
`AccessLevel.Administrator`. It targets a `HouseSign` (or a `BaseHouse`) and
does one of two things:

- With no argument it moves the house one stage forward through
  `SetDynamicDecay`: Like New, Slightly Worn, Somewhat Worn, Fairly Worn,
  Greatly Worn, In Danger of Collapsing. A use in the last stage calls
  `OnCondemned` and `ForceCollapse`, so the house falls through the normal
  collapse path and the barrels, fence and raffle appear.
- With a time such as `2h`, `1h30m`, `45m` or `30s` it sets
  `DecayLevel.IDOC` and `NextDecayStage` that far ahead, which is what the sign
  tooltip counts down and what ends the stage. It also starts one
  `Timer.DelayCall` on `CheckDecay` for that moment, because `Decay_OnTick` runs
  once a minute and a 30-second test would otherwise wait for the tick.

`TryParseTime` reads days, hours, minutes and seconds in one string and refuses
a bare number, because its unit would be a guess. A time of zero collapses at
once.

A house whose owner is active never decays: `DecayLevel` calls `CanDecay`, which
is false for an active account, so the getter resets the stage. The command
therefore sets the new `BaseHouse.ForceDecay` property, which skips that reset,
and calls `OnCondemned` once so the house is private. `RefreshDecay` also
returns false while the flag is set; otherwise a friend who double-clicks the
sign would put the house back to Like New.

`ForceDecay` is a `CommandProperty`, so `[props` shows and clears it, and it is
not saved: a restart clears it, so no house keeps decaying by accident.

Rejected: a side table of forced houses inside the command, which a restart or
reload loses and which leaves `BaseHouse` unable to answer whether it decays;
and saving the flag, which turns a test aid into permanent world state.

## Forcing the draw for a test

`Scripts/Commands/IdocDraw.cs` registers `[IdocDraw` at
`AccessLevel.Administrator`. It targets an `IdocPlotLedger` and sets `EndsAt` to
`DateTime.UtcNow`, so the `IdocClock` tick draws on its next pass, at most a
minute later. The shortest raffle the config allows is one hour, because
`IdocSettings.MinRaffleHours` clamps `Idoc.Raffle.MinHours` with `Math.Max(1,
...)`, so without this command a draw cannot be watched in one session. The
command refuses a ledger that already has a winner, and it refuses one whose
`TotalTickets` is 0, because a draw with no entry calls `Release`, deletes the
ledger and blocks the plot for `NoEntryHours` - a slip that would cost the test
plot.

`EndsAt` is a writable `CommandProperty` for that command, so a GM can also move
it with `[props` on the ledger and the props window's date box. The sign-up
moment is not moved with it: `SignupsOpen` also needs `RaffleOpen`, so buying
stops at the new draw moment whatever `SignupCloses` says.

## The raffle

`IdocPlotLedger` is an item, so it and its entries are saved with the world and
the raffle survives a restart without a new save file. It uses graphic `0xB3FD`
(44 by 149 pixels, impassable, partial hue), height 1 and weight 255. Its label is the plain name `Plot Broker's Ledger`,
not cliloc 1165132, and its hue is a state: 262 while sign-ups are open and 227
from the moment they close, applied by `UpdateHue` from `Tick` (once a minute),
from `Create` and from `Deserialize`. The impassable and partial hue flags come
from the art, not from code. Its static `All` list
feeds the `IdocClock` timer, which ticks once a minute and calls `Tick` on each
ledger. The ledger holds `Plot`, `PreviousHouse`, `EndsAt`, `SignupCloses`,
`Winner`, `ClaimUntil`, `Claimed` and the ticket entries, all visible to a GM
through `[props`.

- Length: `Utility.RandomMinMax(MinHours, MaxHours)`, 24 to 48 hours.
- Sign-ups close `EndsAt` minus `CloseMinutes`, 30 minutes by default.
- `Buy` takes gold and platinum through `Banker.Withdraw`, which uses the
  account balance. A player who owns the maximum number of houses cannot buy.
- Ticket ownership is per account (`from.Account.Username`), so any character
  on the account adds to the same entry. The buyer gets one `MapItem` with the
  plot pin, on the first ticket only: `IdocRaffleEntry.MapGiven` remembers that
  the account already has its map, and cliloc 1165131 is sent only then.
- `m_TotalSpend` adds up what the plot's tickets were sold for, and
  `m_Number` is the raffle number the window shows as "Plot #"; `NextNumber`
  takes one more than the highest ledger that exists.
- The raffle is a gold sink. `Buy` calls `Banker.Withdraw(from, total, true)`,
  which lowers the account's currency, and no path pays it back: a plot with no
  winner is released and its gold stays gone. The purchase is all or nothing -
  the total for the chosen quantity is checked and taken once before a single
  ticket is granted - and the banker's "~1_AMOUNT~ gold has been removed from
  your bank box" message (cliloc 1155856) makes the sink visible to the buyer.
  A quantity of 1 to 100 is accepted, and `m_TotalSpend` records what the plot
  has taken.
- Price: `StartingTicketPrice * TicketPriceMultiplier ^ tickets`, rounded up.
  `tickets` is `IdocPlotLedger.TicketsBoughtBy(account)`, the sum over every
  open ledger, which is the "across all raffles" rule. With the defaults the
  first ticket is 5,000 gold and the tenth is 20,228.
- At `EndsAt`, `Draw` picks one entry weighted by its ticket count. The winner's
  online characters get a message with the deadline.
- With no tickets, `Draw` calls `Release`, which leaves an `IdocPlotRegion` for
  `NoEntryHours` and deletes the ledger.
- The winner claims by using the ledger. `Claim` sends cliloc 1165144, a line
  with the time that is left, then calls `HandOver`: it creates an
  `IdocPlotLock` for the winner's account and deletes the ledger.
- The claim window starts at the draw, not at the claim: `ClaimUntil` is set by
  `Draw` to `DateTime.UtcNow + IdocSettings.ClaimDays`, so a late claim gets
  only the time that is left.
- An unclaimed plot goes through `Release` as well: 24 hours of no placement,
  then the plot is open.
- A house placed by the winner ends the raffle without a claim: `Tick` sees it
  with `HasHouse` and calls `Release`, which deletes the ledger and, because
  `BaseHouse.FindHouseAt` finds the house, skips the cooldown.
- `Release` checks `BaseHouse.FindHouseAt` first: if a house already stands on
  the plot the region is not created.

The Trade Minister's context menu adds one entry above the trade ones, and it
opens `CondemnedHousingGump`. There is no raffle entry: tickets are bought at
the ledger on the plot itself.

## The claim lock

`IdocPlotLock` holds a claimed plot after the ledger is gone. It is an item so
the world save keeps the claim, but it is invisible (`Visible = false`), not
movable, and named `IDOC plot claim`: nothing a player can see or take. `Create`
stores the plot box, the map, the plot number, the winning account and `Until`,
sits on `Map.Internal` like `IdocHold` so it cannot stand in the way of the
winner's house, and registers an `IdocPlotRegion` that names that account, so
only the winner's account may place.

`Claim` and the one-minute `Tick` both reach `HandOver`, which creates the lock
and deletes the ledger. `IdocPlotLedger.OnAfterDelete` unregisters the ledger's
own region and leaves the lock's in place, and `IdocPlotLock.Deserialize`
rebuilds the lock and its region, so a restart inside the claim does not open
the plot. A `LockClock` timer checks every lock once a minute:

- A house on the plot ends the claim: the lock deletes itself and leaves no
  cooldown, because the plot is built on.
- At `Until` it calls `IdocPlotRegion.Cooldown` for `Idoc.Raffle.NoEntryHours`,
  deletes itself, and tells the winner's online characters that the claim time
  ended and the plot opens after that block. This is the `Release` path the
  ledger used before, moved to the item that still exists.

A claimed plot leaves the ledger path, so the Trade Minister list and
`[IdocDraw` do not see it: both walk `IdocPlotLedger.All`.

## The Condemned Housing list

`CondemnedHousingGump` is the window from the shard's OSI picture: the title
`Condemned Housing Ledger`, the red warning line, one row per house whose
`DecayLevel` is `IDOC`, a rule above and below the rows, and `<` `>` arrows with
the page number between them. The title and the warning are plain strings, not
clilocs.

A context menu entry can carry a cliloc number, never a string, so the entry
label must be a line the client already has. The installed `Cliloc.enu` was
decompressed and read on 2026-12-12: the Publish 122 strings sit at 1165131 to
1165144, not at 1155xxx, and 1165138 is `Condemned Housing`. The entry uses it.

A row reads `<town> near <coords>, <facet>`, for example
`Luna near 95° 22'N, 18° 0'W, Malas`:

- the town is the `TownRegion` whose ground is nearest to the house, measured
  to the closest `Region.Area` rectangle; when the facet has no town the facet
  name stands in for it;
- the coordinates come from `Sextant.GetCoords(Point3D, Map)`, the text a
  sextant prints;
- the facet is `Map.Name`.

A collapsed plot stays on the list while its raffle still sells tickets: every
`IdocPlotLedger` whose `SignupsOpen` is true adds its plot centre as one more
row, so a player can still walk to the plot and buy a ticket. The row goes when
`SignupCloses` passes, not when the house falls.

The rows are sorted by facet, then Y, then X, so the order holds while a page
is open. Twelve rows fill a page, and the arrows reopen the window on the next
or previous page. With no condemned house the window says so instead of
showing a row.

## The ledger window

`PlotBrokerGump` copies the window on the shard's page picture by picture:
the title, an `Information` button, `Status` (from `StatusText`: `ACTIVE`,
`SIGN-UPS CLOSED`, `CLOSED`, `CLAIM PENDING`, `CLAIMED`), `This Plot` as
`Plot #<Number>`, `Size`, `Time Remaining` as `Lifespan: ...` before the draw
and `Claim: ...` after it, then the two
sections `-- Your Account --` (`Total Gold`, `Total Platinum` from
`IAccount.GetBalance`) and `-- Raffle Statistics --` (`Your Tickets`,
`Total Tickets Sold`, `Total Participants`, `Plot Ticket Spend`). The third
section, `-- Purchase Tickets --`, shows `Current` and `Last` price, a
`Quantity` text field, `Total`, `Balance after`, and a `Buy` button. `Buy` opens
`PlotBrokerConfirmGump` ("Purchase N ticket(s) for: X gold?"), and Yes calls
`IdocPlotLedger.Buy` with that count and reopens the ledger. `Information`
opens `PlotBrokerInfoGump` with the page's three rules.

## Config

`Config/Idoc.cfg` holds every key. Dots in a key name are part of the entry
name, so `Idoc.Delete.AccountBound` is one exact key in the `Idoc` scope.

| Key | Default | Effect |
| --- | --- | --- |
| `Idoc.Enabled` | `True` | `False` restores the old delete-and-grubber path |
| `Idoc.Delete.*` | `True` | one switch per kind in the wiki delete list |
| `Idoc.HeavyItemStones` | `255` | weight that counts as heavy |
| `Idoc.BarrelHits` | `300` | hits to break a barrel or a fence barrel |
| `Idoc.BarrelDamagePerHit` | `10` | fixed damage per punch |
| `Idoc.FenceHours` | `1` | life of the barrel fence |
| `Idoc.FenceArmMinutes` | `1` | wait before a fence barrel can be broken |
| `Idoc.Raffle.MinHours` | `24` | shortest raffle |
| `Idoc.Raffle.MaxHours` | `48` | longest raffle |
| `Idoc.Raffle.CloseMinutes` | `30` | sign-ups close before the draw |
| `Idoc.Raffle.ClaimDays` | `3` | claim window |
| `Idoc.Raffle.NoEntryHours` | `24` | blocked plot after a raffle releases it |
| `Idoc.Raffle.StartingTicketPrice` | `5000` | first ticket |
| `Idoc.Raffle.TicketPriceMultiplier` | `1.15` | growth per ticket already bought |

## Decisions

- **The ledger is an item, not a service.** A service would need its own save
  file, a load hook and a clock that starts after world load. An item is saved,
  restored and deleted by the world save. The cost is that the raffle state is
  reachable only through the item, which is also where a GM wants it.
- **The claim is an item of its own, not a claimed ledger.** A claim could hide
  the ledger or blank it, but the ledger must remove itself when the plot is
  claimed, and the plot still needs a saved lock with a deadline.
  `IdocPlotLock` carries only the three values the claim needs - account, plot
  box and end - and deletes itself, so the ticket entries, prices and window
  state do not outlive the raffle. A static timer with a region was rejected:
  it lives in memory only, and a restart inside the claim days would open the
  plot. The later cooldown window follows the same rule: `IdocPlotCooldown` is
  an item on `Map.Internal`.
- **Keep the ItemDamaging path.** `IdocBarrel` implements `IDamageableItem`
  instead of a context-menu "Break" button, so the fight is the real one: war
  mode, unarmed, the client's own target cursor, and the standard hit handling
  in `AOS.Damage`.
- **Copy the effect methods.** `Item` does not implement the `IDamageable`
  sound and particle members, so the two barrels forward them to
  `IdocBarrelEffect`, one copy of the block `DamageableItem` has. Inheritance
  was rejected because `Barrel` is a container and `DamageableItem` is not, and
  the contents must live in a real container to be saved.
- **A solid fence, one barrel per tile.** The first version stepped two tiles
  and left a gap a player could walk through. One barrel per tile closes the
  line without a region or an invisible blocker, because `0x0E77` is already
  impassable. The flag was measured in the client's `tiledata.mul`, not
  assumed; corners are added once by a `HashSet<Point2D>`.
- **The fence arms after a minute.** A player standing on the edge could break
  a hole before the wall was up. `Arm` clears `Breakable` and a timer sets it
  again; the delay is `Idoc.FenceArmMinutes` rather than a constant so a test
  can shorten it.
- **The ledger stands on the plot centre, the loot barrels around it.** It was
  tried one tile outside the south edge so the raffle could be used without
  breaking in, and that is not what the live window shows: the ledger stands in
  the plot and the players break a fence barrel to reach it. `Center` is the
  same point the `Release` house check and the map pin use.
- **Random barrel tiles, not a grid.** A grid made the barrels predictable and
  left them all in the same corner of every plot. Random tiles inside the fence
  with a `HashSet<Point2D>` look right and still cannot stack two barrels on one
  tile.
- **Overflow is held in an item, not a service.** The crate is a normal
  container on `Map.Internal`, so the world save keeps it and its items; a
  service would need its own file, a load hook and a clock. The crate is keyed
  by serial and resolved with `World.FindMobile`, so load order cannot lose the
  link; a `Mobile` field could read `null` and strand the items.
- **Old fence barrels still load.** `IdocFenceBarrel` went from serialization
  version 0 (no fields) to version 1 (`hits`, `Breakable`) and version 2 adds
  `m_DeleteAt` and `m_ArmAt`. Each older version is read with its own fields and
  gets a fresh life, so a world saved by a previous build keeps its fence.
  Giving the class a new base would have changed the base chain and made the old
  bytes unreadable.
- **The fence clock is a saved date, not item decay.** `Decays` is false on a
  fence barrel because the item is not movable, and a decaying item is only
  removed when the world next saves. A saved `m_DeleteAt` and `m_ArmAt` with a
  `Timer.DelayCall` for the time that is left give the one-hour life and the
  arm minute across a restart without a new service or a clock of its own.
- **Price per account, summed over open ledgers.** Storing a lifetime count per
  account would need a new place to persist account data, and `accounts.xml` is
  read-only for us. The sum over open ledgers gives the "across all raffles"
  growth while a raffle is running, and starts over when a raffle closes.
- **Fixed punch damage.** A real weapon calculation would let a grandmaster
  wrestler break a barrel in two hits. The wiki says the damage is standard, so
  the barrel ignores `amount`.
- **The structure goes with the house.** `BaseHouse.Delete` removes addons and
  doors. `HouseOnly` therefore controls the items that survive the house, not
  the house itself.
- **House copy on collapse, not on a timer.** The packing runs in
  `Decay_Sandbox` before `Delete`, so no item is deleted by the house first.

- **One map per account, not per ticket.** The page says a ticket gives a map;
  the ledger gave one for every purchase, so five tickets filled five backpack
  slots with the same pin. The flag lives on the entry, so it survives a
  restart, and the cliloc follows it.
- **The window is rebuilt from the wiki images.** The old window was a short
  form of five lines with two buy buttons. The replacement keeps the same
  fields in the pictures' order, because a player who has seen the live window
  should not have to read it twice.
- **Plot number and spend are saved, not derived.** `Number` and `TotalSpend`
  are new ledger fields (serialization version 1). A price table could not
  rebuild what was already paid once prices had risen, and a number derived
  from the serial would look random.
- **The confirmation is a second window.** The page's flow is Buy, then
  "Confirm Purchase"; it also gives the player the exact gold amount before any
  gold leaves the bank.
- **A command for the draw, not a config key.** `Idoc.Raffle.MinHours` is read at
  boot and its longest allowed setting is still one hour, so every draw test
  would need a restart and a fresh collapse, and the ticket would have to be
  bought inside that hour. The command ends the raffle that is already sold.
  The rejected alternative was a per-ledger length read from the config when the
  ledger is created: it does nothing for a raffle that is already running.

## Verification status

- **Built, 2026-12-12.** `dotnet build NexusUO.sln --no-incremental` finished
  with no errors and no warnings after the `BaseRegion` namespace and the
  `IAccount` type were corrected.
- **The ticket price rule is tested.** `Server.Tests/IdocTicketPriceTests.cs`
  holds four facts: first ticket equals the starting price, twenty tickets rise
  every time, a multiplier of 1 keeps the price flat, and a multiplier below 1
  or a huge ticket count still costs at least 1 gold. `IdocSettings` takes the
  two values as parameters, so the test never reads `Config/Idoc.cfg` and never
  starts a timer.
- **The whole `Server.Tests` suite passed, 75 tests, 2026-12-12.** The four
  new ticket facts are in that count and the 71 earlier tests still pass.
- **The config keys resolve at boot, 2026-12-12.** The first boot printed
  `Idoc.Idoc.Enabled=True` in the config dump: the file name already supplies
  the `Idoc.` scope, so a key written as `Idoc.Enabled` inside `Idoc.cfg` is
  stored as `Idoc.Idoc.Enabled` and `Config.Get("Idoc.Enabled")` never finds
  it. That first build ran on the code defaults without a warning, because a
  key is only warned about when it is read and nothing read it yet. The keys
  were renamed to `Enabled`, `Delete.*`, `Raffle.*` and the second boot printed
  `Idoc.Enabled=True`, `Idoc.Delete.AccountBound=True` and
  `Idoc.Raffle.StartingTicketPrice=5000` in the dump. **Not seen:** a
  `Config: Warning` for any `Idoc` key, because no collapse has read them yet.
- **Built and booted, 2026-12-12, the solid fence and the overflow hold.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors after a `shutdown.request` stop. The shard restarted on that build
  and reached `KestrelHost: Listening on https://0.0.0.0:5001` with no exception
  in the log; the config dump printed `Idoc.FenceArmMinutes=1`. The fence
  barrels in the save were read through the version-0 branch without an error.
- **Not run in game, 2026-12-12.** No client was connected, so nobody has hit a
  fence barrel, waited out the minute, or filled a pack and a bank to watch the
  crate. The fence is solid because of the measured `0x40` flag, not because
  someone tried to walk through it.
- **Built and booted, 2026-12-12, the new ledger window and the one map.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors, and the shard restarted on that build with no exception in the log.
  A ledger saved by the previous build reads through the version-0 branch and
  gets a plot number on load.
- **Built and booted, 2026-12-12, the centred ledger and the random barrels.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors, and the shard restarted on that build with no exception in the log.
  No collapse was run, so the spread of tiles and the barrel count per 125 places
  have not been watched in game; the ledger's return to `Center` was not seen
  either.
- **Built and booted, 2026-12-12, the barrel limits and the no-housing window.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors, and the shard restarted on that build with no exception in the log.
  The `BarrelHits` default is now 300 and the file says so. **Not seen:** a
  barrel with more than 125 places, a barrel with no tooltip, a split between two
  attackers, a fence barrel turning hue 0, or a plot that stays blocked through
  a restart.
- **Built and booted, 2026-12-13, the fence follows the house shape.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors, and the shard restarted on that build with no exception in the log.
  The old build drew the fence from `recs[0]` alone, the first area rectangle,
  so the rest of an irregular house stood outside the fence; that is what the
  tester saw. **Not seen:** an L-shaped house fenced along its own outline, or
  the ledger moved into a wing.
- **Built and booted, 2026-12-13, the sign countdown, `[IdocStage` and the
  one-second push.** `dotnet build NexusUO.sln --no-incremental -v q` finished
  with 0 warnings and 0 errors, and the shard restarted on that build with no
  exception in the log. **Not seen:** the countdown on a sign, the number
  changing while the mouse stays on it, or a stage stepped by the command.
- **Built and booted, 2026-12-12, the follower block and the barrel drop fix.**
  `dotnet build NexusUO.sln --no-incremental -v q` finished with 0 warnings and
  0 errors, and the shard restarted on that build with no exception in the log.
  **Not seen:** a pet stopped at a broken barrel, a rider dismounted, or a
  barrel emptied into a pack after a restart. The drop fix is the
  `m_LastAttacker` fallback; the old build broke the barrel from `BarrelHits`
  with a null attacker, and a barrel whose damage table was empty after a
  restart sent every item to the ground.
- **Not seen: the ledger window on a client.** No client was connected, so the
  layout, the colours, the quantity field, the Information window and the
  Confirm window were not looked at. They match the wiki images in order and
  wording, not in pixel positions.
- **Watched in game, 2026-12-13, one collapse.** An administrator ran
  `[IdocStage 30s` on the sign of the house "Green Acres" while the headless
  client stood on it as a `Seer`. The client read the sign's pushed tooltips
  (`0xD6`) once a second: `Collapse in: 30 second(s)`, then 28, 27 ... 1, and
  after the last second the line was gone. The sign's serial `0x4000AAAE`
  disappeared from the world view and 26 items stood in its place: fence barrels
  of graphic `0x0E77` with hue 946, one backpack of graphic `0x0E75` (a
  `Backpack` is `0x0E75`; an `IdocBarrel` is `0x0E77`), and the ledger
  `0x4000C242` of graphic `0x33FD` with hue 262, sign-ups open. The
  ledger's tooltip was the plain name `Plot Broker's Ledger`; a fence barrel
  answered no tooltip at all, which is the intended gamble. Using the ledger
  opened `PlotBrokerGump`: `Status: ACTIVE`, `Plot #1`, `Size: 7 x 7`,
  `Lifespan: 1 day(s) 1 hour(s)`, `Current: 5,000 gold / ticket`,
  `Total: 5,000 gold`, `Balance after: -5,000 gold, 0 plat`, and the two buttons
  Information and Buy. **Not seen:** a barrel broken by hand, the loot split,
  the fence arming from grey to hue 0, a ticket bought, the draw, the claim, or
  the countdown on a real client's screen. The tooltips were read as packet
  text, not looked at.
- **Watched in game, 2026-12-13, two barrels punched open.** The same headless
  client put its character in war mode, used a barrel, and the shard ran the
  fight: 33 swing animations (`0xE2`) and 33 impact sounds (`0x54`) in 45
  seconds. The item that left the world view (`0x4000C0F9`) was graphic `0x0E75`,
  a backpack rather than an `IdocBarrel`, and the shard sent an open-container
  and content pair (`0x24`, `0x3C`) at that moment. The client of that build
  read both with the wrong offsets, so it showed no contents at all (fixed the
  same day, see headless-client.md). A fence barrel (`0x4000C16B`,
  graphic `0x0E77`) took 30 fight packets (`0x2F`) and 31 sounds, then was gone
  from the next login's item list and could not be found to hit again. Thirty
  hits is the fixed `Idoc.BarrelDamagePerHit` of 10 against 300 hits, so the last
  hit broke it. The fence barrels read hue 946, grey, straight after the
  collapse, and hue 0 on the later visits, which is the arm date passing.
  **Not seen:** a break message in the journal (there is none when the loot fits
  in the pack), the items a broken barrel yielded, and a fence barrel carrying
  anything. The house held no items, so there was nothing to pack, and the
  client of that build could not read a container in any case: this run says
  nothing about loot either way.
- **An empty house packs nothing.** `PlaceBarrels` returns before it places
  anything when the list of packed items is empty (`IdocCollapse.cs`), so a
  collapse of a house with no contents makes no loot barrel: the plot gets the
  fence, the ledger and nothing else. That is what the 2026-12-13 collapse looked
  like: 24 fence tiles for the 7 x 7 plot, the ledger, and one backpack. Nothing
  in the world view had the barrel graphic `0x0E77` with hue 0.
- **Where the backpack came from, and why it may be a miss.** `KillVendors` runs
  before the packing, and `PlayerVendor.Destroy(true)` on a vendor with goods
  makes a new `Backpack` and moves it to the vendor's spot
  (`PlayerVendor.cs:537`), so that backpack stood on the floor of the house when
  `CollectItems` ran. The packing code should have put it in a barrel; no barrel
  appeared, so either the item arrived after the sweep or the sweep missed it.
  **Not seen:** a second collapse of a house with a vendor and loose items, which
  would tell the two apart.
- **Not seen: a loot barrel with contents.** No collapse has been watched on a
  house that held items, so the packing rule, the 125 places per barrel, the
  spill between barrels and the pack-then-bank-then-hold delivery are all
  unproven in game. The recipe is in headless-client.md: put items on the floor,
  run `[Condemn` on the sign while `stand` watches, then break a barrel with
  `probe --war --use <barrel>` and read the pack with `probe --pack`.
- **Crash fixed, 2026-12-13: a player's punch on a loot barrel.** Two crash logs
  (`Crash 13-12-2026-9-14-46.log` and `Crash 13-12-2026-9-18-2.log`) carry the
  same `NullReferenceException` from `IdocBarrelRules.HasLootRoom`, which called
  `m.Backpack.CheckHold(m, null, false, true, LootItems, LootStones)`.
  `Container.CheckHold` adds the item's own count and weight
  (`item.TotalItems`, `Server/Items/Container.cs:251`), so a null item threw. That
  block runs only below `Counselor` (`if (!m.IsStaff())`), so the `Seer` test
  account never reached it and the first real player's punch stopped the shard.
  `HasLootRoom` now compares `MaxItems` and `MaxWeight` with `TotalItems` and
  `TotalWeight` for the 50 items and 100 stones, and keeps the staff exemption.
  Rejected: a null guard inside `Container.CheckHold`, which would make every
  caller's null valid, and passing the barrel as the item, which would charge the
  barrel's own contents against the room the loot needs. **Seen:** the same stack
  twice and the shard starting itself again on the last save, and then the
  rebuilt shard taking a `Player`'s punch on a loot barrel and keeping on
  serving (the `StaffOrb` entry below).
- **Watched in game, 2026-12-13, the fence and one barrel with loot.** A second
  collapse left the client at 5423,1156 outside the fence: the barrels of graphic
  `0x0E77` read hue 946 straight after the collapse and hue 0 at the next login,
  the arm minute passing. A step into the fence row was refused (`0x21`), the
  first proof that the line blocks a player. The fence barrel `0x400343D9` took 30
  fight packets (`0x2F`) with its swings and sounds (`0xE2`, `0x54`), then left the
  world view, and the pack did not change: a fence barrel carries nothing.
  Through that gap the client walked 5423,1156 to 5423,1154, inside the plot. A
  loot barrel (`0x40034372` at 5422,1153) was then punched, and a container-item
  update (`0x25`) added one item of graphic `0x0E2F` to the pack, which the
  shard's contents packet (`0x3C`, 14 entries) listed. That item was not loot:
  `StaffOrb` is graphic `0x0E2F` (`Scripts/Items/Tools/StaffOrb.cs`), and an
  administrator had dropped one in the pack, so this run says nothing about what
  a barrel yields. Two crash restarts inside the run reloaded the world from the
  save as well, so one run showed pack items that the next login did not. **Not
  seen at that point:** what a broken loot barrel yields, the bank-box step, the
  hold crate, a barrel holding more than one item, or a split between two
  attackers; the next entry covers a break at a player's access level.
- **Watched in game, 2026-12-13, a loot barrel broken by a player.** The `Seer`
  test account used a `StaffOrb` (`0x40004537`, graphic `0x0E2F`) to drop to
  `Player`, and the journal said `Your access level has been changed. You are now
  Player.`, which is the level that reached the crash above. From 5423,1154
  inside the plot the client double-clicked the inner barrel `0x40034372` at
  5422,1153 in war mode: 33 impacts (`0x54`) and 33 swing animations (`0xE2`)
  arrived, the barrel left the world view, and the shard sent `Your backpack was
  full. The rest went to your bank box.` The pack still held its 14 items
  afterwards, so the pack step refused the loot and the bank step took it, and
  the shard kept serving. A third use of the orb returned the account to `Seer`.
  **Not seen:** the bank box itself, which the client cannot open, the hold crate,
  or a barrel whose loot fits in the pack.
- **Watched in game, 2026-12-13, all three loot steps, by the operator.** The
  operator broke a loot barrel on a collapsed plot as a `Player`, at the
  keyboard of a normal client, and saw each step in turn: the contents went into
  the backpack, what the backpack refused went into the bank box, and what both
  refused was held and came back once room was made. So the pack, bank, hold
  order in `IdocBarrel.Break` and the `IdocHold.Deliver` handover work in game,
  and the shard stayed up through the whole break. The held items arrived
  without a relog, which is the `Flush` timer retrying every `RetrySeconds` (30
  seconds, `IdocHold.cs`); `PlayerMobile.OnLogin` was not needed for it. This
  entry rests on the operator's account, not on the packet stream: the headless
  client opens neither the bank box nor the crate. **Not seen:** a barrel split
  between two attackers, or the refusal `CheckHit` gives a player whose backpack
  cannot take 50 items and 100 stones in the first place.
- **Watched in game, 2026-12-13, the raffle run, by the operator.** The
  operator bought one ticket at the Plot Broker's Ledger, ran `[IdocDraw` on it,
  read the winner message at the next clock tick, and claimed the plot by using
  the ledger again. Every step worked as built: the purchase, the confirmation
  and the claim. No packet log or picture was kept for this run, so the exact
  window text, the prices and the cliloc lines are not recorded here.
- **Built and booted, 2026-12-13, the claim lock.** `dotnet build NexusUO.sln
  --no-incremental -v q` finished with 0 warnings and 0 errors after a
  `shutdown.request` stop, and the shard started on that build with
  `Listening: 127.0.0.1:2593` and no exception in the log. **Not seen:** the
  claim lock in game - that the ledger leaves the world on a claim, that only
  the winner's account still places, that the claim message carries the time
  left, and that the plot opens after `NoEntryHours`.
- **Built, booted and watched, 2026-12-13, the saved fence dates.**
  `IdocFenceBarrel` now writes serialization version 2 with `m_DeleteAt` and
  `m_ArmAt`; the build finished with 0 warnings and 0 errors and the shard
  started on it. The operator then watched a collapsed plot with
  `Idoc.FenceHours=1`: the fence barrels removed themselves about an hour after
  the collapse, which is the life the config asks for. That run went through
  `StartLife`, the fresh path, so it shows the hour is a clock of its own and
  not item decay. **Not seen:** a restart inside the fence hour with the fence
  still standing, which is the run that would prove the saved `m_DeleteAt` and
  `m_ArmAt` carry the time that is left across a load.
- **Not seen: the Condemned Housing window.** No client was connected, so its
  rows, rules and page arrows were not looked at. The background is the shard's
  `0x13BE` window, not the OSI parchment scroll.
- **The entry label needs a Publish 122 client.** A context entry sends a
  cliloc number and the client owns the text, so the shard cannot pass a
  string; 1165138 is the client's `Condemned Housing` line. A client whose
  `Cliloc.enu` stops before 1165138 shows the number instead of the words.
- **The client text uses the Publish 122 clilocs.** The purchase message, the
  winner message and the claim message call the client strings listed below.
  The shard sends the numbers; it does not check that the client has them. The
  read of `Cliloc.enu` above fixed the block: the messages use 1165xxx, and the
  1155xxx numbers that were here before belong to unrelated custom strings.
- **Saved state changes, 2026-12-19 (not yet built or tested).** `IdocBarrel`
  now writes serialization version 1 with `m_LastAttacker` and the mobile/damage
  pairs; older version 0 barrels load with an empty damage table as before.
  `IdocPlotCooldown` (`IdocPlotCooldown.cs`) replaces the in-memory timer that
  `IdocPlotRegion.Cooldown` used. Not yet seen on a running shard.
- **Open orphan crates, 2026-12-19 (not yet built or tested):** `[IdocHolds`
  lists crates whose character is gone and gives one crate's items to a living
  character. The command was added without a build or run; its list numbering
  and handover are unverified.
- **Not seen: a client with those clilocs.** No client was run against this
  build, so the strings below were not read on screen.

## Client text

| Number | Text | Where |
| --- | --- | --- |
| 1165131 | The house plot map has been placed in your backpack. | after a ticket purchase |
| 1165135 | Map to House ~1_NAME~ | name of the map a buyer receives |
| 1165138 | Condemned Housing | the Trade Minister context entry |
| 1165139 | Condemned Housing Ledger | the window title, sent as a plain string |
| 1165140 | Warning! Structures near the following locations are in danger of collapsing! | the red line, sent as a plain string |
| 1165141 | You have won the right to place a house at housing ~1_NAME~ ... | winner message |
| 1165144 | You have claimed this housing plot! | claim |

The map a buyer receives is named `Map to House - <x>, <y>`, which is the
1165135 text with the plot in place of ~1_NAME~.

## Known gaps and next step

- No packing delay and no entry block while items are packed: packing is
  synchronous, so there is nothing to block. The wiki has players kept out of
  the fenced area during packing; here the fence is cosmetic.
- Rental vendors are not moved to an "OSI owned" second cycle. `KillVendors`
  destroys them as before.
- A fence barrel saved by a build before serialization version 2 starts a fresh
  `Idoc.FenceHours` and `Idoc.FenceArmMinutes` on load, because those barrels
  carry no date. Barrels placed by this build keep the time that is left.
- The console prints `DefaultDecaySetting: True` and `Decays: False` on a fence
  barrel. That pair is correct: the barrel is immovable, and its life comes from
  `m_DeleteAt`.
- The fence does not keep players off the plot at the moment of the collapse;
  the barrels appear under them, and the region blocks placement, not movement.
- A crate whose character was deleted keeps its items on `Map.Internal`;
  `[IdocHolds` lists it and gives its items to a named character. Without that
  command the crate is still only reachable by a GM.
- `Break` on a loot barrel runs with the hit, so a full backpack and a full bank
  box leave the items in the crate until the 30-second check or the next login.
- The `Total` and `Balance after` rows show the price of one ticket until the
  window is reopened; the quantity field is read only when `Buy` is pressed.
  The confirmation window quotes the price of the whole purchase.
- `Total Participants` shows the real count of entries. The wiki picture shows
  `???` in that row, which may be a hidden value on live or a redaction.
- The cooldown after `Release` or after a claim window ends is carried by
  `IdocPlotCooldown`, an invisible item on `Map.Internal`: it rebuilds the plot
  region on load and deletes itself when `Until` passes, so a restart inside
  `NoEntryHours` keeps the plot closed for the time that is left. The raffle,
  winner and claim regions are still rebuilt from the ledger or the
  `IdocPlotLock` on load.
- `IdocBarrel` serialization version 1 saves the last attacker and the damage
  shares, so a barrel hit before a restart still splits its contents by the
  damage each player did.
- The plot region and the plot map still use the box around the house, so an
  irregular plot blocks placement in the notch the fence leaves outside. Only
  the fence and the floor tiles follow the house shape.
- Next step: the fence, the three loot steps, the raffle run and the claim
  ran (see Verification). Still unrecorded: that the ledger leaves the world
  after a claim, that another account is refused placement, that the claim
  message shows the time left, and that the plot opens after `NoEntryHours`.
  Also watch one barrel broken by two attackers, so the damage-weighted split
  is seen. Then restart the shard inside the fence hour with the fence still
  standing, and check that the barrels go at the original hour and not at a
  fresh one.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
