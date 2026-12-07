using System;
using System.Collections.Generic;
using System.Globalization;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The side panel's AMMO tab: the loose rounds of a set by caliber and kind (AmmoRounds.cs), and a slot for a magazine, clip,
	/// speedloader or belt box to fill with them. Left: the caliber (a drop-down list) and its kinds (trigger chooses one; pointing with
	/// B / Y held or the hand at it, grip takes a handful; B / Y with the hand at it takes one round). Right: the cycle (which kinds are loaded in which order, the bottom row first,
	/// so the top row is fired first), the load buttons and the slot. With USE CYCLE the cycle is repeated, going on from the rounds
	/// already in. The slot is a small board of one cell (as SIDE PAGE is one, see MiniPanel.cs) whose page is kept in ammo.json (Ammo.cs):
	/// items are put in and taken out, shown and saved as on any board.
	/// </summary>
	public partial class Board
	{

		// ---- on the board: the controls
		private GameObject _ammoRoot;                // all of it (hidden with the other tabs)
		private BoardButton _miniTabAmmo, _ammoSetButton, _ammoCalButton, _ammoCycleButton;
		private TextMesh _ammoCalCount, _ammoEmptyText, _ammoSlotText, _ammoNote;
		private readonly List<AmmoRow> _ammoRows = new List<AmmoRow>();
		private BoardButton _ammoUp, _ammoDown;
		private MeshFilter _ammoUpIcon, _ammoDownIcon;
		private GameObject _ammoBar;
		private float _ammoBarTop, _ammoBarBot;
		private readonly BoardButton[] _ammoCyc = new BoardButton[Ammo.CycleRows];
		private readonly TextMesh[] _ammoCycNo = new TextMesh[Ammo.CycleRows];
		private readonly BoardButton[] _ammoLoad = new BoardButton[3]; // FULL, a few, more
		private Vector3 _slotCenter;                 // the slot (board local)
		private float _slotSize;

		// ---- what it shows
		private StashGroup _ammoGroup;               // the set
		private FireArmRoundType? _ammoCal;          // the caliber
		private string _ammoSel;                     // the chosen kind (ItemID)
		private int _ammoFirst;                      // first kind shown in the list
		private Dictionary<RoundKind, int> _ammoCounts = new Dictionary<RoundKind, int>(), _ammoNewCounts = new Dictionary<RoundKind, int>();
		private readonly List<RoundKind> _ammoKinds = new List<RoundKind>(); // of the caliber
		private float _ammoNext;                     // counted again then
		private const float AmmoEvery = 0.5f;
		private bool _ammoDirty = true;              // drawn again
		private int _ammoRev = -1;                   // Ammo.Rev as drawn
		private int _ammoDrawAgain;                  // and once more in this frame (new letters are measured a little later)
		private readonly Dictionary<FireArmRoundType, string> _ammoSelOf = new Dictionary<FireArmRoundType, string>(); // kinds chosen before
		private bool _ammoJa, _ammoAlways;           // the language and POINTER, as drawn
		private Palette _ammoPal;
		private float _ammoUnit;                     // how big the font is drawn, as drawn
		private string _slotSeen;                    // the slot's item (Id) when last looked at
		private int _slotLoaded = -1, _slotCap;
		private RoundKind _slotOnly;                 // an M134 box in the slot: the one kind it takes
		private FireArmRoundType? _slotType;         // what the slot's item takes (null: empty, or not there yet)

		private const float AmmoRowH = 0.037f;       // a row of the lists, with the gap under it (* _ui)
		private const float SlotEdge = 0.0081f;      // the slot's frame (* the board's _ui)
		private static readonly Color AmmoOut = new Color(1f, 0.42f, 0.36f, 1f); // none left

		private class AmmoRow
		{
			public BoardButton Button;
			public TextMesh Count;
			public RoundKind Kind;
		}

		// ---------- the controls ----------

		private void BuildAmmoPanel(Transform pr, float yTab)
		{
			float u = _ui;
			float th = MiniRowH * u;
			_ammoRoot = new GameObject("AmmoPanel");
			_ammoRoot.transform.SetParent(pr, false);
			Transform ar = _ammoRoot.transform;
			float gap = 0.012f * u;
			float rightW = 0.172f * u;                              // as wide as the free place right of CLEAR TABLE
			float l0 = _miniX0, l1 = _miniX1 - rightW - gap, r0 = _miniX1 - rightW, r1 = _miniX1;
			float ySet = yTab - th - 0.010f * u;
			float yCal = ySet - th - 0.006f * u;
			float top = yCal - th / 2f - 0.008f * u;
			float p = AmmoRowH * u, rh = p - 0.003f * u;
			_ammoSetButton = AddSelector("AmmoSet", l0, r1, ySet, ToggleAmmoSetList, ar);

			// left: the caliber, its kinds under it
			_ammoCalButton = AddSelector("AmmoCaliber", l0, l1, yCal, ToggleCaliberList, ar);
			_ammoCalCount = MakeText("AmmoCaliberCount", new Vector3(l1 - 0.012f * u, yCal, -0.004f), 0.0025f * u, TextAnchor.MiddleRight);
			_ammoCalCount.fontStyle = FontStyle.Bold;
			ToParent(_ammoCalCount.gameObject, ar);
			float sc = 0.038f * u;                                  // the scroll column
			float rw = l1 - l0 - sc - 0.004f * u;
			int rows = Mathf.Clamp(Mathf.FloorToInt((top - _miniBot + 0.003f * u) / p), 2, 14);
			_ammoRows.Clear();
			for (int i = 0; i < rows; i++)
			{
				AmmoRow r = new AmmoRow();
				float y = top - i * p - rh / 2f;
				r.Button = AddButton("", new Vector3(l0 + rw / 2f, y, -0.002f), new Vector2(rw, rh), () => PressKind(r.Kind), 0, ar);
				r.Button.OnTake = (hand, one) => TakeAmmo(r.Kind, hand, one);
				r.Button.Label.anchor = TextAnchor.MiddleLeft;
				r.Button.Label.characterSize = 0.0025f * u;
				r.Button.Label.transform.localPosition = new Vector3(l0 + 0.012f * u, y, -0.004f);
				r.Count = MakeText("AmmoCount", new Vector3(l0 + rw - 0.010f * u, y, -0.004f), 0.0025f * u, TextAnchor.MiddleRight);
				r.Count.fontStyle = FontStyle.Bold;
				ToParent(r.Count.gameObject, ar);
				_ammoRows.Add(r);
			}
			EnsureListArrows();
			float listBot = top - rows * p + (p - rh), ab = 0.040f * u, scx = l1 - sc / 2f;
			_ammoUp = AddButton("", new Vector3(scx, top - ab / 2f, -0.002f), new Vector2(sc, ab), () => ScrollAmmo(-1), 0, ar);
			_ammoUpIcon = AttachIcon(_ammoUp, _ddUp);
			_ammoDown = AddButton("", new Vector3(scx, listBot + ab / 2f, -0.002f), new Vector2(sc, ab), () => ScrollAmmo(1), 0, ar);
			_ammoDownIcon = AttachIcon(_ammoDown, _ddDown);
			_ammoBarTop = top - ab - 0.006f * u;
			_ammoBarBot = listBot + ab + 0.006f * u;
			_ammoBar = MakeMeshObject("AmmoBar", ar, new Vector3(scx, 0f, -0.003f), Own(new Mesh()), _matIcon);
			_ammoEmptyText = MakeText("AmmoEmpty", new Vector3((l0 + l1) / 2f, (top + listBot) / 2f, -0.003f), 0.0022f * u, TextAnchor.MiddleCenter);
			_ammoEmptyText.alignment = TextAlignment.Center;
			_ammoEmptyText.color = _pal.Muted;
			ToParent(_ammoEmptyText.gameObject, ar);

			// right: the cycle, the load buttons, the slot
			_ammoCycleButton = AddButton("USE CYCLE", new Vector3((r0 + r1) / 2f, yCal, -0.002f), new Vector2(rightW, th), ToggleUseCycle, 0, ar);
			_ammoCycleButton.Label.characterSize = 0.0025f * u;
			float noW = 0.022f * u;
			for (int i = 0; i < Ammo.CycleRows; i++)
			{
				int row = i;
				float y = top - i * p - rh / 2f, bx0 = r0 + noW;
				_ammoCycNo[i] = MakeText("AmmoCycleNo", new Vector3(r0 + noW * 0.45f, y, -0.003f), 0.0023f * u, TextAnchor.MiddleCenter);
				_ammoCycNo[i].fontStyle = FontStyle.Bold;
				ToParent(_ammoCycNo[i].gameObject, ar);
				BoardButton b = AddButton("", new Vector3((bx0 + r1) / 2f, y, -0.002f), new Vector2(r1 - bx0, rh), () => ToggleCycleList(row), 0, ar);
				b.Label.anchor = TextAnchor.MiddleLeft;
				b.Label.characterSize = 0.0023f * u;
				b.Label.transform.localPosition = new Vector3(bx0 + 0.008f * u, y, -0.004f);
				MakeMeshObject("AmmoCycleV", ar, new Vector3(r1 - 0.012f * u, y, -0.004f), Own(ArrowMesh(0.013f * u, 0.009f * u, 2, new Color(0.92f, 0.93f, 0.90f, 1f))), _matIcon);
				_ammoCyc[i] = b;
			}
			// [FULL]  v  [+1] over [+5]: into the slot under it
			float loadTop = top - Ammo.CycleRows * p - 0.005f * u, loadH = 0.068f * u, fullW = 0.060f * u, fewW = 0.078f * u, fewH = (loadH - 0.004f * u) / 2f;
			float yLoad = loadTop - loadH / 2f;
			_ammoLoad[0] = AddButton("FULL", new Vector3(r0 + fullW / 2f, yLoad, -0.002f), new Vector2(fullW, loadH), () => PressLoad(0), 0, ar);
			_ammoLoad[1] = AddButton("+1", new Vector3(r1 - fewW / 2f, loadTop - fewH / 2f, -0.002f), new Vector2(fewW, fewH), () => PressLoad(1), 0, ar);
			_ammoLoad[2] = AddButton("+5", new Vector3(r1 - fewW / 2f, loadTop - loadH + fewH / 2f, -0.002f), new Vector2(fewW, fewH), () => PressLoad(2), 0, ar);
			foreach (BoardButton b in _ammoLoad) b.Label.characterSize = 0.0021f * u;
			_ammoLoad[0].Label.characterSize = 0.0025f * u;
			MakeMeshObject("AmmoInto", ar, new Vector3((r0 + fullW + r1 - fewW) / 2f, yLoad, -0.003f), Own(ArrowMesh(0.026f * u, 0.026f * u, 2, _pal.Muted)), _matIcon);

			float slotTop = loadTop - loadH - 0.008f * u, slotBot = _panelBot + 0.012f * u;
			_slotSize = Mathf.Max(0.06f * u, Mathf.Min(rightW, slotTop - slotBot));
			_slotCenter = new Vector3((r0 + r1) / 2f, slotTop - _slotSize / 2f, -0.004f);
			_ammoSlotText = MakeText("AmmoSlotText", _slotCenter + new Vector3(0f, 0f, -0.004f), 0.0020f * u, TextAnchor.MiddleCenter);
			_ammoSlotText.alignment = TextAlignment.Center;
			_ammoSlotText.color = _pal.Muted;
			ToParent(_ammoSlotText.gameObject, ar);
			_ammoNote = MakeText("AmmoNote", new Vector3((r0 + r1) / 2f, slotTop - _slotSize - 0.020f * u, -0.003f), 0.0019f * u, TextAnchor.MiddleCenter);
			_ammoNote.alignment = TextAlignment.Center;
			_ammoNote.color = AmmoOut;
			ToParent(_ammoNote.gameObject, ar);
			_ammoNote.gameObject.SetActive(slotTop - _slotSize - slotBot > 0.03f * u); // room for it

			_ammoGroup = Ammo.FindSet(Data) ?? Group;
			_slotSeen = SlotEntry() != null ? SlotEntry().Id : null;
			_ammoDirty = true;
			_ammoNext = 0f;
		}

		/// <summary>A row that opens a list: [ V | name ].</summary>
		private BoardButton AddSelector(string name, float x0, float x1, float y, Action onPress, Transform parent)
		{
			float u = _ui, th = MiniRowH * u;
			BoardButton b = AddButton("", new Vector3((x0 + x1) / 2f, y, -0.002f), new Vector2(x1 - x0, th), onPress, 0, parent);
			b.Label.anchor = TextAnchor.MiddleLeft;
			b.Label.transform.localPosition = new Vector3(x0 + 0.062f * u, y, -0.004f);
			MakeMeshObject(name + "V", parent, new Vector3(x0 + 0.026f * u, y, -0.004f), Own(ArrowMesh(0.020f * u, 0.013f * u, 2, new Color(0.92f, 0.93f, 0.90f, 1f))), _matIcon);
			ToParent(MakeQuad(name + "Separator", new Vector3(x0 + 0.048f * u, y, -0.0035f), new Vector2(0.003f * u, th * 0.62f), _matIcon), parent);
			return b;
		}

		// ---------- the lists ----------

		private void ToggleAmmoSetList()
		{
			if (_dropdownOpen && _ddAnchor == _ammoSetButton)
			{
				CloseDropdown();
				return;
			}
			int sel = Data.Groups.IndexOf(_ammoGroup);
			_ddPage = Mathf.Max(0, sel) / SetRowsVisible;
			OpenDropdownFor(_ammoSetButton, sel, SelectAmmoSet);
		}

		private void SelectAmmoSet(int i)
		{
			CloseDropdown();
			if (i < 0 || i >= Data.Groups.Count || Data.Groups[i] == _ammoGroup) return;
			_ammoGroup = Data.Groups[i];
			Ammo.Data.Set = _ammoGroup.Name;
			Ammo.Data.SetIndex = i;
			Ammo.Save();
			_ammoSel = null;
			_ammoFirst = 0;
			_ammoNext = 0f;
			_ammoDirty = true;
		}

		private void ToggleCaliberList()
		{
			if (_dropdownOpen && _ddAnchor == _ammoCalButton)
			{
				CloseDropdown();
				return;
			}
			List<FireArmRoundType> cals = AmmoCalibers();
			if (cals.Count == 0)
			{
				Flash(L("No loose rounds in this set", "このセットにバラの弾はありません"));
				return;
			}
			List<string> names = new List<string>(), counts = new List<string>();
			int sel = -1;
			for (int i = 0; i < cals.Count; i++)
			{
				names.Add(RoundName(cals[i]));
				counts.Add(CaliberTotal(cals[i]).ToString(CultureInfo.InvariantCulture));
				if (_ammoCal.HasValue && cals[i] == _ammoCal.Value) sel = i;
			}
			OpenListFor(_ammoCalButton, 0f, names, counts, sel, i =>
			{
				CloseDropdown();
				ChooseCaliber(cals[i]);
			});
		}

		private void ToggleCycleList(int row)
		{
			if (_dropdownOpen && _ddAnchor == _ammoCyc[row])
			{
				CloseDropdown();
				return;
			}
			if (!_ammoCal.HasValue) return;
			string cal = RoundName(_ammoCal.Value);
			List<RoundKind> kinds = new List<RoundKind>(_ammoKinds);
			List<string> names = new List<string> { NoKind }, counts = new List<string> { "" };
			int sel = 0;
			for (int i = 0; i < kinds.Count; i++)
			{
				names.Add(kinds[i].Name);
				counts.Add(CountOf(kinds[i]).ToString(CultureInfo.InvariantCulture));
				if (kinds[i].Id == Ammo.CycleRow(cal, row)) sel = i + 1;
			}
			OpenListFor(_ammoCyc[row], 0.30f * _ui, names, counts, sel, i =>
			{
				CloseDropdown();
				Ammo.SetCycleRow(cal, row, i == 0 ? "" : kinds[i - 1].Id);
				_ammoNext = 0f;
				_ammoDirty = true;
			});
		}

		private const string NoKind = "—"; // an empty row

		private void ChooseCaliber(FireArmRoundType t)
		{
			_ammoDirty = true;
			_ammoNext = 0f;
			if (_ammoCal.HasValue && _ammoCal.Value == t) return;
			_ammoCal = t;
			_ammoFirst = 0;
			string name = RoundName(t);
			if (Ammo.Data.Caliber == name) return;
			Ammo.Data.Caliber = name;
			Ammo.Save();
		}

		private void ScrollAmmo(int dir)
		{
			_ammoFirst += dir * Mathf.Max(1, _ammoRows.Count - 1);
			_ammoDirty = true;
		}

		private void PressKind(RoundKind k)
		{
			if (k == null) return;
			_ammoSel = k.Id;
			_ammoSelOf[k.Type] = k.Id;
			if (Ammo.Data.UseCycle)
			{
				Ammo.Data.UseCycle = false; // this kind is loaded now, not the cycle
				Ammo.Save();
			}
			_ammoDirty = true;
		}

		private void ToggleUseCycle()
		{
			Ammo.Data.UseCycle = !Ammo.Data.UseCycle;
			Ammo.Save();
			_ammoDirty = true;
		}

		// ---------- counting and drawing ----------

		private int CountOf(RoundKind k)
		{
			int n;
			return k != null && _ammoCounts.TryGetValue(k, out n) ? n : 0;
		}

		private int CaliberTotal(FireArmRoundType t)
		{
			int n = 0;
			foreach (KeyValuePair<RoundKind, int> kv in _ammoCounts) if (kv.Key.Type == t) n += kv.Value;
			return n;
		}

		/// <summary>Calibers to choose from: those with rounds in the set, the chosen one, and what the slot's item takes.</summary>
		private List<FireArmRoundType> AmmoCalibers()
		{
			List<FireArmRoundType> list = new List<FireArmRoundType>();
			foreach (RoundKind k in _ammoCounts.Keys) if (!list.Contains(k.Type)) list.Add(k.Type);
			if (_ammoCal.HasValue && !list.Contains(_ammoCal.Value)) list.Add(_ammoCal.Value);
			if (_slotType.HasValue && !list.Contains(_slotType.Value)) list.Add(_slotType.Value);
			list.Sort((a, b) => string.Compare(RoundName(a), RoundName(b), StringComparison.OrdinalIgnoreCase));
			return list;
		}

		/// <summary>Every frame (the board): counts again a few times a second, draws when something changed.</summary>
		private void UpdateAmmo()
		{
			if (IsMini || _ammoRoot == null || !_ammoRoot.activeInHierarchy) return;
			if (Time.unscaledTime >= _ammoNext)
			{
				_ammoNext = Time.unscaledTime + AmmoEvery;
				try { CountAmmo(); }
				catch (Exception ex)
				{
					_ammoNext = Time.unscaledTime + 10f;
					StashBoardPlugin.Log.LogWarning("Ammo: the rounds could not be counted: " + ex);
				}
			}
			bool again = _ammoDrawAgain > 0 && Time.frameCount >= _ammoDrawAgain;
			if (!_ammoDirty && !again && _ammoRev == Ammo.Rev && _ammoJa == Ja && _ammoAlways == PointerAlways && (object)_ammoPal == (object)_pal && _ammoUnit == TextUnit()) return;
			_ammoDirty = false;
			_ammoDrawAgain = again ? 0 : Time.frameCount + 3;
			DrawAmmo();
		}

		private void CountAmmo()
		{
			RefreshKinds();
			if (_ammoGroup == null || !Data.Groups.Contains(_ammoGroup)) _ammoGroup = Ammo.FindSet(Data) ?? Group;
			CountRounds(_ammoGroup, _ammoNewCounts);
			bool changed = _ammoNewCounts.Count != _ammoCounts.Count;
			if (!changed)
				foreach (KeyValuePair<RoundKind, int> kv in _ammoNewCounts)
				{
					int n;
					if (_ammoCounts.TryGetValue(kv.Key, out n) && n == kv.Value) continue;
					changed = true;
					break;
				}
			if (changed)
			{
				Dictionary<RoundKind, int> old = _ammoCounts;
				_ammoCounts = _ammoNewCounts;
				_ammoNewCounts = old;
				_ammoDirty = true;
			}
			if (_ammoSetButton.Label.text != _ammoGroup.Name) _ammoDirty = true;
			LookAtSlot();
			if (!_ammoCal.HasValue) FirstCaliber();
		}

		/// <summary>The caliber to start with: the one shown last, the slot's, or the one with the most rounds.</summary>
		private void FirstCaliber()
		{
			if (!string.IsNullOrEmpty(Ammo.Data.Caliber) && AM.SRoundDisplayDataDic != null)
				foreach (FireArmRoundType t in AM.SRoundDisplayDataDic.Keys)
					if (RoundName(t) == Ammo.Data.Caliber && CaliberTotal(t) > 0) _ammoCal = t;
			if (!_ammoCal.HasValue) _ammoCal = _slotType;
			if (!_ammoCal.HasValue)
			{
				int best = 0;
				foreach (FireArmRoundType t in AmmoCalibers())
				{
					int n = CaliberTotal(t);
					if (n <= best) continue;
					best = n;
					_ammoCal = t;
				}
			}
			if (_ammoCal.HasValue) _ammoDirty = true;
		}

		/// <summary>What is in the slot: an item just put in brings its caliber up; one whose rounds changed by hand is read again.</summary>
		private void LookAtSlot()
		{
			StashEntry e = SlotEntry();
			FireArmRoundType? type = null;
			int loaded = -1, cap = 0;
			RoundKind only = null;
			Displayed d = null;
			Board sb = SlotBoard();
			if (e != null && sb != null && sb.ShownHereOrThere(e, out d) && d.Obj != null)
			{
				FireArmRoundType t;
				if (MagState(d.Obj, out t, out loaded, out cap)) type = t;
				else loaded = -1;
				only = BoxKind(d.Obj as MinigunBox);
			}
			bool same = _slotSeen == (e != null ? e.Id : null);
			if (same && type.HasValue && _slotLoaded >= 0 && loaded != _slotLoaded && sb._displayed.ContainsKey(e.Id))
			{
				sb.RefreshCountText(e); // a round was put in by hand
				if (!d.Lossy && sb.Rescan(d)) sb.SaveSoon();
			}
			if (type != _slotType || loaded != _slotLoaded || cap != _slotCap || only != _slotOnly || !same) _ammoDirty = true;
			_slotOnly = only;
			_slotType = type;
			_slotLoaded = loaded;
			_slotCap = cap;
			if (same) return;
			if (e == null) _slotSeen = null;
			else if (type.HasValue)
			{
				_slotSeen = e.Id;
				ChooseCaliber(type.Value);
			}
		}

		/// <summary>The kinds of the chosen caliber: those with rounds, those in its cycle, and the chosen one (it stays chosen when it runs out).</summary>
		private void ListKinds(string cal)
		{
			_ammoKinds.Clear();
			if (!_ammoCal.HasValue) return;
			foreach (RoundKind k in _ammoCounts.Keys) if (k.Type == _ammoCal.Value) _ammoKinds.Add(k);
			for (int i = 0; i < Ammo.CycleRows; i++)
			{
				RoundKind k = KindOf(Ammo.CycleRow(cal, i));
				if (k != null && k.Type == _ammoCal.Value && !_ammoKinds.Contains(k)) _ammoKinds.Add(k);
			}
			RoundKind sel = KindOf(_ammoSel);
			if (sel == null || sel.Type != _ammoCal.Value)
			{
				string before;
				sel = _ammoSelOf.TryGetValue(_ammoCal.Value, out before) ? KindOf(before) : null;
				if (CountOf(sel) == 0) sel = null;
			}
			else if (!_ammoKinds.Contains(sel)) _ammoKinds.Add(sel);
			_ammoKinds.Sort((a, b) =>
			{
				int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
				return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
			});
			foreach (RoundKind k in _ammoKinds) if (sel == null && CountOf(k) > 0) sel = k;
			_ammoSel = sel != null ? sel.Id : null;
		}

		private void DrawAmmo()
		{
			_ammoJa = Ja;
			_ammoPal = _pal;
			_ammoAlways = PointerAlways;
			_ammoUnit = TextUnit();
			_ammoRev = Ammo.Rev;
			float u = _ui, unit = _ammoUnit;
			_ammoSetButton.Label.text = _ammoGroup != null ? _ammoGroup.Name : "";
			string cal = _ammoCal.HasValue ? RoundName(_ammoCal.Value) : "";
			ListKinds(cal);
			string muted = ColorUtility.ToHtmlStringRGB(_pal.Muted);
			_ammoCalCount.text = _ammoCal.HasValue ? CaliberTotal(_ammoCal.Value) + "<size=44><color=#" + muted + "> " + L("rounds", "発") + "</color></size>" : "";
			_ammoCalButton.Label.text = FitTextToWidth(_ammoCalButton.Label, cal, _ammoCalButton.Size.x - 0.175f * u, unit);

			// kinds
			int rows = _ammoRows.Count, n = _ammoKinds.Count;
			_ammoFirst = Mathf.Clamp(_ammoFirst, 0, Mathf.Max(0, n - rows));
			bool cycle = Ammo.Data.UseCycle;
			for (int i = 0; i < rows; i++)
			{
				AmmoRow r = _ammoRows[i];
				RoundKind k = _ammoFirst + i < n ? _ammoKinds[_ammoFirst + i] : null;
				r.Kind = k;
				r.Button.Renderer.gameObject.SetActive(k != null);
				int have = CountOf(k);
				Color c = have > 0 ? Color.white : AmmoOut;
				r.Button.Label.text = k != null ? FitTextToWidth(r.Button.Label, k.Name, r.Button.Size.x - 0.10f * u, unit) : "";
				r.Button.Label.color = c;
				r.Count.text = k != null ? have.ToString(CultureInfo.InvariantCulture) : "";
				r.Count.color = c;
				r.Button.Lit = k != null && !cycle && k.Id == _ammoSel;
				r.Button.Hint = k == null ? null : k.Name + (_ammoAlways
					? L("|trigger: choose it.  Grip: take a handful.  B / Y with the hand here: one round.", "|トリガー：選ぶ。グリップ：1 スタック取り出す。手を当てて B / Y：1 発取り出す。")
					: L("|trigger: choose it.  B / Y held + grip: take a handful.  Hand here: grip a handful, B / Y one round.", "|トリガー：選ぶ。B / Y を押しながらグリップ：1 スタック取り出す。手を当てたときは、グリップで 1 スタック、B / Y で 1 発。"));
			}
			bool paged = n > rows;
			_ammoUp.Renderer.gameObject.SetActive(paged);
			_ammoDown.Renderer.gameObject.SetActive(paged);
			_ammoBar.SetActive(paged);
			if (paged)
			{
				_ammoUpIcon.sharedMesh = _ammoFirst > 0 ? _ddUp : _ddUpDim;
				_ammoDownIcon.sharedMesh = _ammoFirst < n - rows ? _ddDown : _ddDownDim;
				ScrollBar(_ammoBar.GetComponent<MeshFilter>().sharedMesh, _ammoBarTop, _ammoBarBot, _ammoFirst, rows, n);
			}
			_ammoEmptyText.text = n > 0 ? "" : _ammoCounts.Count == 0 ? L("No loose rounds in this set.", "このセットにバラの弾はありません。") : L("None of this caliber in this set.", "このセットに、この口径の弾はありません。");

			// cycle: the rows are loaded from the bottom up
			_ammoCycleButton.Lit = cycle;
			int no = 0;
			for (int i = Ammo.CycleRows - 1; i >= 0; i--)
			{
				string id = _ammoCal.HasValue ? Ammo.CycleRow(cal, i) : "";
				BoardButton b = _ammoCyc[i];
				if (id.Length == 0)
				{
					b.Label.text = NoKind;
					b.Label.color = _pal.Muted;
					_ammoCycNo[i].text = "";
					continue;
				}
				RoundKind k = KindOf(id);
				bool none = k == null || CountOf(k) == 0;
				b.Label.text = FitTextToWidth(b.Label, k != null ? k.Name : id, b.Size.x - 0.034f * u, unit);
				b.Label.color = none ? AmmoOut : cycle ? Color.white : new Color(0.72f, 0.74f, 0.72f, 1f);
				_ammoCycNo[i].text = (++no).ToString(CultureInfo.InvariantCulture);
				_ammoCycNo[i].color = cycle ? Color.Lerp(_pal.Accent, Color.white, 0.35f) : _pal.Muted;
			}

			// load buttons and slot
			_ammoLoad[1].Label.text = cycle ? "+1 CYCLE" : "+1";
			_ammoLoad[2].Label.text = cycle ? "+3 CYCLE" : "+5";
			bool right = _slotType.HasValue && _ammoCal.HasValue && _slotType.Value == _ammoCal.Value;
			bool wrong = right && _slotOnly != null && !cycle && _ammoSel != null && _ammoSel != _slotOnly.Id; // an M134 box takes one kind
			bool can = right && !wrong && _slotLoaded < _slotCap && (cycle ? no > 0 : _ammoSel != null);
			foreach (BoardButton b in _ammoLoad) b.Label.color = can ? Color.white : new Color(0.45f, 0.47f, 0.45f, 1f);
			_ammoSlotText.text = SlotEntry() == null ? L("Put a\nmagazine\nhere", "ここに\nマガジンを\n入れる") : "";
			_ammoNote.text = _slotType.HasValue && !right ? FitTextToWidth(_ammoNote, L("It takes " + RoundName(_slotType.Value), "口径：" + RoundName(_slotType.Value)), _slotSize, unit)
				: wrong ? FitTextToWidth(_ammoNote, TakesOnly(_slotOnly), _slotSize, unit) : "";
		}

		/// <summary>Bar of a scrolled list: the track, and the part that is shown.</summary>
		private void ScrollBar(Mesh m, float t0, float t1, int first, int shown, int n)
		{
			float u = _ui;
			float trackH = Mathf.Max(0.01f * u, t0 - t1);
			float thumbH = Mathf.Max(0.016f * u, trackH * shown / Mathf.Max(1, n));
			float thumbTop = t0 - (trackH - thumbH) * first / Mathf.Max(1, n - shown);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color track = new Color(1f, 1f, 1f, 0.18f), thumb = _pal.Accent;
			float tw = 0.004f * u, hw = 0.012f * u;
			AddQuad(v, c, t, -tw / 2f, t1, tw / 2f, t0, track, track, track, track);
			AddQuad(v, c, t, -hw / 2f, thumbTop - thumbH, hw / 2f, thumbTop, thumb, thumb, thumb, thumb);
			ApplyMesh(m, v, c, t);
		}

		// ---------- taking rounds into the hand ----------

		/// <summary>World point p touches a kind in the list.</summary>
		private bool AtAmmoRow(Vector3 p)
		{
			if (_closing || _ammoRoot == null || !_ammoRoot.activeInHierarchy) return false;
			BoardButton b = FindTarget(transform.InverseTransformPoint(p), 0.015f * _ui, true);
			return b != null && b.OnTake != null;
		}

		/// <summary>A handful (as many as can be palmed; with Smart Ammo Palming, what the other hand's magazine takes), or one round, into an empty hand.</summary>
		private void TakeAmmo(RoundKind k, FVRViveHand hand, bool one)
		{
			if (k == null || hand == null || hand.CurrentInteractable != null) return;
			if (!Loaders.Ready())
			{
				Flash(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return;
			}
			int have = Available(_ammoGroup, k);
			if (have == 0)
			{
				Flash(CountOf(k) > 0 ? L("Those rounds are being loaded, try again", "その弾は読み込み中です。もう一度どうぞ") : NoMore(k.Name));
				return;
			}
			FVRObject fo = LookupObject(k.Id);
			FVRFireArmRound round = fo != null ? ItemState.SpawnLoose(fo, HandPoint(hand), hand.Input.OneEuroPointRotation) : null;
			if (round == null)
			{
				Flash(L("Could not load " + k.Name, k.Name + " を読み込めませんでした"));
				return;
			}
			int max = ItemState.StackMax(round);
			int smart = ItemState.PalmCount(round, hand, max); // Smart Ammo Palming: what the other hand's magazine still takes
			int want = one ? 1 : Mathf.Min(have, smart);
			int got = TakeRounds(_ammoGroup, k, want);
			if (got == 0)
			{
				Destroy(round.gameObject);
				Flash(L("Could not take them out", "取り出せませんでした"));
				return;
			}
			if (got > 1)
			{
				string s = k.Id + "|" + ((int)round.RoundClass).ToString(CultureInfo.InvariantCulture);
				List<string> more = new List<string>();
				for (int i = 1; i < got; i++) more.Add(s);
				ItemState.RestoreProxies(round, more);
			}
			try { hand.RetrieveObject(round); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Could not put " + k.Name + " into the hand: " + ex); }
			_ammoNext = 0f;
			_ammoDirty = true;
			StashBoardPlugin.Detail("Ammo: took " + got + " " + k.Name + " (" + k.Id + ") from " + _ammoGroup.Name
				+ (!one && smart < max ? " (Smart Ammo Palming: " + smart + " of " + max + ")" : "") + ".");
		}

		private static string TakesOnly(RoundKind k)
		{
			return L("It takes only " + k.Name, k.Name + " だけ込められます");
		}

		private static string NoMore(string kind)
		{
			return L("No more " + kind, kind + " はもうありません");
		}

		// ---------- the slot ----------

		/// <summary>The item in the slot (its data), null if it is empty.</summary>
		private static StashEntry SlotEntry()
		{
			return Ammo.SlotPage.Entries.Count > 0 ? Ammo.SlotPage.Entries[0] : null;
		}

		/// <summary>The small board that is this board's slot (null while the tab is not shown).</summary>
		private Board SlotBoard()
		{
			return _miniBoard != null && !_miniBoard._closing && _miniBoard.IsAmmoSlot ? _miniBoard : null;
		}

		/// <summary>The slot: one cell, filling its place on the panel.</summary>
		private void CreateSlot()
		{
			float k = (_slotSize - 2f * SlotEdge * _ui) / SetDefaults.CellMeters;
			GameObject go = new GameObject("StashBoardAmmoSlot");
			go.transform.SetParent(transform, false);
			go.transform.localRotation = Quaternion.identity;
			go.transform.localScale = Vector3.one * k;
			go.transform.localPosition = _slotCenter;
			Board b = go.AddComponent<Board>();
			_miniBoard = b;
			try { b.SetupMini(this, 0, 0, _scale * k, true); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Ammo: the slot could not be shown: " + ex);
				_miniBoard = null;
				_miniView = ViewOff;
				ApplyMiniView();
				if (b != null) b.CloseBoard();
			}
		}

		/// <summary>FULL (0), or a few rounds (1 / 2: one or five, with USE CYCLE one or three cycles) into the magazine in the slot.</summary>
		private void PressLoad(int which)
		{
			Board sb = SlotBoard();
			StashEntry e = SlotEntry();
			if (sb == null || e == null)
			{
				Flash(L("Put a magazine into the slot first", "先に、スロットにマガジンを入れてください"));
				return;
			}
			Displayed d;
			if (!sb.ShownHereOrThere(e, out d) || d.Obj == null || (!sb._displayed.ContainsKey(e.Id) && !sb.BringHere(e)) || !sb._displayed.TryGetValue(e.Id, out d))
			{
				Slot s;
				bool failed = sb._slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Error || s.State == SlotState.MissingParts);
				Flash(failed ? L("What is in the slot could not be loaded", "スロットの中身を読み込めません") : L("What is in the slot is still loading", "スロットの中身を読み込み中です"));
				return;
			}
			FVRPhysicalObject o = d.Obj;
			FireArmRoundType type;
			int loaded, cap;
			if (o == null || InHand(d) || SlotRefuses(o) != null || !MagState(o, out type, out loaded, out cap)) return;
			if (d.Lossy)
			{
				Flash(L("Some of its parts are missing, so it cannot be filled", "欠けた部品があるため、弾を込められません"));
				return;
			}
			if (!_ammoCal.HasValue || _ammoCal.Value != type)
			{
				Flash(L("It takes " + RoundName(type), "入る弾は " + RoundName(type) + " です"));
				return;
			}
			if (loaded >= cap)
			{
				Flash(L("It is full", "もう満タンです") + "   (" + loaded + "/" + cap + ")");
				return;
			}
			if (!Loaders.Ready())
			{
				Flash(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return;
			}

			// which kinds, in this order
			bool cycle = Ammo.Data.UseCycle;
			List<string> order = new List<string>();
			if (cycle)
			{
				string cal = RoundName(type);
				for (int i = Ammo.CycleRows - 1; i >= 0; i--)
					if (Ammo.CycleRow(cal, i).Length > 0) order.Add(Ammo.CycleRow(cal, i));
			}
			else if (_ammoSel != null) order.Add(_ammoSel);
			if (order.Count == 0)
			{
				Flash(cycle ? L("The cycle is empty", "サイクルが空です") : L("Choose a kind first", "先に、弾の種類を選んでください"));
				return;
			}
			MinigunBox box = o as MinigunBox;
			if (box != null)
			{
				RoundKind only = BoxKind(box);
				if (only == null || order.Exists(id => id != only.Id))
				{
					Flash(only != null ? TakesOnly(only) : L("The game does not know which kind it takes", "この弾箱に入る弾の種類がわかりません"));
					return;
				}
			}
			int few = which == 1 ? 1 : cycle ? 3 : 5;
			int want = which == 0 ? cap - loaded : Mathf.Min(cap - loaded, few * (cycle ? order.Count : 1));

			// as far as there are rounds
			Dictionary<RoundKind, int> left = new Dictionary<RoundKind, int>(), need = new Dictionary<RoundKind, int>();
			List<RoundKind> load = new List<RoundKind>();
			string lack = null;
			for (int i = 0; i < want; i++)
			{
				string id = order[(loaded + i) % order.Count];
				RoundKind k = KindOf(id);
				int n = 0;
				if (k != null && !left.TryGetValue(k, out n)) left[k] = n = k.Type != type ? 0 : Available(_ammoGroup, k);
				if (n > 0 && !CanLoad(k))
				{
					lack = L(k.Name + " cannot be loaded", k.Name + " は込められません");
					break;
				}
				if (n <= 0)
				{
					lack = NoMore(k != null ? k.Name : id);
					break;
				}
				left[k] = n - 1;
				int t;
				need.TryGetValue(k, out t);
				need[k] = t + 1;
				load.Add(k);
			}
			if (load.Count == 0)
			{
				Flash(lack);
				return;
			}
			List<FVRFireArmChamber> launcher = ItemState.SingleUseChambers(o);
			int done = launcher != null ? LoadLauncher(sb, d, launcher, load, need) : LoadInto(sb, d, load, need);
			if (done < 0)
			{
				Flash(L("What is in the slot cannot be saved, so it was not filled", "スロットの中身を保存できないため、込めませんでした"));
				return;
			}
			_ammoNext = 0f;
			_ammoDirty = true;
			string state = "   (" + (loaded + done) + "/" + cap + ")";
			if (lack == null && done < load.Count) lack = L("Some could not be loaded", "一部を込められませんでした");
			Flash((lack ?? L("Loaded " + done, done + " 発込めました")) + state);
		}

		/// <summary>
		/// The rounds leave the stash and go into the slot's item, whose data is made again at once. Returns how many went in, -1: nothing
		/// was done (the item cannot be read). Rounds that could not go in after all fall out in front of the slot.
		/// </summary>
		private int LoadInto(Board sb, Displayed d, List<RoundKind> load, Dictionary<RoundKind, int> need)
		{
			VaultFile vf;
			List<PartState> parts;
			List<string> proxies;
			if (!sb.ReadShown(d, out vf, out parts, out proxies)) return -1; // first: can it be saved?
			if (d.Base == null)
			{
				d.Base = vf; // as it was before: should reading it again fail below, it is read again when the tab is left
				d.BaseParts = parts;
				d.BaseProxies = proxies;
				d.BaseAt = Time.unscaledTime;
			}
			Dictionary<RoundKind, int> got = new Dictionary<RoundKind, int>();
			foreach (KeyValuePair<RoundKind, int> kv in need) got[kv.Key] = TakeRounds(_ammoGroup, kv.Key, kv.Value);
			int done = 0;
			for (int i = 0; i < load.Count; i++)
			{
				RoundKind k = load[i];
				if (got[k] <= 0 || !AddOneRound(d.Obj, k.Class, i == load.Count - 1)) break;
				got[k]--;
				done++;
			}
			foreach (KeyValuePair<RoundKind, int> kv in got)
			{
				if (kv.Value > 0) StashBoardPlugin.Log.LogWarning("Ammo: " + kv.Value + " " + kv.Key.Name + " did not go in; they are in front of the slot.");
				for (int i = 0; i < kv.Value; i++)
					ItemState.SpawnLoose(LookupObject(kv.Key.Id), transform.TransformPoint(_slotCenter) - transform.forward * 0.15f + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
			}
			sb.StoreShown(d);
			Ammo.Save(); // before the stash: should the game stop in between, rounds are there twice rather than lost
			sb.RefreshCountText(d.Entry);
			StashBoardPlugin.Log.LogInfo("Ammo: " + done + " round(s) from " + _ammoGroup.Name + " into " + d.Entry.DisplayName + ".");
			return done;
		}

		/// <summary>
		/// A single-use launcher (M72, AT4, RPG-26, RPO "Shmel" ...): the rounds leave the stash and go into its stored chambers, and
		/// it is loaded again from that data. Loaded into the gun itself, its script would still count it as fired (each mod has
		/// its own), so it comes back as new instead, loaded with those rounds (the author's request, 2026-12-07). Returns how many
		/// went in. Rounds taken that did not go in fall out in front of the slot.
		/// </summary>
		private int LoadLauncher(Board sb, Displayed d, List<FVRFireArmChamber> chambers, List<RoundKind> load, Dictionary<RoundKind, int> need)
		{
			Dictionary<RoundKind, int> got = new Dictionary<RoundKind, int>();
			foreach (KeyValuePair<RoundKind, int> kv in need) got[kv.Key] = TakeRounds(_ammoGroup, kv.Key, kv.Value);
			List<FireArmRoundClass> add = new List<FireArmRoundClass>();
			foreach (RoundKind k in load)
			{
				if (got[k] <= 0) break;
				got[k]--;
				add.Add(k.Class);
			}
			foreach (KeyValuePair<RoundKind, int> kv in got)
			{
				if (kv.Value > 0) StashBoardPlugin.Log.LogWarning("Ammo: " + kv.Value + " " + kv.Key.Name + " did not go in; they are in front of the slot.");
				for (int i = 0; i < kv.Value; i++)
					ItemState.SpawnLoose(LookupObject(kv.Key.Id), transform.TransformPoint(_slotCenter) - transform.forward * 0.15f + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
			}
			if (add.Count == 0) return 0;
			StashEntry e = d.Entry;
			if (e.Parts == null) e.Parts = new List<PartState>();
			ItemState.LoadAsNewInData(e.Parts, chambers, add);
			Ammo.Save(); // before the stash: should the game stop in between, rounds are there twice rather than lost
			sb.DropShown(e); // loaded again from the data (SyncShared)
			sb._syncDue = true;
			sb._syncAt = 0f;
			StashBoardPlugin.Log.LogInfo("Ammo: " + add.Count + " round(s) from " + _ammoGroup.Name + " into " + e.DisplayName + " (a single-use launcher: loaded again as new).");
			return add.Count;
		}

		/// <summary>A shown item's data is made from what it is like now.</summary>
		private void StoreShown(Displayed d)
		{
			VaultFile vf;
			List<PartState> parts;
			List<string> proxies;
			if (!ReadShown(d, out vf, out parts, out proxies))
			{
				StashBoardPlugin.Log.LogWarning(d.Entry.DisplayName + " could not be read again; it is tried once more when it leaves the board.");
				return;
			}
			d.Entry.VaultJson = JsonUtility.ToJson(vf);
			d.Entry.Parts = parts;
			d.Entry.Proxies = proxies;
			d.Base = vf;
			d.BaseParts = parts;
			d.BaseProxies = proxies;
			d.BaseAt = Time.unscaledTime;
		}
	}
}
