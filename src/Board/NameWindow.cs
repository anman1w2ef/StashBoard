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
	/// The item name window: the name (and missing mods, rounds, ...) of the pointed item on a plate at the item.
	/// </summary>
	public partial class Board
	{
		// ---------- item name window ----------

		/// <summary>True if the header texts for e are still right (else the cache is set to e and they must be built).</summary>
		private bool HeaderCached(StashEntry e, bool trash)
		{
			int rounds = RoundCount(e);
			bool ja = Ja;
			if (_hdrEntry == e && _hdrTrash == trash && _hdrW == e.W && _hdrH == e.H && _hdrL == e.LongCm && _hdrS == e.ShortCm
				&& _hdrRounds == rounds && (object)_hdrCal == (object)e.Caliber && _hdrSub != null && _hdrJa == ja) return true;
			_hdrJa = ja;
			_hdrEntry = e;
			_hdrTrash = trash;
			_hdrW = e.W; _hdrH = e.H; _hdrL = e.LongCm; _hdrS = e.ShortCm;
			_hdrRounds = rounds;
			_hdrCal = e.Caliber;
			return false;
		}

		private bool _tooltipModMissing, _tooltipIcon, _tooltipAway, _tooltipJa;
		private int _tooltipSays;
		private string _tooltipNeed;
		private GameObject _tooltipMask; // depth mask behind the window

		/// <summary>An item of this board is pointed at (or reached) this frame.</summary>
		private bool PointingAtItem()
		{
			return _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id);
		}

		private void UpdateTooltip()
		{
			if (IsMini && !IsBagBoard)
			{
				// the board draws the small page's nameplate (bigger, and free to reach over the board); a bag's panel has no
				// board behind it: it draws its own
				if (_tooltipRoot != null && _tooltipRoot.activeSelf) _tooltipRoot.SetActive(false);
				return;
			}
			Board src = this;
			Vector3 local = _tooltipLocal;
			bool show = !_textHidden && PointingAtItem();
			for (int k = 0; k < MiniKids && !show && !_textHidden; k++)
			{
				Board m = MiniKid(k);
				if (m == null || !m.PointingAtItem()) continue;
				src = m;
				local = transform.InverseTransformPoint(m.transform.TransformPoint(m._tooltipLocal));
				show = true;
			}
			bool del = !show && !_textHidden && PointingAtDeleted(); // an item of the side panel's DELETED list, or of the BAG slot's
			if (del)
			{
				local = _delPointedAt;
				DeletedTexts();
				show = true;
			}
			if (!show)
			{
				if (_tooltipRoot != null && _tooltipRoot.activeSelf) _tooltipRoot.SetActive(false);
				return;
			}
			StashEntry e = del ? _delPointed.Item : src._tooltipEntry;
			bool trash = _trashMode && !(del && _delPointed.BagId != null); // the BAG slot's list: only taking out
			bool modMissing = !del && src._modMissing.Contains(e.Id);
			string need = del || _trashMode ? null : src.NeedTextOf(e); // the same string until it changes
			bool isIcon = !del && src._iconEntries.Contains(e.Id), isAway = isIcon && src._away.Contains(e.Id);
			int says = isIcon ? src.SaysOf(e.Id) : 0;
			if (del)
			{
				_tooltipFor = null; // made again for the next stored item
				_tooltipString = _delPlate;
			}
			else if (_tooltipFor != e || _tooltipForTrash != _trashMode || (object)_tooltipCal != (object)e.Caliber || _tooltipString == null || _tooltipModMissing != modMissing || (object)_tooltipNeed != (object)need || _tooltipIcon != isIcon || _tooltipAway != isAway || _tooltipSays != says || _tooltipJa != Ja)
			{
				_tooltipFor = e;
				_tooltipForTrash = _trashMode;
				_tooltipCal = e.Caliber;
				_tooltipModMissing = modMissing;
				_tooltipNeed = need;
				_tooltipIcon = isIcon;
				_tooltipAway = isAway;
				_tooltipSays = says;
				_tooltipJa = Ja;
				List<string> miss = null;
				if (modMissing && !_trashMode) src._missingParts.TryGetValue(e.Id, out miss);
				string name = TooltipName(e);
				int nl = name.IndexOf('\n');
				string first = nl < 0 ? name : name.Substring(0, nl), rest = nl < 0 ? "" : name.Substring(nl);
				_tooltipString = (_trashMode ? L("DELETE:  ", "削除：  ") : "") + first
					+ (modMissing && !_trashMode ? L("   (mod missing: not loaded)", "   （mod が足りないため、読み込んでいません）")
					: isAway && !_trashMode ? L("   (on another board)", "   （別のボードにあります）")
					: says == SayBlocked && !_trashMode ? L("   (cannot be loaded now)", "   （今は読み込めません）")
					: says == SayAgain && !_trashMode ? L("   (press again to load)", "   （もう一度押すと読み込みます）") : "") + rest + (miss != null ? MissingLines(miss) : "") + (need != null ? "\n" + need : "");
			}
			string text = _tooltipString;
			if (_tooltipTrash != trash || _tooltipMeshId != e.Id)
			{
				_tooltipTrash = trash;
				_tooltipMeshId = e.Id;
				_tooltipW = -1f; // redraw in the other colors
			}
			if (_tooltipText.text != text)
			{
				_tooltipText.text = text;
				_tooltipTextFrame = Time.frameCount;
			}

			// Window size: estimated at first, then from the measured text once it has been drawn
			float cs = _tooltipText.characterSize;
			int lines = 1, longest = 0, run = 0;
			foreach (char ch in text) { if (ch == '\n') { lines++; run = 0; } else if (++run > longest) longest = run; }
			float h = cs * _tooltipText.fontSize * 0.1f * 1.2f * lines + 0.012f * _ui;
			float textW = longest * cs * 4.5f;
			if (_tooltipTextRenderer == null) _tooltipTextRenderer = _tooltipText.GetComponent<Renderer>();
			Renderer tr = _tooltipTextRenderer;
			if (Time.frameCount > _tooltipTextFrame + 1 && tr != null && tr.enabled && _tooltipRoot.activeSelf)
			{
				float measured = MeasuredWidth(tr);
				if (measured > 1e-5f) textW = measured;
			}
			float w = textW + 0.02f * _ui;

			// Next to the pointer, in front of the items, kept on the board (on the side panel: not past its right edge)
			float x, y;
			if (src == this && !del)
			{
				x = Mathf.Clamp(local.x + 0.02f * _ui, -_bw / 2f, _bw / 2f + 0.05f * _ui - w);
				y = Mathf.Clamp(local.y + 0.02f * _ui + h, -_bh / 2f + h, _bh / 2f + 0.05f * _ui);
			}
			else
			{
				x = Mathf.Min(local.x + 0.02f * _ui, _panelCx + _panelW / 2f - w);
				y = local.y + 0.02f * _ui + h;
			}
			// in front of the pointed item: thick ones (armor, bags) reach far out
			float tz = -0.16f;
			if (src != this) tz = Mathf.Min(tz, local.z - 0.04f / Mathf.Max(0.01f, _scale)); // the side panel's page lies further out
			Displayed td;
			if (src._displayed.TryGetValue(e.Id, out td) && td.Obj != null)
			{
				float front = src == this ? td.FrontZ : transform.InverseTransformPoint(src.transform.TransformPoint(new Vector3(0f, 0f, td.FrontZ))).z;
				tz = Mathf.Min(tz, front - 0.04f / Mathf.Max(0.01f, _scale));
			}
			_tooltipRoot.transform.localPosition = new Vector3(x, y, tz);
			_tooltipBack.transform.localPosition = new Vector3(w / 2f, -h / 2f, 0.001f);
			// no text behind the window shows through it, of the cards, a bag's message or its bar (the user, a82: a message came out
			// over the name), nor the game's UI (the item spawner's, a32)
			if (_tooltipMask == null)
			{
				_tooltipMask = MakeDepthMask("TooltipDepth", Vector3.zero, Vector2.one, true);
				if (_tooltipMask != null) _tooltipMask.transform.SetParent(_tooltipRoot.transform, false);
			}
			if (_tooltipMask != null)
			{
				_tooltipMask.transform.localPosition = new Vector3(w / 2f, -h / 2f, 0.002f);
				_tooltipMask.transform.localScale = new Vector3(w, h, 1f);
			}
			_tooltipText.transform.localPosition = new Vector3(0.01f * _ui, -h / 2f, 0f);
			if (Mathf.Abs(w - _tooltipW) > 0.002f || Mathf.Abs(h - _tooltipH) > 0.002f)
			{
				_tooltipW = w;
				_tooltipH = h;
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				// as up to a44 (the user, a55: a47's darker plate back to the old one)
				Color wt = trash ? new Color(0.55f, 0.06f, 0.04f, 0.95f) : _pal.WindowTop;
				Color wb = trash ? new Color(0.30f, 0.03f, 0.02f, 0.95f) : _pal.WindowBottom;
				Color wl = trash ? new Color(1f, 0.80f, 0.10f, 1f) : _pal.WindowLine;
				AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.10f, wt, wb, true, 0.002f * _ui, wl);
				ApplyMesh(_tooltipMesh, v, col, t);
			}
			if (!_tooltipRoot.activeSelf) _tooltipRoot.SetActive(true);
		}
	}
}
