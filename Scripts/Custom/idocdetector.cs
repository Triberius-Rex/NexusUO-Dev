/* Fully Ported and Optimized for the TrueUO Native Linux Engine Core */
using Server.Multis;
using Server.Network;
using System;
using System.Collections.Generic;
using Server.Regions;

namespace Server.Items
{
    public class IDOCDetector : Item
    {
        private const int _Red = 0x26;
        private const int _Yellow = 0x35;
        private const int _Green = 0x55B;

        public override bool ForceShowProperties => true;

        private static Timer m_Timer { get; set; }
        private static List<IDOCDetector> m_Detectors { get; set; }
        private static Dictionary<Mobile, DateTime> m_Cooldown { get; set; }

        [Constructable]
        public IDOCDetector() : base(8928)
        {
            Name = "Housing Assessor";
            Movable = false;
            Weight = 0;

            if (m_Detectors == null)
            {
                m_Detectors = new List<IDOCDetector>();
            }

            m_Detectors.Add(this);

            if (m_Timer == null)
            {
                m_Timer = Timer.DelayCall(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5), OnTick);
                m_Timer.Start();
            }
        }

        public override void OnDoubleClick(Mobile m)
        {
            if (m == null || m.Deleted) return;

            if (m_Cooldown == null || !m_Cooldown.ContainsKey(m) || m_Cooldown[m] < DateTime.UtcNow)
            {
                if (m.InRange(Location, 3))
                {
                    int count = GetHouseCount();
                    int iCount = GetIDOCCount();
                    int gCount = GetGreatlyCount();

                    PrivateOverheadMessage(MessageType.Regular, 453, false, 
                        $"There are currently {count} placed houses with {iCount} in danger of collapsing and {gCount} that are greatly worn.", 
                        m.NetState);

                    if (m_Cooldown == null)
                    {
                        m_Cooldown = new Dictionary<Mobile, DateTime>();
                    }

                    m_Cooldown[m] = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                    Defrag();
                }
                else
                {
                    m.SendLocalizedMessage(500446); // That is too far away.
                }
            }
            else
            {
                m.SendMessage("You must wait a moment before using this again."); 
            }
        }

        private static void Defrag()
        {
            if (m_Cooldown == null || m_Cooldown.Count == 0)
                return;

            List<Mobile> toRemove = new List<Mobile>();

            foreach (KeyValuePair<Mobile, DateTime> kvp in m_Cooldown)
            {
                if (kvp.Value < DateTime.UtcNow)
                {
                    toRemove.Add(kvp.Key);
                }
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                m_Cooldown.Remove(toRemove[i]);
            }

            // Direct collection allocation cleaning without the legacy ColUtility wrapper dependency
            toRemove.Clear();
        }

        private static int GetHouseCount()
        {
            if (BaseHouse.AllHouses == null || BaseHouse.AllHouses.Count == 0)
                return 0;

            int count = 0;
            for (int index = 0; index < BaseHouse.AllHouses.Count; index++)
            {
                BaseHouse h = BaseHouse.AllHouses[index];

                // Modernized TrueUO region validation hook syntax check
                if (h != null && h.Map != null && h.Map != Map.Internal && h.Region != null && !h.Region.IsPartOf(typeof(GreenAcres)))
                {
                    count++;
                }
            }
            return count;
        }

        private static int GetIDOCCount()
        {
            if (BaseHouse.AllHouses == null || BaseHouse.AllHouses.Count == 0)
                return 0;

            int count = 0;
            for (int index = 0; index < BaseHouse.AllHouses.Count; index++)
            {
                BaseHouse h = BaseHouse.AllHouses[index];

                if (h != null && h.DecayLevel == DecayLevel.IDOC && h.Map != null && h.Map != Map.Internal && h.Region != null && !h.Region.IsPartOf(typeof(GreenAcres)))
                {
                    count++;
                }
            }
            return count;
        }

        private static int GetGreatlyCount()
        {
            if (BaseHouse.AllHouses == null || BaseHouse.AllHouses.Count == 0)
                return 0;

            int count = 0;
            for (int index = 0; index < BaseHouse.AllHouses.Count; index++)
            {
                BaseHouse h = BaseHouse.AllHouses[index];

                if (h != null && h.DecayLevel == DecayLevel.Greatly && h.Map != null && h.Map != Map.Internal && h.Region != null && !h.Region.IsPartOf(typeof(GreenAcres)))
                {
                    count++;
                }
            }
            return count;
        }

        public override void GetProperties(ObjectPropertyList list)
        {
            base.GetProperties(list);
            list.Add("Double Click: Assesses the state of house decay");
        }

        public override void Delete()
        {
            base.Delete();

            if (m_Detectors != null)
            {
                m_Detectors.Remove(this);

                if (m_Detectors.Count == 0)
                {
                    if (m_Timer != null)
                    {
                        m_Timer.Stop();
                        m_Timer = null;
                    }
                    m_Detectors = null;
                }
            }
        }

        public IDOCDetector(Serial serial) : base(serial)
        {
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write((int)0); // Added tracking version integer pass
            Defrag();
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();

            if (m_Detectors == null)
            {
                m_Detectors = new List<IDOCDetector>();
            }

            m_Detectors.Add(this);

            if (m_Timer == null)
            {
                m_Timer = Timer.DelayCall(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5), OnTick);
                m_Timer.Start();
            }
        }

        private static void OnTick()
        {
            if (m_Detectors == null || m_Detectors.Count == 0)
            {
                if (m_Timer != null)
                {
                    m_Timer.Stop();
                    m_Timer = null;
                }
                return;
            }

            // High-performance caching variable updates outside the iteration loop parameters
            int idocCount = GetIDOCCount();
            int greatlyCount = GetGreatlyCount();

            for (int index = 0; index < m_Detectors.Count; index++)
            {
                IDOCDetector d = m_Detectors[index];
                if (d == null || d.Deleted) continue;

                if (idocCount > 0 && d.Hue != _Red)
                {
                    d.Hue = _Red;
                }
                else if (greatlyCount > 0 && idocCount == 0 && d.Hue != _Yellow)
                {
                    d.Hue = _Yellow;
                }
                else if (greatlyCount == 0 && idocCount == 0 && d.Hue != _Green)
                {
                    d.Hue = _Green;
                }
            }
        }
    }
}
