using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Keeps what the game's Vault format forgets:
	/// - moving parts such as folding stocks (vanilla FVRFoldingStockXAxis / YAxis, and mod scripts with "Fold" in their name):
	///   their own fields and the pose of the pieces they move;
	/// - the rounds left in an M134 ammo box (MinigunBox counts them itself; the Vault format only keeps the 10 it shows);
	/// - rounds held together as a stack (palmed rounds);
	/// - that a round was fired: the Vault format only keeps its kind, so a casing came back as a live round. Also for the
	///   casings in a speedloader (drums of revolving shotguns, moon clips) and in the chambers of revolvers and break-action guns,
	///   and for all of these in the slots of a bag;
	/// - that a break-action gun is open, and how far (BreakOpen.cs).
	/// </summary>
	public static class ItemState
	{
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static readonly HashSet<string> _loggedTypes = new HashSet<string>();

		private static bool IsMovingPart(Type t)
		{
			return IsMovingPartName(t.Name);
		}

		/// <summary>
		/// Scripts whose state is kept: folding / sliding / telescoping stocks and flip sights.
		/// "Fold" in the name (vanilla FVRFoldingStock*, mods), vanilla ShotgunMoveableStock (FAL, XM8 ...), the mod scripts
		/// MovableWeaponPart (ModulSCAR / G36 / M4 / MCX ...) and MovableObjectPart (MSBS), and the vanilla flip sights.
		/// Not ManipulateObject: it only makes visual parts follow others (bolts, triggers).
		/// </summary>
		public static bool IsMovingPartName(string n)
		{
			if (string.IsNullOrEmpty(n)) return false;
			if (n == "MovableWeaponPart" || n == "MovableObjectPart" || n == "ShotgunMoveableStock" || n == "FlipSight" || n == "AR15HandleSightFlipper") return true;
			if (n == "MinigunBox") return true; // only its round count (CaptureParts)
			if (n == "FVRFireArmRound" || n == "Speedloader" || n == ChambersType) return true; // only casings (CaptureParts)
			if (n == BreakOpen.PartType) return true;
			if (n.IndexOf("Folder", StringComparison.OrdinalIgnoreCase) >= 0) return false;
			return n.IndexOf("Fold", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		/// <summary>Stored parts that are put back (older data may hold others).</summary>
		public static int ApplicableParts(List<PartState> parts)
		{
			int n = 0;
			if (parts != null) foreach (PartState ps in parts) if (ps != null && IsMovingPartName(ps.Type)) n++;
			return n;
		}

		/// <summary>Fields declared by the part's own script(s), not by the game's interaction base classes.</summary>
		private static IEnumerable<FieldInfo> PartFields(Type t)
		{
			for (Type cur = t; cur != null; cur = cur.BaseType)
			{
				if (cur == typeof(FVRInteractiveObject) || cur == typeof(FVRPhysicalObject) || cur == typeof(FVRFireArmAttachment) || cur == typeof(FVRFireArmAttachmentInterface)
					|| cur == typeof(MonoBehaviour) || cur == typeof(Behaviour) || cur == typeof(Component) || cur == typeof(UnityEngine.Object))
					yield break;
				foreach (FieldInfo f in cur.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					if (f.IsInitOnly || f.IsLiteral) continue;
					yield return f;
				}
			}
		}

		private static string RelPath(Transform root, Transform t)
		{
			if (t == root) return "";
			List<string> parts = new List<string>();
			for (Transform c = t; c != null && c != root; c = c.parent) parts.Add(c.name);
			parts.Reverse();
			return string.Join("/", parts.ToArray());
		}

		// ---------- moving parts ----------

		public static List<PartState> CaptureParts(FVRPhysicalObject root)
		{
			List<PartState> list = new List<PartState>();
			if (root == null) return list;
			try
			{
				PartState chambers = CaptureChambers(root);
				if (chambers != null) list.Add(chambers);
				PartState open = BreakOpen.Capture(root);
				if (open != null) list.Add(open);
				foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
				{
					if (mb == null) continue;
					Type t = mb.GetType();
					if (!IsMovingPart(t)) continue;
					MinigunBox box = mb as MinigunBox;
					if (box != null)
					{
						// M134 ammo box: only the rounds left (not the magazine's own fields)
						PartState bs = new PartState { Path = RelPath(root.transform, mb.transform), Type = t.Name };
						bs.Index = Array.IndexOf(mb.GetComponents(t), mb);
						bs.Values.Add("i:NumBulletsLeft=" + box.NumBulletsLeft.ToString(Inv));
						list.Add(bs);
						continue;
					}
					if (mb is FVRFireArmRound || mb is Speedloader)
					{
						// a casing / a speedloader with casings in it; nothing to keep for live rounds
						PartState cs = mb.transform == root.transform ? CaptureCasings(mb) : null;
						if (cs != null) list.Add(cs);
						continue;
					}
					PartState ps = new PartState { Path = RelPath(root.transform, mb.transform), Type = t.Name };
					Component[] same = mb.GetComponents(t);
					ps.Index = Array.IndexOf(same, mb);
					if (mb.transform != root.transform)
					{
						// the part's own position (sliding stocks move themselves)
						Vector3 sp = mb.transform.localPosition;
						Quaternion sq = mb.transform.localRotation;
						ps.Values.Add("t:@self=" + F(sp.x) + "," + F(sp.y) + "," + F(sp.z) + "," + F(sq.x) + "," + F(sq.y) + "," + F(sq.z) + "," + F(sq.w));
					}
					foreach (FieldInfo f in PartFields(t))
					{
						object v = f.GetValue(mb);
						Type ft = f.FieldType;
						if (ft == typeof(bool)) ps.Values.Add("b:" + f.Name + "=" + ((bool)v ? "1" : "0"));
						else if (ft == typeof(int)) ps.Values.Add("i:" + f.Name + "=" + ((int)v).ToString(Inv));
						else if (ft == typeof(float)) ps.Values.Add("f:" + f.Name + "=" + ((float)v).ToString("R", Inv));
						else if (ft.IsEnum) ps.Values.Add("e:" + f.Name + "=" + Convert.ToInt32(v, Inv).ToString(Inv));
						else if (ft == typeof(Vector3))
						{
							Vector3 a = (Vector3)v;
							ps.Values.Add("v:" + f.Name + "=" + F(a.x) + "," + F(a.y) + "," + F(a.z));
						}
						else if (ft == typeof(Quaternion))
						{
							Quaternion a = (Quaternion)v;
							ps.Values.Add("q:" + f.Name + "=" + F(a.x) + "," + F(a.y) + "," + F(a.z) + "," + F(a.w));
						}
						else if (ft == typeof(GameObject) || ft == typeof(Transform))
						{
							GameObject go = v as GameObject;
							Transform tr = go != null ? go.transform : v as Transform;
							if (tr == null || tr == root.transform || !tr.IsChildOf(root.transform)) continue;
							Vector3 p = tr.localPosition;
							Quaternion q = tr.localRotation;
							ps.Values.Add("t:" + f.Name + "=" + F(p.x) + "," + F(p.y) + "," + F(p.z) + "," + F(q.x) + "," + F(q.y) + "," + F(q.z) + "," + F(q.w));
						}
					}
					if (ps.Values.Count > 0) list.Add(ps);
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not read moving parts of " + root.name + ": " + ex.Message);
			}
			try { CaptureInside(root, list); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not read the casings inside " + root.name + ": " + ex.Message); }
			return list;
		}

		private static string F(float v) { return v.ToString("R", Inv); }

		/// <summary>
		/// A fired round, or every chamber of a speedloader with fired rounds in it: "-" empty, "L3" live, "S3" fired (3 = the
		/// kind of round). All chambers, not only the fired ones: the game's loader does not keep which chamber a round was in.
		/// Null if nothing in it was fired.
		/// </summary>
		private static PartState CaptureCasings(MonoBehaviour mb)
		{
			FVRFireArmRound round = mb as FVRFireArmRound;
			string val = null;
			if (round != null)
			{
				if (round.IsSpent) val = "b:Spent=1";
			}
			else
			{
				Speedloader sl = mb as Speedloader;
				if (sl == null || sl.Chambers == null) return null;
				bool any = false;
				List<string> l = new List<string>();
				foreach (SpeedloaderChamber c in sl.Chambers)
				{
					if (c == null || !c.IsLoaded) { l.Add("-"); continue; }
					if (c.IsSpent) any = true;
					l.Add(ChamberMark(c.IsSpent, c.LoadedClass));
				}
				if (any) val = ChambersKey + string.Join(",", l.ToArray());
			}
			if (val == null) return null;
			PartState ps = new PartState { Path = "", Type = mb.GetType().Name, Index = Array.IndexOf(mb.GetComponents(mb.GetType()), mb) };
			ps.Values.Add(val);
			return ps;
		}

		private static void RestoreCasings(MonoBehaviour target, List<string> values)
		{
			FVRFireArmRound round = target as FVRFireArmRound;
			if (round != null)
			{
				if (values.Contains("b:Spent=1") && !round.IsSpent) round.Fire(); // only marks it fired and shows the casing
				return;
			}
			Speedloader sl = target as Speedloader;
			if (sl == null || sl.Chambers == null) return;
			string[] st = ChamberMarks(values);
			if (st == null || st.Length != sl.Chambers.Count) return; // not the speedloader it was stored as: left as loaded
			for (int i = 0; i < st.Length; i++)
			{
				SpeedloaderChamber c = sl.Chambers[i];
				if (c == null) continue;
				bool spent;
				FireArmRoundClass cls;
				bool loaded = ReadMark(st[i], out spent, out cls);
				if (c.IsLoaded == loaded && (!loaded || (c.IsSpent == spent && c.LoadedClass == cls))) continue;
				if (!loaded) { c.IsSpent = false; c.Unload(); }
				else if (spent) c.LoadEmpty(cls, false);
				else c.Load(cls, false);
				c.UpdateViz();
			}
		}

		// ---------- casings in a gun's chambers ----------

		// Type of the stored state of a gun's chambers. Not a script's name ('@'): it belongs to the gun, whatever its class is called.
		private const string ChambersType = "@Chambers";
		private const string ChambersKey = "c:Chambers=";

		private static string ChamberMark(bool spent, FireArmRoundClass cls)
		{
			return (spent ? "S" : "L") + ((int)cls).ToString(Inv);
		}

		/// <summary>False: the chamber was empty.</summary>
		private static bool ReadMark(string mark, out bool spent, out FireArmRoundClass cls)
		{
			int n = 0;
			bool loaded = mark.Length > 1 && int.TryParse(mark.Substring(1), NumberStyles.Integer, Inv, out n);
			spent = loaded && mark[0] == 'S';
			cls = (FireArmRoundClass)n;
			return loaded;
		}

		private static string[] ChamberMarks(List<string> values)
		{
			if (values != null)
				foreach (string s in values)
					if (s != null && s.StartsWith(ChambersKey, StringComparison.Ordinal)) return s.Substring(ChambersKey.Length).Split(',');
			return null;
		}

		/// <summary>Fired rounds among those the Vault data of an item lists as loaded (its chambers, or a speedloader's).</summary>
		public static int StoredSpent(List<PartState> parts)
		{
			int n = 0;
			if (parts != null)
				foreach (PartState ps in parts)
				{
					if (ps == null || (ps.Type != ChambersType && ps.Type != "Speedloader")) continue;
					string[] marks = ChamberMarks(ps.Values);
					if (marks != null) foreach (string m in marks) if (m.Length > 1 && m[0] == 'S') n++;
				}
			return n;
		}

		/// <summary>Rounds in a stored M134 box (or in the one of a stored M134); -1: there is none.</summary>
		public static int StoredBoxRounds(List<PartState> parts)
		{
			const string key = "i:NumBulletsLeft=";
			if (parts != null)
				foreach (PartState ps in parts)
				{
					if (ps == null || ps.Type != "MinigunBox" || ps.Values == null) continue;
					foreach (string v in ps.Values)
					{
						int n;
						if (v != null && v.StartsWith(key, StringComparison.Ordinal) && int.TryParse(v.Substring(key.Length), NumberStyles.Integer, Inv, out n)) return Mathf.Max(0, n);
					}
				}
			return -1;
		}

		/// <summary>
		/// The guns whose GetChamberRoundList lists fired rounds too, so the game stores them like live ones. Other guns leave
		/// them out: there a casing is gone when the gun comes back.
		/// </summary>
		private static bool ListsCasings(FVRFireArm fa)
		{
			return fa is Revolver || fa is SingleActionRevolver || fa is BreakActionWeapon || fa is Derringer || fa is LAPD2019;
		}

		/// <summary>
		/// Every chamber of a gun with a casing in it, as for speedloaders. Null if nothing in it was fired. All chambers: the
		/// game's loader fills them from the first one on, so with an empty one in between the rounds move up.
		/// </summary>
		private static PartState CaptureChambers(FVRPhysicalObject root)
		{
			FVRFireArm fa = root as FVRFireArm;
			if (fa == null || !ListsCasings(fa)) return null;
			List<FVRFireArmChamber> chs = fa.GetChambers();
			if (chs == null) return null;
			bool any = false;
			List<string> l = new List<string>();
			foreach (FVRFireArmChamber c in chs)
			{
				FVRFireArmRound r = c != null && c.IsFull ? c.GetRound() : null;
				if (r == null) { l.Add("-"); continue; }
				if (c.IsSpent) any = true; // only counts while full: emptying a chamber does not reset it
				l.Add(ChamberMark(c.IsSpent, r.RoundClass));
			}
			if (!any) return null;
			PartState ps = new PartState { Path = "", Type = ChambersType, Index = 0 };
			ps.Values.Add(ChambersKey + string.Join(",", l.ToArray()));
			return ps;
		}

		private static void RestoreChambers(FVRFireArm fa, List<string> values)
		{
			List<FVRFireArmChamber> chs = fa.GetChambers();
			string[] st = ChamberMarks(values);
			if (chs == null || st == null || st.Length != chs.Count) return; // another number of chambers than stored: left as loaded
			for (int i = 0; i < st.Length; i++)
			{
				FVRFireArmChamber c = chs[i];
				if (c == null) continue;
				bool spent;
				FireArmRoundClass cls;
				if (!ReadMark(st[i], out spent, out cls))
				{
					if (c.IsFull) c.Unload();
					continue;
				}
				FVRFireArmRound r = c.IsFull ? c.GetRound() : null;
				// the chamber's round is the prefab itself: it must not be fired, only the chamber
				if (r == null || r.RoundClass != cls || (c.IsSpent && !spent)) c.Autochamber(cls);
				if (spent) c.Fire(); // only marks it fired and shows the casing
			}
		}

		// ---------- casings in a bag's slots ----------

		// Path of something in the item's slots: "@in/s2" is in slot 2, "@in/s2/s0" in slot 0 of that; "m1.0" = the first
		// attachment on mount 1 (a pouch with slots). By number: several things in a bag have the same name.
		private const string InsidePath = "@in/";
		private const string ItemKey = "s:Item=";

		private static void CollectInside(FVRPhysicalObject o, string path, Dictionary<string, FVRPhysicalObject> into, HashSet<FVRPhysicalObject> seen, int depth)
		{
			if (o == null || depth > 8 || !seen.Add(o)) return;
			if (o.Slots != null)
				for (int i = 0; i < o.Slots.Length; i++)
				{
					FVRPhysicalObject c = o.Slots[i] != null ? o.Slots[i].CurObject : null;
					if (c == null || c.IsHeld || seen.Contains(c)) continue;
					string p = path + "s" + i.ToString(Inv);
					into[p] = c;
					CollectInside(c, p + "/", into, seen, depth + 1);
				}
			if (o.AttachmentMounts != null)
				for (int i = 0; i < o.AttachmentMounts.Count; i++)
				{
					FVRFireArmAttachmentMount m = o.AttachmentMounts[i];
					if (m == null || m.AttachmentsList == null) continue;
					for (int j = 0; j < m.AttachmentsList.Count; j++)
						CollectInside(m.AttachmentsList[j], path + "m" + i.ToString(Inv) + "." + j.ToString(Inv) + "/", into, seen, depth + 1);
				}
		}

		private static Dictionary<string, FVRPhysicalObject> Inside(FVRPhysicalObject root)
		{
			Dictionary<string, FVRPhysicalObject> d = new Dictionary<string, FVRPhysicalObject>();
			CollectInside(root, InsidePath, d, new HashSet<FVRPhysicalObject>(), 0);
			return d;
		}

		private static string ItemIdOf(FVRPhysicalObject o)
		{
			return o.ObjectWrapper != null && o.ObjectWrapper.ItemID != null ? o.ObjectWrapper.ItemID : "";
		}

		/// <summary>Casings, speedloaders and guns with casings in them, in the slots of a bag. Only the casings are kept of these.</summary>
		private static void CaptureInside(FVRPhysicalObject root, List<PartState> list)
		{
			foreach (KeyValuePair<string, FVRPhysicalObject> kv in Inside(root))
			{
				PartState ps = null;
				if (kv.Value is FVRFireArm) ps = CaptureChambers(kv.Value);
				else if ((kv.Value is FVRFireArmRound || kv.Value is Speedloader) && IsMovingPart(kv.Value.GetType())) ps = CaptureCasings(kv.Value);
				if (ps == null) continue;
				ps.Path = kv.Key;
				ps.Values.Add(ItemKey + ItemIdOf(kv.Value));
				list.Add(ps);
			}
		}

		/// <summary>True if the thing is in that slot (and is the one it was).</summary>
		private static bool RestoreInside(Dictionary<string, FVRPhysicalObject> inside, PartState ps, bool again)
		{
			FVRPhysicalObject c;
			if (!inside.TryGetValue(ps.Path, out c) || c == null || !ps.Values.Contains(ItemKey + ItemIdOf(c))) return false;
			FVRFireArm gun = c as FVRFireArm;
			if (ps.Type == ChambersType)
			{
				if (gun == null) return false;
				if (!again) RestoreChambers(gun, ps.Values);
				return true;
			}
			if (gun != null || c.GetType().Name != ps.Type) return false;
			if (!again) RestoreCasings(c, ps.Values);
			return true;
		}

		/// <summary>
		/// Put moving parts back the way they were stored. Returns how many of the stored parts were found.
		/// <paramref name="again"/>: not the first time since the item was loaded. Rounds in speedloaders and chambers are left
		/// as they are then (the player may have taken some out meanwhile), and so is an open break-action gun.
		/// </summary>
		public static int RestoreParts(FVRPhysicalObject root, List<PartState> parts, bool again = false)
		{
			if (root == null || parts == null || parts.Count == 0) return 0;
			int found = 0;
			Dictionary<string, FVRPhysicalObject> inside = null;
			foreach (PartState ps in parts)
			{
				if (ps == null || !IsMovingPartName(ps.Type)) continue; // e.g. ManipulateObject in older data: not put back
				try
				{
					if (ps.Path != null && ps.Path.StartsWith(InsidePath, StringComparison.Ordinal))
					{
						if (inside == null) inside = Inside(root);
						if (RestoreInside(inside, ps, again)) found++;
						continue;
					}
					if (ps.Type == ChambersType)
					{
						FVRFireArm gun = root as FVRFireArm;
						if (gun == null) continue;
						found++;
						if (!again) RestoreChambers(gun, ps.Values);
						continue;
					}
					if (ps.Type == BreakOpen.PartType)
					{
						BreakActionWeapon ba = root as BreakActionWeapon;
						if (ba == null) continue;
						found++;
						if (!again) BreakOpen.Restore(ba, ps.Values);
						continue;
					}
					Transform t = string.IsNullOrEmpty(ps.Path) ? root.transform : root.transform.Find(ps.Path);
					if (t == null) continue;
					MonoBehaviour target = null;
					int n = 0;
					foreach (MonoBehaviour mb in t.GetComponents<MonoBehaviour>())
					{
						if (mb == null || mb.GetType().Name != ps.Type) continue;
						if (n++ == ps.Index) { target = mb; break; }
					}
					if (target == null) continue;
					found++;
					if (target is FVRFireArmRound || target is Speedloader)
					{
						if (!again) RestoreCasings(target, ps.Values);
						continue;
					}
					Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>();
					foreach (FieldInfo f in PartFields(target.GetType())) if (!fields.ContainsKey(f.Name)) fields[f.Name] = f;
					foreach (string s in ps.Values)
					{
						int colon = s.IndexOf(':'), eq = s.IndexOf('=');
						if (colon != 1 || eq < 0) continue;
						char kind = s[0];
						string name = s.Substring(2, eq - 2);
						string val = s.Substring(eq + 1);
						if (name == "@self")
						{
							string[] a = val.Split(',');
							if (a.Length == 7 && target.transform != root.transform)
							{
								target.transform.localPosition = new Vector3(float.Parse(a[0], Inv), float.Parse(a[1], Inv), float.Parse(a[2], Inv));
								target.transform.localRotation = new Quaternion(float.Parse(a[3], Inv), float.Parse(a[4], Inv), float.Parse(a[5], Inv), float.Parse(a[6], Inv));
							}
							continue;
						}
						FieldInfo f;
						if (!fields.TryGetValue(name, out f)) continue;
						switch (kind)
						{
							case 'b': if (f.FieldType == typeof(bool)) f.SetValue(target, val == "1"); break;
							case 'i': if (f.FieldType == typeof(int)) f.SetValue(target, int.Parse(val, Inv)); break;
							case 'f': if (f.FieldType == typeof(float)) f.SetValue(target, float.Parse(val, Inv)); break;
							case 'e': if (f.FieldType.IsEnum) f.SetValue(target, Enum.ToObject(f.FieldType, int.Parse(val, Inv))); break;
							case 'v':
								{
									string[] a = val.Split(',');
									if (f.FieldType == typeof(Vector3) && a.Length == 3)
										f.SetValue(target, new Vector3(float.Parse(a[0], Inv), float.Parse(a[1], Inv), float.Parse(a[2], Inv)));
									break;
								}
							case 'q':
								{
									string[] a = val.Split(',');
									if (f.FieldType == typeof(Quaternion) && a.Length == 4)
										f.SetValue(target, new Quaternion(float.Parse(a[0], Inv), float.Parse(a[1], Inv), float.Parse(a[2], Inv), float.Parse(a[3], Inv)));
									break;
								}
							case 't':
								{
									object fv = f.GetValue(target);
									GameObject go = fv as GameObject;
									Transform tr = go != null ? go.transform : fv as Transform;
									string[] a = val.Split(',');
									if (tr == null || a.Length != 7) break;
									tr.localPosition = new Vector3(float.Parse(a[0], Inv), float.Parse(a[1], Inv), float.Parse(a[2], Inv));
									tr.localRotation = new Quaternion(float.Parse(a[3], Inv), float.Parse(a[4], Inv), float.Parse(a[5], Inv), float.Parse(a[6], Inv));
									break;
								}
						}
					}
					// Vanilla folding stocks: the gun's "stock in use" flag follows the stock position
					FVRFoldingStockYAxis y = target as FVRFoldingStockYAxis;
					if (y != null && y.FireArm != null) y.FireArm.HasActiveShoulderStock = y.m_curPos == FVRFoldingStockYAxis.StockPos.Open;
					FVRFoldingStockXAxis x = target as FVRFoldingStockXAxis;
					if (x != null && x.FireArm != null) x.FireArm.HasActiveShoulderStock = x.m_curPos == FVRFoldingStockXAxis.StockPos.Open;
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogWarning("Could not restore " + ps.Type + " on " + root.name + ": " + ex.Message);
				}
			}
			return found;
		}

		/// <summary>Once per item type: which scripts it has, so unknown stock/part scripts can be added later.</summary>
		public static void LogScripts(FVRPhysicalObject root, int partCount)
		{
			if (root == null || root.ObjectWrapper == null || !_loggedTypes.Add(root.ObjectWrapper.ItemID)) return;
			try
			{
				HashSet<string> names = new HashSet<string>();
				foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
					if (mb != null) names.Add(mb.GetType().Name);
				List<string> l = new List<string>(names);
				l.Sort();
				StashBoardPlugin.Detail("Parts: " + root.ObjectWrapper.ItemID + ": " + partCount + " moving part(s) kept. Scripts: " + string.Join(", ", l.ToArray()));
			}
			catch (Exception)
			{
				// diagnostics only
			}
		}

		/// <summary>A stored fired round (a casing).</summary>
		public static bool IsSpentRound(StashEntry e)
		{
			if (e == null || e.Parts == null) return false;
			foreach (PartState p in e.Parts)
				if (p != null && string.IsNullOrEmpty(p.Path) && p.Type == "FVRFireArmRound" && p.Values != null && p.Values.Contains("b:Spent=1")) return true;
			return false;
		}

		// ---------- round stacks ----------

		public static List<string> CaptureProxies(FVRPhysicalObject o)
		{
			List<string> list = new List<string>();
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || r.ProxyRounds == null) return list;
			foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds)
				if (p != null && p.ObjectWrapper != null && !string.IsNullOrEmpty(p.ObjectWrapper.ItemID))
					list.Add(p.ObjectWrapper.ItemID + "|" + ((int)p.Class).ToString(Inv));
			return list;
		}

		/// <summary>Give a freshly loaded round its stack back. Returns how many rounds were added.</summary>
		public static int RestoreProxies(FVRPhysicalObject o, List<string> proxies)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || proxies == null || proxies.Count == 0) return 0;
			if (r.ProxyRounds != null && r.ProxyRounds.Count > 0) return 0; // already has them
			int added = 0;
			foreach (string s in proxies)
			{
				int bar = s.LastIndexOf('|');
				if (bar <= 0) continue;
				FVRObject fo;
				if (!IM.OD.TryGetValue(s.Substring(0, bar), out fo) || fo == null) continue;
				int cls;
				if (!int.TryParse(s.Substring(bar + 1), NumberStyles.Integer, Inv, out cls)) continue;
				try
				{
					r.AddProxy((FireArmRoundClass)cls, fo);
					added++;
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogWarning("Could not add a round to the stack: " + ex.Message);
					break;
				}
			}
			if (added > 0) r.UpdateProxyDisplay();
			return added;
		}

		/// <summary>
		/// The rounds held with this one at the size they have when it is full size (fullScale: its own scale then). The game makes each
		/// at full world size and parents it keeping that size (AddProxy), so one added while the stack is shrunk on a card would show
		/// too big once the stack is full size again (and too big on the card).
		/// </summary>
		public static void FixProxyScale(FVRFireArmRound r, Vector3 fullScale)
		{
			if (r == null || r.ProxyRounds == null) return;
			Vector3 s = new Vector3(1f / Mathf.Max(1e-4f, Mathf.Abs(fullScale.x)), 1f / Mathf.Max(1e-4f, Mathf.Abs(fullScale.y)), 1f / Mathf.Max(1e-4f, Mathf.Abs(fullScale.z)));
			foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds)
				if (p != null && p.GO != null) p.GO.transform.localScale = s;
		}

		/// <summary>
		/// The rounds held with this one in a line below it, as the game lays a stack that is not held, but spaced and sized as at full
		/// size (fullScale: its own scale then). The game places them in world units (PalmingDimensions), so on a stack shown bigger or
		/// smaller on the board they would end up too close or too far apart, there and later in the hand.
		/// </summary>
		public static void LayProxies(FVRFireArmRound r, Vector3 fullScale)
		{
			if (r == null || r.ProxyRounds == null || r.ProxyRounds.Count == 0) return;
			r.UpdateProxyDisplay(); // meshes and materials (the positions are set again below)
			float sy = Mathf.Max(1e-4f, Mathf.Abs(fullScale.y));
			Vector3 s = new Vector3(1f / Mathf.Max(1e-4f, Mathf.Abs(fullScale.x)), 1f / sy, 1f / Mathf.Max(1e-4f, Mathf.Abs(fullScale.z)));
			for (int i = 0; i < r.ProxyRounds.Count; i++)
			{
				FVRFireArmRound.ProxyRound p = r.ProxyRounds[i];
				if (p == null || p.GO == null) continue;
				Transform t = p.GO.transform;
				t.localPosition = new Vector3(0f, -r.PalmingDimensions.y * (i + 2) / sy, 0f);
				t.localRotation = Quaternion.identity;
				t.localScale = s;
			}
		}

		/// <summary>Show only the first "keep" rounds held with this one (the others stay in the stored data).</summary>
		public static void TrimProxies(FVRFireArmRound r, int keep)
		{
			if (r == null || r.ProxyRounds == null || r.ProxyRounds.Count <= keep) return;
			for (int i = r.ProxyRounds.Count - 1; i >= Mathf.Max(0, keep); i--)
			{
				FVRFireArmRound.ProxyRound p = r.ProxyRounds[i];
				if (p != null && p.GO != null)
				{
					p.GO.SetActive(false);              // out of the size measured right after
					p.GO.transform.SetParent(null, false);
					UnityEngine.Object.Destroy(p.GO);
				}
				r.ProxyRounds.RemoveAt(i);
			}
			r.UpdateProxyDisplay();
		}

		/// <summary>Add rounds to a stack that may already show some (e.g. topping a shown stack up to a palmful).</summary>
		public static int AddProxies(FVRFireArmRound r, List<string> proxies)
		{
			if (r == null || proxies == null || proxies.Count == 0) return 0;
			int added = 0;
			foreach (string s in proxies)
			{
				int bar = s.LastIndexOf('|');
				if (bar <= 0) continue;
				FVRObject fo;
				if (!IM.OD.TryGetValue(s.Substring(0, bar), out fo) || fo == null) continue;
				int cls;
				if (!int.TryParse(s.Substring(bar + 1), NumberStyles.Integer, Inv, out cls)) continue;
				try
				{
					r.AddProxy((FireArmRoundClass)cls, fo);
					added++;
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogWarning("Could not add a round to the stack: " + ex.Message);
					break;
				}
			}
			if (added > 0) r.UpdateProxyDisplay();
			return added;
		}

		/// <summary>Rounds in a stack (the round itself + the ones held with it).</summary>
		public static int StackCount(FVRFireArmRound r)
		{
			return r == null ? 0 : 1 + (r.ProxyRounds != null ? r.ProxyRounds.Count : 0);
		}

		/// <summary>How many rounds a stack of this round can hold (the same limit as palming them in the hand).</summary>
		public static int StackMax(FVRFireArmRound r)
		{
			return r == null ? 0 : Mathf.Max(1, r.MaxPalmedAmount + 1);
		}

		/// <summary>Take the last round off a stack (not the round itself). Returns its class / item, or false if it has no others.</summary>
		public static bool TakeProxy(FVRFireArmRound r, out FireArmRoundClass cls, out FVRObject fo)
		{
			cls = default(FireArmRoundClass);
			fo = null;
			if (r == null || r.ProxyRounds == null || r.ProxyRounds.Count == 0) return false;
			int i = r.ProxyRounds.Count - 1;
			FVRFireArmRound.ProxyRound p = r.ProxyRounds[i];
			cls = p.Class;
			fo = p.ObjectWrapper;
			if (p.GO != null) UnityEngine.Object.Destroy(p.GO);
			r.ProxyRounds.RemoveAt(i);
			r.UpdateProxyDisplay();
			return fo != null;
		}

		/// <summary>A single loose round (falls like one the game ejects).</summary>
		public static FVRFireArmRound SpawnLoose(FVRObject fo, Vector3 pos, Quaternion rot)
		{
			if (fo == null) return null;
			try
			{
				GameObject go = UnityEngine.Object.Instantiate(fo.GetGameObject(), pos, rot);
				return go != null ? go.GetComponent<FVRFireArmRound>() : null;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not drop a round: " + ex.Message);
				return null;
			}
		}
	}
}
