using System;
using System.Collections.Generic;
using System.Globalization;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// While a modular gun takes long to load (ModulWorkshop Optimizer reads its part files first: 44 s for one gun, 2026-12-24), other
	/// pages and the side page are not kept waiting for it (the user, 1.4.0-a91; before, nothing started until it was there):
	/// - items whose files are all in memory (loaded ahead, or seen before) are shown at once: nothing is read from the disk for them;
	/// - the others wait as icons, as heavy items do ("Waiting" on the card): pressed, one is loaded now; once the long load is over,
	///   those not pressed are loaded by themselves.
	/// Another modular gun, or an item with part files to read, cannot start meanwhile (the Optimizer reads files one after another):
	/// pressed, it says so and stays an icon (the user, 1.4.0-a93; a92 had a queue, a91 a loading ring and then a load by itself).
	/// Marks on the icons (the user, a94): two bars on what stands still for the long load ("Waiting": comes by itself; without the
	/// word and its picture faint: cannot be loaded now); an amber arrow and frame, "Press again", on one that the next press loads
	/// (WarnMemory: the PC has little memory left).
	/// The gun's card says how many of its part files are read: "Parts 12 / 27".
	/// </summary>
	public partial class Board
	{
		private const long LongLoadBytes = 1L << 30; // part files that will take about this much memory: a long load from its start
		private const float LongLoadSecs = 3f;       // any modular gun that takes longer than this

		private readonly HashSet<string> _later = new HashSet<string>(); // this page's items that wait for the long load (icons; or still being made for a page that was left)
		private float _laterAt;

		/// <summary>The modular gun some board has been loading for long, or will be; null if none.</summary>
		private static SpawnRequest LongLoad()
		{
			PruneInFlight();
			foreach (SpawnRequest r in _inFlight)
				if (r.Modular && (r.PartMemory >= LongLoadBytes || Time.realtimeSinceStartup - r.Started > LongLoadSecs)) return r;
			return null;
		}

		/// <summary>What the Optimizer will read for it, looked up as the request starts.</summary>
		private static void NoteParts(SpawnRequest req)
		{
			req.PartMemory = OptimizerParts.MemoryFor(req.Entry, req.File);
			req.PartFiles = req.PartMemory > 0 ? OptimizerParts.Unread(req.Entry) : null;
		}

		private static readonly Dictionary<string, float> _notInMemoryAt = new Dictionary<string, float>(); // entry id -> when it was looked at last

		/// <summary>Everything the item is made of is in memory: making it reads nothing from the disk.</summary>
		private static bool InMemory(StashEntry e)
		{
			float at;
			if (_notInMemoryAt.TryGetValue(e.Id, out at) && Time.unscaledTime - at < 0.5f) return false; // asked every frame while it waits
			_notInMemoryAt[e.Id] = Time.unscaledTime;
			try
			{
				List<string> ids = StoredIds(e);
				if (ids.Count == 0 || IM.OD == null || OptimizerParts.MemoryFor(e) > 0) return false;
				foreach (string id in ids)
				{
					FVRObject fo;
					if (string.IsNullOrEmpty(id) || !IM.OD.TryGetValue(id, out fo) || !ItemData.IsLoaded(fo)) return false;
				}
			}
			catch (Exception) { return false; }
			_notInMemoryAt.Remove(e.Id);
			return true;
		}

		/// <summary>The item waits for the long load: an icon with a place in _later (StartSpawn, after its checks).</summary>
		private void ShowLater(StashEntry e)
		{
			_later.Add(e.Id);
			ShowIcon(e);
			RefreshMbText(e);
		}

		/// <summary>A few times a second: the parts read so far on the cards; the long load is over: what waited for it is loaded.</summary>
		private void UpdateLater()
		{
			if (_pageRef == null) return;
			if (Time.unscaledTime < _laterAt) return;
			_laterAt = Time.unscaledTime + 0.25f;
			UpdateCardStates();
			if (_later.Count == 0 || _loading || LongLoad() != null) return;
			List<StashEntry> load = new List<StashEntry>();
			foreach (StashEntry e in _pageRef.Entries)
			{
				Slot s;
				if (!_later.Contains(e.Id) || _displayed.ContainsKey(e.Id) || _onDemand.Contains(e.Id) || !_slots.TryGetValue(e.Id, out s)) continue;
				if (s.State == SlotState.Icon ? _away.Contains(e.Id) : s.State != SlotState.Loading) continue;
				load.Add(e);
			}
			_later.Clear();
			if (load.Count == 0) return;
			foreach (StashEntry e in load)
			{
				if (HolderElsewhere(e) != null)
				{
					ShowAway(e); // another board that shows this page has it
					continue;
				}
				RemoveSlot(e);
				SetSlot(e, SlotState.Loading);
			}
			StashBoardPlugin.Detail(load.Count + " item(s) that waited for a long load are loaded now.");
			StartCoroutine(LoadPage(_loadToken, load, 0));
		}

		// ---------- pressed meanwhile ----------

		/// <summary>
		/// An item cannot be loaded now: a modular gun (or an item whose part files are being read) is loading, and this one is modular
		/// or has part files to read too. Said instead. False: it can (or what is loading now takes only a moment).
		/// </summary>
		private bool BusyLoading(StashEntry e, FVRViveHand hand)
		{
			bool modular = LooksModular(e);
			if (SpawningNow(e) || !SpawnBlocked(e, modular, true)) return false;
			SpawnRequest by = Blocker();
			StashEntry what = by != null ? by.Entry : ViseNext(); // the vise's gun, about to start
			if (what == null) return false;
			string parts = by != null && by.PartFiles != null && by.PartFiles.Count >= 3 ? PartsText(by, true) : null, name = NameOf(what);
			Buzz(hand, 2);
			if (parts != null) name += L(" (" + parts + ")", "（" + parts + "）");
			Flash(modular && (by != null ? by.Modular : ViseModular(what))
				? L("A modular gun is loading: " + name + ". Until it is ready, no other modular gun can be loaded.",
					"モジュラー武器を読み込み中です：" + name + "。終わるまで、ほかのモジュラー武器は読み込めません。")
				: L("Loading " + name + ". Until it is ready, " + NameOf(e) + " cannot be loaded.",
					name + " を読み込み中です。終わるまで、" + NameOf(e) + " は読み込めません。"), 5f);
			StashBoardPlugin.Detail(e.DisplayName + " not loaded: " + what.DisplayName + " is loading.");
			return true;
		}

		/// <summary>What is loading that other modular guns, and items with part files to read, cannot be loaded next to.</summary>
		private static SpawnRequest Blocker()
		{
			foreach (SpawnRequest r in _inFlight) if (!r.Done && r.Entry != null && (r.Modular || r.PartFiles != null)) return r;
			return null;
		}

		private SpawnRequest _blockBy; // Blocker, once it has taken more than a moment (or will): marked on the cards

		/// <summary>The icon cannot be loaded while _blockBy is.</summary>
		private bool BlockedNow(StashEntry e, Slot s)
		{
			if (_blockBy == null || SpawningNow(e)) return false;
			if (s.LooksModular < 0) s.LooksModular = LooksModular(e) ? 1 : 0; // reads all its data: once per card
			return s.LooksModular > 0 || OptimizerParts.MemoryFor(e) > 0;
		}

		// ---------- what the cards say: parts read, waiting, not now, press again ----------

		private const int SayParts = 1, SayWaiting = 2, SayBlocked = 3, SayAgain = 4;
		private Mesh _pauseMesh, _againMesh;

		private int _saidWaiting, _saidBlocked; // how many cards say so (the top display's count, Update.cs)

		private int SaysOf(string id)
		{
			Slot s;
			return _slots.TryGetValue(id, out s) ? s.StateShown : 0;
		}

		private float StateCharSize(Slot s) { return LabelCharSize * _gu * (s.StateShown == SayParts ? 1f : 1.2f); }

		/// <summary>The room for the words under the ring or the mark (right of it: a card one cell high), over the caliber's row.</summary>
		private float StateTextH(Slot s)
		{
			if (s.CellsH == 1) return s.H * 0.8f;
			return Mathf.Max(_cs * 0.15f, s.H / 2f - SpinnerSize(s) / 2f - _cs * 0.10f - s.Pad);
		}

		/// <summary>A dark disc 1 across with two bars (or an arrow) on it.</summary>
		private Mesh StateMesh(bool again)
		{
			Mesh m = again ? _againMesh : _pauseMesh;
			if (m != null) return m;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color plate = new Color(0.03f, 0.035f, 0.03f, 0.86f), line = again ? MinusColor : new Color(0.93f, 0.94f, 0.91f, 1f);
			AddRoundRect(v, c, t, Vector2.zero, 1f, 1f, 0.5f, plate, plate, true, 0.055f, line, 12);
			int n = v.Count;
			if (again)
			{
				v.Add(new Vector3(-0.14f, 0.24f, 0f)); v.Add(new Vector3(0.27f, 0f, 0f)); v.Add(new Vector3(-0.14f, -0.24f, 0f));
				c.Add(line); c.Add(line); c.Add(line);
				t.Add(n); t.Add(n + 1); t.Add(n + 2);
			}
			else
			{
				AddQuad(v, c, t, -0.20f, -0.22f, -0.065f, 0.22f, line, line, line, line);
				AddQuad(v, c, t, 0.065f, -0.22f, 0.20f, 0.22f, line, line, line, line);
			}
			for (int i = n; i < v.Count; i++) v[i] += new Vector3(0f, 0f, -0.0004f); // in front of the disc
			m = Own(new Mesh());
			ApplyMesh(m, v, c, t);
			if (again) _againMesh = m; else _pauseMesh = m;
			return m;
		}

		/// <summary>The mark in the middle of an icon's card, over its picture; none for the other states.</summary>
		private void ShowStateMark(Slot s, int kind)
		{
			if (s.Mark != null) Destroy(s.Mark);
			if (s.MarkMesh != null) Destroy(s.MarkMesh);
			s.Mark = null;
			s.MarkMesh = null;
			if (s.Icon != null)
			{
				MeshRenderer mr = s.Icon.GetComponent<MeshRenderer>();
				MaterialPropertyBlock pb = new MaterialPropertyBlock();
				mr.GetPropertyBlock(pb);
				pb.SetColor("_Color", new Color(1f, 1f, 1f, kind == SayBlocked ? 0.35f : 0.9f)); // 0.9: as _iconMat
				mr.SetPropertyBlock(pb);
			}
			if (kind < SayWaiting || s.Fill == null) return;
			float d = SpinnerSize(s);
			s.Mark = new GameObject("CardState");
			s.Mark.transform.SetParent(s.Fill.transform, false);
			s.Mark.transform.localPosition = new Vector3(0f, 0f, -0.0010f);
			GameObject disc = MakeMeshObject("Disc", s.Mark.transform, Vector3.zero, StateMesh(kind == SayAgain), SpinnerMat(QFootprint));
			disc.transform.localScale = new Vector3(d, d, 1f);
			if (kind != SayAgain) return;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color fill = MinusColor;
			fill.a = 0.12f;
			AddRoundRect(v, c, t, Vector2.zero, s.W, s.H, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.05f, 0.009f), MinusColor);
			s.MarkMesh = new Mesh();
			ApplyMesh(s.MarkMesh, v, c, t);
			MakeMeshObject("Frame", s.Mark.transform, new Vector3(0f, 0f, 0.0002f), s.MarkMesh, SpinnerMat(QFootprint));
		}

		private static SpawnRequest RequestOf(string id)
		{
			foreach (SpawnRequest r in _inFlight) if (!r.Done && r.Entry != null && r.Entry.Id == id) return r;
			return null;
		}

		private static string PartsText(SpawnRequest r, bool withName)
		{
			string n = OptimizerParts.CountRead(r.PartFiles).ToString(CultureInfo.InvariantCulture) + " / " + r.PartFiles.Count.ToString(CultureInfo.InvariantCulture);
			return withName ? L("Parts ", "部品 ") + n : n;
		}

		/// <summary>On cards: how many part files are read; on icons what they stand still for, or that the next press loads it.</summary>
		private void UpdateCardStates()
		{
			if (_pageRef == null) return;
			SpawnRequest by = _inFlight.Count > 0 ? Blocker() : null;
			_blockBy = by != null && (by.PartMemory >= LongLoadBytes || Time.realtimeSinceStartup - by.Started > 0.7f) ? by : null;
			_byId.Clear();
			_saidWaiting = _saidBlocked = 0;
			if (_blockBy != null) foreach (StashEntry e in _pageRef.Entries) _byId[e.Id] = e;
			foreach (KeyValuePair<string, Slot> kv in _slots)
			{
				Slot s = kv.Value;
				int kind = 0;
				string text = null;
				if (s.State == SlotState.Loading && _inFlight.Count > 0)
				{
					SpawnRequest r = RequestOf(kv.Key);
					if (r != null && r.PartFiles != null && r.PartFiles.Count >= 3) // one or two are read in a moment
					{
						kind = SayParts;
						text = PartsText(r, s.CellsW > 1);
					}
				}
				else if (s.State == SlotState.Icon && !_away.Contains(kv.Key))
				{
					StashEntry e;
					if (_later.Contains(kv.Key))
					{
						kind = SayWaiting;
						text = L("Waiting", "待機中");
					}
					else if (_blockBy != null && _byId.TryGetValue(kv.Key, out e) && BlockedNow(e, s)) kind = SayBlocked;
					else if (AskedAgain(kv.Key))
					{
						kind = SayAgain;
						text = L("Press again\nto load", "もう一度押すと\n読み込みます");
					}
				}
				if (kind == SayWaiting) _saidWaiting++; else if (kind == SayBlocked) _saidBlocked++;
				if (kind == 0 && s.StateShown == 0) continue;
				SlotText cur = null;
				foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotState") { cur = st; break; }
				if (kind != s.StateShown)
				{
					if (cur != null) { Destroy(cur.Go); s.Texts.Remove(cur); }
					cur = null;
					s.StateShown = kind;
					ShowStateMark(s, kind);
				}
				if (kind == 0 || text == null) continue;
				if (kind != SayParts && s.CellsH == 1 && s.CellsW < 3) continue; // no room beside the mark
				if (cur == null)
				{
					// under the ring or the mark; on a card one cell high, right of it
					Vector2 c = FootprintCenter(s.X, s.Y, s.CellsW, s.CellsH);
					float d = SpinnerSize(s) / 2f + _cs * 0.10f;
					bool flat = s.CellsH == 1 && s.CellsW > 2;
					cur = MakeSlotText("SlotState", new Vector3(flat ? c.x + d : c.x, flat ? c.y : c.y - d, s.TextZ), StateCharSize(s),
						flat ? TextAnchor.MiddleLeft : TextAnchor.UpperCenter, text, flat ? s.W * 0.4f : s.W - s.Pad * 1.5f, kind == SayAgain ? Color.Lerp(MinusColor, Color.white, 0.3f) : CardText, true);
					if (!flat)
					{
						cur.Main.alignment = TextAlignment.Center;
						if (cur.Shadow != null) cur.Shadow.alignment = TextAlignment.Center;
					}
					s.Texts.Add(cur);
				}
				else if (cur.Full != text)
				{
					cur.Full = text;
					cur.SetText(DisplayGuess(text, cur.MaxW, cur.Main.characterSize));
					cur.FitPass = 0;
					cur.FitFrame = Time.frameCount;
				}
			}
		}

		/// <summary>The top display's line for a pointed item that is loading: its parts, before the seconds; waits: what it waits for, it is not its turn yet.</summary>
		private string LoadingWhat(StashEntry e, out bool waits)
		{
			waits = false;
			SpawnRequest r = RequestOf(e.Id);
			if (r != null) return r.PartFiles != null && r.PartFiles.Count > 0 ? PartsText(r, true) + ".  " : "";
			r = LongLoad();
			if (r == null || r.Entry == null) return "";
			waits = true;
			string parts = r.PartFiles != null && r.PartFiles.Count > 0 ? PartsText(r, true) : null;
			return L("Loaded after " + NameOf(r.Entry) + (parts != null ? " (" + parts + ")" : "") + ".  ", NameOf(r.Entry) + (parts != null ? "（" + parts + "）" : "") + "の次に読み込みます。");
		}

		private readonly Dictionary<string, StashEntry> _byId = new Dictionary<string, StashEntry>();
		private string _blockedSub;
		private float _blockedSubAt;

		/// <summary>The top display's line for a pointed icon that cannot be loaded now.</summary>
		private string BlockedSub()
		{
			if (_blockedSub != null && Time.unscaledTime - _blockedSubAt < 0.5f && Time.unscaledTime >= _blockedSubAt) return _blockedSub;
			_blockedSubAt = Time.unscaledTime;
			SpawnRequest r = _blockBy;
			string parts = r != null && r.PartFiles != null && r.PartFiles.Count >= 3 ? PartsText(r, true) : "", name = r != null ? NameOf(r.Entry) : "";
			_blockedSub = L("Not now: " + name + " is loading" + (parts.Length > 0 ? " (" + parts + ")" : "") + ". It can be loaded after that.",
				"今は読み込めません。" + name + " を読み込み中です" + (parts.Length > 0 ? "（" + parts + "）" : "") + "。終わると読み込めます。");
			return _blockedSub;
		}

		private string _laterSub, _laterSubFor;
		private float _laterSubAt;

		/// <summary>The top display's line for a pointed icon that waits (looked up again twice a second: LooksModular reads all its data).</summary>
		private string LaterSub(StashEntry e)
		{
			if (_laterSub != null && (object)_laterSubFor == (object)e.Id && Time.unscaledTime < _laterSubAt + 0.5f) return _laterSub;
			_laterSubFor = e.Id;
			_laterSubAt = Time.unscaledTime;
			_laterSub = LooksModular(e) || OptimizerParts.MemoryFor(e) > 0
				? L("Shown once the gun being loaded is ready. It cannot be loaded before that.", "読み込み中の銃が終わると出ます。それまでは読み込めません。")
				: L("Shown once the gun being loaded is ready.  Trigger: load it now.  Grip: take it.", "読み込み中の銃が終わると出ます。　トリガー：すぐ読み込む　グリップ：手に取る");
			return _laterSub;
		}
	}
}
