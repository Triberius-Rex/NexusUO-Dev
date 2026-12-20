// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Server.Crucible
{
    //
    // The one way the web layer reaches the game world.
    //
    // The Kestrel host runs on its own threads. The world, the spawn
    // engine, the event engine and the content registries are only safe on
    // the thread that runs Core.Run(). So a request never calls into them
    // directly: it posts a function here and awaits the answer.
    //
    // Work is queued, not timed. Core.Slice drains the queue once per game
    // loop pass, with a budget, so a burst of requests cannot slow the
    // shard and a request cannot make a timer of its own.
    //
    // A hand-off that has not run within DefaultTimeoutSeconds is failed
    // rather than left to hang. A game loop that is busy saving blocks the
    // queue with it; the host's own 30 second abort is the backstop there.
    //
    public static class GameThread
    {
        public const int DefaultTimeoutSeconds = 30;

        // How much of one game loop pass the queue may take. The loop
        // targets 10 ms per pass.
        private const int DrainBudgetItems = 32;
        private const int DrainBudgetMilliseconds = 4;

        private static readonly object Sync = new object();

        private static readonly Queue<WorkItem> Pending =
            new Queue<WorkItem>();

        private static int _threadId;
        private static bool _hooked;

        //
        // What the web layer costs the game loop, so the budget below can be
        // judged with numbers. Crossings and drained items are counted from
        // both sides; the ticks are only added on the game thread.
        //
        private const int ReportIntervalMilliseconds = 60_000;

        private static long _crossings;
        private static long _drained;
        private static long _drainTicks;

        private static long _reportedAt = Environment.TickCount64;
        private static long _reportedCrossings;
        private static long _reportedDrained;
        private static long _reportedTicks;

        //
        // Runs during the shard's Initialize pass on the game thread,
        // before the Kestrel host starts (priority 2000), so the id is
        // known and the queue is drained from the first request on.
        //
        [CallPriority(-1000)]
        public static void Initialize()
        {
            lock (Sync)
            {
                _threadId = Environment.CurrentManagedThreadId;

                if (_hooked)
                {
                    return;
                }

                Core.Slice += Drain;
                _hooked = true;
            }
        }

        public static bool IsGameThread =>
            Volatile.Read(ref _threadId) == Environment.CurrentManagedThreadId;

        //
        // Runs work on the game thread and returns its result. Called on
        // the game thread, it runs inline.
        //
        // The exception is passed back to the caller rather than thrown
        // across the queue, so a handler keeps its own error reply.
        //
        public static Task<T> Run<T>(Func<T> work)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }

            if (IsGameThread)
            {
                try
                {
                    return Task.FromResult(work());
                }
                catch (Exception ex)
                {
                    return Task.FromException<T>(ex);
                }
            }

            var completion = new TaskCompletionSource<T>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            var item = new WorkItem<T>(
                work,
                completion,
                Environment.TickCount64 + DefaultTimeoutSeconds * 1000L);

            Interlocked.Increment(ref _crossings);

            lock (Sync)
            {
                Pending.Enqueue(item);
            }

            return completion.Task;
        }

        private static void Drain()
        {
            long started = Environment.TickCount64;
            long startedTicks = Stopwatch.GetTimestamp();
            int handled = 0;

            while (handled < DrainBudgetItems)
            {
                WorkItem item;

                lock (Sync)
                {
                    if (Pending.Count == 0)
                    {
                        break;
                    }

                    item = Pending.Dequeue();
                }

                handled++;

                item.Execute();

                if (Environment.TickCount64 - started >= DrainBudgetMilliseconds)
                {
                    break;
                }
            }

            if (handled > 0)
            {
                Interlocked.Add(ref _drained, handled);
                Interlocked.Add(
                    ref _drainTicks,
                    Stopwatch.GetTimestamp() - startedTicks);
            }

            Report();
        }

        //
        // One line a minute, and only for a minute that did some work, so an
        // idle shard stays quiet. The line is what says whether the web layer
        // costs the loop anything at all.
        //
        private static void Report()
        {
            long now = Environment.TickCount64;

            if (now - _reportedAt < ReportIntervalMilliseconds)
            {
                return;
            }

            _reportedAt = now;

            long crossings = Interlocked.Read(ref _crossings);
            long drained = Interlocked.Read(ref _drained);
            long ticks = Interlocked.Read(ref _drainTicks);

            long windowCrossings = crossings - _reportedCrossings;
            long windowDrained = drained - _reportedDrained;
            long windowTicks = ticks - _reportedTicks;

            _reportedCrossings = crossings;
            _reportedDrained = drained;
            _reportedTicks = ticks;

            if (windowCrossings == 0 && windowDrained == 0)
            {
                return;
            }

            double milliseconds =
                windowTicks * 1000.0 / Stopwatch.Frequency;

            string crossingsText = windowCrossings == 1
                ? "1 crossing"
                : windowCrossings + " crossings";

            string drainedText = windowDrained == 1
                ? "1 item drained"
                : windowDrained + " items drained";

            Console.WriteLine(
                "[GameThread] " + crossingsText + ", " + drainedText + ", " +
                milliseconds.ToString(
                    "0.0",
                    System.Globalization.CultureInfo.InvariantCulture) +
                " ms in the last minute.");
        }

        private abstract class WorkItem
        {
            public abstract void Execute();
        }

        private sealed class WorkItem<T> : WorkItem
        {
            private readonly Func<T> _work;
            private readonly TaskCompletionSource<T> _completion;
            private readonly long _deadline;

            public WorkItem(
                Func<T> work,
                TaskCompletionSource<T> completion,
                long deadline)
            {
                _work = work;
                _completion = completion;
                _deadline = deadline;
            }

            public override void Execute()
            {
                if (Environment.TickCount64 > _deadline)
                {
                    _completion.TrySetException(
                        new TimeoutException(
                            "The game thread did not run this request within " +
                            DefaultTimeoutSeconds + " seconds."));

                    return;
                }

                try
                {
                    _completion.TrySetResult(_work());
                }
                catch (Exception ex)
                {
                    _completion.TrySetException(ex);
                }
            }
        }
    }
}
