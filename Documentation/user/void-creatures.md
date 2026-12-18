# Void creatures on TerMur

**Who this is for:** players who fight the void creatures on TerMur, and staff
who need to know why their numbers changed.

## What they are

Void creatures start as a `Korpre` and change into one of three lines as they
age. Each line has three stages:

| Line | First change | Second change | Final form |
| --- | --- | --- | --- |
| Killing | `Betballem` | `Ballem` | `UsagralemBallem` |
| Grouping | `Anlorzen` | `Anlorlem` | `Anlorvaglem` |
| Survival | `Anzuanord` | `Relanord` | `Vasanord` |

A creature checks for a change every 30 to 120 seconds while it is awake. A
group of compatible creatures can change together. A final-form creature no
longer changes. Any change has a small chance to leave an `Ortanord` beside the
new creature.

## When they wake up

Void creatures now wait for a player like other creatures in the world. A
creature whose area has no player nearby stays still and does not think. It
starts again when you come close enough to wake its area. Before this change,
final-form creatures and two of the Killing forms stayed awake all the time, on
every TerMur area, even with no player on the map.

## One creature per spawn slot

When a creature changes form, the spawn node that made it still counts the new
creature. Killing it frees the same slot and the node brings a replacement back
on its normal delay. A node no longer adds a new creature beside an evolved one,
so the void population stays at the size its spawn nodes set instead of growing
without limit.

## The cleanup on 2026-12-17

Creatures that changed form before this fix were not owned by their spawn node.
They stayed in the world and the node replaced each one, so the old ones built
up on TerMur. On the first start after the fix, **1,404** of these unowned
creatures were removed:

| Creature | Removed |
| --- | --- |
| `Anlorvaglem` | 723 |
| `UsagralemBallem` | 380 |
| `Ortanord` | 287 |
| `Anlorlem` | 14 |

You do not run anything for this cleanup. It happens once when the shard starts.
After a successful save it writes `Saves/Misc/void-leak-cleanup.txt` with the
date and counts. That file is carried through later saves, so later restarts do
not remove the same creatures again and do not remove a void creature a staff
member places later. The file is written only after a save that worked. If a
save fails, or the shard stops before the first save, the file is absent and the
next start sweeps again. A backup taken before the cleanup has no marker, so a
restored copy is swept on its next start. A backup taken after the cleanup has
the marker and a world without the leak.

## Limits

- The `Ortanord` left by a change still has no spawn node. It sleeps like the
  rest, but it is not counted against the node or removed by the cleanup.
- The cleanup is one-time. There is no command to run it again. Deleting
  `Saves/Misc/void-leak-cleanup.txt` makes the next restart sweep again, and that
  also removes any void creature with no spawn node and no tamer record, and any
  bonus `Ortanord`, in the world at that moment. A pet you release keeps its
  record of previous owners, so the sweep spares it. A restart that is stopped
  before its first successful save also sweeps again on the next start.
- Killing a creature on a node still queues its replacement on the node's
  normal delay. The cleanup does not change that delay.

Need the internals? `../Engineering/void-creatures.md`.
