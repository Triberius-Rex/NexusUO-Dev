// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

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
            int seconds,
            bool consume = false)
            : base(itemType, name, amount, 0, seconds)
        {
            Timed = true;
            Consume = consume;
        }

        public bool Consume { get; private set; }

        public bool Consumed { get; set; }

        public bool HasItems(PlayerMobile owner)
        {
            return Count(owner) >= MaxProgress;
        }

        public static int CountItems(PlayerMobile owner, Type itemType)
        {
            if (owner == null || owner.Backpack == null || itemType == null)
            {
                return 0;
            }

            Item[] items = owner.Backpack.FindItemsByType(itemType, true);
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

        //
        // Two consuming objectives can name the same item. Check the total
        // needed per item type before any deletion, so the first objective
        // cannot take items the second one also needs.
        //
        public static bool CanConsumeAll(BaseQuest quest, PlayerMobile owner)
        {
            if (owner == null || owner.Backpack == null)
            {
                return CanConsumeAll(quest, (Func<Type, int>)null);
            }

            return CanConsumeAll(quest, type => CountItems(owner, type));
        }

        public static bool CanConsumeAll(BaseQuest quest, Func<Type, int> carried)
        {
            if (quest == null)
            {
                return false;
            }

            var needed = new Dictionary<Type, int>();

            for (int i = 0; i < quest.Objectives.Count; i++)
            {
                if (quest.Objectives[i] is ObtainTypeObjective obtain &&
                    obtain.Consume &&
                    !obtain.Consumed)
                {
                    if (obtain.Obtain == null)
                    {
                        return false;
                    }

                    needed.TryGetValue(obtain.Obtain, out int amount);
                    needed[obtain.Obtain] = amount + obtain.MaxProgress;
                }
            }

            if (needed.Count == 0)
            {
                return true;
            }

            if (carried == null)
            {
                return false;
            }

            foreach (KeyValuePair<Type, int> pair in needed)
            {
                if (carried(pair.Key) < pair.Value)
                {
                    return false;
                }
            }

            return true;
        }

        //
        // Removes exactly MaxProgress matching items from the backpack when
        // the document asks for them to be handed over. Ordinary items count
        // here, not only ones flagged as quest items. Nothing is removed when
        // the backpack does not hold enough.
        //
        public bool ConsumeItems(PlayerMobile owner)
        {
            if (!Consume || Consumed)
            {
                return true;
            }

            if (owner == null || owner.Backpack == null || Obtain == null)
            {
                return false;
            }

            if (Count(owner) < MaxProgress)
            {
                return false;
            }

            int left = MaxProgress;
            Item[] items = owner.Backpack.FindItemsByType(Obtain, true);

            for (int i = items.Length - 1; i >= 0 && left > 0; i--)
            {
                Item item = items[i];

                if (item == null || item.Deleted)
                {
                    continue;
                }

                if (item.Amount > left)
                {
                    item.Amount -= left;
                    left = 0;
                }
                else
                {
                    left -= item.Amount;
                    item.Delete();
                }
            }

            if (left == 0)
            {
                Consumed = true;
                return true;
            }

            return false;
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
            return CountItems(owner, Obtain);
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
