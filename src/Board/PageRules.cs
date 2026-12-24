using System;
using FistVR;

namespace StashBoard
{
	/// <summary>
	/// What kind of page a board shows, and the rules that come with it: a page of a set (the stash), the AMMO tab's slot, or a
	/// bag's page (1.4.0: compartments, rounds only for an ammo pouch). What differs between them is decided here, in one place:
	/// until 1.3.2-a11 it was the flag _ammoSlot, checked in about 20 places of the board.
	/// Each board has its rules (_rules): a board opened from the wrist menu and the side panel's small page view show a set's
	/// pages (SetPageRules), the small board in the AMMO tab shows the slot (AmmoSlotRules), a bag's panel its page (BagRulesFor,
	/// in BagPanel.cs).
	/// </summary>
	public partial class Board
	{
		// ---------- what kind of page a board shows ----------

		// BagSlot: the SIDE tab's BAG slot (MiniPanel.cs; what the bag in it holds is a list, no page: BagList.cs)
		private enum PageKind { SetPage, AmmoSlot, Bag, BagSlot }

		private enum SaveTo { Stash, Ammo, Bags }

		private sealed class PageRules
		{
			public PageKind Kind;
			public StashGroup OwnGroup;   // pages in no set: this holds them (the AMMO slot's page, a bag's page); null: the board's set
			public PageLayout Fixed;      // its grid is always this (the AMMO slot: one cell; a bag: its definition's); null: the set's grid
			public SaveTo SavesTo;        // the file its items are kept in
			public bool InSet;            // pages of a set: DELETED notes the set and page, its place moves with the set list
			public bool OneCell;          // every item takes one cell, whatever its size
			public bool ShrinkToFit;      // an item bigger than its cell is shown smaller (else at full size, reaching past it)
			public bool InFront;          // items lie wholly in front of the cells, never reaching behind them (a bag: the bag is there)
			public float FrontMax;        // meters: items reach no farther in front of the cells than this, pushed back if they would (0: no limit; a bag's panel: its pouch windows are there)
			public bool ShowFill;         // the card's corner says how full the magazine is
			public bool Icons;            // heavy items may wait as icons (ICONS)
			public bool NoPlaces;         // no cells to put items on (a bag with only a speedloader): no place is shown for a held item (the user, a70)
			public bool RoundButtons;     // B / Y with a magazine or rounds puts single rounds onto the grid or takes them off
			public Func<FVRPhysicalObject, string> Refuses; // why an item may not go in; null: anything storable
			public int PouchSlotsFrom = -1;  // a bag: compartments from this index are pouch slots (one pouch each, shown smaller to fit)
			public Func<FVRPhysicalObject, string> PouchRefuses; // why an item may not go into a pouch slot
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

		/// <summary>A bag's speedloader slot (BagPanel.cs): as the AMMO slot, its page kept in bags.json.</summary>
		private static PageRules BagAmmoSlotRules(StashGroup g)
		{
			return new PageRules
			{
				Kind = PageKind.AmmoSlot,
				OwnGroup = g,
				Fixed = new PageLayout(1, 1),
				SavesTo = SaveTo.Bags,
				OneCell = true,
				ShrinkToFit = true,
				ShowFill = true,
				Refuses = SlotRefuses,
				NoRoomText = () => L("Take out what is in it first", "先に中の物を取り出してください"),
				LetGoText = () => L("Let go: into the ammo panel's slot", "離すと、弾薬パネルのスロットに入ります"),
			};
		}

		/// <summary>The SIDE tab's BAG slot (1.4.0-a38): one bag; the place above lists what it holds.</summary>
		private static PageRules BagSlotRules()
		{
			return new PageRules
			{
				Kind = PageKind.BagSlot,
				OwnGroup = Bags.SideSlotGroup,
				Fixed = new PageLayout(1, 1),
				SavesTo = SaveTo.Bags,
				OneCell = true,
				ShrinkToFit = true,
				Refuses = o => !Bags.IsBagLike(o) ? L("Only bags go here", "ここにはバッグだけが入ります") : null,
				NoRoomText = () => L("Take out the bag in it first", "先に、中のバッグを取り出してください"),
				LetGoText = () => L("Let go: into the BAG slot", "離すと、BAG スロットに入ります"),
			};
		}

		private PageRules _rules = SetPageRules;

		/// <summary>This board is the AMMO tab's slot (a small board in the side panel, see AmmoPanel.cs).</summary>
		private bool IsAmmoSlot { get { return _rules.Kind == PageKind.AmmoSlot; } }

		/// <summary>Writes the file the page's items are kept in (ammo.json / bags.json made at once; stash.json in the background, see StashStore).</summary>
		private void SaveRulesFile(bool check)
		{
			if (_rules.SavesTo == SaveTo.Ammo)
			{
				_dirtyWhy = "";
				Ammo.Save();
				return;
			}
			if (_rules.SavesTo == SaveTo.Bags)
			{
				_dirtyWhy = "";
				Bags.Save();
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
			if (_rules.SavesTo == SaveTo.Bags)
			{
				if (!Bags.WriteFailed) return false;
				Bags.Save();
				Flash(L("bags.json could not be saved (see the log), so it was not put in.", "bags.json を保存できなかったため、バッグに入れていません（ログを参照）。"));
				return true;
			}
			if (!StashBoardPlugin.Store.WriteFailed) return false;
			StashBoardPlugin.Store.Save();
			Flash(L("The stash file could not be saved (see the log), so the item was not stored.", "倉庫ファイルを保存できなかったため、アイテムはしまっていません（ログを参照）。"));
			return true;
		}
	}
}
