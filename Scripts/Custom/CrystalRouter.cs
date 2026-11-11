using System;
using System.Collections.Generic;
using Server.Mobiles;
using Server.Items;
using Server.Network;

namespace Server.Engines.CommunicationCrystals
{
    public static class CrystalRouter
    {
        private static readonly List<CommunicationCrystal> m_WorldCrystals = new List<CommunicationCrystal>();

        public static void Configure()
        {
            EventSink.Speech += OnSpeechTransmit;
            Timer.DelayCall(TimeSpan.FromMinutes(5.0), TimeSpan.FromMinutes(5.0), ScavengeCrystals);
        }

        public static void RegisterCrystal(CommunicationCrystal crystal)
        {
            if (crystal != null && !m_WorldCrystals.Contains(crystal))
                m_WorldCrystals.Add(crystal);
        }

        public static void UnregisterCrystal(CommunicationCrystal crystal)
        {
            if (crystal != null)
                m_WorldCrystals.Remove(crystal);
        }

        private static void ScavengeCrystals()
        {
            m_WorldCrystals.RemoveAll(c => c == null || c.Deleted);
        }

        private static void OnSpeechTransmit(SpeechEventArgs e)
        {
            Mobile speaker = e.Mobile;
            if (speaker == null || string.IsNullOrWhiteSpace(e.Speech)) return;
            if (e.Speech.StartsWith("[") || e.Speech.StartsWith("]")) return;

            if (speaker.Backpack != null)
            {
                foreach (Item item in speaker.Backpack.Items)
                {
                    if (item is CommunicationCrystal crystal && crystal.Active && crystal.Mode != CrystalMode.ReceiveOnly)
                    {
                        // ⭐ PASS PARAMETER: Read anonymity flag state from transmitting tool
                        BroadcastToFrequency(speaker, crystal.Frequency, e.Speech, crystal.AppendName);
                        return;
                    }
                }
            }

            foreach (Item item in speaker.GetItemsInRange(3))
            {
                if (item is CommunicationCrystal groundCrystal && groundCrystal.Active && groundCrystal.Mode != CrystalMode.ReceiveOnly)
                {
                    BroadcastToFrequency(speaker, groundCrystal.Frequency, e.Speech, groundCrystal.AppendName);
                    return;
                }
            }
        }

        private static void BroadcastToFrequency(Mobile speaker, int frequency, string text, bool appendName)
        {
            m_WorldCrystals.RemoveAll(c => c == null || c.Deleted);

            foreach (CommunicationCrystal crystal in m_WorldCrystals)
            {
                if (!crystal.Active || crystal.Frequency != frequency || crystal.Mode == CrystalMode.BroadcastOnly) 
                    continue;

                // --- PATHWAY A: RECEIVER IS IN A PLAYER'S BACKPACK ---
                if (crystal.RootParent is Mobile listener)
                {
                    if (listener == speaker) continue;

                    // ⭐ EVALUATE: Isolate name prefixes depending on anonymity toggle choices
                    string formattedMessage = appendName ? $"[Crystal Ch. {frequency}] {speaker.Name}: {text}" : $"[Crystal Ch. {frequency}]: {text}";
                    
                    listener.SendMessage(0x35, formattedMessage);
                    listener.PlaySound(0x4A6);
                }
                // --- PATHWAY B: RECEIVER IS SITTING ON THE GROUND ---
                else if (crystal.Parent == null && crystal.Map != null && crystal.Map != Map.Internal)
                {
                    // ⭐ EVALUATE: Clean name labels or output raw strings overhead completely silently
                    string overheadText = appendName ? $"{speaker.Name}: {text}" : text;
                    
                    crystal.PublicOverheadMessage(MessageType.Regular, 0x35, false, overheadText);
                }
            }
        }
    }
}
