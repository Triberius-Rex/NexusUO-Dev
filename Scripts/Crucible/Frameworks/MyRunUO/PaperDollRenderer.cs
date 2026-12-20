// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

using Server.Crucible.Frameworks.Spawn.Web;
using Server.Mobiles;

#pragma warning disable CA1416 // Ultima.dll and GDI+ are Windows-only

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
    // client's own gump art through Ultima.dll. The gump art is the same set
    // of files the client reads from Config/DataPath.cfg, so no extra art is
    // stored on the web side.
    //
    internal static class PaperDollRenderer
    {
        private const int GumpWidth = 260;
        private const int GumpHeight = 237;
        private const int MaleItemOffset = 50000;
        private const int FemaleItemOffset = 60000;

        private static volatile bool _ultimaInitialized;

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

        //
        // Ultima.dll renders through GDI+, which the runtime only provides
        // on Windows. Elsewhere the route answers 503 instead of throwing.
        //
        public static bool IsSupported => OperatingSystem.IsWindows();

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
            if (!IsSupported || snapshot == null)
            {
                return null;
            }

            string clientDirectory = SpawnMapRenderer.ResolveClientDirectory();

            if (clientDirectory == null || !HasGumpData(clientDirectory))
            {
                return null;
            }

            //
            // Serialize with SpawnMapRenderer too: Ultima.dll and GDI+ are
            // shared by both renderers, so holding the same lock covers the
            // file initialization and the drawing calls.
            //
            lock (SpawnMapRenderer.SyncRoot)
            {
                try
                {
                    if (!_ultimaInitialized)
                    {
                        SpawnMapRenderer.EnsureUltimaFiles(clientDirectory);
                        Ultima.TileData.Initialize();
                        Ultima.Hues.Initialize();

                        _ultimaInitialized = true;
                    }

                    using (var canvas = new Bitmap(
                        GumpWidth,
                        GumpHeight,
                        PixelFormat.Format32bppArgb))
                    using (Graphics graphics = Graphics.FromImage(canvas))
                    {
                        graphics.Clear(Color.Transparent);
                        graphics.CompositingMode = CompositingMode.SourceOver;
                        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                        graphics.PixelOffsetMode = PixelOffsetMode.Half;

                        //
                        // The body gump is grey art, so the skin hue only
                        // replaces its grey pixels. Equipment art is tinted
                        // whole unless TileData marks it PartialHue.
                        //
                        if (!DrawGump(
                                graphics,
                                snapshot.BodyGump,
                                snapshot.Hue,
                                true))
                        {
                            return null;
                        }

                        for (int index = 0; index < snapshot.Pieces.Count; index++)
                        {
                            PaperDollPiece piece = snapshot.Pieces[index];

                            if (piece.Graphic >= Ultima.TileData.ItemTable.Length)
                            {
                                continue;
                            }

                            var data = Ultima.TileData.ItemTable[piece.Graphic];
                            int animation = data.Animation;

                            if (animation <= 0)
                            {
                                continue;
                            }

                            bool partialHue =
                                (data.Flags & Ultima.TileFlag.PartialHue) != 0;
                            int gumpIndex =
                                (snapshot.Female
                                    ? FemaleItemOffset
                                    : MaleItemOffset) +
                                animation;

                            if (!DrawGump(
                                    graphics,
                                    gumpIndex,
                                    piece.Hue,
                                    partialHue) &&
                                snapshot.Female)
                            {
                                DrawGump(
                                    graphics,
                                    MaleItemOffset + animation,
                                    piece.Hue,
                                    partialHue);
                            }
                        }

                        using (var stream = new MemoryStream())
                        {
                            canvas.Save(stream, ImageFormat.Png);

                            return stream.ToArray();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        "[PaperDollRenderer] Render failed: " + ex.Message);

                    return null;
                }
            }
        }

        private static bool DrawGump(
            Graphics graphics,
            int gumpIndex,
            int hue,
            bool partialHue)
        {
            Bitmap gump = LoadGump(gumpIndex);

            if (gump == null)
            {
                return false;
            }

            if (hue <= 0)
            {
                graphics.DrawImageUnscaled(gump, 0, 0);

                return true;
            }

            try
            {
                Ultima.Hue colorHue = Ultima.Hues.GetHue(hue - 1);

                if (colorHue == null)
                {
                    graphics.DrawImageUnscaled(gump, 0, 0);

                    return true;
                }

                //
                // GetGump hands back the cached bitmap owned by Ultima, so
                // clone it before applying the hue to the clone.
                //
                using (Bitmap tinted = gump.Clone(
                    new Rectangle(0, 0, gump.Width, gump.Height),
                    PixelFormat.Format32bppArgb))
                {
                    colorHue.ApplyTo(tinted, partialHue);

                    graphics.DrawImageUnscaled(tinted, 0, 0);
                }
            }
            catch
            {
                graphics.DrawImageUnscaled(gump, 0, 0);
            }

            return true;
        }

        private static Bitmap LoadGump(int index)
        {
            if (index < 0)
            {
                return null;
            }

            try
            {
                return Ultima.Gumps.GetGump(index);
            }
            catch
            {
                return null;
            }
        }

        private static bool HasGumpData(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) ||
                !Directory.Exists(directory))
            {
                return false;
            }

            return
                File.Exists(Path.Combine(directory, "gumpartLegacyMUL.uop")) ||
                File.Exists(Path.Combine(directory, "gumpart.mul")) ||
                File.Exists(Path.Combine(directory, "gumpidx.mul"));
        }
    }
}
