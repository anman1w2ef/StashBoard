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
