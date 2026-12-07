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
	/// Windows: the OPTIONS window (its tabs: SIZE here, the others in the files of their topic) and "Are you sure?" windows.
	/// Rows of settings, the (?) help, and the shown items locked while a window is open.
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
			Color bgTop = danger ? new Color(0.24f, 0.05f, 0.04f, 0.98f) : Color.Lerp(new Color(0.12f, 0.13f, 0.14f, 0.98f), _pal.Button, 0.35f);
			Color bgBot = danger ? new Color(0.11f, 0.02f, 0.02f, 0.98f) : new Color(0.06f, 0.065f, 0.07f, 0.98f);
			Color rim = danger ? new Color(1f, 0.62f, 0.20f, 1f) : Color.Lerp(_pal.Muted, Color.black, 0.25f);
			float wlw = 0.003f * u, band = 0.09f * u;
			AddRoundRect(v, c, t, Vector2.zero, w, h, 0.012f * u, bgTop, bgBot, true, wlw, rim);
			// title band and the accent line under it
			Color bandC = danger ? new Color(0.45f, 0.08f, 0.05f, 0.98f) : new Color(0f, 0f, 0f, 0.35f);
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band, w / 2f - wlw, h / 2f - 0.012f * u, bandC, bandC, bandC, bandC);
			Color acc = danger ? new Color(1f, 0.70f, 0.15f, 1f) : _pal.Accent;
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band - 0.0035f * u, w / 2f - wlw, h / 2f - band, acc, acc, acc, acc);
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
			TextMesh tt = DialogText("Title", new Vector3(0f, h / 2f - 0.045f * u, -0.002f), 0.0045f * u, TextAnchor.MiddleCenter);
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
			b.Label.characterSize = size.y * 0.062f; // text size follows the button height
			if (danger) { b.Normal = _matDlgDanger; b.Renderer.sharedMaterial = _matDlgDanger; }
			return b;
		}

		/// <summary>Darker panel inside a window (groups its content).</summary>
		private void DialogInset(float cx, float cy, float w, float h)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, w, h, 0.008f * _ui, new Color(0f, 0f, 0f, 0.30f), new Color(0f, 0f, 0f, 0.42f), true, 0.0018f * _ui, new Color(1f, 1f, 1f, 0.07f));
			Mesh m = OwnWindow(new Mesh());
			ApplyMesh(m, v, c, t);
			MakeMeshObject("Inset", _modalRoot.transform, new Vector3(cx, cy, -0.001f), m, _matDlgInset);
		}

		private void CloseModal()
		{
			_buttons.RemoveAll(b => b.Layer == 2);
			if (_modalRoot != null) Destroy(_modalRoot);
			_modalRoot = null;
			FreeOwned(_ownedWindow);
			_optColsText = _optRowsText = _optScaleText = _optMsg = null;
			_helpPinned = null;
			_helpPlate = null;
			_helpAt.Clear();
			_optAtOnce = _optAround = _optAroundThose = _optKept = _optIconFrom = null;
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

		// Options window layout (UI units): big enough to read, nothing overlapping
		private const float OptW = 0.96f, OptH = 1.0f, OptRowH = 0.075f, OptBtnH = 0.065f;
		private const int SetRowsVisible = 7;

		/// <summary>Gear button: options for the shown set.</summary>
		private void OpenOptionsFresh()
		{
			_optDdOpen = false;
			_sizeSel = _groupIndex;
			_setSel = _groupIndex;
			_setPage = _setSel / SetRowsVisible;
			OpenOptions();
		}

		private void OpenOptions()
		{
			if (_modal != ModalKind.None && _modal != ModalKind.Options) return;
			_kbOpen = false;
			if (_sizeSel < 0 || _sizeSel >= Data.Groups.Count) _sizeSel = _groupIndex;
			LoadSizeEdit();
			ShowOptions(_optTab);
		}

		private void LoadSizeEdit()
		{
			StashGroup g = Data.Groups[_sizeSel];
			_optCols = SetCols(g);
			_optRows = SetRows(g);
			_optScale = SetScale(g);
		}

		/// <summary>
		/// OPTIONS: SET OPTIONS (tabs SIZE / TABLE / AMMO, each for the set chosen in its set list), UNIVERSAL OPTIONS (tabs
		/// POINTER / VISE, the same for all sets), MANAGE SETS (add / rename / order / delete) and PERFORMANCE.
		/// tab: 0 size, 2 table, 3 ammo (SET OPTIONS), 6 pointer, 5 vise (UNIVERSAL OPTIONS), 1 manage sets, 4 performance.
		/// </summary>
		private void ShowOptions(int tab)
		{
			_optTab = tab;
			bool uni = IsUniTab(tab);
			if (tab != 1 && tab != PerfTab && !uni) _setTab = tab;
			if (uni) _uniTab = tab;
			float u = _ui;
			float w = OptW * u, h = OptH * u;
			BeginModal(ModalKind.Options, w, h, "OPTIONS", Color.white);
			float top = h / 2f;
			Vector2 t1 = new Vector2(0.215f * u, OptBtnH * u);
			const float tx = 0.228f;
			BoardButton bs = DialogButton("SET OPTIONS", new Vector3(-1.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(_setTab == 1 || _setTab == PerfTab || IsUniTab(_setTab) ? 0 : _setTab); }, false);
			bs.Lit = tab != 1 && tab != PerfTab && !uni;
			BoardButton bv = DialogButton("UNIVERSAL OPTIONS", new Vector3(-0.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(IsUniTab(_uniTab) ? _uniTab : PointerTab); }, false);
			bv.Lit = uni;
			BoardButton bp = DialogButton("MANAGE SETS", new Vector3(0.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(1); }, false);
			bp.Lit = tab == 1;
			BoardButton bf = DialogButton("PERFORMANCE", new Vector3(1.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(PerfTab); }, false);
			bf.Lit = tab == PerfTab;
			foreach (BoardButton fb in new[] { bs, bv, bp, bf }) FitButtonLabel(fb, t1.x * _modalScale * 0.86f);
			bool kb = tab == 1 && _kbOpen;
			float insetTop = top - 0.185f * u, insetBot = -h / 2f + 0.105f * u;
			if (tab == 1 && !kb) DialogInset(w / 4f + 0.01f * u, (insetTop + insetBot) / 2f, w / 2f - 0.045f * u, insetTop - insetBot); // actions (the list has its own panel)
			else DialogInset(0f, (insetTop + insetBot) / 2f, w - 0.05f * u, insetTop - insetBot);
			_optMsg = DialogText("Message", new Vector3(0f, -h / 2f + 0.15f * u, -0.002f), 0.0028f * u, TextAnchor.MiddleCenter);
			_optMsg.alignment = TextAlignment.Center;
			_optMsg.color = new Color(0.85f, 0.88f, 0.92f, 1f);
			_helpAt.Clear();
			_helpPlate = null; // went with the old window
			int helpTab = tab * 10 + (tab == PerfTab ? _perfSub : 0);
			if (helpTab != _helpTab) _helpPinned = null; // a pressed (?) stays while its tab is shown
			_helpTab = helpTab;
			if (!kb) DialogButton("CLOSE", new Vector3(0f, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), CloseModal, false);
			if (tab == 1)
			{
				if (kb) BuildKeyboard(w, top, h);
				else BuildSetsTab(w, top);
				return;
			}
			if (tab == PerfTab)
			{
				BuildPerfTab(w, top);
				return;
			}
			// second level: SIZE / TABLE / AMMO, or POINTER / VISE
			string[] subNames = uni ? new[] { "POINTER", "VISE", "LANGUAGE" } : new[] { "SIZE", "TABLE", "AMMO" };
			int[] subIds = uni ? new[] { PointerTab, ViseTab, LangTab } : new[] { 0, 2, 3 };
			Vector2 t2 = new Vector2(0.20f * u, 0.055f * u);
			for (int k = 0; k < subNames.Length; k++)
			{
				int id = subIds[k];
				BoardButton sb = DialogButton(subNames[k], new Vector3((k - (subNames.Length - 1) / 2f) * 0.215f * u, top - 0.235f * u, -0.003f), t2, () => { _optDdOpen = false; ShowOptions(id); }, false);
				sb.Lit = tab == id;
			}
			{
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				Color line = new Color(1f, 1f, 1f, 0.10f);
				float lw = w / 2f - 0.06f * u;
				AddQuad(v, c, t, -lw, -0.0012f * u, lw, 0.0012f * u, line, line, line, line);
				Mesh m = OwnWindow(new Mesh());
				ApplyMesh(m, v, c, t);
				MakeMeshObject("SubTabLine", _modalRoot.transform, new Vector3(0f, top - 0.282f * u, -0.0015f), m, _matDlgIcon);
			}
			if (tab == PointerTab)
			{
				BuildPointerTab(w, top - 0.335f * u);
				return;
			}
			if (tab == ViseTab)
			{
				BuildViseTab(w, top - 0.335f * u);
				return;
			}
			if (tab == LangTab)
			{
				BuildLangTab(w, top - 0.335f * u);
				return;
			}
			// which set: the same list as the board's set selector
			float lx = -w / 2f + 0.06f * u;
			float ySel = top - 0.335f * u;
			if (_sizeSel < 0 || _sizeSel >= Data.Groups.Count) _sizeSel = _groupIndex;
			TextMesh sl = DialogText("SetLabel", new Vector3(lx, ySel, -0.002f), 0.0034f * u, TextAnchor.MiddleLeft);
			sl.text = "Set";
			HelpDot(HelpX * u, ySel, "Set");
			float sx0 = (OptMinusX - 0.0425f) * u, sx1 = (OptResetX + 0.0325f) * u;
			DialogSetSelector(sx0, sx1, ySel);
			if (_optDdOpen)
			{
				_optDdPage = Mathf.Clamp(_optDdPage, 0, Mathf.Max(0, (Data.Groups.Count - 1) / SetRowsVisible));
				DialogSetList((sx0 + sx1) / 2f, ySel - OptBtnH * u / 2f - 0.008f * u, sx1 - sx0 - 0.016f * u, _sizeSel, _groupIndex, _optDdPage,
					gi => { _sizeSel = gi; _optDdOpen = false; LoadSizeEdit(); ShowOptions(_optTab); },
					p => { _optDdPage = p; ShowOptions(_optTab); });
				_optMsg.text = "";
				return;
			}
			float y0 = ySel - OptRowH * u * 1.3f;
			if (tab == 0) BuildSizeTab(w, y0);
			else if (tab == 2) BuildTableTab(w, y0);
			else BuildAmmoTab(w, y0);
		}

		private static readonly Color ShownSetColor = new Color(0.55f, 0.95f, 0.60f, 1f);

		/// <summary>The set chosen in the SET OPTIONS tabs.</summary>
		private StashGroup OptSet
		{
			get { return Data.Groups[Mathf.Clamp(_sizeSel < 0 ? _groupIndex : _sizeSel, 0, Data.Groups.Count - 1)]; }
		}

		// ---------- rows of settings ----------

		// columns of a setting row:  label ... (?) [-] value [+]  |  [reset]
		private const float OptMinusX = -0.08f, OptValX = 0.08f, OptPlusX = 0.24f, OptSepX = 0.33f, OptResetX = 0.40f, HelpX = -0.165f;

		private int _dimBtn0, _dimChild0;

		/// <summary>Rows made from here on may be dimmed by EndRows.</summary>
		private void BeginRows()
		{
			_dimBtn0 = _buttons.Count;
			_dimChild0 = _modalRoot != null ? _modalRoot.transform.childCount : 0;
		}

		private void EndRows(bool dim)
		{
			if (!dim || _modalRoot == null) return;
			HashSet<TextMesh> keep = new HashSet<TextMesh>();
			for (int i = _dimBtn0; i < _buttons.Count; i++)
			{
				BoardButton b = _buttons[i];
				if (b.Help != null) { if (b.Label != null) keep.Add(b.Label); continue; } // a (?)
				b.Disabled = true;
				b.Lit = false;
				if (_matDlgButtonOff != null && b.Renderer != null)
				{
					// dark and see-through, no lighting up when pointed at
					b.Normal = b.HoverMat = b.LitMat = _matDlgButtonOff;
					b.Renderer.sharedMaterial = _matDlgButtonOff;
				}
			}
			Transform r = _modalRoot.transform;
			for (int i = _dimChild0; i < r.childCount; i++)
			{
				TextMesh tm = r.GetChild(i).GetComponent<TextMesh>(); // row names, values and button labels (made beside their buttons)
				if (tm != null && !keep.Contains(tm)) tm.color = new Color(0.36f, 0.37f, 0.40f, tm.color.a * 0.75f);
			}
		}

		/// <summary>A setting's name: shrunk if it would reach its (?) at helpX.</summary>
		private TextMesh RowLabel(string label, float lx, float y, float helpX, string helpKey = null)
		{
			float u = _ui;
			TextMesh l = DialogText("Opt_" + label, new Vector3(lx, y, -0.002f), 0.0034f * u, TextAnchor.MiddleLeft);
			l.text = label;
			FitTextSize(l, helpX - OptBtnH * u * 0.31f - 0.012f * u - lx);
			HelpDot(helpX, y, helpKey ?? label); // its (?) text: RowHelp[helpKey], else RowHelp[label]
			return l;
		}

		private void ToggleRow(string label, float lx, float y, bool on, Action toggle)
		{
			float u = _ui;
			RowLabel(label, lx, y, HelpX * u);
			BoardButton b = DialogButton(on ? "ON" : "OFF", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), toggle, false);
			b.Lit = on;
		}

		private void OptionRow(string label, float lx, float y, Vector2 pm, out TextMesh value, Action minus, Action plus, Action reset, string helpKey = null)
		{
			float u = _ui;
			RowLabel(label, lx, y, HelpX * u, helpKey);
			DialogButton("-", new Vector3(OptMinusX * u, y, -0.003f), pm, minus, false);
			value = DialogText("OptValue_" + label, new Vector3(OptValX * u, y, -0.002f), 0.0038f * u, TextAnchor.MiddleCenter);
			DialogButton("+", new Vector3(OptPlusX * u, y, -0.003f), pm, plus, false);
			if (reset == null) return;
			// separator, then the reset button (back to the default)
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color sc = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.6f);
			AddQuad(v, c, t, -0.0012f * u, -pm.y * 0.45f, 0.0012f * u, pm.y * 0.45f, sc, sc, sc, sc);
			Mesh m = OwnWindow(new Mesh());
			ApplyMesh(m, v, c, t);
			MakeMeshObject("OptSep_" + label, _modalRoot.transform, new Vector3(OptSepX * u, y, -0.003f), m, _matDlgIcon);
			if (_resetIconDlg == null) _resetIconDlg = Own(ResetIconMesh(0.017f * u, 0.0042f * u, new Color(0.93f, 0.94f, 0.91f, 1f)));
			BoardButton rb = DialogButton("", new Vector3(OptResetX * u, y, -0.003f), new Vector2(OptBtnH * u, OptBtnH * u), reset, false);
			AttachIcon(rb, _resetIconDlg);
		}

		private void UpdateOptionTexts()
		{
			StashGroup g = _sizeSel >= 0 && _sizeSel < Data.Groups.Count ? Data.Groups[_sizeSel] : Group;
			if (_optColsText != null) _optColsText.text = _optCols + (_optCols != SetCols(g) ? " *" : "");
			if (_optRowsText != null) _optRowsText.text = _optRows + (_optRows != SetRows(g) ? " *" : "");
			if (_optScaleText != null) _optScaleText.text = _optScale + " %" + (_optScale != SetScale(g) ? " *" : "");
		}

		// ---------- (?) help (the texts are in Help.cs) ----------

		private int _helpTab = -1;
		private string _helpPinned;  // (?) pressed: its text stays until it is pressed again (or another one is)
		private Mesh _roundButtonMesh;
		private readonly Dictionary<BoardButton, Vector2> _helpAt = new Dictionary<BoardButton, Vector2>(); // (?) -> where it is in the window
		// the plate the pointed (?) shows, like an item's name window: in front of the window, next to the (?)
		private GameObject _helpPlate, _helpBack;
		private Mesh _helpMesh;
		private TextMesh _helpText;
		private Renderer _helpTextRenderer;
		private float _helpW = -1f, _helpH = -1f;
		private int _helpTextFrame;

		/// <summary>A round (?) button: pointing at it shows what the setting does on a plate (pressing keeps it shown).</summary>
		private void HelpDot(float x, float y, string key)
		{
			string help = HelpFor(key);
			if (help == null) return;
			float d = OptBtnH * _ui * 0.62f;
			BoardButton b = DialogButton("?", new Vector3(x, y, -0.003f), new Vector2(d, d), () => { _helpPinned = _helpPinned == help ? null : help; }, false);
			b.Help = help;
			_helpAt[b] = new Vector2(x + d / 2f, y);
			MeshFilter mf = b.Renderer != null ? b.Renderer.GetComponent<MeshFilter>() : null;
			if (mf != null) mf.sharedMesh = RoundButtonMesh();
			b.Label.characterSize *= 1.15f;
		}

		/// <summary>The pointed (or pressed) (?): its text on a plate in front of the window, just right of the (?).</summary>
		private void UpdateHelp()
		{
			if (_modalRoot == null || _modal != ModalKind.Options || _helpAt.Count == 0)
			{
				if (_helpPlate != null) _helpPlate.SetActive(false);
				return;
			}
			BoardButton at = null;
			foreach (BoardButton b in _buttons)
				if (b.Hover && b.Help != null && b.Layer == 2 && _helpAt.ContainsKey(b)) { at = b; break; }
			if (at == null && _helpPinned != null)
				foreach (KeyValuePair<BoardButton, Vector2> kv in _helpAt)
					if (kv.Key.Help == _helpPinned) { at = kv.Key; break; }
			if (at == null)
			{
				if (_helpPlate != null && _helpPlate.activeSelf) _helpPlate.SetActive(false);
				return;
			}
			float u = _ui;
			if (_helpPlate == null)
			{
				_helpPlate = new GameObject("HelpPlate");
				_helpPlate.transform.SetParent(_modalRoot.transform, false);
				_helpBack = new GameObject("HelpBack");
				_helpBack.transform.SetParent(_helpPlate.transform, false);
				_helpMesh = OwnWindow(new Mesh()); // made again with each window
				_helpBack.AddComponent<MeshFilter>().sharedMesh = _helpMesh;
				MeshRenderer br = _helpBack.AddComponent<MeshRenderer>();
				br.sharedMaterial = _matTooltipVtx;
				br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				br.receiveShadows = false;
				_helpText = MakeText("HelpText", Vector3.zero, 0.0024f * u, TextAnchor.MiddleLeft);
				_helpText.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
				_helpText.transform.SetParent(_helpPlate.transform, false);
				_helpText.alignment = TextAlignment.Left;
				_helpTextRenderer = _helpText.GetComponent<Renderer>();
				_helpW = _helpH = -1f;
			}
			if (!_helpPlate.activeSelf) _helpPlate.SetActive(true);
			string text = at.Help;
			if (_helpText.text != text)
			{
				_helpText.text = text;
				_helpTextFrame = Time.frameCount;
			}
			// size: estimated first, then from the drawn text (measured in board units; the window may be shown smaller)
			float cs = _helpText.characterSize;
			int lines = 1, longest = 0, run = 0;
			foreach (char ch in text) { if (ch == '\n') { lines++; run = 0; } else if (++run > longest) longest = run; }
			float h = cs * _helpText.fontSize * 0.1f * 1.2f * lines + 0.014f * u;
			float textW = longest * cs * 4.5f;
			if (Time.frameCount > _helpTextFrame + 1 && _helpTextRenderer != null && _helpTextRenderer.enabled)
			{
				float measured = MeasuredWidth(_helpTextRenderer) / Mathf.Max(0.01f, _modalScale);
				if (measured > 1e-5f) textW = measured;
			}
			float w = textW + 0.024f * u;
			// just right of the (?), its middle level with it, kept inside the window's width; in front of the window
			Vector2 p = _helpAt[at];
			float half = OptW * u / 2f;
			float x = Mathf.Clamp(p.x + 0.012f * u, -half, half - w);
			float y = p.y + h / 2f;
			_helpPlate.transform.localPosition = new Vector3(x, y, -0.03f * u);
			_helpBack.transform.localPosition = new Vector3(w / 2f, -h / 2f, 0.001f);
			_helpText.transform.localPosition = new Vector3(0.012f * u, -h / 2f, 0f);
			if (Mathf.Abs(w - _helpW) > 0.002f || Mathf.Abs(h - _helpH) > 0.002f)
			{
				_helpW = w;
				_helpH = h;
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.10f, _pal.WindowTop, _pal.WindowBottom, true, 0.002f * u, _pal.WindowLine);
				ApplyMesh(_helpMesh, v, col, t);
			}
		}

		// ---------- SET OPTIONS: SIZE tab ----------

		private void BuildSizeTab(float w, float top)
		{
			float u = _ui;
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			OptionRow("Columns", lx, y, pm, out _optColsText, () => StepSize(-1, 0, 0), () => StepSize(1, 0, 0), () => StepSize(8 - _optCols, 0, 0));
			y -= OptRowH * u;
			OptionRow("Rows", lx, y, pm, out _optRowsText, () => StepSize(0, -1, 0), () => StepSize(0, 1, 0), () => StepSize(0, 6 - _optRows, 0));
			y -= OptRowH * u;
			OptionRow("Board size", lx, y, pm, out _optScaleText, () => StepSize(0, 0, -5), () => StepSize(0, 0, 5), () => StepSize(0, 0, 100 - _optScale));
			y -= OptRowH * u * 1.25f;
			DialogButton("APPLY", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), ApplySize, false);
			_optMsg.text = L("This set only. Change the numbers, then press APPLY.", "このセットだけの設定です。数値を変えて APPLY を押します。");
			UpdateOptionTexts();
		}

		private void StepSize(int dc, int dr, int ds)
		{
			_optCols = Mathf.Clamp(_optCols + dc, 4, MaxCols);
			_optRows = Mathf.Clamp(_optRows + dr, 3, MaxRows);
			_optScale = Mathf.Clamp(Mathf.RoundToInt((_optScale + ds) / 5f) * 5, MinScale, MaxScale);
			if (_optMsg != null) _optMsg.text = _optCols + " x " + _optRows + L(" cells, ", " マス、") + _optScale + L(" %: press APPLY to use it.", " %：APPLY を押すと反映されます。");
			UpdateOptionTexts();
		}

		/// <summary>Give the chosen set its new size, unless one of its stored items would end up outside the grid.</summary>
		private void ApplySize()
		{
			StashGroup g = Data.Groups[_sizeSel];
			for (int pi = 0; pi < g.Pages.Count; pi++)
				foreach (StashEntry e in g.Pages[pi].Entries)
					if (e.X + e.W > _optCols || e.Y + e.H > _optRows)
					{
						if (_optMsg != null) _optMsg.text = L("In the way: " + e.DisplayName + " (page " + (pi + 1) + "). Move it first.", e.DisplayName + "（" + (pi + 1) + " ページ）がはみ出します。先に移動してください。");
						return;
					}
			g.Cols = _optCols;
			g.Rows = _optRows;
			g.ScalePercent = _optScale;
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Size of " + g.Name + ": " + _optCols + " x " + _optRows + " at " + _optScale + " %.");
			RebuildOthersShowing(g);
			if (_sizeSel == _groupIndex) Rebuild(true);
			else
			{
				if (_optMsg != null) _optMsg.text = L("Applied.", "反映しました。");
				UpdateOptionTexts();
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
