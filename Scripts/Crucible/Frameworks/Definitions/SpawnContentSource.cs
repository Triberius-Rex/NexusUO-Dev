// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Server.Crucible.Definitions;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Content
{
    //
    // Contributes spawn nodes from Spawns/all_spawns.json.
    //
    // A spawn node is content in its own right: it has an id, it depends
    // on the templates it places, and deleting a template can be reported
    // against the spawns that still name it. The spawn engine keeps
    // owning placement and respawn; this only indexes the nodes it owns.
    //
    // The live refresh methods exist because the web editor and the gumps
    // change the engine's in-memory Definitions without rewriting a file
    // the registry could re-read cheaply.
    //
    public sealed class SpawnContentSource : IContentSource
    {
        public string Name
        {
            get { return "spawns"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            string path = Path.Combine(
                Core.BaseDirectory,
                "Spawns/all_spawns.json");

            if (!File.Exists(path))
            {
                return;
            }

            try
            {
                List<SpawnDefinition> definitions =
                    JsonSerializer.Deserialize<List<SpawnDefinition>>(
                        File.ReadAllText(path));

                if (definitions == null)
                {
                    return;
                }

                foreach (SpawnDefinition definition in definitions)
                {
                    registry.Add(Describe(definition));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[ContentRegistry] Could not read spawn database: " +
                    $"{ex.Message}");
            }
        }

        //
        // One node was created or edited in the running engine.
        //
        public static void Refresh(SpawnDefinition definition)
        {
            ContentDescriptor descriptor = Describe(definition);

            if (descriptor != null)
            {
                ContentRegistry.Current.Upsert(descriptor);
            }
        }

        //
        // One node was deleted from the running engine.
        //
        public static void Remove(string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                ContentRegistry.Current.Remove("spawn:" + id);
            }
        }

        //
        // The engine replaced its whole definition set (JsonReload,
        // BuildWorld). Mirror the in-memory set instead of re-reading the
        // file the engine has just parsed.
        //
        public static void RefreshAll()
        {
            ContentRegistry registry = ContentRegistry.Current;

            registry.RemoveOrigin("spawn");

            foreach (SpawnDefinition definition in
                     JsonSpawnerEngine.Definitions.Values)
            {
                registry.Add(Describe(definition));
            }

            registry.RebuildGraph();
        }

        internal static ContentDescriptor Describe(SpawnDefinition definition)
        {
            if (definition == null ||
                string.IsNullOrWhiteSpace(definition.Id))
            {
                return null;
            }

            var descriptor = new ContentDescriptor
            {
                Id = "spawn:" + definition.Id,
                Kind = ContentKind.Spawn,
                Name = definition.Id,
                Origin = "spawn"
            };

            if (!string.IsNullOrWhiteSpace(definition.ArrivalEvent))
            {
                descriptor.References.Add(
                    new ContentReference(
                        EventContentSource.Prefix + definition.ArrivalEvent.Trim(),
                        ContentKind.Event,
                        "ArrivalEvent",
                        true));
            }

            if (!string.IsNullOrWhiteSpace(definition.FailureEvent))
            {
                descriptor.References.Add(
                    new ContentReference(
                        EventContentSource.Prefix + definition.FailureEvent.Trim(),
                        ContentKind.Event,
                        "FailureEvent",
                        true));
            }

            if (definition.SpawnEntries == null)
            {
                return descriptor;
            }

            foreach (SpawnEntry entry in definition.SpawnEntries)
            {
                if (entry == null ||
                    string.IsNullOrWhiteSpace(entry.TemplateName))
                {
                    continue;
                }

                descriptor.References.Add(
                    new ContentReference(
                        entry.TemplateName,
                        ContentKind.Unknown,
                        "SpawnEntries.TemplateName",
                        true));
            }

            return descriptor;
        }
    }
}
