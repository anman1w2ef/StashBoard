using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// How a launcher is folded out, which the game's Vault format does not keep (a PartState, as in BreakOpen):
	/// - M72: its tube, cap, safety and rear sight;
	/// - remote missile launcher: switched on (its tubes slide out and the screen lights up);
	/// - Carl Gustaf: its tail and lock, and how far the shell is in. With a shell that is not all the way in, the game lets
	///   neither move, so a shell put back by ItemState.RestoreChambers has to be moved in too.
	/// Also single-use launchers of mods (JerryAr's RPG-26): their script takes an empty chamber for a shot just fired.
	/// </summary>
	internal static class LauncherState
	{
		// Type of the stored state. Not a script's name ('@'): it belongs to the launcher, whatever its class is called.
		internal const string PartType = "@Launcher";

		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

		private static FieldInfo Field(Type t, string name)
		{
			return t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		}

		private static readonly FieldInfo _m72Safety = Field(typeof(M72), "m_isSafetyEngaged"), _m72Cap = Field(typeof(M72), "m_isCapOpen");
		private static readonly FieldInfo _rmOn = Field(typeof(RemoteMissileLauncher), "m_isPoweredUp"), _rmSlide = Field(typeof(RemoteMissileLauncher), "m_slidingLerp");
		private static readonly FieldInfo _latchCur = Field(typeof(CarlGustafLatch), "m_curRot"), _latchTar = Field(typeof(CarlGustafLatch), "m_tarRot");
		private static readonly FieldInfo _shellCur = Field(typeof(CarlGustafShellInsertEject), "m_curZ"), _shellTar = Field(typeof(CarlGustafShellInsertEject), "m_tarZ");

		internal static PartState Capture(FVRPhysicalObject root)
		{
			List<string> v = new List<string>();
			if (root is M72) CaptureM72((M72)root, v);
			else if (root is RemoteMissileLauncher)
			{
				if (_rmOn != null && (bool)_rmOn.GetValue(root)) v.Add("On=1");
			}
			else if (root is CarlGustaf) CaptureCarl((CarlGustaf)root, v);
			if (v.Count == 0) return null;
			PartState ps = new PartState { Path = "", Type = PartType, Index = 0 };
			ps.Values.AddRange(v);
			return ps;
		}

		/// <summary>After ItemState.RestoreChambers. Without sounds. False: not a launcher.</summary>
		internal static bool Restore(FVRPhysicalObject root, List<string> values)
		{
			if (root is M72) RestoreM72((M72)root, values);
			else if (root is RemoteMissileLauncher)
			{
				if (Get(values, "On") == "1") SwitchOn((RemoteMissileLauncher)root);
			}
			else if (root is CarlGustaf) RestoreCarl((CarlGustaf)root, values);
			else return false;
			return true;
		}

		private static string Get(List<string> values, string key)
		{
			if (values != null)
				foreach (string s in values)
					if (s != null && s.Length > key.Length && s[key.Length] == '=' && s.StartsWith(key, StringComparison.Ordinal)) return s.Substring(key.Length + 1);
			return null;
		}

		private static float[] Numbers(string s, int n)
		{
			if (s == null) return null;
			string[] a = s.Split(',');
			if (a.Length != n) return null;
			float[] f = new float[n];
			for (int i = 0; i < n; i++) if (!float.TryParse(a[i], NumberStyles.Float, Inv, out f[i])) return null;
			return f;
		}

		private static string F(float v) { return v.ToString("R", Inv); }

		// ---------- single-use launchers of mods ----------

		private const string SingleUse = "SingleUseLauncher"; // JerryAr's script (several mods come with a copy of it)

		/// <summary>
		/// A used one that came back empty: its script's "fired" is off again, so it would throw off its lids, flash and deafen
		/// the player once more. Marked as after firing, without any of that.
		/// </summary>
		internal static void MarkUsed(FVRFireArm gun, List<FVRFireArmChamber> chambers)
		{
			foreach (FVRFireArmChamber c in chambers) if (c != null && c.IsFull) return;
			foreach (MonoBehaviour mb in gun.GetComponentsInChildren<MonoBehaviour>(true))
			{
				if (mb == null || mb.GetType().Name != SingleUse) continue;
				try
				{
					FieldInfo fired = Field(mb.GetType(), "fired");
					if (fired == null || fired.FieldType != typeof(bool) || (bool)fired.GetValue(mb)) continue;
					fired.SetValue(mb, true);
					GameObject on = Value(mb, "firedlid") as GameObject, off = Value(mb, "unfiredlid") as GameObject;
					if (on != null) on.SetActive(true);
					if (off != null) off.SetActive(false);
					// removes what flew off (a part of it, never the launcher)
					Behaviour gone = Value(mb, "ka") as Behaviour;
					if (gone != null && gone.transform != gun.transform && gone.transform.IsChildOf(gun.transform) && !mb.transform.IsChildOf(gone.transform)) gone.enabled = true;
				}
				catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not mark " + gun.name + " as used: " + ex.Message); }
			}
		}

		private static object Value(MonoBehaviour mb, string field)
		{
			FieldInfo f = Field(mb.GetType(), field);
			return f != null ? f.GetValue(mb) : null;
		}

		// ---------- M72 ----------

		/// <summary>The pieces that move. Not "Tube": the game slides the zone that is grabbed, and the tube is part of it.</summary>
		private static IEnumerable<KeyValuePair<string, Transform>> Pieces(M72 m)
		{
			yield return new KeyValuePair<string, Transform>("CapPose", m.Cap);
			yield return new KeyValuePair<string, Transform>("SafetyPose", m.Safety);
			yield return new KeyValuePair<string, Transform>("SightPose", m.RearSight);
			foreach (M72InteractionZone z in m.GetComponentsInChildren<M72InteractionZone>(true))
				if (z.IntType == M72InteractionZone.M72InteractionType.TubeRear)
				{
					yield return new KeyValuePair<string, Transform>("TubePose", z.transform);
					break;
				}
		}

		private static void CaptureM72(M72 m, List<string> v)
		{
			if (_m72Safety == null || _m72Cap == null) return;
			v.Add("Tube=" + ((int)m.TState).ToString(Inv));
			v.Add("Cap=" + ((bool)_m72Cap.GetValue(m) ? "1" : "0"));
			v.Add("Safety=" + ((bool)_m72Safety.GetValue(m) ? "1" : "0"));
			foreach (KeyValuePair<string, Transform> p in Pieces(m))
			{
				if (p.Value == null) continue;
				Vector3 a = p.Value.localPosition;
				Quaternion q = p.Value.localRotation;
				v.Add(p.Key + "=" + F(a.x) + "," + F(a.y) + "," + F(a.z) + "," + F(q.x) + "," + F(q.y) + "," + F(q.z) + "," + F(q.w));
			}
		}

		private static void RestoreM72(M72 m, List<string> values)
		{
			int tube;
			if (_m72Safety == null || _m72Cap == null || !int.TryParse(Get(values, "Tube"), NumberStyles.Integer, Inv, out tube)) return;
			m.TState = (M72.TubeState)tube;
			_m72Cap.SetValue(m, Get(values, "Cap") == "1");
			_m72Safety.SetValue(m, Get(values, "Safety") == "1");
			foreach (KeyValuePair<string, Transform> p in Pieces(m))
			{
				float[] a = p.Value != null ? Numbers(Get(values, p.Key), 7) : null;
				if (a == null) continue;
				p.Value.localPosition = new Vector3(a[0], a[1], a[2]);
				p.Value.localRotation = new Quaternion(a[3], a[4], a[5], a[6]);
			}
		}

		// ---------- remote missile launcher ----------

		/// <summary>As RemoteMissileLauncher.TogglePower, already slid out.</summary>
		private static void SwitchOn(RemoteMissileLauncher r)
		{
			if (_rmOn == null || _rmSlide == null) return;
			_rmOn.SetValue(r, true);
			_rmSlide.SetValue(r, 1f);
			if (r.SlidingPieces != null && r.SlidingPoints_On != null)
				for (int i = 0; i < r.SlidingPieces.Count && i < r.SlidingPoints_On.Count; i++)
					if (r.SlidingPieces[i] != null) r.SlidingPieces[i].localPosition = r.SlidingPoints_On[i];
			if (r.PowerSwitch != null) r.PowerSwitch.localEulerAngles = r.PowerSwitch_RotOn;
			if (r.Screen == null) return;
			r.Screen.gameObject.SetActive(true);
			if (r.Screen.MissileScreen != null) r.Screen.MissileScreen.SetActive(true);
		}

		// ---------- Carl Gustaf ----------

		private static void CaptureCarl(CarlGustaf c, List<string> v)
		{
			if (_latchCur == null || _latchTar == null || _shellCur == null || _shellTar == null) return;
			CarlGustafLatch[] latches = c.GetComponentsInChildren<CarlGustafLatch>(true);
			for (int i = 0; i < latches.Length; i++)
				if (latches[i].LState != CarlGustafLatch.CGLatchState.Closed)
					v.Add("Latch" + i.ToString(Inv) + "=" + ((int)latches[i].LState).ToString(Inv) + "," + F((float)_latchCur.GetValue(latches[i])));
			CarlGustafShellInsertEject s = c.ShellInsertEject;
			if (s != null && c.Chamber != null && c.Chamber.IsFull && s.CSState != CarlGustafShellInsertEject.ChamberSlideState.In)
				v.Add("Shell=" + ((int)s.CSState).ToString(Inv) + "," + F((float)_shellCur.GetValue(s)));
		}

		private static void RestoreCarl(CarlGustaf c, List<string> values)
		{
			if (_latchCur == null || _latchTar == null) return;
			CarlGustafLatch[] latches = c.GetComponentsInChildren<CarlGustafLatch>(true);
			for (int i = 0; i < latches.Length; i++)
			{
				float[] a = Numbers(Get(values, "Latch" + i.ToString(Inv)), 2);
				if (a == null) continue;
				_latchCur.SetValue(latches[i], a[1]);
				_latchTar.SetValue(latches[i], a[1]);
				latches[i].LState = (CarlGustafLatch.CGLatchState)(int)a[0];
				latches[i].transform.localEulerAngles = new Vector3(0f, a[1], 0f);
			}
			float[] sh = Numbers(Get(values, "Shell"), 2);
			if (sh != null) SetShell(c, (CarlGustafShellInsertEject.ChamberSlideState)(int)sh[0], sh[1]);
		}

		/// <summary>The shell in its chamber is all the way in (until RestoreCarl says otherwise).</summary>
		internal static void ShellIn(CarlGustaf c)
		{
			if (c.ShellInsertEject != null && c.ShellInsertEject.ChamberPoint_Forward != null)
				SetShell(c, CarlGustafShellInsertEject.ChamberSlideState.In, c.ShellInsertEject.ChamberPoint_Forward.localPosition.z);
		}

		private static void SetShell(CarlGustaf c, CarlGustafShellInsertEject.ChamberSlideState state, float z)
		{
			CarlGustafShellInsertEject s = c.ShellInsertEject;
			if (s == null || c.Chamber == null || !c.Chamber.IsFull || _shellCur == null || _shellTar == null) return;
			_shellCur.SetValue(s, z);
			_shellTar.SetValue(s, z);
			s.CSState = state;
			Vector3 p = c.Chamber.transform.localPosition;
			c.Chamber.transform.localPosition = new Vector3(p.x, p.y, z);
		}
	}
}
