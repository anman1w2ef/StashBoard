using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>What a bag held when a loadout was saved: the bag first, then the bags inside it (at any depth).</summary>
	[Serializable]
	public class BagCopy
	{
		public int Version = 1;
		public List<BagData> Bags = new List<BagData>();
	}

	/// <summary>
	/// Bags in saved loadouts (1.4.0-a107). A saved bag has only its guid, and what it holds is in bags.json under that guid: a loadout
	/// saved full and brought out again after a raid came with what the bag held at the end of the raid. So while the game scans what the
	/// player wears (FindAndScanObjectsInQuickbelt: its own loadouts, SafehouseProgression's loadouts and extraction) or what is on the
	/// item spawner's pad (FindAndScanObjectsOnPlinth, BagCopyPatches), each bag's flags also get a copy of what it holds (FlagKey, Base64 of BagCopy
	/// as JSON). A bag spawned with such a copy gets a new guid, and so do the bags in it: it is a bag of its own with those contents,
	/// and what the first bag holds (it may still be in the stash or a saved scene) is not touched.
	/// Not in scene saves nor on boards: those keep the bag itself, by its guid. Loadouts saved before a107 have no copy: as before.
	/// Each loadout brought out adds its contents to bags.json (BagData.Copy). A bag gets from one scene to the next only by being saved,
	/// and every save asks for its flags (GetFlagDic): one that was never asked outside such a scan is gone with its scene, and
	/// is dropped from bags.json at the next start (Prune).
	/// </summary>
	internal static class BagCopies
	{
		private const string FlagKey = "StashBoardBag";

		private static int _scanning; // a scan that puts copies in is under way

		public static void BeginScan()
		{
			if (_scanning == 0) Board.RereadBagItems(); // first: it scans items too, and those are not to get copies
			_scanning++;
		}

		public static void EndScan()
		{
			if (_scanning > 0) _scanning--;
		}

		/// <summary>BagCopyPatches: the game asks for an item's flags, to save it.</summary>
		public static void Saving(FVRPhysicalObject o, Dictionary<string, string> flags)
		{
			if (o == null || flags == null || !Bags.Any) return;
			BagDef def = Bags.DefOf(o);
			if (def == null) return;
			string guid = o.guid.ToString();
			if (_scanning == 0)
			{
				BagData b = Bags.Find(guid);
				if (b == null || !b.Copy) return;
				b.Copy = false; // saved by its guid: it can come back
				Bags.SaveSoon();
				return;
			}
			BagCopy c = new BagCopy();
			int items = 0;
			Collect(guid, def.ItemID, c, new HashSet<string>(StringComparer.Ordinal), ref items);
			string text = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonUtility.ToJson(c, false)));
			flags[FlagKey] = text;
			StashBoardPlugin.Log.LogInfo("Bags: " + def.ItemID + " is saved with what it holds: " + items + " item(s) in " + c.Bags.Count + " bag(s), " + (text.Length / 1024) + " KB.");
		}

		private static void Collect(string guid, string itemId, BagCopy into, HashSet<string> seen, ref int items)
		{
			if (!seen.Add(guid)) return;
			BagData b = Bags.Find(guid);
			BagData n = new BagData { Id = guid, ItemID = itemId };
			into.Bags.Add(n); // also an empty one: the copy's bag gets a guid of its own
			if (b == null) return;
			n.ItemID = b.ItemID;
			n.LastUsed = b.LastUsed;
			n.Entries.AddRange(b.Entries);
			if (b.Hidden != null) n.Entries.AddRange(b.Hidden);
			n.Unplaced.AddRange(b.Unplaced);
			n.AmmoSlot.AddRange(b.AmmoSlot);
			n.WinSet = b.WinSet;
			n.WinPos = b.WinPos;
			n.WinRel = b.WinRel;
			n.WinRot = b.WinRot;
			n.WinOpen = b.WinOpen;
			n.WinLocked = b.WinLocked;
			n.AmmoCaliber = b.AmmoCaliber;
			n.AmmoUseCycle = b.AmmoUseCycle;
			n.AmmoSide = b.AmmoSide;
			foreach (StashEntry e in AllOf(n))
			{
				items++;
				foreach (string inside in Bags.BagGuidsIn(e)) Collect(inside, e.ItemID, into, seen, ref items);
			}
		}

		private static IEnumerable<StashEntry> AllOf(BagData b)
		{
			foreach (StashEntry e in b.Entries) yield return e;
			foreach (StashEntry e in b.Unplaced) yield return e;
			foreach (StashEntry e in b.AmmoSlot) yield return e;
		}

		/// <summary>BagCopyPatches: an item got its saved flags. A bag with a copy: its contents are made from it, under new guids.</summary>
		public static void Loaded(FVRPhysicalObject o, Dictionary<string, string> flags)
		{
			string text;
			if (o == null || flags == null || !flags.TryGetValue(FlagKey, out text) || string.IsNullOrEmpty(text)) return;
			BagItem item = BagItem.Of(o);
			if (item == null) return;
			if (item.CopyGuid != Guid.Empty)
			{
				o.guid = item.CopyGuid; // its flags a second time: the same bag
				return;
			}
			try
			{
				BagCopy c = JsonUtility.FromJson<BagCopy>(Encoding.UTF8.GetString(Convert.FromBase64String(text)));
				if (c == null || c.Bags == null || c.Bags.Count == 0 || c.Bags[0] == null) throw new FormatException("nothing in it");
				Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.Ordinal);
				foreach (BagData b in c.Bags)
					if (b != null && !string.IsNullOrEmpty(b.Id) && !renamed.ContainsKey(b.Id)) renamed.Add(b.Id, Guid.NewGuid().ToString());
				string mine;
				if (string.IsNullOrEmpty(c.Bags[0].Id) || !renamed.TryGetValue(c.Bags[0].Id, out mine)) throw new FormatException("no guid in it");
				int items = 0;
				foreach (BagData b in c.Bags)
				{
					if (b == null || string.IsNullOrEmpty(b.Id)) continue;
					b.Id = renamed[b.Id];
					b.Copy = true;
					Bags.Tidy(b);
					foreach (StashEntry e in AllOf(b))
					{
						items++;
						e.Id = Guid.NewGuid().ToString("N"); // the first bag's items may be shown at the same time
						foreach (KeyValuePair<string, string> kv in renamed)
							if (e.VaultJson.IndexOf(kv.Key, StringComparison.Ordinal) >= 0) e.VaultJson = e.VaultJson.Replace(kv.Key, kv.Value);
					}
					Bags.AddLoaded(b);
				}
				o.guid = item.CopyGuid = new Guid(mine);
				StashBoardPlugin.Log.LogInfo("Bags: " + item.Def.ItemID + " comes with what it held when it was saved: " + items + " item(s) in " + c.Bags.Count + " bag(s).");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: what " + item.Def.ItemID + " held when it was saved could not be read (" + ex.Message + "); it has what the bag holds now.");
			}
		}

		/// <summary>
		/// At the start, when no bag is out: contents made from a loadout whose bag was never saved by its guid. Kept if the guid is
		/// in any file of the stash or in a bag that is kept (an item can move between boards without being saved again).
		/// </summary>
		public static void Prune(BagFile data, string dir)
		{
			List<BagData> gone = data.Bags.FindAll(b => b.Copy);
			if (gone.Count == 0) return;
			List<string> texts = new List<string>();
			try
			{
				foreach (string name in new[] { "stash.json", "deleted.json", "ammo.json" })
				{
					string path = Path.Combine(dir, name);
					if (File.Exists(path)) texts.Add(File.ReadAllText(path));
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: contents of old loadouts are kept this time (" + ex.Message + ").");
				return;
			}
			foreach (StashEntry e in data.SideSlot) texts.Add(e.VaultJson);
			foreach (BagData b in data.Bags)
				if (!b.Copy) foreach (StashEntry e in AllOf(b)) texts.Add(e.VaultJson);
			for (int i = 0; i < texts.Count && gone.Count > 0; i++) // texts grows: what a kept bag holds is kept too
				foreach (BagData b in gone.ToArray())
				{
					if (texts[i].IndexOf(b.Id, StringComparison.Ordinal) < 0) continue;
					b.Copy = false;
					gone.Remove(b);
					foreach (StashEntry e in AllOf(b)) texts.Add(e.VaultJson);
				}
			foreach (BagData b in gone) data.Bags.Remove(b);
			if (gone.Count > 0) StashBoardPlugin.Log.LogInfo("Bags: " + gone.Count + " bag(s) from loadouts brought out earlier are gone; what they held is dropped.");
		}
	}
}
