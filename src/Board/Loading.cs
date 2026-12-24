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
	/// Loading a page's items: the game's vault loader builds them (several at once, LOADING), then they are checked and put
	/// on the board (ShownItems.cs).
	/// </summary>
	public partial class Board
	{
		// ---------- loading a page ----------

		/// <summary>
		/// Spawns the page's items, several at once (Items at once): the game's loader waits at least a frame for every
		/// part of an item, so one after another a full page took seconds. A new one starts every frame at most, so the
		/// items do not all appear in the same frame.
		/// </summary>
		private IEnumerator LoadPage(int token, List<StashEntry> list, int restored)
		{
			long memStart = list.Count > 0 ? Perf.Now() : -1;
			float timeStart = Time.realtimeSinceStartup;
			bool finished = false;
			try
			{
				IEnumerator inner = LoadPageInner(token, list, restored);
				while (inner.MoveNext()) yield return inner.Current;
				finished = token == _loadToken;
			}
			finally
			{
				// left early: what it took so far still counts (a finished page counts itself)
				if (!finished) Budget.Add(timeStart, memStart);
			}
		}

		private bool _waitingMods;

		private IEnumerator LoadPageInner(int token, List<StashEntry> list, int restored)
		{
			_loading = true;
			if (list.Count > 0 && !Loaders.Ready())
			{
				// mods still loading: their items would look missing (or come without some parts)
				_waitingMods = true;
				float w0 = Time.realtimeSinceStartup;
				while (!Loaders.Ready() && Time.realtimeSinceStartup - w0 < 180f)
				{
					yield return null;
					if (token != _loadToken) { _waitingMods = false; yield break; }
				}
				_waitingMods = false;
				StashBoardPlugin.Log.LogInfo("Page waited " + (Time.realtimeSinceStartup - w0).ToString("0.0", CultureInfo.InvariantCulture) + " s for the mods to finish loading.");
			}
			UpdateTexts();
			float t0 = Time.realtimeSinceStartup;
			long mem0 = list.Count > 0 ? Perf.Now() : -1;
			bool measure = StashBoardPlugin.MBOnCards.Value; // MB on cards: one at a time, each measured
			int parallel = measure ? 1 : Mathf.Clamp(StashBoardPlugin.ItemsAtOnce.Value, 1, 16);
			List<SpawnRequest> running = new List<SpawnRequest>();
			int count = 0;

			// Not while the game itself is loading a vault file (a scene save). If its flag stays on (a load that
			// failed earlier never cleared it), go on after a while. Our own loads set it too, so only checked here.
			// Our own spawns still under way (a page left while loading, a load that timed out) also set it: those
			// are waited for until they arrive (they do finish), only the rest counts toward the 20 s. Not for a long one (LongLoads.cs).
			float busy = 0f;
			while (GM.IsLoadingVaultFile && busy < 20f && LongLoad() == null)
			{
				yield return null;
				if (token != _loadToken) yield break;
				PruneInFlight();
				if (_inFlight.Count == 0) busy += Time.unscaledDeltaTime;
			}
			if (busy >= 20f)
				StashBoardPlugin.Log.LogWarning("The game's vault loader has been busy for 20 s (probably a load that failed earlier). Loading the page anyway.");

			foreach (StashEntry e in list)
			{
				if (token != _loadToken) { Abandon(running); yield break; }
				if (!Page.Entries.Contains(e) || !LoadingHere(e)) continue; // gone, or with another board now
				bool modular = LooksModular(e);
				float waited = 0f;
				bool later = false; // a modular gun is taking long: this one waits as an icon (LongLoads.cs)
				while (Reap(running) >= parallel || SpawnBlocked(e, modular, !_rules.Icons) || SpawningNow(e))
				{
					if (_rules.Icons && LongLoad() != null && (SpawningNow(e) || SpawnBlocked(e, modular, false))) { later = true; break; }
					yield return null;
					waited += Time.unscaledDeltaTime;
					if (token != _loadToken) { Abandon(running); yield break; }
				}
				if (waited >= 1f && (modular || SpawningNow(e)))
					StashBoardPlugin.Detail("Waited " + waited.ToString("0.0", CultureInfo.InvariantCulture) + " s for other items to finish loading before " + e.DisplayName + ".");
				if (!LoadingHere(e) || _onDemand.Contains(e.Id)) continue;
				if (later && SpawningNow(e))
				{
					_later.Add(e.Id); // still being made for a page that was left: its ring stays, and it is loaded after that
					continue;
				}
				long m0 = measure ? Perf.Now() : -1;
				SpawnRequest req = StartSpawn(e, token, false, later);
				if (req == null) continue;
				running.Add(req);
				count++;
				if (measure)
				{
					while (Reap(running) > 0)
					{
						yield return null;
						if (token != _loadToken) { Abandon(running); yield break; }
					}
					if (req.Owner != this) continue; // it went to another board (TakeOver)
					// what it loads just after it appears (parts built by its scripts) counts too
					yield return null;
					yield return null;
					if (token != _loadToken) yield break;
					long m1 = Perf.Now();
					if (m0 > 0 && m1 > 0 && !_itemMeasured.ContainsKey(e.Id)) _itemMeasured[e.Id] = Math.Max(0L, m1 - m0);
					RefreshMbText(e);
					continue;
				}
				yield return null;
			}
			while (Reap(running) > 0)
			{
				yield return null;
				if (token != _loadToken) { Abandon(running); yield break; }
			}
			if (token == _loadToken)
			{
				_loading = false;
				UpdateTexts();
				float secs = Time.realtimeSinceStartup - t0;
				long mem1 = mem0 > 0 ? Perf.Now() : -1;
				long delta = mem0 > 0 && mem1 > 0 ? mem1 - mem0 : -1;
				if (count > 0) Budget.Add(t0, mem0);
				_lastLoad = count + " loaded" + (restored > 0 ? ", " + restored + " kept" : "") + " in " + secs.ToString("0.00", CultureInfo.InvariantCulture) + " s"
					+ (delta >= 0 && count > 0 ? ", memory " + Perf.DeltaMB(delta) : "");
				StashBoardPlugin.Log.LogInfo("Page loaded: " + count + " item(s) in " + secs.ToString("0.00", CultureInfo.InvariantCulture)
					+ " s (" + parallel + " at a time)" + (restored > 0 ? ", " + restored + " kept item(s) shown again" : "")
					+ (delta >= 0 && count > 0 ? ", memory " + Perf.DeltaMB(delta) : "") + "; StashBoard total " + Budget.Text() + ".");
			}
		}

		private static int _unlockedCount; // stored items repaired this session (see VaultFlags)

		// ---------- spawn requests ----------

		// Items any board, or its vise (from 1.4.0-a95), started spawning that have not arrived yet; also ones whose page was left or
		// that timed out: the game's loader still finishes them.
		private static readonly List<SpawnRequest> _inFlight = new List<SpawnRequest>();
		private const float InFlightForgetSecs = 180f; // a spawn that never arrives (the loader failed) stops counting

		/// <summary>
		/// Seconds since the request started, or since the last of its part files was read: while the Optimizer still reads them it is
		/// not stuck, however long that takes (a slow disk).
		/// </summary>
		private static float Stalled(SpawnRequest r)
		{
			float now = Time.realtimeSinceStartup;
			if (r.PartFiles != null && r.PartsRead < r.PartFiles.Count && now >= r.PartsLookAt)
			{
				r.PartsLookAt = now + 1f;
				int n = OptimizerParts.CountRead(r.PartFiles);
				if (n > r.PartsRead)
				{
					r.PartsRead = n;
					r.ProgressAt = now;
				}
			}
			return now - Mathf.Max(r.Started, r.ProgressAt);
		}

		private static void PruneInFlight()
		{
			_inFlight.RemoveAll(r => r == null || r.Done || Stalled(r) > InFlightForgetSecs);
			if (_spawnFiles.Count > 0)
			{
				List<VaultFile> old = null;
				foreach (KeyValuePair<VaultFile, SpawnRequest> kv in _spawnFiles)
					if (kv.Value == null || kv.Value.Done || Stalled(kv.Value) > InFlightForgetSecs) (old ?? (old = new List<VaultFile>())).Add(kv.Key);
				if (old != null) foreach (VaultFile f in old) _spawnFiles.Remove(f);
			}
		}

		/// <summary>
		/// A new scene: items that were still being spawned went with the old one, and the game never says so. They kept modular guns and
		/// everything not in memory waiting until InFlightForgetSecs were over (97 s for every page, the user, a106). One that arrives after all is
		/// removed (OnSpawned: its board is gone).
		/// </summary>
		private static void ForgetLostSpawns()
		{
			PruneInFlight();
			if (_inFlight.Count == 0) return;
			List<string> names = new List<string>();
			foreach (SpawnRequest r in _inFlight)
				if (r.Entry != null) names.Add(r.Entry.DisplayName);
			_inFlight.Clear();
			_spawnFiles.Clear();
			GM.IsLoadingVaultFile = false; // the loads that would have set it back are gone too
			StashBoardPlugin.Log.LogInfo("New scene: " + names.Count + " item(s) were still loading in the last one; not waited for (" + string.Join(", ", names.ToArray()) + ").");
		}

		private static readonly Dictionary<VaultFile, SpawnRequest> _spawnFiles = new Dictionary<VaultFile, SpawnRequest>();
		private static readonly HashSet<string> _loggedMountFix = new HashSet<string>();

		/// <summary>Is the game's loader building this file for StashBoard?</summary>
		internal static bool IsOurSpawn(VaultFile f)
		{
			return f != null && _spawnFiles.ContainsKey(f);
		}

		internal static void NoteMountFix(VaultFile f, string what)
		{
			SpawnRequest req;
			if (f == null || !_spawnFiles.TryGetValue(f, out req) || req == null) return;
			if (req.MountFixes == null) req.MountFixes = new List<string>();
			req.MountFixes.Add(what);
		}

		/// <summary>
		/// The game's loader stopped with an error while building one of StashBoard's items (MountFix caught it): what it
		/// had made is removed, the slot shows the error, and the board stops waiting for it. The stored data is kept.
		/// The log always gets the error with its stack trace and the part being built (where: from MountFix), with or
		/// without Detailed log: caught here, the game does not log it, and the stack is what tells which mod it came from
		/// (1.3.3-a10; before, the stack was only in the detailed log).
		/// </summary>
		internal static void SpawnFailed(VaultFile f, Exception ex, List<GameObject> objs, string where)
		{
			SpawnRequest req = null;
			if (f != null && _spawnFiles.TryGetValue(f, out req)) _spawnFiles.Remove(f);
			if (objs != null) foreach (GameObject g in objs) if (g != null) Destroy(g);
			string name = req != null && req.Entry != null ? NameOf(req.Entry) : "An item";
			StashBoardPlugin.Log.LogError((req != null && req.Entry != null ? req.Entry.DisplayName : name) + ": the game's loader stopped with an error while putting it together"
				+ (where != null ? ", at " + where : "") + ". It is not shown (orange card); the stored data is kept.\n"
				+ (ex != null ? ex.ToString() : "(no error given)"));
			if (req == null) return;
			req.Done = true;
			_inFlight.Remove(req);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			Board b = req.Owner;
			if (b != null) b.ReleaseShim(req);
			else if (req.Shim != null) SpawnerIdShim.Revert(req.Shim);
			if (req.Vise)
			{
				if (b != null) b.ViseLoaderFailed(req);
				return;
			}
			if (req.Taking != null)
			{
				if (b == null) return;
				b.TakeDone(req.Taking);
				b.Flash(L("Could not load " + name, name + " を読み込めませんでした"));
				return;
			}
			try
			{
				if (b != null && !b._closing && !req.Abandoned && req.Token == b._loadToken && b.Page != null && b.Page.Entries.Contains(req.Entry))
					b.SetSlot(req.Entry, SlotState.Error);
			}
			catch (Exception) { }
		}

		private static void LogMountFixes(SpawnRequest req)
		{
			if (req.MountFixes == null || req.MountFixes.Count == 0) return;
			string list = string.Join("; ", req.MountFixes.ToArray());
			if (_loggedMountFix.Add(req.Entry.Id))
				StashBoardPlugin.Log.LogInfo(req.Entry.DisplayName + ": " + req.MountFixes.Count + " part(s) put on the mount at the place they were stored"
					+ " (the gun's list of mounts differs from when it was stored): " + list + ".");
			else StashBoardPlugin.Detail(req.Entry.DisplayName + ": mounts fixed again: " + list + ".");
		}

		/// <summary>
		/// Modular Workshop guns are spawned one at a time: with ModulWorkshop Optimizer their parts' files load while
		/// the gun is being built. (Sights on other rails turned out to come from the gun's list of mounts differing
		/// from when it was stored, see MountFix; this is kept as a precaution, it costs little.)
		/// So a modular gun waits until nothing else is spawning, and nothing starts while one is, except (1.4.0-a91) items that
		/// are in memory, and those asked for (pressed, or taken from DELETED) that have no part files to read: the Optimizer reads
		/// files one after another, so those took as long as the gun (28 s, 2026-12-24).
		/// The vise comes first (the user, a99): while its next one is about to load, no modular gun or item with part files starts,
		/// and, if that one is modular, nothing else either, so that it can start. vise: asked for the vise's own.
		/// </summary>
		private static bool SpawnBlocked(StashEntry e, bool modular, bool asked, bool vise = false)
		{
			PruneInFlight();
			if (!vise)
			{
				StashEntry next = ViseNext();
				if (next != null && (modular || ViseModular(next) || OptimizerParts.MemoryFor(e) > 0)) return true;
			}
			if (_inFlight.Count == 0) return false;
			if (modular) return true;
			foreach (SpawnRequest r in _inFlight) if (r.Modular) return asked ? OptimizerParts.MemoryFor(e) > 0 : !InMemory(e);
			return false;
		}

		/// <summary>A stored item that has Modular Workshop parts (its data has "Modul..." flags).</summary>
		private static bool LooksModular(StashEntry e)
		{
			return e != null && e.VaultJson != null && e.VaultJson.IndexOf("\"Modul", StringComparison.Ordinal) >= 0;
		}

		/// <summary>Is this item still being spawned (by any board)?</summary>
		private static bool SpawningNow(StashEntry e)
		{
			PruneInFlight();
			foreach (SpawnRequest r in _inFlight) if (r.Entry != null && r.Entry.Id == e.Id) return true;
			return false;
		}

		/// <summary>
		/// Starts spawning one stored item; null if it could not be started (its slot shows the error), or waits as an icon.
		/// later: not started, an icon until the long load is over.
		/// </summary>
		private SpawnRequest StartSpawn(StashEntry e, int token, bool allowHeavy = false, bool later = false)
		{
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bad data for " + e.DisplayName + ": " + ex.Message); }
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0)
			{
				SetSlot(e, SlotState.Error);
				return null;
			}
			// Saved locked (earlier versions stored the board's own "cannot be picked up" when a page was left with a window open):
			// it would come back so that it cannot be taken. Stored again without it.
			bool pickupWasOn;
			if (VaultFlags.Clean(vf, out pickupWasOn) && pickupWasOn)
			{
				e.VaultJson = JsonUtility.ToJson(vf);
				MarkDirty(5f);
				_unlockedCount++;
				if (_unlockedCount <= 3 || _unlockedCount % 25 == 0)
					StashBoardPlugin.Log.LogInfo("Repaired: " + e.DisplayName + " was stored as 'cannot be picked up' (saved by an earlier version while a window was open); stored again without it (" + _unlockedCount + " so far).");
			}
			// A part's mod is not installed: not loaded at all. Shown it would come without that part, and taken out
			// and stored again it would lose it for good. The stored data stays as it is.
			List<string> absent = AbsentParts(vf);
			ModularParts.AddMissing(vf, absent);
			foreach (string id in ElementIds(vf)) ModNames.Learn(id);
			if (absent.Count > 0)
			{
				_missingParts[e.Id] = absent;
				_modMissing.Add(e.Id);
				SetSlot(e, SlotState.MissingParts);
				RefreshMbText(e); // nothing to measure
				if (_loggedModMissing.Add(e.Id))
					StashBoardPlugin.Log.LogWarning(e.DisplayName + ": not loaded, missing mod(s): " + string.Join(", ", MissingMods(absent).ToArray())
						+ " (parts " + string.Join(", ", absent.ToArray()) + "). The stored data is kept.");
				return null;
			}

			if (StashBoardPlugin.MBOnCards.Value) NoteItemData(e);

			// Use icons: a large item waits as a picture until it is pressed; Modular as icons: every Modular Workshop gun does (ALWAYS),
			// or every item whose part files ModulWorkshop Optimizer has not read yet (FIRST TIME)
			if (!allowHeavy && _rules.Icons)
			{
				bool whole;
				long hb;
				if (WaitsAsIcon(e, vf, out hb, out whole))
				{
					_heavyBytes[e.Id] = hb;
					long parts = OptimizerParts.MemoryFor(e, vf);
					if (parts > 0) _partsLeft[e.Id] = parts; else _partsLeft.Remove(e.Id);
					ShowIcon(e);
					RefreshMbText(e);
					return null;
				}
			}

			if (later)
			{
				ShowLater(e);
				return null;
			}
			SpawnRequest req = new SpawnRequest { Entry = e, Token = token, Started = Time.realtimeSinceStartup, Modular = LooksModular(e), Owner = this, File = vf };
			NoteParts(req);
			Transform slotT = SlotAnchor(e);
			req.Anchor = new GameObject("StashBoard_SpawnPoint");
			req.Anchor.transform.position = slotT.position;
			req.Anchor.transform.rotation = slotT.rotation;
			List<string> before = ElementIds(vf);
			req.Shim = SpawnerIdShim.Apply(vf);
			_pendingShims.Add(req.Shim);
			string err = null;
			bool ok = false;
			_spawnFiles[vf] = req; // before: the loader may start right away
			try
			{
				ok = VaultSystem.SpawnVaultFile(vf, req.Anchor.transform, true, false, false, out err, new Vector3(0f, 0f, -0.1f),
					new VaultSystem.ReturnObjectListDelegate(objs => req.Owner.OnSpawned(req, objs)), false, -1);
			}
			catch (Exception ex)
			{
				err = ex.Message;
				StashBoardPlugin.Log.LogError("The game's loader could not start " + e.DisplayName + " (" + e.ItemID + "):\n" + ex); // with its stack, always
			}

			// The game's loader removes parts it cannot spawn from the file it was given: compare.
			List<string> after = ElementIds(vf);
			if (after.Count < before.Count)
			{
				req.Lossy = true;
				foreach (string id in after) before.Remove(id);
				req.Missing.AddRange(before);
				StashBoardPlugin.Log.LogWarning(e.DisplayName + ": these parts could not be loaded (mod missing?): " + string.Join(", ", before.ToArray()) + ". The stored data is kept complete.");
			}

			if (!ok)
			{
				_spawnFiles.Remove(vf);
				ReleaseShim(req);
				if (req.Anchor != null) Destroy(req.Anchor);
				StashBoardPlugin.Log.LogWarning("Could not spawn " + e.DisplayName + " (" + e.ItemID + "): " + err + ". The data is kept.");
				SetSlot(e, SlotState.Error);
				return null;
			}
			if (!req.Done) _inFlight.Add(req);
			return req;
		}

		// A modular gun whose parts load with it (ModulWorkshop Optimizer) can take 30 s and more the first time
		private const float SpawnTimeoutSecs = 90f;

		/// <summary>Drops finished requests (and ones that timed out) from the list; returns how many are still loading.</summary>
		private int Reap(List<SpawnRequest> running)
		{
			for (int i = running.Count - 1; i >= 0; i--)
			{
				SpawnRequest req = running[i];
				if (req.Done) { running.RemoveAt(i); continue; }
				if (req.Abandoned || req.Owner != this) { running.RemoveAt(i); continue; } // given to another board (TakeOver: that one watches it now)
				if (Stalled(req) < SpawnTimeoutSecs) continue;
				req.Abandoned = true;
				ReleaseShim(req);
				StashBoardPlugin.Log.LogWarning("Spawning " + req.Entry.DisplayName + " timed out. The data is kept.");
				SetSlot(req.Entry, SlotState.Error);
				running.RemoveAt(i);
			}
			return running.Count;
		}

		/// <summary>The page was left: items still loading are removed when they arrive (OnSpawned).</summary>
		private void Abandon(List<SpawnRequest> running)
		{
			foreach (SpawnRequest req in running) if (req.Owner == this) req.Abandoned = true;
			running.Clear();
		}

		// ---------- after an item is loaded ----------

		private void ReleaseShim(SpawnRequest req)
		{
			if (req.Shim == null) return;
			SpawnerIdShim.Revert(req.Shim);
			_pendingShims.Remove(req.Shim);
		}

		private void OnSpawned(SpawnRequest req, List<FVRPhysicalObject> objs)
		{
			req.Objs = objs;
			req.Done = true;
			_inFlight.Remove(req);
			if (req.File != null) _spawnFiles.Remove(req.File);
			LogMountFixes(req);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			ReleaseShim(req);
			bool stale = this == null || _closing || req.Abandoned || req.Token != _loadToken || !Page.Entries.Contains(req.Entry);
			if (stale)
			{
				// The page was closed while this was spawning: its data is still in the stash, so just remove the copy.
				DestroyAll(objs);
				return;
			}
			FVRPhysicalObject root = null;
			if (objs != null)
			{
				foreach (FVRPhysicalObject o in objs)
				{
					if (o == null) continue;
					if (root == null && o.ObjectWrapper != null && o.ObjectWrapper.ItemID == req.Entry.ItemID) root = o;
				}
				if (root == null && objs.Count > 0) root = objs[0];
			}
			if (root == null)
			{
				StashBoardPlugin.Log.LogWarning("Spawning " + req.Entry.DisplayName + " (" + req.Entry.ItemID + "): the game's loader finished but gave back no item ("
					+ (objs != null ? objs.Count : 0) + " object(s)). It is not shown (orange card); the stored data is kept.");
				SetSlot(req.Entry, SlotState.Error);
				return;
			}
			// A bag: its contents come as separate items and go into its slots; checked once they have settled
			bool bag = StoredObjectCount(req.Entry) > 1;
			HashSet<FVRPhysicalObject> inside = new HashSet<FVRPhysicalObject>(ContentsOf(root));
			List<FVRPhysicalObject> extras = new List<FVRPhysicalObject>();
			foreach (FVRPhysicalObject o in objs)
				if (o != null && o != root && !o.transform.IsChildOf(root.transform) && !inside.Contains(o)) extras.Add(o);
			if (!bag)
			{
				if (extras.Count > 0)
					StashBoardPlugin.Detail(req.Entry.DisplayName + ": removed spawned parts that did not attach: " + Names(extras) + ".");
				foreach (FVRPhysicalObject o in extras) Destroy(o.gameObject);
				extras.Clear();
			}
			List<string> missing = new List<string>(req.Missing);
			if (missing.Count == 0 && !bag) missing = MissingAfterSpawn(root, req.Entry);
			if (missing.Count > 0) _missingParts[req.Entry.Id] = missing;
			AttachDisplay(root, req.Entry, req.Lossy || missing.Count > 0);
			if (bag) StartCoroutine(SettleContents(req.Entry, root, extras));
			else StartCoroutine(RemoveSelfAddedParts(req.Entry, root));
		}

		/// <summary>
		/// Some guns attach default parts by themselves when they spawn (a script adds e.g. its muzzle brake), on top of the
		/// stored ones: every re-save then added one more. A moment after spawning, attachments beyond the stored number of
		/// the same part are removed (ones with nothing attached to them first). Parts that are not stored at all are left.
		/// </summary>
		private IEnumerator RemoveSelfAddedParts(StashEntry e, FVRPhysicalObject root)
		{
			// twice: some scripts add their parts a little later
			foreach (float wait in new[] { 0.4f, 1.1f })
			{
				float t = 0f;
				while (t < wait) { t += Time.unscaledDeltaTime; yield return null; }
				RemoveSelfAddedPartsNow(e, root);
			}
		}

		private void RemoveSelfAddedPartsNow(StashEntry e, FVRPhysicalObject root)
		{
			Displayed d;
			if (root == null || this == null || _closing || !_displayed.TryGetValue(e.Id, out d) || d.Obj != root || d.Lossy || root.IsHeld) return;
			if (RemoveDoubledParts(e, root) > 0) StartCoroutine(RefitLater(d, 0.1f, false));
		}

		/// <summary>Attachments beyond the stored number of the same part are removed (see RemoveSelfAddedParts); how many.</summary>
		private static int RemoveDoubledParts(StashEntry e, FVRPhysicalObject root)
		{
			if (root == null) return 0;
			Dictionary<string, int> stored = new Dictionary<string, int>();
			try
			{
				foreach (string id in StoredIds(e))
				{
					int n;
					stored.TryGetValue(id, out n);
					stored[id] = n + 1;
				}
			}
			catch (Exception) { return 0; }
			Dictionary<string, List<FVRFireArmAttachment>> now = new Dictionary<string, List<FVRFireArmAttachment>>();
			foreach (FVRFireArmAttachment a in root.GetComponentsInChildren<FVRFireArmAttachment>(true))
			{
				if (a == null || a.curMount == null || a.ObjectWrapper == null || a.IsHeld) continue;
				List<FVRFireArmAttachment> l;
				if (!now.TryGetValue(a.ObjectWrapper.ItemID, out l)) now[a.ObjectWrapper.ItemID] = l = new List<FVRFireArmAttachment>();
				l.Add(a);
			}
			List<string> removed = new List<string>();
			foreach (KeyValuePair<string, List<FVRFireArmAttachment>> kv in now)
			{
				int keep;
				if (!stored.TryGetValue(kv.Key, out keep) || keep <= 0 || kv.Value.Count <= keep) continue;
				List<FVRFireArmAttachment> l = kv.Value;
				l.Sort((x, y) => x.GetComponentsInChildren<FVRFireArmAttachment>(true).Length.CompareTo(y.GetComponentsInChildren<FVRFireArmAttachment>(true).Length));
				for (int i = 0; i < l.Count - keep; i++)
				{
					try
					{
						l[i].DetachFromMount();
						Destroy(l[i].gameObject);
						removed.Add(kv.Key);
					}
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not remove a doubled part " + kv.Key + ": " + ex.Message); }
				}
			}
			if (removed.Count > 0)
				StashBoardPlugin.Log.LogInfo(e.DisplayName + ": removed part(s) the item added by itself on top of the stored ones: " + string.Join(", ", removed.ToArray()) + ".");
			return removed.Count;
		}

		private static string Names(List<FVRPhysicalObject> l)
		{
			List<string> n = new List<string>();
			foreach (FVRPhysicalObject o in l) if (o != null) n.Add(o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name);
			return string.Join(", ", n.ToArray());
		}

		private static int StoredObjectCount(StashEntry e)
		{
			StoredIds(e);
			return e != null ? e.ObjectCount : 0;
		}

		/// <summary>A bag's contents, a moment after it was taken out: what did not go into its slots is removed, and anything missing is reported.</summary>
		private IEnumerator SettleContents(StashEntry e, FVRPhysicalObject root, List<FVRPhysicalObject> extras)
		{
			float t = 0f;
			while (t < 1.0f) { t += Time.unscaledDeltaTime; yield return null; }
			HashSet<FVRPhysicalObject> inside = root != null ? new HashSet<FVRPhysicalObject>(ContentsOf(root)) : new HashSet<FVRPhysicalObject>();
			List<FVRPhysicalObject> loose = new List<FVRPhysicalObject>();
			foreach (FVRPhysicalObject o in extras)
				if (o != null && !o.IsHeld && !inside.Contains(o) && (root == null || !o.transform.IsChildOf(root.transform))) loose.Add(o);
			if (loose.Count > 0)
			{
				StashBoardPlugin.Detail(e.DisplayName + ": removed spawned items that did not go into it: " + Names(loose) + ".");
				foreach (FVRPhysicalObject o in loose) Destroy(o.gameObject);
			}
			Displayed d;
			if (root == null || this == null || _closing || !_displayed.TryGetValue(e.Id, out d) || d.Obj != root) yield break;
			List<string> missing = MissingAfterSpawn(root, e);
			if (missing.Count > 0)
			{
				_missingParts[e.Id] = missing;
				d.Lossy = true;
				SetSlot(e, SlotState.MissingParts);
			}
			else StashBoardPlugin.Detail(e.DisplayName + ": " + inside.Count + " item(s) inside, all back.");
		}

		/// <summary>
		/// Scan the freshly spawned item and compare with the stored data. Parts that did not come back
		/// (failed to attach, etc.) are returned; such items are never re-saved, so the stored data stays complete.
		/// </summary>
		private static List<string> MissingAfterSpawn(FVRPhysicalObject root, StashEntry e)
		{
			List<string> missing = new List<string>();
			try
			{
				VaultFile now = new VaultFile();
				if (!ScanItem(now, root)) return missing; // cannot check: assume fine
				missing = new List<string>(StoredIds(e));
				foreach (string id in ElementIds(now)) missing.Remove(id);
				if (missing.Count > 0)
					StashBoardPlugin.Log.LogWarning(e.DisplayName + ": these parts did not come back: " + string.Join(", ", missing.ToArray()) + ". The stored data is kept complete.");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not verify " + e.DisplayName + ": " + ex.Message);
				missing.Clear();
			}
			return missing;
		}

		private static void DestroyAll(List<FVRPhysicalObject> objs)
		{
			if (objs == null) return;
			foreach (FVRPhysicalObject o in objs) if (o != null) Destroy(o.gameObject);
		}
	}
}
