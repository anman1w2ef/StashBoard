using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// "EFT like" rounds per slot, per caliber, in steps of 5. Calibers EFT has use EFT's current stack sizes
	/// (patch 1.0.2.0 values, read from the game's item data); the others are set by the EFT caliber closest in size.
	/// 1 = not stackable (rockets, grenades, cannon shells and other big rounds).
	/// Calibers not listed (mods, unknown ones) are set from the round's measured size.
	/// Whatever the number, a round that takes more than one cell is not stacked (Board.OverOneCell).
	/// </summary>
	internal static class AmmoStacks
	{
		private static readonly Dictionary<int, float> Diameters = new Dictionary<int, float>();

		/// <summary>
		/// Thickness of a round in mm (the larger of its two short sides, from its meshes, not the rounds held with it),
		/// in the round's own units, so the board's size does not matter. 0 if unknown. Kept per caliber.
		/// </summary>
		public static float DiameterMm(FVRFireArmRound r)
		{
			if (r == null) return 0f;
			int key = (int)r.RoundType;
			float d;
			if (Diameters.TryGetValue(key, out d)) return d;
			d = 0f;
			try
			{
				HashSet<Transform> proxies = new HashSet<Transform>();
				if (r.ProxyRounds != null)
					foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds)
						if (p != null && p.GO != null) proxies.Add(p.GO.transform);
				Transform root = r.transform;
				Bounds b = new Bounds(Vector3.zero, Vector3.zero);
				bool any = false;
				foreach (MeshFilter mf in r.GetComponentsInChildren<MeshFilter>())
				{
					if (mf.sharedMesh == null) continue;
					bool skip = false;
					for (Transform t = mf.transform; t != null && t != root; t = t.parent) if (proxies.Contains(t)) { skip = true; break; }
					if (skip) continue;
					Bounds mb = mf.sharedMesh.bounds;
					for (int i = 0; i < 8; i++)
					{
						Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
						Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(c));
						if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
						else b.Encapsulate(p);
					}
				}
				if (any)
				{
					float[] s = { b.size.x, b.size.y, b.size.z };
					System.Array.Sort(s);
					d = s[1] * 1000f; // the middle one: the round's thickness (the longest is its length)
				}
			}
			catch (System.Exception) { d = 0f; }
			if (d > 0f) Diameters[key] = d;
			return d;
		}

		/// <summary>Most rounds one slot holds (any mode).</summary>
		public const int MaxPerSlot = 999;

		private static readonly Dictionary<string, int> Table = new Dictionary<string, int>();
		private static readonly Dictionary<int, int> Measured = new Dictionary<int, int>();

		private static void Set(int n, params string[] names)
		{
			foreach (string s in names) Table[s] = n;
		}

		static AmmoStacks()
		{
			// Smaller than 9x19: more per slot (about the same space as 100 rounds of 9x19)
			Set(500, "a177Pellet");
			Set(250, "a22Short");
			Set(200, "a22_LR", "a22Long");
			Set(150, "a22WinchesterMagnum", "a25_ACP", "a32ACP", "a32Rimfire", "a41_Short", "a545x18mm", "a5mmBergmann", "a7x20mmNambu",
				"mf_5mmRivet");
			Set(120, "a380_ACP", "a765x20mmLongue", "a38Rimfire", "a41Volcanic");
			// Pistol / PDW: EFT 9x19, 9x18, 9x21, 7.62x25, .45 ACP, 4.6x30, 5.7x28 = 100
			Set(100, "a38ACP", "a9_19_Parabellum", "a9_18_Makarov", "a9x21mmGyurza", "a9mmSteyr", "a9mmBelgian", "a762_25_Tokarev",
				"a763x25mmMauser", "a765x25mmBorchardt", "a45_ACP", "a455WebleyAuto", "a40_SW", "a10mmAuto",
				"a357Sig", "a46x30mm", "a57x28mm", "a65CBJ", "a7_5FK", "a8x22mmNambu", "a8mmRoth", "a8mmBergmann", "a44Rimfire",
				"mf_11mmMannChevski", "mf_10_1mmShhhh");
			// Revolver / magnum pistol: EFT .357 Magnum = 60, .50 AE = 50
			Set(60, "a38Special", "a357_Magnum", "a762x38mmR", "a455Webley", "a44_40Winchester", "a38Tround");
			Set(50, "a44_Magnum", "a45_Colt", "a50ActionExpress", "a50_Remington_BP");
			Set(40, "a454Casull");
			Set(30, "a500SW");
			// Intermediate: EFT 5.45x39, 5.56x45, 5.8x42 = 80; 7.62x39, 9x39, .300 BLK, .366 TKM = 70
			Set(80, "a545_39_Soviet", "a556_45_Nato", "a58x42mm", "a22_250", "a17Hornet", "a22Hornet", "a30Carbine", "a47x33mm");
			Set(70, "a762_39_Soviet", "a792x33mmKurz", "a9x39mm", "a300Blackout", "a762x42mm", "a762x36mm");
			Set(60, "a280British");
			// Full power: EFT 7.62x51, .308, 6.8x51 = 50; 7.62x54R = 40
			Set(50, "a308_Winchester", "a762_51_Nato", "a243Winchester", "a35Remington");
			Set(40, "a762_54_Mosin", "a3006_Springfield", "a792x57mmMauser", "a303British", "a75x54mmFrench", "a7_5Swiss",
				"a6_5Swedish", "a65x52mmCarcano", "a7_7x58mmAriska", "a8mmLebel");
			Set(30, "a577_450_MH", "a45_70_Govt");
			Set(20, "a45_110Sharps");
			// Magnum rifle: EFT .338 LM, 12.7x55, 9.3x64 = 30
			Set(30, "a300_Winchester_Magnum", "a338Lapua");
			Set(20, "a408Cheytac");
			// Anti-materiel: EFT 12.7x99 (.50 BMG) = 15
			Set(15, "a50_BMG", "a127_108_AntiMaterial");
			Set(10, "a145_114_AntiMaterial", "acal55boys", "a13_2mmTuF");
			// Shotgun: EFT 12/70 = 25, 20/70 = 35, 23x75 (KS-23) = 15
			Set(25, "a12g_Shotgun", "a12GaugeBelted", "mf_13Gauge");
			Set(30, "a12gaugeShort", "a16Gauge");
			Set(35, "a20g_Shotgun");
			Set(40, "a410");
			Set(20, "a10gauge");
			Set(15, "a8g_Shotgun", "a23x75mmR", "mf_7GaugeStout");
			Set(5, "a3gauge", "a27x90mm", "a35x32mm",
				"a40_46_Grenade", "a40x53mmGrenade", "a37mmGrenade", "a40mmCaseless"); // 40 mm grenades and the like: 5
			// Not stackable: rockets, mortar, cannon and other big or special rounds
			Set(1, "aSturmPistole",
				"aRPG7Rocket", "aM1A1Rocket", "aPanzerSchreckRocket", "aM72Rocket", "aPanzerFaust3", "a84mmCG", "a67mmGrocket",
				"aPiatBomb", "aRemoteMissile", "a60mmMortar", "a106_25mmR", "a20x82mm", "aCannon367Inch",
				"mf_rocket", "mf_42mmNade", "mf_StickyShell", "mf_50mmFlare", "mf_2Gauge",
				"aGrappleBolt", "aPlungerShell", "aRailPotate", "a50mmPotato", "aFlameThrowerFuel", "aDarkMatterLemon");
		}

		/// <summary>Rounds per slot for this round in "EFT like" mode (1 = not stackable).</summary>
		public static int For(FVRFireArmRound r, float realScale, string caliberName)
		{
			if (r == null) return 1;
			int n;
			if (Table.TryGetValue(r.RoundType.ToString(), out n)) return n;
			int key = (int)r.RoundType;
			if (Measured.TryGetValue(key, out n)) return n;
			string how;
			if (FromName(caliberName, out n)) how = "from its caliber (" + caliberName + ")";
			else
			{
				n = FromSize(r, realScale);
				how = "from its size";
			}
			Measured[key] = n;
			StashBoardPlugin.Detail("Ammo: " + r.RoundType + " (" + caliberName + ") is not in the EFT list; " + n + " per slot " + how + ".");
			return n;
		}

		private static readonly System.Text.RegularExpressions.Regex Dims =
			new System.Text.RegularExpressions.Regex(@"(\d+(?:[.,]\d+)?)\s*[xX\u00D7]\s*(\d+(?:[.,]\d+)?)");

		/// <summary>
		/// Big calibers named "A x B mm" (diameter x case length), mods too: 30 - 45 mm with a case up to 60 mm 5 (40x46,
		/// 40x53, 35x32 grenades), bigger 1; 20 - 29 mm 10 (5 if the case is 80 mm or longer): 25x59 10, 27x90 5.
		/// Smaller ones: no answer.
		/// </summary>
		private static bool FromName(string name, out int n)
		{
			n = 0;
			if (string.IsNullOrEmpty(name)) return false;
			System.Text.RegularExpressions.Match m = Dims.Match(name);
			if (!m.Success) return false;
			float d, len;
			if (!float.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return false;
			if (!float.TryParse(m.Groups[2].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out len)) return false;
			if (d < 20f) return false;
			if (d >= 30f) n = d <= 45f && len <= 60f ? 5 : 1;
			else n = len >= 80f ? 5 : 10;
			return true;
		}

		/// <summary>From the round's size (length x diameter^2), with the steps the EFT calibers follow.</summary>
		private static int FromSize(FVRFireArmRound r, float realScale)
		{
			try
			{
				Bounds b = new Bounds(Vector3.zero, Vector3.zero);
				bool any = false;
				HashSet<Transform> proxies = new HashSet<Transform>();
				if (r.ProxyRounds != null)
					foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds)
						if (p != null && p.GO != null) proxies.Add(p.GO.transform);
				Matrix4x4 inv = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one).inverse;
				foreach (MeshFilter mf in r.GetComponentsInChildren<MeshFilter>())
				{
					if (mf.sharedMesh == null) continue;
					bool skip = false;
					for (Transform t = mf.transform; t != null && t != r.transform; t = t.parent) if (proxies.Contains(t)) { skip = true; break; }
					if (skip) continue;
					Bounds mb = mf.sharedMesh.bounds;
					Matrix4x4 m = inv * mf.transform.localToWorldMatrix;
					for (int i = 0; i < 8; i++)
					{
						Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
						Vector3 w = m.MultiplyPoint3x4(c);
						if (!any) { b = new Bounds(w, Vector3.zero); any = true; }
						else b.Encapsulate(w);
					}
				}
				if (!any) return 1;
				float[] d = { b.size.x, b.size.y, b.size.z };
				Array.Sort(d);
				float s = realScale > 1e-4f ? 1000f / realScale : 1000f; // mm at real size
				float len = d[2] * s, dia = d[1] * s;
				if (len > 150f || dia > 30f) return 1;
				float v = len * dia * dia;
				// smaller than 9x19 (about 3000 mm3): as many as take the space of 100 rounds of 9x19, in steps of 5 (up to 500)
				if (v < 2600f) return Mathf.Clamp(Mathf.RoundToInt(3000f * 100f / Mathf.Max(v, 1f) / 5f) * 5, 100, MaxPerSlot);
				if (v < 4500f) return 100;
				if (v < 6500f) return 80;
				if (v < 9000f) return 70;
				if (v < 12000f) return 50;
				if (v < 18000f) return 40;
				if (v < 26000f) return 30;
				if (v < 40000f) return 25;
				if (v < 70000f) return 15;
				return 1;
			}
			catch (Exception)
			{
				return 1;
			}
		}
	}
}
