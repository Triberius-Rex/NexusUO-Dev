# Opposition groups (tribes)

**Who this is for:** staff who want two kinds of monster to fight each other on
sight, or who need one creature to belong to a camp it was not built into.

## What a group is

A group - the shard calls it a tribe - is a named set of creatures that share
enemies: orcs fight savages, terathans fight ophidians, fey fight undead. Nothing
else about a creature changes; a group answers only "who does this creature
attack, and who attacks it".

The groupings live in `Data/Tribes.json`, so a new faction is a data edit rather
than a code change; before the file existed these pairs were compiled in, one
line per pair, and every change meant a rebuild and a restart.

## The file

`Data/Tribes.json` holds eleven groups and six hostile pairs. Two of them, exactly
as the file writes them (it also carries Dragons, Elemental, GrayGoblin,
GreenGoblin, Ophidian, Predator, Prey, Terathan and Undead):

```json
{
  "version": 1,
  "groups": [
    {
      "name": "Orc",
      "notes": "The orc clans; at war with the savages.",
      "enemies": [ "Savage" ]
    },
    {
      "name": "Savage",
      "notes": "The savage camp tribes; at war with the orcs.",
      "enemies": [ "Orc" ]
    }
  ]
}
```

Four rules cover the whole format:

- **`name` is the group id.** It is matched case-insensitively, so `Orc` and
  `orc` are the same group. Keep the spelling the creature code uses when adding
  to a group that already exists.
- **`enemies` is mutual by design.** Declaring `Orc -> Savage` also makes
  savages attack orcs, so one side of a pairing is enough. Both sides are written
  out here only so each entry reads on its own. Entries are de-duplicated, and a
  group cannot list itself.
- **A group needs no entry to exist.** Naming a group in someone's `enemies`
  creates it empty, so a new faction can start from a single line.
- **`notes` is free text.** `[TribeList` prints it under the group name; it
  changes no behaviour.

## How a creature gets a group

Most creatures already know their group, because their class declares it and the
group id is that compiled name. That is why a group listed in `Data/Tribes.json`
is acted on immediately.

You can put one creature somewhere else without touching the class:

- **In Encyclopedia definitions.** Add an override:
  `"overrides": { "TribeOverride": "Barrab" }`. Every instance built from that
  definition joins the named group.
- **In a behaviour graph.** The `creature.tribe` node with its `group` property
  does the same during a build, or to a wired target mid-event.
- **In game.** `[TribeSet <group>` then target one creature - the fastest way to
  try a pairing before writing it anywhere.

The override survives a restart, so a creature keeps its allegiance. A handful of
classes declare no group at all (rabbits, chickens, the wolves); those cannot be
given one from the data file and need a per-creature override.

To see where one creature ends up, run `[PrototypeInfo <definition id>` or
`[PrototypeInfo <class name>`. It prints the group the creature will fight in and
where that group came from: the definition, a graph node, or the class.

## Healer NPCs

A tribe healer casts Cure, Heal and Greater Heal on creatures of its own group,
and on itself. It picks the nearest hurt or poisoned group member within its
perception range. Poison comes first, then a bigger wound, then a smaller one.
When nobody needs help it guards the area and it does not attack.

To make one in the Prototyping Lab:

1. Pick a caster base type, such as `OrcishMage`, `SavageShaman` or
   `OphidianMage`. Give the creature `Magery` skill, `Mana` and `Int`: the
   amount healed and the chance to cure scale with Magery, and Heal costs 4
   mana, Cure 6 and Greater Heal 11.
2. Put the creature in its group with `TribeOverride` or a `creature.tribe`
   node. A healer only helps its own group.
3. Set the AI to `AI_TribeHealer` in one of two ways: add `"AI":
   "AI_TribeHealer"` to `overrides`, or drop a **Set AI** node and choose
   `AI_TribeHealer`. Set its perception range to the distance it should watch
   (10 by default).
4. Save and spawn the creature near two hurt or poisoned group members.

`AI_TribeHealer` replaces the base type's own AI, so an `OrcishMage`-based
healer stops casting attack spells and only heals and cures. The old
`AI_Healer` still works on the `Team` value and not on the tribe.

## Editing safely

1. Read what is there first: run `[TribeList`, which re-reads the file and prints
   the groups in use with the count, each `fights:` list and its notes.
2. Add the group entry, and name it in the other group's `enemies` array if you
   want the pairing to read both ways in the file. One direction is enough for
   the behaviour.
3. Save the file and test it. No restart is needed: the file is re-read within a
   few seconds. `[TribeSet` a test creature into the group and watch it meet a
   member of the opposing group, or spawn one of each with `[JAddMob`.

The page at `/tribe-tools` edits the same file and validates it; see
[tribe-tools.md](tribe-tools.md). Use one surface at a time: a page save
overwrites a hand edit.

## Testing with commands

Both commands need GameMaster access.

| Command | What it does |
| --- | --- |
| `[TribeList` | Re-reads `Data/Tribes.json`, prints every group, who it fights and its notes. |
| `[TribeSet <group>` | Then target a creature: puts it in that group. Reports the creature's new tribe and who that group fights. |
| `[TribeSet clear` | Then target a creature: removes the override so it returns to whatever its class declares. `-` works as a shorthand for `clear`. |

`[TribeSet` refuses a group that is not in the file, and says so - name the group
in `Data/Tribes.json` first.

## When a pairing is missing

A group name that is not in the loaded table does not make everyone friends. The
shard falls back to the four pairs it shipped with - Terathan/Ophidian,
Savage/Orc, Fey/Undead and GrayGoblin/GreenGoblin - for any name the file does
not describe, so a creature whose override names an undeclared group fights
nobody. If the file is missing or unreadable those four pairs are used wholesale,
and the console says so on startup.

Once the file exists, the entries it holds replace that fallback wherever both
names are in it. A misspelled enemy - `Savge` for `Savage` - creates an empty
group, and the pair you meant to make stops fighting: hostility looks off rather than wrong.

## Limits worth knowing

- Opposition is mutual only. There is no way to say "hunts, but is not hated" - a
  one-way predatory relationship cannot be expressed in this format.
- `[TribeList` lists groups, not members; no tool lists the creature classes in a
  group, because a class declares its tribe in code. `[PrototypeInfo` answers the
  question for one creature at a time.

Need the internals? See `../Engineering/tribes.md` for the registry, the loader,
the fallback pairs and the rejected predator/prey design.
