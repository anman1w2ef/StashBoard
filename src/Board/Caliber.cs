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
	/// Caliber and rounds: the caliber an item takes and how many rounds are in it (17/30), read from the real object or, for an
	/// icon, from the stored data.
	/// </summary>
	public partial class Board
	{
		// ---------- caliber ----------

		/// <summary>Store and show the caliber the item takes (read from the real object).</summary>
		private void UpdateCaliber(StashEntry e, FVRPhysicalObject o)
		{
			int cap = CapacityOf(o);
			if (cap != e.Capacity)
			{
				e.Capacity = cap;
				MarkDirty();
				RefreshCountText(e);
			}
			string cal = CaliberOf(o);
			if (string.IsNullOrEmpty(cal) || cal == e.Caliber) return;
			e.Caliber = cal;
			MarkDirty();
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			bool hasCal = false;
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null) continue;
				string full;
				if (st.Name == "SlotCaliber") { full = cal; hasCal = true; }
				else if (st.Name == "SlotName") full = CardName(e);
				else continue;
				if (full == st.Full) continue;
				st.Full = full;
				st.SetText(DisplayGuess(full, st.MaxW, st.Main.characterSize));
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
			}
			if (!hasCal) AddCaliberText(s, e);
		}

		/// <summary>M134 ammo box: the box itself, or the one in a minigun. It counts its rounds in NumBulletsLeft;
		/// as a magazine it holds only the few rounds it shows.</summary>
		private static MinigunBox BoxOf(FVRPhysicalObject o)
		{
			MinigunBox box = o as MinigunBox;
			if (box != null) return box;
			FVRFireArm fa = o as FVRFireArm;
			return fa != null ? fa.Magazine as MinigunBox : null;
		}

		private static FieldInfo _boxStart;
		private static bool _boxStartRead;

		/// <summary>Rounds in a full M134 box (what it held when it was made).</summary>
		private static int BoxFull(MinigunBox box)
		{
			int full = Mathf.Max(box.NumBulletsLeft, box.ObjectWrapper != null ? box.ObjectWrapper.MagazineCapacity : 0);
			try
			{
				if (!_boxStartRead)
				{
					_boxStartRead = true;
					_boxStart = typeof(MinigunBox).GetField("m_startingBullets", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				}
				if (_boxStart != null) full = Mathf.Max(full, (int)_boxStart.GetValue(box));
			}
			catch (Exception) { }
			return full;
		}

		/// <summary>Most rounds a magazine, clip or speedloader takes; 0 for anything else.</summary>
		private static int CapacityOf(FVRPhysicalObject o)
		{
			try
			{
				MinigunBox box = BoxOf(o);
				if (box != null) return BoxFull(box);
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				if (mag != null) return Mathf.Max(0, mag.m_capacity);
				FVRFireArmClip clip = o as FVRFireArmClip;
				if (clip != null) return Mathf.Max(0, clip.m_capacity);
				Speedloader sl = o as Speedloader;
				if (sl != null && sl.Chambers != null) return sl.Chambers.Count;
				FVRFireArm fa = o as FVRFireArm;
				if (fa != null)
				{
					if (fa.Magazine != null) return Mathf.Max(0, fa.Magazine.m_capacity);
					if (!fa.UsesMagazines)
					{
						List<FVRFireArmChamber> chs = fa.GetChambers();
						return chs != null ? chs.Count : 0; // revolver, break-action, ...
					}
				}
			}
			catch (Exception) { }
			return 0;
		}

		/// <summary>
		/// Rounds in it now: magazine / clip / speedloader "17"; tank or battery "35%"; gun "1+17" (chambered + magazine), "17" with an empty chamber,
		/// "1+0" without a magazine; guns without magazines (revolvers ...) the loaded chambers. Null for anything else.
		/// </summary>
		private static string LoadedOf(FVRPhysicalObject o)
		{
			try
			{
				MinigunBox box = BoxOf(o);
				if (box != null) return box.IsInfinite ? "\u221E" : Mathf.Max(0, box.NumBulletsLeft).ToString();
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				if (mag != null) return mag.IsInfinite ? "\u221E" : ItemState.FuelText(mag) ?? mag.m_numRounds.ToString();
				FVRFireArmClip clip = o as FVRFireArmClip;
				if (clip != null) return clip.m_numRounds.ToString();
				Speedloader sl = o as Speedloader;
				if (sl != null && sl.Chambers != null)
				{
					int n = 0;
					foreach (SpeedloaderChamber c in sl.Chambers) if (c != null && c.IsLoaded && !c.IsSpent) n++;
					return n.ToString();
				}
				FVRFireArm fa = o as FVRFireArm;
				if (fa != null)
				{
					int ch = 0;
					List<FVRFireArmChamber> chs = fa.GetChambers();
					if (chs != null) foreach (FVRFireArmChamber c in chs) if (c != null && c.IsFull && !c.IsSpent) ch++;
					if (fa.Magazine != null)
					{
						string m = fa.Magazine.IsInfinite ? "\u221E" : ItemState.FuelText(fa.Magazine) ?? fa.Magazine.m_numRounds.ToString();
						return ch > 0 ? ch + "+" + m : m;
					}
					if (fa.UsesMagazines) return ch > 0 ? ch + "+0" : null; // no magazine, empty chamber: nothing
					if (chs != null && chs.Count > 0) return ch.ToString();
				}
			}
			catch (Exception) { }
			return null;
		}

		private float _nextLoadedCheck;

		/// <summary>
		/// Now and then: rounds in the shown magazines and guns (and a magazine's size) on their cards. In a slot rounds go in and out:
		/// twice a second; items on a page cannot be changed by hand (1.4.0-a81): every 2 s, for what settles after it was loaded.
		/// </summary>
		private void RefreshLoaded()
		{
			if (Time.unscaledTime < _nextLoadedCheck) return;
			_nextLoadedCheck = Time.unscaledTime + (_rules.OneCell ? 0.5f : 2f);
			foreach (Displayed d in _displayed.Values)
			{
				if (d.Obj == null || d.Entry == null) continue;
				if (d.Obj is FVRFireArmRound) continue;
				int cap = CapacityOf(d.Obj);
				if (cap != d.Entry.Capacity)
				{
					d.Entry.Capacity = cap;
					MarkDirty();
				}
				Slot s;
				if (!_slots.TryGetValue(d.Entry.Id, out s)) continue;
				Color col;
				string text = CornerCount(d.Entry, out col) ?? "", now = "";
				foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCount") { now = st.Full; break; }
				if (text != now) RefreshCountText(d.Entry);
			}
		}

		private class LoadedData
		{
			public string Vault;         // read from these
			public List<PartState> Parts;
			public string Text;
		}

		private static readonly Dictionary<string, LoadedData> _loadedData = new Dictionary<string, LoadedData>(); // by entry

		/// <summary>LoadedOf for an item that is not there (an icon), from its stored data.</summary>
		private static string LoadedInData(StashEntry e)
		{
			if (string.IsNullOrEmpty(e.VaultJson)) return null;
			LoadedData ld;
			if (_loadedData.TryGetValue(e.Id, out ld) && ReferenceEquals(ld.Vault, e.VaultJson) && ReferenceEquals(ld.Parts, e.Parts)) return ld.Text;
			string text = null;
			try { text = ReadLoaded(e); }
			catch (Exception ex) { StashBoardPlugin.Detail("The rounds in " + e.DisplayName + " could not be read: " + ex.Message); }
			_loadedData[e.Id] = new LoadedData { Vault = e.VaultJson, Parts = e.Parts, Text = text };
			return text;
		}

		private static string ReadLoaded(StashEntry e)
		{
			int box = ItemState.StoredBoxRounds(e.Parts);
			if (box >= 0) return box.ToString(CultureInfo.InvariantCulture);
			string fuel = ItemState.StoredFuel(e.Parts);
			if (fuel != null) return fuel;
			VaultFile vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0 || vf.Objects[0].Elements == null || vf.Objects[0].Elements.Count == 0) return null;
			List<VaultElement> els = vf.Objects[0].Elements;
			VaultElement root = els[0];
			int inMag = root.LoadedRoundsInMag != null ? root.LoadedRoundsInMag.Count : 0;
			if (root.Type != "firearm") return Mathf.Max(0, inMag - ItemState.StoredSpent(e.Parts)).ToString(CultureInfo.InvariantCulture);
			int ch = ItemState.StoredLive(e.Parts);
			if (ch < 0) ch = root.LoadedRoundsInChambers != null ? root.LoadedRoundsInChambers.Count : 0;
			FVRObject fo = LookupObject(e.ItemID);
			int mag = inMag > 0 || (fo != null && fo.TagFirearmFeedOption != null && fo.TagFirearmFeedOption.Contains(FVRObject.OTagFirearmFeedOption.InternalMag)) ? inMag : -1;
			foreach (VaultElement m in els)
				if (m != null && m != root && m.Type == "magazine" && m.ObjectAttachedTo == 0) mag = m.LoadedRoundsInMag != null ? m.LoadedRoundsInMag.Count : 0;
			if (mag < 0) return ch.ToString(CultureInfo.InvariantCulture); // revolver, break-action, ...
			return (ch > 0 ? ch + "+" : "") + mag;
		}

		/// <summary>Rounds in it / most it takes: 17/30, a gun 1+17/30.</summary>
		private static string OutOf(string loaded, int capacity)
		{
			return capacity > 0 && loaded.IndexOf('\u221E') < 0 && !loaded.EndsWith("%") ? loaded + "/" + capacity.ToString(CultureInfo.InvariantCulture) : loaded;
		}

		/// <summary>Caliber of a gun, magazine, clip, speedloader or cartridge, as the game names it. Null for anything else.</summary>
		private static string CaliberOf(FVRPhysicalObject o)
		{
			if (o == null) return null;
			try
			{
				FireArmRoundType t;
				FVRFireArm fa = o as FVRFireArm;
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				FVRFireArmClip clip = o as FVRFireArmClip;
				FVRFireArmRound round = o as FVRFireArmRound;
				Speedloader sl = o as Speedloader;
				if (fa != null) t = fa.RoundType;
				else if (mag != null) t = mag.RoundType;
				else if (clip != null) t = clip.RoundType;
				else if (round != null) t = round.RoundType;
				else if (sl != null && sl.Chambers != null && sl.Chambers.Count > 0 && sl.Chambers[0] != null) t = sl.Chambers[0].Type;
				else return null;
				return RoundName(t);
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static string RoundName(FireArmRoundType t)
		{
			try
			{
				Dictionary<FireArmRoundType, FVRFireArmRoundDisplayData> dic = AM.SRoundDisplayDataDic;
				FVRFireArmRoundDisplayData dd;
				if (dic != null && dic.TryGetValue(t, out dd) && dd != null && !string.IsNullOrEmpty(dd.DisplayName)) return FixCaliberName(t, dd.DisplayName.Trim().TrimEnd('.'));
			}
			catch (Exception)
			{
				// no ammo manager in this scene: use the type name
			}
			string n = t.ToString();
			string pretty;
			if (PrettyCalibers.TryGetValue(n, out pretty)) return pretty;
			if (n.Length > 1 && n[0] == 'a' && char.IsDigit(n[1])) n = n.Substring(1);
			return n.Replace('_', ' ');
		}

		/// <summary>The game's display name, unless it lost the decimal point of the caliber ("46x30mm" -> "4.6x30mm").</summary>
		private static string FixCaliberName(FireArmRoundType t, string name)
		{
			string pretty;
			if (name == null || !PrettyCalibers.TryGetValue(t.ToString(), out pretty)) return name;
			string a = name.Replace(".", "").Replace(" ", "").ToLowerInvariant();
			string b = pretty.Replace(".", "").Replace(" ", "").ToLowerInvariant();
			bool lostDot = name.IndexOf('.') < 0 && pretty.IndexOf('.') >= 0 && (a == b || b.StartsWith(a) || a.StartsWith(b));
			return lostDot ? pretty : name;
		}

		// Names for calibers whose type name has no decimal point (used when the game has no display name, or lost the point)
		private static readonly Dictionary<string, string> PrettyCalibers = new Dictionary<string, string>
		{
			{ "a46x30mm", "4.6x30mm" }, { "a57x28mm", "5.7x28mm" }, { "a545x18mm", "5.45x18mm" }, { "a47x33mm", "4.7x33mm" },
			{ "a58x42mm", "5.8x42mm" }, { "a65x52mmCarcano", "6.5x52mm Carcano" }, { "a763x25mmMauser", "7.63x25mm Mauser" },
			{ "a765x25mmBorchardt", "7.65x25mm Borchardt" }, { "a765x20mmLongue", "7.65x20mm Longue" },
			{ "a792x57mmMauser", "7.92x57mm Mauser" }, { "a792x33mmKurz", "7.92x33mm Kurz" }, { "a75x54mmFrench", "7.5x54mm French" },
			{ "a762x38mmR", "7.62x38mmR" }, { "a762x42mm", "7.62x42mm" }, { "a762x36mm", "7.62x36mm" },
			{ "a7_7x58mmAriska", "7.7x58mm Arisaka" }, { "a7_5Swiss", "7.5 Swiss" }, { "a6_5Swedish", "6.5 Swedish" }, { "a7_5FK", "7.5 FK" },
			{ "a545_39_Soviet", "5.45x39mm" }, { "a556_45_Nato", "5.56x45mm" }, { "a762_39_Soviet", "7.62x39mm" },
			{ "a762_51_Nato", "7.62x51mm" }, { "a762_54_Mosin", "7.62x54mmR" }, { "a762_25_Tokarev", "7.62x25mm" },
			{ "a9_19_Parabellum", "9x19mm" }, { "a9_18_Makarov", "9x18mm" }, { "a127_108_AntiMaterial", "12.7x108mm" },
			{ "a145_114_AntiMaterial", "14.5x114mm" }, { "a50_BMG", ".50 BMG" }, { "a22_LR", ".22 LR" }, { "a22_250", ".22-250" },
			{ "a3006_Springfield", ".30-06" }, { "a308_Winchester", ".308 Win" }, { "a357_Magnum", ".357 Magnum" },
			{ "a40_SW", ".40 S&W" }, { "a44_Magnum", ".44 Magnum" }, { "a45_ACP", ".45 ACP" }, { "a45_Colt", ".45 Colt" },
			{ "a45_70_Govt", ".45-70" }, { "a380_ACP", ".380 ACP" }, { "a25_ACP", ".25 ACP" }, { "a32ACP", ".32 ACP" },
			{ "a65CBJ", "6.5x25mm CBJ" }, { "a10mmAuto", "10mm Auto" }, { "a357Sig", ".357 SIG" }, { "a9x21mmGyurza", "9x21mm" }
		};
	}
}
