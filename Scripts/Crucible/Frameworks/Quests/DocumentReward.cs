// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Engines.Quests;
using Server.Items;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A class reward from a quest document that can also carry a hue and an
    // item name. BaseReward.CreateItem is the seam the stock path already
    // calls, so the decoration happens before BaseQuest.GiveRewards places
    // the item in the backpack, and compiled quests stay untouched.
    //
    public sealed class DocumentReward : BaseReward
    {
        private readonly int m_ItemHue;
        private readonly string m_ItemName;

        public DocumentReward(
            Type type,
            int amount,
            object name,
            int hue,
            string itemName)
            : base(type, Math.Max(1, amount), name)
        {
            m_ItemHue = hue;
            m_ItemName = (itemName ?? string.Empty).Trim();
            Hue = hue;
        }

        public int ItemHue => m_ItemHue;

        public string ItemName => m_ItemName;

        public override Item CreateItem()
        {
            Item item = base.CreateItem();

            Decorate(item, m_ItemHue, m_ItemName);
            return item;
        }

        public static void Decorate(Item item, int hue, string itemName)
        {
            if (item == null)
            {
                return;
            }

            if (hue > 0 && hue <= 0xFFFF)
            {
                item.Hue = hue;
            }

            if (!string.IsNullOrWhiteSpace(itemName))
            {
                item.Name = itemName.Trim();
            }
        }
    }
}
