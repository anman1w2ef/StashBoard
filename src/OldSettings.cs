using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Configuration;

namespace StashBoard
{
	/// <summary>
	/// Entries of older settings files, read once. 1.0.x: where the board opens, its colors and vibration move to their new places;
	/// the page sets' size and table (taken from this file when a set had none of its own) go into the stash, so every profile
	/// shows them the same; the rest is dropped. Before 1.2.1 and 1.4.0: PERFORMANCE entries under their old names move to the new ones.
	/// All old entries are then taken out of the file.
	/// </summary>
	internal sealed class OldSettings
	{
		private Dictionary<ConfigDefinition, string> _orphans;
		private readonly Dictionary<string, string> _values = new Dictionary<string, string>(); // "Section/Key" -> value

		/// <summary>
		/// Called before the entries are bound. Modular as icons is a list from 1.4.0-a95 (OFF / FIRST TIME / ALWAYS), with what
		/// a88 .. a94 had as Optimizer as icons in it; before it was ON / OFF, which the list would refuse.
		/// </summary>
		public static void OnOffToList(ConfigFile cfg)
		{
			try
			{
				Dictionary<ConfigDefinition, string> had = Orphans(cfg);
				if (had == null) return;
				ConfigDefinition key = new ConfigDefinition("Icons", "ModularAsIcons"), first = new ConfigDefinition("Icons", "OptimizerAsIcons");
				string v;
				bool always, f;
				if (!had.TryGetValue(key, out v) && !had.TryGetValue(new ConfigDefinition("Icons", "ModularIcons"), out v)) return; // a new file
				if (!bool.TryParse(v.Trim(), out always)) return; // is a list already
				bool off = had.TryGetValue(first, out v) && bool.TryParse(v.Trim(), out f) && !f;
				had[key] = (always ? ModularIconMode.Always : off ? ModularIconMode.Off : ModularIconMode.FirstTime).ToString();
				had.Remove(first);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not read the old Modular as icons of the settings file: " + ex.Message);
			}
		}

		/// <summary>What is in the file and not bound (yet).</summary>
		private static Dictionary<ConfigDefinition, string> Orphans(ConfigFile cfg)
		{
			PropertyInfo p = typeof(ConfigFile).GetProperty("OrphanedEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			return p != null ? p.GetValue(cfg, null) as Dictionary<ConfigDefinition, string> : null;
		}

		/// <summary>Called right after the current entries are bound: whatever else is in the file is old.</summary>
		public static OldSettings Take(ConfigFile cfg)
		{
			OldSettings o = new OldSettings();
			try
			{
				o._orphans = Orphans(cfg);
				if (o._orphans != null)
					foreach (KeyValuePair<ConfigDefinition, string> kv in o._orphans)
						o._values[kv.Key.Section + "/" + kv.Key.Key] = kv.Value;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not read old entries of the settings file (they stay in it, unused): " + ex.Message);
			}
			if (o._values.Count == 0) return o;
			o.Move("Board", "SpawnDistance", StashBoardPlugin.SpawnDistance);
			o.Move("Board", "SpawnHeightOffset", StashBoardPlugin.SpawnHeightOffset);
			o.Move("Board", "Palette", StashBoardPlugin.PaletteName);
			o.Move("Board", "GhostStyle", StashBoardPlugin.GhostStyle);
			o.Move("Board", "GhostColor", StashBoardPlugin.GhostColor);
			o.Move("Board", "GhostAlpha", StashBoardPlugin.GhostAlpha);
			o.Move("Board", "FootprintAlpha", StashBoardPlugin.FootprintAlpha);
			o.Move("Board", "Haptics", StashBoardPlugin.Haptics);
			// 1.2.1: PERFORMANCE names changed in the game, the file follows (PARALLEL -> LOADING, Pages kept -> How many ...)
			o.Move("Parallel", "ItemsAtOnce", StashBoardPlugin.ItemsAtOnce);
			o.Move("Preload", "AroundThose", StashBoardPlugin.AroundThose);
			o.Move("Memory", "PagesKept", StashBoardPlugin.PagesKept);
			o.Move("Memory", "OnePerSet", StashBoardPlugin.OnePerSet);
			o.Move("Icons", "IconFromMB", StashBoardPlugin.IconFromMB);
			// 1.4.0: How many -> Pages to keep
			o.Move("Memory", "HowMany", StashBoardPlugin.PagesKept);
			return o;
		}

		private void Move(string section, string key, ConfigEntryBase to)
		{
			string v;
			if (to == null || !_values.TryGetValue(section + "/" + key, out v)) return;
			try { to.SetSerializedValue(v); }
			catch (Exception) { }
		}

		private bool Int(string section, string key, out int value)
		{
			string v;
			value = 0;
			return _values.TryGetValue(section + "/" + key, out v) && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
		}

		private bool Float(string section, string key, out float value)
		{
			string v;
			value = 0f;
			return _values.TryGetValue(section + "/" + key, out v) && float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
		}

		private bool Bool(string section, string key, out bool value)
		{
			string v;
			value = false;
			return _values.TryGetValue(section + "/" + key, out v) && bool.TryParse(v.Trim(), out value);
		}

		/// <summary>
		/// Every set gets its own size and table: a set without its own took them from this profile's settings file,
		/// so profiles showed it differently. Now they are written into the set (the old file's values, else the defaults).
		/// </summary>
		public bool ApplyTo(StashData data)
		{
			if (data == null || data.Groups == null) return false;
			int cols, rows, scale, len, depth;
			float drop, fwd;
			bool table, open;
			if (!Int("Grid", "Columns", out cols)) cols = SetDefaults.Cols;
			if (!Int("Grid", "Rows", out rows)) rows = SetDefaults.Rows;
			if (!Int("Board", "BoardScalePercent", out scale)) scale = SetDefaults.ScalePercent;
			if (!Bool("Table", "Enabled", out table)) table = true;
			if (!Int("Table", "LengthCm", out len)) len = 0;
			if (!Int("Table", "DepthCm", out depth)) depth = SetDefaults.TableDepthCm;
			if (!Float("Table", "Drop", out drop)) drop = SetDefaults.TableDrop;
			if (!Float("Table", "Forward", out fwd)) fwd = SetDefaults.TableForward;
			int n = 0;
			foreach (StashGroup g in data.Groups)
				if (g != null && g.Fill(cols, rows, scale, table, len, depth, drop, fwd)) n++;
			bool changed = n > 0;
			if (Bool("Board", "PanelOpen", out open) && !open && !data.PanelClosed) { data.PanelClosed = true; changed = true; }
			if (n > 0) StashBoardPlugin.Log.LogInfo(n + " page set(s) now keep their own size and table (" + cols + " x " + rows + ", " + scale + " %), the same in every profile.");
			return changed;
		}

		/// <summary>Takes the old entries out of the settings file.</summary>
		public void Finish(ConfigFile cfg)
		{
			if (_orphans == null || _orphans.Count == 0) return;
			int n = _orphans.Count;
			try
			{
				_orphans.Clear();
				cfg.Save();
				StashBoardPlugin.Log.LogInfo("Settings file: " + n + " old entr" + (n == 1 ? "y" : "ies") + " taken out (moved to their new names, or no longer used).");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not take the old entries out of the settings file: " + ex.Message);
			}
		}
	}
}
