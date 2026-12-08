using Server.Items;
using System;

namespace Server.Engines.EchoOfMondain
{
    // Mondain's share: gold and a gem, the "randomly generated loot" the official
    // notes describe. Solo scope, so there is no split across party members yet.
    // The Staff of Mondain is an Avatar-difficulty drop and is not on this list.
    public class EchoChampionCache : Item
    {
        private static readonly Type[] m_Gems =
        {
            typeof(Ruby), typeof(Sapphire), typeof(Emerald), typeof(Diamond)
        };

        public MondainEncounter Encounter { get; set; }

        [Constructable]
        public EchoChampionCache()
            : base(0x9AB) // metal chest art, the same graphic as MetalChest
        {
            Name = "a champion's cache";
            Movable = false;
            Hue = 0x8A5;
        }

        public EchoChampionCache(Serial serial)
            : base(serial)
        {
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Deleted)
            {
                return;
            }

            if (!from.InRange(GetWorldLocation(), 2))
            {
                from.SendLocalizedMessage(500446); // That is too far away.
                return;
            }

            from.AddToBackpack(new Gold(Utility.RandomMinMax(750, 1500)));

            if (Activator.CreateInstance(m_Gems[Utility.Random(m_Gems.Length)]) is Item gem)
            {
                from.AddToBackpack(gem);
            }

            if (Utility.RandomDouble() < 0.15)
            {
                from.AddToBackpack(new BlackCompendium());
                from.SendMessage(0x35, "The Black Compendium settles into your pack.");
            }

            from.PlaySound(0x3D);
            from.SendMessage(0x35, "You empty the champion's cache.");

            MondainEncounter encounter = Encounter;

            Delete();

            encounter?.OnCacheUsed();
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }
}