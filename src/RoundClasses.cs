using System;
using System.Collections.Generic;
using FistVR;

namespace StashBoard
{
	/// <summary>
	/// Round classes (which round of a caliber: FMJ, AP, a mod's own ...). The vault keeps the rounds in chambers, magazines,
	/// clips and palmed stacks as class numbers. A class that no round type has (its ammo mod is not installed, or the mod
	/// changed its number) makes the game's loader throw KeyNotFoundException (AM.GetRoundMesh / GetRoundSelfPrefab) and stop
	/// half way (docs/dev/game-notes.md). The item ID check does not see it, as the gun and the magazine may be the game's own,
	/// so it is looked for here: the item is shown as missing a mod (yellow card) instead of the loader failing (orange).
	/// Kuromi's report (1.3.2, 2026-12-09): 9x19mm TQR+P of Non Lethal Rounds (class -5313) in an M9A1 magazine in a backpack,
	/// in a profile without that mod; seen again in Test_3 on 2026-12-11.
	/// Only a class that is in no round type at all is caught. The data does not say an element's round type, and a wrong guess
	/// would keep an item that loads fine from loading. A class that some other type has still stops the loader (orange card).
	/// The mod a class comes from is learned where it is installed (ModNames.LearnRounds, key "RC:class").
	/// </summary>
	internal static class RoundClasses
	{
		public const string Prefix = "RC:";

		private static HashSet<int> _known; // every class some round type has
		private static int _builtFor = -1;  // IM.OD count it was built for (mods add items and rounds together)

		/// <summary>The round types' classes (AM.STypeDic); null if the game has none (yet) or they cannot be read.</summary>
		public static Dictionary<FireArmRoundType, Dictionary<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass>> Types()
		{
			try { return AM.STypeDic; }
			catch (Exception) { return null; }
		}

		/// <summary>Adds "RC:class" to <paramref name="absent"/> for every stored round class no round type has.</summary>
		public static void AddAbsent(VaultFile vf, List<string> absent)
		{
			if (vf == null || vf.Objects == null) return;
			HashSet<int> known = Known();
			if (known == null) return; // cannot tell: leave it to the loader
			foreach (VaultObject vo in vf.Objects)
			{
				if (vo == null || vo.Elements == null) continue;
				foreach (VaultElement el in vo.Elements)
				{
					if (el == null) continue;
					Check(el.LoadedRoundsInChambers, known, absent);
					Check(el.LoadedRoundsInMag, known, absent);
				}
			}
		}

		private static void Check(List<FireArmRoundClass> rounds, HashSet<int> known, List<string> absent)
		{
			if (rounds == null) return;
			foreach (FireArmRoundClass c in rounds)
			{
				if (known.Contains((int)c)) continue;
				string id = Prefix + (int)c;
				if (!absent.Contains(id)) absent.Add(id);
			}
		}

		private static HashSet<int> Known()
		{
			int od = IM.OD != null ? IM.OD.Count : 0;
			if (_known != null && od == _builtFor) return _known;
			Dictionary<FireArmRoundType, Dictionary<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass>> types = Types();
			if (types == null || types.Count == 0) return null;
			HashSet<int> set = new HashSet<int>();
			foreach (KeyValuePair<FireArmRoundType, Dictionary<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass>> t in types)
				if (t.Value != null)
					foreach (FireArmRoundClass c in t.Value.Keys) set.Add((int)c);
			if (set.Count == 0) return null;
			_known = set;
			_builtFor = od;
			return set;
		}
	}
}
