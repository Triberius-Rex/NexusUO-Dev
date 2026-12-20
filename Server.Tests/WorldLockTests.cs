// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Diagnostics;
using System.IO;

using Xunit;

namespace Server.Tests
{
    //
    // A lock file now records when its writer process started, so a recycled
    // process id is not taken for the shard that wrote the lock. The test runs
    // against the test output directory (Core.BaseDirectory), never the shard
    // root.
    //
    public class WorldLockTests
    {
        [Fact]
        public void ProcessStartTimeSeparatesRecycledIdFromLiveShard()
        {
            DateTime started;

            using (Process current = Process.GetCurrentProcess())
            {
                started = current.StartTime.ToUniversalTime();
            }

            Assert.True(WorldLock.IsLiveShard(Environment.ProcessId, started));

            // An older lock file with no processStarted line still uses the id.
            Assert.True(WorldLock.IsLiveShard(Environment.ProcessId, null));

            // Same id, a start time two hours off: a different process now
            // holds that id, not the shard that wrote the lock.
            Assert.False(WorldLock.IsLiveShard(Environment.ProcessId, started.AddHours(-2)));

            // A pid with no process at all.
            Assert.False(WorldLock.IsLiveShard(Int32.MaxValue - 7, null));
        }

        [Fact]
        public void AcquireWritesProcessStartedAndTakesOverADeadLock()
        {
            string path = WorldLock.LockPath;

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                File.WriteAllText(
                    path,
                    "pid=2147483646\nhost=ghost\nstarted=2020-01-01T00:00:00Z\n");

                WorldLock guard = WorldLock.Acquire();

                Assert.NotNull(guard);

                try
                {
                    string text = File.ReadAllText(path);

                    Assert.Contains("pid=" + Environment.ProcessId, text);
                    Assert.Contains("processStarted=", text);
                }
                finally
                {
                    guard.Dispose();
                }

                Assert.False(File.Exists(path));
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
