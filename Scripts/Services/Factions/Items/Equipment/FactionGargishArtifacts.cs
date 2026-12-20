// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Items;

namespace Server.Factions
{
    /*
     * A gargoyle can only wear an item whose graphic is in RaceDefinitions.GargoyleOnlyIDs,
     * so a human-graphic artifact is out of reach even when its stats fit. Each class here is
     * the faction reward twin of a human artifact, on the gargish base for the same slot:
     *
     *   chest            -> GargishPlateChest
     *   legs             -> GargishLeatherLegs
     *   gloves slot      -> GargishPlateKilt / GargishLeatherKilt (gargoyles wear kilts on Layer.Gloves)
     *   shield           -> GargishOrderShield
     *
     * The stats, hue and label copy the human artifact; FactionEquipment.CheckProperties applies
     * the same faction overrides to both.
     */

    public class GargishHeartOfTheLion : GargishPlateChest
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishHeartOfTheLion()
        {
            Hue = 0x501;
            Attributes.Luck = 95;
            Attributes.DefendChance = 15;
            ArmorAttributes.LowerStatReq = 100;
            ArmorAttributes.MageArmor = 1;
        }

        public GargishHeartOfTheLion(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1070817;// Heart of the Lion
        public override int BasePhysicalResistance => 15;
        public override int BaseFireResistance => 10;
        public override int BaseColdResistance => 10;
        public override int BasePoisonResistance => 10;
        public override int BaseEnergyResistance => 10;
        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }

    public class GargishRuneBeetleCarapace : GargishPlateChest
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishRuneBeetleCarapace()
        {
            Attributes.BonusMana = 10;
            Attributes.RegenMana = 3;
            Attributes.LowerManaCost = 15;
            ArmorAttributes.LowerStatReq = 100;
            ArmorAttributes.MageArmor = 1;
        }

        public GargishRuneBeetleCarapace(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1070968;// Rune Beetle Carapace
        public override int BaseColdResistance => 14;
        public override int BaseEnergyResistance => 14;
        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }

    public class GargishFeyLeggings : GargishLeatherLegs
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishFeyLeggings()
        {
            Attributes.BonusHits = 6;
            Attributes.DefendChance = 20;
            ArmorAttributes.MageArmor = 1;
        }

        public GargishFeyLeggings(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1075041;// Fey Leggings
        public override int BasePhysicalResistance => 12;
        public override int BaseFireResistance => 8;
        public override int BaseColdResistance => 7;
        public override int BasePoisonResistance => 4;
        public override int BaseEnergyResistance => 19;
        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }

    public class GargishInquisitorsResolution : GargishPlateKilt
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishInquisitorsResolution()
        {
            Hue = 0x4F2;
            Attributes.CastRecovery = 3;
            Attributes.LowerManaCost = 8;
            ArmorAttributes.MageArmor = 1;
        }

        public GargishInquisitorsResolution(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1060206;// The Inquisitor's Resolution
        public override int ArtifactRarity => 10;
        public override int BaseColdResistance => 22;
        public override int BaseEnergyResistance => 17;
        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }

    public class GargishStormgrip : GargishLeatherKilt
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishStormgrip()
        {
            Attributes.BonusInt = 8;
            Attributes.Luck = 125;
            Attributes.WeaponDamage = 25;
        }

        public GargishStormgrip(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1070970;// Stormgrip
        public override int BasePhysicalResistance => 10;
        public override int BaseColdResistance => 18;
        public override int BaseEnergyResistance => 18;
        public override int InitMinHits => 255;
        public override int InitMaxHits => 255;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }

    public class GargishVesperOrderShield : GargishOrderShield
    {
        public override bool IsArtifact => true;

        [Constructable]
        public GargishVesperOrderShield()
        {
            Hue = 0x835;
            Attributes.SpellChanneling = 1;
            Attributes.Luck = 80;
            Attributes.CastSpeed = -1;
            Attributes.AttackChance = 15;
            Attributes.DefendChance = 15;
        }

        public GargishVesperOrderShield(Serial serial)
            : base(serial)
        {
        }

        public override int LabelNumber => 1073258;// Order Shield - Museum of Vesper Replica
        public override int BasePhysicalResistance => 1;
        public override int InitMinHits => 80;
        public override int InitMaxHits => 80;

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }
}
