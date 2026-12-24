using System;
using System.Collections.Generic;
using System.Reflection;
using FistVR;
using HarmonyLib;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The game's Vault format stores which mount an attachment sits on as a number: its place in the gun's list of mounts.
	/// That list is not always the same. Modular Workshop guns build it from their parts (and sort it since 1.3), and
	/// Universal Muzzle Attachment Point adds a muzzle mount of its own to guns that have none yet when they wake up,
	/// which for a Modular Workshop gun depends on when its parts are put on. When the list differs from when the item
	/// was stored, every attachment lands one mount off (sights on the side rail, the muzzle brake inside the handguard),
	/// or the number is past the end of the list and the game's loader stops with an error, leaving the gun loose.
	///
	/// While the game's loader builds an item for StashBoard, each attachment it puts on is checked: the loader has just
	/// placed it where it was stored. If the mount it was given does not reach that place and another mount of the same
	/// kind on the same part does, that mount is used. A stored number past the end gets any mount first (so the loader
	/// does not stop), and the right one by position. Other vault loads (the game's own Vault, scene saves) are left alone.
	/// When the loader stops with an error on a StashBoard item, the error is caught here (the game would leave its loading
	/// flag on) and handed to Board.SpawnFailed, with the part of the file it was at (WhereItStopped, for the log).
	/// </summary>
	internal static class MountFix
	{
		private static FieldInfo _fFile, _fDicGO, _fDicByIndex;
		private static readonly List<FieldInfo> _fObjs = new List<FieldInfo>(); // the VaultObject(s) the loader is at (for the log)
		private static readonly List<FieldInfo> _fMade = new List<FieldInfo>(); // everything that holds what the loader made (cleaned up on an error)
		private static readonly List<object> _stack = new List<object>();
		private static object _cur;                       // the loader routine of a StashBoard item that is running right now
		private static FVRFireArmAttachmentMount _given;  // the mount the loader's GetMount just returned ...
		private static FVRPhysicalObject _givenOwner;     // ... and whose list it came from
		private static bool _givenIsStandIn;              // the stored number was past the end: a stand-in mount was returned
		private static readonly Dictionary<FVRFireArmAttachment, Vector3> _preScale = new Dictionary<FVRFireArmAttachment, Vector3>();
		private static bool _warned;

		// How far (m) an attachment may be from its mount's line and still sit on it; how far off the given one must be to be replaced
		private const float FitsWithin = 0.01f;
		private const float WrongBeyond = 0.015f;

		internal static bool Active { get { return _cur != null; } }

		internal static void Apply(Harmony h)
		{
			Type it = null;
			foreach (Type t in typeof(VaultSystem).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
				if (t.Name.IndexOf("SpawnVaultFileRoutine", StringComparison.Ordinal) >= 0) { it = t; break; }
			if (it == null) throw new Exception("the game's vault loader routine was not found");
			foreach (FieldInfo f in it.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
			{
				if (f.FieldType == typeof(VaultFile) && _fFile == null) _fFile = f;
				else if (f.FieldType == typeof(Dictionary<GameObject, VaultElement>) && _fDicGO == null) _fDicGO = f;
				else if (f.FieldType == typeof(Dictionary<int, GameObject>) && _fDicByIndex == null) _fDicByIndex = f;
				else if (f.FieldType == typeof(VaultObject)) _fObjs.Add(f);
				if (HoldsMadeObjects(f)) _fMade.Add(f);
			}
			if (_fFile == null) throw new Exception("the vault loader routine has no file field");
			MethodInfo moveNext = it.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (moveNext == null) throw new Exception("the vault loader routine has no MoveNext");
			BindingFlags sf = BindingFlags.Static | BindingFlags.NonPublic;
			h.Patch(moveNext, new HarmonyMethod(typeof(MountFix).GetMethod("RoutineEnter", sf)), null, null,
				new HarmonyMethod(typeof(MountFix).GetMethod("RoutineExit", sf)), null);
		}

		// ---------- the loader routine: which item it is building ----------

		private static void RoutineEnter(object __instance)
		{
			_stack.Add(_cur); // first, so RoutineExit always has something to take back
			_cur = null;
			try
			{
				VaultFile f = _fFile.GetValue(__instance) as VaultFile;
				if (Board.IsOurSpawn(f)) _cur = __instance;
			}
			catch (Exception) { }
		}

		private static Exception RoutineExit(object __instance, Exception __exception, ref bool __result)
		{
			bool ours = _cur != null && _cur == __instance;
			if (_stack.Count > 0) { _cur = _stack[_stack.Count - 1]; _stack.RemoveAt(_stack.Count - 1); }
			else _cur = null;
			if (_cur == null) { _given = null; _givenOwner = null; _givenIsStandIn = false; _preScale.Clear(); }
			if (__exception == null || !ours) return __exception;
			// One of StashBoard's items: the loader stopped half-way. Uncaught, the error would leave the game's "loading"
			// flag on, the parts loose in the scene and the board waiting for an item that never comes.
			try
			{
				VaultFile f = _fFile.GetValue(__instance) as VaultFile;
				// Everything it had made goes. The routine keeps a fresh list per object of the file (a bag's contents are
				// objects of their own after the bag), so the last list alone missed the bag: it was left loose and empty
				// on the floor (Kuromi, 1.3.2, 2026-12-09). The lists of the whole file are read too (1.3.3-a11).
				List<GameObject> objs = new List<GameObject>();
				foreach (FieldInfo fi in _fMade)
				{
					try { AddMade(fi.GetValue(__instance), objs); }
					catch (Exception) { }
				}
				try { GM.IsLoadingVaultFile = false; } catch (Exception) { }
				Board.SpawnFailed(f, __exception, objs, WhereItStopped(__instance, f));
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Cleaning up after a failed load did not work: " + ex.Message);
			}
			__result = false;
			return null;
		}

		/// <summary>A field of the loader routine that holds objects it made: a GameObject or item, or a list, array or table of them.</summary>
		private static bool HoldsMadeObjects(FieldInfo f)
		{
			Type t = f.FieldType;
			if (f.Name.StartsWith("$", StringComparison.Ordinal) || t.IsValueType) return false; // its foreach enumerators
			if (IsMadeType(t)) return true;
			if (t.IsArray) return IsMadeType(t.GetElementType());
			if (!t.IsGenericType || !typeof(System.Collections.IEnumerable).IsAssignableFrom(t)) return false;
			foreach (Type a in t.GetGenericArguments()) if (IsMadeType(a)) return true;
			return false;
		}

		private static bool IsMadeType(Type t)
		{
			return t == typeof(GameObject) || typeof(FVRPhysicalObject).IsAssignableFrom(t);
		}

		private static void AddMade(object v, List<GameObject> into)
		{
			if (v == null) return;
			GameObject g = v as GameObject;
			if (g == null)
			{
				Component c = v as Component;
				if (c != null) g = c.gameObject;
			}
			if (g != null)
			{
				if (!into.Contains(g)) into.Add(g);
				return;
			}
			System.Collections.IDictionary d = v as System.Collections.IDictionary;
			if (d != null)
			{
				foreach (object k in d.Keys) AddMade(k, into);
				foreach (object x in d.Values) AddMade(x, into);
				return;
			}
			System.Collections.IEnumerable e = v as System.Collections.IEnumerable;
			if (e != null && !(v is string)) foreach (object x in e) AddMade(x, into);
		}

		/// <summary>
		/// For the log: the part of the file the loader was building when it stopped, e.g. "object 2 of 4: ModulGlock17 (+12
		/// parts)" (a bag's contents are objects of their own after the bag). Null if it cannot be told.
		/// </summary>
		private static string WhereItStopped(object routine, VaultFile f)
		{
			try
			{
				List<string> at = new List<string>();
				List<VaultObject> seen = new List<VaultObject>();
				foreach (FieldInfo fi in _fObjs)
				{
					VaultObject vo = fi.GetValue(routine) as VaultObject;
					if (vo == null || seen.Contains(vo)) continue;
					seen.Add(vo);
					int n = vo.Elements != null ? vo.Elements.Count : 0;
					string id = n > 0 && vo.Elements[0] != null ? vo.Elements[0].ObjectID : "?";
					int i = f != null && f.Objects != null ? f.Objects.IndexOf(vo) : -1;
					at.Add((i >= 0 ? "object " + (i + 1) + " of " + f.Objects.Count + ": " : "") + id + (n > 1 ? " (+" + (n - 1) + " part(s))" : ""));
				}
				return at.Count > 0 ? string.Join(" / ", at.ToArray()) : null;
			}
			catch (Exception) { return null; }
		}

		// ---------- called from the patches below ----------

		/// <summary>The loader asks for mount number <paramref name="index"/> of <paramref name="g"/>. False: the game's own answer is used.</summary>
		internal static bool GetMount(GameObject g, int index, ref FVRFireArmAttachmentMount result)
		{
			_given = null; _givenOwner = null; _givenIsStandIn = false;
			FVRPhysicalObject o = g != null ? g.GetComponent<FVRPhysicalObject>() : null;
			List<FVRFireArmAttachmentMount> ms = o != null ? o.AttachmentMounts : null;
			if (ms == null || ms.Count == 0) return false;
			if (index >= 0 && index < ms.Count && ms[index] != null)
			{
				_given = ms[index];
				_givenOwner = o;
				return false;
			}
			FVRFireArmAttachmentMount any = null;
			foreach (FVRFireArmAttachmentMount m in ms) if (m != null) { any = m; break; }
			if (any == null) return false;
			_given = any;
			_givenOwner = o;
			_givenIsStandIn = true;
			result = any;
			return true;
		}

		internal static void BeforeScale(FVRFireArmAttachment a)
		{
			if (a != null && !_preScale.ContainsKey(a)) _preScale[a] = a.transform.localScale;
		}

		/// <summary>The mount the loader is about to put <paramref name="a"/> on: the given one, or the one at the place it was stored.</summary>
		internal static FVRFireArmAttachmentMount Pick(FVRFireArmAttachment a, FVRFireArmAttachmentMount given)
		{
			bool standIn = _givenIsStandIn && given == _given;
			FVRPhysicalObject owner = given != null && given == _given ? _givenOwner : null;
			_given = null; _givenOwner = null; _givenIsStandIn = false;
			Vector3 scale = Vector3.one;
			bool scaled = a != null && _preScale.TryGetValue(a, out scale);
			if (a != null) _preScale.Remove(a);
			try
			{
				if (a == null || given == null || owner == null || owner.AttachmentMounts == null || !IsLoaderPart(a)) return given;
				Vector3 p = a.transform.position;
				Vector3 up = a.transform.up;
				float s0 = given.Type == a.Type ? Score(given, p, up) : float.MaxValue;
				FVRFireArmAttachmentMount best = null;
				float sb = float.MaxValue;
				foreach (FVRFireArmAttachmentMount c in owner.AttachmentMounts)
				{
					if (c == null || c.Type != a.Type) continue;
					float s = Score(c, p, up);
					if (s < sb) { sb = s; best = c; }
				}
				if (best == null || best == given) return given;
				if (!standIn && !(s0 > WrongBeyond && sb < FitsWithin)) return given;
				// the loader already sized the part for the mount it was given: size it for this one
				if (a.CanScaleToMount)
				{
					if (best.CanThisRescale()) a.ScaleToMount(best);
					else if (scaled) a.transform.localScale = scale;
				}
				int i0 = owner.AttachmentMounts.IndexOf(given), i1 = owner.AttachmentMounts.IndexOf(best);
				string what = (a.ObjectWrapper != null ? a.ObjectWrapper.ItemID : a.name) + " " + (standIn ? "#?" : "#" + i0) + " -> #" + i1
					+ " (" + (standIn ? "stored number past the end" : Cm(s0) + " off") + ", now " + Cm(sb) + ")";
				Board.NoteMountFix(_fFile.GetValue(_cur) as VaultFile, what);
				return best;
			}
			catch (Exception ex)
			{
				if (!_warned) StashBoardPlugin.Log.LogWarning("Checking an attachment's mount failed: " + ex.Message);
				_warned = true;
				return given;
			}
		}

		private static string Cm(float m)
		{
			return m > 100f ? "wrong kind" : (m * 100f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " cm";
		}

		/// <summary>Is this one of the parts the loader itself is putting together (not one a gun's own script attaches)?</summary>
		private static bool IsLoaderPart(FVRFireArmAttachment a)
		{
			if (_cur == null || _fDicGO == null) return _cur != null;
			Dictionary<GameObject, VaultElement> d = _fDicGO.GetValue(_cur) as Dictionary<GameObject, VaultElement>;
			return d == null || d.ContainsKey(a.gameObject);
		}

		/// <summary>How far the point is from the mount's line (m), plus a little when the part faces another way.</summary>
		private static float Score(FVRFireArmAttachmentMount m, Vector3 p, Vector3 up)
		{
			Vector3 a = m.Point_Front != null ? m.Point_Front.position : m.transform.position;
			Vector3 b = m.Point_Rear != null ? m.Point_Rear.position : a;
			Vector3 ab = b - a;
			float len2 = ab.sqrMagnitude;
			float t = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
			float d = Vector3.Distance(p, a + ab * t);
			return d + 0.002f * (1f - Vector3.Dot(up, m.transform.up));
		}
	}

	internal static class MountFixPatches
	{
		[HarmonyPatch(typeof(VaultSystem), "GetMount")]
		[HarmonyPrefix]
		private static bool GetMountPrefix(GameObject g, int index, ref FVRFireArmAttachmentMount __result)
		{
			if (!MountFix.Active) return true;
			try { return !MountFix.GetMount(g, index, ref __result); }
			catch (Exception) { return true; }
		}

		[HarmonyPatch(typeof(FVRFireArmAttachment), "ScaleToMount")]
		[HarmonyPrefix]
		private static void ScaleToMountPrefix(FVRFireArmAttachment __instance)
		{
			if (MountFix.Active) MountFix.BeforeScale(__instance);
		}

		[HarmonyPatch(typeof(FVRFireArmAttachment), "AttachToMount")]
		[HarmonyPrefix]
		private static void AttachToMountPrefix(FVRFireArmAttachment __instance, ref FVRFireArmAttachmentMount m)
		{
			if (MountFix.Active) m = MountFix.Pick(__instance, m);
		}
	}
}
