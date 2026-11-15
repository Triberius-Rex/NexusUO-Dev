using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Server;
using Server.Network;

namespace Server.Misc
{
    public static class FederationBridge
    {
        // Login Proxy Appliance Endpoint
        private const string ProxyHost = "96.44.177.85";
        private const int ProxyRegPort = 2594;

        // Unique Shard Identity & Exclusive Federation Secret
        private const string ShardId = "nexusuo-dev";
        private const string ShardName = "NexusUO Dev";
        private const string PublicIp = "192.168.1.227";
        private const int LoginPort = 2595;
        private const int GamePort = 2595;
        private const string FederationSecret = "B9F75694D98A28E550F939D8D16A1271EC8AD6AC7887CA086F6B75E033DBBE7D";

        // 251 = EST (UTC-5) in UO byte offset format
        private const byte TimeZoneOffset = 251;
        private const int MaxExpectedPlayers = 500;

        // Pure background OS/ThreadPool timer — never blocks or conflicts with World.Save()
        private static System.Threading.Timer _backgroundTimer;

        [CallPriority(2000)]
        public static void Initialize()
        {
            Console.WriteLine("[Federation] Starting independent background heartbeat (30s cycle)...");

            // Start after 3 seconds, repeat every 30 seconds on a ThreadPool thread
            _backgroundTimer = new System.Threading.Timer(
                OnBackgroundTick,
                null,
                TimeSpan.FromSeconds(7),
                TimeSpan.FromSeconds(43)
            );
        }

        private static void OnBackgroundTick(object state)
        {
            try
            {
                // Reading NetState.Instances.Count is a simple integer property read (safe during saves)
                int onlineCount = NetState.Instances.Count;
                int rawLoad = (onlineCount * 100) / MaxExpectedPlayers;
                byte loadPercent = (byte)(rawLoad < 0 ? 0 : (rawLoad > 100 ? 100 : rawLoad));

                string signature = ComputeSignature(ShardId, ShardName, FederationSecret);
                string payload = string.Format(
                    "REG|{0}|{1}|{2}|{3}|{4}|{5}|{6}|1|{7}\n",
                    ShardId,
                    ShardName,
                    PublicIp,
                    LoginPort,
                    GamePort,
                    loadPercent,
                    TimeZoneOffset,
                    signature
                );

                using (var client = new TcpClient())
                {
                    client.SendTimeout = 3000;
                    client.ReceiveTimeout = 3000;
                    client.Connect(ProxyHost, ProxyRegPort);

                    using (var stream = client.GetStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(payload);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();

                        reader.ReadLine();
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Federation] Heartbeat warning: " + ex.Message);
            }
        }

        private static string ComputeSignature(string shardId, string shardName, string secret)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
            byte[] dataBytes = Encoding.UTF8.GetBytes(shardId + ":" + shardName);

            using (var hmac = new HMACSHA256(keyBytes))
            {
                byte[] hash = hmac.ComputeHash(dataBytes);
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }
    }
}
