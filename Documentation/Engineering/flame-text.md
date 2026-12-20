# Flame text (`[FlameText`)

## Purpose and the problem it solves

A party trick for screenshots, event openings and announcements: a command that
sets a word on fire. It is not a system with state — nothing is saved, nothing is
spawned and nothing takes damage — so the whole feature is one file and one run of
location effects.

The command takes the word as its argument, so the font is the whole alphabet
rather than the shard name.

## File map

| File | Owns |
| --- | --- |
| `Scripts/Commands/FlameText.cs` | everything: the command, the dot font, the layout and the timers |

## How it works

`Initialize` registers `FlameText` at `AccessLevel.GameMaster`. The handler takes
`e.ArgString`, trims it, uppercases it and drops repeated and trailing spaces via
`Collapse`. With no argument the word is `DefaultWord`, `NEXUSUO`. Over
`MaxLength` (12) characters the command refuses the word. Then it looks up each
character in `Glyph`, and refuses the whole word with a message if any character
has no pattern.

Layout, from the caster's position:

- A glyph is 5 rows of `0` and `1`, one tile per dot. Most glyphs are 3 wide; `M`,
  `N` and `W` are 4, because 3 columns cannot tell them apart. The space is one
  column wide and empty.
- The width is the sum of the glyph widths plus `LetterGap` (1 tile) between
  letters, and the word is centred on the caster's X.
- Columns run east (`+X`) and rows run north (`-Y`), so the bottom row is
  `from.Y - 3` and the top row is `from.Y - 7`.
- Every dot is sent at `from.Z + 1`. No ground height is looked up.

One `Timer.DelayCall` per glyph, at `LetterDelay` (0.35 s) times the glyph's
index, calls `LightLetter` with that glyph's left column. `LightLetter` walks the
rows and sends `Effects.SendLocationEffect(new Point3D(...), map, 0x3709, 15, 0,
0)` for each `1` in the pattern. `0x3709` is the Flame Strike location effect and
15 is its duration in frames, so a pillar lives about a second. One
`Effects.PlaySound` of `0x208` plays at the caster's position when the command
runs.

`NEXUSUO` is 28 tiles wide and 77 pillars. Delivery is per dot:
`Effects.SendPacket` sends to `map.GetClientsInRange` of that dot, so a player
standing at one end of a long word receives the near letters and may miss the far
ones, even though a 28 tile word is inside 18 tiles of the caster.

## Decisions

**A 3 by 5 font, not 5 by 7.** Effects land on whole tiles, so the dot pitch is a
tile. A 5 by 7 letter with 1 tile gaps would be 42 tiles for seven letters, which
is wider than one screen; 3 by 5 brings `NEXUSUO` to 28 tiles. Rejected: two-tile
dots for a bolder look, which doubles every width.

**Variable widths.** `M`, `N` and `W` are 4 columns wide. In 3 columns `M` and `N`
share the only pattern that reads as either, so the word would be unreadable
wherever both appear. The cost is that a word is not a fixed number of tiles per
letter; the layout adds up the real widths instead of multiplying.

**Uppercase only.** The font has one case, so the argument is uppercased rather
than refused. Rejected: a second, lower-case font, which doubles the table for a
row of small shapes that read badly at one tile per dot.

**Letters, digits, a space, a hyphen and a full stop.** That covers names, dates
and short lines. Anything else is refused with a message that names the
character, instead of being skipped silently, because a silently missing letter
turns `NEXUSUO` into `NEXSUO` and looks like a bug in the effect.

**A 12 character limit.** 12 three-wide letters are 47 tiles and 12 four-wide ones
are 59, which is already several screens wide and past the 18 tile effect range.
The limit refuses the word before anything is sent, so nothing half-burns.

**The map's own axes, not the caster's facing.** Columns go east and rows go
north, so the word reads correctly to somebody facing north. Rotating the word to
face the caster would need a direction-dependent transform, and a word drawn along
the caster's right hand reads as a diagonal on screen. Rejected as cost without a
clear gain for a party trick.

**One letter at a time.** A hidden burst of every pillar reads as a flash, not as
a word: the letters are only legible once the missing dots are absent while the
present ones burn. 0.35 s a letter makes the reveal visible without dragging.

**Effects only, no items and no damage.** Spawning pillars as items, or reusing
`FlameStrikeSpell` to apply fire damage, would leave objects in the world, hurt
bystanders and need cleanup. The effect packet carries no state.

**No repeating timer.** The word goes out with its pillars. A loop that keeps it
lit would need a stop switch and would keep burning after the GM walks away.

**Height from the caster.** A per-dot ground lookup (`Map.GetAverageZ` or
`LandTile`) would cost a lookup per pillar and is wrong under another map's
statics anyway. The caster's own Z is right on flat ground and visibly wrong on a
slope; see the gaps.

## Verification status

- Built: `dotnet build NexusUO.sln` with the new file, 0 warnings, 0 errors. The
  shard started onto that build and printed `Listening on https`.
- Seen in a client (user, 2026-12-13): a 16 character phrase was spelled out and
  read back in a video. The user's report is that it works well. That run used
  two commands, because 16 characters is past `MaxLength`; the limit is behaving
  as designed.
- Not verified: the refusal messages (the over-length message and the unknown
  character message) were not triggered, and nobody has reported on the sound or
  on the pillar height.
- Not verified: behaviour near a map edge, where the left edge can be negative,
  and on a slope, where the single Z is expected to look wrong.

## Known gaps and next step

- Every dot uses the caster's Z, so uneven ground breaks the sign. A ground lookup
  per dot is the fix if this is used anywhere but flat ground.
- A word longer than about nine letters is wider than a screen and its ends reach
  past the effect range for players at the far side.
- The font has no lower case, no accents and no punctuation beyond a hyphen and a
  full stop.
- Next check: trigger the over-length and unknown-character refusals, and look
  at the word on a slope, near a map edge, and with the sound on. The letter
  look itself was reported working on 2026-12-13; the remaining gaps are the
  height and the map edge.
