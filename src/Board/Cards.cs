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
	/// The cards on the grid: one per stored item, in its color, with its name (top right), caliber (bottom left), round count
	/// (bottom right) and, with DEBUG > MB on cards, its MB (top left). Also the cells' frames.
	/// </summary>
	public partial class Board
	{
		// ---------- cells and cards ----------

		/// <summary>Cell frames: full size on free cells, smaller and fainter under stored items.</summary>
		private void RebuildCells()
		{
			_cellsDirty = false;
			if (_cellMesh == null) return;
			bool[,] occ = new bool[_cols, _rows];
			if (_groupIndex < Data.Groups.Count && _pageIndex < Group.Pages.Count)
				foreach (StashEntry e in Page.Entries)
					for (int x = Mathf.Max(0, e.X); x < Mathf.Min(_cols, e.X + e.W); x++)
						for (int y = Mathf.Max(0, e.Y); y < Mathf.Min(_rows, e.Y + e.H); y++) occ[x, y] = true;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			float size = _cs * 0.84f;
			float lw = Mathf.Min(_cs * 0.022f, 0.0035f);
			Color line = NewCellLine;
			Color faint = UnderCellLine;
			Color wellTop = new Color(line.r, line.g, line.b, line.a * 0.20f), wellBot = new Color(line.r, line.g, line.b, line.a * 0.06f);
			// One mesh holds at most 65535 vertices (about 73 per cell with round corners): big grids get chamfered corners
			int seg = _cols * _rows * 73 > 60000 ? 1 : 5;
			for (int r = 0; r < _rows; r++)
				for (int col = 0; col < _cols; col++)
				{
					if (!_layout.Usable(col, r)) continue; // outside the compartments (a bag's): no cell
					bool o = occ[col, r];
					int ps = _layout.SectionOf(col, r);
					if (IsPouchSlot(ps))
					{
						// a bag's pouch slot: one frame for the whole slot
						CellRect sr = _layout.Sections[ps];
						if (col != sr.X || r != sr.Y) continue;
						float ssz = sr.W * _cs - (_cs - size);
						float pz = o ? ssz * 0.55f : ssz;
						AddRoundRect(v, c, t, FootprintCenter(sr.X, sr.Y, sr.W, sr.H), pz, pz, pz * Fillet, wellTop, wellBot, false, o ? lw * 0.7f : lw, o ? faint : line, seg);
						continue;
					}
					float sz = o ? size * 0.55f : size;
					AddRoundRect(v, c, t, FootprintCenter(col, r, 1, 1), sz, sz, sz * Fillet, wellTop, wellBot, false, o ? lw * 0.7f : lw, o ? faint : line, seg); // a frame only
				}
			ApplyMesh(_cellMesh, v, c, t);
		}

		// Corner rounding: just a slight chamfer
		private const float Fillet = 0.05f;

		private float CardRadius { get { return _cs * 0.84f * Fillet; } }

		/// <summary>Card colors by item category and slot state, from the selected palette.</summary>
		private void CardColors(StashEntry e, SlotState st, bool misfit, out Color tl, out Color br, out Color line)
		{
			if (misfit)
			{
				MisfitColors(out tl, out br, out line);
				return;
			}
			Palette.Card card;
			switch (st)
			{
				case SlotState.Error: card = _pal.Error; break;
				case SlotState.MissingParts: card = _pal.Missing; break;
				case SlotState.Loading:
				case SlotState.Icon:
				case SlotState.NotShown: card = _pal.Loading; break;
				default:
					FVRObject fo = LookupObject(e.ItemID);
					int cat = fo != null ? (int)fo.Category : -1;
					// Some mods file a magazine as a firearm (MP5 50 drum, Galil, M2 fuel tank): the object itself decides
					Displayed d;
					if (_displayed.TryGetValue(e.Id, out d) && d.Obj != null
						&& (d.Obj is FVRFireArmMagazine || d.Obj is FVRFireArmClip || d.Obj is Speedloader || d.Obj is FVRFireArmRound))
						cat = (int)FVRObject.ObjectCategory.Magazine;
					card = _pal.ForCategory(cat);
					break;
			}
			NewCardColors(card, st == SlotState.Error || st == SlotState.MissingParts, _modMissing.Contains(e.Id), out tl, out br, out line);
		}

		// ---------- a card and its texts ----------

		private void SetSlot(StashEntry e, SlotState st)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s) || s.Fill == null)
			{
				s = new Slot { Id = e.Id };
				Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
				float gap = _cs * 0.12f;
				s.W = e.W * _cs - gap;
				s.H = e.H * _cs - gap;
				s.X = e.X; s.Y = e.Y; s.CellsW = e.W; s.CellsH = e.H;
				s.Rounds = RoundCount(e);
				s.Capacity = e.Capacity;
				s.Caliber = e.Caliber;
				s.Fill = new GameObject("Card");
				s.Fill.transform.SetParent(transform, false);
				s.Fill.transform.localPosition = new Vector3(c.x, c.y, -0.001f);
				s.Mesh = new Mesh();
				s.Fill.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
				MeshRenderer mr = s.Fill.AddComponent<MeshRenderer>();
				mr.sharedMaterial = _matCards;
				mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				mr.receiveShadows = false;
				AddPointable(s.Fill, BoardPointable.PointKind.Slot, e, new Vector3(s.W, s.H, 0.02f));
				{
					// Inside the card, clear of the rounded corner
					float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
					string full = CardName(e);
					s.Texts.Add(MakeSlotText("SlotName", new Vector3(c.x + e.W * _cs / 2f - pad, c.y + e.H * _cs / 2f - pad, s.TextZ),
						LabelCharSize * _gu, TextAnchor.UpperRight, full, s.W - pad * 1.5f, CardText, true));
				}
				s.Pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				s.CaliberMax = s.W - s.Pad * 1.5f;
				if (!string.IsNullOrEmpty(e.Caliber))
					AddCaliberText(s, e);
				Color cc;
				if (CornerCount(e, out cc) != null) AddCountText(s, e);
				_slots[e.Id] = s;
				s.State = (SlotState)(-1);
				_cellsDirty = true;
				if (StashBoardPlugin.MBOnCards.Value) RefreshMbText(e); // "+? MB" until it is measured; a kept page's items keep theirs
			}
			Displayed shown;
			bool misfit = st == SlotState.Loaded && _displayed.TryGetValue(e.Id, out shown) && shown.NeedW > 0;
			if (misfit) _misfits.Add(e.Id); else _misfits.Remove(e.Id);
			bool now = s.State != st || s.Misfit != misfit;
			if (now)
			{
				s.State = st;
				s.Misfit = misfit;
				s.Vault = e.VaultJson;
				Color tl, br, line;
				CardColors(e, st, misfit, out tl, out br, out line);
				if (!misfit && _containerEntries.Contains(e.Id) && st == SlotState.Loaded) { tl.a = 0f; br.a = 0f; } // bags / rigs: no card color
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				float clw = Mathf.Min(_cs * 0.018f, 0.003f) * (misfit ? 2f : 1f);
				AddRoundRect(v, col, t, Vector2.zero, s.W, s.H, CardRadius, tl, br, true, clw, line);
				if (tl.a > 0f && !misfit && st != SlotState.Error && st != SlotState.MissingParts) AddCardLight(v, col, t, s.W - clw * 2f, s.H - clw * 2f, tl);
				ApplyMesh(s.Mesh, v, col, t);
				ShowCardLoading(s, st == SlotState.Loading); // a turning ring while it loads
			}
			if (now && st != SlotState.Loading && e.Capacity > 0) RefreshCountText(e); // how full it is
			if (st == SlotState.Error) _errorEntries.Add(e.Id); else _errorEntries.Remove(e.Id);
			if (st == SlotState.MissingParts) _lossyEntries.Add(e.Id); else { _lossyEntries.Remove(e.Id); _modMissing.Remove(e.Id); }
			if (st == SlotState.Icon) _iconEntries.Add(e.Id);
			else
			{
				bool wasIcon = _iconEntries.Remove(e.Id);
				_away.Remove(e.Id);
				if (wasIcon && !StashBoardPlugin.MBOnCards.Value) RefreshMbText(e); // only icons say it then
				if (s.Icon != null) { Destroy(s.Icon); s.Icon = null; }
				if (s.IconMesh != null) { Destroy(s.IconMesh); s.IconMesh = null; }
			}
			RefreshMissingNote(s, e);
			RefreshCardNote(s, e);
		}

		/// <summary>Caliber in the card's lower-left corner.</summary>
		private void AddCaliberText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCaliber") return;
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
			s.Texts.Add(MakeSlotText("SlotCaliber", new Vector3(c.x - e.W * _cs / 2f + pad, c.y - e.H * _cs / 2f + pad, s.TextZ),
				LabelCharSize * _gu, TextAnchor.LowerLeft, e.Caliber, s.W - pad * 1.5f, CardText, true));
		}

		/// <summary>Round count in the card's lower-right corner (it wins over the caliber on the left).</summary>
		private void AddCountText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCount") return;
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
			Color col;
			string text = CornerCount(e, out col);
			if (text == null) return;
			s.Texts.Add(MakeSlotText("SlotCount", new Vector3(c.x + e.W * _cs / 2f - pad, c.y - e.H * _cs / 2f + pad, s.TextZ),
				LabelCharSize * _gu, TextAnchor.LowerRight, text, s.W - pad * 1.5f, col, true));
		}

		private static readonly Color CapacityColor = new Color(0.40f, 0.66f, 1f, 1f);

		/// <summary>
		/// Lower-right number: rounds in a stack (none for a round that cannot be stacked); a magazine or gun: rounds in it / most it
		/// takes ("17/30", "1+17/30"); while it loads only the most (blue). Null = none.
		/// </summary>
		private string CornerCount(StashEntry e, out Color color)
		{
			color = CardText;
			if (_rules.ShowFill)
			{
				// the AMMO tab's slot: how full it is
				Displayed sd;
				FireArmRoundType st;
				int loaded, cap;
				if (_displayed.TryGetValue(e.Id, out sd) && sd.Obj != null && MagState(sd.Obj, out st, out loaded, out cap)) return loaded + "/" + cap;
			}
			int n = RoundCount(e);
			if (n > 0)
			{
				// rounds that cannot be stacked (with this set's ammo setting): no number; stackable ones show 1 too
				Displayed d;
				FVRFireArmRound r = _displayed.TryGetValue(e.Id, out d) ? d.Obj as FVRFireArmRound : null;
				if (r != null && n <= 1 && SlotMaxRounds(r) <= 1) return null;
				return n.ToString();
			}
			Displayed shown;
			Slot s;
			string has = null;
			if (_displayed.TryGetValue(e.Id, out shown) && shown.Obj != null) has = LoadedOf(shown.Obj);
			else if (e.Capacity > 0 && _slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Icon || s.State == SlotState.Error || s.State == SlotState.NotShown || s.State == SlotState.MissingParts))
				has = LoadedInData(e);
			if (has != null) return OutOf(has, e.Capacity);
			if (e.Capacity > 0)
			{
				color = CapacityColor;
				return e.Capacity.ToString();
			}
			return null;
		}

		private void RefreshCountText(StashEntry e)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			RefreshNameText(s, e);
			Color col;
			string text = CornerCount(e, out col);
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotCount") continue;
				string full = text ?? "";
				if (full.Length != (st.Full ?? "").Length) FitCaliberAgain(s);
				st.Full = full;
				st.SetText(st.Full);
				st.Main.color = col;
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
			if (text == null) return;
			AddCountText(s, e);
			FitCaliberAgain(s);
		}

		/// <summary>The caliber has the room the number on its right leaves.</summary>
		private static void FitCaliberAgain(Slot s)
		{
			foreach (SlotText st in s.Texts)
				if (st.Go != null && st.Name == "SlotCaliber") st.FitPass = 0;
		}

		/// <summary>The card's name again (a stack's kinds and their counts change as rounds are added or taken).</summary>
		private void RefreshNameText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotName") continue;
				string full = CardName(e);
				if (full == st.Full) return;
				st.Full = full;
				if (full.IndexOf('\n') < 0) SetTextSize(st, LabelCharSize * _gu); // back to one line: full size again
				st.SetText(DisplayGuess(full, st.MaxW, st.Main.characterSize));
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
		}

		/// <summary>Text on a card: bold option and a dark shadow just behind it, so it reads on any card color or item.</summary>
		private SlotText MakeSlotText(string name, Vector3 localPos, float charSize, TextAnchor anchor, string full, float maxW, Color color, bool bold)
		{
			SlotText st = new SlotText();
			TextMesh tm = MakeText(name, localPos, charSize, anchor);
			bool right = anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight;
			if (right) tm.alignment = TextAlignment.Right; // lines of a stack's kinds end at the card's edge
			tm.color = color;
			if (bold) tm.fontStyle = FontStyle.Bold;
			st.Go = tm.gameObject;
			st.Name = name;
			st.Main = tm;
			if (_textShadowMat != null && _textShadowMat != _font.material)
			{
				TextMesh sh = MakeText(name + "Shadow", Vector3.zero, charSize, anchor);
				sh.transform.SetParent(tm.transform, false);
				float off = charSize * 0.55f;
				sh.transform.localPosition = new Vector3(off, -off, 0.0004f);
				sh.color = new Color(0f, 0f, 0f, 0.85f);
				sh.alignment = tm.alignment;
				if (bold) sh.fontStyle = FontStyle.Bold;
				sh.GetComponent<MeshRenderer>().sharedMaterial = _textShadowMat;
				st.Shadow = sh;
			}
			st.Full = full;
			st.HomeX = localPos.x;
			st.MaxW = maxW;
			st.SetText(DisplayGuess(full, maxW, charSize));
			st.FitPass = 0;
			st.FitFrame = Time.frameCount;
			return st;
		}

		/// <summary>
		/// Fit the card texts, from the font's own character widths (no waiting for the text to be drawn):
		/// the whole text, or its start + "...". The caliber (lower left) may use the left 2/3 of the card (less beside a long
		/// number), and is made smaller on small cards so "5.56x45mm" fits.
		/// </summary>
		private void FitLabels()
		{
			if (_textHidden) return;
			if (_textUnit <= 0f) CalibrateTextUnit();
			float unit = TextUnit();
			foreach (Slot sl in _slots.Values)
			{
				SlotText cal = null, cnt = null;
				foreach (SlotText st in sl.Texts)
				{
					if (st.Go == null) continue;
					if (st.Name == "SlotCaliber") cal = st;
					else if (st.Name == "SlotCount") cnt = st;
				}
				if (cal == null || cal.FitPass >= 4) continue;
				float avail = sl.W * 2f / 3f - sl.Pad; // from the left edge to 2/3 of the card, and not into the number on the right
				float cntW = cnt != null ? InkWidth(cnt.Main, cnt.Full) * cnt.Main.characterSize * unit : 0f;
				if (cntW > 0f) avail = Mathf.Min(avail, sl.W - 2f * sl.Pad - cntW - 0.006f);
				avail = Mathf.Max(0.01f, avail);
				float baseSize = LabelCharSize * _gu;
				float refW = InkWidth(_font, 64, FontStyle.Bold, CaliberFitRef);
				float size = refW > 0f ? Mathf.Clamp(avail / (refW * unit), baseSize * 0.6f, baseSize) : baseSize;
				if (Mathf.Abs(cal.Main.characterSize - size) > 1e-7f) SetTextSize(cal, size);
				cal.MaxW = avail;
			}
			foreach (KeyValuePair<string, Slot> kv in _slots)
			{
				Slot sl = kv.Value;
				bool fitted = false;
				foreach (SlotText s in sl.Texts)
				{
					if (s.Main == null || s.FitPass >= 4) continue;
					string full = s.Full ?? "";
					if (s.Name == "SlotName" && full.IndexOf('\n') >= 0) full = FitLineCount(sl, s, full, unit);
					float ncs;
					int nl;
					bool nf;
					ncs = 0f;
					string next = s.Name == "SlotWarn" ? FitMessage(s.Main, LabelCharSize * _gu, full, s.MaxW, sl.H * 0.8f, unit, 0.55f, 5, out ncs, out nl, out nf) // whole (the user, a83)
						: s.Name == "SlotState" ? FitMessage(s.Main, StateCharSize(sl), full, s.MaxW, StateTextH(sl), unit, 0.6f, 3, out ncs, out nl, out nf) // whole too (LongLoads.cs)
						: s.Name == "SlotCaliber" ? FitCaliber(s.Main, full, s.MaxW, unit) : FitCardText(s.Main, full, s.MaxW, unit);
					if (ncs > 0f) SetTextSize(s, ncs);
					if (next != s.Main.text) s.SetText(next);
					s.FitPass = 4;
					s.FitFrame = Time.frameCount;
					fitted = true;
				}
				Displayed d;
				if (fitted && _displayed.TryGetValue(kv.Key, out d)) LiftCardTexts(d, sl); // its size may have changed
			}
		}

		// The caliber always fits at least this long a name (made smaller on small cards; FitCaliber leaves out the mm)
		private const string CaliberFitRef = "5.56x45";

		/// <summary>
		/// A stack's kinds, one per line, above the caliber / count row: made smaller (down to 70 %) to fit more lines;
		/// if they still do not fit, the last line says how many more kinds there are.
		/// </summary>
		private string FitLineCount(Slot sl, SlotText s, string full, float unit)
		{
			string[] lines = full.Split('\n');
			const float LinePx = 74f; // line height of the font at size 64
			float baseSize = LabelCharSize * _gu;
			float availH = Mathf.Max(0.004f, sl.H - sl.Pad * 2f - baseSize * LinePx * unit); // the bottom row stays clear
			float size = baseSize;
			int fits = Mathf.FloorToInt(availH / (size * LinePx * unit));
			if (fits < lines.Length)
			{
				size = Mathf.Clamp(availH / (lines.Length * LinePx * unit), baseSize * 0.7f, baseSize);
				fits = Mathf.FloorToInt(availH / (size * LinePx * unit) + 0.01f);
			}
			fits = Mathf.Max(1, fits);
			if (Mathf.Abs(s.Main.characterSize - size) > 1e-7f) SetTextSize(s, size);
			if (fits >= lines.Length) return full;
			int keep = Mathf.Max(1, fits - 1);
			return string.Join("\n", lines, 0, keep) + "\n" + L("+" + (lines.Length - keep) + " more", "ほか " + (lines.Length - keep) + " 種類");
		}

		// ---------- removing cards ----------

		private Transform SlotAnchor(StashEntry e)
		{
			Slot s;
			if (_slots.TryGetValue(e.Id, out s) && s.Fill != null) return s.Fill.transform;
			return transform;
		}

		private static void DestroySlot(Slot s)
		{
			if (s.Fill != null) Destroy(s.Fill);
			if (s.Mesh != null) Destroy(s.Mesh);
			if (s.IconMesh != null) Destroy(s.IconMesh);
			s.Icon = null;
			s.IconMesh = null;
			if (s.MarkMesh != null) Destroy(s.MarkMesh);
			s.Mark = null;
			s.MarkMesh = null;
			s.Spinner = null; // went with the card
			foreach (SlotText st in s.Texts) if (st.Go != null) Destroy(st.Go);
			s.Texts.Clear();
		}

		private void RemoveSlot(StashEntry e)
		{
			RemoveSlotOf(e.Id);
		}

		private void RemoveSlotOf(string id)
		{
			Slot s;
			if (_slots.TryGetValue(id, out s))
			{
				DestroySlot(s);
				_slots.Remove(id);
			}
			_errorEntries.Remove(id);
			_lossyEntries.Remove(id);
			_misfits.Remove(id);
			_modMissing.Remove(id);
			_iconEntries.Remove(id);
			_away.Remove(id);
			_later.Remove(id);
			if (_tooltipEntry != null && _tooltipEntry.Id == id) _tooltipEntry = null;
			_cellsDirty = true;
		}

		private void ClearSlots()
		{
			foreach (Slot s in _slots.Values) DestroySlot(s);
			_slots.Clear();
			_errorEntries.Clear();
			_lossyEntries.Clear();
			_misfits.Clear();
			_modMissing.Clear();
			_iconEntries.Clear();
			_partsLeft.Clear();
			_later.Clear();
			_away.Clear();
			_tooltipEntry = null;
			_cellsDirty = true;
		}

		// ---------- card texts in front of the item ----------

		/// <summary>Name, caliber and count of a card: just in front of its item (never behind the card).</summary>
		private void SetCardTextDepth(StashEntry e, float frontZ)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			float z = Mathf.Min(-0.0025f, -0.0025f + (frontZ - 0.002f + 0.0025f) * 0.5f); // half way to the item's front
			Displayed d;
			_displayed.TryGetValue(e.Id, out d);
			// 1 cm in front of the card, so that they stay on it seen from the side (up to a45 they slid out over its
			// edge); LiftCardTexts brings those the item would hide in front of it. Else 3 cm more toward you (clear of grips at the edge).
			if (d != null && d.PartBoxes.Count > 0) z = -0.0025f - 0.01f / Mathf.Max(0.01f, _scale);
			else z -= 0.03f / Mathf.Max(0.01f, _scale);
			s.TextZ = z;
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null) continue;
				Vector3 p = st.Go.transform.localPosition;
				st.Go.transform.localPosition = new Vector3(p.x, p.y, z);
			}
			if (d != null) LiftCardTexts(d, s);
		}

		/// <summary>
		/// Where the item's pieces are, seen from the front (board X / Y box of each mesh) and how far toward you each one
		/// comes: used to bring a card text in front of the item only where the item would hide it.
		/// </summary>
		private void ReadPartBoxes(Displayed d)
		{
			d.PartBoxes.Clear();
			if (d.Obj == null) return;
			try
			{
				Transform board = transform;
				foreach (Renderer r in d.Obj.GetComponentsInChildren<Renderer>())
				{
					if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
					Mesh mesh = null;
					MeshRenderer mr = r as MeshRenderer;
					SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
					if (mr != null) { MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; }
					else if (smr != null) mesh = smr.sharedMesh;
					if (mesh == null) continue;
					Bounds mb = mesh.bounds;
					float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z0 = float.MaxValue;
					for (int i = 0; i < 8; i++)
					{
						Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
						Vector3 p = board.InverseTransformPoint(r.transform.TransformPoint(c));
						if (p.x < x0) x0 = p.x;
						if (p.x > x1) x1 = p.x;
						if (p.y < y0) y0 = p.y;
						if (p.y > y1) y1 = p.y;
						if (p.z < z0) z0 = p.z;
					}
					d.PartBoxes.Add(new PartBox { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Front = z0 });
				}
			}
			catch (Exception) { d.PartBoxes.Clear(); }
		}

		/// <summary>Like the name window over bags: a card text the item would hide comes just in front of the pieces in its way.</summary>
		private void LiftCardTexts(Displayed d, Slot s)
		{
			if (d == null || s == null || d.PartBoxes.Count == 0) return;
			float unit = TextUnit(), margin = 0.002f, ahead = 0.004f / Mathf.Max(0.01f, _scale);
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Main == null) continue;
				string t = st.Main.text;
				Vector3 p = st.Go.transform.localPosition;
				float z = s.TextZ, was = p.x;
				p.x = st.HomeX;
				if (!string.IsNullOrEmpty(t))
				{
					float k = st.Main.characterSize * unit, w = 0f;
					int lines = 0;
					foreach (string line in t.Split('\n'))
					{
						lines++;
						float iw = InkWidth(st.Main, line);
						w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * st.Main.characterSize);
					}
					float h = lines * 74f * k;
					TextAnchor a = st.Main.anchor;
					bool right = a == TextAnchor.UpperRight || a == TextAnchor.MiddleRight || a == TextAnchor.LowerRight;
					bool upper = a == TextAnchor.UpperLeft || a == TextAnchor.UpperCenter || a == TextAnchor.UpperRight;
					float x0 = (right ? p.x - w : p.x) - margin, x1 = (right ? p.x : p.x + w) + margin;
					float y0 = (upper ? p.y - h : p.y) - margin, y1 = (upper ? p.y : p.y + h) + margin;
					foreach (PartBox b in d.PartBoxes)
						if (b.Front < z && b.X1 > x0 && b.X0 < x1 && b.Y1 > y0 && b.Y0 < y1) z = Mathf.Min(z, b.Front - ahead);
				}
				if (z < s.TextZ && st.Main.anchor != TextAnchor.MiddleCenter)
				{
					// further out it slides over the card's edge when you look from the side: moved in a little
					TextAnchor an = st.Main.anchor;
					bool r = an == TextAnchor.UpperRight || an == TextAnchor.MiddleRight || an == TextAnchor.LowerRight;
					float slide = Mathf.Min((s.TextZ - z) * 0.5f, s.W * 0.12f);
					p.x += r ? -slide : slide;
				}
				if (Mathf.Abs(p.z - z) > 1e-5f || Mathf.Abs(was - p.x) > 1e-5f) st.Go.transform.localPosition = new Vector3(p.x, p.y, z);
			}
		}

		// ---------- debug: memory per item on the cards ----------

		/// <summary>
		/// A few seconds after an item appeared (its modular parts built), read how heavy the whole item is and keep it with
		/// the stored item: next time "Icons from" can decide from it before loading. One item per frame.
		/// </summary>
		private void MeasureItemSizes()
		{
			if (_displayed.Count == 0) return;
			foreach (Displayed d in _displayed.Values)
			{
				if (d.SizeRead || d.Obj == null || d.Lossy || !d.FitChecked || Time.unscaledTime - d.ShownAt < 3f) continue;
				d.SizeRead = true;
				System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
				List<GameObject> roots = new List<GameObject> { d.Obj.gameObject };
				foreach (FVRPhysicalObject c in ContentsOf(d.Obj)) if (c != null && !c.transform.IsChildOf(d.Obj.transform)) roots.Add(c.gameObject);
				ItemWeight.Result r = ItemWeight.Measure(roots);
				if (r.Bytes <= 0) return;
				int kb = (int)Math.Min(int.MaxValue, r.Bytes / 1024L);
				StashEntry e = d.Entry;
				if (e.ItemKB <= 0 || Math.Abs(kb - e.ItemKB) > Math.Max(1024, e.ItemKB / 20))
				{
					e.ItemKB = kb;
					MarkDirty(15f);
				}
				if (StashBoardPlugin.DetailedLog.Value)
				{
					StashBoardPlugin.Log.LogInfo("Item size: " + e.DisplayName + ": " + SmallMB(r.Bytes) + " MB (" + r.Textures + " texture(s) " + SmallMB(r.TexBytes) + " MB, "
						+ r.Meshes + " model(s) " + SmallMB(r.MeshBytes) + " MB) in "
						+ sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms.");
				}
				RefreshMbText(e);
				return;
			}
		}

		private static readonly Dictionary<string, long> _itemMeasured = new Dictionary<string, long>(); // entry id -> memory added when loaded (this session)
		private static readonly Dictionary<string, long> _itemData = new Dictionary<string, long>();     // entry id -> its mod files (-1 none / unknown)
		private static readonly HashSet<string> _itemGameData = new HashSet<string>();                     // entry id: has parts from the game itself

		/// <summary>Size of the mod files an item's parts come from (each file once); -1 if none is known. game: parts of the game's own.</summary>
		private static long DataBytes(StashEntry e, out bool game)
		{
			game = false;
			if (IM.OD == null) return -1;
			HashSet<string> files = new HashSet<string>();
			long sum = 0;
			bool any = false;
			foreach (string id in StoredIds(e))
			{
				FVRObject fo;
				if (string.IsNullOrEmpty(id) || !IM.OD.TryGetValue(id, out fo) || fo == null) continue;
				string b = ModNames.BundleOf(fo);
				if (b == null || !files.Add(b)) continue;
				long n = ItemData.FileBytes(b);
				if (n > 0) { sum += n; any = true; }
				else if (b.IndexOf('\\') < 0 && b.IndexOf('/') < 0) game = true;
			}
			return any ? sum : -1;
		}

		private void NoteItemData(StashEntry e)
		{
			bool game;
			_itemData[e.Id] = DataBytes(e, out game);
			if (game) _itemGameData.Add(e.Id); else _itemGameData.Remove(e.Id);
		}

		/// <summary>
		/// "226 MB" (its size; "~226 MB": its mod files, the whole item was never read) and "+123 MB" (memory added when it was
		/// loaded; "not loaded", or "+? MB" until it is measured), or, not loaded yet with part files
		/// ModulWorkshop Optimizer would read for it, "(+18 GB)" (about what those take). MB on cards off: only icons that wait
		/// because of memory, "226 MB" and "(+18 GB)" (the user, a88); null on the others.
		/// </summary>
		private string MbText(StashEntry e, out Color color)
		{
			color = new Color(0.80f, 0.84f, 0.90f, 1f);
			if (_modMissing.Contains(e.Id)) return null;
			bool all = StashBoardPlugin.MBOnCards.Value;
			if (!all && (!_iconEntries.Contains(e.Id) || _away.Contains(e.Id) || _later.Contains(e.Id))) return null;
			if ((all || e.ItemKB <= 0) && !_itemData.ContainsKey(e.Id)) NoteItemData(e);
			long m, d;
			if (!_itemData.TryGetValue(e.Id, out d)) d = -1;
			bool measured = _itemMeasured.TryGetValue(e.Id, out m);
			// first line: the size "Icons from" is compared with, the whole item (read when shown; before that, its mod files);
			// orange when it is heavy enough to be shown as a picture
			long size = e.ItemKB > 0 ? e.ItemKB * 1024L : Math.Max(0L, d);
			string t = e.ItemKB > 0 ? SmallMB(size) + " MB" : d > 0 ? "~" + SmallMB(d) + " MB" : "? MB";
			long parts = measured ? 0 : OptimizerParts.MemoryFor(e);
			t += "\n" + (parts > 0 ? "(+" + AboutMB(parts) + ")" : _iconEntries.Contains(e.Id) && !_away.Contains(e.Id) ? L("not loaded", "未読み込み") : measured ? "+" + SmallMB(m) + " MB" : "+? MB");
			if (!all) t = (size > 0 ? SmallMB(size) + " MB" : "? MB") + (parts > 0 ? "\n(+" + AboutMB(parts) + ")" : "");
			if (size >= HeavyLimit || (parts > 0 && StashBoardPlugin.ModularIcons.Value != ModularIconMode.Off)) color = new Color(1f, 0.58f, 0.30f, 1f);
			return t;
		}

		/// <summary>MB with one decimal below 10 ("0.4"), whole above.</summary>
		private static string SmallMB(long bytes)
		{
			double mb = bytes / (double)Budget.MB;
			return mb < 10.0 ? mb.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(mb).ToString("0", CultureInfo.InvariantCulture);
		}

		/// <summary>An estimate: "480 MB", "1.2 GB", "18 GB".</summary>
		private static string AboutMB(long bytes)
		{
			double gb = bytes / (1024.0 * Budget.MB);
			return gb < 0.95 ? SmallMB(bytes) + " MB" : gb.ToString(gb < 9.95 ? "0.0" : "0", CultureInfo.InvariantCulture) + " GB";
		}

		/// <summary>MB on cards: the text in the card's upper-left corner (made, changed or removed); the name leaves room for it.</summary>
		private void RefreshMbText(StashEntry e)
		{
			Slot s;
			if (e == null || !_slots.TryGetValue(e.Id, out s) || s.Fill == null) return;
			SlotText cur = null;
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotMB") { cur = st; break; }
			Color col;
			string text = MbText(e, out col);
			if (text == null)
			{
				if (cur != null) { Destroy(cur.Go); s.Texts.Remove(cur); }
				SetNameRoom(s, 0f);
				return;
			}
			float size = LabelCharSize * _gu * 0.80f;
			if (cur == null)
			{
				Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
				float pad = s.Pad > 0f ? s.Pad : _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				cur = MakeSlotText("SlotMB", new Vector3(c.x - e.W * _cs / 2f + pad, c.y + e.H * _cs / 2f - pad, s.TextZ),
					size, TextAnchor.UpperLeft, text, s.W * 0.5f, col, true);
				s.Texts.Add(cur);
			}
			else if (cur.Full != text || cur.Main.color != col)
			{
				cur.Full = text;
				cur.SetText(DisplayGuess(text, cur.MaxW, cur.Main.characterSize));
				cur.Main.color = col;
				cur.FitPass = 0;
				cur.FitFrame = Time.frameCount;
			}
			float w = 0f, k = size * TextUnit();
			foreach (string line in text.Split('\n'))
			{
				float iw = InkWidth(cur.Main, line);
				w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * size);
			}
			SetNameRoom(s, Mathf.Min(w, s.W * 0.5f) + 0.006f);
		}

		/// <summary>The name (upper right) keeps clear of what is in the upper-left corner.</summary>
		private void SetNameRoom(Slot s, float room)
		{
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotName") continue;
				float pad = s.Pad > 0f ? s.Pad : _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				float maxW = Mathf.Max(0.01f, s.W - pad * 1.5f - room);
				if (Mathf.Abs(st.MaxW - maxW) < 1e-5f) return;
				st.MaxW = maxW;
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
		}
	}
}
