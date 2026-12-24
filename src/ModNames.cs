using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Which mod each part comes from. A missing part's mod is not installed, so the game cannot say which one it was:
	/// this is learned in profiles where it is installed (the mod's folder name, from the asset bundle's path) and kept
	/// in modnames.json next to the shared stash, so another profile can name the missing mod.
	/// </summary>
	internal static class ModNames
	{
		[Serializable]
		private class Pair { public string Id; public string Mod; }

		[Serializable]
		private class FileData { public List<Pair> Items = new List<Pair>(); }

		private static readonly Dictionary<string, string> _map = new Dictionary<string, string>();
		private static string _path;
		private static bool _dirty, _reflectFailed, _roundsLearned;
		private static FieldInfo _prefabField;
		private static readonly HashSet<string> _seen = new HashSet<string>(); // checked this session
		public static string SampleBundle; // for the log: what a bundle path looks like

		public static void Load(string path)
		{
			_path = path;
			try
			{
				if (!File.Exists(path)) return;
				FileData d = JsonUtility.FromJson<FileData>(File.ReadAllText(path));
				if (d == null || d.Items == null) return;
				foreach (Pair p in d.Items)
					if (p != null && !string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.Mod)) _map[p.Id] = p.Mod;
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("modnames.json could not be read: " + ex.Message); }
		}

		public static void SaveIfChanged()
		{
			if (!_dirty || _path == null) return;
			_dirty = false;
			try
			{
				FileData d = new FileData();
				foreach (KeyValuePair<string, string> kv in _map) d.Items.Add(new Pair { Id = kv.Key, Mod = kv.Value });
				string tmp = _path + ".tmp";
				File.WriteAllText(tmp, JsonUtility.ToJson(d, false));
				if (File.Exists(_path)) File.Delete(_path);
				File.Move(tmp, _path);
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("modnames.json could not be saved: " + ex.Message); }
		}

		public static int Count { get { return _map.Count; } }

		/// <summary>Remember the mod of a part the game knows (once per session).</summary>
		public static void Learn(string id)
		{
			if (string.IsNullOrEmpty(id) || _seen.Contains(id)) return;
			FVRObject fo;
			if (IM.OD == null || !IM.OD.TryGetValue(id, out fo) || fo == null) return; // not (yet) known: try again later
			_seen.Add(id);
			string mod = ModOf(fo);
			if (mod == null) return;
			string old;
			if (_map.TryGetValue(id, out old) && old == mod) return;
			_map[id] = mod;
			_dirty = true;
		}

		/// <summary>
		/// Remember the mod of every round class a mod adds ("RC:class", once per session), so an item whose rounds' mod is
		/// missing in another profile can name it (RoundClasses). The game's own classes are left out: they are never missing.
		/// Two mods may use the same number (for different calibers): the first one seen this session is kept.
		/// </summary>
		public static void LearnRounds()
		{
			if (_roundsLearned) return;
			Dictionary<FireArmRoundType, Dictionary<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass>> types = RoundClasses.Types();
			if (types == null || types.Count == 0) return;
			_roundsLearned = true;
			HashSet<string> now = new HashSet<string>();
			foreach (KeyValuePair<FireArmRoundType, Dictionary<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass>> t in types)
			{
				if (t.Value == null) continue;
				foreach (KeyValuePair<FireArmRoundClass, FVRFireArmRoundDisplayData.DisplayDataClass> c in t.Value)
				{
					if (c.Value == null || c.Value.ObjectID == null) continue;
					string key = RoundClasses.Prefix + (int)c.Key;
					if (now.Contains(key)) continue;
					string mod = ModOf(c.Value.ObjectID);
					if (mod == null || mod == "H3VR") continue;
					now.Add(key);
					string old;
					if (_map.TryGetValue(key, out old) && old == mod) continue;
					_map[key] = mod;
					_dirty = true;
				}
			}
		}

		/// <summary>The mod a part came from, if it was ever seen installed; else null.</summary>
		public static string Known(string id)
		{
			string m;
			return id != null && _map.TryGetValue(id, out m) ? m : null;
		}

		/// <summary>Folder name of the mod an item was loaded from ("Author-ModName"); "H3VR" for the game's own; null if unknown.</summary>
		private static string ModOf(FVRObject fo)
		{
			string bundle = BundleOf(fo);
			if (string.IsNullOrEmpty(bundle)) return null;
			if (SampleBundle == null) SampleBundle = bundle;
			string p = bundle.Replace('/', '\\');
			string mod = After(p, "\\plugins\\") ?? After(p, "\\Mods\\") ?? After(p, "\\Sideloader\\");
			if (mod != null) return mod;
			if (p.IndexOf('\\') < 0 && p.IndexOf(':') < 0) return "H3VR"; // a plain bundle name: the game's own assets
			// some other path: the folder the bundle is in
			int colon = p.IndexOf(" : ", StringComparison.Ordinal);
			if (colon >= 0) p = p.Substring(0, colon);
			p = p.TrimEnd('\\');
			string dir = Path.GetDirectoryName(p);
			return string.IsNullOrEmpty(dir) ? null : Path.GetFileName(dir.TrimEnd('\\'));
		}

		/// <summary>The path segment right after marker ("...\plugins\Author-Mod\x" -> "Author-Mod").</summary>
		private static string After(string path, string marker)
		{
			int i = path.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
			if (i < 0) return null;
			string rest = path.Substring(i + marker.Length);
			int end = rest.IndexOfAny(new[] { '\\', ':' });
			string seg = (end >= 0 ? rest.Substring(0, end) : rest).Trim();
			return seg.Length > 0 ? seg : null;
		}

		internal static string BundleOf(FVRObject fo)
		{
			if (_reflectFailed) return null;
			try
			{
				if (_prefabField == null)
				{
					for (Type t = typeof(FVRObject); t != null && _prefabField == null; t = t.BaseType)
						_prefabField = t.GetField("m_anvilPrefab", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
					if (_prefabField == null) { _reflectFailed = true; return null; }
				}
				object id = _prefabField.GetValue(fo);
				if (id == null) return null;
				FieldInfo bf = id.GetType().GetField("Bundle");
				return bf != null ? bf.GetValue(id) as string : null;
			}
			catch (Exception)
			{
				_reflectFailed = true;
				return null;
			}
		}
	}

	/// <summary>
	/// Whether the mod loaders have finished registering items. Before that a part may look missing only because
	/// its mod is not loaded yet. Uses OtherLoader's own progress (OtherLoaderPatched keeps the same API);
	/// without it: the game's item list has not grown for a while.
	/// </summary>
	internal static class Loaders
	{
		private static List<MethodInfo> _progress;
		private static int _odCount = -1;
		private static float _odChangedAt, _lastProgress = -2f, _progressChangedAt;
		private static bool _said;

		/// <summary>0..1 from OtherLoader, or -1 if it is not there.</summary>
		public static float Progress()
		{
			if (_progress == null)
			{
				_progress = new List<MethodInfo>();
				foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
				{
					Type t = null;
					try { t = a.GetType("OtherLoader.LoaderStatus", false); } catch (Exception) { }
					if (t == null) continue;
					MethodInfo m = t.GetMethod("GetLoaderProgress", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
					if (m != null && m.ReturnType == typeof(float)) _progress.Add(m);
				}
			}
			float best = -1f;
			foreach (MethodInfo m in _progress)
			{
				try { float p = (float)m.Invoke(null, null); if (p > best) best = p; }
				catch (Exception) { }
			}
			return best;
		}

		public static bool Ready()
		{
			float now = Time.realtimeSinceStartup;
			int c = IM.OD != null ? IM.OD.Count : 0;
			if (c != _odCount) { _odCount = c; _odChangedAt = now; }
			float p = Progress();
			if (p != _lastProgress) { _lastProgress = p; _progressChangedAt = now; }
			bool ready;
			if (p >= 0f)
				ready = p >= 1f || (now - _odChangedAt >= 30f && now - _progressChangedAt >= 30f); // stuck below 100 %: give up waiting
			else
				ready = now - _odChangedAt >= 5f;
			if (ready && !_said)
			{
				_said = true;
				StashBoardPlugin.Log.LogInfo("Mods ready (" + (p >= 0f ? "OtherLoader " + Mathf.RoundToInt(p * 100f) + "%" : "item list unchanged for 5 s") + ", " + c + " items known).");
			}
			return ready;
		}
	}
}
