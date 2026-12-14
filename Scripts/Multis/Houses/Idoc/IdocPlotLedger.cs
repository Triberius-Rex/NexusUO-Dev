using System;
using System.Collections.Generic;
using Server.Accounting;
using Server.Gumps;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    public class IdocRaffleEntry
    {
        public string Account { get; set; }
        public string Character { get; set; }
        public int Tickets { get; set; }

        /// <summary>
        /// True once the account has its map of the plot. One map per account,
        /// however many tickets are bought.
        /// </summary>
        public bool MapGiven { get; set; }
    }

    /// <summary>
    /// The Plot Brokers Ledger at a collapsed plot. It runs the raffle, sells
    /// tickets, draws the winner and holds the claim. The graphic 0xB3FD is
    /// 44 by 149 pixels, impassable, partial hue, height 1 and weight 255.
    /// </summary>
    public class IdocPlotLedger : Item
    {
        public static List<IdocPlotLedger> All { get; } = new List<IdocPlotLedger>();

        private static bool m_ClockStarted;

        private Rectangle2D m_Plot;
        private Map m_Map;
        private string m_PreviousHouse = "a house";
        private DateTime m_EndsAt;
        private DateTime m_SignupCloses;
        private string m_Winner;
        private DateTime m_ClaimUntil;
        private bool m_Claimed;
        private int m_Number;
        private int m_TotalSpend;
        private DateTime m_FenceUntil;
        private List<IdocRaffleEntry> m_Entries = new List<IdocRaffleEntry>();

        private IdocPlotRegion m_Region;
        private bool m_RegionOn;
        private string m_RegionAccount;

        [CommandProperty(AccessLevel.GameMaster)]
        public Rectangle2D Plot => m_Plot;

        [CommandProperty(AccessLevel.GameMaster)]
        public string PreviousHouse => m_PreviousHouse;

        /// <summary>
        /// The moment the raffle draws. Writable so `[IdocDraw` and a GM with
        /// `[props` can end a running raffle at the next clock tick instead of
        /// waiting out the 24 to 48 hours the config asks for. The sign-ups are
        /// not moved with it: `SignupsOpen` also needs the raffle to be open, so
        /// buying stops at the new moment.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime EndsAt
        {
            get => m_EndsAt;
            set
            {
                m_EndsAt = value;

                UpdateHue();
            }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime SignupCloses => m_SignupCloses;

        [CommandProperty(AccessLevel.GameMaster)]
        public string Winner => m_Winner;

        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime ClaimUntil => m_ClaimUntil;

        [CommandProperty(AccessLevel.GameMaster)]
        public bool Claimed => m_Claimed;

        /// <summary>
        /// The raffle number the ledger shows as "Plot #".
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public int Number => m_Number;

        [CommandProperty(AccessLevel.GameMaster)]
        public int TotalSpend => m_TotalSpend;

        [CommandProperty(AccessLevel.GameMaster)]
        public int TotalParticipants => m_Entries.Count;

        /// <summary>
        /// The one word the ledger puts after "Status:".
        /// </summary>
        public string StatusText
        {
            get
            {
                if (m_Claimed)
                    return "CLAIMED";

                if (m_Winner != null)
                    return "CLAIM PENDING";

                if (!RaffleOpen)
                    return "CLOSED";

                return SignupsOpen ? "ACTIVE" : "SIGN-UPS CLOSED";
            }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public int TotalTickets
        {
            get
            {
                int total = 0;

                foreach (IdocRaffleEntry entry in m_Entries)
                    total += entry.Tickets;

                return total;
            }
        }

        public bool RaffleOpen => !m_Claimed && m_Winner == null && DateTime.UtcNow < m_EndsAt;
        public bool SignupsOpen => RaffleOpen && DateTime.UtcNow < m_SignupCloses;

        private Point3D Center
        {
            get
            {
                int x = m_Plot.X + m_Plot.Width / 2;
                int y = m_Plot.Y + m_Plot.Height / 2;

                return new Point3D(x, y, m_Map == null ? 0 : m_Map.GetAverageZ(x, y));
            }
        }

        [Constructable]
        public IdocPlotLedger()
            : base(0xB3FD)
        {
            Movable = false;
            Hue = TicketsOnSaleHue;
            Weight = 255.0;
            Name = LedgerName;

            All.Add(this);
        }

        public const string LedgerName = "Plot Broker's Ledger";

        /// <summary>
        /// The hue while tickets are sold.
        /// </summary>
        public const int TicketsOnSaleHue = 262;

        /// <summary>
        /// The hue from the moment sign-ups close.
        /// </summary>
        public const int TicketsClosedHue = 227;

        public IdocPlotLedger(Serial serial)
            : base(serial)
        {
        }

        public static IdocPlotLedger Create(Map map, Rectangle2D plot, string previousHouse)
        {
            IdocPlotLedger ledger = new IdocPlotLedger
            {
                m_Map = map,
                m_Plot = plot,
                m_PreviousHouse = previousHouse
            };

            int hours = Utility.RandomMinMax(IdocSettings.MinRaffleHours, IdocSettings.MaxRaffleHours);

            ledger.m_EndsAt = DateTime.UtcNow + TimeSpan.FromHours(hours);
            ledger.m_SignupCloses = ledger.m_EndsAt - TimeSpan.FromMinutes(IdocSettings.CloseMinutes);
            ledger.m_Number = NextNumber();
            ledger.m_FenceUntil = DateTime.UtcNow + IdocSettings.FenceTime;

            ledger.UpdateHue();
            ledger.MoveToWorld(ledger.Center, map);
            ledger.RegisterRegion(null);

            EnsureClock();

            return ledger;
        }

        private static void EnsureClock()
        {
            if (m_ClockStarted)
                return;

            m_ClockStarted = true;

            new IdocClock().Start();
        }

        private class IdocClock : Timer
        {
            public IdocClock()
                : base(TimeSpan.FromMinutes(1.0), TimeSpan.FromMinutes(1.0))
            {
            }

            protected override void OnTick()
            {
                foreach (IdocPlotLedger ledger in All.ToArray())
                    ledger.Tick();
            }
        }

        /// <summary>
        /// 262 while tickets are sold, 227 once they are not.
        /// </summary>
        private void UpdateHue()
        {
            int hue = SignupsOpen ? TicketsOnSaleHue : TicketsClosedHue;

            if (Hue != hue)
                Hue = hue;
        }

        public void Tick()
        {
            if (Deleted)
                return;

            UpdateHue();

            // A claimed ledger lives only until the next tick: `HandOver` puts
            // the plot under an `IdocPlotLock` and removes the ledger.
            if (m_Claimed)
            {
                HandOver();
                return;
            }

            if (m_Winner == null)
            {
                if (DateTime.UtcNow >= m_EndsAt)
                    Draw();

                return;
            }

            // The winner may place without using the ledger, so a house on the
            // plot ends the raffle and the ledger goes with it.
            if (HasHouse())
            {
                Release(string.Empty);
                return;
            }

            if (DateTime.UtcNow >= m_ClaimUntil)
                Release("The plot raffle winner did not claim the plot in time, so the plot opens for regular placement.");
        }

        private bool HasHouse()
        {
            return m_Map != null && m_Map != Map.Internal && BaseHouse.FindHouseAt(Center, m_Map, 16) != null;
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null)
                return;

            if (m_Claimed || m_Winner != null)
            {
                if (IsWinner(from))
                    Claim(from);
                else if (m_Claimed)
                    from.SendMessage("This plot belongs to another account.");
                else
                    from.SendMessage("The winner has been drawn. The plot waits for the winner to claim it.");

                return;
            }

            if (DateTime.UtcNow >= m_EndsAt)
            {
                from.SendMessage("Sign-ups are closed. The winner will be announced shortly.");
                return;
            }

            from.SendGump(new PlotBrokerGump(this, from));
        }

        public void Buy(Mobile from, int count)
        {
            if (from == null || from.Account == null || count <= 0)
                return;

            count = Math.Clamp(count, 1, 100);

            if (m_Claimed || DateTime.UtcNow >= m_EndsAt)
            {
                from.SendMessage("This raffle is closed.");
                return;
            }

            if (DateTime.UtcNow >= m_SignupCloses)
            {
                from.SendMessage("Sign-ups for this raffle are closed.");
                return;
            }

            if (BaseHouse.AtAccountHouseLimit(from))
            {
                from.SendMessage("You must be able to place a house to buy a raffle ticket.");
                return;
            }

            string account = from.Account.Username;
            int bought = TicketsBoughtBy(account);

            int[] prices = new int[count];
            int total = 0;

            for (int i = 0; i < count; i++)
            {
                prices[i] = IdocSettings.NextTicketPrice(bought + i);
                total += prices[i];
            }

            // All or nothing: the whole price leaves the bank before a single
            // ticket is granted, so a player is never charged for a purchase they
            // did not get, and the gold is not paid to anyone else. The banker's
            // message names the amount, so the sink is visible to the buyer.
            if (!from.Account.HasGoldBalance(total))
            {
                from.SendMessage($"Those tickets cost {total:#,0} gold in all. You do not have enough in your bank.");
                return;
            }

            if (!Banker.Withdraw(from, total, true))
                return;

            for (int i = 0; i < count; i++)
            {
                IdocRaffleEntry entry = AddTickets(account, from.Name);

                m_TotalSpend += prices[i];

                // One map per account, however many tickets it buys.
                if (!entry.MapGiven)
                {
                    entry.MapGiven = true;

                    GiveMap(from);

                    // cliloc 1165131: The house plot map has been placed in your backpack.
                    from.SendLocalizedMessage(1165131);
                }
            }
        }

        public void Claim(Mobile from)
        {
            if (from == null || !IsWinner(from))
                return;

            if (DateTime.UtcNow > m_ClaimUntil)
            {
                from.SendMessage("The claim period for this plot has ended.");
                return;
            }

            if (m_Claimed)
            {
                from.SendMessage($"You have already claimed this plot. Place your house here before {m_ClaimUntil:u}.");
                return;
            }

            m_Claimed = true;

            // cliloc 1165144: You have claimed this housing plot!
            from.SendLocalizedMessage(1165144);

            // The ledger removes itself, so the window cannot show the deadline:
            // the message carries the time that is left.
            from.SendMessage(
                $"The Plot Broker's Ledger has closed. Place your house on plot #{m_Number} within {DescribeRemaining(m_ClaimUntil)}, before {m_ClaimUntil:u}.");

            HandOver();
        }

        /// <summary>
        /// Hands the claimed plot to an `IdocPlotLock` and removes the ledger.
        /// The lock keeps the winner's region for the rest of `ClaimUntil`, so
        /// the plot stays closed to everyone else after the ledger is gone.
        /// </summary>
        private void HandOver()
        {
            if (!HasHouse())
                IdocPlotLock.Create(m_Map, m_Plot, m_Number, m_RegionAccount ?? m_Winner, m_ClaimUntil);

            Delete();
        }

        public int TicketsFor(string account)
        {
            foreach (IdocRaffleEntry entry in m_Entries)
            {
                if (Insensitive.Equals(entry.Account, account))
                    return entry.Tickets;
            }

            return 0;
        }

        /// <summary>
        /// Tickets this account bought in every raffle that is still open. The
        /// next ticket price grows with this number, so a plot's own ledger
        /// counts the account's tickets on other plots too.
        /// </summary>
        public static int TicketsBoughtBy(string account)
        {
            int total = 0;

            foreach (IdocPlotLedger ledger in All)
            {
                if (!ledger.Deleted)
                    total += ledger.TicketsFor(account);
            }

            return total;
        }

        public int PriceFor(Mobile from)
        {
            if (from == null || from.Account == null)
                return IdocSettings.StartingTicketPrice;

            return IdocSettings.NextTicketPrice(TicketsBoughtBy(from.Account.Username));
        }

        /// <summary>
        /// What <paramref name="count"/> tickets cost this account, the amount
        /// the confirmation window asks about.
        /// </summary>
        public int CostFor(Mobile from, int count)
        {
            int bought = from == null || from.Account == null
                ? 0
                : TicketsBoughtBy(from.Account.Username);

            int total = 0;

            for (int i = 0; i < count; i++)
                total += IdocSettings.NextTicketPrice(bought + i);

            return total;
        }

        /// <summary>
        /// The price of this account's most recent ticket, which is what the
        /// "Last:" row of the ledger shows.
        /// </summary>
        public int LastPriceFor(Mobile from)
        {
            if (from == null || from.Account == null)
                return IdocSettings.StartingTicketPrice;

            int tickets = TicketsBoughtBy(from.Account.Username);

            return IdocSettings.NextTicketPrice(tickets > 0 ? tickets - 1 : 0);
        }

        /// <summary>
        /// The next raffle number: one more than the highest ledger that exists.
        /// </summary>
        private static int NextNumber()
        {
            int number = 1;

            foreach (IdocPlotLedger ledger in All)
            {
                if (!ledger.Deleted && ledger.m_Number >= number)
                    number = ledger.m_Number + 1;
            }

            return number;
        }

        private IdocRaffleEntry AddTickets(string account, string character)
        {
            IdocRaffleEntry entry = null;

            foreach (IdocRaffleEntry check in m_Entries)
            {
                if (Insensitive.Equals(check.Account, account))
                {
                    entry = check;
                    break;
                }
            }

            if (entry == null)
            {
                entry = new IdocRaffleEntry { Account = account };
                m_Entries.Add(entry);
            }

            entry.Character = character;
            entry.Tickets++;

            return entry;
        }

        private void GiveMap(Mobile from)
        {
            MapItem map = new MapItem();

            map.SetDisplay(m_Plot.X - 200, m_Plot.Y - 200, m_Plot.X + 200, m_Plot.Y + 200, 300, 300);
            map.AddWorldPin(Center.X, Center.Y);
            map.Name = $"Map to House - {DescribePlot()}";
            map.LootType = LootType.Blessed;

            from.AddToBackpack(map);
        }

        private void Draw()
        {
            int total = TotalTickets;

            if (total <= 0)
            {
                Release(string.Empty);
                return;
            }

            int roll = Utility.Random(total);
            IdocRaffleEntry winner = null;

            foreach (IdocRaffleEntry entry in m_Entries)
            {
                if (roll < entry.Tickets)
                {
                    winner = entry;
                    break;
                }

                roll -= entry.Tickets;
            }

            if (winner == null)
            {
                Release(string.Empty);
                return;
            }

            m_Winner = winner.Account;
            m_ClaimUntil = DateTime.UtcNow + TimeSpan.FromDays(IdocSettings.ClaimDays);

            // The plot stays a no-housing area for everyone else, and from the
            // draw the winner's account may place for the claim window.
            RegisterRegion(m_Winner);

            /* cliloc 1165141: You have won the right to place a house at housing ~1_NAME~ at
             * ~2_LOC~ (~3_FACET~)! You have 3 days from the end of the plot winner
             * announcement to claim your plot or it will be lost. */
            NotifyLocalized(m_Winner, 1165141, $"{m_PreviousHouse}\t{DescribePlot()}\t{FacetName()}");

            // The cliloc says three days whatever the config asks for, so the
            // time that is left is sent as its own line.
            Notify(
                m_Winner,
                $"Claim plot #{m_Number} by using the Plot Broker's Ledger. You have {DescribeRemaining(m_ClaimUntil)} from now.");
        }

        private void Release(string reason)
        {
            string winner = m_Winner;

            UnregisterRegion();

            if (m_Map != null && m_Map != Map.Internal && BaseHouse.FindHouseAt(Center, m_Map, 16) == null)
                IdocPlotRegion.Cooldown(m_Map, Area(), IdocSettings.NoEntryHours);

            if (!string.IsNullOrEmpty(reason) && winner != null)
                Notify(winner, reason);

            Delete();
        }

        private bool IsWinner(Mobile from)
        {
            return from != null && from.Account != null && !string.IsNullOrEmpty(m_Winner) &&
                   Insensitive.Equals(from.Account.Username, m_Winner);
        }

        /// <summary>
        /// The time from now to <paramref name="when"/> in words, rounded up so
        /// a fresh three-day window reads "3 day(s)" and a closing one never
        /// reads "0 minute(s)".
        /// </summary>
        public static string DescribeRemaining(DateTime when)
        {
            TimeSpan left = when - DateTime.UtcNow;

            if (left <= TimeSpan.Zero)
                return "no time";

            if (left.TotalDays >= 1.0)
                return $"{(int)Math.Ceiling(left.TotalDays)} day(s)";

            if (left.TotalHours >= 1.0)
                return $"{(int)Math.Ceiling(left.TotalHours)} hour(s)";

            return $"{(int)Math.Ceiling(left.TotalMinutes)} minute(s)";
        }

        private string DescribePlot()
        {
            return $"{m_Plot.X}, {m_Plot.Y}";
        }

        internal static void Notify(string accountName, string text)
        {
            ForEachOnline(accountName, m => m.SendMessage(0x35, text));
        }

        private static void NotifyLocalized(string accountName, int number, string args)
        {
            ForEachOnline(accountName, m => m.SendLocalizedMessage(number, args));
        }

        private static void ForEachOnline(string accountName, Action<Mobile> action)
        {
            IAccount account = Accounts.GetAccount(accountName);

            if (account == null)
                return;

            for (int i = 0; i < account.Length; i++)
            {
                Mobile m = account[i];

                if (m != null && m.NetState != null)
                    action(m);
            }
        }

        private string FacetName()
        {
            return m_Map == null ? string.Empty : m_Map.Name;
        }

        private Rectangle3D[] Area()
        {
            return new[]
            {
                new Rectangle3D(
                    new Point3D(m_Plot.X, m_Plot.Y, sbyte.MinValue),
                    new Point3D(m_Plot.X + m_Plot.Width - 1, m_Plot.Y + m_Plot.Height - 1, sbyte.MaxValue))
            };
        }

        private void RegisterRegion(string account)
        {
            UnregisterRegion();

            if (m_Map == null || m_Map == Map.Internal)
                return;

            m_RegionAccount = account;
            m_Region = new IdocPlotRegion(m_Map, Area(), account, m_FenceUntil);
            m_RegionOn = true;
        }

        private void UnregisterRegion()
        {
            if (m_Region != null && m_RegionOn)
                m_Region.Unregister();

            m_Region = null;
            m_RegionOn = false;
        }

        public override void OnAfterDelete()
        {
            base.OnAfterDelete();

            All.Remove(this);
            UnregisterRegion();
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(2); // version

            writer.Write(m_Plot);
            writer.Write(m_Map);
            writer.Write(m_PreviousHouse);
            writer.Write(m_EndsAt);
            writer.Write(m_SignupCloses);
            writer.Write(m_Winner);
            writer.Write(m_ClaimUntil);
            writer.Write(m_Claimed);
            writer.Write(m_RegionAccount);
            writer.Write(m_Number);
            writer.Write(m_TotalSpend);
            writer.Write(m_FenceUntil);

            writer.Write(m_Entries.Count);

            foreach (IdocRaffleEntry entry in m_Entries)
            {
                writer.Write(entry.Account);
                writer.Write(entry.Character);
                writer.Write(entry.Tickets);
                writer.Write(entry.MapGiven);
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            m_Plot = reader.ReadRect2D();
            m_Map = reader.ReadMap();
            m_PreviousHouse = reader.ReadString();
            m_EndsAt = reader.ReadDateTime();
            m_SignupCloses = reader.ReadDateTime();
            m_Winner = reader.ReadString();
            m_ClaimUntil = reader.ReadDateTime();
            m_Claimed = reader.ReadBool();
            m_RegionAccount = reader.ReadString();

            if (version >= 1)
            {
                m_Number = reader.ReadInt();
                m_TotalSpend = reader.ReadInt();
            }
            else
            {
                m_Number = NextNumber();
                m_TotalSpend = 0;
            }

            if (version >= 2)
                m_FenceUntil = reader.ReadDateTime();

            int count = reader.ReadInt();

            for (int i = 0; i < count; i++)
            {
                string account = reader.ReadString();
                string character = reader.ReadString();
                int tickets = reader.ReadInt();
                bool mapGiven = version >= 1 && reader.ReadBool();

                if (account != null)
                    m_Entries.Add(new IdocRaffleEntry { Account = account, Character = character, Tickets = tickets, MapGiven = mapGiven });
            }

            if (string.IsNullOrEmpty(Name))
                Name = LedgerName;

            UpdateHue();

            All.Add(this);
            EnsureClock();

            if (m_Claimed)
                RegisterRegion(m_RegionAccount);
            else if (!string.IsNullOrEmpty(m_Winner))
                RegisterRegion(m_Winner);
            else
                RegisterRegion(null);
        }
    }
}
