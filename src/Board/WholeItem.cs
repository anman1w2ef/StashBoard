using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// An item on a board is taken as a whole: touching any of its parts (a sliding or folding stock, the bolt, a magazine in it,
	/// an attachment, a foregrip) or anything in its slots (a bag's contents) grabs the whole item, its parts cannot be poked (bolt
	/// releases and the like), and its slots take nothing in and give nothing out. So nothing on it changes while it is stored,
	/// which the stored data would not follow (a telescoping stock pushed past its end, an item put into a stored bag).
	/// Nothing can be put into it either (1.4.0-a81, the user): a magazine or clip into a gun, a round into a magazine, a chamber
	/// or a speedloader, an attachment onto a mount; nor does it go into something held (a stored magazine into a gun that
	/// touches it). See ClosePlugs.
	/// </summary>
	public partial class Board
	{
		// part -> the item shown on a board it belongs to (checked again when used: the item may have left the board since)
		private static readonly Dictionary<FVRInteractiveObject, FVRPhysicalObject> _partOf = new Dictionary<FVRInteractiveObject, FVRPhysicalObject>();
		private static int _partOfPurgeAt = 2000;
		// slots of shown items closed by StashBoard (opened again when the item leaves the board)
		private static readonly Dictionary<FVRQuickBeltSlot, FVRPhysicalObject> _closedSlots = new Dictionary<FVRQuickBeltSlot, FVRPhysicalObject>();

		/// <summary>Note the parts of an item just shown (again after a while: some parts appear a little later), close its slots.</summary>
		private static void RegisterParts(FVRPhysicalObject root)
		{
			if (root == null) return;
			// the item, then what is in its slots (and in theirs), a few levels down
			List<FVRPhysicalObject> level = new List<FVRPhysicalObject> { root };
			for (int depth = 0; depth < 4 && level.Count > 0; depth++)
			{
				List<FVRPhysicalObject> next = new List<FVRPhysicalObject>();
				foreach (FVRPhysicalObject o in level)
				{
					if (o == null) continue;
					if (o != root) _partOf[o] = root;
					foreach (FVRInteractiveObject io in o.GetComponentsInChildren<FVRInteractiveObject>(true))
						if (io != null && io != root) _partOf[io] = root;
					if (o.Slots != null)
						foreach (FVRQuickBeltSlot s in o.Slots)
						{
							if (s == null || !s.IsSelectable) continue;
							s.IsSelectable = false;
							_closedSlots[s] = root;
						}
					foreach (FVRPhysicalObject c in ContentsOf(o)) if (c != null && c != o && c != root) next.Add(c);
				}
				level = next;
			}
			if (_partOf.Count > _partOfPurgeAt) PurgeParts();
		}

		/// <summary>The item left the board: its parts work again, its slots open again.</summary>
		private static void UnregisterParts(FVRPhysicalObject o)
		{
			if (o == null) return;
			List<FVRInteractiveObject> parts = null;
			foreach (KeyValuePair<FVRInteractiveObject, FVRPhysicalObject> kv in _partOf)
				if (kv.Value == o) (parts ?? (parts = new List<FVRInteractiveObject>())).Add(kv.Key);
			if (parts != null) foreach (FVRInteractiveObject k in parts) _partOf.Remove(k);
			List<FVRQuickBeltSlot> slots = null;
			foreach (KeyValuePair<FVRQuickBeltSlot, FVRPhysicalObject> kv in _closedSlots)
				if (kv.Value == o) (slots ?? (slots = new List<FVRQuickBeltSlot>())).Add(kv.Key);
			if (slots != null)
				foreach (FVRQuickBeltSlot s in slots)
				{
					_closedSlots.Remove(s);
					if (s != null) s.IsSelectable = true;
				}
		}

		private static void PurgeParts()
		{
			List<FVRInteractiveObject> dead = new List<FVRInteractiveObject>();
			foreach (KeyValuePair<FVRInteractiveObject, FVRPhysicalObject> kv in _partOf)
				if (kv.Key == null || kv.Value == null || !IsShownAnywhere(kv.Value)) dead.Add(kv.Key);
			foreach (FVRInteractiveObject k in dead) _partOf.Remove(k);
			List<FVRQuickBeltSlot> deadSlots = new List<FVRQuickBeltSlot>();
			foreach (KeyValuePair<FVRQuickBeltSlot, FVRPhysicalObject> kv in _closedSlots)
				if (kv.Key == null || kv.Value == null) deadSlots.Add(kv.Key);
			foreach (FVRQuickBeltSlot k in deadSlots) _closedSlots.Remove(k);
			_partOfPurgeAt = Mathf.Max(2000, _partOf.Count * 2);
		}

		// ---------- nothing goes in ----------

		private static int _noColLayer = -2; // -2: not looked up yet

		/// <summary>
		/// The triggers through which things go together (magazine wells, a magazine's own trigger, mounts, chambers, cylinders ...) go
		/// to the game's NoCol layer, which touches nothing, while the item is on a board; RestoreLayers puts them back. They stay
		/// enabled, so the item measures the same. This way the scripts of mods that hook these triggers see nothing either.
		/// </summary>
		private static void ClosePlugs(Displayed d)
		{
			if (_noColLayer == -2) _noColLayer = LayerMask.NameToLayer("NoCol");
			if (_noColLayer < 0) return;
			List<FVRPhysicalObject> objs = new List<FVRPhysicalObject> { d.Obj };
			try { objs.AddRange(ContentsOf(d.Obj)); }
			catch (Exception) { /* the item alone */ }
			HashSet<Collider> made = new HashSet<Collider>(d.MadeTriggers); // solid ones, triggers only while on the board
			foreach (FVRPhysicalObject o in objs)
			{
				if (o == null) continue;
				o.GetComponentsInChildren<Collider>(true, _bufTrig);
				foreach (Collider c in _bufTrig)
				{
					if (c == null || !c.isTrigger || c.gameObject == d.CardHit || c.gameObject.layer == _noColLayer || made.Contains(c) || !IsPlug(c)) continue;
					d.MovedLayers.Add(new KeyValuePair<GameObject, int>(c.gameObject, c.gameObject.layer));
					c.gameObject.layer = _noColLayer;
				}
				_bufTrig.Clear();
			}
		}

		/// <summary>
		/// A trigger that is not there for the hand: the game's hand only looks for an FVRInteractiveObject on the trigger's own object
		/// (FVRViveHand.TestCollider). Of those that have one, the few that take something in.
		/// </summary>
		private static bool IsPlug(Collider c)
		{
			FVRInteractiveObject io = c.GetComponent<FVRInteractiveObject>();
			if (io == null) return true;
			if (io is FVRPhysicalObject) return false;
			if (io is FVRFireArmChamber || io is RevolverCylinder || io is RevolvingShotgunTrigger || io is FVRFireArmBeltRemovalTrigger
				|| io is FlintlockPowderHornCap || io is FlintlockFlintHolder || io is GirandoniTrigger || io is BAPInteractable) return true;
			return c.CompareTag("FVRFireArmReloadTriggerWell") || c.CompareTag("FVRFireArmClipReloadTriggerWell") || c.CompareTag("FVRFireArmMagazineReloadTrigger");
		}

		/// <summary>
		/// A round or speedloader (o) touches c: true if one of the two is on a board, and the game must not note it. Their own
		/// colliders are what the hand takes them by, so those stay as they are (PlugPatches).
		/// </summary>
		public static bool NoPlug(FVRPhysicalObject o, Collider c)
		{
			if (All.Count == 0) return false;
			if (OnBoard(o)) return true;
			return c != null && OnBoard(c.GetComponent<FVRInteractiveObject>());
		}

		private static bool OnBoard(FVRInteractiveObject io)
		{
			if (io == null) return false;
			FVRPhysicalObject o = io as FVRPhysicalObject;
			return (o != null && !o.IsHeld && IsShownAnywhere(o)) || ShownItemOfPart(io) != null;
		}

		/// <summary>A bag on a board (PlayerBackPack opens its slots by itself when in front of you): kept closed.</summary>
		public static bool KeepBagClosed(FVRPhysicalObject bag)
		{
			return bag != null && All.Count > 0 && IsShownAnywhere(bag);
		}

		/// <summary>The item shown on a board that io is a part of, or null.</summary>
		private static FVRPhysicalObject ShownItemOfPart(FVRInteractiveObject io)
		{
			if (io == null || _partOf.Count == 0) return null;
			FVRPhysicalObject root;
			if (!_partOf.TryGetValue(io, out root)) return null;
			if (root == null || root.IsHeld || !IsShownAnywhere(root)) return null;
			return root;
		}

		/// <summary>
		/// An item shown on a board, or a part of one (an attachment, a fuse or match head on it): it takes no damage there. A round
		/// struck hard would cook off (fire, its brass destroyed), a jerry can or a lit fuse could go off.
		/// </summary>
		public static bool ProtectedOnBoard(Component c)
		{
			if (c == null || All.Count == 0) return false;
			FVRPhysicalObject o = c as FVRPhysicalObject;
			if (o == null) o = c.GetComponentInParent<FVRPhysicalObject>();
			if (o == null) return false;
			if (!o.IsHeld && IsShownAnywhere(o)) return true;
			return ShownItemOfPart(o) != null;
		}

		/// <summary>What the hand gets when it reaches io: for a part of an item on a board, that whole item.</summary>
		public static FVRInteractiveObject WholeItemFor(FVRInteractiveObject io)
		{
			FVRPhysicalObject root = ShownItemOfPart(io);
			return root != null ? root : io;
		}

		/// <summary>
		/// The grab laser's hit (h): on a part of an item on a board (what is in a bag's slots, an attachment), it is moved to that
		/// whole item: the ray's hit on the item's own colliders, so the game takes the whole item (as a hand does, WholeItemFor).
		/// False: no hit on the whole item, the laser takes nothing. Before 1.3.3-a12 the laser took the part itself: an item in a
		/// stored game bag's slot came out while the board still kept it (the user, 2026-12-09).
		/// </summary>
		public static bool GrabLaserWholeItem(FVRViveHand hand, ref RaycastHit h)
		{
			if (h.collider == null || _partOf.Count == 0) return true;
			Rigidbody rb = h.collider.attachedRigidbody;
			FVRInteractiveObject io = rb != null ? rb.GetComponent<FVRInteractiveObject>() : null;
			if (io == null) io = h.collider.GetComponentInParent<FVRInteractiveObject>();
			FVRPhysicalObject root = ShownItemOfPart(io);
			if (root == null || root == io) return true;
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float best = float.MaxValue;
			bool found = false;
			RaycastHit t;
			root.GetComponentsInChildren<Collider>(false, _pointColliders);
			foreach (Collider c in _pointColliders)
			{
				if (c == null || !c.enabled || c.attachedRigidbody == null || c.attachedRigidbody.gameObject != root.gameObject) continue;
				if (c.Raycast(ray, out t, FarReach) && t.distance < best) { h = t; best = t.distance; found = true; }
			}
			_pointColliders.Clear(); // do not keep the item alive through it
			return found;
		}

		/// <summary>A poke (bolt release and the like) on an item on a board, or on one of its parts: not done.</summary>
		public static bool NoPoke(Collider c)
		{
			if (c == null || All.Count == 0) return false;
			FVRInteractiveObject io = c.gameObject.GetComponent<FVRInteractiveObject>();
			if (io == null) return false;
			FVRPhysicalObject po = io as FVRPhysicalObject;
			return ShownItemOfPart(io) != null || (po != null && IsShownAnywhere(po));
		}

		/// <summary>
		/// The hand leaves a part's touch area: if the whole item was chosen through it, forget it (the game only forgets what leaves,
		/// which here is the part, not the item).
		/// </summary>
		public static void PartLeft(FVRViveHand hand, Collider c)
		{
			if (hand == null || c == null || _partOf.Count == 0) return;
			FVRInteractiveObject io = c.gameObject.GetComponent<FVRInteractiveObject>();
			if (io == null) return;
			FVRPhysicalObject root = ShownItemOfPart(io);
			if (root != null && hand.ClosestPossibleInteractable == root) hand.ClosestPossibleInteractable = null;
		}
	}
}
