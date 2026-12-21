# Opposition Groupings (Tribes)

Some creatures hate each other on sight even though both are aggressive monsters:
orcs and savages, terathans and ophidians, fey and undead, gray and green
goblins. The shard calls this a *tribe* (`TribeType`) and the old implementation
was a switch in `BaseCreature.IsTribeEnemy` - one line per pair, recompiled for
every change. This system replaces the switch with data so new groupings can be
authored without touching C#.

## Files

| Path | Role |
| --- | --- |
| `Data/Tribes.json` | The groupings: name, notes, enemies. Loaded and hot-reloaded |
| `Scripts/Crucible/Frameworks/Tribes/TribeRegistry.cs` | Parse, symmetry, lookup, legacy fallback |
| `Scripts/Crucible/Frameworks/Tribes/TribeCommands.cs` | `[TribeList`, `[TribeSet` |
| `Scripts/Crucible/Frameworks/Tribes/TribeDeclaration.cs` | The group a saved definition names, read from the document for `[PrototypeInfo` |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeCommands.cs` | `[PrototypeInfo` reports the resolved group |
| `Scripts/Crucible/Frameworks/Tribes/TribesFramework.cs` | Framework registration (`Id = "tribes"`) |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsModule.cs` | Loads the registry at startup |
| `Scripts/Crucible/Frameworks/Tribes/TribeEditor.cs` | Document model, validation, the only writer of the file |
| `Scripts/Crucible/Frameworks/Tribes/TribeToolsApi.cs` | `/api/tribes/` routes |
| `Server/Crucible/Pages/tribe-tools.html` | WebUX editor — see `tribe-tools.md` |
| `Scripts/Mobiles/Normal/BaseCreature.cs` | `Tribe`, `TribeOverride`, `TribeName`, `IsTribeEnemy`, `IsEnemy`, `IsFriend` |
| `Scripts/Mobiles/AI/BaseAI.cs` | Aggressor acquisition asks `TribeName` instead of the enum; `AIType.AI_TribeHealer` is appended after `AI_Necro` |
| `Scripts/Mobiles/AI/HealerAI.cs` | Healer AI; `IsAlly` is virtual so the tribe rule replaces `Team`; `Find` skips dead and deleted mobiles |
| `Scripts/Mobiles/AI/TribeHealerAI.cs` | `AI_TribeHealer`: Cure, Greater Heal and Heal on the healer's own tribe |
| `Scripts/Crucible/Frameworks/Definitions/NodeContentSource.cs` | `AI_TYPES` lists `AI_TribeHealer`; `creature.ai` is a build-pass node |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` | `SafeOverrides` accepts `AI` |
| `Server/Crucible/Pages/prototyping-lab.html` | `AI_TYPES` list for the Set AI picker |
| `Scripts/Crucible/Frameworks/Prototyping/PrototypeGraph.cs` | `creature.tribe` node; `creature.ai` is in `_declarative` |

## Data format

```json
{
  "version": 1,
  "groups": [
    { "name": "Savage", "notes": "The savage camp tribes.", "enemies": [ "Orc" ] },
    { "name": "Orc",    "enemies": [ "Savage" ] }
  ]
}
```

- `name` is the group id and is matched case-insensitively.
- `enemies` is a list of group names. **Hostility is mutual**: declaring
  `Savage -> Orc` also makes `Orc -> Savage`, so a one-sided list is enough.
- An enemy name with no entry of its own is created as an empty group, so a new
  faction needs only one line to exist.
- A group cannot hate itself; entries are de-duplicated.
- `notes` is free text, printed by `[TribeList` only.
- The file is read with a 5 second stat throttle, and `[TribeList` forces a
  re-read, so an edit takes effect on the next check without a restart.

## How a creature gets a group

1. **Compiled class** - `Orc.cs` says `public override TribeType Tribe =>
   TribeType.Orc;`. Fifty-seven creature classes already do this and none were
   changed; the enum name (`"Orc"`) is the group id.
2. **Definition override** - `BaseCreature.TribeOverride` is a writable string
   property on the prototype safe override list (`PrototypeApi.SafeOverrides`,
   added 2026-12-20), so `"overrides": { "TribeOverride": "Barrab" }` in
   `Encyclopedia/<id>.json` places the instance in any group.
3. **Graph node** - the `creature.tribe` node (`group` prop) does the same
   during the build pass or on a wired target in an event chain.
4. **In game** - `[TribeSet <group>` targets a creature, `[TribeSet clear`
   returns it to its compiled tribe.
5. **Serialisation** - `TribeOverride` is written at BaseCreature version 33 and
   read back when version >= 33, so a spawned creature keeps its allegiance
   across a restart. `BaseCreature` is now serialised as version 33; older saves
   read normally.

`[PrototypeInfo` reports the group a creature ends up in, so a spawn entry can be
checked without spawning it. For a definition the answer is the document's
`overrides.TribeOverride`, then any `creature.tribe` node's `group` in document
order - an empty group clears the override, as `PrototypeGraph.RunTribe` does -
and otherwise the base class's own `Tribe`. It skips what the graph skips: a node
without an `id`, and a second node that reuses one, never run and are not read
here either. For a compiled class the class is the
base. `TribeDeclaration` reads the document; the instance read lives in
`PrototypeCommands`, because `Tribe` is virtual and needs an object.

`BaseCreature.TribeName` is the resolved string: the override when present,
otherwise `Tribe.ToString()`, otherwise `null` for `TribeType.None`. That is
what `IsTribeEnemy`, `IsEnemy` and `IsFriend` consult - so a creature with only
an override (no enum) is a full member of the system.

A class that declares no tribe cannot be given one from the data file. To put it
in a group without a per-instance override, it needs a `TribeType` of its own:
add a value to the enum in `BaseCreature.cs` and override `Tribe` on the class,
then name the group here. (`Rabbit`, `Chicken` and the wolf classes are examples
of classes with no tribe at all.)

## Tribe healers

`AIType.AI_TribeHealer` is a healer that treats its own tribe as its patients.
`TribeHealerAI` derives from `HealerAI`; the base class already casts Cure
(mana 6), Greater Heal (mana 11) and Heal (mana 4) and drives the target
cursor. The new class changes only who counts as an ally: `HealerAI.IsAlly` was
`Team == Team`, and `TribeHealerAI.IsAlly` is "self, or a `BaseCreature` with
the same non-null `TribeName`", compared without case.

- **Priority.** The nearest ally within `RangePerception` that is poisoned or
  hurt is chosen. Poisoned: Cure. Below `HitsMax - 40`: Greater Heal, falling
  back to Heal when that cast does not start. Below `HitsMax - 10`: Heal. With
  nobody to help the healer guards: `AcquireFocusMob` at `FightMode.Weakest`
  and `WalkMobileRange`, or `WalkRandomInHome(3, 2, 1)`. It never attacks.
- **Dead and hidden are skipped.** `HealerAI.Find` refuses `Deleted` and
  not-`Alive` mobiles for both AIs; `AI_Healer` keeps its `Team` rule.
- **Mana and skill matter.** A cast needs the spell's mana and the cure chance
  and both heal amounts scale with Magery, so a healer definition wants `Mana`,
  `Int` and `Magery` values. There is no minimum skill check in the AI.
- **How to create one.** A definition sets `"AI": "AI_TribeHealer"` in
  `overrides` (`PrototypeApi.SafeOverrides` now accepts `AI`), or carries a
  `creature.ai` node with `aiType` `AI_TribeHealer`. `creature.ai` is now a
  build-pass node (`_declarative` and its descriptor), so dropping the node on
  a definition applies it at spawn; it is refused inside an event chain by
  `DoubleRunErrors`. The tribe comes from the base class, `TribeOverride` or a
  `creature.tribe` node, as above. `AI_TYPES` in `NodeContentSource` and in
  `prototyping-lab.html` both list the new value.

## Lookup and fallback

`TribeRegistry.AreEnemies(a, b)` returns true when either group lists the other.
If either name is not in the loaded table it falls back to the four pairs the
shard shipped with, so a definition naming an undeclared group behaves exactly
like the compiled class it was based on instead of silently losing hostility. If
`Data/Tribes.json` is missing or unreadable, the four built-in pairs are used
wholesale and a console line says so (`[Tribes] 8 groups, 4 hostile pairs from
the built-in pairs.`).

## Decisions

- **Strings, not a new enum.** The enum stays as the compiled-class vocabulary;
  the registry is open-ended, which is the point - a new faction needs a JSON
  entry, not a recompile and a save migration.
- **Mutual hostility.** Two-sided declarations would be easy to get wrong and
  impossible to debug in game; symmetry is normalised at load.
- **The file is authoritative when present.** The legacy pairs are only a
  fallback, so an author can retire a pairing by editing the file.
- **Enum fallback, not silence.** A typo in a group name degrades to the class's
  own tribe rather than to "everyone is a friend".
- **Instance override per creature, not per class.** Opposition is often per
  camp ("Kurak" vs "Barrab") and definitions already build one instance each.
- **Predator/prey is a rejected alternative, not a feature.** A one-way `preys`
  list plus a class-name-to-group `types` map was prototyped and then removed:
  it was asked about as a future possibility, not requested, and it changes live
  behaviour (wolves would gain rabbits and chickens as targets) the moment the
  data file loads. Recorded here so the answer is on file: the current model
  cannot express "hunts but is not hated" - `enemies` is mutual by design - and
  adding it took roughly a loader change (`preys`, `types`, `GroupOf`), one
  clause in `IsTribeEnemy`, and a `Data/Tribes.json` edit, with no changes to
  creature classes. Prey would never initiate but would still defend itself,
  because `BaseAI.IsHostile` treats `from.Combatant == m_Mobile` as hostile.
- **A new AI type, not a change to `HealerAI`.** `AI_Healer` keeps its old
  `Team` rule; tribe healers use `AI_TribeHealer`. A graph node that finds and
  casts on a tribe member was rejected: targeted spells hand the cursor to the
  caster's AI, so the AI owns the target choice. Appending `AI_TribeHealer` after
  `AI_Necro` keeps every serialised `(int)AIType` value the same.
- **`creature.ai` is build pass.** The node was event-only and did not run when
  placed on a definition without wiring, so the Lab's Set AI node did nothing on
  `ubersquirrel` and `ragingbull`; it now runs at build like `creature.stats`.
  Rejected: a second AI-only node, or requiring the `AI` override instead.

## Verification

- 2026-12-20: built to a temp output path while the shard ran (`dotnet build
  NexusUO.sln`, 0 warnings, 0 errors). `PrototypeGapTests` 7 pass and
  `TribeDeclarationTests` pass. **Not run in the world:** no healer NPC was
  spawned, no hurt or poisoned tribe member was healed or cured, and the
  `AI_TribeHealer` choice was not opened in the Lab.
- `dotnet build Scripts/Scripts.csproj` - Build succeeded, 0 errors, with the
  registry, commands, node and BaseCreature changes.
- `Data/Tribes.json` parsed with bun (`JSON.parse`) after being converted to
  CRLF: 11 groups, 6 hostile pairs.
- Not yet observed in a running shard: the console summary line, an orc and a
  savage fighting, a definition-built creature honouring `TribeOverride`, and
  the version 33 round-trip. `shutdown nosave`, `dotnet build NexusUO.sln` and a
  restart are needed before those can be checked.
- 2026-12-10: `dotnet build NexusUO.sln` - Build succeeded, 0 warnings, 0
  errors, with `TribeDeclaration` and the `[PrototypeInfo` group report.
  `dotnet test Server.Tests/Server.Tests.csproj` - `TribeDeclarationTests`, 12
  tests, all pass.
- Observed on 2026-12-10 in a running shard (repo-root build, GameMaster client):
  `[PrototypeInfo orcishnecromancer` printed
  `'orcishnecromancer' -> definition orcishnecromancer.json 'creature'.` and then
  `Tribe 'Orc' (from the definition).` The group is named by a `creature.tribe`
  node in that document, so this exercises the graph-node path.
- Not observed: the compiled-class path (`[PrototypeInfo Orc`), the base-class
  fallback, a class that cannot be built, and the temporary instance's delete in
  a live shard.

## Gaps

- **`AI_TribeHealer` is verified by build and unit tests only.** No live healer
  has cast Cure, Heal or Greater Heal on a tribe member, and the `AI` override
  and `creature.ai` build-pass change have not been spawned in the world.
- The WebUX editor (`tribe-tools.md`) authors the file but still cannot show
  which creature classes report a group: `Tribe` is an instance property, so
  membership needs an instance per class. "Used by" counts encyclopedia
  definitions only.
- `TribeType` still exists and its 57 overrides are untouched; a group can
  shadow an enum name (same string) but nothing validates that.
- ~~`PrototypeInfo` does not report the resolved tribe.~~ **Closed 2026-12-10:**
  the command prints the group for a definition or a compiled class, with its
  source (definition, graph node or base class). The document read lives in
  `TribeDeclaration`.
- `TribeDeclaration` follows the spawner's order but not its reach: a definition
  whose `baseType` is another definition is reported as "not a compiled class"
  rather than followed to the inner document.
- `[TribeList` does not list which creatures belong to a group; membership is
  computed per class/per instance, not stored.
- A class with `TribeType.None` needs a code change to join a group (see above);
  the per-instance override only helps definitions and `[TribeSet`.

## Next step

`[PrototypeInfo` now reports the resolved tribe, and the Lab's inherited
property list should carry a `TribeOverride` row - it is a public property on
`BaseCreature`, which the properties route lists - so the attachment could be
read in the same place as the group. No browser has shown that row yet, so it
counts as inferred, not verified.
The next step is the type-to-group listing the WebUX editor still cannot show:
an instance per class answers it, and `TribeOf` in `PrototypeCommands` is one
working way to build one on demand.
