using Server;
using Server.Engines.XmlSpawner2;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerAttachment : XmlAttachment
    {
        // ============================================================
        //  OWNERSHIP
        // ============================================================

        //
        // Owning spawn node.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string SpawnerId
        {
            get;
            set;
        }

        //
        // Unique spawn entry identifier.
        //
        // Allows multiple SpawnEntry records
        // to use the same template safely.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string SpawnEntryId
        {
            get;
            set;
        }

        //
        // Human-readable template.
        //
        // Useful for debugging and recovery.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string TemplateName
        {
            get;
            set;
        }

        // ============================================================
        //  CONSTRUCTION
        // ============================================================

        [Attachable]
        public JsonSpawnerAttachment()
        {
        }

        [Attachable]
        public JsonSpawnerAttachment(
            string spawnerId,
            string spawnEntryId,
            string templateName)
        {
            SpawnerId = spawnerId;
            SpawnEntryId = spawnEntryId;
            TemplateName = templateName;
        }

        public JsonSpawnerAttachment(
            ASerial serial)
            : base(serial)
        {
        }

        // ============================================================
        //  DISPLAY
        // ============================================================

        public override string OnIdentify(
            Mobile from)
        {
            return
                $"JsonSpawner [{TemplateName}] " +
                $"Node={SpawnerId}";
        }

        // ============================================================
        //  SERIALIZATION
        // ============================================================

        public override void Serialize(
            GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1); // version

            writer.Write(SpawnerId);
            writer.Write(SpawnEntryId);
            writer.Write(TemplateName);
        }

        public override void Deserialize(
            GenericReader reader)
        {
            base.Deserialize(reader);

            int version =
                reader.ReadInt();

            switch (version)
            {
                case 1:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        break;
                    }

                case 0:
                    {
                        SpawnerId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        SpawnEntryId =
                            string.Empty;

                        break;
                    }
            }
        }
    }
}
