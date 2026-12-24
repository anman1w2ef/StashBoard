using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// What the bag in the BAG slot holds (the side panel's SIDE tab, MiniPanel.cs), as a list in place of the small page: item
	/// spawner pictures, as in DELETED, only to take things out: grip loads one into that hand, and it leaves the bag (the user,
	/// 1.4.0-a68; a38 .. a67 it was the bag's page, for putting in too, with what did not fit under it).
	/// Everything the bag holds is there, wherever it is kept: compartments, pouch slots, the speedloader slot, and what no longer
	/// fits the bag (Unplaced), also for a bag with only a speedloader or whose definition is gone. What a pouch in it holds is
	/// not: the pouch is taken out, and put into the slot itself. Nothing is loaded until it is taken, and no place changes.
	/// The cells, texts and taking are DELETED's (DeletedPanel.cs): each item is a DeletedItem with the bag's guid (BagId), kept
	/// for every board (one board's list shows what another one is loading).
	/// </summary>
	public partial class Board
	{
		private static readonly Dictionary<StashEntry, DeletedItem> _bagTakes = new Dictionary<StashEntry, DeletedItem>();
		private static readonly List<StashEntry> _bagListed = new List<StashEntry>();
		private readonly List<DelCell> _bagCells = new List<DelCell>();
		private TextMesh _bagListName, _bagListPageText, _bagListEmpty;
		private int _bagListPage;
		private string _bagListFor;          // the bag's guid, as drawn (null: draw it)
		private int _bagListRev, _bagListCount;
		private bool _bagListJa;
		private Palette _bagListPal;
		private float _bagListUnit;

		/// <summary>In place of the set and page rows and the page: the bag's name, [&lt;] PAGE 1 / 2 [&gt;], the pictures.</summary>
		private void BuildBagList(Transform mr, float yName, float yPage)
		{
			_miniBagRows = null;
			_bagListFor = null;
			if (!BagSlotWanted) return;
			float u = _ui, th = MiniRowH * u, mid = (_miniX0 + _miniX1) / 2f;
			_miniBagRows = new GameObject("BagList");
			_miniBagRows.transform.SetParent(mr, false);
			Transform br = _miniBagRows.transform;
			_bagListName = MakeText("BagListName", new Vector3(mid, yName, -0.003f), 0.0028f * u, TextAnchor.MiddleCenter);
			_bagListName.fontStyle = FontStyle.Bold;
			ToParent(_bagListName.gameObject, br);
			Vector2 ab = new Vector2(0.065f * u, th);
			AttachIcon(AddButton("", new Vector3(_miniX0 + ab.x / 2f, yPage, -0.002f), ab, () => StepBagList(-1), 0, br), _arrowLeft);
			AttachIcon(AddButton("", new Vector3(_miniX1 - ab.x / 2f, yPage, -0.002f), ab, () => StepBagList(1), 0, br), _arrowRight);
			_bagListPageText = MakeText("BagListPageNo", new Vector3(mid, yPage, -0.003f), 0.0028f * u, TextAnchor.MiddleCenter);
			_bagListPageText.fontStyle = FontStyle.Bold;
			ToParent(_bagListPageText.gameObject, br);
			BuildItemCells(br, _miniGridTop, _bagCells, it => { if (it != null) Flash(L("Grip takes it into your hand", "グリップで手に取ります")); });
			_bagListEmpty = MakeText("BagListEmpty", new Vector3(mid, (_miniGridTop + _miniBot) / 2f, -0.003f), 0.0022f * u, TextAnchor.MiddleCenter);
			_bagListEmpty.color = _pal.Muted;
			ToParent(_bagListEmpty.gameObject, br);
			_miniBagRows.SetActive(false);
		}

		private bool BagListShown { get { return _miniBagRows != null && _miniBagRows.activeInHierarchy; } }

		private int BagListPages(int items)
		{
			int per = Mathf.Max(1, _bagCells.Count);
			return Mathf.Max(1, (items + per - 1) / per);
		}

		private void StepBagList(int d)
		{
			int n = BagListPages(_bagListCount);
			_bagListPage = ((_bagListPage + d) % n + n) % n;
			_bagListRev = -1;
		}

		/// <summary>Every frame while a bag is in the BAG slot (UpdateMini): draws the list when it changed; what is pointed at.</summary>
		private void UpdateBagList(string guid)
		{
			BagData b = Bags.Find(guid); // null: nothing was ever put into it
			int n = Bags.CountOf(b);
			if (_bagListFor != guid || _bagListRev != Deleted.Rev || _bagListCount != n || _bagListJa != Ja || (object)_bagListPal != (object)_pal || _bagListUnit != TextUnit())
			{
				if (_bagListFor != guid) _bagListPage = 0;
				_bagListFor = guid;
				_bagListRev = Deleted.Rev; // counts what is being loaded here too (TakeDone)
				_bagListCount = n;
				_bagListJa = Ja;
				_bagListPal = _pal;
				_bagListUnit = TextUnit();
				FillBagList(guid, b);
			}
			PointAtCells(_bagCells);
		}

		private void FillBagList(string guid, BagData b)
		{
			Bags.ListOf(b, _bagListed);
			// wrappers of items no longer there
			List<StashEntry> gone = null;
			foreach (KeyValuePair<StashEntry, DeletedItem> kv in _bagTakes)
				if (!BeingTaken(kv.Value) && !_bagListed.Contains(kv.Key)) (gone ?? (gone = new List<StashEntry>())).Add(kv.Key);
			if (gone != null) foreach (StashEntry e in gone) _bagTakes.Remove(e);

			int n = _bagListed.Count, pages = BagListPages(n);
			_bagListPage = Mathf.Clamp(_bagListPage, 0, pages - 1);
			string muted = ColorUtility.ToHtmlStringRGB(_pal.Muted);
			_bagListName.text = FitTextToWidth(_bagListName, SideBagName(), (_miniX1 - _miniX0) * 0.85f, TextUnit()) + "<size=44><color=#" + muted + ">   x" + n + "</color></size>";
			_bagListPageText.text = "<size=44><color=#" + muted + ">PAGE</color></size>  " + (_bagListPage + 1) + " / " + pages;
			_bagListEmpty.text = n == 0 ? L("This bag is empty.", "このバッグは空です。") : "";
			for (int i = 0; i < _bagCells.Count; i++)
			{
				int k = _bagListPage * _bagCells.Count + i;
				DeletedItem it = null;
				if (k < n && !_bagTakes.TryGetValue(_bagListed[k], out it)) _bagTakes[_bagListed[k]] = it = new DeletedItem { Item = _bagListed[k] };
				if (it != null) it.BagId = guid;
				try { FillDeletedCell(_bagCells[i], it); }
				catch (System.Exception ex) { StashBoardPlugin.Log.LogWarning("BAG slot: an item could not be drawn: " + ex.Message); }
			}
		}

		private static string SideBagName()
		{
			StashEntry e = Bags.Data.SideSlot.Count > 0 ? Bags.Data.SideSlot[0] : null;
			if (e == null) return "";
			BagDef def = Bags.DefOfId(e.ItemID);
			return def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : NameOf(e);
		}

		/// <summary>Where in the bag it is, for the top display and nameplate.</summary>
		private static string BagWhere(DeletedItem it)
		{
			BagData b = Bags.Find(it.BagId);
			string bag = SideBagName();
			if (b != null && b.AmmoSlot.Contains(it.Item)) return L("In the ammo panel's slot of " + bag, bag + " の弾薬パネルのスロット");
			if (b != null && b.Unplaced.Contains(it.Item)) return L("In " + bag + ", which has no room for it any more", bag + " に入りきらなくなった物");
			return L("In " + bag, bag + " の中");
		}

		// ---------- taking (DeletedPanel.cs) ----------

		private static string TakeLog(DeletedItem it)
		{
			return it.BagId != null ? "BAG slot: " : "Deleted items: ";
		}

		/// <summary>It is still in its list: in DELETED, or in the bag while that is in the BAG slot (out of it, its own panel has its items).</summary>
		private bool StillListed(DeletedItem it)
		{
			return it.BagId == null ? Deleted.Items.Contains(it) : it.BagId == SideBagGuid() && Bags.Holds(it.BagId, it.Item);
		}

		private static void TakenFromBag(DeletedItem it, StashEntry rest)
		{
			Bags.TakeOut(it.BagId, it.Item, rest);
			_bagTakes.Remove(it.Item);
			Deleted.Rev++; // the lists are drawn again
		}

		private void DropTakenFromBag()
		{
			foreach (DeletedItem it in _bagTakes.Values)
			{
				if (!ReferenceEquals(it.TakenBy, this)) continue;
				it.TakenBy = null;
				Deleted.Rev++;
			}
		}
	}
}
