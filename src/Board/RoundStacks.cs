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
	/// Loose rounds on the grid: a slot holds a stack of rounds of one caliber (H3VR: as many as can be palmed; EFT LIKE: per
	/// caliber, AmmoStacks.cs), possibly of several kinds. Adding rounds to stacks, taking one or a handful, and the ammo tab.
	/// </summary>
	public partial class Board
	{
		// ---------- how many rounds a slot holds ----------

		/// <summary>How many rounds a slot holds: H3VR = as many as can be palmed, EFT like = per caliber (AmmoStacks), 1 if they take more than one cell.</summary>
		private int SlotMaxRounds(FVRFireArmRound r)
		{
			return MaxRoundsPerSlot(r, Group);
		}

		private int MaxRoundsPerSlot(FVRFireArmRound r, StashGroup g)
		{
			if (g.AmmoMode == 2) return AmmoStacks.MaxPerSlot;
			if (g.AmmoMode != 1) return Mathf.Min(AmmoStacks.MaxPerSlot, ItemState.StackMax(r));
			Displayed d;
			float real = 1f; // how much smaller than real the round is shown (to measure calibers not in the list)
			if (r != null && _displayedByObj.TryGetValue(r, out d) && d.OrigScale.x > 1e-4f) real = r.transform.lossyScale.x / d.OrigScale.x;
			else if (r != null) real = r.transform.lossyScale.x;
			int n = Mathf.Min(AmmoStacks.MaxPerSlot, AmmoStacks.For(r, real, r != null ? RoundName(r.RoundType) : null));
			return n > 1 && OverOneCell(r) ? 1 : n;
		}

		private static readonly Dictionary<int, bool> _overOneCell = new Dictionary<int, bool>(); // by caliber

		/// <summary>One of these rounds takes more than one cell (at its real size; the same on every board).</summary>
		private bool OverOneCell(FVRFireArmRound r)
		{
			bool over;
			if (_overOneCell.TryGetValue((int)r.RoundType, out over)) return over;
			float real = 1f; // how much smaller than real it is shown
			foreach (Board b in All)
			{
				Displayed d;
				if (b == null || !b._displayedByObj.TryGetValue(r, out d) || d.OrigScale.x <= 1e-4f) continue;
				real = r.transform.lossyScale.x / d.OrigScale.x;
				break;
			}
			Vector3 sz = SizeBounds(r, ComputeLocalBounds(r.transform)).size;
			if (sz == Vector3.one * 0.1f) return false; // nothing of it visible now, so not measured: ask again later
			sz /= Mathf.Max(0.01f, real);
			float a = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)), c = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
			int w, h;
			string src;
			StashBoardPlugin.Sizes.GetFootprint(r.ObjectWrapper, a, sz.x + sz.y + sz.z - a - c, c, true, 0, false, _cs, _edge, out w, out h, out src);
			over = w * h > 1;
			_overOneCell[(int)r.RoundType] = over;
			if (over) StashBoardPlugin.Detail("Ammo: " + r.RoundType + " (" + src + ") takes " + w + "x" + h + " cells, so it is not stacked with EFT like.");
			return over;
		}

		/// <summary>Rounds stored in a slot (the round itself + the rest), from the data (the shown stack may show fewer).</summary>
		private static int DataCount(StashEntry e)
		{
			return 1 + (e.Proxies != null ? e.Proxies.Count : 0);
		}

		private int SlotFree(StashEntry e, FVRFireArmRound r)
		{
			return SlotMaxRounds(r) - DataCount(e);
		}

		/// <summary>The rounds actually shown with a stored round: no more than can be palmed (the rest is only in the data).</summary>
		private static List<string> ShownProxies(FVRPhysicalObject o, List<string> all)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || all == null) return all;
			int cap = ShownProxyCap(r);
			return all.Count <= cap ? all : all.GetRange(0, cap);
		}

		// Rounds of a stack shown on its card (the rest is in the data; the count shows all): 5, big ones (40 mm grenades,
		// 25 mm and up) 3 so they stay on their card
		private const int ShownRoundsMax = 5, ShownBigRoundsMax = 3;
		private const float BigRoundMm = 24f;

		private static int ShownProxyCap(FVRFireArmRound r)
		{
			int shown = AmmoStacks.DiameterMm(r) >= BigRoundMm ? ShownBigRoundsMax : ShownRoundsMax;
			return Mathf.Max(0, Mathf.Min(ItemState.StackMax(r), shown) - 1);
		}

		// ---------- adding rounds to a stack ----------

		private bool CanMergeInto(StashEntry t, FVRFireArmRound tr, FVRFireArmRound held, out string reason)
		{
			reason = null;
			if (t == null || tr == null || held == null || tr == held) return false;
			if (tr.RoundType != held.RoundType) return false;
			if (SlotMaxRounds(tr) <= 1) { reason = L("These rounds cannot be stacked", "この弾はまとめられません"); return false; }
			if (tr.IsSpent || held.IsSpent) { reason = L("Spent rounds are not stacked", "撃ち終わった弾はまとめません"); return false; }
			if (SlotFree(t, tr) <= 0) { reason = L("Stack is full (", "このマスは満杯です（") + DataCount(t) + "/" + SlotMaxRounds(tr) + L(")", "）"); return false; }
			return true;
		}

		/// <summary>One round more in a stored stack: always in the data, shown too while the shown stack has room.</summary>
		private void AddRoundToEntry(StashEntry e, FVRFireArmRound shown, FireArmRoundClass cls, FVRObject fo)
		{
			if (e.Proxies == null) e.Proxies = new List<string>();
			e.Proxies.Add(fo.ItemID + "|" + ((int)cls).ToString(System.Globalization.CultureInfo.InvariantCulture));
			if (shown != null && (shown.ProxyRounds == null || shown.ProxyRounds.Count < ShownProxyCap(shown)))
			{
				shown.AddProxy(cls, fo);
				Displayed sd;
				ItemState.FixProxyScale(shown, _displayedByObj.TryGetValue(shown, out sd) ? sd.OrigScale : shown.transform.localScale);
			}
		}

		/// <summary>Green frame on the stack the held round will be added to (no item copy).</summary>
		private void ShowMergeGhost(HandState hs, StashEntry t)
		{
			hs.Visible = true;
			hs.Valid = true;
			if (!hs.GhostRoot.activeSelf) hs.GhostRoot.SetActive(true);
			if (hs.GhostMeshRoot != null) hs.GhostMeshRoot.SetActive(false);
			Vector2 c = FootprintCenter(t.X, t.Y, t.W, t.H);
			hs.GhostRect.transform.localPosition = new Vector3(c.x, c.y, -0.003f);
			if (hs.RectW != t.W || hs.RectH != t.H || !hs.RectValid)
			{
				hs.RectW = t.W;
				hs.RectH = t.H;
				hs.RectValid = true;
				Color line = new Color(0.85f, 1f, 0.9f, 0.95f);
				Color fill = new Color(0.3f, 1f, 0.45f, 0.18f);
				List<Vector3> v = new List<Vector3>();
				List<Color> cl = new List<Color>();
				List<int> tr = new List<int>();
				AddRoundRect(v, cl, tr, Vector2.zero, t.W * _cs - _cs * 0.06f, t.H * _cs - _cs * 0.06f, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.035f, 0.006f), line);
				ApplyMesh(hs.GhostRectMesh, v, cl, tr);
			}
		}

		/// <summary>Add the round (stack) let go over a stored stack of the same caliber.</summary>
		private void MergeInto(FVRPhysicalObject o, StashEntry t)
		{
			Displayed td;
			FVRFireArmRound held = o as FVRFireArmRound;
			if (held == null || !Page.Entries.Contains(t)) return;
			if (_away.Contains(t.Id)) BringHere(t); // the stack is on another board
			if (!_displayed.TryGetValue(t.Id, out td)) return;
			FVRFireArmRound tr = td.Obj as FVRFireArmRound;
			string why;
			if (tr == null || !CanMergeInto(t, tr, held, out why)) return;
			int offered = ItemState.StackCount(held);
			int moved = 0;
			try
			{
				// Fill the slot up to its limit (data); whatever does not fit falls out in front of the stack
				Vector3 spill = transform.TransformPoint(new Vector3(FootprintCenter(t.X, t.Y, t.W, t.H).x, FootprintCenter(t.X, t.Y, t.W, t.H).y, -0.12f / _scale));
				List<KeyValuePair<FireArmRoundClass, FVRObject>> all = new List<KeyValuePair<FireArmRoundClass, FVRObject>>();
				all.Add(new KeyValuePair<FireArmRoundClass, FVRObject>(held.RoundClass, held.ObjectWrapper));
				if (held.ProxyRounds != null)
					foreach (FVRFireArmRound.ProxyRound p in held.ProxyRounds)
						if (p != null && p.ObjectWrapper != null) all.Add(new KeyValuePair<FireArmRoundClass, FVRObject>(p.Class, p.ObjectWrapper));
				int free = SlotFree(t, tr);
				foreach (KeyValuePair<FireArmRoundClass, FVRObject> kv in all)
				{
					if (moved < free && kv.Value != null)
					{
						AddRoundToEntry(t, tr, kv.Key, kv.Value);
						moved++;
					}
					else ItemState.SpawnLoose(kv.Value, spill + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
				}
				ItemState.LayProxies(tr, td.OrigScale); // shown shrunk / grown: spaced as at full size
				Destroy(held.gameObject);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Could not add the rounds to the stack: " + ex);
				return;
			}
			SaveSoon();
			RefreshCountText(t);
			StartCoroutine(RefitLater(td, 0.1f, false));
			Flash(NameOf(t) + ":  " + DataCount(t) + (moved < offered ? "  " + L("(" + (offered - moved) + " over)", "（" + (offered - moved) + " 発あふれ）") : ""));
		}

		/// <summary>Called by the round patch when a round is let go: keep a palmed stack together if it goes onto the board.</summary>
		public bool KeepStackOnRelease(FVRFireArmRound r)
		{
			if (_closing || _modal != ModalKind.None || r == null) return false;
			foreach (HandState hs in _hands)
				if (hs.GhostFor == r && (hs.OverBin || hs.OverAmmo || hs.MergeTarget != null || (hs.Visible && hs.Valid))) return true;
			return false;
		}

		/// <summary>B / Y (streamlined controllers) or touchpad up (others): the game's "take one round out" press.</summary>
		private static bool OneRoundPress(FVRViveHand hand)
		{
			return hand.IsInStreamlinedMode
				? hand.Input.BYButtonDown
				: hand.Input.TouchpadDown && hand.Input.TouchpadAxes.magnitude > 0.1f && Vector2.Angle(hand.Input.TouchpadAxes, Vector2.up) < 45f;
		}

		/// <summary>
		/// Where one round goes: the slot under the hand. A stack of the same rounds with room -> target;
		/// an empty cell -> new stack there (target null, ok true); anything else (full, other item) -> not here (ok false).
		/// </summary>
		private bool RoundSlot(Vector3 lp, FireArmRoundType type, out FVRFireArmRound target, out int cx, out int cy)
		{
			target = null;
			CellAt(lp, out cx, out cy);
			StashEntry under = EntryAtCell(cx, cy);
			if (under == null) return true;
			Displayed d;
			if (!ShownHereOrThere(under, out d)) return false;
			FVRFireArmRound r = d.Obj as FVRFireArmRound;
			if (r == null || r.RoundType != type || r.IsSpent || SlotFree(under, r) <= 0) return false;
			if (!_displayed.ContainsKey(under.Id) && !BringHere(under)) return false; // from another board
			target = r;
			return true;
		}

		/// <summary>One more round onto a stored stack.</summary>
		private void AddToStack(FVRFireArmRound target, FireArmRoundClass cls, FVRObject fo)
		{
			Displayed d;
			if (!_displayedByObj.TryGetValue(target, out d)) return;
			AddRoundToEntry(d.Entry, target, cls, fo);
			ItemState.LayProxies(target, d.OrigScale); // shown shrunk / grown: spaced as at full size
			SaveSoon();
			RefreshCountText(d.Entry);
			MarkDirty();
			StartCoroutine(RefitLater(d, 0.1f, false));
		}

		/// <summary>Store a loose round as a new stack in cell (cx, cy). False if it could not be stored (the round is left as it is).</summary>
		private bool StoreRoundAt(FVRFireArmRound round, int cx, int cy, Quaternion? keepRot = null)
		{
			HandState tmp = new HandState();
			Bounds full = ComputeLocalBounds(round.transform);
			tmp.SizeBounds = full;
			// as the stack it came from lay (the rest of a stack), else lying down, pointing right
			tmp.LocalRot = keepRot.HasValue ? keepRot.Value : OrientForBoard(Quaternion.LookRotation(Vector3.right, Vector3.up), full, null, false);
			int w, h;
			string src;
			Footprint(round, full, tmp.LocalRot, out w, out h, out src, out tmp.LongCm, out tmp.ShortCm, out tmp.DepthM);
			tmp.SizeSource = src;
			cx = Mathf.Clamp(cx, 0, Mathf.Max(0, _cols - w));
			cy = Mathf.Clamp(cy, 0, Mathf.Max(0, _rows - h));
			if (!IsFree(cx, cy, w, h)) return false;
			tmp.X = cx; tmp.Y = cy; tmp.W = w; tmp.H = h;
			TryPlace(round, tmp);
			return _displayedByObj.ContainsKey(round);
		}

		/// <summary>
		/// Magazine / clip / speedloader patch: B / Y over the grid moves the top round into the slot under the hand (a stack of the
		/// same rounds, or a new stack in an empty cell); full stack / other item there: false, so the game ejects the round as usual
		/// (it falls). In front of the AMMO tab it goes into the tab's set; without room there it stays in. M134 boxes give no rounds.
		/// </summary>
		public bool TryUnloadRound(FVRPhysicalObject mag, FVRViveHand hand)
		{
			if (_closing || !_rules.RoundButtons || _modal != ModalKind.None || mag == null || hand == null) return false;
			if (!OneRoundPress(hand) || hand.CurrentInteractable != mag) return false;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			bool ammo = HandAtAmmo(lp);
			if (!ammo && !OverGrid(lp)) return false;
			FireArmRoundType type;
			FireArmRoundClass cls;
			FVRObject fo;
			if (mag is MinigunBox) return true; // nothing happens (the game's own eject fails on it)
			if (!CanBeEmptied(mag) || !TopRound(mag, out type, out cls, out fo)) return false;
			if (ammo)
			{
				if (StoreOne(fo, cls)) RemoveTop(mag);
				return true;
			}
			if (_loading) { Flash(L("Page is loading...", "ページを読み込み中です...")); return true; }
			FVRFireArmRound target;
			int cx, cy;
			if (!RoundSlot(lp, type, out target, out cx, out cy)) return false;
			if (target != null)
			{
				RemoveTop(mag);
				AddToStack(target, cls, fo);
				return true;
			}
			FVRFireArmRound round = ItemState.SpawnLoose(fo, HandPoint(hand) - transform.forward * 0.05f, transform.rotation);
			if (round == null) return false;
			if (!StoreRoundAt(round, cx, cy)) { Destroy(round.gameObject); return false; }
			RemoveTop(mag);
			return true;
		}

		/// <summary>
		/// Round patch: B / Y with rounds in the hand over the grid puts one round into the slot under the hand
		/// (the last one too), in front of the AMMO tab into its set. 0 = not handled (the game's own action runs), 1 = handled, 2 = handled and the round left the hand.
		/// </summary>
		public int TryInsertHeldRound(FVRFireArmRound held, FVRViveHand hand)
		{
			if (_closing || !_rules.RoundButtons || _modal != ModalKind.None || held == null || hand == null) return 0;
			if (!OneRoundPress(hand) || hand.CurrentInteractable != held) return 0;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			bool ammo = !held.IsSpent && HandAtAmmo(lp);
			if (ammo && held.ProxyRounds != null && held.ProxyRounds.Count > 0)
			{
				FVRFireArmRound.ProxyRound p = held.ProxyRounds[held.ProxyRounds.Count - 1];
				FireArmRoundClass c;
				FVRObject f;
				if (p != null && StoreOne(p.ObjectWrapper, p.Class)) ItemState.TakeProxy(held, out c, out f);
				return 1;
			}
			if (ammo)
			{
				if (!StoreOne(held.ObjectWrapper, held.RoundClass)) return 1; // it stays in the hand
				ForgetHeld(hand);
				held.ForceBreakInteraction();
				Destroy(held.gameObject);
				return 2;
			}
			if (!OverGrid(lp)) return 0;
			if (_loading) { Flash(L("Page is loading...", "ページを読み込み中です...")); return 1; }
			if (held.IsSpent) return 0;
			FVRFireArmRound target;
			int cx, cy;
			if (!RoundSlot(lp, held.RoundType, out target, out cx, out cy)) return 0;
			bool last = held.ProxyRounds == null || held.ProxyRounds.Count == 0;
			if (!last)
			{
				FireArmRoundClass cls;
				FVRObject fo;
				if (target != null)
				{
					if (!ItemState.TakeProxy(held, out cls, out fo)) return 0;
					AddToStack(target, cls, fo);
					return 1;
				}
				FVRFireArmRound.ProxyRound p = held.ProxyRounds[held.ProxyRounds.Count - 1];
				FVRFireArmRound round = ItemState.SpawnLoose(p.ObjectWrapper, HandPoint(hand) - transform.forward * 0.05f, transform.rotation);
				if (round == null) return 0;
				if (!StoreRoundAt(round, cx, cy)) { Destroy(round.gameObject); return 0; }
				ItemState.TakeProxy(held, out cls, out fo);
				return 1;
			}
			ForgetHeld(hand); // the last round: it leaves the hand itself
			if (target != null)
			{
				FireArmRoundClass cls = held.RoundClass;
				FVRObject fo = held.ObjectWrapper;
				held.ForceBreakInteraction();
				AddToStack(target, cls, fo);
				Destroy(held.gameObject);
				return 2;
			}
			held.ForceBreakInteraction();
			StoreRoundAt(held, cx, cy); // if it cannot be stored it simply drops, like letting go
			return 2;
		}

		// ---------- the rest of a taken stack ----------

		// Rounds left in a slot when a bigger stack than can be palmed was taken out (put back right after the detach)
		private class Remainder { public StashPage Page; public StashEntry From; public List<string> Rounds; }
		private readonly List<Remainder> _remainders = new List<Remainder>();

		/// <summary>Put the rest of a taken stack back into its slot: a fresh round of the first class, the others in its data.</summary>
		private void ProcessRemainders()
		{
			if (_remainders.Count == 0) return;
			List<Remainder> list = new List<Remainder>(_remainders);
			_remainders.Clear();
			foreach (Remainder r in list)
			{
				if (r.Rounds == null || r.Rounds.Count == 0) continue;
				StashEntry f = r.From;
				bool placed = false;
				if (r.Page == Page && !_loading)
				{
					string first = r.Rounds[0];
					int bar = first.LastIndexOf('|');
					FVRObject fo;
					if (bar > 0 && IM.OD.TryGetValue(first.Substring(0, bar), out fo) && fo != null)
					{
						FVRFireArmRound round = ItemState.SpawnLoose(fo, transform.TransformPoint(new Vector3(FootprintCenter(f.X, f.Y, f.W, f.H).x, FootprintCenter(f.X, f.Y, f.W, f.H).y, -0.05f / _scale)), transform.rotation);
						// the rest stays as the stack lay; if it does not fit that way, lying down as a new stack would
						if (round != null && (StoreRoundAt(round, f.X, f.Y, f.LocalRot) || StoreRoundAt(round, f.X, f.Y)))
						{
							Displayed nd;
							if (_displayedByObj.TryGetValue(round, out nd))
							{
								nd.Entry.Proxies = r.Rounds.GetRange(1, r.Rounds.Count - 1);
								ItemState.RestoreProxies(round, ShownProxies(round, nd.Entry.Proxies));
								ItemState.LayProxies(round, nd.OrigScale); // added while shown (shrunk / grown)
								SaveSoon();
								RefreshCountText(nd.Entry);
								placed = true;
							}
						}
						else if (round != null) Destroy(round.gameObject);
					}
				}
				if (placed) continue;
				// Could not show it right now: keep it as data, and load it
				StashEntry e = new StashEntry
				{
					Id = Guid.NewGuid().ToString("N"), X = f.X, Y = f.Y, W = f.W, H = f.H, LocalRot = f.LocalRot,
					ItemID = f.ItemID, DisplayName = f.DisplayName, VaultJson = f.VaultJson, Caliber = f.Caliber,
					LongCm = f.LongCm, ShortCm = f.ShortCm, Proxies = r.Rounds.GetRange(1, r.Rounds.Count - 1)
				};
				r.Page.Entries.Add(e);
				SaveSoon();
				StashBoardPlugin.Log.LogWarning("The rest of a stack (" + r.Rounds.Count + " rounds) was kept as data; it is loaded from there.");
				if (r.Page == _pageRef) _syncDue = true; // has no card yet: loaded (SyncShared)
			}
		}

		// ---------- several kinds in one stack ----------

		private const string CountGap = "   "; // between a round's name and its count: "9x19mm FMJ   x17"

		/// <summary>The kinds of rounds in a stored stack, in the order they come out (name, how many). Empty for anything else.</summary>
		private static List<KeyValuePair<string, int>> RoundKinds(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = new List<KeyValuePair<string, int>>();
			if (e == null || RoundCount(e) <= 0) return kinds;
			List<string> order = new List<string>();
			Dictionary<string, int> counts = new Dictionary<string, int>();
			string root = e.ItemID ?? "";
			order.Add(root);
			counts[root] = 1;
			if (e.Proxies != null)
				foreach (string p in e.Proxies)
				{
					if (string.IsNullOrEmpty(p)) continue;
					int bar = p.LastIndexOf('|');
					string id = bar > 0 ? p.Substring(0, bar) : p;
					int n;
					if (counts.TryGetValue(id, out n)) counts[id] = n + 1;
					else { counts[id] = 1; order.Add(id); }
				}
			foreach (string id in order)
			{
				string name;
				if (id == root) name = NameOf(e);
				else
				{
					FVRObject fo = LookupObject(id);
					name = fo != null && !string.IsNullOrEmpty(fo.DisplayName) ? WithCaliberDot(fo.DisplayName, e.Caliber) : id;
				}
				kinds.Add(new KeyValuePair<string, int>(name, counts[id]));
			}
			return kinds;
		}

		/// <summary>The name on the card: a stack of several kinds says so on a second line ("and 2 others"); no counts.</summary>
		private static string CardName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count <= 1) return NameOf(e);
			int more = kinds.Count - 1;
			return NameOf(e) + "\nand " + more + (more == 1 ? " other" : " others");
		}

		/// <summary>The pointer's name window: a stack one line per kind with its count ("9x19mm FMJ   x17"); one round alone, or anything else, its name.</summary>
		private static string TooltipName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count == 0 || (kinds.Count == 1 && kinds[0].Value <= 1)) return NameOf(e);
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			foreach (KeyValuePair<string, int> kv in kinds)
			{
				if (sb.Length > 0) sb.Append('\n');
				sb.Append(kv.Key).Append(CountGap).Append('x').Append(kv.Value);
			}
			return sb.ToString();
		}

		/// <summary>The name in the top display: a stack of several kinds as "A x17, B x5" (as many as fit), one kind with its count.</summary>
		private string HeaderName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count == 0) return NameOf(e);
			if (kinds.Count == 1) return kinds[0].Value > 1 ? kinds[0].Key + CountGap + "x" + kinds[0].Value : kinds[0].Key;
			float k = _headTitle.characterSize * TextUnit();
			string t = "";
			int shown = 0;
			for (int i = 0; i < kinds.Count; i++)
			{
				string add = (i > 0 ? ", " : "") + kinds[i].Key + " x" + kinds[i].Value;
				int left = kinds.Count - i - 1;
				string more = left > 0 ? "  (+" + left + " more)" : "";
				float w = InkWidth(_headTitle, t + add + more);
				if (i > 0 && (w < 0f ? (t + add + more).Length > 60 : w * k > _headTextW)) break;
				t += add;
				shown++;
			}
			if (shown < kinds.Count) t += "  (+" + (kinds.Count - shown) + " more)";
			return t;
		}

		/// <summary>Item names that lost the caliber's decimal point get it back: "46x30mm FMJ" with caliber 4.6x30mm -> "4.6x30mm FMJ".</summary>
		private static string WithCaliberDot(string name, string cal)
		{
			if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(cal) || cal.IndexOf('.') < 0) return name;
			if (name.IndexOf(cal, StringComparison.OrdinalIgnoreCase) >= 0) return name;
			string bare = cal.Replace(".", "").Trim();
			if (bare.Length < 4) return name;
			int i = name.IndexOf(bare, StringComparison.OrdinalIgnoreCase);
			if (i < 0) return name;
			int end = i + bare.Length;
			bool whole = (i == 0 || !char.IsLetterOrDigit(name[i - 1])) && (end >= name.Length || !char.IsLetterOrDigit(name[end]));
			return whole ? name.Substring(0, i) + cal.Trim() + name.Substring(end) : name;
		}

		/// <summary>Number of rounds for a stored round (stack), else 0.</summary>
		private static int RoundCount(StashEntry e)
		{
			int extra = e.Proxies != null ? e.Proxies.Count : 0;
			if (extra > 0) return extra + 1;
			FVRObject fo = LookupObject(e.ItemID);
			return fo != null && fo.Category == FVRObject.ObjectCategory.Cartridge ? 1 : 0;
		}

		// ---------- OPTIONS: ammo tab ----------

		private void BuildAmmoTab(float w, float top)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			RowLabel("Rounds per cell", lx, y, (-0.07f - 0.095f - 0.012f - OptBtnH * 0.31f) * u);
			int mode = Mathf.Clamp(OptSet.AmmoMode, 0, 2);
			string[] names = { "H3VR", "EFT LIKE", "ALL " + AmmoStacks.MaxPerSlot };
			float bw = 0.19f * u;
			for (int k = 0; k < 3; k++)
			{
				int mk = k;
				BoardButton b = DialogButton(names[k], new Vector3((-0.07f + 0.205f * k) * u, y, -0.003f), new Vector2(bw, OptBtnH * u), () => SetAmmoMode(mk), false);
				b.Lit = mode == k;
			}
			_optMsg.text = L("This set only.", "このセットだけの設定です。");
		}

		private void SetAmmoMode(int mode)
		{
			OptSet.AmmoMode = mode;
			SaveSoon();
			if (OptSet == Group)
				foreach (Displayed d in _displayed.Values) if (d.Obj is FVRFireArmRound) RefreshCountText(d.Entry); // stackable or not may change
			ShowOptions(3);
		}
	}
}
