using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace StashBoard
{
	/// <summary>How an item was deleted (kept as a number in deleted.json: do not renumber).</summary>
	public enum DeletedBy { Bin = 0, TrashMode = 1, ClearTable = 2, Page = 3, Vise = 4 }

	/// <summary>One deleted item: its data as it was, and where it was deleted from.</summary>
	[Serializable]
	public class DeletedItem
	{
		public StashEntry Item;
		public int By;          // DeletedBy
		public int Set;         // the set's number then (1 = first), 0 = not from a page
		public string SetName;
		public int Page;        // the page's number then (1 = first), 0 = not from a page
		public string When;     // local time, "yyyy-MM-dd HH:mm"
		public int Slot;        // with Set 0: 0 = the AMMO slot (or not from a slot), 1 = the SIDE tab's BAG slot (since 1.4.0)

		[NonSerialized] internal Board TakenBy; // a board is loading it into a hand
		[NonSerialized] internal string BagId;  // not deleted: an item of this bag, in the BAG slot's list (Board\BagList.cs)
		[NonSerialized] internal byte[] Text;   // it as JSON (an item here does not change)
	}

	[Serializable]
	public class DeletedFile
	{
		public int Version = 1;
		public string SavedBy; // the StashBoard that saved the file (since 1.3.2, see Backups.cs)
		public List<DeletedItem> Items = new List<DeletedItem>(); // stays last: the items' text is put at the end (Deleted.Save)
	}

	/// <summary>
	/// What StashBoard deleted lately, and what it could not load in the vise (the side panel's DELETED tab), newest first, up to Max items. Kept in deleted.json next to
	/// stash.json: versions before 1.3.0 would drop it from the stash file when they save. Only data, nothing is loaded for it.
	/// Each item's text is made once; SaveFile writes the file in the background (.tmp first, the last one stays as .bak).
	/// </summary>
	internal static class Deleted
	{
		public const int Max = 300;

		public static readonly List<DeletedItem> Items = new List<DeletedItem>();
		public static int Rev; // counts changes: the boards draw the list again

		private static SaveFile _file;

		public static void Load(string path)
		{
			_file = new SaveFile(path);
			Items.Clear();
			DeletedFile f = _file.Load(json => JsonUtility.FromJson<DeletedFile>(json));
			if (f != null && f.Items != null)
				foreach (DeletedItem it in f.Items)
				{
					if (it == null || it.Item == null || string.IsNullOrEmpty(it.Item.VaultJson)) continue;
					if (it.Item.Proxies == null) it.Item.Proxies = new List<string>();
					if (it.Item.Parts == null) it.Item.Parts = new List<PartState>();
					if (Items.Count < Max) Items.Add(it);
				}
			foreach (DeletedItem it in Items) MakeText(it);
			Rev++;
			StashBoardPlugin.Log.LogInfo("Deleted items: " + Items.Count + " kept (up to " + Max + ").");
		}

		/// <summary>New ones on top (the list's first one at the very top); the oldest go.</summary>
		public static void Add(List<DeletedItem> list)
		{
			if (list == null || list.Count == 0) return;
			Items.InsertRange(0, list);
			if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
			Changed();
		}

		public static void Remove(DeletedItem it)
		{
			if (Items.Remove(it)) Changed();
		}

		/// <summary>What is left of a stack after some of it was taken out stays where it was in the list.</summary>
		public static void Replace(DeletedItem it, StashEntry rest)
		{
			int i = Items.IndexOf(it);
			if (i < 0) return;
			Items[i] = new DeletedItem { Item = rest, By = it.By, Set = it.Set, SetName = it.SetName, Page = it.Page, When = it.When, Slot = it.Slot };
			Changed();
		}

		public static void Clear()
		{
			Items.Clear();
			Changed();
		}

		private static void Changed()
		{
			Rev++;
			Save();
		}

		// ---------- the file ----------

		/// <summary>It cannot be written (now): nothing more is deleted, as it would be gone for good after a restart.</summary>
		public static bool WriteFailed { get { return _file != null && (_file.Failed || _file.NoWrite); } }

		public static void TryAgain() { Save(); }

		private static bool MakeText(DeletedItem it)
		{
			if (it.Text != null) return true;
			try
			{
				it.Text = Encoding.UTF8.GetBytes(JsonUtility.ToJson(it, false));
				return true;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Deleted items: " + it.Item.DisplayName + " could not be made into text and is not in the file: " + ex.Message);
				return false;
			}
		}

		private static void Save()
		{
			if (_file == null) return;
			_file.Poll();
			if (_file.NoWrite) return;
			List<byte[]> text = new List<byte[]>(Items.Count * 2 + 2);
			byte[] comma = { (byte)',' };
			text.Add(Encoding.UTF8.GetBytes("{\"Version\":1,\"SavedBy\":\"" + StashBoardPlugin.VersionLabel + "\",\"Items\":["));
			bool first = true;
			foreach (DeletedItem it in Items)
			{
				if (!MakeText(it)) continue;
				if (!first) text.Add(comma);
				first = false;
				text.Add(it.Text);
			}
			text.Add(Encoding.UTF8.GetBytes("]}"));
			_file.Write(text);
		}

		/// <summary>Wait (up to the time given) until the list is in the file. For quitting the game.</summary>
		public static void WaitForWrites(int ms)
		{
			if (_file != null) _file.WaitForWrites(ms);
		}
	}
}
