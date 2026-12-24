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
	/// Pages of a set: showing and hiding a page, paging, adding and deleting pages.
	/// </summary>
	public partial class Board
	{
		// ---------- showing a page ----------

		private void ShowPage(int index)
		{
			_pageIndex = Mathf.Clamp(index, 0, Group.Pages.Count - 1);
			if (!IsMini && (Group.LastPage != _pageIndex || Data.CurrentGroup != _groupIndex))
			{
				Group.LastPage = _pageIndex;
				Data.CurrentGroup = _groupIndex;
				MarkDirty(10f); // only which page was open: flipping pages should not write the file every time
			}
			_loadToken++;
			ClearSlots();
			_groupRef = Group;
			_pageRef = Page;
			DropKeptElsewhere(Page, this); // another board keeps it hidden: its copy goes, this one loads it
			PruneKept();
			KeptPage kp = TakeKept(Page);
			List<StashEntry> toLoad = new List<StashEntry>();
			int restored = 0, away = 0;
			foreach (StashEntry e in Page.Entries)
			{
				if (HolderElsewhere(e) != null)
				{
					ShowAway(e); // another board shows this page and has the item
					away++;
					continue;
				}
				KeptItem k = kp != null ? kp.Items.Find(x => x.D.Entry == e) : null;
				if (k != null && RestoreKept(k)) { kp.Items.Remove(k); restored++; continue; }
				SetSlot(e, SlotState.Loading);
				toLoad.Add(e);
			}
			if (kp != null) DestroyKept(kp); // items no longer on the page (or moved) while it was hidden
			Perf.Note("showed page " + (_pageIndex + 1) + " (" + restored + " kept, " + toLoad.Count + " to load" + (away > 0 ? ", " + away + " on another board" : "") + ")");
			FlashSource(restored, toLoad);
			StartCoroutine(LoadPage(_loadToken, toLoad, restored));
			StartPreload(); // around this page (waits until it has loaded)
			UpdateTexts();
		}

		/// <summary>
		/// Remove every shown item from the scene. Items are re-scanned first so changes made on the board
		/// (magazine pulled out, etc.) are kept - except items that did not load completely, whose stored data is kept as is.
		/// </summary>
		private void HidePage()
		{
			HidePage(false);
		}

		/// <summary>leavingSet: switching to another set: this page is where the set opens next time (kept with Last page of each set).</summary>
		private void HidePage(bool leavingSet)
		{
			_loadToken++;
			_loading = false;
			bool changed = false;
			StashPage leaving = Data != null && _groupRef != null && _pageRef != null && (!_rules.InSet || Data.Groups.Contains(_groupRef)) && _groupRef.Pages.Contains(_pageRef) ? _pageRef : null;
			// another board showing this page gets its items when this one leaves it or closes
			Board heir = !_noHandover && !_closingAll ? SharerOf(leaving, this) : null;
			List<Displayed> give = new List<Displayed>();
			// KEEP PAGES: the items of the page you leave stay, hidden, and come back at once
			KeptPage kp = null;
			if (StashBoardPlugin.KeepPages.Value && !IsMini && !_closing && heir == null && leaving != null)
				kp = new KeptPage { Page = leaving, Group = _groupRef, Layout = LayoutKey(), Used = Time.unscaledTime,
					Pinned = leavingSet && StashBoardPlugin.OnePerSet.Value };
			System.Diagnostics.Stopwatch hideWatch = _displayed.Count > 0 ? System.Diagnostics.Stopwatch.StartNew() : null;
			int rescans = 0, rescanChanged = 0;
			foreach (Displayed d in new List<Displayed>(_displayed.Values))
			{
				if (d.Obj == null) continue;
				ReleaseHandsFrom(d.Obj);
				if (!d.Lossy)
				{
					rescans++;
					if (Rescan(d)) { changed = true; rescanChanged++; }
				}
				// only items that have settled (their parts built, size checked); others load again
				bool ready = leaving != null && Settled(d) && leaving.Entries.Contains(d.Entry);
				if (ready && heir != null && !InHand(d)) give.Add(d);
				else if (ready && kp != null) KeepItem(kp, d);
				else DestroyShown(d.Obj);
			}
			if (kp != null && kp.Items.Count > 0)
			{
				KeptPage old = _kept.Find(x => x.Page == kp.Page);
				if (old != null) { DestroyKept(old); _kept.Remove(old); }
				if (kp.Pinned) foreach (KeptPage o in _kept) if (o.Group == kp.Group) o.Pinned = false; // one per set: where it opens now
				_kept.Add(kp);
				TrimKept();
			}
			if (hideWatch != null) Perf.Note("left the page: " + rescans + " item(s) re-read (" + rescanChanged + " changed) in " + hideWatch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms"
				+ (kp != null ? ", " + kp.Items.Count + " kept" : "") + (give.Count > 0 ? ", " + give.Count + " for another board" : ""));
			_displayed.Clear();
			_displayedByObj.Clear();
			ClearSlots();
			_pageRef = null;
			if (changed) SaveSoon(); // an item changed while shown (magazine out etc.)
			if (give.Count > 0) heir.AdoptAll(give, this);
			if (leaving != null)
				foreach (Board b in All)
					if (b != null && b != this && !b._closing && b._pageRef == leaving)
					{
						b._syncAt = 0f; // loads the rest
						b._syncDue = true;
					}
		}

		// ---------- paging, adding and deleting pages ----------

		private void ChangePage(int delta)
		{
			int next = Mathf.Clamp(_pageIndex + delta, 0, Group.Pages.Count - 1);
			if (next == _pageIndex) return;
			HidePage();
			ShowPage(next);
		}

		/// <summary>+PAGE: a new page right after the one shown (1.3.3-a15, the user's wish; before, always at the end).</summary>
		private void AddPage()
		{
			int at = Mathf.Clamp(_pageIndex + 1, 0, Group.Pages.Count);
			Group.Pages.Insert(at, new StashPage());
			// SIDE PAGE's saved page of this set: still the same page (boards find theirs again by the page, in FixOthers)
			if (Data.MiniSet == _groupIndex && Data.MiniPage >= at) Data.MiniPage++;
			SaveSoon();
			HidePage();
			ShowPage(at);
			FixOthers(); // their page numbers and count
		}

		/// <summary>
		/// Deletes the current page. Normally only an empty page (and never the last one).
		/// In trash mode also a page with items, after asking; on the last page only its items are deleted.
		/// </summary>
		private void DeletePage()
		{
			int n = Page.Entries.Count;
			bool last = Group.Pages.Count <= 1;
			if (n == 0)
			{
				if (last) { Flash(L("The last page cannot be deleted", "最後の 1 ページは削除できません")); return; }
				int idx = _pageIndex;
				HidePage();
				Group.Pages.RemoveAt(idx);
				MiniPageDeleted(idx);
				SaveSoon();
				ShowPage(Mathf.Min(idx, Group.Pages.Count - 1));
				FixOthers();
				Flash(L("Page deleted", "ページを削除しました"));
				return;
			}
			if (!_trashMode) { Flash(L("Page not empty (TRASH MODE deletes it with its items)", "ページが空ではありません（TRASH MODE ならアイテムごと削除できます）")); return; }
			int page = _pageIndex;
			string body = last
				? L("Delete the " + n + " item(s) on this page?\n(only page: the page stays)", "このページのアイテム " + n + " 個を削除しますか？\n（最後の 1 ページなので、ページは残ります）")
				: L("Delete page " + (page + 1) + " and its " + n + " item(s)?", (page + 1) + " ページ目と、そのアイテム " + n + " 個を削除しますか？");
			StashPage asked = Page;
			OpenConfirm("DELETE", body + L("\nThe items go to DELETED (side panel).", "\nアイテムは DELETED（横のパネル）に残ります。"), "DELETE", () => DeletePageWithItems(asked, last));
		}

		/// <summary>
		/// Deletes the page asked about, found again (not its place): another board may add or delete pages while this asks.
		/// Before 1.3.2-a22 the place was kept: the page that had come to it could be deleted instead, or the set left with no page.
		/// </summary>
		private void DeletePageWithItems(StashPage asked, bool keepPage)
		{
			if (asked != Page)
			{
				Flash(L("That page was deleted on another board", "そのページはほかのボードで削除されました"));
				return;
			}
			if (DeletedFileBroken()) return;
			int page = _pageIndex;
			if (Group.Pages.Count <= 1) keepPage = true; // the only page now
			int n = Page.Entries.Count;
			List<DeletedItem> gone = new List<DeletedItem>();
			foreach (Board b in All)
				if (b != null && b != this && !b._closing && b._pageRef == Page) b.LetGoAll(); // what other boards show of it
			foreach (Displayed d in new List<Displayed>(_displayed.Values)) ReadBeforeDelete(d);
			foreach (StashEntry e in Page.Entries) Remember(e, DeletedBy.Page, gone);
			bool kept = AddDeleted(gone);
			DiscardShownItems();
			if (keepPage) Page.Entries.Clear();
			else
			{
				Group.Pages.RemoveAt(page);
				MiniPageDeleted(page);
			}
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + (keepPage ? "" : "page " + (page + 1) + " of " + Group.Name + " with ") + n + " item(s).");
			ShowPage(Mathf.Min(page, Group.Pages.Count - 1));
			FixOthers();
			Flash(L(n + " item(s) deleted", n + " 個のアイテムを削除しました") + KeptNote(kept));
		}

		/// <summary>Remove the shown items without saving them back (they are being deleted).</summary>
		private void DiscardShownItems()
		{
			_loadToken++;
			_loading = false;
			foreach (Displayed d in new List<Displayed>(_displayed.Values))
			{
				if (d.Obj == null) continue;
				ReleaseHandsFrom(d.Obj);
				_lockedByUs.Remove(d.Obj);
				DestroyShown(d.Obj);
			}
			_displayed.Clear();
			_displayedByObj.Clear();
			ClearSlots();
		}
	}
}
