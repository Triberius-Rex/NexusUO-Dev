// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace NexusUO.Headless.Transport
{
    /// <summary>
    ///     The length of every server-to-client packet this client understands.
    ///     Two families: a fixed length, and a variable one that starts with a
    ///     big-endian length at offset 1. Anything else is a packet the client has
    ///     never seen, and the client stops rather than guess: a guessed length
    ///     corrupts every packet after it, and a silently skipped packet hides the
    ///     one thing a census exists to find.
    /// </summary>
    public static class PacketLengths
    {
        // 0 means: read a big-endian ushort at offset 1 for the whole length.
        private static readonly Dictionary<int, int> Fixed = new Dictionary<int, int>
        {
            { 0x1B, 37 },  // LoginConfirm
            { 0x1D, 5 },   // Delete
            { 0x1F, 8 },   // Explosion
            { 0x20, 19 },  // MobileUpdate
            { 0x21, 8 },   // MovementRej
            { 0x22, 3 },   // MoveAck
            { 0x23, 26 },  // DragEffect
            { 0x24, 9 },   // OpenContainer
            { 0x25, 21 },  // ContainerContentUpdate
            { 0x26, 5 },   // Kicked
            { 0x27, 2 },   // LiftRej
            { 0x28, 5 },   // Death
            { 0x29, 10 },  // Attributes? (unused here, kept for safety)
            { 0x2C, 2 },   // DeathStatus
            { 0x2D, 17 },  // MobileAttributes
            { 0x2E, 15 },  // WornItem
            { 0x2F, 10 },  // FightOccurring
            { 0x30, 1 },   // AttackOk
            { 0x31, 4 },   // AttackEnd
            { 0x33, 2 },   // QuestArrow? (pause)
            { 0x34, 10 },  // MobileQuery
            { 0x35, 28 },  // (health bar family)
            { 0x37, 8 },   // BuyError
            { 0x38, 7 },   // FishPacket
            { 0x3B, 8 },   // EndVendorSell / EndVendorBuy
            { 0x3D, 2 },   // (unused)
            { 0x3E, 37 },  // (unused)
            { 0x3F, 8 },   // (unused)
            { 0x40, 7 },   // (unused)
            { 0x41, 9 },   // (unused)
            { 0x42, 2 },   // (unused)
            { 0x43, 10 },  // (unused)
            { 0x44, 9 },   // (unused)
            { 0x45, 5 },   // (unused)
            { 0x46, 5 },   // (unused)
            { 0x47, 11 },  // (unused)
            { 0x48, 73 },  // (unused)
            { 0x49, 6 },   // (unused)
            { 0x4E, 6 },   // (unused)
            { 0x4A, 4 },   // (unused)
            { 0x4F, 2 },   // PersonalLightLevel
            { 0x50, 2 },   // (unused)
            { 0x51, 4 },   // (unused)
            { 0x52, 2 },   // (unused)
            { 0x53, 2 },   // (unused)
            { 0x54, 12 },  // PlaySound
            { 0x55, 1 },   // LoginComplete
            { 0x56, 11 },  // (unused)
            { 0x57, 6 },   // (unused)
            { 0x58, 106 }, // (unused)
            { 0x61, 9 },   // (unused)
            { 0x65, 4 },   // Weather
            { 0x67, 21 },  // (unused)
            { 0x69, 10 },  // (unused)
            { 0x6C, 19 },  // TargetReq / CancelTarget
            { 0x6D, 3 },   // PlayMusic
            { 0x6E, 6 },   // Animation
            { 0x70, 28 },  // GraphicalEffect
            { 0x71, 5 },   // (unused)
            { 0x72, 5 },   // WarMode
            { 0x73, 2 },   // PingAck
            { 0x75, 35 },  // (unused)
            { 0x76, 16 },  // (unused)
            { 0x77, 17 },  // MobileMoving
            { 0x7A, 2 },   // (unused)
            { 0x7B, 9 },   // (unused)
            { 0x7C, 2 },   // (unused)
            { 0x7D, 13 },  // (unused)
            { 0x7E, 2 },   // (unused)
            { 0x82, 2 },   // LoginDenied
            { 0x85, 2 },   // (unused)
            { 0x86, 2 },   // (unused)
            { 0x87, 5 },   // (unused)
            { 0x8A, 4 },   // (unused)
            { 0x8C, 11 },  // Relay
            { 0x90, 19 },  // (unused)
            { 0x92, 12 },  // (unused)
            { 0x93, 3 },   // (unused)
            { 0x95, 9 },   // (unused)
            { 0x97, 2 },   // (unused)
            { 0x99, 30 },  // MultiTargetReq
            { 0x9A, 6 },   // (unused)
            { 0x9B, 258 }, // HelpRequest? (client)
            { 0x9C, 8 },   // (unused)
            { 0x9D, 51 },  // (unused)
            { 0xA0, 3 },   // (unused)
            { 0xA1, 9 },   // MobileHits
            { 0xA2, 9 },   // MobileMana
            { 0xA3, 9 },   // MobileStam
            { 0xA4, 149 }, // SystemInfo
            { 0xA6, 5 },   // (unused)
            { 0xAF, 13 },  // DeathAnimation
            { 0xB9, 5 },   // SupportedFeatures
            { 0xBC, 3 },   // Season
            { 0xC0, 36 },  // HuedEffect
            { 0xC7, 49 },  // ParticleEffect
            { 0xDB, 4 },   // (unused)
            { 0xDE, 6 },   // (unused)
            { 0xEC, 9 },   // (unused)
            { 0xF3, 26 },  // WorldItem

            // Variable length with a big-endian ushort at offset 1.
            { 0x11, 0 },   // MobileStatus
            { 0x16, 12 },  // Healthbar status update (Enhanced Client)
            { 0x17, 12 },  // Healthbar status update
            { 0x1A, 0 },   // WorldItem (classic id)
            { 0x1C, 0 },   // AsciiMessage
            { 0x3C, 0 },   // ContainerContent
            { 0x78, 0 },   // MobileIncoming
            { 0x74, 0 },   // VendorBuyList
            { 0x9E, 0 },   // VendorSellList
            { 0xA8, 0 },   // AccountLoginAck
            { 0xA9, 0 },   // CharacterList
            { 0xAB, 0 },   // TextEntryDialog (prompt)
            { 0xBD, 3 },   // ClientVersionReq
            { 0xBF, 0 },   // ExtendedCommand
            { 0xC1, 0 },   // MessageLocalized
            { 0xDD, 0 },   // CompressedGump
            { 0x3A, 0 },   // SellList
            { 0xAE, 0 },   // UnicodeMessage
            { 0xC2, 0 },   // Prompt (server to client is 0x9A; kept for safety)
            { 0xD6, 0 },   // (unused)
            { 0xDC, 9 },   // OPLInfo (id, serial, hash)
            { 0x0B, 7 },   // (unused)
            { 0x2B, 2 },   // GodModeReply
            { 0x5B, 4 },   // CurrentTime
            { 0x88, 66 },  // DisplayPaperdoll
            { 0xAA, 5 },   // (unused)
            { 0xBA, 10 },  // QuestArrow
            { 0xC8, 2 },   // UpdateRange
            { 0xC9, 6 },   // TripTime
            { 0xCA, 6 },   // UTripTime
            { 0xD1, 2 },   // LogoutAck
            { 0xE2, 10 },  // NewMobileAnimation
            { 0xE6, 5 },   // Waypoint
            { 0xDF, 0 },   // BuffInfo
            { 0xF5, 0 },   // MapChange
        };

        // Parsed by hand: the length sits somewhere other than offset 1.
        public const int GumpDialog = 0xB0;
        // 0xB0 is the only one left parsed by hand: the shard usually sends the
        // packed 0xDD, which carries an ordinary length at offset 1 like the rest.
        public const int GumpDialogOnly = 0xB0;

        public static bool TryGet(int id, out int length)
        {
            return Fixed.TryGetValue(id, out length);
        }

        public static bool IsHandParsed(int id)
        {
            return id == GumpDialog;
        }
    }
}
