// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // A stop step stops another event through the same path as an operator
    // Stop. These tests cover the document checks, the content reference and
    // the runtime refusal lines that do not need a world.
    //
    public sealed class EventStopStepTests
    {
        private static EventDefinition NewDefinition(string id)
        {
            return new EventDefinition
            {
                Id = id,
                Name = "Stop Step Probe",
                DurationMinutes = 10
            };
        }

        private static EventStep StopStep(string target)
        {
            return new EventStep
            {
                Id = "stop",
                AtMinutes = 0,
                Kind = "stop",
                Missed = "skip",
                Event = target
            };
        }

        [Fact]
        public void StopStepKindNeedsAnEvent()
        {
            EventActionKind stop = EventActionKinds.Find("stop");

            Assert.NotNull(stop);
            Assert.True(stop.NeedsEvent);
            Assert.False(stop.NeedsText);
        }

        [Fact]
        public void StopStepNeedsAnEventId()
        {
            EventDefinition definition = NewDefinition("gap-stop-probe");
            definition.Steps.Add(StopStep(string.Empty));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.StartsWith(
                    "error: step 1 (stop) needs an event id.",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void StopStepRejectsItself()
        {
            EventDefinition definition = NewDefinition("gap-stop-probe");
            definition.Steps.Add(StopStep("gap-stop-probe"));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "cannot name the event itself",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void StopStepRejectsAMissingEvent()
        {
            EventDefinition definition = NewDefinition("gap-stop-probe");
            definition.Steps.Add(StopStep("no-such-event"));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "not in Encyclopedia/events/",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void StopStepRoundTripsTheEventField()
        {
            EventDefinition definition = NewDefinition("gap-stop-probe");
            definition.Steps.Add(StopStep("top-prize-test"));

            string json = EventDefinitions.Serialize(definition);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-stop-probe", id);
            Assert.NotNull(parsed);
            Assert.Equal("top-prize-test", Assert.Single(parsed.Steps).Event);
        }

        [Fact]
        public void StopStepContributesAnEventReference()
        {
            EventDefinition definition = NewDefinition("gap-stop-container");
            definition.Steps.Add(StopStep("top-prize-test"));

            ContentDescriptor descriptor = EventContentSource.Describe(definition);

            Assert.NotNull(descriptor);

            ContentReference reference = Assert.Single(
                descriptor.References,
                item => item.Field == "steps[1].event");

            Assert.Equal("event:top-prize-test", reference.Id);
            Assert.Equal(ContentKind.Event, reference.Kind);
            Assert.True(reference.Required);
        }

        [Fact]
        public void StopStepSkipsATargetThatIsNotRunning()
        {
            var context = new EventActionContext { EventId = "gap-stop-parent" };

            string line = EventActionKinds.Find("stop").Run(
                StopStep("top-prize-test"),
                context);

            Assert.Equal(
                "event 'top-prize-test' not stopped: it is not running.",
                line);
        }

        [Fact]
        public void StopStepRefusesToStopItselfAtRuntime()
        {
            var context = new EventActionContext { EventId = "gap-stop-parent" };

            string line = EventActionKinds.Find("stop").Run(
                StopStep("gap-stop-parent"),
                context);

            Assert.Equal(
                "event 'gap-stop-parent' not stopped: it cannot stop itself.",
                line);
        }
    }
}
