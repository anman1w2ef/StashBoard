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
	/// OPTIONS > PERFORMANCE (in the settings file, per profile): its tab and presets, the DEBUG stat panel,
	/// and the log of slow frames and memory.
	/// </summary>
	public partial class Board
	{
		// ---------- OPTIONS: PERFORMANCE tab ----------

		private const int PerfTab = 4;

		/// <summary>PERFORMANCE (for all sets): LOADING, PRELOAD, MEMORY, ICONS and DEBUG, one settings-file section each.</summary>
		private int _perfSub; // 0 LOADING, 1 PRELOAD, 2 MEMORY, 3 ICONS, 4 DEBUG
		private TextMesh _optAtOnce, _optAround, _optAroundThose, _optKept, _optIconFrom;

		private void BuildPerfTab(float w, float top)
		{
			float u = _ui;
			string[] subNames = { "LOADING", "PRELOAD", "MEMORY", "ICONS", "DEBUG" };
			if (_perfSub < 0 || _perfSub >= subNames.Length) _perfSub = 0;
			Vector2 t2 = new Vector2(0.17f * u, 0.055f * u);
			for (int k = 0; k < subNames.Length; k++)
			{
				int id = k;
				BoardButton sb = DialogButton(subNames[k], new Vector3((k - (subNames.Length - 1) / 2f) * 0.178f * u, top - 0.235f * u, -0.003f), t2, () => { _perfSub = id; ShowOptions(PerfTab); }, false);
				sb.Lit = _perfSub == id;
				FitButtonLabel(sb, t2.x * 0.9f);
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
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top - 0.335f * u;
			float step = OptRowH * u * 1.15f;
			if (_perfSub == 0)
			{
				OptionRow("Items at once", lx, y, pm, out _optAtOnce, () => SetItemsAtOnce(StashBoardPlugin.ItemsAtOnce.Value - 1),
					() => SetItemsAtOnce(StashBoardPlugin.ItemsAtOnce.Value + 1), () => SetItemsAtOnce(8));
			}
			else if (_perfSub == 1)
			{
				ToggleRow("Preload", lx, y, StashBoardPlugin.Preload.Value, () =>
				{
					StashBoardPlugin.Preload.Value = !StashBoardPlugin.Preload.Value;
					StartPreload(); // starts, or stops it
					ShowOptions(PerfTab);
				});
				y -= step;
				bool pre = StashBoardPlugin.Preload.Value;
				BeginRows();
				OptionRow("Pages around", lx, y, pm, out _optAround, () => SetPagesAround(StashBoardPlugin.PagesAround.Value - 1),
					() => SetPagesAround(StashBoardPlugin.PagesAround.Value + 1), () => SetPagesAround(1));
				y -= step;
				ToggleRow("Other sets", lx, y, StashBoardPlugin.OtherSets.Value, () =>
				{
					StashBoardPlugin.OtherSets.Value = !StashBoardPlugin.OtherSets.Value;
					StartPreload();
					ShowOptions(PerfTab);
				});
				EndRows(!pre);
				y -= step;
				BeginRows();
				OptionRow("Around other sets", lx, y, pm, out _optAroundThose, () => SetAroundThose(StashBoardPlugin.AroundThose.Value - 1),
					() => SetAroundThose(StashBoardPlugin.AroundThose.Value + 1), () => SetAroundThose(0));
				EndRows(!pre || !StashBoardPlugin.OtherSets.Value);
			}
			else if (_perfSub == 2)
			{
				ToggleRow("Keep pages", lx, y, StashBoardPlugin.KeepPages.Value, () =>
				{
					StashBoardPlugin.KeepPages.Value = !StashBoardPlugin.KeepPages.Value;
					if (!StashBoardPlugin.KeepPages.Value) OnEveryBoard(b => b.ClearKept(), false);
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				OptionRow("How many", lx, y, pm, out _optKept, () => SetPagesKept(StashBoardPlugin.PagesKept.Value - 1),
					() => SetPagesKept(StashBoardPlugin.PagesKept.Value + 1), () => SetPagesKept(3));
				y -= step;
				ToggleRow("Last page of each set", lx, y, StashBoardPlugin.OnePerSet.Value, () =>
				{
					StashBoardPlugin.OnePerSet.Value = !StashBoardPlugin.OnePerSet.Value;
					if (!StashBoardPlugin.OnePerSet.Value) OnEveryBoard(b => { foreach (KeptPage kp in b._kept) kp.Pinned = false; b.TrimKept(); }, false);
					ShowOptions(PerfTab);
				});
				EndRows(!StashBoardPlugin.KeepPages.Value);
			}
			else if (_perfSub == 3)
			{
				ToggleRow("Use icons", lx, y, StashBoardPlugin.UseIcons.Value, () =>
				{
					StashBoardPlugin.UseIcons.Value = !StashBoardPlugin.UseIcons.Value;
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				OptionRow("Icons from", lx, y, pm, out _optIconFrom, () => SetIconFrom(StashBoardPlugin.IconFromMB.Value - 10),
					() => SetIconFrom(StashBoardPlugin.IconFromMB.Value + 10), () => SetIconFrom(150));
				EndRows(!StashBoardPlugin.UseIcons.Value); // Modular as icons works on its own
				y -= step;
				ToggleRow("Modular as icons", lx, y, StashBoardPlugin.ModularIcons.Value, () =>
				{
					StashBoardPlugin.ModularIcons.Value = !StashBoardPlugin.ModularIcons.Value;
					ShowOptions(PerfTab);
				});
			}
			else
			{
				ToggleRow("Stats panel", lx, y, StashBoardPlugin.StatsPanel.Value, () =>
				{
					StashBoardPlugin.StatsPanel.Value = !StashBoardPlugin.StatsPanel.Value;
					bool show = StashBoardPlugin.StatsPanel.Value;
					OnEveryBoard(b => { if (show) b.BuildStatPanel(); else b.DestroyStatPanel(); }, false);
					ShowOptions(PerfTab);
				});
				y -= step;
				ToggleRow("MB on cards", lx, y, StashBoardPlugin.MBOnCards.Value, () =>
				{
					StashBoardPlugin.MBOnCards.Value = !StashBoardPlugin.MBOnCards.Value;
					OnEveryBoard(b => b.RefreshMbTexts(), true);
					ShowOptions(PerfTab);
				});
				y -= step;
				ToggleRow("Detailed log", lx, y, StashBoardPlugin.DetailedLog.Value, () =>
				{
					StashBoardPlugin.DetailedLog.Value = !StashBoardPlugin.DetailedLog.Value;
					ShowOptions(PerfTab);
				});
			}
			string[] subMsg = Ja
				? new[]
				{
					"ページを開いたときに埋まる速さです。",
					"開く前にページを読み込んでおき、早く開けるようにします。",
					"離れたページを、すぐ表示できる状態で残します。",
					"重いアイテムを、必要になるまで絵で表示します。",
					"問題を調べるための情報です。"
				}
				: new[]
				{
					"How fast a page fills when you open it.",
					"Load pages before you open them, so they open fast.",
					"Keep pages ready after you leave them.",
					"Show heavy items as pictures until you need them.",
					"Extra information, for finding problems."
				};
			_optMsg.text = subMsg[_perfSub] + L("\nSaved in this mod profile.", "\nいまの mod プロファイルに保存されます。");
			_presetButtons = null;
			if (_perfSub != 4) BuildPresetRow(w, top - 0.335f * u - 3f * step - 0.13f * u, lx);
			UpdatePerfTexts();
		}

		// ---------- presets: LOADING, PRELOAD, MEMORY and ICONS at once (DEBUG is left as it is) ----------

		private static readonly string[] PresetNames = { "LIGHT", "STANDARD", "FAST" };
		// Items at once, Preload, Pages around, Other sets, Around other sets, Keep pages, How many, Last page of each set,
		// Use icons, Icons from (MB), Modular as icons. STANDARD = the defaults.
		private static readonly int[][] Presets =
		{
			new[] { 4, 0, 1, 0, 0, 1, 2, 1, 1, 100, 1 },
			new[] { 8, 1, 1, 1, 0, 1, 3, 1, 1, 150, 0 },
			new[] { 16, 1, 2, 1, 1, 1, 6, 1, 1, 300, 0 },
		};
		private BoardButton[] _presetButtons; // LIGHT, STANDARD, FAST, CUSTOM (shown lit when the values match none)

		private static int[] PerfValues()
		{
			return new[]
			{
				StashBoardPlugin.ItemsAtOnce.Value, StashBoardPlugin.Preload.Value ? 1 : 0, StashBoardPlugin.PagesAround.Value,
				StashBoardPlugin.OtherSets.Value ? 1 : 0, StashBoardPlugin.AroundThose.Value, StashBoardPlugin.KeepPages.Value ? 1 : 0,
				StashBoardPlugin.PagesKept.Value, StashBoardPlugin.OnePerSet.Value ? 1 : 0, StashBoardPlugin.UseIcons.Value ? 1 : 0,
				StashBoardPlugin.IconFromMB.Value, StashBoardPlugin.ModularIcons.Value ? 1 : 0
			};
		}

		/// <summary>The preset the settings are now (0 LIGHT, 1 STANDARD, 2 FAST), or -1 (CUSTOM).</summary>
		private static int CurrentPreset()
		{
			int[] v = PerfValues();
			for (int p = 0; p < Presets.Length; p++)
			{
				bool same = true;
				for (int i = 0; i < v.Length && same; i++) same = v[i] == Presets[p][i];
				if (same) return p;
			}
			return -1;
		}

		private void ApplyPreset(int p)
		{
			int[] v = Presets[p];
			StashBoardPlugin.ItemsAtOnce.Value = v[0];
			StashBoardPlugin.Preload.Value = v[1] != 0;
			StashBoardPlugin.PagesAround.Value = v[2];
			StashBoardPlugin.OtherSets.Value = v[3] != 0;
			StashBoardPlugin.AroundThose.Value = v[4];
			StashBoardPlugin.KeepPages.Value = v[5] != 0;
			StashBoardPlugin.PagesKept.Value = v[6];
			StashBoardPlugin.OnePerSet.Value = v[7] != 0;
			StashBoardPlugin.UseIcons.Value = v[8] != 0;
			StashBoardPlugin.IconFromMB.Value = v[9];
			StashBoardPlugin.ModularIcons.Value = v[10] != 0;
			OnEveryBoard(b =>
			{
				if (!StashBoardPlugin.KeepPages.Value) b.ClearKept();
				if (!StashBoardPlugin.OnePerSet.Value) foreach (KeptPage kp in b._kept) kp.Pinned = false;
				b.TrimKept();
			}, false);
			StartPreload(); // starts, changes or stops it
			OnEveryBoard(b => b.RefreshMbTexts(), true);
			StashBoardPlugin.Log.LogInfo("PERFORMANCE preset: " + PresetNames[p] + ".");
			ShowOptions(PerfTab);
		}

		private void BuildPresetRow(float w, float y, float lx)
		{
			float u = _ui;
			{
				// a line between the tab's own settings and the presets
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				Color line = new Color(1f, 1f, 1f, 0.10f);
				float lw = w / 2f - 0.06f * u;
				AddQuad(v, c, t, -lw, -0.0012f * u, lw, 0.0012f * u, line, line, line, line);
				Mesh m = OwnWindow(new Mesh());
				ApplyMesh(m, v, c, t);
				MakeMeshObject("PresetLine", _modalRoot.transform, new Vector3(0f, y + 0.066f * u, -0.0015f), m, _matDlgIcon);
			}
			RowLabel("Preset", lx, y, HelpX * u);
			_presetButtons = new BoardButton[4];
			Vector2 size = new Vector2(0.13f * u, OptBtnH * u);
			for (int k = 0; k < 4; k++)
			{
				int p = k;
				float x = (-0.0575f + 0.1383f * k) * u;
				BoardButton b = DialogButton(k < 3 ? PresetNames[k] : "CUSTOM", new Vector3(x, y, -0.003f), size, () => { if (p < 3) ApplyPreset(p); }, false);
				FitButtonLabel(b, size.x * _modalScale * 0.86f);
				if (k == 3) b.Disabled = true; // only shows that the values are your own
				_presetButtons[k] = b;
			}
		}

		private void UpdatePresetButtons()
		{
			if (_presetButtons == null) return;
			int cur = CurrentPreset();
			for (int k = 0; k < 4; k++) if (_presetButtons[k] != null) _presetButtons[k].Lit = k < 3 ? cur == k : cur < 0;
		}

		private void SetPagesAround(int n)
		{
			StashBoardPlugin.PagesAround.Value = Mathf.Clamp(n, 0, 10);
			StartPreload();
			UpdatePerfTexts();
		}

		private void SetAroundThose(int n)
		{
			StashBoardPlugin.AroundThose.Value = Mathf.Clamp(n, 0, 10);
			StartPreload();
			UpdatePerfTexts();
		}

		private void SetIconFrom(int mb)
		{
			StashBoardPlugin.IconFromMB.Value = Mathf.Clamp(mb / 10 * 10, 0, 5000);
			OnEveryBoard(b => b.RefreshMbTexts(), true); // MB on cards: orange from this size on
			UpdatePerfTexts();
		}

		private void SetItemsAtOnce(int n)
		{
			StashBoardPlugin.ItemsAtOnce.Value = Mathf.Clamp(n, 1, 16);
			UpdatePerfTexts();
		}

		private void SetPagesKept(int n)
		{
			StashBoardPlugin.PagesKept.Value = Mathf.Clamp(n, 1, 20);
			OnEveryBoard(b => b.TrimKept(), false);
			UpdatePerfTexts();
		}

		private void UpdatePerfTexts()
		{
			if (_optAtOnce != null) _optAtOnce.text = Mathf.Clamp(StashBoardPlugin.ItemsAtOnce.Value, 1, 16).ToString();
			if (_optAround != null) _optAround.text = Mathf.Clamp(StashBoardPlugin.PagesAround.Value, 0, 10).ToString();
			if (_optAroundThose != null) _optAroundThose.text = Mathf.Clamp(StashBoardPlugin.AroundThose.Value, 0, 10).ToString();
			if (_optKept != null) _optKept.text = Mathf.Clamp(StashBoardPlugin.PagesKept.Value, 1, 20).ToString();
			if (_optIconFrom != null) _optIconFrom.text = Mathf.Clamp(StashBoardPlugin.IconFromMB.Value, 0, 5000) + " MB";
			UpdatePresetButtons();
		}

		/// <summary>The figures of the stat panel (memory, loading, preload).</summary>
		private string PerfInfoText()
		{
			long game = Perf.ProcessBytes(), unity = Perf.UnityBytes(), scripts = Perf.ScriptBytes();
			string s = "StashBoard per frame: " + (_frameMsAvg < 0f ? "-" : _frameMsAvg.ToString("0.00", CultureInfo.InvariantCulture) + " ms")
				+ " (max " + _frameMsMax.ToString("0.00", CultureInfo.InvariantCulture) + " ms in 5 s)";
			s += "\nStashBoard loads: " + Budget.Text() + " this session";
			s += "\nWhole game: " + Perf.MB(game);
			List<string> parts = new List<string>();
			if (unity > 0) parts.Add("Unity " + Perf.MB(unity));
			if (scripts > 0) parts.Add("scripts " + Perf.MB(scripts));
			if (parts.Count > 0) s += "  (" + string.Join(", ", parts.ToArray()) + ")";
			s += "\nKept pages: " + _kept.Count + " (" + KeptItemCount() + " items)";
			if (!StashBoardPlugin.KeepPages.Value) s += "  - off";
			int pinned = 0;
			foreach (KeptPage kp in _kept) if (kp.Pinned) pinned++;
			if (pinned > 0) s += ", " + pinned + " by Last page of each set";
			s += "\nLoaded ahead: " + (_preloadBytes / Budget.MB) + " MB; pauses below " + Perf.GB(PreloadStopBytes) + " PC memory left" + (PcMemoryLow() ? " (paused now)" : "");
			s += "\nLast page: " + (_lastLoad.Length > 0 ? _lastLoad : "-");
			s += "\nPreload: ";
			if (!StashBoardPlugin.Preload.Value) s += "off";
			else s += _preloadDone + " / " + _preloadTotal + " item types" + (_preloadInfo.Length > 0 ? ", " + _preloadInfo : "");
			long freeRam, totalRam, freeCommit;
			if (Perf.SystemMemory(out freeRam, out totalRam, out freeCommit))
				s += "\nPC: RAM free " + Perf.GB(freeRam) + " / " + Perf.GB(totalRam) + ", commit free " + Perf.GB(freeCommit);
			return s;
		}

		/// <summary>
		/// A setting of every board, changed on one of them (1.3.2-a16): what it changes now (the stat panel, kept pages, the MB on
		/// the cards) is done on every open board, not only on the one whose window changed it. withSmall: the side panel's small
		/// page views too (they have cards, but no stat panel or kept pages of their own).
		/// </summary>
		private static void OnEveryBoard(Action<Board> a, bool withSmall)
		{
			foreach (Board b in new List<Board>(All))
				if (b != null && !b._closing && (withSmall || !b.IsMini)) a(b);
		}

		/// <summary>The MB on every card of the page shown (MB on cards, Icons from).</summary>
		private void RefreshMbTexts()
		{
			if (Page == null) return;
			foreach (StashEntry e in Page.Entries) RefreshMbText(e);
		}

		// ---------- debug: stat panel (left of the board) ----------

		private GameObject _statRoot, _statBack, _statScreen;
		private TextMesh _statText;
		private float _statNext;

		private void BuildStatPanel()
		{
			if (_statRoot != null) return;
			_statRoot = new GameObject("StatPanel");
			_statRoot.transform.SetParent(transform, false);
			_statBack = MakeCube("StatBack", Vector3.zero, Vector3.one, _matTray);
			_statBack.transform.SetParent(_statRoot.transform, false);
			_statScreen = MakeQuad("StatScreen", Vector3.zero, Vector2.one, _matScreen);
			_statScreen.transform.SetParent(_statRoot.transform, false);
			_statText = MakeText("StatText", Vector3.zero, 0.0022f * _ui, TextAnchor.UpperLeft);
			_statText.transform.SetParent(_statRoot.transform, false);
			_statText.color = new Color(0.80f, 0.83f, 0.87f, 1f);
			UpdateStatPanel();
		}

		private void DestroyStatPanel()
		{
			if (_statRoot != null) Destroy(_statRoot);
			_statRoot = _statBack = _statScreen = null;
			_statText = null;
		}

		/// <summary>New figures, and the panel sized to them: its right edge left of the board's left handle, its top level with the board's.</summary>
		private void UpdateStatPanel()
		{
			if (_statText == null) return;
			_statNext = Time.unscaledTime + 1f;
			string t = "STATS\n" + PerfInfoText();
			if (_statText.text == t) return;
			_statText.text = t;
			float u = _ui, unit = TextUnit(), k = _statText.characterSize * unit;
			float w = 0f;
			string[] lines = t.Split('\n');
			foreach (string line in lines)
			{
				float iw = InkWidth(_statText, line);
				w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * _statText.characterSize);
			}
			float h = lines.Length * 74f * k;
			float pad = 0.02f * u;
			float W = w + pad * 2f, H = h + pad * 2f;
			float right = _trayL - 0.075f * u, top = _trayTop;
			float cx = right - W / 2f, cy = top - H / 2f;
			_statBack.transform.localPosition = new Vector3(cx, cy, 0.006f);
			_statBack.transform.localScale = new Vector3(W + 0.016f * u, H + 0.016f * u, 0.012f);
			_statScreen.transform.localPosition = new Vector3(cx, cy, -0.0005f);
			_statScreen.transform.localScale = new Vector3(W, H, 1f);
			_statText.transform.localPosition = new Vector3(right - W + pad, top - pad, -0.003f);
		}

		// ---------- log: slow frames and memory ----------

		private float _frameMsPeak, _perfLogAt, _gameMsPeak, _openedAt = -1f, _slowLogAt;
		private int _gameSlow, _gcSeen = -1, _slowLines;
		private static int _gameSlowLoggedFrame = -1; // the frame a slow game frame was logged for, by whichever board came first

		private void LogSlow(string what, string notes)
		{
			// at most 10 lines per 30 s (a bundle being loaded makes many slow frames in a row)
			if (Time.unscaledTime >= _slowLogAt) { _slowLogAt = Time.unscaledTime + 30f; _slowLines = 0; }
			if (notes.Length == 0 && !StashBoardPlugin.DetailedLog.Value) return; // a slow game frame StashBoard had no part in
			if (++_slowLines > 10) return;
			StashBoardPlugin.Log.LogInfo("Slow: " + what + (notes.Length > 0 ? "; StashBoard: " + notes : "; StashBoard did nothing special") + ".");
		}

		private void LogPerf(string span)
		{
			if (IsMini) return; // the board's own line covers it
			string sys = Perf.SystemText();
			StashBoardPlugin.Log.LogInfo("Perf (" + span + "): StashBoard " + Mathf.Max(0f, _frameMsAvg).ToString("0.00", CultureInfo.InvariantCulture) + " ms/frame (max "
				+ _frameMsPeak.ToString("0.00", CultureInfo.InvariantCulture) + " ms); game frames max " + _gameMsPeak.ToString("0", CultureInfo.InvariantCulture)
				+ " ms, " + _gameSlow + " over 50 ms; " + Perf.SaveText() + (StashBoardPlugin.Store.CheckText().Length > 0 ? " [" + StashBoardPlugin.Store.CheckText() + "]" : "")
				+ (StashBoardPlugin.Store.LastWriteMs >= 0f ? " (file written in the background, last " + StashBoardPlugin.Store.LastWriteMs.ToString("0", CultureInfo.InvariantCulture) + " ms)" : "")
				+ "; StashBoard loads " + Budget.Text() + "; game memory " + Perf.MB(Perf.ProcessBytes())
				+ " (Unity " + Perf.MB(Perf.UnityBytes()) + ", scripts " + Perf.MB(Perf.ScriptBytes()) + ")" + (sys.Length > 0 ? "; " + sys : "")
				+ "; shown " + _displayed.Count + " item(s), kept " + _kept.Count + " page(s) / " + KeptItemCount()
				+ " item(s), preload " + (StashBoardPlugin.Preload.Value ? _preloadDone + "/" + _preloadTotal : "off") + ".");
			ResetPerf();
		}

		private void ResetPerf()
		{
			_frameMsPeak = 0f;
			_gameMsPeak = 0f;
			_gameSlow = 0;
			Perf.ResetSaves();
		}

		// Below this much PC memory left (RAM + page file): a warning (preload and kept pages work whatever is left)
		private const long WarnMinFree = 2L * Perf.OneGB;
		private float _memCheckAt, _memWarnAt;
		private bool _memWarned; // logged once each time PC memory gets low

		private void MemoryWatch()
		{
			if (Time.unscaledTime < _memCheckAt) return;
			_memCheckAt = Time.unscaledTime + 2f;
			StashBoardPlugin.Store.PollWrites();
			long free = Perf.CommitFree();
			if (free < 0) return;
			if (free > WarnMinFree + Perf.OneGB / 2) _memWarned = false;
			if (free < WarnMinFree && (!_memWarned || StashBoardPlugin.DetailedLog.Value) && Time.unscaledTime >= _memWarnAt)
			{
				_memWarned = true;
				_memWarnAt = Time.unscaledTime + 60f;
				// Log only: this is Windows' commit limit (what programs have reserved), not free RAM. It can be near its end
				// with plenty of RAM free, and Windows may still grow the page file, so it is no sure sign of a crash.
				long ram, total, commit;
				Perf.SystemMemory(out ram, out total, out commit);
				StashBoardPlugin.Log.LogInfo("Memory: Windows commit has " + Perf.GB(free) + " left (RAM + page file reserved by programs); RAM free "
					+ Perf.GB(ram) + "; game " + Perf.MB(Perf.ProcessBytes()) + ".");
			}
		}
	}
}
