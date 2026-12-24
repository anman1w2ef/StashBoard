using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Whole stash: page sets (Set1, Set2, ...), each a list of pages. Saved with UnityEngine.JsonUtility.
	/// Version 1 files had only "Pages"; they are moved into the first set when loaded.
	/// </summary>
	[Serializable]
	public class StashData
	{
		public int Version = 2;
		// The StashBoard that saved the file (VersionLabel, since 1.3.2): one that is older says so and keeps a copy (Backups.cs)
		public string SavedBy;
		public List<StashGroup> Groups = new List<StashGroup>();
		public int CurrentGroup;
		public bool PanelClosed; // the board's right-hand panel folded away (< / > button)
		public StashVise Vise = new StashVise(); // one vise for all sets and boards
		// The side panel's tab last pressed: SIDE PAGE (1), DELETED (2) or OFF (0) (only versions before 1.3.0 open with it, boards now
		// start with OFF), and which set / page SIDE PAGE shows (-1 = not chosen yet)
		public int MiniView;
		public int MiniSet = -1;
		public int MiniPage;
		// OPTIONS > GENERAL > POINTER: the board's pointer shows only while the game's grab-laser button is held (0),
		// or whenever you point at the board (1)
		public int PointerMode;
		// OPTIONS > GENERAL > LANGUAGE: language of the explanations (0 = the PC's, 1 = English, 2 = Japanese)
		public int Language;
		// OPTIONS > GENERAL > BAGS: rounds per cell in every bag, as a set's AmmoMode (1.4.0-a30)
		public int BagAmmoMode;
		// OPTIONS > GENERAL > BAGS: seconds per round when a bag's speedloader panel fills what is in its slot (0 ~ 3, 0.05
		// steps; 0: all at once) (1.4.0-a38), and when its UNLOAD empties it (a39)
		public float BagLoadSeconds = Bags.DefaultLoadSeconds;
		public float BagUnloadSeconds = Bags.DefaultUnloadSeconds;
		// OPTIONS > GENERAL > BAGS: seconds a bag's speedloader panel takes to load a single-use launcher again (0 ~ 300, 5 steps;
		// -1: never) (the user, 1.4.0-a79)
		public int BagLauncherSeconds = Bags.DefaultLauncherSeconds;
		// OPTIONS > GENERAL > BAGS: every bag's panel and windows, as a whole, in % (50 ~ 200, 5 steps; the cells' own
		// size is the bag mod's CellSize) (the user, 1.4.0-a65)
		public int BagPanelSize = Bags.DefaultPanelSize;
		// OPTIONS > GENERAL > BAGS: meters from the player at which a bag's panel closes and a locked bag comes back (1 ~ 20, 0.5
		// steps) (the user, 1.4.0-a102)
		public float BagReturnDistance = Bags.DefaultReturnDistance;
		// Version 1 only (kept so old files can be read)
		public List<StashPage> Pages = new List<StashPage>();

		/// <summary>A copy with no sets, for making the text page by page (StashText).</summary>
		internal StashData WithoutSets()
		{
			StashData d = (StashData)MemberwiseClone();
			d.Groups = new List<StashGroup>();
			return d;
		}
	}

	/// <summary>
	/// The vise (OPTIONS > GENERAL > VISE): a round stand for a Modular Workshop platform at the table's front edge, the same for all
	/// sets and boards. Items holds what was in it when it went away (X = 0: the platform, X = 1: the gun on it), put back
	/// when it is shown again.
	/// </summary>
	[Serializable]
	public class StashVise
	{
		public int On = 1;      // 1 = shown (on by default)
		public float X;         // along the table's front edge, from its middle (m, + = right)
		public float Out;       // its middle in front of the table's front edge (m, 0 = on the edge)
		public float Yaw;       // how the platform in it is turned (degrees, 90 steps)
		public float Radius;    // the platform's radius + 1 cm (m, 0 = not measured yet)
		public List<StashEntry> Items = new List<StashEntry>();
	}

	/// <summary>A page set, chosen from the drop-down list on the board.</summary>
	[Serializable]
	public class StashGroup
	{
		public string Name;
		public int LastPage;
		// Grid and board size of this set (0 in files of 1.0.x = from the profile's settings file; filled in once, see Fill)
		public int Cols;
		public int Rows;
		public int ScalePercent;
		// Table size of this set; length -1 = as long as the board (AUTO)
		public int TableLengthCm;
		public int TableDepthCm;
		// Table on / off (1 = on, -1 = off), height (m, + = above the board's bottom edge) and
		// distance in front of the board (m); the *Set flags say whether this set has its own value
		public int TableOn;
		public bool TableHeightSet;
		public float TableHeight;
		public bool TableForwardSet;
		public float TableForward;
		// Rounds per slot: 0 = H3VR (as many as can be palmed), 1 = EFT like (100)
		public int AmmoMode;
		public List<StashPage> Pages = new List<StashPage>(); // stays last: StashText puts the pages' text at the end

		/// <summary>A copy with no pages, for making the text page by page (StashText).</summary>
		internal StashGroup WithoutPages()
		{
			StashGroup g = (StashGroup)MemberwiseClone();
			g.Pages = new List<StashPage>();
			return g;
		}

		/// <summary>A new set: the defaults, written into it.</summary>
		public static StashGroup New(string name)
		{
			StashGroup g = new StashGroup { Name = name };
			g.Fill(SetDefaults.Cols, SetDefaults.Rows, SetDefaults.ScalePercent, true, 0, SetDefaults.TableDepthCm, SetDefaults.TableDrop, SetDefaults.TableForward);
			return g;
		}

		/// <summary>Values not set yet (0: 1.0.x took them from the profile's settings file) become this set's own. True if any did.</summary>
		public bool Fill(int cols, int rows, int scale, bool tableOn, int tableLenCm, int tableDepthCm, float tableDrop, float tableForward)
		{
			bool changed = false;
			if (Cols <= 0) { Cols = cols > 0 ? cols : SetDefaults.Cols; changed = true; }
			if (Rows <= 0) { Rows = rows > 0 ? rows : SetDefaults.Rows; changed = true; }
			if (ScalePercent <= 0) { ScalePercent = scale > 0 ? scale : SetDefaults.ScalePercent; changed = true; }
			if (TableOn == 0) { TableOn = tableOn ? 1 : -1; changed = true; }
			if (TableLengthCm == 0) { TableLengthCm = tableLenCm > 0 ? tableLenCm : -1; changed = true; } // -1 = as long as the board
			if (TableDepthCm <= 0) { TableDepthCm = tableDepthCm > 0 ? tableDepthCm : SetDefaults.TableDepthCm; changed = true; }
			if (!TableHeightSet) { TableHeightSet = true; TableHeight = -tableDrop; changed = true; }
			if (!TableForwardSet) { TableForwardSet = true; TableForward = tableForward; changed = true; }
			return changed;
		}
	}

	/// <summary>What a new page set gets. The cell size is fixed: items are shown at real size in 20 cm cells.</summary>
	internal static class SetDefaults
	{
		public const int Cols = 8, Rows = 6, ScalePercent = 100, TableDepthCm = 45;
		public const float TableDrop = 0.14f, TableForward = 0.02f;
		public const float CellMeters = 0.20f, FitMargin = 0.88f;
	}

	[Serializable]
	public class StashPage
	{
		public List<StashEntry> Entries = new List<StashEntry>();
	}

	/// <summary>
	/// One stored item. The item itself is kept as an H3VR VaultFile (the same format the game's
	/// Vault / scene saves use), serialized to JSON, so attachments, magazines and rounds are kept.
	/// A field added here or to PartState must be added to StashText too (it says so in the log until it is).
	/// </summary>
	[Serializable]
	public class StashEntry
	{
		public string Id;
		// Footprint on the grid (top-left cell, size in cells, already rotated)
		public int X;
		public int Y;
		public int W;
		public int H;
		// Rotation of the item relative to the board (snapped to 90 degree steps)
		public Quaternion LocalRot = Quaternion.identity;
		public string ItemID;
		public string DisplayName;
		public string VaultJson;
		// Shown on the board only (filled in when the item is placed or shown). Older files do not have them.
		public string Caliber;
		public int Capacity;   // magazine / clip / speedloader: most rounds it takes (0 = none, or not read yet)
		public float LongCm;   // measured size in the placed direction, longer side
		public float ShortCm;  // shorter side
		public int SizeRev;    // size rules its footprint was last measured with (older: measured again without keeping it)
		public int ItemKB;     // the whole item's textures and models (KB), read while it was shown; 0 = not read yet
		// Things the game's Vault format does not keep:
		// rounds held together with this one ("ItemID|class"), like a palmed stack
		public List<string> Proxies = new List<string>();
		// state of moving parts such as folding stocks
		public List<PartState> Parts = new List<PartState>();

		// What VaultJson is made of, read once per text (Board.StoredIds); not saved
		[NonSerialized] internal string IdsFrom;
		[NonSerialized] internal List<string> Ids;
		[NonSerialized] internal int ObjectCount;

		/// <summary>A copy that does not change with this one (StashText).</summary>
		internal StashEntry Copy()
		{
			StashEntry e = (StashEntry)MemberwiseClone();
			if (Proxies != null) e.Proxies = new List<string>(Proxies);
			if (Parts != null)
			{
				e.Parts = new List<PartState>(Parts.Count);
				foreach (PartState p in Parts) e.Parts.Add(p != null ? p.Copy() : null);
			}
			return e;
		}
	}

	/// <summary>Saved state of one moving part (a folding stock, ...): its fields and the pose of the pieces it moves.</summary>
	[Serializable]
	public class PartState
	{
		public string Path;   // from the item's root, "" = the root itself
		public string Type;   // component type name
		public int Index;     // n-th component of that type on that object
		public List<string> Values = new List<string>(); // "kind:name=value"

		internal PartState Copy()
		{
			PartState p = (PartState)MemberwiseClone();
			if (Values != null) p.Values = new List<string>(Values);
			return p;
		}
	}
}
