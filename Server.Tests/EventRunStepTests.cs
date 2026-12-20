// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // A run step starts another event document. These tests cover the
    // document checks, the canonical field, and the content reference that
    // protects the target event from deletion. The target ids used here are
    // the existing sample documents under Encyclopedia/events/.
    //
    public sealed class EventRunStepTests
    {
        private static EventDefinition NewDefinition(string id)
        {
            return new EventDefinition
            {
                Id = id,
                Name = "Run Step Probe",
                DurationMinutes = 10
            };
        }

        private static EventStep RunStep(string target)
        {
            return new EventStep
            {
                Id = "start",
                AtMinutes = 0,
                Kind = "run",
                Missed = "skip",
                Event = target
            };
        }

        [Fact]
        public void RunStepNeedsAnEventId()
        {
            EventDefinition definition = NewDefinition("gap-run-probe");
            definition.Steps.Add(RunStep(string.Empty));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.StartsWith(
                    "error: step 1 (run) needs an event id.",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void RunStepRejectsItself()
        {
            EventDefinition definition = NewDefinition("gap-run-probe");
            definition.Steps.Add(RunStep("gap-run-probe"));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "cannot name the event itself",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void RunStepRejectsAMissingEvent()
        {
            EventDefinition definition = NewDefinition("gap-run-probe");
            definition.Steps.Add(RunStep("no-such-event"));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "not in Encyclopedia/events/",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void RunContextTracksAChildOnce()
        {
            var context = new EventActionContext();

            context.TrackChild("Child-Event");
            context.TrackChild(" child-event ");
            context.TrackChild(string.Empty);

            Assert.Equal("child-event", Assert.Single(context.Children));
        }

        [Fact]
        public void RunStepKindNeedsAnEvent()
        {
            Assert.True(EventActionKinds.Find("run").NeedsEvent);
            Assert.False(EventActionKinds.Find("announce").NeedsEvent);
        }

        [Fact]
        public void RunStepRoundTripsTheEventField()
        {
            EventDefinition definition = NewDefinition("gap-run-probe");
            definition.Steps.Add(RunStep("top-prize-test"));

            string json = EventDefinitions.Serialize(definition);

            Assert.Contains("\"event\": \"top-prize-test\"", json);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-run-probe", id);
            Assert.NotNull(parsed);
            Assert.Equal("top-prize-test", Assert.Single(parsed.Steps).Event);
        }

        [Fact]
        public void RunStepContributesAnEventReference()
        {
            EventDefinition definition = NewDefinition("gap-container");
            definition.Steps.Add(RunStep("top-prize-test"));

            ContentDescriptor descriptor = EventContentSource.Describe(definition);

            Assert.NotNull(descriptor);

            ContentReference reference = Assert.Single(
                descriptor.References,
                item => item.Field == "steps[1].event");

            Assert.Equal("event:top-prize-test", reference.Id);
            Assert.Equal(ContentKind.Event, reference.Kind);
            Assert.True(reference.Required);
        }
    }
}
