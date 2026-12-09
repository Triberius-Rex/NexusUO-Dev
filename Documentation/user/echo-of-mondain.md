# Echo of Mondain

**Who this is for:** players who want to fight the encounter, and staff who place and run it.

## What it is

The Echo of Mondain is the Shardfall boss encounter: a bound likeness of Mondain, fought
alone in an instanced arena, with moving walls of fire, telegraphed energy bombs and a
gem you have to break before he can be killed. The mages of the Lycaeum are the reason
the likeness exists in Sosaria at all; the reason it fights you is the usual one.

This build is the **Normal-mode first pass**. It has the statue, the staging area, the
horn, a ten-second countdown, two phases, the fire, the bombs and the cache. It does not
yet have Avatar mode, a party, a queue, the ice hazard, event points or a leaderboard.

## Before you go in

- **Solo.** One encounter runs on the shard at a time. If someone else is inside, the
  statue refuses you until they finish.
- **Thirty minutes.** The fight ends on its own if it runs longer ("The echo loses
  interest and fades").
- **No recall, gate or mark** while you are in the arena region. Sacred Journey is
  blocked too.
- **Pets come with you** and can fight. The hazards only ever test the challenger, so
  your pet will not be burned or bombed.
- **Dying or leaving ends the run.** There is no re-entry, no grace period and no
  second attempt in the same encounter.

## Getting in

1. Staff place the entrance statue by targeting a spot with `[EchoOfMondain arena`. It
   appears as **a likeness of Mondain**.
2. Double-click the statue. A panel titled **The Echo of Mondain** asks: *"The mages of
   the Lycaeum have bound the likeness of Mondain. Will you step into the echo?"* -
   choose **Enter** or **Not yet**.
3. You arrive in a staging corridor. **Horn Of The Champion** lies four tiles to your
   east, on the right-hand side of the floor. The shard tells you: *"The likeness of
   Mondain stirs. Double-click the horn when you are ready."*
4. Double-click the horn. *"The echo gathers itself. 10 seconds to make ready..."* -
   with *"Five seconds."* at the halfway point - and then you are dropped into the
   arena proper and Mondain appears, announcing that the Lycaeum has sent another
   insect to be singed.

Stepping out of the corridor before or during the countdown ends the run with *"You
stepped out of the arena."*; dying during the countdown ends it with *"You left
before the echo was ready."*

## The fight

The Gem of Immortality stands on a platform at the west edge of the arena, ringed by
fire. He cannot be killed while it endures, and the fire that guards it kills instantly.

| What you face | What it does |
| --- | --- |
| Mondain | 8,000 hit points, physical/fire/energy damage, heavy fire resistance, legendary Magery and Evaluate Intelligence. Melee and spells. |
| Fire walls | A wall spans the whole arena with a three-tile gap and sweeps across in roughly nine seconds. Standing in a tile burns for 30-42 fire damage, at most once a second. |
| Energy bombs | Telegraphed at your feet, then burst after 1.5 seconds for 34-46 energy damage to everything within two tiles. |
| The fire ring | One tile deep around the gem platform. Stepping in it kills you while the gem is still guarded. |

Fire walls start seventeen seconds into the fight and arrive every eighteen seconds in
the first phase, always sweeping from north to south. The last phase adds a second
wall running west to east at the same time. The gap is in a different place each wave,
so watch the wall as it forms rather than trusting the last one.

## Winning

Two steps: wait for his last phase, break the gem, then kill him.

- When the fire parts, the shard says *"The fire parts. The Gem of Immortality can be
  destroyed."* The gem is a damageable object - hit it with an ordinary weapon until it
  shatters. *"The orb shatters. Mondain can be slain."*
- Kill him. *"The echo collapses. A champion's cache remains."*

A champion's cache appears where he fell, and two to four Singed Scrolls go straight
into your pack. **Encounter Results** opens: damage dealt, damage taken, time in the
arena and the percentage of his health left. Damage healed is not recorded; both
figures are sampled once a second, so they are close rather than exact.

Open the cache within **five minutes** or the arena falls quiet and the cache is
deleted. Opening it ends the encounter, and gold and loot go into your pack.

## Losing

| How it ends | Message |
| --- | --- |
| You die | *"The echo has bested you."* |
| You leave the arena | *"You left the arena."* if you walk out, *"You fled the arena."* if the fight's next check finds you gone |
| You step out of the corridor before or during the countdown | *"You stepped out of the arena."* |
| You die during the countdown | *"You left before the echo was ready."* |
| Thirty minutes pass | *"The echo loses interest and fades."* |
| Staff dismiss it | *"The encounter was dismissed."* |

Nothing is refunded and nothing is awarded; the only loot in the encounter is the cache,
the scrolls in your pack and whatever the body carries.

## Rewards

| Where it comes from | What you get |
| --- | --- |
| A champion's cache | 750-1,500 gold, one gem (ruby, sapphire, emerald or diamond) and a 15% chance of a **Black Compendium**, the full spellbook |
| Your pack on victory | 2-4 Singed Scrolls |
| Mondain's corpse | 400-800 gold, and a one-in-four chance of one or two Singed Scrolls |

The Staff of Mondain exists on the shard but is an Avatar-mode drop in the real event, so
it is not handed out here. There are no Shardfall points, no trader and no satchel yet.

## Repeatable?

Yes, as often as you like. There is no cooldown and no entry item; the only limits are one
encounter at a time on the shard and the thirty-minute fight clock. Progress is not
saved anywhere - an encounter lives only in memory, so a shard restart mid-fight simply
ends it.

## Spoilers

- **Phase change at 60% health.** The fire ring around the gem drops, walls start
  arriving from two directions at once, and the gem becomes breakable.
- **Enrage at 10%.** His damage rises and both hazards come faster.
- **Final stand at 4%**, once: two bombs and a wall at the same moment.
- The gem is damageable only in that last phase; before it, damage is refused regardless
  of how you reach it.
- Fire walls move one tile every 300 milliseconds, so a crossing takes about nine
  seconds; the safe lane is three tiles wide and moves each wave.
- Bombs land where you were standing when they were telegraphed, not where you are when
  they burst.
- The hazards ignore pets entirely, so a pet can hold him while you work the gem.

## If it will not start

| Symptom | Cause | What to do |
| --- | --- | --- |
| The statue says *"The dead have no business with the echo."* | You are a ghost | Resurrect first |
| **Enter** refuses with *"Another echo is already being fought."* | Another encounter is still running | Ask staff for `[EchoOfMondain status` |
| You cannot find the entrance | No statue has been placed | Staff: `[EchoOfMondain arena`, then target the ground |
| You are in the corridor and nothing happens | The horn has not been double-clicked | Double-click Horn Of The Champion |
| The run ends seconds after it starts | You left the staging corridor or died | Stay in the corridor until the countdown ends |
| The cache vanished | Five minutes passed in the loot phase | Open it promptly next time |

## Staff controls

| Command | Access | Effect |
| --- | --- | --- |
| `[EchoOfMondain arena` | GameMaster | Target a spot and place the entrance statue there |
| `[EchoOfMondain start` | GameMaster | Begin an encounter with no statue; it puts you in the staging corridor |
| `[EchoOfMondain stop` | GameMaster | Dismiss the running encounter |
| `[EchoOfMondain status` | GameMaster | Report the state and Mondain's health percentage; this is also the default with no argument |

These are the only four. The statue, the cache, the scrolls and the staff are ordinary
items and survive a save; the encounter itself, the boss, the horn and the fire do not.

## Need the internals?

Behaviour, phase thresholds, hazard numbers, file map and the list of what is not built
yet: `../Engineering/echo-of-mondain.md`.
