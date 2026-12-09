using Server.Items;
using System;

namespace Server.Engines.UOStore
{
    public class StoreEntry
    {
        public Type ItemType { get; }
        public TextDefinition[] Name { get; }
        public int Tooltip { get; }
        public int GumpID { get; }
        public int ItemID { get; }
        public int Hue { get; }
        public int Price { get; }
        public StoreCategory Category { get; }
        public Func<Mobile, StoreEntry, Item> Constructor { get; }

        public int Cost => (int)Math.Ceiling(Price * Configuration.CostMultiplier);

        public StoreEntry(Type itemType, TextDefinition name, int tooltip, int itemID, int gumpID, int hue, int cost, StoreCategory cat, Func<Mobile, StoreEntry, Item> constructor = null)
            : this(itemType, new[] { name }, tooltip, itemID, gumpID, hue, cost, cat, constructor)
        { }

        public StoreEntry(Type itemType, TextDefinition[] name, int tooltip, int itemID, int gumpID, int hue, int cost, StoreCategory cat, Func<Mobile, StoreEntry, Item> constructor = null)
        {
            ItemType = itemType;
            Name = name;
            Tooltip = tooltip;
            ItemID = itemID;
            GumpID = gumpID;
            Hue = hue;
            Price = cost;
            Category = cat;
            Constructor = constructor;
        }

        public bool Construct(Mobile m, bool test = false)
        {
            Item item;

            try
            {
                item = Constructor != null
                    ? Constructor(m, this)
                    : Activator.CreateInstance(ItemType) as Item;
            }
            catch (Exception ex)
            {
                Utility.WriteConsoleColor(
                    ConsoleColor.Red,
                    $"[Ultima Store Error]: {ItemType.Name} threw while constructing: {ex.Message}");

                return false;
            }

            if (item != null)
            {
                if (item is IAccountRestricted restricted)
                {
                    restricted.Account = m.Account.Username;
                }

                if (m.Backpack == null || !m.Alive || !m.Backpack.TryDropItem(m, item, false))
                {
                    if (TryBankBox(m, item))
                    {
                        m.SendMessage(0x35, "Your backpack could not hold the item, so it was placed in your bank box.");
                    }
                    else
                    {
                        // Neither container can take the item. Nothing has been charged yet: the
                        // purchase is counted as failed, so TryPurchase deducts nothing for it.
                        item.Delete();

                        m.SendMessage(0x22, "There is no room in your backpack or your bank box. The purchase was cancelled and you were not charged.");

                        return false;
                    }
                }
                else if (item is IPromotionalToken token && token.ItemName != null)
                {
                    // A token has been placed in your backpack. Double-click it to redeem your ~1_PROMO~.
                    m.SendLocalizedMessage(1075248, token.ItemName.ToString());
                }
                else if (item.LabelNumber > 0 || item.Name != null)
                {
                    string name = item.LabelNumber > 0 ? "#" + item.LabelNumber : item.Name;

                    m.SendLocalizedMessage(1156844, name); // Your purchase of ~1_ITEM~ has been placed in your backpack.
                }
                else
                {
                    m.SendLocalizedMessage(1156843); // Your purchased item has been placed in your backpack.
                }

                if (test)
                {
                    item.Delete();
                }

                return true;
            }

            Utility.WriteConsoleColor(ConsoleColor.Red, $"[Ultima Store Warning]: {ItemType.Name} failed to construct.");

            return false;
        }

        private static bool TryBankBox(Mobile m, Item item)
        {
            BankBox bank = m.BankBox;

            // The bank box caps item count but not weight (BankBox.DefaultMaxWeight is 0), so this
            // still refuses once the 125 item slots are used.
            return bank != null && !bank.Deleted && bank.TryDropItem(m, item, false);
        }
    }
}
