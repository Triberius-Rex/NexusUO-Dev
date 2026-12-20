// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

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
        // The stock ToT minister greets a player who walks up and closes its
        // gumps when they walk away. Match that here: 3 tiles to greet and
        // open the turn-in list when there is something to hand in or spend,
        // 7 tiles to close. Double-click still works as a direct open.
        //
        public override void OnMovement(Mobile m, Point3D oldLocation)
        {
            if (m is not PlayerMobile player)
            {
                return;
            }

            int range = 3;

            if (player.Alive &&
                Math.Abs(Z - player.Z) < 16 &&
                InRange(player, range) &&
                !InRange(oldLocation, range))
            {
                EventCollection collection = EventEngine.LiveCollection(m_EventId);

                if (collection != null)
                {
                    int points = EventCollectionState.Get(player, m_EventId);

                    Greet(player, collection, points);

                    if (!player.HasGump(typeof(CollectionTurnInGump)) &&
                        !player.HasGump(typeof(CollectionRewardGump)) &&
                        !player.HasGump(typeof(CollectionPetGump)))
                    {
                        ArrayList buttons = CollectionTurnInGump.FindRedeemable(
                            player,
                            collection,
                            points);

                        if (buttons.Count > 0)
                        {
                            player.SendGump(
                                new CollectionTurnInGump(
                                    this,
                                    collection,
                                    buttons,
                                    points));
                        }
                    }
                }
            }

            int leaveRange = 7;

            if (!InRange(m, leaveRange) && InRange(oldLocation, leaveRange))
            {
                player.CloseGump(typeof(CollectionTurnInGump));
                player.CloseGump(typeof(CollectionRewardGump));
                player.CloseGump(typeof(CollectionPetGump));
            }
        }

        //
        // The spoken line on approach and after a turn-in with nothing left
        // to hand in. The stock minister says a progress line on approach;
        // this says the balance and the cheapest prize instead.
        //
        public void Greet(PlayerMobile player, EventCollection collection, int points)
        {
            int cheapest = collection.CheapestPrize;

            if (points > 0)
            {
                SayTo(
                    player,
                    $"You have {CollectionTurnInGump.PointsText(points)}. " +
                    (cheapest > 0
                        ? $"The cheapest prize is {cheapest}."
                        : "There is nothing to claim yet."));
            }
            else
            {
                SayTo(player, AskLine(collection, cheapest));
            }
        }

        //
        // One entry point for both the first click and the gump replies, so
        // the player always lands on the list of what they can hand in. The
        // list carries the balance, and a "Spend" tile appears once a prize is
        // affordable. Points are never spent by reaching a threshold.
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

            ArrayList buttons =
                CollectionTurnInGump.FindRedeemable(player, collection, points);

            if (buttons.Count > 0)
            {
                player.SendGump(
                    new CollectionTurnInGump(
                        this,
                        collection,
                        buttons,
                        points));

                return;
            }

            Greet(player, collection, points);
        }

        //
        // What the collector asks for, in one sentence: goods, pets, or both.
        // A pet-only event would otherwise say "bring me treasure" and leave
        // the player with nothing to bring.
        //
        private static string AskLine(EventCollection collection, int cheapest)
        {
            bool goods = collection.TurnInDrops.Any();

            string what = collection.HasPets
                ? (goods
                    ? $"Bring me {collection.ItemLabel} or a pet"
                    : "Bring me a pet")
                : $"Bring me {collection.ItemLabel}";

            return cheapest > 0
                ? $"{what} and I will give you points toward a prize. " +
                  $"The cheapest is {cheapest}."
                : $"{what} and I will take it.";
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
            ArrayList buttons,
            int points)
            : base(TitleFor(collection, points), buttons)
        {
            m_Collector = collector;
            m_Collection = collection;
        }

        //
        // The header. "Turn in: treasure" reads wrong on an event that takes
        // only pets, and "treasure" is the fallback label a collection with no
        // drops reports. The balance goes here because this list is where the
        // player keeps handing things in, and the counter is not visible
        // anywhere else while it is open.
        //
        private static string TitleFor(EventCollection collection, int points)
        {
            bool goods = collection.TurnInDrops.Any();

            string what = !goods
                ? (collection.HasPets ? "Hand me a pet" : "Turn in")
                : (collection.HasPets
                    ? "Hand in what you carry"
                    : "Turn in: " + collection.ItemLabel);

            return what + " - you have " + PointsText(points);
        }

        //
        // "1 point" or "5 points", in the places the player reads a total.
        //
        public static string PointsText(int points)
        {
            return points + " point" + (points == 1 ? string.Empty : "s");
        }

        public static ArrayList FindRedeemable(
            Mobile player,
            EventCollection collection,
            int points)
        {
            var buttons = new ArrayList();

            if (player == null || collection == null)
            {
                return buttons;
            }

            if (player.Backpack != null)
            {
                foreach (Item item in player.Backpack.Items)
                {
                    if (collection.IsTurnIn(item))
                    {
                        buttons.Add(new ItemTileButtonInfo(item));
                    }
                }
            }

            //
            // A donation event may also take pets. The tile is there whenever
            // the event has pet rows, even with none of the player's own
            // qualifying, so the offer is visible and the click can say why it
            // was refused.
            //
            if (collection.HasPets)
            {
                buttons.Add(
                    new CollectionPetButton(
                        player is PlayerMobile owner
                            ? FindPets(owner, collection).Count
                            : 0));
            }

            //
            // The way to the prize list, as a tile the player presses when
            // they want it. A player who reaches the cheapest prize keeps
            // their points and keeps handing things in; nothing opens on its
            // own and nothing is spent early.
            //
            int cheapest = collection.CheapestPrize;

            if (cheapest > 0 && points >= cheapest)
            {
                buttons.Add(new CollectionSpendButton(points));
            }

            return buttons;
        }

        //
        // The player's own followers that the event takes. AllFollowers is the
        // strict list: a stabled pet, a summon and another player's pet are
        // not in it, and the control check keeps a re-homed pet out of a gump
        // that was built before the transfer.
        //
        public static List<BaseCreature> FindPets(
            PlayerMobile player,
            EventCollection collection)
        {
            var pets = new List<BaseCreature>();

            if (player == null || collection == null)
            {
                return pets;
            }

            foreach (Mobile follower in player.AllFollowers)
            {
                if (follower is not BaseCreature pet ||
                    pet.Deleted ||
                    pet.Summoned ||
                    pet.ControlMaster != player)
                {
                    continue;
                }

                //
                // A pet under the player cannot be given: the exchange deletes
                // it, and deleting the mount leaves the rider in the air. It is
                // refused rather than dismounted for them, because a rider may
                // not be able to dismount where they stand.
                //
                if (player.Mount == pet)
                {
                    continue;
                }

                if (collection.PointsForPet(pet) > 0)
                {
                    pets.Add(pet);
                }
            }

            return pets;
        }

        public override void HandleButtonResponse(
            NetState sender,
            int adjustedButton,
            ImageTileButtonInfo buttonInfo)
        {
            if (sender.Mobile is not PlayerMobile player ||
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
            // The spend tile opens the prize list. It is a deliberate click,
            // so the list never replaces the turn-in tiles on its own.
            //
            if (buttonInfo is CollectionSpendButton)
            {
                int balance = EventCollectionState.Get(
                    player,
                    m_Collector.EventId);

                player.CloseGump(typeof(CollectionTurnInGump));
                player.SendGump(
                    new CollectionRewardGump(m_Collector, collection, balance));

                return;
            }

            //
            // The pet tile leads to its own list and a confirmation. Nothing
            // is taken from this gump on one click: a pet cannot be given
            // back.
            //
            if (buttonInfo is CollectionPetButton)
            {
                List<BaseCreature> pets = FindPets(player, collection);

                player.CloseGump(typeof(CollectionTurnInGump));

                if (pets.Count == 0)
                {
                    //
                    // A rider has a pet the event takes, and it is left off the
                    // list. Telling them they have none would be false, so the
                    // mounting is what the collector names.
                    //
                    if (player.Mount is BaseCreature mount &&
                        collection.PointsForPet(mount) > 0)
                    {
                        m_Collector.SayTo(
                            player,
                            "Get off that pet first. I do not take a pet while " +
                            "you ride it.");
                    }
                    else
                    {
                        m_Collector.SayTo(
                            player,
                            "You have no pet that I take. Bring one to me first.");
                    }

                    return;
                }

                player.SendGump(
                    new CollectionPetGump(m_Collector, collection, pets));

                return;
            }

            if (buttonInfo is not ItemTileButtonInfo info)
            {
                return;
            }

            Item item = info.Item;

            if (item == null ||
                item.Deleted ||
                !item.IsChildOf(player.Backpack))
            {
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

            EventEngine.RecordTurnIn(m_Collector.EventId, player, worth);

            m_Collector.SayTo(
                player,
                $"That is worth {worth} point{(worth == 1 ? string.Empty : "s")}. " +
                $"You have {points}.");

            ArrayList buttons = FindRedeemable(player, collection, points);

            player.CloseGump(typeof(CollectionTurnInGump));

            if (buttons.Count > 0)
            {
                player.SendGump(
                    new CollectionTurnInGump(
                        m_Collector,
                        collection,
                        buttons,
                        points));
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
    // The "Hand me a pet" tile in the turn-in gump.
    //
    public class CollectionPetButton : ImageTileButtonInfo
    {
        public CollectionPetButton(int available)
            : base(
                  0x0EED,
                  0x481,
                  available > 0
                      ? $"Hand me a pet ({available} to give)"
                      : "Hand me a pet")
        {
        }
    }

    //
    // The "Spend N points" tile in the turn-in gump. It carries the balance
    // it was built with so the label reads as a total, not a price.
    //
    public class CollectionSpendButton : ImageTileButtonInfo
    {
        public int Points { get; }

        public CollectionSpendButton(int points)
            : base(
                  0x0EED,
                  0x0021,
                  $"Spend {CollectionTurnInGump.PointsText(points)}")
        {
            Points = points;
        }
    }

    //
    // One pet the player can give, with what it pays.
    //
    public class CollectionPetChoiceButton : ImageTileButtonInfo
    {
        public Mobile Pet { get; }

        public CollectionPetChoiceButton(Mobile pet, TextDefinition label)
            : base(0x0EED, 0x481, label)
        {
            Pet = pet;
        }
    }

    //
    // The player's own pets that the event takes, one tile each.
    //
    // Handing a pet in deletes it for good, so this gump only asks which one;
    // a confirmation carries the actual exchange. The list is built when the
    // gump opens and checked again on both replies.
    //
    public class CollectionPetGump : BaseImageTileButtonsGump
    {
        private readonly EventCollector m_Collector;

        public CollectionPetGump(
            EventCollector collector,
            EventCollection collection,
            List<BaseCreature> pets)
            : base("Hand me a pet: choose one", BuildButtons(collection, pets))
        {
            m_Collector = collector;
        }

        private static ImageTileButtonInfo[] BuildButtons(
            EventCollection collection,
            List<BaseCreature> pets)
        {
            var buttons = new List<ImageTileButtonInfo>();

            foreach (BaseCreature pet in pets)
            {
                int points = Math.Max(1, collection.PointsForPet(pet));

                buttons.Add(
                    new CollectionPetChoiceButton(
                        pet,
                        $"{SafeName(pet)} ({points} pts)"));
            }

            return buttons.ToArray();
        }

        //
        // A pet's name is text the player can set, and both the tile label and
        // the confirmation body are added to the gump as HTML. Angle brackets
        // are dropped so a name cannot break the layout.
        //
        private static string SafeName(BaseCreature pet)
        {
            string name = string.IsNullOrWhiteSpace(pet.Name)
                ? pet.GetType().Name
                : pet.Name;

            return name.Replace('<', ' ').Replace('>', ' ').Trim();
        }

        public override void HandleButtonResponse(
            NetState sender,
            int adjustedButton,
            ImageTileButtonInfo buttonInfo)
        {
            PlayerMobile player = sender.Mobile as PlayerMobile;

            if (player == null ||
                buttonInfo is not CollectionPetChoiceButton button ||
                !player.InRange(m_Collector.Location, 10))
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

            Mobile pet = button.Pet;

            if (!CanGive(player, pet, collection, out string refusal))
            {
                m_Collector.SayTo(player, refusal);

                return;
            }

            int worth = Math.Max(1, collection.PointsForPet(pet));

            string name = pet is BaseCreature creature
                ? SafeName(creature)
                : "the pet";

            player.CloseGump(typeof(CollectionPetGump));

            player.SendGump(
                new ConfirmCallbackGump(
                    player,
                    "Hand me a pet",
                    $"You give {name} away for good. It " +
                    $"cannot be recovered, and you get {worth} " +
                    $"point{(worth == 1 ? string.Empty : "s")} for it.",
                    pet,
                    null,
                    Offer));
        }

        //
        // The confirmation reply. Everything is checked again: the pet can
        // be released, stabled, killed or transferred while the prompt is
        // open, and the run can end before the player answers.
        //
        private void Offer(Mobile from, object state)
        {
            if (from is not PlayerMobile player || state is not Mobile pet)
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

            if (!CanGive(player, pet, collection, out string refusal))
            {
                m_Collector.SayTo(player, refusal);

                return;
            }

            int worth = Math.Max(1, collection.PointsForPet(pet));

            pet.Delete();

            int points = EventCollectionState.Add(
                player,
                m_Collector.EventId,
                worth);

            EventEngine.RecordTurnIn(m_Collector.EventId, player, worth);

            m_Collector.SayTo(
                player,
                $"That pet is worth {worth} " +
                $"point{(worth == 1 ? string.Empty : "s")}. You have {points}.");

            //
            // Back to the turn-in list, not the prize list: the points are
            // saved and the player chooses when to spend them.
            //
            ArrayList buttons = CollectionTurnInGump.FindRedeemable(
                player,
                collection,
                points);

            if (buttons.Count > 0)
            {
                player.SendGump(
                    new CollectionTurnInGump(
                        m_Collector,
                        collection,
                        buttons,
                        points));
            }
        }

        //
        // Whether the pet can be taken right now, with the line to say when it
        // cannot. A rider is refused with its own line: the pet is theirs and
        // near, so the generic refusal would read as a bug to them.
        //
        private bool CanGive(
            PlayerMobile player,
            Mobile pet,
            EventCollection collection,
            out string refusal)
        {
            refusal = null;

            if (pet is not BaseCreature creature || creature.Deleted)
            {
                refusal = "That pet is gone.";
                return false;
            }

            if (creature.ControlMaster != player)
            {
                refusal = "That pet is not yours to give.";
                return false;
            }

            if (player.Mount == creature)
            {
                refusal = "Get off that pet first. I do not take a pet " +
                          "while you ride it.";
                return false;
            }

            if (!creature.InRange(m_Collector.Location, 10))
            {
                refusal = "Bring that pet closer to me first.";
                return false;
            }

            if (collection.PointsForPet(creature) <= 0)
            {
                refusal = "I do not take that kind of pet.";
                return false;
            }

            return true;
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
            EventCollection collection,
            int points)
            : base(
                   "Spend points - you have " +
                   CollectionTurnInGump.PointsText(points),
                   BuildButtons(collection))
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
                int price = Math.Max(1, prize.Points);

                //
                // The price only. The balance is in the title, so the list
                // stays a list of prizes and not a second set of totals the
                // player has to read on every row.
                //
                buttons.Add(
                    new CollectionRewardButton(
                        id,
                        prize.Points,
                        itemId,
                        hue,
                        $"{label} ({price} pts)"));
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

            int remaining = EventCollectionState.Get(
                player,
                m_Collector.EventId);

            m_Collector.SayTo(
                player,
                $"Take the {item.Name ?? button.DefinitionId}, and thank you. " +
                $"You have " + CollectionTurnInGump.PointsText(remaining) + " left.");

            player.CloseGump(typeof(CollectionRewardGump));

            if (collection.CheapestPrize > 0 &&
                remaining >= collection.CheapestPrize)
            {
                player.SendGump(
                    new CollectionRewardGump(m_Collector, collection, remaining));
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
                $"You have " + CollectionTurnInGump.PointsText(points) + ". " +
                $"The cheapest prize is {m_Collection.CheapestPrize}.");
        }
    }
}
