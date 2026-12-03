using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Break-action guns stored open (BreakActionWeapon, the only guns whose barrels hang on a physics joint).
	///
	/// The barrels are a Rigidbody of their own on a HingeJoint. The board holds the gun still, not the barrels, so gravity
	/// opened a half-open gun all the way - past its slot, and throwing out its casings at the end. And the game's Vault
	/// format does not keep that a gun is open, so it came back closed. Now how far it is open is stored with it (a PartState)
	/// and the barrels of an open gun are held still while it is on the board. A closed gun is held by its own latch.
	/// </summary>
	internal static class BreakOpen
	{
		// Type of the stored state. Not a script's name ('@'): it belongs to the gun, whatever its class is called.
		internal const string PartType = "@BreakOpen";
		private const string AngleKey = "f:Angle=";

		private static readonly FieldInfo _fLatched = typeof(BreakActionWeapon).GetField("m_isLatched", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

		/// <summary>How far the gun is open (degrees), 0 if closed. Under 1 degree the game itself closes it.</summary>
		private static float AngleOf(BreakActionWeapon g)
		{
			if (g == null || g.Hinge == null || g.IsLatched) return 0f;
			float a = Mathf.DeltaAngle(0f, g.Hinge.transform.localEulerAngles.x);
			return a > 1f ? a : 0f;
		}

		internal static PartState Capture(FVRPhysicalObject root)
		{
			float a = AngleOf(root as BreakActionWeapon);
			if (a <= 0f) return null;
			PartState ps = new PartState { Path = "", Type = PartType, Index = 0 };
			ps.Values.Add(AngleKey + a.ToString("R", CultureInfo.InvariantCulture));
			return ps;
		}

		/// <summary>Open the gun as far as it was stored: as if its latch had been opened, without the sound.</summary>
		internal static void Restore(BreakActionWeapon g, List<string> values)
		{
			if (g.Hinge == null || values == null || _fLatched == null) return;
			foreach (string s in values)
			{
				if (s == null || !s.StartsWith(AngleKey, StringComparison.Ordinal)) continue;
				float a;
				if (!float.TryParse(s.Substring(AngleKey.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return;
				a = Mathf.Min(a, g.HingeLimit);
				if (a <= 1f) return;
				_fLatched.SetValue(g, false);
				JointLimits lim = g.Hinge.limits;
				lim.max = g.HingeLimit;
				g.Hinge.limits = lim;
				List<FVRFireArmChamber> chs = g.GetChambers();
				if (chs != null) foreach (FVRFireArmChamber c in chs) if (c != null) c.IsAccessible = true;
				g.Hinge.transform.localRotation = Opened(g.Hinge.transform, a);
				return;
			}
		}

		internal static Quaternion Opened(Transform barrels, float angle)
		{
			Vector3 e = barrels.localEulerAngles;
			return Quaternion.Euler(angle, e.y, e.z);
		}

		/// <summary>On the board: the barrels of an open gun stay where they are.</summary>
		internal static void Hold(FVRPhysicalObject root)
		{
			BreakActionWeapon g = root as BreakActionWeapon;
			float a = AngleOf(g);
			if (a <= 0f) return;
			Rigidbody rb = g.Hinge.GetComponent<Rigidbody>();
			if (rb == null) return;
			BreakHold h = g.Hinge.GetComponent<BreakHold>();
			if (h == null) h = g.Hinge.gameObject.AddComponent<BreakHold>();
			h.Begin(rb, a);
		}

		/// <summary>Taken from the board: the barrels move again.</summary>
		internal static void Release(FVRPhysicalObject root)
		{
			BreakActionWeapon g = root as BreakActionWeapon;
			BreakHold h = g != null && g.Hinge != null ? g.Hinge.GetComponent<BreakHold>() : null;
			if (h != null) h.End();
		}
	}

	/// <summary>
	/// On the barrels of an open gun on a board. Hidden and shown again (a kept page, a scene save), Unity makes the joint anew
	/// and takes the angle the barrels have then as "closed": so they are closed while hidden and opened again after that.
	/// </summary>
	internal class BreakHold : MonoBehaviour
	{
		private Rigidbody _rb;
		private float _angle;
		private bool _wasKinematic;
		private RigidbodyInterpolation _interpolation;

		internal void Begin(Rigidbody rb, float angle)
		{
			if (_rb != null) return; // held already
			_rb = rb;
			_angle = angle;
			_wasKinematic = rb.isKinematic;
			_interpolation = rb.interpolation;
			if (!rb.isKinematic)
			{
				rb.velocity = Vector3.zero;
				rb.angularVelocity = Vector3.zero;
			}
			rb.interpolation = RigidbodyInterpolation.None; // or they would trail behind the gun when the board moves
			rb.isKinematic = true;
		}

		internal void End()
		{
			if (_rb != null)
			{
				_rb.isKinematic = _wasKinematic;
				_rb.interpolation = _interpolation;
			}
			_rb = null; // the component stays for the next time
		}

		private void OnDisable()
		{
			if (_rb != null) transform.localRotation = BreakOpen.Opened(transform, 0f);
		}

		private void OnEnable()
		{
			if (_rb != null) transform.localRotation = BreakOpen.Opened(transform, _angle); // not the first time: Begin comes later
		}
	}
}
