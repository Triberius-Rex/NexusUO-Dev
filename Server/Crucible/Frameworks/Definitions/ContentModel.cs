// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // What a piece of content is. A definition declares its kind; a
    // compiled type is classified when it is registered or resolved.
    //
    public enum ContentKind
    {
        Unknown = 0,
        Creature,
        Item,
        Quest,
        Event,
        Region,
        Spawn,
        Vendor,
        Capability,
        Node,
        Type
    }

    public enum ContentIssueSeverity
    {
        Warning,
        Error
    }

    //
    // One directed reference from a descriptor to the id it names.
    // Field is the document path it came from, so a report can point at
    // the exact place an author has to edit.
    //
    public sealed class ContentReference
    {
        public ContentReference(
            string id,
            ContentKind kind,
            string field,
            bool required)
        {
            Id = id ?? string.Empty;
            Kind = kind;
            Field = field ?? string.Empty;
            Required = required;
        }

        public string Id { get; }

        public ContentKind Kind { get; }

        public string Field { get; }

        public bool Required { get; }

        public override string ToString()
        {
            return Field + " -> " + Id;
        }
    }

    //
    // A registered piece of content. The registry does not own the
    // content itself: a definition still lives in Encyclopedia/, a
    // class still lives in an assembly, a spawn node still lives in
    // Spawns/all_spawns.json. This is the descriptor Crucible reasons
    // about.
    //
    public sealed class ContentDescriptor
    {
        public string Id { get; set; }

        public ContentKind Kind { get; set; }

        public string Name { get; set; }

        public string BaseType { get; set; }

        //
        // Where the descriptor came from: "definition", "spawn",
        // "class", "capability".
        //
        public string Origin { get; set; }

        public List<ContentReference> References { get; } =
            new List<ContentReference>();

        public Dictionary<string, string> Metadata { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool ContainsReference(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            foreach (ContentReference reference in References)
            {
                if (string.Equals(
                        reference.Id,
                        id,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public sealed class ContentIssue
    {
        public ContentIssue(
            ContentIssueSeverity severity,
            string code,
            string subject,
            string message)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            Subject = subject ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public ContentIssueSeverity Severity { get; }

        public string Code { get; }

        public string Subject { get; }

        public string Message { get; }

        public override string ToString()
        {
            return Severity + " " + Code + " [" + Subject + "] " + Message;
        }
    }
}
