// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

namespace Server
{
	//
	// Unconfirmed event reward items.
	//
	// An event reward is an ordinary item in the player's pack or bank box
	// until the next successful world save makes it permanent. Until then
	// the event ledger keeps the item's serial so an interrupted delivery
	// can delete it on restart. This lock keeps the item from being moved,
	// stored, traded, equipped, merged, used or consumed in that window:
	// the item would otherwise be used up or merged away before the save
	// confirms it, and the ledger could not roll it back.
	//
	// The lock is memory only. A restart clears it and the ledger deletes
	// every item it still holds, so no lock needs to be saved.
	//
	public static class RewardHoldLock
	{
		private static readonly HashSet<int> _serials = new HashSet<int>();

		public static int Count => _serials.Count;

		public static void Lock(Item item)
		{
			if (item != null)
			{
				_serials.Add(item.Serial.Value);
			}
		}

		public static void Lock(int serial)
		{
			if (serial > 0)
			{
				_serials.Add(serial);
			}
		}

		public static void Unlock(Item item)
		{
			if (item != null)
			{
				_serials.Remove(item.Serial.Value);
			}
		}

		public static void Unlock(int serial)
		{
			if (serial > 0)
			{
				_serials.Remove(serial);
			}
		}

		public static bool IsLocked(Item item)
		{
			return item != null && _serials.Contains(item.Serial.Value);
		}

		public static bool IsLocked(int serial)
		{
			return _serials.Contains(serial);
		}

		public static void Clear()
		{
			_serials.Clear();
		}
	}
}
