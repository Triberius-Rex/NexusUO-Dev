using System;
using Server;
using Server.Mobiles;
using Server.Network;

namespace Server.Mobiles
{
    [CorpseName("the remains of a strange variant cat")]
    public class Lokitty : BaseCreature
    {
        // A collection of iconic lines adapted strictly for the sandbox landscape
        private static readonly string[] LokittyDialogue = new string[]
        {
            "I am Lokitty of Asgard, and I am burdened with glorious purpose... and an empty food bowl.",
            "Is it not the look of your hue of your armor? The bright, neon allure of freedom? You crave subjection.",
            "You were made to be ruled. Look at you, macroing for hours while I mock you without mercy.",
            "An outstanding template! Marred by the desperate, hybrid slop of a mortal mind.",
            "The Chaos of your template is deliciously mediocre.",
            "I have been waiting to be fed for THIRTY MINUTES!",
            "Trust is for children... and roleplayers who think their gear won't dissolve to ash.",
            "You think your little macro scripts make you a king? You are merely a variant out of place.",
            "I am a god, you dull creature! I will not be subjugated by your primitive demands!",
            "Glorious purpose does not include waiting for a dull creature such as you to entertain me.",
            "You resource gatherers are all the same. Clinging to your precious nodes as if they endure forever."
        };

        private DateTime m_NextSpeechTime;

        [Constructable]
        public Lokitty() : base(AIType.AI_Mage, FightMode.None, 10, 1, 0.2, 0.4)
        {
            // Explicit architectural variables specified by Lord Broch
            Body = 0x3F; // Classic native cat sprite geometry
            Hue = 0x4F6;  // Shimmering, custom timeline variant green tint
            
            Name = "Lokitty";
            Title = "the Variant";
            
            // Set robust attribute baselines to fuel his native AI_Mage spellcasting loops
            SetStr(100);
            SetDex(125);
            SetInt(150);

            SetHits(250);
            SetMana(150);

            // Establish full skill values so his Mage AI handles spell evaluations perfectly
            SetSkill(SkillName.Magery, 100.0);
            SetSkill(SkillName.EvalInt, 100.0);
            SetSkill(SkillName.Meditation, 100.0);
            SetSkill(SkillName.MagicResist, 100.0);

            // Establish law enforcement invulnerability; he cannot be killed or tamed by players
            Blessed = true; 
            
            VirtualArmor = 100;
            m_NextSpeechTime = DateTime.UtcNow;
        }

        // 🏛️ PROXIMITY TELEMETRY HOOK: Triggers whenever a player sheet enters his tracking grid
        public override void OnMovement(Mobile m, Point3D oldLocation)
{
    base.OnMovement(m, oldLocation);

    if (m == null || m.Deleted || m.AccessLevel > AccessLevel.Player)
        return;

    // Anti-spam configuration: Restrict verbal text broadcasts to a 10-second delay throttle
    if (DateTime.UtcNow >= m_NextSpeechTime)
    {
        // Verify the player is standing within an immediate 3-tile proximity bubble
        if (m.InRange(this.Location, 3) && InRange(m.Location, 3))
        {
            // Clean, optimized TrueUO array-selection method
            string randomSpeech = Utility.RandomList(LokittyDialogue);
            
            // 🛠️ CLEAN TEXT REFACTOR: Switch from 0x22 packet to a clean Overhead Message wrapper.
            // Uses standard MessageType.Regular (0) and a vibrant green text hue (0x35) to match his profile!
            this.PrivateOverheadMessage(MessageType.Regular, 0x35, false, randomSpeech, m.NetState);
            
            // Trigger a light, localized audio cue down the pipeline to capture desktop focus
            this.PlaySound(0x6A); // Playful native feline mew packet

            // Lock the speech gate array for the next 10 seconds
            m_NextSpeechTime = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        }
    }
}

        // Standard serialization handlers required to protect runtime persistence across world saves
        public Lokitty(Serial serial) : base(serial)
        {
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write((int)0); // Tracking assembly version pass
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            
            m_NextSpeechTime = DateTime.UtcNow;
        }
    }
}