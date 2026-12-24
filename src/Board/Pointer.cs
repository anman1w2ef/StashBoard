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
	/// Pointing at the board and taking items from it (OPTIONS > GENERAL > POINTER).
	/// - HOLD B / Y (default): on the grid (the items, a set's cells, the side panel's small page and DELETED list) the game's pointer does nothing;
	///   hold the button of the game's grab laser (B / Y; touchpad press in classic controls) and its laser points there instead.
	///   Buttons, handles and windows work with the game's pointer as always.
	/// - ALWAYS: the game's pointer works on the grid too.
	/// Pointed item = its name shows, grip = it comes into the hand. A hand right in front of an item (NearReach) takes it with the
	/// grip and shows its name too; on the grid the pointers give way to it.
	/// </summary>
	public partial class Board
	{
		private const float NearReach = 0.10f;   // meters in front of an item (of the grid where there is none) a hand takes it from
		private const float TouchReach = 0.025f; // meters from a handle's body a hand takes it from (as for grabbing a thing)

		/// <summary>POINTER = ALWAYS: the game's own pointer works on the board (else only with the grab-laser button).</summary>
		public static bool PointerAlways
		{
			get
			{
				try { return StashBoardPlugin.Store.Data.PointerMode == 1; }
				catch (Exception) { return false; }
			}
		}

		// ---------- OPTIONS > GENERAL > POINTER ----------

		private void PointerRow(float y)
		{
			ChoiceRow("Pointer", y, new[] { "HOLD B / Y", "ALWAYS" }, PointerAlways ? 1 : 0, 0, k =>
			{
				StashBoardPlugin.Store.Data.PointerMode = k;
				SaveSoon();
				ShowOptions(GeneralTab);
			});
		}

		// ---------- the hand right in front of the grid ----------

		private static readonly int[] _nearFrame = { -1, -1 };
		private static readonly bool[] _nearHand = new bool[2];

		/// <summary>
		/// Is world point p close in front of this board's grid: within NearReach of the item there (its side toward you), or of the
		/// grid where there is none? e = the item there (null: no item).
		/// </summary>
		private bool AtGrid(Vector3 p, out StashEntry e)
		{
			e = null;
			if (_closing || Page == null || _bw <= 0f || _bh <= 0f) return false;
			Vector3 lp = transform.InverseTransformPoint(p);
			if (lp.x < -_bw / 2f || lp.x > _bw / 2f || lp.y < -_bh / 2f || lp.y > _bh / 2f) return false;
			float s = Mathf.Max(0.001f, _scale);
			float front = 0f;
			StashEntry at = EntryAt(lp);
			if (at != null && _slots.ContainsKey(at.Id))
			{
				Displayed d;
				if (_displayed.TryGetValue(at.Id, out d) && d.Obj != null) front = Mathf.Min(0f, d.FrontZ);
			}
			else at = null;
			if (lp.z < front - NearReach / s || lp.z > 0.03f / s) return false;
			e = at;
			return true;
		}

		/// <summary>The hand is right in front of an open board's grid: taking by hand comes first, its pointers give way.</summary>
		public static bool HandAtGrid(FVRViveHand hand)
		{
			int hi = HandIndex(hand);
			if (hi < 0) return false;
			if (_nearFrame[hi] == Time.frameCount) return _nearHand[hi];
			bool near = false;
			Vector3 p = HandPoint(hand);
			foreach (Board b in All)
			{
				StashEntry e;
				if (b == null || b._modal != ModalKind.None || b.ParentWindowOpen) continue;
				if (b.AtGrid(p, out e) || b.AtDeleted(p) || b.AtAmmoRow(p)) { near = true; break; }
			}
			_nearFrame[hi] = Time.frameCount;
			_nearHand[hi] = near;
			return near;
		}

		/// <summary>
		/// An empty hand right in front of the grid (called before the pointers). In front of an item its name shows and the grip
		/// takes it into the hand, as the pointer's grip does. True while the hand is there (the pointers then do nothing).
		/// </summary>
		private bool TakeByHand(int i, FVRViveHand hand)
		{
			StashEntry e;
			Vector3 p = HandPoint(hand);
			if (!AtGrid(p, out e)) return false;
			if (e == null) return true;
			Vector3 lp = transform.InverseTransformPoint(p);
			SlotHoverBuzz(i, hand, lp);
			_tooltipEntry = e;
			_tooltipLocal = new Vector3(lp.x, lp.y, 0f);
			_tooltipFrame = Time.frameCount;
			if (hand.Input.TriggerDown || hand.Input.GripDown) NoteAct(hand, e.Id);
			if (IsAmmoSlot && _miniParent != null && _miniParent.AmmoBusy && PointerOnButton(hand)) _slotAtButton = Time.frameCount;
			else if (hand.Input.TriggerDown && IsAmmoSlot && _miniParent != null && _miniParent.AmmoBusy && _miniParent._jobPressed != Time.frameCount)
			{
				_miniParent.CancelAmmoJobs(L("Stopped", "止めました"), true); // the hand at the magazine being loaded: as the pointer's X (the user, a40)
				return true;
			}
			if (_trashMode && hand.Input.TriggerDown)
			{
				DeleteEntry(e); // TRASH MODE: as with the pointer
				return true;
			}
			if (hand.CurrentInteractable != null) return true;
			if (hand.Input.TriggerDown && IsSlotPouch(e))
			{
				TogglePouch(e); // a pouch in a bag's pouch slot: its window (BagPanel.cs)
				return true;
			}
			if (hand.Input.GripDown && _displayed.ContainsKey(e.Id))
			{
				_retrieveHand = hand;
				_retrieveEntry = e;
			}
			else if ((hand.Input.GripDown || hand.Input.TriggerDown) && _iconEntries.Contains(e.Id)) PressIcon(e, hand);
			return true;
		}

		private int _slotAtButton = -10; // the speedloader slot: the frame a hand at it pointed at a button

		/// <summary>
		/// The hand's pointer is on a button: its trigger presses that. With the hand at the slot and the pointer on +5 beside it, one
		/// trigger started the loading and stopped it again (the user's recording of a82).
		/// </summary>
		private static bool PointerOnButton(FVRViveHand hand)
		{
			RaycastHit hit;
			BoardPointable part;
			if (!BoardUnderPointer(hand, out hit, out part) || part == null || part.Kind != BoardPointable.PointKind.Button) return false;
			BoardButton b = part.Target as BoardButton;
			return b != null && part.Owner.Usable(b);
		}

		// ---------- the game's pointer and the grab-laser button ----------

		/// <summary>
		/// Is the game's pointer of use at p (else it does nothing and its beam is hidden)? Usable buttons and handles: yes. The grid:
		/// only on an item, with POINTER = ALWAYS, and not with the hand right at a grid (taking by hand comes first). The rest of the
		/// board (margins, empty cells, the panel's and a window's background): no.
		/// </summary>
		private bool PointerWanted(BoardPointable p, FVRViveHand hand)
		{
			if (_closing) return false;
			BoardButton b = p.Target as BoardButton;
			if (p.Kind == BoardPointable.PointKind.Button || p.Kind == BoardPointable.PointKind.Handle)
			{
				if (b == null || !Usable(b)) return false;
				return b.OnGrip == null || (PointerAlways && !HandAtGrid(hand)); // an item of the DELETED list: as on the grid
			}
			if (_modal != ModalKind.None || ParentWindowOpen) return false;
			if (!PointerAlways || HandAtGrid(hand)) return false;
			StashEntry e = null;
			if (p.Kind == BoardPointable.PointKind.Slot) e = p.Target as StashEntry;
			else if (p.Kind == BoardPointable.PointKind.Surface)
			{
				Vector3 hl, hw;
				if (PointerRay(hand, out hl, out hw) && Mathf.Abs(hl.x) <= _bw / 2f && Mathf.Abs(hl.y) <= _bh / 2f) e = EntryAt(hl);
			}
			return e != null && _slots.ContainsKey(e.Id);
		}

		private static readonly int[] _offFrame = { -1, -1 };
		private static readonly bool[] _offHand = new bool[2];

		/// <summary>
		/// The game's always-on pointer does nothing at p now (see PointerWanted), or the hand touches a handle (touching comes
		/// before pointing: a handle in the hand is not to be taken over by the pointer on another one).
		/// </summary>
		public static bool GamePointerOff(FVRViveHand hand, BoardPointable p)
		{
			if (hand == null || p == null || p.Owner == null) return false;
			bool off = HandOnHandle(hand) || !p.Owner.PointerWanted(p, hand);
			int hi = HandIndex(hand);
			if (hi >= 0)
			{
				_offFrame[hi] = Time.frameCount;
				_offHand[hi] = off;
			}
			return off;
		}

		private static readonly int[] _onHandleFrame = { -1, -1 };
		private static readonly bool[] _onHandle = new bool[2];

		/// <summary>The hand touches a handle of an open board (its own, its table's, the vise's), as close as for grabbing.</summary>
		public static bool HandOnHandle(FVRViveHand hand)
		{
			int hi = HandIndex(hand);
			if (hi < 0) return false;
			if (_onHandleFrame[hi] == Time.frameCount) return _onHandle[hi];
			bool on = false;
			Vector3 p = HandPoint(hand);
			foreach (Board b in All)
				if (b != null && !b._closing && b._modal == ModalKind.None && b.TouchedHandle(p) != null) { on = true; break; }
			_onHandleFrame[hi] = Time.frameCount;
			_onHandle[hi] = on;
			return on;
		}

		/// <summary>The handle a hand at world point p touches (as close as for grabbing a thing).</summary>
		private BoardButton TouchedHandle(Vector3 p)
		{
			Vector3 lp = transform.InverseTransformPoint(p);
			float r = TouchReach / Mathf.Max(0.001f, _scale);
			foreach (BoardButton b in _handles)
			{
				if (b.Mode == HandleMode.TableHeight || b.Mode == HandleMode.TableSlide || IsViseMode(b.Mode)) continue;
				if (b.Root == null || b.Renderer == null || !b.Renderer.gameObject.activeInHierarchy) continue;
				Vector3 half = b.Renderer.transform.localScale / 2f + Vector3.one * r;
				Vector3 d = lp - b.Root.localPosition;
				if (Mathf.Abs(d.x) < half.x && Mathf.Abs(d.y) < half.y && Mathf.Abs(d.z) < half.z) return b;
			}
			return TouchedTableControl(p);
		}

		/// <summary>The button of the game's grab laser is held (B / Y; touchpad press in classic controls), the hand empty.</summary>
		private static bool GrabLaserHeld(FVRViveHand hand)
		{
			if (hand == null || hand.CurrentInteractable != null || hand.CurrentHoveredQuickbeltSlot != null) return false;
			return hand.IsInStreamlinedMode ? hand.Input.BYButtonPressed : hand.Input.TouchpadPressed;
		}

		// what the pointing ray hits on a board, once per hand and frame
		private static readonly int[] _rayFrame = { -1, -1 };
		private static readonly bool[] _rayOk = new bool[2];
		private static readonly RaycastHit[] _rayHit = new RaycastHit[2];
		private static readonly BoardPointable[] _rayPart = new BoardPointable[2];

		/// <summary>The pointing ray (the game's pointer ray, up to the board's reach) is on a part of an open board first.</summary>
		private static bool BoardUnderPointer(FVRViveHand hand, out RaycastHit hit, out BoardPointable part)
		{
			hit = default(RaycastHit);
			part = null;
			int hi = HandIndex(hand);
			if (hi < 0) return false;
			if (_rayFrame[hi] != Time.frameCount)
			{
				_rayFrame[hi] = Time.frameCount;
				_rayOk[hi] = false;
				_rayPart[hi] = null;
				RaycastHit h;
				Vector3 origin = hand.Input.OneEuroPointingPos;
				Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
				if (Physics.Raycast(origin, dir, out h, FarReach, hand.PointingLayerMask, QueryTriggerInteraction.Collide) && h.collider != null)
				{
					BoardPointable p = h.collider.GetComponent<BoardPointable>();
					if (p != null && p.Owner != null && !p.Owner._closing)
					{
						_rayOk[hi] = true;
						_rayHit[hi] = h;
						_rayPart[hi] = p;
					}
				}
			}
			hit = _rayHit[hi];
			part = _rayPart[hi];
			return _rayOk[hi];
		}

		/// <summary>
		/// The game's grab laser (its cast already made, hit = what it found): where it ends on the board. Right in front of a grid
		/// it takes nothing (taking by hand comes first). Otherwise, if a part of the board is in front of what it found (or it found
		/// nothing), it ends there: on an item it is blue and takes it as the game's own, on the board's face it is red.
		/// Returns whether the laser has a hit; grabHit is the hit to use when true.
		/// </summary>
		public static bool GrabLaserOnBoard(FVRViveHand hand, bool hit, RaycastHit current, out RaycastHit grabHit)
		{
			grabHit = current;
			if (HandAtGrid(hand)) return false;
			RaycastHit bh;
			BoardPointable part;
			bool board = BoardUnderPointer(hand, out bh, out part);
			RaycastHit use;
			BoardPointable usePart;
			if (hit && (!board || current.distance <= bh.distance + 0.002f))
			{
				// what the game found is in front (or no board there): as the game; it may be the board itself (its layer is in the
				// grab laser's layers), whose face lies in front of thin items
				use = current;
				usePart = current.collider != null ? current.collider.GetComponent<BoardPointable>() : null;
			}
			else if (board)
			{
				use = bh;
				usePart = part;
			}
			else return false;
			// on an item's card or cell: its own collider, so the laser is blue and the game takes it
			RaycastHit ih;
			if (usePart != null && usePart.Owner != null && usePart.Owner.ItemUnderPointer(usePart, hand, use, out ih)) use = ih;
			grabHit = use;
			return true;
		}

		private static readonly List<Collider> _pointColliders = new List<Collider>();

		/// <summary>The item at the pointer's hit on a card or cell (h): the ray's hit on that item's own colliders.</summary>
		private bool ItemUnderPointer(BoardPointable part, FVRViveHand hand, RaycastHit h, out RaycastHit itemHit)
		{
			itemHit = h;
			if (_closing || _modal != ModalKind.None) return false;
			StashEntry e = null;
			if (part.Kind == BoardPointable.PointKind.Slot) e = part.Target as StashEntry;
			else if (part.Kind == BoardPointable.PointKind.Surface)
			{
				Vector3 lp = transform.InverseTransformPoint(h.point);
				if (Mathf.Abs(lp.x) <= _bw / 2f && Mathf.Abs(lp.y) <= _bh / 2f) e = EntryAt(lp);
			}
			Displayed d;
			if (e == null || !_displayed.TryGetValue(e.Id, out d) || d.Obj == null) return false;
			if (h.collider != null && h.collider.attachedRigidbody != null && h.collider.attachedRigidbody.gameObject == d.Obj.gameObject) return false; // already
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float best = float.MaxValue;
			bool found = false;
			RaycastHit t;
			if (d.CardHit != null)
			{
				Collider cc = d.CardHit.GetComponent<Collider>();
				if (cc != null && cc.Raycast(ray, out t, FarReach)) { itemHit = t; best = t.distance; found = true; }
			}
			d.Obj.GetComponentsInChildren<Collider>(false, _pointColliders); // a list kept between frames: no new array each frame
			foreach (Collider c in _pointColliders)
			{
				if (c == null || !c.enabled || c.attachedRigidbody == null || c.attachedRigidbody.gameObject != d.Obj.gameObject) continue;
				if (c.Raycast(ray, out t, FarReach) && t.distance < best) { itemHit = t; best = t.distance; found = true; }
			}
			_pointColliders.Clear(); // do not keep the item alive through it
			return found;
		}

		private static bool _pointerFailLogged;

		/// <summary>
		/// After the game's update of a hand (Harmony postfix). The game's pointer on the grid while not used there: its beam is
		/// hidden (BoardPointable.OnPoint did nothing). The grab laser's button held (the game's pointer is off then): what its laser
		/// is on gets pointed at, so an item's name shows and the board's buttons still work. An item lying in front of the board is
		/// left to the game's grab laser. Right in front of a grid the grab laser is hidden (taking by hand comes first).
		/// </summary>
		public static void AfterHandUpdate(FVRViveHand hand)
		{
			if (All.Count == 0 || hand == null) return;
			int hi = HandIndex(hand);
			if (hi < 0) return;
			BoardPointable cp = hand.CurrentPointable as BoardPointable;
			if (cp != null && hand.PointingLaser != null && hand.PointingLaser.gameObject.activeSelf
				&& (_offFrame[hi] == Time.frameCount ? _offHand[hi] : GamePointerOff(hand, cp)))
				hand.PointingLaser.gameObject.SetActive(false);
			if (!GrabLaserHeld(hand)) return;
			if (HandAtGrid(hand))
			{
				if (hand.GrabLaser != null && hand.GrabLaser.gameObject.activeSelf) hand.GrabLaser.gameObject.SetActive(false);
				return;
			}
			if (HandOnHandle(hand)) return; // a handle in the hand comes first
			RaycastHit hit;
			BoardPointable p;
			if (!BoardUnderPointer(hand, out hit, out p)) return;
			Vector3 origin = hand.Input.OneEuroPointingPos;
			Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
			RaycastHit g;
			if (Physics.Raycast(origin, dir, out g, Mathf.Min(3f, hit.distance), hand.GrabLaserMask, QueryTriggerInteraction.Collide)
				&& g.distance < hit.distance - 0.005f && LooseItem(g.collider)) return;
			// on something it can use (an item, a button, a handle): the game's laser is blue, as on an item it can take
			if (p.Owner.OnPointed(p, hand) && hand.BlueLaser != null && hand.RedLaser != null)
			{
				BlueLaser(hand);
				_blueFrame[hi] = Time.frameCount;
				_blueHand[hi] = hand;
			}
		}

		private static void BlueLaser(FVRViveHand hand)
		{
			if (!hand.BlueLaser.activeSelf) hand.BlueLaser.SetActive(true);
			if (hand.RedLaser.activeSelf) hand.RedLaser.SetActive(false);
		}

		// The hands whose grab laser was made blue this frame (AfterHandUpdate). Another mod may set its color again after the
		// hand's update: OpenScripts2 (2.13.2) hooks FVRViveHand.Update and, after the game's update and ours, makes it red on
		// anything but its own parts (the user, a55: red on the board's buttons and items).
		private static readonly int[] _blueFrame = { -1, -1 };
		private static readonly FVRViveHand[] _blueHand = new FVRViveHand[2];
		private static int _blueKeptFrame = -1;

		/// <summary>Once a frame, after every Update (from any board's LateUpdate): the grab lasers made blue this frame stay blue.</summary>
		private static void KeepBlueLasers()
		{
			int f = Time.frameCount;
			if (_blueKeptFrame == f) return;
			_blueKeptFrame = f;
			for (int i = 0; i < 2; i++)
			{
				FVRViveHand h = _blueHand[i];
				if (_blueFrame[i] != f || h == null || h.BlueLaser == null || h.RedLaser == null) continue;
				if (h.GrabLaser == null || !h.GrabLaser.gameObject.activeSelf) continue;
				BlueLaser(h);
			}
		}

		public static void PointerFailed(Exception ex)
		{
			if (_pointerFailLogged) return;
			_pointerFailLogged = true;
			StashBoardPlugin.Log.LogError("Board pointer failed (logged once): " + ex);
		}

		/// <summary>An item the game's grab laser would take (lying in the world, not shown on a board).</summary>
		private static bool LooseItem(Collider c)
		{
			if (c == null || c.attachedRigidbody == null) return false;
			FVRPhysicalObject o = c.attachedRigidbody.GetComponent<FVRPhysicalObject>();
			if (o == null || o.IsHeld || IsShownItemAnywhere(c)) return false;
			try { return o.IsDistantGrabbable(); }
			catch (Exception) { return false; }
		}

		// ---------- pointer setup ----------

		/// <summary>While a board is open, the game's pointer reaches LaserMaxDistance (the scene's own reach comes back when the last board closes, RestorePointerReach).</summary>
		private static void ExtendPointerReach()
		{
			try
			{
				FVRSceneSettings ss = GM.CurrentSceneSettings;
				if (ss == null) return;
				if (_reachScene != ss)
				{
					_reachScene = ss;
					_reachOrig = ss.MaxPointingDistance;
				}
				if (ss.MaxPointingDistance < LaserMaxDistance)
				{
					StashBoardPlugin.Detail("Pointer reach " + _reachOrig.ToString("0.0") + " m -> " + LaserMaxDistance + " m while the board is open.");
					ss.MaxPointingDistance = LaserMaxDistance;
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not extend the pointer's reach: " + ex.Message); }
		}

		private static void RestorePointerReach()
		{
			try
			{
				if (_reachScene != null && _reachOrig >= 0f && GM.CurrentSceneSettings == _reachScene) _reachScene.MaxPointingDistance = _reachOrig;
			}
			catch (Exception) { }
			_reachScene = null;
			_reachOrig = -1f;
		}

		/// <summary>
		/// Layers the player's movement uses (standing on, stepping up, being blocked, teleporting). Its casts also hit
		/// trigger colliders, so nothing of the board may be on these layers, or the player climbs onto the board and table.
		/// </summary>
		private static int MovementLayers()
		{
			int m = 0;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				if (mm != null) m = mm.LM_TeleCast.value | mm.LM_PointSearch.value;
			}
			catch (Exception) { }
			int env = LayerMask.NameToLayer("Environment");
			if (env >= 0) m |= 1 << env;
			return m;
		}

		/// <summary>Pick a layer that the game's UI pointer raycasts against (same layer as the item spawner's buttons).</summary>
		private void ChoosePointLayer()
		{
			_pointLayer = -1;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				if (mm == null || mm.Hands == null || mm.Hands.Length == 0 || mm.Hands[0] == null)
				{
					StashBoardPlugin.Log.LogWarning("The game's pointer is not ready (no hands found); the board can only be used by touch.");
					return;
				}
				int mask = mm.Hands[0].PointingLayerMask.value;
				int move = MovementLayers();
				int best = -1;
				int bestScore = -1;
				List<string> all = new List<string>();
				for (int i = 0; i < 32; i++)
				{
					if ((mask & (1 << i)) == 0) continue;
					string n = LayerMask.LayerToName(i) ?? "";
					bool moves = (move & (1 << i)) != 0;
					all.Add(i + ":" + n + (moves ? " (movement)" : ""));
					if (moves) continue; // the player would stand on the board
					string l = n.ToLowerInvariant();
					// Interactable first (the hand only reacts to interactive objects there), then UI-like layers; Default and AI bodies last
					int score = 2;
					if (i == 0 || l == "default") score = 0;
					if (l.Contains("agent") || l.Contains("sosig")) score = 1;
					if (l.Contains("interact")) score = 3;
					if (l.Contains("point")) score += 4;
					if (l.Contains("ui")) score += 3;
					if (score > bestScore) { bestScore = score; best = i; }
				}
				StashBoardPlugin.Detail("Game pointer layers: " + string.Join(", ", all.ToArray()) + "; player movement layers 0x" + move.ToString("X8")
					+ ", casts hit triggers: " + Physics.queriesHitTriggers + ".");
				_pointLayer = best;
				if (best >= 0) StashBoardPlugin.Detail("Using the game's pointer on layer " + best + " (" + LayerMask.LayerToName(best) + ")");
				else StashBoardPlugin.Log.LogWarning("The game's pointer has no layer that player movement ignores; the board can only be used by touch.");
			}
			catch (Exception ex)
			{
				_pointLayer = -1;
				StashBoardPlugin.Log.LogWarning("Could not set up the game's pointer; the board can only be used by touch: " + ex.Message);
			}
		}

		private void AddPointable(GameObject go, BoardPointable.PointKind kind, object target)
		{
			AddPointable(go, kind, target, new Vector3(1f, 1f, 0.02f / Mathf.Max(0.001f, go.transform.lossyScale.z)));
		}

		/// <summary>size = collider size in the object's local units.</summary>
		private void AddPointable(GameObject go, BoardPointable.PointKind kind, object target, Vector3 size)
		{
			if (_pointLayer < 0) return;
			go.layer = _pointLayer;
			BoxCollider bc = go.AddComponent<BoxCollider>();
			bc.isTrigger = true;
			bc.size = size;
			BoardPointable p = go.AddComponent<BoardPointable>();
			p.Owner = this;
			p.Kind = kind;
			p.Target = target;
			p.MaxPointingRange = LaserMaxDistance;
		}

		// ---------- game pointer callbacks (called from the hands' Update) ----------

		/// <summary>
		/// The pointer is on a part of this board (the game's pointer, or the board's own with the grab-laser button held).
		/// True if it points at something (an item, a usable button or handle): its beam shows lit.
		/// </summary>
		public bool OnPointed(BoardPointable p, FVRViveHand hand)
		{
			if (_closing || p == null || hand == null) return false;
			int hi = HandIndex(hand);
			Vector3 hitWorld;
			Vector3 hitLocal;
			bool hit = PointerRay(hand, out hitLocal, out hitWorld);
			BoardButton b = p.Target as BoardButton;

			// A window is open: only its own buttons
			if (_modal != ModalKind.None)
			{
				if (b != null && Usable(b))
				{
					b.Hover = true;
					HoverBuzz(hi, hand, b);
					Vector3 pl;
					if (_modal == ModalKind.Options && b.Renderer != null && PointerOnPlane(hand, b.Renderer.transform.position, out pl)) b.PointedAt = pl;
					if (b.OnSlide != null)
					{
						// where the pointer meets the slider's own plane (the window is in front of the board: its plane would be off)
						Vector3 sl;
						if (hand.Input.TriggerPressed && b.Renderer != null && PointerOnPlane(hand, b.Renderer.transform.position, out sl)) Slide(b, sl, hand);
					}
					else if (hand.Input.TriggerDown) Press(b, hand);
					return true;
				}
				return false;
			}

			bool onGrid = p.Kind == BoardPointable.PointKind.Slot || p.Kind == BoardPointable.PointKind.Surface;
			if (onGrid && hit) SlotHoverBuzz(hi, hand, hitLocal);
			StashEntry pointed = p.Kind == BoardPointable.PointKind.Slot ? p.Target as StashEntry : (onGrid && hit ? EntryAt(hitLocal) : null);
			bool on = false;
			if (pointed != null && _slots.ContainsKey(pointed.Id))
			{
				on = true;
				_tooltipEntry = pointed;
				_tooltipLocal = hit ? hitLocal : _tooltipLocal;
				_tooltipFrame = Time.frameCount;
				if (hand.Input.TriggerDown || hand.Input.GripDown) NoteAct(hand, pointed.Id);
				if (hand.Input.TriggerDown && IsAmmoSlot && _miniParent != null && _miniParent.AmmoBusy)
				{
					// a bag's speedloader slot while it loads / unloads: the X there stops it (the user, a38)
					_miniParent.CancelAmmoJobs(L("Stopped", "止めました"), true);
					return true;
				}
				if (_trashMode && hand.Input.TriggerDown)
				{
					DeleteEntry(pointed);
					return true;
				}
				if (hand.Input.TriggerDown && IsSlotPouch(pointed))
				{
					TogglePouch(pointed); // a pouch in a bag's pouch slot: its window (BagPanel.cs)
					return true;
				}
				// Grip while the name window shows: take the item out into this hand
				if (hand.Input.GripDown && _displayed.ContainsKey(pointed.Id))
				{
					_retrieveHand = hand;
					_retrieveEntry = pointed;
				}
				// An icon: load the item now, or bring it from the other board (trigger or grip; with the grip it comes into the hand)
				else if ((hand.Input.GripDown || hand.Input.TriggerDown) && _iconEntries.Contains(pointed.Id)) PressIcon(pointed, hand);
			}

			if (_dragHand >= 0 || b == null || !Usable(b)) return on;
			b.Hover = true;
			HoverBuzz(hi, hand, b);
			if (b.IsHandle)
			{
				if (hand.Input.GripDown && hi >= 0) StartDrag(hi, hand, true, hitWorld, b);
				else if (b.Mode == HandleMode.WindowMove && hand.Input.TriggerDown && hi >= 0)
				{
					StartDrag(hi, hand, true, hitWorld, b); // a pouch window's bar: the trigger too
					_dragByTrigger = _dragHand == hi;
				}
			}
			else if (b.OnGrip != null && hand.Input.GripDown) Grip(b, hand);
			else if (b.Mode == HandleMode.BagMove && hand.Input.TriggerDown && hi >= 0 && _bagGrabs.Contains(b))
			{
				StartDrag(hi, hand, true, hitWorld, b); // a bag's grab point: the bag moves in the panel's plane while the trigger is held
				_dragByTrigger = _dragHand == hi;
			}
			else if (b.OnTake != null && hand.Input.GripDown && TakePointed(hand)) Take(b, hand, false);
			else if (hand.Input.TriggerDown)
			{
				Press(b, hand);
			}
			return true;
		}

		public void OnPointEnded(BoardPointable p, FVRViveHand hand)
		{
			// Nothing to do: hover and the name window fade out by themselves when no longer pointed at.
		}

		private static int HandIndex(FVRViveHand hand)
		{
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return -1;
			for (int i = 0; i < mm.Hands.Length && i < 2; i++) if (mm.Hands[i] == hand) return i;
			return -1;
		}

		/// <summary>The same pointing ray the game's UI pointer uses, hit against the board plane.</summary>
		private bool PointerRay(FVRViveHand hand, out Vector3 hitLocal, out Vector3 hitWorld)
		{
			Vector3 origin = hand.Input.OneEuroPointingPos;
			Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
			hitLocal = Vector3.zero;
			hitWorld = Vector3.zero;
			Plane plane = new Plane(transform.forward, transform.position);
			Ray ray = new Ray(origin, dir);
			float enter;
			if (!plane.Raycast(ray, out enter) || enter <= 0f || enter > LaserMaxDistance * 2f) return false;
			hitWorld = ray.GetPoint(enter);
			hitLocal = transform.InverseTransformPoint(hitWorld);
			hitLocal.z = 0f;
			return true;
		}

		/// <summary>Where the pointer meets the plane parallel to the board through world point at (board local).</summary>
		private bool PointerOnPlane(FVRViveHand hand, Vector3 at, out Vector3 local)
		{
			local = Vector3.zero;
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float enter;
			if (!new Plane(transform.forward, at).Raycast(ray, out enter) || enter <= 0f || enter > LaserMaxDistance * 2f) return false;
			local = transform.InverseTransformPoint(ray.GetPoint(enter));
			return true;
		}

		/// <summary>Press once per frame even if both the pointer and a touching hand report it.</summary>
		private void Press(BoardButton b, FVRViveHand hand)
		{
			if (b.LastPressFrame == Time.frameCount) return;
			b.LastPressFrame = Time.frameCount;
			NoteAct(hand, null);
			if (_slideRow != null) CommitSlide(); // let go just now: before the button chooses another set
			TouchWindow();
			if (_dropdownOpen && b.Layer == 0 && b != (_ddAnchor ?? _groupButton)) CloseDropdown();
			try { b.OnPress(); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Button " + b.Name + " failed: " + ex); }
		}

		/// <summary>A slider's track, the trigger held at lp (board local): the value there (once per frame, as Press). Each new value buzzes very lightly.</summary>
		private void Slide(BoardButton b, Vector3 lp, FVRViveHand hand)
		{
			if (b.LastPressFrame == Time.frameCount) return;
			b.LastPressFrame = Time.frameCount;
			TouchWindow();
			float f = Mathf.Clamp01((lp.x - (b.LocalPos.x - b.Size.x / 2f)) / Mathf.Max(0.0001f, b.Size.x));
			_slidNew = false;
			try { b.OnSlide(f); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Slider " + b.Name + " failed: " + ex); }
			if (!_slidNew || Time.unscaledTime - _slidBuzzAt < 0.04f) return; // moved fast: single ticks, not one long buzz
			_slidBuzzAt = Time.unscaledTime;
			Buzz(hand, 3);
		}

		/// <summary>Grip on a button that stands for an item (once per frame, as Press), with an empty hand.</summary>
		private void Grip(BoardButton b, FVRViveHand hand)
		{
			if (b.LastPressFrame == Time.frameCount || hand.CurrentInteractable != null) return;
			b.LastPressFrame = Time.frameCount;
			NoteAct(hand, null);
			try { b.OnGrip(hand); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Grip on " + b.Name + " failed: " + ex); }
		}

		/// <summary>
		/// A kind of round in the AMMO list can be taken by pointing: as items, only with the grab laser's button held (POINTER =
		/// ALWAYS: any time). The pointer itself always works there (trigger chooses the kind).
		/// </summary>
		private static bool TakePointed(FVRViveHand hand)
		{
			return PointerAlways || GrabLaserHeld(hand);
		}

		/// <summary>Grip (a handful) or B / Y (one) on a kind of round in the AMMO list, with an empty hand.</summary>
		private void Take(BoardButton b, FVRViveHand hand, bool one)
		{
			if (b.LastPressFrame == Time.frameCount || hand.CurrentInteractable != null) return;
			b.LastPressFrame = Time.frameCount;
			NoteAct(hand, null);
			try { b.OnTake(hand, one); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Taking rounds failed: " + ex); }
		}
	}
}
