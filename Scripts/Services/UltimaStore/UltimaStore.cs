using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Server.Commands;
using Server.Engines.Points;
using Server.Engines.VendorSearching;
using Server.Gumps;
using Server.Items;
using Server.Mobiles;

namespace Server.Engines.UOStore
{
    public enum StoreCategory
    {
        None,
        Featured,
        Character,
        Equipment,
        Decorations,
        Mounts,
        Misc,
        Cart
    }

    public enum SortBy
    {
        Name,
        PriceLower,
        PriceHigher,
        Newest,
        Oldest
    }

    public static class UltimaStore
    {
        public static readonly string FilePath = Path.Combine("Saves/Misc", "UltimaStore.bin");
        public static readonly string JsonPath = Path.Combine("Data", "UltimaStore.json");

        public static bool Enabled { get => Configuration.Enabled; set => Configuration.Enabled = value; }

        public static List<StoreEntry> Entries { get; }
        public static Dictionary<Mobile, List<Item>> PendingItems { get; }
        public static Dictionary<Mobile, PlayerProfile> PlayerProfiles { get; }

        private static UltimaStoreContainer _UltimaStoreContainer;

        public static UltimaStoreContainer UltimaStoreContainer
        {
            get
            {
                if (_UltimaStoreContainer != null && _UltimaStoreContainer.Deleted)
                {
                    _UltimaStoreContainer = null;
                }

                return _UltimaStoreContainer ?? (_UltimaStoreContainer = new UltimaStoreContainer());
            }
        }

        static UltimaStore()
        {
            Entries = new List<StoreEntry>();
            PendingItems = new Dictionary<Mobile, List<Item>>();
            PlayerProfiles = new Dictionary<Mobile, PlayerProfile>();
        }

        // =========================================================================
        // ⭐ CONFIGURE TRIGGER: PLAYER COMMAND & LIVE HOT-RELOAD MANAGER
        // Enforces a strict security shield, permitting only Administrator access
        // =========================================================================
        public static void Configure()
        {
            CommandSystem.Register("Store", AccessLevel.Player, e => OpenStore(e.Mobile as PlayerMobile));

            CommandSystem.Register("StoreReload", AccessLevel.Administrator, e => 
            {
                Initialize(); 
                e.Mobile.SendMessage(0x55, "Ultima Store catalog successfully reloaded from Data/UltimaStore.json.");
            });

            EventSink.WorldSave += OnSave;
            EventSink.WorldLoad += OnLoad;
        }
        public static void Initialize()
        {
            Entries.Clear();

            if (!File.Exists(JsonPath))
            {
                Utility.WriteConsoleColor(ConsoleColor.Yellow, "[Ultima Store]: Configuration database layout not found. Seeding base blueprint.");
                GenerateDefaultJsonTemplate();
                return;
            }

            try
            {
                string jsonRaw = File.ReadAllText(JsonPath);
                using (JsonDocument doc = JsonDocument.Parse(jsonRaw))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Array) return;

                    int loadCount = 0;
                    foreach (JsonElement element in root.EnumerateArray())
                    {
                        try
                        {
                            string typeString = element.GetProperty("ItemType").GetString();
                            Type itemType = ScriptCompiler.FindTypeByName(typeString);

                            if (itemType == null)
                            {
                                Utility.WriteConsoleColor(ConsoleColor.Red, $"[Store JSON Error]: Could not find C# assembly type pointer for: '{typeString}'.");
                                continue;
                            }

                            // --- FIXED: PARSES STRINGS AND CLILOCS SEAMLESSLY ---
                            JsonElement nameArray = element.GetProperty("NameNumbers");
                            List<TextDefinition> nameDefs = new List<TextDefinition>();

                            foreach (JsonElement nameNode in nameArray.EnumerateArray())
                            {
                                if (nameNode.ValueKind == JsonValueKind.Number)
                                {
                                    nameDefs.Add(new TextDefinition(nameNode.GetInt32()));
                                }
                                else if (nameNode.ValueKind == JsonValueKind.String)
                                {
                                    nameDefs.Add(new TextDefinition(nameNode.GetString()));
                                }
                            }


                            int tooltip = element.GetProperty("Tooltip").GetInt32();
                            int itemID = element.GetProperty("ItemID").GetInt32();
                            int gumpID = element.GetProperty("GumpID").GetInt32();
                            int hue = element.GetProperty("Hue").GetInt32();
                            int cost = element.GetProperty("Cost").GetInt32();
                            
                            string catString = element.GetProperty("Category").GetString();
                            StoreCategory category = Enum.TryParse(catString, true, out StoreCategory parsedCat) ? parsedCat : StoreCategory.Misc;

                            string constructorName =
                                element.TryGetProperty("Constructor", out JsonElement constructorNode) &&
                                constructorNode.ValueKind == JsonValueKind.String
                                    ? constructorNode.GetString()
                                    : null;

                            Func<Mobile, StoreEntry, Item> constructor =
                                ResolveConstructor(constructorName, itemType);

                            if (constructor == null &&
                                itemType.GetConstructor(Type.EmptyTypes) == null)
                            {
                                Utility.WriteConsoleColor(
                                    ConsoleColor.Red,
                                    $"[Store JSON Error]: '{typeString}' has no mapped " +
                                    "constructor and no parameterless constructor. " +
                                    "Entry skipped.");

                                continue;
                            }

                            if (nameDefs.Count == 0)
                            {
                                Utility.WriteConsoleColor(
                                    ConsoleColor.Yellow,
                                    $"[Store JSON Warning]: '{typeString}' has no display name.");
                            }

                            Register(itemType, nameDefs.ToArray(), tooltip, itemID, gumpID, hue, cost, category, constructor);
                            loadCount++;
                        }
                        catch (Exception ex)
                        {
                            Utility.WriteConsoleColor(ConsoleColor.Red, $"[Store Node Failure]: Processing exception on index. {ex.Message}");
                        }
                    }
                    Console.WriteLine($"[Ultima Store]: Successfully loaded {loadCount} dynamic item catalog nodes from live JSON file.");
                }
            }
            catch (Exception ex)
            {
                Utility.WriteConsoleColor(ConsoleColor.Red, $"[Store Central JSON Critical Fault]: {ex.Message}");
            }
        }

        private static Func<Mobile, StoreEntry, Item> GetConstructorMapping(string typeName)
        {
            switch (typeName.Trim().ToLower())
            {
                case "naturalhairdye": return ConstructHairDye;
                case "specialhairdye": return ConstructHairDye;
                case "haochispigment": return ConstructHaochisPigment;
                case "pigmentsoftokuno": return ConstructPigments;
                case "earringsofprotection": return ConstructEarrings;
                case "hoodedbritanniarobe": return ConstructRobe;
                case "minihousedeed": return ConstructMiniHouseDeed;
                case "raisedgardendeed": return ConstructRaisedGarden;
                case "lampost2": return ConstructLampPost;
                case "forgedmetalofartifacts": return ConstructForgedMetal;
                case "soulstonetoken": return ConstructSoulstone;
                case "merchantstrinket": return ConstructMerchantsTrinket;
                case "bagofbulkordercovers": return ConstructBOBCoverOne;
                case "hitchingpost": return ConstructHitchingPost;
                default: return null;
            }
        }

        private static void GenerateDefaultJsonTemplate()
        {
            string fallbackContent = @"[
  {
    ""ItemType"": ""SoulstoneToken"",
    ""NameNumbers"": [1078835],
    ""Tooltip"": 1158405,
    ""ItemID"": 13044,
    ""GumpID"": 0,
    ""Hue"": 2721,
    ""Cost"": 1000,
    ""Category"": ""Misc"",
    ""Constructor"": ""ConstructSoulstone""
  }
]";
            try
            {
                string dir = Path.GetDirectoryName(JsonPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(JsonPath, fallbackContent);
            }
            catch {}
        }
        public static void Register(Type itemType, TextDefinition[] name, int tooltip, int itemID, int gumpID, int hue, int cost, StoreCategory cat, Func<Mobile, StoreEntry, Item> constructor = null)
        {
            Entries.Add(new StoreEntry(itemType, name, tooltip, itemID, gumpID, hue, cost, cat, constructor));
        }

        public static StoreEntry GetEntry(Type t) => Entries.FirstOrDefault(e => e.ItemType == t);
        public static bool CanSearch(Mobile m) => m != null && m.Region.GetLogoutDelay(m) <= TimeSpan.Zero;

        public static void OpenStore(PlayerMobile user, StoreEntry forcedEntry = null)
        {
            if (user == null || user.NetState == null) return;
            if (!Enabled || Configuration.CurrencyImpl == CurrencyType.None)
            {
                user.SendLocalizedMessage(1062904);
                return;
            }
            if (user.AccessLevel < AccessLevel.Counselor && !CanSearch(user))
            {
                user.SendLocalizedMessage(1156586);
                return;
            }
            if (!user.HasGump(typeof(UltimaStoreGump)))
            {
                BaseGump.SendGump(new UltimaStoreGump(user, forcedEntry));
            }
        }

        #region Constructor delegates

        private static readonly Dictionary<string, Func<Mobile, StoreEntry, Item>> Constructors =
            new Dictionary<string, Func<Mobile, StoreEntry, Item>>(StringComparer.OrdinalIgnoreCase)
            {
                ["ConstructHairDye"] = ConstructHairDye,
                ["ConstructHaochisPigment"] = ConstructHaochisPigment,
                ["ConstructPigments"] = ConstructPigments,
                ["ConstructEarrings"] = ConstructEarrings,
                ["ConstructRobe"] = ConstructRobe,
                ["ConstructMiniHouseDeed"] = ConstructMiniHouseDeed,
                ["ConstructRaisedGarden"] = ConstructRaisedGarden,
                ["ConstructLampPost"] = ConstructLampPost,
                ["ConstructForgedMetal"] = ConstructForgedMetal,
                ["ConstructSoulstone"] = ConstructSoulstone,
                ["ConstructMerchantsTrinket"] = ConstructMerchantsTrinket,
                ["ConstructBOBCoverOne"] = ConstructBOBCoverOne,
                ["ConstructBOBCoverTwo"] = ConstructBOBCoverTwo,
                ["ConstructHitchingPost"] = ConstructHitchingPost
            };

        private static Func<Mobile, StoreEntry, Item> ResolveConstructor(string name, Type itemType)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                if (Constructors.TryGetValue(name.Trim(), out Func<Mobile, StoreEntry, Item> mapped))
                {
                    return mapped;
                }

                Utility.WriteConsoleColor(
                    ConsoleColor.Yellow,
                    $"[Ultima Store]: Unknown constructor '{name}' for " +
                    $"'{itemType.Name}'; falling back to the type table.");
            }

            return GetConstructorMapping(itemType.Name);
        }

        private static int NameAt(StoreEntry entry, int index)
        {
            return entry != null &&
                   entry.Name != null &&
                   index >= 0 &&
                   index < entry.Name.Length
                ? entry.Name[index].Number
                : 0;
        }

        public static Item ConstructHairDye(Mobile m, StoreEntry entry)
        {
            NaturalHairDye.HairDyeInfo info = null;

            for (int index = 0; index < NaturalHairDye.Table.Length; index++)
            {
                NaturalHairDye.HairDyeInfo candidate = NaturalHairDye.Table[index];

                if (candidate.Localization == NameAt(entry, 1))
                {
                    info = candidate;
                    break;
                }
            }

            return info != null ? new NaturalHairDye(info.Type) : null;
        }

        public static Item ConstructHaochisPigment(Mobile m, StoreEntry entry)
        {
            HaochisPigment.HoachisPigmentInfo info = null;

            for (int index = 0; index < HaochisPigment.Table.Length; index++)
            {
                HaochisPigment.HoachisPigmentInfo candidate = HaochisPigment.Table[index];

                if (candidate.Localization == NameAt(entry, 1))
                {
                    info = candidate;
                    break;
                }
            }

            return info != null ? new HaochisPigment(info.Type, 50) : null;
        }

        public static Item ConstructPigments(Mobile m, StoreEntry entry)
        {
            PigmentType type = PigmentType.None;

            for (int index = 0; index < PigmentsOfTokuno.Table.Length; index++)
            {
                if (PigmentsOfTokuno.Table[index][1] == NameAt(entry, 1))
                {
                    type = (PigmentType)index;
                    break;
                }
            }

            return type != PigmentType.None ? new PigmentsOfTokuno(type, 50) : null;
        }

        public static Item ConstructEarrings(Mobile m, StoreEntry entry)
        {
            AosElementAttribute element = AosElementAttribute.Physical;

            switch (NameAt(entry, 0))
            {
                case 1071092: element = AosElementAttribute.Fire; break;
                case 1071093: element = AosElementAttribute.Cold; break;
                case 1071094: element = AosElementAttribute.Poison; break;
                case 1071095: element = AosElementAttribute.Energy; break;
            }

            return new EarringsOfProtection(element);
        }

        public static Item ConstructRobe(Mobile m, StoreEntry entry)
        {
            return new HoodedBritanniaRobe(entry.ItemID);
        }

        public static Item ConstructMiniHouseDeed(Mobile m, StoreEntry entry)
        {
            switch (NameAt(entry, 1))
            {
                case 1157015: return new MiniHouseDeed(MiniHouseType.TwoStoryWoodAndPlaster);
                case 1157014: return new MiniHouseDeed(MiniHouseType.TwoStoryStoneAndPlaster);
            }

            for (int index = 0; index < MiniHouseInfo.Info.Length; index++)
            {
                if (MiniHouseInfo.Info[index].LabelNumber == NameAt(entry, 1))
                {
                    return new MiniHouseDeed((MiniHouseType)index);
                }
            }

            return null;
        }

        public static Item ConstructRaisedGarden(Mobile m, StoreEntry entry)
        {
            Bag bag = new Bag();

            bag.DropItem(new RaisedGardenDeed());
            bag.DropItem(new RaisedGardenDeed());
            bag.DropItem(new RaisedGardenDeed());

            return bag;
        }

        public static Item ConstructLampPost(Mobile m, StoreEntry entry)
        {
            return new LampPost2
            {
                Movable = true,
                LootType = LootType.Blessed
            };
        }

        public static Item ConstructForgedMetal(Mobile m, StoreEntry entry)
        {
            switch (NameAt(entry, 1))
            {
                case 1156686: return new ForgedMetalOfArtifacts(10);
                case 1156687: return new ForgedMetalOfArtifacts(5);
            }

            return null;
        }

        public static Item ConstructSoulstone(Mobile m, StoreEntry entry)
        {
            switch (NameAt(entry, 0))
            {
                case 1078835: return new SoulstoneToken(SoulstoneType.Blue);
                case 1078834: return new SoulstoneToken(SoulstoneType.Green);
                case 1158404: return new SoulstoneToken(SoulstoneType.Violet);
                case 1158869: return new SoulstoneToken(SoulstoneType.Orange);
                case 1158870: return new SoulstoneToken(SoulstoneType.Yellow);
                case 1158868: return new SoulstoneToken(SoulstoneType.White);
                case 1158867: return new SoulstoneToken(SoulstoneType.Black);
                case 1159573: return new SoulstoneToken(SoulstoneType.Gold);
            }

            return null;
        }

        public static Item ConstructMerchantsTrinket(Mobile m, StoreEntry entry)
        {
            switch (NameAt(entry, 0))
            {
                case 1156827: return new MerchantsTrinket(false);
                case 1156828: return new MerchantsTrinket(true);
            }

            return null;
        }

        public static Item ConstructBOBCoverOne(Mobile m, StoreEntry entry)
        {
            return new BagOfBulkOrderCovers(12, 25);
        }

        public static Item ConstructBOBCoverTwo(Mobile m, StoreEntry entry)
        {
            return new BagOfBulkOrderCovers(1, 11);
        }

        public static Item ConstructHitchingPost(Mobile m, StoreEntry entry)
        {
            return new HitchingPost(false);
        }

        #endregion

        public static void AddPendingItem(Mobile m, Item item)
        {
            if (!PendingItems.TryGetValue(m, out List<Item> list)) PendingItems[m] = list = new List<Item>();
            if (!list.Contains(item)) list.Add(item);
            UltimaStoreContainer.DropItem(item);
        }

        public static bool HasPendingItem(PlayerMobile pm) => PendingItems.ContainsKey(pm);

        public static void CheckPendingItem(Mobile m)
        {
            if (PendingItems.TryGetValue(m, out List<Item> list))
            {
                int index = list.Count;
                while (--index >= 0)
                {
                    if (index >= list.Count) continue;
                    Item item = list[index];
                    if (item != null && m.Backpack != null && m.Alive && m.Backpack.TryDropItem(m, item, false))
                    {
                        string name = item.LabelNumber > 0 ? "#" + item.LabelNumber : item.Name;
                        m.SendLocalizedMessage(1156844, name ?? "Purchased Item");
                        list.RemoveAt(index);
                    }
                    else list.RemoveAt(index);
                }
                if (list.Count == 0) PendingItems.Remove(m);
            }
        }

        public static List<StoreEntry> GetSortedList(string searchString) => Entries.Where(e => Insensitive.Contains(GetStringName(e.Name), searchString)).ToList();
        public static string GetStringName(TextDefinition[] text) => string.Join(" ", text.Select(td => td.Number > 0 && VendorSearch.StringList != null ? VendorSearch.StringList.GetString(td.Number) : td.String).Where(s => !string.IsNullOrWhiteSpace(s)));
        public static string GetStringName(TextDefinition text) => text.Number > 0 && VendorSearch.StringList != null ? VendorSearch.StringList.GetString(text.Number) : text.String ?? string.Empty;
        public static List<StoreEntry> GetList(StoreCategory cat, StoreEntry forcedEntry = null) => forcedEntry != null ? new List<StoreEntry> { forcedEntry } : Entries.Where(e => e.Category == cat).ToList();

        public static void SortList(List<StoreEntry> list, SortBy sort)
        {
            switch (sort)
            {
                case SortBy.Name: list.Sort((a, b) => string.CompareOrdinal(GetStringName(a.Name), GetStringName(b.Name))); break;
                case SortBy.PriceLower: list.Sort((a, b) => a.Price.CompareTo(b.Price)); break;
                case SortBy.PriceHigher: list.Sort((a, b) => b.Price.CompareTo(a.Price)); break;
                case SortBy.Oldest: list.Reverse(); break;
            }
        }

        public static int CartCount(Mobile m) => GetProfile(m, false)?.Cart.Count ?? 0;
        public static int GetSubTotal(Dictionary<StoreEntry, int> cart) => cart?.Sum(kvp => kvp.Key.Cost * kvp.Value) ?? 0;

        public static int GetCurrency(Mobile m, bool sendMessage = false)
        {
            switch (Configuration.CurrencyImpl)
            {
                case CurrencyType.Sovereigns: return (m is PlayerMobile pm) ? pm.AccountSovereigns : 0;
                case CurrencyType.Gold: return Banker.GetBalance(m);
                case CurrencyType.PointsSystem: return PointsSystem.GetSystemInstance(Configuration.PointsImpl) != null ? (int)Math.Min(int.MaxValue, PointsSystem.GetSystemInstance(Configuration.PointsImpl).GetPoints(m)) : 0;
                case CurrencyType.Custom: return Configuration.GetCustomCurrency(m);
                default: return 0;
            }
        }

        public static void TryPurchase(Mobile m)
        {
            Dictionary<StoreEntry, int> cart = GetCart(m);
            int total = GetSubTotal(cart);
            if (cart == null || cart.Count == 0 || total == 0) m.SendLocalizedMessage(1156842);
            else if (total > GetCurrency(m, true)) { if (m is PlayerMobile pm) BaseGump.SendGump(new NoFundsGump(pm)); }
            else
            {
                int subtotal = 0; bool fail = false; List<StoreEntry> remove = new List<StoreEntry>();
                foreach (KeyValuePair<StoreEntry, int> entry in cart)
                {
                    for (int i = 0; i < entry.Value; i++)
                    {
                        if (!entry.Key.Construct(m)) { fail = true; }
                        else { remove.Add(entry.Key); subtotal += entry.Key.Cost; }
                    }
                }
                if (subtotal > 0) DeductCurrency(m, subtotal);
                PlayerProfile profile = GetProfile(m);
                foreach (StoreEntry entry in remove) profile.RemoveFromCart(entry);
                if (fail) m.SendLocalizedMessage(1156853);
            }
        }

        public static int DeductCurrency(Mobile m, int amount)
        {
            switch (Configuration.CurrencyImpl)
            {
                case CurrencyType.Sovereigns: return (m is PlayerMobile pm && pm.WithdrawSovereigns(amount)) ? amount : 0;
                case CurrencyType.Gold: return Banker.Withdraw(m, amount, true) ? amount : 0;
                case CurrencyType.PointsSystem: return PointsSystem.GetSystemInstance(Configuration.PointsImpl) != null && PointsSystem.GetSystemInstance(Configuration.PointsImpl).DeductPoints(m, amount, true) ? amount : 0;
                case CurrencyType.Custom: return Configuration.DeductCustomCurrecy(m, amount);
                default: return 0;
            }
        }

        public static PlayerProfile GetProfile(Mobile m, bool create = true)
        {
            if (!PlayerProfiles.TryGetValue(m, out PlayerProfile profile) && create) PlayerProfiles[m] = profile = new PlayerProfile(m);
            return profile;
        }

        public static Dictionary<StoreEntry, int> GetCart(Mobile m) => GetProfile(m, false)?.Cart;
        public static void OnSave(WorldSaveEventArgs e) => Persistence.Serialize(FilePath, Serialize);
        public static void OnLoad() => Persistence.Deserialize(FilePath, Deserialize);

        private static void Serialize(GenericWriter writer)
        {
            writer.Write(0); writer.Write(_UltimaStoreContainer); writer.Write(PendingItems.Count);
            foreach (KeyValuePair<Mobile, List<Item>> kvp in PendingItems) { writer.Write(kvp.Key); writer.WriteItemList(kvp.Value, true); }
            writer.Write(PlayerProfiles.Count);
            foreach (KeyValuePair<Mobile, PlayerProfile> pe in PlayerProfiles) pe.Value.Serialize(writer);
        }

        private static void Deserialize(GenericReader reader)
        {
            reader.ReadInt(); _UltimaStoreContainer = reader.ReadItem<UltimaStoreContainer>();
            int count = reader.ReadInt();
            for (int i = 0; i < count; i++)
            {
                Mobile m = reader.ReadMobile(); List<Item> list = reader.ReadStrongItemList<Item>();
                if (m != null && list.Count > 0) PendingItems[m] = list;
            }
            count = reader.ReadInt();
            for (int i = 0; i < count; i++)
            {
                PlayerProfile pe = new PlayerProfile(reader);
                if (pe.Player != null) PlayerProfiles[pe.Player] = pe;
            }
        }
    }
    [DeleteConfirm("This is the Ultima Store item display container. You should not delete this.")]
    public sealed class UltimaStoreContainer : Container
    {
        private static readonly List<Item> _DisplayItems = new List<Item>();

        public override bool Decays => false;
        public override string DefaultName => "Ultima Store Display Container";

        public UltimaStoreContainer() : base(0)
        {
            Movable = false;
            Visible = false;
            Internalize();
        }

        public UltimaStoreContainer(Serial serial) : base(serial)
        {
        }

        public void AddDisplayItem(Item item)
        {
            if (item == null)
                return;

            if (!_DisplayItems.Contains(item))
            {
                _DisplayItems.Add(item);
            }

            DropItem(item);
        }

        public Item FindDisplayItem(Type t)
        {
            Item item = GetDisplayItem(t);

            if (item == null)
            {
                item = Loot.Construct(t);

                if (item != null)
                {
                    AddDisplayItem(item);
                }
            }

            return item;
        }

        public static Item GetDisplayItem(Type t)
        {
            return _DisplayItems.FirstOrDefault(x => x.GetType() == t);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version

            writer.WriteItemList(_DisplayItems, true);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt(); // Version

            List<Item> list = reader.ReadStrongItemList();

            if (list.Count > 0)
            {
                Timer.DelayCall(o => o.ForEach(AddDisplayItem), list);
            }
        }
    }
}
