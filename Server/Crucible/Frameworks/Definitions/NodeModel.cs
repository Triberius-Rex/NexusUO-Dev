// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Definitions
{
    //
    // A pin is an input or an output. Its Kind says what it carries:
    // "exec", "corpse", "mobile", "creature", "item", "number",
    // "bool" or empty for a wildcard. Input/output used to be conflated
    // with exec/data, which meant the registry could not tell the editor
    // which side of a node a pin sits on.
    //
    public enum NodePinDirection
    {
        Input = 0,
        Output = 1
    }

    //
    // The widget a property editor renders. This is the only place the
    // kind of a node property is declared; the Lab, the validator and any
    // future generated reference read it.
    //
    public enum NodePropertyType
    {
        Text = 0,
        Number,
        Boolean,
        Choice,
        Table,
        TextList,
        Reference,
        Creature,
        Item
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

        // The label drawn beside the pin.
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
            DefaultValue = defaultValue ?? string.Empty;
        }

        public string Name { get; }

        // What the inspector draws as the field label.
        public string Label { get; private set; } = string.Empty;

        public NodePropertyType Type { get; }

        public bool Required { get; }

        public string DefaultValue { get; }

        public string Help { get; private set; } = string.Empty;

        //
        // A value the choices are not spelled out for, because a page
        // constant owns them: SKILLS, SLAYERS, AI_TYPES, FIGHT_MODES,
        // LOOT_PACKS or RESISTANCES. The vocabulary is shared by several
        // nodes, so it is not per-node metadata.
        //
        public string Source { get; private set; } = string.Empty;

        public List<string> Options { get; } = new List<string>();

        // Columns of a Table property.
        public List<NodePropertyDescriptor> Columns { get; } =
            new List<NodePropertyDescriptor>();

        public NodePropertyDescriptor WithLabel(string label)
        {
            Label = label ?? string.Empty;
            return this;
        }

        public NodePropertyDescriptor WithHelp(string help)
        {
            Help = help ?? string.Empty;
            return this;
        }

        public NodePropertyDescriptor WithOptions(params string[] options)
        {
            if (options != null)
            {
                foreach (string option in options)
                {
                    Options.Add(option);
                }
            }

            return this;
        }

        public NodePropertyDescriptor WithSource(string source)
        {
            Source = source ?? string.Empty;
            return this;
        }

        public NodePropertyDescriptor WithColumn(NodePropertyDescriptor column)
        {
            if (column != null)
            {
                Columns.Add(column);
            }

            return this;
        }
    }

    //
    // What the engine knows about a node type.
    //
    // This is the registry entry the graph dispatcher, the editor palette
    // and the validator all read. It describes a node; it does not
    // execute one. Execution still lives in PrototypeGraph, and
    // PrototypeGraph.VerifyRegistry compares the two.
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

        // The name the palette and the node header show.
        public string Title { get; private set; } = string.Empty;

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

        public NodeDescriptor WithTitle(string title)
        {
            Title = string.IsNullOrEmpty(title) ? Id : title;
            return this;
        }

        public NodeDescriptor WithPin(
            string name,
            int index,
            NodePinDirection direction,
            string kind)
        {
            Pins.Add(new NodePinDescriptor(name, index, direction, kind));
            return this;
        }

        //
        // Appends a pin of this direction at the next index, so a
        // descriptor reads in the order the editor draws. The exec entry
        // is `In("exec")`; a data pin names what it carries, `In("Target",
        // "creature")`.
        //
        public NodeDescriptor In(string name, string kind = "exec")
        {
            return AddPin(name, kind, NodePinDirection.Input);
        }

        public NodeDescriptor Out(string name, string kind = "exec")
        {
            return AddPin(name, kind, NodePinDirection.Output);
        }

        //
        // One pin, at the next index on its side. `In("exec")` is the exec
        // entry; `Out("Value", "number")` is a data output.
        //
        private NodeDescriptor AddPin(
            string name,
            string kind,
            NodePinDirection direction)
        {
            int index = 0;

            foreach (NodePinDescriptor pin in Pins)
            {
                if (pin.Direction == direction)
                {
                    index++;
                }
            }

            string carried = string.IsNullOrWhiteSpace(kind) ? "exec" : kind;

            return WithPin(name, index, direction, carried);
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

        //
        // The form the registry uses for most fields: a label, a widget,
        // a default and, for a Choice, the values.
        //
        public NodeDescriptor Field(
            string name,
            string label,
            NodePropertyType type,
            string defaultValue = "",
            bool required = false)
        {
            Properties.Add(
                new NodePropertyDescriptor(name, type, required, defaultValue)
                    .WithLabel(label ?? name));

            return this;
        }

        public NodeDescriptor Choice(
            string name,
            string label,
            string defaultValue,
            params string[] options)
        {
            Properties.Add(
                new NodePropertyDescriptor(
                    name,
                    NodePropertyType.Choice,
                    false,
                    defaultValue)
                    .WithLabel(label ?? name)
                    .WithOptions(options));

            return this;
        }

        //
        // A choice whose values are a shared vocabulary the page owns:
        // SKILLS, SLAYERS, AI_TYPES, FIGHT_MODES, LOOT_PACKS,
        // RESISTANCES, MOUNTS or LAYERS. Several nodes read the same
        // list, so it is not node metadata and does not belong in the
        // descriptor.
        //
        public NodeDescriptor ChoiceFrom(
            string name,
            string label,
            string defaultValue,
            string source)
        {
            Properties.Add(
                new NodePropertyDescriptor(
                    name,
                    NodePropertyType.Choice,
                    false,
                    defaultValue)
                    .WithLabel(label ?? name)
                    .WithSource(source));

            return this;
        }

        public NodeDescriptor Table(
            string name,
            string label,
            params NodePropertyDescriptor[] columns)
        {
            var property = new NodePropertyDescriptor(
                name,
                NodePropertyType.Table,
                false,
                string.Empty).WithLabel(label ?? name);

            if (columns != null)
            {
                foreach (NodePropertyDescriptor column in columns)
                {
                    property.WithColumn(column);
                }
            }

            Properties.Add(property);
            return this;
        }

        public static NodePropertyDescriptor Column(
            string name,
            string label,
            NodePropertyType type,
            string defaultValue = "")
        {
            return new NodePropertyDescriptor(
                name,
                type,
                false,
                defaultValue).WithLabel(label ?? name);
        }
    }
}
