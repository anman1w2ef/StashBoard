using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The side panel's DELETED tab: what StashBoard deleted lately (Deleted.cs), as item spawner pictures, newest first. Pointing at
	/// one (as at the items on the grid, see Pointer.cs) or touching it shows its name and where it was deleted from; grip loads it
	/// into that hand, and it leaves the list. In TRASH MODE trigger deletes it for good.
	/// Remembered: what is dropped on the bin, deleted in TRASH MODE, by CLEAR TABLE, or with a page (here and on SIDE PAGE), and
	/// what was stored with the vise and could not be loaded (Vise.cs). Not:
	/// fired casings, what goes with a whole set, and things the game cannot save. Deleting works the same if remembering fails.
	/// The BAG slot's list (BagList.cs) uses the same cells, texts and taking: its items are DeletedItems with a BagId.
	/// </summary>
	public partial class Board
	{
		private GameObject _delRoot;                 // the list and its controls (hidden with the other tabs)
		private BoardButton _miniTabDel, _delAllButton;
		private TextMesh _delCountText, _delPageText, _delEmptyText;
		private readonly List<DelCell> _delCells = new List<DelCell>();
		private readonly Dictionary<Color, Material> _delMats = new Dictionary<Color, Material>();
		private int _delPage;
		private int _delRev = -1;                    // Deleted.Rev as drawn
		private bool _delJa;
		private Palette _delPal;
		private float _delUnit;                      // how big the font is drawn, as drawn
		private float _delAskUntil = -1f;            // DELETE ALL: pressed once, until then the second press counts
		private DeletedItem _delPointed;
		private Vector3 _delPointedAt;
		private int _delPointedFrame = -10;
		private DeletedItem _delTextFor;             // what the texts below are for
		private bool _delTextJa, _delTextTrash;
		private bool _delTrash;                      // the pictures are red when pointed at (TRASH MODE), as drawn
		private string _delTitle, _delSub, _delPlate;
		private bool _delTextReady, _delMissing;     // the mods have loaded; some of the pointed one's are missing

		private class DelCell
		{
			public BoardButton Button;
			public GameObject Icon;
			public Mesh IconMesh;
			public MeshRenderer IconRenderer;
			public TextMesh Count;
			public DeletedItem Item;
		}

		// ---------- deleting: remember ----------

		/// <summary>deleted.json could not be written last time: tried again, and said on the top display. True: nothing is deleted now.</summary>
		private bool DeletedFileBroken()
		{
			if (!Deleted.WriteFailed) return false;
			Deleted.TryAgain();
			Flash(L("deleted.json could not be saved (see the log), so nothing was deleted", "deleted.json を保存できなかったため、削除していません（ログを参照）"));
			return true;
		}

		/// <summary>A stored item, as its data is now (what is shown of it has been read again before).</summary>
		private void Remember(StashEntry e, DeletedBy by, List<DeletedItem> into)
		{
			if (e == null || string.IsNullOrEmpty(e.VaultJson) || ItemState.IsSpentRound(e)) return;
			DeletedItem it = NewDeleted(e.Copy(), by);
			if (_rules.InSet)
			{
				it.Set = _groupIndex + 1;
				it.SetName = Group.Name;
				it.Page = _pageIndex + 1;
			}
			else if (_rules.Kind == PageKind.BagSlot) it.Slot = 1;
			into.Add(it);
		}

		/// <summary>A loose item, about to be destroyed (not held, not anything's child).</summary>
		private static DeletedItem RememberLoose(FVRPhysicalObject o, DeletedBy by)
		{
			if (o == null) return null;
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r != null && r.IsSpent) return null;
			try
			{
				StashEntry e = ScanToEntry(o, 0);
				if (e == null)
				{
					StashBoardPlugin.Log.LogInfo("Deleted items: " + Named(o) + " cannot be saved by the game, so it is not remembered.");
					return null;
				}
				e.Caliber = CaliberOf(o);
				return NewDeleted(e, by);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Deleted items: " + Named(o) + " could not be read and is not remembered: " + ex.Message);
				return null;
			}
		}

		private static DeletedItem NewDeleted(StashEntry e, DeletedBy by)
		{
			return new DeletedItem { Item = e, By = (int)by, When = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
		}

		/// <summary>What a shown item is like now goes into its data (a magazine taken out on the board, ...).</summary>
		private void ReadBeforeDelete(Displayed d)
		{
			if (d == null || d.Obj == null || d.Lossy) return;
			try { Rescan(d); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Deleted items: " + d.Entry.DisplayName + " could not be read again, its stored data is remembered: " + ex.Message); }
		}

		/// <summary>Into the list; true if anything was remembered.</summary>
		private static bool AddDeleted(List<DeletedItem> list)
		{
			if (list.Count == 0) return false;
			try { Deleted.Add(list); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Deleted items: could not be remembered: " + ex);
				return false;
			}
			StashBoardPlugin.Log.LogInfo("Deleted items: " + list.Count + " remembered, " + Deleted.Items.Count + " / " + Deleted.Max + " kept.");
			return true;
		}

		private static string KeptNote(bool remembered)
		{
			return remembered ? L("  (now in DELETED)", "（DELETED に残ります）") : "";
		}

		/// <summary>
		/// What CLEAR TABLE deletes: loose rounds of the same kind become one stack, so a handful of them does not push
		/// everything else out of the list.
		/// </summary>
		private static List<DeletedItem> RememberTable(List<FVRPhysicalObject> objs)
		{
			List<DeletedItem> list = new List<DeletedItem>();
			Dictionary<string, DeletedItem> rounds = new Dictionary<string, DeletedItem>();
			foreach (FVRPhysicalObject o in objs)
			{
				FVRFireArmRound r = o as FVRFireArmRound;
				if (r == null || r.ObjectWrapper == null || string.IsNullOrEmpty(r.ObjectWrapper.ItemID))
				{
					DeletedItem it = RememberLoose(o, DeletedBy.ClearTable);
					if (it != null) list.Add(it);
					continue;
				}
				if (r.IsSpent) continue;
				string id = r.ObjectWrapper.ItemID;
				DeletedItem stack;
				if (rounds.TryGetValue(id, out stack))
				{
					stack.Item.Proxies.Add(id + "|" + ((int)r.RoundClass).ToString(CultureInfo.InvariantCulture));
					stack.Item.Proxies.AddRange(ItemState.CaptureProxies(r));
					continue;
				}
				stack = RememberLoose(o, DeletedBy.ClearTable);
				if (stack == null) continue;
				rounds[id] = stack;
				list.Add(stack);
			}
			return list;
		}

		// ---------- the DELETED tab ----------

		private const string DeleteAllLabel = "DELETE ALL";

		/// <summary>Rows as on SIDE PAGE: [12 / 300] [DELETE ALL], then [&lt;] PAGE 1 / 2 [&gt;], then the pictures.</summary>
		private void BuildDeletedPanel(Transform pr, float yTab)
		{
			float u = _ui;
			float th = MiniRowH * u;
			_delRoot = new GameObject("DeletedItems");
			_delRoot.transform.SetParent(pr, false);
			Transform dr = _delRoot.transform;
			float yAll = yTab - th - 0.010f * u;
			float yPage = yAll - th - 0.006f * u;
			_delCountText = MakeText("DeletedCount", new Vector3(_miniX0 + 0.008f * u, yAll, -0.003f), 0.0028f * u, TextAnchor.MiddleLeft);
			_delCountText.fontStyle = FontStyle.Bold;
			ToParent(_delCountText.gameObject, dr);
			Vector2 allSize = new Vector2(0.21f * u, th);
			_delAllButton = AddButton(DeleteAllLabel, new Vector3(_miniX1 - allSize.x / 2f, yAll, -0.002f), allSize, PressDeleteAll, 0, dr);
			_delAllButton.LitMat = _matButtonDanger;
			Vector2 ab = new Vector2(0.065f * u, th);
			AttachIcon(AddButton("", new Vector3(_miniX0 + ab.x / 2f, yPage, -0.002f), ab, () => StepDeletedPage(-1), 0, dr), _arrowLeft);
			AttachIcon(AddButton("", new Vector3(_miniX1 - ab.x / 2f, yPage, -0.002f), ab, () => StepDeletedPage(1), 0, dr), _arrowRight);
			_delPageText = MakeText("DeletedPageNo", new Vector3((_miniX0 + _miniX1) / 2f, yPage, -0.003f), 0.0028f * u, TextAnchor.MiddleCenter);
			_delPageText.fontStyle = FontStyle.Bold;
			ToParent(_delPageText.gameObject, dr);

			float top = yPage - th / 2f - 0.010f * u;
			_delTrash = false;
			BuildItemCells(dr, top, _delCells, PressDeleted);
			_delEmptyText = MakeText("DeletedEmpty", new Vector3((_miniX0 + _miniX1) / 2f, (top + _miniBot) / 2f, -0.003f), 0.0022f * u, TextAnchor.MiddleCenter);
			_delEmptyText.alignment = TextAlignment.Center;
			_delEmptyText.color = _pal.Muted;
			ToParent(_delEmptyText.gameObject, dr);
			_delRev = -1;
		}

		/// <summary>The pictures' cells, from top down to the end of the side panel's place (DELETED, and the BAG slot's list).</summary>
		private void BuildItemCells(Transform dr, float top, List<DelCell> cells, Action<DeletedItem> press)
		{
			float u = _ui, w = _miniX1 - _miniX0, h = top - _miniBot;
			// five side by side; more (smaller) where the panel is low, so that there are at least three rows
			int cols = 5;
			while (cols < 8 && Mathf.FloorToInt(h / (w / cols)) < 3) cols++;
			float cell = w / cols;
			int rows = Mathf.Max(1, Mathf.FloorToInt(h / cell));
			float gap = cell * 0.07f;
			Vector2 size = new Vector2(cell - gap, cell - gap);
			Material iconMat = MakeMat(Color.white, QTextShadow);
			cells.Clear();
			for (int r = 0; r < rows; r++)
				for (int c = 0; c < cols; c++)
				{
					DelCell dc = new DelCell();
					Vector3 pos = new Vector3(_miniX0 + (c + 0.5f) * cell, top - (r + 0.5f) * cell, -0.002f);
					dc.Button = AddButton("", pos, size, () => press(dc.Item), 0, dr);
					dc.Button.Label.characterSize = 0.0017f * u;
					dc.Button.Label.fontStyle = FontStyle.Normal;
					dc.Button.Label.alignment = TextAlignment.Center;
					dc.Button.OnGrip = hand => TakeDeletedPressed(dc.Item, hand, pos);
					dc.IconMesh = Own(new Mesh());
					dc.Icon = MakeMeshObject("DeletedIcon", dr, pos + new Vector3(0f, 0f, -0.0015f), dc.IconMesh, iconMat);
					dc.IconRenderer = dc.Icon.GetComponent<MeshRenderer>();
					dc.Count = MakeText("DeletedRounds", pos + new Vector3(size.x * 0.44f, -size.y * 0.44f, -0.003f), 0.0018f * u, TextAnchor.LowerRight);
					dc.Count.fontStyle = FontStyle.Bold;
					ToParent(dc.Count.gameObject, dr);
					cells.Add(dc);
				}
		}

		private int DeletedPages()
		{
			int per = Mathf.Max(1, _delCells.Count);
			return Mathf.Max(1, (Deleted.Items.Count + per - 1) / per);
		}

		private void StepDeletedPage(int d)
		{
			int n = DeletedPages();
			_delPage = ((_delPage + d) % n + n) % n;
			_delRev = -1;
		}

		/// <summary>DELETE ALL: the first press asks (as CLEAR TABLE does), the second empties the list for good.</summary>
		private void PressDeleteAll()
		{
			int n = Deleted.Items.Count;
			if (n == 0)
			{
				Flash(L("The list is empty", "リストは空です"));
				return;
			}
			if (Time.unscaledTime > _delAskUntil)
			{
				_delAskUntil = Time.unscaledTime + 3f;
				SetDeleteAllAsk(true);
				Flash(L("Press DELETE ALL again to empty this list for good", "もう一度 DELETE ALL を押すと、このリストを完全に空にします"));
				return;
			}
			SetDeleteAllAsk(false);
			Deleted.Clear();
			StashBoardPlugin.Log.LogInfo("Deleted items: the list was emptied (" + n + " item(s)).");
			Flash(L("List emptied", "リストを空にしました"));
		}

		/// <summary>Trigger on an item of the list: in TRASH MODE it is gone for good.</summary>
		private void PressDeleted(DeletedItem it)
		{
			if (it == null) return;
			if (!_trashMode)
			{
				Flash(L("Grip takes it into your hand", "グリップで手に取ります"));
				return;
			}
			if (BeingTaken(it) || !Deleted.Items.Contains(it)) return;
			Deleted.Remove(it);
			StashBoardPlugin.Log.LogInfo("Deleted items: " + it.Item.DisplayName + " (" + it.Item.ItemID + ") was deleted for good in TRASH MODE.");
			Flash(L("Deleted for good: " + NameOf(it.Item), NameOf(it.Item) + " を完全に削除しました"));
		}

		private void SetDeleteAllAsk(bool ask)
		{
			if (!ask) _delAskUntil = -1f;
			if (_delAllButton == null) return;
			_delAllButton.Lit = ask;
			if (_delAllButton.Label != null) _delAllButton.Label.text = ask ? "PRESS AGAIN" : DeleteAllLabel;
		}

		/// <summary>Every frame (the board, before the buttons' hover is cleared): draws the list when it changed; what is pointed at.</summary>
		private void UpdateDeleted()
		{
			if (IsMini || _delRoot == null) return;
			if (_delAskUntil > 0f && Time.unscaledTime > _delAskUntil) SetDeleteAllAsk(false);
			if (!_delRoot.activeInHierarchy) return;
			if (_delTrash != _trashMode)
			{
				_delTrash = _trashMode;
				foreach (DelCell c in _delCells) c.Button.HoverMat = _trashMode ? _matButtonDanger : _matButtonHover;
			}
			if (_delRev != Deleted.Rev || _delJa != Ja || (object)_delPal != (object)_pal || _delUnit != TextUnit()) FillDeleted();
			PointAtCells(_delCells);
		}

		/// <summary>The item of the list that is pointed at (or touched) this frame, for the texts.</summary>
		private void PointAtCells(List<DelCell> cells)
		{
			foreach (DelCell c in cells)
			{
				if (c.Item == null || !c.Button.Hover || !Usable(c.Button)) continue;
				_delPointed = c.Item;
				_delPointedAt = c.Button.LocalPos;
				_delPointedFrame = Time.frameCount;
				break;
			}
		}

		private void FillDeleted()
		{
			_delRev = Deleted.Rev;
			_delJa = Ja;
			_delPal = _pal;
			_delUnit = TextUnit();
			int n = Deleted.Items.Count, pages = DeletedPages();
			_delPage = Mathf.Clamp(_delPage, 0, pages - 1);
			string muted = ColorUtility.ToHtmlStringRGB(_pal.Muted);
			_delCountText.text = n + "<size=44><color=#" + muted + "> / " + Deleted.Max + "</color></size>";
			_delPageText.text = "<size=44><color=#" + muted + ">PAGE</color></size>  " + (_delPage + 1) + " / " + pages;
			_delEmptyText.text = n == 0 ? L("Items you delete are kept here.", "削除したアイテムがここに残ります。") : "";
			for (int i = 0; i < _delCells.Count; i++)
			{
				int k = _delPage * _delCells.Count + i;
				try { FillDeletedCell(_delCells[i], k < n ? Deleted.Items[k] : null); }
				catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Deleted items: one could not be drawn: " + ex.Message); }
			}
		}

		private void FillDeletedCell(DelCell c, DeletedItem it)
		{
			c.Item = it;
			c.Button.Renderer.gameObject.SetActive(it != null);
			c.Button.Label.text = "";
			c.Count.text = "";
			c.Icon.SetActive(false);
			if (it == null) return;
			StashEntry e = it.Item;
			bool busy = BeingTaken(it);
			c.Button.Disabled = busy;
			c.Button.Normal = DeletedMat(e);
			float inner = c.Button.Size.x * 0.90f;
			Sprite sp = SpawnerSprite(e.ItemID);
			if (busy) c.Button.Label.text = L("Loading...", "読み込み中…");
			else if (sp != null && sp.texture != null)
			{
				SpriteQuad(sp, inner, inner, c.IconMesh);
				MaterialPropertyBlock pb = new MaterialPropertyBlock();
				pb.SetTexture("_MainTex", sp.texture);
				c.IconRenderer.SetPropertyBlock(pb);
				c.Icon.SetActive(true);
			}
			else c.Button.Label.text = WrapName(c.Button.Label, NameOf(e), inner, 4);
			int rounds = RoundCount(e);
			if (rounds > 1) c.Count.text = "x" + rounds;
		}

		/// <summary>A dark tile in the color of the item's kind (as the cards on the board).</summary>
		private Material DeletedMat(StashEntry e)
		{
			FVRObject fo = LookupObject(e.ItemID);
			Color line = fo != null ? _pal.ForCategory((int)fo.Category).Line : _pal.Missing.Line; // not there: its mod is missing
			line.a = 1f;
			Color c = Color.Lerp(_pal.Button * 0.55f, line, 0.22f);
			Material m;
			if (!_delMats.TryGetValue(c, out m) || m == null) _delMats[c] = m = MakeMat(Tint(c), QButton);
			return m;
		}

		/// <summary>A name on up to "lines" lines, broken at spaces; what does not fit is cut off.</summary>
		private string WrapName(TextMesh tm, string name, float maxW, int lines)
		{
			float unit = TextUnit();
			List<string> l = new List<string>();
			string cur = "";
			foreach (string word in name.Split(' '))
			{
				string t = cur.Length == 0 ? word : cur + " " + word;
				if (cur.Length > 0 && FitTextToWidth(tm, t, maxW, unit) != t)
				{
					l.Add(cur);
					cur = word;
					if (l.Count == lines) break;
				}
				else cur = t;
			}
			if (l.Count < lines && cur.Length > 0) l.Add(cur);
			for (int i = 0; i < l.Count; i++) l[i] = FitTextToWidth(tm, l[i], maxW, unit);
			return string.Join("\n", l.ToArray());
		}

		/// <summary>World point p touches an item of the list.</summary>
		private bool AtDeleted(Vector3 p)
		{
			if (_closing || _delRoot == null || !_delRoot.activeInHierarchy && !BagListShown) return false;
			BoardButton b = FindTarget(transform.InverseTransformPoint(p), 0.015f * _ui, true);
			return b != null && b.OnGrip != null;
		}

		/// <summary>An item of the list is pointed at (or touched) this frame.</summary>
		private bool PointingAtDeleted()
		{
			return _delPointed != null && _delPointedFrame >= Time.frameCount - 1 && StillListed(_delPointed);
		}

		/// <summary>The texts for the pointed one: top display (title, second line) and nameplate.</summary>
		private void DeletedTexts()
		{
			bool ja = Ja, ready = Loaders.Ready();
			if (_delTextFor == _delPointed && _delTextJa == ja && _delTextTrash == _trashMode && _delTextReady == ready && _delTitle != null) return;
			_delTextFor = _delPointed;
			_delTextJa = ja;
			_delTextTrash = _trashMode;
			_delTextReady = ready;
			StashEntry e = _delPointed.Item;
			List<string> miss = ready ? MissingIn(e) : new List<string>();
			_delMissing = miss.Count > 0;
			string where = _delPointed.BagId != null ? BagWhere(_delPointed) : DeletedWhere(_delPointed);
			_delTitle = HeaderName(e);
			_delSub = _delMissing ? MissingText(e.Id, miss) : where + L(".  Grip: take it.", "。　グリップ：手に取る");
			_delPlate = TooltipName(e) + "\n" + where + (_delMissing ? MissingLines(miss) : "");
			if (!_trashMode || _delPointed.BagId != null) return;
			_delTitle = "TRASH MODE";
			_delSub = L("Pull the trigger to DELETE FOR GOOD:  ", "トリガーで完全に削除：") + NameOf(_delPointed.Item);
			_delPlate = L("DELETE FOR GOOD:  ", "完全に削除：  ") + _delPlate;
		}

		/// <summary>What of an item's data is not installed (for MissingMods).</summary>
		private static List<string> MissingIn(StashEntry e)
		{
			// asked each time the pointer comes to an item: the last answer is kept
			int known = IM.OD != null ? IM.OD.Count : 0;
			if (_missingFor != null && ReferenceEquals(_missingFor, e.VaultJson) && _missingKnown == known) return _missingIn;
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception) { }
			if (vf == null || vf.Objects == null) return new List<string>();
			List<string> absent = AbsentParts(vf);
			ModularParts.AddMissing(vf, absent);
			_missingFor = e.VaultJson;
			_missingKnown = known;
			_missingIn = absent;
			return absent;
		}

		private static string _missingFor;
		private static int _missingKnown;
		private static List<string> _missingIn;

		private static string DeletedWhere(DeletedItem it)
		{
			string at = "";
			if (it.Set > 0)
				at = L("set " + it.Set + " (" + it.SetName + "), page " + it.Page, "セット " + it.Set + "（" + it.SetName + "）の " + it.Page + " ページ目");
			else at = it.Slot == 1 ? L("the BAG slot", "BAG スロット") : L("the AMMO slot", "AMMO のスロット");
			string s;
			switch ((DeletedBy)it.By)
			{
				case DeletedBy.Bin: s = L("Dropped on TRASH", "TRASH に落とした物"); break;
				case DeletedBy.ClearTable: s = L("Deleted by CLEAR TABLE", "CLEAR TABLE で消した物"); break;
				case DeletedBy.Vise: s = L("From the vise: could not be loaded", "バイスにあった物：読み込めませんでした"); break;
				case DeletedBy.Page: s = L("Deleted with its page: ", "ページごと削除：") + at; break;
				default: s = L("Deleted in TRASH MODE: ", "TRASH MODE で削除：") + at; break;
			}
			return string.IsNullOrEmpty(it.When) ? s : s + "   " + it.When;
		}

		// ---------- taking a deleted item back ----------

		private static bool BeingTaken(DeletedItem it)
		{
			return it.TakenBy != null && !it.TakenBy._closing;
		}

		private void TakeDeletedPressed(DeletedItem it, FVRViveHand hand, Vector3 at)
		{
			if (it == null || hand == null || hand.CurrentInteractable != null || BeingTaken(it) || !StillListed(it)) return;
			if (!Loaders.Ready())
			{
				Flash(L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています..."));
				return;
			}
			if (BusyLoading(it.Item, hand)) return;
			it.TakenBy = this;
			Deleted.Rev++; // drawn as loading
			StartCoroutine(TakeDeleted(it, hand, at));
		}

		/// <summary>This board goes away while it loads some: they are free again (what still comes is removed, OnDeletedSpawned).</summary>
		private void DropTaken()
		{
			foreach (DeletedItem it in Deleted.Items)
			{
				if (!ReferenceEquals(it.TakenBy, this)) continue;
				it.TakenBy = null;
				Deleted.Rev++;
			}
			DropTakenFromBag();
		}

		private void TakeDone(DeletedItem it)
		{
			if (it.TakenBy == this) it.TakenBy = null;
			Deleted.Rev++;
		}

		private IEnumerator TakeDeleted(DeletedItem it, FVRViveHand hand, Vector3 at)
		{
			bool modular = LooksModular(it.Item);
			while (SpawnBlocked(it.Item, modular, true)) yield return null; // not next to another modular gun
			SpawnRequest req = StartDeletedSpawn(it, hand, at);
			if (req == null)
			{
				TakeDone(it);
				yield break;
			}
			while (!req.Done)
			{
				yield return null;
				if (req.Done || Time.realtimeSinceStartup - req.Started < SpawnTimeoutSecs) continue;
				req.Abandoned = true; // removed if it still comes
				ReleaseShim(req);
				TakeDone(it);
				StashBoardPlugin.Log.LogWarning(TakeLog(it) + "loading " + it.Item.DisplayName + " timed out; it stays in the list.");
				Flash(L("Could not load " + NameOf(it.Item), NameOf(it.Item) + " を読み込めませんでした"));
				yield break;
			}
		}

		/// <summary>Starts loading it in front of the list; null if it could not be started (it stays in the list).</summary>
		private SpawnRequest StartDeletedSpawn(DeletedItem it, FVRViveHand hand, Vector3 at)
		{
			StashEntry e = it.Item;
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception) { }
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0)
			{
				StashBoardPlugin.Log.LogWarning(TakeLog(it) + "bad data for " + e.DisplayName + "; it stays in the list.");
				Flash(L("Could not load " + NameOf(e), NameOf(e) + " を読み込めませんでした"));
				return null;
			}
			bool pickupOn;
			VaultFlags.Clean(vf, out pickupOn);
			List<string> absent = AbsentParts(vf);
			ModularParts.AddMissing(vf, absent);
			if (absent.Count > 0)
			{
				if (_loggedModMissing.Add("deleted " + e.Id))
					StashBoardPlugin.Log.LogWarning(TakeLog(it) + e.DisplayName + " not loaded, missing mod(s): " + string.Join(", ", MissingMods(absent).ToArray()) + ". It stays in the list.");
				Flash(L("Not loaded: mods are missing", "mod が足りないため、読み込めません")); // which: its nameplate says
				return null;
			}
			SpawnRequest req = new SpawnRequest { Entry = e, Started = Time.realtimeSinceStartup, Modular = LooksModular(e), Owner = this, File = vf, Taking = it, Hand = hand };
			NoteParts(req);
			req.Anchor = new GameObject("StashBoard_TakeBackPoint");
			req.Anchor.transform.position = transform.TransformPoint(at) - transform.forward * 0.12f;
			req.Anchor.transform.rotation = transform.rotation;
			int before = ElementIds(vf).Count;
			req.Shim = SpawnerIdShim.Apply(vf);
			_pendingShims.Add(req.Shim);
			_spawnFiles[vf] = req; // before: the loader may start right away
			string err = null;
			bool ok = false, starting = true;
			try
			{
				ok = VaultSystem.SpawnVaultFile(vf, req.Anchor.transform, true, false, false, out err, Vector3.zero,
					new VaultSystem.ReturnObjectListDelegate(objs =>
					{
						req.Objs = objs ?? new List<FVRPhysicalObject>();
						if (!starting) OnDeletedSpawned(req);
					}), false, -1);
			}
			catch (Exception ex)
			{
				err = ex.Message;
				StashBoardPlugin.Log.LogError(TakeLog(it) + "the game's loader could not start " + e.DisplayName + " (" + e.ItemID + "):\n" + ex); // with its stack, always
			}
			starting = false;
			// the game's loader removes parts it cannot spawn from the file it was given: compare
			if (ElementIds(vf).Count < before) req.Lossy = true;
			if (!ok)
			{
				req.Done = true;
				_spawnFiles.Remove(vf);
				ReleaseShim(req);
				if (req.Anchor != null) Destroy(req.Anchor);
				DestroyAll(req.Objs);
				StashBoardPlugin.Log.LogWarning(TakeLog(it) + "could not load " + e.DisplayName + " (" + e.ItemID + "): " + err + ". It stays in the list.");
				Flash(L("Could not load " + NameOf(e), NameOf(e) + " を読み込めませんでした"));
				return null;
			}
			if (req.Objs != null) OnDeletedSpawned(req); // it came at once
			else if (!req.Done) _inFlight.Add(req);
			return req;
		}

		/// <summary>It is there: into the hand, and out of the list. If it cannot be handed over whole, it is removed again and stays in the list.</summary>
		private void OnDeletedSpawned(SpawnRequest req)
		{
			req.Done = true;
			_inFlight.Remove(req);
			if (req.File != null) _spawnFiles.Remove(req.File);
			LogMountFixes(req);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			DeletedItem it = req.Taking;
			StashEntry e = req.Entry;
			List<FVRPhysicalObject> objs = req.Objs;
			if (this == null)
			{
				// the board is gone: it is still in the list
				if (req.Shim != null) SpawnerIdShim.Revert(req.Shim);
				DestroyAll(objs);
				return;
			}
			ReleaseShim(req);
			if (_closing || req.Abandoned)
			{
				DestroyAll(objs);
				return;
			}
			TakeDone(it);
			FVRPhysicalObject root = null;
			foreach (FVRPhysicalObject o in objs)
				if (o != null && root == null && o.ObjectWrapper != null && o.ObjectWrapper.ItemID == e.ItemID) root = o;
			if (root == null && objs.Count > 0) root = objs[0];
			FVRViveHand hand = req.Hand;
			string stays = it.BagId != null ? L("in the bag", "バッグに") : L("in DELETED", "DELETED に");
			string no = root == null ? L("Could not load " + NameOf(e), NameOf(e) + " を読み込めませんでした")
				: req.Lossy ? L("Some parts could not be loaded; it stays " + stays, "読み込めない部品があるため、" + stays + "残しました")
				: hand == null || hand.CurrentInteractable != null ? L("Your hand is full; it stays " + stays, "手がふさがっているため、" + stays + "残しました")
				: !StillListed(it) ? L("It is no longer " + stays, stays + "はもうありません") : null;
			if (no != null)
			{
				StashBoardPlugin.Log.LogInfo(TakeLog(it) + e.DisplayName + " was not handed over (" + (root == null ? "nothing was loaded" : req.Lossy ? "parts missing" : "hand not free, or no longer in the list") + ").");
				DestroyAll(objs);
				Flash(no);
				return;
			}
			bool bag = StoredObjectCount(e) > 1;
			HashSet<FVRPhysicalObject> inside = new HashSet<FVRPhysicalObject>(ContentsOf(root));
			List<FVRPhysicalObject> extras = new List<FVRPhysicalObject>();
			foreach (FVRPhysicalObject o in objs)
				if (o != null && o != root && !o.transform.IsChildOf(root.transform) && !inside.Contains(o)) extras.Add(o);
			if (!bag) foreach (FVRPhysicalObject o in extras) Destroy(o.gameObject);
			List<string> missing = bag ? new List<string>() : MissingAfterSpawn(root, e);
			List<string> rest = null;
			try
			{
				ItemState.RestoreParts(root, e.Parts);
				FVRFireArmRound round = root as FVRFireArmRound;
				if (round != null && e.Proxies != null && e.Proxies.Count > 0)
				{
					// a palmful (Smart Ammo Palming: what the other hand's magazine takes); more than that stays in the list
					int palm = Mathf.Min(e.Proxies.Count, Mathf.Max(0, ItemState.PalmCount(round, hand, ItemState.StackMax(round)) - 1));
					if (e.Proxies.Count > palm) rest = e.Proxies.GetRange(palm, e.Proxies.Count - palm);
					ItemState.RestoreProxies(round, e.Proxies.GetRange(0, palm));
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning(TakeLog(it) + e.DisplayName + ": " + ex.Message); }
			if (missing.Count > 0)
				Flash(L("Some parts are missing; it also stays " + stays, "欠けた部品があるため、" + stays + "も残しました"));
			else if (it.BagId != null) TakenFromBag(it, rest != null ? RestOfStack(e, rest) : null);
			else if (rest != null) Deleted.Replace(it, RestOfStack(e, rest));
			else Deleted.Remove(it);
			try { hand.RetrieveObject(root); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Could not put " + e.DisplayName + " into the hand: " + ex); }
			StashBoardPlugin.Log.LogInfo(TakeLog(it) + "took " + e.DisplayName + " (" + e.ItemID + ") in " + (Time.realtimeSinceStartup - req.Started).ToString("0.00", CultureInfo.InvariantCulture) + " s"
				+ (missing.Count > 0 ? ", parts missing: it also stays" : rest != null ? ", " + rest.Count + " round(s) stay" : "") + "; " + (it.BagId != null ? Bags.CountOf(Bags.Find(it.BagId)) + " item(s) left in the bag." : Deleted.Items.Count + " / " + Deleted.Max + " kept."));
			if (bag) StartCoroutine(SettleContents(e, root, extras));
			StartCoroutine(AfterTake(e, root, missing.Count == 0 && !bag));
		}

		/// <summary>What is left of a stack: its first round's kind may be another one.</summary>
		private StashEntry RestOfStack(StashEntry e, List<string> rest)
		{
			StashEntry r = e.Copy();
			r.Id = Guid.NewGuid().ToString("N");
			r.Proxies = rest.GetRange(1, rest.Count - 1);
			int bar = rest[0].LastIndexOf('|');
			string id = bar > 0 ? rest[0].Substring(0, bar) : null;
			FVRObject fo;
			if (id == null || id == e.ItemID || !IM.OD.TryGetValue(id, out fo) || fo == null) return r;
			FVRFireArmRound loose = null;
			try
			{
				loose = ItemState.SpawnLoose(fo, transform.position - transform.forward * 0.12f, transform.rotation);
				StashEntry first = loose != null ? ScanToEntry(loose, 0) : null;
				if (first != null)
				{
					r.ItemID = first.ItemID;
					r.DisplayName = first.DisplayName;
					r.VaultJson = first.VaultJson;
					r.Parts = first.Parts;
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("The rest of a stack keeps its old kind: " + ex.Message); }
			finally { if (loose != null) Destroy(loose.gameObject); }
			return r;
		}

		/// <summary>Right after it came into the hand: moving parts whose scripts start late, and parts the item added by itself (as for items on the board).</summary>
		private IEnumerator AfterTake(StashEntry e, FVRPhysicalObject root, bool whole)
		{
			yield return null;
			yield return null;
			bool parts = ItemState.ApplicableParts(e.Parts) > 0;
			if (root != null && parts) ItemState.RestoreParts(root, e.Parts, true);
			float t = 0f;
			while (t < 0.25f) { t += Time.unscaledDeltaTime; yield return null; }
			if (root != null && parts) ItemState.RestoreParts(root, e.Parts, true);
			if (!whole) yield break;
			foreach (float wait in new[] { 0.15f, 0.7f })
			{
				t = 0f;
				while (t < wait) { t += Time.unscaledDeltaTime; yield return null; }
				if (root != null) RemoveDoubledParts(e, root);
			}
		}
	}
}
