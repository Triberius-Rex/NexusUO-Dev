// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

using Server.Network;

using Xunit;

namespace Server.Tests
{
    /// <summary>
    ///     The encoder writes a whole buffer as one region, so every input length
    ///     must come back unchanged. A length that does not is the kind of fault
    ///     that shows up in a live login as one wrong packet id in the middle of a
    ///     burst.
    /// </summary>
    public class HeadlessHuffmanLengthTests
    {
        [Fact]
        public void EveryLengthUpToTheBufferSizeRoundTrips()
        {
            var random = new System.Random(20261213);

            for (int size = 1; size <= 4096; size += 13)
            {
                var source = new byte[size];
                random.NextBytes(source);
                Assert.Equal(source, RoundTrip(source));
            }
        }

        [Fact]
        public void EverySingleByteValueRoundTrips()
        {
            for (int value = 0; value < 256; ++value)
            {
                Assert.Equal(new[] { (byte)value }, RoundTrip(new[] { (byte)value }));
            }

            for (int value = 0; value < 256; ++value)
            {
                Assert.Equal(new[] { (byte)value, (byte)value }, RoundTrip(new[] { (byte)value, (byte)value }));
            }
        }

        [Fact]
        public void RegionsConcatenatedDecodeOneAfterAnother()
        {
            byte[] first = { 0x11, 0x22, 0x33 };
            byte[] second = { 0xB9, 0x00, 0x05, 0x08, 0x01 };
            byte[] third = new byte[600];

            for (int i = 0; i < third.Length; ++i)
            {
                third[i] = (byte)(i * 31);
            }

            var stream = new List<byte>();

            foreach (byte[] part in new[] { first, second, third, first })
            {
                stream.AddRange(Encode(part));
            }

            var plain = new List<byte>();
            var decoder = new HuffmanDecoder();
            decoder.Feed(stream.ToArray(), 0, stream.Count, plain);

            var expected = new List<byte>();
            expected.AddRange(first);
            expected.AddRange(second);
            expected.AddRange(third);
            expected.AddRange(first);

            Assert.Equal(expected, plain);
        }

        /// <summary>
        ///     The nine bytes the live shard sent as one compressed region just
        ///     before framing broke. If this round trip fails, the fault is in the
        ///     decoder, not in the framing.
        /// </summary>
        [Fact]
        public void TheRegionThatBrokeFramingRoundTrips()
        {
            byte[] region = { 0xD6, 0x00, 0x00, 0x04, 0x23, 0x42, 0x74, 0xDC, 0x6F };

            Assert.Equal(region, RoundTrip(region));
        }

        private static List<byte> RoundTrip(byte[] source)
        {
            byte[] encoded = Encode(source);
            var plain = new List<byte>();

            new HuffmanDecoder().Feed(encoded, 0, encoded.Length, plain);

            return plain;
        }

        private static byte[] Encode(byte[] source)
        {
            var encoded = new byte[(source.Length * 2) + 64];
            int length = 0;

            Compression.Compress(source, 0, source.Length, encoded, ref length);
            Assert.True(length > 0, $"Compression refused {source.Length} bytes.");

            var result = new byte[length];
            System.Array.Copy(encoded, result, length);

            return result;
        }
    }
}
