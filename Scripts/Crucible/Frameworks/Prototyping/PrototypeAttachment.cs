using Server;
using Server.Engines.XmlSpawner2;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Provenance for definition-backed creatures.
    //
    // The creature itself stays a real compiled type, so nothing about
    // its behaviour depends on the encyclopedia being present. This
    // attachment only records where it came from, which is what makes
    // "which definition is this?" and "what uses this definition?"
    // answerable after a restart.
    //
    public class PrototypeAttachment : XmlAttachment
    {
        [CommandProperty(AccessLevel.GameMaster)]
        public string DefinitionId { get; set; }

        [CommandProperty(AccessLevel.GameMaster)]
        public string DefinitionName { get; set; }

        [Attachable]
        public PrototypeAttachment()
        {
        }

        [Attachable]
        public PrototypeAttachment(string definitionId, string definitionName)
        {
            DefinitionId = definitionId;
            DefinitionName = definitionName;
        }

        public PrototypeAttachment(ASerial serial)
            : base(serial)
        {
        }

        public override string OnIdentify(Mobile from)
        {
            return $"Definition [{DefinitionId}] {DefinitionName}";
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version

            writer.Write(DefinitionId ?? string.Empty);
            writer.Write(DefinitionName ?? string.Empty);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            switch (version)
            {
                case 0:
                    {
                        DefinitionId = reader.ReadString();
                        DefinitionName = reader.ReadString();
                        break;
                    }
            }
        }
    }
}
