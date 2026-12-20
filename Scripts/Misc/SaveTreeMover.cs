// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

namespace Server.Misc
{
    //
    // The per-child fallback for a Saves/ move that the container refuses.
    //
    // When Directory.Move(Saves, Saves-Pending) is denied, AutoSave moves the
    // children one at a time and copies only a child that refuses as well. This
    // class keeps that loop and its rollback separate from AutoSave, because
    // touching AutoSave starts its save timer and the refusal paths could not
    // be tested. The caller supplies the real move and copy calls; a test
    // supplies calls that refuse or throw on purpose.
    //
    public static class SaveTreeMover
    {
        //
        // Moves every child of source into pending. A child whose move throws
        // IOException or UnauthorizedAccessException is copied instead and the
        // live child stays where it is. moved is called with each child that
        // actually moved. If any other failure happens, every child already
        // moved is put back into source before the exception leaves this call.
        //
        public static List<string> MoveChildren(
            string source,
            string pending,
            Func<string, string[]> entries,
            Func<string, bool> isDirectory,
            Action<string, string> moveDirectory,
            Action<string, string> moveFile,
            Action<string, string> copyDirectory,
            Action<string, string> copyFile,
            Action<string, Exception> copyFallback,
            Action<Exception> logRollbackError,
            Action<string> moved)
        {
            var movedChildren = new List<KeyValuePair<string, bool>>();

            try
            {
                foreach (string child in entries(source))
                {
                    string name = Path.GetFileName(child);
                    string target = Path.Combine(pending, name);
                    bool directory = isDirectory(child);

                    try
                    {
                        if (directory)
                        {
                            moveDirectory(child, target);
                        }
                        else
                        {
                            moveFile(child, target);
                        }

                        movedChildren.Add(new KeyValuePair<string, bool>(name, directory));
                    }
                    catch (Exception childError) when (
                        childError is IOException || childError is UnauthorizedAccessException)
                    {
                        if (copyFallback != null)
                        {
                            copyFallback(name, childError);
                        }

                        if (directory)
                        {
                            copyDirectory(child, target);
                        }
                        else
                        {
                            copyFile(child, target);
                        }
                    }
                }
            }
            catch
            {
                //
                // Put back what already moved, so Saves/ is whole again. The
                // caller drops the partial pending folder: a folder holding
                // some of the save must not be promoted as though it were all
                // of it. Nothing is deleted that Saves/ does not have.
                //
                for (int i = movedChildren.Count - 1; i >= 0; --i)
                {
                    string name = movedChildren[i].Key;
                    bool directory = movedChildren[i].Value;

                    try
                    {
                        string from = Path.Combine(pending, name);
                        string to = Path.Combine(source, name);

                        if (directory)
                        {
                            moveDirectory(from, to);
                        }
                        else
                        {
                            moveFile(from, to);
                        }
                    }
                    catch (Exception restore)
                    {
                        if (logRollbackError != null)
                        {
                            logRollbackError(restore);
                        }
                    }
                }

                throw;
            }

            var names = new List<string>(movedChildren.Count);

            for (int i = 0; i < movedChildren.Count; ++i)
            {
                names.Add(movedChildren[i].Key);

                if (moved != null)
                {
                    moved(movedChildren[i].Key);
                }
            }

            return names;
        }
    }
}
