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
	/// Windows: the OPTIONS window (its pages; GENERAL and the board's size here, the others in the files of their topic, the rows in
	/// OptionRows.cs), "Are you sure?" windows, and the shown items locked while a window is open.
	/// </summary>
	public partial class Board
	{
		// ---------- windows ----------

		/// <summary>
		/// Start a window in front of the board: the board behind is darkened and cannot be used
		/// (buttons, pointing, placing, taking items) until the window is closed.
		/// </summary>
		private Transform BeginModal(ModalKind kind, float w, float h, string title, Color titleColor)
		{
			CloseModal();
			CloseDropdown();
			EndAllDrags();
			_modal = kind;
			_modalRoot = new GameObject("Window");
			_modalRoot.transform.SetParent(transform, false);
			float u = _ui;
			// Centered on the whole board; made smaller if the board is smaller than the window (it may reach a little above
			// the board's top, never below its bottom edge, where the table is)
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			float k = Mathf.Min(1f, Mathf.Min((_trayTop - _trayBot + 0.08f * u) / (h + 0.02f * u), (trayR - _trayL) / (w + 0.02f * u)));
			float wcx = (_trayL + trayR) / 2f;
			float wcy = Mathf.Max((_trayTop + _trayBot) / 2f, _trayBot + 0.012f * u + h * k / 2f);
			_modalScale = k;
			_modalRoot.transform.localPosition = new Vector3(wcx, wcy, -0.24f);
			_modalRoot.transform.localScale = Vector3.one * k;
			// Darkened board, also stops the pointer from reaching the items behind
			float right = trayR + 0.08f * u;
			float left = _trayL - 0.08f * u;
			GameObject overlay = MakeQuad("Overlay", Vector3.zero, new Vector2((right - left) / k, (_trayTop - _trayBot + 0.2f * u) / k), _matOverlay);
			overlay.transform.SetParent(_modalRoot.transform, false);
			overlay.transform.localPosition = new Vector3(((left + right) / 2f - wcx) / k, ((_trayTop + _trayBot) / 2f - wcy) / k, 0.004f / k);
			AddPointable(overlay, BoardPointable.PointKind.Surface, null);
			// Window
			GameObject back = new GameObject("WindowBack");
			back.transform.SetParent(_modalRoot.transform, false);
			Mesh m = OwnWindow(new Mesh());
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			bool danger = kind == ModalKind.Confirm;
			Color bgTop = danger ? Seen(new Color(0.20f, 0.06f, 0.05f, 0.985f)) : WinBody;
			Color bgBot = danger ? Seen(new Color(0.13f, 0.04f, 0.035f, 0.985f)) : WinBody;
			Color rim = danger ? Seen(new Color(0.90f, 0.45f, 0.18f, 1f)) : WinRim;
			float wlw = (danger ? 0.002f : 0.006f) * u, band = 0.09f * u;
			AddRoundRect(v, c, t, Vector2.zero, w, h, (danger ? 0.012f : 0.004f) * u, bgTop, bgBot, true, wlw, rim);
			// title band and the accent line under it
			Color bandC = danger ? Seen(new Color(0.34f, 0.08f, 0.06f, 0.985f)) : Color.clear;
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band, w / 2f - wlw, h / 2f - 0.012f * u, bandC, bandC, bandC, bandC);
			Color acc = danger ? Seen(new Color(0.95f, 0.60f, 0.15f, 1f)) : WinRim;
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band - 0.0025f * u, w / 2f - wlw, h / 2f - band, acc, acc, acc, acc);
			if (danger)
			{
				// warning sign at the left of the title
				Color warn = new Color(1f, 0.72f, 0.15f, 1f);
				AddArrow(v, c, t, new Vector2(-w / 2f + 0.06f * u, h / 2f - band / 2f), 0.052f * u, 0.046f * u, 0, warn);
			}
			ApplyMesh(m, v, c, t);
			back.AddComponent<MeshFilter>().sharedMesh = m;
			MeshRenderer r = back.AddComponent<MeshRenderer>();
			r.sharedMaterial = _matDialog;
			r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			r.receiveShadows = false;
			TextMesh tt = DialogText("Title", new Vector3(0f, h / 2f - 0.045f * u, -0.002f), 0.0038f * u, TextAnchor.MiddleCenter);
			tt.text = title;
			tt.fontStyle = FontStyle.Bold;
			tt.color = titleColor;
			if (danger)
			{
				TextMesh ex = DialogText("WarnMark", new Vector3(-w / 2f + 0.06f * u, h / 2f - 0.09f * u / 2f - 0.004f * u, -0.003f), 0.0034f * u, TextAnchor.MiddleCenter);
				ex.text = "!";
				ex.fontStyle = FontStyle.Bold;
				ex.color = new Color(0.20f, 0.05f, 0.02f, 1f);
			}
			SetItemsLocked(true);
			return _modalRoot.transform;
		}

		private TextMesh DialogText(string name, Vector3 pos, float size, TextAnchor anchor)
		{
			TextMesh tm = MakeText(name, Vector3.zero, size, anchor);
			tm.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			tm.transform.SetParent(_modalRoot.transform, false);
			tm.transform.localPosition = pos;
			return tm;
		}

		private BoardButton DialogButton(string label, Vector3 pos, Vector2 size, Action onPress, bool danger)
		{
			// pos / size are in the window's own units; the window may be moved and made smaller
			float k = _modalScale;
			Vector3 world = _modalRoot.transform.localPosition + pos * k;
			size *= k;
			BoardButton b = AddButton(label, world, size, onPress, 2, _modalRoot.transform);
			b.Label.characterSize = size.y * 0.050f; // text size follows the button height
			if (danger) { b.Normal = _matDlgDanger; b.Renderer.sharedMaterial = _matDlgDanger; }
			return b;
		}

		/// <summary>Darker panel inside a window (groups its content).</summary>
		private void DialogInset(float cx, float cy, float w, float h)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, w, h, 0.004f * _ui, WinInset, WinInset, true, 0.004f * _ui, WinRim);
			Mesh m = OwnWindow(new Mesh());
			ApplyMesh(m, v, c, t);
			MakeMeshObject("Inset", _modalRoot.transform, new Vector3(cx, cy, -0.001f), m, _matDlgInset);
		}

		private void CloseModal()
		{
			ClearRows();
			_buttons.RemoveAll(b => b.Layer == 2);
			if (_modalRoot != null) Destroy(_modalRoot);
			_modalRoot = null;
			FreeOwned(_ownedWindow);
			_optMsg = null;
			_helpPlate = _helpLine = null;
			_helpOver = null;
			_presetButtons = null;
			if (_modal != ModalKind.None) SetItemsLocked(false);
			_modal = ModalKind.None;
		}

		/// <summary>"Are you sure?" window. Nothing else on the board works until one of its buttons is pressed.</summary>
		private void OpenConfirm(string title, string body, string okLabel, Action onOk)
		{
			OpenConfirm(title, body, okLabel, onOk, null);
		}

		private void OpenConfirm(string title, string body, string okLabel, Action onOk, Action onCancel)
		{
			float u = _ui;
			float w = 0.72f * u, h = 0.40f * u;
			BeginModal(ModalKind.Confirm, w, h, title, new Color(1f, 0.55f, 0.45f, 1f));
			TextMesh bt = DialogText("Body", new Vector3(0f, 0.02f * u, -0.002f), 0.0032f * u, TextAnchor.MiddleCenter);
			bt.alignment = TextAlignment.Center;
			bt.text = body;
			Vector2 bs = new Vector2(0.22f * u, 0.065f * u);
			DialogButton(okLabel, new Vector3(-0.14f * u, -h / 2f + 0.065f * u, -0.003f), bs, () => { CloseModal(); onOk(); }, true);
			DialogButton("CANCEL", new Vector3(0.14f * u, -h / 2f + 0.065f * u, -0.003f), bs, () => { CloseModal(); if (onCancel != null) onCancel(); }, false);
		}

		// ---------- OPTIONS window ----------

		private const float OptW = 1.08f, OptH = 1.0f; // UI units: as big as an 8 x 6 board, so it is not made smaller there
		private const int SetRowsVisible = 7;          // a set list on the board
		private const int ManageRows = 10;             // the set list in the window: as many as there is room for (the user, 1.4.0-a96)
		private const float ListRowH = 0.050f, ListRowGap = 0.005f, ListPad = 0.008f, ListFootH = 0.030f;
		private const int SetsTab = 1, GeneralTab = 6; // and PerfTab
		private const float OptBodyTop = 0.172f, OptBodyBot = 0.885f; // the pages, from the window's top down
		private const float SideL = -0.52f, SideW = 0.285f, BodyL = -0.222f, BodyR = 0.52f; // the list at the left; the settings right of it

		/// <summary>Gear button: options for the shown set.</summary>
		private void OpenOptionsFresh()
		{
			_setSel = _groupIndex;
			_setPage = _setSel / ManageRows;
			OpenOptions();
		}

		private void OpenOptions()
		{
			if (_modal != ModalKind.None && _modal != ModalKind.Options) return;
			_kbOpen = false;
			_helpPinned = null;
			LoadSizeEdit();
			ShowOptions(_optTab);
		}

		/// <summary>The set chosen in SETS.</summary>
		private StashGroup OptSet
		{
			get { return Data.Groups[Mathf.Clamp(_setSel, 0, Data.Groups.Count - 1)]; }
		}

		private void LoadSizeEdit()
		{
			StashGroup g = OptSet;
			_optCols = SetCols(g);
			_optRows = SetRows(g);
			_optScale = SetScale(g);
		}

		/// <summary>
		/// OPTIONS (since 1.4.0-a98; the user chose it out of four drawings): SETS (the sets at the left, all settings of the chosen one at
		/// the right), GENERAL (the same for all sets) and PERFORMANCE (this mod profile). tab: SetsTab, GeneralTab, PerfTab.
		/// The rows are in OptionRows.cs.
		/// </summary>
		private void ShowOptions(int tab)
		{
			_optTab = tab;
			float u = _ui;
			float w = OptW * u, h = OptH * u;
			BeginModal(ModalKind.Options, w, h, "OPTIONS", Color.white);
			float top = h / 2f;
			string[] names = { "SETS", "GENERAL", "PERFORMANCE" };
			int[] ids = { SetsTab, GeneralTab, PerfTab };
			float tw = (1.04f - 0.024f) / 3f;
			for (int k = 0; k < 3; k++)
			{
				int to = ids[k];
				BoardButton b = OptButton(names[k], (k - 1) * (tw + 0.012f), top - 0.130f * u, tw, 0.058f, () => { _kbOpen = false; ShowOptions(to); });
				b.Label.characterSize *= 1.15f;
				b.Lit = tab == to;
			}
			_optMsg = DialogText("Message", new Vector3(-0.5f * u, top - 0.941f * u, -0.002f), 0.0026f * u, TextAnchor.MiddleLeft);
			_optMsg.color = WinQuiet;
			_optShown = null;
			_helpPlate = _helpLine = null; // went with the old window
			_helpOver = null;
			int helpTab = tab * 10 + (tab == PerfTab ? _perfSub : 0);
			if (helpTab != _helpTab) _helpPinned = null; // a pressed name's text stays while its page is shown
			_helpTab = helpTab;
			float cy = top - (OptBodyTop + OptBodyBot) / 2f * u, ch = (OptBodyBot - OptBodyTop) * u;
			if (tab == SetsTab && _kbOpen)
			{
				DialogInset(0f, cy, 1.04f * u, ch);
				BuildKeyboard(top);
				return;
			}
			OptButton("CLOSE", 0.462f, top - 0.046f * u, 0.116f, 0.054f, CloseModal);
			if (tab == GeneralTab)
			{
				DialogInset(0f, cy, 1.04f * u, ch);
				BuildGeneralPage(top);
				return;
			}
			DialogInset((BodyL + BodyR) / 2f * u, cy, (BodyR - BodyL) * u, ch);
			if (tab == PerfTab) BuildPerfPage(top);
			else BuildSetsPage(top);
		}

		// ---------- GENERAL ----------

		private void BuildGeneralPage(float top)
		{
			float u = _ui, y = top - 0.200f * u, step = RowH * u, head = (HeadStep - 0.003f) * u; // the fullest page: a little closer (a102)
			const float x0 = -0.495f, x1 = 0.50f;
			_geo = WideRow;
			OptMsg(L("The same for all sets and profiles. Point at a setting's name for a second to read about it.", "全セット・全プロファイル共通です。設定の名前を 1 秒指すと、説明が出ます。"));
			SectionHead("POINTER", x0, x1, y);
			y -= head;
			PointerRow(y);
			y -= head;
			SectionHead("VISE", x0, x1, y);
			y -= head;
			ViseRows(y);
			y -= 2f * step + head;
			SectionHead("BAGS", x0, x1, y);
			y -= head;
			BagRows(y);
			y -= 5f * step + head;
			SectionHead("LANGUAGE", x0, x1, y);
			y -= head;
			LanguageRow(y);
		}

		// ---------- SETS: the board's size ----------

		private BoardButton _apply;

		/// <summary>Columns, rows and board size: used when APPLY is pressed (what is stored may be in the way).</summary>
		private void SizeRows(float y)
		{
			float u = _ui;
			Func<float, string> cells = v => Mathf.RoundToInt(v).ToString();
			StepRow("Columns", y, () => _optCols, v => { _optCols = Mathf.RoundToInt(v); RefreshApply(); }, 4, MaxCols, 4, MaxCols, 1, cells, SetDefaults.Cols, true);
			y -= RowH * u;
			StepRow("Rows", y, () => _optRows, v => { _optRows = Mathf.RoundToInt(v); RefreshApply(); }, 3, MaxRows, 3, MaxRows, 1, cells, SetDefaults.Rows, true);
			y -= RowH * u;
			StepRow("Board size", y, () => _optScale, v => { _optScale = Mathf.RoundToInt(v); RefreshApply(); }, MinScale, MaxScale, MinScale, MaxScale, 5,
				v => Mathf.RoundToInt(v) + " %", SetDefaults.ScalePercent, true);
			y -= RowH * u;
			EnsureRowMats();
			float x0 = _geo.Minus - CtlH / 2f, x1 = _geo.Plus + CtlH / 2f;
			_apply = OptButton("APPLY", (x0 + x1) / 2f, y, x1 - x0, CtlH, ApplySize);
			RefreshApply();
		}

		/// <summary>APPLY can be pressed (and stands out) only while the numbers are not the set's.</summary>
		private void RefreshApply()
		{
			if (_apply == null || _apply.Label == null) return;
			StashGroup g = OptSet;
			bool on = _optCols != SetCols(g) || _optRows != SetRows(g) || _optScale != SetScale(g);
			_apply.Disabled = !on;
			_apply.Normal = on ? _matSwitchOn : _matDlgButtonOff;
			_apply.HoverMat = on ? _matSwitchOnHover : _matDlgButtonOff;
			_apply.Label.color = on ? Color.white : Seen(new Color(0.42f, 0.43f, 0.39f, 1f));
			string t = on ? "APPLY: " + _optCols + " x " + _optRows + ", " + _optScale + " %" : "APPLY";
			if (_apply.Label.text != t) _apply.Label.text = t;
		}

		/// <summary>Give the chosen set its new size, unless one of its stored items would end up outside the grid.</summary>
		private void ApplySize()
		{
			StashGroup g = OptSet;
			for (int pi = 0; pi < g.Pages.Count; pi++)
				foreach (StashEntry e in g.Pages[pi].Entries)
					if (e.X + e.W > _optCols || e.Y + e.H > _optRows)
					{
						OptMsg(L("In the way: " + NameOf(e) + " (page " + (pi + 1) + "). Move it first.", NameOf(e) + "（" + (pi + 1) + " ページ）がはみ出します。先に移動してください。"));
						return;
					}
			g.Cols = _optCols;
			g.Rows = _optRows;
			g.ScalePercent = _optScale;
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Size of " + g.Name + ": " + _optCols + " x " + _optRows + " at " + _optScale + " %.");
			RebuildOthersShowing(g);
			if (_setSel == _groupIndex) Rebuild(true);
			else
			{
				OptMsg(L("Applied.", "反映しました。"));
				RefreshRows();
			}
		}

		// ---------- items locked while a window is open ----------

		/// <summary>While a window is open, the shown items (and their parts) cannot be picked up.</summary>
		private void SetItemsLocked(bool locked)
		{
			if (locked)
			{
				foreach (Displayed d in _displayed.Values) LockItem(d.Obj);
			}
			else
			{
				foreach (FVRPhysicalObject p in _lockedByUs) if (p != null) p.IsPickUpLocked = false;
				_lockedByUs.Clear();
			}
		}

		private void LockItem(FVRPhysicalObject o)
		{
			if (o == null) return;
			foreach (FVRPhysicalObject p in o.GetComponentsInChildren<FVRPhysicalObject>(true))
			{
				if (p == null || p.IsPickUpLocked) continue;
				p.IsPickUpLocked = true;
				_lockedByUs.Add(p);
			}
		}
	}
}
