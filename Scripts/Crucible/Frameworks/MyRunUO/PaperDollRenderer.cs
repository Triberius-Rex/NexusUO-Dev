// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Frameworks.Spawn.Web;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // A paper doll snapshot is taken on the game thread. Rendering it only
    // reads the plain values in the snapshot and the local UO client art, so
    // a web request never touches a Mobile outside the game loop.
    //
    internal sealed class PaperDollSnapshot
    {
        public int BodyGump { get; set; }

        public bool Female { get; set; }

        public int Hue { get; set; }

        public List<PaperDollPiece> Pieces { get; set; }
    }

    internal sealed class PaperDollPiece
    {
        public int Graphic { get; set; }

        public int Hue { get; set; }
    }

    //
    // Draws the character paper doll seen in the game client from the
    // client's own gump art. PaperDollArt reads the client files directly,
    // so the renderer needs no GDI+ and works on Windows and Linux.
    //
    internal static class PaperDollRenderer
    {
        //
        // The client draws these layers back to front. InnerLegs is the
        // armour legs layer, OuterLegs the skirt, InnerTorso the torso base,
        // MiddleTorso the tunic and OuterTorso the robe. The backpack is not
        // part of the paper doll.
        //
        private static readonly Layer[] DrawOrder =
        {
            Layer.Cloak,
            Layer.Shirt,
            Layer.Pants,
            Layer.Shoes,
            Layer.InnerLegs,
            Layer.Arms,
            Layer.InnerTorso,
            Layer.MiddleTorso,
            Layer.Ring,
            Layer.Bracelet,
            Layer.Face,
            Layer.Gloves,
            Layer.OuterLegs,
            Layer.OuterTorso,
            Layer.Waist,
            Layer.Neck,
            Layer.Hair,
            Layer.FacialHair,
            Layer.Earrings,
            Layer.Helm,
            Layer.OneHanded,
            Layer.TwoHanded,
            Layer.Talisman
        };

        public static PaperDollSnapshot Capture(PlayerMobile player)
        {
            if (player == null)
            {
                return null;
            }

            var snapshot = new PaperDollSnapshot
            {
                BodyGump = BodyGump(player),
                Female = player.Female,
                Hue = player.Hue,
                Pieces = new List<PaperDollPiece>()
            };

            for (int index = 0; index < DrawOrder.Length; index++)
            {
                Layer layer = DrawOrder[index];
                Item item = player.FindItemOnLayer(layer);
                int itemID;
                int hue;

                if (item != null && item.Visible)
                {
                    itemID = item.ItemID;
                    hue = item.Hue;
                }
                else if (layer == Layer.Hair)
                {
                    itemID = player.HairItemID;
                    hue = player.HairHue;
                }
                else if (layer == Layer.FacialHair)
                {
                    itemID = player.FacialHairItemID;
                    hue = player.FacialHairHue;
                }
                else
                {
                    continue;
                }

                int graphic = itemID & 0xFFFF;

                if (graphic <= 0)
                {
                    continue;
                }

                // The gump animation is read from the client TileData in the
                // renderer, alongside the gump files it indexes.
                snapshot.Pieces.Add(
                    new PaperDollPiece
                    {
                        Graphic = graphic,
                        Hue = hue
                    });
            }

            return snapshot;
        }

        private static int BodyGump(PlayerMobile player)
        {
            bool female = player.Female;

            if (player.Race == Race.Gargoyle)
            {
                return female ? 0x299 : 0x29A;
            }

            if (player.Race == Race.Elf)
            {
                return female ? 0x0F : 0x0E;
            }

            return female ? 0x0D : 0x0C;
        }

        public static byte[] RenderPng(PaperDollSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return null;
            }

            string clientDirectory = SpawnMapRenderer.ResolveClientDirectory();

            if (clientDirectory == null)
            {
                return null;
            }

            try
            {
                return PaperDollArt.RenderPng(snapshot, clientDirectory);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    "[PaperDollRenderer] Render failed: " + ex.Message);

                return null;
            }
        }
    }
}
