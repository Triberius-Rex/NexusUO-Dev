namespace Server.Engines.EchoOfMondain
{
    // Event currency of the Shardfall event. Here it is only a collectible: no
    // trader or point total exists yet (see Documentation/echo-of-mondain.md).
    public class SingedScroll : Item
    {
        [Constructable]
        public SingedScroll()
            : this(1)
        {
        }

        [Constructable]
        public SingedScroll(int amount)
            : base(0x1F4E)
        {
            Name = "a singed scroll";
            Hue = 0x8A5;
            Stackable = true;
            Weight = 0.1;
            Amount = amount < 1 ? 1 : amount;
        }

        public SingedScroll(Serial serial)
            : base(serial)
        {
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