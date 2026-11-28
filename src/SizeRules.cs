using System;
using System.Collections.Generic;
using System.IO;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// How many cells an item takes.
	///
	/// Mode "Model" (default): items are shown at their real size, so an item takes as many cells as its actual
	///   3D model needs in the direction it is placed: an M16 and an M4 differ, and folding a stock makes the gun smaller.
	///   Long rifles may take one cell less if only a little too long (LongShrinkPercent); they reach past their card, e.g. an SVD fits 6x2.
	/// Mode "Category": the old fixed table by item category / firearm size tag (Rules).
	///
	/// In both modes, Overrides (by ItemID) win. W = longer side, H = shorter side.
	/// An override smaller than the real size makes the item shown slightly smaller.
	/// </summary>
	[Serializable]
	public class SizeRuleFile
	{
		// No initializer on purpose: older files do not have this field and read as 0.
		public int FormatVersion;
		public string Mode = "Model";
		// Minimums. Longer side over MinLongCm[i] centimeters -> at least i+2 cells along it.
		public List<float> MinLongCm = new List<float>();
		// An item that needs more than LongShrinkFromCells cells gets one cell less if it is at most this many percent too long (it reaches past its card)
		// if that saves one cell (SVD 123 cm -> 6 cells instead of 7).
		public float LongShrinkPercent = 6f;
		public int LongShrinkFromCells = 6;
		// Magazines holding at least this many rounds (drums) take at least 2 cells along their longer side (0 = off).
		public int DrumMinCapacity = 40;
		// Shorter side over MinShortCm[i] centimeters -> at least i+2 cells (only items at least ShortMinFromLongCells long). Empty by default.
		public List<float> MinShortCm = new List<float>();
		public int ShortMinFromLongCells = 3;
		// How far (cm) an item may reach past the inside of its cards before it takes one more cell, along its long side
		// and along its short side: 0.5 -> 2 cells up to 38.1 cm long; 2.1 -> 1 cell up to 19.7 cm high.
		public float LongSlackCm = 0.5f;
		public float ShortSlackCm = 2.1f;
		// Guns longer than GunMinLongCm, higher than GunMinShortCm and over GunMinAreaCm2 (long x short side) take at least
		// 2 cells along their long side: pistols are 2x1 (a COP .357 too); only the smallest pocket pistols stay 1x1 (0 = off).
		public float GunMinLongCm = 14f;
		public float GunMinShortCm = 0f;
		public float GunMinAreaCm2 = 162f;
		public int DefaultW = 1;
		public int DefaultH = 1;
		public List<SizeRule> Rules = new List<SizeRule>();
		public List<LengthBucket> AutoByLength = new List<LengthBucket>();
		public List<SizeOverride> Overrides = new List<SizeOverride>();
	}

	[Serializable]
	public class SizeRule
	{
		// FVRObject.ObjectCategory name (e.g. Firearm, Magazine) or "*" for any
		public string Category = "*";
		// FVRObject.OTagFirearmSize name (Pocket, Pistol, Compact, Carbine, FullSize, Bulky, Oversize, None) or "*"
		public string FirearmSize = "*";
		public int W = 1;
		public int H = 1;
	}

	[Serializable]
	public class LengthBucket
	{
		public float MaxLengthCm = 25f;
		public int W = 1;
		public int H = 1;
	}

	[Serializable]
	public class SizeOverride
	{
		public string ItemID;
		// Fixed size (W = longer side, H = shorter side). 0 = measured as usual.
		public int W = 1;
		public int H = 1;
		// Which side of the item faces you on the board: "+Z" (its front), "-Z", "+X", "-X", "+Y", "-Y". Empty = automatic.
		public string Face;
	}

	public class SizeRules
	{
		public const int CurrentFormat = 9;
		// Bumped when the default sizing changes: stored items are measured again once, without keeping their old footprint
		public const int RulesRevision = 3;

		private SizeRuleFile _file;
		private readonly Dictionary<string, SizeOverride> _overrides = new Dictionary<string, SizeOverride>();

		public bool ModelMode { get { return !string.Equals(_file.Mode, "Category", StringComparison.OrdinalIgnoreCase); } }

		public static SizeRules LoadOrCreate(string path)
		{
			SizeRules r = new SizeRules();
			try
			{
				if (File.Exists(path))
				{
					r._file = JsonUtility.FromJson<SizeRuleFile>(File.ReadAllText(path));
					if (r._file != null && (r._file.FormatVersion == 6 || r._file.FormatVersion == 7))
					{
						// From 1.0.0 (6) / 1.0.1 (7): pistols at least 2x1 (6 only), items may reach a little past their cards,
						// no "2 cells high" rule for rifles. New fields get their defaults; the user's Overrides stay.
						string old = path + ".v" + r._file.FormatVersion + ".bak";
						File.Copy(path, old, true);
						if (r._file.MinShortCm != null && r._file.MinShortCm.Count == 1 && Mathf.Approximately(r._file.MinShortCm[0], 16f)) r._file.MinShortCm.Clear();
						r._file.FormatVersion = CurrentFormat;
						File.WriteAllText(path, JsonUtility.ToJson(r._file, true));
						StashBoardPlugin.Log.LogInfo("sizes.json updated (items may reach a little past their cards). Old file kept as " + Path.GetFileName(old));
					}
					if (r._file != null && r._file.FormatVersion < CurrentFormat)
					{
						// Older table: keep a copy, keep the user's Overrides, write the new default table.
						string backup = path + ".v" + r._file.FormatVersion + ".bak";
						File.Copy(path, backup, true);
						List<SizeOverride> keep = r._file.Overrides;
						r._file = CreateDefault();
						if (keep != null)
							foreach (SizeOverride o in keep)
							{
								if (o == null || string.IsNullOrEmpty(o.ItemID) || o.ItemID == "ExampleItemID_ReplaceMe") continue;
								r._file.Overrides.RemoveAll(x => x.ItemID == o.ItemID);
								r._file.Overrides.Add(o);
							}
						File.WriteAllText(path, JsonUtility.ToJson(r._file, true));
						StashBoardPlugin.Log.LogInfo("sizes.json updated (items are now shown at real size). Old file kept as " + Path.GetFileName(backup));
					}
				}
				else
				{
					r._file = CreateDefault();
					File.WriteAllText(path, JsonUtility.ToJson(r._file, true));
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Failed to load sizes.json, using the built-in table: " + ex.Message);
				r._file = null;
			}
			if (r._file == null) r._file = CreateDefault();
			if (r._file.Rules == null) r._file.Rules = new List<SizeRule>();
			if (r._file.AutoByLength == null || r._file.AutoByLength.Count == 0) r._file.AutoByLength = DefaultBuckets();
			if (r._file.MinLongCm == null) r._file.MinLongCm = DefaultMinLong();
			if (r._file.MinShortCm == null) r._file.MinShortCm = DefaultMinShort();
			if (r._file.Overrides == null) r._file.Overrides = new List<SizeOverride>();
			if (string.IsNullOrEmpty(r._file.Mode)) r._file.Mode = "Model";
			foreach (SizeOverride o in r._file.Overrides)
				if (!string.IsNullOrEmpty(o.ItemID)) r._overrides[o.ItemID] = o;
			return r;
		}

		// No minimum for the longer side: a pistol magazine or a grenade fits 1x1 (pistols and rifle magazines are longer than one cell anyway).
		private static List<float> DefaultMinLong() { return new List<float>(); }
		// Taller than 16 cm -> at least 2 cells: rifles are 2 high.
		private static List<float> DefaultMinShort() { return new List<float>(); }

		private static SizeRuleFile CreateDefault()
		{
			SizeRuleFile f = new SizeRuleFile();
			f.FormatVersion = CurrentFormat;
			f.Mode = "Model";
			f.MinLongCm = DefaultMinLong();
			f.MinShortCm = DefaultMinShort();
			// Used only when Mode is "Category"
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Pocket", W = 2, H = 1 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Pistol", W = 2, H = 1 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Compact", W = 3, H = 2 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Carbine", W = 6, H = 2 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "FullSize", W = 6, H = 2 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Bulky", W = 7, H = 2 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "Oversize", W = 8, H = 3 });
			f.Rules.Add(new SizeRule { Category = "Firearm", FirearmSize = "*", W = 0, H = 0 });
			f.AutoByLength = DefaultBuckets();
			f.Overrides.Add(new SizeOverride { ItemID = "ExampleItemID_ReplaceMe", W = 1, H = 1 });
			return f;
		}

		private static List<LengthBucket> DefaultBuckets()
		{
			return new List<LengthBucket>
			{
				new LengthBucket { MaxLengthCm = 30f, W = 2, H = 1 },
				new LengthBucket { MaxLengthCm = 55f, W = 3, H = 2 },
				new LengthBucket { MaxLengthCm = 105f, W = 6, H = 2 },
				new LengthBucket { MaxLengthCm = 140f, W = 7, H = 2 },
				new LengthBucket { MaxLengthCm = 100000f, W = 8, H = 3 }
			};
		}

		/// <summary>Stored "which side faces you" for this item type, or null.</summary>
		public string GetFace(string itemId)
		{
			SizeOverride o;
			if (itemId != null && _overrides.TryGetValue(itemId, out o) && !string.IsNullOrEmpty(o.Face)) return o.Face;
			return null;
		}

		/// <summary>Cells needed to show cm centimeters at real size (each footprint loses edgeCm to the gap around its card).</summary>
		private static int CellsFor(float cm, float cellCm, float edgeCm, float slackCm, List<float> mins)
		{
			int n = Mathf.Max(1, Mathf.CeilToInt((cm + edgeCm - Mathf.Max(0f, slackCm)) / Mathf.Max(1f, cellCm) - 0.0001f));
			if (mins != null)
				for (int i = 0; i < mins.Count; i++)
					if (cm > mins[i]) n = Mathf.Max(n, i + 2);
			return n;
		}

		/// <summary>
		/// Model mode. a / b = the item's longest and middle side (meters): its size when its thinnest side faces you,
		/// so the footprint does not change with the direction it is placed in. longAlongX = the long side lies along the board's X.
		/// magCapacity = rounds a magazine holds (0 = not a magazine). cell = cell size, edge = space lost around each card.
		/// Returns cells along X (w) and along Y (h).
		/// </summary>
		public void GetFootprint(FVRObject obj, float a, float b, bool longAlongX, int magCapacity, bool gun, float cell, float edge, out int w, out int h, out string source)
		{
			float longCm = Mathf.Max(a, b) * 100f;
			float shortCm = Mathf.Min(a, b) * 100f;
			int longCells, shortCells;
			SizeOverride o;
			source = Mathf.RoundToInt(longCm * 10f) + " x " + Mathf.RoundToInt(shortCm * 10f) + " mm";
			if (obj != null && obj.ItemID != null && _overrides.TryGetValue(obj.ItemID, out o) && o.W > 0 && o.H > 0)
			{
				longCells = Mathf.Max(1, Mathf.Max(o.W, o.H));
				shortCells = Mathf.Max(1, Mathf.Min(o.W, o.H));
				source += " (fixed)";
			}
			else
			{
				longCells = CellsFor(longCm, cell * 100f, edge * 100f, _file.LongSlackCm, _file.MinLongCm);
				// Long rifles: a little smaller instead of one more cell
				if (longCells > Mathf.Max(1, _file.LongShrinkFromCells) && _file.LongShrinkPercent > 0f)
				{
					float fewer = (longCells - 1) * cell * 100f - edge * 100f + Mathf.Max(0f, _file.LongSlackCm);
					if (longCm * (1f - Mathf.Clamp(_file.LongShrinkPercent, 0f, 30f) / 100f) <= fewer)
					{
						longCells--;
						source += " (one cell less, reaches " + Mathf.RoundToInt((longCm - fewer) * 10f) + " mm past it)";
					}
				}
				if (_file.DrumMinCapacity > 0 && magCapacity >= _file.DrumMinCapacity) longCells = Mathf.Max(longCells, 2);
				if (gun && _file.GunMinLongCm > 0f && longCm > _file.GunMinLongCm && shortCm > _file.GunMinShortCm && longCm * shortCm > _file.GunMinAreaCm2)
					longCells = Mathf.Max(longCells, 2);
				shortCells = Mathf.Min(longCells, CellsFor(shortCm, cell * 100f, edge * 100f, _file.ShortSlackCm,
					longCells >= Mathf.Max(1, _file.ShortMinFromLongCells) ? _file.MinShortCm : null));
			}
			w = longAlongX ? longCells : shortCells;
			h = longAlongX ? shortCells : longCells;
		}

		/// <summary>Category mode (old table). lengthMeters is used for W/H = 0 rules.</summary>
		public void Get(FVRObject obj, float lengthMeters, int maxW, int maxH, out int w, out int h, out string source)
		{
			w = _file.DefaultW;
			h = _file.DefaultH;
			source = "default";
			if (obj != null)
			{
				SizeOverride o;
				if (obj.ItemID != null && _overrides.TryGetValue(obj.ItemID, out o) && o.W > 0 && o.H > 0)
				{
					w = o.W; h = o.H;
					source = "override";
				}
				else
				{
					string cat = obj.Category.ToString();
					string fs = obj.TagFirearmSize.ToString();
					foreach (SizeRule r in _file.Rules)
					{
						if (!Match(r.Category, cat)) continue;
						if (!Match(r.FirearmSize, fs)) continue;
						w = r.W; h = r.H;
						source = cat == "Firearm" ? fs : cat;
						break;
					}
				}
			}
			if (w <= 0 || h <= 0)
			{
				float cm = lengthMeters * 100f;
				LengthBucket pick = null;
				foreach (LengthBucket b in _file.AutoByLength)
				{
					pick = b;
					if (cm <= b.MaxLengthCm) break;
				}
				if (pick != null) { w = pick.W; h = pick.H; }
				else { w = 1; h = 1; }
				source += ", " + Mathf.RoundToInt(cm) + "cm";
			}
			w = Mathf.Clamp(w, 1, Mathf.Max(1, Mathf.Max(maxW, maxH)));
			h = Mathf.Clamp(h, 1, Mathf.Max(1, Mathf.Min(maxW, maxH)));
		}

		private static bool Match(string pattern, string value)
		{
			if (string.IsNullOrEmpty(pattern) || pattern == "*") return true;
			return string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);
		}
	}
}
