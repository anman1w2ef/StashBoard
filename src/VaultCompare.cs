using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Whether a re-read item differs from what is stored. The game's scan writes where every part is in the world,
	/// so the text is never quite the same twice; positions are compared relative to the item (within 2 mm, about
	/// 0.6 degrees), everything else exactly. A scope slid along its rail or a bag repacked still counts as a change.
	/// </summary>
	internal static class VaultCompare
	{
		private const float PosTol = 0.002f, DirTol = 0.01f, GenTol = 0.002f;

		public static bool Same(string storedJson, VaultFile now)
		{
			string why;
			return Same(storedJson, now, out why);
		}

		/// <summary>why: what differs first (for the log), or null when the same.</summary>
		public static bool Same(string storedJson, VaultFile now, out string why)
		{
			why = "data";
			if (now == null || string.IsNullOrEmpty(storedJson)) return false;
			VaultFile old;
			try { old = JsonUtility.FromJson<VaultFile>(storedJson); }
			catch (Exception) { return false; }
			return Same(old, now, out why);
		}

		public static bool Same(VaultFile old, VaultFile now, out string why)
		{
			why = "objects";
			if (old == null || now == null || old.Objects == null || now.Objects == null || old.Objects.Count != now.Objects.Count) return false;
			for (int i = 0; i < old.Objects.Count; i++)
			{
				VaultObject a = old.Objects[i], b = now.Objects[i];
				if (a == null || b == null) { if (a != b) return false; continue; }
				why = "where object " + i + " is";
				if (a.Index != b.Index || a.IsContainedIn != b.IsContainedIn || a.QuickbeltSlotIndex != b.QuickbeltSlotIndex
					|| a.InSlotOfRootObjectIndex != b.InSlotOfRootObjectIndex || a.InSlotOfElementIndex != b.InSlotOfElementIndex) return false;
				int na = a.Elements == null ? 0 : a.Elements.Count, nb = b.Elements == null ? 0 : b.Elements.Count;
				why = "number of parts";
				if (na != nb) return false;
				if (na == 0) continue;
				// the item itself (first part): its own data; its pose only inside a bag (relative to the bag)
				VaultElement ra = a.Elements[0], rb = b.Elements[0];
				if (ra == null || rb == null) { if (ra != rb) return false; }
				else
				{
					if (ra.ObjectID != rb.ObjectID || ra.Type != rb.Type) { why = "other item"; return false; }
					if (i > 0 && (!Near(ra.PosOffset, rb.PosOffset, PosTol) || !Near(ra.OrientationForward, rb.OrientationForward, DirTol)
						|| !Near(ra.OrientationUp, rb.OrientationUp, DirTol))) { why = ra.ObjectID + ": moved in the bag"; return false; }
					string d0 = DiffData(ra, rb);
					if (d0 != null) { why = ra.ObjectID + ": " + d0; return false; }
				}
				// The other parts (attachments, a magazine): the game may list them in another order each time (modular guns
				// re-sort their mounts), so they are matched by what they are, what they sit on and where (relative to the item).
				bool[] used = new bool[nb];
				for (int ja = 1; ja < na; ja++)
				{
					VaultElement ea = a.Elements[ja];
					if (ea == null) continue;
					string parentA = ParentId(a.Elements, ea);
					int match = -1;
					string closest = "missing";
					for (int jb = 1; jb < nb; jb++)
					{
						VaultElement eb = b.Elements[jb];
						if (used[jb] || eb == null || eb.ObjectID != ea.ObjectID || eb.Type != ea.Type) continue;
						if (ParentId(b.Elements, eb) != parentA) { closest = "attached elsewhere"; continue; }
						if (!Near(ea.PosOffset, eb.PosOffset, PosTol)) { closest = "moved " + Mathf.RoundToInt(Vector3.Distance(ea.PosOffset, eb.PosOffset) * 1000f) + " mm"; continue; }
						string d = DiffData(ea, eb);
						if (d != null) { closest = d; continue; }
						match = jb;
						break;
					}
					if (match < 0) { why = ea.ObjectID + ": " + closest; return false; }
					used[match] = true;
				}
			}
			why = null;
			return true;
		}

		private static string ParentId(List<VaultElement> list, VaultElement e)
		{
			int k = e.ObjectAttachedTo;
			return k >= 0 && k < list.Count && list[k] != null ? list[k].ObjectID : "";
		}

		/// <summary>What a part holds (rounds, its settings, flags); null if the same.</summary>
		private static string DiffData(VaultElement a, VaultElement b)
		{
			if (!SameRounds(a.LoadedRoundsInChambers, b.LoadedRoundsInChambers) || !SameRounds(a.LoadedRoundsInMag, b.LoadedRoundsInMag)) return "rounds";
			if (!SameInts(a.GenericInts, b.GenericInts) || !SameStrings(a.GenericStrings, b.GenericStrings)) return "settings";
			if (!SameVectors(a.GenericVector3s, b.GenericVector3s) || !SameRotations(a.GenericRotations, b.GenericRotations)) return "settings";
			string key = FlagDiff(a.Flags, b.Flags);
			return key == null ? null : "flag " + key;
		}

		private static bool Near(Vector3 a, Vector3 b, float tol)
		{
			return Mathf.Abs(a.x - b.x) <= tol && Mathf.Abs(a.y - b.y) <= tol && Mathf.Abs(a.z - b.z) <= tol;
		}

		private static bool SameRounds(List<FireArmRoundClass> a, List<FireArmRoundClass> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i] != b[i]) return false;
			return true;
		}

		private static bool SameInts(List<int> a, List<int> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i] != b[i]) return false;
			return true;
		}

		private static bool SameStrings(List<string> a, List<string> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i] != b[i]) return false;
			return true;
		}

		private static bool SameVectors(List<Vector3> a, List<Vector3> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (!Near(a[i], b[i], GenTol)) return false;
			return true;
		}

		private static bool SameRotations(List<Quaternion> a, List<Quaternion> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (Quaternion.Angle(a[i], b[i]) > 0.6f) return false;
			return true;
		}

		/// <summary>The first flag that differs (missing on one side or another value); null if all are the same.</summary>
		private static string FlagDiff(SerializableStringDictionary a, SerializableStringDictionary b)
		{
			Dictionary<string, string> da = VaultFlags.Flat(a), db = VaultFlags.Flat(b);
			foreach (KeyValuePair<string, string> kv in da)
			{
				if (VaultFlags.IsBoardFlag(kv.Key)) continue;
				string v;
				if (!db.TryGetValue(kv.Key, out v) || v != kv.Value) return kv.Key;
			}
			foreach (string k in db.Keys) if (!da.ContainsKey(k) && !VaultFlags.IsBoardFlag(k)) return k;
			return null;
		}
	}

	/// <summary>
	/// The game's scan also writes whether a part is locked in place (IsKinematicLocked) or cannot be picked up
	/// (IsPickupLocked). On the board both are set by StashBoard itself (items are held still; while a window is open
	/// they cannot be taken), so they are not part of the item: stored as False, and not counted as a change.
	/// A stored True (earlier versions wrote it when a page was left with a window open) would come back locked.
	/// </summary>
	internal static class VaultFlags
	{
		/// <summary>A part's flags as a plain dictionary (either of the two ways the game keeps them).</summary>
		internal static Dictionary<string, string> Flat(SerializableStringDictionary d)
		{
			Dictionary<string, string> r = new Dictionary<string, string>();
			if (d == null) return r;
			if (d.dictionary != null && d.dictionary.Count > 0)
			{
				foreach (KeyValuePair<string, string> kv in d.dictionary) r[kv.Key] = kv.Value;
				return r;
			}
			if (d._keys != null && d._values != null)
				for (int i = 0; i < d._keys.Length && i < d._values.Length; i++)
					if (d._keys[i] != null) r[d._keys[i]] = d._values[i];
			return r;
		}

		public const string Pickup = "IsPickupLocked", Kinematic = "IsKinematicLocked";

		public static bool IsBoardFlag(string key)
		{
			return key == Pickup || key == Kinematic;
		}

		/// <summary>Sets both flags to False on every part. pickupWasOn: one of them said the part cannot be picked up.</summary>
		public static bool Clean(VaultFile vf, out bool pickupWasOn)
		{
			pickupWasOn = false;
			bool changed = false;
			if (vf == null || vf.Objects == null) return false;
			foreach (VaultObject o in vf.Objects)
			{
				if (o == null || o.Elements == null) continue;
				foreach (VaultElement el in o.Elements)
				{
					if (el == null || el.Flags == null) continue;
					SerializableStringDictionary f = el.Flags;
					if (f.dictionary != null && f.dictionary.Count > 0)
					{
						string v;
						if (f.dictionary.TryGetValue(Pickup, out v) && v != "False") { f.dictionary[Pickup] = "False"; changed = true; if (IsTrue(v)) pickupWasOn = true; }
						if (f.dictionary.TryGetValue(Kinematic, out v) && v != "False") { f.dictionary[Kinematic] = "False"; changed = true; }
					}
					if (f._keys != null && f._values != null)
					{
						for (int i = 0; i < f._keys.Length && i < f._values.Length; i++)
						{
							if (!IsBoardFlag(f._keys[i]) || f._values[i] == "False") continue;
							if (f._keys[i] == Pickup && IsTrue(f._values[i])) pickupWasOn = true;
							f._values[i] = "False";
							changed = true;
						}
					}
				}
			}
			return changed;
		}

		private static bool IsTrue(string v)
		{
			bool b;
			return v != null && bool.TryParse(v, out b) && b;
		}
	}
}
