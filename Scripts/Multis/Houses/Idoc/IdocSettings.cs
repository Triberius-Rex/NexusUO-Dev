using System;
using Server.Engines.VeteranRewards;
using Server.Items;

namespace Server.Multis
{
    /// <summary>
    /// Settings for the condemned-house collapse and the plot raffle, read from
    /// Config/Idoc.cfg. See Documentation/Engineering/idoc.md.
    /// </summary>
    public static class IdocSettings
    {
        public static bool Enabled => Config.Get("Idoc.Enabled", true);

        public static bool DeleteAccountBound => Config.Get("Idoc.Delete.AccountBound", true);
        public static bool DeleteHouseOnly => Config.Get("Idoc.Delete.HouseOnly", true);
        public static bool DeleteCommodityDeeds => Config.Get("Idoc.Delete.CommodityDeeds", true);
        public static bool DeleteStackable => Config.Get("Idoc.Delete.Stackable", true);
        public static bool DeleteGozaMats => Config.Get("Idoc.Delete.GozaMats", true);
        public static bool DeleteBankChecks => Config.Get("Idoc.Delete.BankChecks", true);
        public static bool DeleteHeavyItems => Config.Get("Idoc.Delete.HeavyItems", true);
        public static bool DeleteLinkedAttendants => Config.Get("Idoc.Delete.LinkedAttendants", true);
        public static bool DeleteVetRewards => Config.Get("Idoc.Delete.VetRewards", true);
        public static bool DeleteWaterContainers => Config.Get("Idoc.Delete.WaterContainers", true);

        public static int HeavyItemStones => Math.Max(1, Config.Get("Idoc.HeavyItemStones", 255));

        public static int BarrelHits => Math.Max(1, Config.Get("Idoc.BarrelHits", 300));
        public static int BarrelDamagePerHit => Math.Max(1, Config.Get("Idoc.BarrelDamagePerHit", 10));

        public static TimeSpan FenceTime => TimeSpan.FromHours(Math.Max(0.05, Config.Get("Idoc.FenceHours", 1.0)));

        /// <summary>
        /// How long a fence barrel stands before it can be broken.
        /// </summary>
        public static TimeSpan FenceArmDelay => TimeSpan.FromMinutes(Math.Max(0.0, Config.Get("Idoc.FenceArmMinutes", 1.0)));

        public static int MinRaffleHours => Math.Max(1, Config.Get("Idoc.Raffle.MinHours", 24));
        public static int MaxRaffleHours => Math.Max(MinRaffleHours, Config.Get("Idoc.Raffle.MaxHours", 48));
        public static int CloseMinutes => Math.Max(0, Config.Get("Idoc.Raffle.CloseMinutes", 30));
        public static int ClaimDays => Math.Max(0, Config.Get("Idoc.Raffle.ClaimDays", 3));
        public static int NoEntryHours => Math.Max(0, Config.Get("Idoc.Raffle.NoEntryHours", 24));

        public static int StartingTicketPrice => Math.Max(1, Config.Get("Idoc.Raffle.StartingTicketPrice", 5000));
        public static double TicketPriceMultiplier => Math.Max(1.0, Config.Get("Idoc.Raffle.TicketPriceMultiplier", 1.15));

        /// <summary>
        /// The price of the next ticket for an account that already bought
        /// <paramref name="ticketsBought"/> tickets in the open raffles.
        /// </summary>
        public static int NextTicketPrice(int ticketsBought)
        {
            return NextTicketPrice(StartingTicketPrice, TicketPriceMultiplier, ticketsBought);
        }

        /// <summary>
        /// The price rule, with the two config values passed in so a test can
        /// call it without the config file.
        /// </summary>
        public static int NextTicketPrice(int startingPrice, double multiplier, int ticketsBought)
        {
            double price = Math.Max(1, startingPrice) *
                           Math.Pow(Math.Max(1.0, multiplier), Math.Max(0, ticketsBought));

            if (double.IsNaN(price) || price >= int.MaxValue)
                return int.MaxValue;

            return Math.Max(1, (int)Math.Ceiling(price));
        }

        public static bool IsGozaMat(Item item)
        {
            return item is GozaMatEastAddon || item is GozaMatSouthAddon ||
                   item is GozaMatEastDeed || item is GozaMatSouthDeed;
        }

        public static bool IsVetReward(Item item)
        {
            return item is IRewardItem reward && reward.IsRewardItem;
        }

        public static bool IsAccountBound(Item item)
        {
            return item is FoundersCharacterToken token && token.IsAccountBound;
        }

        public static bool IsWaterContainer(Item item)
        {
            return item is BaseWaterContainer ||
                   item is WaterBarrel ||
                   item is BaseBeverage drink && drink.Content == BeverageType.Water;
        }

        public static bool IsHouseOnly(Item item)
        {
            return item is BaseAddon || item is BaseDoor || item is HouseSign ||
                   item is BaseHouse || item is HouseTeleporter;
        }

        /// <summary>
        /// True when the collapse removes this item instead of packing it into a
        /// barrel. The house structure itself is not listed here: it goes with
        /// the house.
        /// </summary>
        public static bool ShouldDelete(Item item)
        {
            if (item == null || item.Deleted)
                return false;

            if (item is IdocBarrel || item is IdocPlotLedger)
                return false;

            bool goza = IsGozaMat(item);

            if (DeleteGozaMats && goza)
                return true;

            if (DeleteAccountBound && IsAccountBound(item))
                return true;

            if (DeleteCommodityDeeds && item is CommodityDeed)
                return true;

            if (DeleteBankChecks && item is BankCheck)
                return true;

            if (DeleteVetRewards && IsVetReward(item))
                return true;

            if (DeleteHeavyItems && item.Weight >= HeavyItemStones)
                return true;

            if (DeleteWaterContainers && IsWaterContainer(item) && item.Weight >= HeavyItemStones)
                return true;

            if (DeleteHouseOnly && !goza && IsHouseOnly(item))
                return true;

            if (DeleteStackable && item.Stackable)
                return true;

            return false;
        }
    }
}
