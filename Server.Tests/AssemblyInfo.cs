// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Xunit;

//
// The account tests change AccountHandler.ProtectPasswords, and the throttle
// keeps its counts in static state. Both are process wide, so the tests run
// one at a time.
//
[assembly: CollectionBehavior(DisableTestParallelization = true)]
