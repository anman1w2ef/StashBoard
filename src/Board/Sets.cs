using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Page sets: the set list (a drop-down list under the board's selector and in windows), choosing, adding, moving, renaming
	/// and deleting sets (OPTIONS > SET OPTIONS > PAGE SETS).
	/// </summary>
	public partial class Board
	{
		// ---------- set list (drop-down) ----------

		private void ToggleDropdown()
		{
			if (_dropdownOpen && _ddAnchor == _groupButton) CloseDropdown();
			else
			{
				_ddPage = _groupIndex / SetRowsVisible; // open on the page with the shown set
				OpenDropdownFor(_groupButton, _groupIndex, SelectGroup);
			}
		}

		private void OpenDropdownFor(BoardButton anchor, int selected, Action<int> pick)
		{
			_ddAnchor = anchor;
			_ddSelected = selected;
			_ddPick = pick;
			_ddNames = _ddNotes = null;
			_ddWidth = 0f;
			OpenDropdown();
		}

		// another list than the sets: its names, what stands right of them, and how wide it is at least
		private List<string> _ddNames, _ddNotes;
		private float _ddWidth;

		/// <summary>A list of something else than the sets, opened the same way.</summary>
		private void OpenListFor(BoardButton anchor, float width, List<string> names, List<string> notes, int selected, Action<int> pick)
		{
			_ddAnchor = anchor;
			_ddSelected = selected;
			_ddPick = pick;
			_ddNames = names;
			_ddNotes = notes;
			_ddWidth = width;
			_ddPage = Mathf.Max(0, selected) / SetRowsVisible;
			OpenDropdown();
		}

		/// <summary>
		/// List of page sets (or of something else: OpenListFor) under the selector: 7 at a time. With more, a column on the right: up / down triangles change the page,
		/// the bar between shows where you are, and "1 - 7 of 9" under the list.
		/// </summary>
		private void OpenDropdown()
		{
			CloseDropdown();
			_dropdownOpen = true;
			_dropdownRoot = new GameObject("PageSetList");
			_dropdownRoot.transform.SetParent(transform, false);
			float u = _ui;
			int n = _ddNames != null ? _ddNames.Count : Data.Groups.Count;
			int pages = Mathf.Max(1, (n + SetRowsVisible - 1) / SetRowsVisible);
			_ddPage = Mathf.Clamp(_ddPage, 0, pages - 1);
			bool paged = n > SetRowsVisible;
			int rows = paged ? SetRowsVisible : n;
			float rh = 0.05f * u, gap = 0.004f * u, pad = 0.008f * u, sc = 0.05f * u, footH = paged ? 0.034f * u : 0f;
			BoardButton anchor = _ddAnchor ?? _groupButton;
			Action<int> pick = _ddPick ?? SelectGroup;
			float W = Mathf.Max(anchor.Size.x, _ddWidth);
			float gx = anchor.LocalPos.x + (anchor.Size.x - W) / 2f; // a wider list reaches out to the left
			float nameW = paged ? W - sc - gap * 2f : W;
			float nameX = gx - W / 2f + nameW / 2f;
			float colX = gx + W / 2f - sc / 2f;
			float top = anchor.LocalPos.y - anchor.Size.y / 2f - 0.006f * u; // top of the first row
			float listH = rows * rh + (rows - 1) * gap + footH + pad * 2f;
			top = Mathf.Max(top, _panelBot + 0.004f * u + listH - pad); // not below the panel
			{
				// backing panel with an accent line on top
				MakeMeshObject("ListBack", _dropdownRoot.transform, new Vector3(gx, top + pad - listH / 2f, -0.028f), OwnList(ListBackMesh(W + pad * 2f, listH)), _matDlgInset);
			}
			int first = _ddPage * SetRowsVisible;
			float y = top - rh / 2f;
			for (int k = 0; k < rows; k++)
			{
				int i = first + k;
				if (i >= n) break;
				int gi = i;
				float ry = y - k * (rh + gap);
				BoardButton b = AddButton(_ddNames != null ? _ddNames[i] : Data.Groups[i].Name, new Vector3(nameX, ry, -0.03f), new Vector2(nameW, rh), () => pick(gi), 1, _dropdownRoot.transform);
				b.Lit = i == (anchor == _groupButton ? _groupIndex : _ddSelected);
				// the name on the left, how much the set holds on the right
				string note;
				if (_ddNames != null) note = _ddNotes[i];
				else
				{
					StashGroup sg = Data.Groups[i];
					int sp = sg.Pages != null ? sg.Pages.Count : 0, si = 0;
					if (sg.Pages != null) foreach (StashPage spg in sg.Pages) if (spg != null && spg.Entries != null) si += spg.Entries.Count;
					note = L(sp + (sp == 1 ? " page   " : " pages   ") + si + (si == 1 ? " item" : " items"), sp + " ページ   " + si + " 個");
				}
				if (b.Label != null)
				{
					b.Label.anchor = TextAnchor.MiddleLeft;
					b.Label.transform.localPosition = new Vector3(nameX - nameW / 2f + 0.014f * u, ry, -0.032f);
					FitTextSize(b.Label, nameW * (_ddNames != null ? 0.72f : 0.56f));
				}
				TextMesh cnt = MakeText("SetCount", new Vector3(nameX + nameW / 2f - 0.014f * u, ry, -0.032f), 0.0021f * u, TextAnchor.MiddleRight);
				cnt.text = note;
				cnt.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat; // drawn on top, like the list's names
				cnt.color = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.9f);
				ToParent(cnt.gameObject, _dropdownRoot.transform);
			}
			if (paged) BuildDropdownPager(top, rows, rh, gap, footH, sc, colX, nameX, nameW, first, n, pages);
			// in front of the items under it (thick ones reach far out, on the board and on the side panel's small page)
			float front = FrontOfItemsIn(gx - W / 2f - pad, gx + W / 2f + pad, top + pad - listH, top + pad);
			float dz = Mathf.Min(0f, front + 0.028f - 0.012f / Mathf.Max(0.01f, _scale));
			if (dz < 0f)
			{
				_dropdownRoot.transform.localPosition = new Vector3(0f, 0f, dz);
				foreach (BoardButton b in _buttons) if (b.Layer == 1) b.LocalPos += new Vector3(0f, 0f, dz);
			}
		}

		/// <summary>
		/// The side toward you (board local z, 0 = the board's face) of the items whose cards lie in the given area (board local),
		/// on this board and on its side panel's small page.
		/// </summary>
		private float FrontOfItemsIn(float x0, float x1, float y0, float y1)
		{
			float front = 0f;
			foreach (Displayed d in _displayed.Values)
			{
				if (d == null || d.Obj == null || d.Entry == null) continue;
				Vector2 c = FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
				float hw = d.Entry.W * _cs / 2f, hh = d.Entry.H * _cs / 2f;
				if (c.x + hw < x0 || c.x - hw > x1 || c.y + hh < y0 || c.y - hh > y1) continue;
				front = Mathf.Min(front, d.FrontZ);
			}
			Board m = _miniBoard;
			if (m != null && !m._closing)
			{
				foreach (Displayed d in m._displayed.Values)
				{
					if (d == null || d.Obj == null || d.Entry == null) continue;
					Vector2 c = m.FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
					float hw = d.Entry.W * m._cs / 2f, hh = d.Entry.H * m._cs / 2f;
					Vector3 a = transform.InverseTransformPoint(m.transform.TransformPoint(new Vector3(c.x - hw, c.y - hh, d.FrontZ)));
					Vector3 b = transform.InverseTransformPoint(m.transform.TransformPoint(new Vector3(c.x + hw, c.y + hh, d.FrontZ)));
					if (Mathf.Max(a.x, b.x) < x0 || Mathf.Min(a.x, b.x) > x1 || Mathf.Max(a.y, b.y) < y0 || Mathf.Min(a.y, b.y) > y1) continue;
					front = Mathf.Min(front, a.z);
				}
			}
			return front;
		}

		/// <summary>The page column of a long set list: up, bar, down, and "1 - 7 of 9" under the list.</summary>
		private void BuildDropdownPager(float top, int rows, float rh, float gap, float footH, float sc, float colX, float nameX, float nameW, int first, int n, int pages)
		{
			float u = _ui;
			// page column: up, bar, down
			EnsureListArrows();
			float upY = top - rh / 2f;
			float downY = top - rows * rh - (rows - 1) * gap - footH + rh / 2f;
			bool canUp = _ddPage > 0, canDown = _ddPage < pages - 1;
			BoardButton bu = AddButton("", new Vector3(colX, upY, -0.03f), new Vector2(sc, rh), () => { if (_ddPage > 0) { _ddPage--; OpenDropdown(); } }, 1, _dropdownRoot.transform);
			AttachIcon(bu, canUp ? _ddUp : _ddUpDim);
			if (!canUp) bu.HoverMat = bu.Normal;
			BoardButton bd = AddButton("", new Vector3(colX, downY, -0.03f), new Vector2(sc, rh), () => { if (_ddPage < pages - 1) { _ddPage++; OpenDropdown(); } }, 1, _dropdownRoot.transform);
			AttachIcon(bd, canDown ? _ddDown : _ddDownDim);
			if (!canDown) bd.HoverMat = bd.Normal;
			{
				// bar: track and the part for this page
				float t0 = upY - rh / 2f - gap * 1.5f, t1 = downY + rh / 2f + gap * 1.5f;
				MakeMeshObject("PageBar", _dropdownRoot.transform, new Vector3(colX, 0f, -0.032f), OwnList(PageBarMesh(t0, t1, _ddPage, pages, n)), _matDlgIcon);
			}
			// "1 - 7 of 9" under the list
			float footY = top - rows * rh - (rows - 1) * gap - footH / 2f;
			TextMesh ft = MakeText("ListCount", new Vector3(nameX + nameW / 2f, footY, -0.032f), 0.0022f * u, TextAnchor.MiddleRight);
			ft.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + SetRowsVisible) + " of " + n;
			ft.color = _pal.Muted;
			ToParent(ft.gameObject, _dropdownRoot.transform);
		}

		private void CloseDropdown()
		{
			_dropdownOpen = false;
			_buttons.RemoveAll(b => b.Layer == 1);
			if (_dropdownRoot != null) Destroy(_dropdownRoot);
			_dropdownRoot = null;
			FreeOwned(_ownedList);
		}

		private void SelectGroup(int i)
		{
			CloseDropdown();
			if (i == _groupIndex || i < 0 || i >= Data.Groups.Count) return;
			StashGroup ng = Data.Groups[i];
			if (SetCols(ng) != _cols || SetRows(ng) != _rows || SetScale(ng) != Mathf.RoundToInt(_scale * 100f))
			{
				// This set has its own grid / board size: rebuild the board for it
				HidePage();
				_sizeSel = i;
				Data.CurrentGroup = i;
				SaveSoon();
				Rebuild(false, i, ng.LastPage);
				return;
			}
			HidePage(true);
			_groupIndex = i;
			_sizeSel = i;
			Data.CurrentGroup = i;
			LoadTableSettings();
			BuildTable(); // this set's table
			ShowPage(Group.LastPage);
			StartPreload();
			SaveSoon();
			Flash(Group.Name);
		}

		/// <summary>New empty page set (from OPTIONS, page sets tab).</summary>
		private int AddGroup()
		{
			int n = Data.Groups.Count + 1;
			while (Data.Groups.Exists(g => g.Name == "Set" + n)) n++;
			StashGroup ng = StashGroup.New("Set" + n);
			ng.Pages.Add(new StashPage());
			Data.Groups.Add(ng);
			SaveSoon();
			return Data.Groups.Count - 1;
		}

		// ---------- set lists in windows ----------

		/// <summary>[ V | Set1 ] in the window: opens / closes the set list below it.</summary>
		private void DialogSetSelector(float x0, float x1, float y)
		{
			float u = _ui;
			float H = OptBtnH * u;
			BoardButton b = DialogButton(Data.Groups[_sizeSel].Name, new Vector3((x0 + x1) / 2f, y, -0.003f), new Vector2(x1 - x0, H), () =>
			{
				_optDdOpen = !_optDdOpen;
				if (_optDdOpen) _optDdPage = _sizeSel / SetRowsVisible;
				ShowOptions(_optTab);
			}, false);
			b.Lit = _optDdOpen;
			b.Label.anchor = TextAnchor.MiddleLeft;
			b.Label.transform.localPosition = new Vector3(x0 + 0.075f * u, y, b.Label.transform.localPosition.z);
			if (_sizeSel == _groupIndex) b.Label.color = ShownSetColor;
			MakeMeshObject("SelV", _modalRoot.transform, new Vector3(x0 + 0.032f * u, y, -0.0045f), OwnWindow(ArrowMesh(0.024f * u, 0.016f * u, _optDdOpen ? 0 : 2, new Color(0.92f, 0.93f, 0.90f, 1f))), _matDlgIcon);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color sc = new Color(0.92f, 0.93f, 0.90f, 0.55f);
			AddQuad(v, c, t, -0.0015f * u, -H * 0.31f, 0.0015f * u, H * 0.31f, sc, sc, sc, sc);
			Mesh m = OwnWindow(new Mesh());
			ApplyMesh(m, v, c, t);
			MakeMeshObject("SelSep", _modalRoot.transform, new Vector3(x0 + 0.058f * u, y, -0.0045f), m, _matDlgIcon);
		}

		/// <summary>Panel behind a set list (with an accent line on top).</summary>
		private Mesh ListBackMesh(float bw, float listH)
		{
			float u = _ui;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, bw, listH, 0.01f * u, new Color(0.05f, 0.055f, 0.06f, 0.96f), new Color(0.03f, 0.03f, 0.035f, 0.96f), true, 0.0022f * u, Color.Lerp(_pal.Muted, Color.black, 0.3f));
			AddQuad(v, c, t, -bw / 2f + 0.003f * u, listH / 2f - 0.0055f * u, bw / 2f - 0.003f * u, listH / 2f - 0.0025f * u, _pal.Accent, _pal.Accent, _pal.Accent, _pal.Accent);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		private void EnsureListArrows()
		{
			if (_ddUp != null) return;
			float ts = 0.024f * _ui;
			Color on = new Color(0.94f, 0.95f, 0.92f, 1f), off = new Color(0.40f, 0.42f, 0.40f, 1f);
			_ddUp = Own(ArrowMesh(ts * 1.2f, ts, 0, on));
			_ddDown = Own(ArrowMesh(ts * 1.2f, ts, 2, on));
			_ddUpDim = Own(ArrowMesh(ts * 1.2f, ts, 0, off));
			_ddDownDim = Own(ArrowMesh(ts * 1.2f, ts, 2, off));
		}

		/// <summary>Bar of a paged list: the track, and the part for the shown page.</summary>
		private Mesh PageBarMesh(float t0, float t1, int page, int pages, int n)
		{
			float u = _ui;
			float trackH = Mathf.Max(0.01f * u, t0 - t1);
			float thumbH = Mathf.Max(0.02f * u, trackH * SetRowsVisible / (float)Mathf.Max(1, n));
			float thumbTop = t0 - (pages > 1 ? (trackH - thumbH) * page / (pages - 1) : 0f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color track = new Color(1f, 1f, 1f, 0.18f), thumb = _pal.Accent;
			float tw = 0.004f * u, hw = 0.012f * u;
			AddQuad(v, c, t, -tw / 2f, t1, tw / 2f, t0, track, track, track, track);
			AddQuad(v, c, t, -hw / 2f, thumbTop - thumbH, hw / 2f, thumbTop, thumb, thumb, thumb, thumb);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>
		/// List of the page sets in the window (same as the board's set list): 7 at a time; with more, up / down triangles,
		/// the page bar between them and "1 - 7 of 9" under the list. cx / top / W in window units (W = inside width).
		/// </summary>
		private void DialogSetList(float cx, float top, float W, int sel, int shown, int page, Action<int> pick, Action<int> setPage)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			int pages = Mathf.Max(1, (n + SetRowsVisible - 1) / SetRowsVisible);
			page = Mathf.Clamp(page, 0, pages - 1);
			bool paged = n > SetRowsVisible;
			int rows = paged ? SetRowsVisible : n;
			float rh = 0.055f * u, gap = 0.006f * u, pad = 0.008f * u, sc = 0.055f * u, footH = paged ? 0.036f * u : 0f;
			float nameW = paged ? W - sc - gap * 2f : W;
			float nameX = cx - W / 2f + nameW / 2f;
			float colX = cx + W / 2f - sc / 2f;
			float listH = rows * rh + (rows - 1) * gap + footH + pad * 2f;
			MakeMeshObject("ListBack", _modalRoot.transform, new Vector3(cx, top - listH / 2f, -0.0015f), OwnWindow(ListBackMesh(W + pad * 2f, listH)), _matDlgInset);
			float rTop = top - pad;
			int first = page * SetRowsVisible;
			for (int k = 0; k < rows; k++)
			{
				int i = first + k;
				if (i >= n) break;
				int gi = i;
				BoardButton b = DialogButton(Data.Groups[i].Name, new Vector3(nameX, rTop - rh / 2f - k * (rh + gap), -0.003f), new Vector2(nameW, rh), () => pick(gi), false);
				b.Lit = i == sel;
				if (i == shown) b.Label.color = ShownSetColor; // the set shown on the board
			}
			if (!paged) return;
			EnsureListArrows();
			float upY = rTop - rh / 2f;
			float downY = rTop - rows * rh - (rows - 1) * gap + rh / 2f;
			bool canUp = page > 0, canDown = page < pages - 1;
			int pg = page;
			BoardButton bu = DialogButton("", new Vector3(colX, upY, -0.003f), new Vector2(sc, rh), () => { if (canUp) setPage(pg - 1); }, false);
			AttachIcon(bu, canUp ? _ddUp : _ddUpDim);
			if (!canUp) bu.HoverMat = bu.Normal;
			BoardButton bd = DialogButton("", new Vector3(colX, downY, -0.003f), new Vector2(sc, rh), () => { if (canDown) setPage(pg + 1); }, false);
			AttachIcon(bd, canDown ? _ddDown : _ddDownDim);
			if (!canDown) bd.HoverMat = bd.Normal;
			float t0 = upY - rh / 2f - gap * 1.5f, t1 = downY + rh / 2f + gap * 1.5f;
			MakeMeshObject("PageBar", _modalRoot.transform, new Vector3(colX, 0f, -0.0035f), OwnWindow(PageBarMesh(t0, t1, page, pages, n)), _matDlgIcon);
			TextMesh ft = DialogText("ListCount", new Vector3(nameX + nameW / 2f, rTop - rows * rh - (rows - 1) * gap - footH / 2f, -0.0025f), 0.0024f * u, TextAnchor.MiddleRight);
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + SetRowsVisible) + " of " + n;
			ft.color = _pal.Muted;
		}

		// ---------- OPTIONS: page sets tab ----------

		private void BuildSetsTab(float w, float top)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			_setSel = Mathf.Clamp(_setSel, 0, n - 1);
			int pages = (n + SetRowsVisible - 1) / SetRowsVisible;
			_setPage = Mathf.Clamp(_setPage, 0, Mathf.Max(0, pages - 1));
			// List (left), like the board's set list: 7 per page; green = shown on the board
			float listL = -w / 2f + 0.03f * u, listW = 0.46f * u;
			DialogSetList(listL + listW / 2f, top - 0.205f * u, listW - 0.016f * u, _setSel, _groupIndex, _setPage,
				gi => { _setSel = gi; ShowOptions(1); },
				p => { _setPage = p; ShowOptions(1); });
			float y0 = top - 0.255f * u;
			// Actions (right) on the selected set: triangles move it up / down in the list
			Vector2 isz = new Vector2(OptBtnH * u, OptBtnH * u);
			float bw = 0.26f * u;
			float ix = 0.10f * u;
			float bx = ix + isz.x / 2f + 0.02f * u + bw / 2f;
			float ry = y0;
			TriButton(new Vector3(ix, ry, -0.003f), isz, true, _setSel > 0, () => MoveGroup(_setSel, -1));
			DialogButton("ADD SET", new Vector3(bx, ry, -0.003f), new Vector2(bw, OptBtnH * u), () => { _setSel = AddGroup(); _setPage = _setSel / SetRowsVisible; ShowOptions(1); }, false);
			ry -= OptRowH * u;
			TriButton(new Vector3(ix, ry, -0.003f), isz, false, _setSel < n - 1, () => MoveGroup(_setSel, 1));
			DialogButton("RENAME", new Vector3(bx, ry, -0.003f), new Vector2(bw, OptBtnH * u), () => { _kbText = Data.Groups[_setSel].Name; _kbShift = false; _kbOpen = true; ShowOptions(1); }, false);
			ry -= OptRowH * u * 1.35f;
			float dl = ix - isz.x / 2f, dr = bx + bw / 2f;
			DialogButton("DELETE", new Vector3((dl + dr) / 2f, ry, -0.003f), new Vector2(dr - dl, OptBtnH * u), () => AskDeleteGroup(_setSel), true);
			// About the selected set (below the buttons)
			StashGroup g = Data.Groups[_setSel];
			int items = 0;
			foreach (StashPage p in g.Pages) items += p.Entries.Count;
			_optMsg.transform.localPosition = new Vector3(dl, ry - OptBtnH * u / 2f - 0.04f * u, -0.002f);
			_optMsg.anchor = TextAnchor.UpperLeft;
			_optMsg.alignment = TextAlignment.Left;
			_optMsg.text = g.Name + "\n" + g.Pages.Count + L(" page(s), ", " ページ、") + items + L(" item(s)\n", " アイテム\n") + SetCols(g) + " x " + SetRows(g) + ", " + SetScale(g) + " %"
				+ (_setSel == _groupIndex ? L("\nshown now", "\nいま表示中") : "");
		}

		/// <summary>Square window button with a triangle (up / down). Gray triangle = nothing to do.</summary>
		private BoardButton TriButton(Vector3 pos, Vector2 size, bool up, bool enabled, Action onPress)
		{
			BoardButton b = DialogButton("", pos, size, enabled ? onPress : () => { }, false);
			b.Name = up ? "TriUp" : "TriDown";
			if (_triUp == null)
			{
				float s = 0.032f * _ui;
				_triUp = Own(ArrowMesh(s * 1.2f, s, 0, new Color(0.94f, 0.95f, 0.92f, 1f)));
				_triDown = Own(ArrowMesh(s * 1.2f, s, 2, new Color(0.94f, 0.95f, 0.92f, 1f)));
				_triUpDim = Own(ArrowMesh(s * 1.2f, s, 0, new Color(0.40f, 0.42f, 0.40f, 1f)));
				_triDownDim = Own(ArrowMesh(s * 1.2f, s, 2, new Color(0.40f, 0.42f, 0.40f, 1f)));
			}
			AttachIcon(b, up ? (enabled ? _triUp : _triUpDim) : (enabled ? _triDown : _triDownDim));
			if (!enabled) b.HoverMat = b.Normal; // nothing to do: no highlight
			return b;
		}

		private void MoveGroup(int i, int delta)
		{
			int j = i + delta;
			if (j < 0 || j >= Data.Groups.Count) return;
			List<StashGroup> before = new List<StashGroup>(Data.Groups);
			StashGroup shown = Group;
			StashGroup a = Data.Groups[i];
			Data.Groups[i] = Data.Groups[j];
			Data.Groups[j] = a;
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			_setSel = j;
			_setPage = j / SetRowsVisible;
			_sizeSel = _groupIndex;
			SaveSoon();
			FixOthers(before);
			ShowOptions(1);
		}

		private void AskDeleteGroup(int i)
		{
			if (i < 0 || i >= Data.Groups.Count) return;
			StashGroup g = Data.Groups[i];
			string why = WhyNotDelete(g);
			if (why != null) { _optMsg.text = why; return; }
			int items = 0;
			foreach (StashPage p in g.Pages) items += p.Entries.Count;
			if (items == 0) { DeleteGroup(g); return; }
			// The set itself is kept, not its place in the list: another board may move, add or delete sets while this asks
			// (before 1.3.2-a17 the set at the old place was deleted, which could be another one).
			OpenConfirm("DELETE SET", L("Delete \"" + g.Name + "\"? (" + g.Pages.Count + " page(s), " + items + " item(s))\nCannot be undone.",
				"「" + g.Name + "」を削除しますか？（" + g.Pages.Count + " ページ、アイテム " + items + " 個）\n元に戻せません。"), "DELETE",
				() =>
				{
					string late = DeleteGroup(g);
					if (_closing) return;
					ShowOptions(1);
					if (late != null && _optMsg != null) _optMsg.text = late;
				}, () => ShowOptions(1));
		}

		/// <summary>Why the set cannot be deleted now (null: it can). Asked again when the delete is confirmed.</summary>
		private string WhyNotDelete(StashGroup g)
		{
			if (Data.Groups.Count <= 1) return L("The last set cannot be deleted.", "最後のセットは削除できません。");
			if (OtherShowsGroup(g, this)) return L("\"" + g.Name + "\" is open on another board. Close it there first.", "「" + g.Name + "」はほかのボードで開いています。先にそちらで閉じてください。");
			return null;
		}

		/// <summary>Deletes the set g (found again in the list); returns why not, or null when it was deleted or is gone already.</summary>
		private string DeleteGroup(StashGroup g)
		{
			int i = Data.Groups.IndexOf(g);
			if (i < 0) return null; // deleted on another board meanwhile
			string why = WhyNotDelete(g);
			if (why != null) return why;
			bool shownDeleted = i == _groupIndex;
			StashGroup shown = Group;
			List<StashGroup> before = new List<StashGroup>(Data.Groups);
			Data.Groups.RemoveAt(i);
			StashBoardPlugin.Log.LogInfo("Deleted page set " + g.Name + ".");
			_setSel = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
			_setPage = _setSel / SetRowsVisible;
			if (shownDeleted)
			{
				// The shown set is gone: show the next one (its size may differ, so rebuild the board)
				DiscardShownItems();
				int ng = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
				Data.CurrentGroup = ng;
				_sizeSel = ng;
				SaveSoon();
				_groupIndex = ng;
				FixOthers(before); // the sets after it moved up one: other boards find theirs again (before 1.3.2-a17 they kept the old place)
				Rebuild(_modal == ModalKind.Options, ng, Data.Groups[ng].LastPage);
				return null;
			}
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			_sizeSel = _groupIndex;
			SaveSoon();
			FixOthers(before);
			UpdateTexts();
			if (_modal == ModalKind.Options) ShowOptions(1);
			return null;
		}

		// ---------- keyboard for set names ----------

		private static readonly string[] KeyRows = { "1234567890", "QWERTYUIOP", "ASDFGHJKL-", "ZXCVBNM_.!" };

		private void BuildKeyboard(float w, float top, float h)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			TextMesh cap = DialogText("KbCaption", new Vector3(lx, top - 0.225f * u, -0.002f), 0.0026f * u, TextAnchor.MiddleLeft);
			cap.text = "New name for " + Data.Groups[_setSel].Name + ":";
			cap.color = new Color(0.70f, 0.73f, 0.78f, 1f);
			_kbField = DialogText("KbField", new Vector3(lx, top - 0.285f * u, -0.002f), 0.0042f * u, TextAnchor.MiddleLeft);
			float key = 0.068f * u, gap = 0.008f * u, kh = 0.058f * u;
			float y = top - 0.36f * u;
			foreach (string row in KeyRows)
			{
				float x = -(row.Length * key + (row.Length - 1) * gap) / 2f + key / 2f;
				foreach (char ch in row)
				{
					char c = ch;
					DialogButton(KeyLabel(c), new Vector3(x, y, -0.003f), new Vector2(key, kh), () => TypeKey(c), false);
					x += key + gap;
				}
				y -= kh + gap;
			}
			// SHIFT | SPACE | DEL | CLEAR, side by side without overlapping
			float[] widths = { 0.15f * u, 0.30f * u, 0.12f * u, 0.15f * u };
			string[] labels = { "SHIFT", "SPACE", "DEL", "CLEAR" };
			float total = gap * (widths.Length - 1);
			foreach (float wd in widths) total += wd;
			float sxk = -total / 2f;
			for (int k = 0; k < widths.Length; k++)
			{
				float cx = sxk + widths[k] / 2f;
				Action act;
				switch (k)
				{
					case 0: act = () => { _kbShift = !_kbShift; ShowOptions(1); }; break;
					case 1: act = () => TypeKey(' '); break;
					case 2: act = () => { if (_kbText.Length > 0) _kbText = _kbText.Substring(0, _kbText.Length - 1); UpdateKbField(); }; break;
					default: act = () => { _kbText = ""; UpdateKbField(); }; break;
				}
				BoardButton kbb = DialogButton(labels[k], new Vector3(cx, y, -0.003f), new Vector2(widths[k], kh), act, false);
				if (k == 0) kbb.Lit = _kbShift;
				sxk += widths[k] + gap;
			}
			// OK / CANCEL at the bottom (no CLOSE while typing)
			DialogButton("OK", new Vector3(-0.15f * u, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), ApplyRename, false);
			DialogButton("CANCEL", new Vector3(0.15f * u, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), () => { _kbOpen = false; ShowOptions(1); }, false);
			_optMsg.text = "";
			UpdateKbField();
		}

		private string KeyLabel(char c)
		{
			return char.IsLetter(c) && !_kbShift ? char.ToLowerInvariant(c).ToString() : c.ToString();
		}

		private void TypeKey(char c)
		{
			if (_kbText.Length >= 16) return;
			_kbText += char.IsLetter(c) && !_kbShift ? char.ToLowerInvariant(c) : c;
			UpdateKbField();
		}

		private void UpdateKbField()
		{
			if (_kbField != null) _kbField.text = _kbText + "_";
		}

		private void ApplyRename()
		{
			string name = _kbText.Trim();
			if (name.Length == 0) { if (_optMsg != null) _optMsg.text = L("Enter a name.", "名前を入力してください。"); return; }
			Data.Groups[_setSel].Name = name;
			SaveSoon();
			FixOthers(new List<StashGroup>(Data.Groups)); // their set name, in their windows and set lists too
			_kbOpen = false;
			UpdateTexts();
			ShowOptions(1);
		}
	}
}
