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
	/// Items shown on the grid: a loaded item is put on its card (kinematic, its hit areas for the pointers, layers the player
	/// does not collide with), and fitted again when it changes. What the game or a mod would clean up after a while (casings,
	/// used launchers) is kept there.
	/// </summary>
	public partial class Board
	{
		// ---------- shown items ----------

		/// <summary>True if the collider belongs to an item shown on this board.</summary>
		public bool IsShownItem(Collider c)
		{
			if (c == null || _closing) return false;
			Rigidbody rb = c.attachedRigidbody;
			FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
			return o != null && _displayedByObj.ContainsKey(o);
		}

		private void AttachDisplay(FVRPhysicalObject o, StashEntry e, bool lossy)
		{
			Displayed d = new Displayed { Entry = e, Obj = o, OrigScale = o.transform.localScale, Lossy = lossy, ShownAt = Time.unscaledTime };
			if (o.Slots != null && o.Slots.Length > 0) _containerEntries.Add(e.Id); else _containerEntries.Remove(e.Id);
			Rigidbody rb = o.RootRigidbody;
			if (rb != null)
			{
				rb.velocity = Vector3.zero;
				rb.angularVelocity = Vector3.zero;
			}
			o.SetIsKinematicLocked(true);
			// What the Vault format forgets: folded stocks etc., and the rest of a round stack
			int partsFound = ItemState.RestoreParts(o, e.Parts);
			d.PartsDone = partsFound >= ItemState.ApplicableParts(e.Parts);
			BreakOpen.Hold(o);
			if (ItemState.ApplicableParts(e.Parts) > 0) StartCoroutine(ReapplyParts(d));
			ItemState.RestoreProxies(o, ShownProxies(o, e.Proxies));
			FVRFireArmRound stack = o as FVRFireArmRound;
			if (stack != null) stack.SetKillCounting(false); // a casing stored here is kept, not cleaned up by the game after a while
			PauseRemovers(o, true); // and so is a used launcher
			if (stack != null && stack.ProxyRounds != null && stack.ProxyRounds.Count > 0)
			{
				// in a line (not as held), spaced and sized as at full size; a stack let go here may carry rounds of the wrong size
				ItemState.LayProxies(stack, d.OrigScale);
			}
			Bounds lb = ComputeLocalBounds(o.transform);
			Vector3 lpos;
			float scale, frontZ;
			ComputePose(lb, e.X, e.Y, e.W, e.H, e.LocalRot, out lpos, out scale, out frontZ);
			d.FrontZ = frontZ;
			o.transform.SetParent(transform, true);
			o.transform.localRotation = e.LocalRot;
			o.transform.localScale = d.OrigScale * scale;
			o.transform.localPosition = lpos;
			_displayed[e.Id] = d;
			_displayedByObj[o] = d;
			_shownReal.Add(e.Id);
			RegisterParts(o); // touched anywhere, it is taken whole
			KeepOffMovementLayers(d);
			AddItemPointables(d);
			PlaceCardHit(d);
			if (_modal != ModalKind.None) LockItem(o);
			SetSlot(e, lossy ? SlotState.MissingParts : SlotState.Loaded);
			RefreshCountText(e); // now known whether this round can be stacked, how full a magazine is
			SetCardTextDepth(e, d.FrontZ);
			UpdateCaliber(e, o);
			// Some modular guns finish building their parts a little after spawning: fit again shortly,
			// and check the size against the current rules once the item has surely finished building.
			StartCoroutine(RefitLater(d, 0.5f, false));
			StartCoroutine(RefitLater(d, 1.5f, true));
		}

		// ---------- scripts that remove used items ----------

		/// <summary>
		/// Scripts of mods that remove a used item after a while unless it is held: Volks's DM34Destroy (AT4, RPO "Shmel" ...: when
		/// the chamber is empty). They are off while the item is on a board, so a used launcher stays there and can be loaded again
		/// in the AMMO slot (the author's choice, 2026-12-07), and on again when it is taken off. Only those turned off here are
		/// turned on again. A just fired AT4 also has a timer of its own running: it removes itself, and the board loads it again
		/// from the data (ReloadGone), without that timer.
		/// </summary>
		private static readonly string[] RemoverScripts = { "DM34Destroy" };
		private static readonly HashSet<int> _pausedRemovers = new HashSet<int>();

		private static void PauseRemovers(FVRPhysicalObject o, bool pause)
		{
			if (!(o is FVRFireArm)) return; // launchers only (saves a look through every other item's scripts)
			try
			{
				foreach (MonoBehaviour mb in o.GetComponentsInChildren<MonoBehaviour>(true))
				{
					if (mb == null || Array.IndexOf(RemoverScripts, mb.GetType().Name) < 0) continue;
					int id = mb.GetInstanceID();
					if (pause)
					{
						if (!mb.enabled) continue;
						mb.enabled = false;
						_pausedRemovers.Add(id);
					}
					else if (_pausedRemovers.Remove(id)) mb.enabled = true;
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not " + (pause ? "pause" : "resume") + " the clean-up of " + o.name + ": " + ex.Message); }
		}

		/// <summary>
		/// The game's pointer stops at the item's own colliders, so give them a pointer target too:
		/// pointing at the gun itself then shows its name and lets you grab it with the grip.
		/// </summary>
		private void AddItemPointables(Displayed d)
		{
			if (_pointLayer < 0 || d.Obj == null) return;
			foreach (Collider col in d.Obj.GetComponentsInChildren<Collider>(true))
			{
				if (col == null || col.GetComponent<FVRPointable>() != null) continue;
				BoardPointable p = col.gameObject.AddComponent<BoardPointable>();
				p.Owner = this;
				p.Kind = BoardPointable.PointKind.Slot;
				p.Target = d.Entry;
				p.MaxPointingRange = LaserMaxDistance;
				d.Pointables.Add(p);
			}
		}

		private static void RemoveItemPointables(Displayed d)
		{
			foreach (BoardPointable p in d.Pointables) if (p != null) Destroy(p);
			d.Pointables.Clear();
			if (d.CardHit != null) Destroy(d.CardHit);
			d.CardHit = null;
		}

		/// <summary>Layer for the card hit areas: one the game's pointer and its grab laser both hit (-1 = none).</summary>
		private int CardHitLayer()
		{
			if (_cardHitLayer != -2) return _cardHitLayer;
			_cardHitLayer = -1;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				FVRViveHand h = mm != null && mm.Hands != null && mm.Hands.Length > 0 ? mm.Hands[0] : null;
				if (h != null)
				{
					int grab = h.GrabLaserMask.value & ~MovementLayers(), point = h.PointingLayerMask.value;
					int both = grab & point;
					if (_pointLayer >= 0 && (both & (1 << _pointLayer)) != 0) _cardHitLayer = _pointLayer;
					else if ((both & 1) != 0) _cardHitLayer = 0;
					else for (int i = 0; i < 32 && _cardHitLayer < 0; i++) if ((both & (1 << i)) != 0) _cardHitLayer = i;
					if (_cardHitLayer < 0) for (int i = 0; i < 32 && _cardHitLayer < 0; i++) if ((grab & (1 << i)) != 0) _cardHitLayer = i;
					StashBoardPlugin.Detail("Grab laser layers 0x" + grab.ToString("X8") + ", pointer layers 0x" + point.ToString("X8")
						+ "; card hit areas on layer " + _cardHitLayer + ".");
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Card hit areas off: " + ex.Message); }
			return _cardHitLayer;
		}

		/// <summary>
		/// (Re)place the item's card hit area: a thin trigger covering its card, just in front of it, attached to the item.
		/// The game's grab laser takes the item it belongs to, so aiming at the card's background works too.
		/// </summary>
		private void PlaceCardHit(Displayed d)
		{
			if (d == null || d.Obj == null || d.Obj.IsHeld || d.Obj.transform.parent != transform) return;
			int layer = CardHitLayer();
			if (layer < 0) return;
			Slot s;
			if (!_slots.TryGetValue(d.Entry.Id, out s)) return;
			if (d.CardHit == null)
			{
				d.CardHit = new GameObject("StashCardHit");
				d.CardHit.layer = layer;
				BoxCollider bc = d.CardHit.AddComponent<BoxCollider>();
				bc.isTrigger = true;
				BoardPointable p = d.CardHit.AddComponent<BoardPointable>();
				p.Owner = this;
				p.Kind = BoardPointable.PointKind.Slot;
				p.Target = d.Entry;
				p.MaxPointingRange = LaserMaxDistance;
			}
			Transform ct = d.CardHit.transform;
			ct.SetParent(transform, false);
			Vector2 cc = FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
			ct.localPosition = new Vector3(cc.x, cc.y, -0.012f);
			ct.localRotation = Quaternion.identity;
			ct.localScale = Vector3.one;
			d.CardHit.GetComponent<BoxCollider>().size = new Vector3(s.W, s.H, 0.004f);
			ct.SetParent(d.Obj.transform, true); // part of the item: the laser finds the item through it
		}

		/// <summary>
		/// Items on the board must not be something the player stands on or is pushed up by: their colliders on the player's
		/// movement layers go to a layer movement ignores while they are on the board, and back when taken out.
		/// </summary>
		private void KeepOffMovementLayers(Displayed d)
		{
			if (d == null || d.Obj == null) return;
			int move = MovementLayers();
			int to = _pointLayer >= 0 ? _pointLayer : LayerMask.NameToLayer("Interactable");
			if (to < 0 || (move & (1 << to)) != 0) return;
			int n = 0;
			foreach (Collider c in d.Obj.GetComponentsInChildren<Collider>(true))
			{
				if (c == null) continue;
				GameObject g = c.gameObject;
				if ((move & (1 << g.layer)) == 0) continue;
				d.MovedLayers.Add(new KeyValuePair<GameObject, int>(g, g.layer));
				g.layer = to;
				n++;
			}
			if (n > 0) StashBoardPlugin.Detail(d.Entry.DisplayName + ": " + n + " part(s) moved off the player's movement layers while on the board.");
		}

		private static void RestoreLayers(Displayed d)
		{
			if (d == null) return;
			foreach (KeyValuePair<GameObject, int> kv in d.MovedLayers)
				if (kv.Key != null) kv.Key.layer = kv.Value;
			d.MovedLayers.Clear();
		}

		// ---------- fitting an item to its card ----------

		private IEnumerator RefitLater(Displayed d, float delay, bool checkFit)
		{
			float t = 0f;
			while (t < delay)
			{
				t += Time.unscaledDeltaTime;
				yield return null;
			}
			Displayed now;
			if (d.Obj != null && _displayed.TryGetValue(d.Entry.Id, out now) && now == d)
			{
				KeepOffMovementLayers(d); // parts that appeared later
				RegisterParts(d.Obj);
			}
			Refit(d, checkFit);
		}

		private void Refit(Displayed d, bool checkFit)
		{
			if (d == null || d.Obj == null || !_displayed.ContainsKey(d.Entry.Id) || _displayed[d.Entry.Id] != d) return;
			try { RefitItem(d, checkFit); }
			finally { if (d.Obj != null && _displayed.ContainsKey(d.Entry.Id)) PlaceCardHit(d); }
		}

		/// <summary>
		/// Folding / sliding stocks of mods (MovableWeaponPart ...) set themselves to their start position when their script
		/// starts, which is after the item was taken out: put the stored state back again a moment later.
		/// </summary>
		private IEnumerator ReapplyParts(Displayed d)
		{
			for (int k = 0; k < 3; k++)
			{
				if (k == 0) { yield return null; yield return null; }
				else
				{
					float t = 0f;
					while (t < 0.25f) { t += Time.unscaledDeltaTime; yield return null; }
				}
				if (d == null || d.Obj == null || !_displayed.ContainsKey(d.Entry.Id) || _displayed[d.Entry.Id] != d) yield break;
				if (d.Obj.IsHeld || d.Obj.IsAltHeld) yield break;
				int found = ItemState.RestoreParts(d.Obj, d.Entry.Parts, true);
				if (found >= ItemState.ApplicableParts(d.Entry.Parts)) d.PartsDone = true;
			}
		}

		private void RefitItem(Displayed d, bool checkFit)
		{
			FVRPhysicalObject o = d.Obj;
			if (o.IsHeld || o.IsAltHeld || !o.gameObject.activeInHierarchy) return;
			if (!d.PartsDone)
			{
				// Parts of modular guns can appear a little after loading: try again
				int found = ItemState.RestoreParts(o, d.Entry.Parts, true);
				d.PartsDone = found >= ItemState.ApplicableParts(d.Entry.Parts) || checkFit;
			}
			o.transform.localScale = d.OrigScale / Mathf.Max(0.01f, _scale); // measure at real size (the board itself may be scaled)
			Bounds lb = ComputeLocalBounds(o.transform);
			// Not for items with missing parts: they measure smaller than they really are
			bool takeBase = false;
			if (checkFit && !d.FitChecked && !d.Lossy)
			{
				d.FitChecked = true;
				takeBase = true;
				// Measured again only under new size rules, or after the player changed it. Otherwise it keeps its size:
				// a profile missing some modular part builds the gun differently and would resize it every time.
				if (d.Entry.SizeRev < SizeRules.RulesRevision)
				{
					try { CheckFit(d, lb); }
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Size check failed for " + d.Entry.DisplayName + ": " + ex.Message); }
				}
				UpdateCaliber(d.Entry, o);
			}
			Vector3 lpos;
			float scale, frontZ;
			ComputePose(lb, d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H, d.Entry.LocalRot, out lpos, out scale, out frontZ);
			o.transform.localRotation = d.Entry.LocalRot;
			o.transform.localScale = d.OrigScale * scale;
			o.transform.localPosition = lpos;
			d.FrontZ = frontZ;
			ReadPartBoxes(d);
			SetCardTextDepth(d.Entry, frontZ);
			if (takeBase) TakeBase(d);
		}

		/// <summary>
		/// A stored item, measured again after it was shown: if the current rules give it another size or direction
		/// (bigger cells, thinnest side to the player, ...), move/resize it on the page when there is room.
		/// </summary>
		private void CheckFit(Displayed d, Bounds lb)
		{
			StashEntry e = d.Entry;
			if (!StashBoardPlugin.Sizes.ModelMode || d.Obj == null) return;
			Bounds sb = SizeBounds(d.Obj, lb);
			Quaternion rot = OrientForBoard(e.LocalRot, sb, StashBoardPlugin.Sizes.GetFace(e.ItemID), IsLongGun(d.Obj, sb));
			int w, h;
			string src;
			float longCm, shortCm, ez;
			bool newRules = e.SizeRev < SizeRules.RulesRevision;
			Footprint(d.Obj, sb, rot, out w, out h, out src, out longCm, out shortCm, out ez, newRules ? 0 : e.W, newRules ? 0 : e.H);
			if (Mathf.Abs(e.LongCm - longCm) > 0.5f || Mathf.Abs(e.ShortCm - shortCm) > 0.5f)
			{
				e.LongCm = longCm;
				e.ShortCm = shortCm;
				MarkDirty();
			}
			LogSize(e, src, ez, w, h, false);

			bool rotChanged = Quaternion.Angle(rot, e.LocalRot) > 1f;
			if (!rotChanged && w == e.W && h == e.H)
			{
				// measured with the current rules (one that could not be resized keeps the old mark: tried again next time)
				if (newRules) { e.SizeRev = SizeRules.RulesRevision; MarkDirty(); }
				return;
			}
			string what = e.DisplayName + " " + e.W + "x" + e.H + " -> " + w + "x" + h + (rotChanged ? " (turned: " + FaceName(FacingSide(rot)) + " to the front)" : "");
			if (w > _cols || h > _rows)
			{
				StashBoardPlugin.Detail("Size: " + what + " does not fit the board; kept as it was.");
				return;
			}
			int nx, ny;
			if (!FindSpotNear(e, w, h, out nx, out ny))
			{
				StashBoardPlugin.Detail("Size: " + what + ": no room on this page; kept as it was. Make room and open the page again.");
				return;
			}
			Slot old;
			SlotState st = _slots.TryGetValue(e.Id, out old) ? old.State : SlotState.Loaded;
			bool wasTooltip = _tooltipEntry == e;
			RemoveSlot(e);
			e.X = nx; e.Y = ny; e.W = w; e.H = h;
			e.LocalRot = rot;
			e.SizeRev = SizeRules.RulesRevision;
			SetSlot(e, st);
			if (wasTooltip) _tooltipEntry = e;
			MarkDirty();
			StashBoardPlugin.Detail("Size: " + what + " at " + nx + "," + ny);
		}
	}
}
