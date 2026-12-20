// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // Gap-closing checks for the event engine: a manual run paused on wait
    // still expires on its clock, a sequence step starts its events one at
    // a time in order and survives validation, and a spawner step takes a
    // radius and respawn delay. The live create/remove path is not run
    // here; these tests cover the timeline and the document checks.
    //
    public sealed class EventGapTests
    {
        [Fact]
        public void ManualRunWaitingOnWaitExpiresOnItsClock()
        {
            string parentId = "gap-wait-expiry-parent";
            string childId = "gap-wait-expiry-child";
            string statePath = EventEngine.StatePath;
            string previousState = File.Exists(statePath)
                ? File.ReadAllText(statePath)
                : null;

            try
            {
                DeleteTempEvents(parentId, childId);

                EventDefinition child = NewEvent(childId, 30);
                Assert.True(EventDefinitions.Save(child, out List<string> childIssues), string.Join("; ", childIssues));

                EventDefinition parent = NewEvent(parentId, 1);
                parent.Steps.Add(EventStepOf("s1", "run", childId));
                parent.Steps.Add(EventStepOf("s2", "wait", childId));

                Assert.True(EventDefinitions.Save(parent, out List<string> issues), string.Join("; ", issues));

                Assert.True(EventEngine.TryStart(parentId, out string startError), startError);
                Assert.True(EventEngine.IsRunning(parentId));
                Assert.True(EventEngine.IsRunning(childId));
                Assert.Equal(childId, EventEngine.Describe(parent).WaitingFor);

                DateTime occurrence = OccurrenceOf(parentId);

                InvokeEvaluate(parent, occurrence, occurrence.AddMinutes(2));

                Assert.False(EventEngine.IsRunning(parentId));
                Assert.False(EventEngine.IsRunning(childId));
                Assert.Equal("expired", EventEngine.Describe(parent).Outcome);
            }
            finally
            {
                StopIfRunning(parentId);
                StopIfRunning(childId);
                DeleteTempEvents(parentId, childId);
                ClearRuntime(parentId, childId);
                RestoreState(statePath, previousState);
            }
        }

        [Fact]
        public void SequenceStartsTargetsInOrderAndRemembersItsPosition()
        {
            string parentId = "gap-sequence-parent";
            string firstId = "gap-sequence-first";
            string secondId = "gap-sequence-second";
            string statePath = EventEngine.StatePath;
            string previousState = File.Exists(statePath)
                ? File.ReadAllText(statePath)
                : null;

            try
            {
                DeleteTempEvents(parentId, firstId, secondId);

                Assert.True(EventDefinitions.Save(NewEvent(firstId, 30), out _));
                Assert.True(EventDefinitions.Save(NewEvent(secondId, 30), out _));

                EventDefinition parent = NewEvent(parentId, 10);
                var sequence = new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "sequence",
                    Missed = "skip"
                };
                sequence.Events.Add(firstId);
                sequence.Events.Add(secondId);
                parent.Steps.Add(sequence);

                Assert.True(EventDefinitions.Save(parent, out List<string> issues), string.Join("; ", issues));

                Assert.True(EventEngine.TryStart(parentId, out string startError), startError);

                Assert.True(EventEngine.IsRunning(parentId));
                Assert.True(EventEngine.IsRunning(firstId));
                Assert.False(EventEngine.IsRunning(secondId));
                Assert.Equal(0, EventEngine.Describe(parent).StepsFired);
                Assert.Equal(firstId, EventEngine.Describe(parent).WaitingFor);

                Assert.True(EventEngine.TryStop(firstId, out string stopError), stopError);

                InvokeEvaluate(parent, OccurrenceOf(parentId), DateTime.UtcNow);

                Assert.True(EventEngine.IsRunning(parentId));
                Assert.True(EventEngine.IsRunning(secondId));
                Assert.Equal(1, EventEngine.Describe(parent).StepsFired);
                Assert.Equal(string.Empty, EventEngine.Describe(parent).WaitingFor);
            }
            finally
            {
                StopIfRunning(parentId);
                StopIfRunning(firstId);
                StopIfRunning(secondId);
                DeleteTempEvents(parentId, firstId, secondId);
                ClearRuntime(parentId, firstId, secondId);
                RestoreState(statePath, previousState);
            }
        }

        [Fact]
        public void SequenceNeedsAtLeastOneEvent()
        {
            EventDefinition definition = NewEvent("gap-sequence-probe", 10);
            definition.Steps.Add(
                new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "sequence",
                    Missed = "skip"
                });

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "(sequence) needs at least one event id",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SequenceRejectsItselfAndMissingTargets()
        {
            EventDefinition self = NewEvent("gap-sequence-probe", 10);
            var selfStep = new EventStep
            {
                Id = "s1",
                AtMinutes = 0,
                Kind = "sequence",
                Missed = "skip"
            };
            selfStep.Events.Add("gap-sequence-probe");
            self.Steps.Add(selfStep);

            Assert.Contains(
                EventDefinitions.Validate(self),
                issue => issue.Contains(
                    "(sequence) cannot name the event itself",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition missing = NewEvent("gap-sequence-probe", 10);
            var missingStep = new EventStep
            {
                Id = "s1",
                AtMinutes = 0,
                Kind = "sequence",
                Missed = "skip"
            };
            missingStep.Events.Add("no-such-event");
            missing.Steps.Add(missingStep);

            Assert.Contains(
                EventDefinitions.Validate(missing),
                issue => issue.Contains(
                    "not in Encyclopedia/events/",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SequenceRoundTripsAndContributesEventReferences()
        {
            EventDefinition definition = NewEvent("gap-sequence-probe", 10);
            var step = new EventStep
            {
                Id = "s1",
                AtMinutes = 0,
                Kind = "sequence",
                Missed = "skip"
            };
            step.Events.Add("top-prize-test");
            step.Events.Add("trinsic-invasion");
            definition.Steps.Add(step);

            string json = EventDefinitions.Serialize(definition);

            Assert.Contains("\"events\"", json);
            Assert.Contains("\"top-prize-test\"", json);
            Assert.Contains("\"trinsic-invasion\"", json);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-sequence-probe", id);
            Assert.NotNull(parsed);
            Assert.Equal(2, parsed.Steps[0].Events.Count);
            Assert.Equal("top-prize-test", parsed.Steps[0].Events[0]);
            Assert.Equal("trinsic-invasion", parsed.Steps[0].Events[1]);

            ContentDescriptor descriptor = EventContentSource.Describe(definition);

            Assert.NotNull(descriptor);
            Assert.Contains(
                descriptor.References,
                reference => reference.Field == "steps[1].events[1]" &&
                             reference.Id == "event:top-prize-test");
            Assert.Contains(
                descriptor.References,
                reference => reference.Field == "steps[1].events[2]" &&
                             reference.Id == "event:trinsic-invasion");
        }

        [Fact]
        public void SaveRefusesASequenceCycle()
        {
            string a = "gap-sequence-cycle-a";
            string b = "gap-sequence-cycle-b";

            try
            {
                DeleteTempEvents(a, b);

                Assert.True(EventDefinitions.Save(NewEvent(a, 10), out _));

                EventDefinition bDefinition = NewEvent(b, 10);
                bDefinition.Steps.Add(EventStepOf("s1", "run", a));

                Assert.True(EventDefinitions.Save(bDefinition, out _));

                EventDefinition aDefinition = NewEvent(a, 10);
                var sequence = new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "sequence",
                    Missed = "skip"
                };
                sequence.Events.Add(b);
                aDefinition.Steps.Add(sequence);

                Assert.False(EventDefinitions.Save(aDefinition, out List<string> issues));
                Assert.Contains(
                    issues,
                    issue => issue.Contains(
                                 "makes an event cycle",
                                 StringComparison.OrdinalIgnoreCase) &&
                             issue.Contains(a + " -> " + b + " -> " + a));
            }
            finally
            {
                DeleteTempEvents(a, b);
            }
        }

        [Fact]
        public void SpawnerRadiusAndRespawnOptionsRoundTrip()
        {
            EventDefinition definition = NewEvent("gap-spawner-options", 10);
            var step = new EventStep
            {
                Id = "s1",
                AtMinutes = 0,
                Kind = "spawner",
                Missed = "skip",
                Item = "trinsic-invader",
                Where = "1808,2781,Trammel",
                Amount = 5,
                Radius = 8,
                MinRespawnSeconds = 15,
                MaxRespawnSeconds = 45
            };
            definition.Steps.Add(step);

            Assert.DoesNotContain(
                EventDefinitions.Validate(definition),
                issue => issue.IndexOf("radius", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         issue.IndexOf("Respawn", StringComparison.OrdinalIgnoreCase) >= 0);

            string json = EventDefinitions.Serialize(definition);

            Assert.Contains("\"radius\": 8", json);
            Assert.Contains("\"minRespawnSeconds\": 15", json);
            Assert.Contains("\"maxRespawnSeconds\": 45", json);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-spawner-options", id);
            Assert.NotNull(parsed);
            Assert.Equal(8, parsed.Steps[0].Radius);
            Assert.Equal(15, parsed.Steps[0].MinRespawnSeconds);
            Assert.Equal(45, parsed.Steps[0].MaxRespawnSeconds);
        }

        [Fact]
        public void SpawnerOptionsAreValidatedAndRefusedOnOtherKinds()
        {
            EventDefinition badRadius = NewEvent("gap-spawner-options", 10);
            badRadius.Steps.Add(
                new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "spawner",
                    Missed = "skip",
                    Item = "trinsic-invader",
                    Where = "1808,2781,Trammel",
                    Amount = 5,
                    Radius = 31
                });

            Assert.Contains(
                EventDefinitions.Validate(badRadius),
                issue => issue.Contains(
                    "radius must be between 1 and 30",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition halfRespawn = NewEvent("gap-spawner-options", 10);
            halfRespawn.Steps.Add(
                new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "spawner",
                    Missed = "skip",
                    Item = "trinsic-invader",
                    Where = "1808,2781,Trammel",
                    Amount = 5,
                    MinRespawnSeconds = 15
                });

            Assert.Contains(
                EventDefinitions.Validate(halfRespawn),
                issue => issue.Contains(
                    "needs both minRespawnSeconds and maxRespawnSeconds",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition reversed = NewEvent("gap-spawner-options", 10);
            reversed.Steps.Add(
                new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "spawner",
                    Missed = "skip",
                    Item = "trinsic-invader",
                    Where = "1808,2781,Trammel",
                    Amount = 5,
                    MinRespawnSeconds = 20,
                    MaxRespawnSeconds = 10
                });

            Assert.Contains(
                EventDefinitions.Validate(reversed),
                issue => issue.Contains(
                    "5 <= minRespawnSeconds <= maxRespawnSeconds <= 3600",
                    StringComparison.OrdinalIgnoreCase));

            EventDefinition otherKind = NewEvent("gap-spawner-options", 10);
            otherKind.Steps.Add(
                new EventStep
                {
                    Id = "s1",
                    AtMinutes = 0,
                    Kind = "announce",
                    Missed = "skip",
                    Text = "hello",
                    Radius = 5
                });

            Assert.Contains(
                EventDefinitions.Validate(otherKind),
                issue => issue.Contains(
                    "only apply to spawner steps",
                    StringComparison.OrdinalIgnoreCase));
        }

        private static EventDefinition NewEvent(string id, int durationMinutes)
        {
            return new EventDefinition
            {
                Id = id,
                Name = "Gap Probe",
                DurationMinutes = durationMinutes
            };
        }

        private static EventStep EventStepOf(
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

        private static DateTime OccurrenceOf(string id)
        {
            object runtime = RuntimeFor(id);

            Assert.NotNull(runtime);

            FieldInfo field = runtime.GetType().GetField(
                "OccurrenceStartUtc",
                BindingFlags.Public | BindingFlags.Instance);

            Assert.NotNull(field);

            return (DateTime)field.GetValue(runtime);
        }

        private static void InvokeEvaluate(
            EventDefinition definition,
            DateTime occurrence,
            DateTime now)
        {
            MethodInfo evaluate = typeof(EventEngine).GetMethod(
                "Evaluate",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(evaluate);

            evaluate.Invoke(
                null,
                new object[] { definition, occurrence, true, now });
        }

        private static void StopIfRunning(string id)
        {
            if (EventEngine.IsRunning(id))
            {
                EventEngine.TryStop(id, out _);
            }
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
