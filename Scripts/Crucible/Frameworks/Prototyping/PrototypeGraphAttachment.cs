// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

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
    // Binds a definition's graph events to a live creature or item.
    //
    // The creature or item itself stays a compiled type, so the events it
    // can raise have to be observed from outside. Death and double-click
    // arrive through EventSink; think is this attachment's own timer,
    // started only when the definition has an event.onThink node. An item
    // definition binds event.onDoubleClick through NotifyItemDoubleClick.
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

        //
        // An item definition's attachment has no mobile subject; the item
        // is kept instead and travels as the graph's Current target.
        //
        private Item _item;

        private readonly Dictionary<Mobile, DateTime> _proximity =
            new Dictionary<Mobile, DateTime>();

        //
        // Ability cooldowns, keyed by node id. Saved with the attachment
        // (serialisation version 1) as absolute UTC deadlines. Expired
        // entries are skipped on save and dropped on load. The proximity
        // table stays runtime only.
        //
        private readonly Dictionary<string, DateTime> _cooldowns =
            new Dictionary<string, DateTime>(StringComparer.Ordinal);

        //
        // Re-entrancy guard. A chain that damages its own creature raises
        // event.onDamaged again, and that raise starts a brand new
        // GraphContext, so the graph's 512-step cap cannot see the loop: the
        // new context starts at step 0. One chain at a time per attachment is
        // the bound that holds. A combat event raised while a chain of this
        // attachment is still running is skipped and logged; death, think,
        // double-click and proximity still run, because they do not loop
        // through damage.
        //
        private int _running;

        //
        // Chains can also nest across creatures (A damages B, B's chain
        // damages C, C's chain damages A), and each of those is a fresh
        // context too, so the depth of the nesting is bounded as well.
        //
        private const int MaxNestedChains = 32;

        private static int _nested;

        //
        // Skips are reported on the console, not at detail level: a skipped
        // damage chain is the one thing an author cannot see in the game, and
        // the guard's work is otherwise invisible. The first skip prints at
        // once; later ones are counted and printed at most once per interval,
        // so a fight does not flood the console with one line per hit.
        //
        private static readonly TimeSpan SkipReportInterval = TimeSpan.FromSeconds(5);

        private int _skips;

        private DateTime _skipReported;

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
            _item = AttachedTo as Item;

            if (_subject != null)
            {
                PrototypeGraphEvents.Register(_subject, this);
            }
            else if (_item != null)
            {
                PrototypeGraphEvents.Register(_item, this);
            }

            PrototypeGraphEvents.EnsureHooked();
            StartThinking();
        }

        public override void OnDelete()
        {
            CrucibleLog.Detail(
                $"[Graph] {DefinitionId}: attachment deleted at " +
                $"{DateTime.UtcNow:HH:mm:ss}.");

            if (_subject != null)
            {
                PrototypeGraphEvents.Unregister(_subject, this);
            }
            else if (_item != null)
            {
                PrototypeGraphEvents.Unregister(_item, this);
            }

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

        //
        // Any damage. The attacker can be null (a field, a trap), which is
        // why the chain checks the pin rather than assuming a mobile.
        //
        public void RunDamaged(Mobile from, int amount)
        {
            Run("event.onDamaged", null, from, null, from, amount);
        }

        public void RunSpellDamaged(Mobile from, int amount)
        {
            Run("event.onSpellDamaged", null, from, null, from, amount);
        }

        //
        // One landed melee hit. The defender travels as the event's user,
        // because the graph's subject is the creature that swung.
        //
        public void RunGaveMelee(Mobile defender)
        {
            Run("event.onGaveMelee", null, null, defender);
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
            Mobile user,
            Mobile attacker = null,
            int amount = 0)
        {
            PrototypeGraph graph = PrototypeGraph.Load(DefinitionId);

            if (graph == null || !graph.HasEvent(eventType))
            {
                CrucibleLog.Detail(
                    $"[Graph] {DefinitionId}: no {eventType} node to run.");

                return;
            }

            if (_running > 0 && IsCombatEvent(eventType))
            {
                ReportSkip(eventType);

                return;
            }

            if (_nested >= MaxNestedChains)
            {
                Console.WriteLine(
                    $"[Definition] {DefinitionId}: {eventType} skipped; chains " +
                    $"nested {MaxNestedChains} deep.");

                return;
            }

            CrucibleLog.Detail(
                $"[Graph] {DefinitionId}: running {eventType}.");

            Mobile subject = _subject ?? AttachedTo as Mobile;
            Item item = _item ?? AttachedTo as Item;

            //
            // Death reaches us after the creature is deleted, and the
            // corpse is the proof that this is that one case: a chain
            // that drops loot must still run. Any other event for a
            // deleted creature has nothing to act on.
            //
            if ((subject == null && item == null) ||
                (subject != null && subject.Deleted && corpse == null) ||
                (subject == null && item != null && item.Deleted))
            {
                StopThinking();
                return;
            }

            var context = new GraphContext(null)
            {
                Subject = subject,
                Creature = subject as BaseCreature,
                Current = subject == null ? (object)item : null,
                Corpse = corpse,
                Killer = killer,
                User = user,
                Attacker = attacker,
                Amount = amount,
                Attachment = this
            };

            _running++;
            _nested++;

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
            finally
            {
                _running--;
                _nested--;
            }
        }

        //
        // Says on the console that a combat event was refused because this
        // creature's own chain is still running. The first skip prints at once
        // and later ones are batched, because a fight raises damage faster than
        // a reader can follow.
        //
        private void ReportSkip(string eventType)
        {
            _skips++;

            DateTime now = DateTime.UtcNow;

            if (_skipReported != DateTime.MinValue &&
                now - _skipReported < SkipReportInterval)
            {
                return;
            }

            Console.WriteLine(
                _skipReported == DateTime.MinValue
                    ? $"[Definition] {DefinitionId}: {eventType} skipped; the chain " +
                      "that caused it is still running."
                    : $"[Definition] {DefinitionId}: {eventType} skipped {_skips} " +
                      $"time(s) in {SkipReportInterval.TotalSeconds:0} s; its own chain " +
                      "keeps running.");

            _skips = 0;
            _skipReported = now;
        }

        //
        // The three events a chain can cause again by damaging a mobile.
        //
        private static bool IsCombatEvent(string eventType)
        {
            return string.Equals(eventType, "event.onDamaged", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventType, "event.onSpellDamaged", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(eventType, "event.onGaveMelee", StringComparison.OrdinalIgnoreCase);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1); // version

            writer.Write(DefinitionId ?? string.Empty);

            DateTime now = DateTime.UtcNow;
            int count = 0;

            foreach (DateTime until in _cooldowns.Values)
            {
                if (until > now)
                {
                    count++;
                }
            }

            writer.Write(count);

            foreach (KeyValuePair<string, DateTime> pair in _cooldowns)
            {
                if (pair.Value > now)
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value);
                }
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            int version = reader.ReadInt();

            switch (version)
            {
                case 1:
                    {
                        DefinitionId = reader.ReadString();

                        int count = reader.ReadInt();

                        if (count < 0)
                        {
                            count = 0;
                        }

                        DateTime now = DateTime.UtcNow;

                        for (int i = 0; i < count; i++)
                        {
                            string key = reader.ReadString();
                            DateTime until = reader.ReadDateTime();

                            if (!string.IsNullOrEmpty(key) &&
                                until > now &&
                                _cooldowns.Count < 64)
                            {
                                _cooldowns[key] =
                                    DateTime.SpecifyKind(until, DateTimeKind.Utc);
                            }
                        }

                        break;
                    }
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
                if (_owner == null || _owner.Deleted)
                {
                    Stop();
                    return;
                }

                if (_owner.AttachedTo is Item item)
                {
                    if (item.Deleted)
                    {
                        Stop();
                        return;
                    }

                    _owner.Think();
                    return;
                }

                if (!(_owner.AttachedTo is Mobile mobile) || mobile.Deleted)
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

        //
        // Item definitions get their own table: the mobile table is keyed
        // by Mobile and item graphs are few, so mixing the two types would
        // only add casts to every mobile lookup.
        //
        private static readonly Dictionary<Item, PrototypeGraphAttachment> _itemGraphs =
            new Dictionary<Item, PrototypeGraphAttachment>();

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

        public static void Register(
            Item item,
            PrototypeGraphAttachment attachment)
        {
            if (item == null || attachment == null)
            {
                return;
            }

            if (_itemGraphs.Count > 256)
            {
                PruneItems();
            }

            _itemGraphs[item] = attachment;
        }

        public static void Unregister(
            Item item,
            PrototypeGraphAttachment attachment)
        {
            if (item == null)
            {
                return;
            }

            if (_itemGraphs.TryGetValue(item, out PrototypeGraphAttachment current) &&
                current == attachment)
            {
                _itemGraphs.Remove(item);
            }
        }

        private static void PruneItems()
        {
            foreach (KeyValuePair<Item, PrototypeGraphAttachment> pair in
                     new List<KeyValuePair<Item, PrototypeGraphAttachment>>(_itemGraphs))
            {
                if (pair.Key == null ||
                    pair.Key.Deleted ||
                    pair.Value == null ||
                    pair.Value.Deleted)
                {
                    _itemGraphs.Remove(pair.Key);
                }
            }
        }

        //
        // A double-click on an item carrying a definition's graph runs
        // event.onDoubleClick on that item. The item is the graph's Current
        // target, so item.give and item.equip in the chain act on it. The
        // shard raises this through an item double-click hook; an item
        // without an attachment costs one dictionary lookup.
        //
        public static void NotifyItemDoubleClick(Item item, Mobile from)
        {
            if (item == null || item.Deleted)
            {
                return;
            }

            var found = new List<PrototypeGraphAttachment>();

            if (_itemGraphs.TryGetValue(item, out PrototypeGraphAttachment ours) &&
                ours != null &&
                !ours.Deleted)
            {
                found.Add(ours);
            }

            List<XmlAttachment> attached = XmlAttach.FindAttachments(item);

            if (attached != null)
            {
                foreach (XmlAttachment attachment in attached)
                {
                    if (attachment is PrototypeGraphAttachment graph &&
                        !graph.Deleted &&
                        !found.Contains(graph))
                    {
                        found.Add(graph);
                    }
                }
            }

            foreach (PrototypeGraphAttachment attachment in found)
            {
                attachment.RunDoubleClick(from);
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
            EventSink.ItemDoubleClick += OnItemDoubleClick;
            EventSink.MobileMovement += OnMobileMovement;
            EventSink.MobileDamaged += OnMobileDamaged;
            EventSink.MobileSpellDamaged += OnMobileSpellDamaged;
            EventSink.MobileGaveMelee += OnMobileGaveMelee;
        }

        //
        // Damage, spell damage and a landed melee hit all fire for every
        // mobile in the world, so each handler leaves at once unless the
        // mobile is in this registry. That is the same table OnAttach fills,
        // so a creature restored from a save is in it too; the cost of a
        // miss is one dictionary lookup.
        //
        private static void OnMobileDamaged(Mobile m, Mobile from, int amount)
        {
            if (m == null || m.Deleted)
            {
                return;
            }

            if (_graphs.TryGetValue(m, out PrototypeGraphAttachment attachment) &&
                attachment != null &&
                !attachment.Deleted)
            {
                attachment.RunDamaged(from, amount);
            }
        }

        private static void OnMobileSpellDamaged(Mobile m, Mobile from, int amount)
        {
            if (m == null || m.Deleted)
            {
                return;
            }

            if (_graphs.TryGetValue(m, out PrototypeGraphAttachment attachment) &&
                attachment != null &&
                !attachment.Deleted)
            {
                attachment.RunSpellDamaged(from, amount);
            }
        }

        private static void OnMobileGaveMelee(Mobile attacker, Mobile defender)
        {
            if (attacker == null || attacker.Deleted || defender == null)
            {
                return;
            }

            if (_graphs.TryGetValue(attacker, out PrototypeGraphAttachment attachment) &&
                attachment != null &&
                !attachment.Deleted)
            {
                attachment.RunGaveMelee(defender);
            }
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

        private static void OnItemDoubleClick(Item item, Mobile from)
        {
            NotifyItemDoubleClick(item, from);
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
