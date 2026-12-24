using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// One compartment of a bag: W x H cells, drawn with its top-left cell at X, Y on the panel (in cells, from the panel's top
	/// left; fractions leave gaps between compartments). Items never lie across two compartments.
	/// </summary>
	[Serializable]
	public class BagSection
	{
		public float X, Y;
		public int W, H;
	}

	/// <summary>A point on a bag's panel, in cells from its top left (as BagSection's X, Y); may lie outside the compartments.</summary>
	[Serializable]
	public class BagPoint
	{
		public float X, Y;
	}

	/// <summary>One bag as a bag mod defines it (a *.stashbag.json file, see docs/dev/bags.md).</summary>
	[Serializable]
	public class BagDef
	{
		public string ItemID;
		public string Name;           // what messages, windows and the log call it; empty: the item's display name
		public int Cols, Rows;        // only without Sections: one compartment of Cols x Rows
		public List<BagSection> Sections = new List<BagSection>(); // compartments, where they are drawn
		public string Face;           // the bag's side the panel is in front of: +X -X +Y -Y +Z -Z (the bag's own axes)
		public float Gap = 0.03f;     // meters from that side to the panel
		public Vector3 Offset;        // moves the panel (the bag's own axes, meters)
		public string Up;             // the bag's axis that points up on the panel; empty: +Y (+Z for Face +Y / -Y) (1.4.0-a33)
		public Vector3 Rotation;      // turns the panel about its own axes, degrees (z: in its plane; 180 = upside down) (a33)
		public float CellSize = 0.05f; // one cell on the panel (meters); the items inside are made as much smaller
		public string Accepts;        // All, or Rounds (an ammo pouch)
		public List<BagPoint> Handles = new List<BagPoint>(); // grab points (centers); none: one under each bottom corner of the panel
		public bool Pouch;            // it can go into another bag's pouch slot (1.3.3-a13)
		public int PouchSlots;        // pouch slots outside the compartments (0 ~ MaxPouchSlots)
		public List<BagPoint> PouchSlotAt = new List<BagPoint>(); // each slot's top-left cell (as Sections' X, Y); the rest: columns either side
		public BagPoint Lock = new BagPoint { X = float.NaN, Y = float.NaN }; // the padlock's middle (as Handles); left out: under the panel's middle
		public bool AmmoPanel;        // an ammo panel (as the AMMO tab) opens beside its panel and window (1.4.0-a26; "Speedloader" until a100)
		// Forces the cells it takes on a StashBoard page and in other bags, past the size rules; its long side gets the larger one
		// (1.4.0-a72). 0, the normal case: automatic, from the size of its body, a pouch 2x2 (SizeRules.BagCells). Changed later:
		// stored ones follow (SizeRules.IsOld, a76)
		public int StashW, StashH;
		public bool KeepOwnSlots;     // the item's own quickbelt slots keep working beside the panel (1.4.0-a36, the user); else turned off

		[NonSerialized] public string File;      // where it was read from (for the log)
		[NonSerialized] public PageLayout Layout; // the compartments side by side on one row of the page's grid (what is saved)
		[NonSerialized] public Vector2[] Shifts;  // per Layout section: where its cells are drawn minus where they are on the grid (cells)
		[NonSerialized] public float PanelW, PanelH; // the panel's size (cells)
		[NonSerialized] public Vector2[] HandleAt;    // grab points, in cells from the panel's top left
		[NonSerialized] public Vector2 LockAt;        // the LOCK mark: under the panel's middle
		[NonSerialized] public bool RoundsOnly;
		// AmmoPanel with no compartments (no Sections, Cols or Rows): the panel is only the ammo panel, open whenever the panel is
		// (the user, 1.4.0-a59). It is AmmoPanelOnlyH cells tall (its controls are 0.8 as wide as tall, BuildSpeedloaderPanel)
		[NonSerialized] public bool AmmoPanelOnly;
		[NonSerialized] public Vector3 FaceDir, UpDir; // Face and Up as the bag's axes
		[NonSerialized] public int PouchFirst = -1;   // Layout.Sections from this index are the pouch slots (-1: none)
		[NonSerialized] public int SlotCount;         // pouch slots
		// as a pouch window shows it: the compartments only, no pouch slots (the user, 1.3.3-a18). Its grid is the start of Layout's
		[NonSerialized] public PageLayout WinLayout;
		[NonSerialized] public Vector2[] WinShifts;
		[NonSerialized] public float WinPanelW, WinPanelH;

		public const int MaxCells = 20, MaxSections = 16, MaxHandles = 4, MaxPouchSlots = 8;
		public const float DefaultHandleSpread = 3f; // the default grab points: at least this far from the panel's middle (cells)
		public const int SlotCells = 1;              // a pouch slot is this many cells square; the pouch is shown smaller to fit (a13, a14: 2)
		// parts side by side (compartments, slots, grab points): this far apart (cells). Each frame reaches 0.12 cell out of its
		// cells (its line 0.05 wide): two frames, and half a line between them. The user's drawing and words, 2026-12-09
		public const float PartGap = 0.265f; // a16: half a frame line between the frames (the user); a15: 0.34
		public const float SlotSideGap = 0.5f, SlotRowGap = PartGap, SlotTop = 0.5f;
		public const float AmmoPanelOnlyH = 4f, AmmoPanelOnlyW = 3.2f;

		/// <summary>The compartment (Layout.Sections index) is a pouch slot.</summary>
		public bool IsPouchSection(int sec)
		{
			return PouchFirst >= 0 && sec >= PouchFirst;
		}
	}

	[Serializable]
	public class BagDefFile
	{
		public int Format;
		public List<BagDef> Bags = new List<BagDef>();
	}

	/// <summary>What one bag holds, found by the game's GUID of the bag item (FVRPhysicalObject.guid, kept in its Vault flags).</summary>
	[Serializable]
	public class BagData
	{
		public string Id;             // the bag item's guid
		public string ItemID;         // which item it is (for the log, and for a person reading the file)
		public string LastUsed;       // the day its panel or window was last opened, "2026-12-24" (1.4.0-a104; empty: before). Whether a bag still exists somewhere cannot be seen from here; how old its contents are can
		public List<StashEntry> Entries = new List<StashEntry>();
		public List<StashEntry> Unplaced = new List<StashEntry>(); // did not fit after the bag's definition changed (kept, not shown)
		// Where its window was last (a pouch, 1.3.3-a13): from the panel it opened over, in that panel's axes (meters)
		public bool WinSet;
		public Vector3 WinPos;
		public bool WinRel;           // WinPos is from the middle of the pouch slot it is in (1.3.3-a23); else from its panel (MOLLE windows)
		public Quaternion WinRot = Quaternion.identity;
		public bool WinOpen;          // its window was open when its panel closed: it opens again with the panel (1.3.3-a16)
		public bool WinLocked;        // its window's LOCK: its bar does not move it (1.3.3-a22)
		// Its ammo panel (BagDef.AmmoPanel, 1.4.0-a26): what is in its slot (none or one), the caliber shown last, USE CYCLE
		// (the cycles themselves are the AMMO tab's, ammo.json), and the side it is open on (-1 left, 1 right, 0 closed)
		public List<StashEntry> AmmoSlot = new List<StashEntry>();
		public string AmmoCaliber;
		public bool AmmoUseCycle;
		public int AmmoSide;
		public bool Copy;             // made from a saved loadout, and not saved by its own guid since (BagCopy.cs, 1.4.0-a107)
		// While it is shown in a pouch window (no pouch slots there): what is in its own pouch slots, taken out of Entries so
		// the window does not show it; back when the window closes, and written with Entries (Save). Not moved (the user, a19).
		[NonSerialized] public List<StashEntry> Hidden;
	}

	[Serializable]
	public class BagFile
	{
		public int Version = 1;
		public string SavedBy;        // the StashBoard that saved the file (see Backups.cs); stays near the top
		public List<BagData> Bags = new List<BagData>();
		// The BAG slot of the side panel's SIDE tab (1.4.0-a38): a bag (none or one) whose contents the small page lists. One for
		// every board, as the AMMO tab's slot. Here, not in stash.json: versions before 1.4.0 would drop it from that file.
		public List<StashEntry> SideSlot = new List<StashEntry>();
	}

	/// <summary>
	/// Bags (1.4.0, beta): which items are bags (the definition files of bag mods), and what each bag holds (bags.json, next to
	/// stash.json: versions before 1.4.0 would drop it from the stash file when they save, as with ammo.json). A bag's contents
	/// are one page of their own, in no set, shown by a small board in front of the bag (Board\BagPanel.cs); the item itself is
	/// handled by BagItem.cs. The text is made at once; SaveFile writes it in the background (.tmp first, the last one stays as .bak).
	/// </summary>
	internal static class Bags
	{
		public const string DefPattern = "*.stashbag.json";
		public const int Format = 1;

		private static readonly Dictionary<string, BagDef> _defs = new Dictionary<string, BagDef>(StringComparer.Ordinal);
		public static BagFile Data = new BagFile();
		private static readonly Dictionary<string, BagData> _byId = new Dictionary<string, BagData>(StringComparer.Ordinal);
		private static readonly Dictionary<string, StashGroup> _groups = new Dictionary<string, StashGroup>(StringComparer.Ordinal);
		private static readonly Dictionary<string, StashGroup> _ammoGroups = new Dictionary<string, StashGroup>(StringComparer.Ordinal); // ammo panel slots
		private static StashGroup _sideGroup;
		private static SaveFile _file;
		private static bool _makeFailed;

		public static bool Any { get { return _defs.Count > 0; } }

		/// <summary>The definition of this item, or null if it is not a bag.</summary>
		public static BagDef DefOf(FVRPhysicalObject o)
		{
			if (o == null || _defs.Count == 0) return null;
			FVRObject w = o.ObjectWrapper;
			if (w == null || string.IsNullOrEmpty(w.ItemID)) return null;
			BagDef d;
			return _defs.TryGetValue(w.ItemID, out d) ? d : null;
		}

		// ---------- the definition files ----------

		/// <summary>Reads every *.stashbag.json under BepInEx\plugins (once, when the game starts).</summary>
		public static void LoadDefs()
		{
			_defs.Clear();
			string root = Paths.PluginPath;
			string[] files;
			try { files = Directory.GetFiles(root, DefPattern, SearchOption.AllDirectories); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Bags: could not look for bag definitions in " + root + ": " + ex.Message);
				return;
			}
			Array.Sort(files, StringComparer.OrdinalIgnoreCase);
			foreach (string f in files)
			{
				string shortName = f.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? f.Substring(root.Length).TrimStart('\\', '/') : f;
				BagDefFile df = null;
				try { df = JsonUtility.FromJson<BagDefFile>(File.ReadAllText(f)); }
				catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + shortName + " could not be read: " + ex.Message); }
				if (df == null || df.Bags == null) continue;
				if (df.Format > Format)
					StashBoardPlugin.Log.LogWarning("Bags: " + shortName + " is written for a newer StashBoard (format " + df.Format + ", this one reads " + Format + "); what it can, it reads.");
				foreach (BagDef d in df.Bags)
				{
					string why = Check(d);
					if (why != null)
					{
						StashBoardPlugin.Log.LogError("Bags: " + shortName + ": " + (d != null && !string.IsNullOrEmpty(d.ItemID) ? d.ItemID : "a bag") + " is not used: " + why);
						continue;
					}
					if (_defs.ContainsKey(d.ItemID))
					{
						StashBoardPlugin.Log.LogWarning("Bags: " + shortName + ": " + d.ItemID + " is defined twice; the one in " + _defs[d.ItemID].File + " is used.");
						continue;
					}
					d.File = shortName;
					_defs[d.ItemID] = d;
					StashBoardPlugin.Log.LogInfo("Bags: " + d.ItemID + " is a bag (" + shortName + "): " + Compartments(d) + " compartment(s), "
						+ CellCount(d) + " cells, panel " + d.PanelW.ToString("0.##") + " x " + d.PanelH.ToString("0.##") + " cells on " + d.Face + (d.Up != (d.Face.EndsWith("Y") ? "+Z" : "+Y") ? " (up " + d.Up + ")" : "") + (d.Rotation != Vector3.zero ? " (turned " + d.Rotation.ToString("0.#") + ")" : "") + ", cell " + d.CellSize.ToString("0.###") + " m"
						+ (d.AmmoPanelOnly ? ", only an ammo panel" : d.RoundsOnly ? ", rounds only" : "") + (d.SlotCount > 0 ? ", " + d.SlotCount + " pouch slot(s)" : "") + (d.Pouch ? ", goes into pouch slots" : "") + (d.KeepOwnSlots ? ", its own slots kept" : "")
						+ (d.StashW > 0 ? ", forced to " + d.StashW + " x " + d.StashH + " cells" : "") + ".");
				}
			}
			if (_defs.Count == 0) StashBoardPlugin.Log.LogInfo("Bags: no bag definitions (" + DefPattern + ") under " + root + ".");
		}

		/// <summary>"+X" ... "-Z" (checked) as a vector.</summary>
		private static Vector3 AxisOf(string a)
		{
			Vector3 v = a[1] == 'X' ? Vector3.right : a[1] == 'Y' ? Vector3.up : Vector3.forward;
			return a[0] == '-' ? -v : v;
		}

		private static int Compartments(BagDef d)
		{
			return d.PouchFirst >= 0 ? d.PouchFirst : d.Layout.Sections.Count;
		}

		private static int CellCount(BagDef d)
		{
			int n = 0;
			for (int i = 0; i < Compartments(d); i++) n += d.Layout.Sections[i].W * d.Layout.Sections[i].H;
			return n;
		}

		/// <summary>The definition of the bag with this ItemID; null: none.</summary>
		public static BagDef DefOfId(string itemId)
		{
			BagDef d;
			return !string.IsNullOrEmpty(itemId) && _defs.TryGetValue(itemId, out d) ? d : null;
		}

		/// <summary>The item can go into a pouch slot (its bag definition says Pouch).</summary>
		public static bool IsPouch(FVRPhysicalObject o)
		{
			BagDef d = DefOf(o);
			return d != null && d.Pouch;
		}

		/// <summary>Why the definition cannot be used (null: it can; values left out are filled in).</summary>
		private static string Check(BagDef d)
		{
			if (d == null) return "empty";
			if (string.IsNullOrEmpty(d.ItemID)) return "no ItemID";
			List<BagSection> list = d.Sections != null ? d.Sections.FindAll(x => x != null) : new List<BagSection>();
			d.AmmoPanelOnly = false;
			if (list.Count == 0)
			{
				if (d.AmmoPanel && d.Cols == 0 && d.Rows == 0) d.AmmoPanelOnly = true;
				else
				{
					if (d.Cols < 1 || d.Rows < 1 || d.Cols > BagDef.MaxCells || d.Rows > BagDef.MaxCells)
						return "no Sections, and Cols and Rows are not 1 ~ " + BagDef.MaxCells + " (for only an ammo panel: AmmoPanel true, and no Sections, Cols or Rows)";
					list.Add(new BagSection { X = 0f, Y = 0f, W = d.Cols, H = d.Rows });
				}
			}
			if (d.AmmoPanelOnly && d.PouchSlots != 0) return "a bag with only an ammo panel has no pouch slots";
			if (list.Count > BagDef.MaxSections) return "more than " + BagDef.MaxSections + " compartments";
			for (int i = 0; i < list.Count; i++)
			{
				BagSection s = list[i];
				if (s.W < 1 || s.H < 1 || s.W > BagDef.MaxCells || s.H > BagDef.MaxCells) return "compartment " + (i + 1) + ": W and H must be 1 ~ " + BagDef.MaxCells;
				if (s.X < 0f || s.Y < 0f || s.X > 100f || s.Y > 100f) return "compartment " + (i + 1) + ": X and Y must be 0 ~ 100";
				for (int j = 0; j < i; j++)
				{
					BagSection o = list[j];
					if (s.X < o.X + o.W - 0.01f && o.X < s.X + s.W - 0.01f && s.Y < o.Y + o.H - 0.01f && o.Y < s.Y + s.H - 0.01f)
						return "compartment " + (i + 1) + " overlaps compartment " + (j + 1);
				}
			}
			// the compartments' box (as written)
			float cx0 = float.MaxValue, cy0 = float.MaxValue, cx1 = 0f, cy1 = 0f;
			foreach (BagSection s in list)
			{
				cx0 = Mathf.Min(cx0, s.X); cy0 = Mathf.Min(cy0, s.Y);
				cx1 = Mathf.Max(cx1, s.X + s.W); cy1 = Mathf.Max(cy1, s.Y + s.H);
			}
			if (d.AmmoPanelOnly) { cx0 = cy0 = 0f; cx1 = BagDef.AmmoPanelOnlyW; cy1 = BagDef.AmmoPanelOnlyH; } // the ammo panel's size; no cells
			// pouch slots (1.3.3-a13): SlotCells square, outside the compartments, where the definition puts them (PouchSlotAt). The
			// rest: one column right of the compartments and one left (right first), from their top down; they may reach below the
			// compartments (more columns made the panel much wider)
			int nSlots = d.PouchSlots;
			if (nSlots < 0 || nSlots > BagDef.MaxPouchSlots) return "PouchSlots must be 0 ~ " + BagDef.MaxPouchSlots;
			List<BagPoint> at = d.PouchSlotAt != null ? d.PouchSlotAt.FindAll(x => x != null) : new List<BagPoint>();
			const int S = BagDef.SlotCells;
			float slotH = S;
			float pitch = slotH + BagDef.SlotRowGap;
			List<Vector2> slots = new List<Vector2>();
			for (int i = 0; i < nSlots; i++)
			{
				Vector2 p;
				if (i < at.Count) p = new Vector2(Mathf.Clamp(at[i].X, -50f, 150f), Mathf.Clamp(at[i].Y, -50f, 150f));
				else
				{
					int k = i - at.Count, side = k % 2, row = k / 2;
					float x = side == 0 ? cx1 + BagDef.SlotSideGap : cx0 - BagDef.SlotSideGap - S;
					p = new Vector2(x, cy0 + BagDef.SlotTop + row * pitch);
				}
				for (int j = 0; j < list.Count; j++)
				{
					BagSection o = list[j];
					if (p.x < o.X + o.W - 0.01f && o.X < p.x + S - 0.01f && p.y < o.Y + o.H - 0.01f && o.Y < p.y + slotH - 0.01f)
						return "pouch slot " + (i + 1) + " overlaps compartment " + (j + 1);
				}
				for (int j = 0; j < slots.Count; j++)
				{
					Vector2 o = slots[j];
					if (p.x < o.x + S - 0.01f && o.x < p.x + S - 0.01f && p.y < o.y + slotH - 0.01f && o.y < p.y + slotH - 0.01f)
						return "pouch slot " + (i + 1) + " overlaps pouch slot " + (j + 1);
				}
				slots.Add(p);
			}
			// the whole panel: compartments, slots and their buttons
			float minX = cx0, minY = cy0, maxX = cx1, maxY = cy1;
			foreach (Vector2 p in slots)
			{
				minX = Mathf.Min(minX, p.x); minY = Mathf.Min(minY, p.y);
				maxX = Mathf.Max(maxX, p.x + S); maxY = Mathf.Max(maxY, p.y + slotH);
			}
			// on the page's grid the compartments lie side by side (what is saved: an item's cells there), the pouch slots after them
			List<CellRect> secs = new List<CellRect>();
			d.Shifts = new Vector2[list.Count + slots.Count];
			int gx = 0, rows = 0;
			for (int i = 0; i < list.Count; i++)
			{
				BagSection s = list[i];
				secs.Add(new CellRect(gx, 0, s.W, s.H));
				d.Shifts[i] = new Vector2(s.X - minX - gx, s.Y - minY);
				gx += s.W;
				rows = Mathf.Max(rows, s.H);
			}
			List<CellRect> winSecs = new List<CellRect>(secs);
			d.WinLayout = new PageLayout(gx, rows, winSecs);
			d.WinShifts = new Vector2[list.Count];
			for (int i = 0; i < list.Count; i++)
				d.WinShifts[i] = d.Shifts[i] + new Vector2(minX - cx0, minY - cy0); // from the compartments' corner
			d.WinPanelW = cx1 - cx0;
			d.WinPanelH = cy1 - cy0;
			d.PouchFirst = slots.Count > 0 ? list.Count : -1;
			d.SlotCount = slots.Count;
			for (int i = 0; i < slots.Count; i++)
			{
				Vector2 p = slots[i];
				secs.Add(new CellRect(gx, 0, S, S));
				d.Shifts[list.Count + i] = new Vector2(p.x - minX - gx, p.y - minY);
				gx += S;
				rows = Mathf.Max(rows, S);
			}
			d.Layout = new PageLayout(gx, rows, secs);
			d.PanelW = maxX - minX;
			d.PanelH = maxY - minY;
			List<BagPoint> hs = d.Handles != null ? d.Handles.FindAll(x => x != null) : new List<BagPoint>();
			if (hs.Count > BagDef.MaxHandles) return "more than " + BagDef.MaxHandles + " Handles";
			if (hs.Count == 0)
			{
				// Under the panel, half a cell in from its sides, but at least 3 cells from its middle (as on a 7-cell-wide
				// panel), so a narrow bag's two points are not close together (1.3.3-a8).
				float half = Mathf.Max(d.PanelW / 2f - 0.5f, BagDef.DefaultHandleSpread);
				d.HandleAt = new[] { new Vector2(d.PanelW / 2f - half, d.PanelH + 0.9f), new Vector2(d.PanelW / 2f + half, d.PanelH + 0.9f) };
			}
			else
			{
				d.HandleAt = new Vector2[hs.Count];
				for (int i = 0; i < hs.Count; i++)
					d.HandleAt[i] = new Vector2(Mathf.Clamp(hs[i].X - minX, -10f, d.PanelW + 10f), Mathf.Clamp(hs[i].Y - minY, -10f, d.PanelH + 10f));
			}
			if (d.Lock != null && !float.IsNaN(d.Lock.X) && !float.IsNaN(d.Lock.Y))
				d.LockAt = new Vector2(Mathf.Clamp(d.Lock.X - minX, -10f, d.PanelW + 10f), Mathf.Clamp(d.Lock.Y - minY, -10f, d.PanelH + 10f));
			else d.LockAt = new Vector2(d.PanelW / 2f, d.PanelH + 1.2f);
			string face = (d.Face ?? "").Trim().ToUpperInvariant();
			if (face.Length == 0) face = "-Z";
			if (face != "+X" && face != "-X" && face != "+Y" && face != "-Y" && face != "+Z" && face != "-Z") return "Face must be +X, -X, +Y, -Y, +Z or -Z";
			d.Face = face;
			d.FaceDir = AxisOf(face);
			string up = (d.Up ?? "").Trim().ToUpperInvariant();
			if (up.Length == 0) up = face.EndsWith("Y") ? "+Z" : "+Y";
			if (up != "+X" && up != "-X" && up != "+Y" && up != "-Y" && up != "+Z" && up != "-Z") return "Up must be +X, -X, +Y, -Y, +Z or -Z";
			if (up[1] == face[1]) return "Up (" + up + ") must not be along Face (" + face + ")";
			d.Up = up;
			d.UpDir = AxisOf(up);
			for (int k = 0; k < 3; k++)
				if (float.IsNaN(d.Rotation[k]) || float.IsInfinity(d.Rotation[k])) d.Rotation[k] = 0f;
			if (d.CellSize <= 0f) d.CellSize = 0.05f;
			d.CellSize = Mathf.Clamp(d.CellSize, 0.01f, 0.20f);
			d.Gap = Mathf.Clamp(d.Gap, 0f, 0.5f);
			if ((d.StashW != 0 || d.StashH != 0) && (d.StashW < 1 || d.StashH < 1 || d.StashW > BagDef.MaxCells || d.StashH > BagDef.MaxCells))
			{
				StashBoardPlugin.Log.LogWarning("Bags: " + d.ItemID + ": StashW and StashH must both be 1 ~ " + BagDef.MaxCells + " (they are " + d.StashW + " and " + d.StashH + "); they are ignored and its cells are automatic.");
				d.StashW = d.StashH = 0;
			}
			string acc = (d.Accepts ?? "").Trim();
			if (acc.Length == 0 || string.Equals(acc, "All", StringComparison.OrdinalIgnoreCase)) d.RoundsOnly = false;
			else if (string.Equals(acc, "Rounds", StringComparison.OrdinalIgnoreCase)) d.RoundsOnly = true;
			else return "Accepts must be All or Rounds";
			return null;
		}

		// ---------- what each bag holds ----------

		public static void Load(string path)
		{
			_file = new SaveFile(path);
			BagFile f = _file.Load(json => JsonUtility.FromJson<BagFile>(json));
			Data = f ?? new BagFile();
			Data.SavedBy = StashBoardPlugin.VersionLabel;
			if (Data.Bags == null) Data.Bags = new List<BagData>();
			if (Data.SideSlot == null) Data.SideSlot = new List<StashEntry>();
			Data.SideSlot.RemoveAll(e => e == null || string.IsNullOrEmpty(e.VaultJson));
			FillIds(Data.SideSlot);
			_sideGroup = null;
			_byId.Clear();
			_groups.Clear();
			_ammoGroups.Clear();
			int items = 0;
			foreach (BagData b in new List<BagData>(Data.Bags))
			{
				if (b == null || string.IsNullOrEmpty(b.Id) || _byId.ContainsKey(b.Id))
				{
					Data.Bags.Remove(b);
					continue;
				}
				Tidy(b);
				if (b.Entries.Count == 0 && b.Unplaced.Count == 0 && b.AmmoSlot.Count == 0 && !b.WinSet && !b.WinOpen && b.AmmoSide == 0)
				{
					Data.Bags.Remove(b); // an empty bag: nothing to keep
					continue;
				}
				_byId[b.Id] = b;
			}
			BagCopies.Prune(Data, Path.GetDirectoryName(path));
			_byId.Clear();
			foreach (BagData b in Data.Bags)
			{
				items += b.Entries.Count;
				_byId[b.Id] = b;
			}
			if (Data.Bags.Count > 0 || File.Exists(path))
				StashBoardPlugin.Log.LogInfo("Bags: " + Data.Bags.Count + " bag(s) with " + items + " item(s) in " + Path.GetFileName(path) + ".");
		}

		/// <summary>Lists that are not there, items without data or an Id (a bag read from a file).</summary>
		public static void Tidy(BagData b)
		{
			if (b.Entries == null) b.Entries = new List<StashEntry>();
			if (b.Unplaced == null) b.Unplaced = new List<StashEntry>();
			if (b.AmmoSlot == null) b.AmmoSlot = new List<StashEntry>();
			b.Entries.RemoveAll(e => e == null || string.IsNullOrEmpty(e.VaultJson));
			b.Unplaced.RemoveAll(e => e == null || string.IsNullOrEmpty(e.VaultJson));
			b.AmmoSlot.RemoveAll(e => e == null || string.IsNullOrEmpty(e.VaultJson));
			FillIds(b.Entries);
			FillIds(b.Unplaced); // listed in the side panel (the BAG slot)
			FillIds(b.AmmoSlot);
		}

		/// <summary>A bag that comes with its contents (BagCopy.cs), under a guid nothing else has.</summary>
		public static void AddLoaded(BagData b)
		{
			_byId[b.Id] = b;
			Data.Bags.Add(b);
			SaveSoon();
		}

		private static void FillIds(List<StashEntry> list)
		{
			foreach (StashEntry e in list)
			{
				if (string.IsNullOrEmpty(e.Id)) e.Id = Guid.NewGuid().ToString("N");
				if (e.Proxies == null) e.Proxies = new List<string>();
				if (e.Parts == null) e.Parts = new List<PartState>();
			}
		}

		/// <summary>What the bag with this guid holds, if anything is kept for it (null: nothing).</summary>
		public static BagData Find(string id)
		{
			BagData b;
			return id != null && _byId.TryGetValue(id, out b) ? b : null;
		}

		/// <summary>What the bag with this guid holds (made, empty, if it has none yet).</summary>
		public static BagData DataOf(string id, string itemId)
		{
			BagData b;
			if (_byId.TryGetValue(id, out b)) return b;
			b = new BagData { Id = id, ItemID = itemId };
			_byId[id] = b;
			Data.Bags.Add(b);
			return b;
		}

		// ---------- bags in bags: at most MaxLevels deep (1.3.3-a9) ----------

		// The user's rule (2026-12-08), as with folders: the bag on the back is level 1, a bag in it level 2, a bag in that one
		// level 3, and nothing that is a bag goes into a level-3 bag. A bag attached to another (MOLLE) is on that one's level:
		// it adds no level, but what is in it does. A bag's panel is only open while the bag is out in the world, so the bag
		// an item goes into is always level 1 (pouches attached to it too).
		public const int MaxLevels = 3;
		private const int MaxWalk = 12; // stops a walk through broken data (a bag found inside itself)

		/// <summary>
		/// How many levels of bags the item makes: 0 = it is no bag and carries none, 1 = a bag (or bags attached to it) with no
		/// bag inside, 2 = a bag inside, and so on. Bags attached to the item and items in its quickbelt slots (a rig's pouch)
		/// count on its own level; what is inside a bag comes from bags.json.
		/// </summary>
		public static int LevelsOf(FVRPhysicalObject o)
		{
			if (_defs.Count == 0 || o == null) return 0;
			return LevelsOfLive(o, new HashSet<FVRPhysicalObject>(), 0);
		}

		private static int LevelsOfLive(FVRPhysicalObject o, HashSet<FVRPhysicalObject> seen, int depth)
		{
			if (o == null || depth > MaxWalk || !seen.Add(o)) return 0;
			int n = DefOf(o) != null ? 1 + LevelsInside(o.guid.ToString(), depth + 1) : 0;
			if (o.Slots != null)
				foreach (FVRQuickBeltSlot s in o.Slots)
					if (s != null && s.CurObject != null) n = Mathf.Max(n, LevelsOfLive(s.CurObject, seen, depth + 1));
			if (o.AttachmentMounts != null)
				foreach (FVRFireArmAttachmentMount m in o.AttachmentMounts)
				{
					if (m == null || m.AttachmentsList == null) continue;
					foreach (FVRFireArmAttachment a in m.AttachmentsList) n = Mathf.Max(n, LevelsOfLive(a, seen, depth + 1));
				}
			return n;
		}

		/// <summary>The item is the bag, or carries it: attached to it (MOLLE) or in one of its quickbelt slots, at any depth.</summary>
		public static bool Carries(FVRPhysicalObject o, FVRPhysicalObject bag)
		{
			return Carries(o, bag, new HashSet<FVRPhysicalObject>(), 0);
		}

		private static bool Carries(FVRPhysicalObject o, FVRPhysicalObject bag, HashSet<FVRPhysicalObject> seen, int depth)
		{
			if (o == null || bag == null || depth > MaxWalk || !seen.Add(o)) return false;
			if (o == bag) return true;
			if (o.Slots != null)
				foreach (FVRQuickBeltSlot s in o.Slots)
					if (s != null && Carries(s.CurObject, bag, seen, depth + 1)) return true;
			if (o.AttachmentMounts != null)
				foreach (FVRFireArmAttachmentMount m in o.AttachmentMounts)
				{
					if (m == null || m.AttachmentsList == null) continue;
					foreach (FVRFireArmAttachment a in m.AttachmentsList) if (Carries(a, bag, seen, depth + 1)) return true;
				}
			return false;
		}

		/// <summary>Bags attached to the item (MOLLE), also to its attachments; at most max.</summary>
		public static void AttachedBags(FVRPhysicalObject o, List<FVRPhysicalObject> into, int max)
		{
			AttachedBags(o, into, max, 0);
		}

		private static void AttachedBags(FVRPhysicalObject o, List<FVRPhysicalObject> into, int max, int depth)
		{
			if (o == null || o.AttachmentMounts == null || depth > 4 || _defs.Count == 0) return;
			foreach (FVRFireArmAttachmentMount m in o.AttachmentMounts)
			{
				if (m == null || m.AttachmentsList == null) continue;
				foreach (FVRFireArmAttachment a in m.AttachmentsList)
				{
					if (a == null || into.Count >= max) continue;
					if (DefOf(a) != null && !into.Contains(a)) into.Add(a);
					AttachedBags(a, into, max, depth + 1);
				}
			}
		}

		/// <summary>Levels of bags inside the bag with this guid (0: no bag inside), from bags.json.</summary>
		private static int LevelsInside(string guid, int depth)
		{
			BagData b;
			if (depth > MaxWalk || !_byId.TryGetValue(guid, out b)) return 0;
			int n = 0;
			BagDef def = DefOfId(b.ItemID);
			foreach (StashEntry e in AllEntries(b))
			{
				int l = LevelsOfEntry(e, depth);
				if (def != null && def.IsPouchSection(def.Layout.SectionOf(e.X, e.Y))) l--; // in a pouch slot: on this bag's level
				n = Mathf.Max(n, l);
			}
			foreach (StashEntry e in b.Unplaced) n = Mathf.Max(n, LevelsOfEntry(e, depth));
			return n;
		}

		/// <summary>The levels a stored item makes: the most of its bags (each part of it is on its level, as on a live one).</summary>
		private static int LevelsOfEntry(StashEntry e, int depth)
		{
			int n = 0;
			foreach (string guid in BagGuidsIn(e)) n = Mathf.Max(n, 1 + LevelsInside(guid, depth + 1));
			return n;
		}

		// The guids of the bags in a stored item (its parts included), read from its Vault text once per text.
		private class StoredBags
		{
			public string Json;
			public List<string> Guids;
		}
		private static readonly Dictionary<string, StoredBags> _storedBags = new Dictionary<string, StoredBags>(StringComparer.Ordinal); // by entry Id
		private static readonly List<string> NoGuids = new List<string>();

		/// <summary>The guids of the bags in a stored item: its own if it is a bag, and those attached to it.</summary>
		internal static List<string> BagGuidsIn(StashEntry e)
		{
			if (e == null || string.IsNullOrEmpty(e.VaultJson)) return NoGuids;
			StoredBags c;
			string key = e.Id ?? "";
			if (_storedBags.TryGetValue(key, out c) && ReferenceEquals(c.Json, e.VaultJson)) return c.Guids;
			c = new StoredBags { Json = e.VaultJson, Guids = new List<string>() };
			try
			{
				VaultFile vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
				if (vf != null && vf.Objects != null)
					foreach (VaultObject vo in vf.Objects)
					{
						if (vo == null || vo.Elements == null) continue;
						foreach (VaultElement el in vo.Elements)
						{
							if (el == null || string.IsNullOrEmpty(el.ObjectID) || !_defs.ContainsKey(el.ObjectID)) continue;
							string guid;
							if (VaultFlags.Flat(el.Flags).TryGetValue("GUID", out guid) && !string.IsNullOrEmpty(guid)) c.Guids.Add(guid);
						}
					}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: could not look for bags in " + e.DisplayName + ": " + ex.Message);
			}
			_storedBags[key] = c;
			return c.Guids;
		}

		/// <summary>What the bag holds, its pouch slots too while a pouch window hides them.</summary>
		private static IEnumerable<StashEntry> AllEntries(BagData b)
		{
			foreach (StashEntry e in b.Entries) yield return e;
			if (b.Hidden != null) foreach (StashEntry e in b.Hidden) yield return e;
		}

		/// <summary>A pouch window shows the bag: what is in its pouch slots is put aside (BagData.Hidden), not moved.</summary>
		private static void HideSlots(BagData b, BagDef def)
		{
			if (def.PouchFirst < 0) return;
			for (int i = b.Entries.Count - 1; i >= 0; i--)
			{
				StashEntry e = b.Entries[i];
				if (!def.IsPouchSection(def.Layout.SectionOf(e.X, e.Y))) continue;
				if (b.Hidden == null) b.Hidden = new List<StashEntry>();
				b.Hidden.Add(e);
				b.Entries.RemoveAt(i);
			}
			if (b.Hidden != null && b.Hidden.Count > 0)
				StashBoardPlugin.Detail("Bags: " + b.ItemID + " shown in a window: " + b.Hidden.Count + " pouch(es) in its pouch slots not shown (kept).");
		}

		/// <summary>The pouch window closed (or the bag is shown otherwise): what was put aside is back in Entries.</summary>
		public static void ShowHidden(BagData b)
		{
			if (b == null || b.Hidden == null || b.Hidden.Count == 0) return;
			b.Entries.AddRange(b.Hidden);
			b.Hidden.Clear();
		}

		/// <summary>
		/// The bag's page, as a set of its own (in no list of sets): one page whose items are the bag's. Items that no longer fit
		/// the definition (it changed) move to a free place, turned a quarter if that helps, else to Unplaced; ones in Unplaced
		/// come back when there is room.
		/// </summary>
		/// <param name="window">shown in a pouch window: its pouch slots are not there (what is in them is put aside, not shown)</param>
		public static StashGroup GroupOf(BagData b, BagDef def, string name, bool window = false)
		{
			ShowHidden(b);
			if (window) HideSlots(b, def);
			StashGroup g;
			if (!_groups.TryGetValue(b.Id, out g))
			{
				g = new StashGroup { Pages = new List<StashPage> { new StashPage() } };
				g.Pages[0].Entries = b.Entries; // the same list: what the board changes is the bag's
				_groups[b.Id] = g;
			}
			g.Name = name;
			g.AmmoMode = AmmoMode;
			PageLayout lay = window ? def.WinLayout : def.Layout;
			g.Cols = lay.Cols;
			g.Rows = lay.Rows;
			g.ScalePercent = 100;
			if (Fit(b, def)) Save();
			return g;
		}

		/// <summary>Rounds per cell in every bag (OPTIONS > GENERAL > BAGS, kept in stash.json): 0 H3VR, 1 EFT LIKE, 2 ALL.</summary>
		public static int AmmoMode
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				return d != null ? Mathf.Clamp(d.BagAmmoMode, 0, 2) : 0;
			}
		}

		public const float DefaultLoadSeconds = 0.6f, DefaultUnloadSeconds = 0.4f, MaxLoadSeconds = 3f;

		public const int DefaultLauncherSeconds = 15, MaxLauncherSeconds = 300, LauncherNever = -1;

		/// <summary>
		/// Seconds a bag's ammo panel takes to load a single-use launcher again (M72, RPG-26 ...), all its rounds
		/// together (OPTIONS > GENERAL > BAGS, kept in stash.json; the user, 1.4.0-a78: about 15 s, a79: a slider): 0 (at once) ~ 300, 5
		/// steps, or LauncherNever (the slider's end, right of 300): not loaded there at all.
		/// </summary>
		public static int LauncherSeconds
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				if (d == null) return DefaultLauncherSeconds;
				return d.BagLauncherSeconds < 0 ? LauncherNever : Mathf.Clamp(Mathf.RoundToInt(d.BagLauncherSeconds / 5f) * 5, 0, MaxLauncherSeconds);
			}
		}

		/// <summary>Seconds per round in a bag's ammo panel (OPTIONS > GENERAL > BAGS, kept in stash.json): 0 ~ 3, 0.05 steps.</summary>
		public static float LoadSeconds
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				return d != null ? StepLoadSeconds(d.BagLoadSeconds) : DefaultLoadSeconds;
			}
		}

		/// <summary>Seconds per round when a bag's ammo panel's UNLOAD empties what is in its slot (as LoadSeconds; 1.4.0-a39).</summary>
		public static float UnloadSeconds
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				return d != null ? StepLoadSeconds(d.BagUnloadSeconds) : DefaultUnloadSeconds;
			}
		}

		public const int DefaultPanelSize = 100, MinPanelSize = 50, MaxPanelSize = 200;

		/// <summary>
		/// Every bag's panel and pouch windows as a whole, in % (OPTIONS > GENERAL > BAGS, kept in stash.json; the user,
		/// 1.4.0-a65: the inventory's size is the bag's, the whole size the settings'): its cells, the items in them, its frames,
		/// bars, buttons, texts, grab points, padlock and ammo panel, as one. 50 ~ 200, 5 steps.
		/// </summary>
		public static int PanelSize
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				return d != null ? StepPanelSize(d.BagPanelSize) : DefaultPanelSize;
			}
		}

		public static int StepPanelSize(float p)
		{
			if (float.IsNaN(p) || p <= 0f) return DefaultPanelSize; // not in the file (older versions)
			return Mathf.Clamp(Mathf.RoundToInt(p / 5f) * 5, MinPanelSize, MaxPanelSize);
		}

		public const float DefaultReturnDistance = 2f, MinReturnDistance = 1f, MaxReturnDistance = 20f;

		/// <summary>
		/// Farther than this from the player's head (meters) a bag's panel closes by itself: a bag locked in the air is unlocked, and
		/// falls or goes back to its harness (OPTIONS > GENERAL > BAGS, kept in stash.json; the user, 1.4.0-a102; before, always
		/// 2 m): 1 ~ 20, 0.5 steps.
		/// </summary>
		public static float ReturnDistance
		{
			get
			{
				StashData d = StashBoardPlugin.Store != null ? StashBoardPlugin.Store.Data : null;
				return d != null ? StepReturnDistance(d.BagReturnDistance) : DefaultReturnDistance;
			}
		}

		public static float StepReturnDistance(float m)
		{
			if (float.IsNaN(m) || m <= 0f) return DefaultReturnDistance; // not in the file (older versions)
			return Mathf.Clamp(Mathf.Round(m * 2f) / 2f, MinReturnDistance, MaxReturnDistance);
		}

		/// <summary>When the panel size was last changed (-1: made again since): open panels are made again a moment after (BagItem.Tick).</summary>
		internal static float PanelSizeChangedAt = -1f;

		public static float StepLoadSeconds(float s)
		{
			if (float.IsNaN(s)) return DefaultLoadSeconds;
			return Mathf.Clamp(Mathf.Round(s * 20f) / 20f, 0f, MaxLoadSeconds);
		}

		/// <summary>After BAGS changed: the bags' pages shown now count by it too.</summary>
		public static void ApplyAmmoMode()
		{
			foreach (StashGroup g in _groups.Values) if (g != null) g.AmmoMode = AmmoMode;
		}

		// ---------- the BAG slot of the side panel (1.4.0-a38) ----------

		/// <summary>The page of the SIDE tab's BAG slot: one cell, the same list as BagFile.SideSlot.</summary>
		public static StashGroup SideSlotGroup
		{
			get
			{
				if (_sideGroup == null)
				{
					_sideGroup = new StashGroup { Name = "BAG", Cols = 1, Rows = 1, ScalePercent = 100, Pages = new List<StashPage> { new StashPage() } };
					_sideGroup.Pages[0].Entries = Data.SideSlot;
				}
				return _sideGroup;
			}
		}

		/// <summary>
		/// The item may go into the BAG slot: a bag (it has a definition), or an item kept as one in bags.json (its definition was
		/// removed: the user's A3, a37). What it holds is listed, to take out (Board\BagList.cs, a68).
		/// </summary>
		public static bool IsBagLike(FVRPhysicalObject o)
		{
			if (o == null) return false;
			if (DefOf(o) != null) return true;
			try { return Find(o.guid.ToString()) != null; }
			catch { return false; }
		}

		/// <summary>
		/// Everything the bag holds, for the BAG slot's list (1.4.0-a68): what is in its compartments and pouch slots, in its
		/// ammo panel slot, and what no longer fits it. Nothing is moved; the list needs no places.
		/// </summary>
		public static void ListOf(BagData b, List<StashEntry> into)
		{
			into.Clear();
			if (b == null) return;
			into.AddRange(AllEntries(b));
			into.AddRange(b.AmmoSlot);
			into.AddRange(b.Unplaced);
		}

		public static int CountOf(BagData b)
		{
			return b == null ? 0 : b.Entries.Count + (b.Hidden != null ? b.Hidden.Count : 0) + b.AmmoSlot.Count + b.Unplaced.Count;
		}

		/// <summary>The list of the bag the item is in; null: it is not in the bag.</summary>
		private static List<StashEntry> ListWith(BagData b, StashEntry e)
		{
			if (b == null || e == null) return null;
			return b.Entries.Contains(e) ? b.Entries : b.AmmoSlot.Contains(e) ? b.AmmoSlot : b.Unplaced.Contains(e) ? b.Unplaced
				: b.Hidden != null && b.Hidden.Contains(e) ? b.Hidden : null;
		}

		public static bool Holds(string id, StashEntry e)
		{
			return ListWith(Find(id), e) != null;
		}

		/// <summary>The item was taken out of the bag; rest: what is left of a stack stays in its place (null: nothing).</summary>
		public static void TakeOut(string id, StashEntry e, StashEntry rest)
		{
			List<StashEntry> l = ListWith(Find(id), e);
			if (l == null) return;
			if (rest != null) l[l.IndexOf(e)] = rest;
			else l.Remove(e);
			Save();
		}

		// ---------- the ammo panel (1.4.0-a26) ----------

		/// <summary>The page of the bag's ammo panel slot: one cell, the same list as BagData.AmmoSlot.</summary>
		public static StashGroup AmmoSlotGroupOf(BagData b)
		{
			StashGroup g;
			if (!_ammoGroups.TryGetValue(b.Id, out g))
			{
				g = new StashGroup { Name = "AMMO", Cols = 1, Rows = 1, ScalePercent = 100, Pages = new List<StashPage> { new StashPage() } };
				g.Pages[0].Entries = b.AmmoSlot;
				_ammoGroups[b.Id] = g;
			}
			return g;
		}

		/// <summary>
		/// Where the ammo panel finds rounds (the user's PO2): the bag's page first, then every bag related to it: from the
		/// outermost one (root: the bag whose panel a pouch window belongs to; live: that bag out in the world, and what it is attached
		/// to), the pages of the bags stored in them (pouch slots too, also while a pouch window hides them; bags attached to stored
		/// items too), of those inside them, and of bags attached to them out in the world. The pages are the ones the boards show
		/// (GroupOf), so what is taken out leaves what they show too.
		/// </summary>
		public static StashGroup RoundsGroupOf(BagData b, BagData root, string name, FVRPhysicalObject live)
		{
			StashGroup g = new StashGroup { Name = name, Pages = new List<StashPage>(), AmmoMode = AmmoMode };
			HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			AddRoundPages(b, g.Pages, seen, 0);
			// up: what the live bag is attached to (a bag MOLLE'd onto another)
			for (int i = 0; i < 8 && live != null; i++)
			{
				FVRFireArmAttachment a = live as FVRFireArmAttachment;
				FVRPhysicalObject up = a != null && a.curMount != null ? a.curMount.MyObject : null;
				if (up == null) break;
				live = up;
			}
			if (root != null) AddRoundPages(root, g.Pages, seen, 0);
			if (live != null)
			{
				if (DefOf(live) != null) AddRoundPages(Find(live.guid.ToString()), g.Pages, seen, 0);
				List<FVRPhysicalObject> att = new List<FVRPhysicalObject>();
				AttachedBags(live, att, 16);
				foreach (FVRPhysicalObject a in att)
					if (a != null) AddRoundPages(Find(a.guid.ToString()), g.Pages, seen, 1);
			}
			return g;
		}

		/// <summary>The layout of a bag's page as its boards show it, and the bag's definition; null: not a bag's page.</summary>
		public static PageLayout LayoutOfPage(StashPage p, out BagDef def)
		{
			def = null;
			if (p == null) return null;
			foreach (KeyValuePair<string, StashGroup> kv in _groups)
			{
				if (kv.Value == null || kv.Value.Pages == null || kv.Value.Pages.Count == 0 || kv.Value.Pages[0] != p) continue;
				BagData b = Find(kv.Key);
				def = b != null ? DefOfId(b.ItemID) : null;
				return def != null ? def.Layout : null;
			}
			return null;
		}

		private static void AddRoundPages(BagData b, List<StashPage> into, HashSet<string> seen, int depth)
		{
			if (b == null || depth > MaxWalk || !seen.Add(b.Id)) return;
			into.Add(PageOf(b));
			foreach (StashEntry e in AllEntries(b))
				foreach (string guid in BagGuidsIn(e)) // the item, or bags attached to it
					AddRoundPages(Find(guid), into, seen, depth + 1);
		}

		/// <summary>The page a bag's boards show (as GroupOf makes it, without fitting or hiding anything).</summary>
		private static StashPage PageOf(BagData b)
		{
			StashGroup g;
			if (!_groups.TryGetValue(b.Id, out g))
			{
				BagDef def = DefOfId(b.ItemID);
				g = new StashGroup { Name = def != null ? def.Name : b.ItemID, Pages = new List<StashPage> { new StashPage() }, AmmoMode = AmmoMode };
				g.Pages[0].Entries = b.Entries;
				if (def != null && def.Layout != null)
				{
					g.Cols = def.Layout.Cols;
					g.Rows = def.Layout.Rows;
				}
				g.ScalePercent = 100;
				_groups[b.Id] = g;
			}
			return g.Pages[0];
		}

		/// <summary>
		/// The guid of the bag a stored item is (a pouch in a pouch slot): the element of its own ItemID in its Vault text. Null:
		/// none (logged).
		/// </summary>
		public static string GuidOfEntry(StashEntry e)
		{
			if (e == null || string.IsNullOrEmpty(e.VaultJson)) return null;
			try
			{
				VaultFile vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
				if (vf != null && vf.Objects != null)
					foreach (VaultObject vo in vf.Objects)
					{
						if (vo == null || vo.Elements == null) continue;
						foreach (VaultElement el in vo.Elements)
						{
							if (el == null || el.ObjectID != e.ItemID) continue;
							string guid;
							if (VaultFlags.Flat(el.Flags).TryGetValue("GUID", out guid) && !string.IsNullOrEmpty(guid)) return guid;
						}
					}
				StashBoardPlugin.Log.LogWarning("Bags: " + e.DisplayName + " (" + e.ItemID + ") has no GUID in its data; its window cannot open.");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: could not read " + e.DisplayName + ": " + ex.Message);
			}
			return null;
		}

		private static bool Fit(BagData b, BagDef def)
		{
			PageLayout lay = def.Layout;
			bool changed = false;
			StashPage page = new StashPage();
			List<StashEntry> all = new List<StashEntry>(b.Entries);
			all.AddRange(b.Unplaced);
			int wasOut = b.Unplaced.Count;
			b.Entries.Clear();
			b.Unplaced.Clear();
			page.Entries = b.Entries;
			foreach (StashEntry e in all)
			{
				bool inSlot = def.IsPouchSection(lay.SectionOf(e.X, e.Y));
				BagDef ed = DefOfId(e.ItemID);
				if (lay.IsFree(page, e.X, e.Y, e.W, e.H) && (!inSlot || (ed != null && ed.Pouch)))
				{
					b.Entries.Add(e);
					continue;
				}
				changed = true;
				int x, y;
				bool turn = false;
				if (FreePlace(page, def, e.W, e.H, out x, out y) || (e.W != e.H && (turn = FreePlace(page, def, e.H, e.W, out x, out y))))
				{
					StashBoardPlugin.Log.LogWarning("Bags: " + e.DisplayName + " in bag " + b.Id + " moved from " + e.X + "," + e.Y + " to " + x + "," + y + (turn ? ", turned a quarter" : "") + " (the bag's grid changed).");
					if (turn)
					{
						int w = e.W;
						e.W = e.H;
						e.H = w;
						e.LocalRot = Quaternion.AngleAxis(90f, Vector3.forward) * e.LocalRot; // in the board's plane
					}
					e.X = x;
					e.Y = y;
					b.Entries.Add(e);
				}
				else b.Unplaced.Add(e);
			}
			if (b.Unplaced.Count > 0 && (changed || b.Unplaced.Count != wasOut))
				StashBoardPlugin.Log.LogWarning("Bags: " + b.Unplaced.Count + " item(s) of bag " + b.Id + " do not fit its grid; they are kept in bags.json (Unplaced).");
			return changed;
		}

		private static bool FreePlace(StashPage page, BagDef def, int w, int h, out int x, out int y)
		{
			PageLayout lay = def.Layout;
			for (y = 0; y < lay.Rows; y++)
				for (x = 0; x < lay.Cols; x++)
					if (!def.IsPouchSection(lay.SectionOf(x, y)) && lay.IsFree(page, x, y, w, h)) return true; // never into a pouch slot
			x = y = 0;
			return false;
		}

		// ---------- the file ----------

		/// <summary>It cannot be written (now): nothing more is put into a bag.</summary>
		public static bool WriteFailed { get { return _makeFailed || (_file != null && (_file.Failed || _file.NoWrite)); } }

		/// <summary>Its panel or window opens: the day is noted.</summary>
		public static void Used(BagData b)
		{
			string day = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
			if (b == null || b.LastUsed == day) return;
			b.LastUsed = day;
			SaveSoon();
		}

		private static float _saveAt = -1f;

		/// <summary>Saves within a second, changes close together once (a magazine filled from a bag: every round changes the file).</summary>
		public static void SaveSoon()
		{
			if (_saveAt < 0f) _saveAt = Time.unscaledTime + 1f;
		}

		/// <summary>Every frame (Plugin.cs): a save that is due.</summary>
		public static void Tick()
		{
			if (_saveAt >= 0f && Time.unscaledTime >= _saveAt) Save();
		}

		public static void Save()
		{
			_saveAt = -1f;
			if (_file == null) return;
			_file.Poll();
			if (_file.NoWrite) return;
			byte[] text;
			// what pouch windows put aside is written too (in Entries for this moment only)
			List<BagData> hid = null;
			foreach (BagData b in Data.Bags)
				if (b != null && b.Hidden != null && b.Hidden.Count > 0) { (hid ?? (hid = new List<BagData>())).Add(b); b.Entries.AddRange(b.Hidden); }
			try { text = Encoding.UTF8.GetBytes(JsonUtility.ToJson(Data, false)); }
			catch (Exception ex)
			{
				_makeFailed = true;
				StashBoardPlugin.Log.LogError("bags.json could not be made: " + ex.Message);
				return;
			}
			finally
			{
				if (hid != null)
					foreach (BagData b in hid) b.Entries.RemoveRange(b.Entries.Count - b.Hidden.Count, b.Hidden.Count);
			}
			_makeFailed = false;
			_file.Write(new List<byte[]> { text });
		}

		/// <summary>Wait (up to the time given) until it is in the file. For quitting the game.</summary>
		public static void WaitForWrites(int ms)
		{
			if (_saveAt >= 0f) Save();
			if (_file != null) _file.WaitForWrites(ms);
		}
	}
}
