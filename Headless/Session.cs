// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

using NexusUO.Headless.Protocol;
using NexusUO.Headless.Transport;
using NexusUO.Headless.World;

namespace NexusUO.Headless
{
    public sealed class SessionOptions
    {
        public string Host { get; set; } = "127.0.0.1";

        public int Port { get; set; } = 2593;

        public string Account { get; set; } = "headless";

        public string Password { get; set; } = "headless";

        public string Version { get; set; } = "7.0.90.4";

        public int Slot { get; set; }

        public string CharacterName { get; set; } = "";

        public string PlayerAccount { get; set; } = "";

        public string PlayerPassword { get; set; } = "";

        public string PlayerCharacter { get; set; } = "";

        public int KickWait { get; set; } = 22;

        /// <summary>
        ///     Minimum time between two trade packets of the same kind in
        ///     milliseconds. Defaults to the client's built-in 150 ms margin over
        ///     the shard's 100 ms trade throttle; raise it when an operator raises
        ///     the shard's throttle.
        /// </summary>
        public int TradeSpacingMs { get; set; } = DefaultTradeSpacingMs;

        public const int DefaultTradeSpacingMs = 150;

        public bool KeepPacketLog { get; set; } = true;

        public Action<string> Trace { get; set; }

        public Action<PacketRecord> OnPacket { get; set; }

        public bool LoginOnly { get; set; }
    }

    /// <summary>
    ///     One connection, one character. The handshake follows the shard's own
    ///     handlers: seed, 0x80, read 0xA8, 0xA0, read 0x8C for the auth id, 0x91
    ///     (which is where the shard turns compression on), read 0xA9, 0x5D, then
    ///     0xBD with the client version.
    /// </summary>
    public sealed class Session : IDisposable
    {
        private readonly SessionOptions _options;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private byte _sequence;

        /// <summary>
        ///     Minimum time between two trade packets of the same kind. The shard
        ///     drops a repeat of client packet 0x3B or 0x9F from a Player inside its
        ///     100 ms throttle, measured from receipt, so the client keeps a margin.
        /// </summary>
        public const int TradeSpacingMs = SessionOptions.DefaultTradeSpacingMs;

        private long _lastBuySendMs = -1;
        private long _lastSellSendMs = -1;

        public Session(SessionOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));

            if (_options.TradeSpacingMs < 0 || _options.TradeSpacingMs > 5000)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "TradeSpacingMs must be between 0 and 5000.");
            }

            Connection = new Connection();
        }

        /// <summary>The step where the last walk stopped, counting from 1; 0 when every step moved.</summary>
        public int LastWalkStoppedStep { get; private set; }

        /// <summary>"rejected" (0x21) or "no ack" when the last walk stopped early; empty otherwise.</summary>
        public string LastWalkStopReason { get; private set; } = "";

        public Connection Connection { get; }

        public WorldState World { get; } = new WorldState();

        public ServerPackets.LoginAnswer Login { get; } = new ServerPackets.LoginAnswer();

        public List<string> TraceLog { get; } = new List<string>();

        public int AuthId { get; private set; }

        public DateTime? LastPacketAt { get; private set; }

        public bool InWorld => World.InWorld && World.PlayerSerial != 0;

        public string Describe => $"{_options.Account}@{_options.Host}:{_options.Port}";

        private void Trace(string message)
        {
            TraceLog.Add($"[{_clock.ElapsedMilliseconds,7} ms] {message}");
            _options.Trace?.Invoke(message);
        }

        public void Connect(int timeoutMs = 10000)
        {
            Connection.Connect(_options.Host, _options.Port, timeoutMs);
            Connection.Observer = packet =>
            {
                LastPacketAt = DateTime.UtcNow;
                _options.OnPacket?.Invoke(packet);
            };

            Trace($"connected to {_options.Host}:{_options.Port}");
        }

        public void SignIn(int timeout = 20000)
        {
            if (!Connection.Connected)
            {
                throw new InvalidOperationException("Connect first.");
            }

            var seed = (uint)Environment.TickCount ^ 0x5EED5EEDu;

            if (seed == 0)
            {
                seed = 0x5EED5EED;
            }

            Connection.Send(ClientPackets.Seed(seed));
            Connection.Send(ClientPackets.AccountLogin(_options.Account, _options.Password));

            if (!WaitUntil(_ => Login.Servers.Count > 0, TimeSpan.FromMilliseconds(timeout), "the server list (0xA8)"))
            {
                throw new TimeoutException($"No server list for {Describe} in {timeout} ms.");
            }

            Trace($"server list: {string.Join(", ", Login.Servers.Select(s => s.Name))}");

            Connection.Send(new byte[] { 0xA0, 0x00, 0x00 });

            if (!WaitUntil(_ => AuthId != 0, TimeSpan.FromMilliseconds(timeout), "the relay answer (0x8C)"))
            {
                throw new TimeoutException($"No auth id for {Describe} in {timeout} ms.");
            }

            // 0x91 is the last plain packet: the shard turns compression on when
            // it accepts it, so everything after it must already be compressed.
            Connection.Send(ClientPackets.GameLogin(AuthId, _options.Account, _options.Password));
            Connection.Compressed = true;

            if (!WaitUntil(_ => Login.CharacterListReceived, TimeSpan.FromMilliseconds(timeout), "the character list (0xA9)"))
            {
                throw new TimeoutException(
                    $"No character list for {Describe} in {timeout} ms. Unframed: {UnknownPacketException.HexPreview(Connection.PlainSnapshot(), 0, Connection.PlainSnapshot().Length)}");
            }

            Trace($"characters: {string.Join(", ", Login.Characters.Select(c => $"{c.Name}[{c.Slot}]"))}");
        }

        public void Enter(int timeout = 20000)
        {
            SignIn(timeout);

            if (_options.LoginOnly)
            {
                return;
            }

            if (Login.Characters.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Account {_options.Account} has no characters, so there is nothing to play. Run create-character --character <name> --confirm to make one.");
            }

            (string name, int slot) = PickCharacter();

            byte[] play = ClientPackets.PlayCharacter(slot, name);
            byte[] ver = ClientPackets.ClientVersion(_options.Version);

            Connection.Send(play);
            Connection.Send(ver);

            if (!WaitUntil(_ => World.InWorld, TimeSpan.FromSeconds(20), "world entry (0x1B)"))
            {
                string seen = string.Join(" ", Connection.ReceivedIds.Skip(Math.Max(0, Connection.ReceivedIds.Count - 30)).Select(id => $"0x{id:X2}"));

                throw new TimeoutException(
                    $"Never entered the world as {name} (slot {slot}, sent 0x{play[0]:X2} {play.Length} bytes and 0x{ver[0]:X2} {ver.Length} bytes). Packets since entry: {Connection.PacketsReceived} [{seen}]");
            }

            Trace($"entered the world as {name} 0x{World.PlayerSerial:X8} at {World.X},{World.Y},{World.Z}");
        }

        /// <summary>
        ///     Creates one character through the shard's 0xF8 handler and enters
        ///     the world as it. The caller decides whether the user confirmed.
        /// </summary>
        public void CreateCharacter(string name, int timeout = 20000)
        {
            CreateCharacter(name, new CreateCharacterOptions(), timeout);
        }

        /// <summary>
        ///     Creates one character with the given 0xF8 options and enters the
        ///     world as it. The options are checked against the shard's own limits
        ///     before the connection is used.
        /// </summary>
        public void CreateCharacter(string name, CreateCharacterOptions options, int timeout = 20000)
        {
            name = (name ?? "").Trim();

            if (name.Length == 0)
            {
                throw new ArgumentException("A character name is required.", nameof(name));
            }

            // Check the name before the connection: the shard replaces a name it
            // rejects with "Generic Player" after 0xF8 arrives.
            if (!CharacterName.IsValid(name, out string reason))
            {
                throw new ArgumentException($"The name \"{name}\" is not valid: the name {reason}.", nameof(name));
            }

            options ??= new CreateCharacterOptions();

            if (!options.Validate(out string optionReason))
            {
                throw new ArgumentException($"The create-character options are not valid: {optionReason}.", nameof(options));
            }

            SignIn(timeout);

            byte[] create = ClientPackets.CreateCharacter(name, options);
            byte[] ver = ClientPackets.ClientVersion(_options.Version);

            // 0xBD needs a mobile, so 0xF8 goes first. The shard then asks for
            // the version, creates the character, and enters on its next
            // LoginTimer tick once the version arrives.
            Connection.Send(create);
            Connection.Send(ver);
            Trace($"create character: {name}, {options.Describe()} (0x{create[0]:X2} {create.Length} bytes)");

            if (!WaitUntil(w => w.InWorld && !string.IsNullOrEmpty(w.PlayerName), TimeSpan.FromSeconds(20), "world entry (0x1B) and the player name"))
            {
                string seen = string.Join(" ", Connection.ReceivedIds.Skip(Math.Max(0, Connection.ReceivedIds.Count - 30)).Select(id => $"0x{id:X2}"));

                throw new TimeoutException(
                    $"Never entered the world as {name} after creating it (sent 0x{create[0]:X2} {create.Length} bytes and 0x{ver[0]:X2} {ver.Length} bytes). Packets since creation: {Connection.PacketsReceived} [{seen}]");
            }

            if (!string.Equals(World.PlayerName, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The shard named the character \"{World.PlayerName}\" instead of \"{name}\".");
            }

            Trace($"created and entered as {World.PlayerName} 0x{World.PlayerSerial:X8} at {World.X},{World.Y},{World.Z}");
        }

        private (string Name, int Slot) PickCharacter()
        {
            if (!string.IsNullOrEmpty(_options.CharacterName))
            {
                foreach ((string name, int slot) in Login.Characters)
                {
                    if (string.Equals(name, _options.CharacterName, StringComparison.OrdinalIgnoreCase))
                    {
                        return (name, slot);
                    }
                }

                throw new InvalidOperationException($"Character {_options.CharacterName} is not on {_options.Account}.");
            }

            foreach ((string name, int slot) in Login.Characters)
            {
                if (slot == _options.Slot)
                {
                    return (name, slot);
                }
            }

            return Login.Characters[0];
        }

        /// <summary>
        ///     Drains every buffered packet once and applies it to the world. Any
        ///     exception from a packet is not swallowed: a bad packet is a bug in the
        ///     client worth seeing.
        /// </summary>
        public int Pump()
        {
            int applied = 0;

            while (Connection.TryTake(out PacketRecord packet))
            {
                Apply(packet);
                ++applied;
            }

            return applied;
        }

        private void Apply(PacketRecord packet)
        {
            if (packet.Id == 0x8C && packet.Data.Length >= 11)
            {
                // 0x8C is: id, address (4, little-endian), port (2), auth id (4).
                AuthId = Bin.U32(packet.Data, 7);
            }

            ServerPackets.Apply(World, packet, Login);

            if (!_options.KeepPacketLog)
            {
                World.Packets.Remove(packet);
            }
        }

        public bool WaitUntil(Func<WorldState, bool> predicate, TimeSpan timeout, string description = null)
        {
            var sw = Stopwatch.StartNew();

            while (sw.Elapsed < timeout)
            {
                Pump();

                if (predicate(World))
                {
                    return true;
                }

                if (Connection.Fault != null)
                {
                    throw Connection.Fault;
                }

                Thread.Sleep(10);
            }

            if (!string.IsNullOrEmpty(description))
            {
                Trace($"timeout waiting for {description}");
            }

            return false;
        }

        public bool WaitForJournal(string fragment, TimeSpan? timeout = null)
        {
            return WaitUntil(
                w => w.Journal.Exists(e => e.ToString().IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0),
                timeout ?? TimeSpan.FromSeconds(10),
                $"journal text \"{fragment}\"");
        }

        public bool WaitForEffect(int effectId, TimeSpan? timeout = null)
        {
            World.Effects.Clear();

            return WaitUntil(
                w => w.Effects.Exists(e => e.EffectId == effectId),
                timeout ?? TimeSpan.FromSeconds(10),
                $"effect 0x{effectId:X}");
        }

        public bool WaitForGump(TimeSpan? timeout = null)
        {
            return WaitUntil(w => w.LatestGump != null, timeout ?? TimeSpan.FromSeconds(10), "a gump");
        }

        // ---------------------------------------------------------------- actions

        public void Say(string text)
        {
            Connection.Send(ClientPackets.Speech(text, ClientPackets.KeywordsFor(text)));
            Trace($"say: {text}");
        }

        public void Command(string line)
        {
            Say(line.StartsWith("[") ? line : "[" + line);
        }

        public void Use(int serial)
        {
            Connection.Send(ClientPackets.Use(serial));
            Trace($"use 0x{serial:X8}");
        }

        public void Attack(int serial)
        {
            Connection.Send(ClientPackets.Attack(serial));
        }

        public void Cast(int spellId)
        {
            Connection.Send(ClientPackets.CastSpell(spellId));
            Trace($"cast {spellId}");
        }

        public void WarMode(bool war)
        {
            Connection.Send(ClientPackets.WarMode(war));
        }

        public void Target(int targetId, int serial)
        {
            Connection.Send(ClientPackets.TargetReply(targetId, 0, serial, 0, 0, 0, 0));
        }

        public void TargetGround(int targetId, int x, int y, int z)
        {
            Connection.Send(ClientPackets.TargetReply(targetId, 1, 0, x, y, z, 0));
        }

        public void GumpReply(int buttonId, IReadOnlyList<int> switches = null, IReadOnlyList<(int, string)> entries = null)
        {
            if (World.LatestGump == null)
            {
                throw new InvalidOperationException("No gump to answer.");
            }

            GumpState gump = World.LatestGump;

            Connection.Send(ClientPackets.GumpReply(gump.Serial, gump.TypeId, buttonId, switches, entries));
            Trace($"gump {gump.TypeId} -> button {buttonId}");

            World.LatestGump = null;
        }

        public void Lift(int serial, int amount) => Connection.Send(ClientPackets.Lift(serial, amount));

        public void Drop(int item, int x, int y, int z, int container = 0) =>
            Connection.Send(ClientPackets.Drop(item, x, y, z, 0, container));

        public void Equip(int item, int layer, int destination) =>
            Connection.Send(ClientPackets.Equip(item, layer, destination));

        public void Buy(IReadOnlyList<(int Serial, int Amount)> items)
        {
            PaceTrade(false);
            Connection.Send(ClientPackets.VendorBuy(World.OpenVendorSerial, items));
            _lastBuySendMs = _clock.ElapsedMilliseconds;
        }

        /// <summary>
        ///     Milliseconds still to wait before a trade packet of the same kind can
        ///     be sent again. A negative lastSendMs means there was no earlier send.
        /// </summary>
        public static int TradeWaitMs(long lastSendMs, long nowMs)
        {
            return TradeWaitMs(lastSendMs, nowMs, TradeSpacingMs);
        }

        /// <summary>
        ///     Milliseconds still to wait before a trade packet when the spacing is
        ///     set by the caller, such as the --trade-spacing-ms option.
        /// </summary>
        public static int TradeWaitMs(long lastSendMs, long nowMs, int spacingMs)
        {
            if (lastSendMs < 0 || spacingMs <= 0)
            {
                return 0;
            }

            long remaining = lastSendMs + spacingMs - nowMs;

            return remaining > 0 ? (int)remaining : 0;
        }

        /// <summary>Pumps packets until the trade spacing has passed since the last send of this kind.</summary>
        private void PaceTrade(bool sell)
        {
            long last = sell ? _lastSellSendMs : _lastBuySendMs;

            while (TradeWaitMs(last, _clock.ElapsedMilliseconds, _options.TradeSpacingMs) > 0)
            {
                Pump();

                if (Connection.Fault != null)
                {
                    throw Connection.Fault;
                }

                Thread.Sleep(10);
            }
        }

        /// <summary>
        ///     Asks for the context menu of one entity and waits for it. A vendor's menu
        ///     carries Buy (cliloc 6103) and Sell (6104), so this is the right-click
        ///     route a real client uses.
        /// </summary>
        public ContextMenuState RequestMenu(int serial, TimeSpan? timeout = null)
        {
            Connection.Send(ClientPackets.ContextMenuRequest(serial));
            WaitUntil(w => w.ContextMenu != null && w.ContextMenu.Serial == serial, timeout ?? TimeSpan.FromSeconds(3), "a context menu");

            return World.ContextMenu != null && World.ContextMenu.Serial == serial ? World.ContextMenu : null;
        }

        /// <summary>
        ///     Asks for one entity's tooltip and returns its lines. A house sign in the
        ///     last decay stage says `Collapse in: ...` here and nowhere else.
        /// </summary>
        public List<string> RequestTooltip(int serial, TimeSpan? timeout = null)
        {
            int before = World.PropertyListCount;

            Connection.Send(ClientPackets.ObjectPropertyListRequest(serial));
            WaitUntil(w => w.PropertyListCount > before && w.LastPropertySerial == serial, timeout ?? TimeSpan.FromSeconds(3), "a tooltip");

            return World.Properties.TryGetValue(serial, out List<string> lines) ? lines : new List<string>();
        }

        /// <summary>Clicks one line of the menu we last received.</summary>
        public bool ClickMenu(int serial, int index, TimeSpan? timeout = null)
        {
            Connection.Send(ClientPackets.ContextMenuResponse(serial, index));

            return WaitUntil(w => w.OpenVendorSerial != 0, timeout ?? TimeSpan.FromSeconds(5), "a vendor window");
        }

        /// <summary>
        ///     Opens a vendor. The shard answers 0x24 with the vendor's buy container,
        ///     then 0x74 with the price lines and 0x9E with what it will buy back.
        ///     <para>
        ///         Two doors, and the menu is tried first: a vendor's context menu has a
        ///         Buy line (`VendorBuyEntry`), and the words are the fallback, because
        ///         `BaseVendor` has no double-click handler and `VendorAI.OnSpeech`
        ///         opens the shop on the `vendor buy` keyword
        ///         (`Scripts/Mobiles/AI/VendorAI.cs:104`). Either way the window is what
        ///         proves it, never the act itself.
        ///     </para>
        /// </summary>
        public bool OpenVendor(int vendorSerial, TimeSpan? timeout = null)
        {
            ContextMenuState menu = RequestMenu(vendorSerial);

            if (menu != null && menu.BuyIndex >= 0 && ClickMenu(vendorSerial, menu.BuyIndex, timeout))
            {
                return true;
            }

            Say("vendor buy");

            return WaitUntil(w => w.OpenVendorSerial != 0, timeout ?? TimeSpan.FromSeconds(5), "a vendor window");
        }

        /// <summary>
        ///     Opens a vendor near the player and returns its serial, or 0 when none
        ///     answered. A name picks the nearest mobile with that name; "*" scans the
        ///     mobiles in range and picks the first whose context menu has Buy and Sell
        ///     lines. Either way the vendor window is what proves it opened.
        /// </summary>
        public int OpenNearbyVendor(string name, int range = 8, TimeSpan? timeout = null)
        {
            bool anyName = string.IsNullOrEmpty(name) || name == "*";
            var candidates = new List<MobileState>(World.Mobiles.Values);

            candidates.Sort((a, b) => DistanceTo(a.X, a.Y).CompareTo(DistanceTo(b.X, b.Y)));

            foreach (MobileState mobile in candidates)
            {
                if (mobile.Serial == World.PlayerSerial || DistanceTo(mobile.X, mobile.Y) > range)
                {
                    continue;
                }

                if (!anyName && (string.IsNullOrEmpty(mobile.Name) || !NameMatches(mobile.Name, name)))
                {
                    continue;
                }

                ContextMenuState menu = RequestMenu(mobile.Serial, TimeSpan.FromMilliseconds(800));

                if (menu == null || menu.BuyIndex < 0 || (anyName && menu.SellIndex < 0))
                {
                    continue;
                }

                int before = World.VendorBuyListCount;

                Connection.Send(ClientPackets.ContextMenuResponse(mobile.Serial, menu.BuyIndex));

                if (WaitUntil(
                        w => w.OpenVendorSerial == mobile.Serial && w.VendorBuyListCount > before,
                        timeout ?? TimeSpan.FromSeconds(5),
                        "a vendor window"))
                {
                    return mobile.Serial;
                }
            }

            return 0;
        }

        private int DistanceTo(int x, int y) => Math.Max(Math.Abs(x - World.X), Math.Abs(y - World.Y));

        /// <summary>
        ///     The vendor's stock: the display items in the buy pack the last 0x74
        ///     named. The 0x24 buy window names the vendor, not the container, so
        ///     the pack serial has to come from 0x74.
        /// </summary>
        public List<ItemState> VendorStock()
        {
            var stock = new List<ItemState>();

            if (World.VendorBuyPackSerial == 0)
            {
                return stock;
            }

            foreach (ItemState item in World.Items.Values)
            {
                if (item.Parent == World.VendorBuyPackSerial)
                {
                    stock.Add(item);
                }
            }

            return stock;
        }

        /// <summary>
        ///     The stock item for a buy line. The shard writes the price lines in
        ///     list order and the 0x3C display items in reverse list order with
        ///     x = index + 1, so the line index picks the stock item.
        /// </summary>
        public ItemState VendorBuyItemAt(int index)
        {
            if (index < 0 || World.VendorBuyPackSerial == 0)
            {
                return null;
            }

            int slot = index + 1;

            foreach (ItemState item in World.Items.Values)
            {
                if (item.Parent == World.VendorBuyPackSerial && item.X == slot && item.Y == 1)
                {
                    return item;
                }
            }

            return null;
        }

        /// <summary>Finds a buy line by name fragment, graphic (0xF6B), or "*" for the cheapest good.</summary>
        public VendorLine FindVendorBuyLine(string selector)
        {
            bool any = string.IsNullOrEmpty(selector) || selector == "*";
            VendorLine best = null;

            for (int i = 0; i < World.VendorBuy.Count; ++i)
            {
                VendorLine line = World.VendorBuy[i];
                ItemState item = VendorBuyItemAt(i);

                if (!any && !VendorSelectorMatches(line, item?.ItemId ?? 0, selector))
                {
                    continue;
                }

                if (best == null || line.Price < best.Price)
                {
                    best = line;
                }
            }

            return best;
        }

        /// <summary>The display item serial for a buy line.</summary>
        public int VendorBuyDisplaySerial(VendorLine line)
        {
            int index = World.VendorBuy.IndexOf(line);

            return VendorBuyItemAt(index)?.Serial ?? 0;
        }

        /// <summary>Finds a wanted sell line by name fragment, graphic (0xF6B), or "*" for the first line.</summary>
        public VendorLine FindVendorSellLine(string selector)
        {
            List<VendorLine> found = FindVendorSellLines(selector, 1);

            return found.Count > 0 ? found[0] : null;
        }

        /// <summary>
        ///     Finds up to `max` wanted sell lines matching the selector. "*" or an
        ///     empty selector returns only the first wanted line. An explicit selector
        ///     returns every matching line in window order, so a step can sell several
        ///     non-stackable items, one per line.
        /// </summary>
        public List<VendorLine> FindVendorSellLines(string selector, int max)
        {
            var found = new List<VendorLine>();

            if (max < 1)
            {
                return found;
            }

            bool any = string.IsNullOrEmpty(selector) || selector == "*";

            foreach (VendorLine line in World.VendorSell)
            {
                if (line.Serial == 0 || line.Amount <= 0)
                {
                    continue;
                }

                if (!any && !VendorSelectorMatches(line, line.ItemId, selector))
                {
                    continue;
                }

                found.Add(line);

                if (any || found.Count >= max)
                {
                    break;
                }
            }

            return found;
        }

        private static bool VendorSelectorMatches(VendorLine line, int itemId, string selector)
        {
            if (!string.IsNullOrEmpty(line.Name) && line.Name.IndexOf(selector, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return TryParseGraphic(selector, out int graphic) && (itemId & 0x3FFF) == (graphic & 0x3FFF);
        }

        private static bool TryParseGraphic(string text, out int graphic)
        {
            graphic = 0;

            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            string value = text.Trim();
            bool hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            string digits = hex ? value.Substring(2) : value;

            if (digits.Length == 0)
            {
                return false;
            }

            bool parsed = hex
                ? int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out graphic)
                : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out graphic);

            return parsed && graphic >= 0 && graphic <= 0xFFFF;
        }

        /// <summary>The gold in the backpack from the item updates the shard has sent.</summary>
        public int PackGold()
        {
            int pack = World.Player?.BackpackSerial ?? 0;

            if (pack == 0)
            {
                return 0;
            }

            int total = 0;

            foreach (ItemState item in World.Items.Values)
            {
                if (item.Parent == pack && (item.ItemId & 0x3FFF) == 0x0EED)
                {
                    total += item.Amount;
                }
            }

            return total;
        }

        /// <summary>The total item amount inside the backpack from item updates.</summary>
        public int PackContentCount()
        {
            int pack = World.Player?.BackpackSerial ?? 0;

            if (pack == 0)
            {
                return 0;
            }

            int total = 0;

            foreach (ItemState item in World.Items.Values)
            {
                if (item.Parent == pack)
                {
                    total += Math.Max(1, item.Amount);
                }
            }

            return total;
        }

        /// <summary>Buys one unit of a line in the open buy window.</summary>
        public bool BuyFromVendor(string name, out string error, TimeSpan? timeout = null) =>
            BuyFromVendor(name, 1, out error, timeout);

        /// <summary>
        ///     Buys `amount` units of a line in the open buy window and waits for the
        ///     shard's end packet (0x3B). The shard also sends that packet when the
        ///     vendor is gone or out of range, so the purchase also requires pack gold
        ///     to fall or the pack's item total to rise; the journal says why it refused.
        /// </summary>
        public bool BuyFromVendor(string name, int amount, out string error, TimeSpan? timeout = null)
        {
            error = null;

            if (amount < 1 || amount > short.MaxValue)
            {
                error = "The buy amount must be between 1 and 32767.";
                return false;
            }

            if (World.OpenVendorSerial == 0)
            {
                error = "No vendor window is open to buy from.";
                return false;
            }

            VendorLine line = FindVendorBuyLine(name);

            if (line == null)
            {
                error = $"The buy window has no good matching \"{name}\". The buy list has {World.VendorBuy.Count} line(s).";
                return false;
            }

            int serial = VendorBuyDisplaySerial(line);

            if (serial == 0)
            {
                error = $"The buy line \"{line.Name}\" has no display item in buy pack 0x{World.VendorBuyPackSerial:X8}.";
                return false;
            }

            int before = World.VendorEndCount;
            int goldBefore = PackGold();
            int itemsBefore = PackContentCount();

            Buy(new[] { (serial, amount) });

            if (!WaitUntil(
                    w => w.VendorEndCount > before,
                    timeout ?? TimeSpan.FromSeconds(5),
                    $"the end of the purchase of {line.Name}"))
            {
                error = $"The shard did not finish the purchase of \"{line.Name}\". Journal was:\n{World.JournalText(4)}";
                return false;
            }

            if (!WaitUntil(
                    w => PackGold() < goldBefore || PackContentCount() > itemsBefore,
                    timeout ?? TimeSpan.FromSeconds(5),
                    $"the pack to change after the purchase of {line.Name}"))
            {
                Pump();
                error = $"The shard ended the purchase of \"{line.Name}\" but the pack did not change (pack gold {goldBefore} -> {PackGold()}, item total {itemsBefore} -> {PackContentCount()}). Journal was:\n{World.JournalText(4)}";
                return false;
            }

            return true;
        }

        /// <summary>Sells one unit of a wanted line in the open sell window.</summary>
        public bool SellToVendor(string name, out string error, TimeSpan? timeout = null) =>
            SellToVendor(name, 1, out error, timeout);

        /// <summary>
        ///     Sells `amount` units of a wanted line in the open sell window. The end
        ///     packet also arrives when the shard accepts nothing, so the check
        ///     also requires the backpack gold to rise.
        /// </summary>
        public bool SellToVendor(string name, int amount, out string error, TimeSpan? timeout = null)
        {
            error = null;

            if (amount < 1 || amount > short.MaxValue)
            {
                error = "The sell amount must be between 1 and 32767.";
                return false;
            }

            if (World.OpenVendorSerial == 0)
            {
                error = "No vendor window is open to sell to.";
                return false;
            }

            List<VendorLine> lines = FindVendorSellLines(name, amount);

            if (lines.Count == 0)
            {
                error = $"The sell window has no wanted line matching \"{name}\". The sell list has {World.VendorSell.Count} line(s).";
                return false;
            }

            VendorLine line = lines[0];
            bool several = lines.Count > 1 && lines[0].Amount == 1;
            int goldBefore = PackGold();
            int sent = 0;

            foreach (VendorLine one in lines)
            {
                if (several && one.Amount != 1)
                {
                    break;
                }

                int before = World.VendorEndCount;

                Sell(new[] { (one.Serial, several ? 1 : amount) });
                ++sent;

                if (!WaitUntil(
                        w => w.VendorEndCount > before,
                        timeout ?? TimeSpan.FromSeconds(5),
                        $"the end of the sale of {line.Name}"))
                {
                    error = $"The shard did not finish the sale of \"{line.Name}\"{(sent > 1 ? $" after {sent - 1} of {lines.Count} item(s)" : "")}. Journal was:\n{World.JournalText(4)}";
                    return false;
                }

                if (!several)
                {
                    break;
                }
            }

            if (!WaitUntil(
                    w => PackGold() > goldBefore,
                    timeout ?? TimeSpan.FromSeconds(5),
                    $"the gold for {line.Name}"))
            {
                Pump();
                error = $"The vendor paid no gold for \"{line.Name}\" (pack gold {goldBefore} -> {PackGold()}).";
                return false;
            }

            return true;
        }

        /// <summary>
        ///     The nearest house sign to the player, if any. House gumps arrive as
        ///     ordinary gumps once the sign is used, so this is the whole housing entry
        ///     point.
        /// </summary>
        public ItemState FindHouseSign(int range = 5)
        {
            ItemState nearest = null;
            int best = int.MaxValue;

            foreach (ItemState item in World.Items.Values)
            {
                int graphic = item.ItemId & 0x3FFF;

                if (graphic != 0x0BD2 && graphic != 0x0BD1 && graphic != 0x09AB)
                {
                    continue;
                }

                int distance = Math.Max(Math.Abs(item.X - World.X), Math.Abs(item.Y - World.Y));

                if (distance <= range && distance < best)
                {
                    best = distance;
                    nearest = item;
                }
            }

            return nearest;
        }

        /// <summary>
        ///     Uses the nearest house sign and waits for a new gump. The login region
        ///     banner is already an open gump, so it is cleared first; the wait must
        ///     see the house window, not the banner.
        /// </summary>
        public bool UseHouseSign(int range = 5, TimeSpan? timeout = null)
        {
            ItemState sign = FindHouseSign(range);

            if (sign == null)
            {
                return false;
            }

            World.LatestGump = null;
            Use(sign.Serial);

            return WaitUntil(w => w.LatestGump != null, timeout ?? TimeSpan.FromSeconds(5), "a house window");
        }

        public void Sell(IReadOnlyList<(int Serial, int Amount)> items)
        {
            PaceTrade(true);
            Connection.Send(ClientPackets.VendorSell(World.OpenVendorSerial, items));
            _lastSellSendMs = _clock.ElapsedMilliseconds;
        }

        /// <summary>
        ///     Clicks Sell on the open vendor's context menu and waits for a new sell
        ///     list (0x9E). The count is compared with a value taken before the click,
        ///     so a sell window from an earlier vendor cannot pass the wait.
        /// </summary>
        public bool OpenSellWindow(TimeSpan? timeout = null)
        {
            int vendor = World.OpenVendorSerial;

            if (vendor == 0)
            {
                return false;
            }

            ContextMenuState menu = RequestMenu(vendor);

            if (menu == null || menu.SellIndex < 0)
            {
                return false;
            }

            int before = World.VendorSellListCount;

            Connection.Send(ClientPackets.ContextMenuResponse(vendor, menu.SellIndex));

            return WaitUntil(
                w => w.VendorSellListCount > before && w.OpenVendorSerial == vendor,
                timeout ?? TimeSpan.FromSeconds(5),
                "the vendor sell window");
        }

        /// <summary>
        ///     Answers the prompt the shard last opened. The shard sends the sender
        ///     serial and the prompt id it expects back, and ignores anything else.
        /// </summary>
        public void PromptReply(string text)
        {
            Connection.Send(ClientPackets.PromptReply(World.PromptSerial, World.PromptId, text));
        }

        /// <summary>
        ///     Sends one step at a time, waiting for the shard's MoveAck (0x22) so the
        ///     pacing is the server's, not a guess. A rejection (0x21) stops the walk.
        /// </summary>
        public int Walk(params int[] directions)
        {
            int moved = 0;

            LastWalkStoppedStep = 0;
            LastWalkStopReason = "";

            foreach (int direction in directions)
            {
                // The shard keeps its own expected sequence, starting at 0, and
                // rejects any first step that is not 0 (MovementReq). Sending 1
                // first is rejected, and so is every step after it.
                int beforeX = World.X;
                int beforeY = World.Y;
                int seen = World.Packets.Count;

                Connection.Send(ClientPackets.Move(direction, _sequence));

                var sw = Stopwatch.StartNew();
                bool acked = false;
                bool rejected = false;

                while (sw.ElapsedMilliseconds < 1500)
                {
                    Pump();

                    for (int i = seen; i < World.Packets.Count; ++i)
                    {
                        int id = World.Packets[i].Id;

                        if (id == 0x21)
                        {
                            rejected = true;
                        }
                        else if (id == 0x22)
                        {
                            acked = true;
                        }
                    }

                    seen = World.Packets.Count;

                    if (acked || rejected)
                    {
                        break;
                    }

                    Thread.Sleep(10);
                }

                if (rejected || !acked)
                {
                    _sequence = 0;
                    LastWalkStoppedStep = moved + 1;
                    LastWalkStopReason = rejected ? "rejected" : "no ack";
                    Trace($"walk stopped at step {moved + 1} ({(rejected ? "rejected" : "no ack")})");
                    break;
                }

                ++moved;
                ++_sequence;

                if (direction != 0 && direction != 4 && World.Direction != direction)
                {
                    // The shard turns first; a second step keeps the direction.
                }
            }

            return moved;
        }

        public MobileState FindMobile(string name) =>
            World.Mobiles.Values.FirstOrDefault(
                m => m.Name != null && NameMatches(m.Name, name));

        public ItemState FindItemByGraphic(int itemId) =>
            World.Items.Values.FirstOrDefault(i => (i.ItemId & 0x3FFF) == (itemId & 0x3FFF));

        private static bool NameMatches(string actual, string wanted) =>
            actual.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;

        public void Dispose()
        {
            Connection.Dispose();
        }
    }
}
