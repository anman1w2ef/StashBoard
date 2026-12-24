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
	/// - what is in the chambers of launchers the Vault format does not keep them of (RPG-7, Carl Gustaf ...), and that a weapon
	///   which comes loaded was used (M72, Stinger): it came back loaded;
	/// - that a break-action gun is open, and how far (BreakOpen.cs);
	/// - how a launcher is folded out (LauncherState.cs);
	/// - the fuel left in a tank or battery (flamethrowers, Stinger, laser pistol): it came back full;
	/// - the magazine in a grapple gun (its bolts, and that it is in): the gun came back without it.
	/// Also loads single-use launchers in the data (for the AMMO slot).
	/// Also how many rounds a handful is (PalmCount): with the game's Smart Ammo Palming on, only what the other hand takes.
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
			if (n == BreakOpen.PartType || n == LauncherState.PartType || n == FuelType) return true;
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
				PartState launcher = LauncherState.Capture(root); // after the chambers
				if (launcher != null) list.Add(launcher);
				foreach (PartState fuel in CaptureFuel(root)) list.Add(fuel);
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

		// ---------- fuel ----------

		// Type of the stored state of a tank or battery. Not a script's name ('@').
		private const string FuelType = "@Fuel";
		private const string FuelKey = "f:Fuel=", FullKey = "f:Full=", TankKey = "s:Tank=";

		// What the magazine had when it was made (its Awake), private
		private static readonly FieldInfo StartingFuel = typeof(FVRFireArmMagazine).GetField("m_startingFuel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		/// <summary>What the tank or battery holds when full; 0 for a magazine with rounds.</summary>
		private static float FullFuel(FVRFireArmMagazine m)
		{
			if (m == null || StartingFuel == null || m.RoundType != FireArmRoundType.aFlameThrowerFuel) return 0f;
			return Mathf.Max(0f, (float)StartingFuel.GetValue(m));
		}

		private static string Percent(float left, float full)
		{
			return Mathf.Clamp(Mathf.CeilToInt(left / full * 100f - 0.001f), 0, 100).ToString(Inv) + "%";
		}

		/// <summary>How full a tank or battery is, like "35%"; null for a magazine with rounds.</summary>
		public static string FuelText(FVRFireArmMagazine m)
		{
			float full = FullFuel(m);
			return full > 0f ? Percent(m.FuelAmountLeft, full) : null;
		}

		/// <summary>The same for a stored item (its own tank, or the one in the gun); null if none is known.</summary>
		public static string StoredFuel(List<PartState> parts)
		{
			if (parts != null)
				foreach (PartState ps in parts)
				{
					float left, full;
					if (ps != null && ps.Type == FuelType && string.IsNullOrEmpty(ps.Path) && FuelOf(ps.Values, out left, out full)) return Percent(left, full);
				}
			return null;
		}

		private static string ValueOf(List<string> values, string key)
		{
			if (values != null)
				foreach (string s in values)
					if (s != null && s.StartsWith(key, StringComparison.Ordinal)) return s.Substring(key.Length);
			return null;
		}

		private static bool FuelOf(List<string> values, out float left, out float full)
		{
			full = 0f;
			string a = ValueOf(values, FuelKey), b = ValueOf(values, FullKey);
			return float.TryParse(a ?? "", NumberStyles.Float, Inv, out left) && float.TryParse(b ?? "", NumberStyles.Float, Inv, out full) && full > 0f;
		}

		/// <summary>Every tank or battery that is the item, or is in it. Also full ones, so that icons can show it.</summary>
		private static List<PartState> CaptureFuel(FVRPhysicalObject root)
		{
			List<PartState> list = new List<PartState>();
			foreach (FVRFireArmMagazine m in root.GetComponentsInChildren<FVRFireArmMagazine>(true))
			{
				float full = FullFuel(m);
				if (full <= 0f) continue;
				PartState ps = new PartState { Path = "", Type = FuelType, Index = 0 };
				ps.Values.Add(FuelKey + F(Mathf.Max(0f, m.FuelAmountLeft)));
				ps.Values.Add(FullKey + F(full));
				ps.Values.Add(TankKey + RelPath(root.transform, m.transform));
				list.Add(ps);
			}
			return list;
		}

		/// <summary>False: the tank is not there. Later than the first time, only one that is still full (it came in late).</summary>
		private static bool RestoreFuel(FVRPhysicalObject root, List<string> values, bool again)
		{
			float left, full;
			string path = ValueOf(values, TankKey);
			if (path == null || !FuelOf(values, out left, out full)) return false;
			Transform t = path.Length == 0 ? root.transform : root.transform.Find(path);
			FVRFireArmMagazine m = t != null ? t.GetComponent<FVRFireArmMagazine>() : null;
			float now = FullFuel(m);
			if (now <= 0f) return false;
			if (!again || m.FuelAmountLeft >= now) m.FuelAmountLeft = Mathf.Min(left, now);
			return true;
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

		/// <summary>Live rounds in a stored gun's chambers, if its state lists them (the Vault data may not); -1: it does not.</summary>
		public static int StoredLive(List<PartState> parts)
		{
			if (parts != null)
				foreach (PartState ps in parts)
				{
					string[] marks = ps != null && ps.Type == ChambersType && string.IsNullOrEmpty(ps.Path) ? ChamberMarks(ps.Values) : null;
					if (marks == null) continue;
					int n = 0;
					foreach (string m in marks) if (m.Length > 1 && m[0] == 'L') n++;
					return n;
				}
			return -1;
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
		/// Guns the game keeps no chambers of at all (no GetChamberRoundList): they came back empty, the M72 loaded. Only simple
		/// ones: not those with a cylinder or other state of their own that has to match, and not mortars (a round that gets into
		/// the tube may go off).
		/// </summary>
		private static bool ChambersForgotten(FVRFireArm fa)
		{
			return fa is M72 || fa is RPG7 || fa is CarlGustaf || fa is RGM40 || fa is RemoteMissileLauncher || fa is FBlockPistol
				|| fa is MF2_RL || fa is PotatoGun;
		}

		// Chambers of guns that come loaded (M72, and mods): the game fills them when the gun appears (its Start), whatever was
		// stored. RestoreChambers turns that off on the gun it restores, and remembers here that it was on. By instance.
		private static readonly HashSet<int> _comesLoaded = new HashSet<int>();

		private static readonly FieldInfo HasMissile = typeof(StingerLauncher).GetField("m_hasMissile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		private static bool ComesLoaded(FVRFireArmChamber c)
		{
			return c != null && (c.DoesAutoChamber || _comesLoaded.Contains(c.GetInstanceID()));
		}

		/// <summary>
		/// Every chamber of a gun with a casing in it, as for speedloaders, or whose chambers the game does not keep or fills by
		/// itself. Null if the game brings it back as it is. All chambers: the game's loader fills them from the first one on, so
		/// with an empty one in between the rounds move up.
		/// </summary>
		private static PartState CaptureChambers(FVRPhysicalObject root)
		{
			FVRFireArm fa = root as FVRFireArm;
			if (fa == null) return null;
			bool any = false;
			List<string> l = new List<string>();
			StingerLauncher stinger = fa as StingerLauncher;
			if (stinger != null)
			{
				// no chamber, only a missile that is there or not
				if (HasMissile == null) return null;
				any = !(bool)HasMissile.GetValue(stinger);
				l.Add("-");
			}
			else
			{
				List<FVRFireArmChamber> chs = fa.GetChambers();
				if (chs == null) return null;
				GrappleGun grapple = fa as GrappleGun;
				if (grapple != null)
				{
					// its magazine is not kept by the game (see PutGrappleMagIn); without one, the chambers do not count
					if (!grapple.IsMagLoaded) return null;
					any = true;
				}
				bool forgotten = ChambersForgotten(fa), casings = forgotten || ListsCasings(fa);
				foreach (FVRFireArmChamber c in chs)
				{
					FVRFireArmRound r = c != null && c.IsFull ? c.GetRound() : null;
					bool spent = r != null && c.IsSpent; // only counts while full: emptying a chamber does not reset it
					if ((spent && casings) || (r != null && forgotten) || ((r == null || spent) && ComesLoaded(c))) any = true;
					l.Add(r == null ? "-" : ChamberMark(spent, r.RoundClass));
				}
			}
			if (!any) return null;
			PartState ps = new PartState { Path = "", Type = ChambersType, Index = 0 };
			ps.Values.Add(ChambersKey + string.Join(",", l.ToArray()));
			if (fa is GrappleGun) ps.Values.Add(GrappleMagKey);
			return ps;
		}

		// ---------- single-use launchers ----------

		/// <summary>
		/// The chambers of a launcher that comes loaded and has no other way to be loaded (M72, and mods: AT4, RPG-26, RPO "Shmel"
		/// ...): a gun without magazines, clips or belts whose chambers all fill themselves when it appears. Null for anything else.
		/// The AMMO slot loads them (AmmoPanel.LoadLauncher).
		/// </summary>
		internal static List<FVRFireArmChamber> SingleUseChambers(FVRPhysicalObject o)
		{
			FVRFireArm fa = o as FVRFireArm;
			if (fa == null || fa is GrappleGun || fa is StingerLauncher || fa.UsesMagazines || fa.UsesClips || fa.UsesBeltBoxes || fa.UsesBelts) return null;
			List<FVRFireArmChamber> chs = fa.GetChambers();
			if (chs == null || chs.Count == 0) return null;
			foreach (FVRFireArmChamber c in chs) if (c == null || !ComesLoaded(c)) return null;
			return chs;
		}

		/// <summary>
		/// The stored chambers of such a launcher with rounds of these classes in its empty or fired chambers, in order. Loaded
		/// from this data, it comes back loaded (RestoreChambers), and as new: its scripts' "fired" is off again, and its moving
		/// parts are as they come from the spawner (a pulled pin is in again). Until 1.3.2-a19 they were kept: an RPG-26 lost its
		/// pin again as it appeared (its script pulls it when the pin's part is out). How it is folded out (LauncherState: an M72's
		/// tube, cap and safety) stays as it was (the author's request, 2026-12-07).
		/// </summary>
		internal static void LoadAsNewInData(List<PartState> parts, List<FVRFireArmChamber> chs, List<FireArmRoundClass> add)
		{
			parts.RemoveAll(ps => ps == null || !string.IsNullOrEmpty(ps.Path) || (ps.Type != ChambersType && ps.Type != LauncherState.PartType));
			List<string> l = new List<string>();
			int next = 0;
			foreach (FVRFireArmChamber c in chs)
			{
				FVRFireArmRound r = c != null && c.IsFull && !c.IsSpent ? c.GetRound() : null;
				if (r != null) l.Add(ChamberMark(false, r.RoundClass));
				else if (next < add.Count) l.Add(ChamberMark(false, add[next++]));
				else l.Add("-");
			}
			string val = ChambersKey + string.Join(",", l.ToArray());
			foreach (PartState ps in parts)
			{
				if (ps == null || ps.Type != ChambersType || !string.IsNullOrEmpty(ps.Path)) continue;
				ps.Values.RemoveAll(s => s != null && s.StartsWith(ChambersKey, StringComparison.Ordinal));
				ps.Values.Add(val);
				return;
			}
			PartState np = new PartState { Path = "", Type = ChambersType, Index = 0 };
			np.Values.Add(val);
			parts.Add(np);
		}

		// ---------- grapple gun ----------

		private const string GrappleMagKey = "b:Mag=1";
		private static readonly FieldInfo GrappleCurChamber = typeof(GrappleGun).GetField("m_curChamber", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		/// <summary>
		/// The grapple gun's magazine is a speedloader: put in, its bolts go into the gun's chambers and it is gone, and the gun
		/// only shows a copy of it (ProxyMag, IsMagLoaded). The game's Vault format keeps neither the bolts nor IsMagLoaded, so the
		/// magazine was lost. Put back as the gun's LoadCylinder does: the magazine first, then the bolts (RestoreChambers). The
		/// chambers are under the copy of the magazine: until it is shown they are not set up, and filling them fails (until
		/// 1.3.2-a21 they were filled first: "Could not restore @Chambers", and the magazine was lost still). False: no magazine
		/// was stored, so its bolts are not in the gun.
		/// </summary>
		private static bool PutGrappleMagIn(GrappleGun g, List<string> values)
		{
			if (!values.Contains(GrappleMagKey)) return false;
			if (g.IsMagLoaded) return true;
			g.IsMagLoaded = true;
			if (g.ProxyMag != null) g.ProxyMag.SetActive(true);
			return true;
		}

		/// <summary>The next bolt to fire: the first one that is in and not fired (LoadCylinder starts at 0, each shot moves on).</summary>
		private static void GrappleNextBolt(GrappleGun g)
		{
			int cur = 0;
			if (g.Chambers != null)
				for (int i = 0; i < g.Chambers.Length; i++)
				{
					FVRFireArmChamber c = g.Chambers[i];
					if (c != null && c.IsFull && !c.IsSpent) { cur = i; break; }
				}
			if (GrappleCurChamber != null) GrappleCurChamber.SetValue(g, cur);
		}

		private static void RestoreChambers(FVRFireArm fa, List<string> values)
		{
			string[] st = ChamberMarks(values);
			StingerLauncher stinger = fa as StingerLauncher;
			if (stinger != null)
			{
				if (st == null || st.Length != 1 || st[0] != "-") return;
				if (HasMissile == null) return;
				HasMissile.SetValue(stinger, false); // as after firing
				if (stinger.MissileDisplay != null) stinger.MissileDisplay.SetActive(false);
				return;
			}
			List<FVRFireArmChamber> chs = fa.GetChambers();
			if (chs == null || st == null || st.Length != chs.Count) return; // another number of chambers than stored: left as loaded
			GrappleGun grapple = fa as GrappleGun;
			if (grapple != null && !PutGrappleMagIn(grapple, values)) return;
			for (int i = 0; i < st.Length; i++)
			{
				FVRFireArmChamber c = chs[i];
				if (c == null) continue;
				if (c.DoesAutoChamber)
				{
					_comesLoaded.Add(c.GetInstanceID());
					c.DoesAutoChamber = false; // its Start may still come, and would load it again
				}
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
			LauncherState.MarkUsed(fa, chs);
			if (grapple != null) GrappleNextBolt(grapple);
			CarlGustaf carl = fa as CarlGustaf;
			if (carl != null) LauncherState.ShellIn(carl); // else it counts as half in, and the tail cannot be opened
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

		/// <summary>Casings, speedloaders with casings in them, and guns' chambers (as for a gun by itself), and the fuel in tanks, in the slots of a bag. Only these are kept of them.</summary>
		private static void CaptureInside(FVRPhysicalObject root, List<PartState> list)
		{
			foreach (KeyValuePair<string, FVRPhysicalObject> kv in Inside(root))
			{
				PartState ps = null;
				if (kv.Value is FVRFireArm) ps = CaptureChambers(kv.Value);
				else if ((kv.Value is FVRFireArmRound || kv.Value is Speedloader) && IsMovingPart(kv.Value.GetType())) ps = CaptureCasings(kv.Value);
				List<PartState> all = kv.Value is FVRFireArmMagazine || kv.Value is FVRFireArm ? CaptureFuel(kv.Value) : new List<PartState>();
				if (ps != null) all.Add(ps);
				foreach (PartState s in all)
				{
					s.Path = kv.Key;
					s.Values.Add(ItemKey + ItemIdOf(kv.Value));
					list.Add(s);
				}
			}
		}

		/// <summary>True if the thing is in that slot (and is the one it was).</summary>
		private static bool RestoreInside(Dictionary<string, FVRPhysicalObject> inside, PartState ps, bool again)
		{
			FVRPhysicalObject c;
			if (!inside.TryGetValue(ps.Path, out c) || c == null || !ps.Values.Contains(ItemKey + ItemIdOf(c))) return false;
			if (ps.Type == FuelType) return RestoreFuel(c, ps.Values, again);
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
					if (ps.Type == FuelType)
					{
						if (RestoreFuel(root, ps.Values, again)) found++;
						continue;
					}
					if (ps.Type == LauncherState.PartType)
					{
						if (again || LauncherState.Restore(root, ps.Values)) found++;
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
			{
				FVRObject fo = ObjectOf(r, p);
				if (fo != null && !string.IsNullOrEmpty(fo.ItemID)) list.Add(fo.ItemID + "|" + ((int)p.Class).ToString(Inv));
			}
			return list;
		}

		/// <summary>Give a freshly loaded round its stack back. Returns how many rounds were added.</summary>
		public static int RestoreProxies(FVRPhysicalObject o, List<string> proxies)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || (r.ProxyRounds != null && r.ProxyRounds.Count > 0)) return 0; // already has them
			return AddProxies(r, proxies);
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

		/// <summary>
		/// Several of them can be held in one hand. The game adds only rounds with this tag to the ones in the hand; without it
		/// isPalmable and MaxPalmedAmount are just the defaults (true, 5): RPG-7, Panzerfaust 3, M72 and other rockets.
		/// </summary>
		public static bool CanPalm(FVRFireArmRound r)
		{
			return r != null && r.isPalmable && r.MaxPalmedAmount > 1 && r.CompareTag("FVRFireArmRound");
		}

		/// <summary>How many rounds a stack of this round can hold (the same limit as palming them in the hand).</summary>
		public static int StackMax(FVRFireArmRound r)
		{
			return r == null ? 0 : CanPalm(r) ? r.MaxPalmedAmount + 1 : 1;
		}

		/// <summary>
		/// How many of max rounds go into the hand. With the game's Smart Ammo Palming on (its options; on unless turned off):
		/// what the other hand holds still takes, as the game counts it when it takes rounds from a quickbelt slot
		/// (FVRFireArmRound.GetNumRoundsPulled): a magazine, clip or speedloader of these rounds, or a gun of these rounds (its
		/// magazine if rounds drop into it, and its empty chambers). max when that hand is empty, holds something else or
		/// something full, and when the option is off (1.3.2; before, always max).
		/// </summary>
		public static int PalmCount(FVRFireArmRound r, FVRViveHand hand, int max)
		{
			if (max <= 1 || r == null || hand == null || hand.OtherHand == null) return max;
			try
			{
				GameOptions go = GM.Options;
				if (go == null || go.ControlOptions == null || go.ControlOptions.SmartAmmoPalming != ControlOptions.SmartAmmoPalmingMode.Enabled) return max;
				int room = RoomFor(r.RoundType, hand.OtherHand.CurrentInteractable);
				return room > 0 ? Mathf.Min(room, max) : max;
			}
			catch (Exception) { return max; }
		}

		/// <summary>Rounds of this type the held thing still takes; 0 if none, or if it is not something rounds go into.</summary>
		private static int RoomFor(FireArmRoundType type, FVRInteractiveObject held)
		{
			FVRFireArm gun = held as FVRFireArm;
			if (gun != null)
			{
				if (gun.RoundType != type) return 0;
				int n = 0;
				FVRFireArmMagazine gm = gun.Magazine;
				if (gm != null && gm.IsDropInLoadable) n = gm.m_capacity - gm.m_numRounds;
				List<FVRFireArmChamber> chambers = gun.GetChambers();
				if (chambers != null)
					foreach (FVRFireArmChamber c in chambers)
						if (c != null && c.IsManuallyChamberable && (!c.IsFull || c.IsSpent)) n++;
				return n;
			}
			FVRFireArmMagazine mag = held as FVRFireArmMagazine;
			if (mag != null) return mag.RoundType == type ? mag.m_capacity - mag.m_numRounds : 0;
			Speedloader sl = held as Speedloader;
			if (sl != null)
			{
				if (sl.Chambers == null || sl.Chambers.Count == 0 || sl.Chambers[0] == null || sl.Chambers[0].Type != type) return 0;
				int n = 0;
				foreach (SpeedloaderChamber c in sl.Chambers) if (c != null && !c.IsLoaded) n++;
				return n;
			}
			FVRFireArmClip clip = held as FVRFireArmClip;
			if (clip != null) return clip.RoundType == type ? clip.m_capacity - clip.m_numRounds : 0;
			return 0;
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
			fo = ObjectOf(r, p);
			if (fo == null) return false; // it stays in the stack
			if (p.GO != null) UnityEngine.Object.Destroy(p.GO);
			r.ProxyRounds.RemoveAt(i);
			r.UpdateProxyDisplay();
			return true;
		}

		/// <summary>The item of a round held with a stack; one that does not say it: the game's own for its caliber and kind (null: unknown).</summary>
		public static FVRObject ObjectOf(FVRFireArmRound stack, FVRFireArmRound.ProxyRound p)
		{
			return p == null ? null : p.ObjectWrapper != null ? p.ObjectWrapper : ObjectOf(stack.RoundType, p.Class);
		}

		/// <summary>The item of the round itself, as above.</summary>
		public static FVRObject ObjectOf(FVRFireArmRound r)
		{
			return r == null ? null : r.ObjectWrapper != null ? r.ObjectWrapper : ObjectOf(r.RoundType, r.RoundClass);
		}

		private static FVRObject ObjectOf(FireArmRoundType type, FireArmRoundClass cls)
		{
			try { return AM.GetRoundSelfPrefab(type, cls); }
			catch (Exception) { return null; }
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
