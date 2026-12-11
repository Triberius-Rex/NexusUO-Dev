using System;
using System.Collections;
using System.Collections.Generic;

using Server.Gumps;
using Server.Items;
using Server.Mobiles;
using Server.Network;

namespace Server.Crucible.Frameworks.Events
{
    //
    // The NPC a collection event places to take its tokens.
    //
    // It holds only the event id. Everything it does - which item it
    // takes, how many make a reward, what the rewards are - is read from
    // the document of the run that placed it, so the same class serves
    // every season and a document edit is the whole change. It is placed
    // by a "collector" step and removed with the rest of the run's
    // placements when the run stops or ends.
    //
    public class EventCollector : BaseVendor
    {
        private readonly List<SBInfo> m_SBInfos = new List<SBInfo>();

        private string m_EventId = string.Empty;

        public string EventId
        {
            get => m_EventId;
            set => m_EventId = value ?? string.Empty;
        }

        protected override List<SBInfo> SBInfos => m_SBInfos;

        public override bool IsActiveVendor => false;
        public override bool IsInvulnerable => true;
        public override bool DisallowAllMoves => true;
        public override bool ClickTitle => true;
        public override bool CanTeach => false;

        [Constructable]
        public EventCollector()
            : this(string.Empty)
        {
        }

        public EventCollector(string eventId)
            : base("the treasure collector")
        {
            m_EventId = eventId ?? string.Empty;

            Name = "the Treasure Collector";
            Female = false;
            Body = 0x190;
            Hue = 0x83EA;
        }

        public EventCollector(Serial serial)
            : base(serial)
        {
        }

        public override void InitSBInfo()
        {
        }

        public override void InitOutfit()
        {
            AddItem(new Backpack());
            AddItem(new Robe(0x48A));
            AddItem(new Sandals(0x485));
        }

        public override bool CanBeDamaged()
        {
            return false;
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from is not PlayerMobile player || !InRange(player, 5))
            {
                return;
            }

            Open(player);
        }

        //
        // One entry point for both the first click and the gump replies,
        // so the player always lands where their counter says they should
        // be: a reward when they have paid enough, otherwise the list of
        // tokens they can hand in.
        //
        public void Open(PlayerMobile player)
        {
            EventCollection collection = EventEngine.LiveCollection(m_EventId);

            if (collection == null)
            {
                SayTo(player, "The treasure hunt is not running.");
                return;
            }

            int points = EventCollectionState.Get(player, m_EventId);
            int cheapest = collection.CheapestPrize;

            if (cheapest > 0 && points >= cheapest)
            {
                player.SendGump(new CollectionRewardGump(this, collection));
                return;
            }

            ArrayList buttons = CollectionTurnInGump.FindRedeemable(player, collection);

            if (buttons.Count > 0)
            {
                player.SendGump(
                    new CollectionTurnInGump(this, collection, buttons));

                return;
            }

            if (points > 0)
            {
                SayTo(
                    player,
                    $"You have {points} point{(points == 1 ? string.Empty : "s")}. " +
                    (cheapest > 0
                        ? $"The cheapest prize is {cheapest}."
                        : "There is nothing to claim yet."));
            }
            else if (cheapest > 0)
            {
                SayTo(
                    player,
                    $"Bring me {collection.ItemLabel} and I will give you points " +
                    $"toward a prize. The cheapest is {cheapest}.");
            }
            else
            {
                SayTo(
                    player,
                    $"Bring me {collection.ItemLabel} and I will take them.");
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0);
            writer.Write(m_EventId ?? string.Empty);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt();

            m_EventId = reader.ReadString() ?? string.Empty;
        }
    }

    //
    // The tokens the player is carrying, one button each.
    //
    public class CollectionTurnInGump : BaseImageTileButtonsGump
    {
        private readonly EventCollector m_Collector;
        private readonly EventCollection m_Collection;

        public CollectionTurnInGump(
            EventCollector collector,
            EventCollection collection,
            ArrayList buttons)
            : base("Turn in: " + collection.ItemLabel, buttons)
        {
            m_Collector = collector;
            m_Collection = collection;
        }

        public static ArrayList FindRedeemable(
            Mobile player,
            EventCollection collection)
        {
            var buttons = new ArrayList();

            if (player == null ||
                player.Backpack == null ||
                collection == null)
            {
                return buttons;
            }

            foreach (Item item in player.Backpack.Items)
            {
                if (collection.IsTurnIn(item))
                {
                    buttons.Add(new ItemTileButtonInfo(item));
                }
            }

            return buttons;
        }

        public override void HandleButtonResponse(
            NetState sender,
            int adjustedButton,
            ImageTileButtonInfo buttonInfo)
        {
            PlayerMobile player = sender.Mobile as PlayerMobile;

            if (player == null || buttonInfo is not ItemTileButtonInfo info)
            {
                return;
            }

            Item item = info.Item;

            if (item == null ||
                item.Deleted ||
                !item.IsChildOf(player.Backpack) ||
                !player.InRange(m_Collector.Location, 7))
            {
                return;
            }

            EventCollection collection =
                EventEngine.LiveCollection(m_Collector.EventId);

            if (collection == null)
            {
                m_Collector.SayTo(
                    player,
                    "The collection has closed. I can no longer take those.");

                return;
            }

            //
            // Read the value before the item goes: a definition token is
            // recognised by the attachment on the item.
            //
            int worth = Math.Max(1, collection.PointsFor(item));

            item.Delete();

            int points = EventCollectionState.Add(
                player,
                m_Collector.EventId,
                worth);

            int cheapest = collection.CheapestPrize;

            m_Collector.SayTo(
                player,
                $"That is worth {worth} point{(worth == 1 ? string.Empty : "s")}. " +
                $"You have {points}.");

            if (cheapest > 0 && points >= cheapest)
            {
                player.CloseGump(typeof(CollectionTurnInGump));
                player.SendGump(new CollectionRewardGump(m_Collector, collection));

                return;
            }

            ArrayList buttons = FindRedeemable(player, collection);

            player.CloseGump(typeof(CollectionTurnInGump));

            if (buttons.Count > 0)
            {
                player.SendGump(
                    new CollectionTurnInGump(m_Collector, collection, buttons));
            }
        }

        public override void HandleCancel(NetState sender)
        {
            if (sender.Mobile is not PlayerMobile player)
            {
                return;
            }

            int points = EventCollectionState.Get(
                player,
                m_Collector.EventId);

            m_Collector.SayTo(
                player,
                $"You have {points} point{(points == 1 ? string.Empty : "s")}.");
        }
    }

    //
    // One reward per button, built through the definition factory so the
    // reward is the authored item rather than a bare class.
    //
    public class CollectionRewardButton : ImageTileButtonInfo
    {
        public string DefinitionId { get; }

        public int Points { get; }

        public CollectionRewardButton(
            string definitionId,
            int points,
            int itemId,
            int hue,
            TextDefinition label)
            : base(itemId, hue, label)
        {
            DefinitionId = definitionId;
            Points = Math.Max(1, points);
        }
    }

    public class CollectionRewardGump : BaseImageTileButtonsGump
    {
        private readonly EventCollector m_Collector;
        private readonly EventCollection m_Collection;

        public CollectionRewardGump(
            EventCollector collector,
            EventCollection collection)
            : base("Choose a reward", BuildButtons(collection))
        {
            m_Collector = collector;
            m_Collection = collection;
        }

        //
        // The icon and label come from building the reward once and
        // throwing it away: the document is the only description of the
        // item there is, and a tile button needs a picture before the
        // item exists in the world.
        //
        private static ImageTileButtonInfo[] BuildButtons(
            EventCollection collection)
        {
            var buttons = new List<CollectionRewardButton>();

            foreach (EventPrize prize in collection.RewardOptions)
            {
                string id = (prize.Item ?? string.Empty).Trim();

                if (id.Length == 0)
                {
                    continue;
                }

                int itemId = 0x0EED;
                int hue = 0;
                string name = EventCollection.DisplayName(id);

                if (EventCollection.TryCreateItem(id, out Item preview, out _))
                {
                    itemId = preview.ItemID;
                    hue = preview.Hue;

                    if (!string.IsNullOrWhiteSpace(preview.Name))
                    {
                        name = preview.Name;
                    }

                    preview.Delete();
                }

                string label = string.IsNullOrWhiteSpace(name) ? id : name;

                buttons.Add(
                    new CollectionRewardButton(
                        id,
                        prize.Points,
                        itemId,
                        hue,
                        $"{label} ({prize.Points} pts)"));
            }

            return buttons.ToArray();
        }

        public override void HandleButtonResponse(
            NetState sender,
            int adjustedButton,
            ImageTileButtonInfo buttonInfo)
        {
            PlayerMobile player = sender.Mobile as PlayerMobile;

            if (player == null ||
                buttonInfo is not CollectionRewardButton button ||
                !player.InRange(m_Collector.Location, 7))
            {
                return;
            }

            EventCollection collection =
                EventEngine.LiveCollection(m_Collector.EventId);

            if (collection == null)
            {
                m_Collector.SayTo(player, "The collection has closed.");

                return;
            }

            int points = EventCollectionState.Get(
                player,
                m_Collector.EventId);

            if (points < button.Points)
            {
                m_Collector.SayTo(
                    player,
                    $"That prize costs {button.Points} points. " +
                    $"You have {points}.");

                return;
            }

            if (!EventCollection.TryCreateItem(
                    button.DefinitionId,
                    out Item item,
                    out _))
            {
                m_Collector.SayTo(player, "That reward could not be made.");

                return;
            }

            item.Amount = 1;

            if (!player.AddToBackpack(item))
            {
                item.Delete();

                m_Collector.SayTo(
                    player,
                    "You do not have room in your backpack for that.");

                return;
            }

            EventCollectionState.Spend(
                player,
                m_Collector.EventId,
                button.Points);

            m_Collector.SayTo(
                player,
                $"Take the {item.Name ?? button.DefinitionId}, and thank you.");

            int remaining = EventCollectionState.Get(
                player,
                m_Collector.EventId);

            if (collection.CheapestPrize > 0 &&
                remaining >= collection.CheapestPrize)
            {
                player.SendGump(new CollectionRewardGump(m_Collector, collection));
            }
        }

        public override void HandleCancel(NetState sender)
        {
            if (sender.Mobile is not PlayerMobile player)
            {
                return;
            }

            m_Collector.SayTo(
                player,
                $"Come back when you have more points. The cheapest prize " +
                $"is {m_Collection.CheapestPrize}.");
        }
    }
}
