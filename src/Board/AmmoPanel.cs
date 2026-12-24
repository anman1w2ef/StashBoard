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
	/// already in. Under the kinds (at most MaxKindRows), the chosen kind's figures as the game has them (StatsOf, a60). The cycle has
	/// as many rows as fit (MinCycleRows ~ Ammo.CycleRows), UNLOAD on the bottom edge (the user, a60). What is wrong with what is in
	/// the slot (another caliber) shows in red on its card (a62; a60 / a61 on its name plate, up to a59 a line under UNLOAD). The slot is a small board of one cell (as SIDE PAGE is one, see MiniPanel.cs) whose page is kept in ammo.json (Ammo.cs):
	/// items are put in and taken out, shown and saved as on any board.
	/// </summary>
	public partial class Board
	{

		// ---- on the board: the controls
		private GameObject _ammoRoot;                // all of it (hidden with the other tabs)
		private BoardButton _miniTabAmmo, _ammoSetButton, _ammoCalButton, _ammoCycleButton;
		private TextMesh _ammoCalCount, _ammoEmptyText, _ammoSlotText;
		private TextMesh _ammoStatsL, _ammoStatsR;   // the chosen kind's figures: names, values (null: no room)
		private int _ammoStatsMax;                   // lines they have room for
		private RoundKind _ammoStatsWait;            // the chosen kind while its model is loaded in the background (StatsReady): then drawn again
		private float _ammoStatsCs, _ammoStatsW;     // their letters' size, the width of a line (board units)
		private int _ammoCycN = MinCycleRows;        // cycle rows shown
		private string _ammoWarn = "";              // what is wrong with what is in the slot (its name plate shows it)
		private const int MaxKindRows = 60, MinKindRows = 4, MinCycleRows = 5, StatLines = 6; // StatLines: the name and 5 figures
		private const float StatPad = 0.008f, StatChar = 0.0020f, StatCharMax = 0.0027f; // * AmmoU; the kinds come first: the figures' smallest letters decide how many fit, what is left makes them bigger (the user, a66)
		private static float StatLineH(float cs) { return cs * 64f * 0.1f * 1.165f; } // a line of the figures (its font size 64; measured in the user's a65 recording; 1.25 before left a gap)
		private readonly List<AmmoRow> _ammoRows = new List<AmmoRow>();
		private BoardButton _ammoUp, _ammoDown;
		private MeshFilter _ammoUpIcon, _ammoDownIcon;
		private GameObject _ammoBar;
		private float _ammoBarTop, _ammoBarBot;
		private readonly BoardButton[] _ammoCyc = new BoardButton[Ammo.CycleRows];
		private readonly TextMesh[] _ammoCycNo = new TextMesh[Ammo.CycleRows];
		private readonly BoardButton[] _ammoLoad = new BoardButton[3]; // FULL, a few, more
		private BoardButton _ammoUnload;                                // UNLOAD, under the slot (1.4.0-a27)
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
		private Dictionary<FireArmRoundType, int> _slotCals; // an empty multi-caliber magazine: what it can be set to (and their capacity); else null

		private const float RowTextX = 0.014f;       // where a row's name starts (* AmmoU)
		private const float AmmoRowH = 0.037f;       // a row of the lists, with the gap under it (* AmmoU)

		// ---- a bag's speedloader panel (BagPanel.cs) uses this code too: its rounds, slot and choices are the bag's
		private BagData _ammoBag;                    // null: the side panel's AMMO tab
		private float _ammoUi;                       // its size unit (the bag's own _ui is for its panel's few texts)
		private float _labelUi;                      // > 0: the size unit of the labels AddButton makes (while the AMMO controls or their lists are made)

		/// <summary>
		/// The unit of what is in the lists: the kinds, their figures, the cycle. On a bigger panel these do not grow with it any more, so
		/// that more kinds fit (the user, a91: on a 12 x 8 board, 5 kinds were shown and their figures took 42 % of the place; on an
		/// 8 x 6 one 8). At most as big as on an 8 x 6 board; a bag's panel, seen from nearer: about as on one 5 cells high.
		/// </summary>
		private float AmmoL
		{
			get { return Mathf.Min(AmmoU, _ammoBag != null ? 0.75f * _bagK / Mathf.Max(0.001f, _scale) : _gu * 2f / 3f); }
		}

		/// <summary>The size unit of the AMMO controls (and of the lists they open).</summary>
		private float AmmoU { get { return _ammoBag != null && _ammoUi > 0f ? _ammoUi : _ui; } }

		private string AmmoCaliberKept
		{
			get { return _ammoBag != null ? _ammoBag.AmmoCaliber : Ammo.Data.Caliber; }
			set { if (_ammoBag != null) _ammoBag.AmmoCaliber = value; else Ammo.Data.Caliber = value; }
		}

		private bool AmmoUseCycle
		{
			get { return _ammoBag != null ? _ammoBag.AmmoUseCycle : Ammo.Data.UseCycle; }
			set { if (_ammoBag != null) _ammoBag.AmmoUseCycle = value; else Ammo.Data.UseCycle = value; }
		}

		/// <summary>Writes where the AMMO controls keep their state (ammo.json, or bags.json for a bag).</summary>
		private void SaveAmmoState()
		{
			if (_ammoBag != null) Bags.SaveSoon(); // its rounds are in the same file: both are written together
			else Ammo.Save();
		}

		/// <summary>The rounds of a bag's speedloader panel: its bag and the bags related to it (Bags.RoundsGroupOf).</summary>
		private StashGroup BagRounds()
		{
			Board root = _isWindow && _winRoot != null && !_winRoot._closing ? _winRoot : this;
			return Bags.RoundsGroupOf(_ammoBag, root._bagData, _bagName, root._bag != null ? root._bag.Obj : null);
		}

		/// <summary>"in this set" or "in this bag".</summary>
		private string AmmoWhere(string set, string bag) { return _ammoBag != null ? bag : set; }
		private const float SlotEdge = 0.0081f;      // the slot's frame (* the board's AmmoU)
		private static readonly Color AmmoOut = new Color(1f, 0.42f, 0.36f, 1f); // none left
		private static readonly Color Grayed = new Color(0.40f, 0.42f, 0.40f, 0.35f); // what is in the slot does not take it (a41: fainter, the user)

		/// <summary>What is in the slot can take this kind: its caliber (when it is shown), and an M134 box or ammo box only its one kind.</summary>
		private bool FitsSlot(RoundKind k)
		{
			if (k == null || SlotEntry() == null) return true;
			if (_slotType.HasValue && k.Type != _slotType.Value && !SlotCanTake(k.Type)) return false;
			return _slotOnly == null || k.Id == _slotOnly.Id;
		}

		/// <summary>An empty multi-caliber magazine in the slot can be set to this caliber (AmmoRounds.cs).</summary>
		private bool SlotCanTake(FireArmRoundType t)
		{
			return _slotCals != null && _slotCals.ContainsKey(t);
		}

		/// <summary>
		/// The one kind it takes: an M134 box its kind; an ammo box the kind in it, else the one on its label (the game makes it with
		/// one kind). Null: any of its caliber (or not known).
		/// </summary>
		private static RoundKind OnlyKindIn(FVRPhysicalObject o)
		{
			MinigunBox mb = o as MinigunBox;
			if (mb != null) return BoxKind(mb);
			CartridgeBox cb = o as CartridgeBox;
			if (cb == null) return null;
			try
			{
				FireArmRoundClass cls;
				if (cb.m_numRounds > 0 && cb.LoadedRounds != null && cb.LoadedRounds.Length > 0 && cb.LoadedRounds[0] != null) cls = cb.LoadedRounds[0].LR_Class;
				else if (cb.DefaultLoadingPattern != null && cb.DefaultLoadingPattern.Classes != null && cb.DefaultLoadingPattern.Classes.Length > 0) cls = cb.DefaultLoadingPattern.Classes[0];
				else return null;
				FVRObject fo = RoundItem(cb.RoundType, cls);
				return fo != null ? KindOf(fo.ItemID) : null;
			}
			catch (Exception) { return null; }
		}

		/// <summary>The sound of a round taken out of it, as the game makes when you thumb one out (nothing for an M134 box).</summary>
		private static void EjectSound(FVRPhysicalObject o)
		{
			try
			{
				AudioEvent ev = null;
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				FVRFireArmClip clip = o as FVRFireArmClip;
				Speedloader sl = o as Speedloader;
				if (mag != null) ev = mag.UsesOverrideInOut && mag.ProfileOverride != null ? mag.ProfileOverride.MagazineEjectRound : mag.Profile != null ? mag.Profile.MagazineEjectRound : null;
				else if (clip != null) ev = clip.EjectFromClip;
				else if (sl != null && sl.ProfileOverride != null) ev = sl.ProfileOverride.MagazineEjectRound;
				if (ev != null) SM.PlayGenericSound(ev, o.transform.position);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Detail("Ammo: no sound for a round out of " + Named(o) + ": " + ex.Message);
			}
		}

		private class AmmoRow
		{
			public BoardButton Button;
			public TextMesh Count;
			public GameObject Mark; // over it for a moment: rounds went in or out (AmmoMarks.cs)
			public RoundKind Kind;
		}

		// ---------- the controls ----------

		private void BuildAmmoPanel(Transform pr, float yTab)
		{
			float u = AmmoU, th = MiniRowH * u;
			float ySet = yTab - th - 0.010f * u;
			BuildAmmoControls(pr, _miniX0, _miniX1, ySet, ySet - th - 0.006f * u, _miniBot, _panelBot + 0.012f * u);
		}

		/// <summary>
		/// The controls, in board units from x0 to x1: the set's row at ySet (NaN: none, a bag's panel), the caliber's at yCal, the
		/// kinds' list down to listBot, the slot down to slotBot.
		/// </summary>
		private void BuildAmmoControls(Transform pr, float x0, float x1, float ySet, float yCal, float listBot0, float slotBot)
		{
			_labelUi = AmmoU; // a bag's labels as big as its other texts (the user, a27: they were 2.5 times bigger)
			try { BuildAmmoControlsNow(pr, x0, x1, ySet, yCal, listBot0, slotBot); }
			finally { _labelUi = 0f; }
		}

		private void BuildAmmoControlsNow(Transform pr, float x0, float x1, float ySet, float yCal, float listBot0, float slotBot)
		{
			float u = AmmoU, v = AmmoL;
			float th = MiniRowH * u;
			_ammoRoot = new GameObject("AmmoPanel");
			_ammoRoot.transform.SetParent(pr, false);
			Transform ar = _ammoRoot.transform;
			float gap = 0.012f * u;
			float rightW = 0.172f * u;                              // as wide as the free place right of CLEAR TABLE
			float l0 = x0, l1 = x1 - rightW - gap, r0 = x1 - rightW, r1 = x1;
			float top = yCal - th / 2f - 0.008f * u;
			float p = AmmoRowH * v, rh = p - 0.003f * v;
			if (!float.IsNaN(ySet)) _ammoSetButton = AddSelector("AmmoSet", l0, r1, ySet, ToggleAmmoSetList, ar);

			// left: the caliber, its kinds under it
			_ammoCalButton = AddSelector("AmmoCaliber", l0, l1, yCal, ToggleCaliberList, ar);
			_ammoCalCount = MakeText("AmmoCaliberCount", new Vector3(l1 - 0.012f * u, yCal, -0.004f), 0.0025f * u, TextAnchor.MiddleRight);
			_ammoCalCount.fontStyle = FontStyle.Bold;
			ToParent(_ammoCalCount.gameObject, ar);
			float sc = 0.038f * u;                                  // the scroll column
			float rw = l1 - l0 - sc - 0.004f * u;
			int rows = Mathf.Clamp(Mathf.FloorToInt((top - listBot0 + 0.003f * v) / p), 2, MaxKindRows);
			// the figures take only what they need, the kinds the rest: 8 on a usual board, more on a taller one, where the frame
			// had a large empty part (the user, a65 / a66: rather more kinds; a60 .. a65 at most 7)
			// room for all the figures: fewer kinds (down to MinKindRows) first, then smaller letters (the user, a60: on a shorter
			// panel the last lines were left out)
			float statsNeed = StatLines * StatLineH(StatChar * v) + 2f * StatPad * v + 0.010f * u;
			while (rows > MinKindRows && top - rows * p + (p - rh) - listBot0 < statsNeed) rows--;
			_ammoRows.Clear();
			for (int i = 0; i < rows; i++)
			{
				AmmoRow r = new AmmoRow();
				float y = top - i * p - rh / 2f;
				r.Button = AddButton("", new Vector3(l0 + rw / 2f, y, -0.002f), new Vector2(rw, rh), () => PressKind(r.Kind), 0, ar);
				r.Button.OnTake = (hand, one) => TakeAmmo(r.Kind, hand, one);
				r.Button.Label.anchor = TextAnchor.MiddleLeft;
				r.Button.Label.characterSize = 0.0025f * v;
				r.Button.Label.transform.localPosition = new Vector3(l0 + RowTextX * v, y, -0.004f);
				r.Count = MakeText("AmmoCount", new Vector3(l0 + rw - 0.010f * v, y, -0.004f), 0.0025f * v, TextAnchor.MiddleRight);
				r.Count.fontStyle = FontStyle.Bold;
				ToParent(r.Count.gameObject, ar);
				AddLitBar(r.Button, true);
				_ammoRows.Add(r);
			}
			BuildAmmoMarks(ar, l0, l1, top, top - rows * p + (p - rh), rw, rh);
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
			// under the list: the chosen kind's figures, names left, values right
			// in a frame (the user, a60), down to the bottom of the place
			float stTop = listBot - 0.010f * u, pad = StatPad * v, inner = stTop - listBot0 - 2f * pad;
			float scs = StatChar * v * Mathf.Clamp(inner / (StatLines * StatLineH(StatChar * v)), 0.75f, StatCharMax / StatChar), lineH = StatLineH(scs);
			int lines = Mathf.FloorToInt(inner / lineH + 0.01f);
			_ammoStatsL = _ammoStatsR = null;
			_ammoStatsMax = lines >= 2 ? Mathf.Min(lines, StatLines) : 0;
			if (_ammoStatsMax > 0)
			{
				float bh = stTop - listBot0, bw = l1 - l0; // down to the bottom (the user, a61)
				List<Vector3> bv = new List<Vector3>();
				List<Color> bc = new List<Color>();
				List<int> bt = new List<int>();
				Color fill = Seen(new Color(0.06f, 0.07f, 0.06f, 0.55f)), line = Seen(new Color(0.45f, 0.48f, 0.43f, 1f));
				AddRoundRect(bv, bc, bt, Vector2.zero, bw, bh, 0.010f * u, fill, fill, true, 0.0025f * u, line);
				Mesh box = Own(new Mesh());
				ApplyMesh(box, bv, bc, bt);
				MakeMeshObject("AmmoStatsFrame", ar, new Vector3((l0 + l1) / 2f, stTop - bh / 2f, -0.0025f), box, MakeMat(Color.white, QButton));
				_ammoStatsL = MakeText("AmmoStatsNames", new Vector3(l0 + 0.012f * u, stTop - pad, -0.003f), scs, TextAnchor.UpperLeft);
				_ammoStatsL.color = _pal.Muted;
				ToParent(_ammoStatsL.gameObject, ar);
				_ammoStatsR = MakeText("AmmoStatsValues", new Vector3(l1 - 0.012f * u, stTop - pad, -0.003f), scs, TextAnchor.UpperRight);
				_ammoStatsR.alignment = TextAlignment.Right;
				ToParent(_ammoStatsR.gameObject, ar);
				_ammoStatsCs = scs;
				_ammoStatsW = bw - 0.024f * u;
				// what is left (less than one kind's row) goes between the lines
				_ammoStatsL.lineSpacing = _ammoStatsR.lineSpacing = _ammoStatsMax > 1 ? Mathf.Clamp((inner - lineH) / ((_ammoStatsMax - 1) * lineH), 1f, 1.35f) : 1f;
			}

			// right: the cycle, the load buttons, the slot
			_ammoCycleButton = AddButton("USE CYCLE", new Vector3((r0 + r1) / 2f, yCal, -0.002f), new Vector2(rightW, th), ToggleUseCycle, 0, ar);
			_ammoCycleButton.Label.characterSize = 0.0025f * u;
			AddLitBar(_ammoCycleButton, false);
			float noW = 0.022f * v;
			// from the bottom edge up: UNLOAD, the slot, the load buttons; the cycle's rows fill the rest (the user, a60)
			float loadH = 0.068f * u, unH = 0.036f * u, unGap = 0.006f * u, loadGap = 0.005f * u, slotGap = 0.008f * u;
			float under = loadGap + loadH + slotGap + unGap + unH;
			_ammoCycN = Mathf.Clamp(Mathf.FloorToInt((top - slotBot - under - rightW) / p), MinCycleRows, Ammo.CycleRows);
			Array.Clear(_ammoCyc, 0, _ammoCyc.Length);
			Array.Clear(_ammoCycNo, 0, _ammoCycNo.Length);
			for (int i = 0; i < _ammoCycN; i++)
			{
				int row = i;
				float y = top - i * p - rh / 2f, bx0 = r0 + noW;
				_ammoCycNo[i] = MakeText("AmmoCycleNo", new Vector3(r0 + noW * 0.45f, y, -0.003f), 0.0023f * v, TextAnchor.MiddleCenter);
				_ammoCycNo[i].fontStyle = FontStyle.Bold;
				ToParent(_ammoCycNo[i].gameObject, ar);
				BoardButton b = AddButton("", new Vector3((bx0 + r1) / 2f, y, -0.002f), new Vector2(r1 - bx0, rh), () => ToggleCycleList(row), 0, ar);
				b.Label.anchor = TextAnchor.MiddleLeft;
				b.Label.characterSize = 0.0023f * v;
				b.Label.transform.localPosition = new Vector3(bx0 + 0.008f * v, y, -0.004f);
				MakeMeshObject("AmmoCycleV", ar, new Vector3(r1 - 0.012f * v, y, -0.004f), Own(ArrowMesh(0.013f * v, 0.009f * v, 2, new Color(0.92f, 0.93f, 0.90f, 1f))), _matIcon);
				_ammoCyc[i] = b;
			}
			// [FULL]  v  [+1] over [+5]: into the slot under it
			_slotSize = Mathf.Clamp(top - _ammoCycN * p - under - slotBot, 0.06f * u, rightW);
			float slotTop = slotBot + unH + unGap + _slotSize;
			float loadTop = slotTop + slotGap + loadH, fullW = 0.060f * u, fewW = 0.078f * u, fewH = (loadH - 0.004f * u) / 2f;
			float yLoad = loadTop - loadH / 2f;
			_ammoLoad[0] = AddButton("FULL", new Vector3(r0 + fullW / 2f, yLoad, -0.002f), new Vector2(fullW, loadH), () => PressLoad(0), 0, ar);
			_ammoLoad[1] = AddButton("+1", new Vector3(r1 - fewW / 2f, loadTop - fewH / 2f, -0.002f), new Vector2(fewW, fewH), () => PressLoad(1), 0, ar);
			_ammoLoad[2] = AddButton("+5", new Vector3(r1 - fewW / 2f, loadTop - loadH + fewH / 2f, -0.002f), new Vector2(fewW, fewH), () => PressLoad(2), 0, ar);
			foreach (BoardButton b in _ammoLoad) b.Label.characterSize = 0.0021f * u;
			_ammoLoad[0].Label.characterSize = 0.0025f * u;
			MakeMeshObject("AmmoInto", ar, new Vector3((r0 + fullW + r1 - fewW) / 2f, yLoad, -0.003f), Own(ArrowMesh(0.026f * u, 0.026f * u, 2, _pal.Muted)), _matIcon);

			_slotCenter = new Vector3((r0 + r1) / 2f, slotTop - _slotSize / 2f, -0.004f);
			float yUn = slotTop - _slotSize - unGap - unH / 2f;
			_ammoUnload = AddButton("UNLOAD", new Vector3((r0 + r1) / 2f, yUn, -0.002f), new Vector2(rightW, unH), PressUnloadSlot, 0, ar);
			_ammoUnload.Label.characterSize = 0.0021f * u;
			_ammoSlotText = MakeText("AmmoSlotText", _slotCenter + new Vector3(0f, 0f, -0.004f), 0.0020f * u, TextAnchor.MiddleCenter);
			_ammoSlotText.alignment = TextAlignment.Center;
			_ammoSlotText.color = _pal.Muted;
			ToParent(_ammoSlotText.gameObject, ar);

			_ammoGroup = _ammoBag != null ? null : Ammo.FindSet(Data) ?? Group; // a bag: counted (CountAmmo)
			_slotSeen = SlotEntry() != null ? SlotEntry().Id : null;
			_ammoDirty = true;
			_ammoNext = 0f;
		}

		private float AmmoLabelCs; // the selectors' letters

		/// <summary>A row that opens a list: [ V | name ].</summary>
		private BoardButton AddSelector(string name, float x0, float x1, float y, Action onPress, Transform parent)
		{
			float u = AmmoU, th = MiniRowH * u;
			BoardButton b = AddButton("", new Vector3((x0 + x1) / 2f, y, -0.002f), new Vector2(x1 - x0, th), onPress, 0, parent);
			b.Label.anchor = TextAnchor.MiddleLeft;
			b.Label.transform.localPosition = new Vector3(x0 + 0.062f * u, y, -0.004f);
			AmmoLabelCs = b.Label.characterSize;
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
				AmmoSays(AmmoWhere(L("No loose rounds in this set", "このセットにバラの弾はありません"), L("No loose rounds in this bag", "このバッグにバラの弾はありません")));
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
			OpenListFor(_ammoCyc[row], 0.30f * AmmoU, names, counts, sel, i =>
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
			if (AmmoCaliberKept == name) return;
			AmmoCaliberKept = name;
			SaveAmmoState();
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
			if (AmmoUseCycle)
			{
				AmmoUseCycle = false; // this kind is loaded now, not the cycle
				SaveAmmoState();
			}
			_ammoDirty = true;
		}

		private void ToggleUseCycle()
		{
			AmmoUseCycle = !AmmoUseCycle;
			SaveAmmoState();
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
			if (_slotCals != null) foreach (FireArmRoundType t in _slotCals.Keys) if (!list.Contains(t)) list.Add(t);
			list.Sort((a, b) => string.Compare(RoundName(a), RoundName(b), StringComparison.OrdinalIgnoreCase));
			return list;
		}

		/// <summary>Every frame (the board): counts again a few times a second, draws when something changed.</summary>
		private void UpdateAmmo()
		{
			if (_jobs.Count > 0) UpdateJobs();
			if ((IsMini && _ammoBag == null) || _ammoRoot == null || !_ammoRoot.activeInHierarchy) return;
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
			UpdateAmmoMarks();
			if (_ammoStatsWait != null && StatsReady(_ammoStatsWait)) _ammoDirty = true;
			bool again = _ammoDrawAgain > 0 && Time.frameCount >= _ammoDrawAgain;
			if (!_ammoDirty && !again && _ammoRev == Ammo.Rev && _ammoJa == Ja && _ammoAlways == PointerAlways && (object)_ammoPal == (object)_pal && _ammoUnit == TextUnit()) return;
			_ammoDirty = false;
			_ammoDrawAgain = again ? 0 : Time.frameCount + 3;
			DrawAmmo();
		}

		private int _countedRev = -1;
		private StashGroup _countedGroup;
		private float _countedUntil;

		private void CountAmmo()
		{
			RefreshKinds();
			if (_ammoBag != null) _ammoGroup = BagRounds(); // its rounds, found again each time
			else if (_ammoGroup == null || !Data.Groups.Contains(_ammoGroup)) _ammoGroup = Ammo.FindSet(Data) ?? Group;
			// a set's rounds: counted again when something in the stash changed (28,000 rounds take a while), and every 5 s to be sure
			bool count = _ammoBag != null || _countedRev != _dataRev || !ReferenceEquals(_countedGroup, _ammoGroup) || Time.unscaledTime >= _countedUntil;
			if (count)
			{
				CountRounds(_ammoGroup, _ammoNewCounts);
				_countedRev = _dataRev;
				_countedGroup = _ammoGroup;
				_countedUntil = Time.unscaledTime + 5f;
			}
			bool changed = count && _ammoNewCounts.Count != _ammoCounts.Count;
			if (count && !changed)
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
			if (_ammoSetButton != null && _ammoSetButton.Label.text != _ammoGroup.Name) _ammoDirty = true;
			LookAtSlot();
			if (!_ammoCal.HasValue) FirstCaliber();
		}

		/// <summary>The caliber to start with: the one shown last, the slot's, or the one with the most rounds.</summary>
		private void FirstCaliber()
		{
			if (!string.IsNullOrEmpty(AmmoCaliberKept) && AM.SRoundDisplayDataDic != null)
				foreach (FireArmRoundType t in AM.SRoundDisplayDataDic.Keys)
					if (RoundName(t) == AmmoCaliberKept && CaliberTotal(t) > 0) _ammoCal = t;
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
			Dictionary<FireArmRoundType, int> cals = null;
			Displayed d = null;
			Board sb = SlotBoard();
			if (e != null && sb != null && sb.ShownHereOrThere(e, out d) && d.Obj != null)
			{
				FireArmRoundType t;
				if (MagState(d.Obj, out t, out loaded, out cap)) type = t;
				else loaded = -1;
				only = OnlyKindIn(d.Obj);
				cals = MultiCalibers(d.Obj);
			}
			if ((cals == null) != (_slotCals == null) || (cals != null && cals.Count != _slotCals.Count)) _ammoDirty = true;
			_slotCals = cals;
			bool same = _slotSeen == (e != null ? e.Id : null);
			if (same && type.HasValue && _slotLoaded >= 0 && loaded != _slotLoaded && sb._displayed.ContainsKey(e.Id))
			{
				sb.RefreshCountText(e); // its rounds changed without the panel's buttons (nothing can be put in by hand since a81)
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
				if (!(_ammoCal.HasValue && SlotCanTake(_ammoCal.Value))) ChooseCaliber(type.Value); // an empty multi-caliber one: the caliber shown stays
			}
		}

		/// <summary>The kinds of the chosen caliber: those with rounds, those in its cycle, and the chosen one (it stays chosen when it runs out).</summary>
		private void ListKinds(string cal)
		{
			_ammoKinds.Clear();
			if (!_ammoCal.HasValue) return;
			foreach (RoundKind k in _ammoCounts.Keys) if (k.Type == _ammoCal.Value) _ammoKinds.Add(k);
			for (int i = 0; i < _ammoCycN; i++)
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
			float u = AmmoU, l = AmmoL, unit = _ammoUnit;
			if (_ammoSetButton != null) _ammoSetButton.Label.text = _ammoGroup != null ? _ammoGroup.Name : "";
			string cal = _ammoCal.HasValue ? RoundName(_ammoCal.Value) : "";
			ListKinds(cal);
			string muted = ColorUtility.ToHtmlStringRGB(_pal.Muted);
			_ammoCalCount.text = _ammoCal.HasValue ? CaliberTotal(_ammoCal.Value) + "<size=44><color=#" + muted + "> " + L("rounds", "発") + "</color></size>" : "";
			float calW = 0f;
			if (_ammoCal.HasValue)
			{
				string num = CaliberTotal(_ammoCal.Value).ToString(CultureInfo.InvariantCulture), word = L("rounds", "発");
				float a = Ink(_ammoCalCount, num), b = InkWidth(_ammoCalCount.font, 44, _ammoCalCount.fontStyle, word);
				calW = (a + (b >= 0f ? b : word.Length * 35f) + 18f) * _ammoCalCount.characterSize * unit; // 18: the space between
			}
			_ammoCalButton.Label.text = FitName(_ammoCalButton.Label, AmmoLabelCs, cal, _ammoCalButton.Size.x - 0.084f * u - calW, unit, 0.8f);

			// kinds
			int rows = _ammoRows.Count, n = _ammoKinds.Count;
			ScrollToMark(rows);
			_ammoFirst = Mathf.Clamp(_ammoFirst, 0, Mathf.Max(0, n - rows));
			bool cycle = AmmoUseCycle;
			for (int i = 0; i < rows; i++)
			{
				AmmoRow r = _ammoRows[i];
				RoundKind k = _ammoFirst + i < n ? _ammoKinds[_ammoFirst + i] : null;
				r.Kind = k;
				r.Button.Renderer.gameObject.SetActive(k != null);
				int have = CountOf(k);
				Color c = have > 0 ? Color.white : AmmoOut;
				if (k != null && !FitsSlot(k)) c = Grayed; // what is in the slot does not take it (an M134 box, an ammo box)
				AmmoMark mk = MarkOf(k);
				string cnt = (mk != null ? MarkText(mk.N) + "  " : "") + have.ToString(CultureInfo.InvariantCulture);
				r.Button.Label.text = k != null ? FitName(r.Button.Label, 0.0025f * l, k.Name, r.Button.Size.x - (RowTextX + 0.018f) * l - LineWidth(r.Count, cnt, unit), unit, 0.8f) : "";
				r.Button.Label.color = c;
				r.Count.text = k != null ? CountWithMark(k, have) : "";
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
			string empty = n > 0 ? "" : _ammoCounts.Count == 0 ? AmmoWhere(L("No loose rounds in this set.", "このセットにバラの弾はありません。"), L("No loose rounds in this bag.", "このバッグにバラの弾はありません。"))
				: AmmoWhere(L("None of this caliber in this set.", "このセットに、この口径の弾はありません。"), L("None of this caliber in this bag.", "このバッグに、この口径の弾はありません。"));

			float ecs;
			int el;
			bool ef;
			_ammoEmptyText.text = FitMessage(_ammoEmptyText, 0.0022f * u, empty, _ammoListSize.x - 0.024f * u, _ammoListSize.y, unit, 0.8f, 4, out ecs, out el, out ef);
			_ammoEmptyText.characterSize = ecs;

			// cycle: the rows are loaded from the bottom up
			_ammoCycleButton.Lit = cycle;
			int no = 0;
			for (int i = _ammoCycN - 1; i >= 0; i--)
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
				b.Label.text = FitName(b.Label, 0.0023f * l, k != null ? k.Name : id, b.Size.x - 0.034f * l, unit, 0.8f);
				b.Label.color = k != null && !FitsSlot(k) ? Grayed : none ? AmmoOut : cycle ? Color.white : new Color(0.72f, 0.74f, 0.72f, 1f);
				_ammoCycNo[i].text = (++no).ToString(CultureInfo.InvariantCulture);
				_ammoCycNo[i].color = cycle ? Color.Lerp(_pal.Accent, Color.white, 0.35f) : _pal.Muted;
			}

			// load buttons and slot
			_ammoLoad[1].Label.text = cycle ? "+1 CYCLE" : "+1";
			_ammoLoad[2].Label.text = cycle ? "+3 CYCLE" : "+5";
			bool right = _slotType.HasValue && _ammoCal.HasValue && (_slotType.Value == _ammoCal.Value || SlotCanTake(_ammoCal.Value));
			bool wrong = right && _slotOnly != null && !cycle && _ammoSel != null && _ammoSel != _slotOnly.Id; // an M134 box takes one kind
			bool can = right && !wrong && _slotLoaded < _slotCap && (cycle ? no > 0 : _ammoSel != null);
			foreach (BoardButton b in _ammoLoad) b.Label.color = can ? Color.white : new Color(0.45f, 0.47f, 0.45f, 1f);
			_ammoSlotText.text = SlotEntry() == null ? L("Put a\nmagazine\nhere", "ここに\nマガジンを\n入れる") : "";
			_ammoWarn = _slotType.HasValue && !right ? L("Takes\n" + RoundName(_slotType.Value), "入る口径\n" + RoundName(_slotType.Value))
				: wrong ? L("Only\n" + _slotOnly.Name, _slotOnly.Name + "\nだけ") : "";
			Board sb = SlotBoard();
			if (sb != null) sb.SetCardNote(_ammoWarn); // on its card (the user, a61)
			DrawAmmoStats();
		}

		/// <summary>The chosen kind's figures under the list (StatsOf), as many lines as there is room for.</summary>
		private void DrawAmmoStats()
		{
			if (_ammoStatsL == null) return;
			RoundKind k = _ammoKinds.Count > 0 ? KindOf(_ammoSel) : null;
			List<string> names = new List<string>(), values = new List<string>();
			_ammoStatsWait = null;
			string title = "", bullet = ""; // bullet: the line as it reads, without the color codes
			if (k != null)
			{
				title = k.Name.Length > 30 ? k.Name.Substring(0, 29) + "…" : k.Name;
				names.Add("<color=#FFFFFF><b>" + title + "</b></color>");
				bool ready = StatsReady(k);
				_ammoStatsWait = ready ? null : k;
				RoundStats s = ready ? StatsOf(k) : null;
				values.Add("");
				if (!ready)
				{
					names.Add(L("Reading...", "読み込み中..."));
					values.Add("");
				}
				else if (s == null || !s.Known)
				{
					names.Add(L("The game has no figures for it", "この弾の数値はゲームにありません"));
					values.Add("");
				}
				else
				{
					string each = s.Pellets > 1 ? s.Pellets + " x " : "";
					// what it does besides, after the bullet's kind: a line of its own was empty for most rounds (a65)
					string fx = (s.Fire ? ", " + L("Incendiary", "焼夷") : "") + (s.Bursts ? ", " + L("Bursts", "炸裂・分裂") : "") + (s.Stun ? ", " + L("Stuns", "スタン") : "");
					// a tracer says so here, in the color it glows in (the user, a79; a69: right of the name)
					string kind = BulletName(s.Type), tracer = s.Tracer ? L("Tracer", "曳光") : "";
					bullet = kind + (s.Tracer ? ", " + tracer : "") + fx;
					names.Add(L("Bullet", "弾頭"));
					values.Add(s.Tracer ? kind + ", <color=#" + ColorUtility.ToHtmlStringRGB(TracerTint(s)) + ">" + tracer + "</color>" + fx : bullet);
					names.Add(L("Velocity", "初速")); values.Add(s.Speed.ToString("0", CultureInfo.InvariantCulture) + " m/s");
					names.Add(L("Energy", "エネルギー")); values.Add(each + s.Energy.ToString("#,0", CultureInfo.InvariantCulture) + " J");
					names.Add(L("Penetration", "貫通力")); values.Add(PanelsText(s)); // plywood panels (the user, a63: just Penetration)
					names.Add(L("Weight", "重さ")); values.Add(s.Grams.ToString("0.0", CultureInfo.InvariantCulture) + " g");
				}
			}
			int n = Mathf.Min(names.Count, _ammoStatsMax);
			_ammoStatsL.text = string.Join("\n", names.GetRange(0, n).ToArray());
			_ammoStatsR.text = string.Join("\n", values.GetRange(0, n).ToArray());
			// a line wider than the frame: all a little smaller
			float widest = 0f;
			for (int i = 0; i < n; i++)
			{
				float a = i == 0 && k != null ? InkWidth(_font, _ammoStatsL.fontSize, FontStyle.Bold, title) : InkWidth(_ammoStatsL, names[i]);
				float b = values[i].Length > 0 ? InkWidth(_ammoStatsR, i == 1 && bullet.Length > 0 ? bullet : values[i]) + _ammoStatsR.fontSize * 0.8f : 0f;
				widest = Mathf.Max(widest, a + b);
			}
			float wide = widest * _ammoStatsCs * TextUnit();
			_ammoStatsL.characterSize = _ammoStatsR.characterSize = wide > _ammoStatsW ? _ammoStatsCs * _ammoStatsW / wide : _ammoStatsCs;
		}

		/// <summary>The color its tracer glows in (the game's option for all tracers' color comes first), light enough to read.</summary>
		private static Color TracerTint(RoundStats s)
		{
			Color c = s.Glow;
			try
			{
				int o = GM.Options.SimulationOptions.TracerColorOverride; // as BallisticProjectile.ModifyTracerColor
				if (o >= 1) c = GlowOf(ManagerSingleton<AM>.Instance.TracerMaterials[o - 1].Mats[0]);
			}
			catch (Exception) { }
			return Color.Lerp(c, Color.white, 0.20f);
		}

		/// <summary>How many plywood panels it goes through (StatsOf).</summary>
		private string PanelsText(RoundStats s)
		{
			// the fewest ~ the most of the bullets tried, and their average (the user, a62)
			if (s.Panels < 0) return "?";
			string lo = s.PanelsLow.ToString(CultureInfo.InvariantCulture), hi = s.PanelsHigh >= MaxPanels ? MaxPanels + "+" : s.PanelsHigh.ToString(CultureInfo.InvariantCulture);
			string avg = s.PanelsAvg.ToString("0.0", CultureInfo.InvariantCulture);
			string each = s.Pellets > 1 ? L("each ", "1 粒 ") : "";
			if (s.PanelsLow == s.PanelsHigh) return each + L(lo, lo + " 枚");
			return each + L(lo + " ~ " + hi + ", avg " + avg, lo + "～" + hi + " 枚（平均 " + avg + "）");
		}

		private string BulletName(BallisticProjectileType t)
		{
			switch (t)
			{
				case BallisticProjectileType.Slug: return L("Slug", "スラグ");
				case BallisticProjectileType.Expanding: return L("Expanding", "拡張弾");
				case BallisticProjectileType.Penetrator: return L("Armor-piercing", "徹甲弾");
				default: return "FMJ";
			}
		}

		/// <summary>Bar of a scrolled list: the track, and the part that is shown.</summary>
		private void ScrollBar(Mesh m, float t0, float t1, int first, int shown, int n)
		{
			float u = AmmoU;
			float trackH = Mathf.Max(0.01f * u, t0 - t1);
			float thumbH = Mathf.Max(0.016f * u, trackH * shown / Mathf.Max(1, n));
			float thumbTop = t0 - (trackH - thumbH) * first / Mathf.Max(1, n - shown);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color track = Seen(new Color(0.33f, 0.34f, 0.30f, 1f)), thumb = Seen(_pal.Accent);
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
			BoardButton b = FindTarget(transform.InverseTransformPoint(p), 0.015f * AmmoU, true);
			return b != null && b.OnTake != null;
		}

		/// <summary>A handful (as many as can be palmed; with Smart Ammo Palming, what the other hand's magazine takes), or one round, into an empty hand.</summary>
		private void TakeAmmo(RoundKind k, FVRViveHand hand, bool one)
		{
			if (k == null || hand == null || hand.CurrentInteractable != null) return;
			if (!Loaders.Ready())
			{
				AmmoSays(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return;
			}
			int have = Available(_ammoGroup, k);
			if (have == 0)
			{
				AmmoSays(CountOf(k) > 0 ? L("Those rounds are being loaded, try again", "その弾は読み込み中です。もう一度どうぞ") : NoMore(k.Name));
				return;
			}
			FVRObject fo = LookupObject(k.Id);
			FVRFireArmRound round = fo != null ? ItemState.SpawnLoose(fo, HandPoint(hand), hand.Input.OneEuroPointRotation) : null;
			if (round == null)
			{
				AmmoSays(L("Could not load " + k.Name, k.Name + " を読み込めませんでした"));
				return;
			}
			int max = ItemState.StackMax(round);
			int smart = ItemState.PalmCount(round, hand, max); // Smart Ammo Palming: what the other hand's magazine still takes
			int want = one ? 1 : Mathf.Min(have, smart);
			int got = TakeRounds(_ammoGroup, k, want);
			if (got == 0)
			{
				Destroy(round.gameObject);
				AmmoSays(L("Could not take them out", "取り出せませんでした"));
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
		private StashEntry SlotEntry()
		{
			List<StashEntry> l = _ammoBag != null ? _ammoBag.AmmoSlot : Ammo.SlotPage.Entries;
			return l.Count > 0 ? l[0] : null;
		}

		/// <summary>The small board that is this board's slot (null while the tab is not shown).</summary>
		private Board SlotBoard()
		{
			return _miniBoard != null && !_miniBoard._closing && _miniBoard.IsAmmoSlot ? _miniBoard : null;
		}

		/// <summary>The slot: one cell, filling its place on the panel.</summary>
		private void CreateSlot()
		{
			float k = (_slotSize - 2f * SlotEdge * AmmoU) / SetDefaults.CellMeters;
			GameObject go = new GameObject("StashBoardAmmoSlot");
			go.transform.SetParent(transform, false);
			go.transform.localRotation = Quaternion.identity;
			go.transform.localScale = Vector3.one * k;
			go.transform.localPosition = _slotCenter;
			Board b = go.AddComponent<Board>();
			_miniBoard = b;
			b._cardNote = _ammoWarn;
			try { b.SetupMini(this, 0, 0, _scale * k, true, _ammoBag != null ? BagAmmoSlotRules(Bags.AmmoSlotGroupOf(_ammoBag)) : null); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Ammo: the slot could not be shown: " + ex);
				_miniBoard = null;
				if (_ammoBag == null)
				{
					_miniView = ViewOff;
					ApplyMiniView();
				}
				if (b != null) b.CloseBoard();
			}
		}

		/// <summary>
		/// UNLOAD: the live rounds in what is in the slot go back where the panel takes them from (the set, or the bag), as UNLOAD TABLE
		/// puts them. What has no room there stays in it.
		/// </summary>
		private void PressUnloadSlot()
		{
			_jobPressed = Time.frameCount;
			if (_ammoBag == null) UnloadRounds(int.MaxValue, false); // the AMMO tab: at once
			else QueueJob(new AmmoJob { Unload = true });
		}

		/// <summary>Takes up to limit rounds out of what is in the slot into the set (or the bag). Returns how many; dry: how many are in it (nothing is done). 0: none (it says why).</summary>
		private int UnloadRounds(int limit, bool dry)
		{
			Board sb = SlotBoard();
			StashEntry e = SlotEntry();
			if (sb == null || e == null)
			{
				AmmoSays(L("Put a magazine into the slot first", "先に、スロットにマガジンを入れてください"));
				return 0;
			}
			Displayed d;
			if (!sb.ShownHereOrThere(e, out d) || d.Obj == null || (!sb._displayed.ContainsKey(e.Id) && !sb.BringHere(e)) || !sb._displayed.TryGetValue(e.Id, out d))
			{
				Slot s;
				bool failed = sb._slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Error || s.State == SlotState.MissingParts);
				AmmoSays(failed ? L("What is in the slot could not be loaded", "スロットの中身を読み込めません") : L("What is in the slot is still loading", "スロットの中身を読み込み中です"));
				return 0;
			}
			FVRPhysicalObject o = d.Obj;
			if (o == null || InHand(d)) return 0;
			if (d.Lossy)
			{
				AmmoSays(L("Some of its parts are missing, so it cannot be changed", "欠けた部品があるため、弾を抜けません"));
				return 0;
			}
			if (!CanBeEmptied(o))
			{
				AmmoSays(L("Rounds cannot be taken out of it", "これからは弾を抜けません"));
				return 0;
			}
			List<RoundRun> runs = RunsIn(o);
			if (runs == null)
			{
				AmmoSays(L("The game does not know some of its rounds", "中の弾の種類がわかりません"));
				return 0;
			}
			int total = 0;
			foreach (RoundRun r in runs) total += r.Count;
			if (total == 0)
			{
				AmmoSays(L("It is empty", "空です"));
				return 0;
			}
			if (!RoundsCanGo()) return 0;
			if (dry) return total;
			if (_ammoGroup == null) CountAmmo();
			StashGroup g = _ammoGroup;
			VaultFile vf;
			List<PartState> parts;
			List<string> proxies;
			if (g == null || !sb.ReadShown(d, out vf, out parts, out proxies))
			{
				AmmoSays(L("What is in the slot cannot be saved, so nothing was taken out", "スロットの中身を保存できないため、弾を抜きませんでした"));
				return 0;
			}
			if (d.Base == null)
			{
				d.Base = vf;
				d.BaseParts = parts;
				d.BaseProxies = proxies;
				d.BaseAt = Time.unscaledTime;
			}
			Dictionary<RoundKind, int> take = new Dictionary<RoundKind, int>();
			int done = 0;
			foreach (RoundRun r in runs)
			{
				int want = Mathf.Min(r.Count, limit - done);
				if (want <= 0) break;
				int got = StoreRounds(g, r.Kind, r.Class, want);
				if (got <= 0) continue;
				int before;
				take.TryGetValue(r.Kind, out before);
				take[r.Kind] = before + got;
				done += got;
			}
			if (done == 0)
			{
				AmmoSays(NoRoomIn(g));
				return 0;
			}
			TakeOut(o, take);
			EjectSound(o); // as when you thumb one out (loading makes the game's own sound; the user, a39)
			sb.StoreShown(d);
			SaveAmmoState();
			sb.RefreshCountText(d.Entry);
			_ammoNext = 0f;
			_ammoDirty = true;
			if (_jobQuiet)
			{
				StashBoardPlugin.Detail("Ammo: 1 round out of " + e.DisplayName + " into " + g.Name + ".");
				_jobState = "   " + L("(" + (total - done) + " left in it)", "（残り " + (total - done) + " 発）");
				return done;
			}
			StashBoardPlugin.Log.LogInfo("Ammo: " + done + " of " + total + " round(s) out of " + e.DisplayName + " into " + g.Name + ".");
			AmmoSays(StoredText(done, g) + (done < total ? "   " + L("(no room for " + (total - done) + ")", "（" + (total - done) + " 発は入りません）") : ""), done == total);
			return done;
		}

		// ---------- one round at a time (a bag's speedloader panel, 1.4.0-a38 / a39, the user's AP2 / CD1) ----------

		// OPTIONS > GENERAL > BAGS: each round loaded takes Load time per round (Bags.LoadSeconds), each round taken out by
		// UNLOAD Unload time per round (Bags.UnloadSeconds); a ring in front of what is in the slot goes round once per round. What
		// is pressed while one runs waits its turn (the kinds as chosen when it was pressed: +5 Tracer, then FULL with the cycle,
		// the user, a38). A single-use launcher has its own time (Launcher load time, Bags.LauncherSeconds). The pointer at the item shows an X: the trigger there stops it all. 0 s: at once. The AMMO tab: always at once.
		private sealed class AmmoJob
		{
			public bool Unload;
			public int Which;            // FULL 0, +1 1, +5 2
			public bool Cycle;
			public List<string> Order;   // the kinds to load, in this order
			public int Left;             // rounds still to go (set when it starts)
			public bool Launcher;        // a single-use launcher: all its rounds together, after Bags.LauncherSeconds (set when its turn comes)
		}

		private readonly List<AmmoJob> _jobs = new List<AmmoJob>(); // the first one runs
		private int _jobDone;
		private float _jobAt;           // when the round now going began
		private string _jobEntry;       // the slot's item it works on
		private string _jobLack, _jobState;
		private bool _jobQuiet;         // one round of many: no message, a shorter log
		private int _jobPressed = -1;   // the frame a load button was pressed in
		private GameObject _loadRing, _loadX;
		private GameObject _loadSpin;
		private GameObject _loadFill;   // a launcher's: the time gone, instead of _loadSpin
		private float _loadFillDeg;     // as drawn

		/// <summary>Something is being loaded into or taken out of what is in the slot, one round at a time.</summary>
		private bool AmmoBusy { get { return _jobs.Count > 0; } }

		/// <summary>FULL (0), or a few rounds (1 / 2: one or five, with USE CYCLE one or three cycles) into the magazine in the slot.</summary>
		private void PressLoad(int which)
		{
			bool cycle = AmmoUseCycle;
			_jobPressed = Time.frameCount;
			AmmoJob j = new AmmoJob { Which = which, Cycle = cycle, Order = LoadOrder(cycle) };
			if (_ammoBag == null) LoadRounds(which, int.MaxValue, false, j); // the AMMO tab: at once
			else QueueJob(j);
		}

		/// <summary>The kinds to load, in this order, as chosen now (the cycle of the caliber shown, or the kind chosen).</summary>
		private List<string> LoadOrder(bool cycle)
		{
			List<string> order = new List<string>();
			if (cycle)
			{
				if (!_ammoCal.HasValue) return order;
				string cal = RoundName(_ammoCal.Value);
				for (int i = _ammoCycN - 1; i >= 0; i--) // the rows shown (a bag's panel may show fewer than the AMMO tab)
					if (Ammo.CycleRow(cal, i).Length > 0) order.Add(Ammo.CycleRow(cal, i));
			}
			else if (_ammoSel != null) order.Add(_ammoSel);
			return order;
		}

		private static string JobName(AmmoJob j)
		{
			if (j.Unload) return "UNLOAD";
			return j.Which == 0 ? "FULL" : j.Which == 1 ? (j.Cycle ? "+1 CYCLE" : "+1") : (j.Cycle ? "+3 CYCLE" : "+5");
		}

		private float JobSeconds(AmmoJob j)
		{
			if (j.Unload) return Bags.UnloadSeconds;
			return j.Launcher ? Bags.LauncherSeconds : Bags.LoadSeconds;
		}

		private void QueueJob(AmmoJob j)
		{
			if (_jobs.Exists(o => o.Unload != j.Unload))
			{
				CancelAmmoJobs(L("Stopped", "止めました"), true); // UNLOAD while loading, or the other way round: all stops (the user, a40)
				return;
			}
			_jobs.Add(j);
			if (_jobs.Count > 1)
			{
				AmmoSays(L("Next: " + JobName(j) + "  (" + (_jobs.Count - 1) + " waiting)", "次に " + JobName(j) + "（待ち " + (_jobs.Count - 1) + "）"), true);
				return;
			}
			StartJob();
		}

		/// <summary>The first job in the list starts (one that cannot, or takes no time, is done and the next one tried).</summary>
		private void StartJob()
		{
			while (_jobs.Count > 0)
			{
				AmmoJob j = _jobs[0];
				StashEntry e = SlotEntry();
				Displayed d;
				Board sb = SlotBoard();
				// loaded, a launcher is made again from its data, so its rounds cannot go in one at a time
				j.Launcher = !j.Unload && sb != null && e != null && sb._displayed.TryGetValue(e.Id, out d) && d != null && ItemState.SingleUseChambers(d.Obj) != null;
				if (j.Launcher && Bags.LauncherSeconds == Bags.LauncherNever)
				{
					AmmoSays(LauncherNeverText());
					_jobs.RemoveAt(0);
					continue;
				}
				if (JobSeconds(j) <= 0f)
				{
					if (j.Unload) UnloadRounds(int.MaxValue, false);
					else LoadRounds(j.Which, int.MaxValue, false, j);
					_jobs.RemoveAt(0);
					continue;
				}
				int n = j.Unload ? UnloadRounds(int.MaxValue, true) : LoadRounds(j.Which, int.MaxValue, true, j); // how many (else it says why)
				if (n <= 0)
				{
					_jobs.RemoveAt(0);
					continue;
				}
				j.Left = n;
				if (j.Launcher)
				{
					string s = Bags.LauncherSeconds.ToString();
					AmmoSays(L("Loading the launcher: " + s + " s", "ランチャーに込めています（" + s + " 秒）"), true);
				}
				_jobDone = 0;
				_jobAt = Time.unscaledTime;
				_jobEntry = e != null ? e.Id : null;
				_jobState = null;
				DrawLoadRing(0f);
				return;
			}
			HideLoadRing();
		}

		private static string LauncherNeverText()
		{
			return L("Launchers cannot be loaded here (OPTIONS > GENERAL > BAGS)", "ランチャーには込められない設定です（OPTIONS > GENERAL > BAGS）");
		}

		/// <summary>The X (or the slot's item changed, the panel closed): every job stops.</summary>
		private void CancelAmmoJobs(string why, bool asked = false)
		{
			if (_jobs.Count == 0) return;
			AmmoJob j = _jobs[0];
			StashBoardPlugin.Log.LogInfo("Ammo: " + JobName(j) + " stopped after " + _jobDone + " round(s)" + (_jobs.Count > 1 ? "; " + (_jobs.Count - 1) + " waiting dropped" : "") + ".");
			_jobs.Clear();
			HideLoadRing();
			if (why != null) AmmoSays(why + (_jobState ?? ""), asked);
		}

		private void HideLoadRing()
		{
			if (_loadRing != null && _loadRing.activeSelf) _loadRing.SetActive(false);
		}

		/// <summary>Every frame while a job runs: the ring (and the X under the pointer), and a round each time it has gone round.</summary>
		private void UpdateJobs()
		{
			if (_closing || _ammoRoot == null || !_ammoRoot.activeInHierarchy)
			{
				CancelAmmoJobs(null);
				return;
			}
			StashEntry e = SlotEntry();
			if (e == null || e.Id != _jobEntry)
			{
				CancelAmmoJobs(L("Stopped: what is in the slot changed", "スロットの中身が変わったため、止めました"));
				return;
			}
			AmmoJob j = _jobs[0];
			if (j.Launcher && Bags.LauncherSeconds == Bags.LauncherNever)
			{
				CancelAmmoJobs(LauncherNeverText()); // set to never meanwhile
				return;
			}
			float t = JobSeconds(j);
			float p = t > 0f ? (Time.unscaledTime - _jobAt) / t : 1f;
			if (p >= 1f)
			{
				int r;
				_jobQuiet = true;
				try { r = j.Unload ? UnloadRounds(1, false) : LoadRounds(j.Which, j.Launcher ? int.MaxValue : 1, false, j); }
				finally { _jobQuiet = false; }
				if (r > 0)
				{
					_jobDone += r;
					j.Left = j.Launcher ? 0 : j.Left - 1;
					_jobAt = Time.unscaledTime;
					p = 0f;
				}
				if (r <= 0 || j.Left <= 0)
				{
					// done (or it cannot go on: it said why)
					if (r > 0)
						AmmoSays((j.Unload ? StoredText(_jobDone, _ammoGroup) : _jobLack ?? L("Loaded " + _jobDone, _jobDone + " 発込めました")) + (_jobState ?? ""), j.Unload || _jobLack == null);
					StashBoardPlugin.Log.LogInfo("Ammo: " + JobName(j) + ": " + _jobDone + " round(s) " + (j.Unload ? "out of " : "into ") + e.DisplayName + (_ammoGroup != null ? (j.Unload ? ", into " : ", from ") + _ammoGroup.Name : "") + (j.Launcher ? ", together after " + t.ToString("0") + " s." : ", one by one (" + t.ToString("0.00") + " s each)."));
					_jobs.RemoveAt(0);
					StartJob();
					return;
				}
			}
			DrawLoadRing(p);
		}

		/// <summary>
		/// The ring in front of what is in the slot, p of the round's time gone: a mark that goes round once per round; for a
		/// single-use launcher, which goes in all at once, a circle that fills up, the same way round (the user, a91; a79 .. a91: it emptied).
		/// </summary>
		private void DrawLoadRing(float p)
		{
			Board sb = SlotBoard();
			StashEntry e = SlotEntry();
			Displayed d;
			float z = _slotCenter.z - 0.01f / Mathf.Max(0.001f, _scale);
			if (sb != null && e != null && sb._displayed.TryGetValue(e.Id, out d) && d != null && d.Obj != null)
				z = Mathf.Min(z, transform.InverseTransformPoint(sb.transform.TransformPoint(new Vector3(0f, 0f, d.FrontZ))).z - 0.008f / Mathf.Max(0.001f, _scale));
			if (_loadRing == null)
			{
				_loadRing = new GameObject("LoadRing");
				_loadRing.transform.SetParent(transform, false);
				_loadSpin = MakeMeshObject("LoadSpin", _loadRing.transform, Vector3.zero, Own(SpinnerMesh(217.5f, 0.5f - 0.13f / 2.5f)), SpinnerMat(QText));
			}
			if (!_loadRing.activeSelf) _loadRing.SetActive(true);
			_loadRing.transform.localPosition = new Vector3(_slotCenter.x, _slotCenter.y, z);
			float r = _slotSize * 0.40f, w = r * 0.17f;
			// the items' loading mark (LoadingMarks.cs), once round per round: loading clockwise, unloading the other way (the
			// user, a39; a38 drew a filling circle). Mirrored for loading, so its tail stays behind its head.
			// (a41: the other way round, and the line 1/2.5 as thick and half as long; a42: 1.5 times that long, the user)
			bool unload = _jobs.Count > 0 && _jobs[0].Unload;
			bool launcher = _jobs.Count > 0 && _jobs[0].Launcher;
			if (_loadSpin.activeSelf == launcher) _loadSpin.SetActive(!launcher);
			if (launcher) DrawTimeGone(Mathf.Clamp01(p), 2f * r);
			if (_loadFill != null && _loadFill.activeSelf != launcher) _loadFill.SetActive(launcher);
			_loadSpin.transform.localScale = new Vector3(unload ? -2f * r : 2f * r, 2f * r, 1f);
			_loadSpin.transform.localRotation = Quaternion.Euler(0f, 0f, (unload ? -360f : 360f) * Mathf.Clamp01(p));
			// the pointer at the item: an X in the middle (the trigger there stops it, Pointer.cs)
			bool x = sb != null && sb.PointingAtItem() && Time.frameCount - sb._slotAtButton > 1;
			if (_loadX == null && x)
			{
				List<Vector3> xv = new List<Vector3>();
				List<Color> xc = new List<Color>();
				List<int> xt = new List<int>();
				float a = r * 0.55f, b = w * 0.9f;
				for (int k = 0; k < 2; k++)
				{
					Quaternion q = Quaternion.Euler(0f, 0f, k == 0 ? 45f : -45f);
					AddRotQuad(xv, xc, xt, q, a, b, new Color(0f, 0f, 0f, 0.6f), 0f, 1.6f);
					AddRotQuad(xv, xc, xt, q, a, b, AmmoOut, -0.0004f, 1f);
				}
				Mesh xm = Own(new Mesh());
				ApplyMesh(xm, xv, xc, xt);
				_loadX = MakeMeshObject("LoadX", _loadRing.transform, Vector3.zero, xm, _matIcon);
			}
			if (_loadX != null && _loadX.activeSelf != x) _loadX.SetActive(x);
		}

		/// <summary>The time gone (0 ~ 1) as a part of a circle size across, from the top counterclockwise, as the mark for rounds goes.</summary>
		private void DrawTimeGone(float gone, float size)
		{
			if (_loadFill == null)
			{
				_loadFill = MakeMeshObject("LoadFill", _loadRing.transform, Vector3.zero, Own(new Mesh()), SpinnerMat(QText));
				_loadFillDeg = -1f;
			}
			_loadFill.transform.localScale = new Vector3(size, size, 1f);
			float deg = 360f * gone;
			if (_loadFillDeg >= 0f && Mathf.Abs(deg - _loadFillDeg) < 0.5f) return; // up to 300 s: not every frame
			_loadFillDeg = deg;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color on = Color.Lerp(_pal.Accent, Color.white, 0.3f);
			on.a = 1f;
			AddArc(v, c, t, 360f - deg, 360f, on);
			ApplyMesh(_loadFill.GetComponent<MeshFilter>().sharedMesh, v, c, t);
		}

		/// <summary>A piece of a circle 1 across, from a to b degrees clockwise from the top, seen from both sides (as thick as SpinnerMesh's here).</summary>
		private static void AddArc(List<Vector3> v, List<Color> c, List<int> t, float a, float b, Color color)
		{
			if (b - a < 0.01f) return;
			const float r0 = 0.5f - 0.13f / 2.5f, r1 = 0.5f;
			int n = Mathf.Max(1, Mathf.CeilToInt((b - a) / 5f));
			for (int i = 0; i <= n; i++)
			{
				float g = (90f - Mathf.Lerp(a, b, (float)i / n)) * Mathf.Deg2Rad;
				Vector3 d = new Vector3(Mathf.Cos(g), Mathf.Sin(g), 0f);
				int q = v.Count, p = q - 2;
				v.Add(d * r0);
				v.Add(d * r1);
				c.Add(color);
				c.Add(color);
				if (i == 0) continue;
				t.Add(p); t.Add(q + 1); t.Add(p + 1); // one side
				t.Add(p); t.Add(q); t.Add(q + 1);
				t.Add(p); t.Add(p + 1); t.Add(q + 1); // the other side
				t.Add(p); t.Add(q + 1); t.Add(q);
			}
		}

		/// <summary>A bar 2a long, b thick, turned by q (an arm of the X); grow: thicker and longer by this (its dark edge).</summary>
		private static void AddRotQuad(List<Vector3> v, List<Color> c, List<int> t, Quaternion q, float a, float b, Color color, float z, float grow)
		{
			float ha = a + b * (grow - 1f) / 2f, hb = b * grow / 2f;
			int k = v.Count;
			v.Add(q * new Vector3(-ha, -hb, 0f) + new Vector3(0f, 0f, z - 0.0006f));
			v.Add(q * new Vector3(-ha, hb, 0f) + new Vector3(0f, 0f, z - 0.0006f));
			v.Add(q * new Vector3(ha, hb, 0f) + new Vector3(0f, 0f, z - 0.0006f));
			v.Add(q * new Vector3(ha, -hb, 0f) + new Vector3(0f, 0f, z - 0.0006f));
			for (int i = 0; i < 4; i++) c.Add(color);
			t.Add(k); t.Add(k + 1); t.Add(k + 2);
			t.Add(k); t.Add(k + 2); t.Add(k + 3);
		}

		/// <summary>
		/// Fills what is in the slot with up to limit rounds (int.MaxValue: as FULL / +1 / +5 say). Returns how many went in;
		/// dry: how many would (nothing is done). 0: none (it says why).
		/// </summary>
		private int LoadRounds(int which, int limit, bool dry, AmmoJob job)
		{
			Board sb = SlotBoard();
			StashEntry e = SlotEntry();
			if (sb == null || e == null)
			{
				AmmoSays(L("Put a magazine into the slot first", "先に、スロットにマガジンを入れてください"));
				return 0;
			}
			Displayed d;
			if (!sb.ShownHereOrThere(e, out d) || d.Obj == null || (!sb._displayed.ContainsKey(e.Id) && !sb.BringHere(e)) || !sb._displayed.TryGetValue(e.Id, out d))
			{
				Slot s;
				bool failed = sb._slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Error || s.State == SlotState.MissingParts);
				AmmoSays(failed ? L("What is in the slot could not be loaded", "スロットの中身を読み込めません") : L("What is in the slot is still loading", "スロットの中身を読み込み中です"));
				return 0;
			}
			FVRPhysicalObject o = d.Obj;
			FireArmRoundType type;
			int loaded, cap;
			if (o == null || InHand(d) || SlotRefuses(o) != null || !MagState(o, out type, out loaded, out cap)) return 0;
			if (d.Lossy)
			{
				AmmoSays(L("Some of its parts are missing, so it cannot be filled", "欠けた部品があるため、弾を込められません"));
				return 0;
			}
			if (_ammoCal.HasValue && _ammoCal.Value != type && loaded == 0 && !d.Lossy)
			{
				// an empty multi-caliber magazine: set to the caliber shown first (as OpenScripts2 does when a round is put in by hand)
				Dictionary<FireArmRoundType, int> cals = MultiCalibers(o);
				int c;
				if (cals != null && cals.TryGetValue(_ammoCal.Value, out c))
				{
					if (dry)
					{
						type = _ammoCal.Value;
						if (c > 0) cap = c;
					}
					else if (SetMultiCaliber(o, _ammoCal.Value) && MagState(o, out type, out loaded, out cap) && type == _ammoCal.Value)
						StashBoardPlugin.Log.LogInfo("Ammo: " + d.Entry.DisplayName + " set to " + RoundName(type) + " (" + cap + " rounds).");
				}
			}
			if (!_ammoCal.HasValue || _ammoCal.Value != type)
			{
				AmmoSays(L("It takes " + RoundName(type), "入る弾は " + RoundName(type) + " です"));
				return 0;
			}
			if (loaded >= cap)
			{
				AmmoSays(L("It is full", "もう満タンです") + "   (" + loaded + "/" + cap + ")");
				return 0;
			}
			if (!Loaders.Ready())
			{
				AmmoSays(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return 0;
			}

			// which kinds, in this order (as chosen when it was pressed)
			bool cycle = job.Cycle;
			List<string> order = job.Order;
			if (order.Count == 0)
			{
				AmmoSays(cycle ? L("The cycle is empty", "サイクルが空です") : L("Choose a kind first", "先に、弾の種類を選んでください"));
				return 0;
			}
			if (o is MinigunBox || o is CartridgeBox)
			{
				// an M134 box, an ammo box: one kind only (an ammo box: the one in it, else the one on its label; the user, a39)
				RoundKind only = OnlyKindIn(o);
				if ((only == null && o is MinigunBox) || (only != null && order.Exists(id => id != only.Id)))
				{
					AmmoSays(only != null ? TakesOnly(only) : L("The game does not know which kind it takes", "この弾箱に入る弾の種類がわかりません"));
					return 0;
				}
			}
			int few = which == 1 ? 1 : cycle ? 3 : 5;
			int want = Mathf.Min(limit, which == 0 ? cap - loaded : Mathf.Min(cap - loaded, few * (cycle ? order.Count : 1)));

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
				AmmoSays(lack);
				return 0;
			}
			if (dry)
			{
				_jobLack = lack;
				return load.Count;
			}
			List<FVRFireArmChamber> launcher = ItemState.SingleUseChambers(o);
			int done = launcher != null ? LoadLauncher(sb, d, launcher, load, need) : LoadInto(sb, d, load, need);
			if (done < 0)
			{
				AmmoSays(L("What is in the slot cannot be saved, so it was not filled", "スロットの中身を保存できないため、込めませんでした"));
				return 0;
			}
			_ammoNext = 0f;
			_ammoDirty = true;
			string state = "   (" + (loaded + done) + "/" + cap + ")";
			if (lack == null && done < load.Count) lack = L("Some could not be loaded", "一部を込められませんでした");
			if (_jobQuiet)
			{
				_jobState = state;
				if (done < load.Count) AmmoSays(lack + state);
				return done;
			}
			AmmoSays((lack ?? L("Loaded " + done, done + " 発込めました")) + state, lack == null);
			return done;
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
			// first: can it be saved? (Round by round: it was, a moment ago)
			if (_jobQuiet && _jobDone > 0 && d.Base != null) vf = null;
			else if (!sb.ReadShown(d, out vf, out parts, out proxies)) return -1;
			else if (d.Base == null)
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
			SaveAmmoState(); // before the stash: should the game stop in between, rounds are there twice rather than lost
			sb.RefreshCountText(d.Entry);
			if (_jobQuiet) StashBoardPlugin.Detail("Ammo: 1 round from " + _ammoGroup.Name + " into " + d.Entry.DisplayName + ".");
			else StashBoardPlugin.Log.LogInfo("Ammo: " + done + " round(s) from " + _ammoGroup.Name + " into " + d.Entry.DisplayName + ".");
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
			SaveAmmoState(); // before the stash: should the game stop in between, rounds are there twice rather than lost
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
