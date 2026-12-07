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
	/// An empty hand at the board: touching buttons and handles, dragging the handles (move, turn, tilt, table, vise), and the
	/// controllers' buzz. Pointing from a distance is the game's own pointer (Pointer.cs).
	/// </summary>
	public partial class Board
	{
		// ---------- touching buttons and handles ----------

		/// <summary>
		/// The button or handle a hand at lp (board local) touches (touch), or the pointer's hit at lp is on; the one nearest to
		/// the player wins. A handle is touched only by a hand as close as for grabbing a thing (TouchReach from its body).
		/// </summary>
		private BoardButton FindTarget(Vector3 lp, float margin, bool touch)
		{
			BoardButton best = null;
			foreach (BoardButton b in _buttons)
			{
				if (!Usable(b)) continue;
				float dz = (lp.z - b.LocalPos.z) * _scale; // real distance in front of / behind the button
				if (dz < -0.13f || dz > 0.10f) continue;
				if (Mathf.Abs(lp.x - b.LocalPos.x) < b.Size.x / 2f + margin + b.Pad && Mathf.Abs(lp.y - b.LocalPos.y) < b.Size.y / 2f + margin + b.Pad)
					if (best == null || b.LocalPos.z < best.LocalPos.z) best = b;
			}
			if (best != null) return best;
			if (_modal != ModalKind.None) return null;
			foreach (BoardButton b in _handles)
			{
				if (b.Mode == HandleMode.TableHeight || b.Mode == HandleMode.TableSlide || IsViseMode(b.Mode)) continue; // checked on their own (not on the board)
				if (touch)
				{
					if (b.Root == null || b.Renderer == null) continue;
					Vector3 half = b.Renderer.transform.localScale / 2f + Vector3.one * (TouchReach / Mathf.Max(0.001f, _scale));
					Vector3 d = lp - b.Root.localPosition;
					if (Mathf.Abs(d.x) < half.x && Mathf.Abs(d.y) < half.y && Mathf.Abs(d.z) < half.z) return b;
					continue;
				}
				if (lp.z * _scale < -0.15f || lp.z * _scale > 0.08f) continue;
				if (Mathf.Abs(lp.x - b.LocalPos.x) < b.Size.x / 2f + margin * 2f && Mathf.Abs(lp.y - b.LocalPos.y) < b.Size.y / 2f + margin * 2f) return b;
			}
			return null;
		}

		private void UpdateEmptyHand(int i, FVRViveHand hand)
		{
			HandState hs = _hands[i];
			if (_dragHand == i)
			{
				ContinueDrag(hs, hand);
				UpdateTablePose(); // the table moves with the board in the same frame
				UpdateVisePose();
				return;
			}

			// Touching a button or handle with the hand
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			BoardButton target = FindTarget(lp, 0.015f * _ui, true);

			// Right in front of the grid: an item there is taken by hand (before any pointer)
			if (target == null && _modal == ModalKind.None && TakeByHand(i, hand)) return;

			if (target == null && _modal == ModalKind.None) target = TouchedTableControl(HandPoint(hand));
			if (target == null || _dragHand >= 0) return;
			target.Hover = true;
			HoverBuzz(i, hand, target);
			if (target.IsHandle)
			{
				if (hand.Input.GripDown) StartDrag(i, hand, false, Vector3.zero, target);
			}
			else if (target.OnGrip != null && hand.Input.GripDown) Grip(target, hand);
			else if (target.OnTake != null && hand.Input.GripDown) Take(target, hand, false);
			else if (target.OnTake != null && OneRoundPress(hand)) Take(target, hand, true);
			else if (hand.Input.TriggerDown)
			{
				Press(target, hand);
			}
		}

		// ---------- dragging handles ----------

		private void StartDrag(int i, FVRViveHand hand, bool remote, Vector3 hitWorld, BoardButton part)
		{
			if (_modal != ModalKind.None || part == null) return;
			Buzz(hand, true);
			if (_controlsLocked)
			{
				Flash(L("Locked", "ロック中です"));
				return;
			}
			_dragHand = i;
			_dragRemote = remote;
			_dragButton = part;
			_dragStartPos = transform.position;
			_dragStartRot = transform.rotation;
			_dragStartHand = HandPoint(hand);
			_dragStartHandRot = hand.Input.OneEuroPointRotation;
			_dragStartHit = hitWorld;
			_dragRight = transform.right;
			_dragUp = transform.up;
			_dragPivot = (part.Root != null ? part.Root : part.Renderer.transform).position; // knobs turn the board about themselves
			if (part.Mode == HandleMode.TableHeight)
			{
				_dragTableStartDrop = _tableDrop;
				_dragTablePlane = new Plane(FlatForward(), _dragPivot);
				_dragTableStartY = remote ? PointerPlaneY(hand, _dragTablePlane, _dragPivot.y) : HandPoint(hand).y;
			}
			else if (part.Mode == HandleMode.TableSlide)
			{
				_dragTablePlane = new Plane(Vector3.up, _dragPivot);
				_dragTableStartPos = remote ? PointerPlanePoint(hand, _dragTablePlane, _dragPivot) : HandPoint(hand);
			}
			else if (IsViseMode(part.Mode)) StartViseDrag(hand, remote, part);
			_dragPlane = new Plane(transform.forward, transform.position);
		}

		/// <summary>
		/// Bars: move along one board axis only (up/down on the side handles, left/right on the bottom one; a tilted board moves along its tilt).
		/// Knobs sit on the axis they turn about: side knobs = tilt (about the board's left-right axis), bottom knob = turn
		/// (about the world's vertical). The board follows the direction of the hand (turn the wrist) / of the pointer, about that axis only.
		/// </summary>
		private void ContinueDrag(HandState hs, FVRViveHand hand)
		{
			if (!hand.Input.GripPressed || _dragButton == null)
			{
				EndDrag();
				return;
			}
			HandleMode mode = _dragButton.Mode;
			if (mode == HandleMode.TableHeight)
			{
				// the table follows the box up / down
				float y = _dragRemote ? PointerPlaneY(hand, _dragTablePlane, _dragTableStartY) : HandPoint(hand).y;
				_tableDrop = Mathf.Clamp(_dragTableStartDrop - (y - _dragTableStartY), TableDropMin, TableDropMax);
				UpdateTablePose();
				return;
			}
			if (mode == HandleMode.TableSlide)
			{
				// the whole board (and its table) follows the bar toward you / away, level
				Vector3 p = _dragRemote ? PointerPlanePoint(hand, _dragTablePlane, _dragTableStartPos) : HandPoint(hand);
				Vector3 f = FlatForward();
				transform.position = _dragStartPos + f * Vector3.Dot(p - _dragTableStartPos, f);
				UpdateTablePose();
				return;
			}
			if (IsViseMode(mode))
			{
				ContinueViseDrag(hand, mode);
				return;
			}
			if (mode == HandleMode.Yaw || mode == HandleMode.Pitch)
			{
				Vector3 axis = mode == HandleMode.Yaw ? Vector3.up : _dragRight;
				// The knob is on the axis, so the hand's position says nothing: use its direction
				Vector3 v0 = _dragStartHandRot * Vector3.forward;
				Vector3 v1 = hand.Input.OneEuroPointRotation * Vector3.forward;
				v0 = Vector3.ProjectOnPlane(v0, axis);
				v1 = Vector3.ProjectOnPlane(v1, axis);
				if (v0.sqrMagnitude > 1e-6f && v1.sqrMagnitude > 1e-6f)
				{
					float ang = SignedAngle(v0, v1, axis);
					Quaternion r = Quaternion.AngleAxis(ang, axis) * _dragStartRot;
					Quaternion nr = NoRoll(r * Vector3.forward, _dragStartRot);
					// about the knob: it stays where it is, the rest of the board swings around it
					Quaternion delta = nr * Quaternion.Inverse(_dragStartRot);
					transform.rotation = nr;
					transform.position = _dragPivot + delta * (_dragStartPos - _dragPivot);
				}
				return;
			}
			Vector3 d;
			if (_dragRemote)
			{
				Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
				float enter;
				if (!_dragPlane.Raycast(ray, out enter) || enter <= 0f || enter > LaserMaxDistance * 2f) return;
				Vector3 hitWorld = ray.GetPoint(enter);
				d = hitWorld - _dragStartHit;
			}
			else d = HandPoint(hand) - _dragStartHand;
			Vector3 dir = mode == HandleMode.MoveY ? _dragUp : _dragRight;
			transform.position = _dragStartPos + dir * Vector3.Dot(d, dir);
		}

		/// <summary>Height where the hand's pointer meets a plane (for dragging from a distance).</summary>
		private static float PointerPlaneY(FVRViveHand hand, Plane plane, float fallback)
		{
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float enter;
			if (plane.Raycast(ray, out enter) && enter > 0f && enter < 12f) return ray.GetPoint(enter).y;
			return fallback;
		}

		/// <summary>Where the hand's pointer meets a plane (for dragging from a distance).</summary>
		private static Vector3 PointerPlanePoint(FVRViveHand hand, Plane plane, Vector3 fallback)
		{
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float enter;
			if (plane.Raycast(ray, out enter) && enter > 0f && enter < 12f) return ray.GetPoint(enter);
			return fallback;
		}

		private static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
		{
			float a = Vector3.Angle(from, to);
			return Vector3.Dot(axis, Vector3.Cross(from, to)) < 0f ? -a : a;
		}

		/// <summary>Rotation that looks along f with no roll (its right side stays level); tilt limited to 80 degrees.</summary>
		private static Quaternion NoRoll(Vector3 f, Quaternion fallback)
		{
			if (f.sqrMagnitude < 1e-6f) return fallback;
			f.Normalize();
			float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 80f);
			Vector3 flat = new Vector3(f.x, 0f, f.z);
			float yaw;
			if (flat.sqrMagnitude > 1e-6f) yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
			else
			{
				Vector3 ff = fallback * Vector3.forward;
				yaw = Mathf.Atan2(ff.x, ff.z) * Mathf.Rad2Deg;
			}
			return Quaternion.Euler(-pitch, yaw, 0f);
		}

		private void EndDrag()
		{
			if (_dragHand < 0) return;
			_dragHand = -1;
			_dragButton = null;
			SaveBoardPlace();
		}

		private void EndAllDrags()
		{
			if (_dragHand >= 0) EndDrag();
		}

		/// <summary>After a drag: the board's own place is not kept (it always opens at the same place); the table's height and distance are.</summary>
		private void SaveBoardPlace()
		{
			SaveTable();
		}

		// ---------- buzz (haptics) ----------

		private static FVRHapticBuzzProfile _hapLight, _hapItem, _hapGrab;

		/// <summary>
		/// Controller vibration, weaker than the game's own: light = a new button, slot or placing position;
		/// grab = a handle taken. Pressing a button does not vibrate.
		/// </summary>
		private static void Buzz(FVRViveHand hand, bool grab)
		{
			Buzz(hand, grab ? 2 : 0);
		}

		/// <summary>kind: 0 = button / handle reached, 1 = item (slot reached, placing position changed), 2 = handle grabbed.</summary>
		private static void Buzz(FVRViveHand hand, int kind)
		{
			if (hand == null || !StashBoardPlugin.Haptics.Value) return;
			try
			{
				FVRHaptics h = hand.Buzzer;
				if (h == null) return;
				if (_hapLight == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInventorySlot != null ? h.Buzz_OnHoverInventorySlot : h.Buzz_OnHoverInteractive;
					if (src != null)
					{
						_hapLight = UnityEngine.Object.Instantiate(src);
						_hapLight.AmpMult = src.AmpMult * 0.45f;
					}
				}
				if (_hapItem == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInventorySlot != null ? h.Buzz_OnHoverInventorySlot : h.Buzz_OnHoverInteractive;
					if (src != null)
					{
						_hapItem = UnityEngine.Object.Instantiate(src);
						_hapItem.AmpMult = src.AmpMult * 0.6f;
					}
				}
				if (_hapGrab == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInteractive != null ? h.Buzz_OnHoverInteractive : h.Buzz_BeginInteraction;
					if (src != null)
					{
						_hapGrab = UnityEngine.Object.Instantiate(src);
						_hapGrab.AmpMult = src.AmpMult * 0.6f;
					}
				}
				FVRHapticBuzzProfile p = kind == 2 ? _hapGrab : kind == 1 ? _hapItem : _hapLight;
				if (p != null) hand.Buzz(p);
			}
			catch (Exception) { /* no vibration on this controller */ }
		}

		/// <summary>
		/// Light buzz when the cursor reaches another item on the grid. Moving inside one item (over the several cells it
		/// takes) or over empty cells does not buzz.
		/// </summary>
		private void SlotHoverBuzz(int hi, FVRViveHand hand, Vector3 lp)
		{
			if (hi < 0 || hi >= _hands.Length) return;
			HandState hs = _hands[hi];
			if (Time.frameCount - hs.SlotFrame > 3) hs.SlotEntry = null; // left the grid for a while: next item buzzes
			hs.SlotFrame = Time.frameCount;
			StashEntry e = null; // empty cells: no buzz
			if (lp.x >= -_bw / 2f && lp.x <= _bw / 2f && lp.y >= -_bh / 2f && lp.y <= _bh / 2f) e = EntryAt(lp);
			if (e != null && e != hs.SlotEntry) Buzz(hand, 1);
			hs.SlotEntry = e;
		}

		/// <summary>Light buzz when the hand reaches another button (or comes back to one after leaving it).</summary>
		private void HoverBuzz(int hi, FVRViveHand hand, BoardButton b)
		{
			if (hi < 0 || hi >= _hands.Length || b == null) return;
			HandState hs = _hands[hi];
			if (hs == null) return;
			if (hs.HoverButton != b || Time.frameCount - hs.HoverFrame > 3) Buzz(hand, false);
			hs.HoverButton = b;
			hs.HoverFrame = Time.frameCount;
		}
	}
}
