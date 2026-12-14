# Flame text: spell a word in fire

`[FlameText [word]` (GameMaster) sets off pillars of flame that spell a word on the ground.

## What happens

1. Stand where you want the word. It appears three tiles north of you.
2. Type `[FlameText`, or `[FlameText Welcome to NexusUO`.
3. The letters light up one at a time, left to right, about a third of a second apart. The whole word is up in a few seconds and goes out on its own.

With no word it spells **NEXUSUO**. A sound plays when you run the command. Nothing is spawned, nothing catches fire and nobody is hurt.

## What you can spell

- Letters A to Z, which you can type in either case; the flames are always capitals.
- Digits 0 to 9.
- A space, a hyphen and a full stop.

Anything else stops the command with a message that names the character, and nothing burns. Up to 12 characters; a longer word is refused.

For a longer line, run the command twice from two standing positions, or walk on and run it again: each run puts its word three tiles north of wherever you stand.

## How wide it is

Each letter takes about four tiles, so **NEXUSUO** is 28 tiles wide and 5 tiles tall. A 12 character word is around 47 tiles wide.

The word is centred on you, so both ends are 14 tiles away on the default word — near or past the edge of your screen. To see the whole word, walk back, use the client's zoom out, or have a second character look from further away.

## Where to look

The word lies flat on the ground and reads left to right when you face north. Stand south of it and look north.

## Limits

- It is always north of you, and it is always centred on your position. There is no way to place it somewhere else.
- Every pillar uses your own height. On flat ground the word sits on the ground; on a slope or a staircase part of it floats or sinks.
- A player standing at one end of a long word may miss the letters at the other end, because each pillar is only sent to players near that pillar.
- Two GMs who run it at the same time each get their own word.

Need the internals? See `../Engineering/flame-text.md`.
