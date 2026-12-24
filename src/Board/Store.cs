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
	/// Storing and taking: an item let go over the grid is scanned (as the game's vault does) and stored; taking it removes it
	/// from the data. A shown item is read again when it may have changed on the board.
	/// </summary>
	public partial class Board
	{
		// ---------- storing ----------

		private void TryPlace(FVRPhysicalObject o, HandState hs)
		{
			if (IsShownAnywhere(o)) return;
			if (_loading) return;
			string why;
			if (CheckStorable(o, out why) != null) return;
			if (!IsFree(hs.X, hs.Y, hs.W, hs.H)) return;
			if (RefusesAt(o, hs.X, hs.Y) != null) return; // the page's rules, or a bag's pouch slot's
			if (o.transform.parent != null) return;
			TouchWindow();

			// A palmed stack bigger than a slot takes (e.g. 4 grenades where 1 fits): the rest falls out in front of the slot
			FVRFireArmRound heldRounds = o as FVRFireArmRound;
			if (heldRounds != null && heldRounds.ProxyRounds != null && heldRounds.ProxyRounds.Count > 0)
			{
				int max = Mathf.Max(1, SlotMaxRounds(heldRounds));
				int count = 1 + heldRounds.ProxyRounds.Count;
				if (count > max)
				{
					Vector2 fc = FootprintCenter(hs.X, hs.Y, hs.W, hs.H);
					Vector3 spill = transform.TransformPoint(new Vector3(fc.x, fc.y, -0.12f / _scale));
					for (int i = heldRounds.ProxyRounds.Count - 1; i >= max - 1; i--)
					{
						FVRFireArmRound.ProxyRound p = heldRounds.ProxyRounds[i];
						if (p != null) ItemState.SpawnLoose(ItemState.ObjectOf(heldRounds, p), spill + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
					}
					ItemState.TrimProxies(heldRounds, max - 1);
					Flash(NameOf(heldRounds) + ":  " + max + "  " + FellOut(count - max));
				}
			}

			System.Diagnostics.Stopwatch storeWatch = System.Diagnostics.Stopwatch.StartNew();
			VaultFile vf = new VaultFile();
			bool ok = false;
			try { ok = ScanItem(vf, o); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Scan failed: " + ex); }
			if (!ok || vf.Objects == null || vf.Objects.Count < 1)
			{
				StashBoardPlugin.Log.LogWarning("Could not store " + o.name + " (scan failed).");
				return;
			}

			StashEntry e = new StashEntry
			{
				Id = Guid.NewGuid().ToString("N"),
				X = hs.X, Y = hs.Y, W = hs.W, H = hs.H,
				LocalRot = hs.LocalRot,
				ItemID = o.ObjectWrapper.ItemID,
				DisplayName = o.ObjectWrapper.DisplayName,
				VaultJson = JsonUtility.ToJson(vf),
				Caliber = CaliberOf(o),
				LongCm = hs.LongCm,
				SizeRev = SizeRules.RevisionFor(o.ObjectWrapper.ItemID),
				ShortCm = hs.ShortCm,
				Parts = ItemState.CaptureParts(o),
				Proxies = ItemState.CaptureProxies(o)
			};
			ItemState.LogScripts(o, e.Parts.Count);
			{
				List<string> ids = ElementIds(vf);
				StashBoardPlugin.Detail("Stored " + e.DisplayName + ": " + ids.Count + " part(s)" + (vf.Objects.Count > 1 ? ", " + (vf.Objects.Count - 1) + " item(s) inside" : "")
					+ " (" + string.Join(", ", ids.ToArray()) + ").");
			}
			if (RulesFileBroken()) return; // the file could not be written last time: the item stays in the world (PageRules.cs)
			Page.Entries.Add(e);
			_opened.Add(e.Id); // just stored: real until the game ends
			SaveSoon();
			// a palmed stack of more than 5: the card shows 5, the data keeps all
			FVRFireArmRound heldStack = o as FVRFireArmRound;
			if (heldStack != null) ItemState.TrimProxies(heldStack, ShownProxyCap(heldStack));
			if (Explosives.IsArmed(o))
			{
				// the data is a new one; the armed one would go off on the board (Explosives.cs): a new one is loaded in its place
				StashBoardPlugin.Log.LogInfo("Stored " + e.DisplayName + " as a new one (it was armed); loading it.");
				Flash(NameOf(e) + ":  " + L("stored as a new one (pin back in)", "新品として入れました（ピンが戻ります）"));
				UnityEngine.Object.Destroy(o.gameObject);
				SetSlot(e, SlotState.NotShown);
				StartCoroutine(LoadOnDemand(e, null));
			}
			else AttachDisplay(o, e, false);
			Displayed placed;
			if (_displayed.TryGetValue(e.Id, out placed)) placed.FitChecked = true; // just measured by the ghost
			_loggedSizes.Add(e.Id);
			LogSize(e, hs.SizeSource, hs.DepthM, e.W, e.H, true);
			foreach (string id in ElementIds(vf)) ModNames.Learn(id);
			Perf.Note("stored " + e.DisplayName + " (" + vf.Objects.Count + " object(s)) in " + storeWatch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms");
		}

		/// <summary>The game's scan of one item, with stand-in spawner IDs for parts that have none (else they are left out).</summary>
		private static bool ScanItem(VaultFile vf, FVRPhysicalObject o)
		{
			SpawnerIdShim.Token tok = SpawnerIdShim.ApplyForObject(o);
			List<FVRFireArmAttachment> nested = RegisterNestedAttachments(o);
			try
			{
				if (!VaultSystem.ScanObjectToVaultFile(vf, o)) return false; // the game's checks (not held, not in a slot, ...)
				List<FVRPhysicalObject> inside = ContentsOf(o);
				if (inside.Count > 0)
				{
					VaultFile full = new VaultFile();
					if (ScanWithContents(full, o, inside))
					{
						vf.Objects.Clear();
						vf.Objects.AddRange(full.Objects);
					}
				}
				bool pickupOn;
				VaultFlags.Clean(vf, out pickupOn); // locked by the board, not by the player
				return true;
			}
			finally
			{
				foreach (FVRFireArmAttachment a in nested)
					try { if (a != null) o.DeRegisterAttachment(a); } catch (Exception) { }
				SpawnerIdShim.Revert(tok);
			}
		}

		private static readonly HashSet<string> _loggedNested = new HashSet<string>();

		/// <summary>
		/// The game's scan takes the gun's own list of attachments. An attachment on a muzzle device (a suppressor on a
		/// muzzle brake, on another suppressor) is listed by that device, not by the gun, so it was left out. Such
		/// attachments are added to the gun's list for the scan (and removed again), when they can be put back on load:
		/// what they sit on is saved, and its mount is one of its own mounts.
		/// </summary>
		private static List<FVRFireArmAttachment> RegisterNestedAttachments(FVRPhysicalObject o)
		{
			List<FVRFireArmAttachment> added = new List<FVRFireArmAttachment>();
			if (o == null) return added;
			try
			{
				List<FVRFireArmAttachment> own = o.Attachments;
				if (own == null) return added;
				HashSet<FVRPhysicalObject> saved = new HashSet<FVRPhysicalObject>();
				saved.Add(o);
				foreach (FVRFireArmAttachment a in own) if (a != null) saved.Add(a);
				List<FVRFireArmAttachment> left = new List<FVRFireArmAttachment>();
				foreach (FVRFireArmAttachment a in o.GetComponentsInChildren<FVRFireArmAttachment>(true))
					if (a != null && a != o && a.curMount != null && a.ObjectWrapper != null && !own.Contains(a)) left.Add(a);
				// several passes: a suppressor on a suppressor on a muzzle brake needs the middle one first
				for (int pass = 0; pass < 6 && left.Count > 0; pass++)
				{
					bool any = false;
					for (int i = left.Count - 1; i >= 0; i--)
					{
						FVRFireArmAttachment a = left[i];
						FVRPhysicalObject on = a.curMount.MyObject;
						bool parentSaved = on != null && saved.Contains(on);
						bool mountKnown = on != null && on.AttachmentMounts != null && on.AttachmentMounts.Contains(a.curMount);
						if (!parentSaved || !mountKnown) continue;
						o.RegisterAttachment(a);
						added.Add(a);
						saved.Add(a);
						left.RemoveAt(i);
						any = true;
						string key = (o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name) + "/" + a.ObjectWrapper.ItemID;
						if (_loggedNested.Add(key))
							StashBoardPlugin.Detail("Attachment " + a.ObjectWrapper.ItemID + " on " + (on.ObjectWrapper != null ? on.ObjectWrapper.ItemID : on.name) + " is saved with " + o.name + ".");
					}
					if (!any) break;
				}
				foreach (FVRFireArmAttachment a in left)
				{
					FVRPhysicalObject on = a.curMount.MyObject;
					string key = (o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name) + "/" + a.ObjectWrapper.ItemID;
					if (_loggedNested.Add(key))
						StashBoardPlugin.Detail("Attachment " + a.ObjectWrapper.ItemID + " on " + (on != null ? on.name : "?") + " cannot be saved (what it sits on is "
							+ (on == null ? "unknown" : on.AttachmentMounts != null && on.AttachmentMounts.Contains(a.curMount) ? "not saved" : "not its mount's owner") + ").");
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Nested attachments of " + o.name + ": " + ex.Message);
			}
			return added;
		}

		/// <summary>Why the item cannot be stored, for the player (why: for the log); null if it can.</summary>
		private static string CheckStorable(FVRPhysicalObject o, out string why)
		{
			why = null;
			if (o == null) why = "nothing held";
			else if (o.ObjectWrapper == null) why = "no item data";
			else if (o.RootRigidbody == null) why = "no rigidbody";
			else if (!o.GetIsSaveLoadable()) why = "not saveable";
			else if (!IM.HasSpawnedID(o.ObjectWrapper.SpawnedFromId) && !SpawnerIdShim.CanFix(o.ObjectWrapper)) why = "no spawner ID";
			else return null; // a filled bag is stored with what is in it (the game's scan takes the contents along)
			return why == "not saveable"
				? L("Cannot be stored: the game cannot save this item", "しまえません。ゲームが保存に対応していない物です")
				: why == "no rigidbody" ? L("Cannot be stored: it is not an item of its own", "しまえません。単体のアイテムではありません")
				: L("Cannot be stored: the game does not know this item", "しまえません。ゲームに登録されていない物です");
		}

		/// <summary>Rounds that had no place and fell in front of the board.</summary>
		private static string FellOut(int n)
		{
			return L("(" + n + " fell out)", "（" + n + " 発あふれました）");
		}

		/// <summary>What is in an item's slots (a bag's or rig's contents, also inside bags in it).</summary>
		private static List<FVRPhysicalObject> ContentsOf(FVRPhysicalObject o)
		{
			return SpawnerIdShim.SlotContents(o);
		}

		private static System.Reflection.MethodInfo _writeVault;
		private static bool _writeVaultLooked;

		/// <summary>
		/// A bag with what is in its slots, as one vault file (the game's own writer, as for scene saves: the contents are
		/// put back into their slots when spawned). The game's single-item scan leaves slot contents out.
		/// </summary>
		private static bool ScanWithContents(VaultFile vf, FVRPhysicalObject o, List<FVRPhysicalObject> contents)
		{
			if (!_writeVaultLooked)
			{
				_writeVaultLooked = true;
				_writeVault = typeof(VaultSystem).GetMethod("WriteToVaultFileObject", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
				if (_writeVault == null) StashBoardPlugin.Log.LogWarning("Bags: the game's vault writer was not found; bags are stored without their contents.");
			}
			if (_writeVault == null) return false;
			List<FVRPhysicalObject> list = new List<FVRPhysicalObject> { o };
			foreach (FVRPhysicalObject c in contents)
				if (c != null && c.ObjectWrapper != null && c.RootRigidbody != null && !c.IsHeld && !list.Contains(c)) list.Add(c);
			if (list.Count < 2) return false;
			try
			{
				_writeVault.Invoke(null, new object[] { list, vf, true, false, false, o.transform });
				return vf.Objects != null && vf.Objects.Count >= 1;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: could not write " + o.name + " with its contents: " + ex.Message);
				return false;
			}
		}

		/// <summary>What this hand holds leaves it now: letting go must not place it a second time.</summary>
		private void ForgetHeld(FVRViveHand hand)
		{
			int hi = HandIndex(hand);
			if (hi < 0) return;
			HandState hs = _hands[hi];
			hs.LastHeld = null;
			hs.GhostFor = null;
			hs.MergeTarget = null;
			hs.OverBin = false;
			hs.OverAmmo = false;
		}

		// ---------- taking ----------

		/// <summary>A shown item leaves the board (taken by a hand: hand, or the hand holding it).</summary>
		private void Detach(Displayed d, FVRViveHand hand = null)
		{
			if (_warnedFor != null && _warnedFor != d.Entry.Id) ForgetAsked(); // also by the game's own grab, which no board handler sees (the user, a99)
			TouchWindow();
			FVRFireArmRound big = d.Obj as FVRFireArmRound;
			if (big != null && d.Entry.Proxies != null)
			{
				int shown = big.ProxyRounds != null ? big.ProxyRounds.Count : 0;
				// the card shows at most 5: taking it out gives a palmful; with Smart Ammo Palming, what the other hand's
				// magazine still takes (the rest stays in the slot, as the game leaves it in a quickbelt slot)
				int max = ItemState.StackMax(big);
				int take = ItemState.PalmCount(big, hand ?? big.m_hand, max);
				int palm = Mathf.Min(d.Entry.Proxies.Count, Mathf.Max(0, take - 1));
				if (palm > shown)
				{
					ItemState.AddProxies(big, d.Entry.Proxies.GetRange(shown, palm - shown));
					shown = big.ProxyRounds != null ? big.ProxyRounds.Count : shown;
				}
				else if (palm < shown)
				{
					FireArmRoundClass c;
					FVRObject f;
					while (shown > palm && ItemState.TakeProxy(big, out c, out f)) shown--;
				}
				if (take < max) StashBoardPlugin.Detail("Took " + (shown + 1) + " of " + DataCount(d.Entry) + " " + d.Entry.DisplayName + " (Smart Ammo Palming).");
				if (d.Entry.Proxies.Count > shown)
					_remainders.Add(new Remainder { Page = Page, From = d.Entry, Rounds = d.Entry.Proxies.GetRange(shown, d.Entry.Proxies.Count - shown) });
			}
			if (d.Lossy)
				StashBoardPlugin.Log.LogWarning(d.Entry.DisplayName + " was taken out with parts missing (mod missing?).");
			Page.Entries.Remove(d.Entry);
			SaveSoon();
			_displayed.Remove(d.Entry.Id);
			_displayedByObj.Remove(d.Obj);
			UnregisterParts(d.Obj); // its parts work again
			_missingParts.Remove(d.Entry.Id);
			RemoveSlot(d.Entry);
			RemoveItemPointables(d);
			RestoreLayers(d);
			FVRPhysicalObject o = d.Obj;
			o.transform.SetParent(null, true);
			o.transform.localScale = d.OrigScale;
			if (big != null && big.ProxyRounds != null && big.ProxyRounds.Count > 0)
			{
				// rounds added above while it was still shrunk / grown on its card: their size, then the game's layout at full size
				ItemState.FixProxyScale(big, d.OrigScale);
				big.UpdateProxyDisplay();
			}
			BreakOpen.Release(o);
			PauseRemovers(o, false);
			o.SetIsKinematicLocked(false);
		}

		private void ReleaseHandsFrom(FVRPhysicalObject o)
		{
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return;
			foreach (FVRViveHand hand in mm.Hands)
			{
				if (hand == null) continue;
				FVRInteractiveObject ci = hand.CurrentInteractable;
				if (ci != null && ci.transform.IsChildOf(o.transform)) hand.EndInteractionIfHeld(ci);
			}
		}

		/// <summary>Remove a shown item and what is in its slots (not what a hand holds).</summary>
		private static void DestroyShown(FVRPhysicalObject o)
		{
			if (o == null) return;
			foreach (FVRPhysicalObject c in ContentsOf(o))
				if (c != null && !c.IsHeld && !c.transform.IsChildOf(o.transform)) Destroy(c.gameObject);
			Destroy(o.gameObject);
		}

		// ---------- reading a shown item again ----------

		/// <summary>
		/// Reads a shown item as the game would save it (at its real size, off the board for a moment), so that changes made while it
		/// was on the board (magazine removed, etc.) are kept.
		/// </summary>
		private bool ReadShown(Displayed d, out VaultFile vf, out List<PartState> parts, out List<string> proxies)
		{
			vf = null; parts = null; proxies = null;
			FVRPhysicalObject o = d.Obj;
			if (o == null || o.IsHeld || o.IsAltHeld || o.QuickbeltSlot != null) return false;
			Vector3 lp = o.transform.localPosition;
			Quaternion lr = o.transform.localRotation;
			Vector3 ls = o.transform.localScale;
			try
			{
				o.transform.SetParent(null, true);
				o.transform.localScale = d.OrigScale;
				VaultFile f = new VaultFile();
				if (!ScanItem(f, o) || f.Objects.Count < 1) return false;
				vf = f;
				parts = ItemState.CaptureParts(o);
				proxies = ItemState.CaptureProxies(o);
				List<string> old = d.Entry.Proxies;
				if (o is FVRFireArmRound && old != null && old.Count > proxies.Count)
					proxies.AddRange(old.GetRange(proxies.Count, old.Count - proxies.Count)); // the rest of a big stack
				return true;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Reading " + d.Entry.DisplayName + " failed, keeping the stored data: " + ex.Message);
				return false;
			}
			finally
			{
				o.transform.SetParent(transform, true);
				o.transform.localPosition = lp;
				o.transform.localRotation = lr;
				o.transform.localScale = ls;
			}
		}

		/// <summary>Once, when it has settled on the board: how it looks before the player does anything with it.</summary>
		private void TakeBase(Displayed d)
		{
			if (d.Base != null || d.Lossy) return;
			VaultFile vf; List<PartState> parts; List<string> proxies;
			if (!ReadShown(d, out vf, out parts, out proxies)) return;
			d.Base = vf;
			d.BaseAt = Time.unscaledTime;
			d.BaseParts = parts;
			d.BaseProxies = proxies;
		}

		/// <summary>
		/// Leaving the page: read the item again; if the player changed it (magazine out, slide racked, a part added),
		/// that becomes its stored data. Otherwise the stored data stays exactly as it is. True if it changed.
		/// </summary>
		private bool Rescan(Displayed d)
		{
			VaultFile vf; List<PartState> parts; List<string> proxies;
			if (!ReadShown(d, out vf, out parts, out proxies)) return false;
			string why;
			bool same;
			_partsWhy = "rounds held with it";
			if (d.Base == null)
			{
				// Not settled yet when the page was left: the player cannot have changed it, but it may not be fully
				// built yet (a Modular Workshop gun whose parts are still loading), so its stored data stays as it is.
				StashBoardPlugin.Detail("Re-read: " + d.Entry.DisplayName + " left before it settled; stored data kept.");
				return false;
			}
			same = VaultCompare.Same(d.Base, vf, out why) && SameParts(parts, d.BaseParts) && SameStrings(proxies, d.BaseProxies);
			if (same) return false;
			StashBoardPlugin.Log.LogInfo("Re-read: " + d.Entry.DisplayName + " changed on the board (" + (why ?? "moving parts: " + _partsWhy) + "); saved."
				+ " On the board " + (Time.unscaledTime - d.ShownAt).ToString("0", CultureInfo.InvariantCulture) + " s"
				+ (d.BaseAt > 0f ? ", read as shown " + (d.BaseAt - d.ShownAt).ToString("0.0", CultureInfo.InvariantCulture) + " s after it appeared" : ", not read as shown") + ".");
			LogElementChange(d.Entry, vf);
			d.Entry.VaultJson = JsonUtility.ToJson(vf);
			d.Entry.Parts = parts;
			d.Entry.Proxies = proxies;
			d.Entry.SizeRev = 0; // measured again next time it is shown
			d.Base = vf;
			d.BaseParts = parts;
			d.BaseProxies = proxies;
			return true;
		}

		private static bool SameStrings(List<string> a, List<string> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i] != b[i]) return false;
			return true;
		}

		private static string _partsWhy = ""; // for the log: which moving part differed last

		/// <summary>
		/// Same moving parts with the same values. Matched by where they are (path, type, n-th): the list's order follows
		/// the object tree, which changes when attachments are put back in another order.
		/// </summary>
		private static bool SameParts(List<PartState> a, List<PartState> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) { _partsWhy = na + " -> " + nb + " part(s)"; return false; }
			if (na == 0) return true;
			Dictionary<string, List<PartState>> byKey = new Dictionary<string, List<PartState>>();
			foreach (PartState y in b)
			{
				if (y == null) continue;
				string key = y.Path + "|" + y.Type + "|" + y.Index;
				List<PartState> l;
				if (!byKey.TryGetValue(key, out l)) byKey[key] = l = new List<PartState>();
				l.Add(y);
			}
			foreach (PartState x in a)
			{
				if (x == null) continue;
				List<PartState> l;
				if (!byKey.TryGetValue(x.Path + "|" + x.Type + "|" + x.Index, out l) || l.Count == 0)
				{
					_partsWhy = "part " + x.Type + (x.Path.Length > 0 ? " at " + x.Path : "") + " not there now";
					return false;
				}
				int hit = -1;
				string diff = null;
				for (int j = 0; j < l.Count && hit < 0; j++)
				{
					string d = PartDiff(x, l[j]);
					if (d == null) hit = j; else if (diff == null) diff = d;
				}
				if (hit < 0) { _partsWhy = diff; return false; }
				l.RemoveAt(hit);
			}
			return true;
		}

		/// <summary>The first value of a moving part that differs, null if all are the same.</summary>
		private static string PartDiff(PartState x, PartState y)
		{
			int vx = x.Values == null ? 0 : x.Values.Count, vy = y.Values == null ? 0 : y.Values.Count;
			if (vx != vy) return x.Type + " values";
			for (int k = 0; k < vx; k++)
				if (!SameValue(x.Values[k], y.Values[k]))
				{
					string v0 = x.Values[k], v1 = y.Values[k];
					return x.Type + (x.Path.Length > 0 ? " at " + x.Path : "") + ": " + (v0.Length > 60 ? v0.Substring(0, 60) : v0) + " -> " + (v1.Length > 60 ? v1.Substring(0, 60) : v1);
				}
			return null;
		}

		/// <summary>"kind:name=value" of a moving part: numbers within a small tolerance (they are never written the same twice).</summary>
		private static bool SameValue(string a, string b)
		{
			if (a == b) return true;
			if (a == null || b == null) return false;
			int ea = a.IndexOf('='), eb = b.IndexOf('=');
			if (ea < 2 || ea != eb || string.CompareOrdinal(a, 0, b, 0, ea) != 0) return false;
			char kind = a[0];
			if (kind != 'f' && kind != 'v' && kind != 'q' && kind != 't') return false;
			string[] pa = a.Substring(ea + 1).Split(','), pb = b.Substring(eb + 1).Split(',');
			if (pa.Length != pb.Length) return false;
			for (int i = 0; i < pa.Length; i++)
			{
				float fa, fb;
				if (!float.TryParse(pa[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fa)
					|| !float.TryParse(pb[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fb)) return false;
				if (Mathf.Abs(fa - fb) > Mathf.Max(0.002f, Mathf.Abs(fa) * 0.001f)) return false;
			}
			return true;
		}

		/// <summary>Diagnostics: parts that a re-save added or dropped (attachments, a bag's contents).</summary>
		private static void LogElementChange(StashEntry e, VaultFile now)
		{
			try
			{
				List<string> before = StoredIds(e);
				List<string> after = ElementIds(now);
				List<string> added = new List<string>(after), removed = new List<string>(before);
				foreach (string id in before) added.Remove(id);
				foreach (string id in after) removed.Remove(id);
				if (added.Count > 0 || removed.Count > 0)
					StashBoardPlugin.Detail("Re-saved " + e.DisplayName + ":" + (added.Count > 0 ? " + " + string.Join(", ", added.ToArray()) : "")
						+ (removed.Count > 0 ? " - " + string.Join(", ", removed.ToArray()) : ""));
			}
			catch (Exception) { }
		}
	}
}
