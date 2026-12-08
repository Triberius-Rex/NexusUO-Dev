using Server.Items;
using System;

namespace Server.Engines.EchoOfMondain
{
    //
    // The final-phase orb. Mondain cannot die while it stands, so this is the real
    // win condition of the encounter: burn him down through the phases, then break
    // the orb in the last one and finish him.
    //
    // Built on DamageableItem rather than a creature so it can be attacked with a
    // normal weapon, takes resistances, and reports its hit points in the status
    // bar without fighting back or needing an AI.
    //
    public class MondainOrb : DamageableItem
    {
        public MondainEncounter Encounter { get; set; }

        [Constructable]
        public MondainOrb()
            : base(0x573E, 0x573E)
        {
            Name = "Mondain's orb";
            Hue = 0x8A5;
            Movable = false;
            Light = LightType.Circle225;

            HitsMax = 3000;
            Hits = 3000;

            ResistBasePhys = 40;
            ResistBaseFire = 40;
            ResistBaseCold = 40;
            ResistBasePoison = 40;
            ResistBaseEnergy = 40;
        }

        public override bool ForceShowProperties => true;

        // The fire gate is the access control, but the Gem also refuses damage
        // outright until the last phase, so it cannot be broken early by a
        // teleport, a pet or a lucky area effect.
        public override bool CanDamage => Encounter == null || Encounter.FinalPhase;

        public override void OnAfterDestroyed()
        {
            base.OnAfterDestroyed();

            Encounter?.OnOrbDestroyed();
        }

        public MondainOrb(Serial serial)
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

            // Encounters are memory-only, so a saved orb belongs to a fight nobody
            // is in any more.
            Timer.DelayCall(TimeSpan.Zero, Delete);
        }
    }
}