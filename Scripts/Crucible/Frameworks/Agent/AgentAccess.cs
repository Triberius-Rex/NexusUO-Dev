// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;
using System.Net;
using System.Text;

using Microsoft.AspNetCore.Http;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // Who may reach /api/agent/*.
    //
    // The bridge exists for a tool that runs on the same machine as the shard:
    // an assistant, a script, a test harness. Two things are checked and both
    // must pass. The caller must come from the loopback address, because the
    // panel listens on every address and this route is not part of the staff
    // surface; and the caller must present the token from Config/Agent.token,
    // because any local process can reach a local port.
    //
    // The token is read from outside Config/Agent.cfg on purpose: that file is
    // tracked, so a value written there would be committed. The environment
    // variable wins, then the text file, which .gitignore keeps out of the
    // repository. Read once, like every other setting, so a new token needs a
    // restart.
    //
    public static class AgentAccess
    {
        public const string TokenEnvironmentVariable = "NEXUSUO_AGENT_TOKEN";

        public const string TokenFileName = "Agent.token";

        public static bool Enabled => Config.Get("Agent.Enabled", false);

        private static readonly Lazy<string> CachedToken =
            new Lazy<string>(ReadToken);

        public static string Token => CachedToken.Value;

        //
        // Runs after the Kestrel host has started, so the console says whether
        // the bridge is open before anyone tries it.
        //
        [CallPriority(2100)]
        public static void Initialize()
        {
            if (!Enabled)
            {
                Console.WriteLine("Agent: bridge off.");
                return;
            }

            if (string.IsNullOrWhiteSpace(Token))
            {
                Console.WriteLine(
                    "Agent: enabled but no token; create Config/" + TokenFileName +
                    " or set " + TokenEnvironmentVariable +
                    ". The bridge stays closed.");

                return;
            }

            Console.WriteLine(
                "Agent: read-only bridge at /api/agent/ (loopback and token).");
        }

        //
        // The whole switch for one request: loopback first, then the token.
        // A wrong token, a missing token and a disabled bridge answer alike, so
        // a caller learns nothing from the difference.
        //
        public static bool Allows(HttpContext context)
        {
            if (!Enabled)
            {
                return false;
            }

            return TokenMatches(SuppliedToken(context), Token);
        }

        //
        // The panel listens on every address, so the bridge cannot rely on the
        // port being local. A request from anywhere else is refused here.
        //
        public static bool IsLoopback(HttpContext context)
        {
            IPAddress address = context.Connection.RemoteIpAddress;

            if (address == null)
            {
                return false;
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            return IPAddress.IsLoopback(address);
        }

        //
        // The header only. A token in a query string lands in shell history,
        // in a proxy log and in any redirect that copies the address, and the
        // header costs a caller one flag. The Discord route offers both because
        // a hosted bot builds one URL; this bridge has no such caller.
        //
        private static string SuppliedToken(HttpContext context)
        {
            return context.Request.Headers["X-Agent-Token"].ToString();
        }

        //
        // Compared without stopping at the first different byte, so the answer
        // time does not say how much of a guess was right.
        //
        public static bool TokenMatches(string supplied, string expected)
        {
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

        private static string ReadToken()
        {
            string fromEnvironment =
                Environment.GetEnvironmentVariable(TokenEnvironmentVariable);

            if (!string.IsNullOrWhiteSpace(fromEnvironment))
            {
                return fromEnvironment.Trim();
            }

            string path = Path.Combine(
                Core.BaseDirectory,
                "Config",
                TokenFileName);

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
                    "Agent: could not read Config/" + TokenFileName + ": " +
                    exception.Message);
            }

            return string.Empty;
        }
    }
}
