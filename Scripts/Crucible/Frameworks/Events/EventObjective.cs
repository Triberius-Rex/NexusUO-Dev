using System;
using System.Collections.Generic;

using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.XmlSpawner2;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // One condition an event run has to satisfy.
    //
    // A timeline with objectives is a run that can be won: the clock is
    // still the deadline, but the objectives are what the author actually
    // cares about, and the run ends the moment the last one is met.
    //
    // Two kinds, because they are the two a shard can answer with what it
    // already knows: a creature died, or a player stood somewhere. A
    // quest objective can also ask for items and deliveries, but those
    // need a receipt (a player handing something in) and an NPC to hand
    // it to, which is a different piece of machinery.
    //
    // The field names are the quest document's on purpose: an author who
    // has written a slay or visit objective already knows how to write
    // one of these, and the two editors ask for the same strings.
    //
    public sealed class EventObjective
    {
        public string Kind { get; set; } = "slay";

        // An Encyclopedia creature definition. A kill counts only when
        // the spawner's prototype attachment says it was built from this
        // definition, so "slay 1 Orcish Necromancer" cannot be satisfied
        // by any other creature on the same base type.
        public string DefinitionId { get; set; } = string.Empty;

        // A compiled creature class, for an objective that is happy with
        // every subclass.
        public string TypeName { get; set; } = string.Empty;

        // Display name; empty means "derive it from the target".
        public string Name { get; set; } = string.Empty;

        // A visit names a region or a point, never both.
        public string Region { get; set; } = string.Empty;

        // "x,y" or "x,y,map"; the map defaults to Felucca.
        public string Location { get; set; } = string.Empty;

        public int Radius { get; set; } = 4;

        public int Amount { get; set; } = 1;

        // A quest document id. A quest objective is counted from the quest
        // side-state store rather than from the player's quest log, because
        // a finished quest leaves the log and the completion record stays.
        public string Quest { get; set; } = string.Empty;

        // Derived values are cached on the objective instance. Definitions
        // are cached by file write time, so an edit produces a new object
        // and these caches cannot outlive the text they were read from.
        private bool _typeRead;
        private Type _type;

        private bool _positionRead;
        private bool _positionKnown;
        private Point3D _position;
        private Map _map;

        public bool IsSlay => Same(Kind, "slay");

        public bool IsVisit => Same(Kind, "visit");

        public bool IsQuest => Same(Kind, "quest");

        public Type TargetType
        {
            get
            {
                if (!_typeRead)
                {
                    _typeRead = true;

                    _type = string.IsNullOrWhiteSpace(TypeName)
                        ? null
                        : ScriptCompiler.FindTypeByName(TypeName.Trim());
                }

                return _type;
            }
        }

        //
        // The name the editor and the run log show. Derived rather than
        // required so a hand-written document does not have to repeat the
        // definition's display name.
        //
        public string Label
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Name))
                {
                    return Name.Trim();
                }

                if (IsQuest)
                {
                    return QuestLabel;
                }

                if (IsVisit)
                {
                    return string.IsNullOrWhiteSpace(Region)
                        ? "the place at " + Location
                        : Region.Trim();
                }

                return ResolveTargetName();
            }
        }

        public string Describe()
        {
            if (IsQuest)
            {
                return Amount > 1
                    ? $"finish '{QuestLabel}' ({Amount} players)"
                    : $"finish '{QuestLabel}'";
            }

            return IsVisit
                ? "travel to " + Label
                : $"slay {Amount} x {Label}";
        }

        //
        // The quest's display name, or its id prettified when the document
        // is missing or carries no name.
        //
        public string QuestLabel
        {
            get
            {
                QuestDefinition definition = QuestDefinitions.Load(Quest);

                return definition != null &&
                       !string.IsNullOrWhiteSpace(definition.Name)
                    ? definition.Name
                    : Prettify(Quest);
            }
        }

        //
        // A kill counts when the dead creature is not a tamed or summoned
        // copy and it matches the objective: the definition id stamped on
        // it, or the named class and its subclasses.
        //
        public bool Matches(Mobile killed)
        {
            if (!IsSlay || killed is not BaseCreature creature || creature.Controlled)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(DefinitionId))
            {
                var attachment = XmlAttach.FindAttachment(
                    creature,
                    typeof(PrototypeAttachment)) as PrototypeAttachment;

                return attachment != null &&
                       string.Equals(
                           attachment.DefinitionId,
                           DefinitionId.Trim(),
                           StringComparison.OrdinalIgnoreCase);
            }

            Type type = TargetType;

            return type != null && type.IsInstanceOfType(creature);
        }

        //
        // Arrival is checked against the player's map as well as the
        // distance, so a point in Felucca cannot be visited from Trammel.
        //
        public bool IsAt(Mobile mobile)
        {
            if (!IsVisit || mobile == null || mobile.Deleted)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(Region))
            {
                return mobile.Region != null &&
                       mobile.Region.IsPartOf(Region.Trim());
            }

            if (!TryPosition(out Point3D point, out Map map))
            {
                return false;
            }

            return mobile.Map == map &&
                   mobile.InRange(point, Math.Clamp(Radius, 1, 64));
        }

        public bool TryPosition(out Point3D point, out Map map)
        {
            if (!_positionRead)
            {
                _positionRead = true;

                _positionKnown = EventLocations.TryParse(
                    Location,
                    out _position,
                    out _map,
                    out _);
            }

            point = _position;
            map = _map;

            return _positionKnown;
        }

        private string ResolveTargetName()
        {
            if (!string.IsNullOrWhiteSpace(DefinitionId))
            {
                if (QuestDefinitions.TryResolveDefinition(
                        DefinitionId,
                        out string name,
                        out _,
                        out _) &&
                    !string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }

                return Prettify(DefinitionId);
            }

            Type type = TargetType;

            return type != null ? Prettify(type.Name) : Prettify(TypeName);
        }

        private static string Prettify(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string[] words = raw
                .Trim()
                .Replace('-', ' ')
                .Replace('_', ' ')
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < words.Length; i++)
            {
                words[i] = char.ToUpperInvariant(words[i][0]) +
                           words[i].Substring(1);
            }

            return string.Join(" ", words);
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(
                left ?? string.Empty,
                right ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    //
    // One kind of objective. Read by the validator, the runtime and
    // /api/events/catalog, the same way EventActionKind is read by the
    // step validator, the step runtime and the kind dropdown.
    //
    public sealed class EventObjectiveKind
    {
        public string Id { get; set; } = string.Empty;

        public string Label { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;

        // Needs a creature definition or a type.
        public bool NeedsTarget { get; set; }

        // Needs a region or a location (plus a radius).
        public bool NeedsPlace { get; set; }

        // Needs a quest document id.
        public bool NeedsQuest { get; set; }
    }

    public static class EventObjectiveKinds
    {
        public const int MaxObjectives = 8;

        private static readonly List<EventObjectiveKind> _all =
            new List<EventObjectiveKind>
            {
                new EventObjectiveKind
                {
                    Id = "slay",
                    Label = "Slay creatures",
                    Summary = "Met when players kill the amount of creatures " +
                              "built from the definition, or of the named " +
                              "class. A tamed or summoned copy does not count.",
                    NeedsTarget = true
                },
                new EventObjectiveKind
                {
                    Id = "visit",
                    Label = "Reach a place",
                    Summary = "Met when any online player stands in the named " +
                              "region, or within the radius of the point.",
                    NeedsPlace = true
                },
                new EventObjectiveKind
                {
                    Id = "quest",
                    Label = "Finish a quest",
                    Summary = "Met when the amount of online players have " +
                              "finished the named quest document. A player " +
                              "counts once, and a finished quest keeps " +
                              "counting after it leaves their quest log.",
                    NeedsQuest = true
                }
            };

        public static IReadOnlyList<EventObjectiveKind> All => _all;

        public static EventObjectiveKind Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            foreach (EventObjectiveKind kind in _all)
            {
                if (string.Equals(
                        kind.Id,
                        id.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return kind;
                }
            }

            return null;
        }
    }
}
