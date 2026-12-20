// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Engines.Quests;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A quest giver whose quest list is data.
    //
    // It derives from BaseQuester rather than MondainQuester on purpose:
    // MondainQuester's contract is Type[] Quests plus QuestHelper.InProgress
    // matching q.QuesterType == quester.GetType(), which would make every
    // prototype quester the same quester. BaseQuester only asks for OnTalk,
    // so the offer/accept/in-progress/complete flow can key on definition id.
    //
    // Author one as a definition:
    //   { "kind": "creature", "id": "quest-giver", "name": "The Seer",
    //     "baseType": "PrototypeQuester",
    //     "overrides": { "QuestIds": "hunt-orcish-necromancers" } }
    //
    // QuestIds is a comma-separated list; the first offerable document wins.
    //
    public class PrototypeQuester : BaseQuester
    {
        private string m_QuestIds = string.Empty;

        [Constructable]
        public PrototypeQuester()
            : base("the quest giver")
        {
            SpeechHue = 0x3B2;
        }

        public PrototypeQuester(Serial serial)
            : base(serial)
        {
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public string QuestIds
        {
            get => m_QuestIds;
            set => m_QuestIds = value ?? string.Empty;
        }

        public override void OnTalk(PlayerMobile player, bool contextMenu)
        {
            if (player == null || !player.Alive)
            {
                return;
            }

            // A delivery addressed to this giver is answered before any
            // offer, the way a vendor handles one.
            if (PrototypeQuest.TryDeliver(player, this))
            {
                return;
            }

            List<string> ids = IdList();

            if (ids.Count == 0)
            {
                SayTo(player, false, "I have nothing for you at this time.");
                return;
            }

            PrototypeQuest active = FindActive(player, ids);

            if (active != null)
            {
                if (active.Completed)
                {
                    if (active.Complete == null &&
                        !QuestHelper.AnyRewards(active))
                    {
                        active.GiveRewards();
                    }
                    else
                    {
                        player.SendGump(
                            new MondainQuestGump(
                                active,
                                MondainQuestGump.Section.Complete,
                                false,
                                true));
                    }
                }
                else
                {
                    player.SendGump(
                        new MondainQuestGump(
                            active,
                            MondainQuestGump.Section.InProgress,
                            false));

                    active.InProgress();
                }

                return;
            }

            if (QuestHelper.QuestLimitReached(player))
            {
                return;
            }

            string locked = null;

            for (int i = 0; i < ids.Count; i++)
            {
                QuestDefinition definition = QuestDefinitions.Load(ids[i]);

                if (definition == null)
                {
                    continue;
                }

                if (!PrototypeQuestState.MeetsRequirements(player, definition))
                {
                    if (locked == null)
                    {
                        locked = definition.Name;
                    }

                    continue;
                }

                if (!PrototypeQuestState.CanOffer(
                        player,
                        definition,
                        out DateTime restartTime))
                {
                    if (restartTime != DateTime.MinValue)
                    {
                        SendDelay(player, restartTime);
                    }

                    continue;
                }

                var quest = new PrototypeQuest(definition)
                {
                    Owner = player,
                    Quester = this
                };

                player.CloseGump(typeof(MondainQuestGump));
                player.SendGump(new MondainQuestGump(quest));

                return;
            }

            if (locked != null)
            {
                SayTo(
                    player,
                    false,
                    "There is still work to finish before I can send you " +
                    $"after {locked}.");

                return;
            }

            Say(1080107); // I'm sorry, I have nothing for you at this time.
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from is PlayerMobile player && player.Alive)
            {
                OnTalk(player, false);
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.WriteEncodedInt(0); // version
            writer.Write(m_QuestIds ?? string.Empty);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadEncodedInt(); // version
            m_QuestIds = reader.ReadString() ?? string.Empty;
        }

        private List<string> IdList()
        {
            var ids = new List<string>();

            string[] parts = (m_QuestIds ?? string.Empty).Split(',');

            for (int i = 0; i < parts.Length; i++)
            {
                string id = parts[i].Trim().ToLowerInvariant();

                if (id.Length > 0 && !ids.Contains(id))
                {
                    ids.Add(id);
                }
            }

            return ids;
        }

        private PrototypeQuest FindActive(
            PlayerMobile player,
            List<string> ids)
        {
            List<BaseQuest> quests = player.Quests;

            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i] is PrototypeQuest quest &&
                    Contains(ids, quest.DefinitionId) &&
                    (quest.Quester == this || quest.Quester == null))
                {
                    return quest;
                }
            }

            return null;
        }

        private static bool Contains(List<string> ids, string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(
                        ids[i],
                        id,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void SendDelay(PlayerMobile player, DateTime restartTime)
        {
            if (restartTime == DateTime.MaxValue)
            {
                SayTo(player, false, "I have nothing more for you.");
                return;
            }

            TimeSpan left = restartTime - DateTime.UtcNow;

            if (left <= TimeSpan.Zero)
            {
                return;
            }

            if (left.TotalDays >= 1)
            {
                SayTo(
                    player,
                    false,
                    $"I cannot offer that again for about {(int)left.TotalDays} " +
                    "more days.");
            }
            else if (left.TotalHours >= 1)
            {
                SayTo(
                    player,
                    false,
                    $"I cannot offer that again for about {(int)left.TotalHours} " +
                    "more hours.");
            }
            else
            {
                SayTo(
                    player,
                    false,
                    "I cannot offer that again for about " +
                    $"{Math.Max(1, (int)left.TotalMinutes)} more minutes.");
            }
        }
    }
}
