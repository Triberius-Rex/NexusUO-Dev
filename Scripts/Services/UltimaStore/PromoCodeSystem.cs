using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Server.Commands;
using Server.Items;
using Server.Mobiles;
using Server.Accounting;

namespace Server.Engines.UOStore
{
    public class TimedPromoData
    {
        public string Code { get; set; }
        public DateTime ValidFrom { get; set; }
        public DateTime ValidTo { get; set; }
    }

    public static class PromoCodeSystem
    {
        private static readonly string FilePath = Path.Combine(Core.BaseDirectory, "Data/PromoCodes.json");
        
        public static Dictionary<string, List<string>> StandardCodes = new Dictionary<string, List<string>>();
        public static Dictionary<string, List<TimedPromoData>> TimedCodes = new Dictionary<string, List<TimedPromoData>>();

        // =========================================================================
        // ⭐ CONFIGURE HOOK: PLAYER HANDLERS & [PromoReload COMMAND
        // Establishes your live administrative reload switches directly into memory
        // =========================================================================
        public static void Configure()
        {
            Load();
            
            CommandSystem.Register("PromoReload", AccessLevel.Administrator, e => 
            { 
                Load(); 
                e.Mobile.SendMessage(0x55, "Promotional code databases successfully reloaded from live JSON data."); 
            });
            
            CommandSystem.Register("PromoSave", AccessLevel.Administrator, e => 
            { 
                Save(); 
                e.Mobile.SendMessage(0x55, "Current promotional code state manually saved to JSON disk."); 
            });
        }

        public static void Load()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                if (!File.Exists(FilePath)) 
                { 
                    SeedDefaultTemplate();
                    return; 
                }

                string jsonRaw = File.ReadAllText(FilePath);
                using (JsonDocument doc = JsonDocument.Parse(jsonRaw))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) return;

                    StandardCodes.Clear();
                    TimedCodes.Clear();

                    // 1. Unpack Standard Flat Code Arrays
                    if (root.TryGetProperty("StandardCodes", out JsonElement standardElement) && standardElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty property in standardElement.EnumerateObject())
                        {
                            var list = new List<string>();
                            if (property.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement el in property.Value.EnumerateArray())
                                {
                                    string code = el.GetString();
                                    if (!string.IsNullOrWhiteSpace(code)) list.Add(code.Trim());
                                }
                            }
                            StandardCodes[property.Name] = list;
                        }
                    }

                    // 2. Unpack Specialized Temporal Window Code Objects
                    if (root.TryGetProperty("TimedCodes", out JsonElement timedElement) && timedElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty property in timedElement.EnumerateObject())
                        {
                            var list = new List<TimedPromoData>();
                            if (property.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement el in property.Value.EnumerateArray())
                                {
                                    list.Add(new TimedPromoData
                                    {
                                        Code = el.GetProperty("Code").GetString().Trim(),
                                        ValidFrom = DateTime.Parse(el.GetProperty("ValidFrom").GetString()),
                                        ValidTo = DateTime.Parse(el.GetProperty("ValidTo").GetString())
                                    });
                                }
                            }
                            TimedCodes[property.Name] = list;
                        }
                    }

                    Console.WriteLine("[Promo System]: Loaded {0} standard and {1} timed campaign tiers.", StandardCodes.Count, TimedCodes.Count);
                }
            }
            catch (Exception ex) 
            { 
                Utility.WriteConsoleColor(ConsoleColor.Red, "[Promo Load Fault]: " + ex.Message); 
            }
        }
        public static void Save()
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                var wrapper = new { StandardCodes, TimedCodes };
                string jsonOutput = JsonSerializer.Serialize(wrapper, options);
                File.WriteAllText(FilePath, jsonOutput);
            }
            catch (Exception ex) 
            { 
                Utility.WriteConsoleColor(ConsoleColor.Red, "[Promo Save Fault]: " + ex.Message); 
            }
        }

        // =========================================================================
        // ⭐ THE SECURE ISOLATED REDEMPTION INTERCEPT ENGINE
        // Separates standard and timed account tags to prevent lock-out collisions.
        // =========================================================================
        public static bool RedeemCode(PlayerMobile pm, string enteredCode)
        {
            if (pm == null || string.IsNullOrWhiteSpace(enteredCode)) return false;
            
            Account acct = pm.Account as Account;
            if (acct == null) return false;

            string cleanCode = enteredCode.Trim();

            // 🔍 SEARCH TRACK A: STANDARD CODES MATRIX (Isolated Standard Account Lock)
            foreach (KeyValuePair<string, List<string>> kvp in StandardCodes)
            {
                string category = kvp.Key;
                int matchIndex = kvp.Value.FindIndex(x => x.Equals(cleanCode, StringComparison.OrdinalIgnoreCase));

                if (matchIndex >= 0)
                {
                    string lockTag = $"StandardClaimed_{category}";
                    if (acct.GetTag(lockTag) == "true")
                    {
                        pm.SendMessage(0x22, $"Account Restriction: A character on this account has already claimed a standard '{category}' code.");
                        pm.PlaySound(0x5C);
                        return true;
                    }

                    // Purge code instantly from memory array and update file records
                    kvp.Value.RemoveAt(matchIndex);
                    Save();

                    // Apply standard metadata lock to account structure
                    acct.SetTag(lockTag, "true");

                    GiveReward(pm, category);
                    return true;
                }
            }

            // 🔍 SEARCH TRACK B: TIMED CODES MATRIX (Isolated Timed Campaign Account Lock)
            DateTime rightNow = DateTime.UtcNow;
            foreach (KeyValuePair<string, List<TimedPromoData>> kvp in TimedCodes)
            {
                string category = kvp.Key;
                int matchIndex = kvp.Value.FindIndex(x => x.Code.Equals(cleanCode, StringComparison.OrdinalIgnoreCase));

                if (matchIndex >= 0)
                {
                    TimedPromoData data = kvp.Value[matchIndex];

                    if (rightNow < data.ValidFrom)
                    {
                        pm.SendMessage(0x22, "This promotional campaign window has not opened yet.");
                        pm.PlaySound(0x5C);
                        return true;
                    }
                    if (rightNow > data.ValidTo)
                    {
                        pm.SendMessage(0x22, "This promotional campaign code has expired.");
                        pm.PlaySound(0x5C);
                        return true;
                    }

                    string lockTag = $"TimedClaimed_{category}";
                    if (acct.GetTag(lockTag) == "true")
                    {
                        pm.SendMessage(0x22, $"Account Restriction: A character on this account has already claimed the timed '{category}' campaign event.");
                        pm.PlaySound(0x5C);
                        return true;
                    }

                    // Keeps timed code alive for other accounts, locks it only for this account structure
                    acct.SetTag(lockTag, "true");

                    GiveReward(pm, category);
                    return true;
                }
            }

            return false; 
        }

        // =========================================================================
        // ⭐ CENTRAL REWARD MAP SWITCH
        // Easily expand your shard items right here by adding new case nodes!
        // =========================================================================
        private static void GiveReward(PlayerMobile pm, string category)
        {
            if (pm == null || pm.Backpack == null) return;

            switch (category)
            {
                case "StarterPack": 
                    Item reagents = new BagOfReagents();
                    Item goldStack = new Gold(5000);

                    if (!pm.Backpack.TryDropItem(pm, reagents, false)) UltimaStore.AddPendingItem(pm, reagents);
                    if (!pm.Backpack.TryDropItem(pm, goldStack, false)) UltimaStore.AddPendingItem(pm, goldStack);

                    pm.SendMessage(0x55, "Order's Provision: A Starter Pack has been safely delivered to your backpack."); 
                    break;

                case "SoulStoneTokens": 
                    Item token = new SoulstoneToken(SoulstoneType.Blue);

                    if (!pm.Backpack.TryDropItem(pm, token, false)) UltimaStore.AddPendingItem(pm, token);

                    pm.SendMessage(0x55, "Equilibrium Gift: A promotional Soulstone Token has been routed into your character assets."); 
                    break;
                case "FoundersPack":

                    Item founderBox = new FounderPromoBox();

                    if (!pm.Backpack.TryDropItem(pm, founderBox, false)) UltimaStore.AddPendingItem(pm, founderBox);

                    pm.SendMessage(0x55, "Founder's Vault: A commemorative promotional gift box has been delivered to your backpack."); 
                    break;

                default: 
                    pm.SendMessage(0x22, "Unknown reward tier category encountered. Please contact administrator staff."); 
                    break;
            }
        }

        private static void SeedDefaultTemplate()
        {
            StandardCodes["StarterPack"] = new List<string> { "FORGE-START-2026" };
            TimedCodes["FoundersPack"] = new List<TimedPromoData> 
            { 
                new TimedPromoData { Code = "FORGE-START-2027", ValidFrom = DateTime.UtcNow, ValidTo = DateTime.UtcNow.AddMonths(1) } 
            };
            Save();
        }
    }
}
