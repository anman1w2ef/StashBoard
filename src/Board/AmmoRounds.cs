using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The loose rounds of a set, for the side panel's AMMO tab (AmmoPanel.cs): which kinds there are and how many, and taking some out
	/// (into a hand or into the magazine in the slot). Counted from the stored data only, nothing is loaded for it. Not counted: rounds
	/// in magazines or bags, and fired casings. A stack may hold several kinds of one caliber: its first round is the entry itself
	/// (StashEntry.ItemID), the others are in StashEntry.Proxies.
	/// </summary>
	public partial class Board
	{
		/// <summary>One kind of round (an item of the game).</summary>
		private class RoundKind
		{
			public string Id;               // ItemID
			public FireArmRoundType Type;   // caliber
			public FireArmRoundClass Class;
			public bool ClassKnown;         // false: read from the round itself when it is needed
			public string Name;             // as the game's ammo lists show it (FMJ, Tracer, ...)
		}

		// ---------- a kind's figures (the AMMO tab shows them, a60) ----------

		/// <summary>What the game's bullet of a kind is (its BallisticProjectile, as the round's prefab has it).</summary>
		private class RoundStats
		{
			public bool Known;              // false: no ballistic bullet (or it could not be read)
			public BallisticProjectileType Type;
			public float Speed;             // m/s at the muzzle, before the gun's own multipliers (FVRFireArm.Fire)
			public float Energy;            // J, one bullet: 0.5 m v^2
			public float Pen;               // the game's figure it compares with a material's PenThreshold: energy per front area * 0.01 / 140 (BallisticProjectile)
			public int Panels = -1;         // plywood panels (the game's Primitive Panel Plywood) it goes through, one behind the other, shot straight at: the middle of PanelTrials (-1: not known)
			public int PanelsLow, PanelsHigh; // the fewest and the most of the PanelTrials bullets (the user, a62)
			public float PanelsAvg;         // their average
			public float Grams, Mm;         // mass, diameter (Dimensions.x)
			public int Pellets;             // bullets per round
			public bool Fire, Bursts, Stun; // DoesIgniteOnHit, Submunitions, DoesStunOnHit
			public bool Tracer;             // TracerRenderer: it glows in flight (tracers, and most incendiary rounds; others have none)
			public Color Glow = Color.white; // in this color
		}

		private static readonly Dictionary<string, RoundStats> _statsOf = new Dictionary<string, RoundStats>();
		private const int MaxPanels = 99;

		private const int PanelTrials = 201;

		/// <summary>
		/// How many plywood panels a bullet goes through, the panels one behind the other and the first shot straight at, as
		/// BallisticProjectile works out each hit: the middle of PanelTrials bullets (each turned at random after each panel as the
		/// game turns it, so they differ), the fewest and the most of them (low, high) and their average. A bullet with submunitions or
		/// one disabled on its first hit: none. -1: the panel's material or the game's table could not be read.
		/// The bullets leave at MuzzleVelocityBase; a gun's barrel changes that (AM.GetChamberVelMult: 5.56 x1.0 at 12 in, about
		/// x1.15 at 20 in). Checked against the user's recording of an M16 (2026-12-22): with x1.15 the same calculation gives what
		/// was shot. Up to a77 it left out the air (OneBullet), counted too many (5.56 AP 16.4) and put light, fast bullets too high
		/// (M995 over AP; in the game AP goes further).
		/// </summary>
		private static int PanelsPierced(BallisticProjectile bp, float speed, float area, float step, out int low, out int high, out float avg)
		{
			low = high = 0;
			avg = 0f;
			if (bp.IsDisabledOnFirstImpact || (bp.Submunitions != null && bp.Submunitions.Count > 0)) return 0;
			low = high = -1;
			if (area <= 0f || !PlywoodType().HasValue) return -1;
			Dictionary<BallisticProjectileType, Dictionary<MatBallisticType, BallisticMatSeries>> dic = PM.SBallisticDic;
			if (dic == null) return -1;
			System.Random rnd = new System.Random(20261217); // the same figures every time
			int[] runs = new int[PanelTrials];
			for (int i = 0; i < PanelTrials; i++)
			{
				runs[i] = OneBullet(bp, dic, speed, area, step, rnd);
				if (runs[i] < 0) return -1;
			}
			Array.Sort(runs);
			low = runs[0];
			high = runs[PanelTrials - 1];
			long sum = 0;
			foreach (int r in runs) sum += r;
			avg = (float)sum / PanelTrials;
			return runs[PanelTrials / 2];
		}

		/// <summary>
		/// One bullet through panels facing it (their face toward -z), as BallisticProjectile's hit: the angle from straight on
		/// makes a (at least MinAngularAbsord); at RicochetLimit or more it glances off. Its figure (energy per front area * 0.01 /
		/// 140) times a must be over the material's PenThreshold for its kind of bullet; then it loses PenThreshold / figure +
		/// Absorption * a of its energy, and goes on turned toward a random direction by Roughness * a (Vector3.Lerp, not made
		/// a unit again: the game keeps that shorter vector as its speed; one turned back is mirrored on the face), and may
		/// become another kind (DownGradesOnPen).
		/// A hit ends the bullet's step: however near the next panel is, the next step first slows it by the air of a whole step
		/// (UpdateVelocity), five times as much once it has hit something (m_isTumbling). For a fast rifle bullet that is about
		/// 50 m/s per panel, and more for a light one.
		/// </summary>
		private static int OneBullet(BallisticProjectile bp, Dictionary<BallisticProjectileType, Dictionary<MatBallisticType, BallisticMatSeries>> dic, float speed, float area, float step, System.Random rnd)
		{
			Vector3 dir = Vector3.forward;
			float v = AfterAir(bp, speed, 1f, step);
			BallisticProjectileType type = bp.ProjType;
			int n = 0;
			while (n < MaxPanels)
			{
				Dictionary<MatBallisticType, BallisticMatSeries> byMat;
				BallisticMatSeries m;
				if (!dic.TryGetValue(type, out byMat) || byMat == null || !byMat.TryGetValue(_plywood.Value, out m) || m == null) return n > 0 ? n : -1;
				float len = dir.magnitude;
				if (len < 1e-4f) break;
				Vector3 dn = dir / len;
				float angle = Mathf.Acos(Mathf.Clamp(dn.z, -1f, 1f)) * Mathf.Rad2Deg;
				if (angle >= m.RicochetLimit) break;
				float a = Mathf.Max(1f - angle / 90f, m.MinAngularAbsord);
				float ke = 0.5f * bp.Mass * v * v;
				float pen = ke / area * 0.01f / 140f * a;
				if (pen <= m.PenThreshold || m.StopsOnPen) break;
				ke *= 1f - Mathf.Clamp01(m.PenThreshold / pen + m.Absorption * a);
				n++;
				if (ke <= 0f) break;
				Vector3 next = Vector3.Lerp(dn, RandomUnit(rnd), m.Roughness * a);
				if (next.z < 0f) next.z = -next.z;
				v = AfterAir(bp, Mathf.Sqrt(2f * ke / bp.Mass) * next.magnitude, 5f, step);
				dir = next;
				if (m.DownGradesOnPen) type = m.DownGradesTo;
			}
			return n;
		}

		/// <summary>A bullet's speed after one step in the air, as BallisticProjectile.ApplyDrag (the area here is from the diameter, not FrontArea).</summary>
		private static float AfterAir(BallisticProjectile bp, float v, float times, float step)
		{
			float d = bp.Dimensions.x;
			float slow = 1.225f * bp.AirDragMultiplier * times * 0.5f * AM.BDCC.Evaluate(v * 0.00291545f) * (Mathf.PI * d * d / 4f) / bp.Mass * v * v;
			return Mathf.Clamp(v - slow * step, 0f, v);
		}

		/// <summary>The length of the game's physics step, which moves the bullets: the headset's (90 Hz: 1/90 s), or 1/90 s when it is out of the usual (slow motion).</summary>
		private static float BulletStep()
		{
			float s = Time.fixedDeltaTime;
			return s >= 1f / 150f && s <= 1f / 59f ? s : 1f / 90f;
		}

		private static Vector3 RandomUnit(System.Random rnd)
		{
			float z = (float)(rnd.NextDouble() * 2.0 - 1.0), t = (float)(rnd.NextDouble() * Math.PI * 2.0), r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
			return new Vector3(r * Mathf.Cos(t), r * Mathf.Sin(t), z);
		}

		private static MatBallisticType? _plywood;
		private static bool _plywoodTried;
		private static FVRObject _plywoodItem;
		private static bool _plywoodSought;

		/// <summary>The game's plywood panel (null: there is none).</summary>
		private static FVRObject PlywoodItem()
		{
			if (_plywoodSought || IM.OD == null) return _plywoodItem;
			_plywoodSought = true;
			if (IM.OD.TryGetValue("PrimitivePanelPlywood2x2", out _plywoodItem) && _plywoodItem != null) return _plywoodItem;
			foreach (KeyValuePair<string, FVRObject> kv in IM.OD)
				if (kv.Key != null && kv.Value != null && kv.Key.IndexOf("Plywood", StringComparison.OrdinalIgnoreCase) >= 0 && kv.Key.IndexOf("Panel", StringComparison.OrdinalIgnoreCase) >= 0)
					return _plywoodItem = kv.Value;
			return _plywoodItem = null;
		}

		private static readonly Dictionary<string, float> _statsAsked = new Dictionary<string, float>(); // when a kind's model was asked for
		private const float StatsPatience = 10f; // seconds; then it is loaded at once, as until 1.4.0-a80

		/// <summary>
		/// The kind's figures are there, or can be read without waiting for a file. If not, its model is loaded in the background and
		/// this is asked again. What stops the game is loading a round's model from its mod's file the first time (36 ~ 70 ms in the
		/// user's log, 2026-12-22); working out the panels is 3 ms at most, so keeping the results would gain nothing.
		/// </summary>
		private static bool StatsReady(RoundKind k)
		{
			if (k == null || _statsOf.ContainsKey(k.Id)) return true;
			float at;
			if (!_statsAsked.TryGetValue(k.Id, out at)) _statsAsked[k.Id] = at = Time.unscaledTime;
			if (Time.unscaledTime - at > StatsPatience) return true;
			bool round = ModelLoaded(LookupObject(k.Id));
			return ModelLoaded(PlywoodItem()) && round;
		}

		/// <summary>The item's model is loaded; if not, it is loaded in the background from now on.</summary>
		private static bool ModelLoaded(FVRObject fo)
		{
			if (fo == null) return true;
			try
			{
				AnvilCallback<GameObject> cb = fo.GetGameObjectAsync();
				return cb == null || cb.IsCompleted;
			}
			catch (Exception) { return true; } // reading it at once says what is wrong
		}

		/// <summary>The ballistic material of the game's plywood panel (its prefab's PMat), read once.</summary>
		private static MatBallisticType? PlywoodType()
		{
			if (_plywoodTried) return _plywood;
			_plywoodTried = true;
			string from = null;
			try
			{
				FVRObject item = PlywoodItem();
				GameObject go = item != null ? item.GetGameObject() : null;
				if (go != null)
					foreach (PMat pm in go.GetComponentsInChildren<PMat>(true))
						if (pm != null && pm.MatDef != null)
						{
							_plywood = pm.MatDef.BallisticType;
							from = item.ItemID;
							break;
						}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Ammo: the plywood panel could not be read: " + ex.Message);
			}
			StashBoardPlugin.Log.LogInfo(_plywood.HasValue ? "Ammo: plywood panels (" + from + ") are " + _plywood.Value + "; the AMMO tab counts how many a bullet goes through."
				: "Ammo: no plywood panel found: the AMMO tab shows ? for penetration.");
			return _plywood;
		}

		private static RoundStats StatsOf(RoundKind k)
		{
			if (k == null) return null;
			RoundStats s;
			if (_statsOf.TryGetValue(k.Id, out s)) return s;
			s = new RoundStats();
			try
			{
				FVRObject fo = LookupObject(k.Id);
				GameObject go = fo != null ? fo.GetGameObject() : null;
				FVRFireArmRound r = go != null ? go.GetComponent<FVRFireArmRound>() : null;
				BallisticProjectile bp = r != null && r.BallisticProjectilePrefab != null ? r.BallisticProjectilePrefab.GetComponent<BallisticProjectile>() : null;
				if (bp != null)
				{
					float d = bp.Dimensions.x, area = bp.FrontArea > 0f ? bp.FrontArea : Mathf.PI * d * d / 4f; // the game compares with FrontArea; a few mod rounds have one that is not their diameter's
					s.Known = true;
					s.Type = bp.ProjType;
					s.Speed = bp.MuzzleVelocityBase;
					s.Energy = 0.5f * bp.Mass * s.Speed * s.Speed;
					s.Pen = area > 0f ? s.Energy / area * 0.01f / 140f : 0f;
					s.Grams = bp.Mass * 1000f;
					s.Mm = d * 1000f;
					s.Pellets = Mathf.Max(1, r.NumProjectiles);
					s.Fire = bp.DoesIgniteOnHit;
					s.Bursts = bp.Submunitions != null && bp.Submunitions.Count > 0;
					s.Stun = bp.DoesStunOnHit;
					s.Tracer = bp.TracerRenderer != null;
					if (s.Tracer) s.Glow = GlowOf(bp.TracerRenderer.sharedMaterial);
					s.Panels = PanelsPierced(bp, s.Speed, area, BulletStep(), out s.PanelsLow, out s.PanelsHigh, out s.PanelsAvg);
				}
				StashBoardPlugin.Detail("Ammo: figures of " + k.Id + ": " + (s.Known ? s.Type + ", " + s.Speed.ToString("0") + " m/s, " + s.Energy.ToString("0") + " J, pen " + s.Pen.ToString("0")
					+ ", plywood panels " + s.PanelsLow + " ~ " + s.PanelsHigh + " (middle " + s.Panels + ", average " + s.PanelsAvg.ToString("0.0") + "), " + s.Grams.ToString("0.0") + " g, " + s.Mm.ToString("0.0") + " mm, " + s.Pellets + " bullet(s)" + (s.Tracer ? ", tracer " + ColorUtility.ToHtmlStringRGB(s.Glow) : "") : "no ballistic bullet") + ".");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Detail("Ammo: the figures of " + k.Id + " could not be read: " + ex.Message);
			}
			_statsOf[k.Id] = s;
			return s;
		}

		/// <summary>A tracer material's color; they are brighter than 1 (HDR): scaled down to it.</summary>
		private static Color GlowOf(Material m)
		{
			if (m == null || !m.HasProperty("_Color")) return Color.white;
			Color c = m.GetColor("_Color");
			float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
			return max > 0f ? new Color(c.r / max, c.g / max, c.b / max, 1f) : Color.white;
		}

		// ---------- kinds ----------

		private static readonly Dictionary<string, RoundKind> _kinds = new Dictionary<string, RoundKind>();        // by ItemID; null = not a round
		private static readonly Dictionary<string, RoundKind> _kindsOfProxy = new Dictionary<string, RoundKind>(); // by "ItemID|class"
		private static int _kindsItems = -1, _kindsTypes = -1;

		/// <summary>Mods add items and calibers while the game starts: read again when there are more.</summary>
		private static void RefreshKinds()
		{
			int items = IM.OD != null ? IM.OD.Count : 0, types = 0;
			Dictionary<FireArmRoundType, FVRFireArmRoundDisplayData> dic = null;
			try
			{
				dic = AM.SRoundDisplayDataDic;
				types = dic != null ? dic.Count : 0;
			}
			catch (Exception)
			{
				// no ammo manager in this scene
			}
			if (items == _kindsItems && types == _kindsTypes) return;
			_kindsItems = items;
			_kindsTypes = types;
			_kinds.Clear();
			_kindsOfProxy.Clear();
			if (dic == null) return;
			foreach (KeyValuePair<FireArmRoundType, FVRFireArmRoundDisplayData> kv in dic)
			{
				if (kv.Value == null || kv.Value.Classes == null) continue;
				HashSet<string> names = new HashSet<string>();
				foreach (FVRFireArmRoundDisplayData.DisplayDataClass c in kv.Value.Classes)
				{
					if (c == null || c.ObjectID == null || string.IsNullOrEmpty(c.ObjectID.ItemID) || _kinds.ContainsKey(c.ObjectID.ItemID)) continue;
					string name = string.IsNullOrEmpty(c.Name) ? Plain(c.ObjectID.DisplayName) : c.Name.Trim();
					if (!names.Add(name)) name = Plain(c.ObjectID.DisplayName); // two kinds with the same short name
					_kinds[c.ObjectID.ItemID] = new RoundKind { Id = c.ObjectID.ItemID, Type = kv.Key, Class = c.Class, ClassKnown = true, Name = name };
				}
			}
		}

		/// <summary>The kind of round this item is; null if it is not a round (or one the game cannot tell the caliber of).</summary>
		private static RoundKind KindOf(string itemId)
		{
			if (string.IsNullOrEmpty(itemId)) return null;
			RoundKind k;
			if (_kinds.TryGetValue(itemId, out k)) return k;
			FVRObject fo = LookupObject(itemId);
			if (fo != null && fo.Category == FVRObject.ObjectCategory.Cartridge && fo.UsesRoundTypeFlag)
				k = new RoundKind { Id = itemId, Type = fo.RoundType, Name = Plain(fo.DisplayName) };
			_kinds[itemId] = k;
			return k;
		}

		private static RoundKind KindOfProxy(string s)
		{
			if (s == null) return null;
			RoundKind k;
			if (_kindsOfProxy.TryGetValue(s, out k)) return k;
			int bar = s.LastIndexOf('|');
			k = bar > 0 ? KindOf(s.Substring(0, bar)) : null;
			_kindsOfProxy[s] = k;
			return k;
		}

		/// <summary>Can the game put this round into a magazine? (It must know its class for that caliber.)</summary>
		private static bool CanLoad(RoundKind k)
		{
			if (k == null) return false;
			try
			{
				if (!k.ClassKnown)
				{
					FVRObject fo = LookupObject(k.Id);
					GameObject go = fo != null ? fo.GetGameObject() : null;
					FVRFireArmRound r = go != null ? go.GetComponent<FVRFireArmRound>() : null;
					if (r == null || r.RoundType != k.Type) return false;
					k.Class = r.RoundClass;
					k.ClassKnown = true;
				}
				return AM.GetRoundSelfPrefab(k.Type, k.Class) != null;
			}
			catch (Exception)
			{
				return false; // not one of the caliber's classes
			}
		}

		// ---------- counting ----------

		private static bool IsRoundStack(StashEntry e)
		{
			return e != null && KindOf(e.ItemID) != null && !ItemState.IsSpentRound(e);
		}

		/// <summary>Every loose round of the set, by kind.</summary>
		private static void CountRounds(StashGroup g, Dictionary<RoundKind, int> into)
		{
			into.Clear();
			if (g == null || g.Pages == null) return;
			foreach (StashPage p in g.Pages)
			{
				if (p == null || p.Entries == null) continue;
				foreach (StashEntry e in p.Entries)
				{
					if (!IsRoundStack(e)) continue;
					AddCount(into, KindOf(e.ItemID));
					if (e.Proxies != null) foreach (string s in e.Proxies) AddCount(into, KindOfProxy(s));
				}
			}
		}

		private static void AddCount(Dictionary<RoundKind, int> into, RoundKind k)
		{
			if (k == null) return;
			int n;
			into.TryGetValue(k, out n);
			into[k] = n + 1;
		}

		// ---------- taking rounds out ----------

		private class StackRef
		{
			public StashPage Page;
			public StashEntry Entry;
			public int Count;   // rounds of the kind in it
			public bool Shown;  // its page is on a board
		}

		/// <summary>
		/// The stacks of the set with that kind which can be used now, in the order they are used: pages on a board first, then the
		/// smaller stacks.
		/// </summary>
		private static List<StackRef> StacksWith(StashGroup g, RoundKind k)
		{
			List<StackRef> list = new List<StackRef>();
			if (g == null || k == null) return list;
			foreach (StashPage p in g.Pages)
			{
				bool shown = SharerOf(p, null) != null;
				foreach (StashEntry e in p.Entries)
				{
					if (!IsRoundStack(e)) continue;
					int n = KindOf(e.ItemID) == k ? 1 : 0;
					if (e.Proxies != null) foreach (string s in e.Proxies) if (KindOfProxy(s) == k) n++;
					if (n == 0 || (shown && StackBusy(p, e))) continue;
					list.Add(new StackRef { Page = p, Entry = e, Count = n, Shown = shown });
				}
			}
			return list.OrderByDescending(s => s.Shown).ThenBy(s => s.Count).ToList();
		}

		/// <summary>It is being loaded onto a board, or taken into a hand at this moment.</summary>
		private static bool StackBusy(StashPage p, StashEntry e)
		{
			foreach (Board b in All)
			{
				if (b == null || b._closing || b._pageRef != p) continue;
				if (b._retrieveHand != null && b._retrieveEntry == e) return true;
				Displayed d;
				if (b._displayed.TryGetValue(e.Id, out d))
				{
					if (d.Obj == null || InHand(d)) return true;
				}
				else if (b.Holds(e)) return true;
			}
			return false;
		}

		/// <summary>How many of that kind can be taken now.</summary>
		private static int Available(StashGroup g, RoundKind k)
		{
			int n = 0;
			foreach (StackRef s in StacksWith(g, k)) n += s.Count;
			return n;
		}

		/// <summary>Takes up to n rounds of a kind out of the set's stacks (data and what is shown of them). Returns how many were taken.</summary>
		private int TakeRounds(StashGroup g, RoundKind k, int n)
		{
			int got = 0;
			foreach (StackRef s in StacksWith(g, k))
			{
				if (got >= n) break;
				got += TakeFromStack(s.Page, s.Entry, k, n - got);
			}
			if (got > 0)
			{
				SaveSoon();
				MarkRounds(g, k, -got);
			}
			return got;
		}

		private int TakeFromStack(StashPage p, StashEntry e, RoundKind k, int n)
		{
			List<string> rest = e.Proxies != null ? new List<string>(e.Proxies) : new List<string>();
			int got = 0;
			for (int i = rest.Count - 1; i >= 0 && got < n; i--)
			{
				if (KindOfProxy(rest[i]) != k) continue;
				rest.RemoveAt(i);
				got++;
			}
			bool first = got < n && KindOf(e.ItemID) == k; // the entry itself, when the others of its kind are used up
			StashEntry next = null;
			if (first && rest.Count > 0)
			{
				// rounds of other kinds are left: one of them becomes the stack's first
				next = RestOfStack(e, rest);
				if (KindOf(next.ItemID) != KindOfProxy(rest[0]))
				{
					first = false; // it could not be made: this one round stays
					next = null;
				}
			}
			if (first) got++;
			if (got == 0) return 0;
			DropKeptCopies(p, e); // a hidden copy would come back with the old rounds
			if (first && next == null)
			{
				p.Entries.Remove(e);
				foreach (Board b in All)
					if (b != null && !b._closing && b._pageRef == p) b.DropShown(e);
				return got;
			}
			if (next != null)
			{
				e.ItemID = next.ItemID;
				e.DisplayName = next.DisplayName;
				e.VaultJson = next.VaultJson;
				e.Parts = next.Parts;
				e.ItemKB = 0;
				e.SizeRev = 0; // measured again
				rest = next.Proxies;
			}
			e.Proxies = rest;
			foreach (Board b in All)
				if (b != null && !b._closing && b._pageRef == p) b.StackChanged(e, next != null);
			return got;
		}

		/// <summary>The item leaves this board without being read back (its data is gone or was changed); its card too.</summary>
		private void DropShown(StashEntry e)
		{
			Displayed d;
			if (_displayed.TryGetValue(e.Id, out d))
			{
				_displayed.Remove(e.Id);
				if (!ReferenceEquals(d.Obj, null)) _displayedByObj.Remove(d.Obj);
				if (d.Obj != null)
				{
					ReleaseHandsFrom(d.Obj);
					UnregisterParts(d.Obj);
					RemoveItemPointables(d);
					DestroyShown(d.Obj);
				}
			}
			_missingParts.Remove(e.Id);
			RemoveSlot(e);
		}

		/// <summary>A stack of this page has fewer rounds now: what is shown of it follows. newFirst: its first round is another kind.</summary>
		private void StackChanged(StashEntry e, bool newFirst)
		{
			Displayed d;
			FVRFireArmRound r = _displayed.TryGetValue(e.Id, out d) ? d.Obj as FVRFireArmRound : null;
			if (r != null && !newFirst)
			{
				ItemState.TrimProxies(r, 0);
				ItemState.RestoreProxies(r, ShownProxies(r, e.Proxies));
				ItemState.LayProxies(r, d.OrigScale); // shown shrunk / grown: spaced as at full size
				if (d.Base != null) d.BaseProxies = new List<string>(e.Proxies);
				RefreshCountText(e);
				StartCoroutine(RefitLater(d, 0.1f, false));
				return;
			}
			if (_displayed.ContainsKey(e.Id)) DropShown(e); // loaded again
			_syncDue = true; // SyncShared: loads what has no card, makes icons again
			_syncAt = 0f;
		}

		/// <summary>Boards that keep this page hidden (Keep pages) let their copy of the entry go.</summary>
		private static void DropKeptCopies(StashPage p, StashEntry e)
		{
			foreach (Board b in All)
			{
				if (b == null) continue;
				foreach (KeptPage kp in b._kept)
				{
					if (kp.Page != p) continue;
					for (int i = kp.Items.Count - 1; i >= 0; i--)
					{
						if (kp.Items[i].D.Entry != e) continue;
						b.DestroyKeptItem(kp.Items[i]);
						kp.Items.RemoveAt(i);
					}
				}
			}
		}

		// ---------- the magazine in the slot ----------

		/// <summary>Why this cannot go into the slot (null: it can).</summary>
		private static string SlotRefuses(FVRPhysicalObject o)
		{
			Speedloader sl = o as Speedloader;
			if (sl != null) return sl.Chambers != null && sl.Chambers.Count > 0 ? null : NotForSlot();
			FVRFireArmClip clip = o as FVRFireArmClip;
			if (clip != null) return clip.IsInfinite ? InfiniteNotForSlot() : clip.m_capacity > 0 ? null : NotForSlot();
			if (ItemState.SingleUseChambers(o) != null) return null; // a single-use launcher: loaded again here (LoadLauncher)
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			if (mag == null || mag.IsIntegrated || mag.FireArm != null || mag.AttachableFireArm != null) return NotForSlot();
			return mag.IsInfinite ? InfiniteNotForSlot() : CapacityOf(mag) > 0 ? null : NotForSlot();
		}

		private static string NotForSlot()
		{
			return L("Only magazines, clips, speedloaders, ammo boxes, belt boxes and single-use launchers", "入れられるのは、マガジン・クリップ・スピードローダー・弾薬箱・ベルトボックス・使い捨てランチャーです");
		}

		private static string InfiniteNotForSlot()
		{
			return L("Things that never run out of rounds cannot go in", "弾が無限のものは入れられません");
		}

		/// <summary>The caliber it takes, how many rounds are in it and how many it holds. False: none of these things.</summary>
		private static bool MagState(FVRPhysicalObject o, out FireArmRoundType type, out int loaded, out int capacity)
		{
			type = default(FireArmRoundType);
			loaded = capacity = 0;
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			if (mag != null)
			{
				type = mag.RoundType;
				MinigunBox box = mag as MinigunBox; // its own count
				loaded = box != null ? Mathf.Max(0, box.NumBulletsLeft) : mag.m_numRounds;
				capacity = box != null ? BoxFull(box) : mag.m_capacity;
				return true;
			}
			FVRFireArmClip clip = o as FVRFireArmClip;
			if (clip != null)
			{
				type = clip.RoundType;
				loaded = clip.m_numRounds;
				capacity = clip.m_capacity;
				return true;
			}
			List<FVRFireArmChamber> chs = ItemState.SingleUseChambers(o);
			if (chs != null)
			{
				// a single-use launcher: its chambers (a fired round counts as none)
				type = chs[0].RoundType;
				capacity = chs.Count;
				foreach (FVRFireArmChamber c in chs) if (c.IsFull && !c.IsSpent) loaded++;
				return true;
			}
			Speedloader sl = o as Speedloader;
			if (sl == null || sl.Chambers == null || sl.Chambers.Count == 0 || sl.Chambers[0] == null) return false;
			type = sl.Chambers[0].Type;
			capacity = sl.Chambers.Count;
			foreach (SpeedloaderChamber c in sl.Chambers) if (c == null || c.IsLoaded) loaded++;
			return true;
		}

		// ---------- multi-caliber magazines ----------
		// OpenScripts2's MultiCaliberMagazine (ModulAR15Magazine and others): while empty, it can be set to any of its calibers
		// (SetCartridge; OpenScripts2 does it itself when a round is put in by hand). Found by name, read by reflection: no
		// reference to OpenScripts2. The user, a56: an empty one could not be filled from the AMMO tab in another caliber.

		private static readonly Dictionary<int, MonoBehaviour> _multiCal = new Dictionary<int, MonoBehaviour>(); // by the magazine; null = none
		private static bool _multiCalFailLogged;
		private static readonly HashSet<string> _oldMultiCalLogged = new HashSet<string>();

		private static MonoBehaviour MultiCaliber(FVRPhysicalObject o)
		{
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			if (mag == null) return null;
			int id = mag.GetInstanceID();
			MonoBehaviour m;
			if (_multiCal.TryGetValue(id, out m) && (m == null || m.gameObject != null)) return m;
			if (_multiCal.Count > 2000) _multiCal.Clear();
			m = null;
			foreach (MonoBehaviour c in mag.GetComponentsInChildren<MonoBehaviour>(true))
			{
				if (c == null || c.GetType().Name != "MultiCaliberMagazine") continue;
				FieldInfo f = c.GetType().GetField("Magazine", BindingFlags.Instance | BindingFlags.Public);
				if (f == null)
				{
					// the older OpenScripts (Cityrobo.MultiCaliberMagazine): it does not save the caliber it is set to, so stored and
					// shown again the magazine is back in its first caliber, and its rounds become rounds of that caliber. Left alone.
					if (_oldMultiCalLogged.Add(mag.ObjectWrapper != null ? mag.ObjectWrapper.ItemID : mag.name))
						StashBoardPlugin.Log.LogInfo("Ammo: " + mag.name + " has the older OpenScripts' multi-caliber script (" + c.GetType().FullName
							+ "), which does not save its caliber: the AMMO tab fills it only in the caliber it has.");
					continue;
				}
				if (!ReferenceEquals(f.GetValue(c), mag)) continue;
				m = c;
				break;
			}
			_multiCal[id] = m;
			return m;
		}

		/// <summary>The calibers an empty multi-caliber magazine can be set to, with their capacity (0: as it is); null if none.</summary>
		private static Dictionary<FireArmRoundType, int> MultiCalibers(FVRPhysicalObject o)
		{
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			if (mag == null || mag.m_numRounds != 0) return null;
			MonoBehaviour m = MultiCaliber(o);
			if (m == null) return null;
			try
			{
				FieldInfo f = m.GetType().GetField("CaliberDefinitions", BindingFlags.Instance | BindingFlags.Public);
				IEnumerable list = f != null ? f.GetValue(m) as IEnumerable : null;
				if (list == null) return null;
				Dictionary<FireArmRoundType, int> cals = new Dictionary<FireArmRoundType, int>();
				foreach (object d in list)
				{
					if (d == null) continue;
					FieldInfo rt = d.GetType().GetField("RoundType"), cap = d.GetType().GetField("Capacity");
					if (rt == null) continue;
					FireArmRoundType t = (FireArmRoundType)rt.GetValue(d);
					if (!cals.ContainsKey(t)) cals[t] = cap != null ? (int)cap.GetValue(d) : 0;
				}
				return cals.Count > 1 ? cals : null;
			}
			catch (Exception ex)
			{
				if (!_multiCalFailLogged) StashBoardPlugin.Log.LogWarning("Ammo: a multi-caliber magazine could not be read (logged once): " + ex.Message);
				_multiCalFailLogged = true;
				return null;
			}
		}

		/// <summary>Sets an empty multi-caliber magazine to this caliber. False if it could not.</summary>
		private static bool SetMultiCaliber(FVRPhysicalObject o, FireArmRoundType t)
		{
			MonoBehaviour m = MultiCaliber(o);
			if (m == null) return false;
			try
			{
				MethodInfo set = m.GetType().GetMethod("SetCartridge", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(FireArmRoundType), typeof(bool) }, null);
				return set != null && (bool)set.Invoke(m, new object[] { t, false });
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Ammo: a multi-caliber magazine could not be set to " + t + ": " + (ex.InnerException ?? ex).Message);
				return false;
			}
		}

		/// <summary>One round more. False if it did not go in.</summary>
		private static bool AddOneRound(FVRPhysicalObject o, FireArmRoundClass cls, bool sound)
		{
			FireArmRoundType t;
			int before, after, cap;
			if (!MagState(o, out t, out before, out cap) || before >= cap) return false;
			if (ItemState.SingleUseChambers(o) != null) return false; // loaded in its data instead (LoadLauncher)
			try
			{
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				FVRFireArmClip clip = o as FVRFireArmClip;
				Speedloader sl = o as Speedloader;
				MinigunBox box = o as MinigunBox;
				if (box != null)
				{
					if (cls != box.RoundClass) return false; // it holds one kind only
					box.NumBulletsLeft++;
				}
				else if (mag != null) mag.AddRound(cls, sound, true);
				else if (clip != null) clip.AddRound(cls, sound, true);
				else
					foreach (SpeedloaderChamber c in sl.Chambers)
					{
						if (c == null || c.IsLoaded) continue;
						c.Load(cls, sound);
						break;
					}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Ammo: adding a round to " + Named(o) + ": " + ex.Message); // it may be in all the same (e.g. no sound set)
			}
			return MagState(o, out t, out after, out cap) && after > before;
		}
	}
}
