// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Server.Crucible.Definitions
{
    //
    // Crucible's content registry.
    //
    // One descriptor per authored id. Definitions, spawn nodes and
    // compiled types all resolve through this object:
    //
    //   KindOf("lord-soth")     -> Creature   (definition)
    //   KindOf("LordSoth")      -> Creature   (compiled type)
    //   KindOf("spawn:<guid>")  -> Spawn      (spawn node)
    //
    // It does not own content and it does not persist it. Rebuild()
    // asks every IContentSource to contribute, then validates the whole
    // set. Reads are snapshots, so an API request cannot observe a
    // half-rebuilt registry.
    //
    public sealed class ContentRegistry
    {
        private static readonly Lazy<ContentRegistry> _current =
            new Lazy<ContentRegistry>(() => new ContentRegistry());

        public static ContentRegistry Current
        {
            get { return _current.Value; }
        }

        private readonly object _gate = new object();

        private readonly Dictionary<string, ContentDescriptor> _items =
            new Dictionary<string, ContentDescriptor>(
                StringComparer.OrdinalIgnoreCase);

        private readonly DependencyGraph _graph = new DependencyGraph();

        private readonly List<string> _sources = new List<string>();

        private readonly List<ContentIssue> _issues =
            new List<ContentIssue>();

        public DependencyGraph Graph
        {
            get { return _graph; }
        }

        public ICapabilityLookup Capabilities { get; private set; }

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _items.Count;
                }
            }
        }

        public DateTime LoadedUtc { get; private set; }

        public bool Loaded { get; private set; }

        public IReadOnlyList<string> Sources
        {
            get
            {
                lock (_gate)
                {
                    return _sources.ToArray();
                }
            }
        }

        public IReadOnlyList<ContentIssue> Issues
        {
            get
            {
                lock (_gate)
                {
                    return _issues.ToArray();
                }
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                _items.Clear();
                _graph.Clear();
                _sources.Clear();
                _issues.Clear();
                Capabilities = null;
                Loaded = false;
            }
        }

        public void SetCapabilities(ICapabilityLookup lookup)
        {
            lock (_gate)
            {
                Capabilities = lookup;
            }
        }

        public void AddSource(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            lock (_gate)
            {
                _sources.Add(name);
            }
        }

        //
        // Adds a descriptor during a bulk load. Sources use this and
        // Rebuild() validates once at the end; validating per item would
        // be quadratic across thousands of spawn nodes.
        //
        public void Add(ContentDescriptor descriptor)
        {
            if (descriptor == null ||
                string.IsNullOrWhiteSpace(descriptor.Id))
            {
                return;
            }

            lock (_gate)
            {
                _items[descriptor.Id] = descriptor;
            }
        }

        //
        // Replaces the descriptor with the same id. Used by the save
        // path so a definition is visible to dependants and validation
        // immediately, without a full rebuild of the spawn store.
        //
        public void Upsert(ContentDescriptor descriptor)
        {
            if (descriptor == null ||
                string.IsNullOrWhiteSpace(descriptor.Id))
            {
                return;
            }

            lock (_gate)
            {
                _items[descriptor.Id] = descriptor;

                RebuildGraphLocked();
            }
        }

        public bool Remove(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                bool removed = _items.Remove(id);

                if (removed)
                {
                    RebuildGraphLocked();
                }

                return removed;
            }
        }

        //
        // Drops every descriptor contributed by one source. Used when a
        // source re-indexes its whole set (spawns after JsonReload).
        //
        public int RemoveOrigin(string origin)
        {
            if (string.IsNullOrWhiteSpace(origin))
            {
                return 0;
            }

            lock (_gate)
            {
                var ids = new List<string>();

                foreach (KeyValuePair<string, ContentDescriptor> pair in _items)
                {
                    if (pair.Value != null &&
                        string.Equals(
                            pair.Value.Origin,
                            origin,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        ids.Add(pair.Key);
                    }
                }

                foreach (string id in ids)
                {
                    _items.Remove(id);
                }

                if (ids.Count > 0)
                {
                    RebuildGraphLocked();
                }

                return ids.Count;
            }
        }

        public bool Contains(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                return _items.ContainsKey(id);
            }
        }

        public bool TryGet(string id, out ContentDescriptor descriptor)
        {
            descriptor = null;

            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                return _items.TryGetValue(id, out descriptor);
            }
        }

        public ContentDescriptor[] All()
        {
            lock (_gate)
            {
                var result = new ContentDescriptor[_items.Count];
                _items.Values.CopyTo(result, 0);
                return result;
            }
        }

        public List<ContentDescriptor> ByKind(ContentKind kind)
        {
            var result = new List<ContentDescriptor>();

            foreach (ContentDescriptor descriptor in All())
            {
                if (descriptor.Kind == kind)
                {
                    result.Add(descriptor);
                }
            }

            return result;
        }

        //
        // Classifies an id without needing a descriptor. This is what
        // lets a compiled type and an authored definition answer the
        // same question.
        //
        public ContentKind KindOf(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return ContentKind.Unknown;
            }

            if (TryGet(id, out ContentDescriptor descriptor))
            {
                return descriptor.Kind;
            }

            //
            // The catalog answers the common case (a creature or item
            // class) without a reflection lookup. A name it does not
            // index still falls through to FindTypeByName, so nothing
            // that resolved before resolves differently now.
            //
            ContentKind known = TypeCatalog.Current.KindOf(id);

            if (known != ContentKind.Unknown)
            {
                return known;
            }

            Type type = ScriptCompiler.FindTypeByName(id);

            if (type == null)
            {
                return ContentKind.Unknown;
            }

            if (typeof(Mobile).IsAssignableFrom(type))
            {
                return ContentKind.Creature;
            }

            if (typeof(Item).IsAssignableFrom(type))
            {
                return ContentKind.Item;
            }

            return ContentKind.Type;
        }

        public void RebuildGraph()
        {
            lock (_gate)
            {
                RebuildGraphLocked();
            }
        }

        public IReadOnlyList<ContentIssue> Validate()
        {
            lock (_gate)
            {
                _issues.Clear();
                _issues.AddRange(
                    ContentValidator.Validate(this, NodeRegistry.Current));

                return _issues.ToArray();
            }
        }

        private void RebuildGraphLocked()
        {
            //
            // KindOf is passed in so an edge can be classified by what its
            // target actually is, not just by the field it came from.
            // Monitor is reentrant, so this is safe under _gate.
            //
            _graph.Rebuild(_items.Values, KindOf);
        }

        //
        // Full reload: reset, ask every source, validate, report.
        // Runs on the game thread during Crucible initialization and on
        // demand from [ContentRegistry reload.
        //
        public static void Rebuild()
        {
            ContentRegistry registry = Current;

            registry.Reset();
            NodeRegistry.Current.Reset();

            //
            // Types do not change while the shard runs, so the catalog is
            // built with the rest of the registry rather than on the
            // first question that needs it: validation and every KindOf
            // call after startup then read a map that is already there.
            //
            TypeCatalog.Current.Rebuild();

            List<IContentSource> sources = DiscoverSources();

            foreach (IContentSource source in sources)
            {
                try
                {
                    source.Contribute(registry, NodeRegistry.Current);
                    registry.AddSource(source.Name);
                }
                catch (Exception ex)
                {
                    registry.AddSource(source.Name + " (failed)");
                    Console.WriteLine(
                        $"[ContentRegistry] Source '{source.Name}' " +
                        $"failed: {ex.Message}");
                }
            }

            registry.RebuildGraph();

            IReadOnlyList<ContentIssue> issues = registry.Validate();

            registry.Loaded = true;
            registry.LoadedUtc = DateTime.UtcNow;

            int errors = 0;
            int warnings = 0;
            const int warningLogLimit = 20;

            foreach (ContentIssue issue in issues)
            {
                if (issue.Severity == ContentIssueSeverity.Error)
                {
                    errors++;
                    Console.WriteLine(
                        $"[ContentRegistry] ERROR {issue.Code} " +
                        $"[{issue.Subject}] {issue.Message}");
                }
                else
                {
                    warnings++;

                    //
                    // A counted-but-unprinted warning is invisible: the
                    // summary says "3 warning(s)" and the log says nothing
                    // about them. Print the first few so a run can be
                    // repaired from its own output.
                    //
                    if (warnings <= warningLogLimit)
                    {
                        Console.WriteLine(
                            $"[ContentRegistry] WARN {issue.Code} " +
                            $"[{issue.Subject}] {issue.Message}");
                    }
                }
            }

            if (warnings > warningLogLimit)
            {
                Console.WriteLine(
                    $"[ContentRegistry] ...and {warnings - warningLogLimit} " +
                    "more warning(s); run [ContentRegistry validate.");
            }

            Console.WriteLine(
                $"[ContentRegistry] {registry.Count} descriptor(s), " +
                $"{registry.Graph.Count} reference(s), " +
                $"{NodeRegistry.Current.Count} node(s), " +
                $"{errors} error(s), {warnings} warning(s) " +
                $"from {registry.Sources.Count} source(s).");
        }

        public static List<IContentSource> DiscoverSources()
        {
            var sources = new List<IContentSource>();
            var seen = new HashSet<Type>();

            foreach (Assembly assembly in Assemblies())
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    var loaded = new List<Type>();

                    foreach (Type type in ex.Types)
                    {
                        if (type != null)
                        {
                            loaded.Add(type);
                        }
                    }

                    types = loaded.ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    if (!typeof(IContentSource).IsAssignableFrom(type) ||
                        type.IsInterface ||
                        type.IsAbstract ||
                        type.GetConstructor(Type.EmptyTypes) == null ||
                        !seen.Add(type))
                    {
                        continue;
                    }

                    try
                    {
                        sources.Add((IContentSource)Activator.CreateInstance(type));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(
                            $"[ContentRegistry] Could not create source " +
                            $"'{type.Name}': {ex.Message}");
                    }
                }
            }

            sources.Sort(
                (a, b) => string.Compare(
                    a.Name,
                    b.Name,
                    StringComparison.OrdinalIgnoreCase));

            return sources;
        }

        private static IEnumerable<Assembly> Assemblies()
        {
            var seen = new HashSet<Assembly>();

            Assembly[] loaded = ScriptCompiler.Assemblies;

            if (loaded != null)
            {
                foreach (Assembly assembly in loaded)
                {
                    if (assembly != null && seen.Add(assembly))
                    {
                        yield return assembly;
                    }
                }
            }

            Assembly own = typeof(ContentRegistry).Assembly;

            if (seen.Add(own))
            {
                yield return own;
            }
        }
    }
}
