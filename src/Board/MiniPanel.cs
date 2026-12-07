using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The side panel's tabs (SIDE / AMMO / DELETED / OFF at its top; AMMO is in AmmoPanel.cs, DELETED in DeletedPanel.cs) and its
	/// small page view, SIDE PAGE. Top to bottom: the set (a drop-down list like the board's), the page (&lt; &gt;), and the page
	/// itself: a board of its own (a child of this one, without panel, page bar, handles, table or vise), shown small. Its items are
	/// the real items, made smaller; they are stored, taken and placed as on any board; with a page that is open on another board
	/// too, see Shared.cs. The AMMO tab's slot is a small board too (AmmoSlotRules, see PageRules.cs).
	/// </summary>
	public partial class Board
	{
		private const float MiniRowH = 0.042f;              // rows above the page (* _ui)

		// ---- on the board: the controls, and which set / page the small view shows
		private float _miniX0, _miniX1, _miniTop, _miniBot; // its area on the panel, above TRASH MODE (board local)
		private float _miniGridTop;                         // the page: from here down to _miniBot
		private float _panelBot;                            // the panel's bottom edge
		private int _miniView;                              // the tab: ViewOff (a board just opened), ViewSide, ViewAmmo, ViewDeleted
		private const int ViewOff = 0, ViewSide = 1, ViewDeleted = 2, ViewAmmo = 3; // written to Data.MiniView for versions before 1.3.0 (they open with it: any but 0 is SIDE)
		private GameObject _miniRoot;                       // the set / page controls (hidden with OFF)
		private BoardButton _miniTabOn, _miniTabOff, _miniSetButton;
		private TextMesh _miniPageText;
		private StashGroup _miniGroup;
		private StashPage _miniPage;
		private Board _miniBoard;                           // the page itself (null while not shown)

		// ---- on the small view itself
		// A small view shows only its cells and items: no panel, page bar, handles, table or vise, no preload, no top display
		// of its own (IsMini). Today each is on a board's side panel (_miniParent), which shows its messages, its nameplate
		// and what it points at, and lends it the bin, TRASH MODE and the lock while a window is open. A small view without a
		// parent (a bag's inventory, planned for 1.3.3) works without those: every use of the parent goes through Host,
		// ParentWindowOpen or a check for null. It still needs its own messages and nameplate then.
		private Board _miniParent;                          // the board whose side panel shows this one; null: none
		private bool _small;                                // a small view (SetupMini)
		private bool IsMini { get { return _small; } }
		/// <summary>The board whose top display and nameplate show this one's: the parent, else itself.</summary>
		private Board Host { get { return _miniParent ?? this; } }
		/// <summary>The parent has a window open (options, a question): its small view waits too.</summary>
		private bool ParentWindowOpen { get { return _miniParent != null && _miniParent._modal != ModalKind.None; } }
		private string _pubTitle, _pubSub;                  // what the board's top display shows for it
		private Color _pubTitleColor, _pubSubColor;
		private int _pubFrame = -10;

		// ---------- the controls on the board's side panel ----------

		private void BuildMiniPanel(Transform pr)
		{
			float u = _ui;
			float th = MiniRowH * u;
			float yTab = _miniTop - th / 2f;
			_miniTabOn = AddTab("SIDE", 0, yTab, ViewSide, pr);
			_miniTabAmmo = AddTab("AMMO", 1, yTab, ViewAmmo, pr);
			_miniTabDel = AddTab("DELETED", 2, yTab, ViewDeleted, pr);
			_miniTabOff = AddTab("OFF", TabPlaces - 1, yTab, ViewOff, pr);

			_miniRoot = new GameObject("MiniPage");
			_miniRoot.transform.SetParent(pr, false);
			Transform mr = _miniRoot.transform;
			float ySet = yTab - th - 0.010f * u;
			float yPage = ySet - th - 0.006f * u;
			// set: [ V | Set2 ] opens the list of sets, as on the board
			_miniSetButton = AddSelector("MiniSet", _miniX0, _miniX1, ySet, ToggleMiniDropdown, mr);
			// page: [<] PAGE 2 / 5 [>]
			Vector2 ab = new Vector2(0.065f * u, th);
			AttachIcon(AddButton("", new Vector3(_miniX0 + ab.x / 2f, yPage, -0.002f), ab, () => StepMiniPage(-1), 0, mr), _arrowLeft);
			AttachIcon(AddButton("", new Vector3(_miniX1 - ab.x / 2f, yPage, -0.002f), ab, () => StepMiniPage(1), 0, mr), _arrowRight);
			_miniPageText = MakeText("MiniPageNo", new Vector3((_miniX0 + _miniX1) / 2f, yPage, -0.003f), 0.0028f * u, TextAnchor.MiddleCenter);
			_miniPageKey = -1; // a new text: filled in again
			_miniPageText.fontStyle = FontStyle.Bold;
			ToParent(_miniPageText.gameObject, mr);
			_miniGridTop = yPage - th / 2f - 0.010f * u;

			// the set and page it showed last time (on this board when it is rebuilt or opened from a scene save, else on any board)
			StashData d = Data;
			BuildDeletedPanel(pr, yTab);
			BuildAmmoPanel(pr, yTab);
			int pi;
			if (_carried != null && _carried.MiniGroup != null && d.Groups.Contains(_carried.MiniGroup))
			{
				_miniGroup = _carried.MiniGroup;
				pi = _carried.MiniPage;
			}
			else
			{
				bool chosen = d.MiniSet >= 0 && d.MiniSet < d.Groups.Count;
				_miniGroup = chosen ? d.Groups[d.MiniSet] : Group;
				pi = chosen ? d.MiniPage : Group.LastPage + 1; // first time: the page after the one the board opens on
			}
			if (pi < 0 || pi >= _miniGroup.Pages.Count) pi = 0;
			_miniPage = _miniGroup.Pages[pi];
			ApplyMiniView();
		}

		private const int TabPlaces = 4; // all tabs are as wide, OFF is the last place

		private BoardButton AddTab(string label, int place, float y, int view, Transform pr)
		{
			float gap = 0.008f * _ui, w = (_miniX1 - _miniX0 - gap * (TabPlaces - 1)) / TabPlaces;
			BoardButton b = AddButton(label, new Vector3(_miniX0 + w / 2f + place * (w + gap), y, -0.002f), new Vector2(w, MiniRowH * _ui), () => SetMiniView(view), 0, pr);
			b.Label.characterSize = 0.0025f * _ui; // the longest name fits
			return b;
		}

		private void SetMiniView(int v)
		{
			_miniView = v;
			Data.MiniView = v;
			MarkDirty(3f);
			ApplyMiniView();
		}

		private void ApplyMiniView()
		{
			if (_miniRoot != null) _miniRoot.SetActive(_miniView == ViewSide);
			if (_delRoot != null) _delRoot.SetActive(_miniView == ViewDeleted);
			if (_ammoRoot != null) _ammoRoot.SetActive(_miniView == ViewAmmo);
			_ammoNext = 0f;
			if (_miniTabOn != null) _miniTabOn.Lit = _miniView == ViewSide;
			if (_miniTabAmmo != null) _miniTabAmmo.Lit = _miniView == ViewAmmo;
			if (_miniTabDel != null) _miniTabDel.Lit = _miniView == ViewDeleted;
			if (_miniTabOff != null) _miniTabOff.Lit = _miniView == ViewOff;
			SetDeleteAllAsk(false);
			// a list opened from another tab goes; the small board too (UpdateMini makes the one this tab shows)
			if (_dropdownOpen && _ddAnchor != null && _ddAnchor != _groupButton && !_ddAnchor.Renderer.gameObject.activeInHierarchy) CloseDropdown();
			if (_miniBoard != null && _miniView != (_miniBoard.IsAmmoSlot ? ViewAmmo : ViewSide)) CloseMini();
		}

		private void ToggleMiniDropdown()
		{
			if (_dropdownOpen && _ddAnchor == _miniSetButton) CloseDropdown();
			else
			{
				int sel = Data.Groups.IndexOf(_miniGroup);
				_ddPage = Mathf.Max(0, sel) / SetRowsVisible;
				OpenDropdownFor(_miniSetButton, sel, SelectMiniSet);
			}
		}

		private void SelectMiniSet(int i)
		{
			CloseDropdown();
			if (i < 0 || i >= Data.Groups.Count) return;
			StashGroup g = Data.Groups[i];
			if (g == _miniGroup) return;
			_miniGroup = g;
			_miniPage = g.Pages[Mathf.Clamp(g.LastPage, 0, g.Pages.Count - 1)];
			SaveMiniChoice();
			RecreateMini(); // its own grid size: a new small board
		}

		private void StepMiniPage(int d)
		{
			CheckMiniChoice();
			List<StashPage> ps = _miniGroup.Pages;
			int i = ((Mathf.Max(0, ps.IndexOf(_miniPage)) + d) % ps.Count + ps.Count) % ps.Count;
			_miniPage = ps[i];
			SaveMiniChoice();
			Board b = _miniBoard;
			if (b != null && !b._closing && b._groupRef == _miniGroup && b._pageIndex != i)
			{
				b.HidePage();
				b.ShowPage(i);
			}
		}

		private void SaveMiniChoice()
		{
			Data.MiniSet = Data.Groups.IndexOf(_miniGroup);
			Data.MiniPage = _miniGroup.Pages.IndexOf(_miniPage);
			MarkDirty(5f);
		}

		/// <summary>The set / page it shows still exist (sets and pages can be deleted).</summary>
		private void CheckMiniChoice()
		{
			if (_miniGroup == null || !Data.Groups.Contains(_miniGroup))
			{
				_miniGroup = Group;
				_miniPage = null;
			}
			if (_miniPage == null || !_miniGroup.Pages.Contains(_miniPage))
				_miniPage = _miniGroup.Pages[Mathf.Clamp(Data.MiniPage, 0, _miniGroup.Pages.Count - 1)];
		}

		/// <summary>Every frame (the board): the small board is there while SIDE (its page) or AMMO (its slot) is chosen and the panel is open.</summary>
		private int _miniPageKey = -1;
		private Palette _miniPageColor;

		private void UpdateMini()
		{
			if (IsMini || _miniRoot == null) return;
			CheckMiniChoice();
			bool side = _miniView == ViewSide && _panelOpen && !_closing && _miniRoot.activeInHierarchy;
			bool ammo = _miniView == ViewAmmo && _panelOpen && !_closing && _ammoRoot.activeInHierarchy;
			if (_miniBoard != null && (_miniBoard.IsAmmoSlot ? !ammo : !side)) CloseMini();
			if (ammo && _miniBoard == null) CreateSlot();
			if (!side) return;
			if (_miniBoard == null) CreateMini();
			Board b = _miniBoard;
			if (b != null && !b._closing && b._groupRef != null && b._pageRef != null && b._pageRef != _miniPage && b._groupRef.Pages.Contains(b._pageRef))
			{
				// it moved on by itself (pages added / deleted)
				_miniGroup = b._groupRef;
				_miniPage = b._pageRef;
				SaveMiniChoice();
			}
			string sn = _miniGroup.Name;
			if (_miniSetButton.Label.text != sn) _miniSetButton.Label.text = sn;
			int pk = (_miniGroup.Pages.IndexOf(_miniPage) + 1) * 10007 + _miniGroup.Pages.Count;
			if (pk != _miniPageKey || (object)_miniPageColor != (object)_pal || _miniPageText.text.Length == 0)
			{
				// made again only when the page, the page count or the colors change
				_miniPageKey = pk;
				_miniPageColor = _pal;
				_miniPageText.text = "<size=44><color=#" + ColorUtility.ToHtmlStringRGB(_pal.Muted) + ">PAGE</color></size>  " + (_miniGroup.Pages.IndexOf(_miniPage) + 1) + " / " + _miniGroup.Pages.Count;
			}
		}

		/// <summary>
		/// The small board: as wide as the panel (smaller if it would be too tall), just in front of the panel's screen.
		/// </summary>
		private void CreateMini()
		{
			int gi = Data.Groups.IndexOf(_miniGroup), pi = _miniGroup.Pages.IndexOf(_miniPage);
			if (gi < 0 || pi < 0) return;
			int cols = SetCols(_miniGroup), rows = SetRows(_miniGroup);
			float cs = SetDefaults.CellMeters;
			float mu = Mathf.Min(cs, 0.14f) / 0.06f * Mathf.Min(1f, Mathf.Min(cols / 12f, rows / 8f)); // its own _ui
			float edge = (0.006f + 0.012f) * mu; // screen margin + frame around its cells (its units)
			float aw = _miniX1 - _miniX0, ah = _miniGridTop - _miniBot;
			if (aw <= 0f || ah <= 0f) return;
			float k = aw / (cols * cs + edge * 2f);
			if ((rows * cs + edge * 2f) * k > ah) k = ah / (rows * cs + edge * 2f);
			GameObject go = new GameObject("StashBoardMini");
			go.transform.SetParent(transform, false);
			go.transform.localRotation = Quaternion.identity;
			go.transform.localScale = Vector3.one * k;
			go.transform.localPosition = new Vector3((_miniX0 + _miniX1) / 2f, _miniGridTop - (rows * cs / 2f + edge) * k, -0.004f);
			Board b = go.AddComponent<Board>();
			_miniBoard = b;
			try { b.SetupMini(this, gi, pi, _scale * k); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Side panel page: could not be shown: " + ex);
				_miniBoard = null;
				_miniView = ViewOff;
				ApplyMiniView();
				if (b != null) b.CloseBoard();
			}
		}

		private void CloseMini()
		{
			Board b = _miniBoard;
			_miniBoard = null;
			if (b != null && !b._closing) b.CloseBoard();
		}

		/// <summary>Made again next frame (another set, or its set's grid size changed).</summary>
		private void RecreateMini()
		{
			CloseMini();
		}

		// ---------- the small board itself ----------

		/// <summary>Like Setup, for the small board on parent's side panel: only its cells and items. slot: the AMMO tab's slot (AmmoPanel.cs).</summary>
		private void SetupMini(Board parent, int group, int page, float worldScale, bool slot = false)
		{
			_small = true;
			_miniParent = parent;
			_rules = slot ? AmmoSlotRules : SetPageRules;
			_groupIndex = Mathf.Clamp(group, 0, Data.Groups.Count - 1);
			_layout = _rules.LayoutOf(Group);
			_cols = _layout.Cols;
			_rows = _layout.Rows;
			_cs = SetDefaults.CellMeters;
			_fit = SetDefaults.FitMargin;
			_edge = _cs * (1f - _fit);
			_bw = _cols * _cs;
			_bh = _rows * _cs;
			_scale = worldScale; // board units -> meters (its transform is scaled inside the board's)
			_gu = Mathf.Min(_cs, 0.14f) / 0.06f;
			_ui = _gu * Mathf.Min(1f, Mathf.Min(_cols / 12f, _rows / 8f));
			if (slot)
			{
				// texts as big as on the board's grid (smaller in a small slot), a thin frame
				float k = worldScale / Mathf.Max(0.001f, parent._scale);
				_gu *= Mathf.Min(1f, parent._slotSize / 0.25f) / Mathf.Max(0.001f, k);
				_ui = SlotEdge / 0.018f * parent._ui / Mathf.Max(0.001f, k);
			}
			_pal = parent._pal;
			_panelOpen = false;
			ChoosePointLayer();
			BuildVisuals();
			HideForMini();
			_pageIndex = Mathf.Clamp(page, 0, Group.Pages.Count - 1);
			ShowPage(_pageIndex);
		}

		/// <summary>Only the cells, their frame and the trash mode glow stay: header, panel, page bar, handles, housing go.</summary>
		private void HideForMini()
		{
			HashSet<string> keep = new HashSet<string> { "Cells", "Screen", "FrameTop", "FrameBottom", "FrameLeft", "FrameRight", "TrashModeEffects" };
			foreach (Transform c in transform)
				if (c != null && !keep.Contains(c.name)) c.gameObject.SetActive(false);
			_handles.Clear();
			_rightHandle.Clear();
			_bottomHandle.Clear();
			_bottomHandleOff.Clear();
		}
	}
}
