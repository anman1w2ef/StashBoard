using System;
using System.Collections.Generic;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// What Sirdoggy's ModulWorkshop Optimizer will read when a stored item appears (1.4.0-a88; docs/dev/game-notes.md). It leaves
	/// Modular Workshop's part files ("mw_...") unread at the start of the game; when an item with modular parts appears (from anywhere,
	/// the item spawner too), it reads every file that has a part or skin of the item's groups, whole, and keeps them until the game
	/// closes: 27 files (6 GB) for one ModulAR2 gun, about 17 GB of memory. The stored item's flags name those groups, and the Optimizer's own
	/// tables name the files, so it is known before anything is loaded. ModulAK's parts are not read this way: nothing for those.
	/// Without the Optimizer, or if it changed inside: nothing (0).
	/// </summary>
	internal static class OptimizerParts
	{
		// Memory taken per byte of file (the files are packed), measured as the game's memory before and after:
		// 1.4.0-a85: 5.9 GB of files, +17.5 GB; a86: 5.6 GB, +18.1 GB.
		private const float MemoryPerByte = 3f;
		private const string Core = "Sirdoggy.ModulWorkshopOptimizer.Core.";

		private static bool _looked;
		private static Dictionary<string, List<string>> _groups, _skins;
		private static Func<string, bool> _isRead;

		private class Files
		{
			public string Json;          // what it was made from
			public int Groups;           // and how long the Optimizer's table was then
			public List<string> Paths;
			public long Left;            // bytes of the files not read yet
			public float At;             // when Left was looked at
		}

		private static readonly Dictionary<string, Files> _files = new Dictionary<string, Files>(); // by entry id

		/// <summary>The Optimizer is installed, and its tables can be read.</summary>
		public static bool Present
		{
			get
			{
				Look();
				return _isRead != null;
			}
		}

		private static void Look()
		{
			if (_looked) return;
			_looked = true;
			try
			{
				foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
				{
					if ((a.GetName().Name ?? "").IndexOf("ModulWorkshopOptimizer", StringComparison.OrdinalIgnoreCase) < 0) continue;
					Type repo = a.GetType(Core + "ModularBundlesMetadataRepository", false), loader = a.GetType(Core + "ModularBundlesLoader", false);
					const BindingFlags f = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
					FieldInfo g = repo != null ? repo.GetField("GroupIDToBundlesDic", f) : null, s = repo != null ? repo.GetField("SkinPathToBundlesDic", f) : null;
					MethodInfo m = loader != null ? loader.GetMethod("IsBundleRegistered", f, null, new[] { typeof(string) }, null) : null;
					_groups = g != null ? g.GetValue(null) as Dictionary<string, List<string>> : null;
					_skins = s != null ? s.GetValue(null) as Dictionary<string, List<string>> : null;
					if (_groups != null && _skins != null && m != null) _isRead = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), m);
					if (_isRead == null) StashBoardPlugin.Log.LogWarning("ModulWorkshop Optimizer is another version than StashBoard knows: which part files an item needs is not known (Modular as icons > FIRST TIME does nothing).");
					else StashBoardPlugin.Log.LogInfo("ModulWorkshop Optimizer found: " + _groups.Count + " part group(s) in its table.");
					return;
				}
			}
			catch (Exception ex)
			{
				_isRead = null;
				StashBoardPlugin.Log.LogWarning("ModulWorkshop Optimizer's tables could not be read: " + ex.Message);
			}
		}

		/// <summary>About how much more memory the item takes for part files not read yet (0: none). vf: its data, if at hand.</summary>
		public static long MemoryFor(StashEntry e, VaultFile vf = null)
		{
			return (long)(FilesLeft(e, vf) * MemoryPerByte);
		}

		/// <summary>The part files that would be read for it now (null: none).</summary>
		public static List<string> Unread(StashEntry e)
		{
			if (FilesLeft(e, null) <= 0) return null;
			Files f = _files[e.Id];
			return f.Paths != null ? f.Paths.FindAll(p => !IsRead(p) && ItemData.FileBytes(p) > 0) : null;
		}

		/// <summary>How many of these files are read.</summary>
		public static int CountRead(List<string> paths)
		{
			int n = 0;
			if (paths != null) foreach (string p in paths) if (IsRead(p)) n++;
			return n;
		}

		private static bool IsRead(string path)
		{
			try { return _isRead == null || _isRead(path); }
			catch (Exception) { return true; }
		}

		/// <summary>Bytes of the part files that would be read for it.</summary>
		private static long FilesLeft(StashEntry e, VaultFile vf)
		{
			if (e == null || e.VaultJson == null || !Present) return 0;
			Files f;
			if (!_files.TryGetValue(e.Id, out f) || (object)f.Json != (object)e.VaultJson || f.Groups != _groups.Count)
			{
				f = new Files { Json = e.VaultJson, Groups = _groups.Count, Paths = PathsOf(e, vf), At = -10f };
				_files[e.Id] = f;
			}
			if (f.Paths == null) return 0;
			if (Time.unscaledTime - f.At >= 0.5f)
			{
				f.At = Time.unscaledTime;
				f.Left = 0;
				try
				{
					foreach (string p in f.Paths)
						if (!_isRead(p)) f.Left += Math.Max(0L, ItemData.FileBytes(p));
				}
				catch (Exception) { f.Left = 0; }
				if (f.Left == 0) f.Paths = null; // read once, they stay until the game closes
			}
			return f.Left;
		}

		private static List<string> PathsOf(StashEntry e, VaultFile vf)
		{
			try
			{
				if (vf == null) vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
				if (vf == null || vf.Objects == null) return null;
				HashSet<string> paths = new HashSet<string>();
				foreach (VaultObject o in vf.Objects)
				{
					if (o == null || o.Elements == null) continue;
					foreach (VaultElement el in o.Elements)
					{
						Dictionary<string, string> flags = VaultFlags.Flat(el != null ? el.Flags : null);
						// parts: "Modul<...>" = the part chosen, "<group>/<part>" = its skin. Only a skin (magazines ...): "<group>/<part>" alone
						bool parts = false;
						foreach (string k in flags.Keys) if (k.StartsWith("Modul", StringComparison.Ordinal)) { parts = true; break; }
						foreach (string k in flags.Keys)
						{
							Add(paths, _skins, k);
							if (!parts) continue;
							int slash = k.IndexOf('/');
							if (slash > 0) Add(paths, _groups, k.Substring(0, slash));
							if (k.Length > 5 && k.StartsWith("Modul", StringComparison.Ordinal)) Add(paths, _groups, k.Substring(5));
						}
					}
				}
				return paths.Count > 0 ? new List<string>(paths) : null;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Detail("Part files of " + e.DisplayName + " are not known: " + ex.Message);
				return null;
			}
		}

		private static void Add(HashSet<string> paths, Dictionary<string, List<string>> table, string key)
		{
			List<string> l;
			if (table.TryGetValue(key, out l) && l != null) foreach (string p in l) if (p != null) paths.Add(p);
		}
	}
}
