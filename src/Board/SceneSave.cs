using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// A scene saved while boards are open (SceneSavePatches): where each board is, and which set and page it shows, go into the
	/// save as a marker the game skips; loading the save opens the boards there again. The shown items are hidden while the game
	/// scans the scene, so the save does not hold a second copy of them.
	/// The marker (one VaultObject per board, ObjectID StashBoard.Board): GenericInts = set, page, locked, board id, and from
	/// 1.3.2-a16 the side panel open (1) or folded away (0), its tab, the SIDE PAGE's set and page, and whether the board shows the
	/// vise (1); GenericStrings = "StashBoard 1", the set's name, the pose as text, and from 1.3.2-a16 the SIDE PAGE's set name.
	/// Older versions read only the first ones; a marker from an older version opens the board as before (panel and tab as last
	/// used, the vise on the first board).
	/// SafehouseProgression (NGA) loads a home with the game's loader too (HomeTravelAction.PopulateHome: ClearExistingSaveableObjects,
	/// then VaultSystem.SpawnObjects as a SceneConfig), so its homes open their boards the same way (docs/dev/game-notes.md).
	/// </summary>
	public partial class Board
	{
		// ---------- saved with the scene ----------

		public const string SaveMarkerId = "StashBoard.Board";

		private class PendingOpen
		{
			public Vector3 Pos;
			public Quaternion Rot;
			public string GroupName;
			public int Group = -1, Page = -1;
			public bool Locked;
			public int PanelOpen = -1, Tab = -1, MiniSet = -1, MiniPage = -1; // -1: not in the save (an older version made it)
			public string MiniSetName;
			public bool HasVise;
			public float Since;
			public VaultFile File;      // the loaded save, and the board's entry taken out of it while the game spawns it
			public VaultObject Marker;
		}

		private static readonly List<PendingOpen> _pendingOpens = new List<PendingOpen>();
		private static VaultFile _lastMarkerFile;
		private static int _lastMarkerFrame = -10;

		/// <summary>Scene save made while the board is open: add where it is (and which set / page) to the save.</summary>
		public void AddSaveMarker(VaultFile file)
		{
			if (AddMarker(file)) LogSceneSave("board", "Scene save: the board is saved with it (" + Group.Name + ", page " + (_pageIndex + 1) + ")");
		}

		// The boards as they were when the scene was left (SteamVR_LoadLevel.Begin closes them): it takes a moment until the scene is
		// gone, and a save made in it had no boards (a SafehouseProgression home, 2026-12-24: its save cassette saves whenever a hand
		// touches it). Until the new scene is there.
		private static VaultFile _leaving;

		internal static void RememberForSceneSave()
		{
			if (!AnyOpen()) return; // asked twice: the first one counts
			_leaving = new VaultFile();
			foreach (Board b in All) if (b != null && b.IsOpen) b.AddMarker(_leaving);
		}

		internal static void AddRememberedMarkers(VaultFile file)
		{
			if (_leaving == null || AnyOpen() || file.Objects == null) return;
			foreach (VaultObject o in _leaving.Objects)
			{
				o.Index = file.Objects.Count;
				file.Objects.Add(o);
			}
			if (_leaving.Objects.Count > 0) StashBoardPlugin.Log.LogInfo("Scene save while the scene is left: " + _leaving.Objects.Count + " board(s) are saved with it, as they were.");
		}

		/// <summary>A new scene is there (Plugin.cs), before anything in it starts.</summary>
		internal static void NewScene()
		{
			_leaving = null;
			ForgetLostSpawns();
		}

		private bool AddMarker(VaultFile file)
		{
			if (_closing || IsMini || file.Objects == null) return false;
			foreach (VaultObject o in file.Objects)
				if (o != null && o.Elements != null && o.Elements.Count > 0 && o.Elements[0] != null && o.Elements[0].ObjectID == SaveMarkerId
					&& o.Elements[0].GenericInts != null && o.Elements[0].GenericInts.Count > 3 && o.Elements[0].GenericInts[3] == _boardId) return false; // this board is in it already
			Vector3 p = transform.position;
			Quaternion r = transform.rotation;
			CultureInfo inv = CultureInfo.InvariantCulture;
			VaultElement el = new VaultElement();
			el.Index = 0;
			el.ObjectID = SaveMarkerId;
			el.Type = "StashBoard";
			el.PosOffset = p;
			el.OrientationForward = transform.forward;
			el.OrientationUp = transform.up;
			el.ObjectAttachedTo = -1;
			el.MountAttachedTo = -1;
			el.LoadedRoundsInChambers = new List<FireArmRoundClass>();
			el.LoadedRoundsInMag = new List<FireArmRoundClass>();
			bool side = _miniGroup != null && Data.Groups.Contains(_miniGroup);
			el.GenericInts = new List<int>
			{
				_groupIndex, _pageIndex, _controlsLocked ? 1 : 0, _boardId,
				_panelOpen ? 1 : 0, _miniView, side ? Data.Groups.IndexOf(_miniGroup) : -1, side && _miniPage != null ? _miniGroup.Pages.IndexOf(_miniPage) : -1,
				_viseBoard == this && _viseRoot != null ? 1 : 0
			};
			el.GenericStrings = new List<string>
			{
				"StashBoard 1", Group.Name,
				string.Join(",", new[] { p.x, p.y, p.z, r.x, r.y, r.z, r.w }.Select(f => f.ToString("R", inv)).ToArray()),
				side ? _miniGroup.Name : ""
			};
			el.GenericVector3s = new List<Vector3> { p };
			el.GenericRotations = new List<Quaternion> { r };
			VaultObject vo = new VaultObject();
			vo.Index = file.Objects.Count;
			vo.IsContainedIn = -1;
			vo.QuickbeltSlotIndex = -1;
			vo.InSlotOfRootObjectIndex = -1;
			vo.InSlotOfElementIndex = -1;
			vo.Elements = new List<VaultElement> { el };
			file.Objects.Add(vo);
			return true;
		}

		private readonly HashSet<string> _saveLogged = new HashSet<string>();

		/// <summary>
		/// Scene saves can come often (SafehouseProgression saves about every 20 s): each kind of line is written once per board,
		/// the next ones only with Detailed log (from 1.3.2-a17).
		/// </summary>
		private void LogSceneSave(string kind, string text)
		{
			if (_saveLogged.Add(kind)) StashBoardPlugin.Log.LogInfo(text + " (next times only with Detailed log).");
			else StashBoardPlugin.Detail(text + ".");
		}

		/// <summary>
		/// A save being loaded: if it has the board, open the board where it was when the save was made.
		/// takeOut: the board's entry is taken out of the file while the game spawns it (and put back after), so the game
		/// does not drop it from the save kept in memory: loading the same save again opens the board again.
		/// A scene save without the board, loaded over the scene (clearScene), closes the board like the scene's other objects.
		/// </summary>
		public static void ReadSaveMarker(VaultFile f, bool takeOut, bool clearScene)
		{
			if (f == null || f.Objects == null) return;
			if (IsOurSpawn(f)) return; // one of StashBoard's own items: never a save with boards (and not logged: 1.3.2-a16 logged each one)
			if (ReferenceEquals(f, _lastMarkerFile) && Time.frameCount - _lastMarkerFrame <= 1) return; // the same load (file and its routine)
			List<VaultObject> markers = new List<VaultObject>();
			foreach (VaultObject o in f.Objects)
				if (o != null && o.Elements != null && o.Elements.Count > 0 && o.Elements[0] != null && o.Elements[0].ObjectID == SaveMarkerId) markers.Add(o);
			if (takeOut)
			{
				// every load the game is asked for (not its routine again): to tell, in a test, what a mod loaded and when
				string what = "Vault load: \"" + f.FileName + "\" (" + f.Type + ", " + f.Objects.Count + " object(s), " + (clearScene ? "clears the scene" : "added to the scene")
					+ ", " + markers.Count + " board(s) in it" + (_pendingOpens.Count > 0 ? "; " + _pendingOpens.Count + " board(s) still waiting to open" : "") + ").";
				if (StashBoardPlugin.IsTest) StashBoardPlugin.Log.LogInfo(what);
				else StashBoardPlugin.Detail(what);
			}
			if (markers.Count == 0)
			{
				if (takeOut && clearScene && f.Type == VaultFileType.SceneConfig && AnyOpen())
				{
					StashBoardPlugin.Log.LogInfo("Scene load: this save was made with no board open; closing the boards.");
					CloseAll();
				}
				return;
			}
			_lastMarkerFile = f;
			_lastMarkerFrame = Time.frameCount;
			CancelPendingOpen("another save with boards is loaded"); // an older pending load: its save gets its boards back
			foreach (VaultObject marker in markers)
			{
				VaultElement el = marker.Elements[0];
				PendingOpen p = new PendingOpen { Pos = el.PosOffset, Since = Time.unscaledTime };
				if (el.OrientationForward.sqrMagnitude > 1e-6f && el.OrientationUp.sqrMagnitude > 1e-6f) p.Rot = Quaternion.LookRotation(el.OrientationForward, el.OrientationUp);
				if (el.GenericVector3s != null && el.GenericVector3s.Count > 0) p.Pos = el.GenericVector3s[0];
				if (el.GenericRotations != null && el.GenericRotations.Count > 0) p.Rot = el.GenericRotations[0];
				else if (el.GenericStrings != null && el.GenericStrings.Count > 2)
				{
					string[] v = el.GenericStrings[2].Split(',');
					float[] n = new float[7];
					bool ok = v.Length == 7;
					for (int i = 0; ok && i < 7; i++) ok = float.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]);
					if (ok) { p.Pos = new Vector3(n[0], n[1], n[2]); p.Rot = new Quaternion(n[3], n[4], n[5], n[6]); }
				}
				if (el.GenericInts != null)
				{
					if (el.GenericInts.Count > 0) p.Group = el.GenericInts[0];
					if (el.GenericInts.Count > 1) p.Page = el.GenericInts[1];
					if (el.GenericInts.Count > 2) p.Locked = el.GenericInts[2] != 0;
					if (el.GenericInts.Count > 4) p.PanelOpen = el.GenericInts[4];
					if (el.GenericInts.Count > 5) p.Tab = el.GenericInts[5];
					if (el.GenericInts.Count > 6) p.MiniSet = el.GenericInts[6];
					if (el.GenericInts.Count > 7) p.MiniPage = el.GenericInts[7];
					if (el.GenericInts.Count > 8) p.HasVise = el.GenericInts[8] == 1;
				}
				if (el.GenericStrings != null && el.GenericStrings.Count > 1) p.GroupName = el.GenericStrings[1];
				if (el.GenericStrings != null && el.GenericStrings.Count > 3) p.MiniSetName = el.GenericStrings[3];
				if (takeOut)
				{
					p.File = f;
					p.Marker = marker;
					f.Objects.Remove(marker);
				}
				_pendingOpens.Add(p);
			}
			StashBoardPlugin.Log.LogInfo("Scene load: " + markers.Count + " board(s) were saved with this scene; they open where they were once the scene's items are out.");
		}

		private static void PutBackMarker(PendingOpen p)
		{
			if (p == null || p.File == null || p.Marker == null || p.File.Objects == null) return;
			if (!p.File.Objects.Contains(p.Marker)) p.File.Objects.Add(p.Marker);
			p.File = null;
			p.Marker = null;
		}

		/// <summary>Boards waiting to open from a loaded save are not opened. why: for the log (said only if some were waiting).</summary>
		public static void CancelPendingOpen(string why)
		{
			if (_pendingOpens.Count > 0)
				StashBoardPlugin.Log.LogInfo("Scene load: " + _pendingOpens.Count + " board(s) from the save were still waiting to open and will not (" + why + ").");
			foreach (PendingOpen p in _pendingOpens) PutBackMarker(p);
			_pendingOpens.Clear();
		}

		/// <summary>Called every frame by the plugin: open the boards from a loaded save once the scene and its items are ready.</summary>
		public static void ProcessPendingOpen()
		{
			if (_pendingOpens.Count == 0) return;
			float age = Time.unscaledTime - _pendingOpens[0].Since;
			if (age > 120f)
			{
				StashBoardPlugin.Log.LogWarning("Gave up opening the boards from the save (the scene never got ready: loading "
					+ SteamVR_LoadLevel.loading + ", a save loading " + GM.IsLoadingVaultFile + ", player " + (GM.CurrentPlayerBody != null) + ").");
				CancelPendingOpen("gave up");
				return;
			}
			if (age < 0.5f || SteamVR_LoadLevel.loading || GM.IsLoadingVaultFile) return;
			if (GM.CurrentPlayerBody == null || GM.CurrentPlayerBody.Head == null || GM.CurrentMovementManager == null) return;
			List<PendingOpen> list = new List<PendingOpen>(_pendingOpens);
			_pendingOpens.Clear();
			foreach (PendingOpen p in list) PutBackMarker(p); // the game has finished spawning the save: it may keep the boards' entries again
			CloseAll();
			// the board that showed the vise opens first: the first board built takes the vise (one for all boards)
			int vi = list.FindIndex(x => x.HasVise);
			if (vi > 0)
			{
				PendingOpen v = list[vi];
				list.RemoveAt(vi);
				list.Insert(0, v);
			}
			foreach (PendingOpen p in list)
			{
				GameObject go = new GameObject("StashBoard");
				Board b = go.AddComponent<Board>();
				try { b.OpenAt(p); }
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogError("A board of the save could not be opened: " + ex);
					b.CloseBoard();
				}
			}
		}

		/// <summary>The set a save names: at its place then if it still has that name (two could have the same before 1.4.0), else by name, else by place; -1: none.</summary>
		private int SavedSet(string name, int at)
		{
			bool there = at >= 0 && at < Data.Groups.Count;
			if (string.IsNullOrEmpty(name) || (there && Data.Groups[at].Name == name)) return there ? at : -1;
			int g = Data.Groups.FindIndex(x => x.Name == name);
			return g >= 0 ? g : there ? at : -1;
		}

		private void OpenAt(PendingOpen p)
		{
			StashBoardPlugin.ReloadSettings();
			Transform head = GM.CurrentPlayerBody.Head;
			Vector3 fwd = head.forward;
			fwd.y = 0f;
			if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
			_openPos = head.position;
			_openRot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
			transform.position = p.Pos;
			transform.rotation = p.Rot;
			int g = SavedSet(p.GroupName, p.Group);
			if (g < 0) g = Data.CurrentGroup;
			Data.CurrentGroup = g;
			_controlsLocked = p.Locked;
			// the side panel as it was (a save from before 1.3.2-a16 has none of it: as last used, the tab OFF)
			Carried c = new Carried { PanelOpen = p.PanelOpen, MiniPage = p.MiniPage };
			int mg = SavedSet(p.MiniSetName, p.MiniSet);
			if (mg >= 0) c.MiniGroup = Data.Groups[mg];
			if (p.Tab >= ViewOff && p.Tab <= ViewAmmo) _miniView = p.Tab;
			_carried = c;
			try { Setup(g, p.Page); }
			finally { _carried = null; }
			UpdateTablePose();
			string[] tabs = { "OFF", "SIDE", "DELETED", "AMMO" };
			StashBoardPlugin.Log.LogInfo("Board opened from the save (" + Group.Name + ", page " + (_pageIndex + 1) + "; side panel "
				+ (_panelOpen ? "open" : "folded away") + ", tab " + tabs[_miniView >= 0 && _miniView < tabs.Length ? _miniView : 0]
				+ (_viseBoard == this && _viseRoot != null ? "; the vise" : "") + (p.PanelOpen < 0 ? "; saved by a version before 1.3.2-a16" : "") + ").");
			OpenedNotes();
		}

		/// <summary>Used by the scan patch: hide shown items while the game scans the scene for a save.</summary>
		public static void SetDisplayedActive(bool active)
		{
			foreach (Board b in All)
				if (b != null) b.SetShownActive(active);
		}

		private void SetShownActive(bool active)
		{
			foreach (Displayed d in _displayed.Values)
			{
				if (d.Obj == null) continue;
				if (!active) d.HiddenContents = ContentsOf(d.Obj); // a bag's contents are hidden with it
				if (d.HiddenContents != null)
					foreach (FVRPhysicalObject c in d.HiddenContents)
						if (c != null) c.gameObject.SetActive(active);
				if (active) d.HiddenContents = null;
				d.Obj.gameObject.SetActive(active);
			}
		}
	}
}
