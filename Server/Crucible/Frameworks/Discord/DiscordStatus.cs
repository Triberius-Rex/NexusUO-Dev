// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;
using System.Text;

namespace Server.Crucible.Frameworks.Discord
{
    //
    // The values behind /api/discord/status, and the token check that guards
    // them.
    //
    // A Discord bot has no game account and no web session, so this is the one
    // endpoint a stranger may reach. The token from Config/Discord.cfg stands
    // in for the session, and the endpoint answers only when Discord.Enabled is
    // true and a token is set: fail closed, never open by accident.
    //
    public static class DiscordStatus
    {
        public const string TokenEnvironmentVariable = "NEXUSUO_DISCORD_TOKEN";

        public const string TokenFileName = "Discord.token";

        public static bool Enabled => Config.Get("Discord.Enabled", false);

        private static readonly object TokenSync = new object();

        private static string _cachedToken = string.Empty;
        private static string _cachedPath;
        private static DateTime _cachedWriteUtc;
        private static bool _tokenLoaded;

        //
        // The token comes from outside Config/Discord.cfg on purpose. That file
        // is tracked, so a value written there would be committed. The
        // environment variable wins, because a hosted bot sets one; otherwise
        // the text file beside it is read, and that file is in .gitignore.
        //
        // The file is re-read when its last write time changes, so a rotated
        // token takes effect without a shard restart. The environment variable
        // is read on every call; Windows keeps the process copy fixed anyway.
        //
        public static string Token
        {
            get
            {
                string fromEnvironment =
                    Environment.GetEnvironmentVariable(TokenEnvironmentVariable);

                if (!string.IsNullOrWhiteSpace(fromEnvironment))
                {
                    return fromEnvironment.Trim();
                }

                string path = Path.Combine(
                    Core.BaseDirectory ?? ".",
                    "Config",
                    TokenFileName);

                lock (TokenSync)
                {
                    DateTime writeUtc = DateTime.MinValue;

                    try
                    {
                        if (File.Exists(path))
                        {
                            writeUtc = File.GetLastWriteTimeUtc(path);
                        }
                    }
                    catch (IOException)
                    {
                        writeUtc = DateTime.MinValue;
                    }

                    if (_tokenLoaded &&
                        writeUtc == _cachedWriteUtc &&
                        string.Equals(path, _cachedPath, StringComparison.Ordinal))
                    {
                        return _cachedToken;
                    }

                    _cachedToken = ReadTokenFile(path);
                    _cachedWriteUtc = writeUtc;
                    _cachedPath = path;
                    _tokenLoaded = true;

                    return _cachedToken;
                }
            }
        }

        //
        // The whole switch: a disabled feature, a missing token, a wrong token
        // or no token at all all answer the same way, so a caller learns
        // nothing from the difference.
        //
        private static string ReadTokenFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return string.Empty;
                }

                foreach (string line in File.ReadLines(path))
                {
                    string trimmed = line.Trim();

                    if (trimmed.Length == 0 ||
                        trimmed.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    return trimmed;
                }
            }
            catch (Exception exception)
            {
                Console.WriteLine(
                    "Discord: could not read Config/" + TokenFileName + ": " +
                    exception.Message);
            }

            return string.Empty;
        }

        public static bool Allows(bool enabled, string token, string supplied)
        {
            if (!enabled)
            {
                return false;
            }

            return TokenMatches(supplied, token);
        }

        //
        // Compared without stopping at the first different byte, so the answer
        // time does not say how much of a guess was right.
        //
        public static bool TokenMatches(string supplied, string expected)
        {
            //
            // Whitespace counts as no token. A token line left as spaces is a
            // mistake, not a secret, and must not open the endpoint.
            //
            if (string.IsNullOrWhiteSpace(supplied) ||
                string.IsNullOrWhiteSpace(expected))
            {
                return false;
            }

            byte[] left = Encoding.UTF8.GetBytes(supplied);
            byte[] right = Encoding.UTF8.GetBytes(expected);

            if (left.Length != right.Length)
            {
                return false;
            }

            int difference = 0;

            for (int index = 0; index < left.Length; index++)
            {
                difference |= left[index] ^ right[index];
            }

            return difference == 0;
        }

        //
        // The reply body. Built on the game thread, because the player count
        // and the start time are world state.
        //
        public static DiscordStatusView Build(
            string shardName,
            int playersOnline,
            DateTime startUtc,
            DateTime nowUtc,
            string version = null)
        {
            TimeSpan uptime = nowUtc - startUtc;

            if (uptime < TimeSpan.Zero)
            {
                uptime = TimeSpan.Zero;
            }

            return new DiscordStatusView
            {
                Ok = true,
                Shard = string.IsNullOrWhiteSpace(shardName) ? "NexusUO" : shardName,
                Up = true,
                PlayersOnline = playersOnline < 0 ? 0 : playersOnline,
                Uptime = uptime.ToString(@"dd\.hh\:mm\:ss"),
                Started = startUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Checked = nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                Version = version ?? string.Empty
            };
        }
    }

    public sealed class DiscordStatusView
    {
        public bool Ok { get; set; }

        public string Shard { get; set; }

        //
        // Always true: this body only exists while the shard is running to
        // write it. A bot reads "down" from no answer at all.
        //
        public bool Up { get; set; }

        public int PlayersOnline { get; set; }

        public string Uptime { get; set; }

        public string Started { get; set; }

        public string Checked { get; set; }

        //
        // The shard build as "major.minor.build.revision", so a bot can say
        // which build it is talking to. Empty when the assembly has no version.
        //
        public string Version { get; set; }
    }
}
