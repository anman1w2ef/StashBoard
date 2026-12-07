using System;
using System.Collections.Generic;
using System.Reflection;
using FistVR;

namespace StashBoard
{
	/// <summary>
	/// Explosives that are armed: a grenade with its pin pulled, its lever let go or its fuse burning (PinnedGrenade, the older
	/// FVRGrenade, and mod grenades made from them), a stick grenade with its fuse lit (FVRCappedGrenade), C4 made ready.
	/// The game's Vault format keeps none of this, so what is stored is a new one. The armed one itself must not be shown on a
	/// board: the game lets go of a grenade's lever as soon as it is in no hand and no slot, and it goes off there. The board then
	/// loaded it again from the data, so a grenade was used and kept at once (1.3.2-a17 test). Such an item is stored, and the
	/// armed one is put away for a new one loaded from the data (Board.TryPlace); the author chose this over refusing it
	/// (2026-12-07). A pulled pin of a PinnedGrenade stays under the grenade (the game unparents it only with m_doesDirectParent),
	/// so it is put away with it; an FVRGrenade's pin left the grenade when it was grabbed and stays where it is.
	/// </summary>
	internal static class Explosives
	{
		private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		private static readonly FieldInfo PinPulled = typeof(PinnedGrenade).GetField("m_isPinPulled", Inst);
		private static readonly FieldInfo OldPin = typeof(FVRGrenade).GetField("m_isPinPulled", Inst), OldPin2 = typeof(FVRGrenade).GetField("m_isPinPulled2", Inst),
			OldLever = typeof(FVRGrenade).GetField("m_isLeverReleased", Inst), OldFused = typeof(FVRGrenade).GetField("m_isFused", Inst);
		private static readonly FieldInfo CapFuse = typeof(FVRCappedGrenade).GetField("m_IsFuseActive", Inst);
		private static readonly FieldInfo C4Armed = typeof(C4).GetField("m_isArmed", Inst);

		private static bool Flag(FieldInfo f, object o)
		{
			try { return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(o); }
			catch (Exception) { return false; }
		}

		/// <summary>True if the item is an explosive that is armed (see the class summary).</summary>
		internal static bool IsArmed(FVRPhysicalObject o)
		{
			if (o == null) return false;
			PinnedGrenade pg = o as PinnedGrenade;
			if (pg != null) return Flag(PinPulled, pg) || pg.IsLeverReleased() || pg.IsFused();
			FVRGrenade g = o as FVRGrenade;
			if (g != null) return Flag(OldPin, g) || Flag(OldPin2, g) || Flag(OldLever, g) || Flag(OldFused, g);
			FVRCappedGrenade cg = o as FVRCappedGrenade;
			if (cg != null) return Flag(CapFuse, cg);
			C4 c4 = o as C4;
			if (c4 != null) return Flag(C4Armed, c4);
			return false;
		}
	}
}
