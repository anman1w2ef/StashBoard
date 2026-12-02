using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The side panel's small page view (MINI PAGE / OFF at the panel's top). Top to bottom: the set (a drop-down list like
	/// the board's), the page (&lt; &gt;), and the page itself: a board of its own (a child of this one, without panel, page bar,
	/// handles, table or vise), shown small. Its items are the real items, made smaller; they are stored, taken and placed as
	/// on any board, and a page that is open on another board shows as icons there (as with two boards).
	/// </summary>
	public partial class Board
	{
		private const float MiniRowH = 0.042f;              // rows above the page (* _ui)

		// ---- on the board: the controls, and which set / page the small view shows
		private float _miniX0, _miniX1, _miniTop, _miniBot; // its area on the panel, above TRASH MODE (board local)
		private float _miniGridTop;                         // the page: from here down to _miniBot
		private int _miniView;                              // 1 = MINI PAGE, 0 = OFF
		private GameObject _miniRoot;                       // the set / page controls (hidden with OFF)
		private BoardButton _miniTabOn, _miniTabOff, _miniSetButton;
		private TextMesh _miniPageText;
		private StashGroup _miniGroup;
		private StashPage _miniPage;
		private Board _miniBoard;                           // the page itself (null while not shown)

		// ---- on the small view itself
		private Board _miniParent;                          // the board whose side panel shows this one
		private bool IsMini { get { return _miniParent != null; } }
		private string _pubTitle, _pubSub;                  // what the board's top display shows for it
		private Color _pubTitleColor, _pubSubColor;
		private int _pubFrame = -10;

		// ---------- the controls on the board's side panel ----------

		private void BuildMiniPanel(Transform pr)
		{
			float u = _ui;
			float th = MiniRowH * u;
			float yTab = _miniTop - th / 2f;
			_miniTabOn = AddButton("MINI PAGE", new Vector3(_miniX0 + 0.09f * u, yTab, -0.002f), new Vector2(0.18f * u, th), () => SetMiniView(1), 0, pr);
			_miniTabOff = AddButton("OFF", new Vector3(_miniX1 - 0.06f * u, yTab, -0.002f), new Vector2(0.12f * u, th), () => SetMiniView(0), 0, pr);

			_miniRoot = new GameObject("MiniPage");
			_miniRoot.transform.SetParent(pr, false);
			Transform mr = _miniRoot.transform;
			float ySet = yTab - th - 0.010f * u;
			float yPage = ySet - th - 0.006f * u;
			// set: [ V | Set2 ] opens the list of sets, as on the board
			float sw = _miniX1 - _miniX0;
			_miniSetButton = AddButton("", new Vector3(_miniX0 + sw / 2f, ySet, -0.002f), new Vector2(sw, th), ToggleMiniDropdown, 0, mr);
			_miniSetButton.Label.anchor = TextAnchor.MiddleLeft;
			_miniSetButton.Label.transform.localPosition = new Vector3(_miniX0 + 0.062f * u, ySet, -0.004f);
			MakeMeshObject("MiniSetV", mr, new Vector3(_miniX0 + 0.026f * u, ySet, -0.004f), ArrowMesh(0.020f * u, 0.013f * u, 2, new Color(0.92f, 0.93f, 0.90f, 1f)), _matIcon);
			ToParent(MakeQuad("MiniSetSeparator", new Vector3(_miniX0 + 0.048f * u, ySet, -0.0035f), new Vector2(0.003f * u, th * 0.62f), _matIcon), mr);
			// page: [<] PAGE 2 / 5 [>]
			Vector2 ab = new Vector2(0.065f * u, th);
			AttachIcon(AddButton("", new Vector3(_miniX0 + ab.x / 2f, yPage, -0.002f), ab, () => StepMiniPage(-1), 0, mr), _arrowLeft);
			AttachIcon(AddButton("", new Vector3(_miniX1 - ab.x / 2f, yPage, -0.002f), ab, () => StepMiniPage(1), 0, mr), _arrowRight);
			_miniPageText = MakeText("MiniPageNo", new Vector3((_miniX0 + _miniX1) / 2f, yPage, -0.003f), 0.0028f * u, TextAnchor.MiddleCenter);
			_miniPageKey = -1; // a new text: filled in again
			_miniPageText.fontStyle = FontStyle.Bold;
			ToParent(_miniPageText.gameObject, mr);
			_miniGridTop = yPage - th / 2f - 0.010f * u;

			// what it showed last time
			StashData d = Data;
			_miniView = d.MiniView > 0 ? 1 : 0;
			bool chosen = d.MiniSet >= 0 && d.MiniSet < d.Groups.Count;
			_miniGroup = chosen ? d.Groups[d.MiniSet] : Group;
			int pi = chosen ? d.MiniPage : Group.LastPage + 1; // first time: the page after the one the board opens on
			if (pi < 0 || pi >= _miniGroup.Pages.Count) pi = 0;
			_miniPage = _miniGroup.Pages[pi];
			ApplyMiniView();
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
			if (_miniRoot != null) _miniRoot.SetActive(_miniView == 1);
			if (_miniTabOn != null) _miniTabOn.Lit = _miniView == 1;
			if (_miniTabOff != null) _miniTabOff.Lit = _miniView != 1;
			if (_miniView != 1)
			{
				if (_dropdownOpen && _ddAnchor == _miniSetButton) CloseDropdown();
				CloseMini();
			}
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

		/// <summary>Every frame (the board): the small board is there while MINI PAGE is chosen and the panel is open.</summary>
		private int _miniPageKey = -1;
		private Palette _miniPageColor;

		private void UpdateMini()
		{
			if (IsMini || _miniRoot == null) return;
			CheckMiniChoice();
			bool want = _miniView == 1 && _panelOpen && !_closing && _miniRoot.activeInHierarchy;
			if (!want)
			{
				CloseMini();
				return;
			}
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
				_miniView = 0;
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

		/// <summary>Like Setup, for the small board on parent's side panel: only its cells and items.</summary>
		private void SetupMini(Board parent, int group, int page, float worldScale)
		{
			_miniParent = parent;
			_groupIndex = Mathf.Clamp(group, 0, Data.Groups.Count - 1);
			_cols = SetCols(Group);
			_rows = SetRows(Group);
			_cs = SetDefaults.CellMeters;
			_fit = SetDefaults.FitMargin;
			_edge = _cs * (1f - _fit);
			_bw = _cols * _cs;
			_bh = _rows * _cs;
			_scale = worldScale; // board units -> meters (its transform is scaled inside the board's)
			_gu = Mathf.Min(_cs, 0.14f) / 0.06f;
			_ui = _gu * Mathf.Min(1f, Mathf.Min(_cols / 12f, _rows / 8f));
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
