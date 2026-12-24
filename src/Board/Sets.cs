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
	/// and deleting sets (OPTIONS > SETS).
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
		/// the bar between shows where you are, and "1 - 7 / 9" under the list.
		/// </summary>
		private void OpenDropdown()
		{
			_labelUi = AmmoU;
			try { OpenDropdownNow(); }
			finally { _labelUi = 0f; }
		}

		private void OpenDropdownNow()
		{
			CloseDropdown();
			_dropdownOpen = true;
			_dropdownRoot = new GameObject("PageSetList");
			_dropdownRoot.transform.SetParent(transform, false);
			float u = AmmoU;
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
				b.BarLeft = true;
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
				cnt.color = WinQuiet;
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
			for (int k = 0; k < MiniKids; k++)
			{
				Board m = MiniKid(k);
				if (m == null) continue;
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

		/// <summary>The page column of a long set list: up, bar, down, and "1 - 7 / 9" under the list.</summary>
		private void BuildDropdownPager(float top, int rows, float rh, float gap, float footH, float sc, float colX, float nameX, float nameW, int first, int n, int pages)
		{
			float u = AmmoU;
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
			// "1 - 7 / 9" under the list
			float footY = top - rows * rh - (rows - 1) * gap - footH / 2f;
			TextMesh ft = MakeText("ListCount", new Vector3(nameX + nameW / 2f, footY, -0.032f), 0.0022f * u, TextAnchor.MiddleRight);
			ft.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + SetRowsVisible) + " / " + n;
			ft.color = WinQuiet;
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
				_setSel = i;
				Data.CurrentGroup = i;
				SaveSoon();
				Rebuild(false, i, ng.LastPage);
				return;
			}
			HidePage(true);
			_groupIndex = i;
			_setSel = i;
			Data.CurrentGroup = i;
			LoadTableSettings();
			BuildTable(); // this set's table
			ShowPage(Group.LastPage);
			StartPreload();
			SaveSoon();
			Flash(Group.Name);
		}

		/// <summary>New empty page set, right after the one chosen in OPTIONS (the user, a99; before, at the end); returns its place.</summary>
		private int AddGroup()
		{
			int n = Data.Groups.Count + 1;
			while (Data.Groups.Exists(g => g.Name == "Set" + n)) n++;
			StashGroup ng = StashGroup.New("Set" + n);
			ng.Pages.Add(new StashPage());
			List<StashGroup> before = new List<StashGroup>(Data.Groups);
			StashGroup shown = Group;
			int at = Mathf.Clamp(_setSel + 1, 0, Data.Groups.Count);
			Data.Groups.Insert(at, ng);
			KeepMiniSet(before);
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			SaveSoon();
			FixOthers(before);
			return at;
		}

		// ---------- set lists in windows ----------

		private Mesh ListBackMesh(float bw, float listH)
		{
			float u = AmmoU;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, bw, listH, 0.01f * u, WinBody, WinBody, true, 0.003f * u, WinRim);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		private void EnsureListArrows()
		{
			if (_ddUp != null) return;
			float ts = 0.024f * AmmoU;
			Color on = new Color(0.94f, 0.95f, 0.92f, 1f), off = new Color(0.40f, 0.42f, 0.40f, 1f);
			_ddUp = Own(ArrowMesh(ts * 1.2f, ts, 0, on));
			_ddDown = Own(ArrowMesh(ts * 1.2f, ts, 2, on));
			_ddUpDim = Own(ArrowMesh(ts * 1.2f, ts, 0, off));
			_ddDownDim = Own(ArrowMesh(ts * 1.2f, ts, 2, off));
		}

		/// <summary>Bar of a paged list: the track, and the part for the shown page.</summary>
		private Mesh PageBarMesh(float t0, float t1, int page, int pages, int n, int perPage = SetRowsVisible)
		{
			float u = AmmoU;
			float trackH = Mathf.Max(0.01f * u, t0 - t1);
			float thumbH = Mathf.Max(0.02f * u, trackH * perPage / (float)Mathf.Max(1, n));
			float thumbTop = t0 - (pages > 1 ? (trackH - thumbH) * page / (pages - 1) : 0f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color track = new Color(0f, 0f, 0f, 0.5f), thumb = Seen(_pal.Accent);
			float tw = 0.003f * u, hw = 0.008f * u;
			AddQuad(v, c, t, -tw / 2f, t1, tw / 2f, t0, track, track, track, track);
			AddQuad(v, c, t, -hw / 2f, thumbTop - thumbH, hw / 2f, thumbTop, thumb, thumb, thumb, thumb);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>
		/// List of the page sets in the window (same as the board's set list): perPage at a time; with more, up / down triangles,
		/// the page bar between them and "1 - 7 / 9" under the list. cx / top / W in window units (W = inside width).
		/// </summary>
		private void DialogSetList(float cx, float top, float W, int sel, int shown, int page, int perPage, Action<int> pick, Action<int> setPage)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			int pages = Mathf.Max(1, (n + perPage - 1) / perPage);
			page = Mathf.Clamp(page, 0, pages - 1);
			bool paged = n > perPage;
			int rows = paged ? perPage : n;
			float rh = ListRowH * u, gap = ListRowGap * u, pad = ListPad * u, sc = 0.045f * u, footH = paged ? ListFootH * u : 0f;
			float nameW = paged ? W - sc - gap * 2f : W;
			float nameX = cx - W / 2f + nameW / 2f;
			float colX = cx + W / 2f - sc / 2f;
			float listH = rows * rh + (rows - 1) * gap + footH + pad * 2f;
			MakeMeshObject("ListBack", _modalRoot.transform, new Vector3(cx, top - listH / 2f, -0.0015f), OwnWindow(ListBackMesh(W + pad * 2f, listH)), _matDlgInset);
			float rTop = top - pad;
			int first = page * perPage;
			for (int k = 0; k < rows; k++)
			{
				int i = first + k;
				if (i >= n) break;
				int gi = i;
				BoardButton b = DialogButton(Data.Groups[i].Name, new Vector3(nameX, rTop - rh / 2f - k * (rh + gap), -0.003f), new Vector2(nameW, rh), () => pick(gi), false);
				b.Lit = i == sel;
				b.BarLeft = true;
				// names at the left, as in the board's list
				b.Label.anchor = TextAnchor.MiddleLeft;
				b.Label.transform.localPosition = new Vector3(nameX - nameW / 2f + 0.018f * u, rTop - rh / 2f - k * (rh + gap), b.Label.transform.localPosition.z);
				FitTextSize(b.Label, (nameW - 0.032f * u) * _modalScale);
				if (i == shown) MarkShownSet(b);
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
			MakeMeshObject("PageBar", _modalRoot.transform, new Vector3(colX, 0f, -0.0035f), OwnWindow(PageBarMesh(t0, t1, page, pages, n, perPage)), _matDlgIcon);
			TextMesh ft = DialogText("ListCount", new Vector3(nameX + nameW / 2f, rTop - rows * rh - (rows - 1) * gap - footH / 2f, -0.0025f), 0.0024f * u, TextAnchor.MiddleRight);
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + perPage) + " / " + n;
			ft.color = WinQuiet;
		}

		// ---------- OPTIONS > SETS ----------

		/// <summary>SETS: the sets at the left (green: the one on the board) with what can be done with them, all settings of the chosen one at the right.</summary>
		private void BuildSetsPage(float top)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			_setSel = Mathf.Clamp(_setSel, 0, n - 1);
			_setPage = Mathf.Clamp(_setPage, 0, Mathf.Max(0, (n - 1) / ManageRows));
			float cx = SideL + SideW / 2f;
			DialogSetList(cx * u, top - OptBodyTop * u, (SideW - 2f * ListPad) * u, _setSel, _groupIndex, _setPage, ManageRows,
				gi => ChooseSet(gi), p => { _setPage = p; ShowOptions(SetsTab); });
			// under the list: what is done with the chosen set (the triangles move it in the list)
			const float bh = 0.045f, gap = 0.006f;
			float half = (SideW - gap) / 2f, y2 = top - (OptBodyBot - bh / 2f) * u, y1 = y2 + (bh + gap) * u;
			OptButton("ADD SET", SideL + half / 2f, y1, half, bh, () => ChooseSet(AddGroup()));
			float tw = (half - gap) / 2f, tx = SideL + half + gap + tw / 2f;
			TriButton(new Vector3(tx * u, y1, -0.003f), new Vector2(tw * u, bh * u), true, _setSel > 0, () => MoveGroup(_setSel, -1));
			TriButton(new Vector3((tx + tw + gap) * u, y1, -0.003f), new Vector2(tw * u, bh * u), false, _setSel < n - 1, () => MoveGroup(_setSel, 1));
			OptButton("RENAME", SideL + half / 2f, y2, half, bh, () => { _kbText = OptSet.Name; _kbShift = _kbCaps = false; _kbOpen = true; ShowOptions(SetsTab); });
			OptButton("DELETE", SideL + half + gap + half / 2f, y2, half, bh, () => AskDeleteGroup(_setSel), true);
			// right: its name, what is in it, its settings
			StashGroup g = OptSet;
			_geo = SideRow;
			const float x1 = 0.50f;
			float y = top - 0.200f * u;
			int items = 0;
			foreach (StashPage p in g.Pages) items += p.Entries.Count;
			TextMesh nm = DialogText("SetName", new Vector3(_geo.Lx * u, y, -0.002f), 0.0036f * u, TextAnchor.MiddleLeft);
			nm.text = g.Name;
			nm.fontStyle = FontStyle.Bold;
			FitTextSize(nm, 0.36f * u);
			TextMesh nt = DialogText("SetInfo", new Vector3(x1 * u, y, -0.002f), 0.0025f * u, TextAnchor.MiddleRight);
			nt.text = g.Pages.Count + L(g.Pages.Count == 1 ? " page, " : " pages, ", " ページ、") + items + L(items == 1 ? " item" : " items", " アイテム") + (_setSel == _groupIndex ? L(", on the board", "、表示中") : "");
			nt.color = WinQuiet;
			FitTextSize(nt, 0.33f * u);
			if (_setSel == _groupIndex) nm.color = ShownSetColor;
			float step = RowH * u, head = HeadStep * u;
			y -= head;
			SectionHead("SIZE", _geo.Lx, x1, y);
			y -= head;
			SizeRows(y);
			y -= 3f * step + head;
			SectionHead("AMMO", _geo.Lx, x1, y);
			y -= head;
			AmmoModeRow(y);
			y -= head;
			SectionHead("TABLE", _geo.Lx, x1, y);
			y -= head;
			TableRows(y);
			OptMsg(L("These settings are for the set chosen at the left. Point at a setting's name for a second to read about it.", "左で選んだセットだけの設定です。設定の名前を 1 秒指すと、説明が出ます。"));
		}

		private void ChooseSet(int i)
		{
			_setSel = i;
			_setPage = i / ManageRows;
			LoadSizeEdit(); // numbers not applied yet were for the other set
			ShowOptions(SetsTab);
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
			KeepMiniSet(before);
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			_setSel = j;
			_setPage = j / ManageRows;
			SaveSoon();
			FixOthers(before);
			ShowOptions(SetsTab);
		}

		private void AskDeleteGroup(int i)
		{
			if (i < 0 || i >= Data.Groups.Count) return;
			StashGroup g = Data.Groups[i];
			string why = WhyNotDelete(g);
			if (why != null) { OptMsg(why); return; }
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
					ShowOptions(SetsTab);
					if (late != null) OptMsg(late);
				}, () => ShowOptions(SetsTab));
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
			KeepMiniSet(before);
			StashBoardPlugin.Log.LogInfo("Deleted page set " + g.Name + ".");
			_setSel = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
			_setPage = _setSel / ManageRows;
			LoadSizeEdit();
			if (shownDeleted)
			{
				// The shown set is gone: show the next one (its size may differ, so rebuild the board)
				DiscardShownItems();
				int ng = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
				Data.CurrentGroup = ng;
				SaveSoon();
				_groupIndex = ng;
				FixOthers(before); // the sets after it moved up one: other boards find theirs again (before 1.3.2-a17 they kept the old place)
				Rebuild(_modal == ModalKind.Options, ng, Data.Groups[ng].LastPage);
				return null;
			}
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			SaveSoon();
			FixOthers(before);
			UpdateTexts();
			if (_modal == ModalKind.Options) ShowOptions(SetsTab);
			return null;
		}

		// ---------- keyboard for set names ----------

		// As a PC's (US) keyboard: each row a little further right than the one above, Shift and Caps at the left, Back / Enter / Shift
		// at the right (the user, 1.4.0-a97; until then four rows of ten under each other). No " < > \ : names are shown as rich text.
		private static readonly string[] KeyRows = { "`1234567890-", "qwertyuiop[]", "asdfghjkl", "zxcvbnm,." };
		private static readonly string[] KeyRowsShift = { "~!@#$%^&*()_", "QWERTYUIOP{}", "ASDFGHJKL", "ZXCVBNM,." };
		private static readonly float[] KeyRowX = { 0f, 1.5f, 1.75f, 2.25f }; // where a row's first key starts, in keys
		private const float KeyRowLen = 13.5f; // all rows' width, in keys

		private void BuildKeyboard(float top)
		{
			float u = _ui;
			float lx = -0.47f * u;
			TextMesh cap = DialogText("KbCaption", new Vector3(lx, top - 0.225f * u, -0.002f), 0.0026f * u, TextAnchor.MiddleLeft);
			cap.text = L("New name for " + OptSet.Name + ":", OptSet.Name + " の新しい名前：");
			cap.color = WinQuiet;
			_kbField = DialogText("KbField", new Vector3(lx, top - 0.285f * u, -0.002f), 0.0042f * u, TextAnchor.MiddleLeft);
			float pitch = 0.070f * u, gap = 0.007f * u, kh = 0.058f * u;
			float x0 = -KeyRowLen * pitch / 2f, y = top - 0.36f * u;
			// a key from column a to b (in keys)
			BoardButton put(string label, float a, float b, float ky, Action act) =>
				DialogButton(label, new Vector3(x0 + (a + b) / 2f * pitch, ky, -0.003f), new Vector2((b - a) * pitch - gap, kh), act, false);
			for (int r = 0; r < KeyRows.Length; r++)
			{
				float ky = y - r * (kh + gap);
				float at = KeyRowX[r];
				for (int k = 0; k < KeyRows[r].Length; k++, at += 1f)
				{
					char low = KeyRows[r][k], high = KeyRowsShift[r][k];
					// Caps: letters only, as on a PC; Shift with it turns them small again
					char c = (char.IsLetter(low) ? _kbShift != _kbCaps : _kbShift) ? high : low;
					put(c.ToString(), at, at + 1f, ky, () => TypeKey(c));
				}
				if (r == 0) put("BACK", at, KeyRowLen, ky, () => { if (_kbText.Length > 0) _kbText = _kbText.Substring(0, _kbText.Length - 1); UpdateKbField(); });
				else if (r == 2)
				{
					put("CAPS", 0f, KeyRowX[r], ky, () => { _kbCaps = !_kbCaps; ShowOptions(SetsTab); }).Lit = _kbCaps;
					put("ENTER", at, KeyRowLen, ky, ApplyRename);
				}
				else if (r == 3)
				{
					Action shift = () => { _kbShift = !_kbShift; ShowOptions(SetsTab); };
					put("SHIFT", 0f, KeyRowX[r], ky, shift).Lit = _kbShift;
					put("SHIFT", at, KeyRowLen, ky, shift).Lit = _kbShift;
				}
			}
			float ly = y - KeyRows.Length * (kh + gap);
			put("SPACE", 3.5f, 10f, ly, () => TypeKey(' '));
			put("CLEAR", 11.25f, KeyRowLen, ly, () => { _kbText = ""; UpdateKbField(); });
			// OK / CANCEL at the bottom (no CLOSE while typing)
			// (no CLOSE while typing)
			OptButton("OK", -0.15f, top - 0.80f * u, 0.26f, 0.065f, ApplyRename);
			OptButton("CANCEL", 0.15f, top - 0.80f * u, 0.26f, 0.065f, () => { _kbOpen = false; ShowOptions(SetsTab); });
			OptMsg("");
			UpdateKbField();
		}

		private void TypeKey(char c)
		{
			if (_kbText.Length < 16) _kbText += c;
			if (_kbShift && c != ' ')
			{
				_kbShift = false; // for one key; CAPS stays
				ShowOptions(SetsTab);
				return;
			}
			UpdateKbField();
		}

		private void UpdateKbField()
		{
			if (_kbField != null) _kbField.text = _kbText + "_";
		}

		private void ApplyRename()
		{
			string name = _kbText.Trim();
			if (name.Length == 0) { OptMsg(L("Enter a name.", "名前を入力してください。")); return; }
			StashGroup set = OptSet;
			if (Data.Groups.Exists(g => g != set && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
			{
				// scene saves and DELETED tell sets by their names
				OptMsg(L("Another set has this name.", "同じ名前のセットがあります。"));
				return;
			}
			set.Name = name;
			SaveSoon();
			FixOthers(new List<StashGroup>(Data.Groups)); // their set name, in their windows and set lists too
			_kbOpen = false;
			UpdateTexts();
			ShowOptions(SetsTab);
		}
	}
}
