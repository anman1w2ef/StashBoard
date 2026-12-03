using System;
using System.Collections.Generic;
using System.Globalization;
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
				_opened.Add(e.Id);
				StartCoroutine(LoadOnDemand(e, hand));
				return;
			}
			Displayed d;
			bool there = other._displayed.TryGetValue(e.Id, out d);
			if (there && InHand(d)) return; // taken from there at this moment
			_opened.Add(e.Id);
			Buzz(hand, 2);
			if (BringHere(e))
			{
				if (hand.Input.GripDown)
				{
					_retrieveHand = hand;
					_retrieveEntry = e;
				}
				return;
			}
			// still loading there, or just shown: dropped there, loaded here
			other.LetGo(e);
			other.ShowAway(e);
			StashBoardPlugin.Log.LogInfo(e.DisplayName + ": loaded on this board instead of the other one.");
			StartCoroutine(LoadOnDemand(e, hand));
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
				n.FitChecked = d.FitChecked && e.SizeRev >= SizeRules.RulesRevision;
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
	}
}
