// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // A fail step is the timeline's failure condition. These tests cover the
    // kind fields, optional text validation, round trip and the flag that
    // tells the engine to finish the run as failed.
    //
    public sealed class EventFailStepTests
    {
        private static EventDefinition NewDefinition()
        {
            return new EventDefinition
            {
                Id = "gap-fail-probe",
                Name = "Fail Step Probe",
                DurationMinutes = 10
            };
        }

        private static EventStep FailStep(string text)
        {
            return new EventStep
            {
                Id = "fail",
                AtMinutes = 0,
                Kind = "fail",
                Missed = "skip",
                Text = text
            };
        }

        [Fact]
        public void FailStepKindTakesOptionalText()
        {
            EventActionKind fail = EventActionKinds.Find("fail");

            Assert.NotNull(fail);
            Assert.False(fail.NeedsText);
            Assert.True(fail.OptionalText);
            Assert.False(EventActionKinds.Find("announce").OptionalText);
        }

        [Fact]
        public void FailStepTextIsOptional()
        {
            EventDefinition definition = NewDefinition();
            definition.Steps.Add(FailStep(string.Empty));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.DoesNotContain(
                issues,
                issue => issue.Contains("(fail)", System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void FailStepRejectsTextOverTheLimit()
        {
            EventDefinition definition = NewDefinition();
            definition.Steps.Add(FailStep(new string('x', 1001)));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.StartsWith(
                    "error: step 1 text is longer than 1000 characters.",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void FailStepRoundTripsOptionalText()
        {
            EventDefinition definition = NewDefinition();
            definition.Steps.Add(FailStep("The gate is lost."));

            string json = EventDefinitions.Serialize(definition);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-fail-probe", id);
            Assert.NotNull(parsed);

            EventStep step = Assert.Single(parsed.Steps);
            Assert.Equal("fail", step.Kind);
            Assert.Equal("The gate is lost.", step.Text);
        }

        [Fact]
        public void FailStepRequestsFailureWithoutText()
        {
            var context = new EventActionContext();

            string line = EventActionKinds.Find("fail").Run(
                FailStep(string.Empty),
                context);

            Assert.True(context.FailureRequested);
            Assert.Equal("failed", line);
        }
    }
}
