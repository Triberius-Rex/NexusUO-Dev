// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // Event composition rules. The first tests start a real parent and child
    // pair in the test output folder, end the parent through Expire or Win,
    // and check that the child stops too. The cycle tests check that saving a
    // document refuses an indirect loop through event references.
    //
    public sealed class EventCompositionTests
    {
        [Theory]
        [InlineData("expired")]
        [InlineData("won")]
        public void ParentEndingStopsItsStartedChildren(string outcome)
        {
            string parentId = "gap-finish-" + outcome + "-parent";
            string childId = "gap-finish-" + outcome + "-child";

            string directory = EventDefinitions.Directory;
            Directory.CreateDirectory(directory);

            string parentFile = Path.Combine(directory, parentId + ".json");
            string childFile = Path.Combine(directory, childId + ".json");

            File.WriteAllText(
                childFile,
                "{\n" +
                "  \"kind\": \"event\",\n" +
                "  \"id\": \"" + childId + "\",\n" +
                "  \"name\": \"Finish Child Probe\",\n" +
                "  \"durationMinutes\": 30,\n" +
                "  \"enabled\": true,\n" +
                "  \"steps\": []\n" +
                "}\n");

            File.WriteAllText(
                parentFile,
                "{\n" +
                "  \"kind\": \"event\",\n" +
                "  \"id\": \"" + parentId + "\",\n" +
                "  \"name\": \"Finish Parent Probe\",\n" +
                "  \"durationMinutes\": 30,\n" +
                "  \"enabled\": true,\n" +
                "  \"steps\": [\n" +
                "    {\n" +
                "      \"id\": \"s1\",\n" +
                "      \"atMinutes\": 0,\n" +
                "      \"kind\": \"run\",\n" +
                "      \"event\": \"" + childId + "\"\n" +
                "    }\n" +
                "  ]\n" +
                "}\n");

            string statePath = EventEngine.StatePath;
            string previousState = File.Exists(statePath)
                ? File.ReadAllText(statePath)
                : null;

            try
            {
                EventDefinitions.Reload();

                Assert.True(
                    EventEngine.TryStart(parentId, out string startError),
                    startError);
                Assert.True(EventEngine.IsRunning(parentId));
                Assert.True(EventEngine.IsRunning(childId));

                EventDefinition parent = EventDefinitions.Load(parentId);
                EventDefinition child = EventDefinitions.Load(childId);

                Assert.NotNull(parent);
                Assert.NotNull(child);

                object runtime = RuntimeFor(parentId);

                Assert.NotNull(runtime);

                MethodInfo finish = typeof(EventEngine).GetMethod(
                    "Finish",
                    BindingFlags.NonPublic | BindingFlags.Static);

                Assert.NotNull(finish);
                finish.Invoke(null, new[] { parent, runtime, outcome });

                Assert.False(EventEngine.IsRunning(childId));
                Assert.Equal("stopped", EventEngine.Describe(child).Outcome);
                Assert.Equal(outcome, EventEngine.Describe(parent).Outcome);
                Assert.Empty(ChildrenOf(runtime));
            }
            finally
            {
                EventDefinitions.Delete(parentId);
                EventDefinitions.Delete(childId);
                EventDefinitions.Reload();
                ClearRuntime(parentId, childId);
                RestoreState(statePath, previousState);
            }
        }

        [Fact]
        public void SaveRefusesATwoEventRunCycle()
        {
            string a = "gap-cycle-run-a";
            string b = "gap-cycle-run-b";

            try
            {
                DeleteTempEvents(a, b);

                Assert.True(EventDefinitions.Save(NewEvent(a), out _));

                EventDefinition bDefinition = NewEvent(b);
                bDefinition.Steps.Add(EventReferenceStep("s1", "run", a));

                Assert.True(EventDefinitions.Save(bDefinition, out _));

                EventDefinition aDefinition = NewEvent(a);
                aDefinition.Steps.Add(EventReferenceStep("s1", "run", b));

                Assert.False(
                    EventDefinitions.Save(aDefinition, out List<string> issues));

                Assert.Contains(
                    issues,
                    issue => issue.Contains(
                                 "makes an event cycle",
                                 StringComparison.OrdinalIgnoreCase) &&
                             issue.Contains(a + " -> " + b + " -> " + a));

                string saved = File.ReadAllText(
                    Path.Combine(EventDefinitions.Directory, a + ".json"));

                Assert.DoesNotContain("\"event\": \"" + b + "\"", saved);
            }
            finally
            {
                DeleteTempEvents(a, b);
            }
        }

        [Fact]
        public void SaveRefusesAThreeEventRunCycle()
        {
            string a = "gap-cycle-three-a";
            string b = "gap-cycle-three-b";
            string c = "gap-cycle-three-c";

            try
            {
                DeleteTempEvents(a, b, c);

                Assert.True(EventDefinitions.Save(NewEvent(c), out _));

                EventDefinition bDefinition = NewEvent(b);
                bDefinition.Steps.Add(EventReferenceStep("s1", "run", c));

                Assert.True(EventDefinitions.Save(bDefinition, out _));

                EventDefinition aDefinition = NewEvent(a);
                aDefinition.Steps.Add(EventReferenceStep("s1", "run", b));

                Assert.True(EventDefinitions.Save(aDefinition, out _));

                EventDefinition cDefinition = NewEvent(c);
                cDefinition.Steps.Add(EventReferenceStep("s1", "run", a));

                Assert.False(
                    EventDefinitions.Save(cDefinition, out List<string> issues));

                Assert.Contains(
                    issues,
                    issue => issue.Contains(
                                 "makes an event cycle",
                                 StringComparison.OrdinalIgnoreCase) &&
                             issue.Contains(c + " -> " + a + " -> " + b + " -> " + c));

                string saved = File.ReadAllText(
                    Path.Combine(EventDefinitions.Directory, c + ".json"));

                Assert.DoesNotContain("\"event\": \"" + a + "\"", saved);
            }
            finally
            {
                DeleteTempEvents(a, b, c);
            }
        }

        [Fact]
        public void SaveRefusesAStopStepThatClosesACycle()
        {
            string a = "gap-cycle-stop-a";
            string b = "gap-cycle-stop-b";

            try
            {
                DeleteTempEvents(a, b);

                Assert.True(EventDefinitions.Save(NewEvent(b), out _));

                EventDefinition aDefinition = NewEvent(a);
                aDefinition.Steps.Add(EventReferenceStep("s1", "run", b));

                Assert.True(EventDefinitions.Save(aDefinition, out _));

                EventDefinition bDefinition = NewEvent(b);
                bDefinition.Steps.Add(EventReferenceStep("s1", "stop", a));

                Assert.False(
                    EventDefinitions.Save(bDefinition, out List<string> issues));

                Assert.Contains(
                    issues,
                    issue => issue.Contains(
                                 "step 1 (stop) makes an event cycle",
                                 StringComparison.OrdinalIgnoreCase) &&
                             issue.Contains(b + " -> " + a + " -> " + b));
            }
            finally
            {
                DeleteTempEvents(a, b);
            }
        }

        [Fact]
        public void SaveAllowsAnAcyclicRunChain()
        {
            string a = "gap-chain-a";
            string b = "gap-chain-b";
            string c = "gap-chain-c";

            try
            {
                DeleteTempEvents(a, b, c);

                Assert.True(EventDefinitions.Save(NewEvent(c), out _));

                EventDefinition bDefinition = NewEvent(b);
                bDefinition.Steps.Add(EventReferenceStep("s1", "run", c));

                Assert.True(EventDefinitions.Save(bDefinition, out _));

                EventDefinition aDefinition = NewEvent(a);
                aDefinition.Steps.Add(EventReferenceStep("s1", "run", b));

                Assert.True(EventDefinitions.Save(aDefinition, out _));
            }
            finally
            {
                DeleteTempEvents(a, b, c);
            }
        }

        [Fact]
        public void WaitStepPausesLaterStepsUntilTheTargetEnds()
        {
            string parentId = "gap-wait-parent";
            string childId = "gap-wait-child";
            string blockerId = "gap-wait-blocker";
            string statePath = EventEngine.StatePath;
            string previousState = File.Exists(statePath)
                ? File.ReadAllText(statePath)
                : null;

            try
            {
                DeleteTempEvents(parentId, childId, blockerId);

                Assert.True(EventDefinitions.Save(NewEvent(blockerId), out _));
                Assert.True(EventDefinitions.Save(NewEvent(childId), out _));

                EventDefinition parentDefinition = NewEvent(parentId);
                parentDefinition.Steps.Add(
                    EventReferenceStep("s1", "run", childId));
                parentDefinition.Steps.Add(
                    EventReferenceStep("s2", "wait", childId));
                parentDefinition.Steps.Add(
                    EventReferenceStep("s3", "stop", blockerId));

                Assert.True(
                    EventDefinitions.Save(parentDefinition, out _));

                Assert.True(
                    EventEngine.TryStart(parentId, out string startError),
                    startError);
                Assert.True(EventEngine.IsRunning(parentId));
                Assert.True(EventEngine.IsRunning(childId));

                EventDefinition parent = EventDefinitions.Load(parentId);
                EventEngine.EventStatus waiting =
                    EventEngine.Describe(parent);

                Assert.Equal(1, waiting.StepsFired);
                Assert.Equal(childId, waiting.WaitingFor);

                Assert.True(
                    EventEngine.TryStop(childId, out string stopError),
                    stopError);

                object runtime = RuntimeFor(parentId);

                Assert.NotNull(runtime);

                FieldInfo occurrenceField = runtime.GetType().GetField(
                    "OccurrenceStartUtc",
                    BindingFlags.Public | BindingFlags.Instance);
                MethodInfo evaluate = typeof(EventEngine).GetMethod(
                    "Evaluate",
                    BindingFlags.NonPublic | BindingFlags.Static);

                Assert.NotNull(occurrenceField);
                Assert.NotNull(evaluate);

                evaluate.Invoke(
                    null,
                    new object[]
                    {
                        parent,
                        (DateTime)occurrenceField.GetValue(runtime),
                        true,
                        DateTime.UtcNow
                    });

                EventEngine.EventStatus resumed =
                    EventEngine.Describe(parent);

                Assert.Equal(3, resumed.StepsFired);
                Assert.Equal(string.Empty, resumed.WaitingFor);
                Assert.True(EventEngine.IsRunning(parentId));
            }
            finally
            {
                if (EventEngine.IsRunning(parentId))
                {
                    EventEngine.TryStop(parentId, out _);
                }

                if (EventEngine.IsRunning(childId))
                {
                    EventEngine.TryStop(childId, out _);
                }

                DeleteTempEvents(parentId, childId, blockerId);
                ClearRuntime(parentId, childId, blockerId);
                RestoreState(statePath, previousState);
            }
        }

        [Fact]
        public void WaitStepRejectsSelfAndMissingTargets()
        {
            EventActionKind wait = EventActionKinds.Find("wait");

            Assert.NotNull(wait);
            Assert.True(wait.NeedsEvent);

            EventDefinition self = NewEvent("gap-wait-probe");
            self.Steps.Add(EventReferenceStep("s1", "wait", "gap-wait-probe"));

            Assert.Contains(
                EventDefinitions.Validate(self),
                issue => issue.Contains(
                    "(wait) cannot name the event itself",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition missing = NewEvent("gap-wait-probe");
            missing.Steps.Add(
                EventReferenceStep("s1", "wait", "no-such-event"));

            Assert.Contains(
                EventDefinitions.Validate(missing),
                issue => issue.Contains(
                    "not in Encyclopedia/events/",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition roundTrip = NewEvent("gap-wait-probe");
            roundTrip.Steps.Add(
                EventReferenceStep("s1", "wait", "top-prize-test"));

            EventDefinition parsed = EventDefinitions.ParseDocument(
                EventDefinitions.Serialize(roundTrip),
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-wait-probe", id);
            Assert.Equal("wait", parsed.Steps[0].Kind);
            Assert.Equal("top-prize-test", parsed.Steps[0].Event);
        }

        [Fact]
        public void HookStartRecordsItsSourceAndStops()
        {
            const string id = "gap-arrival-hook";
            string directory = EventDefinitions.Directory;

            Directory.CreateDirectory(directory);

            string file = Path.Combine(directory, id + ".json");
            string statePath = EventEngine.StatePath;
            string previousState = File.Exists(statePath)
                ? File.ReadAllText(statePath)
                : null;

            try
            {
                File.WriteAllText(
                    file,
                    "{\n" +
                    "  \"kind\": \"event\",\n" +
                    "  \"id\": \"" + id + "\",\n" +
                    "  \"name\": \"Arrival Hook Probe\",\n" +
                    "  \"durationMinutes\": 30,\n" +
                    "  \"enabled\": true,\n" +
                    "  \"steps\": []\n" +
                    "}\n");

                EventDefinitions.Reload();

                Assert.True(
                    EventEngine.TryStartFromHook(
                        "invasion 'gap-node' arrival",
                        id,
                        out string error),
                    error);

                Assert.True(EventEngine.IsRunning(id));

                Assert.Contains(
                    EventEngine.LogSnapshot(20),
                    entry => entry.EventId == id &&
                             entry.Ok &&
                             entry.Message ==
                             "started by invasion 'gap-node' arrival");

                Assert.True(EventEngine.TryStop(id, out error), error);
                Assert.False(EventEngine.IsRunning(id));
            }
            finally
            {
                if (EventEngine.IsRunning(id))
                {
                    EventEngine.TryStop(id, out _);
                }

                EventDefinitions.Delete(id);
                EventDefinitions.Reload();
                ClearRuntime(id);
                RestoreState(statePath, previousState);
            }
        }

        private static EventDefinition NewEvent(string id)
        {
            return new EventDefinition
            {
                Id = id,
                Name = "Cycle Probe",
                DurationMinutes = 10
            };
        }

        private static EventStep EventReferenceStep(
            string id,
            string kind,
            string target)
        {
            return new EventStep
            {
                Id = id,
                AtMinutes = 0,
                Kind = kind,
                Missed = "skip",
                Event = target
            };
        }

        private static void DeleteTempEvents(params string[] ids)
        {
            foreach (string id in ids)
            {
                EventDefinitions.Delete(id);
            }

            EventDefinitions.Reload();
        }

        private static object RuntimeFor(string id)
        {
            FieldInfo field = typeof(EventEngine).GetField(
                "_runtime",
                BindingFlags.NonPublic | BindingFlags.Static);

            var runtime = field?.GetValue(null) as IDictionary;

            return runtime != null && runtime.Contains(id) ? runtime[id] : null;
        }

        private static IList<string> ChildrenOf(object runtime)
        {
            FieldInfo field = runtime.GetType().GetField(
                "Children",
                BindingFlags.Public | BindingFlags.Instance);

            return Assert.IsAssignableFrom<IList<string>>(
                field?.GetValue(runtime));
        }

        private static void ClearRuntime(params string[] ids)
        {
            FieldInfo field = typeof(EventEngine).GetField(
                "_runtime",
                BindingFlags.NonPublic | BindingFlags.Static);

            if (field?.GetValue(null) is IDictionary runtime)
            {
                foreach (string id in ids)
                {
                    runtime.Remove(id);
                }
            }
        }

        private static void RestoreState(string path, string previous)
        {
            if (previous == null)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }

            File.WriteAllText(path, previous);
        }
    }
}
