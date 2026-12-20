// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // "What would break if this were deleted?" — the question the delete
    // paths ask before removing a document.
    //
    // The graph is the answer: every source that contributes a descriptor
    // also contributes its references, so a creature an event slays and a
    // quest an event offers are both edges.
    //
    // There is deliberately no document fallback. A text scan cannot tell
    // a real reference from the same words in a description, and a false
    // 409 on a legitimate delete is worse than an empty answer for an id
    // that no source understands.
    //
    public static class ContentDependencies
    {
        public static List<string> Dependants(string id)
        {
            var dependants = new List<string>();

            if (string.IsNullOrWhiteSpace(id))
            {
                return dependants;
            }

            foreach (string dependant in
                     ContentRegistry.Current.Graph.Dependants(id.Trim()))
            {
                if (!string.IsNullOrWhiteSpace(dependant))
                {
                    dependants.Add(dependant);
                }
            }

            return dependants;
        }
    }
}
