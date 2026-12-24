using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Keep pages (MEMORY): a page that is left stays hidden, so it comes back at once. PRELOAD: the models of the items on the
	/// pages around (and where other sets open) are loaded in the background, once the page and the vise have finished loading;
	/// it pauses when the PC's memory runs low.
	/// </summary>
	public partial class Board
	{
		// ---------- kept pages ----------

		private class KeptItem
		{
			public Displayed D;
			public int X, Y, W, H;
			public Quaternion Rot;
			public List<FVRPhysicalObject> Contents = new List<FVRPhysicalObject>(); // a bag's contents (not its children)
		}

		private class KeptPage
		{
			public StashPage Page;
			public StashGroup Group;
			public bool Pinned; // the page its set opens on (Last page of each set): let go last
			public string Layout;
			public float Used;
			public List<KeptItem> Items = new List<KeptItem>();
		}

		private readonly List<KeptPage> _kept = new List<KeptPage>();
		private string _lastLoad = "";

		/// <summary>Kept items stand where they stood: only valid on a board of the same size.</summary>
		private string LayoutKey()
		{
			return _cols + "x" + _rows + "@" + _cs.ToString("0.0000", CultureInfo.InvariantCulture) + "/" + _scale.ToString("0.000", CultureInfo.InvariantCulture);
		}

		private void KeepItem(KeptPage kp, Displayed d)
		{
			StashEntry e = d.Entry;
			KeptItem k = new KeptItem { D = d, X = e.X, Y = e.Y, W = e.W, H = e.H, Rot = e.LocalRot };
			foreach (FVRPhysicalObject c in ContentsOf(d.Obj))
				if (c != null && !c.transform.IsChildOf(d.Obj.transform)) { k.Contents.Add(c); c.gameObject.SetActive(false); }
			d.Obj.gameObject.SetActive(false); // stays in _lockedByUs if a window is open: unlocked when it closes
			kp.Items.Add(k);
		}

		/// <summary>Shows a kept item again; false (and the item removed) if it cannot be used any more.</summary>
		private bool RestoreKept(KeptItem k)
		{
			Displayed d = k.D;
			StashEntry e = d.Entry;
			if (d.Obj == null || k.X != e.X || k.Y != e.Y || k.W != e.W || k.H != e.H || Quaternion.Angle(k.Rot, e.LocalRot) > 0.5f)
			{
				DestroyKeptItem(k);
				return false;
			}
			foreach (FVRPhysicalObject c in k.Contents) if (c != null) c.gameObject.SetActive(true);
			d.Obj.gameObject.SetActive(true);
			_displayed[e.Id] = d;
			_displayedByObj[d.Obj] = d;
			RegisterParts(d.Obj);
			if (_modal != ModalKind.None) LockItem(d.Obj);
			SetSlot(e, d.Lossy || _missingParts.ContainsKey(e.Id) ? SlotState.MissingParts : SlotState.Loaded);
			RefreshCountText(e);
			SetCardTextDepth(e, d.FrontZ);
			if (d.NeedW > 0 && d.FitChecked)
			{
				d.FitChecked = false; // there may be room for its size now
				StartCoroutine(RefitLater(d, 0.5f, true));
			}
			if (ItemState.ApplicableParts(e.Parts) > 0) StartCoroutine(ReapplyParts(d)); // a script may have reset a stock when shown again
			return true;
		}

		private KeptPage TakeKept(StashPage page)
		{
			KeptPage kp = _kept.Find(x => x.Page == page);
			if (kp == null) return null;
			_kept.Remove(kp);
			if (kp.Layout != LayoutKey()) { DestroyKept(kp); return null; }
			return kp;
		}

		private void DestroyKeptItem(KeptItem k)
		{
			foreach (FVRPhysicalObject c in k.Contents) if (c != null) Destroy(c.gameObject);
			if (k.D != null && k.D.Obj != null)
			{
				_lockedByUs.Remove(k.D.Obj);
				Destroy(k.D.Obj.gameObject);
			}
		}

		private void DestroyKept(KeptPage kp)
		{
			foreach (KeptItem k in kp.Items) DestroyKeptItem(k);
			kp.Items.Clear();
		}

		private void ClearKept()
		{
			foreach (KeptPage kp in _kept) DestroyKept(kp);
			_kept.Clear();
		}

		/// <summary>
		/// At most Pages to keep pages (pages a set opens on not counted): the one left longest ago goes first.
		/// Not limited by memory: what their items' models take stays loaded anyway; keeping them adds only the items themselves.
		/// </summary>
		private void TrimKept()
		{
			int max = Mathf.Clamp(StashBoardPlugin.PagesKept.Value, 1, 20);
			while (true)
			{
				int unpinned = 0;
				foreach (KeptPage kp in _kept) if (!kp.Pinned) unpinned++;
				if (unpinned <= max) break;
				KeptPage oldest = null;
				foreach (KeptPage kp in _kept)
					if (!kp.Pinned && (oldest == null || kp.Used < oldest.Used)) oldest = kp;
				if (oldest == null) break;
				DestroyKept(oldest);
				_kept.Remove(oldest);
			}
		}

		/// <summary>Pages that were deleted (or their set): their kept items go.</summary>
		private void PruneKept()
		{
			if (_kept.Count == 0) return;
			HashSet<StashPage> live = new HashSet<StashPage>();
			foreach (StashGroup g in Data.Groups) if (g != null && g.Pages != null) foreach (StashPage p in g.Pages) live.Add(p);
			for (int i = _kept.Count - 1; i >= 0; i--)
				if (!live.Contains(_kept[i].Page)) { DestroyKept(_kept[i]); _kept.RemoveAt(i); }
		}

		private int KeptItemCount()
		{
			int n = 0;
			foreach (KeptPage kp in _kept) n += kp.Items.Count;
			return n;
		}

		// ---------- PC memory ----------

		/// <summary>
		/// Preload pauses while Windows has less than this much memory left for programs (commit: RAM + page file).
		/// What crashes the game is running out of that, whoever loaded the data; the pages in range decide how much it loads.
		/// 2 GB from 1.4.0-a90 (the user, after the crash of a88; 1.3.2: 1 GB, before: 3 GB). What preload itself loaded is not limited (the author's choice, 2026-12-06).
		/// </summary>
		private const long PreloadStopBytes = 2L * Perf.OneGB;

		private static bool PcMemoryLow()
		{
			return Perf.Low(PreloadStopBytes); // unknown: not low
		}

		/// <summary>It goes on once there is this much again (a little more than where it stopped, or it would stop and go).</summary>
		private const long PreloadGoOnBytes = 3L * Perf.OneGB;

		private static bool _lowLogged; // "paused: PC memory low" was said (again after it had room)

		/// <summary>
		/// The PC is running out of memory: preload stands still until there is room again, then goes on where it was (until
		/// 1.4.0-a94 it ended there, and came back only with another page).
		/// </summary>
		private IEnumerator PreloadPause(int token)
		{
			_preloadInfo = "paused: PC memory low";
			_preloadAtLimit = true;
			LogLowMemory();
			while (Perf.Low(PreloadGoOnBytes))
			{
				float until = Time.unscaledTime + 2f;
				while (Time.unscaledTime < until)
				{
					yield return null;
					if (token != _preloadToken) yield break;
				}
			}
			_preloadAtLimit = false;
			if (_lowLogged) StashBoardPlugin.Log.LogInfo("Preload goes on: " + Perf.GB(Perf.CommitFree()) + " of memory left for programs again.");
			_lowLogged = false;
		}

		private static void LogLowMemory()
		{
			if (_lowLogged) return;
			_lowLogged = true;
			StashBoardPlugin.Log.LogInfo("Preload paused: Windows has " + Perf.GB(Perf.CommitFree()) + " of memory left for programs (commit: RAM + page file), under "
				+ Perf.GB(PreloadStopBytes) + ". It goes on by itself when there is more (a bigger page file gives more).");
		}

		// ---------- preload ----------

		private int _preloadToken;
		private int _preloadDone, _preloadTotal;
		private string _preloadInfo = "";

		// what Preload loaded this game session (it stays in memory) and which item types it already did
		private static long _preloadBytes;
		private static readonly HashSet<string> _preloadedIds = new HashSet<string>();
		private static readonly HashSet<string> _preloadFresh = new HashSet<string>(); // loaded by preload (were not in memory before)
		private int _preloadPct = -1;       // of what is in range now: loaded ahead (-1 = not known yet)
		private bool _preloadAtLimit;

		/// <summary>PRELOAD: load the models of the items on the set's other pages in the background (one per frame at most).</summary>
		private void StartPreload()
		{
			if (IsMini) return; // the side panel's small page view leaves preloading to the board
			foreach (Board b in All) if (b != null && b != this) b.StopPreload(); // the board used last preloads
			_preloadElsewhere = false;
			_preloadToken++;
			_preloadDone = _preloadTotal = 0;
			_preloadInfo = "";
			_preloadAtLimit = false; // the last percentage stays until the new range is known
			if (!StashBoardPlugin.Preload.Value || _closing || Data == null || _groupIndex < 0 || _groupIndex >= Data.Groups.Count) return;
			StartCoroutine(PreloadRoutine(_preloadToken, Group, _pageIndex));
		}

		private void StopPreload()
		{
			_preloadToken++;
			_preloadDone = _preloadTotal = 0;
			_preloadInfo = "";
			_preloadAtLimit = false;
			_preloadElsewhere = true;
		}

		/// <summary>Pages to load ahead, nearest first: around the shown page, then (Other sets) where every other set opens.</summary>
		private List<StashPage> PreloadPages(StashGroup g, int center, out int otherSets)
		{
			List<StashPage> pages = new List<StashPage>();
			otherSets = 0;
			int r = Mathf.Clamp(StashBoardPlugin.PagesAround.Value, 0, 10);
			for (int d = 1; d <= r; d++)
			{
				AddPage(pages, g, center + d);
				AddPage(pages, g, center - d);
			}
			if (StashBoardPlugin.OtherSets.Value)
			{
				int fr = Mathf.Clamp(StashBoardPlugin.AroundThose.Value, 0, 10);
				foreach (StashGroup og in Data.Groups)
				{
					if (og == g || og == null || og.Pages == null || og.Pages.Count == 0) continue;
					int c = Mathf.Clamp(og.LastPage, 0, og.Pages.Count - 1);
					int before = pages.Count;
					AddPage(pages, og, c);
					for (int d = 1; d <= fr; d++)
					{
						AddPage(pages, og, c + d);
						AddPage(pages, og, c - d);
					}
					if (pages.Count > before) otherSets++;
				}
			}
			return pages;
		}

		private static void AddPage(List<StashPage> pages, StashGroup g, int index)
		{
			if (g == null || g.Pages == null || index < 0 || index >= g.Pages.Count) return;
			StashPage p = g.Pages[index];
			if (p != null && !pages.Contains(p)) pages.Add(p);
		}

		private IEnumerator PreloadRoutine(int token, StashGroup g, int center)
		{
			_preloadInfo = "waiting for the page and the vise";
			while (PreloadMustWait()) { yield return null; if (token != _preloadToken) yield break; }
			if (PcMemoryLow())
			{
				// not even worth reading the pages
				_preloadPct = -1;
				yield return StartCoroutine(PreloadPause(token));
				if (token != _preloadToken) yield break;
			}
			_lowLogged = false;
			float t0 = Time.realtimeSinceStartup;
			int otherSets;
			List<StashPage> pages = PreloadPages(g, center, out otherSets);
			StashPage shown = center >= 0 && center < g.Pages.Count ? g.Pages[center] : null;
			// every part of every item on those pages (attachments, magazines, bag contents), nearest page first
			List<string> ids = new List<string>();
			HashSet<string> seen = new HashSet<string>();
			int parsed = 0, heavy = 0, already = 0;
			foreach (StashPage p in pages)
			{
				if (p == shown) continue;
				foreach (StashEntry e in new List<StashEntry>(p.Entries))
				{
					if (token != _preloadToken) yield break;
					bool read = !ReferenceEquals(e.IdsFrom, e.VaultJson);
					long hb;
					bool whole;
					if (WaitsAsIcon(e, null, out hb, out whole)) { heavy++; continue; } // shown as an icon anyway
					foreach (string id in StoredIds(e))
					{
						if (!seen.Add(id)) continue;
						if (_preloadedIds.Contains(id)) already++; else ids.Add(id);
					}
					if (read && ++parsed % 8 == 0) yield return null; // (read before: no work)
				}
			}
			_preloadTotal = ids.Count;
			int inRange = already + ids.Count;
			_preloadPct = inRange == 0 ? 100 : 100 * already / inRange;
			if (ids.Count == 0) { _preloadInfo = pages.Count == 0 ? "nothing in range" : "done (already loaded)"; yield break; }
			_preloadInfo = "loading";
			long mem0 = Perf.Now();
			foreach (string id in ids)
			{
				// a page being opened, or the vise, goes first
				while (true)
				{
					while (PreloadMustWait()) { yield return null; if (token != _preloadToken) yield break; }
					if (token != _preloadToken || !StashBoardPlugin.Preload.Value || _closing) yield break;
					if (!PcMemoryLow()) break;
					yield return StartCoroutine(PreloadPause(token));
					if (token != _preloadToken) yield break;
					_preloadInfo = "loading";
				}
				FVRObject fo;
				if (IM.OD != null && IM.OD.TryGetValue(id, out fo) && fo != null)
				{
					if (!ItemData.IsLoaded(fo)) _preloadFresh.Add(id); // (a page of it shows "PRELOADED")
					long p0 = Perf.Now();
					AnvilCallback<GameObject> cb = null;
					float c0 = Time.realtimeSinceStartup;
					try { cb = fo.GetGameObjectAsync(); }
					catch (Exception ex) { StashBoardPlugin.Detail("Preload: " + id + ": " + ex.Message); }
					// Detailed log: a slow frame while it loads names it (to find what makes a frame slow)
					bool note = StashBoardPlugin.DetailedLog.Value;
					float callMs = (Time.realtimeSinceStartup - c0) * 1000f;
					if (note) Perf.Note("preload asked for " + id + (callMs >= 20f ? " (the call took " + callMs.ToString("0", CultureInfo.InvariantCulture) + " ms)" : ""));
					float w = 0f;
					int frames = 0;
					while (cb != null && !cb.IsCompleted && w < 20f)
					{
						yield return null;
						if (token != _preloadToken) { CountPreload(c0, p0); yield break; }
						w += Time.unscaledDeltaTime;
						if (note) Perf.Note("preload loading " + id + " (frame " + (++frames) + ")");
					}
					CountPreload(c0, p0);
				}
				_preloadedIds.Add(id);
				_preloadDone++;
				_preloadPct = inRange == 0 ? 100 : 100 * (already + _preloadDone) / inRange;
				yield return null;
			}
			long mem1 = Perf.Now();
			string mem = mem0 > 0 && mem1 > 0 ? ", memory " + Perf.DeltaMB(mem1 - mem0) : "";
			float secs = Time.realtimeSinceStartup - t0;
			string where = pages.Count + " page(s) around page " + (center + 1) + " of " + g.Name + (otherSets > 0 ? " and where " + otherSets + " other set(s) open" : "");
			string total = "; preload total " + (_preloadBytes / Budget.MB) + " MB, PC memory left " + Perf.GB(Perf.CommitFree());
			_preloadInfo = "done in " + secs.ToString("0.0", CultureInfo.InvariantCulture) + " s" + mem;
			StashBoardPlugin.Log.LogInfo("Preload: " + _preloadDone + " item type(s) from " + where + (heavy > 0 ? " (" + heavy + " icon item(s) left out)" : "") + " in "
				+ secs.ToString("0.0", CultureInfo.InvariantCulture) + " s" + mem + total + ".");
		}

		private static void CountPreload(float at, long p0)
		{
			long p1 = Perf.Now();
			if (p0 <= 0 || p1 <= 0 || p1 <= p0) return;
			_preloadBytes += p1 - p0;
			Budget.Add(at, p0);
		}

		// ---------- waiting for pages and the vise ----------

		/// <summary>
		/// Preload starts (and goes on) this long after every page and the vise have finished loading (1.3.2: in 1.3.2-a7 preload
		/// started as soon as the page was in, and frames of over a second came while the vise's gun and it loaded; the author's
		/// choice: preload after the page and the vise). 3 s in 1.3.2-a8 was too long: turning a page every 2-3 s, preload never
		/// started, so the pages were not loaded ahead (the author: start it a little sooner).
		/// </summary>
		private const float PreloadSettleSecs = 0.5f;
		private static float _loadsBusyAt = -100f; // when a page or the vise was last seen loading

		/// <summary>A page (of any open board), the vise or a heavy modular gun is loading, or was a moment ago: preload waits.</summary>
		private static bool PreloadMustWait()
		{
			float now = Time.unscaledTime;
			if (PageLoadingAnywhere() || ViseLoading() || LongLoad() != null) { _loadsBusyAt = now; return true; }
			return now - _loadsBusyAt < PreloadSettleSecs;
		}

		private static bool PageLoadingAnywhere()
		{
			foreach (Board b in All) if (b != null && !b._closing && b._loading) return true;
			return false;
		}

		/// <summary>
		/// The vise is bringing back what is stored on it: the platform, then the gun on it (also a stored gun going onto a
		/// platform just set in by hand). What could not be loaded is not waited for (it went to the DELETED list).
		/// </summary>
		private static bool ViseLoading()
		{
			if (!ViseOnSetting()) return false;
			StashEntry platform = ViseEntry(0);
			foreach (Board b in All)
			{
				if (b == null || b.IsMini || b._closing) continue;
				if (b._viseSpawning) return true;
				if (b._viseRoot == null) continue; // not the board that shows the vise
				if (ReferenceEquals(b._vp, null))
				{
					if (platform != null && !b._viseFailed.Contains(platform.Id)) return true; // about to load it
				}
				else if (b._viseGunStored != null && !b._viseFailed.Contains(b._viseGunStored.Id)) return true; // the gun comes next
			}
			return false;
		}
	}
}
