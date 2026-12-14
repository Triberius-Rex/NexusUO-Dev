using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using NexusUO.Headless.Protocol;
using NexusUO.Headless.Transport;
using NexusUO.Headless.World;
using NexusUO.Headless.Tools;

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
    }
}
