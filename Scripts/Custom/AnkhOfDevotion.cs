using System;
using Server;
using Server.Gumps;
using Server.Items;
using Server.Mobiles;
using Server.Network;

namespace Server.Items
{
    public class AnkhOfDevotion : Item
    {
        [Constructable]
        public AnkhOfDevotion() : base(0x99C7)
        {
            Name = "Ankh of Devotion";
            Hue = 2075;
            Weight = 1.0;
            Movable = false; // Locked in place by default
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Deleted)
                return;

            if (from.InRange(this.GetWorldLocation(), 3))
            {
                from.CloseGump(typeof(AnkhOfDevotionGump));
                from.SendGump(new AnkhOfDevotionGump(this));
            }
            else
            {
                from.SendMessage("You are too far away to use that.");
            }
        }

        public AnkhOfDevotion(Serial serial) : base(serial)
        {
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write((int)0); // Version tracker layout
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
        }
    }
    public class AnkhOfDevotionGump : Gump
    {
        private readonly Item _ankh;

        public AnkhOfDevotionGump(Item ankh) : base(50, 50)
        {
            _ankh = ankh;

            AddPage(0);

            // Custom background tile matrix layout
            AddImageTiled(0, 0, 350, 440, 1759);
            AddImage(0, 0, 1755);
            AddImage(10, 0, 1756); AddImage(65, 0, 1756);
            AddImage(335, 0, 1757);
            AddImage(0, 10, 1758); AddImage(0, 50, 1758); AddImage(0, 200, 1758);
            AddImage(335, 200, 1760); AddImage(335, 50, 1760); AddImage(335, 10, 1760);
            AddImage(0, 440, 1761);
            AddImage(10, 440, 1762); AddImage(65, 440, 1762);
            AddImage(335, 440, 1763);

            AddLabel(100, 20, 2049, "Select your destination:");

            // Trammel Region Coordinates Layout Block
            AddLabel(20, 50, 310, "Trammel");
            string[] trammelShrines = new string[]
            {
                "Shrine of Compassion", "Shrine of Honesty", "Shrine of Honor",
                "Shrine of Humility", "Shrine of Justice", "Shrine of Sacrifice",
                "Shrine of Spirituality", "Shrine of Valor", "Shrine of Chaos"
            };

            for (int i = 0; i < trammelShrines.Length; i++)
            {
                AddButton(10, 80 + (i * 20), 2103, 2104, i + 1, GumpButtonType.Reply, 0);
                AddLabel(40, 80 + (i * 20), 310, trammelShrines[i]);
            }

            // Felucca Region Coordinates Layout Block
            AddLabel(200, 50, 462, "Felucca");
            for (int i = 0; i < trammelShrines.Length; i++)
            {
                AddButton(190, 80 + (i * 20), 2103, 2104, i + 101, GumpButtonType.Reply, 0);
                AddLabel(220, 80 + (i * 20), 462, trammelShrines[i]);
            }

            // Tokuno Islands Region Coordinates Layout Block
            AddLabel(20, 280, 2212, "Tokuno Islands");
            string[] tokunoShrines = new string[] { "Shrine of Homare", "Shrine of Isamu", "Shrine of Makoto" };
            for (int i = 0; i < tokunoShrines.Length; i++)
            {
                AddButton(10, 310 + (i * 20), 2103, 2104, i + 201, GumpButtonType.Reply, 0);
                AddLabel(40, 310 + (i * 20), 2212, tokunoShrines[i]);
            }
        }
        public override void OnResponse(NetState sender, RelayInfo info)
        {
            if (sender == null || info == null) return;
            Mobile from = sender.Mobile;
            if (from == null || from.Deleted) return;

            // Proximity verification rule enforcer
            if (_ankh == null || !from.InRange(_ankh.GetWorldLocation(), 3))
            {
                from.SendMessage("You are too far from the Ankh to use it.");
                return;
            }

            int buttonID = info.ButtonID;
            Map targetMap = null; Point3D targetLoc = Point3D.Zero;

            switch (buttonID)
            {
                case 1: targetMap = Map.Trammel; targetLoc = new Point3D(1857, 872, 0); break;
                case 2: targetMap = Map.Trammel; targetLoc = new Point3D(4216, 564, 36); break;
                case 3: targetMap = Map.Trammel; targetLoc = new Point3D(1730, 3528, 3); break;
                case 4: targetMap = Map.Trammel; targetLoc = new Point3D(4276, 3697, 0); break;
                case 5: targetMap = Map.Trammel; targetLoc = new Point3D(1301, 641, 15); break;
                case 6: targetMap = Map.Trammel; targetLoc = new Point3D(3355, 298, 9); break;
                case 7: targetMap = Map.Trammel; targetLoc = new Point3D(1603, 2489, 4); break;
                case 8: targetMap = Map.Trammel; targetLoc = new Point3D(2495, 3931, 0); break;
                case 9: targetMap = Map.Trammel; targetLoc = new Point3D(1461, 844, 0); break;

                case 101: targetMap = Map.Felucca; targetLoc = new Point3D(1857, 872, 0); break;
                case 102: targetMap = Map.Felucca; targetLoc = new Point3D(4216, 564, 36); break;
                case 103: targetMap = Map.Felucca; targetLoc = new Point3D(1730, 3528, 3); break;
                case 104: targetMap = Map.Felucca; targetLoc = new Point3D(4276, 3697, 0); break;
                case 105: targetMap = Map.Felucca; targetLoc = new Point3D(1301, 641, 15); break;
                case 106: targetMap = Map.Felucca; targetLoc = new Point3D(3355, 298, 9); break;
                case 107: targetMap = Map.Felucca; targetLoc = new Point3D(1603, 2489, 4); break;
                case 108: targetMap = Map.Felucca; targetLoc = new Point3D(2495, 3931, 0); break;
                case 109: targetMap = Map.Felucca; targetLoc = new Point3D(1461, 844, 0); break;

                case 201: targetMap = Map.Tokuno; targetLoc = new Point3D(288, 711, 55); break;
                case 202: targetMap = Map.Tokuno; targetLoc = new Point3D(1044, 517, 15); break;
                case 203: targetMap = Map.Tokuno; targetLoc = new Point3D(718, 1162, 25); break;

                default: return;
            }

            if (targetMap != null && targetLoc != Point3D.Zero)
            {
                BaseCreature.TeleportPets(from, targetLoc, targetMap);
                from.MoveToWorld(targetLoc, targetMap);
            }
        }
    }
}
