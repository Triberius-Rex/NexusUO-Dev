using System;
using System.Collections.Generic;
using Server.ContextMenus;
using Server.Misc;
using Server.Gumps;
using Server.Mobiles;
using Server.Multis;
using Server.Network;
using Server.Spells;
using Server.Regions;

namespace Server.Items
{
    public class CorruptedCrystalPortal : Item, ISecurable
    {
        public override int LabelNumber => 1150074; // Corrupted Crystal Portal

        private SecureLevel m_Level;

        [CommandProperty(AccessLevel.GameMaster)]
        public SecureLevel Level
        {
            get => m_Level;
            set => m_Level = value;
        }

        [Constructable]
        public CorruptedCrystalPortal() : base(0x468A)
        {
            Hue = 2601;
            Weight = 1.0;
            Movable = true;
            LootType = LootType.Blessed;
        }

        public CorruptedCrystalPortal(Serial serial) : base(serial)
        {
        }

        public override void GetContextMenuEntries(Mobile from,
            List<ContextMenuEntry> list)
        {
            base.GetContextMenuEntries(from, list);
            SetSecureLevelEntry.AddTo(from, this, list);
        }
        public virtual bool ValidateUse(Mobile m, bool message)
        {
            BaseHouse house = BaseHouse.FindHouseAt(this);
            if (house == null || !IsLockedDown)
            {
                if (message) m.SendMessage("This must be locked down in a house to use!");
                return false;
            }

            if (!house.HasSecureAccess(m, m_Level))
            {
                if (message) m.SendLocalizedMessage(503301, "", 0x22);
                return false;
            }

            if (Server.Factions.Sigil.ExistsOn(m))
            {
                if (message) m.SendLocalizedMessage(1061632); // You can't do that while carrying the sigil.
                return false;
            }

            if (WeightOverloading.IsOverloaded(m))
            {
                if (message) m.SendLocalizedMessage(502359, "", 0x22);
                return false;
            }

            if (m.Criminal)
            {
                if (message) m.SendLocalizedMessage(1005561, "", 0x22);
                return false;
            }

            if (SpellHelper.CheckCombat(m) || m.Spell != null)
            {
                if (message) m.SendMessage("You are too busy or in combat.");
                return false;
            }

            if (Server.Engines.CityLoyalty.CityTradeSystem.HasTrade(m))
            {
                if (message) m.SendLocalizedMessage(1151733);
                return false;
            }

            return true;
        }

        public override void OnDoubleClick(Mobile m)
        {
            if (!m.InRange(Location, 3))
            {
                m.LocalOverheadMessage(MessageType.Regular, 0x3B2, 1019045);
                return;
            }

            if (ValidateUse(m, true))
            {
                m.CloseGump(typeof(CorruptedCrystalPortalGump));
                m.SendGump(new CorruptedCrystalPortalGump(m, this, 0));
            }
        }

        public virtual void OnTeleport(Mobile m, Point3D loc, Map map)
        {
            if (m == null || loc == Point3D.Zero || map == null || map == Map.Internal) return;

            Effects.SendLocationEffect(m.Location, m.Map, 0x3728, 10, 10);
            Effects.PlaySound(m.Location, m.Map, 0x1FE);

            BaseCreature.TeleportPets(m, loc, map);
            m.MoveToWorld(loc, map);

            Effects.SendLocationEffect(m.Location, m.Map, 0x3728, 10, 10);
            Effects.PlaySound(m.Location, m.Map, 0x1FE);
        }
        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(1);
            writer.WriteEncodedInt((int)m_Level);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            m_Level = (SecureLevel)reader.ReadEncodedInt();
        }
    }

    public class CorruptedCrystalPortalGump : Gump
    {
        private readonly CorruptedCrystalPortal _portal;
        private readonly int _activeFacet;

        private static readonly string[][] Dungeons = {
            new[] { "Trammel", "Covetous", "Deceit", "Despise", "Destard", "Ice", "Fire", "Hythloth", "Orc", "Shame", "Wrong", "Wind", "Blighted Grove", "Painted Caves", "The Palace of Paroxysmus", "The Prism of Light", "Sanctuary", "Castle Blackthorn", "Underworld" },
            new[] { "Felucca", "Covetous", "Deceit", "Despise", "Destard", "Ice", "Fire", "Hythloth", "Orc", "Shame", "Wrong", "Wind", "Blighted Grove", "Painted Caves", "The Prism of Light", "Sanctuary", "Castle Blackthorn" },
            new[] { "Malas", "Doom", "Bedlam", "Labyrinth" },
            new[] { "Tokuno Islands", "The Citadel", "Fan Dancer Dojo", "Yomotsu Mines" },
            new[] { "Ter Mur & Eodon", "Stygian Abyss" }
        };

        private static readonly Point3D[] TramDung = { new(2499, 920, 0), new(4110, 435, 5), new(1298, 1080, 0), new(1176, 2637, 0), new(1999, 81, 4), new(2923, 3407, 8), new(4721, 3822, 0), new(1019, 1431, 0), new(514, 1561, 0), new(2043, 238, 10), new(1362, 896, 0), new(586, 1643, -5), new(1716, 2993, 0), new(5576, 3018, 25), new(3784, 1097, 14), new(764, 1646, 0), new(1521, 1509, 0), new(4195, 3265, 5) };
        private static readonly Point3D[] FelDung = { new(2499, 920, 0), new(4110, 435, 5), new(1298, 1080, 0), new(1176, 2637, 0), new(1999, 81, 4), new(2923, 3407, 8), new(4721, 3822, 0), new(1019, 1431, 0), new(514, 1561, 0), new(2043, 238, 10), new(1362, 896, 0), new(586, 1643, -5), new(1716, 2993, 0), new(3784, 1097, 14), new(796, 1613, 0), new(1521, 1509, 0) };
        private static readonly Point3D[] MalasDung = { new(2366, 1268, -85), new(2084, 1372, -75), new(1732, 979, -80) };
        private static readonly Point3D[] TokunoDung = { new(1351, 768, 6), new(977, 218, 23), new(259, 785, 64) };
        private static readonly Point3D[] TerMurDung = { new(997, 3843, -41) };

        public CorruptedCrystalPortalGump(Mobile from, CorruptedCrystalPortal portal, int facet) : base(50, 50)
        {
            _portal = portal; _activeFacet = facet;
            AddPage(0);

            // --- FIXED: MATHEMATICALLY SEALED EDGE BOUNDARIES AND HEIGHTS ---
            AddImageTiled(12, 11, 408, 386, 1759);  // Flat inner black canvas
            AddImageTiled(12, 0, 408, 11, 1756);    // Top wood line
            AddImageTiled(0, 11, 12, 386, 1758);    // Left wood line

            // --- FIXED: RIGHT BORDER SEALS FLUSH AT X: 420 ---
            AddImage(420, 11, 1760);
            AddImage(420, 130, 1760);
            AddImage(420, 209, 1760);

            // --- FIXED: BOTTOM BORDER SHIFTED UP TO SEAL FLUSH AT Y: 397 ---
            AddImage(12, 397, 1762);
            AddImage(123, 397, 1762);
            AddImage(163, 397, 1762);
            //AddImage(260, 397, 1762);

            // Anchors all four framing caps cleanly inside the new boundaries
            AddImage(0, 0, 1755);
            AddImage(420, 0, 1757);  // Top-Right cap aligned to X: 420
            AddImage(0, 397, 1761);  // Bottom-Left cap raised to Y: 397
            AddImage(420, 397, 1763); // Bottom-Right cap sealed perfectly

            // Spinning crystal item art nodes dyed to hue 2601
            AddItem(115, 12, 0x468A, 2601);
            AddItem(295, 12, 0x468A, 2601);
            AddLabel(150, 18, 0x481, "Corrupted Crystal Portal");
            // Parchment scroll tabs mapped tightly into a clean 2 row centered block
            string[] tabs = { "Trammel", "Felucca", "Malas", "Tokuno Islands", "Ter Mur & Eodon" };
            int[] xs = { 12, 152, 292, 80, 220 }; int[] ys = { 46, 46, 46, 77, 77 };
            for (int i = 0; i < tabs.Length; i++)
            {
                int tGump = (_activeFacet == i) ? 0x637 : 0x636;
                AddButton(xs[i], ys[i], tGump, tGump, 10 + i, GumpButtonType.Reply, 0);

                int textXOffset = (i == 4) ? xs[i] + 4 : xs[i] + (140 - (tabs[i].Length * 6)) / 2;
                AddLabel(Math.Max(xs[i] + 2, textXOffset), ys[i] + 6, 0, tabs[i]); // Always Black
            }

            AddLabel(160, 135, 0x56, "Choose Your Destination");

            // Two-column destination grid loop matching layout metrics
            int numDungeons = Dungeons[_activeFacet].Length - 1;
            int perColumn = (numDungeons + 1) / 2;

            for (int i = 0; i < numDungeons; i++)
            {
                int col = i / perColumn; int row = i % perColumn;
                int xOffset = col == 0 ? 50 : 240;

                AddButton(xOffset, 165 + (row * 22), 0x4B9, 0x4BA, 100 + i, GumpButtonType.Reply, 0);
                AddLabel(xOffset + 25, 162 + (row * 22), 0x481, Dungeons[_activeFacet][i + 1]);
            }
        }
        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile; if (from == null || _portal == null || !_portal.ValidateUse(from, true)) return;
            int bid = info.ButtonID;

            if (bid >= 10 && bid <= 14)
            {
                from.SendGump(new CorruptedCrystalPortalGump(from, _portal, bid - 10));
                return;
            }

            Map targetMap = _activeFacet switch { 0 => Map.Trammel, 1 => Map.Felucca, 2 => Map.Malas, 3 => Map.Tokuno, _ => Map.TerMur };
            Point3D targetLoc = Point3D.Zero;

            if (bid >= 100 && bid < 200)
            {
                int idx = bid - 100;
                if (idx >= (Dungeons[_activeFacet].Length - 1)) return;

                targetLoc = _activeFacet switch { 0 => TramDung[idx], 1 => FelDung[idx], 2 => MalasDung[idx], 3 => TokunoDung[idx], _ => TerMurDung[idx] };
            }

            if (targetLoc == Point3D.Zero) return;

            if (targetMap == Map.Felucca)
            {
                bool isT2ABox = (targetLoc.X >= 5120 && targetLoc.X <= 6144 && targetLoc.Y >= 2304 && targetLoc.Y <= 4096);

                if (isT2ABox || from.Region.IsPartOf<DungeonRegion>())
                {
                    from.SendMessage(0x22, "A strange magical dampening in Felucca prevents access into this depth.");
                    return;
                }
            }

            if (_activeFacet == 4 && bid == 100 && from is PlayerMobile pm && !pm.AbyssEntry)
            {
                from.SendLocalizedMessage(1112226);
                return;
            }

            if (SpellHelper.CheckTravel(from, targetMap, targetLoc, TravelCheckType.GateTo))
                _portal.OnTeleport(from, targetLoc, targetMap);
            else if (bid != 0)
                from.SendMessage(0x22, "You cannot teleport to that destination zone.");
        }
    }
}
