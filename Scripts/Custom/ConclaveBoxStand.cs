using System;

namespace Server.Items
{
    public class ConclaveBoxStand : Item
    {
        [Constructable]
        public ConclaveBoxStand() : base(0xB421) // Graphic: 0xB421 Ornate Plinth / Pedestal Stand
        {
            Name = "Lord Broch's Conclave Exhibition Stand";
            Weight = 100.0;
            Movable = false; // Locks firmly to the world coordinate map upon placement
            Hue = 0; // Inherits natural polished stone texture from raw artwork assets
        }

        public ConclaveBoxStand(Serial serial) : base(serial) { }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }
}
