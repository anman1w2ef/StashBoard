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
	/// Every frame: the board follows the hands (placing, pointing, touching, dragging) and keeps its texts and parts up to date.
	/// Each part is timed (Lap), so a slow frame in the log names the slowest part.
	/// </summary>
	public partial class Board
	{
		// ---------- every frame ----------

		// StashBoard's own work per frame (not the items' own scripts), for the PERFORMANCE tab
		private readonly System.Diagnostics.Stopwatch _frameWatch = new System.Diagnostics.Stopwatch();
		private float _frameMsAvg = -1f, _frameMsMax;
		private float _frameMaxResetAt;

		// the slowest part of this frame's work (named in the log line of a slow frame)
		private string _slowPart;
		private double _slowPartMs, _lapAt;

		/// <summary>The work since the last lap is done: remembered if it was the slowest part of this frame so far.</summary>
		private void Lap(string part)
		{
			double now = _frameWatch.Elapsed.TotalMilliseconds;
			if (now - _lapAt > _slowPartMs) { _slowPartMs = now - _lapAt; _slowPart = part; }
			_lapAt = now;
		}

		private void LateUpdate()
		{
			int gc0 = Perf.GcCount();
			bool gcBefore = gc0 != _gcSeen && _gcSeen >= 0; // a collection since our last frame (somewhere in the game)
			float gameMs = Time.unscaledDeltaTime * 1000f;  // the whole previous frame
			_slowPart = null;
			_slowPartMs = _lapAt = 0.0;
			long made0 = StashBoardPlugin.IsTest || StashBoardPlugin.DetailedLog.Value ? Perf.ScriptsNow() : 0;
			_frameWatch.Reset();
			_frameWatch.Start();
			try { KeepBlueLasers(); }
			catch (Exception ex) { PointerFailed(ex); }
			try { LateUpdateBoard(); }
			finally
			{
				_frameWatch.Stop();
				Lap("the rest");
				float ms = (float)_frameWatch.Elapsed.TotalMilliseconds;
				int gc1 = Perf.GcCount();
				_gcSeen = gc1;
				if (made0 > 0) Perf.MadeByBoards += Math.Max(0L, Perf.ScriptsNow() - made0);
				_frameMsAvg = _frameMsAvg < 0f ? ms : _frameMsAvg + (ms - _frameMsAvg) * 0.02f;
				if (Time.unscaledTime >= _frameMaxResetAt) { _frameMaxResetAt = Time.unscaledTime + 5f; _frameMsMax = 0f; }
				if (ms > _frameMsMax) _frameMsMax = ms;
				if (ms > _frameMsPeak) _frameMsPeak = ms;
				if (_openedAt < 0f) _openedAt = Time.unscaledTime;
				else
				{
					// the game's frames (everything, not just StashBoard)
					if (gameMs > _gameMsPeak) _gameMsPeak = gameMs;
					if (gameMs > 50f) _gameSlow++;
					// one line per frame, not one per open board (the board and its mini board both saw it)
					if (gameMs > 150f && _gameSlowLoggedFrame != Time.frameCount)
					{
						_gameSlowLoggedFrame = Time.frameCount;
						LogSlow("Game frame " + gameMs.ToString("0", CultureInfo.InvariantCulture) + " ms"
							+ (gcBefore ? ", memory cleanup (GC) ran" : ""), Perf.NotesOf(Time.frameCount - 1));
					}
				}
				// StashBoard's own part of this frame
				if (ms > 30f) LogSlow("StashBoard frame " + ms.ToString("0", CultureInfo.InvariantCulture) + " ms"
					+ (gc1 != gc0 && gc0 >= 0 ? ", memory cleanup (GC) ran inside it" : "")
					+ (_slowPart != null ? ", slowest part: " + _slowPart + " " + _slowPartMs.ToString("0", CultureInfo.InvariantCulture) + " ms" : ""), Perf.NotesOf(Time.frameCount));
				// Detailed log: a line every 30 s while the board is open
				if (Time.unscaledTime >= _perfLogAt)
				{
					if (_perfLogAt > 0f && StashBoardPlugin.DetailedLog.Value) LogPerf("30 s");
					else ResetPerf();
					_perfLogAt = Time.unscaledTime + 30f;
				}
			}
		}

		private void LateUpdateBoard()
		{
			if (_saveAt >= 0f && Time.unscaledTime >= _saveAt) FlushSave();
			Lap("saving");
			MemoryWatch();
			Lap("memory check");
			// PERFORMANCE tab open: memory and progress once a second
			if (_statText != null && Time.unscaledTime >= _statNext) UpdateStatPanel();
			Lap("stats panel");
			MeasureItemSizes();
			UpdatePartsLeft();
			UpdateLater();
			Lap("item sizes");
			if (_closing) return;
			RankBoards(); // the nearer board drawn over the farther one (Drawing.cs)
			if (_bag != null)
			{
				if (!FollowBag()) return; // a bag's panel: in front of the bag (BagPanel.cs)
				PlaceMyWindows();
			}
			else if (_isWindow && !FollowWindow()) return; // a pouch window: with its bag's panel
			if (IsMini && _miniParent != null && _trashMode != _miniParent._trashMode)
			{
				// the board's TRASH MODE
				_trashMode = _miniParent._trashMode;
				if (_trashFx != null) _trashFx.SetActive(_trashMode);
			}
			UpdateMultiBoard();
			Lap("boards sharing a page");
			UpdateTablePose();
			Lap("table");
			UpdateVisePose();
			UpdateVise();
			UpdateViseLoading();
			Lap("vise");
			TurnSpinners();
			if (_clearTableAskUntil > 0f && Time.unscaledTime > _clearTableAskUntil) SetClearTableAsk(false);
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return;

			// 0) Grip on a pointed item: put it into the hand (the game's own "retrieve into hand")
			if (_retrieveHand != null && _modal != ModalKind.None) _retrieveHand = null;
			if (_retrieveHand != null)
			{
				FVRViveHand rh = _retrieveHand;
				StashEntry re = _retrieveEntry;
				_retrieveHand = null;
				_retrieveEntry = null;
				Displayed rd;
				if (re != null && _displayed.TryGetValue(re.Id, out rd) && rd.Obj != null && rh.CurrentInteractable == null)
				{
					FVRPhysicalObject ro = rd.Obj;
					Detach(rd, rh);
					try { rh.RetrieveObject(ro); }
					catch (Exception ex) { StashBoardPlugin.Log.LogError("Could not put " + re.DisplayName + " into the hand: " + ex); }
				}
			}

			// 1) Items taken off the board, or destroyed by something else
			List<Displayed> toDetach = null;
			List<string> gone = null;
			foreach (KeyValuePair<string, Displayed> kv in _displayed)
			{
				Displayed d = kv.Value;
				if (d.Obj == null)
				{
					if (gone == null) gone = new List<string>();
					gone.Add(kv.Key);
				}
				else if (d.Obj.IsHeld || d.Obj.IsAltHeld)
				{
					if (toDetach == null) toDetach = new List<Displayed>();
					toDetach.Add(d);
				}
			}
			if (toDetach != null) foreach (Displayed d in toDetach) Detach(d);
			ProcessRemainders();
			Lap("items taken off");
			if (gone != null)
			{
				foreach (string id in gone)
				{
					Displayed d = _displayed[id];
					_displayed.Remove(id);
					// The object was destroyed by something else (scene clear etc). Its data is kept.
					List<FVRPhysicalObject> deadKeys = new List<FVRPhysicalObject>();
					foreach (KeyValuePair<FVRPhysicalObject, Displayed> kv in _displayedByObj) if (kv.Value == d) deadKeys.Add(kv.Key);
					foreach (FVRPhysicalObject k in deadKeys) _displayedByObj.Remove(k);
					if (Page.Entries.Contains(d.Entry))
					{
						SetSlot(d.Entry, SlotState.NotShown);
						// shown again in a moment (once: if it is destroyed again, the card stays empty until the page is shown again)
						if (_reloadedGone.Add(d.Entry.Id)) StartCoroutine(ReloadGone(d.Entry, _loadToken));
					}
				}
			}

			Lap("items gone");

			// 2) Hands: release -> place, held -> ghost, empty -> touch buttons / handles
			HandState placing = null;
			for (int i = 0; i < mm.Hands.Length && i < 2; i++)
			{
				FVRViveHand hand = mm.Hands[i];
				if (hand == null) continue;
				HandState hs = _hands[i];
				FVRPhysicalObject cur = ResolveHeld(hand);
				bool covered = CoveredFor(hand) || HoldsOwnBag(cur); // a bag board over this one has the hand, or its own bag is held (BagPanel.cs): no place shown here

				if (hs.LastHeld != null && hs.LastHeld != cur)
				{
					// Let go: over the bin = delete, over a stack of the same rounds = add to it, over a free place = store
					FVRPhysicalObject o = hs.LastHeld;
					if (o != null && !o.IsHeld && !o.IsAltHeld && o.QuickbeltSlot == null && _modal == ModalKind.None && hs.GhostFor == o)
					{
						if (hs.OverBin || hs.OverAmmo || hs.MergeTarget != null || (hs.Visible && hs.Valid)) NoteAct(hand, null);
						if (hs.OverBin) TrashObject(o);
						else if (hs.OverAmmo) DropAtAmmo(o as FVRFireArmRound);
						else if (hs.MergeTarget != null) MergeInto(o, hs.MergeTarget);
						else if (hs.Visible && hs.Valid) TryPlace(o, hs);
					}
					hs.OverBin = false;
					hs.OverAmmo = false;
					hs.MergeTarget = null;
				}
				hs.LastHeld = cur;

				UpdateGhost(hs, hand, covered ? null : cur);
				UpdateNextRound(hs, hand, covered ? null : cur);
				if ((hs.Visible || hs.OverBin || hs.OverAmmo) && hs.HeadTitle != null) placing = hs;
				{
					// a light buzz when where it would go changes (other cells, the bin, a stack); not for turning in place
					int kind = cur == null ? -1 : hs.OverBin ? 1 : hs.OverAmmo ? 3 : hs.MergeTarget != null ? 2 : hs.Visible ? 0 : -1;
					bool changed = kind != hs.PlaceKind
						|| (kind == 0 && (hs.X != hs.PlaceX || hs.Y != hs.PlaceY || hs.W != hs.PlaceW || hs.H != hs.PlaceH))
						|| (kind == 2 && hs.MergeTarget != hs.PlaceStack);
					if (kind >= 0 && changed && !OtherActed(hand)) Buzz(hand, 1);
					hs.PlaceKind = kind;
					hs.PlaceX = hs.X; hs.PlaceY = hs.Y; hs.PlaceW = hs.W; hs.PlaceH = hs.H;
					hs.PlaceStack = hs.MergeTarget;
					// and when a magazine comes to where B / Y puts its rounds in (the green place, AmmoMarks.cs)
					bool gives = GivesNear(i, hand);
					if (gives && !hs.Gives && !(kind >= 0 && changed)) Buzz(hand, 1);
					hs.Gives = gives;
				}

				if (cur == null && hand.CurrentInteractable == null)
				{
					if (!covered || _dragHand == i) UpdateEmptyHand(i, hand);
				}
				else if (_dragHand == i) EndDrag();
				if (_closing) return; // CLOSE was pressed
			}
			Lap("hands (placing, ghost, touch)");
			UpdateMini();
			UpdateDeleted();
			UpdateAmmo();
			Lap("side panel, DELETED, AMMO");

			foreach (BoardButton b in _buttons)
			{
				if (b.Renderer == null) continue;
				Material m = b.Lit ? b.LitMat : (b.Hover && Usable(b) ? b.HoverMat : b.Normal);
				if (m == null) m = b.Hover ? _matButtonHover : _matButton;
				if (b.Renderer.sharedMaterial != m) b.Renderer.sharedMaterial = m;
				if (b.Lit && b.LitBar == null && b.Layer > 0) AddLitBar(b, b.BarLeft); // lists and windows: made when first lit
				if (b.LitBar != null && b.LitBar.activeSelf != b.Lit) b.LitBar.SetActive(b.Lit);
			}
			bool binHot = false;
			foreach (HandState h in _hands) if (h.OverBin) binHot = true;
			if (_binRenderer != null) _binRenderer.sharedMaterial = binHot ? _matBinHot : _matBin;
			if (_cellsDirty) RebuildCells();
			foreach (BoardButton b in _handles)
			{
				Material m = _controlsLocked ? (b.LockedMat ?? b.Normal)
					: (b.Hover && _modal == ModalKind.None) || (_dragHand >= 0 && _dragButton == b) ? b.HoverMat : b.Normal;
				if (m != null && b.Renderer.sharedMaterial != m) b.Renderer.sharedMaterial = m;
			}
			UpdateTrashHover();
			// Hover flags are set again next frame by touch (here) or by the game's pointer (OnPointed, during the hands' Update)
			_hintButton = null;
			foreach (BoardButton b in _buttons)
				if (b.Hover && b.Hint != null && b.Layer == 0 && _modal == ModalKind.None) { _hintButton = b; break; }
			UpdateHelp();
			if (_isWindow) UpdateWindowLockTag();
			foreach (BoardButton b in _buttons) b.Hover = false;
			foreach (BoardButton b in _handles) b.Hover = false;

			Lap("buttons and cells");
			UpdateTextVisibility();
			UpdateTooltip();
			RefreshLoaded();
			FitLabels();
			Lap("card texts");

			UpdatePreloadLine();
			AnimateSource();
			UpdateHeader(placing);

			if (_infoText != null)
			{
				string info = null;
				if (_flashText != null && Time.unscaledTime < _flashUntil && (placing != null || !WarningAtLeft())) info = _flashText;
				bool message = info != null;
				if (info == null)
				{
					int key = (_loading ? 1 : 0) + (_waitingMods ? 3 : 0) + (Ja ? 13 : 0) + Page.Entries.Count * 5 + _errorEntries.Count * 100003 + _lossyEntries.Count * 7919 + _modMissing.Count * 31 + _misfits.Count * 50021 + _iconEntries.Count * 211 + _away.Count * 1000003 + _saidWaiting * 1009 + _saidBlocked * 15013;
					if (key != _infoKey || _infoIdle == null)
					{
						_infoKey = key;
						_infoIdle = _waitingMods ? L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています...")
							: _loading ? L("Loading page...", "ページを読み込み中...") : L(Page.Entries.Count + " item(s) on this page", "このページのアイテム " + Page.Entries.Count + " 個");
						if (_errorEntries.Count > 0) _infoIdle += L(", " + _errorEntries.Count + " could not load (orange)", "、読み込めない物 " + _errorEntries.Count + " 個（オレンジ）");
						int lossy = _lossyEntries.Count - _modMissing.Count;
						if (_modMissing.Count > 0) _infoIdle += L(", " + _modMissing.Count + " not loaded: mod missing", "、mod がなく読み込んでいない物 " + _modMissing.Count + " 個");
						if (lossy > 0) _infoIdle += L(", " + lossy + " with missing parts (yellow)", "、部品が欠けている物 " + lossy + " 個（黄）");
						if (_misfits.Count > 0) _infoIdle += L(", " + _misfits.Count + " without room for the new size (pink)", "、大きさが変わって場所が足りない物 " + _misfits.Count + " 個（ピンク）");
						int icons = _iconEntries.Count - _away.Count - _saidWaiting - _saidBlocked;
						if (icons > 0) _infoIdle += L(", " + icons + " not loaded (icon)", "、未読み込み " + icons + " 個（アイコン）");
						if (_saidWaiting > 0) _infoIdle += L(", " + _saidWaiting + " waiting", "、待機中 " + _saidWaiting + " 個");
						if (_saidBlocked > 0) _infoIdle += L(", " + _saidBlocked + " cannot be loaded now", "、今は読み込めない物 " + _saidBlocked + " 個");
						if (_away.Count > 0) _infoIdle += L(", " + _away.Count + " on another board", "、別のボードにある物 " + _away.Count + " 個");
					}
					info = _infoIdle;
				}
				FitHeadLine(info, message);
			}
			if (IsBagBoard) UpdateBagParts();
		}
	}
}
