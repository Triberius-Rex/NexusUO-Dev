// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.Quests;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A quest reward that is an encyclopedia item definition instead of a
    // compiled class.
    //
    // The stock reward path is type-keyed: BaseQuest.GiveRewards built
    // every reward with Activator.CreateInstance(reward.Type), so a
    // definition id could not be a reward at all. BaseReward.CreateItem is
    // the seam: the definition is built by the same DefinitionSpawner the
    // Prototyping Lab and the spawn engine use, which is what makes a
    // reward carry its authored overrides, capabilities and loot.
    //
    // The reward is stored in a quest save as "definition:<id>" so a quest
    // already in progress keeps its reward across a restart.
    //
    public sealed class DefinitionReward : BaseReward
    {
        public const string KeyPrefix = "definition:";

        private readonly string m_DefinitionId;
        private readonly int m_Hue;
        private readonly string m_ItemName;

        public DefinitionReward(
            string definitionId,
            int amount,
            object name,
            int hue = 0,
            string itemName = "")
            : base(null, Math.Max(1, amount), name)
        {
            m_DefinitionId = (definitionId ?? string.Empty).Trim();
            m_Hue = hue;
            m_ItemName = (itemName ?? string.Empty).Trim();
        }

        public string DefinitionId
        {
            get { return m_DefinitionId; }
        }

        public int ItemHue => m_Hue;

        public string ItemName => m_ItemName;

        //
        // No compiled type backs a definition, so the stock Type check would
        // report this reward as nothing to give and the completion gump would
        // skip the reward screen.
        //
        public override bool HasItem
        {
            get { return m_DefinitionId.Length > 0; }
        }

        public static bool TryParse(
            string key,
            out string definitionId)
        {
            definitionId = null;

            if (string.IsNullOrEmpty(key) ||
                !key.StartsWith(KeyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            definitionId = key.Substring(KeyPrefix.Length).Trim();

            return definitionId.Length > 0;
        }

        public override Item CreateItem()
        {
            if (!DefinitionSpawner.TryCreateDefinitionEntity(
                    m_DefinitionId,
                    out object entity,
                    out string error))
            {
                Console.WriteLine(
                    $"[Quest] Reward definition '{m_DefinitionId}' no " +
                    "longer exists; reward skipped.");

                return null;
            }

            if (entity is Item item)
            {
                DocumentReward.Decorate(item, m_Hue, m_ItemName);
                return item;
            }

            if (entity is Mobile mobile)
            {
                // Nothing placed it in the world; it must not linger.
                mobile.Delete();
            }

            Console.WriteLine(
                $"[Quest] Reward definition '{m_DefinitionId}' did not " +
                "build an item" +
                (string.IsNullOrEmpty(error) ? "." : ": " + error));

            return null;
        }
    }
}
