// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Gumps;
using Server.Network;

namespace Server.Engines.JsonSpawner
{
    //
    // The in-game panel for one invasion node.
    //
    // Every button is an InvasionCommands call, so the gump and the
    // [Invasion command cannot drift: the gump is a view over the same
    // actions. It reopens itself after an action, which is also how the
    // route list stays current while a force is being placed.
    //
    public class InvasionGump : Gump
    {
        private readonly Mobile _from;
        private readonly string _id;

        public InvasionGump(Mobile from, string id)
            : base(60, 60)
        {
            _from = from;
            _id = id;

            Closable = true;
            Dragable = true;
            Resizable = false;

            Build();
        }

        private void Build()
        {
            JsonSpawnerEngine.Definitions.TryGetValue(_id, out SpawnDefinition definition);

            int live = 0;

            if (JsonSpawnerEngine.ActiveStates.TryGetValue(
                    _id,
                    out ActiveSpawnState state) &&
                state != null)
            {
                live = state.LiveEntities.Count;
            }

            int points = definition?.Route?.Count ?? 0;

            AddPage(0);
            AddBackground(0, 0, 470, 460, 5054);

            AddLabel(20, 16, 1152, "Invasion Spawner");
            AddLabel(20, 42, 0x3B2, $"Node: {_id}");
            AddLabel(
                20,
                64,
                0x3B2,
                $"Map: {definition?.Map?.Name ?? "-"}   " +
                $"Node: {(definition == null ? "-" : $"{definition.Location.X},{definition.Location.Y}")}");

            AddLabel(
                20,
                86,
                0x3B2,
                $"Kind: {(InvasionRoute.IsInvasion(definition) ? "invasion" : "standard")}   " +
                $"Patrol: {(definition?.RoutePatrol == true ? "on" : "off")}");

            AddLabel(
                20,
                108,
                0x3B2,
                $"Entries: {definition?.SpawnEntries?.Count ?? 0}   " +
                $"Live: {live}   Waypoints: {points}   " +
                $"Arrival: {(string.IsNullOrWhiteSpace(definition?.ArrivalEvent) ? "none" : definition.ArrivalEvent)}   " +
                $"Failure: {(string.IsNullOrWhiteSpace(definition?.FailureEvent) ? "none" : definition.FailureEvent)}");

            AddLabel(20, 136, 1152, "Route");

            int y = 158;

            if (points == 0)
            {
                AddLabel(30, y, 0x3B2, "empty - the creatures wander around the node");
                y += 18;
            }
            else
            {
                for (int i = 0; i < points && i < 6; i++)
                {
                    AddLabel(30, y, 0x3B2, $"{i + 1}. {definition.Route[i]}");
                    y += 18;
                }

                if (points > 6)
                {
                    AddLabel(30, y, 0x3B2, $"... {points - 6} more");
                }
            }

            AddButton(20, 320, 4005, 4007, 1, GumpButtonType.Reply, 0);
            AddLabel(55, 322, 0x3B2, "Start (spawn the force)");

            AddButton(260, 320, 4005, 4007, 2, GumpButtonType.Reply, 0);
            AddLabel(295, 322, 0x3B2, "Stop (despawn)");

            AddButton(20, 350, 4005, 4007, 3, GumpButtonType.Reply, 0);
            AddLabel(55, 352, 0x3B2, "Add waypoint");

            AddButton(260, 350, 4005, 4007, 4, GumpButtonType.Reply, 0);
            AddLabel(295, 352, 0x3B2, "Undo waypoint");

            AddButton(20, 380, 4005, 4007, 5, GumpButtonType.Reply, 0);
            AddLabel(55, 382, 0x3B2, "March to... (replaces the route)");

            AddButton(20, 410, 4005, 4007, 6, GumpButtonType.Reply, 0);
            AddLabel(55, 412, 0x3B2, $"Patrol: {((definition?.RoutePatrol == true) ? "on" : "off")}");

            AddButton(260, 410, 4005, 4007, 7, GumpButtonType.Reply, 0);
            AddLabel(295, 412, 0x3B2, "Spawn editor");

            AddButton(260, 380, 4005, 4007, 8, GumpButtonType.Reply, 0);
            AddLabel(295, 382, 0x3B2, "Refresh");
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender?.Mobile ?? _from;

            if (from == null || from.AccessLevel < AccessLevel.GameMaster)
            {
                return;
            }

            switch (info.ButtonID)
            {
                case 0:
                    return;

                case 1:
                    InvasionCommands.Start(from, _id);
                    break;

                case 2:
                    InvasionCommands.Stop(from, _id);
                    break;

                case 3:
                    // Targeting closes the gump; the callback keeps the id.
                    InvasionCommands.BeginPoint(from, _id);
                    return;

                case 4:
                    InvasionCommands.UndoPoint(from, _id);
                    break;

                case 5:
                    InvasionCommands.BeginMarch(from, _id);
                    return;

                case 6:
                    InvasionCommands.TogglePatrol(from, _id);
                    break;

                case 7:
                    if (JsonSpawnerEngine.Definitions.TryGetValue(
                            _id,
                            out SpawnDefinition definition))
                    {
                        from.SendGump(new JsonSpawnerControlGump(from, _id, definition));
                    }

                    return;

                case 8:
                    break;

                default:
                    return;
            }

            from.SendGump(new InvasionGump(from, _id));
        }
    }
}
