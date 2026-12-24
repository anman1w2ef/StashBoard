using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// A bag's panel (1.4.0, beta): a small board without a parent board (like the side panel's SIDE PAGE, see MiniPanel.cs),
	/// showing the bag's one page (Bags.GroupOf) in front of one side of the bag (its definition's Face), following the bag
	/// every frame. Its compartments are drawn where the definition puts them (apart from each other: Grid.cs, _secShift), each
	/// in a frame on a dark gray backing (with a depth mask behind it, Drawing.cs MakeDepthMask; frames, grab points and the
	/// padlock are solid, so game UI behind the panel stays behind). Pointed items get the item name window, as on the stash
	/// board (NameWindow.cs). Under the panel, a little in front of it: a padlock while the bag is locked (nothing otherwise),
	/// and grab points, yellow while one can be taken: grip there (hand or grab laser) and the hand holds the bag by that point,
	/// to swing it or move it (BagItem.TakeInto). A message shows over the panel for a moment.
	/// Opened and closed by the bag (BagItem.cs); its rules: BagRulesFor. Items inside are made smaller with the panel (the
	/// definition's CellSize; cells are counted as on the stash board). Its UI (name window, touch reach) is as big in the world
	/// as a stash board's at about 70 % (_ui), whatever the CellSize. OPTIONS > GENERAL > BAGS Panel size (Bags.PanelSize, a65) makes
	/// the whole of it bigger or smaller: the board's scale (cells, items, frames, bars, grab points, padlock, the speedloader
	/// panel and its slot), its UI (_ui), the touch reach at the sides, and where its windows go (_bagK); not how far its parts
	/// stand in front of it or of the bag.
	/// Pouch slots (1.3.3-a13, the user's design, 2026-12-09): the definition's PouchSlots are compartments of their own outside
	/// the others (Bags.cs lays them out), SlotCells square. One pouch each (an item whose definition says Pouch), whatever its
	/// size, shown smaller to fit; nothing else goes in. The trigger on it opens the pouch's window: a bag board of
	/// its own without a bag item (the pouch is only data, in this bag's page), a little above the bag's panel and in front of
	/// it, following it. A bar on its top moves it in its plane (hand or pointer, as the board's handles); where it was is kept
	/// per pouch (bags.json). At most MaxBagWindows open; one more closes the one used longest ago. Bags attached to the bag
	/// (MOLLE): the trigger with the hand at one opens its window the same way (above the panel). One board per bag's contents: opening
	/// one closes the other (the bag's own panel, or its window).
	/// A bag with only a speedloader (BagDef.AmmoPanelOnly, a59): no cells, no bars; its speedloader panel is in the middle,
	/// open whenever the panel (or window) is, and not closed by another one opening.
	/// </summary>
	public partial class Board
	{
		private BagItem _bag;          // the bag this board is the panel of; null: not a bag's panel
		private Bounds _bagBounds;     // the bag item's size (its own axes, meters), measured when the panel opened (PanelBounds)
		private string _bagName;
		private TextMesh _bagMsg;              // a message for a moment over the panel (else hidden), on a plate as the LOCKED tag (a31)
		private GameObject _bagMsgTag;
		private GameObject _bagMsgMask;        // no text behind it shows through
		private int _bagMsgSide;               // over the speedloader panel on this side (0: over the bag's)
		private float _bagMsgY;                // its height over the bag's panel
		private Mesh _bagMsgBack;
		private string _bagMsgSrc;
		private GameObject _bagLockIcon;       // a padlock under the panel while the bag is locked (else nothing)
		private readonly List<BoardButton> _bagGrabs = new List<BoardButton>();
		private BagDef _bagDef;        // the definition of the bag shown (its panel or its window)
		private BagData _bagData;      // what it holds
		private float _bagK = 1f;      // OPTIONS > GENERAL > BAGS Panel size (1 = 100 %), when it opened

		/// <summary>A board in front of the bag, showing what it holds; null if it could not be made (logged).</summary>
		internal static Board OpenBag(BagItem bag, BagData data, StashGroup g)
		{
			GameObject go = new GameObject("StashBoardBag");
			Board b = go.AddComponent<Board>();
			try
			{
				b._bag = bag;
				b._bagDef = bag.Def;
				b._bagData = data;
				b.SetupBag(bag.Def, g);
				Bags.Used(data);
				return b;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Bags: the panel of " + bag.Def.ItemID + " could not be shown: " + ex);
				b._bag = null;
				b.CloseBoard();
				return null;
			}
		}

		/// <summary>Like SetupMini, without a parent board. _bag (a bag's panel) or the window's fields are set first.</summary>
		private void SetupBag(BagDef def, StashGroup g)
		{
			_small = true;
			_miniParent = null;
			_bagName = g.Name;
			_rules = BagRulesFor(def, g);
			_groupIndex = 0;
			_layout = _rules.LayoutOf(Group);
			_cols = _layout.Cols;
			_rows = _layout.Rows;
			_cs = SetDefaults.CellMeters;
			_fit = SetDefaults.FitMargin;
			_edge = _cs * (1f - _fit);
			_secShift = _isWindow ? def.WinShifts : def.Shifts;
			_bw = (_isWindow ? def.WinPanelW : def.PanelW) * _cs; // the drawn panel (compartments apart, pouch slots), not the grid
			_bh = (_isWindow ? def.WinPanelH : def.PanelH) * _cs;
			_bagK = Bags.PanelSize / 100f; // the whole panel (the user, a65)
			_scale = def.CellSize * _bagK / SetDefaults.CellMeters; // board units -> meters
			transform.localScale = Vector3.one * _scale;
			_gu = Mathf.Min(_cs, 0.14f) / 0.06f;
			_ui = BagUi * _bagK / _scale; // board units: as big in the world whatever the bag's cell size (times the panel size)
			_pal = Palette.Get(StashBoardPlugin.PaletteName.Value);
			_panelOpen = false;
			if (_bag != null)
			{
				_bagBounds = PanelBounds(_bag.Obj, def);
				FollowBag();
			}
			else
			{
				StartWindowPlace();
				PlaceWindow();
			}
			ChoosePointLayer();
			BuildVisuals();
			HideForMini();
			BuildBagParts();
			_pageIndex = 0;
			ShowPage(0);
			ReopenWindows();
			if (HasSpeedloader)
			{
				_ammoBag = _bagData;
				if (SpeedloaderOnly) ApplySpeedloader(); // all the bag has: open from the start (the user, a59)
				else if (_bagData.AmmoSide != 0)
				{
					if (OtherSpeedloaderOpen()) _bagData.AmmoSide = 0; // one to a bag and its windows (a42)
					else ApplySpeedloader(); // open on the side it was
				}
			}
			if (_bag != null)
				StashBoardPlugin.Log.LogInfo("Bags: panel of " + def.ItemID + " opened (" + Page.Entries.Count + " item(s); the bag measures "
					+ _bagBounds.size.ToString("F2") + " m, panel on its " + def.Face + " side, panel size " + Mathf.RoundToInt(_bagK * 100f) + " %).");
			else
				StashBoardPlugin.Log.LogInfo("Bags: window of " + def.ItemID + " opened (" + Page.Entries.Count + " item(s); " + (_winLive != null ? "attached to the bag" : "in a pouch slot")
					+ ", " + _bagWindows.Count + " window(s) open).");
		}

		private PageRules BagRulesFor(BagDef def, StashGroup g)
		{
			return new PageRules
			{
				Kind = PageKind.Bag,
				OwnGroup = g,
				Fixed = _isWindow ? def.WinLayout : def.Layout, // a pouch window: no pouch slots (the user, a18)
				SavesTo = SaveTo.Bags,
				InFront = false, // centered a little in front of the middle, as on the stash board (the user, a18; before, wholly in front)
				FrontMax = _isWindow ? 0f : WinFront - WinItemGap, // behind its pouch windows (the user, a22)
				Icons = true,
				NoPlaces = def.AmmoPanelOnly,
				RoundButtons = !def.AmmoPanelOnly,
				Refuses = o => def.AmmoPanelOnly ? L("Only its ammo panel's slot takes things", "物は、弾薬パネルのスロットにだけ入ります") : BagRefuses(def, o, false),
				PouchSlotsFrom = _isWindow ? -1 : def.PouchFirst,
				PouchRefuses = o => BagRefuses(def, o, true),
				NoRoomText = () => L("No space here", "ここには空きがありません"),
			};
		}

		private readonly List<FVRPhysicalObject> _bagChain = new List<FVRPhysicalObject>();

		/// <summary>The bags this board's page is in, out in the world: the bag of the panel (and the attached bag a window shows).</summary>
		private List<FVRPhysicalObject> BagChain()
		{
			_bagChain.Clear();
			Board root = _isWindow ? _winRoot : this;
			if (root != null && root._bag != null && root._bag.Obj != null) _bagChain.Add(root._bag.Obj);
			if (_winLive != null) _bagChain.Add(_winLive);
			return _bagChain;
		}

		/// <summary>Why the item may not go in (null: it may); slot: into a pouch slot.</summary>
		private string BagRefuses(BagDef def, FVRPhysicalObject o, bool slot)
		{
			if (o == null) return null;
			foreach (FVRPhysicalObject b in BagChain())
				if (Bags.Carries(o, b)) return L("A bag cannot go into itself", "バッグはそれ自身には入りません"); // also: the item it is attached to
			// the bag shown is level 1 (its panel is open, so it is out in the world; a window's pouch is attached to that one, on
			// its level); see Bags.MaxLevels. A pouch in a slot adds no level, but what is in it counts.
			string deep = L("Bags go at most " + Bags.MaxLevels + " levels deep", "バッグの中のバッグは " + Bags.MaxLevels + " 段までです");
			if (slot)
			{
				if (!Bags.IsPouch(o)) return L("Only pouches go here", "ここにはポーチだけが付きます");
				return Bags.LevelsOf(o) > Bags.MaxLevels ? deep : null;
			}
			if (def.RoundsOnly && !(o is FVRFireArmRound)) return L("Only rounds go in here", "ここには弾だけが入ります");
			if (!(o is FVRFireArmRound) && 1 + Bags.LevelsOf(o) > Bags.MaxLevels) return deep;
			return null;
		}

		// ---------- pouch slots ----------

		/// <summary>The compartment is a pouch slot.</summary>
		private bool IsPouchSlot(int sec)
		{
			return _rules.PouchSlotsFrom >= 0 && sec >= _rules.PouchSlotsFrom && _layout != null && _layout.Sections != null && sec < _layout.Sections.Count;
		}

		/// <summary>The cell is in a pouch slot.</summary>
		private bool InPouchSlot(int x, int y)
		{
			return _rules.PouchSlotsFrom >= 0 && _layout != null && IsPouchSlot(_layout.SectionOf(x, y));
		}

		/// <summary>
		/// A pouch in a pouch slot always stands upright with its panel's side toward you, however it was held (the user's a83
		/// recording: put in with its bottom or its side to the front, they had to try again and again).
		/// </summary>
		private static bool PouchFacing(string itemId, out Quaternion rot)
		{
			rot = Quaternion.identity;
			BagDef d = string.IsNullOrEmpty(itemId) ? null : Bags.DefOfId(itemId);
			if (d == null) return false;
			rot = Quaternion.Inverse(Quaternion.LookRotation(-d.FaceDir, d.UpDir) * Quaternion.Euler(d.Rotation)); // as FollowBag puts its own panel
			return true;
		}

		/// <summary>One stored the old way (as it was held) is turned when it is shown.</summary>
		private void TurnPouch(StashEntry e)
		{
			Quaternion q;
			if (!InPouchSlot(e.X, e.Y) || !PouchFacing(e.ItemID, out q) || Quaternion.Angle(q, e.LocalRot) < 1f) return;
			e.LocalRot = q;
			SaveSoon();
		}

		/// <summary>Why the item may not go to this place (null: it may): the page's rules, or the pouch slot's.</summary>
		private string RefusesAt(FVRPhysicalObject o, int x, int y)
		{
			if (InPouchSlot(x, y)) return _rules.PouchRefuses != null ? _rules.PouchRefuses(o) : L("Only pouches go here", "ここにはポーチだけが付きます");
			return _rules.Refuses != null ? _rules.Refuses(o) : null;
		}

		/// <summary>The pouch in slot i (0 = the first slot); null: empty.</summary>
		private StashEntry EntryInPouchSlot(int i)
		{
			int sec = _rules.PouchSlotsFrom + i;
			if (!IsPouchSlot(sec)) return null;
			CellRect r = _layout.Sections[sec];
			foreach (StashEntry e in Page.Entries)
				if (e != null && e.X == r.X && e.Y == r.Y) return e;
			return null;
		}

		private const float HangsOut = 0.10f; // meters

		/// <summary>
		/// The bag's box, for the panel's place (its own axes, meters). What hangs more than 10 cm out of its body is left out:
		/// shoulder straps modeled hanging loose (one of the bags of V1 has them on the panel's side, 14 cm). A pouch or buckle that
		/// sticks out less stays in, so the panel is in front of it.
		/// </summary>
		internal static Bounds PanelBounds(FVRPhysicalObject o, BagDef def)
		{
			Bounds full = ComputeLocalBounds(o.transform);
			if (def.Pouch || o.ObjectWrapper == null) return full;
			Bounds body = BagShape.Size(o, o.ObjectWrapper.ItemID, full, false);
			Vector3 lo = full.min, hi = full.max;
			for (int i = 0; i < 3; i++)
			{
				if (body.min[i] - lo[i] > HangsOut) lo[i] = body.min[i];
				if (hi[i] - body.max[i] > HangsOut) hi[i] = body.max[i];
			}
			Bounds r = new Bounds();
			r.SetMinMax(lo, hi);
			return r;
		}

		/// <summary>In front of the bag's side, every frame. False: the bag is gone (the panel closes).</summary>
		private bool FollowBag()
		{
			if (_bag == null || _bag.Obj == null)
			{
				CloseBoard();
				return false;
			}
			Transform t = _bag.Obj.transform;
			BagDef def = _bag.Def;
			Vector3 c = _bagBounds.center, n = def.FaceDir;
			c += Vector3.Scale(n, _bagBounds.extents); // the side's middle (n has one axis of +-1)
			c += n * def.Gap + def.Offset;
			// the board's +Z goes into the board: into the bag, so its face (and the items) are outside. Up and Rotation (a33):
			// for bags whose model is not upright in its own axes (the user: Danny's Backpacks came out at odd angles)
			transform.position = t.position + t.rotation * c;
			transform.rotation = Quaternion.LookRotation(t.rotation * -n, t.rotation * def.UpDir) * Quaternion.Euler(def.Rotation);
			return true;
		}

		// ---------- compartments, LOCK, grab points ----------

		// board units (a cell is 0.20)
		private const float BagFramePad = 0.014f, BagFrameW = 0.006f, BagFrameDepth = 0.014f;
		private const float BagUi = 1.4f;       // the stash board's is about 2 at 100 %
		private const float BagPartsZ = -0.12f; // the LOCK mark and the grab points: this far in front of the panel (meters), in front of pouch windows (a18: 3 times a17's 4 cm, the user)
		// A dark cloth's tone, what is behind it faintly seen, in a thin light frame (the user, a51: as H3VR2's bags, where the cells
		// lie on the bag's dark cloth, about 50 of 255; a51's, the board's screen, came out at 18: too dark. Up to a50 gray at 0.75,
		// which a white bag made light gray).
		// Nearly gray: the palette's olive looked faintly green over this large an area (the user, a52).
		private Color BagBacking { get { Color c = NearGray(Color.Lerp(_pal.Screen, _pal.Tray, 0.5f)); c.a = 0.88f; return c; } }
		private Color BagFrameColor { get { return NearGray(Color.Lerp(_pal.Frame, Color.white, 0.40f)); } }
		private static Color NearGray(Color c) { float g = c.grayscale; return Color.Lerp(new Color(g, g, g, c.a), c, 0.15f); }
		private static readonly Color PouchSlotBacking = new Color(0.12f, 0.17f, 0.21f, 0.88f); // a pouch slot: a little blue

		private void BuildBagParts()
		{
			BuildSectionFrames();
			float z = BagPartsZ / _scale;
			if (HasSpeedloader && !SpeedloaderOnly) BuildSpeedloaderBars(); // only a speedloader: always open, no bars
			if (_isWindow) BuildWindowBar();
			else BuildBagHandles(z);

			// a message for a moment, over the panel (a window: over its bar)
			float msgY = _isWindow ? BagOuterTop() + WinBarGap * _cs + WinBarH * _cs : BagOuterTop();
			_bagMsgTag = new GameObject("BagMsgTag");
			_bagMsgTag.transform.SetParent(transform, false);
			_bagMsgY = msgY + 0.012f * _ui;
			_bagMsg = MakeText("BagMsg", Vector3.zero, 0.0022f * _ui, TextAnchor.MiddleCenter);
			_bagMsg.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
			_bagMsg.transform.SetParent(_bagMsgTag.transform, false);
			_bagMsgBack = Own(new Mesh());
			GameObject mb = MakeMeshObject("BagMsgBack", _bagMsgTag.transform, new Vector3(0f, 0f, 0.001f), _bagMsgBack, _matTooltipVtx);
			mb.transform.localRotation = Quaternion.identity;
			_bagMsgMask = MakeDepthMask("BagMsgDepth", Vector3.zero, Vector2.one, true);
			if (_bagMsgMask != null) _bagMsgMask.transform.SetParent(_bagMsgTag.transform, false);
			_bagMsgTag.SetActive(false);
			_bagMsgSrc = null;
			UpdateBagParts();
		}

		/// <summary>Each compartment's backing and frame (instead of the frame around the whole grid).</summary>
		private void BuildSectionFrames()
		{
			if (_layout == null || _layout.Sections == null || _secShift == null) return;
			// the frame around the whole grid: each compartment has its own
			foreach (string n in new[] { "FrameTop", "FrameBottom", "FrameLeft", "FrameRight" })
			{
				Transform f = transform.Find(n);
				if (f != null) f.gameObject.SetActive(false);
			}
			// Behind each compartment (and the bars, the speedloader panel, the grab points) a depth mask drawn before all texts and
			// buttons (Drawing.cs QFirstMask): none of what is behind show through, of the stash board, another bag or, under a
			// window, this bag's panel (the user, a29 / a69). The backing stays see-through (the user, a30): the bag, the table and
			// other solid things are seen in it, and the cell frames and cards behind (QFlat; the user, a82).
			// The panel's backings and cell frames are drawn before a speedloader panel (QScreenFx - 2, its slot's
			// screen - 1): up to a54 the cell frames came after its backing and were drawn over it (the user, a54).
			bool under = !_isWindow; // a bag's panel
			int qBack = under ? QScreenFx - 4 : QScreenFx;
			if (under) SetBaseQueue(_matCells, QScreenFx - 3);
			Material back = MakeMat(BagBacking, qBack);
			Material slotBack = _slotBackMat = MakeMat(PouchSlotBacking, qBack);
			_slotBackOpenMat = MakeMat(Color.Lerp(PouchSlotBacking, _pal.Accent, 0.40f), qBack);
			_slotBacks.Clear();
			_slotTexts.Clear();
			Material frame = MakeSolidMat(BagFrameColor);
			float fz = 0.001f - BagFrameDepth / 2f; // sticks out toward you, as the board's frames
			float[,] pad = FramePads();
			for (int i = 0; i < _layout.Sections.Count; i++)
			{
				CellRect s = _layout.Sections[i];
				Vector2 sh = i < _secShift.Length ? _secShift[i] : Vector2.zero;
				float x0 = -_bw / 2f + (s.X + sh.x) * _cs - pad[i, 0], x1 = -_bw / 2f + (s.X + sh.x + s.W) * _cs + pad[i, 1];
				float y1 = _bh / 2f - (s.Y + sh.y) * _cs + pad[i, 2], y0 = _bh / 2f - (s.Y + sh.y + s.H) * _cs - pad[i, 3];
				float cx = (x0 + x1) / 2f, cy = (y0 + y1) / 2f, w = x1 - x0, h = y1 - y0, t = BagFrameW;
				bool slot = IsPouchSlot(i);
				GameObject bq = MakeQuad("BagBacking" + i, new Vector3(cx, cy, 0.002f), new Vector2(w, h), slot ? slotBack : back);
				if (slot)
				{
					_slotBacks.Add(bq);
					TextMesh st = MakeText("PouchSlotText" + i, new Vector3(cx, cy, 0.0015f), 0.0011f * _ui * BagDef.SlotCells, TextAnchor.MiddleCenter);
					st.text = "POUCH";
					st.color = Seen(new Color(0.50f, 0.57f, 0.63f, 1f));
					_slotTexts.Add(st.gameObject);
					AddPointable(bq, BoardPointable.PointKind.Surface, null); // it may lie outside the grid's face
				}
				MakeDepthMask("BagDepth" + i, new Vector3(cx, cy, 0.004f), new Vector2(w, h), true);
				MakeCube("BagFrame" + i + "T", new Vector3(cx, y1 + t / 2f, fz), new Vector3(w + 2f * t, t, BagFrameDepth), frame);
				MakeCube("BagFrame" + i + "B", new Vector3(cx, y0 - t / 2f, fz), new Vector3(w + 2f * t, t, BagFrameDepth), frame);
				MakeCube("BagFrame" + i + "L", new Vector3(x0 - t / 2f, cy, fz), new Vector3(t, h, BagFrameDepth), frame);
				MakeCube("BagFrame" + i + "R", new Vector3(x1 + t / 2f, cy, fz), new Vector3(t, h, BagFrameDepth), frame);
			}
		}

		/// <summary>
		/// Per compartment, how far its frame sits out of its cells on each side (0 left, 1 right, 2 top, 3 bottom; board units).
		/// Two compartments closer than their frames (the user, a33: Danny's Eberlestock, written touching, showed two lines with
		/// a dark strip between) share one line in the middle of the gap, as cells drawn side by side in a sheet.
		/// </summary>
		private float[,] FramePads()
		{
			int n = _layout.Sections.Count;
			float[,] pad = new float[n, 4];
			float[] l = new float[n], r = new float[n], top = new float[n], bot = new float[n]; // in cells, y down
			for (int i = 0; i < n; i++)
			{
				CellRect s = _layout.Sections[i];
				Vector2 sh = i < _secShift.Length ? _secShift[i] : Vector2.zero;
				l[i] = s.X + sh.x; r[i] = l[i] + s.W; top[i] = s.Y + sh.y; bot[i] = top[i] + s.H;
				for (int k = 0; k < 4; k++) pad[i, k] = BagFramePad;
			}
			float reach = 2f * (BagFramePad + BagFrameW) / _cs; // frames closer than this (cells) touch
			for (int i = 0; i < n; i++)
				for (int j = 0; j < n; j++)
				{
					if (i == j) continue;
					// j right of i, beside it
					float g = l[j] - r[i];
					if (g > -0.01f && g < reach && Mathf.Min(bot[i], bot[j]) - Mathf.Max(top[i], top[j]) > 0.01f)
					{
						float p = Mathf.Max(0f, g) * _cs / 2f - BagFrameW / 2f;
						pad[i, 1] = Mathf.Min(pad[i, 1], p);
						pad[j, 0] = Mathf.Min(pad[j, 0], p);
					}
					// j below i, over or under the same columns
					g = top[j] - bot[i];
					if (g > -0.01f && g < reach && Mathf.Min(r[i], r[j]) - Mathf.Max(l[i], l[j]) > 0.01f)
					{
						float p = Mathf.Max(0f, g) * _cs / 2f - BagFrameW / 2f;
						pad[i, 3] = Mathf.Min(pad[i, 3], p);
						pad[j, 2] = Mathf.Min(pad[j, 2], p);
					}
				}
			return pad;
		}

		/// <summary>A bag's panel: the padlock and the grab points under it.</summary>
		private void BuildBagHandles(float z)
		{
			// LOCK: a padlock while locked (A / X locks and unlocks; grabbing and letting go keep it)
			Color lc = Color.Lerp(_pal.Accent, Color.white, 0.35f);
			// unlit with its vertex colors and both sides drawn, as the board's icons (a solid material showed no shackle: its arch
			// faces the other way); a depth mask behind it keeps game UI behind it
			float ls = 0.8f * _cs;
			// drawn after the board's other parts and its pouch windows (same queues as the panel, Drawing.cs RankBoards), with the
			// depth test: over the windows (it is in front of them), not over what is in front of it (the pointer's beam)
			_bagLockIcon = MakeMeshObject("BagLock", null, BagPanelPoint(_bag.Def.LockAt, z), Own(PadlockMesh(ls, true, lc)), MakeMat(Color.white, QGrabIcon));
			GameObject lm = MakeDepthMask("BagLockDepth", Vector3.zero, new Vector2(0.80f * ls, 1.0f * ls));
			if (lm != null)
			{
				lm.transform.SetParent(_bagLockIcon.transform, false);
				lm.transform.localPosition = new Vector3(0f, -0.04f * ls, 0.003f);
			}
			_bagLockIcon.SetActive(false);

			// grab points: grip there (the hand at it, or the grab laser) and the hand holds the bag by it; the pointer's trigger
			// moves the bag in the panel's plane. A white frame with a hand on dark, the frame yellow while one can (the user, a16;
			// they were gray squares). Drawn as the padlock: over the pouch windows.
			Vector2 gs = new Vector2(1.0f * _cs, 1.0f * _cs);
			Material gw = MakeMat(Color.Lerp(_pal.Muted, Color.white, 0.35f), QGrabBack);
			Material gy = MakeMat(new Color(1f, 0.82f, 0.10f, 1f), QGrabBack);
			Material gd = MakeMat(BagBacking, QGrabBack);
			Material gi = MakeMat(Color.white, QGrabIcon);
			if (_grabFrameMesh == null) _grabFrameMesh = FrameRingMesh(GrabFrame);
			Mesh hand = Own(HandIconMesh(0.66f * _cs, Color.white));
			_bagGrabs.Clear();
			for (int i = 0; i < _bag.Def.HandleAt.Length; i++)
			{
				Vector3 gp = BagPanelPoint(_bag.Def.HandleAt[i], z);
				BoardButton g = AddButton("", gp, gs, () => { });
				g.Name = "BagGrab" + i;
				g.Mode = HandleMode.BagMove;
				g.Normal = gw;
				g.HoverMat = gy;
				g.LitMat = gy;
				g.Renderer.sharedMaterial = gw;
				MeshFilter mf = g.Renderer.GetComponent<MeshFilter>();
				if (mf != null) mf.sharedMesh = _grabFrameMesh; // the button's body: only its frame
				MakeQuad("BagGrabBack" + i, gp + new Vector3(0f, 0f, 0.0005f), gs * (1f - 2f * GrabFrame), gd);
				MakeMeshObject("BagGrabHand" + i, null, gp + new Vector3(0f, 0f, -0.001f), hand, gi);
				MakeDepthMask("BagGrabDepth" + i, gp + new Vector3(0f, 0f, 0.003f), gs, true); // game UI behind it stays behind (the user, a32: the spawner)
				g.OnGrip = h => { if (_bag != null) { Vector3 at = transform.TransformPoint(gp); _bag.TakeInto(h, at, at); } }; // the grab laser: the grab point's middle comes to the hand (the user, a20)
				_bagGrabs.Add(g);
			}
		}

		private const float GrabFrame = 0.09f; // a grab point's frame: this part of its size
		// a16 drew the grab points and padlock first (a window covered them); a14 / a15 with no depth test (they showed through
		// the pointer's beam and the windows). Now late in the band, under the board's dialogs and tooltips
		private const int QGrabBack = QDialogText + 1, QGrabIcon = QDialogText + 2;
		private static Mesh _grabFrameMesh;

		/// <summary>A square frame in a unit square (a button's body is scaled to its size); w: its width.</summary>
		private static Mesh FrameRingMesh(float w)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color k = Color.white;
			AddQuad(v, c, t, -0.5f, 0.5f - w, 0.5f, 0.5f, k, k, k, k);
			AddQuad(v, c, t, -0.5f, -0.5f, 0.5f, -0.5f + w, k, k, k, k);
			AddQuad(v, c, t, -0.5f, -0.5f + w, -0.5f + w, 0.5f - w, k, k, k, k);
			AddQuad(v, c, t, 0.5f - w, -0.5f + w, 0.5f, 0.5f - w, k, k, k, k);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>An open hand (palm, four fingers, the thumb out to the left), s high.</summary>
		private static Mesh HandIconMesh(float s, Color color)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			float dy = -0.03f; // the whole hand in the middle
			AddQuad(v, c, t, -0.22f * s, (-0.46f + dy) * s, 0.24f * s, (0.04f + dy) * s, color, color, color, color); // palm
			float[] top = { 0.36f, 0.46f, 0.42f, 0.30f };
			float fw = 0.095f, fg = (0.46f - 4f * 0.095f) / 3f;
			for (int i = 0; i < 4; i++)
			{
				float x0 = -0.22f + i * (fw + fg);
				AddQuad(v, c, t, x0 * s, (0.0f + dy) * s, (x0 + fw) * s, (top[i] + dy) * s, color, color, color, color);
			}
			// the thumb: a slanted bar from the palm's lower left, out and up
			Vector2 a = new Vector2(-0.20f, -0.22f + dy), b = new Vector2(-0.44f, 0.02f + dy);
			Vector2 dir = (b - a).normalized, n = new Vector2(-dir.y, dir.x) * 0.055f;
			int k = v.Count;
			v.Add((a + n) * s); v.Add((b + n) * s); v.Add((b - n) * s); v.Add((a - n) * s);
			c.Add(color); c.Add(color); c.Add(color); c.Add(color);
			t.Add(k); t.Add(k + 1); t.Add(k + 2); t.Add(k); t.Add(k + 2); t.Add(k + 3);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>A point given in the panel's cells (from its top left, as BagDef.HandleAt / LockAt), board local.</summary>
		private Vector3 BagPanelPoint(Vector2 cells, float z)
		{
			return new Vector3(-_bw / 2f + cells.x * _cs, _bh / 2f - cells.y * _cs, z);
		}

		/// <summary>The hand is right at a grab point (the game's own grab of the bag there counts as taking it by that point).</summary>
		internal bool GrabPointAt(FVRViveHand hand, out Vector3 world)
		{
			world = Vector3.zero;
			if (_closing || hand == null) return false;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			float margin = 0.015f * _ui;
			foreach (BoardButton g in _bagGrabs)
			{
				float dz = (lp.z - g.LocalPos.z) * _scale;
				if (dz < -0.08f || dz > 0.08f) continue;
				if (Mathf.Abs(lp.x - g.LocalPos.x) < g.Size.x / 2f + margin && Mathf.Abs(lp.y - g.LocalPos.y) < g.Size.y / 2f + margin)
				{
					world = transform.TransformPoint(g.LocalPos);
					return true;
				}
			}
			return false;
		}

		/// <summary>Every frame: the message over the panel, the padlock, the pouch slots.</summary>
		private void UpdateBagParts()
		{
			UpdatePouchSlots();
			if (HasSpeedloader) UpdateSpeedloader();
			foreach (BoardButton g in _bagGrabs) g.Lit = _dragHand >= 0 && _dragButton == g; // yellow while it moves the bag
			if (_bagMsg != null)
			{
				string text = _flashText != null && Time.unscaledTime < _flashUntil ? _flashText : "";
				int side = _flashAmmo && SpeedloaderShown ? AmmoSideNow : 0;
				if (text != _bagMsgSrc || side != _bagMsgSide)
				{
					_bagMsgSrc = text;
					_bagMsgSide = side;
					ShowBagMsg(text);
				}
			}
			bool locked = _bag != null && _bag.Locked;
			if (_bagLockIcon != null && _bagLockIcon.activeSelf != locked) _bagLockIcon.SetActive(locked);
		}

		/// <summary>
		/// The message on its plate, as wide as the text (the user, a30: as the LOCKED tag); "" hides it. About the rounds: over the
		/// speedloader panel (the user, a82).
		/// </summary>
		private void ShowBagMsg(string text)
		{
			if (_bagMsgTag == null) return;
			if (text.Length == 0)
			{
				_bagMsgTag.SetActive(false);
				return;
			}
			bool ammo = _bagMsgSide != 0;
			// whole, always: smaller letters, then more lines, the plate grows with them (the user, a83)
			float u = _ui, unit = TextUnit(), maxW = Mathf.Max(ammo ? _slW : 2f * OuterX(), 4f * _cs), pad = 0.010f * u, cs, wide = 0f;
			int lines;
			bool fits;
			_bagMsg.alignment = TextAlignment.Center;
			_bagMsg.text = FitMessage(_bagMsg, 0.0022f * u, text, maxW - 2f * pad, 0f, unit, 0.75f, 5, out cs, out lines, out fits);
			_bagMsg.characterSize = cs;
			foreach (string l in _bagMsg.text.Split('\n')) wide = Mathf.Max(wide, Ink(_bagMsg, l) * cs * unit);
			float line = cs * LineInk * unit, w = Mathf.Min(maxW, wide + 2f * pad), h = line * lines + pad;
			List<Vector3> v = new List<Vector3>();
			List<Color> col = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.06f, PlateTop, PlateBottom, true, 0.0016f * u, Seen(_pal.Muted));
			ApplyMesh(_bagMsgBack, v, col, t);
			_bagMsgTag.transform.localPosition = new Vector3(ammo ? SpeedloaderMiddle(_bagMsgSide) : 0f, ammo ? BagOuterTop() + h / 2f + 0.004f * u : _bagMsgY + (h - line - pad) / 2f, -0.016f / _scale);
			if (_bagMsgMask != null)
			{
				_bagMsgMask.transform.localPosition = new Vector3(0f, 0f, 0.002f);
				_bagMsgMask.transform.localScale = new Vector3(w, h, 1f);
			}
			_bagMsgTag.SetActive(true);
		}

		// ---------- opening a pouch's window: trigger on it (pouch slots, attached bags) ----------

		private readonly List<GameObject> _slotTexts = new List<GameObject>();     // and its POUCH, shown while it is empty
		private readonly List<GameObject> _slotBacks = new List<GameObject>();     // per pouch slot: its backing (lit while its window is open)
		private Material _slotBackMat, _slotBackOpenMat;
		private readonly List<FVRPhysicalObject> _molleBags = new List<FVRPhysicalObject>(); // bags attached to the bag (MOLLE)
		private float _molleLookAt;
		private const int MaxAttachedWindows = 8;

		private bool IsBagBoard { get { return _rules.Kind == PageKind.Bag; } }

		private const float PouchCatch = 0.75f; // cells around a pouch slot where a pouch held goes into it (Ghost.cs)

		/// <summary>The pouch slot nearest to the point (board local) within PouchCatch, if the point is over no compartment; -1: none.</summary>
		private int PouchSlotNear(Vector3 lp)
		{
			if (_secShift == null || _layout.Sections == null) return -1;
			float col = (lp.x + _bw / 2f) / _cs, row = (_bh / 2f - lp.y) / _cs;
			int best = -1;
			float bd = PouchCatch * PouchCatch;
			for (int i = 0; i < _layout.Sections.Count && i < _secShift.Length; i++)
			{
				CellRect s = _layout.Sections[i];
				float x0 = s.X + _secShift[i].x, y0 = s.Y + _secShift[i].y;
				float dx = Mathf.Max(0f, Mathf.Max(x0 - col, col - (x0 + s.W)));
				float dy = Mathf.Max(0f, Mathf.Max(y0 - row, row - (y0 + s.H)));
				float d = dx * dx + dy * dy;
				if (!IsPouchSlot(i))
				{
					if (d <= 0f) return -1; // over a compartment: as before
					continue;
				}
				if (d <= bd)
				{
					bd = d;
					best = i;
				}
			}
			return best;
		}

		// How near a hand presses a bag board's buttons (meters): past their sides, in front of them. The stash board's: its text size
		// (0.015 * _ui, about 1.5 cm) and 13 cm; a bag's was 2.1 cm and 13 cm, too wide for its small close buttons (the user, a27).
		private const float BagTouchSide = 0.008f, BagTouchFront = 0.07f;

		/// <summary>Every frame: a pouch slot whose window is open is lit; the bags attached to the bag, twice a second.</summary>
		private void UpdatePouchSlots()
		{
			for (int i = 0; i < _slotBacks.Count; i++)
			{
				GameObject g = _slotBacks[i];
				if (g == null) continue;
				StashEntry e = EntryInPouchSlot(i);
				Material m = e != null && WindowOfEntry(e.Id) != null ? _slotBackOpenMat : _slotBackMat;
				MeshRenderer r = g.GetComponent<MeshRenderer>();
				if (r != null && m != null && r.sharedMaterial != m) r.sharedMaterial = m;
				if (_slotTexts[i].activeSelf != (e == null)) _slotTexts[i].SetActive(e == null);
			}
			if (_bag == null || Time.unscaledTime < _molleLookAt) return;
			_molleLookAt = Time.unscaledTime + 0.5f;
			_molleBags.Clear();
			if (_bag.Obj != null) Bags.AttachedBags(_bag.Obj, _molleBags, MaxAttachedWindows);
		}

		/// <summary>A pouch in a pouch slot (trigger on it opens or closes its window).</summary>
		private bool IsSlotPouch(StashEntry e)
		{
			return e != null && _rules.PouchSlotsFrom >= 0 && InPouchSlot(e.X, e.Y);
		}

		/// <summary>Trigger on a pouch in a pouch slot (pointer, or the hand at it): its window opens, or closes.</summary>
		private void TogglePouch(StashEntry e)
		{
			if (e == null || _bagData == null) return;
			TouchWindow();
			Board w = WindowOfEntry(e.Id);
			if (w != null)
			{
				w.CloseWindowForGood();
				return;
			}
			string guid = Bags.GuidOfEntry(e);
			BagDef def = Bags.DefOfId(e.ItemID);
			if (guid == null || def == null)
			{
				Flash(L("This pouch cannot be opened (see the log)", "このポーチは開けません（ログを参照）"));
				return;
			}
			OpenWindow(def, guid, NameOf(e), _bagData, e.Id, null);
		}

		/// <summary>The panel opens: the windows of its pouches, and of the bags attached to the bag, that were open when it closed open again.</summary>
		private void ReopenWindows()
		{
			if (_bag == null || _bagData == null) return; // a window has no pouch slots, and what is attached is the panel's
			if (_rules.PouchSlotsFrom >= 0) ReopenPouches();
			List<FVRPhysicalObject> att = new List<FVRPhysicalObject>();
			Bags.AttachedBags(_bag.Obj, att, MaxAttachedWindows);
			foreach (FVRPhysicalObject o in att)
			{
				BagData ad = Bags.Find(o.guid.ToString());
				if (ad == null || !ad.WinOpen || WindowOfLive(o) != null) continue;
				BagItem bi = BagItem.Of(o);
				if (bi == null || (bi.Panel != null && bi.Panel.IsOpen)) continue;
				int open = 0;
				foreach (Board w in _bagWindows) if (w != null && !w._closing) open++;
				if (open >= MaxBagWindows) return; // one more would close another for good
				ToggleAttached(o);
			}
		}

		private void ReopenPouches()
		{
			foreach (StashEntry e in new List<StashEntry>(Page.Entries))
			{
				if (e == null || !InPouchSlot(e.X, e.Y)) continue;
				BagData pd = Bags.Find(Bags.GuidOfEntry(e));
				BagDef def = Bags.DefOfId(e.ItemID);
				if (pd == null || !pd.WinOpen || def == null || WindowOfEntry(e.Id) != null) continue;
				OpenWindow(def, pd.Id, NameOf(e), _bagData, e.Id, null);
			}
		}

		/// <summary>A bag's panel: the empty hand at a bag attached to the bag (MOLLE), trigger: its window opens or closes.</summary>
		private bool TriggerAttachedBag(FVRViveHand hand)
		{
			if (_bag == null || _molleBags.Count == 0 || !hand.Input.TriggerDown) return false;
			Vector3 p = HandPoint(hand);
			foreach (FVRPhysicalObject o in _molleBags)
			{
				if (o == null || o.IsHeld) continue;
				Bounds b = new Bounds();
				bool any = false;
				foreach (Collider c in o.GetComponentsInChildren<Collider>(false))
				{
					if (c == null || !c.enabled) continue;
					if (!any) { b = c.bounds; any = true; }
					else b.Encapsulate(c.bounds);
				}
				if (!any) continue;
				b.Expand(0.06f);
				if (!b.Contains(p)) continue;
				ToggleAttached(o);
				return true;
			}
			return false;
		}

		private void ToggleAttached(FVRPhysicalObject o)
		{
			Board w = WindowOfLive(o);
			if (w != null)
			{
				w.CloseWindowForGood();
				return;
			}
			BagItem bi = BagItem.Of(o);
			if (bi == null) return;
			bi.ClosePanel(); // one board per bag's contents: its own panel closes
			bi.Claim();
			OpenWindow(bi.Def, o.guid.ToString(), NameOf(o), null, null, o);
		}

		// ---------- which bag board has the hand (1.3.3-a14) ----------
		// The user's order (2026-12-09): the panel's grab points and padlock > pouch windows > the bag's panel (a16 put the
		// windows first, a misunderstanding). A board below one that has the hand shows no place for a held item and takes
		// nothing, so an item held over a window that covers the panel goes into the window. Windows opened later are over
		// earlier ones.

		/// <summary>
		/// The item held is (or carries) the bag of this bag board (or of the bag board this small view is on): held, the bag takes
		/// its panel along, and its speedloader slot came over it and showed a place for it (the user, a42).
		/// </summary>
		private bool HoldsOwnBag(FVRPhysicalObject o)
		{
			if (o == null) return false;
			Board bb = _miniParent != null ? _miniParent : this;
			if (!bb.IsBagBoard) return false;
			foreach (FVRPhysicalObject b in bb.BagChain())
				if (Bags.Carries(o, b)) return true;
			return false;
		}

		/// <summary>A bag board above this one has the hand.</summary>
		private bool CoveredFor(FVRViveHand hand)
		{
			if (hand == null) return false;
			if (!IsBagBoard) return (_miniParent == null || !_miniParent.IsBagBoard) && AtSomeBag(HandPoint(hand)); // (a bag's speedloader slot: as its bag)
			Board root = _isWindow ? _winRoot : this;
			if (root == null || root._closing) return false;
			Vector3 g;
			if (root.GrabPointAt(hand, out g)) return _isWindow; // the panel's grab points come first (they are over the windows)
			if (_bagWindows.Count == 0) return false;
			Vector3 p = HandPoint(hand);
			int me = _isWindow ? _bagWindows.IndexOf(this) : -1;
			for (int i = me + 1; i < _bagWindows.Count; i++)
			{
				Board w = _bagWindows[i];
				if (w != null && w != this && !w._closing && w._winRoot == root && w.WindowCovers(p)) return true;
			}
			return false;
		}

		/// <summary>
		/// A stash board (or its small views) gives way to a bag's panel or window the point is at: there the bag's grid, buttons and
		/// speedloader have the hand, not the board behind (the user, a27: the board's UNLOAD TABLE or TRASH took a press meant for
		/// the bag, and what was let go went where the bag did not show it). The bag's own small views (its slot) do not.
		/// </summary>
		private bool AtSomeBag(Vector3 world)
		{
			foreach (Board b in All)
				if (b != null && b != this && b != _miniParent && !b._closing && b.IsBagBoard && b.WindowCovers(world)) return true;
			return false;
		}

		/// <summary>The point is at this bag board (its panel or window, its bar and speedloader; up to 20 cm in front of it).</summary>
		private bool WindowCovers(Vector3 world)
		{
			Vector3 lp = transform.InverseTransformPoint(world);
			float m = 0.03f / _scale;
			float top = BagOuterTop() + (_isWindow ? (WinBarGap + WinBarH) * _cs : 0f), bot = -BagOuterTop();
			float left = -Mathf.Max(OuterX(), OutermostOn(-1)), right = Mathf.Max(OuterX(), OutermostOn(1));
			if (SpeedloaderOpen())
			{
				// its speedloader panel too
				if (AmmoSideNow < 0) left = Mathf.Min(left, SpeedloaderMiddle(-1) - _slW / 2f);
				else right = Mathf.Max(right, SpeedloaderMiddle(1) + _slW / 2f);
			}
			float z = lp.z * _scale;
			return lp.x > left - m && lp.x < right + m && lp.y > bot - m && lp.y < top + m && z > -0.20f && z < 0.05f;
		}

		private Board WindowOfEntry(string id)
		{
			foreach (Board w in _bagWindows)
				if (w != null && !w._closing && w._winHolder == _bagData && w._winEntryId == id) return w;
			return null;
		}

		private static Board WindowOfLive(FVRPhysicalObject o)
		{
			foreach (Board w in _bagWindows)
				if (w != null && !w._closing && w._winLive == o) return w;
			return null;
		}

		// ---------- pouch windows ----------

		public const int MaxBagWindows = 6;        // the user's number (WN2): one more closes the one used longest ago
		private const float WinBarH = 0.3f, WinBarGap = 0.05f; // cells (a14: thinner, the user's wish; a13 was 0.6)
		private const float WinBarText = 0.106f; // characterSize / bar height: a line of it is 0.79 of the bar
		// meters: over the panel's top, in front of it but behind the grab points and padlock (BagPartsZ: they are over the
		// windows, the user, a17; a13 ~ a15: 6 cm, a16: 3 cm); each next one this far right and this much more in front
		private const float WinOverlap = 0.05f, WinFront = 0.05f, WinStep = 0.04f, WinStepZ = 0.001f; // a22: 5 cm (2 cm before; the user: 2.5 times); a18: 1 mm (a17: 3 mm)
		private const float WinItemGap = 0.005f; // the panel's items stay this far behind its windows
		private static readonly List<Board> _bagWindows = new List<Board>();

		private bool _isWindow;
		private Board _winRoot;              // the bag's panel the window belongs to (windows opened from a window too)
		private BagData _winHolder;          // a pouch in a slot: the page it is in, and its entry (gone: the window closes)
		private string _winEntryId;
		private FVRPhysicalObject _winLive;  // a bag attached to the panel's bag (MOLLE)
		private float _winUsed;              // last opened, moved or used: the oldest closes first
		private Vector3 _winPos;             // from the panel, in its axes (meters)
		private Quaternion _winRot = Quaternion.identity;

		/// <summary>A window over the bag's panel for a pouch (in a slot, or attached), showing what it holds.</summary>
		private void OpenWindow(BagDef def, string guid, string shownName, BagData holder, string entryId, FVRPhysicalObject live)
		{
			Board root = _isWindow ? _winRoot : this;
			if (root == null || root._closing) return;
			// one board per bag's contents
			foreach (Board o in All.ToArray())
			{
				if (o == null || o._closing || !o.IsBagBoard || o._bagData == null || o._bagData.Id != guid) continue;
				if (o._isWindow) o.CloseWindowForGood();
				else
				{
					StashBoardPlugin.Log.LogWarning("Bags: " + def.ItemID + " (" + guid + ") is shown by a bag's own panel already; its window does not open.");
					Flash(L("That bag's panel is open (close it first)", "そのバッグのパネルが開いています（先に閉じてください）"));
					return;
				}
			}
			_bagWindows.RemoveAll(x => x == null);
			while (_bagWindows.Count >= MaxBagWindows)
			{
				Board oldest = null;
				foreach (Board w in _bagWindows)
					if (w != this && (oldest == null || w._winUsed < oldest._winUsed)) oldest = w;
				if (oldest == null) return;
				_bagWindows.Remove(oldest);
				StashBoardPlugin.Detail("Bags: more than " + MaxBagWindows + " windows: the one of " + (oldest._bagDef != null ? oldest._bagDef.ItemID : "?") + " (used longest ago) closes.");
				oldest.CloseWindowForGood();
			}
			BagData data = Bags.DataOf(guid, def.ItemID);
			Bags.Used(data);
			string name = !string.IsNullOrEmpty(def.Name) ? def.Name : shownName;
			StashGroup g = Bags.GroupOf(data, def, name, true);
			GameObject go = new GameObject("StashBoardBagWindow");
			Board b = go.AddComponent<Board>();
			b._isWindow = true;
			b._winRoot = root;
			b._winHolder = holder;
			b._winEntryId = entryId;
			b._winLive = live;
			b._bagDef = def;
			b._bagData = data;
			b._winUsed = Time.unscaledTime;
			_bagWindows.Add(b);
			if (!data.WinOpen)
			{
				data.WinOpen = true; // opens with the panel next time, unless closed before that
				Bags.Save();
			}
			try { b.SetupBag(def, g); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Bags: the window of " + def.ItemID + " could not be shown: " + ex);
				b.CloseBoard();
			}
		}

		/// <summary>Where the window was last (kept per pouch), else a little above the panel, overlapping its top, in front of it.</summary>
		private void StartWindowPlace()
		{
			_winRot = Quaternion.identity; // always parallel to the panel (a14 kept a turn saved by a13, where windows did not follow: they came out tilted)
			int k = 0;
			foreach (Board w in _bagWindows)
				if (w != null && w != this && !w._closing && w._winRoot == _winRoot) k++;
			float z = -(WinFront + WinStepZ * k);
			// a pouch in a slot: its window's middle right over the pouch's middle (the user, a20), or where its bar left it, kept
			// from the pouch slot's middle, so it goes with the pouch to another slot (the user, a23; a20 - a22 did not keep it)
			Vector3 over;
			if (PouchMiddle(out over))
			{
				if (_bagData != null && _bagData.WinSet && _bagData.WinRel) over += new Vector3(_bagData.WinPos.x, _bagData.WinPos.y, 0f) * _bagK; // kept at 100 % (a65)
				_winPos = new Vector3(over.x, over.y, z);
				return;
			}
			if (_bagData != null && _bagData.WinSet && !_bagData.WinRel)
			{
				_winPos = new Vector3(_bagData.WinPos.x * _bagK, _bagData.WinPos.y * _bagK, z);
				return;
			}
			float rootTop = _winRoot._bh / 2f * _winRoot._scale;
			_winPos = new Vector3(WinStep * _bagK * k, rootTop - WinOverlap * _bagK + _bh / 2f * _scale, z);
		}

		/// <summary>The middle of the pouch slot this window's pouch is in, from the panel (its axes, meters).</summary>
		private bool PouchMiddle(out Vector3 at)
		{
			at = Vector3.zero;
			Board r = _winRoot;
			if (r == null || _winEntryId == null || r._layout == null) return false;
			StashEntry e = r.Page.Entries.Find(x => x != null && x.Id == _winEntryId);
			if (e == null) return false;
			int sec = r._layout.SectionOf(e.X, e.Y);
			if (sec < 0 || sec >= r._layout.Sections.Count) return false;
			CellRect s = r._layout.Sections[sec];
			Vector2 c = r.FootprintCenter(s.X, s.Y, s.W, s.H);
			Transform t = r.transform;
			at = Quaternion.Inverse(t.rotation) * (t.TransformPoint(new Vector3(c.x, c.y, 0f)) - t.position);
			return true;
		}

		/// <summary>Follows the panel (not while its bar is held).</summary>
		private void PlaceWindow()
		{
			if (_winRoot == null) return; // while its bar is held too: the bar moves _winPos (Hands.cs), the window stays with the panel
			Transform r = _winRoot.transform;
			transform.position = r.position + r.rotation * _winPos;
			transform.rotation = r.rotation * _winRot;
		}

		/// <summary>
		/// The window closes, not with its panel (trigger on the pouch, X, the pouch taken out, too many windows): it does not
		/// open with the panel next time. Closing with the panel keeps it open for then (the user, 1.3.3-a16).
		/// </summary>
		private void CloseWindowForGood()
		{
			if (_bagData != null && _bagData.WinOpen)
			{
				_bagData.WinOpen = false;
				Bags.Save();
			}
			CloseBoard();
		}

		/// <summary>Every frame, a window: with its panel. False: it closed (the panel closed, the pouch was taken out).</summary>
		private bool FollowWindow()
		{
			if (_winRoot == null || _winRoot._closing)
			{
				CloseBoard(); // with its panel: open again next time
				return false;
			}
			if (!WindowStillThere())
			{
				CloseWindowForGood();
				return false;
			}
			PlaceWindow();
			if (StashBoardPlugin.IsTest && Time.unscaledTime >= _winLogAt)
			{
				// test versions: where it is from its panel (a13: the user saw windows not following the bag)
				_winLogAt = Time.unscaledTime + 5f;
				Transform r = _winRoot.transform;
				Vector3 want = r.position + r.rotation * _winPos;
				StashBoardPlugin.Log.LogInfo("Bags: window of " + (_bagDef != null ? _bagDef.ItemID : "?") + ": " + ((transform.position - want).magnitude * 100f).ToString("0.0")
					+ " cm from its place by the panel of " + (_winRoot._bagDef != null ? _winRoot._bagDef.ItemID : "?") + " (panel " + r.position.ToString("F2") + ", "
					+ ((transform.position - r.position).magnitude * 100f).ToString("0") + " cm away; drag " + _dragHand + ").");
			}
			return true;
		}

		private float _winLogAt;

		private bool WindowStillThere()
		{
			if (_winHolder != null)
			{
				foreach (StashEntry e in _winHolder.Entries)
					if (e != null && e.Id == _winEntryId) return true;
				return false;
			}
			if (_winLive == null) return false; // gone
			if (Time.frameCount % 15 != 0) return true;
			Board root = _winRoot;
			return !_winLive.IsHeld && root._bag != null && root._bag.Obj != null && root._bag.Obj != _winLive && Bags.Carries(root._bag.Obj, _winLive);
		}

		/// <summary>A bag's panel, right after it followed its bag: its windows with it (else they lag a frame).</summary>
		private void PlaceMyWindows()
		{
			if (_bagWindows.Count == 0) return;
			foreach (Board w in _bagWindows)
				if (w != null && !w._closing && w._winRoot == this) w.PlaceWindow();
		}

		/// <summary>After its bar was let go: kept for the pouch (bags.json).</summary>
		private void SaveWindowPlace()
		{
			if (_winRoot == null || _bagData == null) return;
			Transform r = _winRoot.transform;
			Quaternion inv = Quaternion.Inverse(r.rotation);
			_winPos = inv * (transform.position - r.position);
			_winRot = Quaternion.identity; // moved in its plane only
			_bagData.WinSet = true;
			Vector3 over;
			_bagData.WinRel = PouchMiddle(out over);
			_bagData.WinPos = _bagData.WinRel ? new Vector3(_winPos.x - over.x, _winPos.y - over.y, 0f) : _winPos;
			_bagData.WinPos = new Vector3(_bagData.WinPos.x / _bagK, _bagData.WinPos.y / _bagK, _bagData.WinPos.z); // as at 100 % (a65)
			_bagData.WinRot = Quaternion.identity;
			Bags.Save();
		}

		/// <summary>The window was used (the oldest closes first).</summary>
		private void TouchWindow()
		{
			if (_isWindow) _winUsed = Time.unscaledTime;
		}

		/// <summary>The board closes: a window leaves the list; a bag's panel closes its windows.</summary>
		private void BagBoardClosing()
		{
			if (_isWindow)
			{
				_bagWindows.Remove(this);
				Bags.ShowHidden(_bagData); // its pouch slots' contents, put aside while the window showed it
			}
			if (_bagWindows.Count == 0) return;
			foreach (Board w in _bagWindows.ToArray())
				if (w == null) _bagWindows.Remove(w);
				else if (w._winRoot == this) w.CloseBoard();
		}

		/// <summary>What the open bag panels show goes into the bags' data as it is now (a magazine filled on the panel ...): before a loadout is saved.</summary>
		internal static void RereadBagItems()
		{
			bool changed = false;
			foreach (Board b in new List<Board>(All))
			{
				if (b == null || b._closing || !b.IsBagBoard) continue;
				foreach (Displayed d in new List<Displayed>(b._displayed.Values))
				{
					if (d.Obj == null || d.Lossy || !Settled(d) || InHand(d)) continue;
					try { if (b.Rescan(d)) changed = true; }
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Bags: " + d.Entry.DisplayName + " could not be read again: " + ex.Message); }
				}
			}
			if (changed) Bags.SaveSoon();
		}

		/// <summary>The bag's own panel opens: a window showing its contents closes (one board per bag's contents).</summary>
		internal static void CloseWindowsShowing(string guid)
		{
			if (_bagWindows.Count == 0) return;
			foreach (Board w in _bagWindows.ToArray())
				if (w != null && !w._closing && w._bagData != null && w._bagData.Id == guid) w.CloseWindowForGood();
		}

		/// <summary>The window's bar: hold it (hand or pointer, grip) to move the window in its plane. X closes it.</summary>
		private void BuildWindowBar()
		{
			// [ LOCK | name (moves the window) | X ]: flat like the buttons, side by side with no gaps (the user, a22; before, a
			// raised bar). A little in front of the window's grid (the user, a16).
			float barH = WinBarH * _cs, gap = WinBarGap * _cs, barZ = -0.012f / _scale;
			// the name and X: as big as on every window, but no bigger than the bar holds (a bag with small cells has a thin bar;
			// they stood out of it at 50 %, the user, a68). WinBarText is the share they have on a bag with 7.5 cm cells
			float textCs = Mathf.Min(0.0017f * _ui, barH * WinBarText);
			float xw = barH * 1.8f, lw = xw; // LOCK: a padlock, as wide as X (the user, a24; a22 / a23: the word)
			// from the window's outermost edge to the other (its frames, its speedloader bars), over its frame (the user, a26)
			float ox = OuterX();
			float y = BagOuterTop() + gap + barH / 2f;
			float w = Mathf.Max(2f * ox - xw - lw, _cs);
			float cx = -ox + lw + w / 2f;
			GameObject body = MakeButtonBody("WinBarBody", new Vector3(cx, y, barZ), new Vector2(w, barH), _matButton);
			body.transform.localScale = new Vector3(w, barH, 0.002f / _scale); // thin: touched only near it (FindTarget)
			body.GetComponent<MeshFilter>().sharedMesh = ButtonMesh(new Vector2(w, barH), true, true); // square corners: no gaps between the three (the user, a23)
			// its own mask, right behind it: it stands out from the window, so at an angle it is over things that the window's do not
			// cover (a card's texts came out over it, the user, a69); game UI too (the item spawner's screen, a26)
			MakeDepthMask("WinBarDepth", new Vector3(0f, y, barZ + 0.003f / _scale), new Vector2(2f * ox, barH), true);
			BoardButton bar = new BoardButton
			{
				Name = "WinBar", LocalPos = new Vector3(cx, y, barZ), Size = new Vector2(w, barH), Renderer = body.GetComponent<MeshRenderer>(), IsHandle = true,
				Mode = HandleMode.WindowMove, Root = body.transform, Normal = _matButton, HoverMat = _matButtonHover, LockedMat = _matButton
			};
			_handles.Add(bar);
			AddPointable(body, BoardPointable.PointKind.Handle, bar);
			TextMesh title = MakeText("WinTitle", new Vector3(cx - w / 2f + 0.12f * _cs, y, barZ - 0.002f), textCs, TextAnchor.MiddleLeft);
			title.text = FitTextToWidth(title, _bagName ?? "", w - 0.24f * _cs, TextUnit());
			_winLockButton = AddButton("", new Vector3(-ox + lw / 2f, y, barZ), new Vector2(lw, barH), () => SetWindowLock(!_controlsLocked, true));
			_winLockButton.Name = "WinLock";
			Color ic = new Color(0.93f, 0.94f, 0.91f, 1f); // as the stash board's lock
			_winLockClosed = Own(PadlockMesh(barH * 0.7f, true, ic));
			_winLockOpen = Own(PadlockMesh(barH * 0.7f, false, ic));
			_winLockIcon = AttachIcon(_winLockButton, _winLockOpen);
			_winLockButton.Renderer.GetComponent<MeshFilter>().sharedMesh = ButtonMesh(new Vector2(lw, barH), true, true);
			BoardButton x = AddButton("X", new Vector3(ox - xw / 2f, y, barZ), new Vector2(xw, barH), () => CloseWindowForGood());
			x.Name = "WinClose";
			x.Label.characterSize = textCs;
			x.Renderer.GetComponent<MeshFilter>().sharedMesh = ButtonMesh(new Vector2(xw, barH), true, true);
			_winBarParts = new[] { bar, _winLockButton, x };
			BuildWindowLockTag(y + barH / 2f, barZ);
			SetWindowLock(_bagData != null && _bagData.WinLocked, false);
		}

		private BoardButton _winLockButton;
		private BoardButton[] _winBarParts; // the bar's name part, LOCK, X
		private GameObject _winLockTag;

		/// <summary>The "LOCKED" name tag over the bar's left end, shown while locked and a hand or pointer is on the bar (UpdateWindowLockTag).</summary>
		private void BuildWindowLockTag(float barTop, float barZ)
		{
			float u = _ui, cs = 0.0017f * u;
			_winLockTag = new GameObject("WinLockTag");
			_winLockTag.transform.SetParent(transform, false);
			_winLockTag.transform.localPosition = new Vector3(-OuterX(), barTop + 0.006f * u, barZ - 0.004f / _scale);
			TextMesh tx = MakeText("WinLockTagText", Vector3.zero, cs, TextAnchor.MiddleLeft);
			tx.text = "LOCKED";
			tx.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
			float h = cs * tx.fontSize * 0.1f * 1.2f + 0.010f * u, w = tx.text.Length * cs * 4.5f + 0.016f * u; // as the help plate estimates it
			tx.transform.SetParent(_winLockTag.transform, false);
			tx.transform.localPosition = new Vector3(0.008f * u, h / 2f, 0f);
			List<Vector3> v = new List<Vector3>();
			List<Color> col = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.06f, PlateTop, PlateBottom, true, 0.0016f * u, Seen(_pal.Muted));
			Mesh m = Own(new Mesh());
			ApplyMesh(m, v, col, t);
			GameObject back = MakeMeshObject("WinLockTagBack", _winLockTag.transform, new Vector3(w / 2f, h / 2f, 0.001f), m, _matTooltipVtx);
			back.transform.localRotation = Quaternion.identity;
			_winLockTag.SetActive(false);
		}

		/// <summary>Every frame, before the hover flags are cleared (Update.cs).</summary>
		private void UpdateWindowLockTag()
		{
			if (_winLockTag == null) return;
			bool show = false;
			if (_controlsLocked && _modal == ModalKind.None && _winBarParts != null)
				foreach (BoardButton b in _winBarParts) if (b != null && b.Hover) show = true;
			if (_winLockTag.activeSelf != show) _winLockTag.SetActive(show);
		}
		private MeshFilter _winLockIcon;
		private Mesh _winLockClosed, _winLockOpen;

		/// <summary>A pouch window's LOCK: its bar does not move it (lit while on). Kept for the pouch (bags.json).</summary>
		private void SetWindowLock(bool on, bool save)
		{
			_controlsLocked = on; // StartDrag says "Locked" and does nothing
			if (on) EndAllDrags();
			if (_winLockButton != null) _winLockButton.Lit = on;
			if (_winLockIcon != null) _winLockIcon.sharedMesh = on ? _winLockClosed : _winLockOpen;
			if (!save || _bagData == null) return;
			_bagData.WinLocked = on;
			Bags.Save(); // no message: while locked, the bar shows a LOCKED tag when pointed at (the user, a25)
		}

		// ---------- the speedloader panel (BagDef.AmmoPanel, 1.4.0-a26) ----------
		// A bar on each side of the panel (or window), an arrow on it: the trigger on one opens the AMMO tab's controls on that
		// side (the user's drawing, a26), for the rounds in the bag (Bags.RoundsGroupOf) and a slot of its own (BagData.AmmoSlot).
		// Again on the same bar: closed; on the other: it moves there. Kept per bag (BagData.AmmoSide).

		private readonly BoardButton[] _slBars = new BoardButton[2];   // left, right
		private readonly float[] _slOuter = new float[2];             // where the panel may start on each side: past its bar and all else there (board units, from the middle)
		private readonly MeshFilter[] _slBarIcons = new MeshFilter[2];
		private Mesh _slArrowL, _slArrowR;
		private readonly List<BoardButton> _slButtons = new List<BoardButton>(); // its controls (moved with it)
		private int _slBuiltSide;      // the side its controls were built on
		private float _slW;            // its width (board units)
		private bool _slSlotFailed;    // its slot could not be made: not tried again

		private bool HasSpeedloader { get { return _bagDef != null && _bagDef.AmmoPanel && _bagData != null; } }

		private bool SpeedloaderOpen() { return HasSpeedloader && _ammoRoot != null && _ammoRoot.activeSelf; }

		private bool SpeedloaderOnly { get { return _bagDef != null && _bagDef.AmmoPanelOnly; } }

		/// <summary>The side its speedloader panel is open on (0: closed). Only a speedloader: always open, in the middle.</summary>
		private int AmmoSideNow { get { return SpeedloaderOnly ? 1 : _bagData.AmmoSide; } }

		/// <summary>The outer side of the frames (board units, from the middle).</summary>
		private float BagOuterX() { return _bw / 2f + BagFramePad + BagFrameW; }

		private float BagOuterTop() { return _bh / 2f + BagFramePad + BagFrameW; }

		/// <summary>The outermost side: the frames, or the speedloader bars.</summary>
		private float OuterX() { return BagOuterX() + (HasSpeedloader ? (WinBarGap + WinBarH) * _cs : 0f); }

		private void BuildSpeedloaderBars()
		{
			float bw = WinBarH * _cs, gap = WinBarGap * _cs, z = -0.004f / _scale;
			Color ac = new Color(0.93f, 0.94f, 0.91f, 1f);
			_slArrowL = Own(ArrowMesh(bw * 0.55f, bw * 0.42f, 3, ac));
			_slArrowR = Own(ArrowMesh(bw * 0.55f, bw * 0.42f, 1, ac));
			for (int k = 0; k < 2; k++)
			{
				int side = k == 0 ? -1 : 1;
				float inner, y0, y1;
				SpeedloaderBarSpan(side, out inner, out y0, out y1);
				float h = y1 - y0, cy = (y0 + y1) / 2f;
				_slOuter[k] = Mathf.Max(inner + gap + bw, OutermostOn(side)); // the panel: past the pouch slots too
				BoardButton b = AddButton("", new Vector3(side * (inner + gap + bw / 2f), cy, z), new Vector2(bw, h), () => ToggleSpeedloader(side));
				b.Name = side < 0 ? "SpeedloaderLeft" : "SpeedloaderRight";
				b.Renderer.GetComponent<MeshFilter>().sharedMesh = ButtonMesh(new Vector2(bw, h), true, true);
				_slBars[k] = b;
				_slBarIcons[k] = AttachIcon(b, side < 0 ? _slArrowL : _slArrowR);
				MakeDepthMask(b.Name + "Depth", new Vector3(side * (inner + gap + bw / 2f), cy, 0.004f), new Vector2(bw, h), true); // game UI behind it stays behind (the user, a26)
			}
		}

		/// <summary>
		/// Where a side's bar goes: from the middle to its inner side (inner), and its bottom and top. A bag's panel: beside the
		/// outermost compartment on that side (not a pouch slot), as tall as it (the user, a26 / a27); a window: the whole height.
		/// </summary>
		private void SpeedloaderBarSpan(int side, out float inner, out float y0, out float y1)
		{
			inner = BagOuterX();
			y0 = -BagOuterTop();
			y1 = BagOuterTop();
			if (_isWindow) return;
			float best = OutermostOn(side, false);
			if (best == float.MinValue) return;
			bool first = true;
			for (int i = 0; i < _layout.Sections.Count; i++)
			{
				if (IsPouchSlot(i)) continue;
				float x0, x1, top, bot;
				SectionOuter(i, out x0, out x1, out top, out bot);
				if ((side < 0 ? -x0 : x1) < best - 0.02f * _cs) continue; // not the outermost
				y0 = first ? bot : Mathf.Min(y0, bot);
				y1 = first ? top : Mathf.Max(y1, top);
				first = false;
			}
			inner = best;
		}

		/// <summary>How far the compartments (and pouch slots) reach on a side, frames included (board units from the middle).</summary>
		private float OutermostOn(int side, bool slots = true)
		{
			float best = float.MinValue;
			for (int i = 0; i < _layout.Sections.Count; i++)
			{
				if (!slots && IsPouchSlot(i)) continue;
				float x0, x1, top, bot;
				SectionOuter(i, out x0, out x1, out top, out bot);
				best = Mathf.Max(best, side < 0 ? -x0 : x1);
			}
			return best;
		}

		/// <summary>A compartment's (or pouch slot's) outer sides, its frame included.</summary>
		private void SectionOuter(int i, out float x0, out float x1, out float top, out float bot)
		{
			CellRect s = _layout.Sections[i];
			Vector2 sh = i < _secShift.Length ? _secShift[i] : Vector2.zero;
			float t = BagFramePad + BagFrameW;
			x0 = -_bw / 2f + (s.X + sh.x) * _cs - t;
			x1 = -_bw / 2f + (s.X + sh.x + s.W) * _cs + t;
			top = _bh / 2f - (s.Y + sh.y) * _cs + t;
			bot = _bh / 2f - (s.Y + sh.y + s.H) * _cs - t;
		}

		private void ToggleSpeedloader(int side)
		{
			if (!HasSpeedloader) return;
			_bagData.AmmoSide = _bagData.AmmoSide == side ? 0 : side;
			if (_bagData.AmmoSide != 0) CloseOtherSpeedloaders();
			Bags.Save();
			ApplySpeedloader();
		}

		// One speedloader panel open to a bag's panel and its pouch windows (the user, a41: two were open at once; any number of
		// bags with one may be in it). Opening one closes the other.
		private Board SpeedloaderRoot { get { return _isWindow && _winRoot != null ? _winRoot : this; } }

		private bool SpeedloaderShown { get { return !_closing && HasSpeedloader && _ammoRoot != null && _ammoRoot.activeSelf && AmmoSideNow != 0; } }

		private bool OtherSpeedloaderOpen()
		{
			Board root = SpeedloaderRoot;
			foreach (Board b in All)
				if (b != null && b != this && b.SpeedloaderShown && !b.SpeedloaderOnly && b.SpeedloaderRoot == root) return true;
			return false;
		}

		private void CloseOtherSpeedloaders()
		{
			Board root = SpeedloaderRoot;
			foreach (Board b in new List<Board>(All))
				if (b != null && b != this && b.SpeedloaderShown && !b.SpeedloaderOnly && b.SpeedloaderRoot == root)
				{
					b._bagData.AmmoSide = 0;
					b.ApplySpeedloader();
				}
		}

		/// <summary>Shows the panel on the side kept for the bag (or hides it), the arrows pointing the way it goes.</summary>
		private void ApplySpeedloader()
		{
			int side = AmmoSideNow;
			for (int k = 0; k < 2; k++)
			{
				int s = k == 0 ? -1 : 1;
				bool open = side == s; // open on this side: its arrow points back (closes)
				if (_slBarIcons[k] != null) _slBarIcons[k].sharedMesh = (s < 0) != open ? _slArrowL : _slArrowR;
			}
			if (_dropdownOpen) CloseDropdown();
			if (side == 0)
			{
				if (_ammoRoot != null) _ammoRoot.SetActive(false);
				CloseMini();
				return;
			}
			if (_ammoRoot == null) BuildSpeedloaderPanel(side);
			else if (_slBuiltSide != side) MoveSpeedloaderPanel(side);
			_ammoRoot.SetActive(true);
			_ammoNext = 0f;
			_ammoDirty = true;
		}

		private float SpeedloaderMiddle(int side) { if (SpeedloaderOnly) return 0f; return side * (_slOuter[side < 0 ? 0 : 1] + WinBarGap * _cs + _slW / 2f); }

		private void BuildSpeedloaderPanel(int side)
		{
			_ammoBag = _bagData;
			float top = BagOuterTop(), h = 2f * top;
			_ammoUi = h / 0.56f; // as tall as the panel: the AMMO tab's controls fit in 0.56 of its units
			float u = _ammoUi, pad = 0.014f * u, cw = 0.46f * u, th = MiniRowH * u; // (to a83 0.42: most names were cut)
			_slW = cw + 2f * pad;
			float xc = SpeedloaderMiddle(side);
			_panelBot = -top; // the lists it opens stay above this
			int b0 = _buttons.Count;
			BuildAmmoControls(transform, xc - cw / 2f, xc + cw / 2f, float.NaN, top - pad - th / 2f, -top + pad, -top + pad);
			_slButtons.Clear();
			_slButtons.AddRange(_buttons.GetRange(b0, _buttons.Count - b0));
			Transform ar = _ammoRoot.transform;
			// as a compartment: dark backing, a frame
			// its backing before the slot's screen (MiniPanel.cs FlatFrames; a42: in one queue they came and went, the user)
			// and after the panel's cells, which a window's speedloader can lie over (BuildSectionFrames)
			ToParent(MakeQuad("SpeedloaderBack", new Vector3(xc, 0f, 0.002f), new Vector2(_slW, h), MakeMat(BagBacking, QScreenFx - 2)), ar);
			// the pointers stop at its face, as at the board's (the user, a82: the red laser went through between the buttons)
			GameObject face = MakeQuad("SpeedloaderFace", new Vector3(xc, 0f, 0.0005f), new Vector2(_slW, h), _matScreen);
			face.GetComponent<MeshRenderer>().enabled = false;
			AddPointable(face, BoardPointable.PointKind.Surface, null);
			ToParent(face, ar);
			ToParent(MakeDepthMask("SpeedloaderDepth", new Vector3(xc, 0f, 0.004f), new Vector2(_slW, h), true), ar);
			Material frame = MakeSolidMat(BagFrameColor);
			float t = BagFrameW, fz = 0.001f - BagFrameDepth / 2f, x0 = xc - _slW / 2f, x1 = xc + _slW / 2f;
			ToParent(MakeCube("SpeedloaderFrameT", new Vector3(xc, top - t / 2f, fz), new Vector3(_slW, t, BagFrameDepth), frame), ar);
			ToParent(MakeCube("SpeedloaderFrameB", new Vector3(xc, -top + t / 2f, fz), new Vector3(_slW, t, BagFrameDepth), frame), ar);
			ToParent(MakeCube("SpeedloaderFrameL", new Vector3(x0 + t / 2f, 0f, fz), new Vector3(t, h, BagFrameDepth), frame), ar);
			ToParent(MakeCube("SpeedloaderFrameR", new Vector3(x1 - t / 2f, 0f, fz), new Vector3(t, h, BagFrameDepth), frame), ar);
			_slBuiltSide = side;
			ApplyHints(); // the hints of its buttons (as on the AMMO tab)
			StashBoardPlugin.Detail("Bags: speedloader panel of " + _bagDef.ItemID + " on the " + (side < 0 ? "left" : "right") + " (" + _slButtons.Count + " controls).");
		}

		/// <summary>To the other side: its controls (and where they are touched) and its slot.</summary>
		private void MoveSpeedloaderPanel(int side)
		{
			Vector3 d = new Vector3(SpeedloaderMiddle(side) - SpeedloaderMiddle(_slBuiltSide), 0f, 0f);
			_ammoRoot.transform.localPosition += d;
			foreach (BoardButton b in _slButtons) b.LocalPos += d;
			_slotCenter += d;
			CloseMini(); // made again there (UpdateSpeedloader)
			_slBuiltSide = side;
		}

		/// <summary>Every frame (UpdateBagParts): its slot is there while it is open.</summary>
		private void UpdateSpeedloader()
		{
			bool open = SpeedloaderOpen() && !_closing;
			if (open && _miniBoard == null && !_slSlotFailed)
			{
				CreateSlot();
				if (_miniBoard == null) _slSlotFailed = true;
			}
			else if (!open && _miniBoard != null) CloseMini();
		}
	}
}
