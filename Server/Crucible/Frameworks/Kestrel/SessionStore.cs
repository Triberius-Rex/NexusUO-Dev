// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Server.Crucible.Kestrel
{
    //
    // One line of Saves/Crucible/web-sessions.json. It holds the hash of the
    // cookie token, never the token: the file is on disk and may be copied, and
    // a copy that held tokens would be a set of working sessions.
    //
    internal sealed class StoredSession
    {
        public string Hash { get; set; }

        public string Username { get; set; }

        public DateTime CreatedUtc { get; set; }

        public DateTime ExpiresUtc { get; set; }
    }

    internal sealed class SessionFile
    {
        public int Version { get; set; } = 1;

        public List<StoredSession> Sessions { get; set; } = new List<StoredSession>();
    }

    //
    // The durable half of WebSessions. Writes are best effort: a panel that
    // cannot write the file still signs people in, and they are signed out at
    // the next start, which is the behaviour before this file existed.
    //
    internal static class SessionStore
    {
        private const string FileName = "web-sessions.json";

        private static readonly object Sync = new object();

        private static readonly JsonSerializerOptions Options =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                WriteIndented = true
            };

        //
        // Set by a test, so the file can be written to a scratch folder. Null in
        // the shard, where Saves/Crucible is the only place it lives.
        //
        internal static string RootOverride { get; set; }

        internal static string Root
        {
            get
            {
                if (!String.IsNullOrEmpty(RootOverride))
                {
                    return RootOverride;
                }

                //
                // global::Server.Core: a plain Core here would resolve to the
                // Server.Crucible.Core namespace, which is not a type.
                //
                string baseDirectory = global::Server.Core.BaseDirectory;

                if (String.IsNullOrEmpty(baseDirectory))
                {
                    return null;
                }

                return Path.Combine(baseDirectory, "Saves", "Crucible");
            }
        }

        internal static string FilePath
        {
            get
            {
                string root = Root;

                return root == null ? null : Path.Combine(root, FileName);
            }
        }

        //
        // The key the session dictionary uses. The token is random and 43
        // characters long; its hash is a fixed 32 bytes and is all that is
        // written down.
        //
        internal static string Hash(string token)
        {
            if (String.IsNullOrEmpty(token))
            {
                return null;
            }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(token));

                var text = new StringBuilder(bytes.Length * 2);

                foreach (byte b in bytes)
                {
                    text.Append(b.ToString("x2"));
                }

                return text.ToString();
            }
        }

        internal static List<StoredSession> Read()
        {
            var rows = new List<StoredSession>();

            string path = FilePath;

            if (path == null || !File.Exists(path))
            {
                return rows;
            }

            try
            {
                SessionFile file = JsonSerializer.Deserialize<SessionFile>(
                    File.ReadAllText(path),
                    Options);

                if (file?.Sessions == null)
                {
                    return rows;
                }

                foreach (StoredSession row in file.Sessions)
                {
                    if (row == null ||
                        String.IsNullOrEmpty(row.Hash) ||
                        String.IsNullOrEmpty(row.Username))
                    {
                        continue;
                    }

                    rows.Add(row);
                }
            }
            catch (Exception e)
                when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                Console.WriteLine(
                    "WARNING: the web session file could not be read (" + e.Message +
                    "); every staff member starts signed out.");

                rows.Clear();
            }

            return rows;
        }

        //
        // The whole set is rewritten on each change. It holds one row per
        // signed-in staff member and is a few hundred bytes, so a diff format
        // would be more code than the file is worth.
        //
        internal static void Write(IEnumerable<WebSession> sessions)
        {
            string path = FilePath;

            if (path == null)
            {
                return;
            }

            var file = new SessionFile();

            foreach (WebSession session in sessions)
            {
                if (session == null ||
                    String.IsNullOrEmpty(session.Hash) ||
                    String.IsNullOrEmpty(session.Username))
                {
                    continue;
                }

                file.Sessions.Add(
                    new StoredSession
                    {
                        Hash = session.Hash,
                        Username = session.Username,
                        CreatedUtc = session.CreatedUtc,
                        ExpiresUtc = session.ExpiresUtc
                    });
            }

            //
            // Keep the file bounded: when there are more sessions than the cap,
            // the rows that expire soonest are dropped first, so the sessions
            // most likely to be in use stay.
            //
            if (file.Sessions.Count > WebSessions.MaxStoredSessions)
            {
                file.Sessions = file.Sessions
                    .OrderByDescending(row => row.ExpiresUtc)
                    .ThenByDescending(row => row.CreatedUtc)
                    .Take(WebSessions.MaxStoredSessions)
                    .ToList();
            }

            lock (Sync)
            {
                string temporary = path + ".tmp";

                try
                {
                    Directory.CreateDirectory(Root);

                    // Written beside the file and moved over it, so a reader never
                    // sees half a JSON document after a crash.
                    File.WriteAllText(temporary, JsonSerializer.Serialize(file, Options));
                    File.Move(temporary, path, true);
                }
                catch (Exception e)
                {
                    Console.WriteLine(
                        "WARNING: the web session file could not be written (" +
                        e.Message + "); a restart signs every staff member out.");
                }
            }
        }
    }
}
