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
    // A DeliverObjective that can name an Encyclopedia definition.
    //
    // Stock DeliverObjective.Update only accepts a BaseVendor and matches
    // the recipient with Type.IsInstanceOfType, so "take the sealed writ to
    // the Seer" is impossible: the Seer is a BaseQuester, and a definition
    // built on a vendor class would satisfy a delivery meant for the plain
    // class. This subclass accepts any mobile, and when a definition id is
    // present it compares the PrototypeAttachment the spawner stamps on
    // definition-backed creatures.
    //
    // OnAccept still places the goods through the base class, and
    // QuestHelper.DeleteItems still cleans them up on resignation, because
    // Type() answers with the delivery item.
    //
    public sealed class DeliverDefinitionObjective : DeliverObjective
    {
        public DeliverDefinitionObjective(
            Type delivery,
            string deliveryName,
            int amount,
            Type destination,
            string destinationDefinition,
            string destName,
            int seconds)
            : base(delivery, deliveryName, amount, destination, destName, seconds)
        {
            DestinationDefinition = destinationDefinition ?? string.Empty;
        }

        public string DestinationDefinition { get; private set; }

        public override bool Update(object obj)
        {
            if (Delivery == null || obj is not Mobile mobile)
            {
                return false;
            }

            if (!Matches(mobile))
            {
                return false;
            }

            if (Failed)
            {
                Quest.Owner.SendLocalizedMessage(1074813); // You have failed to complete your delivery.
                return false;
            }

            int carried = QuestHelper.CountQuestItems(Quest.Owner, Delivery);

            if (MaxProgress > carried)
            {
                Quest.Owner.SendLocalizedMessage(1074813); // You have failed to complete your delivery.
                Fail();
            }
            else
            {
                Complete();
            }

            return true;
        }

        private bool Matches(Mobile mobile)
        {
            if (DestinationDefinition.Length > 0)
            {
                var attachment = XmlAttach.FindAttachment(
                    mobile,
                    typeof(PrototypeAttachment)) as PrototypeAttachment;

                return attachment != null &&
                       string.Equals(
                           attachment.DefinitionId,
                           DestinationDefinition,
                           StringComparison.OrdinalIgnoreCase);
            }

            return Destination != null && Destination.IsInstanceOfType(mobile);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.WriteEncodedInt(0); // version

            writer.Write(DestinationDefinition);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadEncodedInt(); // version

            DestinationDefinition = reader.ReadString() ?? string.Empty;
        }
    }
}
