// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // Read-only view of the capability registry.
    //
    // Capability data stays outside Crucible: SpecialAbility,
    // WeaponAbility and AreaEffect own their own registries, and the
    // provider that implements this interface lives beside them in the
    // script assembly. Crucible consumes the view so it can validate a
    // definition's capability ids without owning ability behaviour or
    // their persistence.
    //
    public interface ICapabilityLookup
    {
        bool Contains(string id);

        IEnumerable<string> Ids { get; }

        //
        // "special", "weapon" or "area"; empty when unknown.
        //
        string FamilyOf(string id);
    }
}
