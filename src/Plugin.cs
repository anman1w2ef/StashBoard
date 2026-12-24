using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Sodalite;
using Sodalite.Api;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// PERFORMANCE > ICONS > Modular as icons: which modular items wait as pictures whatever their size. FirstTime: those whose part
	/// files ModulWorkshop Optimizer has not read yet (OptimizerParts). The names are written in the settings file.
	/// </summary>
	public enum ModularIconMode { Off, FirstTime, Always }

	[BepInPlugin(Guid, PluginName, Version)]
	[BepInDependency("nrgill28.Sodalite")]
	public class StashBoardPlugin : BaseUnityPlugin
	{
		public const string Guid = "anman.StashBoard";
		public const string PluginName = "StashBoard";
		public const string Version = "1.4.0";
		// Shown in the log; test builds get a letter (Version itself must stay numeric for BepInEx and Thunderstore)
		public const string VersionLabel = "1.4.0";
		public static readonly bool IsTest = VersionLabel != Version;

		internal static ManualLogSource Log;
		internal static StashStore Store;
		internal static SizeRules Sizes;

		// The settings file has what the board's OPTIONS > PERFORMANCE tabs have (one section per tab), plus where the board
		// opens, its colors and vibration. Everything about the page sets (size, table, ammo) is kept with the stash, the same
		// for every profile.
		internal static ConfigEntry<int> ItemsAtOnce;
		internal static ConfigEntry<bool> Preload;
		internal static ConfigEntry<int> PagesAround;
		internal static ConfigEntry<bool> OtherSets;
		internal static ConfigEntry<int> AroundThose;
		internal static ConfigEntry<bool> KeepPages;
		internal static ConfigEntry<int> PagesKept;
		internal static ConfigEntry<bool> OnePerSet;
		internal static ConfigEntry<bool> UseIcons;
		internal static ConfigEntry<int> IconFromMB;
		internal static ConfigEntry<ModularIconMode> ModularIcons;
		internal static ConfigEntry<string> CustomPreset;
		internal static ConfigEntry<bool> StatsPanel;
		internal static ConfigEntry<bool> MBOnCards;
		internal static ConfigEntry<bool> DetailedLog;
		internal static ConfigEntry<float> SpawnDistance;
		internal static ConfigEntry<float> SpawnHeightOffset;
		internal static ConfigEntry<string> PaletteName;
		internal static ConfigEntry<string> GhostStyle;
		internal static ConfigEntry<Color> GhostColor;
		internal static ConfigEntry<float> GhostAlpha;
		internal static ConfigEntry<float> FootprintAlpha;
		internal static ConfigEntry<bool> Haptics;

		/// <summary>Details for bug reports (sizes, parts, ammo, layers ...): only with OPTIONS > PERFORMANCE > DEBUG > Detailed log.</summary>
		internal static void Detail(string message)
		{
			if (DetailedLog != null && DetailedLog.Value && Log != null) Log.LogInfo(message);
		}

		internal static ConfigFile Cfg;
		private static string _sizesPath;
		private static bool _reloadWarned;

		// Saves are written by a background thread: let the last one finish before the game closes
		private void OnApplicationQuit()
		{
			if (Store != null) Store.Quit(5000);
			Deleted.WaitForWrites(3000);
			Ammo.WaitForWrites(3000);
			Bags.WaitForWrites(3000);
			GpuMemory.Stop();
		}

		private void Awake()
		{
			Log = Logger;
			Cfg = Config;

			// OPTIONS > PERFORMANCE: one section per tab, keys named like the rows. Number ranges are in the descriptions (as on the
			// help texts of the board, Help.cs), not given to BepInEx: mod managers would show sliders, and H3VR players type the values.
			// The board keeps the limits where it uses the values. Palette and GhostStyle are lists (mod managers show a drop-down).
			OldSettings.OnOffToList(Config);
			ItemsAtOnce = Config.Bind("Loading", "ItemsAtOnce", 8, "Items at once: how many items of a page load at the same time. More = the page fills faster, but the game may stutter more while it loads. Range: 1 ~ 16.");
			Preload = Config.Bind("Preload", "Preload", true, "Preload: loads the items of nearby pages in the background, so they open faster the first time. What it loads stays in memory until the game restarts. Starts once the page and the vise have finished loading, and pauses by itself while the PC has less than 2 GB of memory left.");
			PagesAround = Config.Bind("Preload", "PagesAround", 1, "Pages around: how many pages before and after the one you are on are loaded ahead. Range: 0 ~ 10.");
			OtherSets = Config.Bind("Preload", "OtherSets", true, "Other sets: the page each other set opens on (where you left it) is loaded ahead too.");
			AroundThose = Config.Bind("Preload", "AroundOtherSets", 0, "Around other sets: with Other sets, how many pages before and after those pages are loaded ahead too. Range: 0 ~ 10.");
			KeepPages = Config.Bind("Memory", "KeepPages", true, "Keep pages: pages you leave stay ready (hidden), so going back shows them at once.");
			PagesKept = Config.Bind("Memory", "PagesToKeep", 3, "Pages to keep: how many left pages stay ready; the one left longest ago goes first. Range: 1 ~ 20.");
			OnePerSet = Config.Bind("Memory", "LastPageOfEachSet", true, "Last page of each set: with Keep pages, the page you leave when you switch sets (where that set opens next time) also stays ready, not counted in Pages to keep.");
			UseIcons = Config.Bind("Icons", "UseIcons", true, "Use icons: items from Icons from up are shown as their item spawner picture until you press one: trigger loads it, grip loads it into your hand. Once loaded, it stays real until the game is closed.");
			IconFromMB = Config.Bind("Icons", "IconsFromMB", 150, "Icons from: from how many MB an item is shown as an icon (the board goes in steps of 10; 0 = every item). The whole item counts, attachments too; it is read when the item is shown. Range: 0 ~ 5000.");
			ModularIcons = Config.Bind("Icons", "ModularAsIcons", ModularIconMode.FirstTime, "Modular as icons: Modular Workshop guns and magazines are shown as their item spawner picture until you trigger or grip them, whatever their size. Off: never. FirstTime: only while ModulWorkshop Optimizer has not read their part files yet (the first one can take several GB of memory and stop the game for seconds); without that mod the same as Off. Always: every modular gun too. Those shown as icons are not preloaded either.");
			CustomPreset = Config.Bind("Preset", "Custom", "", "The values that PERFORMANCE > PRESET > CUSTOM brings back. The board writes them when you change a setting there; no need to edit.");
			StatsPanel = Config.Bind("Debug", "StatsPanel", false, "Stats panel: memory, loading and preload figures in a panel left of the board, and on the top display how far Preload is and where a page came from.");
			MBOnCards = Config.Bind("Debug", "MBOnCards", false, "MB on cards: top left of each card, how heavy the whole item is and the memory added when it loaded (pages then load one item at a time).");
			DetailedLog = Config.Bind("Debug", "DetailedLog", false, "Detailed log: writes more to the log (item sizes, a performance line every 30 s, stored parts, ammo, slow frames ...), and every 30 s a line about the whole game (frame times, objects, graphics card), even with the board closed. Turn on when reporting a problem.");
			// Only in this file
			SpawnDistance = Config.Bind("Spawn", "Distance", 1.25f, "Distance in meters from your head where the board appears. Range: 0.3 ~ 4.");
			SpawnHeightOffset = Config.Bind("Spawn", "Height", 0.125f, "Height of the board's center relative to your head, in meters (- = below). Range: -1.5 ~ 1.5.");
			PaletteName = Config.Bind("Color", "Palette", "Field", new ConfigDescription("Color set: Field (navy / coyote / olive drab), Slate (graphite / steel blue), Gunmetal (near monochrome), Midnight (deep navy). Reopen the board to apply.", new AcceptableValueList<string>("Field", "Slate", "Gunmetal", "Midnight")));
			GhostStyle = Config.Bind("Color", "GhostStyle", "Gray", new ConfigDescription("Placement ghost: 'Gray' = plain see-through gray, 'Textured' = the item's own look, see-through.", new AcceptableValueList<string>("Gray", "Textured")));
			GhostColor = Config.Bind("Color", "GhostColor", new Color(0.78f, 0.80f, 0.84f, 1f), "Color of the gray placement ghost (its alpha is GhostAlpha).");
			GhostAlpha = Config.Bind("Color", "GhostAlpha", 0.5f, "Opacity of the placement ghost. Range: 0.05 ~ 1.");
			FootprintAlpha = Config.Bind("Color", "FootprintAlpha", 0.03f, "Opacity of the green footprint shown while placing. The red one (cannot place) is a bit stronger. Range: 0 ~ 1.");
			Haptics = Config.Bind("Haptics", "Haptics", true, "Vibrate the controller when pointing at / pressing the board's buttons and grabbing its handles.");
			OldSettings old = OldSettings.Take(Config);

			// The stash is kept in the game's own data folder, so every mod profile opens the same one
			string localDir = Path.Combine(Paths.ConfigPath, "StashBoard");
			string dir = localDir;
			try { if (!string.IsNullOrEmpty(Application.persistentDataPath)) dir = Path.Combine(Application.persistentDataPath, "StashBoard"); }
			catch (Exception) { }
			Directory.CreateDirectory(dir);
			Backups.AtStart(dir); // before anything here may write the files
			string stashPath = Path.Combine(dir, "stash.json");
			if (dir != localDir)
			{
				string profile = "profile";
				try { profile = new DirectoryInfo(Paths.ConfigPath).Parent.Parent.Name; } catch (Exception) { } // <profile>/BepInEx/config
				StashStore.BringInProfileStash(Path.Combine(localDir, "stash.json"), stashPath, profile);
			}
			Store = new StashStore(stashPath);
			Store.Load();
			Log.LogInfo("Stash file: " + stashPath);
			if (old.ApplyTo(Store.Data)) Store.Save();
			if (!Store.NoWrite) old.Finish(Config); // else they would be gone from both files
			Deleted.Load(Path.Combine(dir, "deleted.json"));
			Ammo.Load(Path.Combine(dir, "ammo.json"));
			Bags.LoadDefs(); // which items are bags (the bag mods' *.stashbag.json)
			Bags.Load(Path.Combine(dir, "bags.json"));
			_sizesPath = Path.Combine(dir, "sizes.json");
			Sizes = SizeRules.LoadOrCreate(_sizesPath);
			ModNames.Load(Path.Combine(dir, "modnames.json"));

			Harmony h = new Harmony(Guid);
			TryPatch(h, typeof(VaultScanPatches), "Items on an open board may be saved twice by scene saves");
			TryPatch(h, typeof(RoundPatches), "Stacks of rounds are split when let go over the board");
			TryPatch(h, typeof(MagazinePatches), "B / Y on a magazine over the board ejects rounds as usual");
			TryPatch(h, typeof(ClipPatches), "B / Y on a clip over the board ejects rounds as usual");
			TryPatch(h, typeof(SpeedloaderPatches), "B / Y on a speedloader over the board ejects rounds as usual");
			TryPatch(h, typeof(GrabLaserPatches), "The grab laser (B / Y) reaches the board's items only up to 3 m");
			TryPatch(h, typeof(PointerPatches), "The board's pointer always shows; B / Y shows no item names");
			TryPatch(h, typeof(WholeItemPatches), "Parts of items on the board (stocks, bolts, attachments) can be moved while stored");
			TryPatch(h, typeof(PlugPatches), "A round or speedloader can go into items on the board");
			try
			{
				int dn = DamagePatches.Apply(h);
				Detail("Items on a board take no damage (" + dn + " item classes).");
			}
			catch (Exception ex) { Log.LogError("Harmony patch DamagePatches failed (items on the board can be damaged, rounds can cook off): " + ex); }
			TryPatch(h, typeof(SceneSavePatches), "The board is not saved / loaded with scene saves");
			if (Bags.Any) TryPatch(h, typeof(BagPatches), "Bags fixed in the air move with the player, cannot be grabbed in the air, or can be spawn locked");
			if (Bags.Any) TryPatch(h, typeof(BagCopyPatches), "A loadout brings its bags with what they hold now, not what they held when it was saved");
			if (Bags.Any) TryPatch(h, typeof(BagSpawnPatch), "Big bags may be thrown off the item spawner");
			TryPatch(h, typeof(MountFixPatches), "Attachments may land on the wrong mount when a gun's mounts differ from when it was stored");
			TryPatch(h, typeof(RoundFixPatches), "Empty stripper clips and speedloaders come back full; partly filled clips do not load");
			try { MountFix.Apply(h); }
			catch (Exception ex) { Log.LogError("Harmony patch MountFix failed (attachments may land on the wrong mount; a failed load is not cleaned up): " + ex); }

			UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, mode) =>
			{
				try { if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single) Board.NewScene(); }
				catch (Exception ex) { Log.LogError("New scene: " + ex); }
			};
			try { WristMenuAPI.CustomButtonsSection.Buttons.Add(new WristMenuButton("StashBoard", OnWristButton)); } // what the old WristMenuAPI.Buttons was
			catch (Exception ex) { Log.LogError("Could not add the StashBoard button to the wrist menu: " + ex); }
			Log.LogInfo(PluginName + " " + VersionLabel + " loaded.");
		}

		private void Update()
		{
			Board.ProcessPendingOpen();
			Bags.Tick(); // bags.json, if it is due
			GameWatch.Tick(); // the Game line in the log, every 30 s
		}

		private void LateUpdate()
		{
			try { BagItem.Tick(); } // a bag in a hand gets its controls (BagItem.cs)
			catch (Exception ex)
			{
				// each new error, not one line per frame
				string what = ex.ToString();
				if (_bagTickErrors.Count < 20 && _bagTickErrors.Add(what)) Log.LogError("Bags: " + what);
			}
		}

		private static readonly System.Collections.Generic.HashSet<string> _bagTickErrors = new System.Collections.Generic.HashSet<string>();

		/// <summary>
		/// Read the settings file and sizes.json again (called when the board opens), so edits made while the game
		/// runs are used without a restart, and are not overwritten later by old values kept in memory.
		/// </summary>
		internal static void ReloadSettings()
		{
			try
			{
				ReloadConfigFile();
			}
			catch (Exception ex)
			{
				if (!_reloadWarned) Log.LogWarning("Could not re-read the settings file: " + ex.Message);
				_reloadWarned = true;
			}
			if (_sizesPath != null) Sizes = SizeRules.LoadOrCreate(_sizesPath);
		}

		// Separate and not inlined: if this BepInEx had no Reload, only this call fails (and is caught above).
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void ReloadConfigFile()
		{
			Cfg.Reload();
		}

		private static void TryPatch(Harmony h, Type t, string effect)
		{
			try
			{
				h.PatchAll(t);
			}
			catch (Exception ex)
			{
				Log.LogError("Harmony patch " + t.Name + " failed (" + effect + "): " + ex);
			}
		}

		private static void OnWristButton(object sender, ButtonClickEventArgs args)
		{
			try
			{
				Board.OpenNew();
			}
			catch (Exception ex)
			{
				Log.LogError("Opening a board failed: " + ex);
			}
		}
	}
}
