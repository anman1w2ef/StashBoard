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
	/// The same page on more than one board (two boards, or a board and a SIDE PAGE). Each item of the page is on one of them only,
	/// as the real item; the others show its icon ("away"). Trigger / grip on such an icon brings that one item over (as it is, not
	/// loaded again, when it has settled), and the board it came from shows the icon instead. Items can be stored, taken and deleted
	/// on every one of them. A board that leaves the page (or closes) gives its items to another one that shows it.
	/// </summary>
	public partial class Board
	{
		private readonly HashSet<string> _away = new HashSet<string>(); // shown here as icons: the items are on another board (part of _iconEntries)
		private float _syncAt;
		private bool _syncDue;          // look once more, though no other board shows this page any more
		private const float SyncEvery = 0.2f;
		private const float SettleSecs = 2.5f; // from then on an item has its parts built and its size checked

		/// <summary>A board (other than except) that shows page p.</summary>
		private static Board SharerOf(StashPage p, Board except)
		{
			if (p == null) return null;
			foreach (Board b in All)
				if (b != null && b != except && !b._closing && b._pageRef == p) return b;
			return null;
		}

		/// <summary>The other board showing this page that has item e: shown, being loaded, or about to be.</summary>
		private Board HolderElsewhere(StashEntry e)
		{
			if (e == null || _pageRef == null) return null;
			foreach (Board b in All)
				if (b != null && b != this && !b._closing && b._pageRef == _pageRef && b.Holds(e)) return b;
			return null;
		}

		private bool Holds(StashEntry e)
		{
			if (_displayed.ContainsKey(e.Id)) return true;
			Slot s;
			return _slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Loading || s.State == SlotState.NotShown);
		}

		/// <summary>The card still waits for its item (not given to another board meanwhile).</summary>
		private bool LoadingHere(StashEntry e)
		{
			Slot s;
			return _slots.TryGetValue(e.Id, out s) && s.State == SlotState.Loading;
		}

		private static bool Settled(Displayed d)
		{
			return d.Obj != null && Time.unscaledTime - d.ShownAt > SettleSecs;
		}

		private static bool InHand(Displayed d)
		{
			return d.Obj != null && (d.Obj.IsHeld || d.Obj.IsAltHeld);
		}

		// ---------- an icon is pressed ----------

		/// <summary>Trigger / grip on an icon: its item is loaded here, or comes from the other board that has it (grip: into the hand).</summary>
		private void PressIcon(StashEntry e, FVRViveHand hand)
		{
			if (_closing || e == null || hand == null || !_iconEntries.Contains(e.Id) || _onDemand.Contains(e.Id)) return;
			if (!Page.Entries.Contains(e))
			{
				RemoveSlot(e); // taken or deleted on another board just now
				return;
			}
			Board other = HolderElsewhere(e);
			if (other == null)
			{
				if (BusyLoading(e, hand)) return;
				if (!_later.Contains(e.Id) && WarnMemory(e, hand))
				{
					UpdateCardStates(); // "Press again" at once
					return;
				}
				_later.Remove(e.Id);
				_opened.Add(e.Id);
				StartCoroutine(LoadOnDemand(e, hand));
				UpdateCardStates();
				return;
			}
			Displayed d;
			bool there = other._displayed.TryGetValue(e.Id, out d);
			if (there && InHand(d)) return; // taken from there at this moment
			Buzz(hand, 2);
			if (BringHere(e))
			{
				_opened.Add(e.Id);
				if (hand.Input.GripDown)
				{
					_retrieveHand = hand;
					_retrieveEntry = e;
				}
				return;
			}
			if (HolderElsewhere(e) != other) return; // it could not be brought over: loaded again (SyncShared)
			if (there)
			{
				// just shown there: it comes over when its parts are built, in a moment
				_bringId = e.Id;
				_bringHand = hand.Input.GripDown ? hand : null;
				return;
			}
			SpawnRequest req = RequestOf(e.Id);
			if (req != null && req.Owner == other && !req.Abandoned && !req.Vise && req.Taking == null)
			{
				StartCoroutine(TakeOver(req, other, hand)); // being made there: it goes on here
				return;
			}
			if (req == null)
			{
				if (BusyLoading(e, hand)) return;
				if (WarnMemory(e, hand))
				{
					UpdateCardStates();
					return;
				}
			}
			// waits for its turn there (or for what a page that was left still makes of it): loaded here instead
			_opened.Add(e.Id);
			other.LetGo(e);
			other.ShowAway(e);
			StashBoardPlugin.Log.LogInfo(e.DisplayName + ": loaded on this board instead of the other one.");
			StartCoroutine(LoadOnDemand(e, hand));
		}

		/// <summary>
		/// An item another board is loading goes on loading here, with its ring and its count of parts; the other board shows its icon
		/// (the user, 1.4.0-a103: "with its loading mark"; a100 brought it over only when it was ready). Nothing is loaded twice: the
		/// request changes hands, and its item comes to its new owner (StartSpawn's delegate). Watched here as LoadOnDemand does.
		/// </summary>
		private IEnumerator TakeOver(SpawnRequest req, Board other, FVRViveHand hand)
		{
			StashEntry e = req.Entry;
			int token = _loadToken;
			req.Owner = this;
			req.Token = token;
			if (req.Shim != null && other._pendingShims.Remove(req.Shim)) _pendingShims.Add(req.Shim); // a board that closes reverts its own
			other.ShowAway(e);
			_opened.Add(e.Id);
			_onDemand.Add(e.Id);
			SetSlot(e, SlotState.Loading);
			UpdateCardStates(); // its parts read so far, at once
			StashBoardPlugin.Log.LogInfo(e.DisplayName + ": being loaded on another board, goes on on this one.");
			float t0 = Time.realtimeSinceStartup;
			long m0 = Perf.Now();
			List<SpawnRequest> running = new List<SpawnRequest> { req };
			while (Reap(running) > 0)
			{
				yield return null;
				if (token != _loadToken) { Abandon(running); _onDemand.Remove(e.Id); yield break; }
			}
			_onDemand.Remove(e.Id);
			if (token != _loadToken || req.Abandoned) yield break;
			Budget.Add(t0, m0);
			Displayed d;
			if (req.Owner != this || !hand.Input.GripPressed || hand.CurrentInteractable != null || !_displayed.TryGetValue(e.Id, out d) || d.Obj == null) yield break;
			_retrieveHand = hand;
			_retrieveEntry = e;
		}

		private string _bringId;        // comes over from the other board as soon as it is ready there (one: the last pressed)
		private FVRViveHand _bringHand; // into this hand, if it still holds the grip then

		private void BringWhenReady()
		{
			if (_bringId == null) return;
			StashEntry e = _pageRef.Entries.Find(x => x.Id == _bringId);
			if (e == null || !_away.Contains(e.Id) || HolderElsewhere(e) == null)
			{
				_bringId = null; // gone, or no board has it any more: SyncShared loads it
				return;
			}
			if (!BringHere(e)) return;
			_bringId = null;
			_opened.Add(e.Id);
			if (_bringHand == null || !_bringHand.Input.GripPressed || _bringHand.CurrentInteractable != null) return;
			_retrieveHand = _bringHand;
			_retrieveEntry = e;
		}

		private long MemoryNeed(StashEntry e)
		{
			long hb;
			return (_heavyBytes.TryGetValue(e.Id, out hb) ? hb : e.ItemKB * 1024L) + OptimizerParts.MemoryFor(e);
		}

		private const long KeepFree = 3L * Perf.OneGB; // below this after loading, the first press only says so
		private static string _warnedFor; // the entry it was said for: pressed again soon, it is loaded
		private static float _warnedUntil;
		private static string _warnedText, _warnedFlash;

		/// <summary>
		/// The next press only asks again: anything else done on a board meanwhile (another page, another item, a button) ends it (the
		/// user, 1.4.0-a96; until then only the 15 s did), and the message that said so goes.
		/// </summary>
		private static void ForgetAsked()
		{
			_warnedFor = null;
			foreach (Board b in All)
			{
				if (b == null) continue;
				if (_warnedFlash != null && b._flashText == _warnedFlash) b._flashUntil = 0f;
				b._laterAt = 0f; // its card at once
			}
			_warnedFlash = null;
		}

		/// <summary>The top display's left side says it already, for the item pointed at (here or on a small view): not at the right too (the user, a100).</summary>
		private bool WarningAtLeft()
		{
			if (_warnedFlash == null || _flashText != _warnedFlash || _trashMode) return false;
			if (WarnedPointed()) return true;
			for (int k = 0; k < MiniKids; k++)
			{
				Board m = MiniKid(k);
				if (m != null && m.WarnedPointed()) return true;
			}
			return false;
		}

		private bool WarnedPointed()
		{
			return PointingAtItem() && AskedAgain(_tooltipEntry.Id) && _iconEntries.Contains(_tooltipEntry.Id) && !_away.Contains(_tooltipEntry.Id) && !_later.Contains(_tooltipEntry.Id);
		}

		/// <summary>It was pressed once and said to need more memory than is good: the next press loads it.</summary>
		private static bool AskedAgain(string id) { return _warnedFor == id && Time.unscaledTime < _warnedUntil; }

		/// <summary>
		/// The PC would have little memory left with this item (at 0 the game crashes: 2026-12-24, one gun's 18 GB of parts, then an
		/// 0.8 GB one with 0.6 GB left): said instead of loading it. The same icon pressed again within 15 s loads it.
		/// </summary>
		private bool WarnMemory(StashEntry e, FVRViveHand hand)
		{
			long need = MemoryNeed(e);
			if (!Perf.Low(need + KeepFree)) return false; // (also when the PC's memory is unknown)
			string left = AboutMB(Perf.CommitFree());
			bool again = AskedAgain(e.Id);
			StashBoardPlugin.Log.LogInfo("Memory: " + e.DisplayName + " needs about " + AboutMB(need) + ", " + left + " left" + (again ? "; loaded, as it was pressed again." : "; asked to press again."));
			if (again)
			{
				ForgetAsked();
				return false;
			}
			_warnedFor = e.Id;
			_warnedUntil = Time.unscaledTime + 15f;
			Buzz(hand, 2);
			_warnedText = L("Press again to load it.  It needs about " + AboutMB(need) + ", and the PC has " + left + " of memory left: the game may crash.",
				"もう一度押すと読み込みます。約 " + AboutMB(need) + " 必要で、PC のメモリの残りは " + left + " です。ゲームが落ちるおそれがあります。");
			_warnedFlash = L("Not loaded yet: it needs about " + AboutMB(need) + ", and the PC has " + left + " of memory left. The game may crash. Press again to load it.",
				"まだ読み込んでいません。約 " + AboutMB(need) + " 必要ですが、PC のメモリの残りは " + left + " です。ゲームが落ちるおそれがあります。もう一度押すと読み込みます。");
			Flash(_warnedFlash, 6f);
			return true;
		}

		/// <summary>The item another board shows comes to this one as it is. False if it cannot (not there, not settled, in a hand).</summary>
		private bool BringHere(StashEntry e)
		{
			Board other = HolderElsewhere(e);
			Displayed d;
			if (other == null || !other._displayed.TryGetValue(e.Id, out d) || !Settled(d) || InHand(d)) return false;
			other.ReleaseHandsFrom(d.Obj);
			other.Unlock(d.Obj);
			if (!d.Lossy && other.Rescan(d)) SaveSoon(); // changed while it was there
			other._displayed.Remove(e.Id);
			other._displayedByObj.Remove(d.Obj);
			bool ok = Adopt(d, other);
			other.ShowAway(e);
			if (ok) StashBoardPlugin.Log.LogInfo(e.DisplayName + ": brought over from another board.");
			return ok;
		}

		/// <summary>
		/// Item d, just taken off another board's lists, goes onto this board as it is. If that fails it is removed: its data is in the
		/// stash, and the board loads it.
		/// </summary>
		private bool Adopt(Displayed d, Board from)
		{
			FVRPhysicalObject o = d.Obj;
			StashEntry e = d.Entry;
			try
			{
				if (d.CardHit != null)
				{
					d.CardHit.transform.SetParent(null, false);
					Destroy(d.CardHit);
					d.CardHit = null;
				}
				RestoreLayers(d);
				o.transform.SetParent(null, true);
				o.transform.localScale = d.OrigScale;
				List<string> missing;
				if (from._missingParts.TryGetValue(e.Id, out missing)) _missingParts[e.Id] = missing;
				AttachDisplay(o, e, d.Lossy);
				Displayed n = _displayed[e.Id];
				n.ShownAt = d.ShownAt;
				n.Base = d.Base;
				n.BaseAt = d.BaseAt;
				n.BaseParts = d.BaseParts;
				n.BaseProxies = d.BaseProxies;
				n.SizeRead = d.SizeRead;
				n.FitChecked = d.FitChecked && !SizeRules.IsOld(e);
				foreach (BoardPointable p in d.Pointables)
				{
					if (p == null) continue;
					p.Owner = this;
					n.Pointables.Add(p);
				}
				d.Pointables.Clear();
				RefreshMbText(e);
				return true;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning(e.DisplayName + " could not be brought over from another board, it is loaded again: " + ex);
				_displayed.Remove(e.Id);
				if (!ReferenceEquals(o, null)) _displayedByObj.Remove(o);
				if (o != null) DestroyShown(o);
				RemoveSlot(e);
				_syncDue = true;
				return false;
			}
		}

		/// <summary>Another board leaves the page: its items stay here.</summary>
		private void AdoptAll(List<Displayed> list, Board from)
		{
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			int n = 0;
			foreach (Displayed d in list)
			{
				if (d.Obj == null) continue;
				from.Unlock(d.Obj);
				if (Adopt(d, from)) n++;
			}
			string text = n + " item(s) of a page another board left came to this one in " + sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";
			Perf.Note(text);
			StashBoardPlugin.Log.LogInfo(text + ".");
		}

		/// <summary>The item's icon here: the item is on another board.</summary>
		private void ShowAway(StashEntry e)
		{
			RemoveSlot(e);
			ShowIcon(e);
			_away.Add(e.Id);
			RefreshMbText(e);
		}

		/// <summary>
		/// The item leaves this board (another one loads it, or deletes it): read back into the stash and removed; one still loading is
		/// removed when it arrives. Its card stays as it is.
		/// </summary>
		private void LetGo(StashEntry e)
		{
			foreach (SpawnRequest r in _inFlight)
				if (r != null && r.Owner == this && r.Entry == e) r.Abandoned = true;
			if (_retrieveEntry == e)
			{
				_retrieveHand = null;
				_retrieveEntry = null;
			}
			Displayed d;
			if (!_displayed.TryGetValue(e.Id, out d)) return;
			if (d.Obj != null)
			{
				ReleaseHandsFrom(d.Obj);
				Unlock(d.Obj);
				if (!d.Lossy && Rescan(d)) SaveSoon();
				UnregisterParts(d.Obj);
				DestroyShown(d.Obj);
			}
			_displayed.Remove(e.Id);
			if (!ReferenceEquals(d.Obj, null)) _displayedByObj.Remove(d.Obj);
		}

		/// <summary>The page is being deleted on another board: everything of it here is read back and removed.</summary>
		private void LetGoAll()
		{
			_loadToken++;
			_loading = false;
			if (_pageRef != null) foreach (StashEntry e in new List<StashEntry>(_pageRef.Entries)) LetGo(e);
			ClearSlots();
		}

		/// <summary>A window of this board locked the item: it can be picked up again (it leaves this board).</summary>
		private void Unlock(FVRPhysicalObject o)
		{
			if (o == null || _lockedByUs.Count == 0) return;
			foreach (FVRPhysicalObject p in o.GetComponentsInChildren<FVRPhysicalObject>(true))
				if (p != null && _lockedByUs.Remove(p)) p.IsPickUpLocked = false;
		}

		/// <summary>The item as shown here, or on another board that could give it to this one now.</summary>
		private bool ShownHereOrThere(StashEntry e, out Displayed d)
		{
			if (_displayed.TryGetValue(e.Id, out d)) return true;
			Board other = _away.Contains(e.Id) ? HolderElsewhere(e) : null;
			return other != null && other._displayed.TryGetValue(e.Id, out d) && Settled(d) && !InHand(d);
		}

		// ---------- keeping up with the other boards ----------

		private static readonly HashSet<string> _syncIds = new HashSet<string>();

		/// <summary>Every frame: a few times a second, what the other boards with this page did to it.</summary>
		private void UpdateMultiBoard()
		{
			if (_pageRef == null || Time.unscaledTime < _syncAt) return;
			_syncAt = Time.unscaledTime + SyncEvery;
			bool shared = SharerOf(_pageRef, this) != null;
			if (!shared && !_syncDue && _away.Count == 0) return;
			_syncDue = shared; // once more after the last of them left
			BringWhenReady();
			SyncShared();
		}

		/// <summary>
		/// Cards of items that left the page go, items stored elsewhere appear as icons, icons of items that moved or changed are made
		/// again, and items no other board has any more are loaded here (by the rules of ICONS).
		/// </summary>
		private void SyncShared()
		{
			StashPage p = _pageRef;
			_syncIds.Clear();
			foreach (StashEntry e in p.Entries) _syncIds.Add(e.Id);
			List<string> gone = null;
			foreach (string id in _slots.Keys)
				if (!_syncIds.Contains(id) && !_displayed.ContainsKey(id)) (gone ?? (gone = new List<string>())).Add(id);
			if (gone != null) foreach (string id in gone) RemoveSlotOf(id);

			List<StashEntry> load = null;
			foreach (StashEntry e in p.Entries)
			{
				if (_displayed.ContainsKey(e.Id)) continue;
				Slot s;
				bool has = _slots.TryGetValue(e.Id, out s);
				if (has && s.State == SlotState.Loading) continue;
				if (HolderElsewhere(e) != null)
				{
					if (!has || s.State != SlotState.Icon || !SlotMatches(s, e)) ShowAway(e);
					else _away.Add(e.Id);
				}
				else if (!has || _away.Contains(e.Id)) (load ?? (load = new List<StashEntry>())).Add(e);
				else if (s.State == SlotState.Icon && !SlotMatches(s, e))
				{
					RemoveSlot(e);
					ShowIcon(e);
					RefreshMbText(e);
				}
			}
			if (load == null) return;
			if (_loading)
			{
				_syncDue = true; // after what is loading now
				return;
			}
			foreach (StashEntry e in load)
			{
				RemoveSlot(e);
				SetSlot(e, SlotState.Loading);
			}
			StartCoroutine(LoadPage(_loadToken, load, 0));
		}

		/// <summary>What a card was made for (its place, size and corner texts) is still so.</summary>
		private static bool SlotMatches(Slot s, StashEntry e)
		{
			return s.X == e.X && s.Y == e.Y && s.CellsW == e.W && s.CellsH == e.H && s.Rounds == RoundCount(e) && s.Capacity == e.Capacity
				&& string.Equals(s.Caliber ?? "", e.Caliber ?? "") && ReferenceEquals(s.Vault, e.VaultJson);
		}

		// ---------- more than one board: finding what each shows again ----------

		private StashGroup _groupRef;   // what this board shows (the indices move when sets / pages are added, moved, deleted)
		private StashPage _pageRef;     // null while no page is shown
		private bool _noHandover;       // rebuilding: the page stays with this board
		private bool _preloadElsewhere;     // another board does the preloading

		/// <summary>Other boards keeping page p hidden drop their copy (this board loads it; two copies would be two of each item).</summary>
		private static void DropKeptElsewhere(StashPage p, Board except)
		{
			foreach (Board b in All)
			{
				if (b == null || b == except) continue;
				KeptPage kp = b._kept.Find(x => x.Page == p);
				if (kp == null) continue;
				b.DestroyKept(kp);
				b._kept.Remove(kp);
			}
		}

		private static bool OtherShowsGroup(StashGroup g, Board except)
		{
			foreach (Board b in All)
				if (b != null && b != except && !b._closing && b._groupRef == g) return true;
			return false;
		}

		/// <summary>
		/// Sets or pages were added, moved or deleted: the other boards find what they show again. setsBefore: the set list as it
		/// was before sets were moved, deleted or renamed (a copy), so the sets their windows and lists have chosen are found again;
		/// null when only pages changed.
		/// </summary>
		private void FixOthers(List<StashGroup> setsBefore = null)
		{
			foreach (Board b in new List<Board>(All))
				if (b != null && b != this && !b._closing) b.FixIndices(setsBefore);
		}

		private void FixIndices(List<StashGroup> setsBefore)
		{
			if (_groupRef == null || !_rules.InSet) return;
			int gi = Data.Groups.IndexOf(_groupRef);
			if (gi < 0)
			{
				// its set is gone (only when nothing of it was shown here): the first set
				HidePage();
				Rebuild(false, 0, Data.Groups[0].LastPage);
				return;
			}
			_groupIndex = gi;
			int pi = _pageRef != null ? _groupRef.Pages.IndexOf(_pageRef) : -1;
			if (pi < 0)
			{
				HidePage();
				ShowPage(Mathf.Clamp(_pageIndex, 0, Group.Pages.Count - 1));
			}
			else
			{
				_pageIndex = pi;
				UpdateTexts();
			}
			if (setsBefore != null) KeepChosenSets(setsBefore);
		}

		/// <summary>
		/// Another board moved, deleted or renamed sets. The OPTIONS window's chosen set (SETS) and the set
		/// lists pick by place in the list: they are found again, and the open window and list are drawn again. Before 1.3.2-a22
		/// they kept their places, so a button acted on whichever set had come to that place (or failed when the list got shorter).
		/// </summary>
		private void KeepChosenSets(List<StashGroup> before)
		{
			_slideRow = null; // a slider being moved was for the set at its old place
			int set = PlaceNow(before, _setSel);
			if (set != _setSel)
			{
				bool gone = set < 0;
				if (gone)
				{
					set = Mathf.Clamp(_setSel, 0, Data.Groups.Count - 1); // deleted: the one now at its place, as on this board
					_kbOpen = false; // it was being renamed
				}
				_setSel = set;
				_setPage = set / ManageRows;
				if (gone) LoadSizeEdit(); // the numbers being changed were for the deleted set
			}
			if (_dropdownOpen && _ddNames == null) // a set list: its rows pick by place
			{
				_ddSelected = PlaceNow(before, _ddSelected);
				OpenDropdown();
			}
			if (_modal == ModalKind.Options) ShowOptions(_optTab);
		}

		/// <summary>Where the set that was at place i of the list before is now; -1 if it was deleted (or i was no place in it).</summary>
		private int PlaceNow(List<StashGroup> before, int i)
		{
			return i >= 0 && i < before.Count ? Data.Groups.IndexOf(before[i]) : -1;
		}

		/// <summary>The size of set g changed: other boards showing it are built again.</summary>
		private void RebuildOthersShowing(StashGroup g)
		{
			foreach (Board b in new List<Board>(All))
				if (b != null && b != this && !b._closing && b._groupRef == g) b.Rebuild(false);
		}
	}
}
