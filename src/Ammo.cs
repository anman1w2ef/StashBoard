using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace StashBoard
{
	/// <summary>The order rounds are loaded in for one caliber: one round's ItemID per row, from the top row down ("" = empty row).</summary>
	[Serializable]
	public class AmmoCycle
	{
		public string Caliber;
		public List<string> Rows = new List<string>();
	}

	[Serializable]
	public class AmmoFile
	{
		public int Version = 1;
		public List<StashEntry> Slot = new List<StashEntry>(); // what is in the slot (none or one)
		public string Set;          // the set whose rounds are counted: its name, and its place in the list
		public int SetIndex = -1;
		public string Caliber;      // the caliber shown last
		public bool UseCycle;
		public List<AmmoCycle> Cycles = new List<AmmoCycle>();
	}

	/// <summary>
	/// What the side panel's AMMO tab keeps: the magazine in its slot (one slot for all sets and boards), the cycles, and what was
	/// chosen last. In ammo.json next to stash.json: versions before 1.3.0 would drop it from the stash file when they save.
	/// The slot is a page of its own (SlotPage, in no set), so a small board can show it (AmmoPanel.cs).
	/// The text is made at once; a background thread writes the file (.tmp first, the last one stays as .bak).
	/// </summary>
	internal static class Ammo
	{
		public const int CycleRows = 5;

		public static AmmoFile Data = new AmmoFile();
		public static readonly StashPage SlotPage = new StashPage();
		public static readonly StashGroup SlotGroup = new StashGroup { Name = "AMMO", Cols = 1, Rows = 1, ScalePercent = 100, Pages = new List<StashPage> { SlotPage } };

		public static int Rev; // counts changes: the boards draw again

		private static string _path;
		private static bool _noWrite; // the file is there but could neither be read nor moved aside: it is left alone

		public static void Load(string path)
		{
			_path = path;
			AmmoFile f = TryRead(path);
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
					StashBoardPlugin.Log.LogError("ammo.json could not be read. It was moved to " + corrupt);
					f = TryRead(path + ".bak");
				}
				catch (Exception ex)
				{
					_noWrite = true;
					StashBoardPlugin.Log.LogError("ammo.json could not be read or moved; the AMMO tab keeps nothing after this session: " + ex.Message);
				}
			}
			Data = f ?? new AmmoFile();
			if (Data.Slot == null) Data.Slot = new List<StashEntry>();
			if (Data.Cycles == null) Data.Cycles = new List<AmmoCycle>();
			Data.Cycles.RemoveAll(c => c == null || string.IsNullOrEmpty(c.Caliber));
			foreach (AmmoCycle c in Data.Cycles) FixRows(c);
			SlotPage.Entries.Clear();
			foreach (StashEntry e in Data.Slot)
			{
				if (e == null || string.IsNullOrEmpty(e.VaultJson)) continue;
				if (string.IsNullOrEmpty(e.Id)) e.Id = Guid.NewGuid().ToString("N");
				if (e.Proxies == null) e.Proxies = new List<string>();
				if (e.Parts == null) e.Parts = new List<PartState>();
				e.X = e.Y = 0;
				e.W = e.H = 1;
				SlotPage.Entries.Add(e);
				break; // it holds one
			}
			Data.Slot = SlotPage.Entries;
			StashBoardPlugin.Log.LogInfo("Ammo: " + (SlotPage.Entries.Count > 0 ? SlotPage.Entries[0].DisplayName + " in the slot" : "the slot is empty") + ", " + Data.Cycles.Count + " cycle(s).");
		}

		private static AmmoFile TryRead(string path)
		{
			try
			{
				if (!File.Exists(path)) return null;
				string json = File.ReadAllText(path);
				return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<AmmoFile>(json);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Failed to read " + path + ": " + ex.Message);
				return null;
			}
		}

		// ---------- cycles ----------

		private static void FixRows(AmmoCycle c)
		{
			if (c.Rows == null) c.Rows = new List<string>();
			for (int i = 0; i < c.Rows.Count; i++) if (c.Rows[i] == null) c.Rows[i] = "";
			while (c.Rows.Count < CycleRows) c.Rows.Add("");
			if (c.Rows.Count > CycleRows) c.Rows.RemoveRange(CycleRows, c.Rows.Count - CycleRows);
		}

		/// <summary>The caliber's cycle (null: none yet).</summary>
		public static AmmoCycle CycleOf(string caliber)
		{
			foreach (AmmoCycle c in Data.Cycles) if (c.Caliber == caliber) return c;
			return null;
		}

		public static string CycleRow(string caliber, int row)
		{
			AmmoCycle c = CycleOf(caliber);
			return c != null ? c.Rows[row] : "";
		}

		public static void SetCycleRow(string caliber, int row, string itemId)
		{
			if (string.IsNullOrEmpty(caliber) || row < 0 || row >= CycleRows) return;
			AmmoCycle c = CycleOf(caliber);
			if (c == null)
			{
				c = new AmmoCycle { Caliber = caliber };
				FixRows(c);
				Data.Cycles.Add(c);
			}
			c.Rows[row] = itemId ?? "";
			Save();
		}

		// ---------- the chosen set ----------

		/// <summary>The set chosen last (by its place if the name still fits, else by its name); null if there is none.</summary>
		public static StashGroup FindSet(StashData d)
		{
			if (Data.SetIndex >= 0 && Data.SetIndex < d.Groups.Count && d.Groups[Data.SetIndex].Name == Data.Set) return d.Groups[Data.SetIndex];
			foreach (StashGroup g in d.Groups) if (g.Name == Data.Set) return g;
			return null;
		}

		// ---------- the file ----------

		private static readonly object _writeLock = new object();
		private static byte[] _pending;
		private static bool _writerBusy;
		private static volatile string _writeError;
		private static volatile bool _writeFailed;

		/// <summary>It cannot be written (now): nothing more is put into the slot.</summary>
		public static bool WriteFailed { get { return _writeFailed || _noWrite; } }

		public static void Save()
		{
			Rev++;
			PollWrites();
			if (_path == null || _noWrite) return;
			byte[] text;
			try { text = Encoding.UTF8.GetBytes(JsonUtility.ToJson(Data, false)); }
			catch (Exception ex)
			{
				_writeFailed = true;
				StashBoardPlugin.Log.LogError("ammo.json could not be made: " + ex.Message);
				return;
			}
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
				byte[] text;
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
					File.WriteAllBytes(tmp, text);
					if (File.Exists(_path))
					{
						File.Copy(_path, _path + ".bak", true);
						File.Delete(_path);
					}
					File.Move(tmp, _path);
					_writeFailed = false;
				}
				catch (Exception ex)
				{
					_writeFailed = true;
					_writeError = ex.ToString();
				}
			}
		}

		/// <summary>Main thread: report a failed write in the log (the thread does not log itself).</summary>
		private static void PollWrites()
		{
			string err = _writeError;
			if (err == null) return;
			_writeError = null;
			StashBoardPlugin.Log.LogError("Failed to save ammo.json: " + err);
		}

		/// <summary>Wait (up to the time given) until it is in the file. For quitting the game.</summary>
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
