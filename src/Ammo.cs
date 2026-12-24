using System;
using System.Collections.Generic;
using System.Text;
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
		public string SavedBy;      // the StashBoard that saved the file (since 1.3.2, see Backups.cs)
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
	/// The text is made at once; SaveFile writes it in the background (.tmp first, the last one stays as .bak).
	/// </summary>
	internal static class Ammo
	{
		public const int CycleRows = 60; // at most, per caliber; a panel shows as many as fit, at least 5 (a69: no smaller limit, the user; a60 .. a68: 10; up to a59 always 5)

		public static AmmoFile Data = new AmmoFile();
		public static readonly StashPage SlotPage = new StashPage();
		public static readonly StashGroup SlotGroup = new StashGroup { Name = "AMMO", Cols = 1, Rows = 1, ScalePercent = 100, Pages = new List<StashPage> { SlotPage } };

		public static int Rev; // counts changes: the boards draw again

		private static SaveFile _file;
		private static bool _makeFailed; // the text could not be made last time

		public static void Load(string path)
		{
			_file = new SaveFile(path);
			AmmoFile f = _file.Load(json => JsonUtility.FromJson<AmmoFile>(json));
			Data = f ?? new AmmoFile();
			Data.SavedBy = StashBoardPlugin.VersionLabel;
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

		// ---------- cycles ----------

		private static void FixRows(AmmoCycle c)
		{
			if (c.Rows == null) c.Rows = new List<string>();
			for (int i = 0; i < c.Rows.Count; i++) if (c.Rows[i] == null) c.Rows[i] = "";
			if (c.Rows.Count > CycleRows) c.Rows.RemoveRange(CycleRows, c.Rows.Count - CycleRows);
			while (c.Rows.Count > 0 && c.Rows[c.Rows.Count - 1].Length == 0) c.Rows.RemoveAt(c.Rows.Count - 1); // empty ones at the end are not kept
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
			return c != null && row < c.Rows.Count ? c.Rows[row] : "";
		}

		public static void SetCycleRow(string caliber, int row, string itemId)
		{
			if (string.IsNullOrEmpty(caliber) || row < 0 || row >= CycleRows) return;
			AmmoCycle c = CycleOf(caliber);
			if (c == null)
			{
				c = new AmmoCycle { Caliber = caliber };
				Data.Cycles.Add(c);
			}
			while (c.Rows.Count <= row) c.Rows.Add("");
			c.Rows[row] = itemId ?? "";
			FixRows(c);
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

		/// <summary>It cannot be written (now): nothing more is put into the slot.</summary>
		public static bool WriteFailed { get { return _makeFailed || (_file != null && (_file.Failed || _file.NoWrite)); } }

		public static void Save()
		{
			Rev++;
			if (_file == null) return;
			_file.Poll();
			if (_file.NoWrite) return;
			byte[] text;
			try { text = Encoding.UTF8.GetBytes(JsonUtility.ToJson(Data, false)); }
			catch (Exception ex)
			{
				_makeFailed = true;
				StashBoardPlugin.Log.LogError("ammo.json could not be made: " + ex.Message);
				return;
			}
			_makeFailed = false;
			_file.Write(new List<byte[]> { text });
		}

		/// <summary>Wait (up to the time given) until it is in the file. For quitting the game.</summary>
		public static void WaitForWrites(int ms)
		{
			if (_file != null) _file.WaitForWrites(ms);
		}
	}
}
