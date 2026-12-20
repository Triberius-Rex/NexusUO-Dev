using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
        private const int MaxFailedAttempts = 5;
        private static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan AttemptCooldown = TimeSpan.FromMinutes(10);

        private static readonly string FilePath = Path.Combine(Core.BaseDirectory, "Data/PromoCodes.json");

        //
        // Failed-attempt records live under Saves/Crucible, which the world
        // backup keeps across the rotation. A restart no longer clears a block.
        //
        private static readonly string AttemptsPath = Path.Combine(Core.BaseDirectory, "Saves", "Crucible", "promo-attempts.json");

        private static readonly Dictionary<string, AttemptRecord> Attempts =
            new Dictionary<string, AttemptRecord>(StringComparer.OrdinalIgnoreCase);

        public static Dictionary<string, List<string>> StandardCodes = new Dictionary<string, List<string>>();
        public static Dictionary<string, List<TimedPromoData>> TimedCodes = new Dictionary<string, List<TimedPromoData>>();
        public static HashSet<string> MilestoneCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public sealed class AttemptRecord
        {
            public string Account { get; set; }
            public int Failures { get; set; }
            public DateTime WindowStartUtc { get; set; }
            public DateTime BlockedUntilUtc { get; set; }
        }

        // =========================================================================
        // ⭐ CONFIGURE HOOK: PLAYER HANDLERS & [PromoReload COMMAND
        // Establishes your live administrative reload switches directly into memory
        // =========================================================================
        public static void Configure()
        {
            Load();
            LoadAttempts();
            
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

                StandardCodes.Clear();
                TimedCodes.Clear();
                MilestoneCodes.Clear();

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

                    // 3. Unpack explicit milestone markers; only these codes get per-account locks.
                    if (root.TryGetProperty("MilestoneCodes", out JsonElement milestoneElement) && milestoneElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement el in milestoneElement.EnumerateArray())
                        {
                            string code = el.GetString();
                            if (!string.IsNullOrWhiteSpace(code)) MilestoneCodes.Add(code.Trim());
                        }
                    }

                    Console.WriteLine("[Promo System]: Loaded {0} standard and {1} timed campaign tiers ({2} milestone codes).", StandardCodes.Count, TimedCodes.Count, MilestoneCodes.Count);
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
                var wrapper = new { StandardCodes, TimedCodes, MilestoneCodes };
                string jsonOutput = JsonSerializer.Serialize(wrapper, options);
                File.WriteAllText(FilePath, jsonOutput);
            }
            catch (Exception ex) 
            { 
                Utility.WriteConsoleColor(ConsoleColor.Red, "[Promo Save Fault]: " + ex.Message); 
            }
        }

        private static void LoadAttempts()
        {
            try
            {
                Attempts.Clear();

                if (!File.Exists(AttemptsPath))
                    return;

                List<AttemptRecord> rows = JsonSerializer.Deserialize<List<AttemptRecord>>(
                    File.ReadAllText(AttemptsPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (rows == null)
                    return;

                DateTime now = DateTime.UtcNow;

                foreach (AttemptRecord row in rows)
                {
                    if (row == null || string.IsNullOrWhiteSpace(row.Account))
                        continue;

                    if (row.BlockedUntilUtc <= now && now - row.WindowStartUtc >= AttemptWindow)
                        continue;

                    row.Account = row.Account.Trim();
                    Attempts[row.Account] = row;
                }
            }
            catch (Exception ex)
            {
                Utility.WriteConsoleColor(ConsoleColor.Red, "[Promo Attempts Load Fault]: " + ex.Message);
            }
        }

        private static void SaveAttempts()
        {
            try
            {
                string dir = Path.GetDirectoryName(AttemptsPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                var options = new JsonSerializerOptions { WriteIndented = true };
                string temporary = AttemptsPath + ".tmp";

                File.WriteAllText(temporary, JsonSerializer.Serialize(new List<AttemptRecord>(Attempts.Values), options));
                File.Move(temporary, AttemptsPath, true);
            }
            catch (Exception ex)
            {
                Utility.WriteConsoleColor(ConsoleColor.Red, "[Promo Attempts Save Fault]: " + ex.Message);
            }
        }

        // =========================================================================
        // ⭐ THE SECURE ISOLATED REDEMPTION INTERCEPT ENGINE
        // Only codes listed in "MilestoneCodes" are locked per account with
        // PromoClaimed_<code> and stay reusable by other accounts. Ordinary
        // standard codes keep their global single-use removal and category lock;
        // ordinary timed codes keep their category lock.
        // =========================================================================
        public static bool RedeemCode(PlayerMobile pm, string enteredCode)
        {
            if (pm == null || string.IsNullOrWhiteSpace(enteredCode)) return false;
            
            Account acct = pm.Account as Account;
            if (acct == null) return false;

            string cleanCode = enteredCode.Trim();
            string accountKey = acct.Username ?? string.Empty;
            string codeTag = CodeTag(cleanCode);

            if (IsAttemptThrottled(pm, accountKey)) return true;

            // 🔍 SEARCH TRACK A: STANDARD CODES MATRIX (Isolated Standard Account Lock)
            foreach (KeyValuePair<string, List<string>> kvp in StandardCodes)
            {
                string category = kvp.Key;
                int matchIndex = kvp.Value.FindIndex(x => x.Equals(cleanCode, StringComparison.OrdinalIgnoreCase));

                if (matchIndex >= 0)
                {
                    ResetAttempts(accountKey);

                    if (IsMilestone(cleanCode))
                    {
                        if (acct.GetTag(codeTag) == "true")
                        {
                            pm.SendMessage(0x22, "Account Restriction: This milestone code has already been claimed on this account.");
                            pm.PlaySound(0x5C);
                            return true;
                        }

                        // Milestones stay in the catalog and are reusable by other accounts.
                        acct.SetTag(codeTag, "true");
                    }
                    else
                    {
                        string lockTag = $"StandardClaimed_{category}";
                        if (acct.GetTag(lockTag) == "true")
                        {
                            pm.SendMessage(0x22, $"Account Restriction: A character on this account has already claimed a standard '{category}' code.");
                            pm.PlaySound(0x5C);
                            return true;
                        }

                        // Ordinary standard codes keep the original global single-use behavior.
                        kvp.Value.RemoveAt(matchIndex);
                        Save();
                        acct.SetTag(lockTag, "true");
                    }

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
                    ResetAttempts(accountKey);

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

                    if (IsMilestone(cleanCode))
                    {
                        if (acct.GetTag(codeTag) == "true")
                        {
                            pm.SendMessage(0x22, "Account Restriction: This milestone code has already been claimed on this account.");
                            pm.PlaySound(0x5C);
                            return true;
                        }

                        // Milestones ignore category locks and stay reusable by other accounts.
                        acct.SetTag(codeTag, "true");
                    }
                    else
                    {
                        string lockTag = $"TimedClaimed_{category}";
                        if (acct.GetTag(lockTag) == "true")
                        {
                            pm.SendMessage(0x22, $"Account Restriction: A character on this account has already claimed the timed '{category}' campaign event.");
                            pm.PlaySound(0x5C);
                            return true;
                        }

                        acct.SetTag(lockTag, "true");
                    }

                    GiveReward(pm, category);
                    return true;
                }
            }

            return RecordAttemptFailure(pm, accountKey);
        }

        private static bool IsMilestone(string code)
        {
            return MilestoneCodes.Contains(code.Trim());
        }

        private static string CodeTag(string code)
        {
            StringBuilder builder = new StringBuilder("PromoClaimed_");

            foreach (char c in code.Trim().ToUpperInvariant())
            {
                builder.Append(char.IsLetterOrDigit(c) ? c : '_');
            }

            return builder.ToString();
        }

        private static bool IsAttemptThrottled(PlayerMobile pm, string accountKey)
        {
            if (string.IsNullOrEmpty(accountKey)) return false;
            if (!Attempts.TryGetValue(accountKey, out AttemptRecord record)) return false;

            DateTime now = DateTime.UtcNow;

            if (record.BlockedUntilUtc > now)
            {
                int minutes = Math.Max(1, (int)Math.Ceiling((record.BlockedUntilUtc - now).TotalMinutes));

                pm.SendMessage(0x22, $"Too many invalid promotional codes. Try again in {minutes} minute{(minutes == 1 ? string.Empty : "s")}.");
                pm.PlaySound(0x5C);

                return true;
            }

            if (now - record.WindowStartUtc >= AttemptWindow)
            {
                Attempts.Remove(accountKey);
                SaveAttempts();
            }

            return false;
        }

        private static bool RecordAttemptFailure(PlayerMobile pm, string accountKey)
        {
            if (string.IsNullOrEmpty(accountKey)) return false;

            if (!Attempts.TryGetValue(accountKey, out AttemptRecord record) ||
                DateTime.UtcNow - record.WindowStartUtc >= AttemptWindow)
            {
                record = new AttemptRecord { Account = accountKey, WindowStartUtc = DateTime.UtcNow };
                Attempts[accountKey] = record;
            }

            record.Account = accountKey;
            record.Failures++;

            if (record.Failures < MaxFailedAttempts)
            {
                SaveAttempts();
                return false;
            }

            record.BlockedUntilUtc = DateTime.UtcNow + AttemptCooldown;
            record.Failures = 0;
            record.WindowStartUtc = DateTime.UtcNow;
            SaveAttempts();

            pm.SendMessage(0x22, $"Too many invalid promotional codes. Redemption locked for {AttemptCooldown.TotalMinutes:0} minutes.");
            pm.PlaySound(0x5C);

            Utility.WriteConsoleColor(ConsoleColor.Yellow, $"[Promo System]: Throttled promotional code attempts for account '{accountKey}'.");

            return true;
        }

        private static void ResetAttempts(string accountKey)
        {
            if (!string.IsNullOrEmpty(accountKey) && Attempts.Remove(accountKey))
            {
                SaveAttempts();
            }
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
            MilestoneCodes.Clear();
            Save();
        }
    }
}
