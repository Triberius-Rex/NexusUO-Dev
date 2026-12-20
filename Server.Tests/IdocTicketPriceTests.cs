// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Multis;

using Xunit;

namespace Server.Tests
{
    //
    // A raffle ticket costs more for every ticket the account already bought.
    // The starting price and the multiplier are parameters here, so the test
    // never reads Config/Idoc.cfg.
    //
    public sealed class IdocTicketPriceTests
    {
        [Fact]
        public void The_first_ticket_costs_the_starting_price()
        {
            Assert.Equal(5000, IdocSettings.NextTicketPrice(5000, 1.15, 0));
        }

        [Fact]
        public void Each_ticket_costs_more_than_the_one_before()
        {
            int last = 0;

            for (int i = 0; i < 20; i++)
            {
                int price = IdocSettings.NextTicketPrice(5000, 1.15, i);

                Assert.True(price > last, $"ticket {i + 1} costs {price}, the ticket before cost {last}");

                last = price;
            }
        }

        [Fact]
        public void A_multiplier_of_one_keeps_the_price_flat()
        {
            Assert.Equal(5000, IdocSettings.NextTicketPrice(5000, 1.0, 50));
        }

        [Fact]
        public void A_bad_multiplier_cannot_make_a_ticket_free()
        {
            Assert.True(IdocSettings.NextTicketPrice(5000, 0.5, 3) >= 1);
            Assert.True(IdocSettings.NextTicketPrice(1, 1.15, 1000) > 0);
        }
    }
}
