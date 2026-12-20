using System;
using System.Collections.Generic;
using Server.ContextMenus;
using Server.Misc;
using Server.Multis;
using Server;
using Server.Gumps;
using Server.Mobiles;
using Server.Network;
using Server.Spells;

namespace Server.Items
{
    public class CrystalPortal : Item, ISecurable
    {
        public override int LabelNumber => 1113945; // Crystal Portal

        private SecureLevel m_Level;

        [CommandProperty(AccessLevel.GameMaster)]
        public SecureLevel Level
        {
            get => m_Level;
            set => m_Level = value;
        }

        [Constructable]
        public CrystalPortal() : base(0x468B)
        {
            Weight = 5.0;
            Movable = true;
            LootType = LootType.Blessed;
        }

        public CrystalPortal(Serial serial) : base(serial)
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

            if (Engines.VvV.VvVSigil.ExistsOn(m) || WeightOverloading.IsOverloaded(m))
            {
                if (message) m.SendMessage("You cannot use this in your current state.");
                return false;
            }

            if (m.Criminal || SpellHelper.CheckCombat(m) || m.Spell != null)
            {
                if (message) m.SendMessage("You are too busy or criminally flagged to flee.");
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
                m.CloseGump(typeof(CrystalPortalInteractiveGump));
                m.SendGump(new CrystalPortalInteractiveGump(m, this, 0));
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

    public class CrystalPortalInteractiveGump : Gump
    {
        private readonly CrystalPortal _portal;
        private readonly int _activeFacet;

        private static readonly string[][] Moongates = {
            new[] { "Moonglow", "Britain", "Jhelom", "Yew", "Minoc", "Trinsic", "Skara Brae", "New Magincia", "New Haven", "Vesper" },
            new[] { "Moonglow", "Britain", "Jhelom", "Yew", "Minoc", "Trinsic", "Skara Brae", "New Magincia", "Buc's Den", "Vesper" },
            new[] { "Compassion", "Honesty", "Honor", "Humility", "Justice", "Sacrifice", "Spirituality", "Valor", "Chaos" },
            new[] { "Luna", "Umbra" },
            new[] { "Isamu-Jima", "Makoto-Jima", "Homare-Jima" },
            new[] { "Royal City", "Valley of Eodon" }
        };

        private static readonly string[][] Banks = {
            new[] { "Britain", "Buc's Den", "Cove", "Delucia", "Haven", "Jhelom", "New Magincia", "Minoc", "Moonglow", "Nujel'm", "Papua", "Serpent's Hold", "Skara Brae", "Trinsic", "Vesper", "Wind", "Yew" },
            new[] { "Britain", "Buc's Den", "Cove", "Delucia", "Ocllo", "Jhelom", "New Magincia", "Minoc", "Moonglow", "Nujel'm", "Ocllo", "Papua", "Serpent's Hold", "Skara Brae", "Trinsic", "Vesper", "Wind", "Yew" },
            new[] { "Ilshenar" },
            new[] { "Luna", "Umbra" },
            new[] { "Zento" },
            new[] { "Royal City" }
        };

        private static readonly Point3D[] TramGates = { new(4468, 1283, 5), new(1337, 1997, 5), new(1496, 3773, 0), new(772, 752, 5), new(2702, 692, 5), new(1829, 2948, -20), new(644, 2067, 5), new(3564, 2139, 34), new(3764, 2771, 50), new(2702, 692, 5) };
        private static readonly Point3D[] FelGates = { new(4468, 1283, 5), new(1337, 1997, 5), new(1496, 3773, 0), new(772, 752, 5), new(2702, 692, 5), new(1829, 2948, -20), new(644, 2067, 5), new(3564, 2139, 34), new(2712, 2234, 0), new(2702, 692, 5) };
        private static readonly Point3D[] IlshGates = { new(1216, 467, -13), new(723, 1366, -60), new(745, 724, -28), new(282, 1016, 0), new(988, 1011, -32), new(1175, 1286, -30), new(1533, 1340, -3), new(528, 216, -45), new(1722, 218, 96) };
        private static readonly Point3D[] MalasGates = { new(1016, 527, -65), new(1998, 1386, -85) };
        private static readonly Point3D[] TokunoGates = { new(1170, 998, 41), new(803, 1204, 25), new(271, 628, 15) };
        private static readonly Point3D[] TerMurGates = { new(852, 3526, 0), new(721, 1863, 40) };

        private static readonly Point3D[] TramBanks = { new(1434, 1699, 2), new(2724, 2192, 0), new(2238, 1195, 0), new(5274, 3991, 37), new(3500, 2571, 14), new(1417, 3821, 0), new(3792, 2232, 20), new(2498, 561, 0), new(4471, 1177, 0), new(3770, 1308, 0), new(5675, 3144, 12), new(2895, 3479, 15), new(596, 2138, 0), new(1823, 2821, 0), new(2899, 676, 0), new(5345, 93, 15), new(643, 858, 0) };
        private static readonly Point3D[] FelBanks = { new(1434, 1699, 2), new(2724, 2192, 0), new(2238, 1195, 0), new(5274, 3991, 37), new(3687, 2523, 0), new(1417, 3821, 0), new(3792, 2232, 20), new(2498, 561, 0), new(4471, 1177, 0), new(3770, 1308, 0), new(3687, 2523, 0), new(5675, 3144, 12), new(2895, 3479, 15), new(596, 2138, 0), new(1823, 2821, 0), new(2899, 676, 0), new(1361, 895, 0), new(643, 858, 0) };
        private static readonly Point3D[] MalasBanks = { new(1015, 527, -65), new(1997, 1386, -85) };

        public CrystalPortalInteractiveGump(Mobile from, CrystalPortal portal, int facet) : base(50, 50)
        {
            _portal = portal; _activeFacet = facet;
            AddPage(0);

            // Hand-stitched custom tile border outline matrix
            AddImageTiled(12, 11, 420, 542, 1759);  // Flat inner black canvas
            AddImageTiled(12, 0, 420, 11, 1756);    // Top wood line
            AddImageTiled(0, 11, 12, 542, 1758);    // Left wood line

            // --- FIXED: CHAINS MULTIPLE SLICES TO EXTEND VISIBLE BORDERS COMPLETELY ---
            // Stitches the right-hand side vertical border down the Y axis
            AddImage(432, 11, 1760);
            AddImage(432, 120, 1760);
            AddImage(432, 230, 1760);
            AddImage(432, 340, 1760);
            AddImage(432, 350, 1760);

            // Stitches the bottom horizontal border across the X axis
            AddImage(12, 553, 1762);
            AddImage(120, 553, 1762);
            AddImage(180, 553, 1762);
            //AddImage(235, 553, 1762);


            AddImage(0, 0, 1755);    // Top-Left corner cap
            AddImage(432, 0, 1757);  // Top-Right corner cap
            AddImage(0, 553, 1761);  // Bottom-Left corner cap
            AddImage(432, 553, 1763); // Bottom-Right corner cap

            // Shimmering Title Glass Orbs Artwork
            AddItem(125, 12, 0x468B); AddItem(285, 12, 0x468B);
            AddLabel(175, 18, 0x481, "Crystal Portal");
            // --- FIXED: APPLIES SPECIFIC PX SHIFT LEFT FOR LONGER LABELS ---
            string[] tabs = { "Trammel", "Felucca", "Ilshenar", "Malas", "Tokuno Islands", "Ter Mur & Eodon" };
            int[] xs = { 12, 152, 292, 12, 152, 292 }; int[] ys = { 46, 46, 46, 77, 77, 77 };
            for (int i = 0; i < tabs.Length; i++)
            {
                int tGump = (_activeFacet == i) ? 0x637 : 0x636;
                AddButton(xs[i], ys[i], tGump, tGump, 10 + i, GumpButtonType.Reply, 0);

                // Index 5 represents Ter Mur & Eodon which gets shifted hard-left
                int textXOffset = (i == 5) ? xs[i] + 4 : xs[i] + (140 - (tabs[i].Length * 6)) / 2;
                AddLabel(Math.Max(xs[i] + 2, textXOffset), ys[i] + 6, 0, tabs[i]); // Always Black
            }

            AddLabel(45, 135, 0x56, "Moongates"); AddLabel(245, 135, 0x56, "Banks");

            // Populates Blue Selection Marbles Grid Spacing Loop 
            for (int i = 0; i < Moongates[_activeFacet].Length; i++)
            {
                AddButton(40, 165 + (i * 22), 0x4B9, 0x4BA, 100 + i, GumpButtonType.Reply, 0);
                AddLabel(65, 162 + (i * 22), 0x481, Moongates[_activeFacet][i]);
            }
            for (int i = 0; i < Banks[_activeFacet].Length; i++)
            {
                AddButton(230, 165 + (i * 22), 0x4B9, 0x4BA, 500 + i, GumpButtonType.Reply, 0);
                AddLabel(255, 162 + (i * 22), 0x481, Banks[_activeFacet][i]);
            }
        }


        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;
            if (from == null || _portal == null || !_portal.ValidateUse(from, true))
                return;

            int bid = info.ButtonID;

            if (bid >= 10 && bid <= 15)
            {
                from.SendGump(new CrystalPortalInteractiveGump(from, _portal, bid - 10));
                return;
            }

            Map targetMap = _activeFacet switch
            {
                0 => Map.Trammel,
                1 => Map.Felucca,
                2 => Map.Ilshenar,
                3 => Map.Malas,
                4 => Map.Tokuno,
                5 => Map.TerMur,
                _ => Map.Internal
            };
            Point3D targetLoc = Point3D.Zero;

            if (bid >= 100 && bid < 200)
            {
                int idx = bid - 100;
                targetLoc = _activeFacet switch
                {
                    0 => TramGates[idx],
                    1 => FelGates[idx],
                    2 => IlshGates[idx],
                    3 => MalasGates[idx],
                    4 => TokunoGates[idx],
                    _ => TerMurGates[idx]
                };
            }
            else if (bid >= 500 && bid < 600)
            {
                int idx = bid - 500;
                targetLoc = _activeFacet switch
                {
                    0 => TramBanks[idx],
                    1 => FelBanks[idx],
                    2 => new(1232, 557, -19),
                    3 => MalasBanks[idx],
                    4 => new(741, 1261, 30),
                    _ => new(851, 3526, 0)
                };
            }

            if (targetLoc == Point3D.Zero || targetMap == Map.Internal)
                return;

            if (!from.Alive)
            {
                from.SendLocalizedMessage(1005565, "", 0x22);
            }
            else if (from.Region.IsPartOf<Regions.Jail>())
            {
                from.SendMessage(0x22, "You cannot escape jail using this portal.");
            }
            else
            {
                Server.Effects.SendLocationEffect(from.Location, from.Map, 0x3728, 10, 10);
                Server.Effects.PlaySound(from.Location, from.Map, 0x1FE);

                from.Location = targetLoc;
                from.Map = targetMap;

                Server.Effects.SendLocationEffect(from.Location, from.Map, 0x3728, 10, 10);
                Server.Effects.PlaySound(from.Location, from.Map, 0x1FE);
            }
        }
    }
}

