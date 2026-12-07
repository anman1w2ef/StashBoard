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
		// Magazines holding at least this many rounds take at least 2 cells along their longer side (0 = off).
		public int DrumMinCapacity = 40;
		// Magazine shapes, like Escape from Tarkov (1.1.1):
		// a magazine whose thinnest side is at least DrumMinThickCm is a drum (a box or a twin drum too);
		// drums holding at least BigDrumMinCapacity rounds take at least 2x2 (C-Mag, RPK and AKM drums, PPSh drum).
		public float DrumMinThickCm = 5.5f;
		public int BigDrumMinCapacity = 70;
		// Other (stick) magazines take at least 3 cells along their long side when longer than LongMagCm, or when they hold
		// at least LongMagMinCapacity rounds and are longer than LongMagCapCm (PMAG 40, RPK 45, MAG5-100, Saiga 10).
		public float LongMagCm = 26.5f;
		public int LongMagMinCapacity = 40;
		public float LongMagCapCm = 22f; // 1.1.1-a5: 23.5 -> 22 (RPK 40 at 22.4 cm, AUG 42)
		// 1.1.1a3. Not a long magazine when its face is narrower than LongMagMinShortCm (P90: a flat slab, 2 cells).
		// Long magazines are 1 cell high up to LongMagOneHighCm (a curved RPK or Saiga 12 magazine is shown a little smaller).
		public float LongMagMinShortCm = 7f;
		public float LongMagOneHighCm = 23f;
		// 1.1.1-a5. The "many rounds" way to a long magazine (LongMagMinCapacity, LongMagCapCm) only for magazines
		// thinner than this (RPK 40, AUG 42; the thick 60-round MAG5-60 and 6L31 stay 2 cells).
		public float LongMagCapMaxThickCm = 4f;
		// 1.1.1-a5. A magazine at least TwoCellsFromCm long that holds at least TwoCellsMinCapacity rounds, or whose
		// shorter side is at least TwoCellsMinShortCm, takes 2 cells (20-round SR-25 / FAL / SCAR-H / G3 / SVD / VAL,
		// SCAR-L 30, MP7 30, Saiga 5, .50 BMG magazines).
		public float TwoCellsFromCm = 14.7f;
		public int TwoCellsMinCapacity = 20;
		public float TwoCellsMinShortCm = 12f;
		// 1.1.1-a5. Drums with fewer rounds than a large drum (not for big rounds, not round ones) are 1 cell high
		// up to this height, shown a little smaller (G3 X50, MP18).
		public float DrumOneHighCm = 23f;
		// Round / pan magazines (DP28, Lewis, American-180, KP/-31, Thompson 50): at least RoundMagMinCapacity rounds,
		// longer side at least RoundMagMinLongCm, shorter side at least RoundMagMinRatio of the longer one -> 2x2.
		public int RoundMagMinCapacity = 40;
		public float RoundMagMinLongCm = 14.5f;
		public float RoundMagMinRatio = 0.88f;
		public float RoundMagMaxThickCm = 8f; // 1.1.1-a5: flat pans only (the thick G3 X50 drum is not one)
		// Drums for big rounds (shotgun shells, grenades: AA-12, USAS, Saiga 20, QLB-06, Mk 19): a drum holding at most
		// BigRoundMaxCapacity rounds whose shorter side is at least BigRoundMinShortCm -> 2 cells high.
		public int BigRoundMaxCapacity = 20;
		public float BigRoundMinShortCm = 14.5f;
		public float BigRoundMinThickCm = 7f; // 1.1.1-a5: not the flat M82 speed magazine
		// Short magazines with many rounds (MP5 100, Mac-11 / Cobray / Uzi 72): at least StubbyMinCapacity rounds and
		// StubbyMinLongCm - StubbyMaxLongCm long -> 2x2 (not a long magazine).
		public int StubbyMinCapacity = 70;
		public float StubbyMinLongCm = 15f;
		public float StubbyMaxLongCm = 28f;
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
		public const int RulesRevision = 6;

		private SizeRuleFile _file;
		private readonly Dictionary<string, SizeOverride> _overrides = new Dictionary<string, SizeOverride>();

		// Built-in fixed sizes (longer side, shorter side) for items the rules above size differently than wanted.
		// The Overrides in sizes.json still win.
		private static readonly Dictionary<string, int[]> BuiltInFixed = new Dictionary<string, int[]>
		{
			{ "MagazineCBJMSDrum", new[] { 2, 1 } },  // 100-round twin drum: same as the C-Mag but shorter, 1x2
			{ "Volks_BeowulfMag_DrumCBeta", new[] { 2, 2 } }, // Beta C-Mag 40 (.50 Beowulf): like the Glock 50 drum in size, but 2x2
		};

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
		// No minimum for the shorter side either (a rifle is as many cells high as it measures).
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
		/// so the footprint does not change with the direction it is placed in. c = its thinnest side. longAlongX = the long
		/// side lies along the board's X. magCapacity = rounds a magazine holds (0 = not a magazine). cell = cell size,
		/// edge = space lost around each card. Returns cells along X (w) and along Y (h).
		/// </summary>
		public void GetFootprint(FVRObject obj, float a, float b, float c, bool longAlongX, int magCapacity, bool gun, float cell, float edge, out int w, out int h, out string source)
		{
			float longCm = Mathf.Max(a, b) * 100f;
			float shortCm = Mathf.Min(a, b) * 100f;
			float thinCm = c * 100f;
			int longCells, shortCells;
			SizeOverride o;
			source = Mathf.RoundToInt(longCm * 10f) + " x " + Mathf.RoundToInt(shortCm * 10f) + " mm";
			if (obj != null && obj.ItemID != null && _overrides.TryGetValue(obj.ItemID, out o) && o.W > 0 && o.H > 0)
			{
				longCells = Mathf.Max(1, Mathf.Max(o.W, o.H));
				shortCells = Mathf.Max(1, Mathf.Min(o.W, o.H));
				source += " (fixed)";
			}
			else if (obj != null && obj.ItemID != null && BuiltInFixed.ContainsKey(obj.ItemID))
			{
				int[] f = BuiltInFixed[obj.ItemID];
				longCells = f[0];
				shortCells = f[1];
				source += " (fixed: built-in list)";
				if (magCapacity > 0) source += ", " + Mathf.RoundToInt(thinCm * 10f) + " mm thick, " + magCapacity + " rounds";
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
				bool mag = magCapacity > 0;
				bool drum = mag && _file.DrumMinThickCm > 0f && thinCm >= _file.DrumMinThickCm;
				bool bigDrum = drum && _file.BigDrumMinCapacity > 0 && magCapacity >= _file.BigDrumMinCapacity;
				bool round = mag && _file.RoundMagMinCapacity > 0 && magCapacity >= _file.RoundMagMinCapacity
					&& longCm >= _file.RoundMagMinLongCm && longCm > 0f && shortCm / longCm >= _file.RoundMagMinRatio
					&& (_file.RoundMagMaxThickCm <= 0f || thinCm <= _file.RoundMagMaxThickCm);
				bool bigRounds = drum && _file.BigRoundMaxCapacity > 0 && magCapacity <= _file.BigRoundMaxCapacity && shortCm >= _file.BigRoundMinShortCm
					&& thinCm >= _file.BigRoundMinThickCm;
				bool stubby = mag && _file.StubbyMinCapacity > 0 && magCapacity >= _file.StubbyMinCapacity
					&& longCm >= _file.StubbyMinLongCm && longCm <= _file.StubbyMaxLongCm;
				bool slim = mag && _file.LongMagMinShortCm > 0f && shortCm < _file.LongMagMinShortCm;
				bool longShape = mag && !drum && ((_file.LongMagCm > 0f && longCm > _file.LongMagCm)
					|| (_file.LongMagMinCapacity > 0 && magCapacity >= _file.LongMagMinCapacity && longCm > _file.LongMagCapCm
						&& (_file.LongMagCapMaxThickCm <= 0f || thinCm < _file.LongMagCapMaxThickCm)));
				bool longMag = longShape && !round && !stubby && !slim;
				if (longMag)
				{
					if (longCells < 3) source += " (long magazine)";
					longCells = Mathf.Max(longCells, 3);
				}
				else if (longShape && slim) source += " (slim: not a long magazine)";
				if (bigDrum)
				{
					longCells = Mathf.Max(longCells, 2);
					source += " (large drum)";
				}
				else if (drum) source += " (drum)";
				if (mag) source += ", " + Mathf.RoundToInt(thinCm * 10f) + " mm thick, " + magCapacity + " rounds";
				if (mag && longCells < 2 && _file.TwoCellsFromCm > 0f && longCm >= _file.TwoCellsFromCm
					&& ((_file.TwoCellsMinCapacity > 0 && magCapacity >= _file.TwoCellsMinCapacity) || (_file.TwoCellsMinShortCm > 0f && shortCm >= _file.TwoCellsMinShortCm)))
				{
					longCells = 2;
					source += " (2 cells long)";
				}
				if (gun && _file.GunMinLongCm > 0f && longCm > _file.GunMinLongCm && shortCm > _file.GunMinShortCm && longCm * shortCm > _file.GunMinAreaCm2)
					longCells = Mathf.Max(longCells, 2);
				shortCells = Mathf.Min(longCells, CellsFor(shortCm, cell * 100f, edge * 100f, _file.ShortSlackCm,
					longCells >= Mathf.Max(1, _file.ShortMinFromLongCells) ? _file.MinShortCm : null));
				if (longMag && shortCells > 1 && _file.LongMagOneHighCm > 0f && shortCm <= _file.LongMagOneHighCm)
				{
					shortCells = 1;
					source += " (1 cell high, shown a little smaller)";
				}
				if (drum && !bigDrum && !bigRounds && !round && shortCells > 1 && _file.DrumOneHighCm > 0f && shortCm <= _file.DrumOneHighCm)
				{
					shortCells = 1;
					source += " (1 cell high, shown a little smaller)";
				}
				if (bigDrum) shortCells = Mathf.Max(shortCells, 2);
				if (round)
				{
					longCells = Mathf.Max(longCells, 2);
					shortCells = Mathf.Max(shortCells, 2);
					source += " (round)";
				}
				if (bigRounds)
				{
					shortCells = Mathf.Max(shortCells, 2);
					longCells = Mathf.Max(longCells, shortCells);
					source += " (big rounds)";
				}
				if (stubby)
				{
					longCells = Mathf.Max(longCells, 2);
					shortCells = Mathf.Max(shortCells, 2);
					source += " (many rounds, short)";
				}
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
