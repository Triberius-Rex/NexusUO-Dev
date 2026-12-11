# Community collections

Community collections are places where players give goods for points, and spend
the points on titles, clothes and statues. The Moonglow Zoo is one. The Vesper
Museum and the twelve Britain Library sections are the others. They all work the
same way at the keyboard.

## Where they are

There are three kinds of collector.

- **Moonglow Zoo** — the donation box in Moonglow, on both Trammel and Felucca, at
  `4538 1375 31`. Double-click it.
- **Vesper Museum** — the museum donation box.
- **Britain Library** — twelve curators, one per library section: Arabella (Folded
  Steel), Bonnie (Trades), Corey (Light and Might), Enrico (Skeleton Key), Filbert
  (Wizard's Compendium), Joy (Past Treasures), Margo (Understanding Animals),
  Odell (Oil and Oubliette), Sam (Britannia Waters), Talbart (Mace and Blade),
  Xanthe (Songs of Note) and Zorda (Arts Section).

You must be within two tiles of a box or a curator to use it. The library
curators also require you to speak with Librarian Verity first. Until you have,
a curator refuses you with "You must speak with Librarian Verity before you can
donate to this collection."

## Donating goods

1. Double-click the box. The gump title is **Community Collection**.
2. The first page lists what the collection accepts, with a picture, the points
   per item and how many you carry. Press the arrow button beside a row.
3. Type the amount and press Enter. The points are added to the collection and to
   your own reward balance.

What the zoo accepts:

| Item | Points each |
| --- | --- |
| Gold | 1 per 15 coins (the smallest gift that counts is 16) |
| Dire wolf, timber wolf, grey wolf, white wolf | 30 |
| Slime | 45 |
| Polar bear | 45 |
| Kirin, fire steed, swamp dragon | 250 |
| Fire beetle | 300 |
| Drake | 400 |
| Reptalon | 550 |

The gump shows three numbers at the top: **Current Tier**, **Current Points**, and
**Points Until Next Tier**, which is the point total that opens the next tier.

## Donating a pet

The zoo also takes living creatures, and this is the only way to hand over an
animal. Only the zoo takes pets; the museum and the library accept goods.

1. Tame the creature. It must be one of the types in the table above, and it must
   be your pet.
2. Command the pet to transfer: say `transfer` near it, then target the donation
   box.
3. A small gump asks whether you are sure, because the pet cannot be recovered.
   Press **CONTINUE**.

The pet is destroyed and you get the points for its row. Three pairs count as
each other: a dragon counts as a drake, a nightmare or a unicorn counts as a
kirin, and a beetle or rune beetle counts as a fire beetle. Any other creature
gets the message "This Collection is not accepting that type of creature."

You cannot donate a pet while you have a trade open.

## Tiers and decay

The zoo has ten tiers, and each tier adds animals to the cages: a crane first,
then wolves, swamp creatures, polar bears, and up to a reptalon and a silver
steed at the top. The museum has twelve.

The first zoo tier opens at 1,000,000 points, the second at 2,000,000, the third
at 3,500,000, and each later tier costs more than the one before.

Every day the collection loses 100,000 points. If the total drops below the tier
it holds, the tier falls and the animals that tier added leave the cages. A zoo
sitting exactly on tier 1 loses it after ten quiet days.

## Spending points

1. Press **Rewards** on the donation page.
2. The page shows **Your Reward Points** and the rewards you can afford. Press the
   arrow beside one.
3. A coloured reward sends you to a hue page first; pick a hue, then confirm.

Rewards go into your backpack. If there is no room, the reward is not given and
your points are not spent. Titles are added to your character; if you already
have that title you are told so and nothing is charged.

## Limits to know

- Only the listed types are accepted, as goods or as pets.
- A donated pet is gone for good. There is no way to get it back.
- The zoo's own display animals are blessed and cannot be tamed, so they cannot
  be donated back to the zoo.
- Every collector keeps its own points. Points at the zoo do not help the museum
  or a library section, and the twelve library sections are separate from each
  other.
- Staff can read or set a collection's total with `[props` on the box. The fields
  are **Points**, **StartTier**, **NextTier**, **DailyDecay** and **Tier**; **Tier**
  follows **Points** and is not set by hand. There is no command for collections.

## Need the internals?

The donation tables, the tier maths, the save files and how the zoo cages are fed
by spawn nodes are in
[../Engineering/community-collections.md](../Engineering/community-collections.md).
