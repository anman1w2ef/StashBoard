using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// A bag item in the scene (1.4.0, beta; which items are bags: Bags.cs). Added to the item the first time it is held, or
	/// when the game gives it its saved flags or toggles its harness (BagPatches). It does what the player does with the bag:
	/// - Holding it: B / Y (Standard: touchpad up) opens or closes its panel; A / X (Standard: touchpad down) locks it: it is let
	///   go and fixed in the air where it is (the panel opens if it was closed). A / X on a locked bag in the hand unlocks it.
	///   Grabbing a locked bag and letting go keeps it locked: it is fixed again where it was let go (1.3.3-a5; before, grabbing
	///   ended it).
	/// - Fixed in the air: kinematic, and it stays where it is. A harnessed bag stays in its quickbelt slot all the while (the
	///   slot's CurObject is the bag: nothing else goes in it); the slot does not move it with the player (BagPatches:
	///   MoveContents), and its colliders stay on Default so a hand can reach it (the game puts items in a slot on NoCol).
	/// - The panel closes when the bag goes back into a slot (harness, or put into one), when it is stored on a board or in a
	///   bag, and when it is farther from the player than the Auto-return distance. Closing the panel (also with B / Y) unlocks the bag: it falls, or a
	///   harnessed one goes back to its slot (1.3.3-a6).
	/// - Bags can be harnessed, never spawn locked: what a bag holds belongs to that one item (its guid).
	/// - The item's own quickbelt slots (a bag made by the game or a mod) are not used: no hand reaches them (BagPatches:
	///   IsPointInsideMe), and what was in them comes out when the item is first seen as a bag. Its panel holds what it holds.
	/// - The panel's grab points (BagPanel.cs): the hand that grips there (or with the grab laser) holds the bag by that point (TakeInto).
	/// Game side: a harnessed item goes back into its slot when let go (FVRPhysicalObject.EndInteraction ends with
	/// SetQuickBeltSlot(m_quickbeltSlot)); FU moves an item toward its slot with velocities, which a kinematic body ignores.
	/// See docs/dev/game-notes.md (quickbelt) and docs/dev/bags.md.
	/// </summary>
	public class BagItem : MonoBehaviour
	{

		public FVRPhysicalObject Obj;
		public BagDef Def;
		internal Board Panel;                   // its open panel (null: closed)
		public bool Floating { get; private set; } // fixed in the air now (not held)
		public bool Locked { get; private set; }   // fixed in the air whenever not held: grabbing and letting go keep it (1.3.3-a5)
		private Vector3 _floatPos;
		private Quaternion _floatRot;
		internal Guid CopyGuid;                 // spawned from a loadout with its contents: the guid it got (BagCopy.cs)
		private bool _claimed;                  // its panel was opened: it owns its guid's contents
		private bool _errorLogged;

		private static readonly List<BagItem> _all = new List<BagItem>();
		private static readonly List<BagItem> _floating = new List<BagItem>();
		private static readonly HashSet<string> _logged = new HashSet<string>();

		// ---------- finding bags ----------

		/// <summary>The item's BagItem, added the first time; null if the item is not a bag.</summary>
		public static BagItem Of(FVRPhysicalObject o)
		{
			if (o == null || !Bags.Any) return null;
			BagItem b = o.GetComponent<BagItem>();
			if (b != null) return b;
			BagDef d = Bags.DefOf(o);
			if (d == null) return null;
			b = o.gameObject.AddComponent<BagItem>();
			b.Init(o, d);
			return b;
		}

		/// <summary>The item is a bag fixed in the air.</summary>
		public static bool IsFloating(FVRPhysicalObject o)
		{
			if (o == null || _floating.Count == 0) return false;
			foreach (BagItem b in _floating) if (b != null && b.Obj == o) return true;
			return false;
		}

		/// <summary>Every frame (the plugin): a bag in a hand gets its BagItem.</summary>
		internal static void Tick()
		{
			if (!Bags.Any) return;
			if (Bags.PanelSizeChangedAt >= 0f && Time.unscaledTime - Bags.PanelSizeChangedAt > 0.4f)
			{
				// the panel size was changed (OPTIONS > GENERAL > BAGS): open panels again at the new size, when the bar has rested a moment
				// (each opening spawns what the bag holds)
				Bags.PanelSizeChangedAt = -1f;
				foreach (BagItem b in _all.ToArray())
					if (b != null && b.Panel != null && b.Panel.IsOpen) b.ReopenPanel();
			}
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return;
			foreach (FVRViveHand h in mm.Hands)
			{
				if (h == null || h.CurrentInteractable == null) continue;
				FVRPhysicalObject o = h.CurrentInteractable as FVRPhysicalObject;
				if (o != null && o.GetComponent<BagItem>() == null) Of(o);
			}
		}

		private void Init(FVRPhysicalObject o, BagDef d)
		{
			Obj = o;
			Def = d;
			bool spawnLockable = o.SpawnLockable, harnessable = o.Harnessable;
			o.SpawnLockable = false;
			o.Harnessable = true;
			if (o.m_isSpawnLock)
			{
				o.m_isSpawnLock = false; // spawn locked before it was known as a bag: harnessed instead
				o.m_isHardnessed = true;
			}
			int dropped = d.KeepOwnSlots ? 0 : EmptyOwnSlots(o);
			_all.Add(this);
			if (dropped > 0) StashBoardPlugin.Log.LogWarning("Bags: " + d.ItemID + " had " + dropped + " item(s) in its own quickbelt slots; they were taken out (a StashBoard bag's own slots are not used).");
			if (_logged.Add(d.ItemID))
				StashBoardPlugin.Log.LogInfo("Bags: first " + d.ItemID + " seen: " + o.GetType().Name + ", " + (o.Slots != null ? o.Slots.Length : 0) + " slot(s) of its own"
					+ ", spawn lockable " + spawnLockable + ", harnessable " + harnessable + " (now: harnessable, not spawn lockable).");
		}

		// ---------- spawning ----------

		private const float PushOutSpeed = 1f; // meters per second

		/// <summary>
		/// A bag was made (BagSpawnPatch, its Awake). An item's own point goes to the item spawner's pad, and a bag's is where it hangs
		/// in the harness: the rest of a big bag (0.6 m of Large bag 2) was inside the desk, and the game's physics threw it out (the
		/// user, a88). At a pad it is lifted onto it; and whatever a bag is stuck in pushes it out slowly.
		/// </summary>
		internal static void Made(FVRPhysicalObject o)
		{
			if (Bags.DefOf(o) == null) return;
			Rigidbody rb = o.GetComponent<Rigidbody>();
			if (rb != null) rb.maxDepenetrationVelocity = PushOutSpeed;
			Vector3 p = o.transform.position;
			foreach (ItemSpawnerV2 s in FindObjectsOfType<ItemSpawnerV2>())
			{
				List<Transform> pads = new List<Transform> { s.SpawnPoint_Large, s.SpawnPoint_Huge };
				if (s.SpawnPoints_Small != null) pads.AddRange(s.SpawnPoints_Small);
				foreach (Transform t in pads)
				{
					if (t == null || (t.position - p).sqrMagnitude > 0.22f * 0.22f) continue; // (the game itself adds 0.2 m)
					float bottom = float.MaxValue;
					foreach (Renderer r in o.GetComponentsInChildren<Renderer>()) if (r.enabled) bottom = Mathf.Min(bottom, r.bounds.min.y);
					float lift = t.position.y + 0.02f - bottom;
					if (bottom == float.MaxValue || lift <= 0f || lift > 2f) return;
					o.transform.position = p + Vector3.up * lift;
					StashBoardPlugin.Detail("Bags: " + (o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name) + " put on the spawner's pad (" + (lift * 100f).ToString("0") + " cm up).");
					return;
				}
			}
		}

		// ---------- the item's own quickbelt slots ----------

		private static readonly Dictionary<int, bool> _slotOfBag = new Dictionary<int, bool>();

		/// <summary>
		/// BagPatches (FVRQuickBeltSlot.IsPointInsideMe): a slot of a bag's own (a bag item made by a mod or the game with slots
		/// in it) is never reached by a hand: what the bag holds is its panel's. The answer is kept per slot.
		/// </summary>
		internal static bool IsBagSlot(FVRQuickBeltSlot slot)
		{
			if (slot == null || slot.IsPlayer) return false;
			int id = slot.GetInstanceID();
			bool v;
			if (_slotOfBag.TryGetValue(id, out v)) return v;
			FVRPhysicalObject a = slot.GetAffixedTo();
			if (a == null) return false; // not set yet (the item's Awake): asked again later
			BagDef def = Bags.DefOf(a);
			v = def != null && !def.KeepOwnSlots; // KeepOwnSlots (a36): the bag's own slots work as without StashBoard
			_slotOfBag[id] = v;
			return v;
		}

		/// <summary>
		/// Every frame: the bag is in a hand or its panel is open, and not on a board: what is in its own slots (turned off, no
		/// KeepOwnSlots) comes out. A bag loaded from a page, a scene or the Vault gets its slots filled after it is made (the
		/// game's SpawnVaultFileRoutine: ConfigureFromFlagDic, then the items into the slots), so EmptyOwnSlots in Init finds
		/// them empty and they stayed where no hand reached them (the user, a36). On a board they stay (the page keeps them).
		/// </summary>
		private void DropFromOwnSlots()
		{
			if (Def.KeepOwnSlots || Obj.Slots == null || Obj.Slots.Length == 0) return;
			if (!Obj.IsHeld && (Panel == null || !Panel.IsOpen)) return;
			bool any = false;
			foreach (FVRQuickBeltSlot s in Obj.Slots) if (s != null && s.CurObject != null) { any = true; break; }
			if (!any || Board.IsShownAnywhere(Obj)) return;
			int n = EmptyOwnSlots(Obj);
			if (n > 0) StashBoardPlugin.Log.LogWarning("Bags: " + Def.ItemID + " had " + n + " item(s) in its own quickbelt slots; they were taken out (a StashBoard bag's own slots are not used; KeepOwnSlots keeps them).");
		}

		/// <summary>Items in the bag's own slots come out (they fall); how many.</summary>
		private static int EmptyOwnSlots(FVRPhysicalObject o)
		{
			if (o.Slots == null) return 0;
			int n = 0;
			foreach (FVRQuickBeltSlot s in o.Slots)
			{
				if (s == null || s.CurObject == null) continue;
				FVRPhysicalObject item = s.CurObject;
				item.SetQuickBeltSlot(null);
				n++;
			}
			return n;
		}

		private void OnDestroy()
		{
			_all.Remove(this);
			_floating.Remove(this);
			ClosePanel();
			SetPassThrough(false);
		}

		// ---------- pass-through while its panel shows (1.3.3-a18, the user) ----------
		// While its panel is open and it is held, fixed in the air or in a quickbelt slot, the bag's own colliders are triggers:
		// nothing bumps into it (items going into the panel, the pouch windows' items). A hand and the grab laser still find
		// it (the hand's trigger, casts that hit triggers). Not while it falls (it would fall through the floor). Concave mesh
		// colliders cannot be triggers: left solid. A board storing the bag takes them back first (EndPassThrough).

		private readonly List<Collider> _madeTriggers = new List<Collider>();
		private bool _passThrough;

		private void SetPassThrough(bool on)
		{
			if (on == _passThrough) return;
			_passThrough = on;
			if (!on)
			{
				// The game puts an item in a slot on NoCol, but leaves triggers out (SetAllCollidersToLayer): the bag went back
				// with its panel still open, so its colliders were solid on the player's back and hit the gun (the user, 1.4.0-a104)
				bool inSlot = Obj != null && Obj.QuickbeltSlot != null && !Obj.IsHeld && !Floating;
				int noCol = LayerMask.NameToLayer("NoCol");
				foreach (Collider c in _madeTriggers)
				{
					if (c == null) continue;
					if (inSlot) c.gameObject.layer = noCol;
					c.isTrigger = false;
				}
				_madeTriggers.Clear();
				return;
			}
			if (Obj == null) return;
			Rigidbody rb = Obj.RootRigidbody;
			int concave = 0;
			foreach (Collider c in Obj.GetComponentsInChildren<Collider>(true))
			{
				if (c == null || c.isTrigger || (rb != null && c.attachedRigidbody != rb)) continue; // the bag's own body only
				MeshCollider mc = c as MeshCollider;
				if (mc != null && !mc.convex) { concave++; continue; }
				c.isTrigger = true;
				_madeTriggers.Add(c);
			}
			StashBoardPlugin.Detail("Bags: " + Def.ItemID + ": " + _madeTriggers.Count + " collider(s) pass-through while its panel shows"
				+ (concave > 0 ? ", " + concave + " concave mesh collider(s) left solid" : "") + ".");
		}

		/// <summary>A board is about to store the item (ShownItems.cs): its own colliders back as they were first.</summary>
		internal static void EndPassThrough(FVRPhysicalObject o)
		{
			BagItem b = o != null && _all.Count > 0 ? o.GetComponent<BagItem>() : null;
			if (b != null) b.SetPassThrough(false);
		}

		// ---------- every frame ----------

		private void LateUpdate()
		{
			if (Obj == null)
			{
				Destroy(this);
				return;
			}
			if (_freeGrab && !Obj.IsHeld) EndFreeGrab(); // let go after being held by a grab point
			try
			{
				Step();
				DropFromOwnSlots();
				SetPassThrough(Panel != null && Panel.IsOpen && !Board.IsShownAnywhere(Obj) && (Obj.IsHeld || Floating || Obj.QuickbeltSlot != null));
			}
			catch (Exception ex)
			{
				if (_errorLogged) return;
				_errorLogged = true;
				StashBoardPlugin.Log.LogError("Bags: " + Def.ItemID + ": " + ex);
			}
		}

		private static FVRPhysicalObject _detached; // taken off its mount last, and when (frame)
		private static int _detachedFrame = -9;

		/// <summary>BagPatches: an attachment comes off its mount.</summary>
		internal static void Detached(FVRPhysicalObject o)
		{
			_detached = o;
			_detachedFrame = Time.frameCount;
		}

		/// <summary>The item sits on another item's mount (MOLLE), or is let go over one that takes it.</summary>
		private static bool OnMount(FVRPhysicalObject o, bool orOver)
		{
			FVRFireArmAttachment a = o as FVRFireArmAttachment;
			return a != null && (a.curMount != null || orOver && a.Sensor != null && a.Sensor.CurHoveredMount != null);
		}

		private void Step()
		{
			if (OnMount(Obj, false))
			{
				// it goes with the bag it is on, whose panel opens its window (Board.TriggerAttachedBag)
				Locked = false;
				if (Floating) StopFloating();
				ClosePanel();
				return;
			}
			if (Board.IsShownAnywhere(Obj))
			{
				// stored on a board or in a bag
				Locked = false;
				if (Floating) StopFloating();
				ClosePanel();
				return;
			}
			if (Panel != null && !Panel.IsOpen)
			{
				Panel = null; // closed by the board (a scene change, ...)
				Unlock();
			}
			FVRViveHand hand = Obj.IsHeld ? Obj.m_hand : null;
			if (hand != null)
			{
				if (Floating) StopFloating(); // grabbed (BagPatches does this at once); still Locked
				if (PanelPress(hand))
				{
					if (Panel != null) ClosePanel();
					else OpenPanel();
				}
				// the press that takes it off a mount (A / X, touchpad down) is that only (the user, 1.4.0-a103)
				else if (FixPress(hand) && !(Obj == _detached && Time.frameCount - _detachedFrame <= 1))
				{
					if (Locked) Locked = false; // stays in the hand; let go, it falls (or goes back to its harness)
					else
					{
						if (Panel == null) OpenPanel();
						Locked = true;
						Obj.ForceBreakInteraction(); // let go: fixed where it is (Released)
					}
				}
				return;
			}
			if (Locked && !Floating && Obj.QuickbeltSlot == null) FloatAt(Obj.transform.position, Obj.transform.rotation); // e.g. let go some other way
			if (Floating) KeepFloating();
			else if (Obj.QuickbeltSlot != null)
			{
				Locked = false;
				ClosePanel(); // back in a slot (its harness, or put into one)
				return;
			}
			if (Panel == null && !Floating) return;
			FVRPlayerBody body = GM.CurrentPlayerBody;
			if (body == null || body.Head == null) return;
			if ((body.Head.position - Obj.transform.position).sqrMagnitude <= Bags.ReturnDistance * Bags.ReturnDistance) return;
			ClosePanel(); // unlocks it too: it falls, or goes back to its harness
		}

		/// <summary>B / Y (Streamlined), touchpad up (Standard): as the game's own items do.</summary>
		private static bool PanelPress(FVRViveHand hand)
		{
			return hand.IsInStreamlinedMode
				? hand.Input.BYButtonDown
				: hand.Input.TouchpadDown && hand.Input.TouchpadAxes.magnitude > 0.1f && Vector2.Angle(hand.Input.TouchpadAxes, Vector2.up) < 45f;
		}

		/// <summary>A / X (Streamlined; Vive wands and WMR have none), touchpad down (Standard).</summary>
		private static bool FixPress(FVRViveHand hand)
		{
			return hand.IsInStreamlinedMode
				? hand.Input.AXButtonDown
				: hand.Input.TouchpadDown && hand.Input.TouchpadAxes.magnitude > 0.1f && Vector2.Angle(hand.Input.TouchpadAxes, Vector2.down) < 45f;
		}

		// ---------- fixed in the air ----------

		/// <summary>Stays at this pose (kinematic). A harnessed bag stays in its slot (EndInteraction put it back there).</summary>
		private void FloatAt(Vector3 p, Quaternion r)
		{
			Rigidbody rb = Obj.RootRigidbody;
			if (rb != null)
			{
				rb.velocity = Vector3.zero;
				rb.angularVelocity = Vector3.zero;
				rb.isKinematic = true;
			}
			Obj.transform.position = p;
			Obj.transform.rotation = r;
			_floatPos = p;
			_floatRot = r;
			Floating = true;
			if (!_floating.Contains(this)) _floating.Add(this);
			if (Obj.QuickbeltSlot != null) Obj.SetAllCollidersToLayer(false, "Default");
			StashBoardPlugin.Detail("Bags: " + Def.ItemID + " fixed in the air" + (Obj.QuickbeltSlot != null ? " (still in its quickbelt slot)" : "") + ".");
		}

		private Vector3 _letGoPos;
		private Quaternion _letGoRot;

		/// <summary>BagPatches, before FVRPhysicalObject.EndInteraction: where it was let go.</summary>
		internal static void Releasing(FVRPhysicalObject o)
		{
			BagItem b = o != null && _all.Count > 0 ? o.GetComponent<BagItem>() : null;
			if (b == null || !b.Locked) return;
			b._letGoPos = o.transform.position;
			b._letGoRot = o.transform.rotation;
		}

		/// <summary>BagPatches, after FVRPhysicalObject.EndInteraction: a locked bag stays where it was let go (a harnessed one too).</summary>
		internal static void Released(FVRPhysicalObject o)
		{
			BagItem b = o != null && _all.Count > 0 ? o.GetComponent<BagItem>() : null;
			if (b == null || !b.Locked || o.IsHeld || OnMount(o, true)) return; // (onto a mount: Step unlocks it)
			b.FloatAt(b._letGoPos, b._letGoRot);
		}

		private void KeepFloating()
		{
			Rigidbody rb = Obj.RootRigidbody;
			if (rb != null && !rb.isKinematic) rb.isKinematic = true;
			if (Obj.QuickbeltSlot != null && !Obj.m_isHardnessed)
			{
				// its harness was taken off while it was in the air: the slot is free (it is not in it)
				Obj.SetQuickBeltSlot(null);
			}
			if ((Obj.transform.position - _floatPos).sqrMagnitude > 1e-6f || Quaternion.Angle(Obj.transform.rotation, _floatRot) > 0.05f)
			{
				Obj.transform.position = _floatPos;
				Obj.transform.rotation = _floatRot;
			}
		}

		// ---------- held by a grab point of its panel ----------
		// The game holds an item by its PoseOverride (it jumps into the hand) unless UseGrabPointChild: then by the point where
		// the hand was when it grabbed (FVRInteractiveObject.BeginInteraction puts m_grabPointTransform there, in the hand's
		// rotation; FVRPhysicalObject GetGrabPos / GetGrabRot use it while held). So a bag taken by a grab point is held that way.
		// With the hand at the grab point, it is held right where the hand gripped (1.3.3-a12: before, that point was moved to the
		// grab point's middle, so the bag jumped by as much as the hand was off it); by the grab laser, the grab point's middle
		// comes to the hand. Its own settings come back when it is let go. A hand grabbing the bag itself right at a grab point
		// (the game's own grab: the bag is near) counts too (BagPatches, BeginInteraction).
		private const float NearGrab = 0.12f; // meters from the grab point: the hand is at it (else: the grab laser)
		private bool _freeGrab, _hadGrabPointChild, _hadGripRotInterp, _grabAtPending, _taking;
		private Vector3 _grabAt;

		/// <summary>
		/// A grab point of the panel: the hand holds the bag by it, also from the other hand. at: the grab point (world); farAt: where
		/// the bag is held when it comes from afar (the grab laser).
		/// </summary>
		internal void TakeInto(FVRViveHand hand, Vector3 at, Vector3 farAt)
		{
			if (Obj == null || hand == null || hand.CurrentInteractable != null || Obj.m_hand == hand) return;
			Vector3 hp = hand.PointingTransform != null ? hand.PointingTransform.position : hand.transform.position;
			bool far = Vector3.Distance(hp, at) > NearGrab;
			StartFreeGrab(far ? farAt : at, far);
			_taking = true;
			try
			{
				hand.ForceSetInteractable(Obj);
				Obj.BeginInteraction(hand); // from the other hand too (the game lets go of it there)
			}
			finally { _taking = false; }
		}

		/// <summary>movePoint: the grab point's middle comes to the hand (the grab laser); else the bag is held where the hand is.</summary>
		private void StartFreeGrab(Vector3 at, bool movePoint)
		{
			if (!_freeGrab)
			{
				_hadGrabPointChild = Obj.UseGrabPointChild;
				_hadGripRotInterp = Obj.UseGripRotInterp;
				_freeGrab = true;
			}
			Obj.UseGrabPointChild = true;
			Obj.UseGripRotInterp = false;
			_grabAt = at;
			_grabAtPending = movePoint;
		}

		/// <summary>BagPatches, before FVRPhysicalObject.BeginInteraction: the game's own grab with the hand at a grab point.</summary>
		internal static void Grabbing(FVRPhysicalObject o, FVRViveHand hand)
		{
			BagItem b = o != null && Bags.Any ? Of(o) : null;
			if (b == null || b._taking || hand == null) return;
			Vector3 at;
			if (b.Panel != null && b.Panel.GrabPointAt(hand, out at))
			{
				b.StartFreeGrab(at, false); // the hand is at it: held where it is
				return;
			}
			if (b.FarHoldPoint(hand, out at)) b.StartFreeGrab(at, true);
		}

		/// <summary>The item the game is handing to a hand from afar now (FVRViveHand.RetrieveObject: the grab laser), else null.</summary>
		internal static FVRPhysicalObject Retrieving;

		/// <summary>Where the grab laser holds the bag, from its back toward its panel's side (a21: 0.8; the user, a22: nearer the panel).</summary>
		private const float FarHoldDepth = 0.95f;

		/// <summary>
		/// The grab laser takes the bag itself: held at its own grip (PoseOverride) as before, but at FarHoldDepth of the bag's
		/// depth from its back, which is the side away from its panel (Def.Face) (the user, 1.3.3-a20 / a21). The game has put
		/// the grip at the hand already (RetrieveObject), so a20 took it for a hand at the bag and did nothing.
		/// </summary>
		private bool FarHoldPoint(FVRViveHand hand, out Vector3 at)
		{
			at = Vector3.zero;
			if (Obj == null || Retrieving != Obj) return false;
			Transform t = Obj.transform;
			Transform grip = Obj.PoseOverride != null ? Obj.PoseOverride : t;
			Bounds lb = Board.PanelBounds(Obj, Def); // the bag's axes, meters
			Vector3 lp = Quaternion.Inverse(t.rotation) * (grip.position - t.position);
			int axis;
			float sign; // toward the panel's side
			switch (Def.Face)
			{
				case "+X": axis = 0; sign = 1f; break;
				case "-X": axis = 0; sign = -1f; break;
				case "+Y": axis = 1; sign = 1f; break;
				case "-Y": axis = 1; sign = -1f; break;
				case "+Z": axis = 2; sign = 1f; break;
				default: axis = 2; sign = -1f; break;
			}
			float back = lb.center[axis] - sign * lb.extents[axis];
			lp[axis] = back + sign * lb.size[axis] * FarHoldDepth;
			at = t.position + t.rotation * lp;
			return true;
		}

		private void EndFreeGrab()
		{
			if (!_freeGrab) return;
			_freeGrab = false;
			_grabAtPending = false;
			if (Obj == null) return;
			Obj.UseGrabPointChild = _hadGrabPointChild;
			Obj.UseGripRotInterp = _hadGripRotInterp;
		}

		/// <summary>
		/// Its panel's grab point dragged with the pointer (trigger, 1.3.3-a16): the bag moves to p, fixed in the air there
		/// (locked, if it was not).
		/// </summary>
		internal void MoveInAir(Vector3 p)
		{
			if (Obj == null || Obj.IsHeld) return;
			if (!Floating)
			{
				Locked = true;
				FloatAt(p, Obj.transform.rotation);
				return;
			}
			Locked = true;
			Obj.transform.position = p;
			_floatPos = p;
		}

		/// <summary>No longer fixed: falls, or goes back to its slot. Grabbed: the game made it movable already.</summary>
		internal void StopFloating()
		{
			if (!Floating) return;
			Floating = false;
			_floating.Remove(this);
			if (Obj == null) return;
			Rigidbody rb = Obj.RootRigidbody;
			if (rb != null && !Obj.IsKinematicLocked) rb.isKinematic = false; // (taken from one hand to the other: the let-go fixed it a moment)
			if (Obj.IsHeld) return;
			if (Obj.QuickbeltSlot != null) Obj.SetQuickBeltSlot(Obj.QuickbeltSlot); // NoCol again, as any item in a slot
		}

		// ---------- the panel ----------

		private void OpenPanel()
		{
			if (Panel != null) return;
			Claim();
			FVRObject w = Obj.ObjectWrapper;
			string name = !string.IsNullOrEmpty(Def.Name) ? Def.Name : w != null ? w.DisplayName : Def.ItemID;
			Board.CloseWindowsShowing(Obj.guid.ToString()); // one board per bag's contents (an attached bag's window)
			BagData data = Bags.DataOf(Obj.guid.ToString(), Def.ItemID);
			StashGroup g = Bags.GroupOf(data, Def, name);
			Panel = Board.OpenBag(this, data, g);
		}

		/// <summary>The bag owns its guid's contents (its panel or window opens).</summary>
		internal void Claim()
		{
			if (!_claimed)
			{
				// two bags with the same guid (the same data loaded twice): the one opened later gets a new, empty one
				foreach (BagItem o in _all)
					if (o != this && o != null && o.Obj != null && o._claimed && o.Obj.guid == Obj.guid)
					{
						Guid old = Obj.guid;
						Obj.guid = Guid.NewGuid();
						StashBoardPlugin.Log.LogWarning("Bags: two " + Def.ItemID + " with the same guid (" + old + "); this one gets a new one and is empty.");
						break;
					}
				_claimed = true;
			}
		}

		/// <summary>Closes the panel; a locked bag is unlocked (it falls, or goes back to its harness). 1.3.3-a6.</summary>
		internal void ClosePanel()
		{
			Board p = Panel;
			Panel = null;
			if (p != null && p.IsOpen) p.CloseBoard();
			Unlock();
		}

		/// <summary>The panel again (its size changed): its pouch windows that were open open with it; the bag stays locked or held.</summary>
		private void ReopenPanel()
		{
			Board p = Panel;
			Panel = null; // PanelGone does not unlock it
			if (p != null && p.IsOpen) p.CloseBoard();
			OpenPanel();
		}

		/// <summary>The panel says it closed (its board went away): unlocked as well.</summary>
		internal void PanelGone(Board b)
		{
			if (Panel != b) return;
			Panel = null;
			Unlock();
		}

		private void Unlock()
		{
			Locked = false;
			if (Floating) StopFloating();
		}

		/// <summary>BagPatches: the game put the item into a slot (on NoCol); a bag in the air keeps colliders a hand can reach.</summary>
		internal static void AfterSetSlot(FVRPhysicalObject o)
		{
			if (o != null && o.QuickbeltSlot != null && !o.IsHeld && IsFloating(o)) o.SetAllCollidersToLayer(false, "Default");
		}

		/// <summary>BagPatches: the item was grabbed (a bag in the air is no longer fixed).</summary>
		internal static void Grabbed(FVRPhysicalObject o)
		{
			BagItem g = o != null && _all.Count > 0 ? o.GetComponent<BagItem>() : null;
			if (g != null && g._grabAtPending)
			{
				g._grabAtPending = false;
				Transform gp = o.GrabPointTransform;
				if (gp != null) gp.position = g._grabAt; // held by that point (rotation: the hand's when it grabbed)
			}
			if (_floating.Count == 0 || o == null) return;
			foreach (BagItem b in _floating.ToArray())
				if (b != null && b.Obj == o) b.StopFloating();
		}
	}
}
