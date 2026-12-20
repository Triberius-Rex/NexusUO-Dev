# Condemned houses and the plot raffle

When a house stops being refreshed it decays in six stages:

1. Like New
2. Slightly Worn
3. Somewhat Worn
4. Fairly Worn
5. Greatly Worn
6. In Danger of Collapsing (IDOC)

Each stage lasts at least a day, so five days pass from Like New to IDOC. A
condemned house turns private: friends and co-owners lose access. In the last
stage, put the mouse over the house sign to see the time left. Hours show until
the last hour, then minutes, then seconds: **Collapse in: 6 hour(s)**, then
**Collapse in: 42 minute(s)**, then **Collapse in: 15 second(s)**. The time
moves while your mouse stays on the sign. Earlier stages show no time.

## When the house falls

The house drops and its contents are packed into barrels on the plot. Some item
kinds are removed instead of packed: account-bound items, house-only items,
commodity deeds, stackable items, goza mats, bank checks, heavy items (255
stones or more), linked attendants, veteran rewards, and heavy water barrels and
tubs. A solid fence of grey barrels stands around the plot for one hour. The
fence follows the shape of the house, so a house with a wing gets a fence with
a wing. You cannot walk through it, and nobody can break it for the first minute. When the
minute has passed the fence barrels change to a natural wood colour, which shows
they can be broken. Break one to get in. While the fence stands, pets, summons
and familiars cannot come in. If you ride in on a mount, you are taken off it,
the mount is put outside the fence, and you cannot mount again for ten seconds,
the same block a dismounting blow gives.

To open a barrel:

- Stand next to it and be unarmed. Hold nothing in your hands.
- Be on foot. A fence barrel refuses a mounted attacker.
- Your backpack must be able to hold 50 items and 100 stones.
- Turn on war mode and double-click the barrel. Each punch takes a fixed
  amount of the barrel's health.
- When it breaks, the contents go into your backpack. What the backpack refuses
  goes to your bank box. Anything that fits in neither is held for you: it
  arrives in your backpack or bank box as soon as there is room, or at your next
  login.

A barrel of the fence holds nothing. Breaking one only opens a way onto the plot.

A barrel never holds more than 125 things, and everything inside a container
counts as one of them. A chest of 125 items fills a whole barrel on its own,
and one of its items goes into the next barrel with room. A barrel shows no
tooltip: you cannot tell how full it is until it breaks. If several players hit
the same barrel, the contents are split between them by how much damage each
one did. A shard restart between hits keeps the damage each player already did.

If the house held nothing, no barrel of loot appears. The plot then has only the
fence and the ledger.

Magic, weapons and skills do not help or hurt. The barrel ignores them.

## The plot raffle

An empty plot from a collapse does not open for house placement. It goes to a
raffle. **Plot Broker's Ledger** stands in the centre of the plot; double-click it to buy
tickets. The fence is closed, so break a fence barrel to get in. The barrels
with the house contents lie on random tiles inside the plot, one for every 125
places, and what is inside a container counts too.
items. The ledger has one colour while tickets are sold, and changes colour when
sign-ups close.

- A raffle lasts 24 to 48 hours. Sign-ups close 30 minutes before the winner is
  drawn.
- The first ticket costs 5,000 gold. Each ticket you already bought makes the
  next one more expensive. The count includes your tickets on every open
  raffle, and it is per account, so any character on the account adds to it.
- Gold and platinum in your bank pay for tickets. You must be able to place a
  house to take part.
- The gold leaves your bank when you confirm the purchase. The shard keeps it:
  no player is paid, and a raffle that nobody wins keeps its gold too. The bank
  tells you how much it removed.
- The first ticket puts a map with the plot marked in your backpack. Further
  tickets do not add more maps. The more tickets you hold, the better your
  chance.
- The ledger window shows the plot number, its size, the time left, your bank
  balance, your tickets, the tickets sold, what the plot has taken in gold, the
  price of the next ticket and a quantity field. **Buy** asks you to confirm the
  gold before it is taken. **Information** explains the rules.
- While the raffle runs, nobody can place a house on the plot. One winner is
  drawn. The three days start at that moment, not at the claim, and from then
  only the winner's account may place a house there.
- The winner claims the plot by using the ledger again. The claim makes the
  ledger remove itself at once, and the plot stays closed to everyone else for
  the rest of the three days. The message tells the winner how much time is
  left and the moment the claim ends. The ledger window shows the same time in
  its **Time Remaining** row.
- If the winner never claims, or nobody bought a ticket, the plot stays blocked
  for 24 hours and then opens for anyone to place. A claim without a house in
  the three days ends the same way: 24 hours closed, then open. A restart does
  not end the closed window early: it lasts until the same time it would have.

## The Trade Minister

A Trade Minister's context menu has a **Condemned Housing** entry. It opens the
**Condemned Housing Ledger**: one line for every house in danger of collapsing,
and one for every collapsed plot whose raffle still sells tickets. A line gives
the nearest town and the coordinates, for example
`Luna near 95° 22'N, 18° 0'W, Malas`. Use the arrows at the bottom to see the
next page. Tickets are bought at the ledger on the plot, not at the minister.

## For the shard operator

The settings live in `Config/Idoc.cfg`. The file is commented throughout.

- `Idoc.Enabled=False` turns the whole system off and restores the old
  behaviour: the house disappears, its contents stay on the ground, and no
  raffle starts.
- `Idoc.Delete.<kind>=False` keeps that kind of item in the barrels. For
  example, `Idoc.Delete.VetRewards=False` lets players loot veteran rewards.
- `Idoc.Raffle.StartingTicketPrice` sets the first ticket.
  `Idoc.Raffle.TicketPriceMultiplier` sets how much each further ticket costs:
  `1.15` means each ticket costs 15 percent more than the one before.
- `Idoc.Raffle.MinHours` and `MaxHours` set the raffle length.
- `Idoc.FenceHours` sets how long the barrel fence stays. `Idoc.FenceArmMinutes`
  sets how long a fence barrel cannot be broken after the collapse. A restart
  does not start these times again: each barrel keeps the time that is left.
- A changed key takes effect after a restart. The shard prints a
  `Config: Warning, using default value for ...` line for a key it cannot find,
  which tells you the name is wrong.

### Testing a collapse

An Administrator can force the whole thing. Type `[Condemn` and target the sign
of a house you can afford to lose. The house is condemned and collapses at
once: the barrels appear, the fence goes up, and The Plot Brokers Ledger starts
the raffle. The command needs Administrator access or higher, and the house is
deleted, so use a test house.

To see a draw without waiting a day, buy a ticket at the ledger first, then type
`[IdocDraw` and target the ledger. The raffle ends at the next clock tick, at
most a minute later, and the winner is told. With no ticket bought the command
refuses, because a draw with no tickets would release the plot at once. The
command needs Administrator access. The claim deletes the ledger, so testing
again takes a new collapse.

### Finding held items after a character is deleted

A barrel's overflow goes into a held crate for the character. When that
character is deleted, a Game Master or higher can list those crates with
`[IdocHolds`. The list numbers each crate, and shows its serial, the former
owner's serial and the number of items. `[IdocHolds <number> <character>` gives
that crate's items to a living character, into the backpack first and the bank
box after.

### Stepping the decay stages

An Administrator can also walk a house through the stages instead of collapsing
it. Type `[IdocStage` and target the house sign:

- With no time the house moves one stage forward: Like New, Slightly Worn,
  Somewhat Worn, Fairly Worn, Greatly Worn, In Danger of Collapsing. The use
  that leaves the last stage collapses the house, as `[Condemn` does.
- With a time the house jumps to In Danger of Collapsing with that much time
  left: `[IdocStage 2h`, `[IdocStage 45m`, `[IdocStage 30s`. It falls when the
  time runs out, so you can watch hours, then minutes, then seconds on the
  sign.

The command condemns the house (it turns private and loses its friends) and
makes it decay even when your account is active; a normal house only decays
when its owner is gone. Put the mouse over the sign to read the countdown: the
sign window does not show it. After a shard restart the house stops decaying
until you run `[IdocStage` again.

Need the internals? See [../Engineering/idoc.md](../Engineering/idoc.md).
