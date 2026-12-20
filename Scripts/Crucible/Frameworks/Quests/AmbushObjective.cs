// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.Quests;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // A quest step that is an encounter rather than a place.
    //
    // The circle-of-rot chain ends by standing where the circle met. That is
    // a VisitObjective with nothing to it; this kind keeps the arrival and
    // makes it cost something: enter the region (or come within Radius of
    // the point, five tiles in the worked example) and the guardian the
    // document names is built from its Encyclopedia definition and placed
    // where the player is standing. The step completes when that guardian
    // dies, not when the player arrives.
    //
    // It derives from SlayObjective so the kill arrives through the path
    // that already exists: BaseCreature.OnKilledBy ->
    // QuestHelper.OnKilledBy -> CheckCreature -> SlayObjective.Update ->
    // IsObjective. The override matches the serials this objective spawned,
    // so a copy of the same creature elsewhere in the world, or a second
    // player's copy, cannot satisfy the step.
    //
    // Like VisitObjective it is polled by BaseQuest's one-second slice,
    // because no event carries a player's movement. Timed is set so
    // HasTimer() is true and the slice starts; the countdown is ours and
    // only runs once the ambush has sprung, so Seconds is a limit on the
    // fight, not on the walk.
    //
    public sealed class AmbushObjective : SlayObjective
    {
        private readonly List<int> m_Spawned = new List<int>();
        private bool m_Triggered;

        public AmbushObjective(
            string name,
            string region,
            Point3D target,
            Map map,
            int radius,
            string definitionId,
            string typeName,
            int amount,
            string message,
            int seconds,
            bool spawnAtPlayer = false,
            bool alone = false)
            : base(
                Array.Empty<Type>(),
                string.IsNullOrWhiteSpace(name) ? "the guardian" : name,
                Math.Max(1, amount),
                0,
                null,
                seconds)
        {
            SiteRegion = string.IsNullOrWhiteSpace(region) ? null : region;
            Target = target;
            TargetMap = map ?? Map.Felucca;
            Radius = Math.Clamp(radius, 1, 64);
            DefinitionId = definitionId ?? string.Empty;
            TypeName = typeName ?? string.Empty;
            Message = message ?? string.Empty;
            SpawnAtPlayer = spawnAtPlayer;
            Alone = alone;
            Timed = true;
        }

        // The base class keeps its own Region for the kill check. The site
        // is separate: an ambush can be placed at a point inside a region
        // without the two meanings colliding.
        public string SiteRegion { get; private set; }

        public Point3D Target { get; set; }

        public Map TargetMap { get; set; }

        public int Radius { get; private set; }

        public string DefinitionId { get; private set; }

        public string TypeName { get; private set; }

        public string Message { get; private set; }

        // Optional tuning: guardians spawn at the player instead of the
        // document point, and the ambush springs only when no other player
        // is at the site.
        public bool SpawnAtPlayer { get; private set; }

        public bool Alone { get; private set; }

        public bool Triggered => m_Triggered;

        public IReadOnlyList<int> Spawned => m_Spawned;

        //
        // Restores what the quest saved: the flag, and the serials the kill
        // check matches. Without the serials a reloaded ambush could never
        // count its own guardian's death.
        //
        public void Restore(bool triggered, List<int> spawned)
        {
            m_Triggered = triggered;
            m_Spawned.Clear();

            if (spawned == null)
            {
                return;
            }

            for (int i = 0; i < spawned.Count; i++)
            {
                m_Spawned.Add(spawned[i]);
            }
        }

        public override object ObjectiveDescription => Describe();

        public override bool IsObjective(Mobile mob)
        {
            return mob != null &&
                   !mob.Deleted &&
                   m_Spawned.Contains(mob.Serial.Value);
        }

        public override void UpdateTime()
        {
            if (Completed || Failed)
            {
                return;
            }

            Mobile owner = Quest?.Owner;

            if (owner == null || owner.Deleted)
            {
                return;
            }

            if (!m_Triggered)
            {
                if (IsThere(owner))
                {
                    Trigger(owner);
                }

                return;
            }

            //
            // The guardians are gone and the count was never filled - they
            // despawned, a GM cleared them, or someone else killed them.
            // Re-arm so walking back to the site can try again instead of
            // stranding the step.
            //
            if (!AnyStanding())
            {
                //
                // Only re-arm when something actually stood here. An
                // ambush whose spawn failed would otherwise retry, and
                // re-say its message, on every tick.
                //
                if (!Completed && m_Spawned.Count > 0)
                {
                    m_Triggered = false;
                    m_Spawned.Clear();
                }

                return;
            }

            if (Seconds > 0)
            {
                Seconds -= 1;

                if (Seconds == 0)
                {
                    Fail();
                }
            }
        }

        //
        // Called from the player movement hook: springs the ambush on the
        // step that crosses the site instead of on the next one-second slice.
        //
        public void TrySpring(Mobile owner)
        {
            if (m_Triggered || Completed || Failed || owner == null ||
                owner.Deleted)
            {
                return;
            }

            if (IsThere(owner))
            {
                Trigger(owner);
            }
        }

        public bool IsThere(Mobile owner)
        {
            if (owner == null || owner.Deleted)
            {
                return false;
            }

            if (Alone && !IsAlone(owner))
            {
                return false;
            }

            return IsInSite(owner);
        }

        private bool IsInSite(Mobile owner)
        {
            if (!string.IsNullOrWhiteSpace(SiteRegion))
            {
                return owner.Region != null &&
                       owner.Region.IsPartOf(SiteRegion);
            }

            return owner.Map == TargetMap && owner.InRange(Target, Radius);
        }

        private bool IsAlone(Mobile owner)
        {
            Map map = owner.Map;

            if (map == null)
            {
                return true;
            }

            foreach (Mobile mobile in map.GetMobilesInRange(
                         owner.Location,
                         Math.Max(Radius, 8)))
            {
                if (mobile is PlayerMobile other &&
                    other != owner &&
                    !other.Deleted &&
                    other.Alive &&
                    IsInSite(other))
                {
                    return false;
                }
            }

            return true;
        }

        //
        // Called when the quest is removed without being finished - a
        // resignation, most often. Without this a guardian whose fight was
        // abandoned would keep standing at the site for the rest of the
        // shard's life.
        //
        public void RemoveSpawned()
        {
            for (int i = 0; i < m_Spawned.Count; i++)
            {
                Mobile mob = World.FindMobile(m_Spawned[i]);

                if (mob != null && !mob.Deleted)
                {
                    mob.Delete();
                }
            }

            m_Spawned.Clear();
        }

        private void Trigger(Mobile owner)
        {
            m_Triggered = true;
            m_Spawned.Clear();

            Point3D spawn = SpawnAtPlayer ? owner.Location : Target;
            Map map = SpawnAtPlayer
                ? owner.Map
                : TargetMap ?? owner.Map;

            for (int i = 0; i < MaxProgress; i++)
            {
                BaseCreature creature = Create(owner, map, spawn);

                if (creature != null)
                {
                    m_Spawned.Add(creature.Serial.Value);
                }
            }

            if (!string.IsNullOrWhiteSpace(Message))
            {
                owner.SendMessage(0x22, Message);
            }

            if (m_Spawned.Count == 0)
            {
                Console.WriteLine(
                    $"[Quest] Ambush at {Target} spawned nothing " +
                    $"(definition '{DefinitionId}', type '{TypeName}').");
            }
        }

        private BaseCreature Create(Mobile owner, Map map, Point3D spawn)
        {
            if (DefinitionId.Length > 0)
            {
                if (!DefinitionSpawner.TryFind(DefinitionId, out string path))
                {
                    Console.WriteLine(
                        $"[Quest] Ambush definition '{DefinitionId}' does " +
                        "not exist in the encyclopedia.");

                    return null;
                }

                SpawnResult result =
                    DefinitionSpawner.Spawn(path, owner, map, spawn, true);

                if (!result.Ok)
                {
                    Console.WriteLine(
                        $"[Quest] Ambush '{DefinitionId}' failed: " +
                        result.Error);

                    return null;
                }

                return World.FindMobile(result.Serial) as BaseCreature;
            }

            //
            // SlayObjective declares a Type() method, so the local cannot be
            // called 'type' here without shadowing a name the base class
            // uses in expressions.
            //
            System.Type creatureType = ScriptCompiler.FindTypeByName(TypeName);

            if (creatureType == null ||
                !typeof(BaseCreature).IsAssignableFrom(creatureType) ||
                creatureType.IsAbstract ||
                creatureType.GetConstructor(System.Type.EmptyTypes) == null)
            {
                Console.WriteLine(
                    $"[Quest] Ambush type '{TypeName}' cannot be spawned.");

                return null;
            }

            BaseCreature creature;

            try
            {
                creature = (BaseCreature)Activator.CreateInstance(creatureType);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Quest] Ambush type '{TypeName}' failed to " +
                    $"construct: {ex.Message}");

                return null;
            }

            creature.MoveToWorld(
                DefinitionSpawner.FindLocation(spawn, map),
                map);

            creature.Combatant = owner;

            return creature;
        }

        private bool AnyStanding()
        {
            for (int i = 0; i < m_Spawned.Count; i++)
            {
                Mobile mob = World.FindMobile(m_Spawned[i]);

                if (mob != null && !mob.Deleted && mob.Alive)
                {
                    return true;
                }
            }

            return false;
        }

        private string Describe()
        {
            string place = !string.IsNullOrWhiteSpace(SiteRegion)
                ? SiteRegion
                : TargetMap == null
                    ? $"{Target.X}, {Target.Y}"
                    : $"{Target.X}, {Target.Y} in {TargetMap.Name}";

            return $"Travel to {place} and defeat {Name}.";
        }
    }
}
