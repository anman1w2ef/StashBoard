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
	/// The top display: the pointed or held item (name, cells, real size), messages (Flash), and on the right how the page came
	/// (PRELOADED / FROM MEMORY) and the preload progress.
	/// </summary>
	public partial class Board
	{
		// ---------- top display ----------

		/// <summary>Top display: the item being placed, else the item being pointed at (name, cells, real size); trash mode warning.</summary>
		private void UpdateHeader(HandState placing)
		{
			if (_headTitle == null) return;
			string title = "", sub = "";
			Color titleColor = Color.white;
			Color subColor = new Color(0.80f, 0.84f, 0.90f, 1f);
			bool pointing = _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id);
			if (placing != null && placing.OverBin)
			{
				title = L("LET GO TO DELETE", "離すと削除");
				sub = placing.HeadTitle;
				titleColor = new Color(1f, 0.35f, 0.25f, 1f);
			}
			else if (placing != null)
			{
				title = placing.HeadTitle;
				sub = placing.HeadSub;
			}
			else if (PublishingKid() != null)
			{
				// the side panel's small page view (or its BAG slot): what is held over it / pointed at there
				Board m = PublishingKid();
				title = m._pubTitle;
				sub = m._pubSub;
				titleColor = m._pubTitleColor;
				subColor = m._pubSubColor;
			}
			else if (PointingAtDeleted())
			{
				DeletedTexts();
				title = _delTitle;
				sub = _delSub;
				if (_trashMode && _delPointed.BagId == null) titleColor = new Color(1f, 0.45f, 0.38f, 1f);
				else if (_delMissing) subColor = MissingColor;
			}
			else if (_trashMode)
			{
				title = "TRASH MODE";
				titleColor = new Color(1f, 0.45f, 0.38f, 1f);
				if (!pointing)
				{
					int tk = (Ja ? 1 : 0) + (PointerAlways ? 2 : 0);
					if (tk != _trashSubKey || _trashSub == null)
					{
						_trashSubKey = tk;
						_trashSub = Ja
							? (PointerAlways ? "アイテムを指すか手を寄せて" : "B / Y を押して指すか手を寄せて") + "トリガーで削除。  -PAGE：ページごと削除。"
							: (PointerAlways ? "Point at or reach an item" : "Hold B / Y and point, or reach an item") + ": trigger deletes it.  -PAGE: a page and its items.";
					}
					sub = _trashSub;
				}
				else
				{
					if (!HeaderCached(_tooltipEntry, true)) _hdrSub = L("Pull the trigger to DELETE:  ", "トリガーで削除：") + NameOf(_tooltipEntry);
					sub = _hdrSub;
				}
			}
			else if (pointing)
			{
				StashEntry e = _tooltipEntry;
				if (!HeaderCached(e, false))
				{
					_hdrTitle = HeaderName(e);
					_hdrSub = e.W + " x " + e.H;
					if (e.LongCm > 0f) _hdrSub += "   " + RealSize(e.LongCm, e.ShortCm);
					if (!string.IsNullOrEmpty(e.Caliber)) _hdrSub += "   " + e.Caliber;
					if (_hdrRounds > 0) _hdrSub += "   " + _hdrRounds + L(_hdrRounds == 1 ? " round" : " rounds", " 発");
				}
				title = _hdrTitle;
				sub = _hdrSub;
				// not loaded because a mod is missing: which parts
				List<string> miss;
				if (_modMissing.Contains(e.Id) && _missingParts.TryGetValue(e.Id, out miss))
				{
					sub = Host.MissingText(e.Id, miss);
					subColor = MissingColor;
				}
				string need = NeedTextOf(e);
				if (need != null)
				{
					sub = need;
					subColor = MisfitTextColor;
				}
				long hb;
				if (_away.Contains(e.Id))
				{
					sub = L("On another board.  Trigger: bring it here.  Grip: take it.", "別のボードにあります。　トリガー：こちらに移す　グリップ：手に取る");
					subColor = new Color(0.75f, 0.85f, 1f, 1f);
				}
				else if (_iconEntries.Contains(e.Id) && _later.Contains(e.Id))
				{
					sub = LaterSub(e);
					subColor = new Color(0.75f, 0.85f, 1f, 1f);
				}
				else if (_iconEntries.Contains(e.Id) && SaysOf(e.Id) == SayBlocked)
				{
					sub = BlockedSub();
					subColor = MinusColor;
				}
				else if (_iconEntries.Contains(e.Id) && AskedAgain(e.Id))
				{
					sub = _warnedText;
					subColor = MinusColor;
				}
				else if (_iconEntries.Contains(e.Id) && _heavyBytes.TryGetValue(e.Id, out hb))
				{
					bool ja = Ja;
					long parts = OptimizerParts.MemoryFor(e);
					if ((object)_iconSubFor != (object)e.Id || _iconSubBytes != hb || _iconSubParts != parts || _iconSubJa != ja || _iconSub == null)
					{
						_iconSubFor = e.Id;
						_iconSubBytes = hb;
						_iconSubParts = parts;
						_iconSubJa = ja;
						string mb = (hb > 0 ? L("about ", "約 ") + AboutMB(hb) : "") + (parts > 0 ? (hb > 0 ? L(" + ", " ＋ ") : "") + L("about " + AboutMB(parts) + " for its parts", "部品 約 " + AboutMB(parts)) : "");
						_iconSub = L("Not loaded", "未読み込み") + (mb.Length > 0 ? L(" (" + mb + ")", "（" + mb + "）") : "") + L(".  Trigger: load it.  Grip: take it.", "。　トリガー：読み込む　グリップ：手に取る");
					}
					sub = _iconSub;
					subColor = new Color(0.75f, 0.85f, 1f, 1f);
				}
				else
				{
					float lf = LoadingFor(e); // loading: for how long (LoadingMarks.cs)
					if (lf >= 0f)
					{
						sub = LoadingSub(e, lf);
						subColor = new Color(0.75f, 0.85f, 1f, 1f);
					}
				}
			}
			else if (_hintButton != null)
			{
				// what the pointed icon button does
				if ((object)_hintFor != (object)_hintButton.Hint)
				{
					_hintFor = _hintButton.Hint;
					int bar = _hintFor.IndexOf('|');
					_hintTitle = bar >= 0 ? _hintFor.Substring(0, bar) : _hintFor;
					_hintSub = bar >= 0 ? _hintFor.Substring(bar + 1) : "";
				}
				title = _hintTitle;
				sub = _hintSub;
				titleColor = Color.Lerp(_pal.Accent, Color.white, 0.35f);
			}
			else if (_groupIndex < Data.Groups.Count)
			{
				// nothing pointed at: which set / page this is
				string gn = Group.Name;
				if ((object)gn != (object)_idleTitleFor || _idleTitle == null) { _idleTitleFor = gn; _idleTitle = gn.ToUpperInvariant(); }
				title = _idleTitle;
				titleColor = _pal.Muted;
				if (_idleSubPage != _pageIndex || _idleSubCount != Group.Pages.Count || _idleSub == null)
				{
					_idleSubPage = _pageIndex;
					_idleSubCount = Group.Pages.Count;
					_idleSub = "PAGE " + (_pageIndex + 1) + " / " + Group.Pages.Count;
				}
				sub = _idleSub;
				subColor = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.8f);
			}
			if (IsMini)
			{
				// no top display of its own: the board shows it
				if (placing != null || pointing)
				{
					_pubTitle = title;
					_pubSub = sub;
					_pubTitleColor = titleColor;
					_pubSubColor = subColor;
					_pubFrame = Time.frameCount;
				}
				return;
			}
			if (_rightColW > 0f && title.Length > 0)
			{
				float avail = Mathf.Max(0.05f * _ui, _headTextW - _rightColW);
				int key = Mathf.RoundToInt(avail * 2000f) + Mathf.RoundToInt(TextUnit() * 100000f) * 7919;
				if (title != _fitTitleSrc || key != _fitTitleKey)
				{
					_fitTitleSrc = title;
					_fitTitleKey = key;
					_fitTitle = FitName(_headTitle, 0.0030f * _ui, title, avail, TextUnit(), 0.7f);
				}
				title = _fitTitle;
			}
			if (_headTitle.text != title) _headTitle.text = title;
			if (_headTitle.color != titleColor) _headTitle.color = titleColor;
			_headSubFull = sub;
			if (_headSub.color != subColor) _headSub.color = subColor;
		}

		private static readonly Color MissingColor = new Color(1f, 0.82f, 0.35f, 1f);
		private string _headSubFull = "";
		private string _lineSub, _lineInfo, _lineSubFit, _lineInfoFit; // the lower line as last fitted
		private int _lineKey;

		/// <summary>
		/// The top display's lower line: left what is pointed at, right a message or what is on the page. Nothing is cut (the user,
		/// a83): where both do not fit side by side, smaller letters, then more lines. A message comes first, else the left text; the
		/// other one gets the room beside it, or is left out.
		/// </summary>
		private void FitHeadLine(string info, bool message)
		{
			string sub = IsMini || _headSub == null ? "" : _headSubFull;
			float unit = TextUnit();
			int key = (Mathf.RoundToInt(_headTextW * 2000f) * 7919 + Mathf.RoundToInt(unit * 100000f)) * 2 + (message ? 1 : 0);
			if (key != _lineKey || sub != _lineSub || info != _lineInfo)
			{
				_lineKey = key;
				_lineSub = sub;
				_lineInfo = info;
				_lineSubFit = sub;
				_lineInfoFit = info;
				float cs = 0.0022f * _ui, ci = 0.0020f * _ui; // their usual sizes (Build.cs)
				if (_headSub != null) _headSub.characterSize = cs;
				_infoText.characterSize = ci;
				_infoText.alignment = TextAlignment.Right;
				float ws = LineWidth(_headSub, sub, unit), wi = LineWidth(_infoText, info, unit), gap = 0.03f * _ui;
				float both = ws > 0f && wi > 0f ? ws + gap + wi : ws + wi;
				if (both > _headTextW)
				{
					float s = _headTextW / both * 0.99f;
					if (s >= 0.8f)
					{
						cs *= s;
						ci *= s;
					}
					else if (message) FitBoth(_infoText, ref ci, ref _lineInfoFit, _headSub, ref cs, ref _lineSubFit, gap, unit);
					else FitBoth(_headSub, ref cs, ref _lineSubFit, _infoText, ref ci, ref _lineInfoFit, gap, unit);
					if (_headSub != null) _headSub.characterSize = cs;
					_infoText.characterSize = ci;
				}
			}
			if (!IsMini && _headSub != null && _headSub.text != _lineSubFit) _headSub.text = _lineSubFit;
			if (_infoText.text != _lineInfoFit) _infoText.text = _lineInfoFit;
		}

		/// <summary>The first text whole, the second in the room beside it (or not at all).</summary>
		private void FitBoth(TextMesh a, ref float ca, ref string ta, TextMesh b, ref float cb, ref string tb, float gap, float unit)
		{
			float maxH = 0.030f * _ui, baseA = ca; // under the title
			int lines;
			bool fits;
			string second = tb;
			tb = "";
			if (a == null) return;
			string first = ta;
			if (b != null && second.Length > 0)
			{
				// side by side: the second at least 30 % of the width
				ta = FitMessage(a, baseA, first, _headTextW * 0.7f - gap, maxH, unit, 0.7f, 2, out ca, out lines, out fits);
				if (fits)
				{
					float wide = 0f;
					foreach (string l in ta.Split('\n')) wide = Mathf.Max(wide, Ink(a, l) * ca * unit);
					float baseB = cb;
					string t = FitMessage(b, baseB, second, _headTextW - wide - gap, maxH, unit, 0.7f, 2, out cb, out lines, out fits);
					if (fits)
					{
						tb = t;
						return;
					}
					cb = baseB;
				}
			}
			ta = FitMessage(a, baseA, first, _headTextW, maxH, unit, 0.6f, 3, out ca, out lines, out fits);
		}

		private void Flash(string text, float secs = 2.5f)
		{
			if (Host != this)
			{
				Host.Flash(text, secs); // shown on the board's top display
				Host._flashAmmo = IsAmmoSlot;
				return;
			}
			_flashText = text;
			_flashAmmo = false;
			_flashUntil = Time.unscaledTime + secs + Mathf.Max(0, text.Length - 40) * (Ja ? 0.08f : 0.04f); // a long one takes longer to read
		}

		// ---------- right column: how the page came, preload progress ----------

		private static readonly Color PreloadedColor = new Color(0.40f, 1f, 0.62f, 1f);
		private static readonly Color MemoryColor = new Color(0.55f, 0.78f, 1f, 1f);

		/// <summary>
		/// A page just opened: say where its items came from (nothing for a page loaded the usual way). Only with DEBUG > Stats panel
		/// (1.4.0-a95; until then always, on a display that has the item's own line to show).
		/// </summary>
		private void FlashSource(int restored, List<StashEntry> toLoad)
		{
			int total = restored + toLoad.Count, pre = 0;
			foreach (StashEntry e in toLoad) if (!string.IsNullOrEmpty(e.ItemID) && _preloadFresh.Contains(e.ItemID)) pre++;
			string text = "";
			Color col = Color.white;
			if (!StashBoardPlugin.StatsPanel.Value) { }
			else if (restored > 0) { text = restored == total ? "FROM MEMORY" : "FROM MEMORY  " + restored + "/" + total; col = MemoryColor; }
			else if (pre > 0) { text = pre == toLoad.Count ? "PRELOADED" : "PRELOADED  " + pre + "/" + toLoad.Count; col = PreloadedColor; }
			_srcText = text;   // a page opened before the last one faded: replaced (or cleared)
			_srcColor = col;
			_srcStart = Time.unscaledTime;
			if (_headSource != null) _headSource.text = ""; // placed again for the new text
			UpdateRightColumnWidth();
		}

		/// <summary>Shows at its size and color as the page opens, stays a moment, then fades.</summary>
		private void AnimateSource()
		{
			if (_headSource == null) return;
			const float Hold = 1.0f, Fade = 1.6f;
			float t = Time.unscaledTime - _srcStart;
			if (_srcText.Length == 0 || t > Hold + Fade)
			{
				if (_headSource.text.Length > 0) { _headSource.text = ""; UpdateRightColumnWidth(); }
				return;
			}
			if (_headSource.text != _srcText)
			{
				_headSource.text = _srcText;
				float w = InkWidth(_headSource, _srcText);
				float half = w > 0f ? w * _srcSize * TextUnit() / 2f : _srcText.Length * 2.5f * _srcSize;
				_headSource.transform.localPosition = new Vector3(_srcRightX - half, _srcY, -0.003f);
			}
			float a = t <= Hold ? 1f : 1f - Mathf.Clamp01((t - Hold) / Fade);
			Color c = _srcColor;
			c.a = a * a * (3f - 2f * a);
			_headSource.color = c;
		}

		private string _preloadLineShown;
		private int _preloadLineKey = int.MinValue;

		/// <summary>
		/// "PRELOAD 64%": how much of what is in range has been loaded ahead (only with DEBUG > Stats panel). Always, in orange:
		/// preload stands still because the PC is running out of memory. Nothing while preload is off.
		/// </summary>
		private void UpdatePreloadLine()
		{
			if (_headPreload == null) return;
			bool stats = StashBoardPlugin.StatsPanel.Value;
			int key = !StashBoardPlugin.Preload.Value || _preloadElsewhere || !(stats || _preloadAtLimit) ? -2
				: (_preloadPct + 2) * 8 + (_preloadAtLimit ? 1 : 0) + (stats ? 2 : 0) + (Ja ? 4 : 0);
			if (key == _preloadLineKey) return;
			_preloadLineKey = key;
			string t;
			Color c = new Color(0.62f, 0.70f, 0.80f, 1f);
			if (key == -2) t = "";
			else if (_preloadAtLimit)
			{
				t = (stats ? "PRELOAD " + (_preloadPct >= 0 ? _preloadPct + "%  " : "") + "- " : "") + L("PC MEMORY LOW", "PC のメモリ不足");
				c = new Color(1f, 0.62f, 0.35f, 1f);
			}
			else if (_preloadPct < 0) t = "PRELOAD ...";
			else
			{
				t = "PRELOAD " + _preloadPct + "%";
				if (_preloadPct >= 100) c = new Color(0.45f, 0.85f, 0.60f, 1f);
			}
			if ((object)t == (object)_preloadLineShown || t == _preloadLineShown) return;
			_preloadLineShown = t;
			_headPreload.text = t;
			_headPreload.color = c;
			UpdateRightColumnWidth();
		}

		private void UpdateRightColumnWidth()
		{
			float unit = TextUnit(), w = 0f;
			if (_headPreload != null && !string.IsNullOrEmpty(_headPreload.text))
			{
				float iw = InkWidth(_headPreload, _headPreload.text);
				w = Mathf.Max(w, iw > 0f ? iw * _headPreload.characterSize * unit : _headPreload.text.Length * 5f * _headPreload.characterSize);
			}
			if (_srcText.Length > 0 && _headSource != null)
			{
				float iw = InkWidth(_headSource, _srcText);
				w = Mathf.Max(w, iw > 0f ? iw * _srcSize * unit : _srcText.Length * 5f * _srcSize);
			}
			_rightColW = w > 0f ? w + 0.03f * _ui : 0f;
		}
	}
}
