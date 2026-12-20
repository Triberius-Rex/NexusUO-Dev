# Crucible content registry

## Purpose

Crucible already owns the framework, module and web-host plumbing. This layer adds
the vocabulary it needs to answer questions about *content* across both authoring
paths:

- what exists (a JSON definition, a compiled class, a spawn node, a node type, a
  capability),
- what refers to what,
- what would break if an id were removed,
- whether a document's references resolve.

The runtime, save system and network are untouched. A definition's save identity
is still the CLR type; a definition id is authoring and reference identity on top
of it.

## Where each function lives

| Function | Assembly | Status |
| --- | --- | --- |
| Dependency graph | `Server/Crucible/Frameworks/Definitions/DependencyGraph.cs` | In Crucible |
| Reference validation | `Server/Crucible/Frameworks/Definitions/ContentValidator.cs` | In Crucible |
| Node registry | `Server/Crucible/Frameworks/Definitions/NodeRegistry.cs` | In Crucible |
| Content registry | `Server/Crucible/Frameworks/Definitions/ContentRegistry.cs` | In Crucible |
| Capability registry | `Scripts/Crucible/Frameworks/Definitions/CapabilityContentSource.cs` | **Outside Crucible**; Crucible consumes `ICapabilityLookup` |
| Event source | `Scripts/Crucible/Frameworks/Events/EventContentSource.cs` | **Outside Crucible**; contributes `event:` descriptors |
| Quest source | `Scripts/Crucible/Frameworks/Quests/QuestContentSource.cs` | **Outside Crucible**; contributes `quest:` descriptors |
| Region source | `Scripts/Crucible/Frameworks/Definitions/RegionContentSource.cs` | **Outside Crucible**; contributes `region:` descriptors |
| Type catalog | `Server/Crucible/Frameworks/Definitions/TypeCatalog.cs` | In Crucible |
| Impact analysis | `Server/Crucible/Frameworks/Definitions/ImpactAnalysis.cs` | In Crucible |
| Relationship classification | `Server/Crucible/Frameworks/Definitions/ContentRelation.cs` | In Crucible |
| Dependant lookup | `Scripts/Crucible/Frameworks/Definitions/ContentDependencies.cs` | Scripts; the event and quest APIs ask it before a delete |

Capability data is not duplicated into Crucible. `SpecialAbility`, `WeaponAbility`
and `AreaEffect` keep owning their arrays and their persistence; the script-side
`CapabilityRegistry` is a read-only view that Crucible uses to check an id. Moving
capability behaviour into the registry was rejected: abilities are runtime
behaviour, not authored content.

## File map

Server (Crucible primitives):

- `ContentModel.cs` — `ContentKind`, `ContentReference`, `ContentDescriptor`,
  `ContentIssue`, `ContentIssueSeverity`.
- `DependencyGraph.cs` — `ContentEdge`, `Rebuild`, `Dependencies`, `Dependants`,
  `FindCycles`.
- `ContentRegistry.cs` — descriptor store, `KindOf`, `Upsert`, `Remove`,
  `Rebuild`, source discovery, `Validate`.
- `ContentValidator.cs` — whole-registry and single-descriptor validation.
- `NodeModel.cs` / `NodeRegistry.cs` — node descriptors, pins, properties, lookup.
- `ICapabilityLookup.cs` — the capability contract Crucible consumes.
- `IContentSource.cs` — the contributor contract.
- `DefinitionsFramework.cs` / `ContentRegistryModule.cs` — lifecycle wiring.
- `ContentRegistryCommands.cs` — `[ContentRegistry` reporting command.
- `TypeCatalog.cs` — compiled creature/item class names, keyed to
  `ContentKind`.
- `ImpactAnalysis.cs` — transitive dependants with depth and the field that
  named the parent.
- `ContentRelation.cs` — the relation vocabulary and the derivation table.

Scripts (content contributors, beside the systems that own the content):

- `DefinitionContentSource.cs` — every definition document under `Encyclopedia/`
  (`DefinitionSpawner.DocumentFiles`: the kind folders `creatures/`, `items/`
  and `quests/`, then any flat file), plus `Describe` used by the
  save API. `events/` is not read here; `EventContentSource` owns it.
- `SpawnContentSource.cs` — `Spawns/all_spawns.json`.
- `NodeContentSource.cs` — the node vocabulary `PrototypeGraph` executes.
- `CapabilityContentSource.cs` — the external capability view.
- `EventContentSource.cs` — `Encyclopedia/events/*.json`, prefixed `event:`.
- `QuestContentSource.cs` — documents under `Encyclopedia/` whose `kind` is
  `quest` (today `Encyclopedia/quests/`), prefixed `quest:`.
- `RegionContentSource.cs` — the regions `Region.Load` created, prefixed
  `region:`.
- `ContentDependencies.cs` — "what depends on this id", from the graph alone.
  A document scan was tried and removed: it cannot tell a reference from a
  coincidence.

Integration:

- `Scripts/Crucible/Frameworks/Prototyping/PrototypeApi.cs` — new routes, save-time
  warnings, registry-backed delete protection and node-type validation.

## How it works

### Lifecycle

`Crucible` discovers `DefinitionsFramework` by reflection like any other framework.
Its `ContentRegistryModule.Register()` runs during `ScriptCompiler.Invoke("Initialize")`
(after `Region.Load` and `World.Load`) and calls `ContentRegistry.Rebuild()`.

`Rebuild`:

1. resets the content and node registries,
2. finds every parameterless `IContentSource` across `ScriptCompiler.Assemblies`
   plus the core assembly,
3. lets each source contribute descriptors,
4. rebuilds the graph once,
5. validates and logs a one-line summary plus every error.

Sources are discovered rather than registered by hand, because
`FrameworkBase.DiscoverModules` only scans its own assembly. A definitions module
in Server could not see a Scripts contributor without that change.

### Identity

`ContentRegistry.KindOf(id)` resolves in this order:

1. a registered descriptor (a definition id, `spawn:<id>`, `event:<id>`,
   `quest:<id>`, `region:<name>`),
2. `TypeCatalog` for a compiled `Mobile` or `Item` class,
3. `ScriptCompiler.FindTypeByName` for any other compiled type.

That is what makes a definition and a class interchangeable as a reference target:
`lord-soth` and `LordSoth` both answer `Creature`.

Spawn descriptors use the `spawn:` prefix so a spawn id can never collide with a
definition id or a type name. Events, quests and regions do the same
(`event:`, `quest:`, `region:`) for the same reason: the registry is one
case-insensitive dictionary, and an event id, a quest id and a region name all
come from a namespace that can overlap with definitions. The prefix is part of
the id a caller passes to `Dependants`/`dependencies`, so a delete guard asks for
`quest:<id>`, not the bare document name.

### Type catalog

`TypeCatalog` indexes the compiled `Mobile` and `Item` classes once, keyed by
`Type.Name`, and maps each to `Creature` or `Item`. `ContentRegistry.KindOf`
consults it after the descriptor lookup and before
`ScriptCompiler.FindTypeByName`, so the common "is this a creature class"
question no longer costs a reflection lookup.

The catalog holds only `Mobile`/`Item`. Everything else answers `Unknown` and
falls through to `FindTypeByName`, so a non-content class still resolves to
`Type` exactly as before. It is built by `ContentRegistry.Rebuild()` — the same
pass that loads the sources — so the cost is paid at startup and at an explicit
`[ContentRegistry reload`, and validation never races a half-built map. A call
that arrives before the first rebuild simply finds nothing and falls through to
`FindTypeByName`.

It is a separate index from the Lab's `/api/proto/catalog`: that one is the
constructible list with categories, built for the editor's base-type picker.
This one exists so a cross-source query can include types beside documents.

### Impact analysis

`DependencyGraph.Dependants` answers one hop, which is what a delete guard
needs. `ImpactAnalysis.Of(id, depth)` walks the incoming edges breadth-first and
reports every dependant with the depth it was reached at and the field that
named its parent, so the author sees *why* the dependency exists:

```
circle-of-rot-1-bones
  circle-of-rot-2-writ (Quest, depth 1, requires)
    circle-of-rot-3-site (Quest, depth 2, requires)
```

The same walk from an `orcishnecromancer` finds the spawn node that lists it
(`SpawnEntries.TemplateName`) and the event whose `gate` step places it.

The walk is bounded (`DefaultDepth` 4, `MaxDepth` 8, `MaxEntries` 500) and
visited-set guarded, because the graph reports cycles rather than removing them.
`truncated` in the response says whether the bound was hit.

### Relationship classification

`ContentRelation` names what a reference *means*, where `ContentKind` names what
it *points at*. It is derived, not stored: `ContentRelations.Of` classifies from
the field a source wrote and the expected kind it declared, so no source carries
an extra argument and no document format changes.

| Relation | Where it comes from |
| --- | --- |
| `inherits` | `baseType` |
| `uses` | a `Capability` reference (`capabilities`, `suppress`) |
| `composes` | a `Node` reference (`nodes[x].type`) |
| `places` | `SpawnEntries.TemplateName`, template names inside definition nodes, vendor catalogue rows |
| `activates` | `steps[i].node` |
| `gates` | `steps[i].item` where the step expects a `Type` (a gate) |
| `rewards` | `steps[i].item` for a reward, `rewards[i].type` |
| `targets` | an objective whose target is a creature |
| `collects` | an objective whose target is an item |
| `delivers` | `*.destination`, `*.destinationDefinition` |
| `requires` | `requires` |
| `leads_to` | `next` |
| `occurs_in` | `*.region` |
| `unknown` | anything the table does not recognise |

The expected kind is what disambiguates the near-identical fields: a
`steps[i].item` is a gate when the step expects `Type` and a reward when it
expects `Item`; `nodes[x].type` is a node when it expects `Node` and a template
name when it expects `Unknown`. The target's resolved kind splits an objective's
`type` into `collects` and `targets`.

Edges carry the result (`ContentEdge.Relation`), computed inside
`ContentRegistry.RebuildGraphLocked`, which passes `KindOf` into
`DependencyGraph.Rebuild`. `/api/proto/dependencies?id=` returns them as `edges`,
`/api/proto/impact` labels every entry with its relation, and
`/api/proto/query?relation=requires` filters descriptors by it.

`unknown` means "not classified", not "no relationship": a new field shape needs
one line in `ContentRelations.Of`, and until then it is visible but unlabelled.

### References

Sources extract only references they can defend:

- a definition: `baseType`, every `capabilities` and `suppress` entry, every node
  `type`, and template names inside `creature.spawn`, `creature.group`,
  `item.create`, `item.resource`, `item.container`, `item.fill`, `loot.item`,
  `ability.summonAdds`/`ability.summonUndead`, plus `vendor.catalogue` rows;
- a spawn node: every `SpawnEntries[].TemplateName`;
- an event document: a `spawn`/`clear` step's node as `spawn:<id>`, a `run`
  step's event as `event:<id>`, a `reward` step's item as an item, a `gate`
  step's definition as `Type` (it may be a creature or an item), a `slay`
  objective's creature, a `visit` objective's region as `region:<name>`, and a
  collection's `items[i]` and `rewards[i]` as items - but only when the name is
  a definition; a compiled class name is not a content reference;
- a quest document: objective and destination definitions as creatures, reward
  types as items, `requires`/`next` as `quest:<id>` (so a chain loop becomes a
  graph cycle), and objective regions as `region:<name>`.

Template properties may hold numbers, time spans or wildcards, so anything that
looks like a scalar is skipped. Optional template references are reported as
warnings; structural references (base type, capability, node type) are errors.

### Validation

`ContentValidator` reports:

- `base.missing` / `base.unknown` / `base.kind` — the base type is absent, unknown,
  or the wrong side of `Mobile`/`Item`.
- `capability.unknown` — the id is not in the external capability view.
- `node.unknown` — the node type is not in the node registry.
- `ref.missing` — a required reference resolves to neither content nor a type.
- `ref.unresolved` — an optional reference does not resolve yet.
- `ref.kind` — the target exists but is a different kind. This is an **error**,
  not a warning: a `spawn` step that names a quest document resolves to
  something, and the step would silently do nothing at runtime.
- `graph.cycle` — the graph contains a cycle (reported, not resolved). A
  quest chain link is **not** a cycle: `next` on one quest and `requires` on
  its successor are the same link pointed both ways, so that inverse pair is
  collapsed. A loop written only with `next`, or two quests that require each
  other, is still reported.

`PrototypeApi.Validate` also rejects an unknown node type at save time, so a typo
cannot enter the store. Reference problems found after the document is written are
returned in the save response's `warnings` array instead of rejecting the save.

### Keeping it current

A restart is not required after ordinary content edits:

- a definition save upserts its descriptor and reports its own reference problems
  in the response; a delete removes it;
- an event save (`/api/events/save`) and a quest save (`/api/quests/entry`) upsert
  the descriptor through `EventContentSource.Describe` /
  `QuestContentSource.Describe`, so a new reference is in the graph before the
  response returns; their deletes remove the descriptor;
- the spawn engine refreshes `spawn:<Id>` on `CreateManualSpawnDefinition`,
  `CreateNode`, `UpdateSpawnDefinition` and `DeleteNode`, and the `/api/spawn`
  save and move paths refresh after editing a definition in place;
- `JsonSpawnerEngine.Reload()` (used by `[JsonReload` and `[BuildWorld`),
  `ReconcileChangedNodes()` (file-change detection) and
  `Initialize()`/`ResetAndReload()` replace the spawn slice from the engine's
  in-memory `Definitions`;
- `[ContentRegistry reload` rebuilds everything, including capabilities and nodes.

Hand-editing `Spawns/all_spawns.json` still requires `[JsonReload` (which refreshes
the registry) because the registry does not watch the file.

### Dependency graph

Edges point from the content that names an id to the id it names:

- `Dependencies(id)` — what `id` needs.
- `Dependants(id)` — what would break if `id` were removed. Every edge also
  carries a `Relation` (§Relationship classification), so a report can say
  *requires* or *rewards* rather than only naming the field. `HandleDeleteAsync`
  and the event/quest guards ask the graph. There is no text-scan fallback: a
  scan cannot tell a reference from the same words in a description, and
  refusing a legitimate delete is worse than an empty answer for an id no source
  understands.

### HTTP and command surface

New `PrototypeApi` routes:

- `GET /api/proto/nodes` — node count, categories, ids, pins and declared
  properties.
- `GET /api/proto/dependencies` — the first 2,000 edges and a truncation flag.
- `GET /api/proto/dependencies?id=<id>` — kind, the dependency and dependant id
  lists, and `edges`: each with its direction, field and relation.
- `GET /api/proto/registry` — counts, sources, errors, warnings, issue list.
- `GET /api/proto/query?kind=&origin=&q=&references=&relation=&source=&limit=` —
  one read across every descriptor, plus the type catalog when
  `source=all|types`. The filters are additive; `references=<id>` returns every
  descriptor that names that id, and `relation=requires` returns every document
  that references something that way. `count` is the total matched, `truncated`
  says whether `limit` cut it.
- `GET /api/proto/impact?id=&depth=` — every dependant within `depth` levels
  (default 4, max 8, at most 500), each with its kind, depth, the field that
  named its parent and the relation that edge means.

In-game: `[ContentRegistry list|validate|reload|nodes|dependants <id>|dependencies <id>|impact <id> [depth]|orphans`.
`reload` re-reads definitions, spawns, nodes and capabilities without a restart.

Deleting a document is a graph question now. `EventApi` and `QuestApi` answer it
through `ContentDependencies.Dependants` and return **409** naming the
dependants; `EventApi` also refuses while the run is live (`EventEngine.IsRunning`),
because a deleted document is only cleaned up by the next `Prune`. The existing
definition delete in `PrototypeApi` needed no change and now refuses a definition
that an event slays or places, or that a quest targets, for the same reason.

## Decisions

- **Extend Crucible, do not replace it.** The registry sits beside the prototyping
  and spawn frameworks; it does not execute nodes or place spawns.
- **Definition-first authoring, type-keyed persistence.** No save or network
  change; the descriptor is provenance and reference identity only.
- **Warnings over rejection for optional references.** Template names are often
  authored before the class exists; blocking a save on them would break the
  existing loop. Structural references stay errors.
- **Capability registry stays outside.** Crucible holds only the read contract.
  Rejected alternative: storing capability metadata in Crucible, which would make
  Crucible the owner of ability data and its persistence.
- **XmlSpawner untouched.** It remains frozen legacy; per-node timers were
  explicitly out of scope.
- **A chain link is not a cycle.** `next` on one quest and `requires` on its
  successor describe the same link, so the graph holds two opposite edges and
  every chained quest read as a cycle — the source of the only warnings the
  registry reported. Detection skips exactly that inverse pair. Dropping
  `leads_to` edges from detection entirely would also have silenced them, but
  it would hide a loop written purely with `next`.
- **Relations are derived, not declared.** Every source would otherwise pass an
  extra argument for a value that can be computed from data it already writes,
  and a new source would have to remember to do it. One table is corrected in
  one place. Storing the relation becomes worth it only when a reference's
  intent cannot be inferred from its field.
- **Graph rebuilt from descriptors.** A save replaces all of a document's
  references, so rebuilding is simpler and less error-prone than incremental edge
  edits. A few thousand edges rebuild cheaply; `Upsert` does this per save.
- **The type catalog is built by `Rebuild`, not on first use.** Types do not
  change while the shard runs, so the work belongs in the pass that already
  loads the sources: validation never sees a half-built map and no request pays
  for an assembly walk. A `KindOf` that arrives before the first rebuild finds an
  empty catalog and falls through to `FindTypeByName`, which is the pre-existing
  answer.
- **No fallback when the graph has nothing to say.** A text scan across
  `Encyclopedia/` was written, then removed: it could only run when nothing
  referenced the id, and its only distinct behaviour was refusing deletes
  because the id appeared in prose.

## Verification

- `dotnet build NexusUO.sln -o %LOCALAPPDATA%/Temp/nexusuo-build-check`:
  **0 errors** (36 warnings on the incremental run; the 35-warning baseline plus
  `-o` solution-output warnings on a clean build).
- Node vocabulary checked mechanically against `PrototypeGraph.Execute`: all 47
  switch ids are in the catalog; `value.random`, `value.constant` and
  `value.list` are added because they are evaluated in `ReadValue`, outside the
  switch.
- Editor palette checked against the catalog: 49 of 49 palette ids are registered.
  Since 2026-12-11 the palette is built from the catalog itself, so the two
  cannot diverge; see `prototyping-framework.md`.
- Every node type used by the existing `Encyclopedia/*.json` files is registered.
- Every `LoadDatabaseStreaming()` call site (`Initialize`,
  `ReconcileChangedNodes`, `Reload`) now also refreshes the spawn slice.
- The editor palette in `Server/Crucible/Pages/prototyping-lab.html` was compared
  against the node catalog: all 49 palette ids are registered, and the registry's
  only extra id was the `ability.summonundead` alias, which was not offered. A
  save could therefore not be rejected for a palette-authored node type. The page
  now reads the catalog, and the alias is offered as "Summon Undead (alias)".
- `dotnet build NexusUO.sln -o %LOCALAPPDATA%/Temp/nexusuo-registry-build2`:
  **0 errors, 36 warnings** (the baseline) with the three sources, the dependant
  lookup, the `ref.kind` severity change and the save/delete wiring.
- `dotnet build NexusUO.sln -o %LOCALAPPDATA%/Temp/nexusuo-registry-build4`:
  **0 errors, 40 warnings** — the 36 baseline plus the four `-o`
  solution-output lines a fresh output directory adds; none comes from the new
  files.
- After moving the type catalog into `Rebuild` and cutting the review items
  (`/api/proto/types`, both dependant text scans, descriptor metadata writes,
  `TypeCatalog.Count` and the unused `All` parameter):
  `dotnet build NexusUO.sln -o %LOCALAPPDATA%/Temp/nexusuo-registry-build6` →
  **0 errors, 40 warnings** (the same 36 baseline plus the four `-o` lines).
- Relationship classification: `dotnet build NexusUO.sln -o
  %LOCALAPPDATA%/Temp/nexusuo-relations-build1` → **0 errors, 36 warnings**.
  The first attempt failed to compile (a brace lost while inserting the edge
  helper in `PrototypeApi`), was repaired, and the second build is the clean
  one. A run has since rebuilt the graph from 24,262 references, so relations
  are computed; no `/api/proto/dependencies` response has been inspected, so
  the labels themselves are unverified.
- Chain-link cycles: the live summary reported **0 errors, 3 warnings** with
  6,756 descriptors and 24,262 references. Every spawn template resolved (all
  1,242 distinct `TemplateName` values are a compiled class or a definition id,
  checked case-insensitively), so the three were `graph.cycle`: the
  `circle-of-rot` chain contributes `next` and `requires` in both directions,
  yielding `1 -> 2 -> 1`, `2 -> 3 -> 2` and `1 -> 2 -> 3 -> 1`. After the
  inverse pair is collapsed a standalone harness over the real
  `DependencyGraph` (temp project compiling `ContentModel.cs`,
  `ContentRelation.cs`, `DependencyGraph.cs`) reports **0 cycles for a chain
  link, 1 for a `next` loop, 1 for mutual `requires` — all three pass**; the
  solution builds with **0 errors, 40 warnings** (36 baseline plus the four `-o`
  lines). A later build and shard restart is recorded in the Build and test
  check below.
- **Not verified:** a 409 from the event or quest page, and a refused delete, have
  not been produced by hand since the last build.

## Known gaps

- **Node property schemas are closed (2026-12-19).** All 50 node ids have
  descriptors. Seven nodes take no properties by design (`event.onDeath`,
  `event.onDoubleClick`, `event.onDamaged`, `event.onSpellDamaged`,
  `event.onGaveMelee`, `item.equip`, `flow.foreach`) and still reject any prop.
  `ability.summonUndead` declares the `ability.summonAdds` fields, the six
  shared vocabularies are filled into the descriptors by
  `NodeContentSource.FillVocabulary` (so choice values and table cells are
  checked), `PrototypeApi.ValidateNodeProperties` also resolves item and
  creature type names, and `NodeRegistry.ValidateNode` reports an undeclared
  property as an `Error` instead of a warning. The page's `NODE_VOCAB` copy
  must stay in step with the server lists. Not yet built or tested when this
  entry was written.
- `Spawns/all_spawns.json` (11.1 MB, 6,540 nodes) is parsed at initialization.
  Startup cost was not measured. There is no file watcher: hand edits need
  `[JsonReload` (or `[ContentRegistry reload`); in-game and web edits refresh the
  index themselves.
- The capability view keys on `GetType().Name`, matching the existing capability
  API. Display names and descriptions still live in `PrototypeApi`.
- Regions contribute one descriptor each (hundreds of stock regions), so the
  descriptor count is dominated by them. That is the price of telling a typo
  apart from a region name.
- Dependants come from the graph only, so a reference no source extracts (an
  override naming a creature, for example) is invisible to delete protection.
  The fix for that is a source, not a text scan.
- Relationship classification is a table over today's field shapes. A source
  that writes a new field, or renames one, falls to `unknown` until
  `ContentRelations.Of` learns it — the price of deriving instead of storing.
- `TypeCatalog` is keyed by `Type.Name`, like `ScriptCompiler.FindTypeByName`. Two
  classes with the same short name in different namespaces resolve to whichever
  the assembly walk reaches first, exactly as they did before.
- The catalog's build cost is unmeasured. It is one assembly walk for `Mobile`
  and `Item` types, now paid inside `ContentRegistry.Rebuild()` — i.e. added to
  startup and to every `[ContentRegistry reload`, which previously did not
  enumerate the assemblies.
- Impact analysis reports the graph, not the world: a live creature holding a
  `PrototypeAttachment` is not an edge, so "who is using this right now" is still
  a separate question.
- Cycles are reported, not broken. Nothing consumes them yet.
- Live entities that carry `PrototypeAttachment`/`JsonSpawnerAttachment` are not
  indexed as dependants; the graph covers authored definitions and spawn nodes,
  not the world.
- `IKestrelRegistry` was deleted on 2026-12-09: it never had an implementer, and
  nothing read it. Node pages are still a hardcoded switch in `KestrelHost`.

## Build and test check (2026-12-19)

- Built with the shard stopped: `dotnet build NexusUO.sln -v q` -> 0 warnings, 0 errors.
- Full `dotnet test Server.Tests/Server.Tests.csproj --no-build` -> 283 passed, 0 failed, 0 skipped.
- The 2026-12-19 notes above were written before this build. This check supersedes their "not yet built or tested" wording for the build and unit tests. The live shard was restarted on the new binaries. Runtime behaviour that this file does not record as seen was not run.
