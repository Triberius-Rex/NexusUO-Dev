using System;

using Server.Engines.Quests;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // An ObtainObjective that counts what the player is actually carrying.
    //
    // Stock ObtainObjective only advances from QuestHelper.CheckItem, which
    // runs when the player toggles quest-item status on an item or crafts
    // one. Nothing in the pickup path calls it, so "bring me ten logs"
    // would sit at zero until the player found a context menu entry. This
    // subclass recounts the backpack on the quest slice instead, which is
    // also self-correcting: dropping or banking the items takes progress
    // back off again.
    //
    // Timed is set for the same reason as in VisitObjective - it is what
    // makes BaseQuest.HasTimer() true, so the slice runs.
    //
    public sealed class ObtainTypeObjective : ObtainObjective
    {
        public ObtainTypeObjective(
            Type itemType,
            string name,
            int amount,
            int seconds)
            : base(itemType, name, amount, 0, seconds)
        {
            Timed = true;
        }

        public override void UpdateTime()
        {
            if (Completed || Failed)
            {
                return;
            }

            PlayerMobile owner = Quest?.Owner;

            if (owner == null || owner.Backpack == null)
            {
                return;
            }

            int carried = Count(owner);

            if (carried != CurProgress)
            {
                CurProgress = Math.Min(carried, MaxProgress);
            }

            if (Completed)
            {
                return;
            }

            if (Seconds > 0)
            {
                Seconds -= 1;

                if (Seconds == 0)
                {
                    Fail();
                }
            }
        }

        private int Count(PlayerMobile owner)
        {
            if (Obtain == null)
            {
                return 0;
            }

            Item[] items = owner.Backpack.FindItemsByType(Obtain, true);
            int total = 0;

            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null && !items[i].Deleted)
                {
                    total += items[i].Amount;
                }
            }

            return total;
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.WriteEncodedInt(0); // version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadEncodedInt(); // version

            Timed = true;
        }
    }
}
