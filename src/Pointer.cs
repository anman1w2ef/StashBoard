using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Pointing at the board and taking items from it (OPTIONS > UNIVERSAL OPTIONS > POINTER).
	/// - HOLD B / Y (default): on the grid (the items, a set's cells, the side panel's small page and DELETED list) the game's pointer does nothing;
	///   hold the button of the game's grab laser (B / Y; touchpad press in classic controls) and its laser points there instead.
	///   Buttons, handles and windows work with the game's pointer as always.
	/// - ALWAYS: the game's pointer works on the grid too.
	/// Pointed item = its name shows, grip = it comes into the hand. A hand right in front of an item (NearReach) takes it with the
	/// grip and shows its name too; on the grid the pointers give way to it.
	/// </summary>
	public partial class Board
	{
		private const int PointerTab = 6;        // OPTIONS > UNIVERSAL OPTIONS > POINTER
		private const float NearReach = 0.10f;   // meters in front of an item (of the grid where there is none) a hand takes it from
		private const float TouchReach = 0.025f; // meters from a handle's body a hand takes it from (as for grabbing a thing)

		private static bool IsUniTab(int tab)
		{
			return tab == PointerTab || tab == ViseTab || tab == LangTab;
		}

		/// <summary>POINTER = ALWAYS: the game's own pointer works on the board (else only with the grab-laser button).</summary>
		public static bool PointerAlways
		{
			get
			{
				try { return StashBoardPlugin.Store.Data.PointerMode == 1; }
				catch (Exception) { return false; }
			}
		}

		// ---------- OPTIONS > UNIVERSAL OPTIONS > POINTER ----------

		private void BuildPointerTab(float w, float top)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			RowLabel("Pointer", lx, y, HelpX * u);
			bool always = PointerAlways;
			string[] names = { "HOLD B / Y", "ALWAYS" };
			float bw = 0.195f * u;
			for (int k = 0; k < 2; k++)
			{
				int mk = k;
				BoardButton b = DialogButton(names[k], new Vector3((-0.025f + 0.21f * k) * u, y, -0.003f), new Vector2(bw, OptBtnH * u), () =>
				{
					StashBoardPlugin.Store.Data.PointerMode = mk;
					SaveSoon();
					ShowOptions(PointerTab);
				}, false);
				b.Lit = (always ? 1 : 0) == k;
			}
			_optMsg.text = always ? L("All sets. Items: point at them any time.", "全セット共通。アイテムはいつでも指せます。")
				: L("All sets. Items: point at them with B / Y held.", "全セット共通。アイテムは B / Y を押して指します。");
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
				if (b == null || b._modal != ModalKind.None || (b._miniParent != null && b._miniParent._modal != ModalKind.None)) continue;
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
			if (_trashMode && hand.Input.TriggerDown)
			{
				DeleteEntry(e); // TRASH MODE: as with the pointer
				return true;
			}
			if (hand.CurrentInteractable != null) return true;
			if (hand.Input.GripDown && _displayed.ContainsKey(e.Id))
			{
				_retrieveHand = hand;
				_retrieveEntry = e;
			}
			else if ((hand.Input.GripDown || hand.Input.TriggerDown) && _iconEntries.Contains(e.Id)) PressIcon(e, hand);
			return true;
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
			if (_modal != ModalKind.None || (_miniParent != null && _miniParent._modal != ModalKind.None)) return false;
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
				if (!hand.BlueLaser.activeSelf) hand.BlueLaser.SetActive(true);
				if (hand.RedLaser.activeSelf) hand.RedLaser.SetActive(false);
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
	}
}
