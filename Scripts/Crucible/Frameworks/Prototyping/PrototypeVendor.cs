// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

using Server;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // A vendor whose catalogue is data instead of a class.
    //
    // Every stock vendor in Scripts/Mobiles/NPCs builds its SBInfo in
    // InitSBInfo(), so a new shop means a new class and a rebuild. This
    // one keeps its lines on the mobile: [Add PrototypeVendor plus
    // [VendorStock add ... is the whole job, the catalogue survives a
    // restart, and the Prototyping Lab can spawn it as a base type
    // (a definition with baseType "PrototypeVendor").
    //
    // A stock line is what the vendor sells; a sell line is what it will
    // buy from a player, at the price given. Both lists are edited with
    // [VendorStock and serialized with the vendor.
    //
    public class PrototypeVendor : BaseVendor
    {
        private readonly List<SBInfo> m_SBInfos = new List<SBInfo>();
        private readonly List<VendorStockLine> m_Stock =
            new List<VendorStockLine>();

        private readonly List<VendorSellLine> m_Sells =
            new List<VendorSellLine>();

        [Constructable]
        public PrototypeVendor()
            : base("the merchant")
        {
            SetSkill(SkillName.ItemID, 65.0, 88.0);
        }

        public PrototypeVendor(Serial serial)
            : base(serial)
        {
        }

        protected override List<SBInfo> SBInfos => m_SBInfos;

        public override void InitSBInfo()
        {
            m_SBInfos.Add(new PrototypeVendorInfo(this));
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public int StockLines => m_Stock.Count;

        [CommandProperty(AccessLevel.GameMaster)]
        public int SellLines => m_Sells.Count;

        public List<VendorStockLine> Stock => m_Stock;

        public List<VendorSellLine> Sells => m_Sells;

        public bool AddStock(
            Type type,
            int price,
            int amount,
            bool stacks,
            out string error,
            bool rebuild = true)
        {
            error = null;

            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                error = "That is not an item type.";
                return false;
            }

            if (amount < 1)
            {
                amount = 1;
            }

            m_Stock.Add(new VendorStockLine
            {
                TypeName = type.Name,
                Price = Math.Max(0, price),
                Amount = amount,
                ItemID = ResolveItemID(type),
                Stacks = stacks
            });

            if (rebuild)
            {
                Rebuild();
            }

            return true;
        }

        //
        // "*", "any" and "all" all mean the vendor buys any item. It is
        // stored as "*" so [VendorStock list reads as a wildcard instead of
        // claiming the vendor only buys the base Item class.
        //
        public static bool IsAnyItem(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            string trimmed = name.Trim();

            return trimmed == "*" ||
                   string.Equals(trimmed, "any", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase);
        }

        public bool AddSell(
            Type type,
            int price,
            out string error,
            bool rebuild = true)
        {
            error = null;

            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                error = "That is not an item type.";
                return false;
            }

            m_Sells.Add(new VendorSellLine
            {
                TypeName = type == typeof(Item) ? "*" : type.Name,
                Price = Math.Max(1, price)
            });

            if (rebuild)
            {
                Rebuild();
            }

            return true;
        }

        //
        // 1-based, stock first and then sell lines, which is the order
        // [VendorStock list prints.
        //
        public bool Remove(int index)
        {
            if (index < 1)
            {
                return false;
            }

            if (index <= m_Stock.Count)
            {
                m_Stock.RemoveAt(index - 1);
                Rebuild();
                return true;
            }

            index -= m_Stock.Count;

            if (index <= m_Sells.Count)
            {
                m_Sells.RemoveAt(index - 1);
                Rebuild();
                return true;
            }

            return false;
        }

        public void ClearCatalogue(bool rebuild = true)
        {
            m_Stock.Clear();
            m_Sells.Clear();

            if (rebuild)
            {
                Rebuild();
            }
        }

        //
        // BaseVendor builds its SBInfo from SBInfos and caches the result
        // in m_ArmorBuyInfo / m_ArmorSellInfo, so every edit has to run
        // LoadSBInfo() again or the change stays invisible until the
        // next restart.
        //
        // Callers that add many lines pass rebuild: false and call this
        // once at the end.
        //
        public void Rebuild()
        {
            LoadSBInfo();
            Restock();
        }

        private static int ResolveItemID(Type type)
        {
            try
            {
                if (Activator.CreateInstance(type) is Item item)
                {
                    int itemID = item.ItemID;

                    item.Delete();

                    return itemID;
                }
            }
            catch
            {
                //
                // A type with a side-effecting constructor only costs the
                // display graphic; the row still works.
                //
            }

            return 0x0E76; // backpack
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version

            writer.Write(m_Stock.Count);

            foreach (VendorStockLine line in m_Stock)
            {
                writer.Write(line.TypeName ?? string.Empty);
                writer.Write(line.Price);
                writer.Write(line.Amount);
                writer.Write(line.ItemID);
                writer.Write(line.Stacks);
            }

            writer.Write(m_Sells.Count);

            foreach (VendorSellLine line in m_Sells)
            {
                writer.Write(line.TypeName ?? string.Empty);
                writer.Write(line.Price);
            }
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt(); // version

            m_Stock.Clear();

            int stockCount = reader.ReadInt();

            for (int i = 0; i < stockCount; i++)
            {
                m_Stock.Add(new VendorStockLine
                {
                    TypeName = reader.ReadString(),
                    Price = reader.ReadInt(),
                    Amount = reader.ReadInt(),
                    ItemID = reader.ReadInt(),
                    Stacks = reader.ReadBool()
                });
            }

            m_Sells.Clear();

            int sellCount = reader.ReadInt();

            for (int i = 0; i < sellCount; i++)
            {
                m_Sells.Add(new VendorSellLine
                {
                    TypeName = reader.ReadString(),
                    Price = reader.ReadInt()
                });
            }

            //
            // BaseVendor.Deserialize ran LoadSBInfo() before these lines
            // existed, so the catalogue is rebuilt now that they do.
            //
            LoadSBInfo();
        }
    }

    //
    // One shelf: an item the vendor sells, its price and its restock size.
    //
    public class VendorStockLine
    {
        public string TypeName { get; set; }

        public int Price { get; set; }

        public int Amount { get; set; }

        public int ItemID { get; set; }

        public bool Stacks { get; set; }
    }

    //
    // One thing the vendor will buy back, and what it pays for it.
    //
    public class VendorSellLine
    {
        public string TypeName { get; set; }

        public int Price { get; set; }
    }

    //
    // Built fresh from the vendor's lists every time LoadSBInfo() runs,
    // so the catalogue is always the vendor's own.
    //
    public class PrototypeVendorInfo : SBInfo
    {
        private readonly List<GenericBuyInfo> m_BuyInfo =
            new List<GenericBuyInfo>();

        private readonly PrototypeSellInfo m_SellInfo = new PrototypeSellInfo();

        public PrototypeVendorInfo(PrototypeVendor vendor)
        {
            if (vendor == null)
            {
                return;
            }

            foreach (VendorStockLine line in vendor.Stock)
            {
                Type type = ScriptCompiler.FindTypeByName(line.TypeName);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    continue;
                }

                m_BuyInfo.Add(
                    new GenericBuyInfo(
                        type,
                        Math.Max(0, line.Price),
                        Math.Max(1, line.Amount),
                        line.ItemID,
                        0,
                        line.Stacks));
            }

            foreach (VendorSellLine line in vendor.Sells)
            {
                if (PrototypeVendor.IsAnyItem(line.TypeName))
                {
                    m_SellInfo.Add(typeof(Item), Math.Max(1, line.Price));
                    continue;
                }

                Type type = ScriptCompiler.FindTypeByName(line.TypeName);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    continue;
                }

                m_SellInfo.Add(type, Math.Max(1, line.Price));
            }
        }

        public override IShopSellInfo SellInfo => m_SellInfo;

        public override List<GenericBuyInfo> BuyInfo => m_BuyInfo;
    }

    //
    // The sell side of a PrototypeVendorInfo.
    //
    // GenericSellInfo matches an item's exact type only, so a line for
    // BaseWeapon bought nothing while a line for Longsword refused every
    // other sword. Stock vendors live with that because each one lists the
    // handful of types it wants; a data-driven catalogue does not, because
    // "this merchant buys weapons" is the useful line.
    //
    // A line therefore matches any item assignable to its type, the most
    // specific line wins, and "*" (typeof(Item)) matches everything.
    //
    public class PrototypeSellInfo : IShopSellInfo
    {
        private readonly List<KeyValuePair<Type, int>> m_Entries =
            new List<KeyValuePair<Type, int>>();

        private Type[] m_Types;

        public void Add(Type type, int price)
        {
            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                return;
            }

            m_Entries.Add(
                new KeyValuePair<Type, int>(type, Math.Max(1, price)));

            m_Types = null;
        }

        public Type[] Types
        {
            get
            {
                if (m_Types != null)
                {
                    return m_Types;
                }

                var types = new List<Type>();

                foreach (KeyValuePair<Type, int> entry in m_Entries)
                {
                    if (!types.Contains(entry.Key))
                    {
                        types.Add(entry.Key);
                    }
                }

                m_Types = types.ToArray();
                return m_Types;
            }
        }

        public bool IsSellable(Item item)
        {
            return item != null &&
                   !item.QuestItem &&
                   Matches(item, out int _);
        }

        public bool IsResellable(Item item)
        {
            return IsSellable(item);
        }

        public int GetSellPriceFor(Item item)
        {
            return GetSellPriceFor(item, null);
        }

        public int GetSellPriceFor(Item item, BaseVendor vendor)
        {
            if (item == null || !Matches(item, out int price))
            {
                return 0;
            }

            if (item is BaseArmor armor)
            {
                if (armor.Quality == ItemQuality.Low)
                {
                    price = (int)(price * 0.60);
                }
                else if (armor.Quality == ItemQuality.Exceptional)
                {
                    price = (int)(price * 1.25);
                }
            }
            else if (item is BaseWeapon weapon)
            {
                if (weapon.Quality == ItemQuality.Low)
                {
                    price = (int)(price * 0.60);
                }
                else if (weapon.Quality == ItemQuality.Exceptional)
                {
                    price = (int)(price * 1.25);
                }
            }

            return Math.Max(1, price);
        }

        public int GetBuyPriceFor(Item item)
        {
            return GetBuyPriceFor(item, null);
        }

        public int GetBuyPriceFor(Item item, BaseVendor vendor)
        {
            return (int)(1.90 * GetSellPriceFor(item, vendor));
        }

        public string GetNameFor(Item item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            if (item.Name != null)
            {
                return item.Name;
            }

            return item.LabelNumber.ToString();
        }

        //
        // The closest line wins: an exact entry beats a base class, a base
        // class beats the "*" entry, so a merchant can buy weapons at 10 gp
        // and everything else at 2.
        //
        private bool Matches(Item item, out int price)
        {
            price = 0;

            if (item == null)
            {
                return false;
            }

            Type concrete = item.GetType();
            bool found = false;
            int best = int.MaxValue;

            foreach (KeyValuePair<Type, int> entry in m_Entries)
            {
                if (!entry.Key.IsAssignableFrom(concrete))
                {
                    continue;
                }

                int distance = Distance(concrete, entry.Key);

                if (distance < best)
                {
                    best = distance;
                    price = entry.Value;
                    found = true;
                }
            }

            return found;
        }

        private static int Distance(Type concrete, Type match)
        {
            int distance = 0;

            for (Type current = concrete; current != null; current = current.BaseType)
            {
                if (current == match)
                {
                    return distance;
                }

                distance++;
            }

            return int.MaxValue;
        }
    }

    //
    // Reads a definition's vendor.catalogue node and replaces a live
    // vendor's catalogue with it.
    //
    // A vendor's catalogue is instance data, serialized with the mobile:
    // editing the definition only changes creatures spawned afterwards. A
    // merchant placed before the node existed therefore keeps an empty
    // catalogue and answers "You have nothing I would be interested in."
    // no matter what the player carries. [VendorStock reload runs this.
    //
    public static class PrototypeVendorCatalogue
    {
        public static bool Apply(
            PrototypeVendor vendor,
            string definitionPath,
            out int stockLines,
            out int sellLines,
            out string error)
        {
            stockLines = 0;
            sellLines = 0;
            error = null;

            if (vendor == null)
            {
                error = "No vendor.";
                return false;
            }

            try
            {
                using (JsonDocument document =
                       JsonDocument.Parse(File.ReadAllText(definitionPath)))
                {
                    if (!document.RootElement.TryGetProperty(
                            "nodes",
                            out JsonElement nodes) ||
                        nodes.ValueKind != JsonValueKind.Array)
                    {
                        error = "That definition has no nodes.";
                        return false;
                    }

                    bool found = false;

                    vendor.ClearCatalogue(false);

                    foreach (JsonElement node in nodes.EnumerateArray())
                    {
                        if (node.ValueKind != JsonValueKind.Object ||
                            !node.TryGetProperty(
                                "type",
                                out JsonElement typeName) ||
                            typeName.ValueKind != JsonValueKind.String ||
                            !string.Equals(
                                typeName.GetString(),
                                "vendor.catalogue",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        found = true;

                        if (!node.TryGetProperty(
                                "props",
                                out JsonElement props) ||
                            props.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        stockLines += AddStock(vendor, props);
                        sellLines += AddSell(vendor, props);
                    }

                    if (!found)
                    {
                        error = "That definition has no vendor.catalogue node.";
                        return false;
                    }

                    vendor.Rebuild();
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = "Could not read the definition: " + ex.Message;
                return false;
            }
        }

        private static int AddStock(PrototypeVendor vendor, JsonElement props)
        {
            int count = 0;

            foreach (JsonElement row in Rows(props, "buy"))
            {
                string name = Text(row, "type");
                Type type = ScriptCompiler.FindTypeByName(name);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    continue;
                }

                if (vendor.AddStock(
                        type,
                        Number(row, "price", 10),
                        Number(row, "amount", 10),
                        IsYes(Text(row, "stack")),
                        out _,
                        false))
                {
                    count++;
                }
            }

            return count;
        }

        private static int AddSell(PrototypeVendor vendor, JsonElement props)
        {
            int count = 0;

            foreach (JsonElement row in Rows(props, "sell"))
            {
                string name = Text(row, "type");

                Type type = PrototypeVendor.IsAnyItem(name)
                    ? typeof(Item)
                    : ScriptCompiler.FindTypeByName(name);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    continue;
                }

                if (vendor.AddSell(
                        type,
                        Number(row, "price", 3),
                        out _,
                        false))
                {
                    count++;
                }
            }

            return count;
        }

        private static IEnumerable<JsonElement> Rows(
            JsonElement props,
            string key)
        {
            if (!props.TryGetProperty(key, out JsonElement rows) ||
                rows.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }

            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object)
                {
                    yield return row;
                }
            }
        }

        private static string Text(JsonElement row, string key)
        {
            if (!row.TryGetProperty(key, out JsonElement value))
            {
                return string.Empty;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    return value.GetString() ?? string.Empty;

                case JsonValueKind.Number:
                    return value.ToString();

                case JsonValueKind.True:
                    return "true";

                default:
                    return string.Empty;
            }
        }

        private static int Number(
            JsonElement row,
            string key,
            int fallback)
        {
            string text = Text(row, key);

            return int.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value)
                ? value
                : fallback;
        }

        //
        // Shared with the stack column: free text, and anything that reads
        // as yes turns stacking on.
        //
        private static bool IsYes(string text)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "y":
                case "yes":
                case "true":
                case "1":
                case "stack":
                case "stackable":
                    return true;

                default:
                    return false;
            }
        }
    }
}
