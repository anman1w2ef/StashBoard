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

		private int _perfSub; // 0 LOADING, 1 MEMORY, 2 DEBUG
		private static readonly string[] PerfPages = { "LOADING", "MEMORY", "DEBUG" };

		/// <summary>
		/// PERFORMANCE (for all sets, this mod profile): the presets and the pages at the left; the settings-file sections at the right:
		/// LOADING and PRELOAD, MEMORY and ICONS, DEBUG.
		/// </summary>
		private void BuildPerfPage(float top)
		{
			float u = _ui, y = top - 0.200f * u, step = RowH * u, head = HeadStep * u;
			_geo = SideRow;
			_perfSub = Mathf.Clamp(_perfSub, 0, PerfPages.Length - 1);
			// left: what to show, and the presets
			float lx = SideL + SideW / 2f, ly = y;
			SectionHead("SETTINGS", SideL, SideL + SideW, ly);
			ly -= head + 0.004f * u;
			for (int k = 0; k < PerfPages.Length; k++)
			{
				int id = k;
				BoardButton b = OptButton(PerfPages[k], lx, ly, SideW, ListRowH, () => { _perfSub = id; ShowOptions(PerfTab); });
				b.Lit = _perfSub == id;
				b.BarLeft = true;
				ly -= (ListRowH + ListRowGap) * u;
			}
			ly -= 0.030f * u;
			OptRow pr = new OptRow { Key = "Preset", Y = ly, Label = SectionHead("PRESET", SideL, SideL + SideW, ly) };
			_optRowList.Add(pr);
			pr.Name = HelpName(pr, lx, ly, SideW);
			ly -= head + 0.004f * u;
			_presetButtons = new BoardButton[4];
			for (int k = 0; k < 4; k++)
			{
				int p = k;
				BoardButton b = RowControl(pr, OptButton(PresetNames[k], lx, ly, SideW, ListRowH, () => ApplyPreset(p)));
				b.BarLeft = true;
				_presetButtons[k] = b;
				ly -= (ListRowH + ListRowGap) * u;
			}
			UpdatePresetButtons();
			OptMsg(L("For all sets, saved in this mod profile. Point at a setting's name for a second to read about it.", "全セット共通で、いまの mod プロファイルに保存されます。設定の名前を 1 秒指すと、説明が出ます。"));
			Func<float, string> num = v => Mathf.RoundToInt(v).ToString();
			float x0 = _geo.Lx, x1 = 0.50f;
			if (_perfSub == 0)
			{
				SectionHead("LOADING", x0, x1, y);
				y -= head;
				StepRow("Items at once", y, () => Mathf.Clamp(StashBoardPlugin.ItemsAtOnce.Value, 1, 16), v => { StashBoardPlugin.ItemsAtOnce.Value = Mathf.RoundToInt(v); UpdatePresetButtons(); },
					1, 16, 1, 16, 1, num, 8, false);
				y -= head;
				SectionHead("PRELOAD", x0, x1, y);
				y -= head;
				bool pre = StashBoardPlugin.Preload.Value;
				SwitchRow("Preload", y, pre, true, () =>
				{
					StashBoardPlugin.Preload.Value = !StashBoardPlugin.Preload.Value;
					StartPreload(); // starts, or stops it
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				StepRow("Pages around", y, () => Mathf.Clamp(StashBoardPlugin.PagesAround.Value, 0, 10), v => { StashBoardPlugin.PagesAround.Value = Mathf.RoundToInt(v); StartPreload(); UpdatePresetButtons(); },
					0, 10, 0, 10, 1, num, 1, false);
				y -= step;
				SwitchRow("Other sets", y, StashBoardPlugin.OtherSets.Value, true, () =>
				{
					StashBoardPlugin.OtherSets.Value = !StashBoardPlugin.OtherSets.Value;
					StartPreload();
					ShowOptions(PerfTab);
				});
				EndRows(!pre);
				y -= step;
				BeginRows();
				StepRow("Around other sets", y, () => Mathf.Clamp(StashBoardPlugin.AroundThose.Value, 0, 10), v => { StashBoardPlugin.AroundThose.Value = Mathf.RoundToInt(v); StartPreload(); UpdatePresetButtons(); },
					0, 10, 0, 10, 1, num, 0, false);
				EndRows(!pre || !StashBoardPlugin.OtherSets.Value);
			}
			else if (_perfSub == 1)
			{
				SectionHead("MEMORY", x0, x1, y);
				y -= head;
				SwitchRow("Keep pages", y, StashBoardPlugin.KeepPages.Value, true, () =>
				{
					StashBoardPlugin.KeepPages.Value = !StashBoardPlugin.KeepPages.Value;
					if (!StashBoardPlugin.KeepPages.Value) OnEveryBoard(b => b.ClearKept(), false);
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				StepRow("Pages to keep", y, () => Mathf.Clamp(StashBoardPlugin.PagesKept.Value, 1, 20), v =>
				{
					StashBoardPlugin.PagesKept.Value = Mathf.RoundToInt(v);
					OnEveryBoard(b => b.TrimKept(), false);
					UpdatePresetButtons();
				}, 1, 20, 1, 20, 1, num, 3, false);
				y -= step;
				SwitchRow("Last page of each set", y, StashBoardPlugin.OnePerSet.Value, true, () =>
				{
					StashBoardPlugin.OnePerSet.Value = !StashBoardPlugin.OnePerSet.Value;
					if (!StashBoardPlugin.OnePerSet.Value) OnEveryBoard(b => { foreach (KeptPage kp in b._kept) kp.Pinned = false; b.TrimKept(); }, false);
					ShowOptions(PerfTab);
				});
				EndRows(!StashBoardPlugin.KeepPages.Value);
				y -= head;
				SectionHead("ICONS", x0, x1, y);
				y -= head;
				SwitchRow("Use icons", y, StashBoardPlugin.UseIcons.Value, true, () =>
				{
					StashBoardPlugin.UseIcons.Value = !StashBoardPlugin.UseIcons.Value;
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				// the slider up to 1000 MB, as almost all items are below; - and + go on
				StepRow("Icons from", y, () => Mathf.Clamp(StashBoardPlugin.IconFromMB.Value, 0, 5000), v =>
				{
					StashBoardPlugin.IconFromMB.Value = Mathf.RoundToInt(v);
					OnEveryBoard(b => b.RefreshMbTexts(), true); // MB on cards: orange from this size on
					UpdatePresetButtons();
				}, 0, 5000, 0, 1000, 10, v => Mathf.RoundToInt(v) + " MB", 150, false);
				EndRows(!StashBoardPlugin.UseIcons.Value); // Modular as icons works on its own
				y -= step;
				ChoiceRow("Modular as icons", y, new[] { "OFF", "FIRST TIME", "ALWAYS" }, (int)StashBoardPlugin.ModularIcons.Value, (int)ModularIconMode.FirstTime, k =>
				{
					StashBoardPlugin.ModularIcons.Value = (ModularIconMode)k;
					OnEveryBoard(b => b.RefreshMbTexts(), true); // MB on cards: orange
					ShowOptions(PerfTab);
				});
			}
			else
			{
				SectionHead("DEBUG", x0, x1, y);
				y -= head;
				SwitchRow("Stats panel", y, StashBoardPlugin.StatsPanel.Value, false, () =>
				{
					StashBoardPlugin.StatsPanel.Value = !StashBoardPlugin.StatsPanel.Value;
					bool show = StashBoardPlugin.StatsPanel.Value;
					OnEveryBoard(b => { if (show) b.BuildStatPanel(); else b.DestroyStatPanel(); }, false);
					ShowOptions(PerfTab);
				});
				y -= step;
				SwitchRow("MB on cards", y, StashBoardPlugin.MBOnCards.Value, false, () =>
				{
					StashBoardPlugin.MBOnCards.Value = !StashBoardPlugin.MBOnCards.Value;
					OnEveryBoard(b => b.RefreshMbTexts(), true);
					ShowOptions(PerfTab);
				});
				y -= step;
				SwitchRow("Detailed log", y, StashBoardPlugin.DetailedLog.Value, false, () =>
				{
					StashBoardPlugin.DetailedLog.Value = !StashBoardPlugin.DetailedLog.Value;
					ShowOptions(PerfTab);
				});
			}
		}

		// ---------- presets: LOADING, PRELOAD, MEMORY and ICONS at once (DEBUG is left as it is) ----------

		private static readonly string[] PresetNames = { "LIGHT", "STANDARD", "FAST", "CUSTOM" };
		// Items at once, Preload, Pages around, Other sets, Around other sets, Keep pages, Pages to keep, Last page of each set,
		// Use icons, Icons from (MB), Modular as icons (ModularIconMode). STANDARD = the defaults.
		private static readonly int[][] Presets =
		{
			new[] { 4, 0, 1, 0, 0, 1, 2, 1, 1, 100, 2 },
			new[] { 8, 1, 1, 1, 0, 1, 3, 1, 1, 150, 1 },
			new[] { 16, 1, 2, 1, 1, 1, 6, 1, 1, 300, 1 },
		};
		private BoardButton[] _presetButtons; // as PresetNames; CUSTOM lit when the values match no other

		private static int[] PerfValues()
		{
			return new[]
			{
				StashBoardPlugin.ItemsAtOnce.Value, StashBoardPlugin.Preload.Value ? 1 : 0, StashBoardPlugin.PagesAround.Value,
				StashBoardPlugin.OtherSets.Value ? 1 : 0, StashBoardPlugin.AroundThose.Value, StashBoardPlugin.KeepPages.Value ? 1 : 0,
				StashBoardPlugin.PagesKept.Value, StashBoardPlugin.OnePerSet.Value ? 1 : 0, StashBoardPlugin.UseIcons.Value ? 1 : 0,
				StashBoardPlugin.IconFromMB.Value, (int)StashBoardPlugin.ModularIcons.Value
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

		/// <summary>The values CUSTOM brings back (settings file, Preset > Custom); null if there are none, or not as many as now.</summary>
		private static int[] CustomValues()
		{
			string[] s = (StashBoardPlugin.CustomPreset.Value ?? "").Split(',');
			int[] v = new int[Presets[0].Length];
			if (s.Length != v.Length) return null;
			for (int i = 0; i < v.Length; i++)
				if (!int.TryParse(s[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
			v[10] = Mathf.Clamp(v[10], 0, 2);
			return v;
		}

		/// <summary>p: 0 ~ 2 Presets, 3 the kept CUSTOM values.</summary>
		private void ApplyPreset(int p)
		{
			int[] v = p < Presets.Length ? Presets[p] : CustomValues();
			if (v == null) return;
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
			StashBoardPlugin.ModularIcons.Value = (ModularIconMode)v[10];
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

		/// <summary>After every change, and as the page is made. Values of your own are kept as CUSTOM (the user, a99), over the ones before.</summary>
		private void UpdatePresetButtons()
		{
			int cur = CurrentPreset();
			if (cur < 0)
			{
				string now = string.Join(",", Array.ConvertAll(PerfValues(), x => x.ToString(CultureInfo.InvariantCulture)));
				if (StashBoardPlugin.CustomPreset.Value != now) StashBoardPlugin.CustomPreset.Value = now;
			}
			if (_presetButtons == null) return;
			for (int k = 0; k < 4; k++) if (_presetButtons[k] != null) _presetButtons[k].Lit = k < 3 ? cur == k : cur < 0;
			BoardButton own = _presetButtons[3];
			if (own == null) return;
			own.Disabled = CustomValues() == null; // nothing changed yet
			if (own.Label != null) own.Label.color = own.Disabled ? Seen(new Color(0.42f, 0.43f, 0.39f, 1f)) : _presetButtons[0].Label.color;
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
		private static float _memCheckAt, _memWarnAt; // one for all boards, small ones too (until 1.4.0-a80 each wrote its own line)
		private static bool _memWarned; // logged once each time PC memory gets low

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
