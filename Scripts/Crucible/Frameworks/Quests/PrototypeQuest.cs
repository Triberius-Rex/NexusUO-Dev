// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.Quests;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A quest built from an Encyclopedia document instead of a class.
    //
    // The stock contract is type-keyed in ways a single data-driven class
    // cannot satisfy: QuestHelper.CanOffer / GetRestartInfo / CheckDoneOnce
    // compare GetType(), DoneQuests stores a Type, and QuestReader.Construct
    // calls Activator.CreateInstance(type) and then BaseQuest.Deserialize,
    // which walks the objective list. A definition id therefore cannot be
    // read from BaseQuest's stream in time to rebuild the objectives.
    //
    // This class sidesteps all of it:
    //   - it overrides Serialize/Deserialize wholesale, writing the
    //     definition id and each objective's own fields, so a running quest
    //     is self-contained and does not need the encyclopedia at load;
    //   - it keeps restart/done-once history in PrototypeQuestState, keyed
    //     by definition id, instead of PlayerMobile.DoneQuests;
    //   - PrototypeQuester does its own offer check, so QuestHelper's
    //     type-based CanOffer is never asked about a prototype quest.
    //
    // Live instances are snapshots: editing a document changes future
    // quests, not ones already accepted or running.
    //
    // Chains are links between documents. Requires names steps that must be
    // completed before the giver will offer this one; Next names the step
    // offered as soon as this one is rewarded. Both are stored on the
    // running quest, so a chain taken from an older document still finishes
    // the way it was accepted.
    //
    public class PrototypeQuest : BaseQuest
    {
        private string m_DefinitionId = string.Empty;
        private string m_Title = string.Empty;
        private string m_Description = string.Empty;
        private string m_Refuse = string.Empty;
        private string m_InProgress = string.Empty;
        private string m_CompleteText = string.Empty;
        private string m_Chain = string.Empty;
        private string m_Next = string.Empty;
        private List<string> m_Requires = new List<string>();
        private int m_RestartSeconds;
        private bool m_DoneOnce;

        public PrototypeQuest()
        {
        }

        public PrototypeQuest(QuestDefinition definition)
        {
            Apply(definition);
        }

        public string DefinitionId => m_DefinitionId;

        public string ChainName => m_Chain;

        public string NextDefinitionId => m_Next;

        public List<string> Requires => m_Requires;

        public override object Title => m_Title;

        public override object Description => m_Description;

        public override object Refuse => m_Refuse;

        public override object Uncomplete => m_InProgress;

        public override object Complete => m_CompleteText;

        public override TimeSpan RestartDelay =>
            m_RestartSeconds < 0
                ? TimeSpan.MaxValue
                : TimeSpan.FromSeconds(m_RestartSeconds);

        public override bool DoneOnce => m_DoneOnce;

        //
        // BaseQuest.RemoveQuest would call QuestHelper.Delay(Owner,
        // GetType(), ...), which records typeof(PrototypeQuest) once and
        // then locks out every prototype quest on that character. Record
        // the definition id instead, through the side-state store.
        //
        public override void RemoveQuest(bool removeChain)
        {
            StopTimer();

            if (Owner != null && m_DefinitionId.Length > 0)
            {
                if (Completed)
                {
                    PrototypeQuestState.MarkFinished(
                        Owner,
                        m_DefinitionId,
                        RestartDelay,
                        m_DoneOnce,
                        true);
                }
                else if (RestartDelay == TimeSpan.MaxValue)
                {
                    PrototypeQuestState.MarkFinished(
                        Owner,
                        m_DefinitionId,
                        TimeSpan.MaxValue,
                        true,
                        false);
                }
            }

            //
            // A resignation leaves the ambush it sprang standing. The
            // guardians belong to the step, not to the world.
            //
            for (int i = 0; i < Objectives.Count; i++)
            {
                if (Objectives[i] is AmbushObjective ambush)
                {
                    ambush.RemoveSpawned();
                }
            }

            QuestHelper.RemoveAcceleratedSkillgain(Owner);

            if (Owner != null)
            {
                List<BaseQuest> quests = Owner.Quests;

                if (quests != null && quests.Contains(this))
                {
                    quests.Remove(this);
                }
            }
        }

        //
        // Rewards first (which removes the quest and records the
        // completion), then the next link in the chain.
        //
        public override void GiveRewards()
        {
            ConsumeObtainItems();

            base.GiveRewards();

            OfferNext();
        }

        //
        // Called from PlayerMobile.OnLocationChange and OnMapChange. A visit
        // completes and an ambush springs on the crossing itself; the
        // one-second slice stays as the fallback for timed objectives and
        // for a player who is already inside the area when the quest starts.
        //
        public static void OnPlayerMoved(PlayerMobile player)
        {
            if (player == null || player.Deleted ||
                MondainQuestData.QuestData == null)
            {
                return;
            }

            List<BaseQuest> quests = player.Quests;

            if (quests == null)
            {
                return;
            }

            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i] is PrototypeQuest quest)
                {
                    quest.CheckMovement(player);
                }
            }
        }

        private void CheckMovement(PlayerMobile owner)
        {
            for (int i = 0; i < Objectives.Count; i++)
            {
                BaseObjective objective = Objectives[i];

                if (objective.Completed || objective.Failed)
                {
                    continue;
                }

                if (objective is VisitObjective visit && visit.IsThere(owner))
                {
                    visit.Complete();
                }
                else if (objective is AmbushObjective ambush)
                {
                    ambush.TrySpring(owner);
                }
            }
        }

        private void ConsumeObtainItems()
        {
            PlayerMobile owner = Owner;

            if (owner == null ||
                !ObtainTypeObjective.CanConsumeAll(this, owner))
            {
                return;
            }

            for (int i = 0; i < Objectives.Count; i++)
            {
                if (Objectives[i] is ObtainTypeObjective obtain &&
                    obtain.Consume &&
                    !obtain.Consumed &&
                    obtain.Completed)
                {
                    obtain.ConsumeItems(owner);
                }
            }
        }

        //
        // Delivery to a mobile that is not a vendor.
        //
        // QuestHelper.DeliveryArrived is only reached from a vendor's talk
        // handler, so a delivery addressed to a quest giver would never be
        // checked. PrototypeQuester calls this first, and the result is the
        // same completion flow stock quests get.
        //
        public static bool TryDeliver(PlayerMobile player, Mobile recipient)
        {
            if (player == null || recipient == null)
            {
                return false;
            }

            List<BaseQuest> quests = player.Quests;

            for (int i = 0; i < quests.Count; i++)
            {
                if (quests[i] is not PrototypeQuest quest)
                {
                    continue;
                }

                for (int j = 0; j < quest.Objectives.Count; j++)
                {
                    if (quest.Objectives[j] is not DeliverDefinitionObjective deliver ||
                        deliver.Completed)
                    {
                        continue;
                    }

                    if (!deliver.Update(recipient))
                    {
                        continue;
                    }

                    if (quest.Completed)
                    {
                        player.SendLocalizedMessage(1046258, null, 0x23); // Your quest is complete.
                        player.PlaySound(quest.CompleteSound);

                        quest.OnCompleted();

                        player.SendGump(
                            new MondainQuestGump(
                                quest,
                                MondainQuestGump.Section.Complete,
                                false,
                                true));
                    }

                    return true;
                }
            }

            return false;
        }

        public override void Serialize(GenericWriter writer)
        {
            writer.WriteEncodedInt(3); // version

            writer.Write(m_DefinitionId ?? string.Empty);
            writer.Write(m_Title ?? string.Empty);
            writer.Write(m_Description ?? string.Empty);
            writer.Write(m_Refuse ?? string.Empty);
            writer.Write(m_InProgress ?? string.Empty);
            writer.Write(m_CompleteText ?? string.Empty);
            writer.Write(m_RestartSeconds);
            writer.Write(m_DoneOnce);

            writer.Write(m_Chain ?? string.Empty);
            writer.Write(m_Next ?? string.Empty);

            writer.WriteEncodedInt(m_Requires.Count);

            for (int i = 0; i < m_Requires.Count; i++)
            {
                writer.Write(m_Requires[i]);
            }

            writer.Write(Owner);
            writer.Write(QuesterType == null ? null : QuesterType.FullName);

            if (Quester is Mobile mobile)
            {
                writer.Write((byte)1);
                writer.Write(mobile);
            }
            else if (Quester is Item item)
            {
                writer.Write((byte)2);
                writer.Write(item);
            }
            else
            {
                writer.Write((byte)0);
            }

            writer.WriteEncodedInt(Objectives.Count);

            for (int i = 0; i < Objectives.Count; i++)
            {
                if (Objectives[i] is SlayDefinitionObjective definitionSlay)
                {
                    writer.Write((byte)1);
                    writer.Write(definitionSlay.DefinitionId ?? string.Empty);
                    writer.Write(definitionSlay.Name ?? string.Empty);
                    writer.WriteEncodedInt(definitionSlay.MaxProgress);
                    writer.WriteEncodedInt(definitionSlay.CurProgress);
                    writer.WriteEncodedInt(definitionSlay.Seconds);
                    writer.Write(definitionSlay.Region ?? string.Empty);
                    writer.WriteEncodedInt(definitionSlay.Label);
                }
                else if (Objectives[i] is SlayObjective slay)
                {
                    writer.Write((byte)2);
                    writer.Write(
                        slay.Creatures != null &&
                        slay.Creatures.Length > 0 &&
                        slay.Creatures[0] != null
                            ? slay.Creatures[0].FullName
                            : string.Empty);
                    writer.Write(slay.Name ?? string.Empty);
                    writer.WriteEncodedInt(slay.MaxProgress);
                    writer.WriteEncodedInt(slay.CurProgress);
                    writer.WriteEncodedInt(slay.Seconds);
                    writer.Write(slay.Region ?? string.Empty);
                    writer.WriteEncodedInt(slay.Label);
                }
                else if (Objectives[i] is ObtainObjective obtain)
                {
                    writer.Write((byte)3);
                    writer.Write(
                        obtain.Obtain == null ? string.Empty : obtain.Obtain.FullName);
                    writer.Write(obtain.Name ?? string.Empty);
                    writer.WriteEncodedInt(obtain.MaxProgress);
                    writer.WriteEncodedInt(obtain.CurProgress);
                    writer.WriteEncodedInt(obtain.Seconds);

                    if (obtain is ObtainTypeObjective prototypeObtain)
                    {
                        writer.Write(prototypeObtain.Consume);
                        writer.Write(prototypeObtain.Consumed);
                    }
                    else
                    {
                        writer.Write(false);
                        writer.Write(false);
                    }
                }
                else if (Objectives[i] is DeliverObjective deliver)
                {
                    writer.Write((byte)4);
                    writer.Write(
                        deliver.Delivery == null ? string.Empty : deliver.Delivery.FullName);
                    writer.Write(deliver.DeliveryName ?? string.Empty);
                    writer.WriteEncodedInt(deliver.MaxProgress);
                    writer.WriteEncodedInt(deliver.CurProgress);
                    writer.WriteEncodedInt(deliver.Seconds);
                    writer.Write(
                        deliver.Destination == null ? string.Empty : deliver.Destination.FullName);
                    writer.Write(
                        deliver is DeliverDefinitionObjective definition
                            ? definition.DestinationDefinition
                            : string.Empty);
                    writer.Write(deliver.DestName ?? string.Empty);
                }
                else if (Objectives[i] is VisitObjective visit)
                {
                    writer.Write((byte)5);
                    writer.Write(visit.Name ?? string.Empty);
                    writer.Write(visit.Region ?? string.Empty);
                    writer.Write(visit.Target);
                    writer.Write(visit.TargetMap);
                    writer.WriteEncodedInt(visit.Radius);
                    writer.WriteEncodedInt(visit.CurProgress);
                    writer.WriteEncodedInt(visit.Seconds);
                    writer.Write(visit.OnFoot);
                    writer.Write(visit.Night);
                }
                else if (Objectives[i] is AmbushObjective ambush)
                {
                    writer.Write((byte)6);
                    writer.Write(ambush.Name ?? string.Empty);
                    writer.Write(ambush.SiteRegion ?? string.Empty);
                    writer.Write(ambush.Target);
                    writer.Write(ambush.TargetMap);
                    writer.WriteEncodedInt(ambush.Radius);
                    writer.Write(ambush.DefinitionId ?? string.Empty);
                    writer.Write(ambush.TypeName ?? string.Empty);
                    writer.Write(ambush.Message ?? string.Empty);
                    writer.Write(ambush.Triggered);
                    writer.WriteEncodedInt(ambush.MaxProgress);
                    writer.WriteEncodedInt(ambush.CurProgress);
                    writer.WriteEncodedInt(ambush.Seconds);
                    writer.Write(ambush.SpawnAtPlayer);
                    writer.Write(ambush.Alone);
                    writer.WriteEncodedInt(ambush.Spawned.Count);

                    for (int s = 0; s < ambush.Spawned.Count; s++)
                    {
                        writer.Write(ambush.Spawned[s]);
                    }
                }
                else
                {
                    // No other objective type is buildable from a document
                    // today. Writing a kind keeps the stream aligned so a
                    // future kind can be skipped by an older build.
                    writer.Write((byte)0);
                }
            }

            writer.WriteEncodedInt(Rewards.Count);

            for (int i = 0; i < Rewards.Count; i++)
            {
                BaseReward reward = Rewards[i];

                writer.Write(
                    reward is DefinitionReward definitionReward
                        ? DefinitionReward.KeyPrefix +
                          definitionReward.DefinitionId
                        : reward.Type == null
                            ? string.Empty
                            : reward.Type.FullName);
                writer.WriteEncodedInt(Math.Max(1, reward.Amount));
                writer.Write(reward.Name as string ?? string.Empty);
                writer.WriteEncodedInt(Math.Max(0, reward.Hue));
                writer.Write(
                    reward is DocumentReward decorated
                        ? decorated.ItemName
                        : reward is DefinitionReward definitionDecorated
                            ? definitionDecorated.ItemName
                            : string.Empty);
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            int version = reader.ReadEncodedInt();

            m_DefinitionId = reader.ReadString() ?? string.Empty;
            m_Title = reader.ReadString() ?? string.Empty;
            m_Description = reader.ReadString() ?? string.Empty;
            m_Refuse = reader.ReadString() ?? string.Empty;
            m_InProgress = reader.ReadString() ?? string.Empty;
            m_CompleteText = reader.ReadString() ?? string.Empty;
            m_RestartSeconds = reader.ReadInt();
            m_DoneOnce = reader.ReadBool();

            m_Chain = string.Empty;
            m_Next = string.Empty;
            m_Requires = new List<string>();

            if (version >= 1)
            {
                m_Chain = reader.ReadString() ?? string.Empty;
                m_Next = reader.ReadString() ?? string.Empty;

                int requires = reader.ReadEncodedInt();

                for (int i = 0; i < requires; i++)
                {
                    string required = reader.ReadString();

                    if (!string.IsNullOrWhiteSpace(required))
                    {
                        m_Requires.Add(required);
                    }
                }
            }

            var owner = reader.ReadMobile() as PlayerMobile;

            if (owner != null)
            {
                Owner = owner;
            }

            string questerType = reader.ReadString();

            if (!string.IsNullOrEmpty(questerType))
            {
                QuesterType =
                    ScriptCompiler.FindTypeByFullName(questerType, false) ??
                    ScriptCompiler.FindTypeByName(questerType);
            }

            switch (reader.ReadByte())
            {
                case 1:
                    Quester = reader.ReadMobile();
                    break;

                case 2:
                    Quester = reader.ReadItem();
                    break;
            }

            int objectiveCount = reader.ReadEncodedInt();

            for (int i = 0; i < objectiveCount; i++)
            {
                byte kind = reader.ReadByte();

                if (kind == 1)
                {
                    string definitionId = reader.ReadString() ?? string.Empty;
                    string name = reader.ReadString() ?? string.Empty;
                    int max = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    string region = reader.ReadString();
                    int label = reader.ReadEncodedInt();

                    var objective = new SlayDefinitionObjective(
                        definitionId,
                        name,
                        max,
                        label,
                        string.IsNullOrWhiteSpace(region) ? null : region,
                        seconds);

                    AddObjective(objective);
                    objective.CurProgress = progress;
                }
                else if (kind == 2)
                {
                    string typeName = reader.ReadString() ?? string.Empty;
                    string name = reader.ReadString() ?? string.Empty;
                    int max = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    string region = reader.ReadString();
                    int label = reader.ReadEncodedInt();

                    Type type = Resolve(typeName);

                    if (type == null)
                    {
                        Console.WriteLine(
                            $"[Quest] '{m_DefinitionId}': objective type " +
                            $"'{typeName}' no longer resolves; skipping it.");

                        continue;
                    }

                    var objective = new SlayObjective(
                        new[] { type },
                        name,
                        max,
                        label,
                        string.IsNullOrWhiteSpace(region) ? null : region,
                        seconds);

                    AddObjective(objective);
                    objective.CurProgress = progress;
                }
                else if (kind == 3)
                {
                    string typeName = reader.ReadString() ?? string.Empty;
                    string name = reader.ReadString() ?? string.Empty;
                    int max = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    bool consume = version >= 2 && reader.ReadBool();
                    bool consumed = version >= 2 && reader.ReadBool();

                    Type type = Resolve(typeName);

                    if (type == null || !typeof(Item).IsAssignableFrom(type))
                    {
                        Console.WriteLine(
                            $"[Quest] '{m_DefinitionId}': obtain type " +
                            $"'{typeName}' no longer resolves; skipping it.");

                        continue;
                    }

                    var objective = new ObtainTypeObjective(
                        type,
                        name,
                        max,
                        seconds,
                        consume);

                    objective.Consumed = consumed;
                    AddObjective(objective);
                    objective.CurProgress = progress;
                }
                else if (kind == 4)
                {
                    string deliveryName = reader.ReadString() ?? string.Empty;
                    string name = reader.ReadString() ?? string.Empty;
                    int max = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    string destinationName = reader.ReadString() ?? string.Empty;
                    string destinationDefinition = reader.ReadString() ?? string.Empty;
                    string destName = reader.ReadString() ?? string.Empty;

                    Type delivery = Resolve(deliveryName);
                    Type destination = Resolve(destinationName);

                    if (delivery == null || !typeof(Item).IsAssignableFrom(delivery))
                    {
                        Console.WriteLine(
                            $"[Quest] '{m_DefinitionId}': delivery type " +
                            $"'{deliveryName}' no longer resolves; skipping it.");

                        continue;
                    }

                    var objective = new DeliverDefinitionObjective(
                        delivery,
                        name,
                        max,
                        destination,
                        destinationDefinition,
                        destName,
                        seconds);

                    AddObjective(objective);
                    objective.CurProgress = progress;
                }
                else if (kind == 5)
                {
                    string name = reader.ReadString() ?? string.Empty;
                    string region = reader.ReadString() ?? string.Empty;
                    Point3D target = reader.ReadPoint3D();
                    Map map = reader.ReadMap();
                    int radius = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    bool onFoot = version >= 3 && reader.ReadBool();
                    bool night = version >= 3 && reader.ReadBool();

                    var objective = new VisitObjective(
                        name,
                        region,
                        target,
                        map,
                        radius,
                        seconds,
                        onFoot,
                        night);

                    AddObjective(objective);
                    objective.CurProgress = progress;
                }
                else if (kind == 6)
                {
                    string name = reader.ReadString() ?? string.Empty;
                    string siteRegion = reader.ReadString() ?? string.Empty;
                    Point3D target = reader.ReadPoint3D();
                    Map map = reader.ReadMap();
                    int radius = reader.ReadEncodedInt();
                    string definitionId = reader.ReadString() ?? string.Empty;
                    string typeName = reader.ReadString() ?? string.Empty;
                    string message = reader.ReadString() ?? string.Empty;
                    bool triggered = reader.ReadBool();
                    int amount = reader.ReadEncodedInt();
                    int progress = reader.ReadEncodedInt();
                    int seconds = reader.ReadEncodedInt();
                    bool spawnAtPlayer = version >= 3 && reader.ReadBool();
                    bool alone = version >= 3 && reader.ReadBool();
                    int spawnedCount = reader.ReadEncodedInt();

                    var spawned = new List<int>(spawnedCount);

                    for (int s = 0; s < spawnedCount; s++)
                    {
                        spawned.Add(reader.ReadInt());
                    }

                    var objective = new AmbushObjective(
                        name,
                        siteRegion,
                        target,
                        map,
                        radius,
                        definitionId,
                        typeName,
                        Math.Max(1, amount),
                        message,
                        seconds,
                        spawnAtPlayer,
                        alone);

                    AddObjective(objective);
                    objective.CurProgress = progress;
                    objective.Restore(triggered, spawned);
                }
            }

            int rewardCount = reader.ReadEncodedInt();

            for (int i = 0; i < rewardCount; i++)
            {
                string typeName = reader.ReadString() ?? string.Empty;
                int amount = reader.ReadEncodedInt();
                string name = reader.ReadString();
                int hue = version >= 3 ? reader.ReadEncodedInt() : 0;
                string itemName = version >= 3
                    ? reader.ReadString() ?? string.Empty
                    : string.Empty;

                //
                // A definition reward is stored as "definition:<id>", so a
                // quest already running survives a restart with its reward
                // intact, the same way a class reward does.
                //
                if (DefinitionReward.TryParse(
                        typeName,
                        out string rewardDefinition))
                {
                    AddReward(
                        new DefinitionReward(
                            rewardDefinition,
                            Math.Max(1, amount),
                            string.IsNullOrWhiteSpace(name)
                                ? DefinitionSpawner.DefinitionName(
                                    rewardDefinition)
                                : name,
                            hue,
                            itemName));

                    continue;
                }

                Type type = Resolve(typeName);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    Console.WriteLine(
                        $"[Quest] '{m_DefinitionId}': reward type " +
                        $"'{typeName}' no longer resolves; skipping it.");

                    continue;
                }

                AddReward(
                    new DocumentReward(
                        type,
                        Math.Max(1, amount),
                        string.IsNullOrWhiteSpace(name) ? type.Name : name,
                        hue,
                        itemName));
            }

            // A document objective that polls (visit, obtain) needs the
            // slice running again after a restart; BaseQuest only starts it
            // in OnAccept.
            if (Owner != null && HasTimer())
            {
                StartTimer();
            }
        }

        private void Apply(QuestDefinition definition)
        {
            if (definition == null)
            {
                return;
            }

            m_DefinitionId = definition.Id;
            m_Title = definition.Title;
            m_Description = definition.Description;
            m_Chain = definition.Chain ?? string.Empty;
            m_Next = definition.Next ?? string.Empty;

            m_Requires = new List<string>(definition.Requires ?? new List<string>());

            m_Refuse = string.IsNullOrWhiteSpace(definition.RefuseMessage)
                ? "Very well. Another time, then."
                : definition.RefuseMessage;

            m_InProgress =
                string.IsNullOrWhiteSpace(definition.InProgressMessage)
                    ? "You still have work to do for me."
                    : definition.InProgressMessage;

            m_CompleteText =
                string.IsNullOrWhiteSpace(definition.CompleteMessage)
                    ? "You have done as I asked."
                    : definition.CompleteMessage;

            m_RestartSeconds = definition.RestartDelaySeconds;
            m_DoneOnce = definition.DoneOnce;

            for (int i = 0; i < definition.Objectives.Count; i++)
            {
                BaseObjective objective =
                    BuildObjective(definition.Objectives[i]);

                if (objective != null)
                {
                    AddObjective(objective);
                }
            }

            for (int i = 0; i < definition.Rewards.Count; i++)
            {
                BaseReward reward = BuildReward(definition.Rewards[i]);

                if (reward != null)
                {
                    AddReward(reward);
                }
            }
        }

        private static BaseObjective BuildObjective(
            QuestObjectiveDefinition definition)
        {
            if (!QuestDefinitions.IsSupportedKind(definition.Kind))
            {
                Console.WriteLine(
                    $"[Quest] Objective kind '{definition.Kind}' is not " +
                    "supported.");

                return null;
            }

            if (string.Equals(
                    definition.Kind,
                    "visit",
                    StringComparison.OrdinalIgnoreCase))
            {
                return BuildVisit(definition);
            }

            if (string.Equals(
                    definition.Kind,
                    "ambush",
                    StringComparison.OrdinalIgnoreCase))
            {
                return BuildAmbush(definition);
            }

            if (string.Equals(
                    definition.Kind,
                    "obtain",
                    StringComparison.OrdinalIgnoreCase))
            {
                Type itemType = ScriptCompiler.FindTypeByName(definition.TypeName);

                if (itemType == null || !typeof(Item).IsAssignableFrom(itemType))
                {
                    Console.WriteLine(
                        $"[Quest] Obtain type '{definition.TypeName}' does " +
                        "not resolve to an item; objective skipped.");

                    return null;
                }

                return new ObtainTypeObjective(
                    itemType,
                    definition.Name,
                    Math.Max(1, definition.Amount),
                    definition.Seconds,
                    definition.Consume);
            }

            if (string.Equals(
                    definition.Kind,
                    "deliver",
                    StringComparison.OrdinalIgnoreCase))
            {
                return BuildDeliver(definition);
            }

            string region = string.IsNullOrWhiteSpace(definition.Region)
                ? null
                : definition.Region;

            if (!string.IsNullOrWhiteSpace(definition.DefinitionId))
            {
                return new SlayDefinitionObjective(
                    definition.DefinitionId,
                    definition.Name,
                    definition.Amount,
                    definition.Label,
                    region,
                    definition.Seconds);
            }

            Type type = ScriptCompiler.FindTypeByName(definition.TypeName);

            if (type == null || !typeof(Mobile).IsAssignableFrom(type))
            {
                Console.WriteLine(
                    $"[Quest] Objective type '{definition.TypeName}' does " +
                    "not resolve to a mobile; objective skipped.");

                return null;
            }

            return new SlayObjective(
                new[] { type },
                definition.Name,
                definition.Amount,
                definition.Label,
                region,
                definition.Seconds);
        }

        private static BaseObjective BuildVisit(QuestObjectiveDefinition definition)
        {
            Point3D target = Point3D.Zero;
            Map map = Map.Felucca;

            if (!string.IsNullOrWhiteSpace(definition.Location) &&
                !QuestDefinitions.TryParseLocation(
                    definition.Location,
                    out target,
                    out map,
                    out string error))
            {
                Console.WriteLine(
                    $"[Quest] Visit '{definition.Name}' has a bad location: " +
                    error);

                return null;
            }

            return new VisitObjective(
                definition.Name,
                definition.Region,
                target,
                map,
                definition.Radius,
                definition.Seconds,
                definition.OnFoot,
                definition.Night);
        }

        //
        // The site is the arrival check; the definition is the guardian.
        // Either one missing is a document error the validator already
        // names, so this only has to refuse to build.
        //
        private static BaseObjective BuildAmbush(
            QuestObjectiveDefinition definition)
        {
            if (definition.DefinitionId.Length == 0 &&
                definition.TypeName.Length == 0)
            {
                Console.WriteLine(
                    $"[Quest] Ambush '{definition.Name}' names nothing to " +
                    "spawn; objective skipped.");

                return null;
            }

            Point3D target = Point3D.Zero;
            Map map = Map.Felucca;

            if (!string.IsNullOrWhiteSpace(definition.Location) &&
                !QuestDefinitions.TryParseLocation(
                    definition.Location,
                    out target,
                    out map,
                    out string error))
            {
                Console.WriteLine(
                    $"[Quest] Ambush '{definition.Name}' has a bad " +
                    $"location: {error}");

                return null;
            }

            return new AmbushObjective(
                definition.Name,
                definition.Region,
                target,
                map,
                definition.Radius,
                definition.DefinitionId,
                definition.TypeName,
                Math.Max(1, definition.Amount),
                definition.Message,
                definition.Seconds,
                definition.SpawnAtPlayer,
                definition.Alone);
        }

        private static BaseObjective BuildDeliver(
            QuestObjectiveDefinition definition)
        {
            Type delivery = ScriptCompiler.FindTypeByName(definition.TypeName);

            if (delivery == null || !typeof(Item).IsAssignableFrom(delivery))
            {
                Console.WriteLine(
                    $"[Quest] Delivery type '{definition.TypeName}' does not " +
                    "resolve to an item; objective skipped.");

                return null;
            }

            Type destination = null;

            if (definition.Destination.Length > 0)
            {
                destination = ScriptCompiler.FindTypeByName(definition.Destination);

                if (destination == null ||
                    !typeof(Mobile).IsAssignableFrom(destination))
                {
                    Console.WriteLine(
                        $"[Quest] Delivery destination " +
                        $"'{definition.Destination}' is not a mobile; " +
                        "objective skipped.");

                    return null;
                }
            }

            if (destination == null && definition.DestinationDefinition.Length == 0)
            {
                Console.WriteLine(
                    $"[Quest] Delivery '{definition.Name}' has no " +
                    "destination; objective skipped.");

                return null;
            }

            return new DeliverDefinitionObjective(
                delivery,
                definition.Name,
                Math.Max(1, definition.Amount),
                destination,
                definition.DestinationDefinition,
                string.IsNullOrWhiteSpace(definition.DestinationName)
                    ? definition.Destination
                    : definition.DestinationName,
                definition.Seconds);
        }

        private static BaseReward BuildReward(
            QuestRewardDefinition definition)
        {
            if (string.Equals(
                    definition.Kind,
                    "gold",
                    StringComparison.OrdinalIgnoreCase))
            {
                int amount = Math.Max(1, definition.Amount);

                return new DocumentReward(
                    typeof(Gold),
                    amount,
                    string.IsNullOrWhiteSpace(definition.Name)
                        ? $"{amount} gold coins"
                        : definition.Name,
                    definition.Hue,
                    string.Empty);
            }

            //
            // An item definition is built exactly as the encyclopedia
            // describes it - base type, overrides, loot and all - so a
            // reward can be an authored item and not only a class name.
            //
            if (DefinitionSpawner.TryFind(definition.TypeName, out string path))
            {
                if (!DefinitionSpawner.IsItemDefinition(path))
                {
                    Console.WriteLine(
                        $"[Quest] Reward definition '{definition.TypeName}' " +
                        "is not an item; reward skipped.");

                    return null;
                }

                return new DefinitionReward(
                    definition.TypeName.Trim().ToLowerInvariant(),
                    Math.Max(1, definition.Amount),
                    string.IsNullOrWhiteSpace(definition.Name)
                        ? DefinitionSpawner.DefinitionName(definition.TypeName)
                        : definition.Name,
                    definition.Hue,
                    definition.ItemName);
            }

            Type type = ScriptCompiler.FindTypeByName(definition.TypeName);

            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                Console.WriteLine(
                    $"[Quest] Reward type '{definition.TypeName}' does not " +
                    "resolve to an item; reward skipped.");

                return null;
            }

            return new DocumentReward(
                type,
                Math.Max(1, definition.Amount),
                string.IsNullOrWhiteSpace(definition.Name)
                    ? type.Name
                    : definition.Name,
                definition.Hue,
                definition.ItemName);
        }

        //
        // The next step is offered immediately, from the same giver, so a
        // chain reads as one conversation rather than a walk back to the
        // NPC. Everything the giver would have checked is checked here.
        //
        private void OfferNext()
        {
            if (string.IsNullOrWhiteSpace(m_Next) || Owner == null)
            {
                return;
            }

            if (Owner.Quests.Count >= 10)
            {
                Owner.SendLocalizedMessage(1075141); // You are too busy with other tasks at this time.
                return;
            }

            QuestDefinition definition = QuestDefinitions.Load(m_Next);

            if (definition == null)
            {
                Console.WriteLine(
                    $"[Quest] '{m_DefinitionId}': next quest '{m_Next}' " +
                    "could not be loaded.");

                return;
            }

            if (!PrototypeQuestState.MeetsRequirements(Owner, definition))
            {
                return;
            }

            if (!PrototypeQuestState.CanOffer(Owner, definition, out _))
            {
                return;
            }

            var quest = new PrototypeQuest(definition)
            {
                Owner = Owner
            };

            if (Quester != null)
            {
                quest.Quester = Quester;
            }

            Owner.CloseGump(typeof(MondainQuestGump));
            Owner.SendGump(new MondainQuestGump(quest));
        }

        private static Type Resolve(string typeName)
        {
            return string.IsNullOrEmpty(typeName)
                ? null
                : ScriptCompiler.FindTypeByFullName(typeName, false) ??
                  ScriptCompiler.FindTypeByName(typeName);
        }
    }
}
