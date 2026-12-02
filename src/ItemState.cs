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
	/// - rounds held together as a stack (palmed rounds).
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
			return list;
		}

		private static string F(float v) { return v.ToString("R", Inv); }

		/// <summary>Put moving parts back the way they were stored. Returns how many of the stored parts were found.</summary>
		public static int RestoreParts(FVRPhysicalObject root, List<PartState> parts)
		{
			if (root == null || parts == null || parts.Count == 0) return 0;
			int found = 0;
			foreach (PartState ps in parts)
			{
				if (ps == null || !IsMovingPartName(ps.Type)) continue; // e.g. ManipulateObject in older data: not put back
				try
				{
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
