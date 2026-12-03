using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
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

		[NonSerialized] internal Board TakenBy; // a board is loading it into a hand
		[NonSerialized] internal byte[] Text;   // it as JSON (an item here does not change)
	}

	[Serializable]
	public class DeletedFile
	{
		public int Version = 1;
		public List<DeletedItem> Items = new List<DeletedItem>(); // stays last: the items' text is put at the end (Deleted.Save)
	}

	/// <summary>
	/// What StashBoard deleted lately, and what it could not load in the vise (the side panel's DELETED tab), newest first, up to Max items. Kept in deleted.json next to
	/// stash.json: versions before 1.3.0 would drop it from the stash file when they save. Only data, nothing is loaded for it.
	/// Each item's text is made once; a background thread writes the file (.tmp first, the last one stays as .bak).
	/// </summary>
	internal static class Deleted
	{
		public const int Max = 300;

		public static readonly List<DeletedItem> Items = new List<DeletedItem>();
		public static int Rev; // counts changes: the boards draw the list again

		private static string _path;
		private static bool _noWrite; // the file is there but could neither be read nor moved aside: it is left alone

		public static void Load(string path)
		{
			_path = path;
			Items.Clear();
			DeletedFile f = TryRead(path);
			if (f == null && !File.Exists(path))
			{
				// the game stopped between removing the old file and putting the new one in place
				f = TryRead(path + ".tmp") ?? TryRead(path + ".bak");
			}
			else if (f == null)
			{
				string corrupt = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
				try
				{
					File.Move(path, corrupt);
					StashBoardPlugin.Log.LogError("deleted.json could not be read. It was moved to " + corrupt);
					f = TryRead(path + ".bak");
				}
				catch (Exception ex)
				{
					_noWrite = true;
					StashBoardPlugin.Log.LogError("deleted.json could not be read or moved; deleted items are not kept after this session: " + ex.Message);
				}
			}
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

		private static DeletedFile TryRead(string path)
		{
			try
			{
				if (!File.Exists(path)) return null;
				string json = File.ReadAllText(path);
				return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<DeletedFile>(json);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Failed to read " + path + ": " + ex.Message);
				return null;
			}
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
			Items[i] = new DeletedItem { Item = rest, By = it.By, Set = it.Set, SetName = it.SetName, Page = it.Page, When = it.When };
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

		private static readonly object _writeLock = new object();
		private static List<byte[]> _pending;
		private static bool _writerBusy;
		private static volatile string _writeError;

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
			PollWrites();
			if (_path == null || _noWrite) return;
			List<byte[]> text = new List<byte[]>(Items.Count * 2 + 2);
			byte[] comma = { (byte)',' };
			text.Add(Encoding.UTF8.GetBytes("{\"Version\":1,\"Items\":["));
			bool first = true;
			foreach (DeletedItem it in Items)
			{
				if (!MakeText(it)) continue;
				if (!first) text.Add(comma);
				first = false;
				text.Add(it.Text);
			}
			text.Add(Encoding.UTF8.GetBytes("]}"));
			lock (_writeLock)
			{
				_pending = text; // a newer one replaces one not written yet
				if (_writerBusy) return;
				_writerBusy = true;
				ThreadPool.QueueUserWorkItem(WriteLoop);
			}
		}

		private static void WriteLoop(object state)
		{
			while (true)
			{
				List<byte[]> text;
				lock (_writeLock)
				{
					text = _pending;
					_pending = null;
					if (text == null)
					{
						_writerBusy = false;
						Monitor.PulseAll(_writeLock);
						return;
					}
				}
				try
				{
					string tmp = _path + ".tmp";
					using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read, 65536))
						foreach (byte[] b in text) fs.Write(b, 0, b.Length);
					if (File.Exists(_path))
					{
						File.Copy(_path, _path + ".bak", true);
						File.Delete(_path);
					}
					File.Move(tmp, _path);
				}
				catch (Exception ex) { _writeError = ex.ToString(); }
			}
		}

		/// <summary>Main thread: report a failed write in the log (the thread does not log itself).</summary>
		private static void PollWrites()
		{
			string err = _writeError;
			if (err == null) return;
			_writeError = null;
			StashBoardPlugin.Log.LogError("Failed to save deleted.json: " + err);
		}

		/// <summary>Wait (up to the time given) until the list is in the file. For quitting the game.</summary>
		public static void WaitForWrites(int ms)
		{
			DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
			lock (_writeLock)
			{
				while (_writerBusy)
				{
					int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
					if (left <= 0) break;
					Monitor.Wait(_writeLock, left);
				}
			}
			PollWrites();
		}
	}
}
