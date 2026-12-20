// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using Server.Crucible.Definitions;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Content
{
    //
    // Read-only index over the ability registries that already exist.
    //
    // This lives in the script assembly, beside the systems that own the
    // abilities, because capability data is not Crucible's to store:
    // SpecialAbility, WeaponAbility and AreaEffect keep their own arrays
    // and their own persistence. Crucible only receives this view so it
    // can answer "does this capability id exist?".
    //
    public sealed class CapabilityRegistry : ICapabilityLookup
    {
        private readonly Dictionary<string, string> _families =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<string> Ids
        {
            get { return _families.Keys; }
        }

        public CapabilityRegistry Load()
        {
            Add(SpecialAbility.Abilities, "special");
            Add(WeaponAbility.Abilities, "weapon");
            Add(AreaEffect.Effects, "area");

            return this;
        }

        public bool Contains(string id)
        {
            return !string.IsNullOrWhiteSpace(id) &&
                   _families.ContainsKey(id);
        }

        public string FamilyOf(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return string.Empty;
            }

            return _families.TryGetValue(id, out string family)
                ? family
                : string.Empty;
        }

        private void Add(IEnumerable<object> entries, string family)
        {
            if (entries == null)
            {
                return;
            }

            foreach (object entry in entries)
            {
                if (entry != null)
                {
                    Add(entry.GetType().Name, family);
                }
            }
        }

        private void Add(string id, string family)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                _families[id] = family;
            }
        }
    }

    public sealed class CapabilityContentSource : IContentSource
    {
        public string Name
        {
            get { return "capabilities"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            registry.SetCapabilities(new CapabilityRegistry().Load());
        }
    }
}
