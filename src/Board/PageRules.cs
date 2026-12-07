using System;
using FistVR;

namespace StashBoard
{
	/// <summary>
	/// What kind of page a board shows, and the rules that come with it: a page of a set (the stash), or the AMMO tab's slot;
	/// a bag's page is planned for 1.3.3 (ammo only for an ammo pouch, compartments for a backpack). What differs between them
	/// is decided here, in one place: until 1.3.2-a11 it was the flag _ammoSlot, checked in about 20 places of the board.
	/// Each board has its rules (_rules): a board opened from the wrist menu and the side panel's small page view show a set's
	/// pages (SetPageRules), the small board in the AMMO tab shows the slot (AmmoSlotRules).
	/// </summary>
	public partial class Board
	{
		// ---------- what kind of page a board shows ----------

		private enum PageKind { SetPage, AmmoSlot }

		private enum SaveTo { Stash, Ammo }

		private sealed class PageRules
		{
			public PageKind Kind;
			public StashGroup OwnGroup;   // pages in no set: this holds them (the AMMO slot's page); null: the board's set
			public PageLayout Fixed;      // its grid is always this (the AMMO slot: one cell); null: the set's grid
			public SaveTo SavesTo;        // the file its items are kept in
			public bool InSet;            // pages of a set: DELETED notes the set and page, its place moves with the set list
			public bool OneCell;          // every item takes one cell, whatever its size
			public bool ShrinkToFit;      // an item bigger than its cell is shown smaller (else at full size, reaching past it)
			public bool ShowFill;         // the card's corner says how full the magazine is
			public bool Icons;            // heavy items may wait as icons (ICONS)
			public bool RoundButtons;     // B / Y with a magazine or rounds puts single rounds onto the grid or takes them off
			public Func<FVRPhysicalObject, string> Refuses; // why an item may not go in; null: anything storable
			public Func<string> NoRoomText;  // the place is taken
			public Func<string> LetGoText;   // shown while placing instead of the item's size; null: its size

			public PageLayout LayoutOf(StashGroup g)
			{
				return Fixed ?? SetLayout(g);
			}
		}

		private static readonly PageRules SetPageRules = new PageRules
		{
			Kind = PageKind.SetPage,
			SavesTo = SaveTo.Stash,
			InSet = true,
			Icons = true,
			RoundButtons = true,
			NoRoomText = () => L("No space here", "ここには空きがありません"),
		};

		private static readonly PageRules AmmoSlotRules = new PageRules
		{
			Kind = PageKind.AmmoSlot,
			OwnGroup = Ammo.SlotGroup,
			Fixed = new PageLayout(1, 1),
			SavesTo = SaveTo.Ammo,
			OneCell = true,
			ShrinkToFit = true,
			ShowFill = true,
			Refuses = SlotRefuses,
			NoRoomText = () => L("Take out what is in it first", "先に中の物を取り出してください"),
			LetGoText = () => L("Let go: into the AMMO slot", "離すと、AMMO のスロットに入ります"),
		};

		private PageRules _rules = SetPageRules;

		/// <summary>This board is the AMMO tab's slot (a small board in the side panel, see AmmoPanel.cs).</summary>
		private bool IsAmmoSlot { get { return _rules.Kind == PageKind.AmmoSlot; } }

		/// <summary>Writes the file the page's items are kept in (ammo.json at once; stash.json in the background, see StashStore).</summary>
		private void SaveRulesFile(bool check)
		{
			if (_rules.SavesTo == SaveTo.Ammo)
			{
				_dirtyWhy = "";
				Ammo.Save();
				return;
			}
			Perf.SaveReason(_dirtyWhy);
			_dirtyWhy = "";
			StashBoardPlugin.Store.Save(check);
		}

		/// <summary>
		/// The page's file could not be written last time: tried again, and said on the top display. True: storing waits (the item
		/// stays in the world), so nothing is put where it would not be kept.
		/// </summary>
		private bool RulesFileBroken()
		{
			if (_rules.SavesTo == SaveTo.Ammo)
			{
				if (!Ammo.WriteFailed) return false;
				Ammo.Save();
				Flash(L("ammo.json could not be saved (see the log), so it was not put in.", "ammo.json を保存できなかったため、スロットに入れていません（ログを参照）。"));
				return true;
			}
			if (!StashBoardPlugin.Store.WriteFailed) return false;
			StashBoardPlugin.Store.Save();
			Flash(L("The stash file could not be saved (see the log), so the item was not stored.", "倉庫ファイルを保存できなかったため、アイテムはしまっていません（ログを参照）。"));
			return true;
		}
	}
}
