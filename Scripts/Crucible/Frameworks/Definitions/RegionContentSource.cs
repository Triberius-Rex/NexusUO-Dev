// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Definitions;

namespace Server.Crucible.Content
{
    //
    // Contributes the loaded regions to the content registry.
    //
    // A region is content an event or a quest can name (a visit, a
    // bordered place), but it is created by Region.Load rather than
    // authored in Encyclopedia/, so nothing indexed it. Without a
    // descriptor a region reference is indistinguishable from a typo:
    // both resolve to ContentKind.Unknown.
    //
    // Ids are prefixed "region:". Region names are free text from the
    // region files and can collide with a definition id, and the
    // registry is one case-insensitive dictionary.
    //
    public sealed class RegionContentSource : IContentSource
    {
        public const string Prefix = "region:";

        public string Name
        {
            get { return "regions"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Region region in Region.Regions)
            {
                if (region == null || string.IsNullOrWhiteSpace(region.Name))
                {
                    continue;
                }

                if (!seen.Add(region.Name))
                {
                    continue;
                }

                registry.Add(
                    new ContentDescriptor
                    {
                        Id = Prefix + region.Name.Trim(),
                        Kind = ContentKind.Region,
                        Name = region.Name.Trim(),
                        Origin = "region"
                    });
            }
        }
    }
}
