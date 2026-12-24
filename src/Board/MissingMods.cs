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
	/// "Missing mod": which mod each stored part comes from is learned in the profiles where it is installed (ModNames.cs); in
	/// other profiles an item with parts the game does not know is not loaded, and its mods are named.
	/// </summary>
	public partial class Board
	{
		// ---------- which mod each stored part comes from ----------

		private static bool _modScanDone;

		private IEnumerator ScanModNames()
		{
			_modScanDone = true;
			yield return null;
			float w0 = Time.realtimeSinceStartup;
			while (!Loaders.Ready() && Time.realtimeSinceStartup - w0 < 180f)
			{
				yield return null;
				if (_closing || this == null) { _modScanDone = false; yield break; }
			}
			int before = ModNames.Count, n = 0;
			ModNames.LearnRounds();
			List<StashEntry> all = new List<StashEntry>();
			foreach (StashGroup g in Data.Groups)
				foreach (StashPage p in g.Pages) all.AddRange(p.Entries);
			all.AddRange(ViseData.Items);
			all.AddRange(Ammo.SlotPage.Entries);
			List<StashEntry> inBag = new List<StashEntry>();
			foreach (BagData b in Bags.Data.Bags)
			{
				Bags.ListOf(b, inBag);
				all.AddRange(inBag);
			}
			all.AddRange(Bags.Data.SideSlot);
			foreach (DeletedItem it in Deleted.Items) all.Add(it.Item);
			foreach (StashEntry e in all)
			{
				if (_closing || this == null) { _modScanDone = false; yield break; }
				if (e == null) continue;
				foreach (string id in StoredIds(e)) ModNames.Learn(id);
				if (++n % 8 == 0) yield return null; // a few per frame
			}
			ModNames.SaveIfChanged();
			StashBoardPlugin.Log.LogInfo("Mod names: " + ModNames.Count + " stored part(s) known (" + (ModNames.Count - before) + " new) from " + all.Count
				+ " item(s)" + (ModNames.SampleBundle != null ? "; bundle path looks like: " + ModNames.SampleBundle : "") + ".");
		}

		// ---------- parts the game does not know ----------

		private readonly HashSet<string> _modMissing = new HashSet<string>();      // not loaded: a part's mod is missing
		private static readonly HashSet<string> _loggedModMissing = new HashSet<string>(); // said once per game session

		/// <summary>
		/// Parts the game does not know (their mod is not installed), and stored round classes no round type has ("RC:class",
		/// their ammo mod is not installed: the game's loader would stop at them, see RoundClasses); empty if all are there or
		/// it cannot tell.
		/// </summary>
		private static List<string> AbsentParts(VaultFile vf)
		{
			List<string> absent = new List<string>();
			if (IM.OD == null || IM.OD.Count == 0) return absent;
			foreach (string id in ElementIds(vf))
				if (!string.IsNullOrEmpty(id) && !IM.OD.ContainsKey(id) && !absent.Contains(id)) absent.Add(id);
			RoundClasses.AddAbsent(vf, absent);
			return absent;
		}

		private static List<string> ElementIds(VaultFile vf)
		{
			List<string> ids = new List<string>();
			if (vf == null || vf.Objects == null) return ids;
			foreach (VaultObject vo in vf.Objects)
				if (vo != null && vo.Elements != null)
					foreach (VaultElement el in vo.Elements) if (el != null) ids.Add(el.ObjectID);
			return ids;
		}

		private static readonly List<string> NoIds = new List<string>();
		private static readonly Dictionary<string, string> _idPool = new Dictionary<string, string>(StringComparer.Ordinal); // the same id once in memory

		/// <summary>
		/// ElementIds of the item's stored data, read once and kept while that data stays the same (1.4.0-a104: loading one item
		/// read the same text up to 7 times). Do not change the list; empty if the data cannot be read.
		/// </summary>
		private static List<string> StoredIds(StashEntry e)
		{
			if (e == null || string.IsNullOrEmpty(e.VaultJson)) return NoIds;
			if (e.Ids != null && ReferenceEquals(e.IdsFrom, e.VaultJson)) return e.Ids;
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception) { }
			List<string> ids = ElementIds(vf);
			for (int i = 0; i < ids.Count; i++)
			{
				if (ids[i] == null) continue;
				string same;
				if (_idPool.TryGetValue(ids[i], out same)) ids[i] = same;
				else _idPool[ids[i]] = ids[i];
			}
			e.Ids = ids;
			e.ObjectCount = vf != null && vf.Objects != null ? vf.Objects.Count : 0;
			e.IdsFrom = e.VaultJson;
			return ids;
		}

		// ---------- their names ----------

		private readonly Dictionary<string, string> _missingText = new Dictionary<string, string>();

		/// <summary>"Missing mods: A, B, C (+2 more)" for the top display: as many as fit on its lower line (FitHeadLine).</summary>
		private string MissingText(string entryId, List<string> miss)
		{
			float unit = TextUnit();
			float avail = Mathf.Max(0.05f * _ui, _headTextW);
			string key = entryId + "|" + Mathf.RoundToInt(avail * 1000f) + "|" + Mathf.RoundToInt(unit * 10000f) + (Ja ? "|ja" : "");
			string t;
			if (_missingText.TryGetValue(key, out t)) return t;
			if (_missingText.Count > 300) _missingText.Clear();
			List<string> mods = MissingMods(miss, Ja);
			t = L(mods.Count == 1 ? "Missing mod: " : "Missing mods: ", "足りない mod：");
			float k = 0.0022f * _ui * unit; // the line's usual size (FitHeadLine)
			int shown = 0;
			foreach (string id in mods)
			{
				string add = (shown > 0 ? ", " : "") + id;
				int left = mods.Count - shown - 1;
				string more = left > 0 ? L("  (+" + left + " more)", "（ほか " + left + " 個）") : "";
				float w = InkWidth(_headSub, t + add + more);
				if (shown > 0 && (w < 0f ? (t + add + more).Length > 78 : w * k > avail)) break;
				t += add;
				shown++;
			}
			if (shown < mods.Count) t += L("  (+" + (mods.Count - shown) + " more)", "（ほか " + (mods.Count - shown) + " 個）");
			_missingText[key] = t;
			return t;
		}

		/// <summary>For a nameplate: the missing mods, one on each line.</summary>
		private static string MissingLines(List<string> parts)
		{
			const int max = 8;
			List<string> mods = MissingMods(parts, Ja);
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.Append('\n').Append(mods.Count == 1 ? L("Missing mod:", "足りない mod：") : L("Missing mods:", "足りない mod："));
			for (int i = 0; i < mods.Count && i < max; i++) sb.Append("\n   ").Append(mods[i]);
			if (mods.Count > max) sb.Append("\n   ").Append(L("+" + (mods.Count - max) + " more", "ほか " + (mods.Count - max) + " 個"));
			return sb.ToString();
		}

		/// <summary>The mods missing parts come from (learned where they were installed); unknown ones by part name.</summary>
		private static List<string> MissingMods(List<string> parts, bool ja = false)
		{
			List<string> mods = new List<string>();
			int unknown = 0;
			string firstUnknown = null;
			int modular = 0;
			string firstModular = null;
			int rounds = 0;
			string firstRound = null;
			foreach (string id in parts)
			{
				if (id.StartsWith("MW:", StringComparison.Ordinal)) { modular++; if (firstModular == null) firstModular = id.Substring(3); continue; }
				string m = ModNames.Known(id); // a round class ("RC:...") too, if it was seen installed
				if (m == null && id.StartsWith(RoundClasses.Prefix, StringComparison.Ordinal))
				{
					rounds++;
					if (firstRound == null) firstRound = id.Substring(RoundClasses.Prefix.Length);
					continue;
				}
				if (m == null) { unknown++; if (firstUnknown == null) firstUnknown = id; continue; }
				if (!mods.Contains(m)) mods.Add(m);
			}
			if (unknown == 1) mods.Add(ja ? "不明（部品 " + firstUnknown + "）" : "? (part " + firstUnknown + ")");
			else if (unknown > 1) mods.Add(ja ? "不明（部品 " + unknown + " 個、例：" + firstUnknown + "）" : "? (" + unknown + " parts, e.g. " + firstUnknown + ")");
			if (rounds == 1) mods.Add(ja ? "不明（弾の番号 " + firstRound + "）" : "? (round class " + firstRound + ")");
			else if (rounds > 1) mods.Add(ja ? "不明（弾の番号 " + rounds + " 種類、例：" + firstRound + "）" : "? (" + rounds + " round classes, e.g. " + firstRound + ")");
			if (modular == 1) mods.Add(ja ? "Modular Workshop の部品 " + firstModular : "modular part " + firstModular);
			else if (modular > 1) mods.Add(ja ? "Modular Workshop の部品 " + modular + " 個（例：" + firstModular + "）" : modular + " modular parts (e.g. " + firstModular + ")");
			return mods;
		}
	}
}
