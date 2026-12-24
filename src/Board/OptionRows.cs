using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The rows of the OPTIONS window (1.4.0-a98): name, then a switch (ON / OFF), buttons to choose from, or - / slider / + and the
	/// value; at the right end a reset button, only while the value is not the default (so it also marks what was changed).
	/// Pointing anywhere at a row says in the line at the window's bottom what it does; pointing at its name underlines it, and
	/// after a second shows the whole text beside it (a press: at once, and it stays). The texts are in Help.cs.
	///
	/// A slider sets its value while it moves (Live), or once it rests: a table is made again and files are written then, and passing
	/// over a small "Pages to keep" must not throw pages away.
	/// </summary>
	public partial class Board
	{
		/// <summary>Where a row's parts are (x in UI units; Lx, T0, T1: edges, the others: centers).</summary>
		private struct RowGeo { public float Lx, LabelW, Minus, T0, T1, Plus, Val, ValW, Reset; }

		// GENERAL: the whole window's width; SETS and PERFORMANCE: right of their list
		private static readonly RowGeo WideRow = new RowGeo { Lx = -0.495f, LabelW = 0.300f, Minus = -0.155f, T0 = -0.120f, T1 = 0.225f, Plus = 0.260f, Val = 0.355f, ValW = 0.130f, Reset = 0.475f };
		private static readonly RowGeo SideRow = new RowGeo { Lx = -0.205f, LabelW = 0.205f, Minus = 0.036f, T0 = 0.069f, T1 = 0.255f, Plus = 0.288f, Val = 0.378f, ValW = 0.120f, Reset = 0.475f };
		private const float RowH = 0.052f, CtlH = 0.042f, HeadStep = 0.044f; // from row to row, a row's buttons, a section's title to its first row
		private RowGeo _geo;

		private sealed class OptRow
		{
			public string Key;
			public TextMesh Label, Value;
			public BoardButton Name, Reset;      // Name: its name, to point at
			public readonly List<BoardButton> Controls = new List<BoardButton>();
			public Func<bool> IsDefault;
			public Func<float> Get;              // a number
			public Action<float> Set;
			public Func<float, float> Pos;       // value -> 0 ~ 1 on the slider
			public Func<float, string> Text;
			public GameObject Fill, Knob;
			public float T0, Tw, Y, ValueCs, ValW;
			public bool Dim;
		}

		private readonly List<OptRow> _optRowList = new List<OptRow>();
		private readonly Dictionary<BoardButton, OptRow> _rowOf = new Dictionary<BoardButton, OptRow>();
		private int _dimRow0;
		private OptRow _slideRow;                // a slider being moved whose value is set when it rests
		private float _slideValue, _slideAt, _slidBuzzAt;
		private bool _slidNew;                   // the slider's value is another one than a frame ago (Slide: a light buzz)
		private Material _matSwitchOn, _matSwitchOnHover;

		private void EnsureRowMats()
		{
			if (_matSwitchOn != null) return;
			_matSwitchOn = MakeMat(Tint(_pal.Accent), QDialogButton);
			_matSwitchOnHover = MakeMat(Tint(Color.Lerp(_pal.Accent, Color.white, 0.18f)), QDialogButton);
		}

		private void ClearRows()
		{
			OptRow r = _slideRow;
			_slideRow = null;
			if (r != null && !_closing) r.Set(_slideValue); // let go just now
			_optRowList.Clear();
			_rowOf.Clear();
			_apply = null;
		}

		// ---------- parts ----------

		/// <summary>A button of the OPTIONS window (UI units; its text as big as the rows' names).</summary>
		private BoardButton OptButton(string label, float x, float y, float w, float h, Action press, bool danger = false)
		{
			float u = _ui;
			BoardButton b = DialogButton(label, new Vector3(x * u, y, -0.003f), new Vector2(w * u, h * u), press, danger);
			b.Label.characterSize = 0.0028f * u * _modalScale;
			FitButtonLabel(b, w * u * _modalScale * 0.88f);
			return b;
		}

		private GameObject OptBar(string name, float x0, float y0, float x1, float y1, Color col, Vector3 pos, Material mat = null)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddQuad(v, c, t, x0, y0, x1, y1, col, col, col, col);
			Mesh m = OwnWindow(new Mesh());
			ApplyMesh(m, v, c, t);
			return MakeMeshObject(name, _modalRoot.transform, pos, m, mat ?? _matDlgIcon);
		}

		/// <summary>A section's title with a line under it (x0 ~ x1 in UI units).</summary>
		private TextMesh SectionHead(string text, float x0, float x1, float y)
		{
			float u = _ui;
			TextMesh tm = DialogText("Head_" + text, new Vector3(x0 * u, y, -0.002f), 0.0024f * u, TextAnchor.MiddleLeft);
			tm.text = text;
			tm.color = WinQuiet;
			tm.fontStyle = FontStyle.Bold;
			OptBar("HeadLine", 0f, -0.0009f * u, (x1 - x0) * u, 0.0009f * u, WinLine, new Vector3(x0 * u, y - 0.0165f * u, -0.0015f));
			return tm;
		}

		/// <summary>A row with its name; key: its texts in Help.cs.</summary>
		private OptRow NewRow(string label, string key, float y)
		{
			float u = _ui;
			OptRow r = new OptRow { Key = key, Y = y };
			r.Label = DialogText("Opt_" + key, new Vector3(_geo.Lx * u, y, -0.002f), 0.0030f * u, TextAnchor.MiddleLeft);
			r.Label.text = label;
			FitTextSize(r.Label, (_geo.LabelW - 0.012f) * u);
			_optRowList.Add(r);
			r.Name = HelpName(r, _geo.Lx + _geo.LabelW / 2f, y, _geo.LabelW);
			return r;
		}

		/// <summary>The unseen button over a row's name: pointing at it shows the whole help text, a press keeps it shown.</summary>
		private BoardButton HelpName(OptRow r, float x, float y, float w)
		{
			float u = _ui;
			string help = HelpFor(r.Key);
			BoardButton n = DialogButton("", new Vector3(x * u, y, -0.003f), new Vector2(w * u, CtlH * u), () => { _helpPinned = _helpPinned == r.Key ? null : r.Key; }, false);
			n.Name = "Name_" + r.Key;
			n.Help = help ?? "";
			n.Renderer.enabled = false;
			_rowOf[n] = r;
			return n;
		}

		private BoardButton RowControl(OptRow r, BoardButton b)
		{
			r.Controls.Add(b);
			_rowOf[b] = r;
			return b;
		}

		private void ResetPart(OptRow r, Func<bool> isDefault, Action reset)
		{
			float u = _ui;
			r.IsDefault = isDefault;
			if (_resetIconDlg == null) _resetIconDlg = Own(ResetIconMesh(0.0125f * u, 0.0033f * u, new Color(0.93f, 0.94f, 0.91f, 1f)));
			r.Reset = RowControl(r, OptButton("", _geo.Reset, r.Y, CtlH, CtlH, () => { _slideRow = null; reset(); RefreshRow(r); }));
			r.Reset.Name = "Reset_" + r.Key;
			AttachIcon(r.Reset, _resetIconDlg);
		}

		// ---------- kinds of rows ----------

		/// <summary>ON / OFF. toggle: changes it, and draws the window again.</summary>
		private void SwitchRow(string label, float y, bool on, bool def, Action toggle, string key = null)
		{
			float u = _ui;
			EnsureRowMats();
			OptRow r = NewRow(label, key ?? label, y);
			float x0 = _geo.Minus - CtlH / 2f, w = 0.092f, h = 0.036f;
			BoardButton b = RowControl(r, OptButton("", x0 + w / 2f, y, w, h, toggle));
			b.Name = "Switch_" + r.Key;
			SetHitPad(b, 0.006f * u * _modalScale);
			if (on)
			{
				b.Normal = _matSwitchOn;
				b.HoverMat = _matSwitchOnHover;
			}
			Color kc = new Color(0.94f, 0.95f, 0.92f, 1f);
			float kw = 0.038f * u, kh = (h - 0.010f) * u, kx = on ? x0 + w - 0.005f - 0.019f : x0 + 0.005f + 0.019f;
			r.Knob = OptBar("SwitchKnob", -kw / 2f, -kh / 2f, kw / 2f, kh / 2f, kc, new Vector3(kx * u, y, -0.0045f), _matDlgKnob);
			TextMesh t = DialogText("OptValue_" + r.Key, new Vector3((x0 + w + 0.016f) * u, y, -0.002f), 0.0028f * u, TextAnchor.MiddleLeft);
			t.text = on ? "ON" : "OFF";
			if (!on) t.color = WinQuiet;
			r.Value = t;
			ResetPart(r, () => on == def, toggle);
			RefreshRow(r);
		}

		/// <summary>Buttons side by side, one of them lit. pick: sets it, and draws the window again.</summary>
		private void ChoiceRow(string label, float y, string[] names, int cur, int def, Action<int> pick, string key = null)
		{
			OptRow r = NewRow(label, key ?? label, y);
			float x0 = _geo.Minus - CtlH / 2f, x1 = _geo.Val + _geo.ValW / 2f, gap = 0.006f;
			float w = (x1 - x0 - gap * (names.Length - 1)) / names.Length;
			for (int k = 0; k < names.Length; k++)
			{
				int mk = k;
				BoardButton b = RowControl(r, OptButton(names[k], x0 + w / 2f + k * (w + gap), y, w, CtlH, () => pick(mk)));
				b.Lit = k == cur;
			}
			ResetPart(r, () => cur == def, () => pick(def));
			RefreshRow(r);
		}

		/// <summary>
		/// - / slider / + and the value. pos / at: value to its place on the slider (0 ~ 1) and back (at rounds to the steps); step: - (-1) and
		/// + (1), which may go past the slider's ends. live: set while the slider moves, not once it rests. line: a faint line at this place.
		/// </summary>
		private void NumberRow(string label, float y, Func<float> get, Action<float> set, Func<float, float> pos, Func<float, float> at, Action<int> step,
			Func<float, string> text, float def, bool live, string key = null, float line = float.NaN)
		{
			float u = _ui;
			OptRow r = NewRow(label, key ?? label, y);
			r.Get = get;
			r.Set = set;
			r.Pos = pos;
			r.Text = text;
			Action<int> go = d =>
			{
				if (_slideRow != null) CommitSlide();
				step(d);
				RefreshRow(r);
			};
			RowControl(r, OptButton("-", _geo.Minus, y, CtlH, CtlH, () => go(-1)));
			RowControl(r, OptButton("+", _geo.Plus, y, CtlH, CtlH, () => go(1)));
			r.T0 = _geo.T0 * u;
			r.Tw = (_geo.T1 - _geo.T0) * u;
			float th = 0.024f * u;
			BoardButton track = RowControl(r, OptButton("", (_geo.T0 + _geo.T1) / 2f, y, _geo.T1 - _geo.T0, 0.024f, () => { }));
			track.Name = "Slider_" + r.Key;
			SetHitPad(track, 0.011f * u * _modalScale);
			Color fc = Seen(_pal.Accent), kc = new Color(0.93f, 0.94f, 0.91f, 1f), lc = new Color(0.93f, 0.94f, 0.91f, 0.45f);
			r.Fill = OptBar("SliderFill", 0f, -th * 0.22f, r.Tw, th * 0.22f, fc, new Vector3(r.T0, y, -0.0045f)); // scaled from its left end
			if (!float.IsNaN(line)) OptBar("SliderLine", -0.0012f * u, -th / 2f, 0.0012f * u, th / 2f, lc, new Vector3(r.T0 + r.Tw * line, y, -0.0047f));
			r.Knob = OptBar("SliderKnob", -0.007f * u, -0.020f * u, 0.007f * u, 0.020f * u, kc, new Vector3(r.T0, y, -0.005f), _matDlgKnob); // (in the fill's queue it came out behind it: the user, a100)
			r.Value = DialogText("OptValue_" + r.Key, new Vector3(_geo.Val * u, y, -0.002f), 0.0030f * u, TextAnchor.MiddleCenter);
			r.ValueCs = r.Value.characterSize;
			r.ValW = _geo.ValW * u;
			track.OnSlide = f =>
			{
				float s = at(f);
				_slidNew = Mathf.Abs(s - (r == _slideRow ? _slideValue : get())) > 0.0005f;
				if (live)
				{
					if (Mathf.Abs(s - get()) > 0.0005f) set(s);
				}
				else
				{
					if (_slideRow != null && _slideRow != r) CommitSlide(); // the other hand's slider
					_slideRow = r;
					_slideValue = s;
					_slideAt = Time.unscaledTime;
				}
				RefreshRow(r);
			};
			ResetPart(r, () => Mathf.Abs(get() - def) < 0.0005f, () => set(def));
			RefreshRow(r);
		}

		/// <summary>A number in even steps from min to max; the slider goes from s0 to s1 (- and + all the way, press at a time).</summary>
		private void StepRow(string label, float y, Func<float> get, Action<float> set, float min, float max, float s0, float s1, float step,
			Func<float, string> text, float def, bool live, string key = null, float press = 0f)
		{
			if (press <= 0f) press = step;
			Func<float, float> round = v => Mathf.Clamp(Mathf.Round(v / step) * step, min, max);
			NumberRow(label, y, get, set, v => (v - s0) / (s1 - s0), f => round(s0 + f * (s1 - s0)), d => set(round(get() + d * press)), text, def, live, key);
		}

		// ---------- shown values ----------

		private void RefreshRow(OptRow r)
		{
			if (r.Get != null && r.Value != null)
			{
				float v = r == _slideRow ? _slideValue : r.Get(), f = Mathf.Clamp01(r.Pos(v));
				if (r.Fill != null) r.Fill.transform.localScale = new Vector3(Mathf.Max(0.0001f, f), 1f, 1f);
				if (r.Knob != null) r.Knob.transform.localPosition = new Vector3(r.T0 + r.Tw * f, r.Y, -0.005f);
				string t = r.Text(v);
				if (r.Value.text != t)
				{
					r.Value.text = t;
					r.Value.characterSize = r.ValueCs;
					FitTextSize(r.Value, r.ValW);
				}
			}
			if (r.Reset != null && r.Reset.Renderer != null)
			{
				GameObject go = r.Reset.Renderer.gameObject;
				bool on = !r.Dim && !r.IsDefault();
				if (go.activeSelf != on) go.SetActive(on);
			}
		}

		/// <summary>Values may have changed by something else than the rows (the table and vise handles, a preset, another board).</summary>
		private void RefreshRows()
		{
			if (_modal != ModalKind.Options) return;
			foreach (OptRow r in _optRowList) RefreshRow(r);
			RefreshApply();
		}

		private void CommitSlide()
		{
			OptRow r = _slideRow;
			_slideRow = null;
			if (r == null) return;
			if (Mathf.Abs(_slideValue - r.Get()) > 0.0005f) r.Set(_slideValue);
			RefreshRow(r);
		}

		/// <summary>Rows made from here on may be dimmed by EndRows.</summary>
		private void BeginRows()
		{
			_dimRow0 = _optRowList.Count;
		}

		/// <summary>dim: the setting above is OFF, so these do nothing now. Their names can still be pointed at.</summary>
		private void EndRows(bool dim)
		{
			if (!dim) return;
			Color gray = Seen(new Color(0.42f, 0.43f, 0.39f, 1f));
			for (int i = _dimRow0; i < _optRowList.Count; i++)
			{
				OptRow r = _optRowList[i];
				r.Dim = true;
				foreach (BoardButton b in r.Controls)
				{
					b.Disabled = true;
					b.Lit = false;
					b.Normal = b.HoverMat = b.LitMat = _matDlgButtonOff; // dark and see-through, no lighting up when pointed at
					if (b.Renderer != null) b.Renderer.sharedMaterial = _matDlgButtonOff;
					if (b.Label != null) b.Label.color = gray;
				}
				r.Label.color = gray;
				if (r.Value != null) r.Value.color = gray;
				if (r.Fill != null) r.Fill.SetActive(false);
				if (r.Knob != null) r.Knob.SetActive(false);
				RefreshRow(r);
			}
		}

		// ---------- what a row does: the line at the bottom, and the whole text beside a name ----------

		private string _optBase = "";   // the line while no row is pointed at (what the page is for, or what went wrong)
		private string _optShown;       // what it shows now (before it is broken into lines)
		private string _helpPinned;     // a name was pressed: its text stays until it is pressed again (or another one is)
		private int _helpTab = -1;

		private void OptMsg(string text)
		{
			_optBase = text ?? "";
			ShowOptLine(_optBase);
		}

		private void ShowOptLine(string text)
		{
			if (_optMsg == null || _optShown == text) return;
			_optShown = text;
			float u = _ui, cs;
			int lines;
			bool fits;
			_optMsg.text = FitMessage(_optMsg, 0.0026f * u, text, 1.0f * u, 0.084f * u, TextUnit(), 0.75f, 3, out cs, out lines, out fits);
			_optMsg.characterSize = cs;
		}

		private static readonly Dictionary<string, string> _shortHelp = new Dictionary<string, string>();

		/// <summary>The first sentence of a setting's text, its default and its range.</summary>
		private static string ShortHelp(string key)
		{
			string help, id = (Ja ? "J" : "E") + key;
			if (_shortHelp.TryGetValue(id, out help)) return help;
			if (!(Ja && RowHelpJa.TryGetValue(key, out help)) && !RowHelp.TryGetValue(key, out help)) return null;
			int end = help.Length;
			foreach (string stop in new[] { ". ", ".\n", "。" })
			{
				int i = help.IndexOf(stop, StringComparison.Ordinal);
				if (i >= 0) end = Mathf.Min(end, i + 1);
			}
			help = help.Substring(0, end).Replace("\n", Ja ? "" : " ");
			string more = DefaultAndRange(key, L("   ", "　"));
			if (more.Length > 0) help += "\n" + more;
			_shortHelp[id] = help;
			return help;
		}

		// the plate the pointed name shows, like an item's name window: in front of the window, up and right of the pointer (the user, a100)
		private GameObject _helpPlate, _helpBack;
		private Mesh _helpMesh;
		private TextMesh _helpText;
		private Renderer _helpTextRenderer;
		private float _helpW = -1f, _helpH = -1f;
		private int _helpTextFrame;
		private const float HelpAfter = 1f;      // seconds on a name before its text shows (the user, a99)
		private OptRow _helpOver;                // the name pointed at, and since when
		private float _helpOverAt;
		private GameObject _helpLine;            // under it meanwhile

		/// <summary>The line under the name pointed at (r; null: none), as long as its text.</summary>
		private void UnderlineName(OptRow r)
		{
			if (r == _helpOver && (r == null || _helpLine != null)) return;
			if (r != _helpOver) _helpOverAt = Time.unscaledTime;
			_helpOver = r;
			if (r == null || r.Label == null)
			{
				if (_helpLine != null) _helpLine.SetActive(false);
				return;
			}
			float u = _ui, w = InkWidth(r.Label, r.Label.text) * r.Label.characterSize * TextUnit();
			if (w <= 0f) w = _geo.LabelW * 0.6f * u;
			if (_helpLine == null) _helpLine = OptBar("NameLine", 0f, -0.0013f * u, 1f, 0.0013f * u, Seen(_pal.Accent), Vector3.zero);
			_helpLine.SetActive(true);
			_helpLine.transform.localScale = new Vector3(w, 1f, 1f);
			_helpLine.transform.localPosition = new Vector3(r.Label.transform.localPosition.x, r.Y - 0.0155f * u, -0.0046f);
		}

		/// <summary>Every frame: a slider that rests sets its value; the line at the bottom; the pointed (or pressed) name's text.</summary>
		private void UpdateHelp()
		{
			if (_modalRoot == null || _modal != ModalKind.Options)
			{
				if (_helpPlate != null) _helpPlate.SetActive(false);
				_helpOver = null;
				return;
			}
			if (_slideRow != null && Time.unscaledTime - _slideAt > 0.12f) CommitSlide();
			if (_modalRoot == null || _modal != ModalKind.Options) return;
			OptRow over = null, at = null;
			foreach (BoardButton b in _buttons)
			{
				OptRow r;
				if (!b.Hover || b.Layer != 2 || !_rowOf.TryGetValue(b, out r)) continue;
				if (over == null) over = r;
				if (at == null && b == r.Name) at = r;
			}
			ShowOptLine((over != null ? ShortHelp(over.Key) : null) ?? _optBase);
			UnderlineName(at);
			if (at != null && at.Key != _helpPinned && Time.unscaledTime - _helpOverAt < HelpAfter) at = null;
			if (at == null && _helpPinned != null) at = _optRowList.Find(r => r.Key == _helpPinned);
			if (at == null || at.Name.Help.Length == 0)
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
			string text = at.Name.Help;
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
			// up and right of the pointer (pinned: where it was last), kept inside the window
			float half = OptW * u / 2f, halfH = OptH * u / 2f;
			Vector3 pt = (at.Name.PointedAt - _modalRoot.transform.localPosition) / _modalScale;
			float x = Mathf.Clamp(pt.x + 0.02f * u, -half, Mathf.Max(-half, half - w));
			float y = Mathf.Clamp(pt.y + 0.02f * u + h, -halfH + h, halfH);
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
				AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.06f, PlateTop, PlateBottom, true, 0.0016f * u, Seen(_pal.Muted));
				ApplyMesh(_helpMesh, v, col, t);
			}
		}
	}
}
