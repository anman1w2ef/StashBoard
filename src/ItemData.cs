using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>How much data an item's mod file has, and whether the item is already loaded (then it costs nothing more).</summary>
	internal static class ItemData
	{
		private static FieldInfo _loadingField;
		private static bool _loadingFailed;
		private static readonly Dictionary<string, long> _fileBytes = new Dictionary<string, long>();

		/// <summary>The item's model is in memory already.</summary>
		public static bool IsLoaded(FVRObject fo)
		{
			if (fo == null || _loadingFailed) return false;
			try
			{
				if (_loadingField == null)
				{
					for (Type t = typeof(FVRObject); t != null && _loadingField == null; t = t.BaseType)
						_loadingField = t.GetField("m_loadingState", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
					if (_loadingField == null) { _loadingFailed = true; return false; }
				}
				AnvilCallback<GameObject> cb = _loadingField.GetValue(fo) as AnvilCallback<GameObject>;
				return cb != null && cb.IsCompleted;
			}
			catch (Exception) { _loadingFailed = true; return false; }
		}

		/// <summary>Size of the asset file a bundle path points to ("dir\ : name" or a plain path); -1 if not found.</summary>
		public static long FileBytes(string bundle)
		{
			if (string.IsNullOrEmpty(bundle)) return -1;
			long n;
			if (_fileBytes.TryGetValue(bundle, out n)) return n;
			n = -1;
			try
			{
				string path = bundle;
				int colon = bundle.IndexOf(" : ", StringComparison.Ordinal);
				if (colon >= 0) path = Path.Combine(bundle.Substring(0, colon).Trim(), bundle.Substring(colon + 3).Trim());
				if (path.IndexOf('\\') >= 0 || path.IndexOf('/') >= 0)
				{
					FileInfo fi = new FileInfo(path);
					if (fi.Exists) n = fi.Length;
				}
			}
			catch (Exception) { }
			_fileBytes[bundle] = n;
			return n;
		}
	}

	/// <summary>
	/// Modular Workshop guns keep their chosen parts as flags ("Modul" + group = part, and "group/part" = skin). A part
	/// whose mod is not installed is not in Modular Workshop's list: the gun would be built with another part, and the
	/// lesser gun could be stored over the real one. Such guns are not loaded, like items with a missing mod.
	/// </summary>
	internal static class ModularParts
	{
		private static bool _looked, _off;
		private static IDictionary _groups;
		private static readonly Dictionary<string, HashSet<string>> _names = new Dictionary<string, HashSet<string>>();
		private static readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

		private static void Look()
		{
			if (_looked) return;
			_looked = true;
			try
			{
				Type mgr = null;
				foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
				{
					string an = a.GetName().Name ?? "";
					if (an.IndexOf("ModulWorkshopOptimizer", StringComparison.OrdinalIgnoreCase) >= 0
						|| an.IndexOf("ModularWorkshopOptimizer", StringComparison.OrdinalIgnoreCase) >= 0)
					{
						_off = true;
						StashBoardPlugin.Log.LogInfo("Modular part check off: ModulWorkshop Optimizer loads parts later, so the list is not complete.");
						return;
					}
					if (mgr == null) { try { mgr = a.GetType("ModularWorkshop.ModularWorkshopManager", false); } catch (Exception) { } }
				}
				if (mgr == null) { _off = true; return; }
				FieldInfo f = mgr.GetField("ModularWorkshopPartsGroupsDictionary", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
				_groups = f != null ? f.GetValue(null) as IDictionary : null;
				if (_groups == null) _off = true;
			}
			catch (Exception) { _off = true; }
		}

		/// <summary>Adds "MW:group/part" for every chosen part Modular Workshop does not know.</summary>
		public static void AddMissing(VaultFile vf, List<string> missing)
		{
			Look();
			if (_off || vf == null || vf.Objects == null) return;
			foreach (VaultObject o in vf.Objects)
			{
				if (o == null || o.Elements == null) continue;
				foreach (VaultElement el in o.Elements)
				{
					Dictionary<string, string> flags = Flat(el != null ? el.Flags : null);
					foreach (KeyValuePair<string, string> kv in flags)
					{
						if (!kv.Key.StartsWith("Modul", StringComparison.Ordinal) || kv.Key.Length <= 5 || string.IsNullOrEmpty(kv.Value)) continue;
						string group = kv.Key.Substring(5), part = kv.Value;
						if (!flags.ContainsKey(group + "/" + part)) continue; // not Modular Workshop's (it always writes both)
						bool known;
						if (!_groups.Contains(group)) known = false; // the group's mod is not installed
						else
						{
							HashSet<string> names = Names(group);
							known = names == null || names.Contains(part); // list unreadable: do not judge
						}
						if (!known)
						{
							string m = "MW:" + group + "/" + part;
							if (!missing.Contains(m)) missing.Add(m);
						}
					}
				}
			}
		}

		/// <summary>The part names of a group (rebuilt when its list changes); null if the group is not there or unreadable.</summary>
		private static HashSet<string> Names(string group)
		{
			try
			{
				if (!_groups.Contains(group)) return null;
				object def = _groups[group];
				if (def == null) return null;
				Type t = def.GetType();
				FieldInfo pf = t.GetField("ModularPrefabs");
				IList prefabs = pf != null ? pf.GetValue(def) as IList : null;
				int count = prefabs != null ? prefabs.Count : -1;
				if (prefabs != null) foreach (object p in prefabs) if (p == null || (p is UnityEngine.Object && (UnityEngine.Object)p == null)) return null; // not all there: do not judge
				HashSet<string> names;
				int old;
				if (_names.TryGetValue(group, out names) && _counts.TryGetValue(group, out old) && old == count) return names;
				PropertyInfo dp = t.GetProperty("PartsDictionary");
				IDictionary d = dp != null ? dp.GetValue(def, null) as IDictionary : null;
				if (d == null) return null;
				names = new HashSet<string>();
				foreach (object k in d.Keys) if (k is string) names.Add((string)k);
				_names[group] = names;
				_counts[group] = count;
				return names;
			}
			catch (Exception) { return null; }
		}

		private static Dictionary<string, string> Flat(SerializableStringDictionary d)
		{
			Dictionary<string, string> r = new Dictionary<string, string>();
			if (d == null) return r;
			if (d.dictionary != null && d.dictionary.Count > 0)
			{
				foreach (KeyValuePair<string, string> kv in d.dictionary) r[kv.Key] = kv.Value;
				return r;
			}
			if (d._keys != null && d._values != null)
				for (int i = 0; i < d._keys.Length && i < d._values.Length; i++)
					if (d._keys[i] != null) r[d._keys[i]] = d._values[i];
			return r;
		}
	}
}
