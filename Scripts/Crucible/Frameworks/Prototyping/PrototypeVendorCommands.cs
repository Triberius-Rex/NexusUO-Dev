// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server;
using Server.Commands;
using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Targeting;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // In-game editor for a PrototypeVendor's catalogue.
    //
    // Every verb takes its arguments first and then asks for the vendor,
    // so one command can stock several merchants in a row from a hotkey.
    //
    public static class PrototypeVendorCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "VendorStock",
                AccessLevel.GameMaster,
                VendorStock_OnCommand);
        }

        [Usage(
            "VendorStock add <itemType> <price> [amount] [stack] | " +
            "sell <itemType|*> <price> | remove <n> | clear | " +
            "reload [definitionId] | list | why")]
        [Description(
            "Edits the buy and sell catalogue of a PrototypeVendor. " +
            "Give the arguments, then target the vendor.")]
        private static void VendorStock_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null || e.Length < 1)
            {
                PrintUsage(from);
                return;
            }

            switch (e.GetString(0).ToLowerInvariant())
            {
                case "add":
                    {
                        if (e.Length < 3)
                        {
                            PrintUsage(from);
                            return;
                        }

                        Type type = ResolveItemType(e.GetString(1), from);

                        if (type == null)
                        {
                            return;
                        }

                        int price = e.GetInt32(2);
                        int amount = e.Length > 3 ? e.GetInt32(3) : 10;
                        bool stacks = e.Length > 4 &&
                            e.GetString(4).StartsWith(
                                "stack",
                                StringComparison.OrdinalIgnoreCase);

                        from.Target = new VendorTarget(
                            (vendor, user) =>
                            {
                                if (vendor.AddStock(
                                        type,
                                        price,
                                        amount,
                                        stacks,
                                        out string error))
                                {
                                    user.SendMessage(
                                        1152,
                                        $"Now selling {amount} x {type.Name} " +
                                        $"at {price} gp ({vendor.StockLines} " +
                                        "stock lines).");
                                    return;
                                }

                                user.SendMessage(33, error);
                            });
                        return;
                    }

                case "sell":
                    {
                        if (e.Length < 3)
                        {
                            PrintUsage(from);
                            return;
                        }

                        Type type = ResolveItemType(e.GetString(1), from);

                        if (type == null)
                        {
                            return;
                        }

                        int price = e.GetInt32(2);

                        from.Target = new VendorTarget(
                            (vendor, user) =>
                            {
                                if (vendor.AddSell(type, price, out string error))
                                {
                                    user.SendMessage(
                                        1152,
                                        $"Now buying {type.Name} at {price} " +
                                        $"gp ({vendor.SellLines} sell lines).");
                                    return;
                                }

                                user.SendMessage(33, error);
                            });
                        return;
                    }

                case "remove":
                    {
                        if (e.Length < 2)
                        {
                            PrintUsage(from);
                            return;
                        }

                        int index = e.GetInt32(1);

                        from.Target = new VendorTarget(
                            (vendor, user) =>
                            {
                                if (vendor.Remove(index))
                                {
                                    user.SendMessage(1152, $"Removed line {index}.");
                                    return;
                                }

                                user.SendMessage(
                                    33,
                                    $"There is no line {index} on that vendor.");
                            });
                        return;
                    }

                case "clear":
                    from.Target = new VendorTarget(
                        (vendor, user) =>
                        {
                            vendor.ClearCatalogue();
                            user.SendMessage(1152, "Catalogue cleared.");
                        });
                    return;

                //
                // A vendor's catalogue is serialized with the mobile, so a
                // merchant placed before its definition had a catalogue (or
                // before a line was added) keeps the old, empty copy. This
                // re-reads the definition it came from.
                //
                case "reload":
                    {
                        string id = e.Length > 1 ? e.GetString(1) : null;

                        from.Target = new VendorTarget(
                            (vendor, user) =>
                            {
                                string definitionId = id;

                                if (string.IsNullOrWhiteSpace(definitionId))
                                {
                                    definitionId =
                                        (XmlAttach.FindAttachment(
                                            vendor,
                                            typeof(PrototypeAttachment)) as
                                            PrototypeAttachment)?.DefinitionId;
                                }

                                if (string.IsNullOrWhiteSpace(definitionId))
                                {
                                    user.SendMessage(
                                        33,
                                        "That vendor has no definition. " +
                                        "Use [VendorStock reload <id>.");
                                    return;
                                }

                                if (!DefinitionSpawner.TryFind(
                                        definitionId,
                                        out string path))
                                {
                                    user.SendMessage(
                                        33,
                                        $"No definition named '{definitionId}'.");
                                    return;
                                }

                                if (!PrototypeVendorCatalogue.Apply(
                                        vendor,
                                        path,
                                        out int stock,
                                        out int sells,
                                        out string error))
                                {
                                    user.SendMessage(33, error);
                                    return;
                                }

                                user.SendMessage(
                                    1152,
                                    $"Reloaded '{definitionId}': " +
                                    $"{stock} sells, {sells} buys.");
                            });
                        return;
                    }

                case "list":
                    from.Target = new VendorTarget(
                        (vendor, user) => Describe(vendor, user));
                    return;

                //
                // Answers "is it even looking at my pack?" by naming the
                // CLR type of everything carried and whether a sell line
                // accepts it, which is what the matching actually uses.
                //
                case "why":
                    from.Target = new VendorTarget(
                        (vendor, user) => Explain(vendor, user));
                    return;
            }

            PrintUsage(from);
        }

        private static void Describe(PrototypeVendor vendor, Mobile from)
        {
            if (vendor.Stock.Count == 0 && vendor.Sells.Count == 0)
            {
                from.SendMessage(1152, "That vendor has an empty catalogue.");
                return;
            }

            int index = 1;

            foreach (VendorStockLine line in vendor.Stock)
            {
                from.SendMessage(
                    1152,
                    $"{index++}. sells {line.Amount} x {line.TypeName} " +
                    $"at {line.Price} gp" +
                    (line.Stacks ? " (stackable)" : string.Empty));
            }

            foreach (VendorSellLine line in vendor.Sells)
            {
                from.SendMessage(
                    1152,
                    $"{index++}. buys " +
                    (PrototypeVendor.IsAnyItem(line.TypeName)
                        ? "any item"
                        : line.TypeName) +
                    $" at {line.Price} gp");
            }
        }

        private static void Explain(PrototypeVendor vendor, Mobile from)
        {
            Container pack = from == null ? null : from.Backpack;

            if (pack == null)
            {
                from?.SendMessage(33, "You have no backpack.");
                return;
            }

            IShopSellInfo[] info = vendor.GetSellInfo();
            Item[] items = pack.FindItemsByType(typeof(Item), true);

            from.SendMessage(
                1152,
                $"{info.Length} sell table(s), {vendor.SellLines} buy line(s); " +
                $"{items.Length} item(s) in the pack.");

            int shown = 0;

            foreach (Item item in items)
            {
                if (item == null || item.Deleted)
                {
                    continue;
                }

                bool sellable = false;

                for (int i = 0; i < info.Length && !sellable; i++)
                {
                    sellable = info[i].IsSellable(item);
                }

                string state = sellable
                    ? "sellable"
                    : item.IsStandardLoot()
                        ? "no match"
                        : "blessed or insured";

                from.SendMessage(
                    1152,
                    $"{item.Name ?? item.LabelNumber.ToString()} " +
                    $"[{item.GetType().Name}] {state}");

                if (++shown >= 20)
                {
                    from.SendMessage(1152, "...");
                    break;
                }
            }
        }

        private static Type ResolveItemType(string name, Mobile from)
        {
            if (PrototypeVendor.IsAnyItem(name))
            {
                return typeof(Item);
            }

            Type type = ScriptCompiler.FindTypeByName(name);

            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                from.SendMessage(33, $"'{name}' is not an item type.");
                return null;
            }

            return type;
        }

        private static void PrintUsage(Mobile from)
        {
            if (from == null)
            {
                return;
            }

            from.SendMessage(
                33,
                "Usage: [VendorStock add <itemType> <price> [amount] [stack] | " +
                "sell <itemType|*> <price> | remove <n> | clear | " +
                "reload [definitionId] | list | why");
        }

        private class VendorTarget : Target
        {
            private readonly Action<PrototypeVendor, Mobile> _apply;

            public VendorTarget(Action<PrototypeVendor, Mobile> apply)
                : base(12, false, TargetFlags.None)
            {
                _apply = apply;
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                if (targeted is PrototypeVendor vendor)
                {
                    if (vendor.Deleted)
                    {
                        from.SendMessage(33, "That vendor is gone.");
                        return;
                    }

                    _apply(vendor, from);
                    return;
                }

                from.SendMessage(33, "Target a PrototypeVendor.");
            }
        }
    }
}
