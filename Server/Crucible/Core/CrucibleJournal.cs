// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible
{
    public static class CrucibleJournal
    {
        private static readonly List<string> _entries =
            new List<string>();

        public static IReadOnlyList<string> Entries
            => _entries;

        public static void Write(
            string category,
            string message)
        {
            lock (_entries)
            {
                _entries.Add(
                    $"[{DateTime.UtcNow:u}] [{category}] {message}");
            }
        }
    }
}
