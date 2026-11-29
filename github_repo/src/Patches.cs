using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using FistVR;
using HarmonyLib;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Items shown on an open board are real objects in the scene, but their data already lives in the stash.
	/// When the game scans the scene for a save (Vault scene save, which SafehouseProgression uses),
	/// hide them for the duration of the scan so they are not saved a second time.
	/// (They are also parented to the board, which the vanilla scan already skips.)
	/// </summary>
	internal static class VaultScanPatches
	{
		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInScene")]
		[HarmonyPrefix]
		private static void ScanScenePrefix()
		{
			Board.SetDisplayedActive(false);
		}

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInScene")]
		[HarmonyFinalizer]
		private static Exception ScanSceneFinalizer(Exception __exception)
		{
			Board.SetDisplayedActive(true);
			return __exception;
		}

		/// <summary>
		/// Close the board before the scene changes, so changes made to items while they were on the board
		/// (for example a magazine taken out) are written back to the stash first.
		/// </summary>
		[HarmonyPatch(typeof(SteamVR_LoadLevel), "Begin")]
		[HarmonyPrefix]
		private static void LoadLevelPrefix()
		{
			try
			{
				Board.CancelPendingOpen(); // a board waiting to be opened from a save belongs to the scene being left
				Board.CloseAll();
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Closing the board before scene change failed: " + ex);
			}
		}
	}

	/// <summary>
	/// Letting go of a palmed stack of rounds normally splits it into single rounds. Over the board
	/// (a free place, a stack of the same rounds, or the bin) keep it together, so the whole stack is stored.
	/// </summary>
	internal static class RoundPatches
	{
		private static readonly FieldInfo DumpFlag = typeof(FVRFireArmRound).GetField("m_proxyDumpFlag", BindingFlags.Instance | BindingFlags.NonPublic);

		/// <summary>
		/// B / Y (touchpad up) with rounds in the hand over the board's grid: one round goes into the slot under the hand.
		/// If that slot cannot take it (full stack, other item), the game's own action runs (the round is dropped / handed over).
		/// </summary>
		[HarmonyPatch(typeof(FVRFireArmRound), "UpdateInteraction")]
		[HarmonyPrefix]
		private static bool UpdateInteractionPrefix(FVRFireArmRound __instance, FVRViveHand hand, out int __state)
		{
			__state = 0;
			int r = 0;
			try
			{
				if (hand == null) return true;
				foreach (Board b in Board.All)
				{
					if (b == null || !b.IsOpen) continue;
					r = b.TryInsertHeldRound(__instance, hand);
					if (r != 0) break;
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Putting a round into the stash failed: " + ex.Message);
				return true;
			}
			if (r == 0) return true;
			if (r == 2)
			{
				// The round itself left the hand: skip the game's code for it this frame, and the press is used up
				hand.Input.BYButtonDown = false;
				hand.Input.TouchpadDown = false;
				return false;
			}
			if (hand.Input.BYButtonDown) __state |= 1;
			if (hand.Input.TouchpadDown) __state |= 2;
			hand.Input.BYButtonDown = false;
			hand.Input.TouchpadDown = false;
			return true;
		}

		[HarmonyPatch(typeof(FVRFireArmRound), "UpdateInteraction")]
		[HarmonyPostfix]
		private static void UpdateInteractionPostfix(FVRViveHand hand, int __state)
		{
			if (__state == 0 || hand == null) return;
			if ((__state & 1) != 0) hand.Input.BYButtonDown = true;
			if ((__state & 2) != 0) hand.Input.TouchpadDown = true;
		}

		[HarmonyPatch(typeof(FVRFireArmRound), "EndInteraction")]
		[HarmonyPrefix]
		private static void EndInteractionPrefix(FVRFireArmRound __instance)
		{
			try
			{
				if (DumpFlag == null || __instance == null) return;
				if (__instance.ProxyRounds == null || __instance.ProxyRounds.Count == 0) return;
				foreach (Board b in Board.All)
					if (b != null && b.IsOpen && b.KeepStackOnRelease(__instance)) { DumpFlag.SetValue(__instance, false); break; }
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Round stack check failed: " + ex.Message);
			}
		}
	}

	/// <summary>
	/// B / Y (or touchpad up) on a held magazine normally ejects one round. Over the board's grid, the round goes
	/// into the stash instead (added to a stack of the same rounds, or a new stack), and the game's own eject is skipped.
	/// </summary>
	internal static class MagazinePatches
	{
		[HarmonyPatch(typeof(FVRFireArmMagazine), "UpdateInteraction")]
		[HarmonyPrefix]
		private static void UpdateInteractionPrefix(FVRFireArmMagazine __instance, FVRViveHand hand, out int __state)
		{
			__state = 0;
			try
			{
				if (hand == null) return;
				bool used = false;
				foreach (Board b in Board.All)
					if (b != null && b.IsOpen && b.TryUnloadRound(__instance, hand)) { used = true; break; }
				if (!used) return;
				// Hide this press from the game's own code for this call (restored right after)
				if (hand.Input.BYButtonDown) __state |= 1;
				if (hand.Input.TouchpadDown) __state |= 2;
				hand.Input.BYButtonDown = false;
				hand.Input.TouchpadDown = false;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Unloading into the stash failed: " + ex.Message);
			}
		}

		[HarmonyPatch(typeof(FVRFireArmMagazine), "UpdateInteraction")]
		[HarmonyPostfix]
		private static void UpdateInteractionPostfix(FVRViveHand hand, int __state)
		{
			if (__state == 0 || hand == null) return;
			if ((__state & 1) != 0) hand.Input.BYButtonDown = true;
			if ((__state & 2) != 0) hand.Input.TouchpadDown = true;
		}
	}

	/// <summary>
	/// The game's grab laser (B / Y, or touchpad press) only looks 3 m ahead. While the board is open it also finds the board's
	/// items farther away (up to the board's pointer reach); anything else keeps the game's 3 m.
	/// The game's own cast is left as it is (other mods look for it, e.g. Mr.Zippy): only its result is checked afterwards,
	/// and this runs after other mods' changes to the same code.
	/// </summary>
	internal static class GrabLaserPatches
	{
		[HarmonyPatch(typeof(FVRViveHand), "Update")]
		[HarmonyTranspiler]
		[HarmonyPriority(Priority.Last)]
		private static IEnumerable<CodeInstruction> UpdateTranspiler(IEnumerable<CodeInstruction> instructions)
		{
			List<CodeInstruction> list = new List<CodeInstruction>(instructions);
			MethodInfo mine = typeof(GrabLaserPatches).GetMethod("AfterGrabCast", BindingFlags.Static | BindingFlags.Public);
			int maskAt = -1, found = 0;
			for (int i = 0; i < list.Count; i++)
			{
				FieldInfo f = list[i].operand as FieldInfo;
				if (list[i].opcode == OpCodes.Ldfld && f != null && f.Name == "GrabLaserMask" && f.DeclaringType == typeof(FVRViveHand)) { maskAt = i; found++; }
			}
			int at = -1;
			if (found == 1)
			{
				// the first test after the mask: the cast's result (a call returning bool just before it)
				for (int i = maskAt + 1; i < list.Count && i < maskAt + 16; i++)
				{
					OpCode op = list[i].opcode;
					if (op != OpCodes.Brfalse && op != OpCodes.Brfalse_S && op != OpCodes.Brtrue && op != OpCodes.Brtrue_S) continue;
					MethodInfo m = list[i - 1].operand as MethodInfo;
					if ((list[i - 1].opcode == OpCodes.Call || list[i - 1].opcode == OpCodes.Callvirt) && m != null && m.ReturnType == typeof(bool)) at = i;
					break;
				}
			}
			if (at < 0 || mine == null)
			{
				StashBoardPlugin.Log.LogWarning("Grab laser: the game's cast was not found (" + found + " mask use(s)); the laser reaches 3 m as usual.");
				return list;
			}
			CodeInstruction self = new CodeInstruction(OpCodes.Ldarg_0, null);
			CodeInstruction call = new CodeInstruction(OpCodes.Call, mine);
			self.labels.AddRange(list[at].labels); // a jump to the test goes through the check too
			list[at].labels.Clear();
			list.Insert(at, call);
			list.Insert(at, self);
			StashBoardPlugin.Detail("Grab laser: reaches the board's items up to " + Board.FarReach + " m (checked after the game's cast).");
			return list;
		}

		private static FieldInfo _grabHit;
		private static bool _grabHitLooked;

		/// <summary>The game's 3 m cast found nothing: a longer cast that only counts the board's items.</summary>
		public static bool AfterGrabCast(bool hit, FVRViveHand hand)
		{
			if (hit || hand == null) return hit;
			if (Board.All.Count == 0) return false;
			try
			{
				if (!_grabHitLooked)
				{
					_grabHitLooked = true;
					_grabHit = typeof(FVRViveHand).GetField("m_grabHit", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
					if (_grabHit == null) StashBoardPlugin.Log.LogWarning("Grab laser: the hand's hit field was not found; the laser reaches 3 m as usual.");
				}
				if (_grabHit == null) return false;
				Vector3 origin = hand.Input.OneEuroPointingPos;
				Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
				RaycastHit far;
				if (!Physics.Raycast(origin, dir, out far, Board.FarReach, hand.GrabLaserMask, QueryTriggerInteraction.Collide)) return false;
				if (!Board.IsShownItemAnywhere(far.collider)) return false;
				_grabHit.SetValue(hand, far);
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		}
	}

	/// <summary>
	/// The board is saved with the scene like a normal object: a scene save (the game's, SafehouseProgression, SceneSaveEverywhere)
	/// made while the board is open stores where it is; loading that save opens it there again.
	/// It is stored as an extra entry the game itself skips (unknown item), so a save stays loadable without StashBoard.
	/// </summary>
	internal static class SceneSavePatches
	{
		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInScene")]
		[HarmonyPostfix]
		private static void ScanScenePostfix(VaultFile file)
		{
			try
			{
				if (file != null)
					foreach (Board b in Board.All)
						if (b != null && b.IsOpen) b.AddSaveMarker(file);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not save the board with the scene: " + ex.Message);
			}
		}

		[HarmonyPatch(typeof(VaultSystem), "SpawnVaultFile")]
		[HarmonyPrefix]
		private static void SpawnVaultFilePrefix(VaultFile f, bool clearScene)
		{
			try { Board.ReadSaveMarker(f, true, clearScene); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not read the board from the save: " + ex.Message); }
		}

		[HarmonyPatch(typeof(VaultSystem), "SpawnVaultFileRoutine")]
		[HarmonyPrefix]
		private static void SpawnRoutinePrefix(VaultFile f)
		{
			try { Board.ReadSaveMarker(f, false, false); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not read the board from the save: " + ex.Message); }
		}
	}
}
