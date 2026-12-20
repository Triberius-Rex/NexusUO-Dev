// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Commands;

namespace Server.Crucible.Frameworks.Events
{
    //
    // In-game entry points for the event system.
    //
    // The WebUX editor is the authoring surface; these commands are the
    // operator surface, so a run can be started or stopped from inside the
    // client when the browser is not at hand. Both go through the same
    // EventEngine the editor calls.
    //
    public static class EventCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "Events",
                AccessLevel.Seer,
                Events_OnCommand);
        }

        [Usage("Events <list|status|start|stop|reload> [id] [force]")]
        [Description(
            "Lists event documents, shows one run, or starts and stops an " +
            "event by id. Start ignores the document's schedule and begins " +
            "the timeline now. Start refuses while the document has validation " +
            "errors, because it was valid when it was saved but may have lost a " +
            "definition, region or class since; add 'force' to start anyway.")]
        private static void Events_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            string action = e.Length > 0
                ? e.GetString(0).Trim().ToLowerInvariant()
                : "list";

            string id = e.Length > 1
                ? e.GetString(1).Trim().ToLowerInvariant()
                : string.Empty;

            switch (action)
            {
                case "list":
                {
                    List<EventDefinition> definitions = EventDefinitions.All();

                    if (definitions.Count == 0)
                    {
                        from.SendMessage(
                            33,
                            "No event documents in Encyclopedia/events/.");
                        return;
                    }

                    foreach (EventEngine.EventStatus status in EventEngine.DescribeAll())
                    {
                        from.SendMessage(
                            status.Phase == "running" ? 0x40 : 0x35,
                            $"{status.Id} - {status.Name} [{status.Phase}] " +
                            $"{status.DurationMinutes}m, {status.StepCount} step(s)");
                    }

                    return;
                }

                case "status":
                {
                    if (!RequireId(from, id))
                    {
                        return;
                    }

                    EventDefinition definition = EventDefinitions.Load(id);

                    if (definition == null)
                    {
                        from.SendMessage(33, $"No event document named '{id}'.");
                        return;
                    }

                    EventEngine.EventStatus status = EventEngine.Describe(definition);

                    from.SendMessage(0x35, $"{status.Id} - {status.Name}");
                    from.SendMessage(0x35, $"phase: {status.Phase}");
                    from.SendMessage(
                        0x35,
                        $"steps fired: {status.StepsFired}/{status.StepCount}");

                    if (!string.IsNullOrEmpty(status.Outcome))
                    {
                        from.SendMessage(0x35, $"outcome: {status.Outcome}");
                    }

                    if (!string.IsNullOrEmpty(status.WaitingFor))
                    {
                        from.SendMessage(0x35, $"waiting for: {status.WaitingFor}");
                    }

                    from.SendMessage(
                        0x35,
                        status.Participants.Count == 0
                            ? "participants: none"
                            : $"participants: {status.Participants.Count} - " +
                              string.Join(", ", status.Participants));

                    foreach (EventEngine.EventObjectiveStatus objective in status.Objectives)
                    {
                        from.SendMessage(
                            objective.Complete ? 0x40 : 0x35,
                            $"objective: {objective.Progress}/{objective.Amount} " +
                            objective.Name);
                    }

                    foreach (EventEngine.EventParticipantStatus participant in status.ParticipantProgress)
                    {
                        string progress = participant.Progress.Count == 0
                            ? "none"
                            : string.Join(", ", participant.Progress);

                        from.SendMessage(
                            0x35,
                            $"player: {participant.Name} - objectives [{progress}], " +
                            $"turn-ins {participant.TurnIns} " +
                            $"({participant.TurnInPoints} points)");
                    }

                    if (!string.IsNullOrEmpty(status.NextStartUtc))
                    {
                        from.SendMessage(0x35, $"next start: {status.NextStartUtc}");
                    }

                    foreach (string issue in EventDefinitions.Validate(definition))
                    {
                        from.SendMessage(
                            issue.StartsWith("error:", StringComparison.OrdinalIgnoreCase)
                                ? 33
                                : 0x35,
                            issue);
                    }

                    return;
                }

                case "start":
                {
                    if (!RequireId(from, id))
                    {
                        return;
                    }

                    bool force = e.Length > 2 &&
                        string.Equals(
                            e.GetString(2).Trim(),
                            "force",
                            StringComparison.OrdinalIgnoreCase);

                    if (EventEngine.TryStart(id, force, out string error))
                    {
                        from.SendMessage(
                            force ? 33 : 0x40,
                            force
                                ? $"Started '{id}' anyway, past validation errors."
                                : $"Started '{id}'.");
                    }
                    else
                    {
                        from.SendMessage(33, error);
                    }

                    return;
                }

                case "stop":
                {
                    if (!RequireId(from, id))
                    {
                        return;
                    }

                    if (EventEngine.TryStop(id, out string error))
                    {
                        from.SendMessage(0x40, $"Stopped '{id}'.");
                    }
                    else
                    {
                        from.SendMessage(33, error);
                    }

                    return;
                }

                case "reload":
                {
                    EventDefinitions.Reload();

                    from.SendMessage(
                        0x40,
                        $"Reloaded {EventDefinitions.All().Count} event document(s).");

                    return;
                }

                default:
                {
                    from.SendMessage(
                        33,
                        "Usage: [Events <list|status|start|stop|reload> [id] " +
                        "[force]");
                    return;
                }
            }
        }

        private static bool RequireId(Mobile from, string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                return true;
            }

            from.SendMessage(33, "An event id is required.");
            return false;
        }
    }
}
