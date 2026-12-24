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
			Board.ViseBeforeSceneScan(); // the vise's platform and gun are in the stash: the gun on it is hidden too
			Board.SetDisplayedActive(false);
		}

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInScene")]
		[HarmonyFinalizer]
		private static Exception ScanSceneFinalizer(Exception __exception)
		{
			Board.SetDisplayedActive(true);
			Board.ViseAfterSceneScan();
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
				Board.RememberForSceneSave(); // the scene may still be saved before it is gone
				Board.CancelPendingOpen("the scene changes"); // a board waiting to be opened from a save belongs to the scene being left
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
		/// B / Y (touchpad up) with rounds in the hand over the board's grid: one round goes into the slot under the hand
		/// (in front of the AMMO tab: into its set).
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
	/// B / Y (or touchpad up) on a held magazine, clip or speedloader normally ejects one round. Over the board's grid, or in front of
	/// its AMMO tab, the round goes into the stash instead, and the game's own eject is skipped.
	/// </summary>
	internal static class MagazinePatches
	{
		[HarmonyPatch(typeof(FVRFireArmMagazine), "UpdateInteraction")]
		[HarmonyPrefix]
		private static void UpdateInteractionPrefix(FVRFireArmMagazine __instance, FVRViveHand hand, out int __state)
		{
			__state = Unload(__instance, hand);
		}

		[HarmonyPatch(typeof(FVRFireArmMagazine), "UpdateInteraction")]
		[HarmonyPostfix]
		private static void UpdateInteractionPostfix(FVRViveHand hand, int __state)
		{
			Restore(hand, __state);
		}

		/// <summary>B / Y at a board: one round into the stash. The press is then hidden from the game's own code for this call; returns which (for Restore).</summary>
		internal static int Unload(FVRPhysicalObject o, FVRViveHand hand)
		{
			int state = 0;
			try
			{
				if (hand == null) return 0;
				bool used = false;
				foreach (Board b in Board.All)
					if (b != null && b.IsOpen && b.TryUnloadRound(o, hand)) { used = true; break; }
				if (!used) return 0;
				if (hand.Input.BYButtonDown) state |= 1;
				if (hand.Input.TouchpadDown) state |= 2;
				hand.Input.BYButtonDown = false;
				hand.Input.TouchpadDown = false;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Unloading into the stash failed: " + ex.Message);
			}
			return state;
		}

		internal static void Restore(FVRViveHand hand, int state)
		{
			if (state == 0 || hand == null) return;
			if ((state & 1) != 0) hand.Input.BYButtonDown = true;
			if ((state & 2) != 0) hand.Input.TouchpadDown = true;
		}
	}

	/// <summary>The same for clips.</summary>
	internal static class ClipPatches
	{
		[HarmonyPatch(typeof(FVRFireArmClip), "UpdateInteraction")]
		[HarmonyPrefix]
		private static void UpdateInteractionPrefix(FVRFireArmClip __instance, FVRViveHand hand, out int __state)
		{
			__state = MagazinePatches.Unload(__instance, hand);
		}

		[HarmonyPatch(typeof(FVRFireArmClip), "UpdateInteraction")]
		[HarmonyPostfix]
		private static void UpdateInteractionPostfix(FVRViveHand hand, int __state)
		{
			MagazinePatches.Restore(hand, __state);
		}
	}

	/// <summary>The same for speedloaders.</summary>
	internal static class SpeedloaderPatches
	{
		[HarmonyPatch(typeof(Speedloader), "UpdateInteraction")]
		[HarmonyPrefix]
		private static void UpdateInteractionPrefix(Speedloader __instance, FVRViveHand hand, out int __state)
		{
			__state = MagazinePatches.Unload(__instance, hand);
		}

		[HarmonyPatch(typeof(Speedloader), "UpdateInteraction")]
		[HarmonyPostfix]
		private static void UpdateInteractionPostfix(FVRViveHand hand, int __state)
		{
			MagazinePatches.Restore(hand, __state);
		}
	}

	/// <summary>
	/// The game's grab laser (B / Y, or touchpad press) only looks 3 m ahead. While the board is open it also finds the board's
	/// items farther away (up to the board's pointer reach) and ends on the board when the board is in front; anything else keeps
	/// the game's 3 m.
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
		// Direct access to the hand's hit (FieldInfo.GetValue / SetValue would box the struct every frame); null: FieldInfo is used
		private static Func<FVRViveHand, RaycastHit> _getGrabHit;
		private static Action<FVRViveHand, RaycastHit> _setGrabHit;

		private static void MakeGrabHitAccess(FieldInfo f)
		{
			try
			{
				DynamicMethod get = new DynamicMethod("StashBoard_GetGrabHit", typeof(RaycastHit), new[] { typeof(FVRViveHand) }, typeof(FVRViveHand), true);
				ILGenerator il = get.GetILGenerator();
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldfld, f);
				il.Emit(OpCodes.Ret);
				DynamicMethod set = new DynamicMethod("StashBoard_SetGrabHit", null, new[] { typeof(FVRViveHand), typeof(RaycastHit) }, typeof(FVRViveHand), true);
				il = set.GetILGenerator();
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Ldarg_1);
				il.Emit(OpCodes.Stfld, f);
				il.Emit(OpCodes.Ret);
				_getGrabHit = (Func<FVRViveHand, RaycastHit>)get.CreateDelegate(typeof(Func<FVRViveHand, RaycastHit>));
				_setGrabHit = (Action<FVRViveHand, RaycastHit>)set.CreateDelegate(typeof(Action<FVRViveHand, RaycastHit>));
			}
			catch (Exception ex)
			{
				_getGrabHit = null;
				_setGrabHit = null;
				StashBoardPlugin.Detail("Grab laser: direct access to the hand's hit not made (" + ex.Message + "); using reflection.");
			}
		}

		/// <summary>
		/// After the game's 3 m cast. Nothing found: a longer cast that only counts the board's items. Then the board decides where the
		/// laser ends (Board.GrabLaserOnBoard): on the board when it is in front of what was found (red on its face, blue on an
		/// item), nothing right in front of a grid (taking by hand comes first).
		/// </summary>
		public static bool AfterGrabCast(bool hit, FVRViveHand hand)
		{
			if (hand == null || Board.All.Count == 0) return hit;
			try
			{
				if (!_grabHitLooked)
				{
					_grabHitLooked = true;
					_grabHit = typeof(FVRViveHand).GetField("m_grabHit", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
					if (_grabHit == null) StashBoardPlugin.Log.LogWarning("Grab laser: the hand's hit field was not found; the laser reaches 3 m as usual.");
					else if (_grabHit.FieldType == typeof(RaycastHit)) MakeGrabHitAccess(_grabHit);
				}
				if (_grabHit == null) return hit;
				RaycastHit cur = !hit ? default(RaycastHit) : _getGrabHit != null ? _getGrabHit(hand) : (RaycastHit)_grabHit.GetValue(hand);
				if (!hit)
				{
					Vector3 origin = hand.Input.OneEuroPointingPos;
					Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
					RaycastHit far;
					if (Physics.Raycast(origin, dir, out far, Board.FarReach, hand.GrabLaserMask, QueryTriggerInteraction.Collide) && Board.IsShownItemAnywhere(far.collider))
					{
						cur = far;
						hit = true;
					}
				}
				RaycastHit use;
				bool ok = Board.GrabLaserOnBoard(hand, hit, cur, out use);
				if (ok) ok = Board.GrabLaserWholeItem(hand, ref use); // a part of a stored item: the whole item, or nothing
				if (ok)
				{
					if (_setGrabHit != null) _setGrabHit(hand, use);
					else _grabHit.SetValue(hand, use);
				}
				return ok;
			}
			catch (Exception)
			{
				return hit;
			}
		}
	}

	/// <summary>
	/// An item on a board is taken as a whole (Board.WholeItemFor): a hand reaching one of its parts (or what is in its slots) gets
	/// the whole item, its parts are not poked, and a bag's slots stay closed.
	/// </summary>
	internal static class WholeItemPatches
	{
		[HarmonyPatch(typeof(FVRViveHand), "set_ClosestPossibleInteractable")]
		[HarmonyPrefix]
		private static void SetClosestPrefix(ref FVRInteractiveObject value)
		{
			if ((object)value == null || Board.All.Count == 0) return;
			try { value = Board.WholeItemFor(value); }
			catch (Exception) { /* as the game */ }
		}

		[HarmonyPatch(typeof(FVRViveHand), "TestCollider")]
		[HarmonyPrefix]
		private static bool TestColliderPrefix(Collider collider, bool isEnter)
		{
			if (!isEnter || Board.All.Count == 0) return true;
			try { return !Board.NoPoke(collider); }
			catch (Exception) { return true; }
		}

		[HarmonyPatch(typeof(PlayerBackPack), "SetUsable")]
		[HarmonyPrefix]
		private static void BackPackUsablePrefix(PlayerBackPack __instance, ref bool b)
		{
			if (!b || Board.All.Count == 0) return;
			try { if (Board.KeepBagClosed(__instance)) b = false; }
			catch (Exception) { /* as the game */ }
		}

		[HarmonyPatch(typeof(FVRViveHand), "HandTriggerExit")]
		[HarmonyPrefix]
		private static void TriggerExitPrefix(FVRViveHand __instance, Collider collider)
		{
			if (Board.All.Count == 0) return;
			try { Board.PartLeft(__instance, collider); }
			catch (Exception) { /* as the game */ }
		}
	}

	/// <summary>
	/// A round or speedloader does not go into an item on a board, nor from the board into something held, and a held round does
	/// not take one from the board into its stack by the game's own palming (Board.NoPlug; the other ways in: Board.ClosePlugs).
	/// </summary>
	internal static class PlugPatches
	{
		[HarmonyPatch(typeof(FVRFireArmRound), "OnTriggerEnter")]
		[HarmonyPrefix]
		private static bool RoundPrefix(FVRFireArmRound __instance, Collider collider)
		{
			try { return !Board.NoPlug(__instance, collider); }
			catch (Exception) { return true; }
		}

		[HarmonyPatch(typeof(Speedloader), "OnTriggerEnter")]
		[HarmonyPrefix]
		private static bool SpeedloaderPrefix(Speedloader __instance, Collider c)
		{
			try { return !Board.NoPlug(__instance, c); }
			catch (Exception) { return true; }
		}
	}

	/// <summary>
	/// After each hand's update: the board's pointer (OPTIONS > GENERAL > POINTER). The game's always-on pointer is hidden
	/// on the board while not used there; with the grab laser's button held (the game turns its pointer off then) the board points
	/// by itself, so an item's name shows and the grip takes it.
	/// </summary>
	internal static class PointerPatches
	{
		[HarmonyPatch(typeof(FVRViveHand), "Update")]
		[HarmonyPostfix]
		private static void UpdatePostfix(FVRViveHand __instance)
		{
			try { Board.AfterHandUpdate(__instance); }
			catch (Exception ex) { Board.PointerFailed(ex); }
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
				Board.AddRememberedMarkers(file);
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

	/// <summary>
	/// Items on a board take no damage: a round struck hard (a tomahawk on its primer) would cook off and be destroyed, a jerry
	/// can, Molotov, banger or lit fuse could go off. Patched by hand: every item class of the game with its own Damage, and the parts
	/// of items that take damage themselves (fuses, match heads ...). Items of other mods that are game classes (rounds, cans ...)
	/// are covered too.
	/// </summary>
	internal static class DamagePatches
	{
		private static readonly string[] ItemParts =
		{
			"FVRFuse", "FVRFuseContact", "FVRMatchhead", "HairsprayIgnitionTrigger", "BangSnapFlameTrigger", "FlintlockFlashPan",
			"FlintlockDamageableSensor", "MF2_StickyBomb", "MF2_Demonade", "PyroSplodeyPack", "CannonFiringSensor", "HandgunGiantFiringPin",
			"SimpleLauncherFireOnDamage"
		};

		/// <summary>Returns how many Damage methods were patched.</summary>
		public static int Apply(Harmony h)
		{
			HarmonyMethod skip = new HarmonyMethod(typeof(DamagePatches).GetMethod("SkipOnBoard", BindingFlags.Static | BindingFlags.NonPublic));
			Type[] types;
			try { types = typeof(FVRPhysicalObject).Assembly.GetTypes(); }
			catch (ReflectionTypeLoadException ex) { types = ex.Types; }
			int n = 0;
			foreach (Type t in types)
			{
				if (t == null || !typeof(Component).IsAssignableFrom(t)) continue;
				if (!typeof(FVRPhysicalObject).IsAssignableFrom(t) && Array.IndexOf(ItemParts, t.Name) < 0) continue;
				MethodInfo m;
				try { m = t.GetMethod("Damage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(Damage) }, null); }
				catch (Exception) { continue; }
				if (m == null || m.IsAbstract) continue;
				try
				{
					h.Patch(m, skip, null, null, null, null);
					n++;
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogWarning("Could not keep " + t.Name + " safe from damage on the board: " + ex.Message);
				}
			}
			// a round already cooking off (fire ...) does not go off on a board either
			HarmonyMethod noSplode = new HarmonyMethod(typeof(DamagePatches).GetMethod("SkipSplode", BindingFlags.Static | BindingFlags.NonPublic));
			foreach (MethodInfo m in typeof(FVRFireArmRound).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
			{
				if (m.Name != "Splode" && m.Name != "SplodeMeFrom") continue;
				try { h.Patch(m, noSplode, null, null, null, null); }
				catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not keep rounds on the board from cooking off: " + ex.Message); }
			}
			return n;
		}

		private static bool SkipOnBoard(Component __instance)
		{
			return !Board.ProtectedOnBoard(__instance);
		}

		private static readonly FieldInfo CookingOff = typeof(FVRFireArmRound).GetField("isCookingOff", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

		private static bool SkipSplode(FVRFireArmRound __instance)
		{
			if (!Board.ProtectedOnBoard(__instance)) return true;
			if (CookingOff != null) CookingOff.SetValue(__instance, false); // not again next frame
			return false;
		}
	}

	/// <summary>A bag item is made: BagItem.Made (lifted onto the item spawner's pad, not thrown out of what it is stuck in).</summary>
	internal static class BagSpawnPatch
	{
		[HarmonyPatch(typeof(FVRPhysicalObject), "Awake")]
		[HarmonyPostfix]
		private static void Awake(FVRPhysicalObject __instance)
		{
			try { BagItem.Made(__instance); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}
	}

	/// <summary>
	/// Bags (1.4.0, see BagItem.cs). A harnessed bag fixed in the air stays in its quickbelt slot: the slot must not move it with
	/// the player (FVRPlayerBody moves every slot's CurObject by how far the player moved, MoveContents*), and the game puts
	/// an item in a slot on the NoCol layer, which a hand could not reach in the air. Bags are never spawn locked (the
	/// game reads a saved harness / spawn lock as spawn lock first when the item can be spawn locked: ConfigureFromFlagDic),
	/// and grabbing a bag in the air ends its being fixed there.
	/// </summary>
	internal static class BagPatches
	{
		[HarmonyPatch(typeof(FVRQuickBeltSlot), "MoveContents")]
		[HarmonyPrefix]
		private static bool MoveContents(FVRQuickBeltSlot __instance)
		{
			return !BagItem.IsFloating(__instance.CurObject);
		}

		[HarmonyPatch(typeof(FVRQuickBeltSlot), "MoveContentsInstant")]
		[HarmonyPrefix]
		private static bool MoveContentsInstant(FVRQuickBeltSlot __instance)
		{
			return !BagItem.IsFloating(__instance.CurObject);
		}

		[HarmonyPatch(typeof(FVRQuickBeltSlot), "MoveContentsCheap")]
		[HarmonyPrefix]
		private static bool MoveContentsCheap(FVRQuickBeltSlot __instance)
		{
			return !BagItem.IsFloating(__instance.CurObject);
		}

		[HarmonyPatch(typeof(FVRQuickBeltSlot), "IsPointInsideMe")]
		[HarmonyPrefix]
		private static bool IsPointInsideMe(FVRQuickBeltSlot __instance, ref bool __result)
		{
			if (!BagItem.IsBagSlot(__instance)) return true;
			__result = false; // a bag's own slot: no hand reaches it
			return false;
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "ConfigureFromFlagDic")]
		[HarmonyPrefix]
		private static void ConfigureFromFlagDic(FVRPhysicalObject __instance)
		{
			try { BagItem.Of(__instance); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "ToggleQuickbeltState")]
		[HarmonyPrefix]
		private static void ToggleQuickbeltState(FVRPhysicalObject __instance)
		{
			try { BagItem.Of(__instance); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}

		[HarmonyPatch(typeof(FVRFireArmAttachment), "DetachFromMount")]
		[HarmonyPostfix]
		private static void DetachFromMount(FVRFireArmAttachment __instance)
		{
			BagItem.Detached(__instance);
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "SetQuickBeltSlot")]
		[HarmonyPostfix]
		private static void SetQuickBeltSlot(FVRPhysicalObject __instance)
		{
			BagItem.AfterSetSlot(__instance);
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "BeginInteraction")]
		[HarmonyPostfix]
		private static void BeginInteraction(FVRPhysicalObject __instance)
		{
			BagItem.Grabbed(__instance);
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "BeginInteraction")]
		[HarmonyPrefix]
		private static void BeforeBeginInteraction(FVRPhysicalObject __instance, FVRViveHand hand)
		{
			try { BagItem.Grabbing(__instance, hand); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}

		// The grab laser (and the flick that pulls an item over): the game puts the item's grip at the hand first, then calls
		// BeginInteraction. A bag is held its own way then (BagItem.Grabbing, 1.3.3-a21)
		[HarmonyPatch(typeof(FVRViveHand), "RetrieveObject")]
		[HarmonyPrefix]
		private static void BeforeRetrieveObject(FVRPhysicalObject __0)
		{
			BagItem.Retrieving = __0;
		}

		[HarmonyPatch(typeof(FVRViveHand), "RetrieveObject")]
		[HarmonyFinalizer]
		private static Exception AfterRetrieveObject(Exception __exception)
		{
			BagItem.Retrieving = null;
			return __exception;
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "EndInteraction")]
		[HarmonyPrefix]
		private static void BeforeEndInteraction(FVRPhysicalObject __instance)
		{
			BagItem.Releasing(__instance);
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "EndInteraction")]
		[HarmonyPostfix]
		private static void AfterEndInteraction(FVRPhysicalObject __instance)
		{
			try { BagItem.Released(__instance); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}
	}

	/// <summary>
	/// Loadouts and items saved with the item spawner: what a bag holds goes into the save with it, and comes back with it
	/// (BagCopy.cs). A save of one item in the spawner's hand-held mode does not go through FindAndScanObjectsOnPlinth: the button.
	/// </summary>
	internal static class BagCopyPatches
	{
		[HarmonyPatch(typeof(FVRPhysicalObject), "ConfigureFromFlagDic")]
		[HarmonyPostfix]
		private static void AfterConfigureFromFlagDic(FVRPhysicalObject __instance, Dictionary<string, string> f)
		{
			try { BagCopies.Loaded(__instance, f); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: " + ex); }
		}

		[HarmonyPatch(typeof(FVRPhysicalObject), "GetFlagDic")]
		[HarmonyPostfix]
		private static void AfterGetFlagDic(FVRPhysicalObject __instance, Dictionary<string, string> __result)
		{
			try { BagCopies.Saving(__instance, __result); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bags: a bag's contents could not be saved with it: " + ex); }
		}

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInQuickbelt")]
		[HarmonyPrefix]
		private static void BeforeScanQuickbelt() { BagCopies.BeginScan(); }

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsInQuickbelt")]
		[HarmonyFinalizer]
		private static Exception AfterScanQuickbelt(Exception __exception)
		{
			BagCopies.EndScan();
			return __exception;
		}

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsOnPlinth")]
		[HarmonyPrefix]
		private static void BeforeScanPlinth() { BagCopies.BeginScan(); }

		[HarmonyPatch(typeof(VaultSystem), "FindAndScanObjectsOnPlinth")]
		[HarmonyFinalizer]
		private static Exception AfterScanPlinth(Exception __exception)
		{
			BagCopies.EndScan();
			return __exception;
		}

		[HarmonyPatch(typeof(ItemSpawnerV2_VaultFileDetails), "BtnEditScanTableClicked")]
		[HarmonyPrefix]
		private static void BeforeScanTable() { BagCopies.BeginScan(); }

		[HarmonyPatch(typeof(ItemSpawnerV2_VaultFileDetails), "BtnEditScanTableClicked")]
		[HarmonyFinalizer]
		private static Exception AfterScanTable(Exception __exception)
		{
			BagCopies.EndScan();
			return __exception;
		}
	}
}
