// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.Quests;
using Server.Engines.XmlSpawner2;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A SlayObjective that targets an Encyclopedia definition.
    //
    // SlayObjective.IsObjective answers with Type.IsInstanceOfType, so an
    // objective for AncientLich counts every definition built on
    // AncientLich - an Orcish Necromancer and a plain Ancient Lich are the
    // same kill to it. This subclass reads the PrototypeAttachment the
    // spawner stamps on definition-backed creatures and compares the
    // definition id, so "kill 5 Orcish Necromancers" cannot be satisfied by
    // the base type.
    //
    public sealed class SlayDefinitionObjective : SlayObjective
    {
        public SlayDefinitionObjective(
            string definitionId,
            string name,
            int amount)
            : this(definitionId, name, amount, 0, null, 0)
        {
        }

        public SlayDefinitionObjective(
            string definitionId,
            string name,
            int amount,
            int label,
            string region,
            int seconds)
            : base(Array.Empty<Type>(), name, amount, label, region, seconds)
        {
            DefinitionId = definitionId ?? string.Empty;
        }

        public string DefinitionId { get; }

        public override bool IsObjective(Mobile mob)
        {
            if (DefinitionId.Length == 0 ||
                mob is not BaseCreature creature)
            {
                return false;
            }

            // A tamed or summoned copy of the target is not the quest's
            // target; stock SlayObjective makes the same check.
            if (creature.Controlled)
            {
                return false;
            }

            if (Region != null && !creature.Region.IsPartOf(Region))
            {
                return false;
            }

            var attachment = XmlAttach.FindAttachment(
                creature,
                typeof(PrototypeAttachment)) as PrototypeAttachment;

            return attachment != null &&
                   string.Equals(
                       attachment.DefinitionId,
                       DefinitionId,
                       StringComparison.OrdinalIgnoreCase);
        }
    }
}
