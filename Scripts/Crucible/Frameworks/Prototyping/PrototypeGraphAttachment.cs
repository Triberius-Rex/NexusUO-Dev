using System;
using System.Collections.Generic;

using Server;
using Server.Crucible.Frameworks.Diagnostics;
using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Binds a definition's graph events to a live creature.
    //
    // The creature itself stays a compiled type, so the events it can
    // raise have to be observed from outside. Death and double-click
    // arrive through EventSink; think is this attachment's own timer,
    // started only when the definition has an event.onThink node.
    //
    // The definition id is all that is serialised: the graph is read
    // from the encyclopedia, so editing a definition changes what
    // existing creatures do without a rebuild.
    //
    public class PrototypeGraphAttachment : XmlAttachment
    {
        private GraphThinkTimer _think;

        //
        // The mobile this graph was attached to, kept because AttachedTo
        // is cleared when the attachment goes and the registry needs the
        // key to unregister.
        //
        private Mobile _subject;

        private readonly Dictionary<Mobile, DateTime> _proximity =
            new Dictionary<Mobile, DateTime>();

        //
        // Ability cooldowns, keyed by node id. Runtime only, like the
        // proximity table: a restart makes an ability ready again rather
        // than costing a deserialise version for a timer.
        //
        private readonly Dictionary<string, DateTime> _cooldowns =
            new Dictionary<string, DateTime>(StringComparer.Ordinal);

        [CommandProperty(AccessLevel.GameMaster)]
        public string DefinitionId { get; set; }

        [Attachable]
        public PrototypeGraphAttachment()
        {
        }

        [Attachable]
        public PrototypeGraphAttachment(string definitionId)
        {
            DefinitionId = definitionId;
        }

        public PrototypeGraphAttachment(ASerial serial)
            : base(serial)
        {
        }

        public override void OnAttach()
        {
            base.OnAttach();

            _subject = AttachedTo as Mobile;

            PrototypeGraphEvents.Register(_subject, this);
            PrototypeGraphEvents.EnsureHooked();
            StartThinking();
        }

        public override void OnDelete()
        {
            CrucibleLog.Detail(
                $"[Graph] {DefinitionId}: attachment deleted at " +
                $"{DateTime.UtcNow:HH:mm:ss}.");

            PrototypeGraphEvents.Unregister(_subject, this);

            StopThinking();
            _proximity.Clear();
            _cooldowns.Clear();
            base.OnDelete();
        }

        //
        // True when the ability may fire now, in which case the clock is
        // started. A zero or negative cooldown always fires.
        //
        public bool TryCooldown(string key, int seconds)
        {
            if (string.IsNullOrEmpty(key) || seconds <= 0)
            {
                return true;
            }

            if (_cooldowns.TryGetValue(key, out DateTime until) &&
                until > DateTime.UtcNow)
            {
                return false;
            }

            if (_cooldowns.Count >= 64)
            {
                PruneCooldowns();
            }

            _cooldowns[key] = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);

            return true;
        }

        private void PruneCooldowns()
        {
            DateTime now = DateTime.UtcNow;

            foreach (KeyValuePair<string, DateTime> pair in
                     new List<KeyValuePair<string, DateTime>>(_cooldowns))
            {
                if (pair.Value <= now)
                {
                    _cooldowns.Remove(pair.Key);
                }
            }
        }

        public override string OnIdentify(Mobile from)
        {
            return $"Definition graph [{DefinitionId}]";
        }

        public void StartThinking()
        {
            StopThinking();

            int seconds = PrototypeGraph.Load(DefinitionId)?.ThinkIntervalSeconds ?? 0;

            if (seconds <= 0)
            {
                return;
            }

            _think = new GraphThinkTimer(this, TimeSpan.FromSeconds(seconds));
            _think.Start();
        }

        public void StopThinking()
        {
            if (_think == null)
            {
                return;
            }

            _think.Stop();
            _think = null;
        }

        public void RunDeath(Mobile killer, Container corpse)
        {
            Run("event.onDeath", corpse, killer, null);
        }

        public void RunDoubleClick(Mobile from)
        {
            Run("event.onDoubleClick", null, null, from);
        }

        public void Think()
        {
            Run("event.onThink", null, null, null);
        }

        //
        // Somebody stepped near the creature. Only a fresh entry counts,
        // and the cooldown is kept per mover, so one passing player
        // cannot mute the greeting for the next one.
        //
        public void RunProximity(Mobile moved, Point3D oldLocation)
        {
            if (moved == null || moved.Deleted || !moved.Alive)
            {
                return;
            }

            if (moved.AccessLevel > AccessLevel.Player)
            {
                return;
            }

            Mobile subject = AttachedTo as Mobile;

            if (subject == null || subject.Deleted || !subject.Alive)
            {
                return;
            }

            PrototypeGraph graph = PrototypeGraph.Load(DefinitionId);

            if (graph == null)
            {
                return;
            }

            int radius = graph.ProximityRadius;

            if (radius <= 0 ||
                !subject.InRange(moved, radius) ||
                subject.InRange(oldLocation, radius))
            {
                return;
            }

            if (_proximity.TryGetValue(moved, out DateTime until) &&
                until > DateTime.UtcNow)
            {
                return;
            }

            if (_proximity.Count >= 128)
            {
                PruneProximity();
            }

            _proximity[moved] =
                DateTime.UtcNow +
                TimeSpan.FromSeconds(graph.ProximityCooldown);

            Run("event.onProximity", null, null, moved);
        }

        private void PruneProximity()
        {
            DateTime now = DateTime.UtcNow;

            foreach (KeyValuePair<Mobile, DateTime> pair in
                     new List<KeyValuePair<Mobile, DateTime>>(_proximity))
            {
                if (pair.Key == null || pair.Key.Deleted || pair.Value <= now)
                {
                    _proximity.Remove(pair.Key);
                }
            }
        }

        private void Run(
            string eventType,
            Container corpse,
            Mobile killer,
            Mobile user)
        {
            PrototypeGraph graph = PrototypeGraph.Load(DefinitionId);

            if (graph == null || !graph.HasEvent(eventType))
            {
                CrucibleLog.Detail(
                    $"[Graph] {DefinitionId}: no {eventType} node to run.");

                return;
            }

            CrucibleLog.Detail(
                $"[Graph] {DefinitionId}: running {eventType}.");

            Mobile subject = _subject ?? AttachedTo as Mobile;

            //
            // Death reaches us after the creature is deleted, and the
            // corpse is the proof that this is that one case: a chain
            // that drops loot must still run. Any other event for a
            // deleted creature has nothing to act on.
            //
            if (subject == null || (subject.Deleted && corpse == null))
            {
                StopThinking();
                return;
            }

            var context = new GraphContext(null)
            {
                Subject = subject,
                Creature = subject as BaseCreature,
                Corpse = corpse,
                Killer = killer,
                User = user,
                Attachment = this
            };

            try
            {
                graph.RunEvent(eventType, context);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] {eventType} for '{DefinitionId}' failed: " +
                    $"{ex.Message}");
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version

            writer.Write(DefinitionId ?? string.Empty);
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
                        break;
                    }
            }
        }

        private class GraphThinkTimer : Timer
        {
            private readonly PrototypeGraphAttachment _owner;

            public GraphThinkTimer(
                PrototypeGraphAttachment owner,
                TimeSpan interval)
                : base(interval, interval)
            {
                _owner = owner;
            }

            protected override void OnTick()
            {
                if (_owner == null ||
                    _owner.Deleted ||
                    !(_owner.AttachedTo is Mobile mobile) ||
                    mobile.Deleted)
                {
                    Stop();
                    return;
                }

                //
                // A corpse does not think, but the timer survives so a
                // resurrected creature resumes its graph instead of
                // silently losing it.
                //
                if (!mobile.Alive)
                {
                    return;
                }

                _owner.Think();
            }
        }
    }

    //
    // One subscription for the whole shard; handlers only touch
    // creatures that carry a graph attachment.
    //
    public static class PrototypeGraphEvents
    {
        private static bool _hooked;

        //
        // The graphs in the world, keyed by the mobile they belong to.
        //
        // XmlAttach keeps its own table, but its FindAttachments refuses
        // a Mobile that is already deleted - and death reaches us after
        // the creature is deleted, so that table returned nothing and no
        // death node ever ran. This registry is read instead, and it is
        // filled in OnAttach, so attachments restored from a save are in
        // it too. XmlAttach still owns storage and serialisation.
        //
        private static readonly Dictionary<Mobile, PrototypeGraphAttachment> _graphs =
            new Dictionary<Mobile, PrototypeGraphAttachment>();

        public static void Register(
            Mobile mobile,
            PrototypeGraphAttachment attachment)
        {
            if (mobile == null || attachment == null)
            {
                return;
            }

            if (_graphs.Count > 256)
            {
                Prune();
            }

            _graphs[mobile] = attachment;
        }

        public static void Unregister(
            Mobile mobile,
            PrototypeGraphAttachment attachment)
        {
            if (mobile == null)
            {
                return;
            }

            if (_graphs.TryGetValue(mobile, out PrototypeGraphAttachment current) &&
                current == attachment)
            {
                _graphs.Remove(mobile);
            }
        }

        private static void Prune()
        {
            foreach (KeyValuePair<Mobile, PrototypeGraphAttachment> pair in
                     new List<KeyValuePair<Mobile, PrototypeGraphAttachment>>(_graphs))
            {
                if (pair.Key == null ||
                    pair.Key.Deleted ||
                    pair.Value == null ||
                    pair.Value.Deleted)
                {
                    _graphs.Remove(pair.Key);
                }
            }
        }

        public static void EnsureHooked()
        {
            if (_hooked)
            {
                return;
            }

            _hooked = true;

            EventSink.MobileDeath += OnMobileDeath;
            EventSink.MobileDoubleClick += OnMobileDoubleClick;
            EventSink.MobileMovement += OnMobileMovement;
        }

        private static void OnMobileDeath(Mobile m, Container corpse)
        {
            if (m == null)
            {
                return;
            }

            List<PrototypeGraphAttachment> graphs = AttachmentsOf(m);

            CrucibleLog.Detail(
                $"[Graph] death on {m.Serial} ('{m.Name}'): " +
                $"{graphs.Count} graph attachment(s), deleted={m.Deleted}.");

            foreach (PrototypeGraphAttachment attachment in graphs)
            {
                attachment.RunDeath(m.LastKiller, corpse);
            }
        }

        private static void OnMobileDoubleClick(Mobile m, Mobile from)
        {
            if (m == null)
            {
                return;
            }

            foreach (PrototypeGraphAttachment attachment in AttachmentsOf(m))
            {
                attachment.RunDoubleClick(from);
            }
        }

        private static void OnMobileMovement(
            Mobile observer,
            Mobile moved,
            Point3D oldLocation)
        {
            if (observer == null || moved == null || observer == moved)
            {
                return;
            }

            //
            // This fires for every mobile in view of every step, so the
            // registry is only consulted when the observer is known.
            //
            if (!_graphs.ContainsKey(observer))
            {
                return;
            }

            foreach (PrototypeGraphAttachment attachment in AttachmentsOf(observer))
            {
                attachment.RunProximity(moved, oldLocation);
            }
        }

        private static List<PrototypeGraphAttachment> AttachmentsOf(Mobile m)
        {
            var found = new List<PrototypeGraphAttachment>();

            if (m != null &&
                _graphs.TryGetValue(m, out PrototypeGraphAttachment ours) &&
                ours != null &&
                !ours.Deleted)
            {
                found.Add(ours);
            }

            //
            // Only attachments the registry does not hold. FindAttachments
            // returns null for a deleted mobile, which is the usual case
            // on death, so this never replaces the registry.
            //
            List<XmlAttachment> attached = XmlAttach.FindAttachments(m);

            if (attached == null)
            {
                return found;
            }

            foreach (XmlAttachment attachment in attached)
            {
                if (attachment is PrototypeGraphAttachment graph &&
                    !graph.Deleted)
                {
                    found.Add(graph);
                }
            }

            return found;
        }
    }
}
