using System;
using System.Collections.Generic;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The game's Vault loader drops every part whose item has no ItemSpawnerID registered
	/// ("Cannot find ItemSpawnerID with ID: X and thus removing its element while spawning").
	/// Some mod parts are like that (e.g. ModulAK's AK12 stock), so they vanish when loaded.
	///
	/// While StashBoard spawns one of its own items, this registers a temporary stand-in ID for such parts
	/// so they are kept, and removes it again right after. Nothing else in the game is changed.
	/// </summary>
	internal static class SpawnerIdShim
	{
		public class Token
		{
			public readonly List<string> AddedKeys = new List<string>();
			public readonly List<FVRObject> Filled = new List<FVRObject>();
			public bool Reverted;
		}

		private static FieldInfo _dicField;
		private static bool _dicLookupFailed;

		// Several items may spawn at once and share stand-ins: each is kept until the last one using it is done.
		private static readonly Dictionary<string, ItemSpawnerID> _ours = new Dictionary<string, ItemSpawnerID>();
		private static readonly Dictionary<string, int> _keyUses = new Dictionary<string, int>();
		private static readonly Dictionary<FVRObject, int> _fillUses = new Dictionary<FVRObject, int>();
		private static readonly Dictionary<FVRObject, string> _fillOriginal = new Dictionary<FVRObject, string>();

		private static Dictionary<string, ItemSpawnerID> GetDic()
		{
			if (_dicLookupFailed) return null;
			try
			{
				if (_dicField == null)
					_dicField = typeof(IM).GetField("SpawnerIDDic", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				if (_dicField == null || IM.Instance == null) { _dicLookupFailed = _dicField == null; return null; }
				return _dicField.GetValue(IM.Instance) as Dictionary<string, ItemSpawnerID>;
			}
			catch (Exception ex)
			{
				_dicLookupFailed = true;
				StashBoardPlugin.Log.LogWarning("Spawner ID fix unavailable: " + ex.Message);
				return null;
			}
		}

		/// <summary>fo gets its own ItemID as spawner ID if it has none (shared, see above).</summary>
		private static string Fill(FVRObject fo, Token t)
		{
			if (t.Filled.Contains(fo)) return fo.SpawnedFromId;
			if (string.IsNullOrEmpty(fo.SpawnedFromId))
			{
				_fillOriginal[fo] = fo.SpawnedFromId;
				_fillUses[fo] = 1;
				fo.SpawnedFromId = fo.ItemID;
				t.Filled.Add(fo);
			}
			else if (_fillUses.ContainsKey(fo))
			{
				_fillUses[fo]++;
				t.Filled.Add(fo);
			}
			return fo.SpawnedFromId;
		}

		/// <summary>A stand-in spawner ID for sid if the game has none (shared, see above).</summary>
		private static void AddKey(Dictionary<string, ItemSpawnerID> dic, string sid, FVRObject fo, Token t)
		{
			if (string.IsNullOrEmpty(sid) || t.AddedKeys.Contains(sid)) return;
			ItemSpawnerID cur;
			if (dic.TryGetValue(sid, out cur))
			{
				ItemSpawnerID mine;
				if (_ours.TryGetValue(sid, out mine) && cur == mine)
				{
					_keyUses[sid]++;
					t.AddedKeys.Add(sid);
				}
				return; // the game's own ID
			}
			ItemSpawnerID dummy = ScriptableObject.CreateInstance<ItemSpawnerID>();
			dummy.name = "StashBoardTemp_" + sid;
			dummy.ItemID = sid;
			dummy.DisplayName = fo.DisplayName;
			dummy.MainObject = fo;
			dummy.IsDisplayedInMainEntry = false;
			dic[sid] = dummy;
			_ours[sid] = dummy;
			_keyUses[sid] = 1;
			t.AddedKeys.Add(sid);
		}

		public static Token Apply(VaultFile vf)
		{
			Token t = new Token();
			Dictionary<string, ItemSpawnerID> dic = GetDic();
			if (dic == null || vf == null || vf.Objects == null) return t;
			foreach (VaultObject vo in vf.Objects)
			{
				if (vo == null || vo.Elements == null) continue;
				foreach (VaultElement el in vo.Elements)
				{
					if (el == null || string.IsNullOrEmpty(el.ObjectID)) continue;
					FVRObject fo;
					if (!IM.OD.TryGetValue(el.ObjectID, out fo) || fo == null) continue; // mod not installed: nothing we can do
					AddKey(dic, Fill(fo, t), fo, t);
				}
			}
			if (t.AddedKeys.Count > 0)
				StashBoardPlugin.Detail("Temporarily added spawner IDs so these parts are not dropped: " + string.Join(", ", t.AddedKeys.ToArray()));
			return t;
		}

		/// <summary>Can a missing spawner ID of this item be filled in (so it can be scanned and spawned)?</summary>
		public static bool CanFix(FVRObject fo)
		{
			if (fo == null || string.IsNullOrEmpty(fo.ItemID)) return false;
			FVRObject known;
			return GetDic() != null && IM.OD.TryGetValue(fo.ItemID, out known) && known != null;
		}

		/// <summary>
		/// The game's scan (ScanObjectToVaultFile) skips every part without a spawner ID too. While StashBoard scans one
		/// of its items, the same stand-in IDs are added for the item and everything on it, and removed right after.
		/// </summary>
		public static Token ApplyForObject(FVRPhysicalObject o)
		{
			Token t = new Token();
			if (o == null) return t;
			Dictionary<string, ItemSpawnerID> dic = GetDic();
			if (dic == null) return t;
			List<FVRPhysicalObject> all = new List<FVRPhysicalObject>(o.GetComponentsInChildren<FVRPhysicalObject>(true));
			// what is in its slots (a filled bag) is scanned with it
			foreach (FVRPhysicalObject c in SlotContents(o))
				if (c != null) all.AddRange(c.GetComponentsInChildren<FVRPhysicalObject>(true));
			foreach (FVRPhysicalObject p in all)
			{
				FVRObject fo = p != null ? p.ObjectWrapper : null;
				if (fo == null || string.IsNullOrEmpty(fo.ItemID)) continue;
				FVRObject known;
				if (!IM.OD.TryGetValue(fo.ItemID, out known) || known == null) continue;
				AddKey(dic, Fill(fo, t), fo, t);
			}
			return t;
		}

		/// <summary>Items in an item's quickbelt slots (a bag, a rig), also in slots of those and of its attachments.</summary>
		public static List<FVRPhysicalObject> SlotContents(FVRPhysicalObject o)
		{
			List<FVRPhysicalObject> list = new List<FVRPhysicalObject>();
			try { CollectSlotted(o, list, 0); }
			catch (Exception) { }
			return list;
		}

		private static void CollectSlotted(FVRPhysicalObject o, List<FVRPhysicalObject> list, int depth)
		{
			if (o == null || depth > 8) return;
			if (o.Slots != null)
				foreach (FVRQuickBeltSlot s in o.Slots)
				{
					FVRPhysicalObject c = s != null ? s.CurObject : null;
					if (c == null || c == o || list.Contains(c)) continue;
					list.Add(c);
					CollectSlotted(c, list, depth + 1);
				}
			if (o.AttachmentMounts != null)
				foreach (FVRFireArmAttachmentMount m in o.AttachmentMounts)
					if (m != null && m.AttachmentsList != null)
						foreach (FVRFireArmAttachment a in m.AttachmentsList)
							if (a != null && a != o) CollectSlotted(a, list, depth + 1);
		}

		public static void Revert(Token t)
		{
			if (t == null || t.Reverted) return;
			t.Reverted = true;
			Dictionary<string, ItemSpawnerID> dic = GetDic();
			foreach (string key in t.AddedKeys)
			{
				int n;
				if (!_keyUses.TryGetValue(key, out n)) continue;
				if (--n > 0) { _keyUses[key] = n; continue; }
				_keyUses.Remove(key);
				ItemSpawnerID mine, cur;
				if (_ours.TryGetValue(key, out mine) && dic != null && dic.TryGetValue(key, out cur) && cur == mine) dic.Remove(key);
				_ours.Remove(key);
			}
			foreach (FVRObject fo in t.Filled)
			{
				int n;
				if (fo == null || !_fillUses.TryGetValue(fo, out n)) continue;
				if (--n > 0) { _fillUses[fo] = n; continue; }
				_fillUses.Remove(fo);
				string orig;
				if (_fillOriginal.TryGetValue(fo, out orig)) fo.SpawnedFromId = orig;
				_fillOriginal.Remove(fo);
			}
			// The stand-in objects are not destroyed: spawned parts may still reference them.
		}
	}
}
