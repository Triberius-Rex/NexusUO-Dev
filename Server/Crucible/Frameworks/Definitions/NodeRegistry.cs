// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // Crucible's node registry.
    //
    // PrototypeGraph used to be the only place that knew which node types
    // exist: a switch for execution and a hardcoded palette in the Lab.
    // This registry is the shared list. It lets validation reject an
    // unknown node type at save time, and it gives the editor and future
    // quest/event node families one place to declare their vocabulary.
    //
    public sealed class NodeRegistry
    {
        private static readonly Lazy<NodeRegistry> _current =
            new Lazy<NodeRegistry>(() => new NodeRegistry());

        public static NodeRegistry Current
        {
            get { return _current.Value; }
        }

        private readonly object _gate = new object();

        private readonly Dictionary<string, NodeDescriptor> _nodes =
            new Dictionary<string, NodeDescriptor>(
                StringComparer.OrdinalIgnoreCase);

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _nodes.Count;
                }
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                _nodes.Clear();
            }
        }

        public bool Register(NodeDescriptor descriptor)
        {
            if (descriptor == null ||
                string.IsNullOrWhiteSpace(descriptor.Id))
            {
                return false;
            }

            lock (_gate)
            {
                if (_nodes.ContainsKey(descriptor.Id))
                {
                    return false;
                }

                _nodes[descriptor.Id] = descriptor;
                return true;
            }
        }

        public bool IsKnown(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                return _nodes.ContainsKey(id);
            }
        }

        public bool TryGet(string id, out NodeDescriptor descriptor)
        {
            descriptor = null;

            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            lock (_gate)
            {
                return _nodes.TryGetValue(id, out descriptor);
            }
        }

        public NodeDescriptor[] All()
        {
            lock (_gate)
            {
                var result = new NodeDescriptor[_nodes.Count];
                _nodes.Values.CopyTo(result, 0);
                return result;
            }
        }

        public List<string> Categories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();

            foreach (NodeDescriptor descriptor in All())
            {
                if (seen.Add(descriptor.Category))
                {
                    result.Add(descriptor.Category);
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        //
        // Checks one node instance. Every descriptor is a closed schema,
        // including the event nodes that take no properties at all, so a
        // property the descriptor does not declare is an error.
        //
        public List<ContentIssue> ValidateNode(
            string id,
            IEnumerable<string> propertyNames)
        {
            var issues = new List<ContentIssue>();

            if (!TryGet(id, out NodeDescriptor descriptor))
            {
                issues.Add(
                    new ContentIssue(
                        ContentIssueSeverity.Error,
                        "node.unknown",
                        id ?? string.Empty,
                        "Unknown node type '" + id + "'."));

                return issues;
            }

            if (propertyNames == null)
            {
                return issues;
            }

            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (NodePropertyDescriptor property in descriptor.Properties)
            {
                known.Add(property.Name);
            }

            foreach (string name in propertyNames)
            {
                if (string.IsNullOrWhiteSpace(name) || known.Contains(name))
                {
                    continue;
                }

                issues.Add(
                    new ContentIssue(
                        ContentIssueSeverity.Error,
                        "node.property",
                        id ?? string.Empty,
                        "Node '" + id + "' does not declare a property " +
                        "named '" + name + "'."));
            }

            return issues;
        }
    }
}
