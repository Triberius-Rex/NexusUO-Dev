using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using NexusUO.Headless;
using NexusUO.Headless.Protocol;
using NexusUO.Headless.Scenarios;
using NexusUO.Headless.Transport;
using NexusUO.Headless.World;
using NexusUO.Headless.Tools;

using Server.Misc;
using Server.Network;

using Xunit;

namespace Server.Tests
{
    //
    // These tests cover the half of the headless client that can be checked
    // without a running shard: the Huffman decoder against our own encoder, the
    // framer against the packet lengths, the packet writers against the fields the
    // shard reads, and the gump renderer against itself. Nothing here logs in, so
    // nothing here needs the shard stopped, started or configured.
    //
    public class HeadlessClientTests
    {
        [Fact]
        public void HuffmanDecodeMatchesTheEncoder()
        {
            byte[] plain = Encoding.ASCII.GetBytes(
                "This is a packet body with every kind of byte: \u0000\u0001\u00FF and a run of dots ..............");

            var packed = new byte[0x10000];
            int packedLength = packed.Length;

            Compression.Compress(plain, 0, plain.Length, packed, ref packedLength);

            Assert.True(packedLength > 0, "the encoder produced nothing");

            var decoded = new byte[plain.Length * 2];
            int decodedLength = Compression.Decompress(packed, 0, packedLength, decoded, 0, decoded.Length);

            Assert.Equal(plain.Length, decodedLength);
            Assert.Equal(plain, decoded.Take(decodedLength).ToArray());
        }

        [Fact]
        public void HuffmanDecoderHandlesTwoRegionsInOneStream()
        {
            byte[] first = Encoding.ASCII.GetBytes("first region");
            byte[] second = Encoding.ASCII.GetBytes("second region, longer than the first");

            var packedFirst = new byte[0x10000];
            int firstLength = packedFirst.Length;

            Compression.Compress(first, 0, first.Length, packedFirst, ref firstLength);

            var packedSecond = new byte[0x10000];
            int secondLength = packedSecond.Length;

            Compression.Compress(second, 0, second.Length, packedSecond, ref secondLength);

            byte[] stream = packedFirst.Take(firstLength).Concat(packedSecond.Take(secondLength)).ToArray();

            var output = new List<byte>();
            new HuffmanDecoder().Feed(stream, 0, stream.Length, output);

            Assert.Equal(first.Concat(second).ToArray(), output.ToArray());
        }

        [Fact]
        public void FramerSplitsFixedAndVariablePackets()
        {
            var data = new List<byte>();

            // 0x73 PingAck, 2 bytes
            data.AddRange(new byte[] { 0x73, 0x00 });

            // 0x11 MobileStatus with a declared length of 6
            data.AddRange(new byte[] { 0x11, 0x00, 0x06, 0x00, 0x00, 0x00 });

            // 0x1B LoginConfirm, 37 bytes
            data.Add(0x1B);
            data.AddRange(new byte[36]);

            byte[] buffer = data.ToArray();

            Assert.True(Framer.TryFrame(buffer, 0, buffer.Length, out int first));
            Assert.Equal(2, first);

            Assert.True(Framer.TryFrame(buffer, 2, buffer.Length - 2, out int second));
            Assert.Equal(6, second);

            Assert.True(Framer.TryFrame(buffer, 8, buffer.Length - 8, out int third));
            Assert.Equal(37, third);
        }

        [Fact]
        public void FramerWaitsForTheRestOfAPacket()
        {
            var buffer = new byte[] { 0x11, 0x00, 0x20, 0x00 };

            Assert.False(Framer.TryFrame(buffer, 0, buffer.Length, out _));
        }

        [Fact]
        public void FramerSizesTargetRequestAtNineteenBytes()
        {
            var buffer = new byte[19];
            buffer[0] = 0x6C;
            buffer[1] = 0x00;
            ClientPackets.WriteInt32(buffer, 2, 7);

            Assert.True(Framer.TryFrame(buffer, 0, buffer.Length, out int length));
            Assert.Equal(19, length);
        }

        [Fact]
        public void FramerSizesEndVendorSellAtEightBytes()
        {
            var buffer = new byte[] { 0x3B, 0x00, 0x08, 0x00, 0x00, 0xB1, 0x34, 0x00 };

            Assert.True(Framer.TryFrame(buffer, 0, buffer.Length, out int length));
            Assert.Equal(8, length);
        }

        [Fact]
        public void FramerRefusesAnUnknownPacket()
        {
            var buffer = new byte[] { 0xFE, 0x01, 0x02, 0x03 };

            Assert.Throws<UnknownPacketException>(() => Framer.TryFrame(buffer, 0, buffer.Length, out _));
        }

        [Fact]
        public void GumpEntriesAreReadFromTheLayout()
        {
            var gump = new GumpState
            {
                Layout = "{ resizepic 0 0 5054 300 200 }{ button 20 40 4005 4007 1 0 2 }{ switch 20 70 2083 2084 1 7 }" +
                         "{ textentry 20 100 120 20 0 3 initial }{ text 20 130 100 0 1 }One ticket{ text 20 150 100 0 2 }200 gold"
            };

            ServerPackets.ParseEntries(gump);

            Assert.True(gump.HasButton(2));
            Assert.True(gump.HasButton(7));
            Assert.Single(gump.TextEntries);
            Assert.Equal(3, gump.TextEntries[0].Id);

            Assert.True(gump.HasText("One ticket"));
            Assert.True(gump.HasText("200 gold"));
        }

        [Fact]
        public void ButtonIdsAreReadFromTheirFieldNotTheLastToken()
        {
            var gump = new GumpState
            {
                // buttontileart puts item, hue, width and height after the button id,
                // so the last token is the height, not the id.
                Layout = "{ buttontileart 14 44 4017 4018 1 0 100 3826 0 44 10 }" +
                         "{ button 20 40 4005 4007 1 0 7 }"
            };

            ServerPackets.ParseEntries(gump);

            Assert.True(gump.HasButton(100));
            Assert.True(gump.HasButton(7));
            Assert.False(gump.HasButton(10));
        }

        [Fact]
        public void HealthbarPacketsFrameAndParseForBothIds()
        {
            var world = new WorldState();
            var login = new ServerPackets.LoginAnswer();
            int serial = 0x0000067A;

            void Apply(byte[] packet)
            {
                Assert.True(Framer.TryFrame(packet, 0, packet.Length, out int framed));
                Assert.Equal(12, framed);

                ServerPackets.Apply(world, new PacketRecord { Id = packet[0], Data = packet }, login);
            }

            // The Staff Orb toggles blessed. The shard sends HealthbarYellow
            // (0x17) and HealthbarYellowEC (0x16) with kind 2.
            Apply(HealthbarPacket(0x17, serial, 2, 1));
            Assert.True(world.Mobiles[serial].YellowHealthbar);

            Apply(HealthbarPacket(0x16, serial, 2, 0));
            Assert.False(world.Mobiles[serial].YellowHealthbar);

            Apply(HealthbarPacket(0x16, serial, 2, 1));
            Assert.True(world.Mobiles[serial].YellowHealthbar);

            Apply(HealthbarPacket(0x17, serial, 2, 0));
            Assert.False(world.Mobiles[serial].YellowHealthbar);

            // Poison uses kind 1 on the same two ids.
            Apply(HealthbarPacket(0x17, serial, 1, 3));
            Assert.Equal(3, world.Mobiles[serial].Poison);

            Apply(HealthbarPacket(0x16, serial, 1, 0));
            Assert.Equal(0, world.Mobiles[serial].Poison);

            Apply(HealthbarPacket(0x16, serial, 1, 2));
            Assert.Equal(2, world.Mobiles[serial].Poison);

            Apply(HealthbarPacket(0x17, serial, 1, 0));
            Assert.Equal(0, world.Mobiles[serial].Poison);
        }

        [Fact]
        public void MapChangePacketSetsWorldMapId()
        {
            var world = new WorldState();
            var login = new ServerPackets.LoginAnswer();
            byte[] packet = { 0xBF, 0x00, 0x06, 0x00, 0x08, 0x01 };

            ServerPackets.Apply(world, new PacketRecord { Id = 0xBF, Data = packet }, login);
            Assert.Equal(1, world.MapId);

            packet[5] = 0x00;
            ServerPackets.Apply(world, new PacketRecord { Id = 0xBF, Data = packet }, login);
            Assert.Equal(0, world.MapId);
        }

        [Fact]
        public void VendorSellListSetsOpenVendorAndReadsLines()
        {
            var world = new WorldState();
            byte[] name = Encoding.ASCII.GetBytes("torch");
            var packet = new byte[23 + name.Length];

            packet[0] = 0x9E;
            ClientPackets.WriteInt16(packet, 1, packet.Length);
            ClientPackets.WriteInt32(packet, 3, 0x0000633A);
            ClientPackets.WriteInt16(packet, 7, 1);
            ClientPackets.WriteInt32(packet, 9, 0x40001234);
            ClientPackets.WriteInt16(packet, 13, 0x0F6B);
            ClientPackets.WriteInt16(packet, 15, 0x0000);
            ClientPackets.WriteInt16(packet, 17, 1);
            ClientPackets.WriteInt16(packet, 19, 4);
            ClientPackets.WriteInt16(packet, 21, name.Length);
            Array.Copy(name, 0, packet, 23, name.Length);

            ServerPackets.Apply(world, new PacketRecord { Id = 0x9E, Data = packet }, new ServerPackets.LoginAnswer());

            Assert.Equal(0x0000633A, world.OpenVendorSerial);
            Assert.Equal(1, world.VendorSellListCount);

            ServerPackets.Apply(world, new PacketRecord { Id = 0x9E, Data = packet }, new ServerPackets.LoginAnswer());
            Assert.Equal(2, world.VendorSellListCount);

            VendorLine line = Assert.Single(world.VendorSell);
            Assert.Equal(0x40001234, line.Serial);
            Assert.Equal(0x0F6B, line.ItemId);
            Assert.Equal(0, line.Hue);
            Assert.Equal(1, line.Amount);
            Assert.Equal(4, line.Price);
            Assert.Equal("torch", line.Name);
        }

        [Fact]
        public void VendorBuyListIncrementsItsCounterAndReadsLines()
        {
            var world = new WorldState();
            byte[] name = Encoding.ASCII.GetBytes("torch");
            var packet = new byte[13 + name.Length];

            packet[0] = 0x74;
            ClientPackets.WriteInt16(packet, 1, packet.Length);
            ClientPackets.WriteInt32(packet, 3, 0x40003279);
            packet[7] = 1;
            ClientPackets.WriteInt32(packet, 8, 8);
            packet[12] = (byte)name.Length;
            Array.Copy(name, 0, packet, 13, name.Length);

            ServerPackets.Apply(world, new PacketRecord { Id = 0x74, Data = packet }, new ServerPackets.LoginAnswer());

            Assert.Equal(1, world.VendorBuyListCount);
            Assert.Equal(0x40003279, world.VendorBuyPackSerial);

            VendorLine line = Assert.Single(world.VendorBuy);
            Assert.Equal(8, line.Price);
            Assert.Equal("torch", line.Name);
        }

        [Fact]
        public void VendorBuyLineMapsToItsDisplayItemByStockSlot()
        {
            using var session = new Session(new SessionOptions());
            WorldState world = session.World;
            world.OpenVendorSerial = 0x0000633A;
            world.VendorBuyPackSerial = 0x40003279;
            world.VendorBuy.Add(new VendorLine { Name = "Torch", Price = 8 });
            world.VendorBuy.Add(new VendorLine { Name = "Beeswax", Price = 1 });
            world.Items[0x400032CB] = new ItemState
            {
                Serial = 0x400032CB, ItemId = 0x0F6B, Parent = 0x40003279, X = 1, Y = 1, Amount = 20
            };
            world.Items[0x400032CC] = new ItemState
            {
                Serial = 0x400032CC, ItemId = 0x1422, Parent = 0x40003279, X = 2, Y = 1, Amount = 20
            };

            VendorLine torch = session.FindVendorBuyLine("torch");
            VendorLine cheapest = session.FindVendorBuyLine("*");

            Assert.NotNull(torch);
            Assert.Equal("Torch", torch.Name);
            Assert.Equal(0x400032CB, session.VendorBuyDisplaySerial(torch));
            Assert.Equal(torch, session.FindVendorBuyLine("0xF6B"));
            Assert.NotNull(cheapest);
            Assert.Equal("Beeswax", cheapest.Name);
            Assert.Equal(0x400032CC, session.VendorBuyDisplaySerial(cheapest));
            Assert.Equal(2, session.VendorStock().Count);
        }

        [Fact]
        public void VendorSellLineSelectsByNameAndPackGoldSumsOnlyPackGold()
        {
            using var session = new Session(new SessionOptions());
            WorldState world = session.World;
            world.PlayerSerial = 0x0000067A;
            world.Mobiles[world.PlayerSerial] = new MobileState
            {
                Serial = world.PlayerSerial,
                EquipmentSerial = { [21] = 0x40006365 }
            };
            world.VendorSell.Add(new VendorLine { Serial = 0x40006070, Name = "1025912", ItemId = 0x0F6B, Amount = 1, Price = 4 });
            world.VendorSell.Add(new VendorLine { Serial = 0x40006071, Name = "bag", ItemId = 0x0E76, Amount = 1, Price = 3 });
            world.Items[0x40006076] = new ItemState
            {
                Serial = 0x40006076, ItemId = 0x0EED, Parent = 0x40006365, Amount = 92
            };
            world.Items[0x40006077] = new ItemState
            {
                Serial = 0x40006077, ItemId = 0x0EED, Parent = 0x40009999, Amount = 500
            };

            VendorLine first = session.FindVendorSellLine("*");
            VendorLine bag = session.FindVendorSellLine("bag");

            Assert.NotNull(first);
            Assert.Equal(0x40006070, first.Serial);
            Assert.Equal("1025912", session.FindVendorSellLine("0xF6B")?.Name);
            Assert.Equal("1025912", session.FindVendorSellLine("1025912")?.Name);
            Assert.NotNull(bag);
            Assert.Equal(0x40006071, bag.Serial);
            Assert.Equal("bag", session.FindVendorSellLine("bag")?.Name);
            Assert.Null(session.FindVendorSellLine("sword"));
            Assert.Equal(92, session.PackGold());
        }

        [Fact]
        public void ScriptedVendorAmountsDefaultToOneAndParseFromJson()
        {
            ScenarioDefinition scenario = JsonSerializer.Deserialize<ScenarioDefinition>(
                "{\"Steps\":[{\"Buy\":\"0xF6B\"},{\"Buy\":\"0xF6B\",\"BuyAmount\":3},{\"Sell\":\"0xF6B\",\"SellAmount\":2}]}",
                ScenarioDefinition.Json);

            Assert.Equal(1, scenario.Steps[0].BuyAmount);
            Assert.Equal(1, scenario.Steps[0].SellAmount);
            Assert.Equal("buy 0xF6B from the vendor", scenario.Steps[0].ToString());
            Assert.Equal(3, scenario.Steps[1].BuyAmount);
            Assert.Equal("buy 3 of 0xF6B from the vendor", scenario.Steps[1].ToString());
            Assert.Equal(2, scenario.Steps[2].SellAmount);
            Assert.Equal("sell 2 of 0xF6B to the vendor", scenario.Steps[2].ToString());
        }

        [Fact]
        public void VendorTradeAmountsMustFitThePacketField()
        {
            using var session = new Session(new SessionOptions());
            session.World.OpenVendorSerial = 0x0000633A;

            Assert.False(session.BuyFromVendor("*", 0, out string buyError));
            Assert.Equal("The buy amount must be between 1 and 32767.", buyError);
            Assert.False(session.BuyFromVendor("*", short.MaxValue + 1, out buyError));
            Assert.Equal("The buy amount must be between 1 and 32767.", buyError);
            Assert.False(session.SellToVendor("*", 0, out string sellError));
            Assert.Equal("The sell amount must be between 1 and 32767.", sellError);
            Assert.False(session.SellToVendor("*", short.MaxValue + 1, out sellError));
            Assert.Equal("The sell amount must be between 1 and 32767.", sellError);
        }

        [Fact]
        public void VendorTradePacketsCarryTheRequestedAmount()
        {
            byte[] buy = ClientPackets.VendorBuy(0x0000633A, new[] { (0x400032CB, 3) });

            Assert.Equal(0x3B, buy[0]);
            Assert.Equal(0x0000633A, Bin.U32(buy, 3));
            Assert.Equal(0x02, buy[7]);
            Assert.Equal(0x400032CB, Bin.U32(buy, 9));
            Assert.Equal(3, Bin.U16(buy, 13));

            byte[] sell = ClientPackets.VendorSell(0x0000633A, new[] { (0x40006070, 4) });

            Assert.Equal(0x9F, sell[0]);
            Assert.Equal(0x0000633A, Bin.U32(sell, 3));
            Assert.Equal(1, Bin.U16(sell, 7));
            Assert.Equal(0x40006070, Bin.U32(sell, 9));
            Assert.Equal(4, Bin.U16(sell, 13));
        }

        [Fact]
        public void VendorSellLinesSelectStackOrSeveralSingles()
        {
            using var session = new Session(new SessionOptions());
            session.World.VendorSell.Add(new VendorLine { Serial = 0x40006070, Name = "torch", ItemId = 0x0F6B, Amount = 1, Price = 4 });
            session.World.VendorSell.Add(new VendorLine { Serial = 0x40006071, Name = "torch", ItemId = 0x0F6B, Amount = 1, Price = 4 });
            session.World.VendorSell.Add(new VendorLine { Serial = 0x40006072, Name = "torch", ItemId = 0x0F6B, Amount = 1, Price = 4 });
            session.World.VendorSell.Add(new VendorLine { Serial = 0x40006073, Name = "arrows", ItemId = 0x0F3F, Amount = 20, Price = 1 });

            List<VendorLine> torches = session.FindVendorSellLines("0xF6B", 2);
            List<VendorLine> arrows = session.FindVendorSellLines("0xF3F", 3);
            List<VendorLine> first = session.FindVendorSellLines("*", 3);

            Assert.Equal(new[] { 0x40006070, 0x40006071 }, torches.Select(l => l.Serial));
            Assert.Single(arrows);
            Assert.Equal(0x40006073, arrows[0].Serial);
            Assert.Single(first);
            Assert.Equal(0x40006070, first[0].Serial);
            Assert.Empty(session.FindVendorSellLines("sword", 3));
        }

        [Fact]
        public void VendorTradePacingWaitsBetweenRepeatedPackets()
        {
            Assert.Equal(150, Session.TradeSpacingMs);
            Assert.Equal(0, Session.TradeWaitMs(-1, 1000));
            Assert.Equal(150, Session.TradeWaitMs(1000, 1000));
            Assert.Equal(110, Session.TradeWaitMs(1000, 1040));
            Assert.Equal(0, Session.TradeWaitMs(1000, 1150));
            Assert.Equal(0, Session.TradeWaitMs(1000, 5000));
        }

        [Fact]
        public void EndVendorPacketIncrementsItsCounter()
        {
            var world = new WorldState();
            var packet = new byte[] { 0x3B, 0x00, 0x08, 0x3A, 0x63, 0x00, 0x00, 0x00 };

            ServerPackets.Apply(world, new PacketRecord { Id = 0x3B, Data = packet }, new ServerPackets.LoginAnswer());
            ServerPackets.Apply(world, new PacketRecord { Id = 0x3B, Data = packet }, new ServerPackets.LoginAnswer());

            Assert.Equal(2, world.VendorEndCount);
        }

        [Fact]
        public void FindHouseSignReturnsTheNearestSignInRange()
        {
            using var session = new Session(new SessionOptions());
            session.World.X = 100;
            session.World.Y = 200;
            session.World.Items[1] = new ItemState { Serial = 1, ItemId = 0x0BD2, X = 104, Y = 204 };
            session.World.Items[2] = new ItemState { Serial = 2, ItemId = 0x0BD2, X = 102, Y = 199 };
            session.World.Items[3] = new ItemState { Serial = 3, ItemId = 0x0BD2, X = 110, Y = 210 };
            session.World.Items[4] = new ItemState { Serial = 4, ItemId = 0x0E75, X = 100, Y = 200 };

            ItemState sign = session.FindHouseSign(5);

            Assert.NotNull(sign);
            Assert.Equal(2, sign.Serial);
            Assert.Null(session.FindHouseSign(1));
        }

        [Fact]
        public void AccountLoginIsSixtyTwoBytesAndCarriesBothFields()
        {
            byte[] packet = ClientPackets.AccountLogin("headless", "secret");

            Assert.Equal(62, packet.Length);
            Assert.Equal(0x80, packet[0]);
            Assert.Equal("headless", Bin.Ascii(packet, 1, 30));
            Assert.Equal("secret", Bin.Ascii(packet, 31, 30));
        }

        [Fact]
        public void GameLoginCarriesTheAuthIdThenBothFields()
        {
            byte[] packet = ClientPackets.GameLogin(0x0BADF00D, "headless", "secret");

            Assert.Equal(65, packet.Length);
            Assert.Equal(0x91, packet[0]);
            Assert.Equal(0x0BADF00D, Bin.U32(packet, 1));
            Assert.Equal("headless", Bin.Ascii(packet, 5, 30));
            Assert.Equal("secret", Bin.Ascii(packet, 35, 30));
        }

        [Fact]
        public void PlayCharacterIsSeventyThreeBytes()
        {
            byte[] packet = ClientPackets.PlayCharacter(2, "Walker");

            Assert.Equal(73, packet.Length);
            Assert.Equal(0x5D, packet[0]);
            Assert.Equal(2, Bin.U32(packet, 65));
        }

        [Fact]
        public void CreateCharacterIsOneHundredSixBytesWithFixedDefaults()
        {
            byte[] packet = ClientPackets.CreateCharacter("New Name");

            Assert.Equal(106, packet.Length);
            Assert.Equal(0xF8, packet[0]);
            Assert.Equal("New Name", Bin.Ascii(packet, 10, 30));
            Assert.Equal(0, packet[54]); // profession
            Assert.Equal(0, packet[70]); // human male
            Assert.Equal(30, packet[71]);
            Assert.Equal(30, packet[72]);
            Assert.Equal(30, packet[73]);
            Assert.Equal(40, packet[74]); // Swords
            Assert.Equal(50, packet[75]);
            Assert.Equal(27, packet[76]); // Tactics
            Assert.Equal(50, packet[77]);
            Assert.Equal(0, packet[93]); // city index
            Assert.Equal(0, Bin.U16(packet, 102));
            Assert.Equal(0, Bin.U16(packet, 104));
        }

        [Fact]
        public void CharacterNameMatchesTheShardRules()
        {
            Assert.Equal(NameVerification.SpaceDashPeriodQuote, CharacterName.SpaceDashPeriodQuote);
            Assert.Equal(NameVerification.StartDisallowed, CharacterName.StartDisallowed);
            Assert.Equal(NameVerification.Disallowed, CharacterName.Disallowed);

            string[] names =
            {
                null, "", "A", "Ann", "Test Hero", "New Name", "  Ann  ", "Ann Marie Lee",
                "O'Brien", "Mary-Jane", "Mary--Jane", "J.R.", "J..R", "Ann-", "-Ann",
                "Ann1", "Generic Player", "Ann  Lee", "Mage", "My Mage", "Magey",
                "Lord Ann", "Metalord", "Lordy", "seer", "Counselor Ann", "Seeress",
                "Gm Ann", "Buffy Staff", "Abcdefghijklmnopq", "Ánna"
            };

            foreach (string raw in names)
            {
                string name = raw?.Trim();
                bool expected = NameVerification.Validate(
                    name, 2, 16, true, false, true, 1, NameVerification.SpaceDashPeriodQuote);

                Assert.Equal(expected, CharacterName.IsValid(raw));
            }
        }

        [Fact]
        public void CharacterNameExplainsWhyANameIsRefused()
        {
            Assert.False(CharacterName.IsValid("A", out string length));
            Assert.Contains("2 to 16", length);

            Assert.False(CharacterName.IsValid("Ann1", out string marks));
            Assert.Contains("only letters", marks);

            Assert.False(CharacterName.IsValid("Lord Ann", out string title));
            Assert.Contains("does not allow", title);

            Assert.True(CharacterName.IsValid("Test Hero", out string ok));
            Assert.Equal("", ok);
        }

        [Fact]
        public void CharacterListWithNoCharactersStillCountsAsReceived()
        {
            var login = new ServerPackets.LoginAnswer();
            var packet = new byte[4 + (5 * 60)];
            packet[0] = 0xA9;
            packet[1] = (byte)(packet.Length >> 8);
            packet[2] = (byte)packet.Length;
            packet[3] = 5;

            ServerPackets.Apply(new WorldState(), new PacketRecord { Id = 0xA9, Data = packet }, login);

            Assert.True(login.CharacterListReceived);
            Assert.Empty(login.Characters);
        }

        [Fact]
        public void GumpReplyWritesSwitchesAndEntriesInTheOrderTheShardReads()
        {
            byte[] packet = ClientPackets.GumpReply(0x1234, 0x5678, 2, new[] { 1 }, new[] { (3, "abc") });

            Assert.Equal(0xB1, packet[0]);
            Assert.Equal(packet.Length, Bin.U16(packet, 1)); // the shard reads a length here
            Assert.Equal(0x1234, Bin.U32(packet, 3));
            Assert.Equal(0x5678, Bin.U32(packet, 7));
            Assert.Equal(2, Bin.U32(packet, 11)); // button id

            int pos = 15;
            Assert.Equal(1, Bin.U32(packet, pos)); // switch count
            pos += 4;
            Assert.Equal(1, Bin.U32(packet, pos)); // switch 0
            pos += 4;
            Assert.Equal(1, Bin.U32(packet, pos)); // entry count
            pos += 4;
            Assert.Equal(3, Bin.U16(packet, pos)); // entry id
            pos += 2;
            Assert.Equal(3, Bin.U16(packet, pos)); // entry length in characters
            pos += 2;
            Assert.Equal("abc", Encoding.BigEndianUnicode.GetString(packet, pos, 6));
        }

        [Fact]
        public void SpeechPacketIsUnicodeAndNullTerminated()
        {
            byte[] packet = ClientPackets.Speech("[FlameText");

            Assert.Equal(0xAD, packet[0]);
            Assert.Equal(packet.Length, Bin.U16(packet, 1));

            // id, length, type, hue, font, lang = 1 + 2 + 1 + 2 + 2 + 4
            int pos = 12;
            Assert.Equal("[FlameText", Bin.BigUniNull(packet, ref pos));
        }

        [Fact]
        public void GoldenPictureIsAPngAndIsStable()
        {
            var gump = new GumpState
            {
                TypeId = 12,
                Layout = "{ text 10 10 200 0 1 }Flame text{TEST}{ button 10 40 4005 4007 1 0 2 }",
                X = 100,
                Y = 120
            };

            string first = Path.Combine(Path.GetTempPath(), "nexusuo-golden-a.png");
            string second = Path.Combine(Path.GetTempPath(), "nexusuo-golden-b.png");

            try
            {
                GumpImage.Render(gump, first);
                GumpImage.Render(gump, second);

                byte[] a = File.ReadAllBytes(first);
                byte[] b = File.ReadAllBytes(second);

                Assert.True(a.Length > 8);
                Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, a.Take(4).ToArray());
                Assert.Equal(a, b);
                Assert.True(GumpImage.Compare(first, second, out _));
            }
            finally
            {
                File.Delete(first);
                File.Delete(second);
            }
        }

        private static byte[] HealthbarPacket(byte id, int serial, int kind, int value)
        {
            var packet = new byte[12];

            packet[0] = id;
            ClientPackets.WriteInt16(packet, 1, packet.Length);
            ClientPackets.WriteInt32(packet, 3, serial);
            ClientPackets.WriteInt16(packet, 7, 1);
            ClientPackets.WriteInt16(packet, 9, kind);
            packet[11] = (byte)value;

            return packet;
        }
    }
}
