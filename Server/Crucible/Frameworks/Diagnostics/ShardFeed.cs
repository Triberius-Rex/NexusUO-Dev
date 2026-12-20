// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Server.Crucible.Frameworks.Diagnostics
{
    //
    // The last few hundred lines the shard printed, kept in memory so the
    // /feed page can show them.
    //
    // There is no second logging channel here: this core already prints what
    // an operator needs to the console (World: Saving, Login:, Client:, the
    // Crucible frameworks' own lines and ExceptionLogging), so the feed taps
    // the console instead of asking every call site to log twice. Core.Main
    // adds ShardFeed.Writer to the MultiTextWriter it installs with
    // Console.SetOut, so every line that reaches the console also lands here.
    //
    // Nothing is written to disk and nothing survives a restart. The ring is
    // for "what just happened", not for an audit trail: Logs/Exceptions and
    // Saves/Crucible keep the records that must outlive the process.
    //
    public static class ShardFeed
    {
        public const int Capacity = 500;

        //
        // One console line, tagged by what it is about. The write happens on
        // whichever thread printed; the read happens on a Kestrel thread.
        //
        public sealed class ShardLine
        {
            public long Id { get; set; }

            public DateTime At { get; set; }

            public string Kind { get; set; }

            public string Text { get; set; }
        }

        public sealed class FeedSnapshot
        {
            public long Oldest { get; set; }

            public long Newest { get; set; }

            public int Capacity { get; set; }

            public List<ShardLine> Lines { get; set; }
        }

        private static readonly object _sync = new object();
        private static readonly Queue<ShardLine> _lines = new Queue<ShardLine>(Capacity + 1);
        private static readonly ShardFeedWriter _writer = new ShardFeedWriter();

        private static long _nextId = 1;

        //
        // The writer Core.Main hands to Console.SetOut beside the real console
        // and the file logger.
        //
        public static TextWriter Writer => _writer;

        public static void Add(string text)
        {
            if (text == null)
            {
                return;
            }

            text = text.TrimEnd('\r', '\n');

            if (text.Trim().Length == 0)
            {
                return;
            }

            string kind = KindOf(text);

            lock (_sync)
            {
                long id = _nextId++;

                _lines.Enqueue(
                    new ShardLine
                    {
                        Id = id,
                        At = DateTime.UtcNow,
                        Kind = kind,
                        Text = text
                    });

                while (_lines.Count > Capacity)
                {
                    _lines.Dequeue();
                }
            }
        }

        //
        // Lines newer than `after`, oldest first, at most `count` of them.
        // Oldest is the id of the oldest line still in the ring, so the page
        // can say when its last poll was too slow and lines were lost.
        //
        public static FeedSnapshot Snapshot(long after, int count)
        {
            if (count < 1)
            {
                count = 1;
            }

            if (count > Capacity)
            {
                count = Capacity;
            }

            var snapshot = new FeedSnapshot
            {
                Capacity = Capacity,
                Lines = new List<ShardLine>()
            };

            lock (_sync)
            {
                if (_lines.Count == 0)
                {
                    snapshot.Oldest = _nextId;
                    snapshot.Newest = _nextId - 1;

                    return snapshot;
                }

                snapshot.Oldest = _lines.Peek().Id;
                snapshot.Newest = _nextId - 1;

                //
                // Walk back from the newest and keep the last `count` lines
                // that are still new to the caller.
                //
                var kept = new List<ShardLine>();

                foreach (ShardLine line in _lines)
                {
                    if (line.Id <= after)
                    {
                        continue;
                    }

                    kept.Add(line);

                    if (kept.Count > count)
                    {
                        kept.RemoveAt(0);
                    }
                }

                snapshot.Lines = kept;
            }

            return snapshot;
        }

        //
        // The tag the page filters on. Order matters: an exception that a
        // web route printed is an exception first, because that is the line
        // a reader is looking for.
        //
        public static string KindOf(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "info";
            }

            //
            // A stack frame is indented: three spaces on .NET, a tab on the
            // older traces. The indent is required, so a line that merely
            // starts with the word "at" stays where it was.
            //
            string trimmed = text.TrimStart();
            bool indented = trimmed.Length != text.Length;

            if (text.IndexOf("Exception", StringComparison.Ordinal) >= 0 ||
                text.StartsWith("Caught Exception", StringComparison.Ordinal) ||
                (indented && trimmed.StartsWith("at ", StringComparison.Ordinal)))
            {
                return "exception";
            }

            if (text.StartsWith("[Kestrel", StringComparison.Ordinal) ||
                text.StartsWith("[GameThread]", StringComparison.Ordinal) ||
                text.StartsWith("[SpawnWebApi]", StringComparison.Ordinal) ||
                text.StartsWith("[ProtoApi]", StringComparison.Ordinal) ||
                text.StartsWith("[QuestApi]", StringComparison.Ordinal) ||
                text.StartsWith("[EventApi]", StringComparison.Ordinal))
            {
                return "web";
            }

            if (text.StartsWith("[Events", StringComparison.Ordinal) ||
                text.StartsWith("[EventEngine]", StringComparison.Ordinal))
            {
                return "event";
            }

            if (text.StartsWith("Login:", StringComparison.Ordinal) ||
                text.StartsWith("Client:", StringComparison.Ordinal) ||
                text.StartsWith("Client Type:", StringComparison.Ordinal) ||
                text.StartsWith("Connect", StringComparison.Ordinal) ||
                text.StartsWith("Disconnect", StringComparison.Ordinal))
            {
                return "connection";
            }

            if (text.StartsWith("World:", StringComparison.Ordinal) ||
                text.StartsWith("Closing Save Files", StringComparison.Ordinal) ||
                text.StartsWith("Save finished", StringComparison.Ordinal) ||
                text.StartsWith("Saving...", StringComparison.Ordinal) ||
                text.StartsWith("Snapshot", StringComparison.Ordinal) ||
                text.StartsWith("[AutoSave]", StringComparison.Ordinal))
            {
                return "world";
            }

            if (text.StartsWith("[Command]", StringComparison.Ordinal) ||
                text.StartsWith("Command:", StringComparison.Ordinal))
            {
                return "command";
            }

            return "info";
        }

    }

    //
    // The TextWriter the console is duplicated into.
    //
    // It collects characters until a newline and hands the finished line to
    // ShardFeed, so the ring holds whole lines and not the fragments of
    // Console.Write calls. One very long line (a serialised exception, a
    // packet dump) is cut rather than allowed to sit in the ring whole.
    //
    public sealed class ShardFeedWriter : TextWriter
    {
        private const int MaxLineLength = 2000;

        private readonly object _sync = new object();
        private readonly StringBuilder _pending = new StringBuilder();

        private bool _cut;

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char ch)
        {
            if (ch == '\n')
            {
                FlushLine();
                return;
            }

            lock (_sync)
            {
                if (_pending.Length >= MaxLineLength)
                {
                    _cut = true;
                    return;
                }

                _pending.Append(ch);
            }
        }

        public override void Write(string value)
        {
            if (value == null)
            {
                return;
            }

            for (int index = 0; index < value.Length; index++)
            {
                Write(value[index]);
            }
        }

        public override void WriteLine(string value)
        {
            Write(value);

            FlushLine();
        }

        private void FlushLine()
        {
            string line;
            bool cut;

            lock (_sync)
            {
                line = _pending.ToString();
                cut = _cut;

                _pending.Clear();
                _cut = false;
            }

            if (cut)
            {
                line += " [line cut]";
            }

            ShardFeed.Add(line);
        }
    }
}
