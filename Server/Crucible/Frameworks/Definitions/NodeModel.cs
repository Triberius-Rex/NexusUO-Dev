using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    public enum NodePinDirection
    {
        Exec = 0,
        Data = 1
    }

    public enum NodePropertyType
    {
        Text = 0,
        Number,
        Boolean,
        Choice,
        Table,
        TextList,
        Reference
    }

    public sealed class NodePinDescriptor
    {
        public NodePinDescriptor(
            string name,
            int index,
            NodePinDirection direction,
            string kind)
        {
            Name = name ?? string.Empty;
            Index = index;
            Direction = direction;
            Kind = kind ?? string.Empty;
        }

        public string Name { get; }

        public int Index { get; }

        public NodePinDirection Direction { get; }

        //
        // "exec", "corpse", "mobile", "creature", "item", "number",
        // "bool" or empty for a wildcard.
        //
        public string Kind { get; }
    }

    public sealed class NodePropertyDescriptor
    {
        public NodePropertyDescriptor(
            string name,
            NodePropertyType type,
            bool required,
            string defaultValue)
        {
            Name = name ?? string.Empty;
            Type = type;
            Required = required;
            DefaultValue = defaultValue;
        }

        public string Name { get; }

        public NodePropertyType Type { get; }

        public bool Required { get; }

        public string DefaultValue { get; }

        public List<string> Options { get; } = new List<string>();
    }

    //
    // What the engine knows about a node type.
    //
    // This is the registry entry the graph dispatcher, the editor palette
    // and the validator all read. It describes a node; it does not
    // execute one. Execution still lives in PrototypeGraph.
    //
    public sealed class NodeDescriptor
    {
        public NodeDescriptor(
            string id,
            string category,
            string description,
            bool declarative)
        {
            Id = (id ?? string.Empty).Trim();
            Category = category ?? string.Empty;
            Description = description ?? string.Empty;
            Declarative = declarative;
        }

        public string Id { get; }

        public string Category { get; }

        public string Description { get; }

        //
        // True when the node describes the instance during the build
        // pass and needs no wiring.
        //
        public bool Declarative { get; }

        public List<NodePinDescriptor> Pins { get; } =
            new List<NodePinDescriptor>();

        public List<NodePropertyDescriptor> Properties { get; } =
            new List<NodePropertyDescriptor>();

        public NodeDescriptor WithPin(
            string name,
            int index,
            NodePinDirection direction,
            string kind)
        {
            Pins.Add(new NodePinDescriptor(name, index, direction, kind));
            return this;
        }

        public NodeDescriptor WithProperty(
            string name,
            NodePropertyType type,
            bool required,
            string defaultValue)
        {
            Properties.Add(
                new NodePropertyDescriptor(
                    name,
                    type,
                    required,
                    defaultValue));

            return this;
        }
    }
}
