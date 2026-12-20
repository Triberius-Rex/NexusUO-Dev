// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Server;

namespace Server.Engines.JsonSpawner
{
    //
    // One waypoint in a named route. MapName is omitted when the point is
    // on route.MapName, so single-facet route files keep their old shape.
    //
    public sealed class SpawnRoutePoint
    {
        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string MapName { get; set; }

        [JsonIgnore]
        public Point3D Location
        {
            get => new Point3D(X, Y, Z);
            set
            {
                X = value.X;
                Y = value.Y;
                Z = value.Z;
            }
        }

        public SpawnRoutePoint()
        {
        }

        public SpawnRoutePoint(Point3D location, string mapName = null)
        {
            Location = location;
            MapName = mapName;
        }
    }

    //
    // A named, reusable route. MapName is the route's start facet; points on
    // other facets carry their own MapName. A spawn node points at the route
    // with SpawnDefinition.RouteId; the points live in Spawns/routes.json so
    // many nodes can share one route and the web editor can drag pins
    // without touching the node records.
    //
    public sealed class SpawnRoute
    {
        public string Id { get; set; }

        public string MapName { get; set; } = "Trammel";

        public List<SpawnRoutePoint> Points { get; set; } = new List<SpawnRoutePoint>();

        public string PointMapAt(int index)
        {
            if (Points == null || index < 0 || index >= Points.Count)
            {
                return MapName;
            }

            SpawnRoutePoint point = Points[index];
            string pointMap = point == null ? null : SpawnRouteStore.NormalizeMapName(point.MapName);

            return pointMap ?? MapName;
        }

        [JsonIgnore]
        public string StartMapName
        {
            get
            {
                if (Points == null || Points.Count == 0)
                {
                    return MapName;
                }

                return PointMapAt(0);
            }
        }

        public bool UsesMap(string mapName)
        {
            string normalized = SpawnRouteStore.NormalizeMapName(mapName);

            if (normalized == null)
            {
                return false;
            }

            if (String.Equals(MapName, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (Points == null)
            {
                return false;
            }

            for (int i = 0; i < Points.Count; i++)
            {
                if (String.Equals(
                        PointMapAt(i),
                        normalized,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public List<string> MapNames()
        {
            var maps = new List<string>();

            if (!String.IsNullOrWhiteSpace(MapName))
            {
                maps.Add(MapName);
            }

            if (Points != null)
            {
                for (int i = 0; i < Points.Count; i++)
                {
                    string map = PointMapAt(i);

                    if (!String.IsNullOrWhiteSpace(map) &&
                        !maps.Contains(map, StringComparer.OrdinalIgnoreCase))
                    {
                        maps.Add(map);
                    }
                }
            }

            return maps;
        }
    }

    public static class SpawnRouteStore
    {
        public const int MaxPoints = 1000;

        private static readonly Regex IdPattern = new Regex(
            "^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$",
            RegexOptions.Compiled);

        private static readonly JsonSerializerOptions ReadOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

        private static readonly JsonSerializerOptions WriteOptions =
            new JsonSerializerOptions
            {
                WriteIndented = true
            };

        internal static readonly Dictionary<string, SpawnRoute> Routes =
            new Dictionary<string, SpawnRoute>(StringComparer.OrdinalIgnoreCase);

        public static string RoutePath =>
            Path.Combine(Core.BaseDirectory ?? ".", "Spawns", "routes.json");

        public static bool IsValidId(string id)
        {
            return !String.IsNullOrWhiteSpace(id) && IdPattern.IsMatch(id.Trim());
        }

        public static string NormalizeMapName(string name)
        {
            switch ((name ?? String.Empty).Trim().ToLowerInvariant())
            {
                case "trammel":
                    return "Trammel";

                case "felucca":
                    return "Felucca";

                case "ilshenar":
                    return "Ilshenar";

                case "malas":
                    return "Malas";

                case "tokuno":
                case "tokuno islands":
                    return "Tokuno";

                case "termur":
                case "ter mur":
                    return "TerMur";

                default:
                    return null;
            }
        }

        public static void Load()
        {
            Routes.Clear();

            string path = RoutePath;

            if (!File.Exists(path))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                List<SpawnRoute> loaded =
                    JsonSerializer.Deserialize<List<SpawnRoute>>(json, ReadOptions);

                if (loaded == null)
                {
                    return;
                }

                foreach (SpawnRoute route in loaded)
                {
                    if (route == null || !IsValidId(route.Id))
                    {
                        Console.WriteLine(
                            "[SpawnRoute] Skipped a route with an invalid id.");

                        continue;
                    }

                    string mapName = NormalizeMapName(route.MapName);

                    if (mapName == null)
                    {
                        Console.WriteLine(
                            $"[SpawnRoute] Skipped route '{route.Id}': unknown map '{route.MapName}'.");

                        continue;
                    }

                    route.Id = route.Id.Trim();
                    route.MapName = mapName;
                    route.Points = route.Points ?? new List<SpawnRoutePoint>();

                    bool valid = true;
                    var points = new List<SpawnRoutePoint>(route.Points.Count);

                    for (int i = 0; i < route.Points.Count; i++)
                    {
                        SpawnRoutePoint point = route.Points[i];

                        if (point == null)
                        {
                            continue;
                        }

                        if (!String.IsNullOrWhiteSpace(point.MapName))
                        {
                            string pointMap = NormalizeMapName(point.MapName);

                            if (pointMap == null)
                            {
                                Console.WriteLine(
                                    $"[SpawnRoute] Skipped route '{route.Id}': unknown map '{point.MapName}' at pin {i + 1}.");

                                valid = false;
                                break;
                            }

                            point.MapName =
                                String.Equals(
                                    pointMap,
                                    route.MapName,
                                    StringComparison.OrdinalIgnoreCase)
                                    ? null
                                    : pointMap;
                        }
                        else
                        {
                            point.MapName = null;
                        }

                        points.Add(point);
                    }

                    if (!valid)
                    {
                        continue;
                    }

                    route.Points = points;

                    if (route.Points.Count > 0 &&
                        !String.Equals(
                            route.PointMapAt(0),
                            route.MapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine(
                            $"[SpawnRoute] Skipped route '{route.Id}': pin 1 must be on start map {route.MapName}.");

                        continue;
                    }

                    Routes[route.Id] = route;
                }

                if (Routes.Count > 0)
                {
                    Console.WriteLine(
                        $"[SpawnRoute] Loaded {Routes.Count} route(s).");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[SpawnRoute] Failed to load routes: {ex.Message}");
            }
        }

        public static bool Save()
        {
            string path = RoutePath;

            try
            {
                string directory = Path.GetDirectoryName(path);

                if (!String.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                List<SpawnRoute> ordered = Routes.Values
                    .Where(route => route != null && IsValidId(route.Id))
                    .OrderBy(route => route.Id, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string json = JsonSerializer.Serialize(ordered, WriteOptions);
                string temp = path + ".tmp";

                File.WriteAllText(temp, json + Environment.NewLine);
                File.Move(temp, path, true);

                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[SpawnRoute] Failed to save routes: {ex.Message}");

                return false;
            }
        }

        public static bool TryGet(string id, out SpawnRoute route)
        {
            route = null;

            if (String.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            return Routes.TryGetValue(id.Trim(), out route);
        }

        public static void Put(SpawnRoute route)
        {
            if (route == null || !IsValidId(route.Id))
            {
                return;
            }

            route.Id = route.Id.Trim();
            Routes[route.Id] = route;
        }

        public static bool Remove(string id)
        {
            if (String.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            return Routes.Remove(id.Trim());
        }

        public static IEnumerable<SpawnRoute> All()
        {
            return Routes.Values
                .Where(route => route != null)
                .OrderBy(route => route.Id, StringComparer.OrdinalIgnoreCase);
        }

        public static IEnumerable<SpawnRoute> ForMap(string mapName)
        {
            return Routes.Values
                .Where(route => route != null && route.UsesMap(mapName))
                .OrderBy(route => route.Id, StringComparer.OrdinalIgnoreCase);
        }

        public static string StoredMapName(string routeMapName, string pointMapName)
        {
            string routeMap = NormalizeMapName(routeMapName);
            string pointMap = NormalizeMapName(pointMapName);

            if (pointMap == null)
            {
                return null;
            }

            return String.Equals(pointMap, routeMap, StringComparison.OrdinalIgnoreCase)
                ? null
                : pointMap;
        }

        //
        // Apply one pin change to a route whose points may live on different
        // facets. The route's start map stays pin 1: an edit that would leave
        // pin 1 on another facet is refused instead of silently changing the
        // map that nodes use to start the route.
        //
        public static bool TryEditRoutePoint(
            SpawnRoute route,
            string action,
            int index,
            Point3D point,
            string mapName,
            out string error)
        {
            error = null;

            if (route == null)
            {
                error = "Route not found.";
                return false;
            }

            string pointMap = NormalizeMapName(mapName);

            if (pointMap == null)
            {
                error = $"Unknown map '{mapName}'.";
                return false;
            }

            route.Points = route.Points ?? new List<SpawnRoutePoint>();

            switch ((action ?? String.Empty).Trim().ToLowerInvariant())
            {
                case "append":
                    if (route.Points.Count >= MaxPoints)
                    {
                        error = $"A route can hold at most {MaxPoints} points.";
                        return false;
                    }

                    if (route.Points.Count == 0 &&
                        !String.Equals(
                            pointMap,
                            route.MapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Pin 1 must be on start map {route.MapName}.";
                        return false;
                    }

                    route.Points.Add(
                        new SpawnRoutePoint(
                            point,
                            StoredMapName(route.MapName, pointMap)));
                    return true;

                case "move":
                    if (index < 0 || index >= route.Points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    if (!String.Equals(
                            route.PointMapAt(index),
                            pointMap,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Pin {index + 1} is on {route.PointMapAt(index)}, not {pointMap}.";
                        return false;
                    }

                    route.Points[index].Location = point;
                    route.Points[index].MapName =
                        StoredMapName(route.MapName, pointMap);
                    return true;

                case "insert":
                    if (route.Points.Count >= MaxPoints)
                    {
                        error = $"A route can hold at most {MaxPoints} points.";
                        return false;
                    }

                    if (index < 0 || index > route.Points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    if (index == 0 &&
                        !String.Equals(
                            pointMap,
                            route.MapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Pin 1 must be on start map {route.MapName}.";
                        return false;
                    }

                    route.Points.Insert(
                        index,
                        new SpawnRoutePoint(
                            point,
                            StoredMapName(route.MapName, pointMap)));
                    return true;

                case "delete":
                    if (route.Points.Count <= 1)
                    {
                        error = "A route must keep at least one pin. Delete the route instead.";
                        return false;
                    }

                    if (index < 0 || index >= route.Points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    if (index == 0 &&
                        !String.Equals(
                            route.PointMapAt(1),
                            route.MapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Route must keep a pin on start map {route.MapName} as pin 1.";
                        return false;
                    }

                    route.Points.RemoveAt(index);
                    return true;

                default:
                    error = "Unknown route point action.";
                    return false;
            }
        }

        //
        // Apply one pin change to a point list with no facet tags. Kept for
        // the pure point editor tests and callers that only need coordinates.
        //
        public static bool TryEditPoint(
            List<Point3D> points,
            string action,
            int index,
            Point3D point,
            out string error)
        {
            error = null;

            if (points == null)
            {
                error = "Route has no point list.";
                return false;
            }

            switch ((action ?? String.Empty).Trim().ToLowerInvariant())
            {
                case "append":
                    if (points.Count >= MaxPoints)
                    {
                        error = $"A route can hold at most {MaxPoints} points.";
                        return false;
                    }

                    points.Add(point);
                    return true;

                case "move":
                    if (index < 0 || index >= points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    points[index] = point;
                    return true;

                case "insert":
                    if (points.Count >= MaxPoints)
                    {
                        error = $"A route can hold at most {MaxPoints} points.";
                        return false;
                    }

                    if (index < 0 || index > points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    points.Insert(index, point);
                    return true;

                case "delete":
                    if (points.Count <= 1)
                    {
                        error = "A route must keep at least one pin. Delete the route instead.";
                        return false;
                    }

                    if (index < 0 || index >= points.Count)
                    {
                        error = "Pin index is out of range.";
                        return false;
                    }

                    points.RemoveAt(index);
                    return true;

                default:
                    error = "Unknown route point action.";
                    return false;
            }
        }
    }
}
