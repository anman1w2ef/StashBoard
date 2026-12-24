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
	/// Large items as icons (PERFORMANCE > ICONS): a heavy item is not loaded until a hand asks for it; its card shows the item
	/// spawner's picture. Also items whose object was destroyed by something else are loaded again.
	/// </summary>
	public partial class Board
	{
		// ---------- large items as icons ----------

		private readonly HashSet<string> _iconEntries = new HashSet<string>();
		private readonly HashSet<string> _onDemand = new HashSet<string>(); // icons being loaded because a hand asked
		private readonly Dictionary<string, long> _heavyBytes = new Dictionary<string, long>();
		private Material _iconMat;

		private static long HeavyLimit
		{
			get { return Mathf.Clamp(StashBoardPlugin.IconFromMB.Value, 0, 5000) * Budget.MB; } // 0: every item
		}

		// Items that stay real until the game ends (entry ids): opened (trigger / grip on their icon) or stored by hand,
		// and the ones shown without it under the icon settings of now (other settings judge those again).
		private static readonly HashSet<string> _opened = new HashSet<string>();
		private static readonly HashSet<string> _shownReal = new HashSet<string>();
		private static int _iconRules = -1;

		/// <summary>The item was real before in this game session: it does not become an icon again (but see Shared.cs).</summary>
		private static bool StaysReal(StashEntry e)
		{
			int rules = (StashBoardPlugin.UseIcons.Value ? 1 : 0) + (int)StashBoardPlugin.ModularIcons.Value * 2 + StashBoardPlugin.IconFromMB.Value * 8;
			if (rules != _iconRules)
			{
				_iconRules = rules;
				_shownReal.Clear();
			}
			return _opened.Contains(e.Id) || _shownReal.Contains(e.Id);
		}

		/// <summary>
		/// ICONS: is the item shown as an icon until it is pressed? bytes = how heavy it is: the whole item as read when it was last
		/// shown (whole), or, never read yet, all its mod files. What is in memory already makes no difference: a modular gun's
		/// parts cannot be seen in its data, so one gun of a kind in memory would make all of them count as loaded.
		/// With ModulWorkshop Optimizer they can (OptimizerParts): Modular as icons > FIRST TIME waits only while part files are unread.
		/// </summary>
		private static bool WaitsAsIcon(StashEntry e, VaultFile vf, out long bytes, out bool whole)
		{
			bytes = 0;
			whole = e.ItemKB > 0;
			bool stays = StaysReal(e);
			ModularIconMode mode = StashBoardPlugin.ModularIcons.Value;
			bool modular = mode == ModularIconMode.Always && LooksModular(e);
			if (stays) return false;
			modular |= mode != ModularIconMode.Off && OptimizerParts.MemoryFor(e, vf) > 0;
			if (!modular && !StashBoardPlugin.UseIcons.Value) return false;
			bool game;
			bytes = whole ? e.ItemKB * 1024L : Math.Max(0L, DataBytes(e, out game));
			return modular || bytes >= HeavyLimit;
		}

		private readonly Dictionary<string, long> _partsLeft = new Dictionary<string, long>(); // icons with unread part files: their memory, as written
		private float _partsAt;

		/// <summary>
		/// A few times a second: icons whose part files were read meanwhile (by another item, from anywhere) say so, and those that
		/// waited only for that are loaded here.
		/// </summary>
		private void UpdatePartsLeft()
		{
			if (_partsLeft.Count == 0 || Time.unscaledTime < _partsAt || _pageRef == null || _loading || _onDemand.Count > 0) return;
			_partsAt = Time.unscaledTime + 0.5f;
			List<StashEntry> load = null;
			foreach (StashEntry e in _pageRef.Entries)
			{
				long was;
				if (!_partsLeft.TryGetValue(e.Id, out was)) continue;
				if (!_iconEntries.Contains(e.Id) || _away.Contains(e.Id)) { _partsLeft.Remove(e.Id); continue; }
				long now = OptimizerParts.MemoryFor(e);
				if (now == was) continue;
				if (now > 0) _partsLeft[e.Id] = now; else _partsLeft.Remove(e.Id);
				RefreshMbText(e);
				if (now > 0) continue;
				long hb;
				bool whole;
				if (!WaitsAsIcon(e, null, out hb, out whole)) (load ?? (load = new List<StashEntry>())).Add(e);
			}
			if (load == null) return;
			StashBoardPlugin.Detail(load.Count + " icon(s) shown as items: the Optimizer has read their parts now.");
			foreach (StashEntry e in load)
			{
				RemoveSlot(e);
				SetSlot(e, SlotState.Loading);
			}
			StartCoroutine(LoadPage(_loadToken, load, 0));
		}

		/// <summary>The item is not loaded: its card shows the item spawner's picture. Trigger or grip loads it.</summary>
		private void ShowIcon(StashEntry e)
		{
			SetSlot(e, SlotState.Icon);
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s) || s.Fill == null || s.Icon != null) return;
			Sprite sp = SpawnerSprite(e.ItemID);
			if (sp == null || sp.texture == null) return; // no picture: the card with the name only
			Texture2D tex = sp.texture;
			Mesh m = new Mesh();
			SpriteQuad(sp, Mathf.Max(0.01f, s.W - s.Pad * 2f), Mathf.Max(0.01f, s.H - s.Pad * 2f), m);
			if (_iconMat == null) _iconMat = MakeMat(new Color(1f, 1f, 1f, 0.9f), QCards);
			GameObject go = new GameObject("StashIcon");
			go.transform.SetParent(s.Fill.transform, false);
			go.transform.localPosition = new Vector3(0f, 0f, -0.0006f); // just in front of its card
			go.AddComponent<MeshFilter>().sharedMesh = m;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			mr.sharedMaterial = _iconMat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			MaterialPropertyBlock pb = new MaterialPropertyBlock();
			pb.SetTexture("_MainTex", tex);
			mr.SetPropertyBlock(pb);
			s.Icon = go;
			s.IconMesh = m;
		}

		/// <summary>Makes m a quad showing the picture (its texture is set apart), as big as fits into maxW x maxH.</summary>
		private static void SpriteQuad(Sprite sp, float maxW, float maxH, Mesh m)
		{
			Texture2D tex = sp.texture;
			Rect r;
			try { r = sp.textureRect; }
			catch (Exception) { r = new Rect(0f, 0f, tex.width, tex.height); } // packed tightly: the whole texture
			float aspect = r.width / Mathf.Max(1f, r.height);
			float h = maxH, w = h * aspect;
			if (w > maxW) { w = maxW; h = w / Mathf.Max(0.01f, aspect); }
			float u0 = r.xMin / tex.width, u1 = r.xMax / tex.width, v0 = r.yMin / tex.height, v1 = r.yMax / tex.height;
			m.Clear();
			m.vertices = new[] { new Vector3(-w / 2f, -h / 2f, 0f), new Vector3(-w / 2f, h / 2f, 0f), new Vector3(w / 2f, h / 2f, 0f), new Vector3(w / 2f, -h / 2f, 0f) };
			m.uv = new[] { new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0) };
			m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
			m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
			m.RecalculateBounds();
		}

		/// <summary>The item spawner's picture of an item (already in memory for the spawner), or null.</summary>
		private static Sprite SpawnerSprite(string itemId)
		{
			try
			{
				if (string.IsNullOrEmpty(itemId)) return null;
				ItemSpawnerID sid = IM.GetSpawnerID(itemId);
				if (sid == null)
				{
					FVRObject fo = LookupObject(itemId);
					if (fo != null && !string.IsNullOrEmpty(fo.SpawnedFromId) && fo.SpawnedFromId != itemId) sid = IM.GetSpawnerID(fo.SpawnedFromId);
				}
				return sid != null ? sid.Sprite : null;
			}
			catch (Exception) { return null; }
		}

		private readonly HashSet<string> _reloadedGone = new HashSet<string>();

		/// <summary>An item on this page whose object was destroyed by something else (a clean-up, another mod): load it again.</summary>
		private IEnumerator ReloadGone(StashEntry e, int token)
		{
			float until = Time.unscaledTime + 1f;
			while (Time.unscaledTime < until)
			{
				yield return null;
				if (_closing || token != _loadToken) yield break;
			}
			if (_closing || token != _loadToken || !Page.Entries.Contains(e) || _displayed.ContainsKey(e.Id) || _onDemand.Contains(e.Id)) yield break;
			if (HolderElsewhere(e) != null || _away.Contains(e.Id)) yield break; // another board has it now
			StashBoardPlugin.Log.LogInfo(e.DisplayName + " on the board was destroyed by something else; loading it again.");
			StartCoroutine(LoadOnDemand(e, null));
		}

		/// <summary>An icon was pressed (PressIcon): load that item now, into the hand if the grip is still held.</summary>
		private IEnumerator LoadOnDemand(StashEntry e, FVRViveHand hand)
		{
			int token = _loadToken;
			_onDemand.Add(e.Id);
			SetSlot(e, SlotState.Loading);
			float t0 = Time.realtimeSinceStartup;
			// not while it is still spawning from before, nor next to another modular gun (see SpawnBlocked)
			bool modular = LooksModular(e);
			while (SpawnBlocked(e, modular, true) || SpawningNow(e))
			{
				yield return null;
				if (token != _loadToken || !LoadingHere(e)) { _onDemand.Remove(e.Id); yield break; } // left, or it went to another board
			}
			long parts = OptimizerParts.MemoryFor(e);
			long m0 = Perf.Now();
			float b0 = Time.realtimeSinceStartup;
			SpawnRequest req = StartSpawn(e, token, true);
			if (req == null) { _onDemand.Remove(e.Id); yield break; }
			List<SpawnRequest> running = new List<SpawnRequest> { req };
			while (Reap(running) > 0)
			{
				yield return null;
				if (token != _loadToken) { Abandon(running); _onDemand.Remove(e.Id); yield break; }
			}
			_onDemand.Remove(e.Id);
			if (token != _loadToken || req.Abandoned) yield break;
			long m1 = Perf.Now();
			Budget.Add(b0, m0);
			if (req.Owner != this) yield break; // it went to another board with its ring (TakeOver), which counts the rest
			if (m0 > 0 && m1 > 0 && !_itemMeasured.ContainsKey(e.Id)) _itemMeasured[e.Id] = Math.Max(0L, m1 - m0);
			RefreshMbText(e);
			StashBoardPlugin.Log.LogInfo("Loaded on request: " + e.DisplayName + " in " + (Time.realtimeSinceStartup - t0).ToString("0.00", CultureInfo.InvariantCulture) + " s"
				+ (m0 > 0 && m1 > 0 ? ", memory " + Perf.DeltaMB(m1 - m0) : "") + (parts > 0 ? " (expected for its parts: about " + AboutMB(parts) + ")" : "") + ".");
			Displayed d;
			if (hand != null && hand.CurrentInteractable == null && hand.Input.GripPressed && _displayed.TryGetValue(e.Id, out d) && d.Obj != null)
			{
				_retrieveHand = hand;
				_retrieveEntry = e;
			}
		}
	}
}
