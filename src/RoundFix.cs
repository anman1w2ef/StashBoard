using System;
using System.Collections.Generic;
using FistVR;
using HarmonyLib;

namespace StashBoard
{
	/// <summary>
	/// Rounds in stripper clips and speedloaders that StashBoard's items come back with.
	///
	/// The game's Vault loader makes a clip from its prefab, which is full (FVRFireArmClip.Awake loads the default rounds),
	/// and then puts the stored rounds into it - but only when there are any. So an empty clip came back full: stored, the
	/// page shown again, taken out, it gave free rounds. The same check is there for speedloaders, whose chambers also keep
	/// whatever the prefab has in them when fewer rounds are stored than they hold.
	/// A partly filled clip did not come back at all: FVRFireArmClip.ReloadClipWithList starts at (stored - capacity), a
	/// negative place in the list, and the loader stops with ArgumentOutOfRangeException.
	///
	/// While the loader builds an item for StashBoard (MountFix.Active), clips and speedloaders start empty and get exactly
	/// the stored rounds. Other vault loads (the game's own Vault, scene saves) and spawned clips are left alone.
	/// Magazines are fine: the loader always sets theirs.
	/// </summary>
	internal static class RoundFixPatches
	{
		[HarmonyPatch(typeof(FVRFireArmClip), "Awake")]
		[HarmonyPostfix]
		private static void ClipAwakePostfix(FVRFireArmClip __instance)
		{
			// Only the item the loader itself makes (no parent yet), not a clip that is part of something else
			if (!MountFix.Active || __instance.transform.parent != null) return;
			try { __instance.ForceEmpty(); }
			catch (Exception ex) { StashBoardPlugin.Detail("Emptying " + __instance.name + " before loading its rounds failed: " + ex.Message); }
		}

		[HarmonyPatch(typeof(FVRFireArmClip), "ReloadClipWithList")]
		[HarmonyPrefix]
		private static bool ReloadClipPrefix(FVRFireArmClip __instance, List<FireArmRoundClass> __0)
		{
			if (!MountFix.Active || __0 == null || __0.Count >= __instance.m_capacity) return true;
			__instance.m_numRounds = 0;
			foreach (FireArmRoundClass c in __0) __instance.AddRound(c, false, false);
			__instance.UpdateBulletDisplay();
			return false;
		}

		[HarmonyPatch(typeof(SpeedloaderChamber), "Awake")]
		[HarmonyPostfix]
		private static void SpeedloaderChamberAwakePostfix(SpeedloaderChamber __instance)
		{
			if (!MountFix.Active || __instance.transform.root.GetComponent<Speedloader>() == null) return;
			try
			{
				__instance.IsSpent = false;
				__instance.Unload();
			}
			catch (Exception ex) { StashBoardPlugin.Detail("Emptying " + __instance.name + " before loading its rounds failed: " + ex.Message); }
		}
	}
}
