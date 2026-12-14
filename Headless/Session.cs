using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        public Session(SessionOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            Connection = new Connection();
        }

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

        public void Enter(int timeout = 20000)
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

            if (!WaitUntil(_ => Login.Characters.Count > 0, TimeSpan.FromMilliseconds(timeout), "the character list (0xA9)"))
            {
                throw new TimeoutException(
                    $"No character list for {Describe} in {timeout} ms. Unframed: {UnknownPacketException.HexPreview(Connection.PlainSnapshot(), 0, Connection.PlainSnapshot().Length)}");
            }

            Trace($"characters: {string.Join(", ", Login.Characters.Select(c => $"{c.Name}[{c.Slot}]"))}");

            if (_options.LoginOnly)
            {
                return;
            }

            if (Login.Characters.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Account {_options.Account} has no characters, so there is nothing to play. Make one in the client first.");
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

        public void Buy(IReadOnlyList<(int Serial, int Amount)> items) =>
            Connection.Send(ClientPackets.VendorBuy(World.OpenVendorSerial, items));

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

        /// <summary>The vendor's stock: the items inside the container 0x24 named.</summary>
        public List<ItemState> VendorStock()
        {
            var stock = new List<ItemState>();

            if (World.OpenVendorSerial == 0)
            {
                return stock;
            }

            foreach (ItemState item in World.Items.Values)
            {
                if (item.Parent == World.OpenVendorSerial)
                {
                    stock.Add(item);
                }
            }

            return stock;
        }

        /// <summary>
        ///     The house sign near the player, if any. House gumps arrive as ordinary
        ///     gumps once the sign is used, so this is the whole housing entry point.
        /// </summary>
        public ItemState FindHouseSign(int range = 5)
        {
            foreach (ItemState item in World.Items.Values)
            {
                int graphic = item.ItemId & 0x3FFF;

                if (graphic != 0x0BD2 && graphic != 0x0BD1 && graphic != 0x09AB)
                {
                    continue;
                }

                if (Math.Abs(item.X - World.X) <= range && Math.Abs(item.Y - World.Y) <= range)
                {
                    return item;
                }
            }

            return null;
        }

        public void Sell(IReadOnlyList<(int Serial, int Amount)> items) =>
            Connection.Send(ClientPackets.VendorSell(World.OpenVendorSerial, items));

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
