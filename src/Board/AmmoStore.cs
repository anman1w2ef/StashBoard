using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Rounds go into a set by themselves: let go of in front of the AMMO tab, taken out there with B / Y (from the hand, a magazine, a
	/// clip or a speedloader), or by UNLOAD TABLE (the loose rounds on the table and those in the magazines lying on it). They go onto
	/// stacks with the same kind in the set that have room (stacks of only that kind first), then into the set's first free cells, page by
	/// page from the top left: lying down, and rounds longer than a cell (rockets) also standing up where lying down they do not fit (until
	/// 1.3.2-a18 only lying down). What finds no place stays where it is (in its magazine, in the hand, on the table); only rounds let go
	/// of in front of the tab fall, as anywhere. The data is changed first; boards that show the page follow.
	/// </summary>
	public partial class Board
	{
		private BoardButton _unloadTableButton;

		/// <summary>So many rounds of a kind.</summary>
		private class RoundRun
		{
			public RoundKind Kind;
			public FireArmRoundClass Class;
			public int Count;
		}

		// ---------- putting rounds into a set ----------

		/// <summary>Where rounds go: the AMMO tab's set while it is open, else the set this board shows.</summary>
		private StashGroup RoundsGoTo()
		{
			if (_ammoBag != null && AmmoTabOpen()) return BagRounds(); // a bag's speedloader panel: where UNLOAD puts them
			return AmmoTabOpen() && _ammoGroup != null && Data.Groups.Contains(_ammoGroup) ? _ammoGroup : Group;
		}

		private bool AmmoTabOpen()
		{
			// a bag's panel counts as a small board too (a81 left it out here, so nothing could be put in at its speedloader panel)
			return (!IsMini || _ammoBag != null) && !_closing && _ammoRoot != null && _ammoRoot.activeInHierarchy;
		}

		/// <summary>Puts up to n rounds of a kind into the set. Returns how many found a place.</summary>
		private int StoreRounds(StashGroup g, RoundKind k, FireArmRoundClass cls, int n)
		{
			if (g == null || k == null || n <= 0) return 0;
			FVRObject fo = LookupObject(k.Id);
			FVRFireArmRound r = fo != null ? ItemState.SpawnLoose(fo, transform.position - transform.forward * 0.12f, transform.rotation) : null; // a sample, for its size
			if (r == null) return 0;
			int left = n;
			try
			{
				int max = MaxRoundsIn(g, r);
				string text = k.Id + "|" + ((int)cls).ToString(CultureInfo.InvariantCulture);
				if (max > 1)
					foreach (StackRef s in StacksToFill(g, k, max))
					{
						int add = Mathf.Min(left, max - DataCount(s.Entry));
						if (add <= 0) continue;
						DropKeptCopies(s.Page, s.Entry); // a hidden copy would come back with the old rounds
						if (s.Entry.Proxies == null) s.Entry.Proxies = new List<string>();
						for (int i = 0; i < add; i++) s.Entry.Proxies.Add(text);
						foreach (Board b in All)
							if (b != null && !b._closing && b._pageRef == s.Page) b.StackChanged(s.Entry, false);
						left -= add;
						if (left == 0) break;
					}
				if (left > 0) left = NewStacks(g, r, text, max, left);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Putting " + k.Name + " into " + g.Name + " failed: " + ex);
			}
			finally
			{
				r.gameObject.SetActive(false);
				Destroy(r.gameObject);
			}
			if (left < n)
			{
				SaveSoon();
				_ammoNext = 0f;
				MarkRounds(g, k, n - left);
			}
			return n - left;
		}

		/// <summary>How many of these rounds a cell of the set holds.</summary>
		private int MaxRoundsIn(StashGroup g, FVRFireArmRound r)
		{
			return Mathf.Max(1, MaxRoundsPerSlot(r, g));
		}

		/// <summary>The set's stacks with this kind that have room, in the order they are filled: only this kind first, then by page and place.</summary>
		private static List<StackRef> StacksToFill(StashGroup g, RoundKind k, int max)
		{
			List<StackRef> list = new List<StackRef>();
			foreach (StashPage p in g.Pages)
			{
				if (p == null || p.Entries == null) continue;
				bool shown = SharerOf(p, null) != null;
				foreach (StashEntry e in p.Entries.OrderBy(x => x.Y).ThenBy(x => x.X))
				{
					if (!IsRoundStack(e) || DataCount(e) >= max) continue;
					int n = KindOf(e.ItemID) == k ? 1 : 0;
					if (e.Proxies != null) foreach (string s in e.Proxies) if (KindOfProxy(s) == k) n++;
					if (n == 0 || (shown && StackInHand(p, e))) continue;
					list.Add(new StackRef { Page = p, Entry = e, Count = n, Shown = shown });
				}
			}
			return list.OrderByDescending(s => s.Count == DataCount(s.Entry)).ToList(); // (keeps the order within each)
		}

		/// <summary>It is being taken into a hand. One still loading can be added to: its rounds are read from the data when it arrives.</summary>
		private static bool StackInHand(StashPage p, StashEntry e)
		{
			foreach (Board b in All)
			{
				if (b == null || b._closing || b._pageRef != p) continue;
				if (b._retrieveHand != null && b._retrieveEntry == e) return true;
				Displayed d;
				if (b._displayed.TryGetValue(e.Id, out d) && (d.Obj == null || InHand(d))) return true;
			}
			return false;
		}

		/// <summary>
		/// New stacks in the set's first free cells, page by page: lying down while they fit on the page, then (rounds longer than a
		/// cell, such as rockets) standing up in the gaps left there. Returns how many rounds found no place.
		/// </summary>
		private int NewStacks(StashGroup g, FVRFireArmRound r, string text, int max, int n)
		{
			string why;
			if (CheckStorable(r, out why) != null) return n;
			Bounds b = ComputeLocalBounds(r.transform);
			Quaternion lying = OrientForBoard(Quaternion.LookRotation(Vector3.right, Vector3.up), b, null, false); // lying down, pointing right
			Quaternion standing = Quaternion.AngleAxis(90f, Vector3.forward) * lying; // turned a quarter in the board's plane: pointing up
			int lw, lh, sw, sh;
			string src;
			float longCm, shortCm, depth;
			Footprint(r, b, lying, out lw, out lh, out src, out longCm, out shortCm, out depth);
			Footprint(r, b, standing, out sw, out sh, out src, out longCm, out shortCm, out depth);
			bool canStand = sw != lw || sh != lh; // (a round as wide as long has one footprint)
			int stood = 0;
			StashEntry first = null;
			foreach (StashPage p in g.Pages)
			{
				if (p == null || p.Entries == null) continue;
				int x, y;
				bool any = false;
				while (n > 0)
				{
					Quaternion rot = lying;
					int w = lw, h = lh;
					if (!FirstFree(g, p, w, h, out x, out y))
					{
						if (!canStand || !FirstFree(g, p, sw, sh, out x, out y)) break;
						rot = standing;
						w = sw;
						h = sh;
						stood++;
					}
					if (first == null)
					{
						first = ScanToEntry(r, 0);
						if (first == null)
						{
							StashBoardPlugin.Log.LogWarning("Rounds: the game could not read " + Named(r) + "; no new stack was made.");
							return n;
						}
						first.Caliber = CaliberOf(r);
						first.LongCm = longCm;
						first.ShortCm = shortCm;
						first.SizeRev = SizeRules.RulesRevision;
						ModNames.Learn(first.ItemID);
						first.Proxies = new List<string>();
					}
					StashEntry e = first.Copy();
					e.Id = Guid.NewGuid().ToString("N");
					e.X = x;
					e.Y = y;
					e.LocalRot = rot;
					e.W = w;
					e.H = h;
					int here = Mathf.Min(n, max);
					for (int i = 1; i < here; i++) e.Proxies.Add(text);
					p.Entries.Add(e);
					_opened.Add(e.Id); // just stored: real until the game ends
					n -= here;
					any = true;
				}
				if (any)
					foreach (Board o in All)
						if (o != null && !o._closing && o._pageRef == p)
						{
							o._syncDue = true; // it has no card yet: loaded (SyncShared)
							o._syncAt = 0f;
						}
				if (n <= 0) break;
			}
			if (stood > 0) StashBoardPlugin.Detail("Rounds: " + stood + " new stack(s) of " + Named(r) + " stand up (" + sw + "x" + sh + "); lying down (" + lw + "x" + lh + ") they did not fit there.");
			return n;
		}

		/// <summary>The first free place on a page, row by row from the top left.</summary>
		private static bool FirstFree(StashGroup g, StashPage p, int w, int h, out int x, out int y)
		{
			BagDef bag;
			PageLayout layout = Bags.LayoutOfPage(p, out bag) ?? SetLayout(g); // the set's grid as the board shows it (until 1.3.2-a11 its size unchecked); a bag's: its compartments
			for (y = 0; y + h <= layout.Rows; y++)
				for (x = 0; x + w <= layout.Cols; x++)
				{
					if (!layout.IsFree(p, x, y, w, h)) continue;
					if (bag != null && bag.IsPouchSection(layout.SectionOf(x, y))) continue; // only pouches go into pouch slots
					bool free = true;
					// the rest of a stack just taken comes back to its place in a moment
					foreach (Board b in All)
					{
						if (b == null) continue;
						foreach (Remainder m in b._remainders)
							if (m.Page == p && PageLayout.Overlap(x, y, w, h, m.From.X, m.From.Y, m.From.W, m.From.H)) free = false;
					}
					if (free) return true;
				}
			x = y = -1;
			return false;
		}

		private static string NoRoomIn(StashGroup g)
		{
			return L("No room in " + g.Name, g.Name + " に空きがありません");
		}

		// ---------- which rounds an item has ----------

		/// <summary>Adds rounds to the list; false if the game cannot tell what kind they are.</summary>
		private static bool AddRun(List<RoundRun> list, FVRObject fo, FireArmRoundClass cls, int n)
		{
			RoundKind k = fo != null ? KindOf(fo.ItemID) : null;
			if (k == null) return false;
			foreach (RoundRun r in list)
				if (r.Kind == k && r.Class == cls)
				{
					r.Count += n;
					return true;
				}
			list.Add(new RoundRun { Kind = k, Class = cls, Count = n });
			return true;
		}

		/// <summary>A loose round with what is palmed with it. Null: the kind of one of them is not known.</summary>
		private static List<RoundRun> RunsOf(FVRFireArmRound r)
		{
			List<RoundRun> list = new List<RoundRun>();
			if (!AddRun(list, ItemState.ObjectOf(r), r.RoundClass, 1)) return null;
			if (r.ProxyRounds != null)
				foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds)
					if (p != null && !AddRun(list, ItemState.ObjectOf(r, p), p.Class, 1)) return null;
			return list;
		}

		/// <summary>A magazine, clip or speedloader rounds can be taken out of (not one in a gun, not an endless one).</summary>
		private static bool CanBeEmptied(FVRPhysicalObject o)
		{
			Speedloader sl = o as Speedloader;
			if (sl != null) return sl.Chambers != null;
			FVRFireArmClip clip = o as FVRFireArmClip;
			if (clip != null) return !clip.IsInfinite && clip.FireArm == null;
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			return mag != null && !(mag is sblpCell) && !mag.IsInfinite && !mag.IsIntegrated && mag.FireArm == null && mag.AttachableFireArm == null;
		}

		/// <summary>The rounds in a magazine, clip or speedloader (no fired casings). Null: the kind of one of them is not known.</summary>
		private static List<RoundRun> RunsIn(FVRPhysicalObject o)
		{
			List<RoundRun> list = new List<RoundRun>();
			MinigunBox box = o as MinigunBox;
			if (box != null) return box.NumBulletsLeft <= 0 || AddRun(list, RoundItem(box.RoundType, box.RoundClass), box.RoundClass, box.NumBulletsLeft) ? list : null;
			Speedloader sl = o as Speedloader;
			if (sl != null)
			{
				foreach (SpeedloaderChamber c in sl.Chambers)
					if (c != null && c.IsLoaded && !c.IsSpent && !AddRun(list, RoundItem(c.Type, c.LoadedClass), c.LoadedClass, 1)) return null;
				return list;
			}
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			FVRFireArmClip clip = o as FVRFireArmClip;
			int n = mag != null ? mag.m_numRounds : clip != null ? clip.m_numRounds : 0;
			for (int i = 0; i < n; i++)
			{
				FireArmRoundType type;
				FireArmRoundClass cls;
				FVRObject fo;
				if (!RoundAt(o, i, out type, out cls, out fo) || !AddRun(list, fo, cls, 1)) return null;
			}
			return list;
		}

		/// <summary>Round number i of a magazine or clip (0: the one put in first).</summary>
		private static bool RoundAt(FVRPhysicalObject o, int i, out FireArmRoundType type, out FireArmRoundClass cls, out FVRObject fo)
		{
			type = default(FireArmRoundType);
			cls = default(FireArmRoundClass);
			fo = null;
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			FVRFireArmClip clip = o as FVRFireArmClip;
			if (mag != null)
			{
				if (mag.LoadedRounds == null || i < 0 || i >= mag.LoadedRounds.Length || mag.LoadedRounds[i] == null) return false;
				type = mag.RoundType;
				cls = mag.LoadedRounds[i].LR_Class;
				fo = mag.LoadedRounds[i].LR_ObjectWrapper;
			}
			else if (clip != null)
			{
				if (clip.LoadedRounds == null || i < 0 || i >= clip.LoadedRounds.Length || clip.LoadedRounds[i] == null) return false;
				type = clip.RoundType;
				cls = clip.LoadedRounds[i].LR_Class;
				fo = clip.LoadedRounds[i].LR_ObjectWrapper;
			}
			if (fo == null) fo = RoundItem(type, cls);
			return fo != null;
		}

		/// <summary>The round's item for a caliber and class; null if the game has none.</summary>
		private static FVRObject RoundItem(FireArmRoundType type, FireArmRoundClass cls)
		{
			try { return AM.GetRoundSelfPrefab(type, cls); }
			catch (Exception) { return null; } // not one of the caliber's classes
		}

		/// <summary>The one kind an M134 box takes (it holds a single kind).</summary>
		private static RoundKind BoxKind(MinigunBox box)
		{
			FVRObject fo = box != null ? RoundItem(box.RoundType, box.RoundClass) : null;
			return fo != null ? KindOf(fo.ItemID) : null;
		}

		/// <summary>
		/// Takes so many live rounds of each kind out of a magazine, clip or speedloader, the top ones first (changes take). The others
		/// keep their order; fired casings in a speedloader stay. Not with RemoveRound: with infinite ammo it does nothing, and the
		/// rounds would be doubled.
		/// </summary>
		private static void TakeOut(FVRPhysicalObject o, Dictionary<RoundKind, int> take)
		{
			MinigunBox box = o as MinigunBox;
			Speedloader sl = o as Speedloader;
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			FVRFireArmClip clip = o as FVRFireArmClip;
			FVRObject fo;
			if (box != null)
			{
				foreach (int n in take.Values) box.NumBulletsLeft = Mathf.Max(0, box.NumBulletsLeft - n); // one kind only
				return;
			}
			if (sl != null)
			{
				foreach (SpeedloaderChamber c in sl.Chambers)
					if (c != null && c.IsLoaded && !c.IsSpent && TakeOne(take, RoundItem(c.Type, c.LoadedClass))) c.Unload();
				return;
			}
			int count = mag != null ? mag.m_numRounds : clip != null ? clip.m_numRounds : 0;
			bool[] gone = new bool[count];
			for (int i = count - 1; i >= 0; i--)
			{
				FireArmRoundType type;
				FireArmRoundClass cls;
				gone[i] = RoundAt(o, i, out type, out cls, out fo) && TakeOne(take, fo);
			}
			int left = 0;
			for (int i = 0; i < count; i++)
			{
				if (gone[i]) continue;
				if (mag != null) mag.LoadedRounds[left] = mag.LoadedRounds[i];
				else clip.LoadedRounds[left] = clip.LoadedRounds[i];
				left++;
			}
			for (int i = left; i < count; i++)
				if (mag != null) mag.LoadedRounds[i] = null;
				else clip.LoadedRounds[i] = null;
			if (mag != null)
			{
				mag.m_numRounds = left;
				mag.UpdateBulletDisplay();
			}
			else if (clip != null)
			{
				clip.m_numRounds = left;
				clip.UpdateBulletDisplay();
			}
		}

		private static bool TakeOne(Dictionary<RoundKind, int> take, FVRObject fo)
		{
			RoundKind k = fo != null ? KindOf(fo.ItemID) : null;
			int n;
			if (k == null || !take.TryGetValue(k, out n) || n <= 0) return false;
			take[k] = n - 1;
			return true;
		}

		/// <summary>The round that comes out of a held magazine, clip or speedloader next.</summary>
		private static bool TopRound(FVRPhysicalObject o, out FireArmRoundType type, out FireArmRoundClass cls, out FVRObject fo)
		{
			type = default(FireArmRoundType);
			cls = default(FireArmRoundClass);
			fo = null;
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			FVRFireArmClip clip = o as FVRFireArmClip;
			Speedloader sl = o as Speedloader;
			if (mag != null)
			{
				return !mag.IsInfinite && mag.HasARound() && RoundAt(mag, mag.m_numRounds - 1, out type, out cls, out fo);
			}
			else if (clip != null)
			{
				return !clip.IsInfinite && clip.HasARound() && RoundAt(clip, clip.m_numRounds - 1, out type, out cls, out fo);
			}
			else
			{
				SpeedloaderChamber c = sl != null ? NextChamber(sl) : null;
				if (c == null) return false;
				type = c.Type;
				cls = c.LoadedClass;
			}
			fo = RoundItem(type, cls);
			return fo != null;
		}

		private static void RemoveTop(FVRPhysicalObject o)
		{
			FVRFireArmMagazine mag = o as FVRFireArmMagazine;
			FVRFireArmClip clip = o as FVRFireArmClip;
			Speedloader sl = o as Speedloader;
			if (mag != null) mag.RemoveRound();
			else if (clip != null) clip.RemoveRound();
			else if (sl != null)
			{
				SpeedloaderChamber c = NextChamber(sl);
				if (c != null) c.Unload();
			}
		}

		/// <summary>The first chamber with a live round (the game takes them out in this order).</summary>
		private static SpeedloaderChamber NextChamber(Speedloader sl)
		{
			if (sl.Chambers != null)
				foreach (SpeedloaderChamber c in sl.Chambers) if (c != null && c.IsLoaded && !c.IsSpent) return c;
			return null;
		}

		// ---------- in front of the AMMO tab ----------

		/// <summary>
		/// The hand (board local lp) is in front of the open AMMO tab: over it (its slot too) or up to 2 cm past its edges (not on the
		/// grid's side), at most 15 cm in front of it or 10 cm behind its face. As at the bin, only the hand counts.
		/// </summary>
		private bool HandAtAmmo(Vector3 lp)
		{
			if (!AmmoTabOpen()) return false;
			float m = 0.02f / Mathf.Max(0.01f, _scale), z = lp.z * _scale;
			if (z < -0.15f || z > 0.10f) return false;
			if (IsBagBoard)
			{
				// a bag's speedloader panel (1.4.0-a81): all of it, as above
				int side = AmmoSideNow;
				float x = lp.x - SpeedloaderMiddle(side), half = _slW / 2f, inner = SpeedloaderOnly ? m : 0f;
				return x > -half - (side < 0 ? m : inner) && x < half + (side < 0 ? inner : m) && Mathf.Abs(lp.y) < BagOuterTop() + m;
			}
			if (lp.x > _miniX1 + m) return false;
			if (lp.y > _miniBot && lp.y < _miniTop + m) return lp.x > _miniX0;
			return lp.y > _panelBot && lp.y <= _miniBot && lp.x > _slotCenter.x - _slotSize / 2f - m; // the slot, right of the table's buttons
		}

		private static string AmmoDropText(StashGroup g)
		{
			return L("Let go: into " + g.Name, "離すと " + g.Name + " に入ります");
		}

		private bool RoundsCanGo()
		{
			if (!Loaders.Ready())
			{
				AmmoSays(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return false;
			}
			if (_ammoBag != null && Bags.WriteFailed)
			{
				Bags.Save();
				AmmoSays(L("bags.json could not be saved (see the log), so nothing was stored.", "bags.json を保存できなかったため、しまっていません（ログを参照）。"));
				return false;
			}
			if (_ammoBag == null && StashBoardPlugin.Store.WriteFailed)
			{
				StashBoardPlugin.Store.Save();
				AmmoSays(L("The stash file could not be saved (see the log), so nothing was stored.", "倉庫ファイルを保存できなかったため、しまっていません（ログを参照）。"));
				return false;
			}
			RefreshKinds();
			return true;
		}

		/// <summary>B / Y in front of the tab: one round into its set. False if it finds no place (it then stays where it is).</summary>
		private bool StoreOne(FVRObject fo, FireArmRoundClass cls)
		{
			if (fo == null || !RoundsCanGo()) return false;
			StashGroup g = RoundsGoTo();
			RoundKind k = KindOf(fo.ItemID);
			if (k == null)
			{
				AmmoSays(L("The game does not know this kind of round", "この弾の種類がわかりません"));
				return false;
			}
			if (StoreRounds(g, k, cls, 1) == 1)
			{
				AmmoSays(k.Name + "  ->  " + g.Name, KindShown(k));
				return true;
			}
			AmmoSays(NoRoomIn(g));
			return false;
		}

		/// <summary>Rounds let go of in front of the tab: into its set; those without a place fall.</summary>
		private void DropAtAmmo(FVRFireArmRound held)
		{
			if (held == null || held.IsSpent || !RoundsCanGo()) return;
			StashGroup g = RoundsGoTo();
			List<RoundRun> runs = RunsOf(held);
			if (runs == null)
			{
				AmmoSays(L("The game does not know this kind of round", "この弾の種類がわかりません"));
				return;
			}
			int all = 0, done = 0;
			foreach (RoundRun r in runs)
			{
				all += r.Count;
				int got = StoreRounds(g, r.Kind, r.Class, r.Count);
				r.Count -= got;
				done += got;
			}
			if (done == 0 && all == 1)
			{
				AmmoSays(NoRoomIn(g));
				return;
			}
			Vector3 at = held.transform.position;
			held.gameObject.SetActive(false);
			Destroy(held.gameObject);
			foreach (RoundRun r in runs) Scatter(r.Kind, r.Count, at);
			AmmoSays(done == 0 ? NoRoomIn(g) : StoredText(done, g) + (done < all ? "   " + FellOut(all - done) : ""), done == all && runs.TrueForAll(r => KindShown(r.Kind)));
			StashBoardPlugin.Detail("Ammo: " + done + " of " + all + " round(s) let go of at the tab went into " + g.Name + ".");
		}

		/// <summary>Its row is on the list (the caliber shown): the mark there says it went in.</summary>
		private bool KindShown(RoundKind k) { return _ammoCal.HasValue && _ammoCal.Value == k.Type; }

		private static string StoredText(int n, StashGroup g)
		{
			return L(n + (n == 1 ? " round" : " rounds") + "  ->  " + g.Name, n + " 発  ->  " + g.Name);
		}

		/// <summary>Single rounds lying around a place.</summary>
		private void Scatter(RoundKind k, int n, Vector3 at)
		{
			FVRObject fo = n > 0 ? LookupObject(k.Id) : null;
			for (int i = 0; i < n; i++)
				ItemState.SpawnLoose(fo, at + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
		}

		// ---------- UNLOAD TABLE ----------

		private class TableRounds
		{
			public FVRPhysicalObject Obj;
			public List<RoundRun> Runs;
			public bool Loose;
		}

		/// <summary>
		/// The live rounds lying on the table, and those in the magazines, clips and speedloaders on it, go into the set (RoundsGoTo).
		/// What has no room there stays in its magazine (many loose rounds slow the game down).
		/// </summary>
		private void PressUnloadTable()
		{
			if (_table == null)
			{
				AmmoSays(L("This set has no table", "このセットにはテーブルがありません"));
				return;
			}
			if (!RoundsCanGo()) return;
			StashGroup g = RoundsGoTo();
			List<TableRounds> found = new List<TableRounds>();
			int unknown = 0;
			ItemsOnTable();
			foreach (Rigidbody rb in _tableRiders)
			{
				FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
				if (o == null || IsViseThing(o)) continue;
				FVRFireArmRound r = o as FVRFireArmRound;
				if (r != null ? r.IsSpent : !CanBeEmptied(o)) continue;
				List<RoundRun> runs = r != null ? RunsOf(r) : RunsIn(o);
				if (runs == null) unknown++;
				else if (runs.Count > 0) found.Add(new TableRounds { Obj = o, Runs = runs, Loose = r != null });
			}
			_tableRiders.Clear();
			if (unknown > 0) StashBoardPlugin.Log.LogInfo("Unload table: " + unknown + " item(s) with rounds the game does not know were left alone.");
			if (found.Count == 0)
			{
				AmmoSays(L("No rounds on the table", "テーブルの上に弾はありません"));
				return;
			}

			// all of a kind at once
			Dictionary<RoundKind, RoundRun> all = new Dictionary<RoundKind, RoundRun>();
			int total = 0;
			foreach (TableRounds t in found)
				foreach (RoundRun r in t.Runs)
				{
					RoundRun sum;
					if (!all.TryGetValue(r.Kind, out sum)) all[r.Kind] = sum = new RoundRun { Kind = r.Kind, Class = r.Class };
					sum.Count += r.Count;
					total += r.Count;
				}
			Dictionary<RoundKind, int> stored = new Dictionary<RoundKind, int>();
			int done = 0;
			foreach (RoundRun r in all.Values)
			{
				int got = StoreRounds(g, r.Kind, r.Class, r.Count);
				stored[r.Kind] = got;
				done += got;
			}

			// and out of what they were in, the loose ones first; what has no room stays where it is
			foreach (TableRounds t in found.OrderByDescending(x => x.Loose))
			{
				Dictionary<RoundKind, int> take = new Dictionary<RoundKind, int>();
				int took = 0;
				foreach (RoundRun r in t.Runs)
				{
					int use = Mathf.Min(r.Count, stored[r.Kind]);
					if (use == 0) continue;
					stored[r.Kind] -= use;
					r.Count -= use;
					int before;
					take.TryGetValue(r.Kind, out before);
					take[r.Kind] = before + use;
					took += use;
				}
				if (took == 0) continue;
				if (!t.Loose)
				{
					TakeOut(t.Obj, take);
					continue;
				}
				Vector3 at = t.Obj.transform.position + Vector3.up * 0.05f;
				t.Obj.gameObject.SetActive(false);
				Destroy(t.Obj.gameObject);
				foreach (RoundRun r in t.Runs) Scatter(r.Kind, r.Count, at); // the rest of a stack (at most what a hand holds)
			}
			StashBoardPlugin.Log.LogInfo("Unload table: " + done + " of " + total + " round(s) from " + found.Count + " item(s) into " + g.Name
				+ (done < total ? "; no room for the rest, left as it is" : "") + ".");
			AmmoSays(done == 0 ? NoRoomIn(g) : StoredText(done, g) + (done < total ? "   " + L("(no room for " + (total - done) + ")", "（" + (total - done) + " 発は入りません）") : ""));
		}
	}
}
