using System;
using System.Collections.Generic;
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
					string name = string.IsNullOrEmpty(c.Name) ? c.ObjectID.DisplayName : c.Name.Trim();
					if (!names.Add(name)) name = c.ObjectID.DisplayName; // two kinds with the same short name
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
				k = new RoundKind { Id = itemId, Type = fo.RoundType, Name = fo.DisplayName };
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
			if (got > 0) SaveSoon();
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
			if (mag == null || mag is CartridgeBox || mag.IsIntegrated || mag.FireArm != null || mag.AttachableFireArm != null) return NotForSlot();
			return mag.IsInfinite ? InfiniteNotForSlot() : CapacityOf(mag) > 0 ? null : NotForSlot();
		}

		private static string NotForSlot()
		{
			return L("Only magazines, clips, speedloaders, belt boxes and single-use launchers", "入れられるのは、マガジン・クリップ・スピードローダー・ベルトボックス・使い捨てランチャーです");
		}

		private static string InfiniteNotForSlot()
		{
			return L("It never runs out of rounds", "弾が無限のものは入れられません");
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
