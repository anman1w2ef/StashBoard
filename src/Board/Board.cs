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
	/// The stash board. Only the items of the page being shown are in the scene as real objects; the pages kept by MEMORY > Keep
	/// pages are real objects too, but turned off (not drawn, no physics). Every other page is data; PRELOAD only loads the models
	/// of its items into memory, without making objects.
	///
	/// The board's code is split by topic into the files of this folder (src/Board); docs/dev/architecture.md lists them. This
	/// file: opening and closing, the nested types, the board's state, and saving.
	///
	/// Local space of the board: +X = player's right, +Y = up, +Z = away from the player (into the board).
	/// The grid surface is the plane z = 0; items sit in front of it (negative z).
	/// Cell (0,0) is the top-left cell.
	/// </summary>
	public partial class Board : MonoBehaviour
	{
		/// <summary>Every open board: the wrist button opens one more each time, each closes with its own CLOSE.</summary>
		public static readonly List<Board> All = new List<Board>();
		private static bool _closingAll;
		private static int _nextBoardId = 1;
		private int _boardId;

		private void Awake()
		{
			_boardId = _nextBoardId++;
			All.Add(this);
		}

		// ---------- opening and closing ----------

		/// <summary>Wrist menu button: one more board in front of you.</summary>
		public static void OpenNew()
		{
			if (GM.CurrentPlayerBody == null || GM.CurrentMovementManager == null)
			{
				StashBoardPlugin.Log.LogWarning("No player body in this scene; cannot open the board.");
				return;
			}
			GameObject go = new GameObject("StashBoard");
			Board b = go.AddComponent<Board>();
			try { b.Open(); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("The board could not be opened: " + ex);
				b.CloseBoard(); // not half a board that stays
			}
		}

		/// <summary>Closes every board (scene change, a save without boards loaded over the scene).</summary>
		public static void CloseAll()
		{
			_closingAll = true;
			try
			{
				foreach (Board b in new List<Board>(All))
					if (b != null && !b._closing) b.CloseBoard();
			}
			finally { _closingAll = false; }
		}

		public bool IsOpen { get { return !_closing; } }

		internal static bool AnyOpen()
		{
			foreach (Board b in All) if (b != null && !b._closing) return true;
			return false;
		}

		/// <summary>True if the object is an item shown on any board.</summary>
		public static bool IsShownAnywhere(FVRPhysicalObject o)
		{
			if (o == null) return false;
			foreach (Board b in All) if (b != null && !b._closing && b._displayedByObj.ContainsKey(o)) return true;
			return false;
		}

		public static bool IsShownItemAnywhere(Collider c)
		{
			foreach (Board b in All) if (b != null && b.IsShownItem(c)) return true;
			return false;
		}

		private void Open()
		{
			StashBoardPlugin.ReloadSettings();
			Transform head = GM.CurrentPlayerBody.Head;
			Vector3 fwd = head.forward;
			fwd.y = 0f;
			if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
			fwd.Normalize();
			_openPos = head.position;
			_openRot = Quaternion.LookRotation(fwd, Vector3.up);
			// Always the same place: straight in front of you, upright, facing you (nothing of the last placement is kept)
			float dist = Mathf.Clamp(StashBoardPlugin.SpawnDistance.Value, 0.3f, 4f);
			float up = Mathf.Clamp(StashBoardPlugin.SpawnHeightOffset.Value, -1.5f, 1.5f);
			transform.position = _openPos + _openRot * new Vector3(0f, up, dist);
			transform.rotation = _openRot;
			Setup(Data.CurrentGroup, -1);
			// the whole board (with its side panel) centered, not just the grid
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			transform.position -= transform.TransformVector(new Vector3((_trayL + trayR) / 2f, 0f, 0f));
			UpdateTablePose();
			OpenedNotes();
		}

		/// <summary>
		/// A board was opened: leaderboard scores are off until the next scene (Scores.cs), said on the top display in Take and
		/// Hold; a warning while the stash was saved by a newer StashBoard than this one (Backups.cs); and which files could not be
		/// read when the game started, so that nothing is saved to them (SaveFile.NoWrite).
		/// </summary>
		private void OpenedNotes()
		{
			List<string> notes = new List<string>();
			bool tnh = false;
			try { tnh = GM.TNH_Manager != null; } catch (Exception) { }
			if (Scores.BoardOpened() && tnh)
				notes.Add(L("Scores of this Take and Hold game are not sent to the leaderboard (a board was opened)", "この Take and Hold のスコアはランキングに送られません（ボードを開いたため）"));
			if (Backups.NewerVersion != null)
				notes.Add(L("The stash was saved by a newer StashBoard (" + Backups.NewerVersion + "): newer data may be lost here. A copy is in StashBoard\\backups. Use the same version in every profile",
					"倉庫は新しい StashBoard（" + Backups.NewerVersion + "）で保存されています。この版では新しいデータが消えることがあります。写しは StashBoard\\backups にあります。全プロファイルを同じ版にしてください"));
			if (SaveFile.Unread.Count > 0)
			{
				string files = string.Join(", ", SaveFile.Unread.ToArray());
				notes.Add(L(files + " could not be read when the game started (another program had it open?). Nothing is saved to it until you restart the game",
					"ゲームの起動時に " + files + " を読み込めませんでした（ほかのソフトが開いていた可能性があります）。ゲームを起動し直すまで、このファイルには保存しません"));
			}
			if (notes.Count > 0) Flash(string.Join(L(" / ", " ／ "), notes.ToArray()), 10f);
		}

		/// <summary>Build the board where it is now and show a page (-1 = the set's last page).</summary>
		private void Setup(int group, int page)
		{
			Perf.Note("built the board");
			_groupIndex = Mathf.Clamp(group, 0, Data.Groups.Count - 1);
			_layout = _rules.LayoutOf(Group);
			_cols = _layout.Cols;
			_rows = _layout.Rows;
			_cs = SetDefaults.CellMeters; // fixed: items are shown at real size, the cells decide how many each takes
			_fit = SetDefaults.FitMargin;
			_edge = _cs * (1f - _fit);
			_bw = _cols * _cs;
			_bh = _rows * _cs;
			_scale = SetScale(Group) / 100f;
			transform.localScale = Vector3.one * _scale;
			_gu = Mathf.Min(_cs, 0.14f) / 0.06f;
			// Buttons, panel, windows: like the grid, scaled with the board. On grids smaller than 12 x 8 they shrink too,
			// keeping the proportions they have next to a 12 x 8 grid (a small inventory gets a small panel).
			_ui = _gu * Mathf.Min(1f, Mathf.Min(_cols / 12f, _rows / 8f));

			_pal = Palette.Get(StashBoardPlugin.PaletteName.Value);
			ChoosePointLayer();
			ExtendPointerReach();
			BuildVisuals();
			ApplyHints();
			LoadTableSettings();
			BuildTable();
			SetControlLock(_controlsLocked);
			_pageIndex = Mathf.Clamp(page >= 0 ? page : Group.LastPage, 0, Group.Pages.Count - 1);
			ShowPage(_pageIndex);
			StartPreload();
			if (StashBoardPlugin.StatsPanel.Value) BuildStatPanel();
			if (!_modScanDone) StartCoroutine(ScanModNames());
		}

		// Size of a page set (kept with the set, the same in every profile)
		public const int MaxCols = 50, MaxRows = 35, MinScale = 10, MaxScale = 150;
		private static int SetCols(StashGroup g) { return Mathf.Clamp(g != null && g.Cols > 0 ? g.Cols : SetDefaults.Cols, 4, MaxCols); }
		private static int SetRows(StashGroup g) { return Mathf.Clamp(g != null && g.Rows > 0 ? g.Rows : SetDefaults.Rows, 3, MaxRows); }
		private static int SetScale(StashGroup g) { return Mathf.Clamp(g != null && g.ScalePercent > 0 ? g.ScalePercent : SetDefaults.ScalePercent, MinScale, MaxScale); }
		/// <summary>Where items may lie on the pages of a set: its whole grid.</summary>
		private static PageLayout SetLayout(StashGroup g) { return new PageLayout(SetCols(g), SetRows(g)); }

		/// <summary>
		/// What a new board takes over while it is built (Setup): from the board it replaces (Rebuild) or from a scene save
		/// (OpenAt). Without it a board opens with the side panel as last used on any board (Data.PanelClosed, Data.MiniSet /
		/// MiniPage): with several boards open, another board's choice (1.3.2-a16).
		/// </summary>
		private class Carried
		{
			public int PanelOpen = -1;        // 1 open, 0 folded away, -1 as last used
			public StashGroup MiniGroup;      // the SIDE PAGE's set (null: as last used)
			public int MiniPage = -1;
		}

		private Carried _carried;             // only while Setup runs

		/// <summary>Grid size changed: rebuild the board at the same place (items are put back), options still open.</summary>
		private void Rebuild(bool reopenOptions)
		{
			Rebuild(reopenOptions, _groupIndex, _pageIndex);
		}

		private void Rebuild(bool reopenOptions, int g, int pg)
		{
			if (IsMini)
			{
				// the side panel's small page view (its set's grid size changed): made again by its board
				if (_miniParent != null) _miniParent.RecreateMini();
				return;
			}
			Vector3 pos = transform.position;
			Quaternion rot = transform.rotation;
			Vector3 bottomWorld = transform.TransformPoint(BottomCenterLocal());
			Vector3 openPos = _openPos;
			Quaternion openRot = _openRot;
			int tab = _optTab, setSel = _setSel, setPage = _setPage;
			bool locked = _controlsLocked;
			List<TableRider> riders = TakeTableRiders(); // what lies on the table goes onto the new board's table
			StashEntry viseGun;
			FVRPhysicalObject vise = HandOverVise(out viseGun); // the platform goes over as it is
			_noHandover = true; // the new board takes this one's page back
			CloseBoard();
			StashBoardPlugin.ReloadSettings();
			GameObject go = new GameObject("StashBoard");
			go.transform.position = pos;
			go.transform.rotation = rot;
			Board b = go.AddComponent<Board>();
			b._openPos = openPos;
			b._openRot = openRot;
			b._optTab = tab;
			b._setSel = setSel;
			b._setPage = setPage;
			b._controlsLocked = locked;
			b._miniView = _miniView; // the side panel's tab stays (a board just opened starts with OFF)
			b._carried = new Carried // the side panel stays as it was on this board
			{
				PanelOpen = _panelOpen ? 1 : 0,
				MiniGroup = _miniGroup,
				MiniPage = _miniGroup != null && _miniPage != null ? _miniGroup.Pages.IndexOf(_miniPage) : -1
			};
			try { b.Setup(g, pg); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("The board could not be made again; it closes: " + ex);
				b.AdoptVise(vise, viseGun); // stored as it closes
				b.CloseBoard();
				return;
			}
			finally { b._carried = null; }
			b.transform.position += bottomWorld - b.transform.TransformPoint(b.BottomCenterLocal());
			b.UpdateTablePose();
			b.PutOnTable(riders);
			b.AdoptVise(vise, viseGun);
			if (reopenOptions) b.OpenOptions();
		}

		public void CloseBoard()
		{
			if (_closing) return;
			_closing = true;
			if (_openedAt >= 0f) ClosingStep(() => LogPerf("board closed after " + (Time.unscaledTime - _openedAt).ToString("0", CultureInfo.InvariantCulture) + " s"));
			ClosingStep(CloseMini); // the side panel's small page view first (its page is stored)
			ClosingStep(() => UpdateBagSlot(false)); // and the BAG slot
			if (IsMini && _miniParent != null)
			{
				if (_miniParent._miniBoard == this) _miniParent._miniBoard = null;
				if (_miniParent._bagSlotBoard == this) _miniParent._bagSlotBoard = null;
			}
			if (_bag != null) ClosingStep(() => _bag.PanelGone(this));
			ClosingStep(BagBoardClosing); // a pouch window, or a bag's panel with windows (BagPanel.cs)
			ClosingStep(CloseVise); // the platform in the vise is stored
			ClosingStep(() => SetItemsLocked(false));
			ClosingStep(HidePage);
			ClosingStep(ClearKept);
			Destroy(gameObject);
		}

		/// <summary>An error in one step does not keep the others from being done, nor the board from going away.</summary>
		private static void ClosingStep(Action step)
		{
			try { step(); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Closing a board: " + ex); }
		}

		private void OnApplicationQuit()
		{
			SnapshotViseForQuit();
			FlushSave();
			StashBoardPlugin.Store.Quit(5000);
			Deleted.WaitForWrites(3000);
			Ammo.WaitForWrites(3000);
			Bags.WaitForWrites(3000);
		}

		private void OnDestroy()
		{
			if (_bag != null) _bag.PanelGone(this);
			BagBoardClosing();
			ModNames.SaveIfChanged();
			ClearKept();
			All.Remove(this);
			if (!AnyOpen()) // not while another board is open (or a new one replaced this one)
			{
				RestorePointerReach();
				_loadedData.Clear();
				_pausedRemovers.Clear(); // what was on the boards is stored, taken or gone
			}
			_loadToken++;
			if (_closing) CloseVise();
			else DropVise(); // destroyed without being closed (the game quits, ...)
			DropTaken();
			FlushSave(StashBoardPlugin.IsTest);
			Font.textureRebuilt -= OnFontTextureRebuilt;
			// If we are destroyed by a scene change, the shown items are being destroyed too.
			// Their data is already in the stash, so nothing is lost.
			foreach (HandState hs in _hands) { DestroyGhost(hs); DestroyNextRound(hs); }
			if (_table != null) Destroy(_table);
			DestroyVise();
			foreach (SpawnerIdShim.Token t in _pendingShims) SpawnerIdShim.Revert(t);
			_pendingShims.Clear();
			DestroyLoadingMarks();
			// the meshes and materials it made (Drawing.cs); the board's own last, as the others' objects used its materials
			FreeOwned(_ownedWindow);
			FreeOwned(_ownedList);
			FreeOwned(_ownedTable);
			FreeOwned(_owned);
		}

		// ---------- types ----------

		private struct PartBox { public float X0, Y0, X1, Y1, Front; }

		private class Displayed
		{
			public StashEntry Entry;
			public FVRPhysicalObject Obj;
			public Vector3 OrigScale;
			public float FrontZ = -0.006f; // its side toward you (board units)
			public List<FVRPhysicalObject> HiddenContents; // a bag's contents, hidden during the game's scene scan
			public float ShownAt; // unscaled time it was put on the board (kept pages keep only settled items)
			// Some parts could not be loaded (missing mod etc.): never re-save it, so the stored data stays complete
			public bool Lossy;
			// Pointer targets added to the item's own colliders (so pointing at the gun itself works)
			public List<BoardPointable> Pointables = new List<BoardPointable>();
			// Size / direction checked against the current rules once after it was shown
			public bool FitChecked;
			// The cells it should take since the size rules changed, when it could not be given them (no room, or too big for the page);
			// 0: it has what it needs. It stays loaded at its old size, on a pink card (1.4.0-a73, the user)
			public int NeedW, NeedH;
			public string NeedText; // what the name window and the top display say about it, made in this language:
			public bool NeedJa;
			// Folding stocks etc. put back (some modular parts appear a little later, so it is retried)
			public bool PartsDone;
			// Trigger the size of the card, attached to the item: the grab laser (B / Y) finds the item when aimed anywhere on its card
			public GameObject CardHit;
			// Parts of the item that were on a layer the player stands on, with their own layer (put back when taken out)
			public List<KeyValuePair<GameObject, int>> MovedLayers = new List<KeyValuePair<GameObject, int>>();
			// Solid colliders of the item (and of what is in its slots) made triggers while it is on the board (put back when taken out)
			public List<Collider> MadeTriggers = new List<Collider>();
			// What is in the item's slots (a game or mod bag, a rig), with its own size: shown as much smaller as the item (1.3.3-a12)
			public Dictionary<FVRPhysicalObject, Vector3> ContentScales = new Dictionary<FVRPhysicalObject, Vector3>();
			// How it was read right after it settled on the board: leaving the page saves it only if it differs from this
			// (what the player changed). In a profile missing a modular part the gun is built differently, so comparing
			// with the stored data would overwrite the full data with the lesser one.
			public VaultFile Base;
			public float BaseAt; // when Base was read (unscaled time)
			// its pieces seen from the front (for card texts it would hide)
			public List<PartBox> PartBoxes = new List<PartBox>();
			public bool SizeRead; // the whole item's textures and models were read (ItemKB)
			public List<PartState> BaseParts;
			public List<string> BaseProxies;
		}

		private class SpawnRequest
		{
			public StashEntry Entry;
			public int Token;
			public bool Done;
			public bool Abandoned;
			public bool Lossy;
			public List<string> Missing = new List<string>();
			public SpawnerIdShim.Token Shim;
			public List<FVRPhysicalObject> Objs;
			public float Started; // realtimeSinceStartup
			public bool Modular;  // a Modular Workshop gun (spawned on its own, see SpawnBlocked)
			public long PartMemory;         // what its part files not read yet will take (NoteParts)
			public List<string> PartFiles;  // and which they are
			public int PartsRead;           // how many of them were read when last looked at, when that was, and when it last went up (Stalled)
			public float PartsLookAt, ProgressAt;
			public Board Owner;
			public VaultFile File;          // the file given to the game's loader (MountFix finds the request by it)
			public List<string> MountFixes; // attachments MountFix put on another mount than the stored number
			public bool Vise;               // the vise's platform (or what sits on it), not an item of the page
			public DeletedItem Taking;      // taken back from the DELETED list, into Hand
			public FVRViveHand Hand;
			// Where the game's loader puts the item. Not part of the board, so it survives closing the board
			// or turning the page while the item is still loading (the loader would fail on a destroyed one).
			public GameObject Anchor;
		}

		private class GhostMesh
		{
			public Mesh Mesh;
			public Vector3 Pos;
			public Quaternion Rot;
			public Vector3 Scale;
			public Material[] Materials;
		}

		private class HandState
		{
			public FVRPhysicalObject LastHeld;
			// last footprint worked out for the held item, and the text built from it (used again while nothing changes)
			public FVRPhysicalObject FpFor;
			public Vector3 FpSize;
			public Quaternion FpRot;
			public int FpKeepW, FpKeepH, FpW, FpH;
			public int SubW, SubH, SubCnt, SubMx;
			public float SubLong, SubShort; // (cm)
			public string SubSrc, SubReason;
			// haptics: the button last pointed at / touched (a light buzz when a new one is reached)
			public BoardButton HoverButton;
			public int HoverFrame = -10;
			public StashEntry SlotEntry;    // item the cursor is on (null: none / empty cell)
			public int SlotFrame = -10;
			public int PlaceKind = -1;      // where the held item would go: -1 none, 0 cells, 1 bin, 2 a stack, 3 the AMMO tab's set
			public int PlaceX, PlaceY, PlaceW, PlaceH;
			public StashEntry PlaceStack;
			// ghost
			public FVRPhysicalObject GhostFor;
			public Bounds GhostBounds;
			public Vector3 GhostMiddle; // MiddleOf
			public Bounds SizeBounds;   // what the footprint is measured from (a round alone, without the rest of its stack)
			public int BaseW, BaseH;
			public string StorableReason;
			public GameObject GhostRoot;
			public GameObject GhostRect;
			public Mesh GhostRectMesh;
			public int RectW = -1, RectH = -1;
			public bool RectValid;
			public GameObject GhostMeshRoot;
			public List<MeshRenderer> GhostMeshRenderers = new List<MeshRenderer>();
			public List<Material> GhostMaterials = new List<Material>();
			public List<Mesh> GhostMeshes = new List<Mesh>(); // copies without the item's vertex colors
			public string SizeSource;
			public float LongCm, ShortCm, DepthM;
			public string HeadTitle, HeadSub; // shown in the top display while placing
			// where one round of the held magazine would go (B / Y): its frame (RoundStacks.cs)
			public GameObject NextRect;
			public Mesh NextMesh;
			public int NextW, NextH;
			public bool OverBin;              // held over the trash bin: released = deleted
			public bool OverAmmo;             // rounds held in front of the AMMO tab: released = into its set (AmmoStore.cs)
			public bool AmmoNear;             // something else held there: a magazine shows if B / Y puts a round in (AmmoMarks.cs)
			public bool Gives;                // it does (buzzed)
			public StashEntry MergeTarget;    // a round held over a stack of the same caliber: released = added to it
			public bool Visible;
			public bool Valid;
			public int X, Y, W, H;
			public Quaternion LocalRot;
		}

		public class BoardButton
		{
			public string Name;
			public Vector3 LocalPos;
			public Vector2 Size;
			public MeshRenderer Renderer;
			public Action OnPress;
			public Action<FVRViveHand> OnGrip; // a button that stands for an item (DELETED): grip takes it into that hand
			public Vector3 PointedAt;      // in the OPTIONS window: where it was pointed at last (board local)
			public Action<float> OnSlide; // a slider's track: while the trigger is held on it, where (0 left ~ 1 right)
			public Action<FVRViveHand, bool> OnTake; // a kind of round (AMMO): grip takes a handful into that hand (pointing: TakePointed), B / Y (true) one round
			public bool IsHandle;
			public Transform Root;   // handles: the part with its decorations (moved as one)
			public string Hint;      // shown in the top display while pointed at / touched (icon buttons)
			public string Help;      // a setting's name in the window: its whole text, shown beside it while pointed at
			public Vector3 Extent;   // table controls: half size for touching
			public Material LockedMat; // handles: look while the controls are locked
			public HandleMode Mode;  // handles: what dragging this part does
			public bool Hover;
			public bool Lit;         // shown "on" (trash mode, the selected page set)
			public int Layer;        // 0 = board, 1 = drop-down list, 2 = window (options / confirm)
			public Material Normal, HoverMat, LitMat;
			public GameObject LitBar; // shown while it is lit (tabs, rows of a list; Look.cs)
			public bool BarLeft;      // its bar at the left (a row of a list), not under it
			public TextMesh Label;
			public int LastPressFrame = -1;
			public float Pad;        // extra hit area around the button (board local)
			public bool Disabled;    // shown dim and cannot be pressed (a setting under one that is OFF)
		}

		private enum ModalKind { None, Confirm, Options }

		// Handle parts: the long bars move the board along one axis, the knob in the middle turns it about that axis
		public enum HandleMode { MoveY, MoveX, Yaw, Pitch, TableHeight, TableSlide, ViseSlide, ViseOut, ViseTurn, WindowMove, BagMove }

		private enum SlotState { Loading, Loaded, Error, MissingParts, NotShown, Icon }

		/// <summary>A text on a card (name top-right, caliber bottom-left) with a dark shadow behind it for contrast.</summary>
		private class SlotText
		{
			public GameObject Go;
			public string Name;   // "SlotName", "SlotCaliber", ... (GameObject.name would allocate every time it is read)
			public TextMesh Main;
			public TextMesh Shadow;
			public string Full;
			public float MaxW;
			public float HomeX;   // where it is across the card while no item hides it (LiftCardTexts)
			public int FitPass;
			public int FitFrame;

			public void SetText(string t)
			{
				Main.text = t;
				if (Shadow != null) Shadow.text = t;
			}
		}

		private class Slot
		{
			public string Id;         // its item's
			public GameObject Fill;   // the card behind the item
			public Mesh Mesh;
			public List<SlotText> Texts = new List<SlotText>();
			public SlotState State;
			public bool Misfit;      // drawn as the card of an item that could not be given its new size (Displayed.NeedW)
			public float W, H;
			public float CaliberMax; // width the caliber may use when no round count is shown
			public float Pad;        // text inset from the card's edges
			public float TextZ = -0.0025f; // depth of its texts (in front of the item)
			public GameObject Icon;   // a large item not loaded (Use icons): the item spawner's picture
			public Mesh IconMesh;
			public GameObject Spinner; // the turning ring while its item loads (LoadingMarks.cs)
			public int StateShown;    // what else it says: parts read, waiting, not now, press again (LongLoads.cs)
			public GameObject Mark;   // and the mark for it
			public Mesh MarkMesh;
			public int LooksModular = -1; // -1: not looked yet
			public float LoadingSince; // realtimeSinceStartup when it began to show loading
			public int X, Y, CellsW, CellsH, Rounds, Capacity; // what it was made for (SlotMatches)
			public string Caliber;
			public string Vault;      // the item's data then (an icon's number of rounds is read from it)
		}

		// ---------- state ----------

		private PageLayout _layout; // where items may lie on the page shown (its grid, or a bag's compartments)
		private int _cols, _rows;   // its grid (_layout.Cols, _layout.Rows)
		private float _cs, _bw, _bh, _fit;
		private float _edge; // space lost around each card (meters): items at real size must fit inside their card
		private float _ui;   // UI scale (buttons, text, panel, handles, windows): keeps the same real size whatever the board size
		private float _gu;   // grid text scale (names / calibers on the cards): grows and shrinks with the board
		private int _pageIndex;
		private int _groupIndex;
		private float _scale = 1f;            // board size (the set's size %); items on it scale with it
		private Vector3 _openPos;             // head position and facing when the board was opened:
		private Quaternion _openRot = Quaternion.identity; // the board's place is remembered relative to these
		private int _loadToken;
		private bool _loading;
		private bool _closing;

		private readonly Dictionary<string, Displayed> _displayed = new Dictionary<string, Displayed>();
		private readonly Dictionary<FVRPhysicalObject, Displayed> _displayedByObj = new Dictionary<FVRPhysicalObject, Displayed>();
		private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>();
		private readonly Dictionary<string, List<string>> _missingParts = new Dictionary<string, List<string>>();
		private readonly HashSet<string> _errorEntries = new HashSet<string>();
		private readonly HashSet<string> _lossyEntries = new HashSet<string>();
		private readonly HashSet<string> _misfits = new HashSet<string>(); // shown with a pink card (Slot.Misfit)
		private readonly List<SpawnerIdShim.Token> _pendingShims = new List<SpawnerIdShim.Token>();
		private readonly HandState[] _hands = { new HandState(), new HandState() };
		private readonly List<BoardButton> _buttons = new List<BoardButton>();
		private readonly List<BoardButton> _handles = new List<BoardButton>();

		private TextMesh _pageText;
		private string _idleSub;
		private int _idleSubPage = -1, _idleSubCount = -1;
		// top display texts kept between frames (made again only when what they show changes)
		private string _idleTitle, _idleTitleFor, _trashSub, _iconSub, _iconSubFor;
		private int _trashSubKey = -1;
		private long _iconSubBytes = -1, _iconSubParts;
		private bool _iconSubJa;
		private GameObject _pageBarRoot;
		private readonly List<BoardButton> _pageBarButtons = new List<BoardButton>();
		private TextMesh _infoText;
		private TextMesh _headSource;                   // "PRELOADED" / "FROM MEMORY" when a page opens, then fades
		private TextMesh _headPreload;                  // "PRELOAD 64%"
		private string _srcText = "";
		private Color _srcColor = Color.white;
		private float _srcStart = -100f, _srcRightX, _srcY, _srcSize;
		private float _rightColW;                       // room the right column takes on the title's line
		private string _fitTitleSrc, _fitTitle;
		private int _fitTitleKey;
		private TextMesh _headTitle;  // top margin: name of the pointed (or held) item
		private float _headTextW = 1f; // room for a line of the top display
		private TextMesh _headSub;    // top margin: its size
		private Font _font;
		private Material _textMat;
		private Material _textShadowMat;
		private Material _tooltipTextMat;
		private readonly List<Renderer> _textRenderers = new List<Renderer>();
		private bool _textHidden;

		// Pointer
		private int _pointLayer = -1;      // layer the game's pointer hits, -1 = none (the board is then used by touch only)

		// Tooltip (item name window)
		private GameObject _tooltipRoot;
		private GameObject _tooltipBack;
		private TextMesh _tooltipText;
		private Renderer _tooltipTextRenderer;
		private StashEntry _tooltipFor;
		private bool _tooltipForTrash;
		private string _tooltipCal;
		private string _tooltipString;
		// per-frame texts are built again only when what they show changes (less garbage for the game's collector)
		private int _infoKey = -1;
		private string _infoIdle;
		private StashEntry _hdrEntry;
		private int _hdrW, _hdrH, _hdrRounds;
		private float _hdrL, _hdrS;
		private bool _hdrTrash;
		private string _hdrCal, _hdrTitle, _hdrSub;
		private bool _hdrJa;
		private string _hintFor, _hintTitle, _hintSub;
		private StashEntry _tooltipEntry;
		private Vector3 _tooltipLocal;
		private int _tooltipFrame = -10;

		// Handles: the side ones move the board in its own plane, the top one turns it (no roll)
		private int _dragHand = -1;
		private bool _dragByTrigger;  // held with the trigger (a pouch window's bar, a bag's grab point with the pointer), not the grip
		private Vector3 _dragBagStart; // a bag's grab point dragged with the pointer: where the bag was
		private Vector3 _dragWinStart, _dragWinHand; // a pouch window's bar: its place and the hand's (or pointer's) at the start, in its panel's axes
		private bool _dragRemote;
		private BoardButton _dragButton;
		private Vector3 _dragStartPos, _dragStartHand, _dragStartHit, _dragRight, _dragUp;
		private Quaternion _dragStartRot, _dragStartHandRot;
		private Plane _dragPlane;
		private readonly List<BoardButton> _rightHandle = new List<BoardButton>();

		// Layout (board local): tray edges with / without the right panel, header row
		private float _trayGridR, _trayPanelR, _trayL, _trayTop, _trayBot, _headMidY, _headH;
		private GameObject _panelRoot;
		private bool _panelOpen = true;
		private BoardButton _panelButton;
		private Material _matIcon, _matHandleKnob, _matHandleKnobHover, _matGear, _matTrashOutline;
		private GameObject _trashHover;
		private Mesh _trashHoverMesh;
		private int _trashHoverW = -1, _trashHoverH = -1;
		private bool _trashHoverRed; // outline of the pointed item: red in TRASH MODE, accent color otherwise

		// Options window state
		private int _optTab = SetsTab; // the page: SetsTab, GeneralTab, PerfTab
		private int _setSel;         // the set chosen in SETS
		private int _optScale;       // board size being edited (percent)
		private int _setPage;        // page of the sets list (ManageRows sets per page)
		private int _cardHitLayer = -2;
		private float _modalScale = 1f;
		private BoardButton _resetButton, _hintButton, _lockButton;
		private bool _controlsLocked;
		private MeshFilter _lockIcon;
		private Mesh _lockClosed, _lockOpen;
		private Material _matHandleLocked, _matTableKnobLocked;
		private float _tableOffset;
		private BoardButton _tableSlide;
		private Vector3 _dragTableStartPos;
		private Mesh _resetIconDlg;
		private float _barSeg = 0.1f;   // length of one move bar (board-local), for the bar on the table
		private Material _matDlgIcon, _matDlgKnob, _matDlgInset, _matDlgButtonLit, _matButtonLit, _matScreenFx, _matBolt;
		private readonly Dictionary<long, Mesh> _buttonMeshes = new Dictionary<long, Mesh>();
		private MeshFilter _panelIcon;
		private Mesh _arrowLeft, _arrowRight;
		private GameObject _boltsGridRight;
		private Vector3 _dragPivot;
		private string _tooltipMeshId;
		// table under the board
		private GameObject _table;
		private BoardButton _tableKnob, _tableKnob2;
		private float _tableDrop, _tableW, _tableD;
		private int _tableLayer = -1;
		private float _dragTableStartDrop, _dragTableStartY;
		private Plane _dragTablePlane;
		private Material _matTableTop, _matTableKnob, _matTableKnobHover, _matTableIcon;
		private const float TableThick = 0.03f, TableKnobSize = 0.14f, TableDropMin = -2f, TableDropMax = 2f, TableOffsetMin = -1.5f, TableOffsetMax = 2f;
		private Mesh _triUp, _triDown, _triUpDim, _triDownDim;
		private readonly List<BoardButton> _bottomHandle = new List<BoardButton>();
		private readonly List<float> _bottomHandleOff = new List<float>();
		private bool _kbOpen;        // renaming: keyboard shown
		private string _kbText = "";
		private bool _kbShift, _kbCaps; // Shift: the next key only
		private TextMesh _kbField;

		// Right-hand panel: page set list, options, facing, trash
		private BoardButton _groupButton;
		private GameObject _dropdownRoot;
		private bool _dropdownOpen;
		private static readonly HashSet<string> _loggedNotStorable = new HashSet<string>();
		private readonly HashSet<string> _containerEntries = new HashSet<string>(); // shown items with slots (bags, rigs)
		private int _ddPage;                      // page of the set list (7 per page)
		private BoardButton _ddAnchor;            // the selector the list hangs under (the board's, or the side panel's small page view's)
		private int _ddSelected;                  // the set shown lit in it
		private Action<int> _ddPick;              // what choosing a set does
		private Mesh _ddUp, _ddDown, _ddUpDim, _ddDownDim;
		private float _panelCx, _panelW;
		private Vector3 _binCenter;
		private Vector2 _binSize;
		private MeshRenderer _binRenderer;
		private Material _matBin, _matBinHot;
		private bool _trashMode;
		private BoardButton _trashButton;
		private BoardButton _clearTableButton;
		private float _clearTableAskUntil = -1f; // the first press of CLEAR TABLE: a second one before this time deletes
		private const string ClearTableLabel = "CLEAR TABLE";
		private GameObject _trashFx;
		private Material _matVignette;
		private bool _tooltipTrash;

		// Windows (options / confirm): while one is open nothing else on the board can be used
		private ModalKind _modal = ModalKind.None;
		private GameObject _modalRoot;
		private Material _matOverlay, _matDialog, _matDlgButton, _matDlgButtonHover, _matDlgDanger, _dlgTextMat;
		private Material _matDlgButtonOff; // a button of a setting under one that is OFF: dark and see-through
		private readonly HashSet<FVRPhysicalObject> _lockedByUs = new HashSet<FVRPhysicalObject>();
		private int _optCols, _optRows;
		private TextMesh _optMsg;
		private Material _matButtonDanger;

		// Cell frames: occupied cells are drawn smaller and fainter
		private Mesh _cellMesh;
		private bool _cellsDirty;

		// Vertex-colored materials (cards, cell frames, footprint, name window) and solid materials (tray)
		private Material _matCells, _matCards, _matFootprint, _matNextRound, _matTooltipVtx;
		private Material _matTray, _matFrame, _matScreen, _matHandle, _matHandleHover;
		private Material _matButton, _matButtonHover;
		private Mesh _tooltipMesh;
		private Palette _pal;
		// Short message shown in the info line (e.g. "Only empty pages can be deleted")
		private string _flashText;
		private float _flashUntil;
		private bool _flashAmmo; // about the rounds: at a bag, over its speedloader panel (AmmoSays)
		private float _tooltipW = -1f, _tooltipH = -1f;
		private int _tooltipTextFrame;
		// Grip on a pointed item: taken out into that hand (done in LateUpdate)
		private FVRViveHand _retrieveHand;
		private StashEntry _retrieveEntry;
		private static Shader _ghostShader;
		// Stash file changes made while showing a page (sizes re-measured, calibers filled in): saved shortly after
		private float _saveAt = -1f;
		private static readonly HashSet<string> _loggedSizes = new HashSet<string>();
		private static Quaternion[] _axisRots;

		private const int MaxGhostMeshes = 96;
		private const float LaserMaxDistance = 25f;
		public const float FarReach = LaserMaxDistance; // how far the game's pointer and grab laser reach the board
		// The game's pointer only reaches as far as the scene allows: raised while the board is open, put back when it closes
		private static FVRSceneSettings _reachScene;
		private static float _reachOrig = -1f;
		private const float LabelCharSize = 0.00114f;   // times _gu: name, caliber and count, all the same (the user, a46)

		private StashData Data { get { return StashBoardPlugin.Store.Data; } }
		private StashGroup Group { get { return _rules.OwnGroup ?? Data.Groups[_groupIndex]; } }
		private StashPage Page { get { return Group.Pages[_pageIndex]; } }

		// ---------- saving (stash.json is written in the background, see StashStore.cs) ----------

		private string _dirtyWhy = "";

		private static int _dataRev; // goes up with every change of the stored data (any board)

		/// <summary>Save after this many seconds (an earlier pending save is kept). why: for the log, filled in by the compiler.</summary>
		private void MarkDirty(float delay = 1f, [System.Runtime.CompilerServices.CallerMemberName] string why = "")
		{
			_dataRev++;
			float at = Time.unscaledTime + delay;
			if (_saveAt < 0f || at < _saveAt) _saveAt = at;
			if (_dirtyWhy.IndexOf(why, StringComparison.Ordinal) < 0 && _dirtyWhy.Length < 60) _dirtyWhy += (_dirtyWhy.Length > 0 ? "+" : "") + why;
		}

		// Actions close together share one save: it is made this long after the first of them (only the pages that changed are
		// made into text again, see StashText, but the whole file is written). Closing the board, a scene change and quitting save at once (OnDestroy,
		// OnApplicationQuit).
		private const float SaveDelay = 1f;

		/// <summary>Save soon (SaveDelay); why (the caller) is counted for the log.</summary>
		private void SaveSoon([System.Runtime.CompilerServices.CallerMemberName] string why = "")
		{
			MarkDirty(SaveDelay, why);
		}

		/// <summary>Writes a pending save now (check: compared with the whole stash, see StashStore.Save).</summary>
		private void FlushSave(bool check = false)
		{
			if (_saveAt < 0f) return;
			_saveAt = -1f;
			SaveRulesFile(check); // stash.json, or ammo.json for the AMMO slot (PageRules.cs)
		}

		// ---------- small helpers ----------

		private static FVRObject LookupObject(string itemId)
		{
			FVRObject fo;
			if (!string.IsNullOrEmpty(itemId) && IM.OD.TryGetValue(itemId, out fo)) return fo;
			return null;
		}

		private static string NameOf(StashEntry e)
		{
			return WithCaliberDot(Plain(!string.IsNullOrEmpty(e.DisplayName) ? e.DisplayName : (e.ItemID ?? "?")), e.Caliber);
		}

		/// <summary>An item's name as it is shown: "Uzi_Nano" without the underscore. What is stored keeps it.</summary>
		private static string Plain(string name)
		{
			return name != null ? name.Replace('_', ' ') : "?";
		}

		private static string NameOf(FVRPhysicalObject o)
		{
			return o == null ? "?" : Plain(o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name);
		}

		private static FVRPhysicalObject ResolveHeld(FVRViveHand hand)
		{
			FVRInteractiveObject ci = hand.CurrentInteractable;
			if (ci == null) return null;
			FVRPhysicalObject p = ci as FVRPhysicalObject;
			if (p != null) return p;
			FVRAlternateGrip g = ci as FVRAlternateGrip;
			if (g != null) return g.PrimaryObject;
			return null;
		}

		private static Vector3 HandPoint(FVRViveHand hand)
		{
			return hand.PointingTransform != null ? hand.PointingTransform.position : hand.transform.position;
		}
	}
}
