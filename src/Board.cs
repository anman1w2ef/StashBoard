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
	/// The stash board. Only the items of the page being shown exist as real objects; every other page is data.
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

		// ---------- static entry points ----------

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
			b.Open();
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

		private static bool AnyOpen()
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

		// ---------- saved with the scene ----------

		public const string SaveMarkerId = "StashBoard.Board";

		private class PendingOpen
		{
			public Vector3 Pos;
			public Quaternion Rot;
			public string GroupName;
			public int Group = -1, Page = -1;
			public bool Locked;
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
			if (_closing || IsMini || file.Objects == null) return;
			foreach (VaultObject o in file.Objects)
				if (o != null && o.Elements != null && o.Elements.Count > 0 && o.Elements[0] != null && o.Elements[0].ObjectID == SaveMarkerId
					&& o.Elements[0].GenericInts != null && o.Elements[0].GenericInts.Count > 3 && o.Elements[0].GenericInts[3] == _boardId) return; // this board is in it already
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
			el.GenericInts = new List<int> { _groupIndex, _pageIndex, _controlsLocked ? 1 : 0, _boardId };
			el.GenericStrings = new List<string>
			{
				"StashBoard 1", Group.Name,
				string.Join(",", new[] { p.x, p.y, p.z, r.x, r.y, r.z, r.w }.Select(f => f.ToString("R", inv)).ToArray())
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
			StashBoardPlugin.Log.LogInfo("Scene save: the board is saved with it (" + Group.Name + ", page " + (_pageIndex + 1) + ").");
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
			if (ReferenceEquals(f, _lastMarkerFile) && Time.frameCount - _lastMarkerFrame <= 1) return; // the same load (file and its routine)
			List<VaultObject> markers = new List<VaultObject>();
			foreach (VaultObject o in f.Objects)
				if (o != null && o.Elements != null && o.Elements.Count > 0 && o.Elements[0] != null && o.Elements[0].ObjectID == SaveMarkerId) markers.Add(o);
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
			CancelPendingOpen(); // an older pending load: its save gets its boards back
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
				}
				if (el.GenericStrings != null && el.GenericStrings.Count > 1) p.GroupName = el.GenericStrings[1];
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

		public static void CancelPendingOpen()
		{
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
				CancelPendingOpen();
				StashBoardPlugin.Log.LogWarning("Gave up opening the boards from the save (the scene never got ready).");
				return;
			}
			if (age < 0.5f || SteamVR_LoadLevel.loading || GM.IsLoadingVaultFile) return;
			if (GM.CurrentPlayerBody == null || GM.CurrentPlayerBody.Head == null || GM.CurrentMovementManager == null) return;
			List<PendingOpen> list = new List<PendingOpen>(_pendingOpens);
			_pendingOpens.Clear();
			foreach (PendingOpen p in list) PutBackMarker(p); // the game has finished spawning the save: it may keep the boards' entries again
			CloseAll();
			foreach (PendingOpen p in list)
			{
				GameObject go = new GameObject("StashBoard");
				Board b = go.AddComponent<Board>();
				b.OpenAt(p);
			}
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
			int g = -1;
			if (!string.IsNullOrEmpty(p.GroupName)) g = Data.Groups.FindIndex(x => x.Name == p.GroupName);
			if (g < 0 && p.Group >= 0 && p.Group < Data.Groups.Count) g = p.Group;
			if (g < 0) g = Data.CurrentGroup;
			Data.CurrentGroup = g;
			_controlsLocked = p.Locked;
			Setup(g, p.Page);
			UpdateTablePose();
			StashBoardPlugin.Log.LogInfo("Board opened from the save (" + Group.Name + ").");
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
			// Folding stocks etc. put back (some modular parts appear a little later, so it is retried)
			public bool PartsDone;
			// Trigger the size of the card, attached to the item: the grab laser (B / Y) finds the item when aimed anywhere on its card
			public GameObject CardHit;
			// Parts of the item that were on a layer the player stands on, with their own layer (put back when taken out)
			public List<KeyValuePair<GameObject, int>> MovedLayers = new List<KeyValuePair<GameObject, int>>();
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
			public string SubSrc, SubReason;
			// size of the held item before its ghost exists (to see whether any part of it is at the board)
			public FVRPhysicalObject MeasuredFor;
			public Bounds MeasuredBounds;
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
			public string SizeSource;
			public float LongCm, ShortCm, DepthM;
			public string HeadTitle, HeadSub; // shown in the top display while placing
			public bool OverBin;              // held over the trash bin: released = deleted
			public bool OverAmmo;             // rounds held in front of the AMMO tab: released = into its set (AmmoStore.cs)
			public StashEntry MergeTarget;    // a round held over a stack of the same caliber: released = added to it
			public bool Visible;
			public bool Valid;
			public int X, Y, W, H;
			public Quaternion LocalRot;
			// own laser (only when the game's pointer cannot be used)
			public LineRenderer Laser;
			public GameObject LaserDot;
		}

		public class BoardButton
		{
			public string Name;
			public Vector3 LocalPos;
			public Vector2 Size;
			public MeshRenderer Renderer;
			public Action OnPress;
			public Action<FVRViveHand> OnGrip; // a button that stands for an item (DELETED): grip takes it into that hand
			public Action<FVRViveHand, bool> OnTake; // a kind of round (AMMO): grip takes a handful into that hand (pointing: TakePointed), B / Y (true) one round
			public bool IsHandle;
			public Transform Root;   // handles: the part with its decorations (moved as one)
			public string Hint;      // shown in the top display while pointed at / touched (icon buttons)
			public string Help;      // window "?" buttons: shown at the window's bottom while pointed at
			public Vector3 Extent;   // table controls: half size for touching
			public Material LockedMat; // handles: look while the controls are locked
			public HandleMode Mode;  // handles: what dragging this part does
			public bool Hover;
			public bool Lit;         // shown "on" (trash mode, the selected page set)
			public int Layer;        // 0 = board, 1 = drop-down list, 2 = window (options / confirm)
			public Material Normal, HoverMat, LitMat;
			public TextMesh Label;
			public int LastPressFrame = -1;
			public float Pad;        // extra hit area around the button (board local)
			public bool Disabled;    // shown dim and cannot be pressed (a setting under one that is OFF)
		}

		private enum ModalKind { None, Confirm, Options }

		// Handle parts: the long bars move the board along one axis, the knob in the middle turns it about that axis
		public enum HandleMode { MoveY, MoveX, Yaw, Pitch, TableHeight, TableSlide, ViseSlide, ViseOut, ViseTurn }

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
			public GameObject Fill;   // the card behind the item
			public Mesh Mesh;
			public List<SlotText> Texts = new List<SlotText>();
			public SlotState State;
			public float W, H;
			public float CaliberMax; // width the caliber may use when no round count is shown
			public float Pad;        // text inset from the card's edges
			public float TextZ = -0.0025f; // depth of its texts (in front of the item)
			public GameObject Icon;   // a large item not loaded (Use icons): the item spawner's picture
			public Mesh IconMesh;
			public int X, Y, CellsW, CellsH, Rounds, Capacity; // what it was made for (SlotMatches)
			public string Caliber;
			public string Vault;      // the item's data then (an icon's number of rounds is read from it)
		}

		// Render order of the see-through parts (fixed, so nothing flickers when you move around).
		// All below 3000, where Unity UI draws (the wrist menu, Modular Workshop's menus): those are drawn after the board,
		// so one in front of the board stays solid instead of being washed out by the board's see-through layers.
		// Behind the board they are still hidden by its solid tray.
		private const int QBase = 2800;
		private const int QScreenFx = QBase;       // screen shading and corner marks, under everything on the screens
		private const int QCells = QBase + 1;
		private const int QCards = QBase + 2;
		private const int QFootprint = QBase + 3;
		private const int QButton = QBase + 4;
		private const int QTextShadow = QBase + 5;
		private const int QText = QBase + 6;
		private const int QTable = QBase + 7;      // the clear boxes under the table
		private const int QTableIcon = QBase + 8;
		private const int QGhost = QBase + 10;
		private const int QOverlay = QBase + 90;   // darkens the board behind a window
		private const int QDialog = QBase + 91;    // window background
		private const int QDialogInset = QBase + 92; // darker panels inside a window, drop-down backing
		private const int QDialogButton = QBase + 93;
		private const int QDialogText = QBase + 94;
		private const int QTooltip = QBase + 100;
		private const int QTooltipText = QBase + 101;
		private const int QLaser = QBase + 110;

		// ---------- state ----------

		private int _cols, _rows;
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
		private long _iconSubBytes = -1;
		private bool _iconSubWhole, _iconSubJa;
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
		private int _pointLayer = -1;      // layer the game's pointer hits, -1 = use own laser
		private Texture2D _dotTexture;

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
		private int _optTab;         // 0 = size, 1 = page sets, 2 = table, 3 = ammo, 4 = performance, 5 = vise, 6 = pointer
		private int _setTab;         // last of the SET OPTIONS tabs (0 size, 2 table, 3 ammo)
		private int _uniTab = 6;     // last of the UNIVERSAL OPTIONS tabs (6 pointer, 5 vise)
		private bool _optDdOpen;     // set list of the SET OPTIONS tabs open
		private int _optDdPage;      // its page (7 per page)
		private int _setSel;         // set selected in the sets tab
		private int _sizeSel = -1;   // set whose size is edited in the size tab (-1 = the shown one)
		private int _optScale;       // board size being edited (percent)
		private int _setPage;        // page of the sets list (7 sets per page)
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
		private TextMesh _optTblFwd;
		private Mesh _resetIconDlg;
		private float _barSeg = 0.1f;   // length of one move bar (board-local), for the bar on the table
		private Material _matDlgIcon, _matDlgInset, _matDlgButtonLit, _matButtonLit, _matScreenFx, _matBolt;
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
		private TextMesh _optTblLen, _optTblDepth, _optTblDrop;
		private const float TableThick = 0.03f, TableKnobSize = 0.14f, TableDropMin = -2f, TableDropMax = 2f, TableOffsetMin = -1.5f, TableOffsetMax = 2f;
		private Mesh _triUp, _triDown, _triUpDim, _triDownDim;
		private readonly List<BoardButton> _bottomHandle = new List<BoardButton>();
		private readonly List<float> _bottomHandleOff = new List<float>();
		private bool _kbOpen;        // renaming: keyboard shown
		private string _kbText = "";
		private bool _kbShift = true;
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
		private TextMesh _optColsText, _optRowsText, _optScaleText, _optMsg;
		private Material _matButtonDanger;

		// Cell frames: occupied cells are drawn smaller and fainter
		private Mesh _cellMesh;
		private bool _cellsDirty;

		// Vertex-colored materials (cards, cell frames, footprint, name window) and solid materials (tray)
		private Material _matCells, _matCards, _matFootprint, _matTooltipVtx;
		private Material _matTray, _matFrame, _matScreen, _matHandle, _matHandleHover;
		private Material _matButton, _matButtonHover, _matLaser, _matLaserOn, _matLaserDot;
		private Mesh _tooltipMesh;
		private Palette _pal;
		// Short message shown in the info line (e.g. "Only empty pages can be deleted")
		private string _flashText;
		private float _flashUntil;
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
		private const float LabelCharSize = 0.00124f;   // times _ui (corner name, count)
		private const float CaliberCharSize = 0.00106f; // times _ui (a little smaller than the count)

		private StashData Data { get { return StashBoardPlugin.Store.Data; } }
		private StashGroup Group { get { return _ammoSlot ? Ammo.SlotGroup : Data.Groups[_groupIndex]; } }
		private StashPage Page { get { return Group.Pages[_pageIndex]; } }

		// ---------- lifecycle ----------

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
			transform.position = _openPos + _openRot * new Vector3(0f, StashBoardPlugin.SpawnHeightOffset.Value, dist);
			transform.rotation = _openRot;
			Setup(Data.CurrentGroup, -1);
			// the whole board (with its side panel) centered, not just the grid
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			transform.position -= transform.TransformVector(new Vector3((_trayL + trayR) / 2f, 0f, 0f));
			UpdateTablePose();
		}

		/// <summary>Build the board where it is now and show a page (-1 = the set's last page).</summary>
		private void Setup(int group, int page)
		{
			Perf.Note("built the board");
			_groupIndex = Mathf.Clamp(group, 0, Data.Groups.Count - 1);
			_cols = SetCols(Group);
			_rows = SetRows(Group);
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
			int tab = _optTab, sel = _sizeSel, setSel = _setSel, setPage = _setPage, setTab = _setTab, uniTab = _uniTab;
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
			b._setTab = setTab;
			b._uniTab = uniTab;
			b._sizeSel = sel;
			b._setSel = setSel;
			b._setPage = setPage;
			b._controlsLocked = locked;
			b._miniView = _miniView; // the side panel's tab stays (a board just opened starts with OFF)
			b.Setup(g, pg);
			b.transform.position += bottomWorld - b.transform.TransformPoint(b.BottomCenterLocal());
			b.UpdateTablePose();
			b.PutOnTable(riders);
			b.AdoptVise(vise, viseGun);
			if (reopenOptions) b.OpenOptions();
		}

		public void CloseBoard()
		{
			if (_closing) return;
			if (_openedAt >= 0f) LogPerf("board closed after " + (Time.unscaledTime - _openedAt).ToString("0", CultureInfo.InvariantCulture) + " s");
			_closing = true;
			CloseMini(); // the side panel's small page view first (its page is stored)
			if (IsMini && _miniParent != null && _miniParent._miniBoard == this) _miniParent._miniBoard = null;
			CloseVise(); // the platform in the vise is stored
			SetItemsLocked(false);
			HidePage();
			ClearKept();
			Destroy(gameObject);
		}

		private void OnApplicationQuit()
		{
			SnapshotViseForQuit();
			FlushSave();
			StashBoardPlugin.Store.Quit(5000);
			Deleted.WaitForWrites(3000);
			Ammo.WaitForWrites(3000);
		}

		// ---------- which mod each stored part comes from (for "Missing mod" in other profiles) ----------

		private static bool _modScanDone;

		private IEnumerator ScanModNames()
		{
			_modScanDone = true;
			yield return null;
			float w0 = Time.realtimeSinceStartup;
			while (!Loaders.Ready() && Time.realtimeSinceStartup - w0 < 180f)
			{
				yield return null;
				if (_closing || this == null) { _modScanDone = false; yield break; }
			}
			int before = ModNames.Count, n = 0;
			List<StashEntry> all = new List<StashEntry>();
			foreach (StashGroup g in Data.Groups)
				foreach (StashPage p in g.Pages) all.AddRange(p.Entries);
			all.AddRange(ViseData.Items);
			all.AddRange(Ammo.SlotPage.Entries);
			foreach (DeletedItem it in Deleted.Items) all.Add(it.Item);
			foreach (StashEntry e in all)
			{
				if (_closing || this == null) { _modScanDone = false; yield break; }
				if (e == null) continue;
				VaultFile vf = null;
				try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
				catch (Exception) { }
				foreach (string id in ElementIds(vf)) ModNames.Learn(id);
				if (++n % 8 == 0) yield return null; // a few per frame
			}
			ModNames.SaveIfChanged();
			StashBoardPlugin.Log.LogInfo("Mod names: " + ModNames.Count + " stored part(s) known (" + (ModNames.Count - before) + " new) from " + all.Count
				+ " item(s)" + (ModNames.SampleBundle != null ? "; bundle path looks like: " + ModNames.SampleBundle : "") + ".");
		}

		private void OnDestroy()
		{
			ModNames.SaveIfChanged();
			ClearKept();
			All.Remove(this);
			if (!AnyOpen()) RestorePointerReach(); // not while another board is open (or a new one replaced this one)
			_loadToken++;
			if (_closing) CloseVise();
			else DropVise(); // destroyed without being closed (the game quits, ...)
			DropTaken();
			FlushSave(StashBoardPlugin.IsTest);
			Font.textureRebuilt -= OnFontTextureRebuilt;
			// If we are destroyed by a scene change, the shown items are being destroyed too.
			// Their data is already in the stash, so nothing is lost.
			foreach (HandState hs in _hands) DestroyGhost(hs);
			if (_table != null) Destroy(_table);
			DestroyVise();
			foreach (SpawnerIdShim.Token t in _pendingShims) SpawnerIdShim.Revert(t);
			_pendingShims.Clear();
		}

		// ---------- pointer setup ----------

		/// <summary>Pick a layer that the game's UI pointer raycasts against (same layer as the item spawner's buttons).</summary>
		private static void ExtendPointerReach()
		{
			try
			{
				FVRSceneSettings ss = GM.CurrentSceneSettings;
				if (ss == null) return;
				if (_reachScene != ss)
				{
					_reachScene = ss;
					_reachOrig = ss.MaxPointingDistance;
				}
				if (ss.MaxPointingDistance < LaserMaxDistance)
				{
					StashBoardPlugin.Detail("Pointer reach " + _reachOrig.ToString("0.0") + " m -> " + LaserMaxDistance + " m while the board is open.");
					ss.MaxPointingDistance = LaserMaxDistance;
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not extend the pointer's reach: " + ex.Message); }
		}

		private static void RestorePointerReach()
		{
			try
			{
				if (_reachScene != null && _reachOrig >= 0f && GM.CurrentSceneSettings == _reachScene) _reachScene.MaxPointingDistance = _reachOrig;
			}
			catch (Exception) { }
			_reachScene = null;
			_reachOrig = -1f;
		}

		/// <summary>
		/// Layers the player's movement uses (standing on, stepping up, being blocked, teleporting). Its casts also hit
		/// trigger colliders, so nothing of the board may be on these layers, or the player climbs onto the board and table.
		/// </summary>
		private static int MovementLayers()
		{
			int m = 0;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				if (mm != null) m = mm.LM_TeleCast.value | mm.LM_PointSearch.value;
			}
			catch (Exception) { }
			int env = LayerMask.NameToLayer("Environment");
			if (env >= 0) m |= 1 << env;
			return m;
		}

		private void ChoosePointLayer()
		{
			_pointLayer = -1;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				if (mm == null || mm.Hands == null || mm.Hands.Length == 0 || mm.Hands[0] == null) return;
				int mask = mm.Hands[0].PointingLayerMask.value;
				int move = MovementLayers();
				int best = -1;
				int bestScore = -1;
				List<string> all = new List<string>();
				for (int i = 0; i < 32; i++)
				{
					if ((mask & (1 << i)) == 0) continue;
					string n = LayerMask.LayerToName(i) ?? "";
					bool moves = (move & (1 << i)) != 0;
					all.Add(i + ":" + n + (moves ? " (movement)" : ""));
					if (moves) continue; // the player would stand on the board
					string l = n.ToLowerInvariant();
					// Interactable first (the hand only reacts to interactive objects there), then UI-like layers; Default and AI bodies last
					int score = 2;
					if (i == 0 || l == "default") score = 0;
					if (l.Contains("agent") || l.Contains("sosig")) score = 1;
					if (l.Contains("interact")) score = 3;
					if (l.Contains("point")) score += 4;
					if (l.Contains("ui")) score += 3;
					if (score > bestScore) { bestScore = score; best = i; }
				}
				StashBoardPlugin.Detail("Game pointer layers: " + string.Join(", ", all.ToArray()) + "; player movement layers 0x" + move.ToString("X8")
					+ ", casts hit triggers: " + Physics.queriesHitTriggers + ".");
				_pointLayer = best;
				if (best >= 0) StashBoardPlugin.Detail("Using the game's pointer on layer " + best + " (" + LayerMask.LayerToName(best) + ")");
				else StashBoardPlugin.Log.LogInfo("The game's pointer has no layer that player movement ignores; using StashBoard's own laser.");
			}
			catch (Exception ex)
			{
				_pointLayer = -1;
				StashBoardPlugin.Log.LogWarning("Could not set up the game's pointer, using own laser: " + ex.Message);
			}
		}

		private void AddPointable(GameObject go, BoardPointable.PointKind kind, object target)
		{
			AddPointable(go, kind, target, new Vector3(1f, 1f, 0.02f / Mathf.Max(0.001f, go.transform.lossyScale.z)));
		}

		/// <summary>size = collider size in the object's local units.</summary>
		private void AddPointable(GameObject go, BoardPointable.PointKind kind, object target, Vector3 size)
		{
			if (_pointLayer < 0) return;
			go.layer = _pointLayer;
			BoxCollider bc = go.AddComponent<BoxCollider>();
			bc.isTrigger = true;
			bc.size = size;
			BoardPointable p = go.AddComponent<BoardPointable>();
			p.Owner = this;
			p.Kind = kind;
			p.Target = target;
			p.MaxPointingRange = LaserMaxDistance;
		}

		// ---------- visuals ----------

		private void BuildVisuals()
		{
			_matCells = MakeMat(Color.white, QCells);
			_matCards = MakeMat(Color.white, QCards);
			_matFootprint = MakeMat(Color.white, QFootprint);
			_matTooltipVtx = MakeMat(Color.white, QTooltip);
			_matTray = MakeSolidMat(_pal.Tray);
			_matFrame = MakeSolidMat(_pal.Frame);
			_matScreen = MakeSolidMat(_pal.Screen);
			_matHandle = MakeSolidMat(Color.Lerp(_pal.Frame, Color.black, 0.45f));
			_matHandleHover = MakeSolidMat(_pal.Accent);
			_matHandleKnob = MakeSolidMat(Color.Lerp(_pal.Frame, Color.white, 0.22f));
			_matHandleKnobHover = MakeSolidMat(Color.Lerp(_pal.Accent, Color.white, 0.15f));
			_matBolt = MakeSolidMat(_pal.Bolt);
			// Buttons: the body mesh carries the shading (lighter rim on top, darker toward the bottom), the material its color
			_matButton = MakeMat(Tint(_pal.Button), QButton);
			_matButtonHover = MakeMat(Tint(_pal.Accent * 0.66f), QButton);
			_matButtonLit = MakeMat(Tint(_pal.Accent * 0.56f), QButton);
			_matButtonDanger = MakeMat(Tint(new Color(0.60f, 0.12f, 0.10f)), QButton);
			_matGear = MakeMat(Tint(Color.Lerp(_pal.Button, Color.white, 0.16f)), QButton);
			_matScreenFx = MakeMat(Color.white, QScreenFx);
			_matIcon = MakeMat(Color.white, QTextShadow);
			_matLaser = MakeMat(new Color(0.6f, 0.8f, 1f, 0.35f), QLaser);
			_matLaserOn = MakeMat(new Color(0.4f, 0.9f, 1f, 0.9f), QLaser);
			_matLaserDot = MakeMat(new Color(0.6f, 0.95f, 1f, 1f), QLaser + 1);
			_matLaserDot.mainTexture = DotTexture();
			_matBin = MakeMat(Tint(new Color(0.28f, 0.07f, 0.06f)), QButton);
			_matBinHot = MakeMat(Tint(new Color(0.80f, 0.16f, 0.10f)), QButton);
			_matVignette = MakeMat(Color.white, QFootprint);
			_matTrashOutline = MakeMat(Color.white, QFootprint);
			_matOverlay = MakeMat(new Color(0f, 0f, 0f, 0.62f), QOverlay);
			_matDialog = MakeMat(Color.white, QDialog);
			_matDlgButton = MakeMat(Tint(Color.Lerp(_pal.Button, Color.white, 0.07f)), QDialogButton);
			_matDlgButtonHover = MakeMat(Tint(_pal.Accent * 0.66f), QDialogButton);
			{
				Color off = Color.Lerp(_pal.Button, Color.black, 0.55f);
				off.a = 0.45f;
				_matDlgButtonOff = MakeMat(off, QDialogButton);
			}
			_matDlgButtonLit = MakeMat(Tint(_pal.Accent * 0.56f), QDialogButton);
			_matDlgDanger = MakeMat(Tint(new Color(0.62f, 0.12f, 0.09f)), QDialogButton);
			_matDlgIcon = MakeMat(Color.white, QDialogText);
			_matDlgInset = MakeMat(Color.white, QDialogInset);

			_font = (Font)Resources.GetBuiltinResource(typeof(Font), "Arial.ttf");
			string ascii = "";
			for (int ch = 32; ch < 127; ch++) ascii += (char)ch;
			_font.RequestCharactersInTexture(ascii, 64);
			_font.RequestCharactersInTexture(ascii, 64, FontStyle.Bold);
			_textMat = MakeTextMaterial(QText);
			_textShadowMat = MakeTextMaterial(QTextShadow);
			_tooltipTextMat = MakeTextMaterial(QTooltipText);
			_dlgTextMat = MakeTextMaterial(QDialogText);
			Font.textureRebuilt += OnFontTextureRebuilt;

			float u = _ui;

			// ---- The tray (like H3VR2's stash): solid gray housing, raised frames, black screens
			float sx = _bw / 2f + 0.006f * u;              // grid screen half width
			float syTop = _bh / 2f + 0.006f * u;           // grid screen top
			float syBot = -_bh / 2f - 0.006f * u;          // grid screen bottom
			float hx = Mathf.Max(sx, 0.40f * u);           // half width of the tray around the grid (room for the bottom buttons on small grids)
			float ft = 0.012f * u;      // frame thickness
			const float fd = 0.014f;    // how far the frames stick out
			float fz = 0.001f - fd / 2f;
			// Top row: item display over the grid (name / size of the pointed item); over the panel: page set + options
			_headH = 0.075f * u;
			float headBot = syTop + ft + 0.014f * u;
			float headTop = headBot + _headH;
			_headMidY = (headBot + headTop) / 2f;
			// Right-hand panel
			_panelW = 0.56f * u;
			float px0 = hx + ft + 0.03f * u;
			_panelCx = px0 + _panelW / 2f;
			float pBot = Mathf.Min(syBot, syTop - 0.44f * u);   // the panel is at least this tall
			_panelBot = pBot;
			_trayTop = headTop + ft + 0.02f * u;
			_trayBot = Mathf.Min(syBot - ft - 0.02f * u, pBot - ft - 0.02f * u); // (the page bar is above the board now)
			_trayL = -hx - 0.029f * u;
			_trayGridR = hx + ft + 0.02f * u;
			_trayPanelR = px0 + _panelW + ft + 0.02f * u;
			const float trayDepth = HousingDepth;
			float bi = 0.009f * u; // screws in the corners of the housing
			AddBolt(new Vector3(_trayL + bi, _trayTop - bi, 0f), null, 0);
			AddBolt(new Vector3(_trayL + bi, _trayBot + bi, 0f), null, 1);
			_boltsGridRight = new GameObject("BoltsGridRight");
			_boltsGridRight.transform.SetParent(transform, false);
			AddBolt(new Vector3(_trayGridR - bi, _trayTop - bi, 0f), _boltsGridRight.transform, 2);
			AddBolt(new Vector3(_trayGridR - bi, _trayBot + bi, 0f), _boltsGridRight.transform, 3);
			{
				// Housing around the grid, open behind it: a box 20 cm deep, so items reaching behind the grid's face
				// are not cut off; its back is the dark screen
				float zc = 0.001f + trayDepth / 2f;
				float L = _trayL, R = _trayGridR, T = _trayTop, B = _trayBot;
				MakeCube("TrayTop", new Vector3((L + R) / 2f, (syTop + T) / 2f, zc), new Vector3(R - L, T - syTop, trayDepth), _matTray);
				MakeCube("TrayBottom", new Vector3((L + R) / 2f, (B + syBot) / 2f, zc), new Vector3(R - L, syBot - B, trayDepth), _matTray);
				MakeCube("TrayLeft", new Vector3((L - sx) / 2f, (syTop + syBot) / 2f, zc), new Vector3(-sx - L, syTop - syBot, trayDepth), _matTray);
				MakeCube("TrayRight", new Vector3((sx + R) / 2f, (syTop + syBot) / 2f, zc), new Vector3(R - sx, syTop - syBot, trayDepth), _matTray);
				// back of the well: dark toward you, housing color seen from behind
				const float darkT = 0.004f;
				MakeCube("WellBack", new Vector3(0f, (syTop + syBot) / 2f, 0.001f + WellDepth + darkT / 2f), new Vector3(sx * 2f, syTop - syBot, darkT), _matScreen);
				MakeCube("WellBackOuter", new Vector3(0f, (syTop + syBot) / 2f, 0.001f + (WellDepth + darkT + trayDepth) / 2f), new Vector3(sx * 2f, syTop - syBot, trayDepth - WellDepth - darkT), _matTray);
			}
			MakeFrame("Frame", 0f, sx, syTop, syBot, ft, fd, fz, null);
			// the grid's face: not drawn (you look into the box), still what the pointer hits
			GameObject screen = MakeQuad("Screen", new Vector3(0f, (syTop + syBot) / 2f, 0.0005f), new Vector2(sx * 2f, syTop - syBot), _matScreen);
			screen.GetComponent<MeshRenderer>().enabled = false;
			AddPointable(screen, BoardPointable.PointKind.Surface, null);
			GameObject wellFx = BuildScreenFx("ScreenFx", null, -sx, syBot, sx, syTop, 0.045f * u, null);
			wellFx.transform.localPosition = new Vector3(0f, 0f, 0.001f + WellDepth - 0.0004f);
			MakeFrame("HeadFrame", 0f, hx, headTop, headBot, ft, fd, fz, null);
			MakeQuad("HeadScreen", new Vector3(0f, _headMidY, 0.0005f), new Vector2(hx * 2f, _headH), _matScreen);
			{
				// top display: accent bar in front of the text
				float ax0 = -hx + 0.010f * u, ay0 = headBot + _headH * 0.18f, ay1 = headTop - _headH * 0.18f;
				Color ac = _pal.Accent;
				BuildScreenFx("HeadFx", null, -hx, headBot, hx, headTop, 0.016f * u,
					(v, c, t) => AddQuad(v, c, t, ax0, ay0, ax0 + 0.0035f * u, ay1, ac, ac, ac, ac));
			}
			float hx0 = -hx + 0.024f * u;
			_headTextW = 2f * hx - 0.046f * u; // from the title's left edge to the info text's right edge
			_headTitle = MakeText("HeadTitle", new Vector3(hx0, headBot + _headH * 0.66f, -0.003f), 0.0030f * u, TextAnchor.MiddleLeft);
			_headTitle.fontStyle = FontStyle.Bold;
			_headSub = MakeText("HeadSub", new Vector3(hx0, headBot + _headH * 0.27f, -0.003f), 0.0022f * u, TextAnchor.MiddleLeft);
			_headSub.color = new Color(0.80f, 0.84f, 0.90f, 1f);
			_infoText = MakeText("InfoText", new Vector3(hx - 0.022f * u, headBot + _headH * 0.27f, -0.003f), 0.0020f * u, TextAnchor.MiddleRight);
			_infoText.color = new Color(0.72f, 0.75f, 0.80f, 1f);
			// right column above it: how the page came (flashes when it opens), and above that how far preload is
			_srcRightX = hx - 0.022f * u;
			_srcY = headBot + _headH * 0.58f;
			_srcSize = 0.0024f * u;
			_headSource = MakeText("HeadSource", new Vector3(_srcRightX, _srcY, -0.003f), _srcSize, TextAnchor.MiddleCenter);
			_headSource.fontStyle = FontStyle.Bold;
			_headSource.text = "";
			_headPreload = MakeText("HeadPreload", new Vector3(_srcRightX, headBot + _headH * 0.86f, -0.003f), 0.0017f * u, TextAnchor.MiddleRight);
			_headPreload.text = "";
			_preloadLineShown = null; // a new text: filled in again
			_preloadLineKey = int.MinValue;

			// ---- Right-hand panel (can be folded away with the < / > button)
			_panelRoot = new GameObject("Panel");
			_panelRoot.transform.SetParent(transform, false);
			Transform pr = _panelRoot.transform;
			ToParent(MakeCube("TrayPanel", new Vector3((_trayGridR + _trayPanelR) / 2f, (_trayTop + _trayBot) / 2f, 0.001f + trayDepth / 2f), new Vector3(_trayPanelR - _trayGridR, _trayTop - _trayBot, trayDepth), _matTray), pr);
			// Page set selector [ V | Set1 ] and the options button (gray square with a gear) in the top row
			float gs = _headH;
			float selW = _panelW - gs - 0.012f * u;
			MakeFrame("SetFrame", _panelCx, _panelW / 2f, headTop, headBot, ft, fd, fz, pr);
			_groupButton = AddButton(GroupLabel(), new Vector3(px0 + selW / 2f, _headMidY, -0.002f), new Vector2(selW, _headH), ToggleDropdown, 0, pr);
			SetHitPad(_groupButton, ft + 0.006f * u); // hit area out to the frame
			_groupButton.Label.anchor = TextAnchor.MiddleLeft;
			_groupButton.Label.characterSize = 0.0030f * u;
			_groupButton.Label.transform.localPosition = new Vector3(px0 + 0.075f * u, _headMidY, -0.004f);
			MakeMeshObject("SetV", pr, new Vector3(px0 + 0.032f * u, _headMidY, -0.004f), ArrowMesh(0.024f * u, 0.016f * u, 2, new Color(0.92f, 0.93f, 0.90f, 1f)), _matIcon);
			ToParent(MakeQuad("SetSeparator", new Vector3(px0 + 0.058f * u, _headMidY, -0.0035f), new Vector2(0.003f * u, _headH * 0.62f), _matIcon), pr);
			BoardButton gear = AddButton("", new Vector3(px0 + _panelW - gs / 2f, _headMidY, -0.002f), new Vector2(gs, gs), OpenOptionsFresh, 0, pr);
			_gearButton = gear;
			SetHitPad(gear, ft * 0.5f);
			gear.Normal = _matGear;
			gear.Renderer.sharedMaterial = _matGear;
			GameObject gearIcon = new GameObject("GearIcon");
			gearIcon.transform.SetParent(pr, false);
			gearIcon.transform.localPosition = new Vector3(px0 + _panelW - gs / 2f, _headMidY, -0.004f);
			gearIcon.AddComponent<MeshFilter>().sharedMesh = GearMesh(gs * 0.36f, gs * 0.27f, gs * 0.11f, 8, new Color(0.88f, 0.89f, 0.91f, 1f));
			MeshRenderer gir = gearIcon.AddComponent<MeshRenderer>();
			gir.sharedMaterial = _matIcon;
			gir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			gir.receiveShadows = false;
			// Utility area (room for more tools), trash in the bottom-right corner
			MakeFrame("PanelFrame", _panelCx, _panelW / 2f, syTop, pBot, ft, fd, fz, pr);
			GameObject panel = MakeQuad("PanelScreen", new Vector3(_panelCx, (syTop + pBot) / 2f, 0.0005f), new Vector2(_panelW, syTop - pBot), _matScreen);
			ToParent(panel, pr);
			AddPointable(panel, BoardPointable.PointKind.Surface, null);
			BuildScreenFx("PanelFx", pr, px0, pBot, px0 + _panelW, syTop, 0.03f * u, null);
			AddBolt(new Vector3(_trayPanelR - bi, _trayTop - bi, 0f), pr, 4);
			AddBolt(new Vector3(_trayPanelR - bi, _trayBot + bi, 0f), pr, 5);
			float binW = 0.17f * u, binH = 0.12f * u, bth = 0.045f * u;
			_binSize = new Vector2(binW, binH);
			_binCenter = new Vector3(px0 + 0.012f * u + binW / 2f, pBot + 0.012f * u + binH / 2f, -0.002f);
			GameObject bin = MakeButtonBody("Bin", _binCenter, _binSize, _matBin);
			ToParent(bin, pr);
			_binRenderer = bin.GetComponent<MeshRenderer>();
			MakeMeshObject("BinIcon", pr, _binCenter + new Vector3(0f, 0.027f * u, -0.003f),
				TrashIconMesh(0.042f * u, new Color(1f, 0.88f, 0.85f, 0.95f), new Color(0.35f, 0.05f, 0.04f, 0.9f)), _matIcon);
			TextMesh bt = MakeText("BinLabel", _binCenter + new Vector3(0f, -0.014f * u, -0.003f), 0.0026f * u, TextAnchor.MiddleCenter);
			bt.text = "TRASH";
			bt.fontStyle = FontStyle.Bold;
			ToParent(bt.gameObject, pr);
			TextMesh bt2 = MakeText("BinHelp", _binCenter + new Vector3(0f, -0.040f * u, -0.003f), 0.0013f * u, TextAnchor.MiddleCenter);
			bt2.text = "drop here to delete";
			bt2.alignment = TextAlignment.Center;
			bt2.color = new Color(1f, 0.82f, 0.78f, 1f);
			ToParent(bt2.gameObject, pr);
			_trashButton = AddButton("TRASH MODE", new Vector3(_binCenter.x, _binCenter.y + binH / 2f + 0.012f * u + bth / 2f, -0.002f), new Vector2(binW, bth), ToggleTrashMode, 0, pr);
			_trashButton.LitMat = _matButtonDanger;
			// Clear the table: right of TRASH / TRASH MODE, as tall as both; press twice (the first press asks)
			float ctTop = _trashButton.LocalPos.y + bth / 2f, ctBot = _binCenter.y - binH / 2f;
			// UNLOAD TABLE in the upper half of that place
			float tbH = (ctTop - ctBot - 0.012f * u) / 2f, tbX = _binCenter.x + binW + 0.012f * u;
			_unloadTableButton = AddButton("UNLOAD TABLE", new Vector3(tbX, ctTop - tbH / 2f, -0.002f), new Vector2(binW, tbH), PressUnloadTable, 0, pr);
			_unloadTableButton.Label.characterSize = 0.0025f * u;
			_clearTableButton = AddButton(ClearTableLabel, new Vector3(tbX, ctBot + tbH / 2f, -0.002f), new Vector2(binW, tbH), PressClearTable, 0, pr);
			_clearTableButton.LitMat = _matButtonDanger;
			// small page view: the panel above TRASH MODE (built once the arrow icons exist, below)
			_miniX0 = px0 + 0.012f * u;
			_miniX1 = px0 + _panelW - 0.012f * u;
			_miniTop = syTop - 0.012f * u;
			_miniBot = ctTop + 0.016f * u;

			// Empty cells: thin frames on the black screen (occupied cells smaller and fainter)
			GameObject cells = new GameObject("Cells");
			cells.transform.SetParent(transform, false);
			cells.transform.localPosition = new Vector3(0f, 0f, -0.0005f);
			_cellMesh = new Mesh();
			_cellMesh.name = "StashBoardCells";
			cells.AddComponent<MeshFilter>().sharedMesh = _cellMesh;
			MeshRenderer cr = cells.AddComponent<MeshRenderer>();
			cr.sharedMaterial = _matCells;
			cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			cr.receiveShadows = false;
			RebuildCells();

			// Page bar on top of the board, centered on it (moved when the side panel folds):
			// [+PAGE] [-PAGE]  ...  [<] PAGE 1 / 3 [>]  ...  [CLOSE]
			_pageBarRoot = new GameObject("PageBar");
			_pageBarRoot.transform.SetParent(transform, false);
			Transform pbr = _pageBarRoot.transform;
			_pageBarButtons.Clear();
			float barH = 0.078f * u;
			float by = _trayTop + barH / 2f;
			ToParent(MakeCube("PageBarTray", new Vector3(0f, by, 0.001f + trayDepth / 2f), new Vector3(hx * 2f + 0.05f * u, barH, trayDepth), _matTray), pbr);
			{
				// recessed channel the bottom buttons sit in
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				float cw = hx * 2f + 0.012f * u, ch = 0.062f * u;
				AddRoundRect(v, c, t, Vector2.zero, cw, ch, 0.012f * u, new Color(0f, 0f, 0f, 0.42f), new Color(0f, 0f, 0f, 0.22f), true, 0.0018f * u, new Color(1f, 1f, 1f, 0.06f));
				Mesh cm = new Mesh();
				ApplyMesh(cm, v, c, t);
				MakeMeshObject("ButtonChannel", pbr, new Vector3(0f, by, -0.0005f), cm, _matScreenFx);
			}
			Vector2 wide = new Vector2(0.11f * u, 0.045f * u);
			Vector2 small = new Vector2(0.07f * u, 0.045f * u);
			BoardButton addP = AddButton("+PAGE", new Vector3(-hx + wide.x / 2f, by, -0.002f), wide, AddPage, 0, pbr);
			addP.Label.text = "<size=104>+</size>  PAGE";
			BoardButton delP = AddButton("-PAGE", new Vector3(-hx + wide.x * 1.5f + 0.008f * u, by, -0.002f), wide, DeletePage, 0, pbr);
			delP.Label.text = "<size=104>\u2212</size>  PAGE";
			Color arrowCol = new Color(0.93f, 0.94f, 0.91f, 1f);
			_arrowLeft = ArrowMesh(0.024f * u, 0.019f * u, 3, arrowCol);
			_arrowRight = ArrowMesh(0.024f * u, 0.019f * u, 1, arrowCol);
			BoardButton prevP = AddButton("", new Vector3(-0.115f * u, by, -0.002f), small, () => ChangePage(-1), 0, pbr);
			AttachIcon(prevP, _arrowLeft);
			BoardButton nextP = AddButton("", new Vector3(0.115f * u, by, -0.002f), small, () => ChangePage(1), 0, pbr);
			AttachIcon(nextP, _arrowRight);
			BoardButton closeB = AddButton("CLOSE", new Vector3(hx - wide.x / 2f, by, -0.002f), wide, CloseBoard, 0, pbr);
			_pageBarButtons.AddRange(new[] { addP, delP, prevP, nextP, closeB });
			_pageText = MakeText("PageText", new Vector3(0f, by, -0.003f), 0.0030f * u, TextAnchor.MiddleCenter);
			_pageText.fontStyle = FontStyle.Bold;
			ToParent(_pageText.gameObject, pbr);

			if (!IsMini) BuildMiniPanel(pr); // the side panel's small page view

			// Fold / unfold the right panel: outside the top-right corner
			_panelButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), TogglePanel);
			_panelIcon = AttachIcon(_panelButton, _arrowLeft);
			SetHitPad(_panelButton, 0.03f * u);
			// Reset the angle: right under it
			_resetButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), ResetAngle);
			AttachIcon(_resetButton, ResetIconMesh(0.019f * u, 0.0045f * u, new Color(0.93f, 0.94f, 0.91f, 1f)));
			SetHitPad(_resetButton, 0.02f * u);
			// Lock the controls: right under the reset button
			_lockButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), ToggleControlLock);
			_lockClosed = PadlockMesh(0.042f * u, true, new Color(0.93f, 0.94f, 0.91f, 1f));
			_lockOpen = PadlockMesh(0.042f * u, false, new Color(0.93f, 0.94f, 0.91f, 1f));
			_lockIcon = AttachIcon(_lockButton, _lockOpen);
			SetHitPad(_lockButton, 0.02f * u);
			_matHandleLocked = MakeSolidMat(Color.Lerp(_pal.Frame, Color.black, 0.65f));
			_matTableKnobLocked = MakeMat(new Color(0.5f, 0.5f, 0.5f, 0.10f), QTable);

			BuildHandles();
			BuildTrashEffects(sx, syTop, syBot);

			// Item name window
			_tooltipRoot = new GameObject("Tooltip");
			_tooltipRoot.transform.SetParent(transform, false);
			_tooltipBack = new GameObject("TooltipBack");
			_tooltipBack.transform.SetParent(_tooltipRoot.transform, false);
			_tooltipMesh = new Mesh();
			_tooltipBack.AddComponent<MeshFilter>().sharedMesh = _tooltipMesh;
			MeshRenderer tr = _tooltipBack.AddComponent<MeshRenderer>();
			tr.sharedMaterial = _matTooltipVtx;
			tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			tr.receiveShadows = false;
			_tooltipText = MakeText("TooltipText", Vector3.zero, 0.0024f * u, TextAnchor.MiddleLeft);
			_tooltipText.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
			_tooltipText.transform.SetParent(_tooltipRoot.transform, false);
			_tooltipRoot.SetActive(false);

			_panelOpen = !IsMini && !Data.PanelClosed; // the side panel's small page view has no panel of its own
			ApplyPanelLayout();
		}

		private static void ToParent(GameObject go, Transform parent)
		{
			if (go != null && parent != null) go.transform.SetParent(parent, true);
		}

		/// <summary>
		/// Handles (grip, by touching or pointing). Left and right: the bars move the board up/down, the knob turns it left/right.
		/// Bottom: the bars move it left/right, the knob tilts it. Turning is measured against the world; the board never rolls.
		/// </summary>
		private void BuildHandles()
		{
			float u = _ui;
			float hw = 0.03f * u;                         // bar thickness
			float knob = 0.05f * u;                       // knob length (same thickness as the bars)
			float gap = 0.008f * u;
			// Vertical handles (left, right), centered on the whole board's height. Knob = tilt (about the left-right axis through it).
			float cy = (_trayTop + _trayBot) / 2f;
			float hh = Mathf.Min(Mathf.Max(_trayTop - _trayBot, 0.30f * u) * 0.6f, 0.44f * u);
			float clearTop = _headMidY - 0.065f * u * 2.5f - 0.014f * u * 2f - 0.02f * u; // under the fold, reset and lock buttons
			hh = Mathf.Max(0.20f * u, Mathf.Min(hh, 2f * (clearTop - cy)));
			float seg = Mathf.Max(0.05f * u, (hh - knob - gap * 2f) / 2f);
			float segOff = knob / 2f + gap + seg / 2f;
			_barSeg = seg;
			for (int side = 0; side < 2; side++)
			{
				float x = side == 0 ? _trayL - hw / 2f - 0.006f * u : 0f; // the right one is placed by ApplyPanelLayout
				List<BoardButton> g = side == 1 ? _rightHandle : null;
				AddHandlePart("HandleUp", new Vector3(x, cy + segOff, 0.012f), new Vector3(hw, seg, 0.03f), HandleMode.MoveY, 0, g, 0f);
				AddHandlePart("HandleTilt", new Vector3(x, cy, 0.012f), new Vector3(hw, knob, 0.03f), HandleMode.Pitch, 0, g, 0f);
				AddHandlePart("HandleDown", new Vector3(x, cy - segOff, 0.012f), new Vector3(hw, seg, 0.03f), HandleMode.MoveY, 2, g, 0f);
			}
			// Bottom handle, centered on the whole board's width (placed by ApplyPanelLayout). Knob = turn (about the vertical through it).
			float hl = Mathf.Min(Mathf.Max(_trayGridR - _trayL, 0.6f * u) * 0.6f, 0.58f * u);
			float hseg = Mathf.Max(0.05f * u, (hl - knob - gap * 2f) / 2f);
			float hOff = knob / 2f + gap + hseg / 2f;
			float y = _trayBot - hw / 2f - 0.006f * u;
			AddHandlePart("HandleLeft", new Vector3(-hOff, y, 0.012f), new Vector3(hseg, hw, 0.03f), HandleMode.MoveX, 3, _bottomHandle, -hOff);
			AddHandlePart("HandleTurn", new Vector3(0f, y, 0.012f), new Vector3(knob, hw, 0.03f), HandleMode.Yaw, 0, _bottomHandle, 0f);
			AddHandlePart("HandleRight", new Vector3(hOff, y, 0.012f), new Vector3(hseg, hw, 0.03f), HandleMode.MoveX, 1, _bottomHandle, hOff);
		}

		/// <summary>
		/// One handle part: a bar (moves the board along it; arrow and grip ridges on its face)
		/// or a round knob (turns the board about the axis through it; the axis and a curved arrow on its face).
		/// </summary>
		private void AddHandlePart(string name, Vector3 pos, Vector3 size, HandleMode mode, int dir, List<BoardButton> group, float offX)
		{
			float u = _ui;
			bool knob = mode == HandleMode.Yaw || mode == HandleMode.Pitch;
			GameObject root = new GameObject(name);
			root.transform.SetParent(transform, false);
			root.transform.localPosition = pos;
			GameObject body;
			Vector3 pointSize;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Mesh deco;
			if (knob)
			{
				// same shape as the bars, lighter, with a square in the middle
				body = GameObject.CreatePrimitive(PrimitiveType.Cube);
				body.name = name + "Knob";
				Collider col = body.GetComponent<Collider>();
				if (col != null) DestroyImmediate(col);
				body.transform.SetParent(root.transform, false);
				body.transform.localPosition = Vector3.zero;
				body.transform.localScale = size;
				pointSize = Vector3.one;
				float sq = Mathf.Min(size.x, size.y) * 0.25f;
				Color sc = new Color(0.10f, 0.11f, 0.10f, 0.92f);
				AddQuad(v, c, t, -sq, -sq, sq, sq, sc, sc, sc, sc);
				deco = new Mesh();
				ApplyMesh(deco, v, c, t);
			}
			else
			{
				body = GameObject.CreatePrimitive(PrimitiveType.Cube);
				body.name = name + "Bar";
				Collider col = body.GetComponent<Collider>();
				if (col != null) DestroyImmediate(col);
				body.transform.SetParent(root.transform, false);
				body.transform.localPosition = Vector3.zero;
				body.transform.localScale = size;
				pointSize = Vector3.one;
				// arrow in the middle, grip ridges toward the outer end
				bool vertical = size.y > size.x;
				float along = vertical ? size.y : size.x, across = vertical ? size.x : size.y;
				AddArrow(v, c, t, Vector2.zero, across * 0.55f, across * 0.42f, dir, new Color(0.90f, 0.91f, 0.88f, 0.95f));
				float sign = dir == 0 || dir == 1 ? 1f : -1f;
				Color ridge = new Color(0f, 0f, 0f, 0.45f);
				for (int k = 0; k < (along > 0.08f * u ? 3 : 0); k++)
				{
					float a = sign * (along / 2f - 0.012f * u - k * 0.008f * u);
					float hwR = across * 0.30f, th = 0.0022f * u;
					if (vertical) AddQuad(v, c, t, -hwR, a - th / 2f, hwR, a + th / 2f, ridge, ridge, ridge, ridge);
					else AddQuad(v, c, t, a - th / 2f, -hwR, a + th / 2f, hwR, ridge, ridge, ridge, ridge);
				}
				deco = new Mesh();
				ApplyMesh(deco, v, c, t);
			}
			MeshRenderer mr = body.GetComponent<MeshRenderer>();
			mr.sharedMaterial = knob ? _matHandleKnob : _matHandle;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			MakeMeshObject(name + "Face", root.transform, new Vector3(0f, 0f, -size.z / 2f - 0.0015f), deco, _matIcon);
			BoardButton b = new BoardButton
			{
				Name = name, LocalPos = new Vector3(pos.x, pos.y, -0.002f), Size = new Vector2(size.x, size.y),
				Renderer = mr, IsHandle = true, Mode = mode, Root = root.transform,
				Normal = knob ? _matHandleKnob : _matHandle, HoverMat = knob ? _matHandleKnobHover : _matHandleHover, LockedMat = _matHandleLocked
			};
			_handles.Add(b);
			if (group != null) group.Add(b);
			if (group == _bottomHandle) _bottomHandleOff.Add(offX);
			AddPointable(body, BoardPointable.PointKind.Handle, b, pointSize);
		}

		// ---------- table under the board ----------

		/// <summary>The board's facing, level (the table stays level whatever the board's tilt).</summary>
		private Vector3 FlatForward()
		{
			Vector3 f = transform.forward;
			f.y = 0f;
			if (f.sqrMagnitude < 1e-6f) { f = transform.up; f.y = 0f; }
			if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
			return f.normalized;
		}

		/// <summary>Height where the hand's pointer meets a plane (for dragging from a distance).</summary>
		private static float PointerPlaneY(FVRViveHand hand, Plane plane, float fallback)
		{
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float enter;
			if (plane.Raycast(ray, out enter) && enter > 0f && enter < 12f) return ray.GetPoint(enter).y;
			return fallback;
		}

		/// <summary>Where the hand's pointer meets a plane (for dragging from a distance).</summary>
		private static Vector3 PointerPlanePoint(FVRViveHand hand, Plane plane, Vector3 fallback)
		{
			Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
			float enter;
			if (plane.Raycast(ray, out enter) && enter > 0f && enter < 12f) return ray.GetPoint(enter);
			return fallback;
		}

		private const int DefaultTableDepthCm = SetDefaults.TableDepthCm;
		private const float DefaultTableDrop = SetDefaults.TableDrop, DefaultTableForward = SetDefaults.TableForward;

		/// <summary>Table of the shown set (kept with the set, the same in every profile).</summary>
		private bool TableEnabledSetting()
		{
			return TableEnabledSetting(Group);
		}

		private static bool TableEnabledSetting(StashGroup g)
		{
			return g.TableOn >= 0;
		}

		/// <summary>Table height setting of a set (the shown set: as it is now, also after dragging).</summary>
		private float SetDrop(StashGroup g)
		{
			if (g == Group) return _tableDrop;
			return Mathf.Clamp(g.TableHeightSet ? -g.TableHeight : DefaultTableDrop, TableDropMin, TableDropMax);
		}

		private float SetForward(StashGroup g)
		{
			if (g == Group) return _tableOffset;
			return Mathf.Clamp(g.TableForwardSet ? g.TableForward : DefaultTableForward, TableOffsetMin, TableOffsetMax);
		}

		private void LoadTableSettings()
		{
			StashGroup g = Group;
			_tableDrop = Mathf.Clamp(g.TableHeightSet ? -g.TableHeight : DefaultTableDrop, TableDropMin, TableDropMax);
			_tableOffset = Mathf.Clamp(g.TableForwardSet ? g.TableForward : DefaultTableForward, TableOffsetMin, TableOffsetMax);
		}

		/// <summary>Keep the table's height and distance with the shown set (the box under the table and the TABLE tab change the same value).</summary>
		private void SaveTable()
		{
			StashGroup g = Group;
			g.TableHeightSet = true;
			g.TableHeight = -_tableDrop;
			g.TableForwardSet = true;
			g.TableForward = _tableOffset;
			if (_viseRoot != null)
			{
				ViseData.X = _viseX;
				ViseData.Out = _viseOut;
			}
			SaveSoon();
		}

		/// <summary>Table length of the shown set in cm (0 = as long as the board).</summary>
		private int TableLengthSetting()
		{
			return TableLengthSetting(Group);
		}

		private static int TableLengthSetting(StashGroup set)
		{
			int g = set.TableLengthCm;
			return g > 0 ? g : 0;
		}

		private float TableWidth()
		{
			int cm = TableLengthSetting();
			if (cm > 0) return Mathf.Clamp(cm, 20, 600) / 100f;
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			return (trayR - _trayL) * _scale + 0.06f;
		}

		private float TableDepth()
		{
			return TableDepth(Group);
		}

		private static float TableDepth(StashGroup g)
		{
			int d = g.TableDepthCm > 0 ? g.TableDepthCm : DefaultTableDepthCm;
			return Mathf.Clamp(d, 15, 150) / 100f;
		}

		/// <summary>
		/// A layer that loose items (layer Default) land on, but that the player's movement (walking, stepping up, teleporting)
		/// does not use, so the table holds items without being something to stand on.
		/// </summary>
		private int ChooseTableLayer()
		{
			int blocked = MovementLayers();
			List<int> order = new List<int> { 1, 2 };
			for (int i = 8; i < 32; i++) order.Add(i);
			foreach (int l in order)
			{
				if ((blocked & (1 << l)) != 0 || l == _pointLayer) continue;
				if (Physics.GetIgnoreLayerCollision(0, l)) continue;
				string n = (LayerMask.LayerToName(l) ?? "").ToLowerInvariant();
				if (n.Contains("player") || n.Contains("agent") || n.Contains("interact") || n.Contains("environment") || n.Contains("hand")
					|| n.Contains("head") || n.Contains("nocol") || n.Contains("water") || n.Contains("ui")) continue;
				StashBoardPlugin.Detail("Table on layer " + l + " (" + LayerMask.LayerToName(l) + "); player movement layers 0x" + blocked.ToString("X8") + ".");
				return l;
			}
			StashBoardPlugin.Log.LogWarning("No layer found that items use but player movement does not (movement layers 0x" + blocked.ToString("X8") + "); the table uses Default.");
			return 0;
		}

		private GameObject TablePart(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, bool solid)
		{
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Cube);
			q.name = name;
			Collider col = q.GetComponent<Collider>();
			if (!solid && col != null) DestroyImmediate(col);
			q.transform.SetParent(parent, false);
			q.transform.localPosition = localPos;
			q.transform.localRotation = Quaternion.identity;
			q.transform.localScale = size;
			if (solid) q.layer = _tableLayer;
			MeshRenderer mr = q.GetComponent<MeshRenderer>();
			mr.sharedMaterial = mat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			return q;
		}

		/// <summary>
		/// Table under the board's bottom edge: a level top with a low rim (rounds do not roll off), solid for items only.
		/// Under its left front corner a clear box: grab it and move it up / down to set the table's height.
		/// </summary>
		private void BuildTable()
		{
			if (IsMini) return; // the side panel's small page view: no table
			// what lies on the old table goes onto the new one (another set's table height / length / depth)
			List<TableRider> riders = TakeTableRiders();
			BuildTableNow();
			PutOnTable(riders);
		}

		/// <summary>The table (if on for this set) and the vise (if on: in front of the table, or on its own).</summary>
		private void BuildTableNow()
		{
			DestroyVise(); // the platform in it leaves it for that time
			BuildTableOnly();
			BuildVise();
		}

		private void EnsureTableMats()
		{
			if (_tableLayer < 0) _tableLayer = ChooseTableLayer();
			if (_matTableTop == null)
			{
				_matTableTop = MakeSolidMat(Color.Lerp(_pal.Tray, Color.white, 0.06f));
				Color a = _pal.Accent;
				_matTableKnob = MakeMat(new Color(a.r, a.g, a.b, 0.26f), QTable);
				_matTableKnobHover = MakeMat(new Color(a.r, a.g, a.b, 0.55f), QTable);
				_matTableIcon = MakeMat(Color.white, QTableIcon);
			}
		}

		private void BuildTableOnly()
		{
			if (_tableKnob != null) _handles.Remove(_tableKnob);
			if (_tableKnob2 != null) _handles.Remove(_tableKnob2);
			if (_tableSlide != null) _handles.Remove(_tableSlide);
			_tableKnob = null;
			_tableKnob2 = null;
			_tableSlide = null;
			if (_table != null) Destroy(_table);
			_table = null;
			_tablePlaced = false;
			if (!TableEnabledSetting()) return;
			EnsureTableMats();
			float W = TableWidth(), D = TableDepth();
			_tableW = W;
			_tableD = D;
			const float lipH = TableRimH, lipT = TableRimT;
			_table = new GameObject("StashBoardTable");
			Transform tr = _table.transform;
			TablePart("Top", tr, new Vector3(0f, -TableThick / 2f, 0f), new Vector3(W, TableThick, D), _matTableTop, true);
			_rimFront = TablePart("RimFront", tr, new Vector3(0f, lipH / 2f, -D / 2f + lipT / 2f), new Vector3(W, lipH, lipT), _matFrame, true);
			TablePart("AccentStrip", tr, new Vector3(0f, -TableThick * 0.55f, -D / 2f - 0.0012f), new Vector3(W - 0.03f, 0.005f, 0.002f), _matHandleHover, false);
			TablePart("RimBack", tr, new Vector3(0f, lipH / 2f, D / 2f - lipT / 2f), new Vector3(W, lipH, lipT), _matFrame, true);
			TablePart("RimLeft", tr, new Vector3(-W / 2f + lipT / 2f, lipH / 2f, 0f), new Vector3(lipT, lipH, D - lipT * 2f), _matFrame, true);
			TablePart("RimRight", tr, new Vector3(W / 2f - lipT / 2f, lipH / 2f, 0f), new Vector3(lipT, lipH, D - lipT * 2f), _matFrame, true);

			// height boxes: clear, under the two front corners (flush with the table's edges)
			_tableKnob = TableHeightBox("TableHeightBoxL", tr, new Vector3(-W / 2f + TableKnobSize / 2f, -TableThick - TableKnobSize / 2f, -D / 2f + TableKnobSize / 2f));
			_tableKnob2 = TableHeightBox("TableHeightBoxR", tr, new Vector3(W / 2f - TableKnobSize / 2f, -TableThick - TableKnobSize / 2f, -D / 2f + TableKnobSize / 2f));
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();

			// Move bar along the table's left end: moves the whole board (and the table) toward you / away.
			// Same look and size as the board's move bars.
			float bw = 0.03f * _ui * _scale;                                  // bar thickness, as on the board
			Vector3 bs = new Vector3(bw, 0.03f * _scale, _barSeg * _scale);   // across, height, length (toward you)
			GameObject sr = new GameObject("BoardMoveBar");
			sr.transform.SetParent(tr, false);
			sr.transform.localPosition = new Vector3(-W / 2f - bs.x / 2f - 0.01f, -TableThick / 2f, 0f);
			GameObject bar = TablePart("Bar", sr.transform, Vector3.zero, bs, _matHandle, false);
			v.Clear(); c.Clear(); t.Clear();
			Color arrowC = new Color(0.90f, 0.91f, 0.88f, 0.95f), ridgeC = new Color(0f, 0f, 0f, 0.45f);
			float aw = bs.x * 0.55f, ah = bs.x * 0.42f, ao = bs.z * 0.22f;
			AddArrow(v, c, t, new Vector2(0f, ao), aw, ah, 0, arrowC);   // away from you
			AddArrow(v, c, t, new Vector2(0f, -ao), aw, ah, 2, arrowC);  // toward you
			for (int end2 = -1; end2 <= 1; end2 += 2)
				for (int k = 0; k < 3; k++)
				{
					float a = end2 * (bs.z / 2f - bs.z * 0.07f - k * bs.z * 0.045f);
					float th = bs.x * 0.07f;
					AddQuad(v, c, t, -bs.x * 0.30f, a - th / 2f, bs.x * 0.30f, a + th / 2f, ridgeC, ridgeC, ridgeC, ridgeC);
				}
			Mesh sm = new Mesh();
			ApplyMesh(sm, v, c, t);
			GameObject sIcon = new GameObject("BarFace");
			sIcon.transform.SetParent(sr.transform, false);
			sIcon.transform.localPosition = new Vector3(0f, bs.y / 2f + 0.001f, 0f);
			sIcon.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // lying on the bar's top, along the table's depth
			sIcon.AddComponent<MeshFilter>().sharedMesh = sm;
			MeshRenderer sir = sIcon.AddComponent<MeshRenderer>();
			sir.sharedMaterial = _matTableIcon;
			sir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			sir.receiveShadows = false;
			_tableSlide = new BoardButton
			{
				Name = "BoardMoveZ", Size = new Vector2(bs.x, bs.z), Renderer = bar.GetComponent<MeshRenderer>(),
				IsHandle = true, Mode = HandleMode.TableSlide, Root = sr.transform, Normal = _matHandle, HoverMat = _matHandleHover, LockedMat = _matHandleLocked,
				Extent = bs / 2f
			};
			_handles.Add(_tableSlide);
			AddPointable(bar, BoardPointable.PointKind.Handle, _tableSlide, Vector3.one);
			UpdateTablePose();
		}

		/// <summary>Clear box under the table: drag it up / down to set the table's height. Arrows on its front.</summary>
		private BoardButton TableHeightBox(string name, Transform table, Vector3 pos)
		{
			GameObject kr = new GameObject(name);
			kr.transform.SetParent(table, false);
			kr.transform.localPosition = pos;
			GameObject box = TablePart("Box", kr.transform, Vector3.zero, Vector3.one * TableKnobSize, _matTableKnob, false);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color ic = new Color(1f, 1f, 1f, 0.9f);
			AddArrow(v, c, t, new Vector2(0f, TableKnobSize * 0.20f), TableKnobSize * 0.36f, TableKnobSize * 0.22f, 0, ic);
			AddArrow(v, c, t, new Vector2(0f, -TableKnobSize * 0.20f), TableKnobSize * 0.36f, TableKnobSize * 0.22f, 2, ic);
			Mesh im = new Mesh();
			ApplyMesh(im, v, c, t);
			{
				GameObject icon = new GameObject("BoxArrows");
				icon.transform.SetParent(kr.transform, false);
				icon.transform.localPosition = new Vector3(0f, 0f, -TableKnobSize / 2f - 0.001f); // front only
				icon.AddComponent<MeshFilter>().sharedMesh = im;
				MeshRenderer ir = icon.AddComponent<MeshRenderer>();
				ir.sharedMaterial = _matTableIcon;
				ir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				ir.receiveShadows = false;
			}
			BoardButton b = new BoardButton
			{
				Name = "TableHeight", Size = new Vector2(TableKnobSize, TableKnobSize), Renderer = box.GetComponent<MeshRenderer>(),
				IsHandle = true, Mode = HandleMode.TableHeight, Root = kr.transform, Normal = _matTableKnob, HoverMat = _matTableKnobHover, LockedMat = _matTableKnobLocked,
				Extent = Vector3.one * TableKnobSize / 2f
			};
			_handles.Add(b);
			AddPointable(box, BoardPointable.PointKind.Handle, b, Vector3.one);
			return b;
		}

		/// <summary>Keep the table under the board: level, turned with it, its back edge just in front of the board's bottom edge.</summary>
		private void UpdateTablePose()
		{
			if (_table == null) return;
			if (TableLengthSetting() <= 0 && Mathf.Abs(TableWidth() - _tableW) > 0.005f)
			{
				BuildTable(); // the board got wider / narrower (side panel folded)
				return;
			}
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			Vector3 bottom = transform.TransformPoint(new Vector3((_trayL + trayR) / 2f, _trayBot, 0f));
			Vector3 f = FlatForward();
			Vector3 pos = bottom + Vector3.down * _tableDrop - f * (_tableD / 2f + _tableOffset);
			Quaternion rot = Quaternion.LookRotation(f, Vector3.up);
			Transform tr = _table.transform;
			if ((tr.position - pos).sqrMagnitude > 1e-8f || Quaternion.Angle(tr.rotation, rot) > 0.01f)
			{
				// what lies on the table moves with it (raising it no longer pushes items through it);
				// not when it is first placed or jumps far (the board appearing somewhere else)
				bool carry = _tablePlaced && (tr.position - pos).sqrMagnitude < 0.5f * 0.5f;
				if (carry) ItemsOnTable();
				Vector3 oldPos = tr.position;
				Quaternion oldRot = tr.rotation;
				tr.position = pos;
				tr.rotation = rot;
				if (carry && _tableRiders.Count > 0) CarryOnTable(oldPos, oldRot);
			}
			_tablePlaced = true;
		}

		private bool _tablePlaced; // false until the table has been put under the board once
		private readonly List<Rigidbody> _tableRiders = new List<Rigidbody>();
		private static readonly Collider[] _tableOverlap = new Collider[256];

		/// <summary>Loose items lying on the table (or just above it): not held, not in a quickbelt slot, not shown on the board.</summary>
		private void ItemsOnTable()
		{
			_tableRiders.Clear();
			if (_table == null) return;
			Transform tr = _table.transform;
			const float below = 0.03f, above = 0.45f;
			Vector3 half = new Vector3(_tableW / 2f, (below + above) / 2f, _tableD / 2f);
			Vector3 center = tr.TransformPoint(new Vector3(0f, (above - below) / 2f, 0f));
			int n = Physics.OverlapBoxNonAlloc(center, half, _tableOverlap, tr.rotation, ~0, QueryTriggerInteraction.Ignore);
			for (int i = 0; i < n; i++)
			{
				Collider c = _tableOverlap[i];
				_tableOverlap[i] = null;
				Rigidbody rb = c != null ? c.attachedRigidbody : null;
				if (rb == null || rb.isKinematic || _tableRiders.Contains(rb)) continue;
				FVRPhysicalObject o = rb.GetComponent<FVRPhysicalObject>();
				if (o == null || o.IsHeld || o.QuickbeltSlot != null || _displayedByObj.ContainsKey(o)) continue;
				_tableRiders.Add(rb);
			}
		}

		/// <summary>Moves the items found by ItemsOnTable as the table moved from (oldPos, oldRot) to where it is now.</summary>
		private void CarryOnTable(Vector3 oldPos, Quaternion oldRot)
		{
			Transform tr = _table.transform;
			Quaternion dr = tr.rotation * Quaternion.Inverse(oldRot);
			foreach (Rigidbody rb in _tableRiders)
			{
				if (rb == null) continue;
				Transform t = rb.transform;
				t.position = tr.position + dr * (t.position - oldPos);
				t.rotation = dr * t.rotation;
			}
			_tableRiders.Clear();
		}

		private struct TableRider
		{
			public Rigidbody Rb;
			public Vector3 Pos;     // relative to the table
			public Quaternion Rot;
		}

		/// <summary>Loose items on this board's table now, with where they lie on it (to put them on a new table).</summary>
		private List<TableRider> TakeTableRiders()
		{
			if (_table == null || !_tablePlaced) return null;
			ItemsOnTable();
			if (_tableRiders.Count == 0) return null;
			Transform tr = _table.transform;
			Quaternion inv = Quaternion.Inverse(tr.rotation);
			List<TableRider> l = new List<TableRider>();
			foreach (Rigidbody rb in _tableRiders)
			{
				if (rb == null) continue;
				l.Add(new TableRider { Rb = rb, Pos = inv * (rb.transform.position - tr.position), Rot = inv * rb.transform.rotation });
			}
			_tableRiders.Clear();
			return l;
		}

		/// <summary>Puts items taken from a table (TakeTableRiders) on this board's table, at the same place on it.</summary>
		private void PutOnTable(List<TableRider> riders)
		{
			if (riders == null || riders.Count == 0) return;
			if (_table == null) return; // this set has no table: they fall
			Transform tr = _table.transform;
			int n = 0;
			foreach (TableRider r in riders)
			{
				if (r.Rb == null) continue;
				FVRPhysicalObject o = r.Rb.GetComponent<FVRPhysicalObject>();
				if (o != null && (o.IsHeld || o.QuickbeltSlot != null)) continue;
				r.Rb.transform.position = tr.position + tr.rotation * r.Pos;
				r.Rb.transform.rotation = tr.rotation * r.Rot;
				r.Rb.velocity = Vector3.zero;
				r.Rb.angularVelocity = Vector3.zero;
				n++;
			}
			if (n > 0) StashBoardPlugin.Detail("Table: " + n + " item(s) moved onto the new table.");
		}

		/// <summary>The table control (height box / slide bar) the hand touches, the nearest one if both.</summary>
		private BoardButton TouchedTableControl(Vector3 world)
		{
			BoardButton best = null;
			float bestD = float.MaxValue;
			foreach (BoardButton b in new[] { _tableKnob, _tableKnob2, _tableSlide, _viseHandle, _viseOutL, _viseOutR, _viseTurn })
			{
				if (b == null || b.Root == null || !b.Root.gameObject.activeInHierarchy) continue;
				Vector3 l = b.Root.InverseTransformPoint(world);
				Vector3 e = b.Extent + Vector3.one * (TouchReach / Mathf.Max(0.001f, b.Root.lossyScale.x)); // as close as for grabbing
				if (Mathf.Abs(l.x) > e.x || Mathf.Abs(l.y) > e.y || Mathf.Abs(l.z) > e.z) continue;
				float d = Mathf.Max(Mathf.Abs(l.x) / e.x, Mathf.Abs(l.y) / e.y, Mathf.Abs(l.z) / e.z);
				if (d < bestD) { bestD = d; best = b; }
			}
			return best;
		}

		/// <summary>Show or hide the right panel and move what sits on the board's right edge.</summary>
		private void ApplyPanelLayout()
		{
			if (_panelRoot != null) _panelRoot.SetActive(_panelOpen);
			float u = _ui;
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			float hx = trayR + 0.03f * u / 2f + 0.006f * u;
			foreach (BoardButton b in _rightHandle) SetHandleX(b, hx);
			float cx = (_trayL + trayR) / 2f;
			for (int i = 0; i < _bottomHandle.Count; i++) SetHandleX(_bottomHandle[i], cx + _bottomHandleOff[i]);
			if (_pageBarRoot != null)
			{
				// page bar: centered on the board
				float dx = cx - _pageBarRoot.transform.localPosition.x;
				if (Mathf.Abs(dx) > 1e-6f)
				{
					_pageBarRoot.transform.localPosition += new Vector3(dx, 0f, 0f);
					foreach (BoardButton b in _pageBarButtons) b.LocalPos += new Vector3(dx, 0f, 0f);
				}
			}
			if (_panelButton != null)
			{
				float cs = _panelButton.Size.x;
				Vector3 p = new Vector3(trayR + 0.006f * u + cs / 2f, _headMidY, -0.002f);
				_panelButton.LocalPos = p;
				_panelButton.Renderer.transform.localPosition = p;
				_panelButton.Label.transform.localPosition = p + new Vector3(0f, 0f, -0.002f);
				if (_panelIcon != null) _panelIcon.sharedMesh = _panelOpen ? _arrowLeft : _arrowRight;
				BoardButton[] under = { _resetButton, _lockButton };
				for (int i = 0; i < under.Length; i++)
				{
					if (under[i] == null) continue;
					Vector3 rp = p + new Vector3(0f, -(cs + 0.014f * u) * (i + 1), 0f);
					under[i].LocalPos = rp;
					under[i].Renderer.transform.localPosition = rp;
					under[i].Label.transform.localPosition = rp + new Vector3(0f, 0f, -0.002f);
				}
			}
			if (_boltsGridRight != null) _boltsGridRight.SetActive(!_panelOpen);
			if (!_panelOpen) CloseDropdown();
		}

		private static void SetHandleX(BoardButton b, float x)
		{
			b.LocalPos = new Vector3(x, b.LocalPos.y, b.LocalPos.z);
			Transform t = b.Root != null ? b.Root : b.Renderer.transform;
			t.localPosition = new Vector3(x, t.localPosition.y, t.localPosition.z);
			if (b.Label != null) b.Label.transform.localPosition = new Vector3(x, b.Label.transform.localPosition.y, b.Label.transform.localPosition.z);
		}

		private void TogglePanel()
		{
			_panelOpen = !_panelOpen;
			Data.PanelClosed = !_panelOpen;
			MarkDirty(5f);
			ApplyPanelLayout();
		}

		/// <summary>Gear icon: a ring with teeth around a hole (z = 0 plane).</summary>
		private static Mesh GearMesh(float rOuter, float rInner, float rHole, int teeth, Color color)
		{
			int per = 16;
			int n = teeth * per;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			for (int i = 0; i < n; i++)
			{
				float a = i / (float)n * Mathf.PI * 2f;
				float ph = (i % per) / (float)per;
				float r;
				if (ph < 0.08f) r = Mathf.Lerp(rInner, rOuter, ph / 0.08f);
				else if (ph < 0.42f) r = rOuter;
				else if (ph < 0.50f) r = Mathf.Lerp(rOuter, rInner, (ph - 0.42f) / 0.08f);
				else r = rInner;
				Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
				v.Add(new Vector3(d.x * rHole, d.y * rHole, 0f)); c.Add(color);
				v.Add(new Vector3(d.x * r, d.y * r, 0f)); c.Add(color);
			}
			for (int i = 0; i < n; i++)
			{
				int j = (i + 1) % n;
				int a0 = i * 2, a1 = i * 2 + 1, b0 = j * 2, b1 = j * 2 + 1;
				t.Add(a0); t.Add(a1); t.Add(b1);
				t.Add(a0); t.Add(b1); t.Add(b0);
			}
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>Trash mode look (calm but clear): red frames, a soft red edge inside the grid, red outline on the pointed item.</summary>
		private void BuildTrashEffects(float sx, float syTop, float syBot)
		{
			_trashFx = new GameObject("TrashModeEffects");
			_trashFx.transform.SetParent(transform, false);
			{
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				float g = Mathf.Min(0.05f * _ui, Mathf.Min(sx, (syTop - syBot) / 2f) * 0.5f);
				Color red = new Color(1f, 0.10f, 0.06f, 0.30f), clear = new Color(1f, 0.10f, 0.06f, 0f);
				AddQuad(v, c, t, -sx, syTop - g, sx, syTop, red, red, clear, clear);
				AddQuad(v, c, t, -sx, syBot, sx, syBot + g, clear, clear, red, red);
				AddQuad(v, c, t, -sx, syBot, -sx + g, syTop, red, clear, clear, red);
				AddQuad(v, c, t, sx - g, syBot, sx, syTop, clear, red, red, clear);
				Mesh m = new Mesh();
				ApplyMesh(m, v, c, t);
				GameObject go = new GameObject("RedEdge");
				go.transform.SetParent(_trashFx.transform, false);
				go.transform.localPosition = new Vector3(0f, 0f, -0.002f);
				go.AddComponent<MeshFilter>().sharedMesh = m;
				MeshRenderer r = go.AddComponent<MeshRenderer>();
				r.sharedMaterial = _matVignette;
				r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				r.receiveShadows = false;
			}
			_trashFx.SetActive(false);
			_trashHover = new GameObject("TrashTarget");
			_trashHover.transform.SetParent(transform, false);
			_trashHoverMesh = new Mesh();
			_trashHover.AddComponent<MeshFilter>().sharedMesh = _trashHoverMesh;
			MeshRenderer hr = _trashHover.AddComponent<MeshRenderer>();
			hr.sharedMaterial = _matTrashOutline;
			hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			hr.receiveShadows = false;
			_trashHover.SetActive(false);
		}

		/// <summary>Trash mode: red outline (and faint red fill) on the item the pointer is on.</summary>
		private void UpdateTrashHover()
		{
			if (_trashHover == null) return;
			StashEntry e = _modal == ModalKind.None && _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id) ? _tooltipEntry : null;
			if (e == null)
			{
				if (_trashHover.activeSelf) _trashHover.SetActive(false);
				return;
			}
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			_trashHover.transform.localPosition = new Vector3(c.x, c.y, -0.0025f);
			if (_trashHoverW != e.W || _trashHoverH != e.H || _trashHoverRed != _trashMode)
			{
				_trashHoverW = e.W;
				_trashHoverH = e.H;
				_trashHoverRed = _trashMode;
				List<Vector3> v = new List<Vector3>();
				List<Color> cl = new List<Color>();
				List<int> t = new List<int>();
				Color a = _pal.Accent;
				Color fill = _trashMode ? new Color(1f, 0.12f, 0.08f, 0.16f) : new Color(a.r, a.g, a.b, 0.10f);
				Color line = _trashMode ? new Color(1f, 0.22f, 0.15f, 1f) : Color.Lerp(new Color(a.r, a.g, a.b, 1f), Color.white, 0.35f);
				AddRoundRect(v, cl, t, Vector2.zero, e.W * _cs - _cs * 0.06f, e.H * _cs - _cs * 0.06f, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.035f, 0.006f), line);
				ApplyMesh(_trashHoverMesh, v, cl, t);
			}
			if (!_trashHover.activeSelf) _trashHover.SetActive(true);
		}

		/// <summary>Raised frame around a recessed area (the grid screen, the top display, the side panel).</summary>
		private void MakeFrame(string name, float cx, float halfW, float top, float bottom, float ft, float fd, float fz, Transform parent)
		{
			ToParent(MakeCube(name + "Top", new Vector3(cx, top + ft / 2f, fz), new Vector3(halfW * 2f + ft * 2f, ft, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Bottom", new Vector3(cx, bottom - ft / 2f, fz), new Vector3(halfW * 2f + ft * 2f, ft, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Left", new Vector3(cx - halfW - ft / 2f, (top + bottom) / 2f, fz), new Vector3(ft, top - bottom, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Right", new Vector3(cx + halfW + ft / 2f, (top + bottom) / 2f, fz), new Vector3(ft, top - bottom, fd), _matFrame), parent);
		}

		/// <summary>Solid (opaque, lit) material for the tray, so it reads as a real object.</summary>
		private static Material MakeSolidMat(Color c)
		{
			string[] names = { "Legacy Shaders/Diffuse", "Diffuse", "Standard", "Mobile/Diffuse" };
			Shader sh = null;
			foreach (string n in names)
			{
				sh = Shader.Find(n);
				if (sh != null && sh.isSupported) break;
				sh = null;
			}
			if (sh == null) return MakeMat(new Color(c.r, c.g, c.b, 1f), QBase - 1);
			Material m = new Material(sh);
			m.color = c;
			return m;
		}

		private GameObject MakeCube(string name, Vector3 localPos, Vector3 size, Material mat)
		{
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Cube);
			q.name = name;
			Collider col = q.GetComponent<Collider>();
			if (col != null) DestroyImmediate(col);
			q.transform.SetParent(transform, false);
			q.transform.localPosition = localPos;
			q.transform.localRotation = Quaternion.identity;
			q.transform.localScale = size;
			MeshRenderer mr = q.GetComponent<MeshRenderer>();
			mr.sharedMaterial = mat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			return q;
		}

		// ---------- vertex-colored rectangles (cards, frames, window) ----------

		/// <summary>
		/// Rounded rectangle (fillet radius r): filled with a diagonal gradient (top-left -> bottom-right) and/or an outline of width lw.
		/// </summary>
		private static void AddRoundRect(List<Vector3> v, List<Color> c, List<int> t, Vector2 center, float w, float h, float r, Color tl, Color br, bool fill, float lw, Color line, int seg = 5)
		{
			float x0 = center.x - w / 2f, x1 = center.x + w / 2f, y0 = center.y - h / 2f, y1 = center.y + h / 2f;
			r = Mathf.Clamp(r, 0f, Mathf.Min(w, h) / 2f);
			List<Vector2> outer = RoundRectPoints(x0, y0, x1, y1, r, seg);
			if (fill)
			{
				int ci = v.Count;
				v.Add(new Vector3(center.x, center.y, 0f));
				c.Add(Color.Lerp(tl, br, 0.5f));
				foreach (Vector2 p in outer)
				{
					v.Add(new Vector3(p.x, p.y, 0f));
					float k = Mathf.Clamp01(((p.x - x0) / Mathf.Max(w, 1e-5f) + (y1 - p.y) / Mathf.Max(h, 1e-5f)) / 2f);
					c.Add(Color.Lerp(tl, br, k));
				}
				int n = outer.Count;
				for (int i = 0; i < n; i++)
				{
					t.Add(ci); t.Add(ci + 1 + i); t.Add(ci + 1 + (i + 1) % n);
				}
			}
			if (lw > 0f)
			{
				lw = Mathf.Min(lw, Mathf.Min(w, h) / 2f);
				List<Vector2> inner = RoundRectPoints(x0 + lw, y0 + lw, x1 - lw, y1 - lw, Mathf.Max(0f, r - lw), seg);
				int n = outer.Count;
				int oi = v.Count;
				foreach (Vector2 p in outer) { v.Add(new Vector3(p.x, p.y, 0f)); c.Add(line); }
				int ii = v.Count;
				foreach (Vector2 p in inner) { v.Add(new Vector3(p.x, p.y, 0f)); c.Add(line); }
				for (int i = 0; i < n; i++)
				{
					int j = (i + 1) % n;
					t.Add(oi + i); t.Add(oi + j); t.Add(ii + j);
					t.Add(oi + i); t.Add(ii + j); t.Add(ii + i);
				}
			}
		}

		/// <summary>Outline points of a rounded rectangle, clockwise as seen by the player, starting at the top edge.</summary>
		private static List<Vector2> RoundRectPoints(float x0, float y0, float x1, float y1, float r, int seg)
		{
			List<Vector2> pts = new List<Vector2>((seg + 1) * 4);
			AddArc(pts, new Vector2(x1 - r, y1 - r), r, 90f, 0f, seg);
			AddArc(pts, new Vector2(x1 - r, y0 + r), r, 0f, -90f, seg);
			AddArc(pts, new Vector2(x0 + r, y0 + r), r, -90f, -180f, seg);
			AddArc(pts, new Vector2(x0 + r, y1 - r), r, 180f, 90f, seg);
			return pts;
		}

		private static void AddArc(List<Vector2> pts, Vector2 c, float r, float a0, float a1, int seg)
		{
			for (int i = 0; i <= seg; i++)
			{
				float a = Mathf.Lerp(a0, a1, i / (float)seg) * Mathf.Deg2Rad;
				pts.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
			}
		}

		// corners: top-left, top-right, bottom-right, bottom-left
		private static void AddQuad(List<Vector3> v, List<Color> c, List<int> t, float x0, float y0, float x1, float y1, Color ctl, Color ctr, Color cbr, Color cbl)
		{
			int i = v.Count;
			v.Add(new Vector3(x0, y1, 0f)); c.Add(ctl);
			v.Add(new Vector3(x1, y1, 0f)); c.Add(ctr);
			v.Add(new Vector3(x1, y0, 0f)); c.Add(cbr);
			v.Add(new Vector3(x0, y0, 0f)); c.Add(cbl);
			t.Add(i); t.Add(i + 1); t.Add(i + 2);
			t.Add(i); t.Add(i + 2); t.Add(i + 3);
		}

		private static void ApplyMesh(Mesh m, List<Vector3> v, List<Color> c, List<int> t)
		{
			m.Clear();
			m.vertices = v.ToArray();
			m.colors = c.ToArray();
			m.triangles = t.ToArray();
			m.RecalculateBounds();
		}

		/// <summary>Cell frames: full size on free cells, smaller and fainter under stored items.</summary>
		private void RebuildCells()
		{
			_cellsDirty = false;
			if (_cellMesh == null) return;
			bool[,] occ = new bool[_cols, _rows];
			if (_groupIndex < Data.Groups.Count && _pageIndex < Group.Pages.Count)
				foreach (StashEntry e in Page.Entries)
					for (int x = Mathf.Max(0, e.X); x < Mathf.Min(_cols, e.X + e.W); x++)
						for (int y = Mathf.Max(0, e.Y); y < Mathf.Min(_rows, e.Y + e.H); y++) occ[x, y] = true;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			float size = _cs * 0.84f;
			float lw = Mathf.Min(_cs * 0.022f, 0.0035f);
			Color line = _pal.CellLine;
			Color faint = new Color(line.r, line.g, line.b, line.a * 0.35f);
			Color wellTop = new Color(line.r, line.g, line.b, line.a * 0.20f), wellBot = new Color(line.r, line.g, line.b, line.a * 0.06f);
			// One mesh holds at most 65535 vertices (about 73 per cell with round corners): big grids get chamfered corners
			int seg = _cols * _rows * 73 > 60000 ? 1 : 5;
			for (int r = 0; r < _rows; r++)
				for (int col = 0; col < _cols; col++)
				{
					bool o = occ[col, r];
					float sz = o ? size * 0.55f : size;
					AddRoundRect(v, c, t, FootprintCenter(col, r, 1, 1), sz, sz, sz * Fillet, wellTop, wellBot, false, o ? lw * 0.7f : lw, o ? faint : line, seg); // a frame only
				}
			ApplyMesh(_cellMesh, v, c, t);
		}

		// Corner rounding: just a slight chamfer
		private const float Fillet = 0.05f;

		private float CardRadius { get { return _cs * 0.84f * Fillet; } }

		/// <summary>Card colors by item category and slot state, from the selected palette.</summary>
		private void CardColors(StashEntry e, SlotState st, out Color tl, out Color br, out Color line)
		{
			Palette.Card card;
			switch (st)
			{
				case SlotState.Error: card = _pal.Error; break;
				case SlotState.MissingParts: card = _pal.Missing; break;
				case SlotState.Loading:
				case SlotState.Icon:
				case SlotState.NotShown: card = _pal.Loading; break;
				default:
					FVRObject fo = LookupObject(e.ItemID);
					int cat = fo != null ? (int)fo.Category : -1;
					// Some mods file a magazine as a firearm (MP5 50 drum, Galil, M2 fuel tank): the object itself decides
					Displayed d;
					if (_displayed.TryGetValue(e.Id, out d) && d.Obj != null
						&& (d.Obj is FVRFireArmMagazine || d.Obj is FVRFireArmClip || d.Obj is Speedloader || d.Obj is FVRFireArmRound))
						cat = (int)FVRObject.ObjectCategory.Magazine;
					card = _pal.ForCategory(cat);
					break;
			}
			tl = card.Top; br = card.Bottom; line = card.Line;
			// Much lighter than the palette's own strength: the item is what you look at
			tl.a *= 0.095f;
			br.a *= 0.095f;
			line.a *= 0.40f;
		}

		private static Material MakeMat(Color c, int queue)
		{
			Shader sh = Shader.Find("Sprites/Default");
			if (sh == null) sh = Shader.Find("UI/Default");
			if (sh == null) sh = Shader.Find("Unlit/Color");
			if (sh == null) sh = Shader.Find("Standard");
			Material m = new Material(sh);
			m.color = c;
			m.renderQueue = queue;
			return m;
		}

		/// <summary>
		/// Text material that respects depth (the default font material draws on top of everything,
		/// which made names show through guns). Uses the UI shader the way Unity UI draws text.
		/// </summary>
		private Material MakeTextMaterial(int queue)
		{
			Shader ui = Shader.Find("UI/Default");
			if (ui == null)
			{
				StashBoardPlugin.Log.LogWarning("UI/Default shader not found; text will use the default font material.");
				return _font.material;
			}
			Material m = new Material(ui);
			m.mainTexture = _font.material.mainTexture;
			m.SetVector("_TextureSampleAdd", new Vector4(1f, 1f, 1f, 0f)); // font atlas is alpha-only
			// The UI shader cuts away everything outside _ClipRect (set by UI canvases). Outside a canvas it is 0 = nothing visible.
			m.SetVector("_ClipRect", new Vector4(-32767f, -32767f, 32767f, 32767f));
			m.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
			m.renderQueue = queue;
			return m;
		}

		private void OnFontTextureRebuilt(Font f)
		{
			if (f != _font) return;
			if (_textMat != null && _textMat != _font.material) _textMat.mainTexture = _font.material.mainTexture;
			if (_textShadowMat != null && _textShadowMat != _font.material) _textShadowMat.mainTexture = _font.material.mainTexture;
			if (_tooltipTextMat != null && _tooltipTextMat != _font.material) _tooltipTextMat.mainTexture = _font.material.mainTexture;
			if (_dlgTextMat != null && _dlgTextMat != _font.material) _dlgTextMat.mainTexture = _font.material.mainTexture;
		}

		private Texture2D DotTexture()
		{
			if (_dotTexture != null) return _dotTexture;
			const int n = 32;
			_dotTexture = new Texture2D(n, n, TextureFormat.ARGB32, false);
			_dotTexture.wrapMode = TextureWrapMode.Clamp;
			Color32[] px = new Color32[n * n];
			float r = n / 2f - 1f;
			for (int y = 0; y < n; y++)
				for (int x = 0; x < n; x++)
				{
					float dx = x + 0.5f - n / 2f, dy = y + 0.5f - n / 2f;
					float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
					px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
				}
			_dotTexture.SetPixels32(px);
			_dotTexture.Apply();
			return _dotTexture;
		}

		// ---------- styled parts: button bodies, icons, screen shading ----------

		/// <summary>Material color for a shaded body (its mesh is about 0.75 bright on average).</summary>
		private static Color Tint(Color c)
		{
			return new Color(Mathf.Clamp01(c.r / 0.75f), Mathf.Clamp01(c.g / 0.75f), Mathf.Clamp01(c.b / 0.75f), 0.97f);
		}

		/// <summary>Button body: rounded, lighter rim at the top fading darker toward the bottom (a slight bevel). Unit size, scaled by the object.</summary>
		private Mesh ButtonMesh(Vector2 size)
		{
			long key = ((long)Mathf.RoundToInt(size.x * 100000f) << 32) ^ Mathf.RoundToInt(size.y * 100000f);
			Mesh m;
			if (_buttonMeshes.TryGetValue(key, out m) && m != null) return m;
			float w = Mathf.Max(size.x, 1e-5f), h = Mathf.Max(size.y, 1e-5f);
			float r = Mathf.Min(w, h) * 0.18f;
			float lw = Mathf.Min(0.0024f * _ui, Mathf.Min(w, h) * 0.08f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, w, h, r, Color.white, Color.white, true, 0f, Color.clear, 4);
			int rim = v.Count;
			AddRoundRect(v, c, t, Vector2.zero, w, h, r, Color.clear, Color.clear, false, lw, Color.white, 4);
			for (int i = 0; i < v.Count; i++)
			{
				float k = Mathf.Clamp01((v[i].y + h / 2f) / h);
				float g = i < rim ? Mathf.Lerp(0.60f, 0.86f, k) : Mathf.Lerp(0.48f, 1f, k * k);
				c[i] = new Color(g, g, g, 1f);
				v[i] = new Vector3(v[i].x / w, v[i].y / h, 0f);
			}
			m = new Mesh();
			m.name = "StashBoardButton";
			ApplyMesh(m, v, c, t);
			_buttonMeshes[key] = m;
			return m;
		}

		private GameObject MakeButtonBody(string name, Vector3 localPos, Vector2 size, Material mat)
		{
			GameObject q = new GameObject(name);
			q.transform.SetParent(transform, false);
			q.transform.localPosition = localPos;
			q.transform.localRotation = Quaternion.identity;
			q.transform.localScale = new Vector3(size.x, size.y, 1f);
			q.AddComponent<MeshFilter>().sharedMesh = ButtonMesh(size);
			MeshRenderer mr = q.AddComponent<MeshRenderer>();
			mr.sharedMaterial = mat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			return q;
		}

		/// <summary>An icon drawn on a button (moves with it). Board buttons: icon material; window buttons: window icon material.</summary>
		private MeshFilter AttachIcon(BoardButton b, Mesh mesh)
		{
			GameObject ic = new GameObject("Icon");
			ic.transform.SetParent(b.Renderer.transform, false);
			ic.transform.localPosition = new Vector3(0f, 0f, -0.003f);
			float ks = b.Layer == 2 ? _modalScale : 1f; // window buttons: the window may be shown smaller
			ic.transform.localScale = new Vector3(ks / Mathf.Max(1e-5f, b.Size.x), ks / Mathf.Max(1e-5f, b.Size.y), 1f);
			MeshFilter mf = ic.AddComponent<MeshFilter>();
			mf.sharedMesh = mesh;
			MeshRenderer r = ic.AddComponent<MeshRenderer>();
			r.sharedMaterial = b.Layer > 0 ? _matDlgIcon : _matIcon;
			r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			r.receiveShadows = false;
			return mf;
		}

		private GameObject MakeMeshObject(string name, Transform parent, Vector3 localPos, Mesh mesh, Material mat)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(parent != null ? parent : transform, false);
			go.transform.localPosition = localPos;
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer r = go.AddComponent<MeshRenderer>();
			r.sharedMaterial = mat;
			r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			r.receiveShadows = false;
			return go;
		}

		/// <summary>Solid triangle pointing up (0), right (1), down (2) or left (3).</summary>
		private static Mesh ArrowMesh(float w, float h, int dir, Color color)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddArrow(v, c, t, Vector2.zero, w, h, dir, color);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		private static void AddArrow(List<Vector3> v, List<Color> c, List<int> t, Vector2 at, float w, float h, int dir, Color color)
		{
			Quaternion q = Quaternion.Euler(0f, 0f, -90f * dir);
			int i = v.Count;
			v.Add((Vector3)at + q * new Vector3(-w / 2f, -h / 2f, 0f));
			v.Add((Vector3)at + q * new Vector3(0f, h / 2f, 0f));
			v.Add((Vector3)at + q * new Vector3(w / 2f, -h / 2f, 0f));
			c.Add(color); c.Add(color); c.Add(color);
			t.Add(i); t.Add(i + 1); t.Add(i + 2);
		}

		/// <summary>Padlock, closed or open (shackle lifted, one side free). s = height.</summary>
		private static Mesh PadlockMesh(float s, bool closed, Color color)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color hole = new Color(0.10f, 0.10f, 0.10f, 0.95f);
			// body with a key hole
			AddQuad(v, c, t, -0.34f * s, -0.50f * s, 0.34f * s, -0.02f * s, color, color, color, color);
			AddQuad(v, c, t, -0.05f * s, -0.36f * s, 0.05f * s, -0.16f * s, hole, hole, hole, hole);
			// shackle: an arch and its legs
			float r = 0.22f * s, lw = 0.085f * s, lift = closed ? 0f : 0.12f * s, cy = 0.20f * s + lift;
			const int n = 14;
			for (int i = 0; i <= n; i++)
			{
				float a = Mathf.PI * i / n;
				Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
				v.Add(new Vector3(d.x * (r - lw / 2f), cy + d.y * (r - lw / 2f), 0f)); c.Add(color);
				v.Add(new Vector3(d.x * (r + lw / 2f), cy + d.y * (r + lw / 2f), 0f)); c.Add(color);
				if (i > 0)
				{
					int k = v.Count - 4;
					t.Add(k); t.Add(k + 1); t.Add(k + 3);
					t.Add(k); t.Add(k + 3); t.Add(k + 2);
				}
			}
			AddQuad(v, c, t, -r - lw / 2f, -0.02f * s + (closed ? 0f : lift), -r + lw / 2f, cy, color, color, color, color); // left leg
			if (closed) AddQuad(v, c, t, r - lw / 2f, -0.02f * s, r + lw / 2f, cy, color, color, color, color);            // right leg
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>Circular arrow (reset).</summary>
		private static Mesh ResetIconMesh(float r, float lw, Color color)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			const int n = 24;
			float a0 = 110f, a1 = 400f; // counter-clockwise, leaving a gap at the top right
			for (int i = 0; i <= n; i++)
			{
				float a = Mathf.Lerp(a0, a1, i / (float)n) * Mathf.Deg2Rad;
				Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
				v.Add(d * (r - lw / 2f)); c.Add(color);
				v.Add(d * (r + lw / 2f)); c.Add(color);
				if (i > 0)
				{
					int k = v.Count - 4;
					t.Add(k); t.Add(k + 1); t.Add(k + 3);
					t.Add(k); t.Add(k + 3); t.Add(k + 2);
				}
			}
			// arrowhead at the start of the arc, pointing back along it (clockwise): a "turn back" sign
			float ae = a0 * Mathf.Deg2Rad;
			Vector2 pe = new Vector2(Mathf.Cos(ae), Mathf.Sin(ae)) * r;
			Vector2 tan = new Vector2(Mathf.Sin(ae), -Mathf.Cos(ae)); // clockwise
			Vector2 nor = new Vector2(Mathf.Cos(ae), Mathf.Sin(ae));
			int hi = v.Count;
			v.Add(pe + tan * lw * 2.4f); v.Add(pe + nor * lw * 2.0f - tan * lw * 0.5f); v.Add(pe - nor * lw * 2.0f - tan * lw * 0.5f);
			c.Add(color); c.Add(color); c.Add(color);
			t.Add(hi); t.Add(hi + 1); t.Add(hi + 2);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>Trash can: lid with a handle, a tapered body with three slots.</summary>
		private static Mesh TrashIconMesh(float s, Color body, Color slot)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddQuad(v, c, t, -0.13f * s, 0.40f * s, 0.13f * s, 0.48f * s, body, body, body, body);   // handle
			AddQuad(v, c, t, -0.44f * s, 0.30f * s, 0.44f * s, 0.38f * s, body, body, body, body);   // lid
			int i = v.Count;                                                                       // body (tapered)
			v.Add(new Vector3(-0.36f * s, 0.25f * s, 0f)); v.Add(new Vector3(0.36f * s, 0.25f * s, 0f));
			v.Add(new Vector3(0.28f * s, -0.48f * s, 0f)); v.Add(new Vector3(-0.28f * s, -0.48f * s, 0f));
			c.Add(body); c.Add(body); c.Add(body); c.Add(body);
			t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
			for (int k = -1; k <= 1; k++)
				AddQuad(v, c, t, k * 0.15f * s - 0.03f * s, -0.36f * s, k * 0.15f * s + 0.03f * s, 0.14f * s, slot, slot, slot, slot);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>
		/// Recessed-screen look for a screen area: darker edges, a faint glare at the top, corner marks in the accent color.
		/// extra: optional extra parts (lines, marks) added to the same mesh.
		/// </summary>
		private GameObject BuildScreenFx(string name, Transform parent, float x0, float y0, float x1, float y1, float corner, Action<List<Vector3>, List<Color>, List<int>> extra)
		{
			float u = _ui;
			float w = x1 - x0, h = y1 - y0;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color dark = new Color(0f, 0f, 0f, 0.55f), clear = new Color(0f, 0f, 0f, 0f);
			float d = Mathf.Min(0.028f * u, Mathf.Min(w, h) * 0.12f);
			AddQuad(v, c, t, x0, y1 - d, x1, y1, dark, dark, clear, clear);
			AddQuad(v, c, t, x0, y0, x1, y0 + d * 0.6f, clear, clear, dark, dark);
			AddQuad(v, c, t, x0, y0, x0 + d * 0.8f, y1, dark, clear, clear, dark);
			AddQuad(v, c, t, x1 - d * 0.8f, y0, x1, y1, clear, dark, dark, clear);
			Color glare = new Color(1f, 1f, 1f, 0.035f), glare0 = new Color(1f, 1f, 1f, 0f);
			AddQuad(v, c, t, x0, y1 - h * 0.45f, x1, y1, glare, glare, glare0, glare0);
			if (corner > 0f)
			{
				Color ac = new Color(_pal.Accent.r, _pal.Accent.g, _pal.Accent.b, 0.85f);
				float L = Mathf.Min(corner, Mathf.Min(w, h) * 0.2f), th = 0.0028f * u, inset = 0.004f * u;
				float l0 = x0 + inset, r0 = x1 - inset, b0 = y0 + inset, t0 = y1 - inset;
				AddQuad(v, c, t, l0, t0 - th, l0 + L, t0, ac, ac, ac, ac); AddQuad(v, c, t, l0, t0 - L, l0 + th, t0 - th, ac, ac, ac, ac);
				AddQuad(v, c, t, r0 - L, t0 - th, r0, t0, ac, ac, ac, ac); AddQuad(v, c, t, r0 - th, t0 - L, r0, t0 - th, ac, ac, ac, ac);
				AddQuad(v, c, t, l0, b0, l0 + L, b0 + th, ac, ac, ac, ac); AddQuad(v, c, t, l0, b0 + th, l0 + th, b0 + L, ac, ac, ac, ac);
				AddQuad(v, c, t, r0 - L, b0, r0, b0 + th, ac, ac, ac, ac); AddQuad(v, c, t, r0 - th, b0 + th, r0, b0 + L, ac, ac, ac, ac);
			}
			if (extra != null) extra(v, c, t);
			Mesh m = new Mesh();
			m.name = "StashBoardScreenFx";
			ApplyMesh(m, v, c, t);
			GameObject go = MakeMeshObject(name, transform, new Vector3(0f, 0f, 0.0001f), m, _matScreenFx);
			ToParent(go, parent);
			return go;
		}

		/// <summary>Screw heads on the housing, with a slot.</summary>
		private void AddBolt(Vector3 localPos, Transform parent, int index)
		{
			float d = 0.011f * _ui;
			GameObject b = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
			b.name = "Bolt";
			Collider col = b.GetComponent<Collider>();
			if (col != null) DestroyImmediate(col);
			b.transform.SetParent(transform, false);
			b.transform.localPosition = new Vector3(localPos.x, localPos.y, -0.001f);
			b.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
			b.transform.localScale = new Vector3(d, 0.002f, d);
			MeshRenderer mr = b.GetComponent<MeshRenderer>();
			mr.sharedMaterial = _matBolt;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			ToParent(b, parent);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color slot = new Color(0f, 0f, 0f, 0.65f);
			AddQuad(v, c, t, -d * 0.36f, -d * 0.07f, d * 0.36f, d * 0.07f, slot, slot, slot, slot);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			GameObject s = MakeMeshObject("BoltSlot", transform, new Vector3(localPos.x, localPos.y, -0.0032f), m, _matIcon);
			s.transform.localRotation = Quaternion.Euler(0f, 0f, 25f + index * 47f);
			ToParent(s, parent);
		}

		/// <summary>Darker panel inside a window (groups its content).</summary>
		private void DialogInset(float cx, float cy, float w, float h)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, w, h, 0.008f * _ui, new Color(0f, 0f, 0f, 0.30f), new Color(0f, 0f, 0f, 0.42f), true, 0.0018f * _ui, new Color(1f, 1f, 1f, 0.07f));
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			MakeMeshObject("Inset", _modalRoot.transform, new Vector3(cx, cy, -0.001f), m, _matDlgInset);
		}

		private GameObject MakeQuad(string name, Vector3 localPos, Vector2 size, Material mat)
		{
			GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
			q.name = name;
			Collider col = q.GetComponent<Collider>();
			if (col != null) DestroyImmediate(col);
			q.transform.SetParent(transform, false);
			q.transform.localPosition = localPos;
			q.transform.localRotation = Quaternion.identity;
			q.transform.localScale = new Vector3(size.x, size.y, 1f);
			MeshRenderer mr = q.GetComponent<MeshRenderer>();
			mr.sharedMaterial = mat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			return q;
		}

		private TextMesh MakeText(string name, Vector3 localPos, float charSize, TextAnchor anchor)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(transform, false);
			go.transform.localPosition = localPos;
			go.transform.localRotation = Quaternion.identity;
			TextMesh tm = go.AddComponent<TextMesh>();
			tm.font = _font;
			tm.fontSize = 64;
			tm.characterSize = charSize;
			tm.anchor = anchor;
			tm.alignment = TextAlignment.Left;
			tm.color = Color.white;
			MeshRenderer r = go.GetComponent<MeshRenderer>();
			r.sharedMaterial = _textMat != null ? _textMat : _font.material;
			r.enabled = !_textHidden;
			_textRenderers.Add(r);
			return tm;
		}

		/// <summary>The board panel is see-through, so hide text when the player is behind the board.</summary>
		private void UpdateTextVisibility()
		{
			FVRPlayerBody body = GM.CurrentPlayerBody;
			if (body == null || body.Head == null) return;
			bool behind = transform.InverseTransformPoint(body.Head.position).z > 0f;
			if (behind == _textHidden) return;
			_textHidden = behind;
			_textRenderers.RemoveAll(r => r == null);
			foreach (Renderer r in _textRenderers) r.enabled = !behind;
		}

		private BoardButton AddButton(string label, Vector3 localPos, Vector2 size, Action onPress)
		{
			return AddButton(label, localPos, size, onPress, 0, null);
		}

		/// <summary>layer 0 = board, 1 = drop-down list, 2 = window. Buttons of layers 1/2 are drawn on top and live under "parent".</summary>
		private BoardButton AddButton(string label, Vector3 localPos, Vector2 size, Action onPress, int layer, Transform parent)
		{
			bool top = layer > 0;
			GameObject q = MakeButtonBody("Button_" + label, localPos, size, top ? _matDlgButton : _matButton);
			TextMesh tm = MakeText("Label_" + label, localPos + new Vector3(0f, 0f, -0.002f), 0.0028f * _ui, TextAnchor.MiddleCenter);
			tm.text = label;
			tm.fontStyle = FontStyle.Bold;
			if (top) tm.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			if (parent != null)
			{
				q.transform.SetParent(parent, true);
				tm.transform.SetParent(parent, true);
			}
			BoardButton b = new BoardButton
			{
				Name = label, LocalPos = localPos, Size = size, Renderer = q.GetComponent<MeshRenderer>(), OnPress = onPress,
				Layer = layer, Label = tm,
				Normal = top ? _matDlgButton : _matButton,
				HoverMat = top ? _matDlgButtonHover : _matButtonHover,
				LitMat = top ? _matDlgButtonLit : _matButtonLit
			};
			_buttons.Add(b);
			AddPointable(q, BoardPointable.PointKind.Button, b);
			return b;
		}

		/// <summary>Larger hit area (pointer and touch) than the drawn button, e.g. out to the surrounding frame.</summary>
		private void SetHitPad(BoardButton b, float pad)
		{
			b.Pad = pad;
			BoxCollider bc = b.Renderer != null ? b.Renderer.GetComponent<BoxCollider>() : null;
			if (bc != null) bc.size = new Vector3(1f + 2f * pad / Mathf.Max(1e-4f, b.Size.x), 1f + 2f * pad / Mathf.Max(1e-4f, b.Size.y), bc.size.z);
		}

		/// <summary>Can this button be used now? While a window is open, only its own buttons.</summary>
		private bool Usable(BoardButton b)
		{
			if (b.Disabled) return false;
			if (b.Renderer == null || !b.Renderer.gameObject.activeInHierarchy) return false; // e.g. on the folded-away panel
			if (b.IsHandle) return _modal == ModalKind.None;
			return _modal != ModalKind.None ? b.Layer == 2 : b.Layer < 2;
		}

		private void UpdateTexts()
		{
			if (_pageText != null)
				_pageText.text = "<size=44><color=#" + ColorUtility.ToHtmlStringRGB(_pal.Muted) + ">PAGE</color></size>  " + (_pageIndex + 1) + " / " + Group.Pages.Count;
			if (_groupButton != null && _groupButton.Label != null) _groupButton.Label.text = GroupLabel();
		}

		private string GroupLabel()
		{
			return _groupIndex < Data.Groups.Count ? Group.Name : "?";
		}

		private static string NameOf(StashEntry e)
		{
			string n = !string.IsNullOrEmpty(e.DisplayName) ? e.DisplayName : (e.ItemID ?? "?");
			return WithCaliberDot(n, e.Caliber);
		}

		// ---------- rounds of several kinds in one slot ----------

		private const string CountGap = "   "; // between a round's name and its count: "9x19mm FMJ   x17"

		/// <summary>The kinds of rounds in a stored stack, in the order they come out (name, how many). Empty for anything else.</summary>
		private static List<KeyValuePair<string, int>> RoundKinds(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = new List<KeyValuePair<string, int>>();
			if (e == null || RoundCount(e) <= 0) return kinds;
			List<string> order = new List<string>();
			Dictionary<string, int> counts = new Dictionary<string, int>();
			string root = e.ItemID ?? "";
			order.Add(root);
			counts[root] = 1;
			if (e.Proxies != null)
				foreach (string p in e.Proxies)
				{
					if (string.IsNullOrEmpty(p)) continue;
					int bar = p.LastIndexOf('|');
					string id = bar > 0 ? p.Substring(0, bar) : p;
					int n;
					if (counts.TryGetValue(id, out n)) counts[id] = n + 1;
					else { counts[id] = 1; order.Add(id); }
				}
			foreach (string id in order)
			{
				string name;
				if (id == root) name = NameOf(e);
				else
				{
					FVRObject fo = LookupObject(id);
					name = fo != null && !string.IsNullOrEmpty(fo.DisplayName) ? WithCaliberDot(fo.DisplayName, e.Caliber) : id;
				}
				kinds.Add(new KeyValuePair<string, int>(name, counts[id]));
			}
			return kinds;
		}

		/// <summary>The name on the card: a stack of several kinds says so on a second line ("and 2 others"); no counts.</summary>
		private static string CardName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count <= 1) return NameOf(e);
			int more = kinds.Count - 1;
			return NameOf(e) + "\nand " + more + (more == 1 ? " other" : " others");
		}

		/// <summary>The pointer's name window: a stack one line per kind with its count ("9x19mm FMJ   x17"); one round alone, or anything else, its name.</summary>
		private static string TooltipName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count == 0 || (kinds.Count == 1 && kinds[0].Value <= 1)) return NameOf(e);
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			foreach (KeyValuePair<string, int> kv in kinds)
			{
				if (sb.Length > 0) sb.Append('\n');
				sb.Append(kv.Key).Append(CountGap).Append('x').Append(kv.Value);
			}
			return sb.ToString();
		}

		/// <summary>The name in the top display: a stack of several kinds as "A x17, B x5" (as many as fit), one kind with its count.</summary>
		private string HeaderName(StashEntry e)
		{
			List<KeyValuePair<string, int>> kinds = RoundKinds(e);
			if (kinds.Count == 0) return NameOf(e);
			if (kinds.Count == 1) return kinds[0].Value > 1 ? kinds[0].Key + CountGap + "x" + kinds[0].Value : kinds[0].Key;
			float k = _headTitle.characterSize * TextUnit();
			string t = "";
			int shown = 0;
			for (int i = 0; i < kinds.Count; i++)
			{
				string add = (i > 0 ? ", " : "") + kinds[i].Key + " x" + kinds[i].Value;
				int left = kinds.Count - i - 1;
				string more = left > 0 ? "  (+" + left + " more)" : "";
				float w = InkWidth(_headTitle, t + add + more);
				if (i > 0 && (w < 0f ? (t + add + more).Length > 60 : w * k > _headTextW)) break;
				t += add;
				shown++;
			}
			if (shown < kinds.Count) t += "  (+" + (kinds.Count - shown) + " more)";
			return t;
		}

		/// <summary>Item names that lost the caliber's decimal point get it back: "46x30mm FMJ" with caliber 4.6x30mm -> "4.6x30mm FMJ".</summary>
		private static string WithCaliberDot(string name, string cal)
		{
			if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(cal) || cal.IndexOf('.') < 0) return name;
			if (name.IndexOf(cal, StringComparison.OrdinalIgnoreCase) >= 0) return name;
			string bare = cal.Replace(".", "").Trim();
			if (bare.Length < 4) return name;
			int i = name.IndexOf(bare, StringComparison.OrdinalIgnoreCase);
			if (i < 0) return name;
			int end = i + bare.Length;
			bool whole = (i == 0 || !char.IsLetterOrDigit(name[i - 1])) && (end >= name.Length || !char.IsLetterOrDigit(name[end]));
			return whole ? name.Substring(0, i) + cal.Trim() + name.Substring(end) : name;
		}

		/// <summary>Number of rounds for a stored round (stack), else 0.</summary>
		private static int RoundCount(StashEntry e)
		{
			int extra = e.Proxies != null ? e.Proxies.Count : 0;
			if (extra > 0) return extra + 1;
			FVRObject fo = LookupObject(e.ItemID);
			return fo != null && fo.Category == FVRObject.ObjectCategory.Cartridge ? 1 : 0;
		}

		// ---------- occupied areas (EFT style: always colored) ----------

		private static FVRObject LookupObject(string itemId)
		{
			FVRObject fo;
			if (!string.IsNullOrEmpty(itemId) && IM.OD.TryGetValue(itemId, out fo)) return fo;
			return null;
		}

		// ---------- large items as icons (ICONS > Use icons) ----------

		private readonly HashSet<string> _iconEntries = new HashSet<string>();
		private readonly HashSet<string> _onDemand = new HashSet<string>(); // icons being loaded because a hand asked
		private readonly Dictionary<string, long> _heavyBytes = new Dictionary<string, long>();
		private readonly HashSet<string> _heavyWhole = new HashSet<string>(); // its size is the whole item (else: its mod files)
		private Material _iconMat;

		private static long HeavyLimit
		{
			get { return Mathf.Clamp(StashBoardPlugin.IconFromMB.Value, 0, 5000) * Budget.MB; } // 0: every item
		}

		// Items that stay real until the game ends (entry ids): opened (trigger / grip on their icon) or stored by hand,
		// and the ones shown without it under the icon settings of now (other settings judge those again).
		private static readonly HashSet<string> _opened = new HashSet<string>();
		private static readonly HashSet<string> _shownReal = new HashSet<string>();
		private static int _iconRules = -1;

		/// <summary>The item was real before in this game session: it does not become an icon again (but see Shared.cs).</summary>
		private static bool StaysReal(StashEntry e)
		{
			int rules = (StashBoardPlugin.UseIcons.Value ? 1 : 0) + (StashBoardPlugin.ModularIcons.Value ? 2 : 0) + StashBoardPlugin.IconFromMB.Value * 4;
			if (rules != _iconRules)
			{
				_iconRules = rules;
				_shownReal.Clear();
			}
			return _opened.Contains(e.Id) || _shownReal.Contains(e.Id);
		}

		/// <summary>
		/// ICONS: is the item shown as an icon until it is pressed? bytes = how heavy it is: the whole item as read when it was last
		/// shown (whole), or, never read yet, all its mod files. What is in memory already makes no difference: a modular gun's
		/// parts cannot be seen in its data, so one gun of a kind in memory would make all of them count as loaded.
		/// </summary>
		private static bool WaitsAsIcon(StashEntry e, VaultFile vf, out long bytes, out bool whole)
		{
			bytes = 0;
			whole = e.ItemKB > 0;
			bool stays = StaysReal(e);
			bool modular = StashBoardPlugin.ModularIcons.Value && LooksModular(e);
			if (stays || (!modular && !StashBoardPlugin.UseIcons.Value)) return false;
			bool game;
			bytes = whole ? e.ItemKB * 1024L : Math.Max(0L, DataBytes(vf, out game));
			return modular || bytes >= HeavyLimit;
		}

		/// <summary>The item is not loaded: its card shows the item spawner's picture. Trigger or grip loads it.</summary>
		private void ShowIcon(StashEntry e)
		{
			SetSlot(e, SlotState.Icon);
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s) || s.Fill == null || s.Icon != null) return;
			Sprite sp = SpawnerSprite(e.ItemID);
			if (sp == null || sp.texture == null) return; // no picture: the card with the name only
			Texture2D tex = sp.texture;
			Mesh m = new Mesh();
			SpriteQuad(sp, Mathf.Max(0.01f, s.W - s.Pad * 2f), Mathf.Max(0.01f, s.H - s.Pad * 2f), m);
			if (_iconMat == null) _iconMat = MakeMat(new Color(1f, 1f, 1f, 0.9f), QCards);
			GameObject go = new GameObject("StashIcon");
			go.transform.SetParent(s.Fill.transform, false);
			go.transform.localPosition = new Vector3(0f, 0f, -0.0006f); // just in front of its card
			go.AddComponent<MeshFilter>().sharedMesh = m;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			mr.sharedMaterial = _iconMat;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			MaterialPropertyBlock pb = new MaterialPropertyBlock();
			pb.SetTexture("_MainTex", tex);
			mr.SetPropertyBlock(pb);
			s.Icon = go;
			s.IconMesh = m;
		}

		/// <summary>Makes m a quad showing the picture (its texture is set apart), as big as fits into maxW x maxH.</summary>
		private static void SpriteQuad(Sprite sp, float maxW, float maxH, Mesh m)
		{
			Texture2D tex = sp.texture;
			Rect r;
			try { r = sp.textureRect; }
			catch (Exception) { r = new Rect(0f, 0f, tex.width, tex.height); } // packed tightly: the whole texture
			float aspect = r.width / Mathf.Max(1f, r.height);
			float h = maxH, w = h * aspect;
			if (w > maxW) { w = maxW; h = w / Mathf.Max(0.01f, aspect); }
			float u0 = r.xMin / tex.width, u1 = r.xMax / tex.width, v0 = r.yMin / tex.height, v1 = r.yMax / tex.height;
			m.Clear();
			m.vertices = new[] { new Vector3(-w / 2f, -h / 2f, 0f), new Vector3(-w / 2f, h / 2f, 0f), new Vector3(w / 2f, h / 2f, 0f), new Vector3(w / 2f, -h / 2f, 0f) };
			m.uv = new[] { new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0) };
			m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
			m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
			m.RecalculateBounds();
		}

		/// <summary>The item spawner's picture of an item (already in memory for the spawner), or null.</summary>
		private static Sprite SpawnerSprite(string itemId)
		{
			try
			{
				if (string.IsNullOrEmpty(itemId)) return null;
				ItemSpawnerID sid = IM.GetSpawnerID(itemId);
				if (sid == null)
				{
					FVRObject fo = LookupObject(itemId);
					if (fo != null && !string.IsNullOrEmpty(fo.SpawnedFromId) && fo.SpawnedFromId != itemId) sid = IM.GetSpawnerID(fo.SpawnedFromId);
				}
				return sid != null ? sid.Sprite : null;
			}
			catch (Exception) { return null; }
		}

		private readonly HashSet<string> _reloadedGone = new HashSet<string>();

		/// <summary>An item on this page whose object was destroyed by something else (a clean-up, another mod): load it again.</summary>
		private IEnumerator ReloadGone(StashEntry e, int token)
		{
			float until = Time.unscaledTime + 1f;
			while (Time.unscaledTime < until)
			{
				yield return null;
				if (_closing || token != _loadToken) yield break;
			}
			if (_closing || token != _loadToken || !Page.Entries.Contains(e) || _displayed.ContainsKey(e.Id) || _onDemand.Contains(e.Id)) yield break;
			if (HolderElsewhere(e) != null || _away.Contains(e.Id)) yield break; // another board has it now
			StashBoardPlugin.Log.LogInfo(e.DisplayName + " on the board was destroyed by something else; loading it again.");
			StartCoroutine(LoadOnDemand(e, null));
		}

		/// <summary>An icon was pressed (PressIcon): load that item now, into the hand if the grip is still held.</summary>
		private IEnumerator LoadOnDemand(StashEntry e, FVRViveHand hand)
		{
			int token = _loadToken;
			_onDemand.Add(e.Id);
			SetSlot(e, SlotState.Loading);
			float t0 = Time.realtimeSinceStartup;
			// not while it is still spawning from before, nor next to another modular gun (see SpawnBlocked)
			bool modular = LooksModular(e);
			while (SpawnBlocked(modular) || SpawningNow(e))
			{
				yield return null;
				if (token != _loadToken || !LoadingHere(e)) { _onDemand.Remove(e.Id); yield break; } // left, or it went to another board
			}
			long m0 = Perf.Now();
			SpawnRequest req = StartSpawn(e, token, true);
			if (req == null) { _onDemand.Remove(e.Id); yield break; }
			List<SpawnRequest> running = new List<SpawnRequest> { req };
			while (Reap(running) > 0)
			{
				yield return null;
				if (token != _loadToken) { Abandon(running); _onDemand.Remove(e.Id); yield break; }
			}
			_onDemand.Remove(e.Id);
			if (token != _loadToken || req.Abandoned) yield break;
			long m1 = Perf.Now();
			if (m0 > 0 && m1 > 0) Budget.Add(m1 - m0);
			if (m0 > 0 && m1 > 0 && !_itemMeasured.ContainsKey(e.Id)) _itemMeasured[e.Id] = Math.Max(0L, m1 - m0);
			RefreshMbText(e);
			StashBoardPlugin.Log.LogInfo("Loaded on request: " + e.DisplayName + " in " + (Time.realtimeSinceStartup - t0).ToString("0.00", CultureInfo.InvariantCulture) + " s"
				+ (m0 > 0 && m1 > 0 ? ", memory " + Perf.DeltaMB(m1 - m0) : "") + ".");
			Displayed d;
			if (hand != null && hand.CurrentInteractable == null && hand.Input.GripPressed && _displayed.TryGetValue(e.Id, out d) && d.Obj != null)
			{
				_retrieveHand = hand;
				_retrieveEntry = e;
			}
		}

		private void SetSlot(StashEntry e, SlotState st)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s) || s.Fill == null)
			{
				s = new Slot();
				Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
				float gap = _cs * 0.12f;
				s.W = e.W * _cs - gap;
				s.H = e.H * _cs - gap;
				s.X = e.X; s.Y = e.Y; s.CellsW = e.W; s.CellsH = e.H;
				s.Rounds = RoundCount(e);
				s.Capacity = e.Capacity;
				s.Caliber = e.Caliber;
				s.Fill = new GameObject("Card");
				s.Fill.transform.SetParent(transform, false);
				s.Fill.transform.localPosition = new Vector3(c.x, c.y, -0.001f);
				s.Mesh = new Mesh();
				s.Fill.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
				MeshRenderer mr = s.Fill.AddComponent<MeshRenderer>();
				mr.sharedMaterial = _matCards;
				mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				mr.receiveShadows = false;
				AddPointable(s.Fill, BoardPointable.PointKind.Slot, e, new Vector3(s.W, s.H, 0.02f));
				{
					// Inside the card, clear of the rounded corner
					float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
					string full = CardName(e);
					s.Texts.Add(MakeSlotText("SlotName", new Vector3(c.x + e.W * _cs / 2f - pad, c.y + e.H * _cs / 2f - pad, s.TextZ),
						LabelCharSize * _gu, TextAnchor.UpperRight, full, s.W - pad * 1.5f, Color.white, true));
				}
				s.Pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				s.CaliberMax = s.W - s.Pad * 1.5f;
				if (!string.IsNullOrEmpty(e.Caliber))
					AddCaliberText(s, e);
				Color cc;
				if (CornerCount(e, out cc) != null) AddCountText(s, e);
				_slots[e.Id] = s;
				s.State = (SlotState)(-1);
				_cellsDirty = true;
				if (StashBoardPlugin.MBOnCards.Value) RefreshMbText(e); // "+? MB" until it is measured; a kept page's items keep theirs
			}
			bool now = s.State != st;
			if (now)
			{
				s.State = st;
				s.Vault = e.VaultJson;
				Color tl, br, line;
				CardColors(e, st, out tl, out br, out line);
				if (_containerEntries.Contains(e.Id) && st == SlotState.Loaded) { tl.a = 0f; br.a = 0f; } // bags / rigs: no card color
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				float clw = Mathf.Min(_cs * 0.025f, 0.004f);
				AddRoundRect(v, col, t, Vector2.zero, s.W, s.H, CardRadius, tl, br, true, clw, line);
				float r0 = Mathf.Max(CardRadius, clw);
				Color hi = new Color(1f, 1f, 1f, 0.10f), hi0 = new Color(1f, 1f, 1f, 0f);
				AddQuad(v, col, t, -s.W / 2f + r0, s.H / 2f - clw - Mathf.Min(_cs * 0.06f, 0.012f), s.W / 2f - r0, s.H / 2f - clw, hi, hi, hi0, hi0);
				ApplyMesh(s.Mesh, v, col, t);
			}
			if (now && st != SlotState.Loading && e.Capacity > 0) RefreshCountText(e); // how full it is
			if (st == SlotState.Error) _errorEntries.Add(e.Id); else _errorEntries.Remove(e.Id);
			if (st == SlotState.MissingParts) _lossyEntries.Add(e.Id); else { _lossyEntries.Remove(e.Id); _modMissing.Remove(e.Id); }
			if (st == SlotState.Icon) _iconEntries.Add(e.Id);
			else
			{
				_iconEntries.Remove(e.Id);
				_away.Remove(e.Id);
				if (s.Icon != null) { Destroy(s.Icon); s.Icon = null; }
				if (s.IconMesh != null) { Destroy(s.IconMesh); s.IconMesh = null; }
			}
		}

		/// <summary>Caliber in the card's lower-left corner.</summary>
		private void AddCaliberText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCaliber") return;
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
			s.Texts.Add(MakeSlotText("SlotCaliber", new Vector3(c.x - e.W * _cs / 2f + pad, c.y - e.H * _cs / 2f + pad, s.TextZ),
				CaliberCharSize * _gu, TextAnchor.LowerLeft, e.Caliber, s.W - pad * 1.5f, new Color(0.86f, 0.89f, 0.93f, 1f), false));
		}

		/// <summary>Round count in the card's lower-right corner (it wins over the caliber on the left).</summary>
		private void AddCountText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCount") return;
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			float pad = _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
			Color col;
			string text = CornerCount(e, out col);
			if (text == null) return;
			s.Texts.Add(MakeSlotText("SlotCount", new Vector3(c.x + e.W * _cs / 2f - pad, c.y - e.H * _cs / 2f + pad, s.TextZ),
				LabelCharSize * _gu, TextAnchor.LowerRight, text, s.W - pad * 1.5f, col, true));
		}

		private static readonly Color CapacityColor = new Color(0.40f, 0.66f, 1f, 1f);

		/// <summary>
		/// Lower-right number: rounds in a stack (none for a round that cannot be stacked); a magazine or gun: rounds in it / most it
		/// takes ("17/30", "1+17/30"); while it loads only the most (blue). Null = none.
		/// </summary>
		private string CornerCount(StashEntry e, out Color color)
		{
			color = Color.white;
			if (_ammoSlot)
			{
				// the AMMO tab's slot: how full it is
				Displayed sd;
				FireArmRoundType st;
				int loaded, cap;
				if (_displayed.TryGetValue(e.Id, out sd) && sd.Obj != null && MagState(sd.Obj, out st, out loaded, out cap)) return loaded + "/" + cap;
			}
			int n = RoundCount(e);
			if (n > 0)
			{
				// rounds that cannot be stacked (with this set's ammo setting): no number; stackable ones show 1 too
				Displayed d;
				FVRFireArmRound r = _displayed.TryGetValue(e.Id, out d) ? d.Obj as FVRFireArmRound : null;
				if (r != null && n <= 1 && SlotMaxRounds(r) <= 1) return null;
				return n.ToString();
			}
			Displayed shown;
			Slot s;
			string has = null;
			if (_displayed.TryGetValue(e.Id, out shown) && shown.Obj != null) has = LoadedOf(shown.Obj);
			else if (e.Capacity > 0 && _slots.TryGetValue(e.Id, out s) && (s.State == SlotState.Icon || s.State == SlotState.Error || s.State == SlotState.NotShown || s.State == SlotState.MissingParts))
				has = LoadedInData(e);
			if (has != null) return OutOf(has, e.Capacity);
			if (e.Capacity > 0)
			{
				color = CapacityColor;
				return e.Capacity.ToString();
			}
			return null;
		}

		private void RefreshCountText(StashEntry e)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			RefreshNameText(s, e);
			Color col;
			string text = CornerCount(e, out col);
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotCount") continue;
				string full = text ?? "";
				if (full.Length != (st.Full ?? "").Length) FitCaliberAgain(s);
				st.Full = full;
				st.SetText(st.Full);
				st.Main.color = col;
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
			if (text == null) return;
			AddCountText(s, e);
			FitCaliberAgain(s);
		}

		/// <summary>The caliber has the room the number on its right leaves.</summary>
		private static void FitCaliberAgain(Slot s)
		{
			foreach (SlotText st in s.Texts)
				if (st.Go != null && st.Name == "SlotCaliber") st.FitPass = 0;
		}

		/// <summary>The card's name again (a stack's kinds and their counts change as rounds are added or taken).</summary>
		private void RefreshNameText(Slot s, StashEntry e)
		{
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotName") continue;
				string full = CardName(e);
				if (full == st.Full) return;
				st.Full = full;
				if (full.IndexOf('\n') < 0) SetTextSize(st, LabelCharSize * _gu); // back to one line: full size again
				st.SetText(DisplayGuess(full, st.MaxW, st.Main.characterSize));
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
		}

		/// <summary>Text on a card: bold option and a dark shadow just behind it, so it reads on any card color or item.</summary>
		private SlotText MakeSlotText(string name, Vector3 localPos, float charSize, TextAnchor anchor, string full, float maxW, Color color, bool bold)
		{
			SlotText st = new SlotText();
			TextMesh tm = MakeText(name, localPos, charSize, anchor);
			bool right = anchor == TextAnchor.UpperRight || anchor == TextAnchor.MiddleRight || anchor == TextAnchor.LowerRight;
			if (right) tm.alignment = TextAlignment.Right; // lines of a stack's kinds end at the card's edge
			tm.color = color;
			if (bold) tm.fontStyle = FontStyle.Bold;
			st.Go = tm.gameObject;
			st.Name = name;
			st.Main = tm;
			if (_textShadowMat != null && _textShadowMat != _font.material)
			{
				TextMesh sh = MakeText(name + "Shadow", Vector3.zero, charSize, anchor);
				sh.transform.SetParent(tm.transform, false);
				float off = charSize * 0.55f;
				sh.transform.localPosition = new Vector3(off, -off, 0.0004f);
				sh.color = new Color(0f, 0f, 0f, 0.85f);
				sh.alignment = tm.alignment;
				if (bold) sh.fontStyle = FontStyle.Bold;
				sh.GetComponent<MeshRenderer>().sharedMaterial = _textShadowMat;
				st.Shadow = sh;
			}
			st.Full = full;
			st.MaxW = maxW;
			st.SetText(DisplayGuess(full, maxW, charSize));
			st.FitPass = 0;
			st.FitFrame = Time.frameCount;
			return st;
		}

		/// <summary>Width of a text on the board, measured from what was actually drawn (the text is flat in the board plane).</summary>
		private float MeasuredWidth(Renderer r)
		{
			return LocalTextSize(r).x;
		}

		/// <summary>
		/// Width / height of a text lying flat on the board, in board units. The renderer only gives a box around it in the
		/// world, which on a tilted or turned board also holds part of the height; the box is
		/// |right| * width + |up| * height on each axis, solved here for width and height.
		/// </summary>
		private Vector2 LocalTextSize(Renderer r)
		{
			Vector3 s = r.bounds.size;
			Vector3 rx = transform.TransformVector(Vector3.right), uy = transform.TransformVector(Vector3.up);
			Vector3 a = new Vector3(Mathf.Abs(rx.x), Mathf.Abs(rx.y), Mathf.Abs(rx.z));
			Vector3 c = new Vector3(Mathf.Abs(uy.x), Mathf.Abs(uy.y), Mathf.Abs(uy.z));
			float aa = Vector3.Dot(a, a), ac = Vector3.Dot(a, c), cc = Vector3.Dot(c, c);
			float det = aa * cc - ac * ac;
			if (aa < 1e-10f || cc < 1e-10f || det < 1e-4f * aa * cc)
			{
				// box gives no way to tell them apart (board lying flat, turned 45 degrees): rough answer
				float k = Mathf.Sqrt(aa);
				return new Vector2(Mathf.Sqrt(s.x * s.x + s.z * s.z) / Mathf.Max(1e-5f, k), s.y / Mathf.Max(1e-5f, Mathf.Sqrt(cc)));
			}
			float sa = Vector3.Dot(a, s), sc = Vector3.Dot(c, s);
			float w = (sa * cc - sc * ac) / det;
			float h = (sc * aa - sa * ac) / det;
			return new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
		}

		/// <summary>
		/// Fit the card texts, from the font's own character widths (no waiting for the text to be drawn):
		/// the whole text, or its start + "...". The caliber (lower left) may use the left 2/3 of the card (less beside a long
		/// number), and is made smaller on small cards so "5.56x45mm" fits.
		/// </summary>
		private void FitLabels()
		{
			if (_textHidden) return;
			if (_textUnit <= 0f) CalibrateTextUnit();
			float unit = TextUnit();
			foreach (Slot sl in _slots.Values)
			{
				SlotText cal = null, cnt = null;
				foreach (SlotText st in sl.Texts)
				{
					if (st.Go == null) continue;
					if (st.Name == "SlotCaliber") cal = st;
					else if (st.Name == "SlotCount") cnt = st;
				}
				if (cal == null || cal.FitPass >= 4) continue;
				float avail = sl.W * 2f / 3f - sl.Pad; // from the left edge to 2/3 of the card, and not into the number on the right
				float cntW = cnt != null ? InkWidth(cnt.Main, cnt.Full) * cnt.Main.characterSize * unit : 0f;
				if (cntW > 0f) avail = Mathf.Min(avail, sl.W - 2f * sl.Pad - cntW - 0.006f);
				avail = Mathf.Max(0.01f, avail);
				float baseSize = CaliberCharSize * _gu;
				float refW = InkWidth(_font, 64, FontStyle.Normal, CaliberFitRef);
				float size = refW > 0f ? Mathf.Clamp(avail / (refW * unit), baseSize * 0.6f, baseSize) : baseSize;
				if (Mathf.Abs(cal.Main.characterSize - size) > 1e-7f) SetTextSize(cal, size);
				cal.MaxW = avail;
			}
			foreach (KeyValuePair<string, Slot> kv in _slots)
			{
				Slot sl = kv.Value;
				bool fitted = false;
				foreach (SlotText s in sl.Texts)
				{
					if (s.Main == null || s.FitPass >= 4) continue;
					string full = s.Full ?? "";
					if (s.Name == "SlotName" && full.IndexOf('\n') >= 0) full = FitLineCount(sl, s, full, unit);
					string next = FitCardText(s.Main, full, s.MaxW, unit);
					if (next != s.Main.text) s.SetText(next);
					s.FitPass = 4;
					s.FitFrame = Time.frameCount;
					fitted = true;
				}
				Displayed d;
				if (fitted && _displayed.TryGetValue(kv.Key, out d)) LiftCardTexts(d, sl); // its size may have changed
			}
		}

		// The caliber always fits at least this long a name (made smaller on small cards)
		private const string CaliberFitRef = "5.56x45mm";

		private float _textUnit = -1f; // board units per font unit and characterSize (measured once from a drawn text)

		private float TextUnit()
		{
			return _textUnit > 0f ? _textUnit : 0.1f;
		}

		/// <summary>Measure how big the font is drawn, from one card text on screen (the board may be tilted: see LocalTextSize).</summary>
		private void CalibrateTextUnit()
		{
			foreach (Slot sl in _slots.Values)
			foreach (SlotText st in sl.Texts)
			{
				if (st.Main == null || Time.frameCount <= st.FitFrame + 1) continue;
				string cur = st.Main.text;
				if (string.IsNullOrEmpty(cur) || cur.Length < 4) continue;
				Renderer r = st.Main.GetComponent<Renderer>();
				if (r == null || !r.enabled) continue;
				float w = LocalTextSize(r).x;
				float ink = InkWidth(st.Main, cur);
				if (w <= 1e-5f || ink <= 0f) continue;
				float unit = w / (ink * st.Main.characterSize);
				if (unit < 0.02f || unit > 0.5f) continue;
				_textUnit = unit;
				StashBoardPlugin.Detail("Text size: " + unit.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + " per font unit (measured from \"" + cur + "\").");
				foreach (Slot s2 in _slots.Values) foreach (SlotText t2 in s2.Texts) t2.FitPass = 0; // fit again with the measured size
				return;
			}
		}

		private static void SetTextSize(SlotText s, float size)
		{
			s.Main.characterSize = size;
			if (s.Shadow != null)
			{
				s.Shadow.characterSize = size;
				float off = size * 0.55f;
				s.Shadow.transform.localPosition = new Vector3(off, -off, 0.0004f);
			}
		}

		/// <summary>Drawn width of a text in font units (first character's left edge to the last one's right edge), -1 if unknown.</summary>
		private static float InkWidth(Font f, int size, FontStyle style, string text)
		{
			if (f == null || string.IsNullOrEmpty(text)) return -1f;
			try
			{
				f.RequestCharactersInTexture(text, size, style);
				float x = 0f, minX = float.MaxValue, maxX = float.MinValue;
				CharacterInfo ci;
				foreach (char ch in text)
				{
					if (!f.GetCharacterInfo(ch, out ci, size, style)) return -1f;
					if (ch != ' ')
					{
						minX = Mathf.Min(minX, x + ci.minX);
						maxX = Mathf.Max(maxX, x + ci.maxX);
					}
					x += ci.advance;
				}
				return maxX > minX ? maxX - minX : 0f;
			}
			catch (Exception) { return -1f; }
		}

		private static float InkWidth(TextMesh tm, string text)
		{
			return InkWidth(tm.font, tm.fontSize, tm.fontStyle, text);
		}

		/// <summary>The longest form of "full" that fits maxW (board units): the whole text, or its start + "...".</summary>
		private static string FitTextToWidth(TextMesh tm, string full, float maxW, float unit)
		{
			if (full.Length == 0) return full;
			float k = tm.characterSize * unit;
			float fw = InkWidth(tm, full);
			if (fw < 0f) return FirstGuess(full, maxW, tm.characterSize);
			if (fw * k <= maxW) return full;
			for (int n = full.Length - 1; n >= 1; n--)
			{
				string cand = full.Substring(0, n).TrimEnd() + Cut;
				float cw = InkWidth(tm, cand);
				if (cw < 0f) return FirstGuess(full, maxW, tm.characterSize);
				if (cw * k <= maxW) return cand;
			}
			return full.Substring(0, 1) + Cut;
		}

		private const string Cut = "\u2026"; // ... (one character)

		/// <summary>A card text that may have several lines ("name\tcount" lines keep the count and shorten the name).</summary>
		private static string FitCardText(TextMesh tm, string full, float maxW, float unit)
		{
			if (full.IndexOf('\n') < 0 && full.IndexOf('\t') < 0) return FitTextToWidth(tm, full, maxW, unit);
			string[] lines = full.Split('\n');
			for (int i = 0; i < lines.Length; i++) lines[i] = FitTabLine(tm, lines[i], maxW, unit);
			return string.Join("\n", lines);
		}

		private static string FitTabLine(TextMesh tm, string line, float maxW, float unit)
		{
			int tab = line.IndexOf('\t');
			if (tab < 0) return FitTextToWidth(tm, line, maxW, unit);
			string name = line.Substring(0, tab), tail = CountGap + line.Substring(tab + 1);
			float k = tm.characterSize * unit;
			string whole = name + tail;
			float fw = InkWidth(tm, whole);
			if (fw < 0f) return FirstGuess(name, maxW * 0.6f, tm.characterSize) + tail;
			if (fw * k <= maxW) return whole;
			for (int n = name.Length - 1; n >= 1; n--)
			{
				string cand = name.Substring(0, n).TrimEnd() + Cut + tail;
				float cw = InkWidth(tm, cand);
				if (cw >= 0f && cw * k <= maxW) return cand;
			}
			return tail.TrimStart();
		}

		/// <summary>First guess (before the font is measured) for a text that may have several lines.</summary>
		private static string DisplayGuess(string full, float maxW, float charSize)
		{
			if (full.IndexOf('\n') < 0 && full.IndexOf('\t') < 0) return FirstGuess(full, maxW, charSize);
			string[] lines = full.Split('\n');
			for (int i = 0; i < lines.Length; i++)
			{
				int tab = lines[i].IndexOf('\t');
				lines[i] = tab < 0 ? FirstGuess(lines[i], maxW, charSize) : FirstGuess(lines[i].Substring(0, tab), maxW * 0.6f, charSize) + CountGap + lines[i].Substring(tab + 1);
			}
			return string.Join("\n", lines);
		}

		/// <summary>
		/// A stack's kinds, one per line, above the caliber / count row: made smaller (down to 70 %) to fit more lines;
		/// if they still do not fit, the last line says how many more kinds there are.
		/// </summary>
		private string FitLineCount(Slot sl, SlotText s, string full, float unit)
		{
			string[] lines = full.Split('\n');
			const float LinePx = 74f; // line height of the font at size 64
			float baseSize = LabelCharSize * _gu;
			float availH = Mathf.Max(0.004f, sl.H - sl.Pad * 2f - baseSize * LinePx * unit); // the bottom row stays clear
			float size = baseSize;
			int fits = Mathf.FloorToInt(availH / (size * LinePx * unit));
			if (fits < lines.Length)
			{
				size = Mathf.Clamp(availH / (lines.Length * LinePx * unit), baseSize * 0.7f, baseSize);
				fits = Mathf.FloorToInt(availH / (size * LinePx * unit) + 0.01f);
			}
			fits = Mathf.Max(1, fits);
			if (Mathf.Abs(s.Main.characterSize - size) > 1e-7f) SetTextSize(s, size);
			if (fits >= lines.Length) return full;
			int keep = Mathf.Max(1, fits - 1);
			return string.Join("\n", lines, 0, keep) + "\n+" + (lines.Length - keep) + " more";
		}

		private static string FirstGuess(string n, float maxW, float charSize)
		{
			float charW = 5f * charSize; // first guess; the real width is measured afterwards
			int max = Mathf.Max(2, Mathf.FloorToInt(maxW / charW));
			if (n.Length > max) n = n.Substring(0, Mathf.Max(1, max - 1)).TrimEnd() + Cut;
			return n;
		}

		private Transform SlotAnchor(StashEntry e)
		{
			Slot s;
			if (_slots.TryGetValue(e.Id, out s) && s.Fill != null) return s.Fill.transform;
			return transform;
		}

		private static void DestroySlot(Slot s)
		{
			if (s.Fill != null) Destroy(s.Fill);
			if (s.Mesh != null) Destroy(s.Mesh);
			if (s.IconMesh != null) Destroy(s.IconMesh);
			s.Icon = null;
			s.IconMesh = null;
			foreach (SlotText st in s.Texts) if (st.Go != null) Destroy(st.Go);
			s.Texts.Clear();
		}

		private void RemoveSlot(StashEntry e)
		{
			RemoveSlotOf(e.Id);
		}

		private void RemoveSlotOf(string id)
		{
			Slot s;
			if (_slots.TryGetValue(id, out s))
			{
				DestroySlot(s);
				_slots.Remove(id);
			}
			_errorEntries.Remove(id);
			_lossyEntries.Remove(id);
			_modMissing.Remove(id);
			_iconEntries.Remove(id);
			_away.Remove(id);
			if (_tooltipEntry != null && _tooltipEntry.Id == id) _tooltipEntry = null;
			_cellsDirty = true;
		}

		private void ClearSlots()
		{
			foreach (Slot s in _slots.Values) DestroySlot(s);
			_slots.Clear();
			_errorEntries.Clear();
			_lossyEntries.Clear();
			_modMissing.Clear();
			_iconEntries.Clear();
			_away.Clear();
			_tooltipEntry = null;
			_cellsDirty = true;
		}

		// ---------- item name window ----------

		/// <summary>True if the header texts for e are still right (else the cache is set to e and they must be built).</summary>
		private bool HeaderCached(StashEntry e, bool trash)
		{
			int rounds = RoundCount(e);
			bool ja = Ja;
			if (_hdrEntry == e && _hdrTrash == trash && _hdrW == e.W && _hdrH == e.H && _hdrL == e.LongCm && _hdrS == e.ShortCm
				&& _hdrRounds == rounds && (object)_hdrCal == (object)e.Caliber && _hdrSub != null && _hdrJa == ja) return true;
			_hdrJa = ja;
			_hdrEntry = e;
			_hdrTrash = trash;
			_hdrW = e.W; _hdrH = e.H; _hdrL = e.LongCm; _hdrS = e.ShortCm;
			_hdrRounds = rounds;
			_hdrCal = e.Caliber;
			return false;
		}

		private bool _tooltipModMissing, _tooltipIcon, _tooltipAway, _tooltipJa;

		/// <summary>An item of this board is pointed at (or reached) this frame.</summary>
		private bool PointingAtItem()
		{
			return _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id);
		}

		private void UpdateTooltip()
		{
			if (IsMini)
			{
				// the board draws the small page's nameplate (bigger, and free to reach over the board)
				if (_tooltipRoot != null && _tooltipRoot.activeSelf) _tooltipRoot.SetActive(false);
				return;
			}
			Board src = this;
			Vector3 local = _tooltipLocal;
			bool show = !_textHidden && PointingAtItem();
			if (!show && !_textHidden && _miniBoard != null && !_miniBoard._closing && _miniBoard.PointingAtItem())
			{
				src = _miniBoard;
				local = transform.InverseTransformPoint(_miniBoard.transform.TransformPoint(_miniBoard._tooltipLocal));
				show = true;
			}
			bool del = !show && !_textHidden && PointingAtDeleted(); // an item of the side panel's DELETED list
			if (del)
			{
				local = _delPointedAt;
				DeletedTexts();
				show = true;
			}
			if (!show)
			{
				if (_tooltipRoot != null && _tooltipRoot.activeSelf) _tooltipRoot.SetActive(false);
				return;
			}
			StashEntry e = del ? _delPointed.Item : src._tooltipEntry;
			bool trash = _trashMode;
			bool modMissing = !del && src._modMissing.Contains(e.Id);
			bool isIcon = !del && src._iconEntries.Contains(e.Id), isAway = isIcon && src._away.Contains(e.Id);
			if (del)
			{
				_tooltipFor = null; // made again for the next stored item
				_tooltipString = _delPlate;
			}
			else if (_tooltipFor != e || _tooltipForTrash != _trashMode || (object)_tooltipCal != (object)e.Caliber || _tooltipString == null || _tooltipModMissing != modMissing || _tooltipIcon != isIcon || _tooltipAway != isAway || _tooltipJa != Ja)
			{
				_tooltipFor = e;
				_tooltipForTrash = _trashMode;
				_tooltipCal = e.Caliber;
				_tooltipModMissing = modMissing;
				_tooltipIcon = isIcon;
				_tooltipAway = isAway;
				_tooltipJa = Ja;
				List<string> miss = null;
				if (modMissing && !_trashMode) src._missingParts.TryGetValue(e.Id, out miss);
				string name = TooltipName(e);
				int nl = name.IndexOf('\n');
				string first = nl < 0 ? name : name.Substring(0, nl), rest = nl < 0 ? "" : name.Substring(nl);
				_tooltipString = (_trashMode ? "DELETE:  " : "") + first
					+ (modMissing && !_trashMode ? "   (mod missing: not loaded)"
					: isAway && !_trashMode ? "   (on another board: trigger / grip brings it here)"
					: isIcon && !_trashMode ? "   (icon: trigger / grip to load)" : "") + rest + (miss != null ? MissingLines(miss) : "");
			}
			string text = _tooltipString;
			if (_tooltipTrash != trash || _tooltipMeshId != e.Id)
			{
				_tooltipTrash = trash;
				_tooltipMeshId = e.Id;
				_tooltipW = -1f; // redraw in the other colors
			}
			if (_tooltipText.text != text)
			{
				_tooltipText.text = text;
				_tooltipTextFrame = Time.frameCount;
			}

			// Window size: estimated at first, then from the measured text once it has been drawn
			float cs = _tooltipText.characterSize;
			int lines = 1, longest = 0, run = 0;
			foreach (char ch in text) { if (ch == '\n') { lines++; run = 0; } else if (++run > longest) longest = run; }
			float h = cs * _tooltipText.fontSize * 0.1f * 1.2f * lines + 0.012f * _ui;
			float textW = longest * cs * 4.5f;
			if (_tooltipTextRenderer == null) _tooltipTextRenderer = _tooltipText.GetComponent<Renderer>();
			Renderer tr = _tooltipTextRenderer;
			if (Time.frameCount > _tooltipTextFrame + 1 && tr != null && tr.enabled && _tooltipRoot.activeSelf)
			{
				float measured = MeasuredWidth(tr);
				if (measured > 1e-5f) textW = measured;
			}
			float w = textW + 0.02f * _ui;

			// Next to the pointer, in front of the items, kept on the board (on the side panel: not past its right edge)
			float x, y;
			if (src == this && !del)
			{
				x = Mathf.Clamp(local.x + 0.02f * _ui, -_bw / 2f, _bw / 2f + 0.05f * _ui - w);
				y = Mathf.Clamp(local.y + 0.02f * _ui + h, -_bh / 2f + h, _bh / 2f + 0.05f * _ui);
			}
			else
			{
				x = Mathf.Min(local.x + 0.02f * _ui, _panelCx + _panelW / 2f - w);
				y = local.y + 0.02f * _ui + h;
			}
			// in front of the pointed item: thick ones (armor, bags) reach far out
			float tz = -0.16f;
			if (src != this) tz = Mathf.Min(tz, local.z - 0.04f / Mathf.Max(0.01f, _scale)); // the side panel's page lies further out
			Displayed td;
			if (src._displayed.TryGetValue(e.Id, out td) && td.Obj != null)
			{
				float front = src == this ? td.FrontZ : transform.InverseTransformPoint(src.transform.TransformPoint(new Vector3(0f, 0f, td.FrontZ))).z;
				tz = Mathf.Min(tz, front - 0.04f / Mathf.Max(0.01f, _scale));
			}
			_tooltipRoot.transform.localPosition = new Vector3(x, y, tz);
			_tooltipBack.transform.localPosition = new Vector3(w / 2f, -h / 2f, 0.001f);
			_tooltipText.transform.localPosition = new Vector3(0.01f * _ui, -h / 2f, 0f);
			if (Mathf.Abs(w - _tooltipW) > 0.002f || Mathf.Abs(h - _tooltipH) > 0.002f)
			{
				_tooltipW = w;
				_tooltipH = h;
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				Color wt = trash ? new Color(0.55f, 0.06f, 0.04f, 0.95f) : _pal.WindowTop;
				Color wb = trash ? new Color(0.30f, 0.03f, 0.02f, 0.95f) : _pal.WindowBottom;
				Color wl = trash ? new Color(1f, 0.80f, 0.10f, 1f) : _pal.WindowLine;
				AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.10f, wt, wb, true, 0.002f * _ui, wl);
				ApplyMesh(_tooltipMesh, v, col, t);
			}
			if (!_tooltipRoot.activeSelf) _tooltipRoot.SetActive(true);
		}

		// ---------- grid helpers ----------

		private Vector2 FootprintCenter(int x, int y, int w, int h)
		{
			return new Vector2(-_bw / 2f + (x + w / 2f) * _cs, _bh / 2f - (y + h / 2f) * _cs);
		}

		private bool IsFree(int x, int y, int w, int h)
		{
			if (x < 0 || y < 0 || x + w > _cols || y + h > _rows) return false;
			foreach (StashEntry e in Page.Entries)
			{
				if (x < e.X + e.W && e.X < x + w && y < e.Y + e.H && e.Y < y + h) return false;
			}
			return true;
		}

		private StashEntry EntryAt(Vector3 lp)
		{
			float col = (lp.x + _bw / 2f) / _cs;
			float row = (_bh / 2f - lp.y) / _cs;
			foreach (StashEntry e in Page.Entries)
				if (col >= e.X && col < e.X + e.W && row >= e.Y && row < e.Y + e.H) return e;
			return null;
		}

		/// <summary>Bounds of all visible meshes, in the item's own rotation frame but in meters (scale not applied).</summary>
		private static Bounds ComputeLocalBounds(Transform root)
		{
			return ComputeLocalBounds(root, null);
		}

		// Visible parts may reach this far past the item's colliders (meters); anything beyond is not part of its size
		private const float PartMargin = 0.20f;
		// A round in a chamber has no collider, and may stick out further (the warhead of an RPG-7, 45 cm)
		private const float RoundMargin = 0.70f;

		private static Bounds ComputeLocalBounds(Transform root, HashSet<GameObject> skip)
		{
			Matrix4x4 inv = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
			List<Transform> effects = EffectParts(root);
			// The item's body = its colliders. Laser dots, beams and other effects have none, and can be meters away.
			bool hasCore = false;
			Bounds core = new Bounds(Vector3.zero, Vector3.zero);
			root.GetComponentsInChildren<Collider>(false, _bufColliders);
			foreach (Collider c in _bufColliders)
			{
				if (c == null || !c.enabled || c.gameObject.name == "StashCardHit") continue;
				if (skip != null && skip.Contains(c.gameObject)) continue;
				if (UnderAny(c.transform, effects)) continue;
				Bounds cb = LocalColliderBounds(c, inv);
				if (cb.size.magnitude > 4f) continue;
				if (!hasCore) { core = cb; hasCore = true; }
				else core.Encapsulate(cb);
			}
			Bounds roundCore = core;
			if (hasCore)
			{
				core.Expand(PartMargin * 2f);
				roundCore.Expand(RoundMargin * 2f);
				root.GetComponentsInChildren<FVRFireArmChamber>(false, _bufChambers);
			}
			bool any = false;
			Bounds b = new Bounds(Vector3.zero, Vector3.zero);
			root.GetComponentsInChildren<MeshFilter>(false, _bufMeshFilters);
			foreach (MeshFilter mf in _bufMeshFilters)
			{
				if (mf.sharedMesh == null) continue;
				if (skip != null && skip.Contains(mf.gameObject)) continue;
				MeshRenderer mr = mf.GetComponent<MeshRenderer>();
				if (mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
				if (UnderAny(mf.transform, effects)) continue;
				Matrix4x4 m = inv * mf.transform.localToWorldMatrix;
				Bounds tb = TransformBounds(m, mf.sharedMesh.bounds);
				if (tb.size.magnitude > 4f) continue; // laser beams and similar long effect meshes
				if (hasCore && !ClipTo(ref tb, IsChambered(mf.transform) ? roundCore : core)) continue;
				if (!any) { b = tb; any = true; }
				else b.Encapsulate(tb);
			}
			root.GetComponentsInChildren<SkinnedMeshRenderer>(false, _bufSkinned);
			foreach (SkinnedMeshRenderer smr in _bufSkinned)
			{
				if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
				if (UnderAny(smr.transform, effects)) continue;
				Bounds tb = TransformBounds(inv, smr.bounds);
				if (tb.size.magnitude > 4f) continue;
				if (hasCore && !ClipTo(ref tb, core)) continue;
				if (!any) { b = tb; any = true; }
				else b.Encapsulate(tb);
			}
			if (!any) b = new Bounds(Vector3.zero, Vector3.one * 0.1f);
			_bufColliders.Clear(); _bufMeshFilters.Clear(); _bufSkinned.Clear(); _bufChambers.Clear(); // do not keep the item alive through them
			return b;
		}

		/// <summary>The round shown in a chamber (of those in _bufChambers).</summary>
		private static bool IsChambered(Transform t)
		{
			foreach (FVRFireArmChamber c in _bufChambers) if (c != null && c.ProxyRound == t) return true;
			return false;
		}

		private static readonly List<Collider> _bufColliders = new List<Collider>();
		private static readonly List<FVRFireArmChamber> _bufChambers = new List<FVRFireArmChamber>();
		private static readonly List<MeshFilter> _bufMeshFilters = new List<MeshFilter>();
		private static readonly List<SkinnedMeshRenderer> _bufSkinned = new List<SkinnedMeshRenderer>();
		private static readonly List<MonoBehaviour> _bufBehaviours = new List<MonoBehaviour>();

		/// <summary>The part of b inside limit; false if none.</summary>
		private static bool ClipTo(ref Bounds b, Bounds limit)
		{
			Vector3 mn = Vector3.Max(b.min, limit.min), mx = Vector3.Min(b.max, limit.max);
			if (mn.x > mx.x || mn.y > mx.y || mn.z > mx.z) return false;
			b.SetMinMax(mn, mx);
			return true;
		}

		/// <summary>A collider's box in the space of inv (the item root's axes).</summary>
		private static Bounds LocalColliderBounds(Collider c, Matrix4x4 inv)
		{
			Matrix4x4 m = inv * c.transform.localToWorldMatrix;
			BoxCollider bc = c as BoxCollider;
			if (bc != null) return TransformBounds(m, new Bounds(bc.center, bc.size));
			SphereCollider sc = c as SphereCollider;
			if (sc != null) return TransformBounds(m, new Bounds(sc.center, Vector3.one * sc.radius * 2f));
			CapsuleCollider cc = c as CapsuleCollider;
			if (cc != null)
			{
				Vector3 size = Vector3.one * cc.radius * 2f;
				size[Mathf.Clamp(cc.direction, 0, 2)] = Mathf.Max(cc.height, cc.radius * 2f);
				return TransformBounds(m, new Bounds(cc.center, size));
			}
			MeshCollider mc = c as MeshCollider;
			if (mc != null && mc.sharedMesh != null) return TransformBounds(m, mc.sharedMesh.bounds);
			return TransformBounds(inv, c.bounds);
		}

		private static readonly string[] EffectFieldWords = { "beam", "hitpoint", "dot", "lightpart", "cone", "glow", "flare" };
		private static readonly Dictionary<Type, List<FieldInfo>> _effectFields = new Dictionary<Type, List<FieldInfo>>();

		/// <summary>
		/// Laser beams / dots and flashlight beams of the item's lasers and lights (fields like BeamHitPoint, BeamEffect, laserDot,
		/// LightParts): the dot sits where the laser hits, maybe meters away, so they are no part of the item's size.
		/// </summary>
		private static List<Transform> EffectParts(Transform root)
		{
			List<Transform> list = new List<Transform>();
			root.GetComponentsInChildren<MonoBehaviour>(true, _bufBehaviours);
			foreach (MonoBehaviour mb in _bufBehaviours)
			{
				if (mb == null) continue;
				Type t = mb.GetType();
				List<FieldInfo> fields;
				if (!_effectFields.TryGetValue(t, out fields))
				{
					fields = new List<FieldInfo>();
					string tn = t.Name.ToLowerInvariant();
					if (tn.Contains("laser") || tn.Contains("light"))
					{
						foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
						{
							if (!typeof(GameObject).IsAssignableFrom(f.FieldType) && !typeof(Component).IsAssignableFrom(f.FieldType)) continue;
							string fn = f.Name.ToLowerInvariant();
							foreach (string w in EffectFieldWords) if (fn.Contains(w)) { fields.Add(f); break; }
						}
					}
					_effectFields[t] = fields;
				}
				foreach (FieldInfo f in fields)
				{
					object v = null;
					try { v = f.GetValue(mb); } catch (Exception) { }
					Transform tr = v is GameObject ? ((GameObject)v).transform : (v is Component ? ((Component)v).transform : null);
					if (tr != null && tr != root && tr != mb.transform) list.Add(tr);
				}
			}
			_bufBehaviours.Clear();
			return list;
		}

		private static bool UnderAny(Transform t, List<Transform> parents)
		{
			for (int i = 0; i < parents.Count; i++) if (parents[i] != null && t.IsChildOf(parents[i])) return true;
			return false;
		}

		private static Bounds TransformBounds(Matrix4x4 m, Bounds src)
		{
			Vector3 c = src.center;
			Vector3 e = src.extents;
			Bounds r = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
			for (int i = 0; i < 8; i++)
			{
				Vector3 p = new Vector3(
					c.x + ((i & 1) == 0 ? -e.x : e.x),
					c.y + ((i & 2) == 0 ? -e.y : e.y),
					c.z + ((i & 4) == 0 ? -e.z : e.z));
				r.Encapsulate(m.MultiplyPoint3x4(p));
			}
			return r;
		}

		/// <summary>Real size of the item (meters) along the board's X, Y and Z when rotated by localRot.</summary>
		private static void Extents(Bounds lb, Quaternion localRot, out float sx, out float sy, out float sz)
		{
			Matrix4x4 m = Matrix4x4.TRS(Vector3.zero, localRot, Vector3.one);
			Vector3 s = lb.size;
			sx = Mathf.Abs(m.m00) * s.x + Mathf.Abs(m.m01) * s.y + Mathf.Abs(m.m02) * s.z;
			sy = Mathf.Abs(m.m10) * s.x + Mathf.Abs(m.m11) * s.y + Mathf.Abs(m.m12) * s.z;
			sz = Mathf.Abs(m.m20) * s.x + Mathf.Abs(m.m21) * s.y + Mathf.Abs(m.m22) * s.z;
		}

		/// <summary>
		/// Where the item's pivot goes (board local) and its scale: 1 (real size) whenever it fits inside its card,
		/// smaller only when it does not (a fixed size from sizes.json, or no room to grow).
		/// </summary>
		private void ComputePose(Bounds lb, int x, int y, int w, int h, Quaternion localRot, out Vector3 localPos, out float scale)
		{
			float front;
			ComputePose(lb, x, y, w, h, localRot, out localPos, out scale, out front);
		}

		// Housing depth, and the empty space behind the grid's face (items reaching back are not cut off)
		private const float WellDepth = 0.20f, HousingDepth = 0.22f;

		// Depth of the middle of the frames around the grid (they stick out 14 mm from the screen); items are centered
		// this far in front of it (1.5 cm at 100 % board size)
		private const float FrameMidZ = 0.001f - 0.014f / 2f, ItemForward = 0.015f;

		/// <summary>frontZ: the item's side toward you (board units).</summary>
		private void ComputePose(Bounds lb, int x, int y, int w, int h, Quaternion localRot, out Vector3 localPos, out float scale, out float frontZ)
		{
			Matrix4x4 m = Matrix4x4.TRS(Vector3.zero, localRot, Vector3.one);
			Vector3 s = lb.size;
			float sz = Mathf.Abs(m.m20) * s.x + Mathf.Abs(m.m21) * s.y + Mathf.Abs(m.m22) * s.z; // depth
			scale = 1f; // full size, even if it reaches past its cells
			float cz = FrameMidZ - ItemForward; // may reach behind the cards: the well is there for that
			if (_ammoSlot)
			{
				// the AMMO tab's slot: as big as on the board's grid, smaller if it would not fit; in front of the panel
				float ex = Mathf.Abs(m.m00) * s.x + Mathf.Abs(m.m01) * s.y + Mathf.Abs(m.m02) * s.z;
				float ey = Mathf.Abs(m.m10) * s.x + Mathf.Abs(m.m11) * s.y + Mathf.Abs(m.m12) * s.z;
				float room = _cs * 0.90f;
				scale = Mathf.Min(_miniParent != null ? _miniParent._scale / Mathf.Max(0.01f, _scale) : 1f, Mathf.Min(room / Mathf.Max(0.001f, ex), room / Mathf.Max(0.001f, ey)));
				cz = Mathf.Min(cz, -sz * scale * 0.5f - 0.004f);
			}
			Vector2 c = FootprintCenter(x, y, w, h);
			Vector3 desiredCenter = new Vector3(c.x, c.y, cz);
			localPos = desiredCenter - localRot * (lb.center * scale);
			frontZ = desiredCenter.z - sz * scale * 0.5f;
		}

		/// <summary>The 24 rotations that line an item's axes up with the board's axes.</summary>
		private static Quaternion[] AxisRotations()
		{
			if (_axisRots != null) return _axisRots;
			Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
			List<Quaternion> l = new List<Quaternion>(24);
			foreach (Vector3 f in dirs)
				foreach (Vector3 up in dirs)
					if (Mathf.Abs(Vector3.Dot(f, up)) < 0.5f) l.Add(Quaternion.LookRotation(f, up));
			_axisRots = l.ToArray();
			return _axisRots;
		}

		// Item sides, in the order the FLIP button goes through them (the side that faces you)
		private static readonly string[] FaceOrder = { "+Z", "-Z", "+X", "-X", "+Y", "-Y" };

		private static bool FaceAxis(string face, out Vector3 axis)
		{
			axis = Vector3.zero;
			switch (face)
			{
				case "+X": axis = Vector3.right; return true;
				case "-X": axis = Vector3.left; return true;
				case "+Y": axis = Vector3.up; return true;
				case "-Y": axis = Vector3.down; return true;
				case "+Z": axis = Vector3.forward; return true;
				case "-Z": axis = Vector3.back; return true;
			}
			return false;
		}

		private static string FaceName(string face)
		{
			switch (face)
			{
				case "+Z": return "front";
				case "-Z": return "back";
				case "+X": return "right side";
				case "-X": return "left side";
				case "+Y": return "top";
				case "-Y": return "bottom";
			}
			return "automatic";
		}

		/// <summary>Which of the item's own sides faces the player with this board rotation.</summary>
		private static string FacingSide(Quaternion localRot)
		{
			foreach (string f in FaceOrder)
			{
				Vector3 a;
				FaceAxis(f, out a);
				if ((localRot * a).z < -0.9f) return f;
			}
			return "+Z";
		}

		/// <summary>
		/// Rotation on the board (board local) for an item, lined up with the grid and as close as possible to "current"
		/// (how it is held, or how it was stored):
		/// - a side set in sizes.json (Face) faces the player;
		/// - rifles and SMGs (locked) are seen from the side, turned any of 4 ways in the board's plane;
		/// - everything else keeps the side that faces you while you hold it (free).
		/// </summary>
		private static Quaternion OrientForBoard(Quaternion current, Bounds lb, string face, bool locked)
		{
			Vector3 fa;
			bool fixedFace = FaceAxis(face, out fa);
			Quaternion best = current;
			float bestDot = -1f;
			foreach (Quaternion q in AxisRotations())
			{
				if (fixedFace)
				{
					if ((q * fa).z > -0.9f) continue;
				}
				else if (locked)
				{
					// Rifles: always seen from the side (its side toward the player), whatever sticks out (a bipod or a wide
					// stock must not turn it to show its top); turned in the board's plane any of 4 ways (also upright)
					if (Mathf.Abs((q * Vector3.right).z) < 0.9f) continue;
				}
				float dot = Mathf.Abs(Quaternion.Dot(q, current));
				if (dot > bestDot) { bestDot = dot; best = q; }
			}
			return best;
		}

		/// <summary>Rifles and SMGs keep a fixed direction (side view); pistols and everything else can face any way.</summary>
		private static bool IsLongGun(FVRPhysicalObject o, Bounds b)
		{
			FVRObject fo = o != null ? o.ObjectWrapper : null;
			bool firearm = o is FVRFireArm || (fo != null && fo.Category == FVRObject.ObjectCategory.Firearm);
			if (!firearm) return false;
			if (fo != null)
			{
				FVRObject.OTagFirearmSize t = fo.TagFirearmSize;
				if (t == FVRObject.OTagFirearmSize.Compact || t == FVRObject.OTagFirearmSize.Carbine || t == FVRObject.OTagFirearmSize.FullSize
					|| t == FVRObject.OTagFirearmSize.Bulky || t == FVRObject.OTagFirearmSize.Oversize) return true;
			}
			return Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 0.40f;
		}

		/// <summary>What the footprint is measured from: the item, or for a stack of rounds the single round.</summary>
		private static Bounds SizeBounds(FVRPhysicalObject o, Bounds full)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || r.ProxyRounds == null || r.ProxyRounds.Count == 0) return full;
			HashSet<GameObject> skip = new HashSet<GameObject>();
			foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds) if (p != null && p.GO != null) skip.Add(p.GO);
			return ComputeLocalBounds(r.transform, skip);
		}

		private static int MagCapacity(FVRPhysicalObject o)
		{
			FVRFireArmMagazine m = o as FVRFireArmMagazine;
			if (m == null) return 0;
			int cap = m.m_capacity;
			if (m.ObjectWrapper != null) cap = Mathf.Max(cap, m.ObjectWrapper.MagazineCapacity);
			return cap;
		}

		/// <summary>
		/// Cells for an item placed with rotation rot: always its size with the thinnest side toward you
		/// (so turning it does not change the footprint), the long side along whichever board axis the item is longer on.
		/// </summary>
		// A size this close (meters) to where the cell count changes keeps the footprint it had (moving parts, a hammer,
		// a slightly different measure after loading do not flip it between 3x1 and 3x2)
		private const float FootprintHold = 0.008f;

		private void Footprint(FVRPhysicalObject o, Bounds sb, Quaternion rot, out int w, out int h, out string src, out float longCm, out float shortCm, out float depth,
			int keepW = 0, int keepH = 0)
		{
			Vector3 sz = sb.size;
			float a = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
			float c = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
			float b = sz.x + sz.y + sz.z - a - c;
			float ex, ey, ez;
			Extents(sb, rot, out ex, out ey, out ez);
			FVRObject ow = o != null ? o.ObjectWrapper : null;
			int cap = MagCapacity(o);
			bool gun = o is FVRFireArm;
			StashBoardPlugin.Sizes.GetFootprint(ow, a, b, c, ex >= ey, cap, gun, _cs, _edge, out w, out h, out src);
			if (keepW > 0 && keepH > 0 && (w != keepW || h != keepH))
			{
				int w0, h0, w1, h1;
				string s0;
				StashBoardPlugin.Sizes.GetFootprint(ow, a - FootprintHold, b - FootprintHold, c, ex >= ey, cap, gun, _cs, _edge, out w0, out h0, out s0);
				StashBoardPlugin.Sizes.GetFootprint(ow, a + FootprintHold, b + FootprintHold, c, ex >= ey, cap, gun, _cs, _edge, out w1, out h1, out s0);
				if (keepW >= Mathf.Min(w0, w1) && keepW <= Mathf.Max(w0, w1) && keepH >= Mathf.Min(h0, h1) && keepH <= Mathf.Max(h0, h1))
				{
					w = keepW;
					h = keepH;
					src += " (kept)";
				}
			}
			if (_ammoSlot) w = h = 1; // the AMMO tab's slot is one cell
			longCm = a * 100f;
			shortCm = b * 100f;
			depth = ez;
		}

		/// <summary>The game's scan of one item, with stand-in spawner IDs for parts that have none (else they are left out).</summary>
		private static bool ScanItem(VaultFile vf, FVRPhysicalObject o)
		{
			SpawnerIdShim.Token tok = SpawnerIdShim.ApplyForObject(o);
			List<FVRFireArmAttachment> nested = RegisterNestedAttachments(o);
			try
			{
				if (!VaultSystem.ScanObjectToVaultFile(vf, o)) return false; // the game's checks (not held, not in a slot, ...)
				List<FVRPhysicalObject> inside = ContentsOf(o);
				if (inside.Count > 0)
				{
					VaultFile full = new VaultFile();
					if (ScanWithContents(full, o, inside))
					{
						vf.Objects.Clear();
						vf.Objects.AddRange(full.Objects);
					}
				}
				bool pickupOn;
				VaultFlags.Clean(vf, out pickupOn); // locked by the board, not by the player
				return true;
			}
			finally
			{
				foreach (FVRFireArmAttachment a in nested)
					try { if (a != null) o.DeRegisterAttachment(a); } catch (Exception) { }
				SpawnerIdShim.Revert(tok);
			}
		}

		private static readonly HashSet<string> _loggedNested = new HashSet<string>();

		/// <summary>
		/// The game's scan takes the gun's own list of attachments. An attachment on a muzzle device (a suppressor on a
		/// muzzle brake, on another suppressor) is listed by that device, not by the gun, so it was left out. Such
		/// attachments are added to the gun's list for the scan (and removed again), when they can be put back on load:
		/// what they sit on is saved, and its mount is one of its own mounts.
		/// </summary>
		private static List<FVRFireArmAttachment> RegisterNestedAttachments(FVRPhysicalObject o)
		{
			List<FVRFireArmAttachment> added = new List<FVRFireArmAttachment>();
			if (o == null) return added;
			try
			{
				List<FVRFireArmAttachment> own = o.Attachments;
				if (own == null) return added;
				HashSet<FVRPhysicalObject> saved = new HashSet<FVRPhysicalObject>();
				saved.Add(o);
				foreach (FVRFireArmAttachment a in own) if (a != null) saved.Add(a);
				List<FVRFireArmAttachment> left = new List<FVRFireArmAttachment>();
				foreach (FVRFireArmAttachment a in o.GetComponentsInChildren<FVRFireArmAttachment>(true))
					if (a != null && a != o && a.curMount != null && a.ObjectWrapper != null && !own.Contains(a)) left.Add(a);
				// several passes: a suppressor on a suppressor on a muzzle brake needs the middle one first
				for (int pass = 0; pass < 6 && left.Count > 0; pass++)
				{
					bool any = false;
					for (int i = left.Count - 1; i >= 0; i--)
					{
						FVRFireArmAttachment a = left[i];
						FVRPhysicalObject on = a.curMount.MyObject;
						bool parentSaved = on != null && saved.Contains(on);
						bool mountKnown = on != null && on.AttachmentMounts != null && on.AttachmentMounts.Contains(a.curMount);
						if (!parentSaved || !mountKnown) continue;
						o.RegisterAttachment(a);
						added.Add(a);
						saved.Add(a);
						left.RemoveAt(i);
						any = true;
						string key = (o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name) + "/" + a.ObjectWrapper.ItemID;
						if (_loggedNested.Add(key))
							StashBoardPlugin.Detail("Attachment " + a.ObjectWrapper.ItemID + " on " + (on.ObjectWrapper != null ? on.ObjectWrapper.ItemID : on.name) + " is saved with " + o.name + ".");
					}
					if (!any) break;
				}
				foreach (FVRFireArmAttachment a in left)
				{
					FVRPhysicalObject on = a.curMount.MyObject;
					string key = (o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name) + "/" + a.ObjectWrapper.ItemID;
					if (_loggedNested.Add(key))
						StashBoardPlugin.Detail("Attachment " + a.ObjectWrapper.ItemID + " on " + (on != null ? on.name : "?") + " cannot be saved (what it sits on is "
							+ (on == null ? "unknown" : on.AttachmentMounts != null && on.AttachmentMounts.Contains(a.curMount) ? "not saved" : "not its mount's owner") + ").");
				}
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Nested attachments of " + o.name + ": " + ex.Message);
			}
			return added;
		}

		private static string CheckStorable(FVRPhysicalObject o)
		{
			if (o == null) return "Nothing held";
			if (o.ObjectWrapper == null) return "Cannot store (no item data)";
			if (o.RootRigidbody == null) return "Cannot store (no rigidbody)";
			if (!o.GetIsSaveLoadable()) return "Cannot store (not saveable)";
			if (!IM.HasSpawnedID(o.ObjectWrapper.SpawnedFromId) && !SpawnerIdShim.CanFix(o.ObjectWrapper)) return "Cannot store (no spawner ID)";
			return null; // a filled bag is stored with what is in it (the game's scan takes the contents along)
		}

		/// <summary>What is in an item's slots (a bag's or rig's contents, also inside bags in it).</summary>
		private static List<FVRPhysicalObject> ContentsOf(FVRPhysicalObject o)
		{
			return SpawnerIdShim.SlotContents(o);
		}

		private static System.Reflection.MethodInfo _writeVault;
		private static bool _writeVaultLooked;

		/// <summary>
		/// A bag with what is in its slots, as one vault file (the game's own writer, as for scene saves: the contents are
		/// put back into their slots when spawned). The game's single-item scan leaves slot contents out.
		/// </summary>
		private static bool ScanWithContents(VaultFile vf, FVRPhysicalObject o, List<FVRPhysicalObject> contents)
		{
			if (!_writeVaultLooked)
			{
				_writeVaultLooked = true;
				_writeVault = typeof(VaultSystem).GetMethod("WriteToVaultFileObject", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
				if (_writeVault == null) StashBoardPlugin.Log.LogWarning("Bags: the game's vault writer was not found; bags are stored without their contents.");
			}
			if (_writeVault == null) return false;
			List<FVRPhysicalObject> list = new List<FVRPhysicalObject> { o };
			foreach (FVRPhysicalObject c in contents)
				if (c != null && c.ObjectWrapper != null && c.RootRigidbody != null && !c.IsHeld && !list.Contains(c)) list.Add(c);
			if (list.Count < 2) return false;
			try
			{
				_writeVault.Invoke(null, new object[] { list, vf, true, false, false, o.transform });
				return vf.Objects != null && vf.Objects.Count >= 1;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Bags: could not write " + o.name + " with its contents: " + ex.Message);
				return false;
			}
		}

		/// <summary>Remove a shown item and what is in its slots (not what a hand holds).</summary>
		private static void DestroyShown(FVRPhysicalObject o)
		{
			if (o == null) return;
			foreach (FVRPhysicalObject c in ContentsOf(o))
				if (c != null && !c.IsHeld && !c.transform.IsChildOf(o.transform)) Destroy(c.gameObject);
			Destroy(o.gameObject);
		}

		// ---------- pages ----------

		private void ChangePage(int delta)
		{
			int next = Mathf.Clamp(_pageIndex + delta, 0, Group.Pages.Count - 1);
			if (next == _pageIndex) return;
			HidePage();
			ShowPage(next);
		}

		private void AddPage()
		{
			Group.Pages.Add(new StashPage());
			SaveSoon();
			HidePage();
			ShowPage(Group.Pages.Count - 1);
			FixOthers(); // their page count
		}

		/// <summary>
		/// Deletes the current page. Normally only an empty page (and never the last one).
		/// In trash mode also a page with items, after asking; on the last page only its items are deleted.
		/// </summary>
		private void DeletePage()
		{
			int n = Page.Entries.Count;
			bool last = Group.Pages.Count <= 1;
			if (n == 0)
			{
				if (last) { Flash(L("The last page cannot be deleted", "最後の1ページは削除できません")); return; }
				int idx = _pageIndex;
				HidePage();
				Group.Pages.RemoveAt(idx);
				SaveSoon();
				ShowPage(Mathf.Min(idx, Group.Pages.Count - 1));
				FixOthers();
				Flash(L("Page deleted", "ページを削除しました"));
				return;
			}
			if (!_trashMode) { Flash(L("Page not empty (TRASH MODE deletes it with its items)", "ページが空ではありません（TRASH MODE ならアイテムごと削除できます）")); return; }
			int page = _pageIndex;
			string body = last
				? L("Delete the " + n + " item(s) on this page?\n(only page: the page stays)", "このページのアイテム " + n + " 個を削除しますか？\n（最後の1ページなので、ページは残ります）")
				: L("Delete page " + (page + 1) + " and its " + n + " item(s)?", (page + 1) + " ページ目と、そのアイテム " + n + " 個を削除しますか？");
			OpenConfirm("DELETE", body + L("\nThe items go to DELETED (side panel).", "\nアイテムは DELETED（横のパネル）に残ります。"), "DELETE", () => DeletePageWithItems(page, last));
		}

		private void DeletePageWithItems(int page, bool keepPage)
		{
			if (page != _pageIndex) return;
			int n = Page.Entries.Count;
			List<DeletedItem> gone = new List<DeletedItem>();
			foreach (Board b in All)
				if (b != null && b != this && !b._closing && b._pageRef == Page) b.LetGoAll(); // what other boards show of it
			foreach (Displayed d in new List<Displayed>(_displayed.Values)) ReadBeforeDelete(d);
			foreach (StashEntry e in Page.Entries) Remember(e, DeletedBy.Page, gone);
			bool kept = AddDeleted(gone);
			DiscardShownItems();
			if (keepPage) Page.Entries.Clear();
			else Group.Pages.RemoveAt(page);
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + (keepPage ? "" : "page " + (page + 1) + " of " + Group.Name + " with ") + n + " item(s).");
			ShowPage(Mathf.Min(page, Group.Pages.Count - 1));
			FixOthers();
			Flash(L(n + " item(s) deleted", n + " 個のアイテムを削除しました") + KeptNote(kept));
		}

		/// <summary>Remove the shown items without saving them back (they are being deleted).</summary>
		private void DiscardShownItems()
		{
			_loadToken++;
			_loading = false;
			foreach (Displayed d in new List<Displayed>(_displayed.Values))
			{
				if (d.Obj == null) continue;
				ReleaseHandsFrom(d.Obj);
				_lockedByUs.Remove(d.Obj);
				DestroyShown(d.Obj);
			}
			_displayed.Clear();
			_displayedByObj.Clear();
			ClearSlots();
		}

		/// <summary>Trash mode: delete one stored item (its data and the shown copy).</summary>
		private void DeleteEntry(StashEntry e)
		{
			if (e == null || !Page.Entries.Contains(e)) return;
			Board other = HolderElsewhere(e);
			Displayed d;
			if (other != null)
			{
				if (other._displayed.TryGetValue(e.Id, out d) && InHand(d)) return; // taken from there at this moment
				other.LetGo(e); // read back and removed there
				other.RemoveSlot(e);
			}
			if (_displayed.TryGetValue(e.Id, out d)) ReadBeforeDelete(d);
			List<DeletedItem> gone = new List<DeletedItem>();
			Remember(e, DeletedBy.TrashMode, gone);
			bool kept = AddDeleted(gone);
			if (d != null)
			{
				_displayed.Remove(e.Id);
				if (d.Obj != null)
				{
					_displayedByObj.Remove(d.Obj);
					UnregisterParts(d.Obj);
					RemoveItemPointables(d);
					ReleaseHandsFrom(d.Obj);
					DestroyShown(d.Obj);
				}
			}
			_missingParts.Remove(e.Id);
			Page.Entries.Remove(e);
			RemoveSlot(e);
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + e.DisplayName + " (" + e.ItemID + ") from " + Group.Name + " page " + (_pageIndex + 1) + ".");
			Flash(L("Deleted " + NameOf(e), NameOf(e) + " を削除しました") + KeptNote(kept));
		}

		// ---------- page sets (drop-down list) ----------

		private void ToggleDropdown()
		{
			if (_dropdownOpen && _ddAnchor == _groupButton) CloseDropdown();
			else
			{
				_ddPage = _groupIndex / SetRowsVisible; // open on the page with the shown set
				OpenDropdownFor(_groupButton, _groupIndex, SelectGroup);
			}
		}

		private void OpenDropdownFor(BoardButton anchor, int selected, Action<int> pick)
		{
			_ddAnchor = anchor;
			_ddSelected = selected;
			_ddPick = pick;
			_ddNames = _ddNotes = null;
			_ddWidth = 0f;
			OpenDropdown();
		}

		// another list than the sets: its names, what stands right of them, and how wide it is at least
		private List<string> _ddNames, _ddNotes;
		private float _ddWidth;

		/// <summary>A list of something else than the sets, opened the same way.</summary>
		private void OpenListFor(BoardButton anchor, float width, List<string> names, List<string> notes, int selected, Action<int> pick)
		{
			_ddAnchor = anchor;
			_ddSelected = selected;
			_ddPick = pick;
			_ddNames = names;
			_ddNotes = notes;
			_ddWidth = width;
			_ddPage = Mathf.Max(0, selected) / SetRowsVisible;
			OpenDropdown();
		}

		/// <summary>
		/// List of page sets (or of something else: OpenListFor) under the selector: 7 at a time. With more, a column on the right: up / down triangles change the page,
		/// the bar between shows where you are, and "1 - 7 of 9" under the list.
		/// </summary>
		private void OpenDropdown()
		{
			CloseDropdown();
			_dropdownOpen = true;
			_dropdownRoot = new GameObject("PageSetList");
			_dropdownRoot.transform.SetParent(transform, false);
			float u = _ui;
			int n = _ddNames != null ? _ddNames.Count : Data.Groups.Count;
			int pages = Mathf.Max(1, (n + SetRowsVisible - 1) / SetRowsVisible);
			_ddPage = Mathf.Clamp(_ddPage, 0, pages - 1);
			bool paged = n > SetRowsVisible;
			int rows = paged ? SetRowsVisible : n;
			float rh = 0.05f * u, gap = 0.004f * u, pad = 0.008f * u, sc = 0.05f * u, footH = paged ? 0.034f * u : 0f;
			BoardButton anchor = _ddAnchor ?? _groupButton;
			Action<int> pick = _ddPick ?? SelectGroup;
			float W = Mathf.Max(anchor.Size.x, _ddWidth);
			float gx = anchor.LocalPos.x + (anchor.Size.x - W) / 2f; // a wider list reaches out to the left
			float nameW = paged ? W - sc - gap * 2f : W;
			float nameX = gx - W / 2f + nameW / 2f;
			float colX = gx + W / 2f - sc / 2f;
			float top = anchor.LocalPos.y - anchor.Size.y / 2f - 0.006f * u; // top of the first row
			float listH = rows * rh + (rows - 1) * gap + footH + pad * 2f;
			top = Mathf.Max(top, _panelBot + 0.004f * u + listH - pad); // not below the panel
			{
				// backing panel with an accent line on top
				MakeMeshObject("ListBack", _dropdownRoot.transform, new Vector3(gx, top + pad - listH / 2f, -0.028f), ListBackMesh(W + pad * 2f, listH), _matDlgInset);
			}
			int first = _ddPage * SetRowsVisible;
			float y = top - rh / 2f;
			for (int k = 0; k < rows; k++)
			{
				int i = first + k;
				if (i >= n) break;
				int gi = i;
				float ry = y - k * (rh + gap);
				BoardButton b = AddButton(_ddNames != null ? _ddNames[i] : Data.Groups[i].Name, new Vector3(nameX, ry, -0.03f), new Vector2(nameW, rh), () => pick(gi), 1, _dropdownRoot.transform);
				b.Lit = i == (anchor == _groupButton ? _groupIndex : _ddSelected);
				// the name on the left, how much the set holds on the right
				string note;
				if (_ddNames != null) note = _ddNotes[i];
				else
				{
					StashGroup sg = Data.Groups[i];
					int sp = sg.Pages != null ? sg.Pages.Count : 0, si = 0;
					if (sg.Pages != null) foreach (StashPage spg in sg.Pages) if (spg != null && spg.Entries != null) si += spg.Entries.Count;
					note = L(sp + (sp == 1 ? " page   " : " pages   ") + si + (si == 1 ? " item" : " items"), sp + " ページ   " + si + " 個");
				}
				if (b.Label != null)
				{
					b.Label.anchor = TextAnchor.MiddleLeft;
					b.Label.transform.localPosition = new Vector3(nameX - nameW / 2f + 0.014f * u, ry, -0.032f);
					FitTextSize(b.Label, nameW * (_ddNames != null ? 0.72f : 0.56f));
				}
				TextMesh cnt = MakeText("SetCount", new Vector3(nameX + nameW / 2f - 0.014f * u, ry, -0.032f), 0.0021f * u, TextAnchor.MiddleRight);
				cnt.text = note;
				cnt.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat; // drawn on top, like the list's names
				cnt.color = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.9f);
				ToParent(cnt.gameObject, _dropdownRoot.transform);
			}
			if (paged) BuildDropdownPager(top, rows, rh, gap, footH, sc, colX, nameX, nameW, first, n, pages);
			// in front of the items under it (thick ones reach far out, on the board and on the side panel's small page)
			float front = FrontOfItemsIn(gx - W / 2f - pad, gx + W / 2f + pad, top + pad - listH, top + pad);
			float dz = Mathf.Min(0f, front + 0.028f - 0.012f / Mathf.Max(0.01f, _scale));
			if (dz < 0f)
			{
				_dropdownRoot.transform.localPosition = new Vector3(0f, 0f, dz);
				foreach (BoardButton b in _buttons) if (b.Layer == 1) b.LocalPos += new Vector3(0f, 0f, dz);
			}
		}

		/// <summary>
		/// The side toward you (board local z, 0 = the board's face) of the items whose cards lie in the given area (board local),
		/// on this board and on its side panel's small page.
		/// </summary>
		private float FrontOfItemsIn(float x0, float x1, float y0, float y1)
		{
			float front = 0f;
			foreach (Displayed d in _displayed.Values)
			{
				if (d == null || d.Obj == null || d.Entry == null) continue;
				Vector2 c = FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
				float hw = d.Entry.W * _cs / 2f, hh = d.Entry.H * _cs / 2f;
				if (c.x + hw < x0 || c.x - hw > x1 || c.y + hh < y0 || c.y - hh > y1) continue;
				front = Mathf.Min(front, d.FrontZ);
			}
			Board m = _miniBoard;
			if (m != null && !m._closing)
			{
				foreach (Displayed d in m._displayed.Values)
				{
					if (d == null || d.Obj == null || d.Entry == null) continue;
					Vector2 c = m.FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
					float hw = d.Entry.W * m._cs / 2f, hh = d.Entry.H * m._cs / 2f;
					Vector3 a = transform.InverseTransformPoint(m.transform.TransformPoint(new Vector3(c.x - hw, c.y - hh, d.FrontZ)));
					Vector3 b = transform.InverseTransformPoint(m.transform.TransformPoint(new Vector3(c.x + hw, c.y + hh, d.FrontZ)));
					if (Mathf.Max(a.x, b.x) < x0 || Mathf.Min(a.x, b.x) > x1 || Mathf.Max(a.y, b.y) < y0 || Mathf.Min(a.y, b.y) > y1) continue;
					front = Mathf.Min(front, a.z);
				}
			}
			return front;
		}

		/// <summary>The page column of a long set list: up, bar, down, and "1 - 7 of 9" under the list.</summary>
		private void BuildDropdownPager(float top, int rows, float rh, float gap, float footH, float sc, float colX, float nameX, float nameW, int first, int n, int pages)
		{
			float u = _ui;
			// page column: up, bar, down
			EnsureListArrows();
			float upY = top - rh / 2f;
			float downY = top - rows * rh - (rows - 1) * gap - footH + rh / 2f;
			bool canUp = _ddPage > 0, canDown = _ddPage < pages - 1;
			BoardButton bu = AddButton("", new Vector3(colX, upY, -0.03f), new Vector2(sc, rh), () => { if (_ddPage > 0) { _ddPage--; OpenDropdown(); } }, 1, _dropdownRoot.transform);
			AttachIcon(bu, canUp ? _ddUp : _ddUpDim);
			if (!canUp) bu.HoverMat = bu.Normal;
			BoardButton bd = AddButton("", new Vector3(colX, downY, -0.03f), new Vector2(sc, rh), () => { if (_ddPage < pages - 1) { _ddPage++; OpenDropdown(); } }, 1, _dropdownRoot.transform);
			AttachIcon(bd, canDown ? _ddDown : _ddDownDim);
			if (!canDown) bd.HoverMat = bd.Normal;
			{
				// bar: track and the part for this page
				float t0 = upY - rh / 2f - gap * 1.5f, t1 = downY + rh / 2f + gap * 1.5f;
				MakeMeshObject("PageBar", _dropdownRoot.transform, new Vector3(colX, 0f, -0.032f), PageBarMesh(t0, t1, _ddPage, pages, n), _matDlgIcon);
			}
			// "1 - 7 of 9" under the list
			float footY = top - rows * rh - (rows - 1) * gap - footH / 2f;
			TextMesh ft = MakeText("ListCount", new Vector3(nameX + nameW / 2f, footY, -0.032f), 0.0022f * u, TextAnchor.MiddleRight);
			ft.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + SetRowsVisible) + " of " + n;
			ft.color = _pal.Muted;
			ToParent(ft.gameObject, _dropdownRoot.transform);
		}

		private void CloseDropdown()
		{
			_dropdownOpen = false;
			_buttons.RemoveAll(b => b.Layer == 1);
			if (_dropdownRoot != null) Destroy(_dropdownRoot);
			_dropdownRoot = null;
		}

		private void SelectGroup(int i)
		{
			CloseDropdown();
			if (i == _groupIndex || i < 0 || i >= Data.Groups.Count) return;
			StashGroup ng = Data.Groups[i];
			if (SetCols(ng) != _cols || SetRows(ng) != _rows || SetScale(ng) != Mathf.RoundToInt(_scale * 100f))
			{
				// This set has its own grid / board size: rebuild the board for it
				HidePage();
				_sizeSel = i;
				Data.CurrentGroup = i;
				SaveSoon();
				Rebuild(false, i, ng.LastPage);
				return;
			}
			HidePage(true);
			_groupIndex = i;
			_sizeSel = i;
			Data.CurrentGroup = i;
			LoadTableSettings();
			BuildTable(); // this set's table
			ShowPage(Group.LastPage);
			StartPreload();
			SaveSoon();
			Flash(Group.Name);
		}

		/// <summary>New empty page set (from OPTIONS, page sets tab).</summary>
		private int AddGroup()
		{
			int n = Data.Groups.Count + 1;
			while (Data.Groups.Exists(g => g.Name == "Set" + n)) n++;
			StashGroup ng = StashGroup.New("Set" + n);
			ng.Pages.Add(new StashPage());
			Data.Groups.Add(ng);
			SaveSoon();
			return Data.Groups.Count - 1;
		}

		// ---------- trash ----------

		private void ToggleTrashMode()
		{
			_trashMode = !_trashMode;
			if (_trashButton != null) _trashButton.Lit = _trashMode;
			if (_trashFx != null) _trashFx.SetActive(_trashMode);
			if (_matFrame != null) _matFrame.color = _trashMode ? new Color(0.50f, 0.13f, 0.11f) : _pal.Frame;
			Flash(_trashMode ? L("TRASH MODE: trigger on an item deletes it" + (PointerAlways ? "" : " (point with B / Y held, or reach it)"), "TRASH MODE：アイテムにトリガーで削除" + (PointerAlways ? "" : "（B / Y で指すか、手を寄せる）")) : L("Trash mode off", "TRASH MODE 解除"));
		}

		/// <summary>CLEAR TABLE: the first press asks (the button turns red for a few seconds), the second deletes.</summary>
		private void PressClearTable()
		{
			if (_table == null)
			{
				Flash(L("This set has no table", "このセットにはテーブルがありません"));
				return;
			}
			if (Time.unscaledTime > _clearTableAskUntil)
			{
				_clearTableAskUntil = Time.unscaledTime + 3f;
				SetClearTableAsk(true);
				Flash(L("Press CLEAR TABLE again to delete what lies on the table", "もう一度 CLEAR TABLE を押すと、テーブルの上の物を削除します"));
				return;
			}
			SetClearTableAsk(false);
			ClearTable();
		}

		private void SetClearTableAsk(bool ask)
		{
			if (!ask) _clearTableAskUntil = -1f;
			if (_clearTableButton == null) return;
			_clearTableButton.Lit = ask;
			if (_clearTableButton.Label != null) _clearTableButton.Label.text = ask ? "PRESS AGAIN" : ClearTableLabel;
		}

		/// <summary>Deletes the loose items lying on this board's table (not the vise's platform, not what sits on it).</summary>
		private void ClearTable()
		{
			ItemsOnTable();
			List<FVRPhysicalObject> objs = new List<FVRPhysicalObject>();
			foreach (Rigidbody rb in _tableRiders)
			{
				FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
				if (o != null && !IsViseThing(o)) objs.Add(o);
			}
			_tableRiders.Clear();
			bool kept = AddDeleted(RememberTable(objs)); // all of them before any goes
			List<string> names = new List<string>();
			foreach (FVRPhysicalObject o in objs)
			{
				if (names.Count < 12) names.Add(o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name);
				DestroyShown(o); // a bag: with what is in it
			}
			int n = objs.Count;
			if (n == 0)
			{
				Flash(L("Nothing on the table", "テーブルの上には何もありません"));
				return;
			}
			StashBoardPlugin.Log.LogInfo("Clear table: deleted " + n + " item(s): " + string.Join(", ", names.ToArray()) + (n > names.Count ? ", ..." : "") + ".");
			Flash(L("Deleted " + n + " item(s) from the table", "テーブルの上の " + n + " 個を削除しました") + KeptNote(kept));
		}

		/// <summary>An item let go over the bin.</summary>
		private void TrashObject(FVRPhysicalObject o)
		{
			string name = o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name;
			List<DeletedItem> gone = new List<DeletedItem>();
			DeletedItem it = RememberLoose(o, DeletedBy.Bin);
			if (it != null) gone.Add(it);
			bool kept = AddDeleted(gone);
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + name + " (dropped on the bin).");
			DestroyShown(o); // a bag: with what is in it
			Flash(L("Deleted " + name, name + " を削除しました") + KeptNote(kept));
		}

		// ---------- windows (options / confirm) ----------

		/// <summary>
		/// Start a window in front of the board: the board behind is darkened and cannot be used
		/// (buttons, pointing, placing, taking items) until the window is closed.
		/// </summary>
		private Transform BeginModal(ModalKind kind, float w, float h, string title, Color titleColor)
		{
			CloseModal();
			CloseDropdown();
			EndAllDrags();
			_modal = kind;
			_modalRoot = new GameObject("Window");
			_modalRoot.transform.SetParent(transform, false);
			float u = _ui;
			// Centered on the whole board; made smaller if the board is smaller than the window (it may reach a little above
			// the board's top, never below its bottom edge, where the table is)
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			float k = Mathf.Min(1f, Mathf.Min((_trayTop - _trayBot + 0.08f * u) / (h + 0.02f * u), (trayR - _trayL) / (w + 0.02f * u)));
			float wcx = (_trayL + trayR) / 2f;
			float wcy = Mathf.Max((_trayTop + _trayBot) / 2f, _trayBot + 0.012f * u + h * k / 2f);
			_modalScale = k;
			_modalRoot.transform.localPosition = new Vector3(wcx, wcy, -0.24f);
			_modalRoot.transform.localScale = Vector3.one * k;
			// Darkened board, also stops the pointer from reaching the items behind
			float right = trayR + 0.08f * u;
			float left = _trayL - 0.08f * u;
			GameObject overlay = MakeQuad("Overlay", Vector3.zero, new Vector2((right - left) / k, (_trayTop - _trayBot + 0.2f * u) / k), _matOverlay);
			overlay.transform.SetParent(_modalRoot.transform, false);
			overlay.transform.localPosition = new Vector3(((left + right) / 2f - wcx) / k, ((_trayTop + _trayBot) / 2f - wcy) / k, 0.004f / k);
			AddPointable(overlay, BoardPointable.PointKind.Surface, null);
			// Window
			GameObject back = new GameObject("WindowBack");
			back.transform.SetParent(_modalRoot.transform, false);
			Mesh m = new Mesh();
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			bool danger = kind == ModalKind.Confirm;
			Color bgTop = danger ? new Color(0.24f, 0.05f, 0.04f, 0.98f) : Color.Lerp(new Color(0.12f, 0.13f, 0.14f, 0.98f), _pal.Button, 0.35f);
			Color bgBot = danger ? new Color(0.11f, 0.02f, 0.02f, 0.98f) : new Color(0.06f, 0.065f, 0.07f, 0.98f);
			Color rim = danger ? new Color(1f, 0.62f, 0.20f, 1f) : Color.Lerp(_pal.Muted, Color.black, 0.25f);
			float wlw = 0.003f * u, band = 0.09f * u;
			AddRoundRect(v, c, t, Vector2.zero, w, h, 0.012f * u, bgTop, bgBot, true, wlw, rim);
			// title band and the accent line under it
			Color bandC = danger ? new Color(0.45f, 0.08f, 0.05f, 0.98f) : new Color(0f, 0f, 0f, 0.35f);
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band, w / 2f - wlw, h / 2f - 0.012f * u, bandC, bandC, bandC, bandC);
			Color acc = danger ? new Color(1f, 0.70f, 0.15f, 1f) : _pal.Accent;
			AddQuad(v, c, t, -w / 2f + wlw, h / 2f - band - 0.0035f * u, w / 2f - wlw, h / 2f - band, acc, acc, acc, acc);
			if (danger)
			{
				// warning sign at the left of the title
				Color warn = new Color(1f, 0.72f, 0.15f, 1f);
				AddArrow(v, c, t, new Vector2(-w / 2f + 0.06f * u, h / 2f - band / 2f), 0.052f * u, 0.046f * u, 0, warn);
			}
			ApplyMesh(m, v, c, t);
			back.AddComponent<MeshFilter>().sharedMesh = m;
			MeshRenderer r = back.AddComponent<MeshRenderer>();
			r.sharedMaterial = _matDialog;
			r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			r.receiveShadows = false;
			TextMesh tt = DialogText("Title", new Vector3(0f, h / 2f - 0.045f * u, -0.002f), 0.0045f * u, TextAnchor.MiddleCenter);
			tt.text = title;
			tt.fontStyle = FontStyle.Bold;
			tt.color = titleColor;
			if (danger)
			{
				TextMesh ex = DialogText("WarnMark", new Vector3(-w / 2f + 0.06f * u, h / 2f - 0.09f * u / 2f - 0.004f * u, -0.003f), 0.0034f * u, TextAnchor.MiddleCenter);
				ex.text = "!";
				ex.fontStyle = FontStyle.Bold;
				ex.color = new Color(0.20f, 0.05f, 0.02f, 1f);
			}
			SetItemsLocked(true);
			return _modalRoot.transform;
		}

		private TextMesh DialogText(string name, Vector3 pos, float size, TextAnchor anchor)
		{
			TextMesh tm = MakeText(name, Vector3.zero, size, anchor);
			tm.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			tm.transform.SetParent(_modalRoot.transform, false);
			tm.transform.localPosition = pos;
			return tm;
		}

		private BoardButton DialogButton(string label, Vector3 pos, Vector2 size, Action onPress, bool danger)
		{
			// pos / size are in the window's own units; the window may be moved and made smaller
			float k = _modalScale;
			Vector3 world = _modalRoot.transform.localPosition + pos * k;
			size *= k;
			BoardButton b = AddButton(label, world, size, onPress, 2, _modalRoot.transform);
			b.Label.characterSize = size.y * 0.062f; // text size follows the button height
			if (danger) { b.Normal = _matDlgDanger; b.Renderer.sharedMaterial = _matDlgDanger; }
			return b;
		}

		private void CloseModal()
		{
			_buttons.RemoveAll(b => b.Layer == 2);
			if (_modalRoot != null) Destroy(_modalRoot);
			_modalRoot = null;
			_optColsText = _optRowsText = _optScaleText = _optMsg = null;
			_helpPinned = null;
			_helpPlate = null;
			_helpAt.Clear();
			_optAtOnce = _optAround = _optAroundThose = _optKept = _optIconFrom = null;
			_presetButtons = null;
			if (_modal != ModalKind.None) SetItemsLocked(false);
			_modal = ModalKind.None;
		}

		/// <summary>"Are you sure?" window. Nothing else on the board works until one of its buttons is pressed.</summary>
		private void OpenConfirm(string title, string body, string okLabel, Action onOk)
		{
			OpenConfirm(title, body, okLabel, onOk, null);
		}

		private void OpenConfirm(string title, string body, string okLabel, Action onOk, Action onCancel)
		{
			float u = _ui;
			float w = 0.72f * u, h = 0.40f * u;
			BeginModal(ModalKind.Confirm, w, h, title, new Color(1f, 0.55f, 0.45f, 1f));
			TextMesh bt = DialogText("Body", new Vector3(0f, 0.02f * u, -0.002f), 0.0032f * u, TextAnchor.MiddleCenter);
			bt.alignment = TextAlignment.Center;
			bt.text = body;
			Vector2 bs = new Vector2(0.22f * u, 0.065f * u);
			DialogButton(okLabel, new Vector3(-0.14f * u, -h / 2f + 0.065f * u, -0.003f), bs, () => { CloseModal(); onOk(); }, true);
			DialogButton("CANCEL", new Vector3(0.14f * u, -h / 2f + 0.065f * u, -0.003f), bs, () => { CloseModal(); if (onCancel != null) onCancel(); }, false);
		}

		// Options window layout (UI units): big enough to read, nothing overlapping
		private const float OptW = 0.96f, OptH = 1.0f, OptRowH = 0.075f, OptBtnH = 0.065f;
		private const int SetRowsVisible = 7;

		/// <summary>Gear button: options for the shown set.</summary>
		private void OpenOptionsFresh()
		{
			_optDdOpen = false;
			_sizeSel = _groupIndex;
			_setSel = _groupIndex;
			_setPage = _setSel / SetRowsVisible;
			OpenOptions();
		}

		private void OpenOptions()
		{
			if (_modal != ModalKind.None && _modal != ModalKind.Options) return;
			_kbOpen = false;
			if (_sizeSel < 0 || _sizeSel >= Data.Groups.Count) _sizeSel = _groupIndex;
			LoadSizeEdit();
			ShowOptions(_optTab);
		}

		private void LoadSizeEdit()
		{
			StashGroup g = Data.Groups[_sizeSel];
			_optCols = SetCols(g);
			_optRows = SetRows(g);
			_optScale = SetScale(g);
		}

		/// <summary>
		/// OPTIONS: SET OPTIONS (tabs SIZE / TABLE / AMMO, each for the set chosen in its set list), UNIVERSAL OPTIONS (tabs
		/// POINTER / VISE, the same for all sets), MANAGE SETS (add / rename / order / delete) and PERFORMANCE.
		/// tab: 0 size, 2 table, 3 ammo (SET OPTIONS), 6 pointer, 5 vise (UNIVERSAL OPTIONS), 1 manage sets, 4 performance.
		/// </summary>
		private void ShowOptions(int tab)
		{
			_optTab = tab;
			bool uni = IsUniTab(tab);
			if (tab != 1 && tab != PerfTab && !uni) _setTab = tab;
			if (uni) _uniTab = tab;
			float u = _ui;
			float w = OptW * u, h = OptH * u;
			BeginModal(ModalKind.Options, w, h, "OPTIONS", Color.white);
			float top = h / 2f;
			Vector2 t1 = new Vector2(0.215f * u, OptBtnH * u);
			const float tx = 0.228f;
			BoardButton bs = DialogButton("SET OPTIONS", new Vector3(-1.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(_setTab == 1 || _setTab == PerfTab || IsUniTab(_setTab) ? 0 : _setTab); }, false);
			bs.Lit = tab != 1 && tab != PerfTab && !uni;
			BoardButton bv = DialogButton("UNIVERSAL OPTIONS", new Vector3(-0.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(IsUniTab(_uniTab) ? _uniTab : PointerTab); }, false);
			bv.Lit = uni;
			BoardButton bp = DialogButton("MANAGE SETS", new Vector3(0.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(1); }, false);
			bp.Lit = tab == 1;
			BoardButton bf = DialogButton("PERFORMANCE", new Vector3(1.5f * tx * u, top - 0.135f * u, -0.003f), t1, () => { _kbOpen = false; _optDdOpen = false; ShowOptions(PerfTab); }, false);
			bf.Lit = tab == PerfTab;
			foreach (BoardButton fb in new[] { bs, bv, bp, bf }) FitButtonLabel(fb, t1.x * _modalScale * 0.86f);
			bool kb = tab == 1 && _kbOpen;
			float insetTop = top - 0.185f * u, insetBot = -h / 2f + 0.105f * u;
			if (tab == 1 && !kb) DialogInset(w / 4f + 0.01f * u, (insetTop + insetBot) / 2f, w / 2f - 0.045f * u, insetTop - insetBot); // actions (the list has its own panel)
			else DialogInset(0f, (insetTop + insetBot) / 2f, w - 0.05f * u, insetTop - insetBot);
			_optMsg = DialogText("Message", new Vector3(0f, -h / 2f + 0.15f * u, -0.002f), 0.0028f * u, TextAnchor.MiddleCenter);
			_optMsg.alignment = TextAlignment.Center;
			_optMsg.color = new Color(0.85f, 0.88f, 0.92f, 1f);
			_helpAt.Clear();
			_helpPlate = null; // went with the old window
			int helpTab = tab * 10 + (tab == PerfTab ? _perfSub : 0);
			if (helpTab != _helpTab) _helpPinned = null; // a pressed (?) stays while its tab is shown
			_helpTab = helpTab;
			if (!kb) DialogButton("CLOSE", new Vector3(0f, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), CloseModal, false);
			if (tab == 1)
			{
				if (kb) BuildKeyboard(w, top, h);
				else BuildSetsTab(w, top);
				return;
			}
			if (tab == PerfTab)
			{
				BuildPerfTab(w, top);
				return;
			}
			// second level: SIZE / TABLE / AMMO, or POINTER / VISE
			string[] subNames = uni ? new[] { "POINTER", "VISE", "LANGUAGE" } : new[] { "SIZE", "TABLE", "AMMO" };
			int[] subIds = uni ? new[] { PointerTab, ViseTab, LangTab } : new[] { 0, 2, 3 };
			Vector2 t2 = new Vector2(0.20f * u, 0.055f * u);
			for (int k = 0; k < subNames.Length; k++)
			{
				int id = subIds[k];
				BoardButton sb = DialogButton(subNames[k], new Vector3((k - (subNames.Length - 1) / 2f) * 0.215f * u, top - 0.235f * u, -0.003f), t2, () => { _optDdOpen = false; ShowOptions(id); }, false);
				sb.Lit = tab == id;
			}
			{
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				Color line = new Color(1f, 1f, 1f, 0.10f);
				float lw = w / 2f - 0.06f * u;
				AddQuad(v, c, t, -lw, -0.0012f * u, lw, 0.0012f * u, line, line, line, line);
				Mesh m = new Mesh();
				ApplyMesh(m, v, c, t);
				MakeMeshObject("SubTabLine", _modalRoot.transform, new Vector3(0f, top - 0.282f * u, -0.0015f), m, _matDlgIcon);
			}
			if (tab == PointerTab)
			{
				BuildPointerTab(w, top - 0.335f * u);
				return;
			}
			if (tab == ViseTab)
			{
				BuildViseTab(w, top - 0.335f * u);
				return;
			}
			if (tab == LangTab)
			{
				BuildLangTab(w, top - 0.335f * u);
				return;
			}
			// which set: the same list as the board's set selector
			float lx = -w / 2f + 0.06f * u;
			float ySel = top - 0.335f * u;
			if (_sizeSel < 0 || _sizeSel >= Data.Groups.Count) _sizeSel = _groupIndex;
			TextMesh sl = DialogText("SetLabel", new Vector3(lx, ySel, -0.002f), 0.0034f * u, TextAnchor.MiddleLeft);
			sl.text = "Set";
			HelpDot(HelpX * u, ySel, "Set");
			float sx0 = (OptMinusX - 0.0425f) * u, sx1 = (OptResetX + 0.0325f) * u;
			DialogSetSelector(sx0, sx1, ySel);
			if (_optDdOpen)
			{
				_optDdPage = Mathf.Clamp(_optDdPage, 0, Mathf.Max(0, (Data.Groups.Count - 1) / SetRowsVisible));
				DialogSetList((sx0 + sx1) / 2f, ySel - OptBtnH * u / 2f - 0.008f * u, sx1 - sx0 - 0.016f * u, _sizeSel, _groupIndex, _optDdPage,
					gi => { _sizeSel = gi; _optDdOpen = false; LoadSizeEdit(); ShowOptions(_optTab); },
					p => { _optDdPage = p; ShowOptions(_optTab); });
				_optMsg.text = "";
				return;
			}
			float y0 = ySel - OptRowH * u * 1.3f;
			if (tab == 0) BuildSizeTab(w, y0);
			else if (tab == 2) BuildTableTab(w, y0);
			else BuildAmmoTab(w, y0);
		}

		private static readonly Color ShownSetColor = new Color(0.55f, 0.95f, 0.60f, 1f);

		// ---------- options: performance ----------

		private const int PerfTab = 4;

		/// <summary>Shrinks a button's text if it is wider than maxW (board units).</summary>
		private void FitButtonLabel(BoardButton b, float maxW)
		{
			if (b != null) FitTextSize(b.Label, maxW);
		}

		/// <summary>Shrinks a text if it is wider than maxW (board units).</summary>
		private void FitTextSize(TextMesh tm, float maxW)
		{
			if (tm == null) return;
			float ink = InkWidth(tm, tm.text);
			if (ink <= 0f) return;
			float wNow = ink * tm.characterSize * TextUnit();
			if (wNow > maxW) tm.characterSize *= maxW / wNow;
		}

		// ---------- rows under a setting that is OFF: dim, and their buttons cannot be pressed (their (?) still works) ----------

		private int _dimBtn0, _dimChild0;

		/// <summary>Rows made from here on may be dimmed by EndRows.</summary>
		private void BeginRows()
		{
			_dimBtn0 = _buttons.Count;
			_dimChild0 = _modalRoot != null ? _modalRoot.transform.childCount : 0;
		}

		private void EndRows(bool dim)
		{
			if (!dim || _modalRoot == null) return;
			HashSet<TextMesh> keep = new HashSet<TextMesh>();
			for (int i = _dimBtn0; i < _buttons.Count; i++)
			{
				BoardButton b = _buttons[i];
				if (b.Help != null) { if (b.Label != null) keep.Add(b.Label); continue; } // a (?)
				b.Disabled = true;
				b.Lit = false;
				if (_matDlgButtonOff != null && b.Renderer != null)
				{
					// dark and see-through, no lighting up when pointed at
					b.Normal = b.HoverMat = b.LitMat = _matDlgButtonOff;
					b.Renderer.sharedMaterial = _matDlgButtonOff;
				}
			}
			Transform r = _modalRoot.transform;
			for (int i = _dimChild0; i < r.childCount; i++)
			{
				TextMesh tm = r.GetChild(i).GetComponent<TextMesh>(); // row names, values and button labels (made beside their buttons)
				if (tm != null && !keep.Contains(tm)) tm.color = new Color(0.36f, 0.37f, 0.40f, tm.color.a * 0.75f);
			}
		}

		/// <summary>A setting's name: shrunk if it would reach its (?) at helpX.</summary>
		private TextMesh RowLabel(string label, float lx, float y, float helpX, string helpKey = null)
		{
			float u = _ui;
			TextMesh l = DialogText("Opt_" + label, new Vector3(lx, y, -0.002f), 0.0034f * u, TextAnchor.MiddleLeft);
			l.text = label;
			FitTextSize(l, helpX - OptBtnH * u * 0.31f - 0.012f * u - lx);
			HelpDot(helpX, y, helpKey ?? label); // its (?) text: RowHelp[helpKey], else RowHelp[label]
			return l;
		}

		private void ToggleRow(string label, float lx, float y, bool on, Action toggle)
		{
			float u = _ui;
			RowLabel(label, lx, y, HelpX * u);
			BoardButton b = DialogButton(on ? "ON" : "OFF", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), toggle, false);
			b.Lit = on;
		}

		/// <summary>PERFORMANCE (for all sets): LOADING, PRELOAD, MEMORY, ICONS and DEBUG, one settings-file section each.</summary>
		private int _perfSub; // 0 LOADING, 1 PRELOAD, 2 MEMORY, 3 ICONS, 4 DEBUG
		private TextMesh _optAtOnce, _optAround, _optAroundThose, _optKept, _optIconFrom;

		private void BuildPerfTab(float w, float top)
		{
			float u = _ui;
			string[] subNames = { "LOADING", "PRELOAD", "MEMORY", "ICONS", "DEBUG" };
			if (_perfSub < 0 || _perfSub >= subNames.Length) _perfSub = 0;
			Vector2 t2 = new Vector2(0.17f * u, 0.055f * u);
			for (int k = 0; k < subNames.Length; k++)
			{
				int id = k;
				BoardButton sb = DialogButton(subNames[k], new Vector3((k - (subNames.Length - 1) / 2f) * 0.178f * u, top - 0.235f * u, -0.003f), t2, () => { _perfSub = id; ShowOptions(PerfTab); }, false);
				sb.Lit = _perfSub == id;
				FitButtonLabel(sb, t2.x * 0.9f);
			}
			{
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				Color line = new Color(1f, 1f, 1f, 0.10f);
				float lw = w / 2f - 0.06f * u;
				AddQuad(v, c, t, -lw, -0.0012f * u, lw, 0.0012f * u, line, line, line, line);
				Mesh m = new Mesh();
				ApplyMesh(m, v, c, t);
				MakeMeshObject("SubTabLine", _modalRoot.transform, new Vector3(0f, top - 0.282f * u, -0.0015f), m, _matDlgIcon);
			}
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top - 0.335f * u;
			float step = OptRowH * u * 1.15f;
			if (_perfSub == 0)
			{
				OptionRow("Items at once", lx, y, pm, out _optAtOnce, () => SetItemsAtOnce(StashBoardPlugin.ItemsAtOnce.Value - 1),
					() => SetItemsAtOnce(StashBoardPlugin.ItemsAtOnce.Value + 1), () => SetItemsAtOnce(8));
			}
			else if (_perfSub == 1)
			{
				ToggleRow("Preload", lx, y, StashBoardPlugin.Preload.Value, () =>
				{
					StashBoardPlugin.Preload.Value = !StashBoardPlugin.Preload.Value;
					StartPreload(); // starts, or stops it
					ShowOptions(PerfTab);
				});
				y -= step;
				bool pre = StashBoardPlugin.Preload.Value;
				BeginRows();
				OptionRow("Pages around", lx, y, pm, out _optAround, () => SetPagesAround(StashBoardPlugin.PagesAround.Value - 1),
					() => SetPagesAround(StashBoardPlugin.PagesAround.Value + 1), () => SetPagesAround(1));
				y -= step;
				ToggleRow("Other sets", lx, y, StashBoardPlugin.OtherSets.Value, () =>
				{
					StashBoardPlugin.OtherSets.Value = !StashBoardPlugin.OtherSets.Value;
					StartPreload();
					ShowOptions(PerfTab);
				});
				EndRows(!pre);
				y -= step;
				BeginRows();
				OptionRow("Around other sets", lx, y, pm, out _optAroundThose, () => SetAroundThose(StashBoardPlugin.AroundThose.Value - 1),
					() => SetAroundThose(StashBoardPlugin.AroundThose.Value + 1), () => SetAroundThose(0));
				EndRows(!pre || !StashBoardPlugin.OtherSets.Value);
			}
			else if (_perfSub == 2)
			{
				ToggleRow("Keep pages", lx, y, StashBoardPlugin.KeepPages.Value, () =>
				{
					StashBoardPlugin.KeepPages.Value = !StashBoardPlugin.KeepPages.Value;
					if (!StashBoardPlugin.KeepPages.Value) ClearKept();
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				OptionRow("How many", lx, y, pm, out _optKept, () => SetPagesKept(StashBoardPlugin.PagesKept.Value - 1),
					() => SetPagesKept(StashBoardPlugin.PagesKept.Value + 1), () => SetPagesKept(3));
				y -= step;
				ToggleRow("Last page of each set", lx, y, StashBoardPlugin.OnePerSet.Value, () =>
				{
					StashBoardPlugin.OnePerSet.Value = !StashBoardPlugin.OnePerSet.Value;
					if (!StashBoardPlugin.OnePerSet.Value) { foreach (KeptPage kp in _kept) kp.Pinned = false; TrimKept(); }
					ShowOptions(PerfTab);
				});
				EndRows(!StashBoardPlugin.KeepPages.Value);
			}
			else if (_perfSub == 3)
			{
				ToggleRow("Use icons", lx, y, StashBoardPlugin.UseIcons.Value, () =>
				{
					StashBoardPlugin.UseIcons.Value = !StashBoardPlugin.UseIcons.Value;
					ShowOptions(PerfTab);
				});
				y -= step;
				BeginRows();
				OptionRow("Icons from", lx, y, pm, out _optIconFrom, () => SetIconFrom(StashBoardPlugin.IconFromMB.Value - 10),
					() => SetIconFrom(StashBoardPlugin.IconFromMB.Value + 10), () => SetIconFrom(150));
				EndRows(!StashBoardPlugin.UseIcons.Value); // Modular as icons works on its own
				y -= step;
				ToggleRow("Modular as icons", lx, y, StashBoardPlugin.ModularIcons.Value, () =>
				{
					StashBoardPlugin.ModularIcons.Value = !StashBoardPlugin.ModularIcons.Value;
					ShowOptions(PerfTab);
				});
			}
			else
			{
				ToggleRow("Stats panel", lx, y, StashBoardPlugin.StatsPanel.Value, () =>
				{
					StashBoardPlugin.StatsPanel.Value = !StashBoardPlugin.StatsPanel.Value;
					if (StashBoardPlugin.StatsPanel.Value) BuildStatPanel(); else DestroyStatPanel();
					ShowOptions(PerfTab);
				});
				y -= step;
				ToggleRow("MB on cards", lx, y, StashBoardPlugin.MBOnCards.Value, () =>
				{
					StashBoardPlugin.MBOnCards.Value = !StashBoardPlugin.MBOnCards.Value;
					foreach (StashEntry e in Page.Entries) RefreshMbText(e);
					ShowOptions(PerfTab);
				});
				y -= step;
				ToggleRow("Detailed log", lx, y, StashBoardPlugin.DetailedLog.Value, () =>
				{
					StashBoardPlugin.DetailedLog.Value = !StashBoardPlugin.DetailedLog.Value;
					ShowOptions(PerfTab);
				});
			}
			string[] subMsg = Ja
				? new[]
				{
					"ページを開いたときに埋まる速さです。",
					"開く前にページを読み込んでおき、早く開けるようにします。",
					"離れたページを、すぐ表示できる状態で残します。",
					"重いアイテムを、必要になるまで絵で表示します。",
					"問題を調べるための情報です。"
				}
				: new[]
				{
					"How fast a page fills when you open it.",
					"Load pages before you open them, so they open fast.",
					"Keep pages ready after you leave them.",
					"Show heavy items as pictures until you need them.",
					"Extra information, for finding problems."
				};
			_optMsg.text = subMsg[_perfSub] + L("\nSaved in this mod profile.", "\nいまの mod プロファイルに保存されます。");
			_presetButtons = null;
			if (_perfSub != 4) BuildPresetRow(w, top - 0.335f * u - 3f * step - 0.13f * u, lx);
			UpdatePerfTexts();
		}

		// ---------- PERFORMANCE presets: LOADING, PRELOAD, MEMORY and ICONS at once (DEBUG is left as it is) ----------

		private static readonly string[] PresetNames = { "LIGHT", "STANDARD", "FAST" };
		// Items at once, Preload, Pages around, Other sets, Around other sets, Keep pages, How many, Last page of each set,
		// Use icons, Icons from (MB), Modular as icons. STANDARD = the defaults.
		private static readonly int[][] Presets =
		{
			new[] { 4, 0, 1, 0, 0, 1, 2, 1, 1, 100, 1 },
			new[] { 8, 1, 1, 1, 0, 1, 3, 1, 1, 150, 0 },
			new[] { 16, 1, 2, 1, 1, 1, 6, 1, 1, 300, 0 },
		};
		private BoardButton[] _presetButtons; // LIGHT, STANDARD, FAST, CUSTOM (shown lit when the values match none)

		private static int[] PerfValues()
		{
			return new[]
			{
				StashBoardPlugin.ItemsAtOnce.Value, StashBoardPlugin.Preload.Value ? 1 : 0, StashBoardPlugin.PagesAround.Value,
				StashBoardPlugin.OtherSets.Value ? 1 : 0, StashBoardPlugin.AroundThose.Value, StashBoardPlugin.KeepPages.Value ? 1 : 0,
				StashBoardPlugin.PagesKept.Value, StashBoardPlugin.OnePerSet.Value ? 1 : 0, StashBoardPlugin.UseIcons.Value ? 1 : 0,
				StashBoardPlugin.IconFromMB.Value, StashBoardPlugin.ModularIcons.Value ? 1 : 0
			};
		}

		/// <summary>The preset the settings are now (0 LIGHT, 1 STANDARD, 2 FAST), or -1 (CUSTOM).</summary>
		private static int CurrentPreset()
		{
			int[] v = PerfValues();
			for (int p = 0; p < Presets.Length; p++)
			{
				bool same = true;
				for (int i = 0; i < v.Length && same; i++) same = v[i] == Presets[p][i];
				if (same) return p;
			}
			return -1;
		}

		private void ApplyPreset(int p)
		{
			int[] v = Presets[p];
			StashBoardPlugin.ItemsAtOnce.Value = v[0];
			StashBoardPlugin.Preload.Value = v[1] != 0;
			StashBoardPlugin.PagesAround.Value = v[2];
			StashBoardPlugin.OtherSets.Value = v[3] != 0;
			StashBoardPlugin.AroundThose.Value = v[4];
			StashBoardPlugin.KeepPages.Value = v[5] != 0;
			StashBoardPlugin.PagesKept.Value = v[6];
			StashBoardPlugin.OnePerSet.Value = v[7] != 0;
			StashBoardPlugin.UseIcons.Value = v[8] != 0;
			StashBoardPlugin.IconFromMB.Value = v[9];
			StashBoardPlugin.ModularIcons.Value = v[10] != 0;
			if (!StashBoardPlugin.KeepPages.Value) ClearKept();
			if (!StashBoardPlugin.OnePerSet.Value) foreach (KeptPage kp in _kept) kp.Pinned = false;
			TrimKept();
			StartPreload(); // starts, changes or stops it
			foreach (StashEntry e in Page.Entries) RefreshMbText(e);
			StashBoardPlugin.Log.LogInfo("PERFORMANCE preset: " + PresetNames[p] + ".");
			ShowOptions(PerfTab);
		}

		private void BuildPresetRow(float w, float y, float lx)
		{
			float u = _ui;
			{
				// a line between the tab's own settings and the presets
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				Color line = new Color(1f, 1f, 1f, 0.10f);
				float lw = w / 2f - 0.06f * u;
				AddQuad(v, c, t, -lw, -0.0012f * u, lw, 0.0012f * u, line, line, line, line);
				Mesh m = new Mesh();
				ApplyMesh(m, v, c, t);
				MakeMeshObject("PresetLine", _modalRoot.transform, new Vector3(0f, y + 0.066f * u, -0.0015f), m, _matDlgIcon);
			}
			RowLabel("Preset", lx, y, HelpX * u);
			_presetButtons = new BoardButton[4];
			Vector2 size = new Vector2(0.13f * u, OptBtnH * u);
			for (int k = 0; k < 4; k++)
			{
				int p = k;
				float x = (-0.0575f + 0.1383f * k) * u;
				BoardButton b = DialogButton(k < 3 ? PresetNames[k] : "CUSTOM", new Vector3(x, y, -0.003f), size, () => { if (p < 3) ApplyPreset(p); }, false);
				FitButtonLabel(b, size.x * _modalScale * 0.86f);
				if (k == 3) b.Disabled = true; // only shows that the values are your own
				_presetButtons[k] = b;
			}
		}

		private void UpdatePresetButtons()
		{
			if (_presetButtons == null) return;
			int cur = CurrentPreset();
			for (int k = 0; k < 4; k++) if (_presetButtons[k] != null) _presetButtons[k].Lit = k < 3 ? cur == k : cur < 0;
		}

		private void SetPagesAround(int n)
		{
			StashBoardPlugin.PagesAround.Value = Mathf.Clamp(n, 0, 10);
			StartPreload();
			UpdatePerfTexts();
		}

		private void SetAroundThose(int n)
		{
			StashBoardPlugin.AroundThose.Value = Mathf.Clamp(n, 0, 10);
			StartPreload();
			UpdatePerfTexts();
		}

		private void SetIconFrom(int mb)
		{
			StashBoardPlugin.IconFromMB.Value = Mathf.Clamp(mb / 10 * 10, 0, 5000);
			foreach (StashEntry e in Page.Entries) RefreshMbText(e); // MB on cards: orange from this size on
			UpdatePerfTexts();
		}

		private void SetItemsAtOnce(int n)
		{
			StashBoardPlugin.ItemsAtOnce.Value = Mathf.Clamp(n, 1, 16);
			UpdatePerfTexts();
		}

		private void SetPagesKept(int n)
		{
			StashBoardPlugin.PagesKept.Value = Mathf.Clamp(n, 1, 20);
			TrimKept();
			UpdatePerfTexts();
		}

		private void UpdatePerfTexts()
		{
			if (_optAtOnce != null) _optAtOnce.text = Mathf.Clamp(StashBoardPlugin.ItemsAtOnce.Value, 1, 16).ToString();
			if (_optAround != null) _optAround.text = Mathf.Clamp(StashBoardPlugin.PagesAround.Value, 0, 10).ToString();
			if (_optAroundThose != null) _optAroundThose.text = Mathf.Clamp(StashBoardPlugin.AroundThose.Value, 0, 10).ToString();
			if (_optKept != null) _optKept.text = Mathf.Clamp(StashBoardPlugin.PagesKept.Value, 1, 20).ToString();
			if (_optIconFrom != null) _optIconFrom.text = Mathf.Clamp(StashBoardPlugin.IconFromMB.Value, 0, 5000) + " MB";
			UpdatePresetButtons();
		}

		/// <summary>The figures of the stat panel (memory, loading, preload).</summary>
		private string PerfInfoText()
		{
			long game = Perf.ProcessBytes(), unity = Perf.UnityBytes(), scripts = Perf.ScriptBytes();
			string s = "StashBoard per frame: " + (_frameMsAvg < 0f ? "-" : _frameMsAvg.ToString("0.00", CultureInfo.InvariantCulture) + " ms")
				+ " (max " + _frameMsMax.ToString("0.00", CultureInfo.InvariantCulture) + " ms in 5 s)";
			s += "\nStashBoard loads: " + Budget.Text() + " this session";
			s += "\nWhole game: " + Perf.MB(game);
			List<string> parts = new List<string>();
			if (unity > 0) parts.Add("Unity " + Perf.MB(unity));
			if (scripts > 0) parts.Add("scripts " + Perf.MB(scripts));
			if (parts.Count > 0) s += "  (" + string.Join(", ", parts.ToArray()) + ")";
			s += "\nKept pages: " + _kept.Count + " (" + KeptItemCount() + " items)";
			if (!StashBoardPlugin.KeepPages.Value) s += "  - off";
			int pinned = 0;
			foreach (KeptPage kp in _kept) if (kp.Pinned) pinned++;
			if (pinned > 0) s += ", " + pinned + " by Last page of each set";
			s += "\nLoaded ahead: " + (_preloadBytes / Budget.MB) + " MB; pauses below " + Perf.GB(PreloadStopBytes) + " PC memory left" + (PcMemoryLow() ? " (paused now)" : "");
			s += "\nLast page: " + (_lastLoad.Length > 0 ? _lastLoad : "-");
			s += "\nPreload: ";
			if (!StashBoardPlugin.Preload.Value) s += "off";
			else s += _preloadDone + " / " + _preloadTotal + " item types" + (_preloadInfo.Length > 0 ? ", " + _preloadInfo : "");
			long freeRam, totalRam, freeCommit;
			if (Perf.SystemMemory(out freeRam, out totalRam, out freeCommit))
				s += "\nPC: RAM free " + Perf.GB(freeRam) + " / " + Perf.GB(totalRam) + ", commit free " + Perf.GB(freeCommit);
			return s;
		}

		// ---------- debug: stat panel (left of the board) ----------

		private GameObject _statRoot, _statBack, _statScreen;
		private TextMesh _statText;
		private float _statNext;

		private void BuildStatPanel()
		{
			if (_statRoot != null) return;
			_statRoot = new GameObject("StatPanel");
			_statRoot.transform.SetParent(transform, false);
			_statBack = MakeCube("StatBack", Vector3.zero, Vector3.one, _matTray);
			_statBack.transform.SetParent(_statRoot.transform, false);
			_statScreen = MakeQuad("StatScreen", Vector3.zero, Vector2.one, _matScreen);
			_statScreen.transform.SetParent(_statRoot.transform, false);
			_statText = MakeText("StatText", Vector3.zero, 0.0022f * _ui, TextAnchor.UpperLeft);
			_statText.transform.SetParent(_statRoot.transform, false);
			_statText.color = new Color(0.80f, 0.83f, 0.87f, 1f);
			UpdateStatPanel();
		}

		private void DestroyStatPanel()
		{
			if (_statRoot != null) Destroy(_statRoot);
			_statRoot = _statBack = _statScreen = null;
			_statText = null;
		}

		/// <summary>New figures, and the panel sized to them: its right edge left of the board's left handle, its top level with the board's.</summary>
		private void UpdateStatPanel()
		{
			if (_statText == null) return;
			_statNext = Time.unscaledTime + 1f;
			string t = "STATS\n" + PerfInfoText();
			if (_statText.text == t) return;
			_statText.text = t;
			float u = _ui, unit = TextUnit(), k = _statText.characterSize * unit;
			float w = 0f;
			string[] lines = t.Split('\n');
			foreach (string line in lines)
			{
				float iw = InkWidth(_statText, line);
				w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * _statText.characterSize);
			}
			float h = lines.Length * 74f * k;
			float pad = 0.02f * u;
			float W = w + pad * 2f, H = h + pad * 2f;
			float right = _trayL - 0.075f * u, top = _trayTop;
			float cx = right - W / 2f, cy = top - H / 2f;
			_statBack.transform.localPosition = new Vector3(cx, cy, 0.006f);
			_statBack.transform.localScale = new Vector3(W + 0.016f * u, H + 0.016f * u, 0.012f);
			_statScreen.transform.localPosition = new Vector3(cx, cy, -0.0005f);
			_statScreen.transform.localScale = new Vector3(W, H, 1f);
			_statText.transform.localPosition = new Vector3(right - W + pad, top - pad, -0.003f);
		}

		// ---------- debug: memory per item on the cards ----------


		/// <summary>
		/// A few seconds after an item appeared (its modular parts built), read how heavy the whole item is and keep it with
		/// the stored item: next time "Icons from" can decide from it before loading. One item per frame.
		/// </summary>
		private void MeasureItemSizes()
		{
			if (_displayed.Count == 0) return;
			foreach (Displayed d in _displayed.Values)
			{
				if (d.SizeRead || d.Obj == null || d.Lossy || !d.FitChecked || Time.unscaledTime - d.ShownAt < 3f) continue;
				d.SizeRead = true;
				System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
				List<GameObject> roots = new List<GameObject> { d.Obj.gameObject };
				foreach (FVRPhysicalObject c in ContentsOf(d.Obj)) if (c != null && !c.transform.IsChildOf(d.Obj.transform)) roots.Add(c.gameObject);
				ItemWeight.Result r = ItemWeight.Measure(roots);
				if (r.Bytes <= 0) return;
				int kb = (int)Math.Min(int.MaxValue, r.Bytes / 1024L);
				StashEntry e = d.Entry;
				if (e.ItemKB <= 0 || Math.Abs(kb - e.ItemKB) > Math.Max(1024, e.ItemKB / 20))
				{
					e.ItemKB = kb;
					MarkDirty(15f);
				}
				if (StashBoardPlugin.DetailedLog.Value)
				{
					StashBoardPlugin.Log.LogInfo("Item size: " + e.DisplayName + ": " + SmallMB(r.Bytes) + " MB (" + r.Textures + " texture(s) " + SmallMB(r.TexBytes) + " MB, "
						+ r.Meshes + " model(s) " + SmallMB(r.MeshBytes) + " MB) in "
						+ sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms.");
				}
				RefreshMbText(e);
				return;
			}
		}

		private static readonly Dictionary<string, long> _itemMeasured = new Dictionary<string, long>(); // entry id -> memory added when loaded (this session)
		private static readonly Dictionary<string, long> _itemData = new Dictionary<string, long>();     // entry id -> its mod files (-1 none / unknown)
		private static readonly HashSet<string> _itemGameData = new HashSet<string>();                     // entry id: has parts from the game itself

		/// <summary>Size of the mod files an item's parts come from (each file once); -1 if none is known. game: parts of the game's own.</summary>
		private static long DataBytes(VaultFile vf, out bool game)
		{
			game = false;
			if (vf == null || IM.OD == null) return -1;
			HashSet<string> files = new HashSet<string>();
			long sum = 0;
			bool any = false;
			foreach (string id in ElementIds(vf))
			{
				FVRObject fo;
				if (string.IsNullOrEmpty(id) || !IM.OD.TryGetValue(id, out fo) || fo == null) continue;
				string b = ModNames.BundleOf(fo);
				if (b == null || !files.Add(b)) continue;
				long n = ItemData.FileBytes(b);
				if (n > 0) { sum += n; any = true; }
				else if (b.IndexOf('\\') < 0 && b.IndexOf('/') < 0) game = true;
			}
			return any ? sum : -1;
		}

		private void NoteItemData(StashEntry e, VaultFile vf)
		{
			bool game;
			_itemData[e.Id] = DataBytes(vf, out game);
			if (game) _itemGameData.Add(e.Id); else _itemGameData.Remove(e.Id);
		}

		/// <summary>"+123 MB" (memory added when it was loaded) and "data 340 MB" (its mod files); null when MB on cards is off.</summary>
		private string MbText(StashEntry e, out Color color)
		{
			color = new Color(0.80f, 0.84f, 0.90f, 1f);
			if (!StashBoardPlugin.MBOnCards.Value || _modMissing.Contains(e.Id)) return null;
			if (!_itemData.ContainsKey(e.Id))
			{
				VaultFile vf = null;
				try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
				catch (Exception) { }
				NoteItemData(e, vf);
			}
			long m, d = _itemData[e.Id];
			bool measured = _itemMeasured.TryGetValue(e.Id, out m);
			// first line: the size "Icons from" is compared with, the whole item (read when shown; before that, its mod files);
			// orange when it is heavy enough to be shown as a picture
			long size = e.ItemKB > 0 ? e.ItemKB * 1024L : Math.Max(0L, d);
			string t = e.ItemKB > 0 ? "item " + SmallMB(size) + " MB" : d > 0 ? "files " + SmallMB(d) + " MB" : "item ?";
			t += "\n" + (_iconEntries.Contains(e.Id) && !_away.Contains(e.Id) ? "not loaded" : measured ? "+" + SmallMB(m) + " MB" : "+? MB");
			if (size >= HeavyLimit) color = new Color(1f, 0.58f, 0.30f, 1f);
			return t;
		}

		/// <summary>MB with one decimal below 10 ("0.4"), whole above.</summary>
		private static string SmallMB(long bytes)
		{
			double mb = bytes / (double)Budget.MB;
			return mb < 10.0 ? mb.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(mb).ToString("0", CultureInfo.InvariantCulture);
		}

		/// <summary>MB on cards: the text in the card's upper-left corner (made, changed or removed); the name leaves room for it.</summary>
		private void RefreshMbText(StashEntry e)
		{
			Slot s;
			if (e == null || !_slots.TryGetValue(e.Id, out s) || s.Fill == null) return;
			SlotText cur = null;
			foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotMB") { cur = st; break; }
			Color col;
			string text = MbText(e, out col);
			if (text == null)
			{
				if (cur != null) { Destroy(cur.Go); s.Texts.Remove(cur); }
				SetNameRoom(s, 0f);
				return;
			}
			float size = CaliberCharSize * _gu * 0.85f;
			if (cur == null)
			{
				Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
				float pad = s.Pad > 0f ? s.Pad : _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				cur = MakeSlotText("SlotMB", new Vector3(c.x - e.W * _cs / 2f + pad, c.y + e.H * _cs / 2f - pad, s.TextZ),
					size, TextAnchor.UpperLeft, text, s.W * 0.5f, col, true);
				s.Texts.Add(cur);
			}
			else if (cur.Full != text || cur.Main.color != col)
			{
				cur.Full = text;
				cur.SetText(DisplayGuess(text, cur.MaxW, cur.Main.characterSize));
				cur.Main.color = col;
				cur.FitPass = 0;
				cur.FitFrame = Time.frameCount;
			}
			float w = 0f, k = size * TextUnit();
			foreach (string line in text.Split('\n'))
			{
				float iw = InkWidth(cur.Main, line);
				w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * size);
			}
			SetNameRoom(s, Mathf.Min(w, s.W * 0.5f) + 0.006f);
		}

		/// <summary>The name (upper right) keeps clear of what is in the upper-left corner.</summary>
		private void SetNameRoom(Slot s, float room)
		{
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Name != "SlotName") continue;
				float pad = s.Pad > 0f ? s.Pad : _edge / 2f + Mathf.Max(CardRadius * 0.45f, 0.012f);
				float maxW = Mathf.Max(0.01f, s.W - pad * 1.5f - room);
				if (Mathf.Abs(st.MaxW - maxW) < 1e-5f) return;
				st.MaxW = maxW;
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
				return;
			}
		}

		/// <summary>[ V | Set1 ] in the window: opens / closes the set list below it.</summary>
		private void DialogSetSelector(float x0, float x1, float y)
		{
			float u = _ui;
			float H = OptBtnH * u;
			BoardButton b = DialogButton(Data.Groups[_sizeSel].Name, new Vector3((x0 + x1) / 2f, y, -0.003f), new Vector2(x1 - x0, H), () =>
			{
				_optDdOpen = !_optDdOpen;
				if (_optDdOpen) _optDdPage = _sizeSel / SetRowsVisible;
				ShowOptions(_optTab);
			}, false);
			b.Lit = _optDdOpen;
			b.Label.anchor = TextAnchor.MiddleLeft;
			b.Label.transform.localPosition = new Vector3(x0 + 0.075f * u, y, b.Label.transform.localPosition.z);
			if (_sizeSel == _groupIndex) b.Label.color = ShownSetColor;
			MakeMeshObject("SelV", _modalRoot.transform, new Vector3(x0 + 0.032f * u, y, -0.0045f), ArrowMesh(0.024f * u, 0.016f * u, _optDdOpen ? 0 : 2, new Color(0.92f, 0.93f, 0.90f, 1f)), _matDlgIcon);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color sc = new Color(0.92f, 0.93f, 0.90f, 0.55f);
			AddQuad(v, c, t, -0.0015f * u, -H * 0.31f, 0.0015f * u, H * 0.31f, sc, sc, sc, sc);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			MakeMeshObject("SelSep", _modalRoot.transform, new Vector3(x0 + 0.058f * u, y, -0.0045f), m, _matDlgIcon);
		}

		/// <summary>Panel behind a set list (with an accent line on top).</summary>
		private Mesh ListBackMesh(float bw, float listH)
		{
			float u = _ui;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, bw, listH, 0.01f * u, new Color(0.05f, 0.055f, 0.06f, 0.96f), new Color(0.03f, 0.03f, 0.035f, 0.96f), true, 0.0022f * u, Color.Lerp(_pal.Muted, Color.black, 0.3f));
			AddQuad(v, c, t, -bw / 2f + 0.003f * u, listH / 2f - 0.0055f * u, bw / 2f - 0.003f * u, listH / 2f - 0.0025f * u, _pal.Accent, _pal.Accent, _pal.Accent, _pal.Accent);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		private void EnsureListArrows()
		{
			if (_ddUp != null) return;
			float ts = 0.024f * _ui;
			Color on = new Color(0.94f, 0.95f, 0.92f, 1f), off = new Color(0.40f, 0.42f, 0.40f, 1f);
			_ddUp = ArrowMesh(ts * 1.2f, ts, 0, on);
			_ddDown = ArrowMesh(ts * 1.2f, ts, 2, on);
			_ddUpDim = ArrowMesh(ts * 1.2f, ts, 0, off);
			_ddDownDim = ArrowMesh(ts * 1.2f, ts, 2, off);
		}

		/// <summary>Bar of a paged list: the track, and the part for the shown page.</summary>
		private Mesh PageBarMesh(float t0, float t1, int page, int pages, int n)
		{
			float u = _ui;
			float trackH = Mathf.Max(0.01f * u, t0 - t1);
			float thumbH = Mathf.Max(0.02f * u, trackH * SetRowsVisible / (float)Mathf.Max(1, n));
			float thumbTop = t0 - (pages > 1 ? (trackH - thumbH) * page / (pages - 1) : 0f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color track = new Color(1f, 1f, 1f, 0.18f), thumb = _pal.Accent;
			float tw = 0.004f * u, hw = 0.012f * u;
			AddQuad(v, c, t, -tw / 2f, t1, tw / 2f, t0, track, track, track, track);
			AddQuad(v, c, t, -hw / 2f, thumbTop - thumbH, hw / 2f, thumbTop, thumb, thumb, thumb, thumb);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			return m;
		}

		/// <summary>
		/// List of the page sets in the window (same as the board's set list): 7 at a time; with more, up / down triangles,
		/// the page bar between them and "1 - 7 of 9" under the list. cx / top / W in window units (W = inside width).
		/// </summary>
		private void DialogSetList(float cx, float top, float W, int sel, int shown, int page, Action<int> pick, Action<int> setPage)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			int pages = Mathf.Max(1, (n + SetRowsVisible - 1) / SetRowsVisible);
			page = Mathf.Clamp(page, 0, pages - 1);
			bool paged = n > SetRowsVisible;
			int rows = paged ? SetRowsVisible : n;
			float rh = 0.055f * u, gap = 0.006f * u, pad = 0.008f * u, sc = 0.055f * u, footH = paged ? 0.036f * u : 0f;
			float nameW = paged ? W - sc - gap * 2f : W;
			float nameX = cx - W / 2f + nameW / 2f;
			float colX = cx + W / 2f - sc / 2f;
			float listH = rows * rh + (rows - 1) * gap + footH + pad * 2f;
			MakeMeshObject("ListBack", _modalRoot.transform, new Vector3(cx, top - listH / 2f, -0.0015f), ListBackMesh(W + pad * 2f, listH), _matDlgInset);
			float rTop = top - pad;
			int first = page * SetRowsVisible;
			for (int k = 0; k < rows; k++)
			{
				int i = first + k;
				if (i >= n) break;
				int gi = i;
				BoardButton b = DialogButton(Data.Groups[i].Name, new Vector3(nameX, rTop - rh / 2f - k * (rh + gap), -0.003f), new Vector2(nameW, rh), () => pick(gi), false);
				b.Lit = i == sel;
				if (i == shown) b.Label.color = ShownSetColor; // the set shown on the board
			}
			if (!paged) return;
			EnsureListArrows();
			float upY = rTop - rh / 2f;
			float downY = rTop - rows * rh - (rows - 1) * gap + rh / 2f;
			bool canUp = page > 0, canDown = page < pages - 1;
			int pg = page;
			BoardButton bu = DialogButton("", new Vector3(colX, upY, -0.003f), new Vector2(sc, rh), () => { if (canUp) setPage(pg - 1); }, false);
			AttachIcon(bu, canUp ? _ddUp : _ddUpDim);
			if (!canUp) bu.HoverMat = bu.Normal;
			BoardButton bd = DialogButton("", new Vector3(colX, downY, -0.003f), new Vector2(sc, rh), () => { if (canDown) setPage(pg + 1); }, false);
			AttachIcon(bd, canDown ? _ddDown : _ddDownDim);
			if (!canDown) bd.HoverMat = bd.Normal;
			float t0 = upY - rh / 2f - gap * 1.5f, t1 = downY + rh / 2f + gap * 1.5f;
			MakeMeshObject("PageBar", _modalRoot.transform, new Vector3(colX, 0f, -0.0035f), PageBarMesh(t0, t1, page, pages, n), _matDlgIcon);
			TextMesh ft = DialogText("ListCount", new Vector3(nameX + nameW / 2f, rTop - rows * rh - (rows - 1) * gap - footH / 2f, -0.0025f), 0.0024f * u, TextAnchor.MiddleRight);
			ft.text = (first + 1) + " - " + Mathf.Min(n, first + SetRowsVisible) + " of " + n;
			ft.color = _pal.Muted;
		}

		private void BuildSizeTab(float w, float top)
		{
			float u = _ui;
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			OptionRow("Columns", lx, y, pm, out _optColsText, () => StepSize(-1, 0, 0), () => StepSize(1, 0, 0), () => StepSize(8 - _optCols, 0, 0));
			y -= OptRowH * u;
			OptionRow("Rows", lx, y, pm, out _optRowsText, () => StepSize(0, -1, 0), () => StepSize(0, 1, 0), () => StepSize(0, 6 - _optRows, 0));
			y -= OptRowH * u;
			OptionRow("Board size", lx, y, pm, out _optScaleText, () => StepSize(0, 0, -5), () => StepSize(0, 0, 5), () => StepSize(0, 0, 100 - _optScale));
			y -= OptRowH * u * 1.25f;
			DialogButton("APPLY", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), ApplySize, false);
			_optMsg.text = L("This set only. Change the numbers, then press APPLY.", "このセットだけの設定です。数値を変えて APPLY を押します。");
			UpdateOptionTexts();
		}

		// columns of a setting row:  label ... (?) [-] value [+]  |  [reset]
		private const float OptMinusX = -0.08f, OptValX = 0.08f, OptPlusX = 0.24f, OptSepX = 0.33f, OptResetX = 0.40f, HelpX = -0.165f;

		/// <summary>What each setting does: shown at the bottom of the window while its (?) is pointed at.</summary>
		private static readonly Dictionary<string, string> RowHelp = new Dictionary<string, string>
		{
			// SET OPTIONS (each set has its own)
			{ "Set", "Which set you are changing here.\nA green name in the list = the set the board shows now." },
			{ "Columns", "Cells across (4 - " + MaxCols + "). Press APPLY to use it.\nWhen shrinking, first move items out of the cells that go away." },
			{ "Rows", "Cells down (3 - " + MaxRows + "). Press APPLY to use it.\nWhen shrinking, first move items out of the cells that go away." },
			{ "Board size", "Size of the board and its items (" + MinScale + " - " + MaxScale + " %, 5 % steps).\nAt 100 % a cell is 20 cm. Press APPLY to use it." },
			{ "Table", "A table under the board to put items on. Each set has its own." },
			{ "Length", "Table length, in 10 cm steps.\nAUTO (the reset button) = as long as the board." },
			{ "Depth", "How far the table reaches toward you (20 - 100 cm)." },
			{ "Height", "Table height from the board's bottom edge (+ = higher).\nYou can also drag the clear boxes under the table's front corners." },
			{ "Table toward you", "How far in front of the board the table is." },
			{ "Rounds per cell", "How many rounds one cell holds.\nH3VR: as many as you can hold in one hand.\nEFT LIKE: by caliber (9x19 100, 5.56 80, 12ga 25 ...).\nALL " + AmmoStacks.MaxPerSlot + ": up to " + AmmoStacks.MaxPerSlot + " of any round.\nTaking rounds out gives a handful; the rest stays." },
			// UNIVERSAL OPTIONS (the same for all sets)
			{ "Pointer", "How you point at items (all sets).\nHOLD B / Y: only while holding B / Y (touchpad press with classic\ncontrols), with the game's grab laser. ALWAYS: any time.\nButtons and handles always work with the normal pointer.\nPointed item: its name shows; grip takes it.\nA hand within 10 cm of an item takes it with grip too." },
			{ "Vise", "A stand at the table's front edge for a Modular Workshop platform:\nlet the platform go on the ring to set it in; grab it to take it out.\nThe short bar in front turns it (up to 90 degrees each way).\nOne for all sets. When the board closes or the vise is turned OFF,\nthe platform and its gun are saved and come back next time." },
			{ "Left / right", "Where the vise is, left or right of the middle.\nYou can also drag the clear cylinder under it (it clicks into the middle)." },
			{ "Toward you", "How far the vise sticks out toward you (0 - 30 cm).\nON EDGE (0 cm) = its center on the table's front edge.\nYou can also drag the small blocks at its sides." },
			{ "Language", "Language of the (?) texts, the line at the bottom of this window,\nbutton hints and messages on the top display.\nAUTO = the PC's language. Names of buttons and settings stay English." },
			// PERFORMANCE > LOADING
			{ "Items at once", "Items loaded at the same time (1 - 16).\nMore = pages fill faster, but the game may stutter more." },
			// PRELOAD
			{ "Preload", "Loads nearby pages in the background so they open fast.\nThey stay in memory until the game restarts.\nPauses while the PC has less than 3 GB free." },
			{ "Pages around", "Pages preloaded before and after the current one (0 - 10)." },
			{ "Other sets", "Also preloads the page each other set opens on,\nso switching sets is quick." },
			{ "Around other sets", "With Other sets ON: pages preloaded before and after those (0 - 10)." },
			// MEMORY
			{ "Keep pages", "Pages you leave stay ready (hidden), so going back is instant.\nThey use little extra memory." },
			{ "How many", "How many pages you left stay ready (1 - 20). The oldest goes first." },
			{ "Last page of each set", "With Keep pages ON: the page you leave when switching sets\nalso stays ready (not counted in How many)." },
			// ICONS
			{ "Use icons", "Heavy items (see Icons from) show as their item spawner picture\nuntil you press one: trigger loads it, grip loads it into your hand.\nOnce loaded, it stays real until you close the game." },
			{ "Icons from", "Items this heavy or heavier show as icons (0 = all).\nThe whole item counts, attachments included." },
			{ "Modular as icons", "Modular Workshop guns show as icons until you trigger\nor grip one, whatever their size (MB)." },
			// below the tabs above
			{ "Preset", "Sets LOADING, PRELOAD, MEMORY and ICONS at once.\nLIGHT: less memory and stutter (4 at once, no preload, 2 pages kept,\nicons from 100 MB, Modular as icons ON).\nSTANDARD: the defaults.\nFAST: pages open sooner but use more memory (16 at once,\n2 pages around, 6 kept, icons from 300 MB).\nCUSTOM: lit when you changed a value yourself." },
			// DEBUG
			{ "Stats panel", "Memory and loading figures in a panel left of the board." },
			{ "MB on cards", "Each card shows the item's size in MB (orange = shown as an icon)\nand the memory it added when it loaded.\nWhile ON, pages load one item at a time." },
			{ "Detailed log", "Writes more details to the log. Turn on when reporting a problem." },
		};

		private int _helpTab = -1;
		private string _helpPinned;  // (?) pressed: its text stays until it is pressed again (or another one is)
		private Mesh _roundButtonMesh;
		private readonly Dictionary<BoardButton, Vector2> _helpAt = new Dictionary<BoardButton, Vector2>(); // (?) -> where it is in the window
		// the plate the pointed (?) shows, like an item's name window: in front of the window, next to the (?)
		private GameObject _helpPlate, _helpBack;
		private Mesh _helpMesh;
		private TextMesh _helpText;
		private Renderer _helpTextRenderer;
		private float _helpW = -1f, _helpH = -1f;
		private int _helpTextFrame;

		/// <summary>A round (?) button: pointing at it shows what the setting does on a plate (pressing keeps it shown).</summary>
		private void HelpDot(float x, float y, string key)
		{
			string help = HelpFor(key);
			if (help == null) return;
			float d = OptBtnH * _ui * 0.62f;
			BoardButton b = DialogButton("?", new Vector3(x, y, -0.003f), new Vector2(d, d), () => { _helpPinned = _helpPinned == help ? null : help; }, false);
			b.Help = help;
			_helpAt[b] = new Vector2(x + d / 2f, y);
			MeshFilter mf = b.Renderer != null ? b.Renderer.GetComponent<MeshFilter>() : null;
			if (mf != null) mf.sharedMesh = RoundButtonMesh();
			b.Label.characterSize *= 1.15f;
		}

		/// <summary>A circle (in a unit square, scaled by the button), shaded like the other buttons.</summary>
		private Mesh RoundButtonMesh()
		{
			if (_roundButtonMesh != null) return _roundButtonMesh;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, 1f, 1f, 0.4999f, Color.white, Color.white, true, 0f, Color.clear, 10);
			int rim = v.Count;
			AddRoundRect(v, c, t, Vector2.zero, 1f, 1f, 0.4999f, Color.clear, Color.clear, false, 0.07f, Color.white, 10);
			for (int i = 0; i < v.Count; i++)
			{
				float k = Mathf.Clamp01(v[i].y + 0.5f);
				float g = i < rim ? Mathf.Lerp(0.60f, 0.86f, k) : Mathf.Lerp(0.48f, 1f, k * k);
				c[i] = new Color(g, g, g, 1f);
			}
			_roundButtonMesh = new Mesh();
			_roundButtonMesh.name = "StashBoardRoundButton";
			ApplyMesh(_roundButtonMesh, v, c, t);
			return _roundButtonMesh;
		}

		/// <summary>The pointed (or pressed) (?): its text on a plate in front of the window, just right of the (?).</summary>
		private void UpdateHelp()
		{
			if (_modalRoot == null || _modal != ModalKind.Options || _helpAt.Count == 0)
			{
				if (_helpPlate != null) _helpPlate.SetActive(false);
				return;
			}
			BoardButton at = null;
			foreach (BoardButton b in _buttons)
				if (b.Hover && b.Help != null && b.Layer == 2 && _helpAt.ContainsKey(b)) { at = b; break; }
			if (at == null && _helpPinned != null)
				foreach (KeyValuePair<BoardButton, Vector2> kv in _helpAt)
					if (kv.Key.Help == _helpPinned) { at = kv.Key; break; }
			if (at == null)
			{
				if (_helpPlate != null && _helpPlate.activeSelf) _helpPlate.SetActive(false);
				return;
			}
			float u = _ui;
			if (_helpPlate == null)
			{
				_helpPlate = new GameObject("HelpPlate");
				_helpPlate.transform.SetParent(_modalRoot.transform, false);
				_helpBack = new GameObject("HelpBack");
				_helpBack.transform.SetParent(_helpPlate.transform, false);
				_helpMesh = new Mesh();
				_helpBack.AddComponent<MeshFilter>().sharedMesh = _helpMesh;
				MeshRenderer br = _helpBack.AddComponent<MeshRenderer>();
				br.sharedMaterial = _matTooltipVtx;
				br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				br.receiveShadows = false;
				_helpText = MakeText("HelpText", Vector3.zero, 0.0024f * u, TextAnchor.MiddleLeft);
				_helpText.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
				_helpText.transform.SetParent(_helpPlate.transform, false);
				_helpText.alignment = TextAlignment.Left;
				_helpTextRenderer = _helpText.GetComponent<Renderer>();
				_helpW = _helpH = -1f;
			}
			if (!_helpPlate.activeSelf) _helpPlate.SetActive(true);
			string text = at.Help;
			if (_helpText.text != text)
			{
				_helpText.text = text;
				_helpTextFrame = Time.frameCount;
			}
			// size: estimated first, then from the drawn text (measured in board units; the window may be shown smaller)
			float cs = _helpText.characterSize;
			int lines = 1, longest = 0, run = 0;
			foreach (char ch in text) { if (ch == '\n') { lines++; run = 0; } else if (++run > longest) longest = run; }
			float h = cs * _helpText.fontSize * 0.1f * 1.2f * lines + 0.014f * u;
			float textW = longest * cs * 4.5f;
			if (Time.frameCount > _helpTextFrame + 1 && _helpTextRenderer != null && _helpTextRenderer.enabled)
			{
				float measured = MeasuredWidth(_helpTextRenderer) / Mathf.Max(0.01f, _modalScale);
				if (measured > 1e-5f) textW = measured;
			}
			float w = textW + 0.024f * u;
			// just right of the (?), its middle level with it, kept inside the window's width; in front of the window
			Vector2 p = _helpAt[at];
			float half = OptW * u / 2f;
			float x = Mathf.Clamp(p.x + 0.012f * u, -half, half - w);
			float y = p.y + h / 2f;
			_helpPlate.transform.localPosition = new Vector3(x, y, -0.03f * u);
			_helpBack.transform.localPosition = new Vector3(w / 2f, -h / 2f, 0.001f);
			_helpText.transform.localPosition = new Vector3(0.012f * u, -h / 2f, 0f);
			if (Mathf.Abs(w - _helpW) > 0.002f || Mathf.Abs(h - _helpH) > 0.002f)
			{
				_helpW = w;
				_helpH = h;
				List<Vector3> v = new List<Vector3>();
				List<Color> col = new List<Color>();
				List<int> t = new List<int>();
				AddRoundRect(v, col, t, Vector2.zero, w, h, Mathf.Min(w, h) * 0.10f, _pal.WindowTop, _pal.WindowBottom, true, 0.002f * u, _pal.WindowLine);
				ApplyMesh(_helpMesh, v, col, t);
			}
		}

		private void OptionRow(string label, float lx, float y, Vector2 pm, out TextMesh value, Action minus, Action plus, Action reset, string helpKey = null)
		{
			float u = _ui;
			RowLabel(label, lx, y, HelpX * u, helpKey);
			DialogButton("-", new Vector3(OptMinusX * u, y, -0.003f), pm, minus, false);
			value = DialogText("OptValue_" + label, new Vector3(OptValX * u, y, -0.002f), 0.0038f * u, TextAnchor.MiddleCenter);
			DialogButton("+", new Vector3(OptPlusX * u, y, -0.003f), pm, plus, false);
			if (reset == null) return;
			// separator, then the reset button (back to the default)
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color sc = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.6f);
			AddQuad(v, c, t, -0.0012f * u, -pm.y * 0.45f, 0.0012f * u, pm.y * 0.45f, sc, sc, sc, sc);
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			MakeMeshObject("OptSep_" + label, _modalRoot.transform, new Vector3(OptSepX * u, y, -0.003f), m, _matDlgIcon);
			if (_resetIconDlg == null) _resetIconDlg = ResetIconMesh(0.017f * u, 0.0042f * u, new Color(0.93f, 0.94f, 0.91f, 1f));
			BoardButton rb = DialogButton("", new Vector3(OptResetX * u, y, -0.003f), new Vector2(OptBtnH * u, OptBtnH * u), reset, false);
			AttachIcon(rb, _resetIconDlg);
		}

		private void UpdateOptionTexts()
		{
			StashGroup g = _sizeSel >= 0 && _sizeSel < Data.Groups.Count ? Data.Groups[_sizeSel] : Group;
			if (_optColsText != null) _optColsText.text = _optCols + (_optCols != SetCols(g) ? " *" : "");
			if (_optRowsText != null) _optRowsText.text = _optRows + (_optRows != SetRows(g) ? " *" : "");
			if (_optScaleText != null) _optScaleText.text = _optScale + " %" + (_optScale != SetScale(g) ? " *" : "");
		}

		private void StepSize(int dc, int dr, int ds)
		{
			_optCols = Mathf.Clamp(_optCols + dc, 4, MaxCols);
			_optRows = Mathf.Clamp(_optRows + dr, 3, MaxRows);
			_optScale = Mathf.Clamp(Mathf.RoundToInt((_optScale + ds) / 5f) * 5, MinScale, MaxScale);
			if (_optMsg != null) _optMsg.text = _optCols + " x " + _optRows + L(" cells, ", " マス、") + _optScale + L(" %: press APPLY to use it.", " %：APPLY を押すと反映されます。");
			UpdateOptionTexts();
		}

		/// <summary>Give the chosen set its new size, unless one of its stored items would end up outside the grid.</summary>
		private void ApplySize()
		{
			StashGroup g = Data.Groups[_sizeSel];
			for (int pi = 0; pi < g.Pages.Count; pi++)
				foreach (StashEntry e in g.Pages[pi].Entries)
					if (e.X + e.W > _optCols || e.Y + e.H > _optRows)
					{
						if (_optMsg != null) _optMsg.text = L("In the way: " + e.DisplayName + " (page " + (pi + 1) + "). Move it first.", e.DisplayName + "（" + (pi + 1) + " ページ）がはみ出します。先に移動してください。");
						return;
					}
			g.Cols = _optCols;
			g.Rows = _optRows;
			g.ScalePercent = _optScale;
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Size of " + g.Name + ": " + _optCols + " x " + _optRows + " at " + _optScale + " %.");
			RebuildOthersShowing(g);
			if (_sizeSel == _groupIndex) Rebuild(true);
			else
			{
				if (_optMsg != null) _optMsg.text = L("Applied.", "反映しました。");
				UpdateOptionTexts();
			}
		}

		/// <summary>Stand the board upright (tilt only; its left / right turn stays), about the tilt knobs (where the tilt is changed).</summary>
		private void ResetAngle()
		{
			if (_controlsLocked)
			{
				Flash(L("Locked", "ロック中です"));
				return;
			}
			Vector3 pivot = BottomCenterLocal();
			foreach (BoardButton b in _handles)
				if (b.Mode == HandleMode.Pitch && b.Root != null) { pivot = b.Root.localPosition; break; }
			Vector3 c = transform.TransformPoint(pivot);
			transform.rotation = Quaternion.LookRotation(FlatForward(), Vector3.up);
			transform.position += c - transform.TransformPoint(pivot);
			SaveBoardPlace();
			UpdateTablePose();
			Flash(L("Upright", "まっすぐに戻しました"));
		}

		private void ToggleControlLock()
		{
			SetControlLock(!_controlsLocked);
			Flash(_controlsLocked ? L("Locked", "ロックしました") : L("Unlocked", "ロックを解除しました"));
		}

		private void SetControlLock(bool on)
		{
			_controlsLocked = on;
			if (on) EndAllDrags();
			if (_lockButton != null)
			{
				_lockButton.Lit = on;
				ApplyHints();
			}
			if (_lockIcon != null) _lockIcon.sharedMesh = on ? _lockClosed : _lockOpen;
		}

		/// <summary>True if the collider belongs to an item shown on this board.</summary>
		public bool IsShownItem(Collider c)
		{
			if (c == null || _closing) return false;
			Rigidbody rb = c.attachedRigidbody;
			FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
			return o != null && _displayedByObj.ContainsKey(o);
		}

		/// <summary>Middle of the board's bottom edge (with the side panel), board-local.</summary>
		private Vector3 BottomCenterLocal()
		{
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			return new Vector3((_trayL + trayR) / 2f, _trayBot, 0f);
		}

		// ---------- options: ammo ----------


		/// <summary>How many rounds a slot holds: H3VR = as many as can be palmed, EFT like = per caliber (AmmoStacks), 1 if they take more than one cell.</summary>
		private int SlotMaxRounds(FVRFireArmRound r)
		{
			return MaxRoundsPerSlot(r, Group);
		}

		private int MaxRoundsPerSlot(FVRFireArmRound r, StashGroup g)
		{
			if (g.AmmoMode == 2) return AmmoStacks.MaxPerSlot;
			if (g.AmmoMode != 1) return Mathf.Min(AmmoStacks.MaxPerSlot, ItemState.StackMax(r));
			Displayed d;
			float real = 1f; // how much smaller than real the round is shown (to measure calibers not in the list)
			if (r != null && _displayedByObj.TryGetValue(r, out d) && d.OrigScale.x > 1e-4f) real = r.transform.lossyScale.x / d.OrigScale.x;
			else if (r != null) real = r.transform.lossyScale.x;
			int n = Mathf.Min(AmmoStacks.MaxPerSlot, AmmoStacks.For(r, real, r != null ? RoundName(r.RoundType) : null));
			return n > 1 && OverOneCell(r) ? 1 : n;
		}

		private static readonly Dictionary<int, bool> _overOneCell = new Dictionary<int, bool>(); // by caliber

		/// <summary>One of these rounds takes more than one cell (at its real size; the same on every board).</summary>
		private bool OverOneCell(FVRFireArmRound r)
		{
			bool over;
			if (_overOneCell.TryGetValue((int)r.RoundType, out over)) return over;
			float real = 1f; // how much smaller than real it is shown
			foreach (Board b in All)
			{
				Displayed d;
				if (b == null || !b._displayedByObj.TryGetValue(r, out d) || d.OrigScale.x <= 1e-4f) continue;
				real = r.transform.lossyScale.x / d.OrigScale.x;
				break;
			}
			Vector3 sz = SizeBounds(r, ComputeLocalBounds(r.transform)).size;
			if (sz == Vector3.one * 0.1f) return false; // nothing of it visible now, so not measured: ask again later
			sz /= Mathf.Max(0.01f, real);
			float a = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)), c = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
			int w, h;
			string src;
			StashBoardPlugin.Sizes.GetFootprint(r.ObjectWrapper, a, sz.x + sz.y + sz.z - a - c, c, true, 0, false, _cs, _edge, out w, out h, out src);
			over = w * h > 1;
			_overOneCell[(int)r.RoundType] = over;
			if (over) StashBoardPlugin.Detail("Ammo: " + r.RoundType + " (" + src + ") takes " + w + "x" + h + " cells, so it is not stacked with EFT like.");
			return over;
		}

		/// <summary>Rounds stored in a slot (the round itself + the rest), from the data (the shown stack may show fewer).</summary>
		private static int DataCount(StashEntry e)
		{
			return 1 + (e.Proxies != null ? e.Proxies.Count : 0);
		}

		private int SlotFree(StashEntry e, FVRFireArmRound r)
		{
			return SlotMaxRounds(r) - DataCount(e);
		}

		/// <summary>The rounds actually shown with a stored round: no more than can be palmed (the rest is only in the data).</summary>
		private static List<string> ShownProxies(FVRPhysicalObject o, List<string> all)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null || all == null) return all;
			int cap = ShownProxyCap(r);
			return all.Count <= cap ? all : all.GetRange(0, cap);
		}

		// Rounds of a stack shown on its card (the rest is in the data; the count shows all): 5, big ones (40 mm grenades,
		// 25 mm and up) 3 so they stay on their card
		private const int ShownRoundsMax = 5, ShownBigRoundsMax = 3;
		private const float BigRoundMm = 24f;

		private static int ShownProxyCap(FVRFireArmRound r)
		{
			int shown = AmmoStacks.DiameterMm(r) >= BigRoundMm ? ShownBigRoundsMax : ShownRoundsMax;
			return Mathf.Max(0, Mathf.Min(ItemState.StackMax(r), shown) - 1);
		}

		private bool CanMergeInto(StashEntry t, FVRFireArmRound tr, FVRFireArmRound held, out string reason)
		{
			reason = null;
			if (t == null || tr == null || held == null || tr == held) return false;
			if (tr.RoundType != held.RoundType) return false;
			if (SlotMaxRounds(tr) <= 1) { reason = L("These rounds cannot be stacked", "この弾はまとめられません"); return false; }
			if (tr.IsSpent || held.IsSpent) { reason = L("Spent rounds are not stacked", "撃ち終わった弾はまとめません"); return false; }
			if (SlotFree(t, tr) <= 0) { reason = L("Stack is full (", "このマスは満杯です（") + DataCount(t) + "/" + SlotMaxRounds(tr) + L(")", "）"); return false; }
			return true;
		}

		/// <summary>One round more in a stored stack: always in the data, shown too while the shown stack has room.</summary>
		private void AddRoundToEntry(StashEntry e, FVRFireArmRound shown, FireArmRoundClass cls, FVRObject fo)
		{
			if (e.Proxies == null) e.Proxies = new List<string>();
			e.Proxies.Add(fo.ItemID + "|" + ((int)cls).ToString(System.Globalization.CultureInfo.InvariantCulture));
			if (shown != null && (shown.ProxyRounds == null || shown.ProxyRounds.Count < ShownProxyCap(shown)))
			{
				shown.AddProxy(cls, fo);
				Displayed sd;
				ItemState.FixProxyScale(shown, _displayedByObj.TryGetValue(shown, out sd) ? sd.OrigScale : shown.transform.localScale);
			}
		}

		private void BuildAmmoTab(float w, float top)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			RowLabel("Rounds per cell", lx, y, (-0.07f - 0.095f - 0.012f - OptBtnH * 0.31f) * u);
			int mode = Mathf.Clamp(OptSet.AmmoMode, 0, 2);
			string[] names = { "H3VR", "EFT LIKE", "ALL " + AmmoStacks.MaxPerSlot };
			float bw = 0.19f * u;
			for (int k = 0; k < 3; k++)
			{
				int mk = k;
				BoardButton b = DialogButton(names[k], new Vector3((-0.07f + 0.205f * k) * u, y, -0.003f), new Vector2(bw, OptBtnH * u), () => SetAmmoMode(mk), false);
				b.Lit = mode == k;
			}
			_optMsg.text = L("This set only.", "このセットだけの設定です。");
		}

		/// <summary>The set chosen in the SET OPTIONS tabs.</summary>
		private StashGroup OptSet
		{
			get { return Data.Groups[Mathf.Clamp(_sizeSel < 0 ? _groupIndex : _sizeSel, 0, Data.Groups.Count - 1)]; }
		}

		private void SetAmmoMode(int mode)
		{
			OptSet.AmmoMode = mode;
			SaveSoon();
			if (OptSet == Group)
				foreach (Displayed d in _displayed.Values) if (d.Obj is FVRFireArmRound) RefreshCountText(d.Entry); // stackable or not may change
			ShowOptions(3);
		}

		// ---------- options: table ----------

		private void BuildTableTab(float w, float top)
		{
			float u = _ui;
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			StashGroup g = OptSet;
			RowLabel("Table", lx, y, HelpX * u);
			bool on = TableEnabledSetting(g);
			BoardButton tb = DialogButton(on ? "ON" : "OFF", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), () =>
			{
				StashGroup sg = OptSet;
				sg.TableOn = TableEnabledSetting(sg) ? -1 : 1;
				SaveSoon();
				if (sg == Group) BuildTable();
				ShowOptions(2);
			}, false);
			tb.Lit = on;
			y -= OptRowH * u * 1.25f;
			BeginRows();
			OptionRow("Length", lx, y, pm, out _optTblLen, () => StepTableLength(-1), () => StepTableLength(1),
				() => { OptSet.TableLengthCm = -1; TableSetChanged(OptSet); });
			y -= OptRowH * u;
			OptionRow("Depth", lx, y, pm, out _optTblDepth, () => StepTableDepth(-5), () => StepTableDepth(5),
				() => { OptSet.TableDepthCm = DefaultTableDepthCm; TableSetChanged(OptSet); });
			y -= OptRowH * u;
			OptionRow("Height", lx, y, pm, out _optTblDrop, () => StepTableDrop(0.05f), () => StepTableDrop(-0.05f),
				() => SetTableDrop(OptSet, DefaultTableDrop));
			y -= OptRowH * u;
			OptionRow("Toward you", lx, y, pm, out _optTblFwd, () => StepTableOffset(-0.05f), () => StepTableOffset(0.05f),
				() => SetTableForward(OptSet, DefaultTableForward), "Table toward you");
			EndRows(!on);
			_optMsg.text = L("This set only.", "このセットだけの設定です。");
			UpdateTableTexts();
		}

		/// <summary>Length / depth of a set changed: save; the shown set's table is made again.</summary>
		private void TableSetChanged(StashGroup g)
		{
			if (g == Group)
			{
				SaveTable();
				BuildTable();
			}
			else SaveSoon();
			UpdateTableTexts();
		}

		private void SetTableDrop(StashGroup g, float drop)
		{
			drop = Mathf.Clamp(drop, TableDropMin, TableDropMax);
			if (g == Group)
			{
				_tableDrop = drop;
				SaveTable();
				UpdateTablePose();
			}
			else
			{
				g.TableHeightSet = true;
				g.TableHeight = -drop;
				SaveSoon();
			}
			UpdateTableTexts();
		}

		private void SetTableForward(StashGroup g, float fwd)
		{
			fwd = Mathf.Clamp(fwd, TableOffsetMin, TableOffsetMax);
			if (g == Group)
			{
				_tableOffset = fwd;
				SaveTable();
				UpdateTablePose();
			}
			else
			{
				g.TableForwardSet = true;
				g.TableForward = fwd;
				SaveSoon();
			}
			UpdateTableTexts();
		}

		private void UpdateTableTexts()
		{
			StashGroup g = OptSet;
			int len = TableLengthSetting(g);
			if (_optTblLen != null) _optTblLen.text = len > 0 ? len + " cm" : g == Group ? "AUTO (" + Mathf.RoundToInt(TableWidth() * 100f) + " cm)" : "AUTO";
			if (_optTblDepth != null) _optTblDepth.text = Mathf.RoundToInt(TableDepth(g) * 100f) + " cm";
			int hCm = -Mathf.RoundToInt(SetDrop(g) * 100f); // + = above the board's bottom edge
			if (_optTblDrop != null) _optTblDrop.text = (hCm > 0 ? "+" : "") + hCm + " cm";
			if (_optTblFwd != null) _optTblFwd.text = Mathf.RoundToInt(SetForward(g) * 100f) + " cm";
		}

		/// <summary>Length in 10 cm steps; below 40 cm it goes back to AUTO (as long as the board).</summary>
		private void StepTableLength(int dir)
		{
			StashGroup g = OptSet;
			int len = TableLengthSetting(g);
			if (len <= 0)
			{
				int auto = g == Group ? Mathf.RoundToInt(TableWidth() * 10f) * 10 : 100; // from AUTO: its length now, in 10 cm
				len = auto + dir * 10;
			}
			else len += dir * 10;
			if (len < 40) len = 0;
			len = Mathf.Min(len, 600);
			g.TableLengthCm = len > 0 ? len : -1; // this set's own (-1 = AUTO)
			TableSetChanged(g);
		}

		private void StepTableDepth(int dcm)
		{
			StashGroup g = OptSet;
			g.TableDepthCm = Mathf.Clamp(Mathf.RoundToInt(TableDepth(g) * 100f) + dcm, 20, 100); // this set's own
			TableSetChanged(g);
		}

		/// <summary>+ = table farther toward you, - = closer to (or behind) the board.</summary>
		private void StepTableOffset(float d)
		{
			StashGroup g = OptSet;
			SetTableForward(g, Mathf.Round((SetForward(g) + d) * 100f) / 100f);
		}

		/// <summary>+ = table higher, - = lower (above the board's bottom edge too).</summary>
		private void StepTableDrop(float d)
		{
			StashGroup g = OptSet;
			SetTableDrop(g, Mathf.Round((SetDrop(g) + d) * 100f) / 100f);
		}

		// ---------- options: page sets ----------

		private void BuildSetsTab(float w, float top)
		{
			float u = _ui;
			int n = Data.Groups.Count;
			_setSel = Mathf.Clamp(_setSel, 0, n - 1);
			int pages = (n + SetRowsVisible - 1) / SetRowsVisible;
			_setPage = Mathf.Clamp(_setPage, 0, Mathf.Max(0, pages - 1));
			// List (left), like the board's set list: 7 per page; green = shown on the board
			float listL = -w / 2f + 0.03f * u, listW = 0.46f * u;
			DialogSetList(listL + listW / 2f, top - 0.205f * u, listW - 0.016f * u, _setSel, _groupIndex, _setPage,
				gi => { _setSel = gi; ShowOptions(1); },
				p => { _setPage = p; ShowOptions(1); });
			float y0 = top - 0.255f * u;
			// Actions (right) on the selected set: triangles move it up / down in the list
			Vector2 isz = new Vector2(OptBtnH * u, OptBtnH * u);
			float bw = 0.26f * u;
			float ix = 0.10f * u;
			float bx = ix + isz.x / 2f + 0.02f * u + bw / 2f;
			float ry = y0;
			TriButton(new Vector3(ix, ry, -0.003f), isz, true, _setSel > 0, () => MoveGroup(_setSel, -1));
			DialogButton("ADD SET", new Vector3(bx, ry, -0.003f), new Vector2(bw, OptBtnH * u), () => { _setSel = AddGroup(); _setPage = _setSel / SetRowsVisible; ShowOptions(1); }, false);
			ry -= OptRowH * u;
			TriButton(new Vector3(ix, ry, -0.003f), isz, false, _setSel < n - 1, () => MoveGroup(_setSel, 1));
			DialogButton("RENAME", new Vector3(bx, ry, -0.003f), new Vector2(bw, OptBtnH * u), () => { _kbText = Data.Groups[_setSel].Name; _kbShift = false; _kbOpen = true; ShowOptions(1); }, false);
			ry -= OptRowH * u * 1.35f;
			float dl = ix - isz.x / 2f, dr = bx + bw / 2f;
			DialogButton("DELETE", new Vector3((dl + dr) / 2f, ry, -0.003f), new Vector2(dr - dl, OptBtnH * u), () => AskDeleteGroup(_setSel), true);
			// About the selected set (below the buttons)
			StashGroup g = Data.Groups[_setSel];
			int items = 0;
			foreach (StashPage p in g.Pages) items += p.Entries.Count;
			_optMsg.transform.localPosition = new Vector3(dl, ry - OptBtnH * u / 2f - 0.04f * u, -0.002f);
			_optMsg.anchor = TextAnchor.UpperLeft;
			_optMsg.alignment = TextAlignment.Left;
			_optMsg.text = g.Name + "\n" + g.Pages.Count + L(" page(s), ", " ページ、") + items + L(" item(s)\n", " アイテム\n") + SetCols(g) + " x " + SetRows(g) + ", " + SetScale(g) + " %"
				+ (_setSel == _groupIndex ? L("\nshown now", "\nいま表示中") : "");
		}

		/// <summary>Square window button with a triangle (up / down). Gray triangle = nothing to do.</summary>
		private BoardButton TriButton(Vector3 pos, Vector2 size, bool up, bool enabled, Action onPress)
		{
			BoardButton b = DialogButton("", pos, size, enabled ? onPress : () => { }, false);
			b.Name = up ? "TriUp" : "TriDown";
			if (_triUp == null)
			{
				float s = 0.032f * _ui;
				_triUp = ArrowMesh(s * 1.2f, s, 0, new Color(0.94f, 0.95f, 0.92f, 1f));
				_triDown = ArrowMesh(s * 1.2f, s, 2, new Color(0.94f, 0.95f, 0.92f, 1f));
				_triUpDim = ArrowMesh(s * 1.2f, s, 0, new Color(0.40f, 0.42f, 0.40f, 1f));
				_triDownDim = ArrowMesh(s * 1.2f, s, 2, new Color(0.40f, 0.42f, 0.40f, 1f));
			}
			AttachIcon(b, up ? (enabled ? _triUp : _triUpDim) : (enabled ? _triDown : _triDownDim));
			if (!enabled) b.HoverMat = b.Normal; // nothing to do: no highlight
			return b;
		}

		private void MoveGroup(int i, int delta)
		{
			int j = i + delta;
			if (j < 0 || j >= Data.Groups.Count) return;
			StashGroup shown = Group;
			StashGroup a = Data.Groups[i];
			Data.Groups[i] = Data.Groups[j];
			Data.Groups[j] = a;
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			_setSel = j;
			_setPage = j / SetRowsVisible;
			_sizeSel = _groupIndex;
			SaveSoon();
			FixOthers();
			ShowOptions(1);
		}

		private void AskDeleteGroup(int i)
		{
			if (Data.Groups.Count <= 1) { _optMsg.text = L("The last set cannot be deleted.", "最後のセットは削除できません。"); return; }
			StashGroup g = Data.Groups[i];
			if (OtherShowsGroup(g, this)) { _optMsg.text = L("\"" + g.Name + "\" is open on another board. Close it there first.", "「" + g.Name + "」はほかのボードで開いています。先にそちらで閉じてください。"); return; }
			int items = 0;
			foreach (StashPage p in g.Pages) items += p.Entries.Count;
			if (items == 0) { DeleteGroup(i); return; }
			OpenConfirm("DELETE SET", L("Delete \"" + g.Name + "\"? (" + g.Pages.Count + " page(s), " + items + " item(s))\nCannot be undone.",
				"「" + g.Name + "」を削除しますか？（" + g.Pages.Count + " ページ、アイテム " + items + " 個）\n元に戻せません。"), "DELETE",
				() => { DeleteGroup(i); if (!_closing) ShowOptions(1); }, () => ShowOptions(1));
		}

		private void DeleteGroup(int i)
		{
			if (Data.Groups.Count <= 1 || i < 0 || i >= Data.Groups.Count) return;
			StashGroup g = Data.Groups[i];
			bool shownDeleted = i == _groupIndex;
			StashGroup shown = Group;
			Data.Groups.RemoveAt(i);
			StashBoardPlugin.Log.LogInfo("Deleted page set " + g.Name + ".");
			_setSel = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
			_setPage = _setSel / SetRowsVisible;
			if (shownDeleted)
			{
				// The shown set is gone: show the next one (its size may differ, so rebuild the board)
				DiscardShownItems();
				int ng = Mathf.Clamp(i, 0, Data.Groups.Count - 1);
				Data.CurrentGroup = ng;
				_sizeSel = ng;
				SaveSoon();
				_groupIndex = ng;
				Rebuild(_modal == ModalKind.Options, ng, Data.Groups[ng].LastPage);
				return;
			}
			_groupIndex = Data.Groups.IndexOf(shown);
			Data.CurrentGroup = _groupIndex;
			_sizeSel = _groupIndex;
			SaveSoon();
			FixOthers();
			UpdateTexts();
			if (_modal == ModalKind.Options) ShowOptions(1);
		}

		// ---------- options: keyboard for set names ----------

		private static readonly string[] KeyRows = { "1234567890", "QWERTYUIOP", "ASDFGHJKL-", "ZXCVBNM_.!" };

		private void BuildKeyboard(float w, float top, float h)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			TextMesh cap = DialogText("KbCaption", new Vector3(lx, top - 0.225f * u, -0.002f), 0.0026f * u, TextAnchor.MiddleLeft);
			cap.text = "New name for " + Data.Groups[_setSel].Name + ":";
			cap.color = new Color(0.70f, 0.73f, 0.78f, 1f);
			_kbField = DialogText("KbField", new Vector3(lx, top - 0.285f * u, -0.002f), 0.0042f * u, TextAnchor.MiddleLeft);
			float key = 0.068f * u, gap = 0.008f * u, kh = 0.058f * u;
			float y = top - 0.36f * u;
			foreach (string row in KeyRows)
			{
				float x = -(row.Length * key + (row.Length - 1) * gap) / 2f + key / 2f;
				foreach (char ch in row)
				{
					char c = ch;
					DialogButton(KeyLabel(c), new Vector3(x, y, -0.003f), new Vector2(key, kh), () => TypeKey(c), false);
					x += key + gap;
				}
				y -= kh + gap;
			}
			// SHIFT | SPACE | DEL | CLEAR, side by side without overlapping
			float[] widths = { 0.15f * u, 0.30f * u, 0.12f * u, 0.15f * u };
			string[] labels = { "SHIFT", "SPACE", "DEL", "CLEAR" };
			float total = gap * (widths.Length - 1);
			foreach (float wd in widths) total += wd;
			float sxk = -total / 2f;
			for (int k = 0; k < widths.Length; k++)
			{
				float cx = sxk + widths[k] / 2f;
				Action act;
				switch (k)
				{
					case 0: act = () => { _kbShift = !_kbShift; ShowOptions(1); }; break;
					case 1: act = () => TypeKey(' '); break;
					case 2: act = () => { if (_kbText.Length > 0) _kbText = _kbText.Substring(0, _kbText.Length - 1); UpdateKbField(); }; break;
					default: act = () => { _kbText = ""; UpdateKbField(); }; break;
				}
				BoardButton kbb = DialogButton(labels[k], new Vector3(cx, y, -0.003f), new Vector2(widths[k], kh), act, false);
				if (k == 0) kbb.Lit = _kbShift;
				sxk += widths[k] + gap;
			}
			// OK / CANCEL at the bottom (no CLOSE while typing)
			DialogButton("OK", new Vector3(-0.15f * u, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), ApplyRename, false);
			DialogButton("CANCEL", new Vector3(0.15f * u, -h / 2f + 0.06f * u, -0.003f), new Vector2(0.26f * u, OptBtnH * u), () => { _kbOpen = false; ShowOptions(1); }, false);
			_optMsg.text = "";
			UpdateKbField();
		}

		private string KeyLabel(char c)
		{
			return char.IsLetter(c) && !_kbShift ? char.ToLowerInvariant(c).ToString() : c.ToString();
		}

		private void TypeKey(char c)
		{
			if (_kbText.Length >= 16) return;
			_kbText += char.IsLetter(c) && !_kbShift ? char.ToLowerInvariant(c) : c;
			UpdateKbField();
		}

		private void UpdateKbField()
		{
			if (_kbField != null) _kbField.text = _kbText + "_";
		}

		private void ApplyRename()
		{
			string name = _kbText.Trim();
			if (name.Length == 0) { if (_optMsg != null) _optMsg.text = L("Enter a name.", "名前を入力してください。"); return; }
			Data.Groups[_setSel].Name = name;
			SaveSoon();
			FixOthers(); // their set name
			_kbOpen = false;
			UpdateTexts();
			ShowOptions(1);
		}

		/// <summary>While a window is open, the shown items (and their parts) cannot be picked up.</summary>
		private void SetItemsLocked(bool locked)
		{
			if (locked)
			{
				foreach (Displayed d in _displayed.Values) LockItem(d.Obj);
			}
			else
			{
				foreach (FVRPhysicalObject p in _lockedByUs) if (p != null) p.IsPickUpLocked = false;
				_lockedByUs.Clear();
			}
		}

		private void LockItem(FVRPhysicalObject o)
		{
			if (o == null) return;
			foreach (FVRPhysicalObject p in o.GetComponentsInChildren<FVRPhysicalObject>(true))
			{
				if (p == null || p.IsPickUpLocked) continue;
				p.IsPickUpLocked = true;
				_lockedByUs.Add(p);
			}
		}

		private void Flash(string text, float secs = 2.5f)
		{
			if (IsMini && _miniParent != null)
			{
				_miniParent.Flash(text, secs); // shown on the board's top display
				return;
			}
			_flashText = text;
			_flashUntil = Time.unscaledTime + secs;
		}

		private void ShowPage(int index)
		{
			_pageIndex = Mathf.Clamp(index, 0, Group.Pages.Count - 1);
			if (!IsMini && (Group.LastPage != _pageIndex || Data.CurrentGroup != _groupIndex))
			{
				Group.LastPage = _pageIndex;
				Data.CurrentGroup = _groupIndex;
				MarkDirty(10f); // only which page was open: flipping pages should not write the file every time
			}
			_loadToken++;
			ClearSlots();
			_groupRef = Group;
			_pageRef = Page;
			DropKeptElsewhere(Page, this); // another board keeps it hidden: its copy goes, this one loads it
			PruneKept();
			KeptPage kp = TakeKept(Page);
			List<StashEntry> toLoad = new List<StashEntry>();
			int restored = 0, away = 0;
			foreach (StashEntry e in Page.Entries)
			{
				if (HolderElsewhere(e) != null)
				{
					ShowAway(e); // another board shows this page and has the item
					away++;
					continue;
				}
				KeptItem k = kp != null ? kp.Items.Find(x => x.D.Entry == e) : null;
				if (k != null && RestoreKept(k)) { kp.Items.Remove(k); restored++; continue; }
				SetSlot(e, SlotState.Loading);
				toLoad.Add(e);
			}
			if (kp != null) DestroyKept(kp); // items no longer on the page (or moved) while it was hidden
			Perf.Note("showed page " + (_pageIndex + 1) + " (" + restored + " kept, " + toLoad.Count + " to load" + (away > 0 ? ", " + away + " on another board" : "") + ")");
			FlashSource(restored, toLoad);
			StartCoroutine(LoadPage(_loadToken, toLoad, restored));
			StartPreload(); // around this page (waits until it has loaded)
			UpdateTexts();
		}

		/// <summary>
		/// Remove every shown item from the scene. Items are re-scanned first so changes made on the board
		/// (magazine pulled out, etc.) are kept - except items that did not load completely, whose stored data is kept as is.
		/// </summary>
		private void HidePage()
		{
			HidePage(false);
		}

		/// <summary>leavingSet: switching to another set: this page is where the set opens next time (kept with Last page of each set).</summary>
		private void HidePage(bool leavingSet)
		{
			_loadToken++;
			_loading = false;
			bool changed = false;
			StashPage leaving = Data != null && _groupRef != null && _pageRef != null && (_ammoSlot || Data.Groups.Contains(_groupRef)) && _groupRef.Pages.Contains(_pageRef) ? _pageRef : null;
			// another board showing this page gets its items when this one leaves it or closes
			Board heir = !_noHandover && !_closingAll ? SharerOf(leaving, this) : null;
			List<Displayed> give = new List<Displayed>();
			// KEEP PAGES: the items of the page you leave stay, hidden, and come back at once
			KeptPage kp = null;
			if (StashBoardPlugin.KeepPages.Value && !IsMini && !_closing && heir == null && leaving != null)
				kp = new KeptPage { Page = leaving, Group = _groupRef, Layout = LayoutKey(), Used = Time.unscaledTime,
					Pinned = leavingSet && StashBoardPlugin.OnePerSet.Value };
			System.Diagnostics.Stopwatch hideWatch = _displayed.Count > 0 ? System.Diagnostics.Stopwatch.StartNew() : null;
			int rescans = 0, rescanChanged = 0;
			foreach (Displayed d in new List<Displayed>(_displayed.Values))
			{
				if (d.Obj == null) continue;
				ReleaseHandsFrom(d.Obj);
				if (!d.Lossy)
				{
					rescans++;
					if (Rescan(d)) { changed = true; rescanChanged++; }
				}
				// only items that have settled (their parts built, size checked); others load again
				bool ready = leaving != null && Settled(d) && leaving.Entries.Contains(d.Entry);
				if (ready && heir != null && !InHand(d)) give.Add(d);
				else if (ready && kp != null) KeepItem(kp, d);
				else DestroyShown(d.Obj);
			}
			if (kp != null && kp.Items.Count > 0)
			{
				KeptPage old = _kept.Find(x => x.Page == kp.Page);
				if (old != null) { DestroyKept(old); _kept.Remove(old); }
				if (kp.Pinned) foreach (KeptPage o in _kept) if (o.Group == kp.Group) o.Pinned = false; // one per set: where it opens now
				_kept.Add(kp);
				TrimKept();
			}
			if (hideWatch != null) Perf.Note("left the page: " + rescans + " item(s) re-read (" + rescanChanged + " changed) in " + hideWatch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms"
				+ (kp != null ? ", " + kp.Items.Count + " kept" : "") + (give.Count > 0 ? ", " + give.Count + " for another board" : ""));
			_displayed.Clear();
			_displayedByObj.Clear();
			ClearSlots();
			_pageRef = null;
			if (changed) SaveSoon(); // an item changed while shown (magazine out etc.)
			if (give.Count > 0) heir.AdoptAll(give, this);
			if (leaving != null)
				foreach (Board b in All)
					if (b != null && b != this && !b._closing && b._pageRef == leaving)
					{
						b._syncAt = 0f; // loads the rest
						b._syncDue = true;
					}
		}

		// ---------- more than one board (the same page on several: Shared.cs) ----------

		private StashGroup _groupRef;   // what this board shows (the indices move when sets / pages are added, moved, deleted)
		private StashPage _pageRef;     // null while no page is shown
		private bool _noHandover;       // rebuilding: the page stays with this board
		private bool _preloadElsewhere;     // another board does the preloading

		/// <summary>Other boards keeping page p hidden drop their copy (this board loads it; two copies would be two of each item).</summary>
		private static void DropKeptElsewhere(StashPage p, Board except)
		{
			foreach (Board b in All)
			{
				if (b == null || b == except) continue;
				KeptPage kp = b._kept.Find(x => x.Page == p);
				if (kp == null) continue;
				b.DestroyKept(kp);
				b._kept.Remove(kp);
			}
		}

		private static bool OtherShowsGroup(StashGroup g, Board except)
		{
			foreach (Board b in All)
				if (b != null && b != except && !b._closing && b._groupRef == g) return true;
			return false;
		}

		/// <summary>Sets or pages were added, moved or deleted: the other boards find what they show again.</summary>
		private void FixOthers()
		{
			foreach (Board b in new List<Board>(All))
				if (b != null && b != this && !b._closing) b.FixIndices();
		}

		private void FixIndices()
		{
			if (_groupRef == null || _ammoSlot) return;
			int gi = Data.Groups.IndexOf(_groupRef);
			if (gi < 0)
			{
				// its set is gone (only when nothing of it was shown here): the first set
				HidePage();
				Rebuild(false, 0, Data.Groups[0].LastPage);
				return;
			}
			_groupIndex = gi;
			int pi = _pageRef != null ? _groupRef.Pages.IndexOf(_pageRef) : -1;
			if (pi < 0)
			{
				HidePage();
				ShowPage(Mathf.Clamp(_pageIndex, 0, Group.Pages.Count - 1));
				return;
			}
			_pageIndex = pi;
			UpdateTexts();
		}

		/// <summary>The size of set g changed: other boards showing it are built again.</summary>
		private void RebuildOthersShowing(StashGroup g)
		{
			foreach (Board b in new List<Board>(All))
				if (b != null && b != this && !b._closing && b._groupRef == g) b.Rebuild(false);
		}

		private void ReleaseHandsFrom(FVRPhysicalObject o)
		{
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return;
			foreach (FVRViveHand hand in mm.Hands)
			{
				if (hand == null) continue;
				FVRInteractiveObject ci = hand.CurrentInteractable;
				if (ci != null && ci.transform.IsChildOf(o.transform)) hand.EndInteractionIfHeld(ci);
			}
		}

		private readonly HashSet<string> _modMissing = new HashSet<string>();      // not loaded: a part's mod is missing
		private static readonly HashSet<string> _loggedModMissing = new HashSet<string>(); // said once per game session

		/// <summary>Parts the game does not know (their mod is not installed); empty if all are there or it cannot tell.</summary>
		private static List<string> AbsentParts(VaultFile vf)
		{
			List<string> absent = new List<string>();
			if (IM.OD == null || IM.OD.Count == 0) return absent;
			foreach (string id in ElementIds(vf))
				if (!string.IsNullOrEmpty(id) && !IM.OD.ContainsKey(id) && !absent.Contains(id)) absent.Add(id);
			return absent;
		}

		private static List<string> ElementIds(VaultFile vf)
		{
			List<string> ids = new List<string>();
			if (vf == null || vf.Objects == null) return ids;
			foreach (VaultObject vo in vf.Objects)
				if (vo != null && vo.Elements != null)
					foreach (VaultElement el in vo.Elements) if (el != null) ids.Add(el.ObjectID);
			return ids;
		}

		/// <summary>
		/// Spawns the page's items, several at once (Items at once): the game's loader waits at least a frame for every
		/// part of an item, so one after another a full page took seconds. A new one starts every frame at most, so the
		/// items do not all appear in the same frame.
		/// </summary>
		private IEnumerator LoadPage(int token, List<StashEntry> list, int restored)
		{
			long memStart = list.Count > 0 ? Perf.Now() : -1;
			bool finished = false;
			try
			{
				IEnumerator inner = LoadPageInner(token, list, restored);
				while (inner.MoveNext()) yield return inner.Current;
				finished = token == _loadToken;
			}
			finally
			{
				// left early: what it took so far still counts (a finished page counts itself)
				if (!finished && memStart > 0) { long m = Perf.Now(); if (m > 0) Budget.Add(m - memStart); }
			}
		}

		private bool _waitingMods;

		private IEnumerator LoadPageInner(int token, List<StashEntry> list, int restored)
		{
			_loading = true;
			if (list.Count > 0 && !Loaders.Ready())
			{
				// mods still loading: their items would look missing (or come without some parts)
				_waitingMods = true;
				float w0 = Time.realtimeSinceStartup;
				while (!Loaders.Ready() && Time.realtimeSinceStartup - w0 < 180f)
				{
					yield return null;
					if (token != _loadToken) { _waitingMods = false; yield break; }
				}
				_waitingMods = false;
				StashBoardPlugin.Log.LogInfo("Page waited " + (Time.realtimeSinceStartup - w0).ToString("0.0", CultureInfo.InvariantCulture) + " s for the mods to finish loading.");
			}
			UpdateTexts();
			float t0 = Time.realtimeSinceStartup;
			long mem0 = list.Count > 0 ? Perf.Now() : -1;
			bool measure = StashBoardPlugin.MBOnCards.Value; // MB on cards: one at a time, each measured
			int parallel = measure ? 1 : Mathf.Clamp(StashBoardPlugin.ItemsAtOnce.Value, 1, 16);
			List<SpawnRequest> running = new List<SpawnRequest>();
			int count = 0;

			// Not while the game itself is loading a vault file (a scene save). If its flag stays on (a load that
			// failed earlier never cleared it), go on after a while. Our own loads set it too, so only checked here.
			// Our own spawns still under way (a page left while loading, a load that timed out) also set it: those
			// are waited for until they arrive (they do finish), only the rest counts toward the 20 s.
			float busy = 0f;
			while (GM.IsLoadingVaultFile && busy < 20f)
			{
				yield return null;
				if (token != _loadToken) yield break;
				PruneInFlight();
				if (_inFlight.Count == 0) busy += Time.unscaledDeltaTime;
			}
			if (busy >= 20f)
				StashBoardPlugin.Log.LogWarning("The game's vault loader has been busy for 20 s (probably a load that failed earlier). Loading the page anyway.");

			foreach (StashEntry e in list)
			{
				if (token != _loadToken) { Abandon(running); yield break; }
				if (!Page.Entries.Contains(e) || !LoadingHere(e)) continue; // gone, or with another board now
				bool modular = LooksModular(e);
				float waited = 0f;
				while (Reap(running) >= parallel || SpawnBlocked(modular) || SpawningNow(e))
				{
					yield return null;
					waited += Time.unscaledDeltaTime;
					if (token != _loadToken) { Abandon(running); yield break; }
				}
				if (waited >= 1f && (modular || SpawningNow(e)))
					StashBoardPlugin.Detail("Waited " + waited.ToString("0.0", CultureInfo.InvariantCulture) + " s for other items to finish loading before " + e.DisplayName + ".");
				if (!LoadingHere(e) || _onDemand.Contains(e.Id)) continue;
				long m0 = measure ? Perf.Now() : -1;
				SpawnRequest req = StartSpawn(e, token);
				if (req == null) continue;
				running.Add(req);
				count++;
				if (measure)
				{
					while (Reap(running) > 0)
					{
						yield return null;
						if (token != _loadToken) { Abandon(running); yield break; }
					}
					// what it loads just after it appears (parts built by its scripts) counts too
					yield return null;
					yield return null;
					if (token != _loadToken) yield break;
					long m1 = Perf.Now();
					if (m0 > 0 && m1 > 0 && !_itemMeasured.ContainsKey(e.Id)) _itemMeasured[e.Id] = Math.Max(0L, m1 - m0);
					RefreshMbText(e);
					continue;
				}
				yield return null;
			}
			while (Reap(running) > 0)
			{
				yield return null;
				if (token != _loadToken) { Abandon(running); yield break; }
			}
			if (token == _loadToken)
			{
				_loading = false;
				UpdateTexts();
				float secs = Time.realtimeSinceStartup - t0;
				long mem1 = mem0 > 0 ? Perf.Now() : -1;
				long delta = mem0 > 0 && mem1 > 0 ? mem1 - mem0 : -1;
				if (delta > 0 && count > 0) Budget.Add(delta);
				_lastLoad = count + " loaded" + (restored > 0 ? ", " + restored + " kept" : "") + " in " + secs.ToString("0.00", CultureInfo.InvariantCulture) + " s"
					+ (delta >= 0 && count > 0 ? ", memory " + Perf.DeltaMB(delta) : "");
				StashBoardPlugin.Log.LogInfo("Page loaded: " + count + " item(s) in " + secs.ToString("0.00", CultureInfo.InvariantCulture)
					+ " s (" + parallel + " at a time)" + (restored > 0 ? ", " + restored + " kept item(s) shown again" : "")
					+ (delta >= 0 && count > 0 ? ", memory " + Perf.DeltaMB(delta) : "") + "; StashBoard total " + Budget.Text() + ".");
			}
		}

		private static int _unlockedCount; // stored items repaired this session (see VaultFlags)

		// Items any board started spawning that have not arrived yet (also ones whose page was left or that timed out:
		// the game's loader still finishes them).
		private static readonly List<SpawnRequest> _inFlight = new List<SpawnRequest>();
		private const float InFlightForgetSecs = 180f; // a spawn that never arrives (the loader failed) stops counting

		private static void PruneInFlight()
		{
			float now = Time.realtimeSinceStartup;
			_inFlight.RemoveAll(r => r == null || r.Done || now - r.Started > InFlightForgetSecs);
			if (_spawnFiles.Count > 0)
			{
				List<VaultFile> old = null;
				foreach (KeyValuePair<VaultFile, SpawnRequest> kv in _spawnFiles)
					if (kv.Value == null || kv.Value.Done || now - kv.Value.Started > InFlightForgetSecs) (old ?? (old = new List<VaultFile>())).Add(kv.Key);
				if (old != null) foreach (VaultFile f in old) _spawnFiles.Remove(f);
			}
		}

		// ---------- the game's loader building StashBoard's items (MountFix) ----------

		private static readonly Dictionary<VaultFile, SpawnRequest> _spawnFiles = new Dictionary<VaultFile, SpawnRequest>();
		private static readonly HashSet<string> _loggedMountFix = new HashSet<string>();

		/// <summary>Is the game's loader building this file for StashBoard?</summary>
		internal static bool IsOurSpawn(VaultFile f)
		{
			return f != null && _spawnFiles.ContainsKey(f);
		}

		internal static void NoteMountFix(VaultFile f, string what)
		{
			SpawnRequest req;
			if (f == null || !_spawnFiles.TryGetValue(f, out req) || req == null) return;
			if (req.MountFixes == null) req.MountFixes = new List<string>();
			req.MountFixes.Add(what);
		}

		/// <summary>
		/// The game's loader stopped with an error while building one of StashBoard's items (MountFix caught it): what it
		/// had made is removed, the slot shows the error, and the board stops waiting for it. The stored data is kept.
		/// </summary>
		internal static void SpawnFailed(VaultFile f, Exception ex, List<GameObject> objs)
		{
			SpawnRequest req = null;
			if (f != null && _spawnFiles.TryGetValue(f, out req)) _spawnFiles.Remove(f);
			if (objs != null) foreach (GameObject g in objs) if (g != null) Destroy(g);
			string name = req != null && req.Entry != null ? req.Entry.DisplayName : "An item";
			StashBoardPlugin.Log.LogWarning(name + ": the game's loader stopped with an error while putting it together ("
				+ (ex != null ? ex.GetType().Name + ": " + ex.Message : "?") + "). It is not shown; the stored data is kept.");
			if (ex != null) StashBoardPlugin.Detail("Loader error for " + name + ": " + ex);
			if (req == null) return;
			req.Done = true;
			_inFlight.Remove(req);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			Board b = req.Owner;
			if (b != null) b.ReleaseShim(req);
			else if (req.Shim != null) SpawnerIdShim.Revert(req.Shim);
			if (req.Vise)
			{
				if (b != null) b.ViseLoaderFailed(req);
				return;
			}
			if (req.Taking != null)
			{
				if (b == null) return;
				b.TakeDone(req.Taking);
				b.Flash(L("Could not load " + name, name + " を読み込めませんでした"));
				return;
			}
			try
			{
				if (b != null && !b._closing && !req.Abandoned && req.Token == b._loadToken && b.Page != null && b.Page.Entries.Contains(req.Entry))
					b.SetSlot(req.Entry, SlotState.Error);
			}
			catch (Exception) { }
		}

		private static void LogMountFixes(SpawnRequest req)
		{
			if (req.MountFixes == null || req.MountFixes.Count == 0) return;
			string list = string.Join("; ", req.MountFixes.ToArray());
			if (_loggedMountFix.Add(req.Entry.Id))
				StashBoardPlugin.Log.LogInfo(req.Entry.DisplayName + ": " + req.MountFixes.Count + " part(s) put on the mount at the place they were stored"
					+ " (the gun's list of mounts differs from when it was stored): " + list + ".");
			else StashBoardPlugin.Detail(req.Entry.DisplayName + ": mounts fixed again: " + list + ".");
		}

		/// <summary>
		/// Modular Workshop guns are spawned one at a time: with ModulWorkshop Optimizer their parts' files load while
		/// the gun is being built. (Sights on other rails turned out to come from the gun's list of mounts differing
		/// from when it was stored, see MountFix; this is kept as a precaution, it costs little.)
		/// So a modular gun waits until nothing else is spawning, and nothing starts while one is.
		/// </summary>
		private static bool SpawnBlocked(bool modular)
		{
			PruneInFlight();
			if (_inFlight.Count == 0) return false;
			if (modular) return true;
			foreach (SpawnRequest r in _inFlight) if (r.Modular) return true;
			return false;
		}

		/// <summary>A stored item that has Modular Workshop parts (its data has "Modul..." flags).</summary>
		private static bool LooksModular(StashEntry e)
		{
			return e != null && e.VaultJson != null && e.VaultJson.IndexOf("\"Modul", StringComparison.Ordinal) >= 0;
		}

		/// <summary>Is this item still being spawned (by any board)?</summary>
		private static bool SpawningNow(StashEntry e)
		{
			PruneInFlight();
			foreach (SpawnRequest r in _inFlight) if (r.Entry != null && r.Entry.Id == e.Id) return true;
			return false;
		}

		/// <summary>Starts spawning one stored item; null if it could not be started (its slot shows the error).</summary>
		private SpawnRequest StartSpawn(StashEntry e, int token, bool allowHeavy = false)
		{
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Bad data for " + e.DisplayName + ": " + ex.Message); }
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0)
			{
				SetSlot(e, SlotState.Error);
				return null;
			}
			// Saved locked (earlier versions stored the board's own "cannot be picked up" when a page was left with a window open):
			// it would come back so that it cannot be taken. Stored again without it.
			bool pickupWasOn;
			if (VaultFlags.Clean(vf, out pickupWasOn) && pickupWasOn)
			{
				e.VaultJson = JsonUtility.ToJson(vf);
				MarkDirty(5f);
				_unlockedCount++;
				if (_unlockedCount <= 3 || _unlockedCount % 25 == 0)
					StashBoardPlugin.Log.LogInfo("Repaired: " + e.DisplayName + " was stored as 'cannot be picked up' (saved by an earlier version while a window was open); stored again without it (" + _unlockedCount + " so far).");
			}
			// A part's mod is not installed: not loaded at all. Shown it would come without that part, and taken out
			// and stored again it would lose it for good. The stored data stays as it is.
			List<string> absent = AbsentParts(vf);
			ModularParts.AddMissing(vf, absent);
			foreach (string id in ElementIds(vf)) ModNames.Learn(id);
			if (absent.Count > 0)
			{
				_missingParts[e.Id] = absent;
				_modMissing.Add(e.Id);
				SetSlot(e, SlotState.MissingParts);
				RefreshMbText(e); // nothing to measure
				if (_loggedModMissing.Add(e.Id))
					StashBoardPlugin.Log.LogWarning(e.DisplayName + ": not loaded, missing mod(s): " + string.Join(", ", MissingMods(absent).ToArray())
						+ " (parts " + string.Join(", ", absent.ToArray()) + "). The stored data is kept.");
				return null;
			}

			if (StashBoardPlugin.MBOnCards.Value) NoteItemData(e, vf);

			// Use icons: a large item waits as a picture until it is pressed; Modular as icons: every Modular Workshop gun does
			if (!allowHeavy && !_ammoSlot)
			{
				bool whole;
				long hb;
				if (WaitsAsIcon(e, vf, out hb, out whole))
				{
					_heavyBytes[e.Id] = hb;
					if (whole) _heavyWhole.Add(e.Id); else _heavyWhole.Remove(e.Id);
					ShowIcon(e);
					RefreshMbText(e);
					return null;
				}
			}

			SpawnRequest req = new SpawnRequest { Entry = e, Token = token, Started = Time.realtimeSinceStartup, Modular = LooksModular(e), Owner = this, File = vf };
			Transform slotT = SlotAnchor(e);
			req.Anchor = new GameObject("StashBoard_SpawnPoint");
			req.Anchor.transform.position = slotT.position;
			req.Anchor.transform.rotation = slotT.rotation;
			List<string> before = ElementIds(vf);
			req.Shim = SpawnerIdShim.Apply(vf);
			_pendingShims.Add(req.Shim);
			string err = null;
			bool ok = false;
			_spawnFiles[vf] = req; // before: the loader may start right away
			try
			{
				ok = VaultSystem.SpawnVaultFile(vf, req.Anchor.transform, true, false, false, out err, new Vector3(0f, 0f, -0.1f),
					new VaultSystem.ReturnObjectListDelegate(objs => OnSpawned(req, objs)), false, -1);
			}
			catch (Exception ex)
			{
				err = ex.Message;
			}

			// The game's loader removes parts it cannot spawn from the file it was given: compare.
			List<string> after = ElementIds(vf);
			if (after.Count < before.Count)
			{
				req.Lossy = true;
				foreach (string id in after) before.Remove(id);
				req.Missing.AddRange(before);
				StashBoardPlugin.Log.LogWarning(e.DisplayName + ": these parts could not be loaded (mod missing?): " + string.Join(", ", before.ToArray()) + ". The stored data is kept complete.");
			}

			if (!ok)
			{
				_spawnFiles.Remove(vf);
				ReleaseShim(req);
				if (req.Anchor != null) Destroy(req.Anchor);
				StashBoardPlugin.Log.LogWarning("Could not spawn " + e.DisplayName + " (" + e.ItemID + "): " + err + ". The data is kept.");
				SetSlot(e, SlotState.Error);
				return null;
			}
			if (!req.Done) _inFlight.Add(req);
			return req;
		}

		// A modular gun whose parts load with it (ModulWorkshop Optimizer) can take 30 s and more the first time
		private const float SpawnTimeoutSecs = 90f;

		/// <summary>Drops finished requests (and ones that timed out) from the list; returns how many are still loading.</summary>
		private int Reap(List<SpawnRequest> running)
		{
			for (int i = running.Count - 1; i >= 0; i--)
			{
				SpawnRequest req = running[i];
				if (req.Done) { running.RemoveAt(i); continue; }
				if (req.Abandoned) { running.RemoveAt(i); continue; } // given to another board
				if (Time.realtimeSinceStartup - req.Started < SpawnTimeoutSecs) continue;
				req.Abandoned = true;
				ReleaseShim(req);
				StashBoardPlugin.Log.LogWarning("Spawning " + req.Entry.DisplayName + " timed out. The data is kept.");
				SetSlot(req.Entry, SlotState.Error);
				running.RemoveAt(i);
			}
			return running.Count;
		}

		/// <summary>The page was left: items still loading are removed when they arrive (OnSpawned).</summary>
		private static void Abandon(List<SpawnRequest> running)
		{
			foreach (SpawnRequest req in running) req.Abandoned = true;
			running.Clear();
		}

		// ---------- performance: kept pages ----------

		private class KeptItem
		{
			public Displayed D;
			public int X, Y, W, H;
			public Quaternion Rot;
			public List<FVRPhysicalObject> Contents = new List<FVRPhysicalObject>(); // a bag's contents (not its children)
		}

		private class KeptPage
		{
			public StashPage Page;
			public StashGroup Group;
			public bool Pinned; // the page its set opens on (Last page of each set): let go last
			public string Layout;
			public float Used;
			public List<KeptItem> Items = new List<KeptItem>();
		}

		private readonly List<KeptPage> _kept = new List<KeptPage>();
		private string _lastLoad = "";

		/// <summary>Kept items stand where they stood: only valid on a board of the same size.</summary>
		private string LayoutKey()
		{
			return _cols + "x" + _rows + "@" + _cs.ToString("0.0000", CultureInfo.InvariantCulture) + "/" + _scale.ToString("0.000", CultureInfo.InvariantCulture);
		}

		private void KeepItem(KeptPage kp, Displayed d)
		{
			StashEntry e = d.Entry;
			KeptItem k = new KeptItem { D = d, X = e.X, Y = e.Y, W = e.W, H = e.H, Rot = e.LocalRot };
			foreach (FVRPhysicalObject c in ContentsOf(d.Obj))
				if (c != null && !c.transform.IsChildOf(d.Obj.transform)) { k.Contents.Add(c); c.gameObject.SetActive(false); }
			d.Obj.gameObject.SetActive(false); // stays in _lockedByUs if a window is open: unlocked when it closes
			kp.Items.Add(k);
		}

		/// <summary>Shows a kept item again; false (and the item removed) if it cannot be used any more.</summary>
		private bool RestoreKept(KeptItem k)
		{
			Displayed d = k.D;
			StashEntry e = d.Entry;
			if (d.Obj == null || k.X != e.X || k.Y != e.Y || k.W != e.W || k.H != e.H || Quaternion.Angle(k.Rot, e.LocalRot) > 0.5f)
			{
				DestroyKeptItem(k);
				return false;
			}
			foreach (FVRPhysicalObject c in k.Contents) if (c != null) c.gameObject.SetActive(true);
			d.Obj.gameObject.SetActive(true);
			_displayed[e.Id] = d;
			_displayedByObj[d.Obj] = d;
			RegisterParts(d.Obj);
			if (_modal != ModalKind.None) LockItem(d.Obj);
			SetSlot(e, d.Lossy || _missingParts.ContainsKey(e.Id) ? SlotState.MissingParts : SlotState.Loaded);
			RefreshCountText(e);
			SetCardTextDepth(e, d.FrontZ);
			if (ItemState.ApplicableParts(e.Parts) > 0) StartCoroutine(ReapplyParts(d)); // a script may have reset a stock when shown again
			return true;
		}

		private KeptPage TakeKept(StashPage page)
		{
			KeptPage kp = _kept.Find(x => x.Page == page);
			if (kp == null) return null;
			_kept.Remove(kp);
			if (kp.Layout != LayoutKey()) { DestroyKept(kp); return null; }
			return kp;
		}

		private void DestroyKeptItem(KeptItem k)
		{
			foreach (FVRPhysicalObject c in k.Contents) if (c != null) Destroy(c.gameObject);
			if (k.D != null && k.D.Obj != null)
			{
				_lockedByUs.Remove(k.D.Obj);
				Destroy(k.D.Obj.gameObject);
			}
		}

		private void DestroyKept(KeptPage kp)
		{
			foreach (KeptItem k in kp.Items) DestroyKeptItem(k);
			kp.Items.Clear();
		}

		private void ClearKept()
		{
			foreach (KeptPage kp in _kept) DestroyKept(kp);
			_kept.Clear();
		}

		/// <summary>
		/// At most How many pages (pages a set opens on not counted): the one left longest ago goes first.
		/// Not limited by memory: what their items' models take stays loaded anyway; keeping them adds only the items themselves.
		/// </summary>
		private void TrimKept()
		{
			int max = Mathf.Clamp(StashBoardPlugin.PagesKept.Value, 1, 20);
			while (true)
			{
				int unpinned = 0;
				foreach (KeptPage kp in _kept) if (!kp.Pinned) unpinned++;
				if (unpinned <= max) break;
				KeptPage oldest = null;
				foreach (KeptPage kp in _kept)
					if (!kp.Pinned && (oldest == null || kp.Used < oldest.Used)) oldest = kp;
				if (oldest == null) break;
				DestroyKept(oldest);
				_kept.Remove(oldest);
			}
		}

		/// <summary>
		/// Preload pauses while Windows has less than this much memory left for programs (commit: RAM + page file).
		/// What crashes the game is running out of that, whoever loaded the data; the pages in range decide how much it loads.
		/// </summary>
		private const long PreloadStopBytes = 3L * Perf.OneGB;

		private static bool PcMemoryLow()
		{
			return Perf.Low(PreloadStopBytes); // unknown: not low
		}

		/// <summary>Pages that were deleted (or their set): their kept items go.</summary>
		private void PruneKept()
		{
			if (_kept.Count == 0) return;
			HashSet<StashPage> live = new HashSet<StashPage>();
			foreach (StashGroup g in Data.Groups) if (g != null && g.Pages != null) foreach (StashPage p in g.Pages) live.Add(p);
			for (int i = _kept.Count - 1; i >= 0; i--)
				if (!live.Contains(_kept[i].Page)) { DestroyKept(_kept[i]); _kept.RemoveAt(i); }
		}

		private int KeptItemCount()
		{
			int n = 0;
			foreach (KeptPage kp in _kept) n += kp.Items.Count;
			return n;
		}

		// ---------- performance: preload ----------

		private int _preloadToken;
		private int _preloadDone, _preloadTotal;
		private string _preloadInfo = "";

		/// <summary>PRELOAD: load the models of the items on the set's other pages in the background (one per frame at most).</summary>
		// what Preload loaded this game session (it stays in memory) and which item types it already did
		private static long _preloadBytes;
		private static readonly HashSet<string> _preloadedIds = new HashSet<string>();
		private static readonly HashSet<string> _preloadFresh = new HashSet<string>(); // loaded by preload (were not in memory before)
		private int _preloadPct = -1;       // of what is in range now: loaded ahead (-1 = not known yet)
		private bool _preloadAtLimit;

		private void StartPreload()
		{
			if (IsMini) return; // the side panel's small page view leaves preloading to the board
			foreach (Board b in All) if (b != null && b != this) b.StopPreload(); // the board used last preloads
			_preloadElsewhere = false;
			_preloadToken++;
			_preloadDone = _preloadTotal = 0;
			_preloadInfo = "";
			_preloadAtLimit = false; // the last percentage stays until the new range is known
			if (!StashBoardPlugin.Preload.Value || _closing || Data == null || _groupIndex < 0 || _groupIndex >= Data.Groups.Count) return;
			StartCoroutine(PreloadRoutine(_preloadToken, Group, _pageIndex));
		}

		private void StopPreload()
		{
			_preloadToken++;
			_preloadDone = _preloadTotal = 0;
			_preloadInfo = "";
			_preloadAtLimit = false;
			_preloadElsewhere = true;
		}

		/// <summary>Pages to load ahead, nearest first: around the shown page, then (Other sets) where every other set opens.</summary>
		private List<StashPage> PreloadPages(StashGroup g, int center, out int otherSets)
		{
			List<StashPage> pages = new List<StashPage>();
			otherSets = 0;
			int r = Mathf.Clamp(StashBoardPlugin.PagesAround.Value, 0, 10);
			for (int d = 1; d <= r; d++)
			{
				AddPage(pages, g, center + d);
				AddPage(pages, g, center - d);
			}
			if (StashBoardPlugin.OtherSets.Value)
			{
				int fr = Mathf.Clamp(StashBoardPlugin.AroundThose.Value, 0, 10);
				foreach (StashGroup og in Data.Groups)
				{
					if (og == g || og == null || og.Pages == null || og.Pages.Count == 0) continue;
					int c = Mathf.Clamp(og.LastPage, 0, og.Pages.Count - 1);
					int before = pages.Count;
					AddPage(pages, og, c);
					for (int d = 1; d <= fr; d++)
					{
						AddPage(pages, og, c + d);
						AddPage(pages, og, c - d);
					}
					if (pages.Count > before) otherSets++;
				}
			}
			return pages;
		}

		private static void AddPage(List<StashPage> pages, StashGroup g, int index)
		{
			if (g == null || g.Pages == null || index < 0 || index >= g.Pages.Count) return;
			StashPage p = g.Pages[index];
			if (p != null && !pages.Contains(p)) pages.Add(p);
		}

		private IEnumerator PreloadRoutine(int token, StashGroup g, int center)
		{
			_preloadInfo = "waiting for the page";
			while (_loading) { yield return null; if (token != _preloadToken) yield break; }
			if (PcMemoryLow())
			{
				// the PC is running out of memory: not even worth reading the pages (said once, until it has room again)
				_preloadInfo = "paused: PC memory low";
				_preloadAtLimit = true;
				_preloadPct = -1;
				LogLowMemory();
				yield break;
			}
			_lowLogged = false;
			float t0 = Time.realtimeSinceStartup;
			int otherSets;
			List<StashPage> pages = PreloadPages(g, center, out otherSets);
			StashPage shown = center >= 0 && center < g.Pages.Count ? g.Pages[center] : null;
			// every part of every item on those pages (attachments, magazines, bag contents), nearest page first
			List<string> ids = new List<string>();
			HashSet<string> seen = new HashSet<string>();
			int parsed = 0, heavy = 0, already = 0;
			foreach (StashPage p in pages)
			{
				if (p == shown) continue;
				foreach (StashEntry e in new List<StashEntry>(p.Entries))
				{
					if (token != _preloadToken) yield break;
					VaultFile vf = null;
					try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
					catch (Exception) { }
					long hb;
					bool whole;
					if (WaitsAsIcon(e, vf, out hb, out whole)) { heavy++; continue; } // shown as an icon anyway
					foreach (string id in ElementIds(vf))
					{
						if (!seen.Add(id)) continue;
						if (_preloadedIds.Contains(id)) already++; else ids.Add(id);
					}
					if (++parsed % 8 == 0) yield return null;
				}
			}
			_preloadTotal = ids.Count;
			int inRange = already + ids.Count;
			_preloadPct = inRange == 0 ? 100 : 100 * already / inRange;
			if (ids.Count == 0) { _preloadInfo = pages.Count == 0 ? "nothing in range" : "done (already loaded)"; yield break; }
			_preloadInfo = "loading";
			long mem0 = Perf.Now();
			bool overLimit = false;
			foreach (string id in ids)
			{
				// a page being opened goes first
				while (_loading) { yield return null; if (token != _preloadToken) yield break; }
				if (token != _preloadToken || !StashBoardPlugin.Preload.Value || _closing) yield break;
				if (PcMemoryLow()) { overLimit = true; _preloadAtLimit = true; break; }
				FVRObject fo;
				if (IM.OD != null && IM.OD.TryGetValue(id, out fo) && fo != null)
				{
					if (!ItemData.IsLoaded(fo)) _preloadFresh.Add(id); // (a page of it shows "PRELOADED")
					long p0 = Perf.Now();
					AnvilCallback<GameObject> cb = null;
					try { cb = fo.GetGameObjectAsync(); }
					catch (Exception ex) { StashBoardPlugin.Detail("Preload: " + id + ": " + ex.Message); }
					float w = 0f;
					while (cb != null && !cb.IsCompleted && w < 20f)
					{
						yield return null;
						if (token != _preloadToken) { CountPreload(p0); yield break; }
						w += Time.unscaledDeltaTime;
					}
					CountPreload(p0);
				}
				_preloadedIds.Add(id);
				_preloadDone++;
				_preloadPct = inRange == 0 ? 100 : 100 * (already + _preloadDone) / inRange;
				yield return null;
			}
			long mem1 = Perf.Now();
			string mem = mem0 > 0 && mem1 > 0 ? ", memory " + Perf.DeltaMB(mem1 - mem0) : "";
			float secs = Time.realtimeSinceStartup - t0;
			string where = pages.Count + " page(s) around page " + (center + 1) + " of " + g.Name + (otherSets > 0 ? " and where " + otherSets + " other set(s) open" : "");
			string total = "; preload total " + (_preloadBytes / Budget.MB) + " MB, PC memory left " + Perf.GB(Perf.CommitFree());
			if (overLimit)
			{
				_preloadInfo = "paused: PC memory low";
				_lowLogged = true;
				StashBoardPlugin.Log.LogInfo("Preload paused (PC memory low) at " + _preloadDone + "/" + _preloadTotal + " (" + where + ") after "
					+ secs.ToString("0.0", CultureInfo.InvariantCulture) + " s" + mem + total + ".");
				yield break;
			}
			_preloadInfo = "done in " + secs.ToString("0.0", CultureInfo.InvariantCulture) + " s" + mem;
			StashBoardPlugin.Log.LogInfo("Preload: " + _preloadDone + " item type(s) from " + where + (heavy > 0 ? " (" + heavy + " icon item(s) left out)" : "") + " in "
				+ secs.ToString("0.0", CultureInfo.InvariantCulture) + " s" + mem + total + ".");
		}

		private static bool _lowLogged; // "paused: PC memory low" was said (again after it had room)

		private static void LogLowMemory()
		{
			if (_lowLogged) return;
			_lowLogged = true;
			StashBoardPlugin.Log.LogInfo("Preload paused: Windows has " + Perf.GB(Perf.CommitFree()) + " of memory left for programs (commit: RAM + page file), under "
				+ Perf.GB(PreloadStopBytes) + ". It goes on by itself when there is more (a bigger page file gives more).");
		}

		private static void CountPreload(long p0)
		{
			long p1 = Perf.Now();
			if (p0 <= 0 || p1 <= 0 || p1 <= p0) return;
			_preloadBytes += p1 - p0;
			Budget.Add(p1 - p0);
		}

		private void ReleaseShim(SpawnRequest req)
		{
			if (req.Shim == null) return;
			SpawnerIdShim.Revert(req.Shim);
			_pendingShims.Remove(req.Shim);
		}

		private void OnSpawned(SpawnRequest req, List<FVRPhysicalObject> objs)
		{
			req.Objs = objs;
			req.Done = true;
			_inFlight.Remove(req);
			if (req.File != null) _spawnFiles.Remove(req.File);
			LogMountFixes(req);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			ReleaseShim(req);
			bool stale = this == null || _closing || req.Abandoned || req.Token != _loadToken || !Page.Entries.Contains(req.Entry);
			if (stale)
			{
				// The page was closed while this was spawning: its data is still in the stash, so just remove the copy.
				DestroyAll(objs);
				return;
			}
			FVRPhysicalObject root = null;
			if (objs != null)
			{
				foreach (FVRPhysicalObject o in objs)
				{
					if (o == null) continue;
					if (root == null && o.ObjectWrapper != null && o.ObjectWrapper.ItemID == req.Entry.ItemID) root = o;
				}
				if (root == null && objs.Count > 0) root = objs[0];
			}
			if (root == null)
			{
				SetSlot(req.Entry, SlotState.Error);
				return;
			}
			// A bag: its contents come as separate items and go into its slots; checked once they have settled
			bool bag = StoredObjectCount(req.Entry) > 1;
			HashSet<FVRPhysicalObject> inside = new HashSet<FVRPhysicalObject>(ContentsOf(root));
			List<FVRPhysicalObject> extras = new List<FVRPhysicalObject>();
			foreach (FVRPhysicalObject o in objs)
				if (o != null && o != root && !o.transform.IsChildOf(root.transform) && !inside.Contains(o)) extras.Add(o);
			if (!bag)
			{
				if (extras.Count > 0)
					StashBoardPlugin.Detail(req.Entry.DisplayName + ": removed spawned parts that did not attach: " + Names(extras) + ".");
				foreach (FVRPhysicalObject o in extras) Destroy(o.gameObject);
				extras.Clear();
			}
			List<string> missing = new List<string>(req.Missing);
			if (missing.Count == 0 && !bag) missing = MissingAfterSpawn(root, req.Entry);
			if (missing.Count > 0) _missingParts[req.Entry.Id] = missing;
			AttachDisplay(root, req.Entry, req.Lossy || missing.Count > 0);
			if (bag) StartCoroutine(SettleContents(req.Entry, root, extras));
			else StartCoroutine(RemoveSelfAddedParts(req.Entry, root));
		}

		/// <summary>
		/// Some guns attach default parts by themselves when they spawn (a script adds e.g. its muzzle brake), on top of the
		/// stored ones: every re-save then added one more. A moment after spawning, attachments beyond the stored number of
		/// the same part are removed (ones with nothing attached to them first). Parts that are not stored at all are left.
		/// </summary>
		private IEnumerator RemoveSelfAddedParts(StashEntry e, FVRPhysicalObject root)
		{
			// twice: some scripts add their parts a little later
			foreach (float wait in new[] { 0.4f, 1.1f })
			{
				float t = 0f;
				while (t < wait) { t += Time.unscaledDeltaTime; yield return null; }
				RemoveSelfAddedPartsNow(e, root);
			}
		}

		private void RemoveSelfAddedPartsNow(StashEntry e, FVRPhysicalObject root)
		{
			Displayed d;
			if (root == null || this == null || _closing || !_displayed.TryGetValue(e.Id, out d) || d.Obj != root || d.Lossy || root.IsHeld) return;
			if (RemoveDoubledParts(e, root) > 0) StartCoroutine(RefitLater(d, 0.1f, false));
		}

		/// <summary>Attachments beyond the stored number of the same part are removed (see RemoveSelfAddedParts); how many.</summary>
		private static int RemoveDoubledParts(StashEntry e, FVRPhysicalObject root)
		{
			if (root == null) return 0;
			Dictionary<string, int> stored = new Dictionary<string, int>();
			try
			{
				foreach (string id in ElementIds(JsonUtility.FromJson<VaultFile>(e.VaultJson)))
				{
					int n;
					stored.TryGetValue(id, out n);
					stored[id] = n + 1;
				}
			}
			catch (Exception) { return 0; }
			Dictionary<string, List<FVRFireArmAttachment>> now = new Dictionary<string, List<FVRFireArmAttachment>>();
			foreach (FVRFireArmAttachment a in root.GetComponentsInChildren<FVRFireArmAttachment>(true))
			{
				if (a == null || a.curMount == null || a.ObjectWrapper == null || a.IsHeld) continue;
				List<FVRFireArmAttachment> l;
				if (!now.TryGetValue(a.ObjectWrapper.ItemID, out l)) now[a.ObjectWrapper.ItemID] = l = new List<FVRFireArmAttachment>();
				l.Add(a);
			}
			List<string> removed = new List<string>();
			foreach (KeyValuePair<string, List<FVRFireArmAttachment>> kv in now)
			{
				int keep;
				if (!stored.TryGetValue(kv.Key, out keep) || keep <= 0 || kv.Value.Count <= keep) continue;
				List<FVRFireArmAttachment> l = kv.Value;
				l.Sort((x, y) => x.GetComponentsInChildren<FVRFireArmAttachment>(true).Length.CompareTo(y.GetComponentsInChildren<FVRFireArmAttachment>(true).Length));
				for (int i = 0; i < l.Count - keep; i++)
				{
					try
					{
						l[i].DetachFromMount();
						Destroy(l[i].gameObject);
						removed.Add(kv.Key);
					}
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not remove a doubled part " + kv.Key + ": " + ex.Message); }
				}
			}
			if (removed.Count > 0)
				StashBoardPlugin.Log.LogInfo(e.DisplayName + ": removed part(s) the item added by itself on top of the stored ones: " + string.Join(", ", removed.ToArray()) + ".");
			return removed.Count;
		}

		private static string Names(List<FVRPhysicalObject> l)
		{
			List<string> n = new List<string>();
			foreach (FVRPhysicalObject o in l) if (o != null) n.Add(o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name);
			return string.Join(", ", n.ToArray());
		}

		private static int StoredObjectCount(StashEntry e)
		{
			try
			{
				VaultFile vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
				return vf != null && vf.Objects != null ? vf.Objects.Count : 0;
			}
			catch (Exception) { return 0; }
		}

		/// <summary>A bag's contents, a moment after it was taken out: what did not go into its slots is removed, and anything missing is reported.</summary>
		private IEnumerator SettleContents(StashEntry e, FVRPhysicalObject root, List<FVRPhysicalObject> extras)
		{
			float t = 0f;
			while (t < 1.0f) { t += Time.unscaledDeltaTime; yield return null; }
			HashSet<FVRPhysicalObject> inside = root != null ? new HashSet<FVRPhysicalObject>(ContentsOf(root)) : new HashSet<FVRPhysicalObject>();
			List<FVRPhysicalObject> loose = new List<FVRPhysicalObject>();
			foreach (FVRPhysicalObject o in extras)
				if (o != null && !o.IsHeld && !inside.Contains(o) && (root == null || !o.transform.IsChildOf(root.transform))) loose.Add(o);
			if (loose.Count > 0)
			{
				StashBoardPlugin.Detail(e.DisplayName + ": removed spawned items that did not go into it: " + Names(loose) + ".");
				foreach (FVRPhysicalObject o in loose) Destroy(o.gameObject);
			}
			Displayed d;
			if (root == null || this == null || _closing || !_displayed.TryGetValue(e.Id, out d) || d.Obj != root) yield break;
			List<string> missing = MissingAfterSpawn(root, e);
			if (missing.Count > 0)
			{
				_missingParts[e.Id] = missing;
				d.Lossy = true;
				SetSlot(e, SlotState.MissingParts);
			}
			else StashBoardPlugin.Detail(e.DisplayName + ": " + inside.Count + " item(s) inside, all back.");
		}

		/// <summary>
		/// Scan the freshly spawned item and compare with the stored data. Parts that did not come back
		/// (failed to attach, etc.) are returned; such items are never re-saved, so the stored data stays complete.
		/// </summary>
		private static List<string> MissingAfterSpawn(FVRPhysicalObject root, StashEntry e)
		{
			List<string> missing = new List<string>();
			try
			{
				VaultFile stored = JsonUtility.FromJson<VaultFile>(e.VaultJson);
				VaultFile now = new VaultFile();
				if (!ScanItem(now, root)) return missing; // cannot check: assume fine
				missing = ElementIds(stored);
				foreach (string id in ElementIds(now)) missing.Remove(id);
				if (missing.Count > 0)
					StashBoardPlugin.Log.LogWarning(e.DisplayName + ": these parts did not come back: " + string.Join(", ", missing.ToArray()) + ". The stored data is kept complete.");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Could not verify " + e.DisplayName + ": " + ex.Message);
				missing.Clear();
			}
			return missing;
		}

		private static void DestroyAll(List<FVRPhysicalObject> objs)
		{
			if (objs == null) return;
			foreach (FVRPhysicalObject o in objs) if (o != null) Destroy(o.gameObject);
		}

		// ---------- placing / taking ----------

		private void AttachDisplay(FVRPhysicalObject o, StashEntry e, bool lossy)
		{
			Displayed d = new Displayed { Entry = e, Obj = o, OrigScale = o.transform.localScale, Lossy = lossy, ShownAt = Time.unscaledTime };
			if (o.Slots != null && o.Slots.Length > 0) _containerEntries.Add(e.Id); else _containerEntries.Remove(e.Id);
			Rigidbody rb = o.RootRigidbody;
			if (rb != null)
			{
				rb.velocity = Vector3.zero;
				rb.angularVelocity = Vector3.zero;
			}
			o.SetIsKinematicLocked(true);
			// What the Vault format forgets: folded stocks etc., and the rest of a round stack
			int partsFound = ItemState.RestoreParts(o, e.Parts);
			d.PartsDone = partsFound >= ItemState.ApplicableParts(e.Parts);
			BreakOpen.Hold(o);
			if (ItemState.ApplicableParts(e.Parts) > 0) StartCoroutine(ReapplyParts(d));
			ItemState.RestoreProxies(o, ShownProxies(o, e.Proxies));
			FVRFireArmRound stack = o as FVRFireArmRound;
			if (stack != null) stack.SetKillCounting(false); // a casing stored here is kept, not cleaned up by the game after a while
			if (stack != null && stack.ProxyRounds != null && stack.ProxyRounds.Count > 0)
			{
				// in a line (not as held), spaced and sized as at full size; a stack let go here may carry rounds of the wrong size
				ItemState.LayProxies(stack, d.OrigScale);
			}
			Bounds lb = ComputeLocalBounds(o.transform);
			Vector3 lpos;
			float scale, frontZ;
			ComputePose(lb, e.X, e.Y, e.W, e.H, e.LocalRot, out lpos, out scale, out frontZ);
			d.FrontZ = frontZ;
			o.transform.SetParent(transform, true);
			o.transform.localRotation = e.LocalRot;
			o.transform.localScale = d.OrigScale * scale;
			o.transform.localPosition = lpos;
			_displayed[e.Id] = d;
			_displayedByObj[o] = d;
			_shownReal.Add(e.Id);
			RegisterParts(o); // touched anywhere, it is taken whole
			KeepOffMovementLayers(d);
			AddItemPointables(d);
			PlaceCardHit(d);
			if (_modal != ModalKind.None) LockItem(o);
			SetSlot(e, lossy ? SlotState.MissingParts : SlotState.Loaded);
			RefreshCountText(e); // now known whether this round can be stacked, how full a magazine is
			SetCardTextDepth(e, d.FrontZ);
			UpdateCaliber(e, o);
			// Some modular guns finish building their parts a little after spawning: fit again shortly,
			// and check the size against the current rules once the item has surely finished building.
			StartCoroutine(RefitLater(d, 0.5f, false));
			StartCoroutine(RefitLater(d, 1.5f, true));
		}

		/// <summary>
		/// The game's pointer stops at the item's own colliders, so give them a pointer target too:
		/// pointing at the gun itself then shows its name and lets you grab it with the grip.
		/// </summary>
		private void AddItemPointables(Displayed d)
		{
			if (_pointLayer < 0 || d.Obj == null) return;
			foreach (Collider col in d.Obj.GetComponentsInChildren<Collider>(true))
			{
				if (col == null || col.GetComponent<FVRPointable>() != null) continue;
				BoardPointable p = col.gameObject.AddComponent<BoardPointable>();
				p.Owner = this;
				p.Kind = BoardPointable.PointKind.Slot;
				p.Target = d.Entry;
				p.MaxPointingRange = LaserMaxDistance;
				d.Pointables.Add(p);
			}
		}

		private static void RemoveItemPointables(Displayed d)
		{
			foreach (BoardPointable p in d.Pointables) if (p != null) Destroy(p);
			d.Pointables.Clear();
			if (d.CardHit != null) Destroy(d.CardHit);
			d.CardHit = null;
		}

		/// <summary>Layer for the card hit areas: one the game's pointer and its grab laser both hit (-1 = none).</summary>
		private int CardHitLayer()
		{
			if (_cardHitLayer != -2) return _cardHitLayer;
			_cardHitLayer = -1;
			try
			{
				FVRMovementManager mm = GM.CurrentMovementManager;
				FVRViveHand h = mm != null && mm.Hands != null && mm.Hands.Length > 0 ? mm.Hands[0] : null;
				if (h != null)
				{
					int grab = h.GrabLaserMask.value & ~MovementLayers(), point = h.PointingLayerMask.value;
					int both = grab & point;
					if (_pointLayer >= 0 && (both & (1 << _pointLayer)) != 0) _cardHitLayer = _pointLayer;
					else if ((both & 1) != 0) _cardHitLayer = 0;
					else for (int i = 0; i < 32 && _cardHitLayer < 0; i++) if ((both & (1 << i)) != 0) _cardHitLayer = i;
					if (_cardHitLayer < 0) for (int i = 0; i < 32 && _cardHitLayer < 0; i++) if ((grab & (1 << i)) != 0) _cardHitLayer = i;
					StashBoardPlugin.Detail("Grab laser layers 0x" + grab.ToString("X8") + ", pointer layers 0x" + point.ToString("X8")
						+ "; card hit areas on layer " + _cardHitLayer + ".");
				}
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Card hit areas off: " + ex.Message); }
			return _cardHitLayer;
		}

		/// <summary>
		/// (Re)place the item's card hit area: a thin trigger covering its card, just in front of it, attached to the item.
		/// The game's grab laser takes the item it belongs to, so aiming at the card's background works too.
		/// </summary>
		private void PlaceCardHit(Displayed d)
		{
			if (d == null || d.Obj == null || d.Obj.IsHeld || d.Obj.transform.parent != transform) return;
			int layer = CardHitLayer();
			if (layer < 0) return;
			Slot s;
			if (!_slots.TryGetValue(d.Entry.Id, out s)) return;
			if (d.CardHit == null)
			{
				d.CardHit = new GameObject("StashCardHit");
				d.CardHit.layer = layer;
				BoxCollider bc = d.CardHit.AddComponent<BoxCollider>();
				bc.isTrigger = true;
				BoardPointable p = d.CardHit.AddComponent<BoardPointable>();
				p.Owner = this;
				p.Kind = BoardPointable.PointKind.Slot;
				p.Target = d.Entry;
				p.MaxPointingRange = LaserMaxDistance;
			}
			Transform ct = d.CardHit.transform;
			ct.SetParent(transform, false);
			Vector2 cc = FootprintCenter(d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H);
			ct.localPosition = new Vector3(cc.x, cc.y, -0.012f);
			ct.localRotation = Quaternion.identity;
			ct.localScale = Vector3.one;
			d.CardHit.GetComponent<BoxCollider>().size = new Vector3(s.W, s.H, 0.004f);
			ct.SetParent(d.Obj.transform, true); // part of the item: the laser finds the item through it
		}

		private IEnumerator RefitLater(Displayed d, float delay, bool checkFit)
		{
			float t = 0f;
			while (t < delay)
			{
				t += Time.unscaledDeltaTime;
				yield return null;
			}
			Displayed now;
			if (d.Obj != null && _displayed.TryGetValue(d.Entry.Id, out now) && now == d)
			{
				KeepOffMovementLayers(d); // parts that appeared later
				RegisterParts(d.Obj);
			}
			Refit(d, checkFit);
		}

		/// <summary>
		/// Items on the board must not be something the player stands on or is pushed up by: their colliders on the player's
		/// movement layers go to a layer movement ignores while they are on the board, and back when taken out.
		/// </summary>
		private void KeepOffMovementLayers(Displayed d)
		{
			if (d == null || d.Obj == null) return;
			int move = MovementLayers();
			int to = _pointLayer >= 0 ? _pointLayer : LayerMask.NameToLayer("Interactable");
			if (to < 0 || (move & (1 << to)) != 0) return;
			int n = 0;
			foreach (Collider c in d.Obj.GetComponentsInChildren<Collider>(true))
			{
				if (c == null) continue;
				GameObject g = c.gameObject;
				if ((move & (1 << g.layer)) == 0) continue;
				d.MovedLayers.Add(new KeyValuePair<GameObject, int>(g, g.layer));
				g.layer = to;
				n++;
			}
			if (n > 0) StashBoardPlugin.Detail(d.Entry.DisplayName + ": " + n + " part(s) moved off the player's movement layers while on the board.");
		}

		private static void RestoreLayers(Displayed d)
		{
			if (d == null) return;
			foreach (KeyValuePair<GameObject, int> kv in d.MovedLayers)
				if (kv.Key != null) kv.Key.layer = kv.Value;
			d.MovedLayers.Clear();
		}

		private void Refit(Displayed d, bool checkFit)
		{
			if (d == null || d.Obj == null || !_displayed.ContainsKey(d.Entry.Id) || _displayed[d.Entry.Id] != d) return;
			try { RefitItem(d, checkFit); }
			finally { if (d.Obj != null && _displayed.ContainsKey(d.Entry.Id)) PlaceCardHit(d); }
		}

		/// <summary>
		/// Folding / sliding stocks of mods (MovableWeaponPart ...) set themselves to their start position when their script
		/// starts, which is after the item was taken out: put the stored state back again a moment later.
		/// </summary>
		private IEnumerator ReapplyParts(Displayed d)
		{
			for (int k = 0; k < 3; k++)
			{
				if (k == 0) { yield return null; yield return null; }
				else
				{
					float t = 0f;
					while (t < 0.25f) { t += Time.unscaledDeltaTime; yield return null; }
				}
				if (d == null || d.Obj == null || !_displayed.ContainsKey(d.Entry.Id) || _displayed[d.Entry.Id] != d) yield break;
				if (d.Obj.IsHeld || d.Obj.IsAltHeld) yield break;
				int found = ItemState.RestoreParts(d.Obj, d.Entry.Parts, true);
				if (found >= ItemState.ApplicableParts(d.Entry.Parts)) d.PartsDone = true;
			}
		}

		private void RefitItem(Displayed d, bool checkFit)
		{
			FVRPhysicalObject o = d.Obj;
			if (o.IsHeld || o.IsAltHeld || !o.gameObject.activeInHierarchy) return;
			if (!d.PartsDone)
			{
				// Parts of modular guns can appear a little after loading: try again
				int found = ItemState.RestoreParts(o, d.Entry.Parts, true);
				d.PartsDone = found >= ItemState.ApplicableParts(d.Entry.Parts) || checkFit;
			}
			o.transform.localScale = d.OrigScale / Mathf.Max(0.01f, _scale); // measure at real size (the board itself may be scaled)
			Bounds lb = ComputeLocalBounds(o.transform);
			// Not for items with missing parts: they measure smaller than they really are
			bool takeBase = false;
			if (checkFit && !d.FitChecked && !d.Lossy)
			{
				d.FitChecked = true;
				takeBase = true;
				// Measured again only under new size rules, or after the player changed it. Otherwise it keeps its size:
				// a profile missing some modular part builds the gun differently and would resize it every time.
				if (d.Entry.SizeRev < SizeRules.RulesRevision)
				{
					try { CheckFit(d, lb); }
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Size check failed for " + d.Entry.DisplayName + ": " + ex.Message); }
				}
				UpdateCaliber(d.Entry, o);
			}
			Vector3 lpos;
			float scale, frontZ;
			ComputePose(lb, d.Entry.X, d.Entry.Y, d.Entry.W, d.Entry.H, d.Entry.LocalRot, out lpos, out scale, out frontZ);
			o.transform.localRotation = d.Entry.LocalRot;
			o.transform.localScale = d.OrigScale * scale;
			o.transform.localPosition = lpos;
			d.FrontZ = frontZ;
			ReadPartBoxes(d);
			SetCardTextDepth(d.Entry, frontZ);
			if (takeBase) TakeBase(d);
		}

		/// <summary>Name, caliber and count of a card: just in front of its item (never behind the card).</summary>
		private void SetCardTextDepth(StashEntry e, float frontZ)
		{
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			float z = Mathf.Min(-0.0025f, -0.0025f + (frontZ - 0.002f + 0.0025f) * 0.5f); // half way to the item's front
			z -= 0.03f / Mathf.Max(0.01f, _scale);                                         // and 3 cm more toward you (clear of grips at the edge)
			s.TextZ = z;
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null) continue;
				Vector3 p = st.Go.transform.localPosition;
				st.Go.transform.localPosition = new Vector3(p.x, p.y, z);
			}
			Displayed d;
			if (_displayed.TryGetValue(e.Id, out d)) LiftCardTexts(d, s);
		}

		/// <summary>
		/// Where the item's pieces are, seen from the front (board X / Y box of each mesh) and how far toward you each one
		/// comes: used to bring a card text in front of the item only where the item would hide it.
		/// </summary>
		private void ReadPartBoxes(Displayed d)
		{
			d.PartBoxes.Clear();
			if (d.Obj == null) return;
			try
			{
				Transform board = transform;
				foreach (Renderer r in d.Obj.GetComponentsInChildren<Renderer>())
				{
					if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
					Mesh mesh = null;
					MeshRenderer mr = r as MeshRenderer;
					SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
					if (mr != null) { MeshFilter mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; }
					else if (smr != null) mesh = smr.sharedMesh;
					if (mesh == null) continue;
					Bounds mb = mesh.bounds;
					float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z0 = float.MaxValue;
					for (int i = 0; i < 8; i++)
					{
						Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
						Vector3 p = board.InverseTransformPoint(r.transform.TransformPoint(c));
						if (p.x < x0) x0 = p.x;
						if (p.x > x1) x1 = p.x;
						if (p.y < y0) y0 = p.y;
						if (p.y > y1) y1 = p.y;
						if (p.z < z0) z0 = p.z;
					}
					d.PartBoxes.Add(new PartBox { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Front = z0 });
				}
			}
			catch (Exception) { d.PartBoxes.Clear(); }
		}

		/// <summary>Like the name window over bags: a card text the item would hide comes just in front of the pieces in its way.</summary>
		private void LiftCardTexts(Displayed d, Slot s)
		{
			if (d == null || s == null || d.PartBoxes.Count == 0) return;
			float unit = TextUnit(), margin = 0.002f, ahead = 0.004f / Mathf.Max(0.01f, _scale);
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null || st.Main == null) continue;
				string t = st.Main.text;
				Vector3 p = st.Go.transform.localPosition;
				float z = s.TextZ;
				if (!string.IsNullOrEmpty(t))
				{
					float k = st.Main.characterSize * unit, w = 0f;
					int lines = 0;
					foreach (string line in t.Split('\n'))
					{
						lines++;
						float iw = InkWidth(st.Main, line);
						w = Mathf.Max(w, iw > 0f ? iw * k : line.Length * 5f * st.Main.characterSize);
					}
					float h = lines * 74f * k;
					TextAnchor a = st.Main.anchor;
					bool right = a == TextAnchor.UpperRight || a == TextAnchor.MiddleRight || a == TextAnchor.LowerRight;
					bool upper = a == TextAnchor.UpperLeft || a == TextAnchor.UpperCenter || a == TextAnchor.UpperRight;
					float x0 = (right ? p.x - w : p.x) - margin, x1 = (right ? p.x : p.x + w) + margin;
					float y0 = (upper ? p.y - h : p.y) - margin, y1 = (upper ? p.y : p.y + h) + margin;
					foreach (PartBox b in d.PartBoxes)
						if (b.Front < z && b.X1 > x0 && b.X0 < x1 && b.Y1 > y0 && b.Y0 < y1) z = Mathf.Min(z, b.Front - ahead);
				}
				if (Mathf.Abs(p.z - z) > 1e-5f) st.Go.transform.localPosition = new Vector3(p.x, p.y, z);
			}
		}

		/// <summary>
		/// A stored item, measured again after it was shown: if the current rules give it another size or direction
		/// (bigger cells, thinnest side to the player, ...), move/resize it on the page when there is room.
		/// </summary>
		private void CheckFit(Displayed d, Bounds lb)
		{
			StashEntry e = d.Entry;
			if (!StashBoardPlugin.Sizes.ModelMode || d.Obj == null) return;
			Bounds sb = SizeBounds(d.Obj, lb);
			Quaternion rot = OrientForBoard(e.LocalRot, sb, StashBoardPlugin.Sizes.GetFace(e.ItemID), IsLongGun(d.Obj, sb));
			int w, h;
			string src;
			float longCm, shortCm, ez;
			bool newRules = e.SizeRev < SizeRules.RulesRevision;
			Footprint(d.Obj, sb, rot, out w, out h, out src, out longCm, out shortCm, out ez, newRules ? 0 : e.W, newRules ? 0 : e.H);
			if (Mathf.Abs(e.LongCm - longCm) > 0.5f || Mathf.Abs(e.ShortCm - shortCm) > 0.5f)
			{
				e.LongCm = longCm;
				e.ShortCm = shortCm;
				MarkDirty();
			}
			LogSize(e, src, ez, w, h, false);

			bool rotChanged = Quaternion.Angle(rot, e.LocalRot) > 1f;
			if (!rotChanged && w == e.W && h == e.H)
			{
				// measured with the current rules (one that could not be resized keeps the old mark: tried again next time)
				if (newRules) { e.SizeRev = SizeRules.RulesRevision; MarkDirty(); }
				return;
			}
			string what = e.DisplayName + " " + e.W + "x" + e.H + " -> " + w + "x" + h + (rotChanged ? " (turned: " + FaceName(FacingSide(rot)) + " to the front)" : "");
			if (w > _cols || h > _rows)
			{
				StashBoardPlugin.Detail("Size: " + what + " does not fit the board; kept as it was.");
				return;
			}
			int nx, ny;
			if (!FindSpotNear(e, w, h, out nx, out ny))
			{
				StashBoardPlugin.Detail("Size: " + what + ": no room on this page; kept as it was. Make room and open the page again.");
				return;
			}
			Slot old;
			SlotState st = _slots.TryGetValue(e.Id, out old) ? old.State : SlotState.Loaded;
			bool wasTooltip = _tooltipEntry == e;
			RemoveSlot(e);
			e.X = nx; e.Y = ny; e.W = w; e.H = h;
			e.LocalRot = rot;
			e.SizeRev = SizeRules.RulesRevision;
			SetSlot(e, st);
			if (wasTooltip) _tooltipEntry = e;
			MarkDirty();
			StashBoardPlugin.Detail("Size: " + what + " at " + nx + "," + ny);
		}

		/// <summary>A free place for a w x h footprint (ignoring the entry itself): where it is now first, then the nearest.</summary>
		private bool FindSpotNear(StashEntry e, int w, int h, out int x, out int y)
		{
			int[,] first = { { e.X, e.Y }, { e.X + e.W - w, e.Y }, { e.X, e.Y + e.H - h }, { e.X + e.W - w, e.Y + e.H - h } };
			for (int i = 0; i < 4; i++)
			{
				if (IsFreeExcept(first[i, 0], first[i, 1], w, h, e)) { x = first[i, 0]; y = first[i, 1]; return true; }
			}
			float cx = e.X + e.W / 2f, cy = e.Y + e.H / 2f;
			float best = float.MaxValue;
			x = y = -1;
			for (int yy = 0; yy + h <= _rows; yy++)
				for (int xx = 0; xx + w <= _cols; xx++)
				{
					float dx = xx + w / 2f - cx, dy = yy + h / 2f - cy;
					float dist = dx * dx + dy * dy;
					if (dist < best && IsFreeExcept(xx, yy, w, h, e)) { best = dist; x = xx; y = yy; }
				}
			return x >= 0;
		}

		private bool IsFreeExcept(int x, int y, int w, int h, StashEntry except)
		{
			if (x < 0 || y < 0 || x + w > _cols || y + h > _rows) return false;
			foreach (StashEntry o in Page.Entries)
			{
				if (o == except) continue;
				if (x < o.X + o.W && o.X < x + w && y < o.Y + o.H && o.Y < y + h) return false;
			}
			return true;
		}

		/// <summary>Log the measured size once per item and session (used to tune sizes.json).</summary>
		private static void LogSize(StashEntry e, string src, float depthM, int w, int h, bool always)
		{
			if (!always && !_loggedSizes.Add(e.Id)) return;
			StashBoardPlugin.Detail("Size: " + e.DisplayName + " (" + e.ItemID + "): " + src + ", depth " + Mathf.RoundToInt(depthM * 1000f) + " mm -> " + w + "x" + h
				+ (string.IsNullOrEmpty(e.Caliber) ? "" : ", " + e.Caliber));
		}

		// ---------- caliber ----------

		/// <summary>Store and show the caliber the item takes (read from the real object).</summary>
		private void UpdateCaliber(StashEntry e, FVRPhysicalObject o)
		{
			int cap = CapacityOf(o);
			if (cap != e.Capacity)
			{
				e.Capacity = cap;
				MarkDirty();
				RefreshCountText(e);
			}
			string cal = CaliberOf(o);
			if (string.IsNullOrEmpty(cal) || cal == e.Caliber) return;
			e.Caliber = cal;
			MarkDirty();
			Slot s;
			if (!_slots.TryGetValue(e.Id, out s)) return;
			bool hasCal = false;
			foreach (SlotText st in s.Texts)
			{
				if (st.Go == null) continue;
				string full;
				if (st.Name == "SlotCaliber") { full = cal; hasCal = true; }
				else if (st.Name == "SlotName") full = CardName(e);
				else continue;
				if (full == st.Full) continue;
				st.Full = full;
				st.SetText(DisplayGuess(full, st.MaxW, st.Main.characterSize));
				st.FitPass = 0;
				st.FitFrame = Time.frameCount;
			}
			if (!hasCal) AddCaliberText(s, e);
		}

		/// <summary>M134 ammo box: the box itself, or the one in a minigun. It counts its rounds in NumBulletsLeft;
		/// as a magazine it holds only the few rounds it shows.</summary>
		private static MinigunBox BoxOf(FVRPhysicalObject o)
		{
			MinigunBox box = o as MinigunBox;
			if (box != null) return box;
			FVRFireArm fa = o as FVRFireArm;
			return fa != null ? fa.Magazine as MinigunBox : null;
		}

		private static FieldInfo _boxStart;
		private static bool _boxStartRead;

		/// <summary>Rounds in a full M134 box (what it held when it was made).</summary>
		private static int BoxFull(MinigunBox box)
		{
			int full = Mathf.Max(box.NumBulletsLeft, box.ObjectWrapper != null ? box.ObjectWrapper.MagazineCapacity : 0);
			try
			{
				if (!_boxStartRead)
				{
					_boxStartRead = true;
					_boxStart = typeof(MinigunBox).GetField("m_startingBullets", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				}
				if (_boxStart != null) full = Mathf.Max(full, (int)_boxStart.GetValue(box));
			}
			catch (Exception) { }
			return full;
		}

		/// <summary>Most rounds a magazine, clip or speedloader takes; 0 for anything else.</summary>
		private static int CapacityOf(FVRPhysicalObject o)
		{
			try
			{
				MinigunBox box = BoxOf(o);
				if (box != null) return BoxFull(box);
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				if (mag != null) return Mathf.Max(0, mag.m_capacity);
				FVRFireArmClip clip = o as FVRFireArmClip;
				if (clip != null) return Mathf.Max(0, clip.m_capacity);
				Speedloader sl = o as Speedloader;
				if (sl != null && sl.Chambers != null) return sl.Chambers.Count;
				FVRFireArm fa = o as FVRFireArm;
				if (fa != null)
				{
					if (fa.Magazine != null) return Mathf.Max(0, fa.Magazine.m_capacity);
					if (!fa.UsesMagazines)
					{
						List<FVRFireArmChamber> chs = fa.GetChambers();
						return chs != null ? chs.Count : 0; // revolver, break-action, ...
					}
				}
			}
			catch (Exception) { }
			return 0;
		}

		/// <summary>
		/// Rounds in it now: magazine / clip / speedloader "17"; tank or battery "35%"; gun "1+17" (chambered + magazine), "17" with an empty chamber,
		/// "1+0" without a magazine; guns without magazines (revolvers ...) the loaded chambers. Null for anything else.
		/// </summary>
		private static string LoadedOf(FVRPhysicalObject o)
		{
			try
			{
				MinigunBox box = BoxOf(o);
				if (box != null) return box.IsInfinite ? "\u221E" : Mathf.Max(0, box.NumBulletsLeft).ToString();
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				if (mag != null) return mag.IsInfinite ? "\u221E" : ItemState.FuelText(mag) ?? mag.m_numRounds.ToString();
				FVRFireArmClip clip = o as FVRFireArmClip;
				if (clip != null) return clip.m_numRounds.ToString();
				Speedloader sl = o as Speedloader;
				if (sl != null && sl.Chambers != null)
				{
					int n = 0;
					foreach (SpeedloaderChamber c in sl.Chambers) if (c != null && c.IsLoaded && !c.IsSpent) n++;
					return n.ToString();
				}
				FVRFireArm fa = o as FVRFireArm;
				if (fa != null)
				{
					int ch = 0;
					List<FVRFireArmChamber> chs = fa.GetChambers();
					if (chs != null) foreach (FVRFireArmChamber c in chs) if (c != null && c.IsFull && !c.IsSpent) ch++;
					if (fa.Magazine != null)
					{
						string m = fa.Magazine.IsInfinite ? "\u221E" : ItemState.FuelText(fa.Magazine) ?? fa.Magazine.m_numRounds.ToString();
						return ch > 0 ? ch + "+" + m : m;
					}
					if (fa.UsesMagazines) return ch > 0 ? ch + "+0" : null; // no magazine, empty chamber: nothing
					if (chs != null && chs.Count > 0) return ch.ToString();
				}
			}
			catch (Exception) { }
			return null;
		}

		private float _nextLoadedCheck;

		/// <summary>Twice a second: rounds in the shown magazines and guns (and a swapped magazine's size) on their cards.</summary>
		private void RefreshLoaded()
		{
			if (Time.unscaledTime < _nextLoadedCheck) return;
			_nextLoadedCheck = Time.unscaledTime + 0.5f;
			foreach (Displayed d in _displayed.Values)
			{
				if (d.Obj == null || d.Entry == null) continue;
				if (d.Obj is FVRFireArmRound) continue;
				int cap = CapacityOf(d.Obj);
				if (cap != d.Entry.Capacity)
				{
					d.Entry.Capacity = cap;
					MarkDirty();
				}
				Slot s;
				if (!_slots.TryGetValue(d.Entry.Id, out s)) continue;
				Color col;
				string text = CornerCount(d.Entry, out col) ?? "", now = "";
				foreach (SlotText st in s.Texts) if (st.Go != null && st.Name == "SlotCount") { now = st.Full; break; }
				if (text != now) RefreshCountText(d.Entry);
			}
		}

		private class LoadedData
		{
			public string Vault;         // read from these
			public List<PartState> Parts;
			public string Text;
		}

		private static readonly Dictionary<string, LoadedData> _loadedData = new Dictionary<string, LoadedData>(); // by entry

		/// <summary>LoadedOf for an item that is not there (an icon), from its stored data.</summary>
		private static string LoadedInData(StashEntry e)
		{
			if (string.IsNullOrEmpty(e.VaultJson)) return null;
			LoadedData ld;
			if (_loadedData.TryGetValue(e.Id, out ld) && ReferenceEquals(ld.Vault, e.VaultJson) && ReferenceEquals(ld.Parts, e.Parts)) return ld.Text;
			string text = null;
			try { text = ReadLoaded(e); }
			catch (Exception ex) { StashBoardPlugin.Detail("The rounds in " + e.DisplayName + " could not be read: " + ex.Message); }
			_loadedData[e.Id] = new LoadedData { Vault = e.VaultJson, Parts = e.Parts, Text = text };
			return text;
		}

		private static string ReadLoaded(StashEntry e)
		{
			int box = ItemState.StoredBoxRounds(e.Parts);
			if (box >= 0) return box.ToString(CultureInfo.InvariantCulture);
			string fuel = ItemState.StoredFuel(e.Parts);
			if (fuel != null) return fuel;
			VaultFile vf = JsonUtility.FromJson<VaultFile>(e.VaultJson);
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0 || vf.Objects[0].Elements == null || vf.Objects[0].Elements.Count == 0) return null;
			List<VaultElement> els = vf.Objects[0].Elements;
			VaultElement root = els[0];
			int inMag = root.LoadedRoundsInMag != null ? root.LoadedRoundsInMag.Count : 0;
			if (root.Type != "firearm") return Mathf.Max(0, inMag - ItemState.StoredSpent(e.Parts)).ToString(CultureInfo.InvariantCulture);
			int ch = ItemState.StoredLive(e.Parts);
			if (ch < 0) ch = root.LoadedRoundsInChambers != null ? root.LoadedRoundsInChambers.Count : 0;
			FVRObject fo = LookupObject(e.ItemID);
			int mag = inMag > 0 || (fo != null && fo.TagFirearmFeedOption != null && fo.TagFirearmFeedOption.Contains(FVRObject.OTagFirearmFeedOption.InternalMag)) ? inMag : -1;
			foreach (VaultElement m in els)
				if (m != null && m != root && m.Type == "magazine" && m.ObjectAttachedTo == 0) mag = m.LoadedRoundsInMag != null ? m.LoadedRoundsInMag.Count : 0;
			if (mag < 0) return ch.ToString(CultureInfo.InvariantCulture); // revolver, break-action, ...
			return (ch > 0 ? ch + "+" : "") + mag;
		}

		/// <summary>Rounds in it / most it takes: 17/30, a gun 1+17/30.</summary>
		private static string OutOf(string loaded, int capacity)
		{
			return capacity > 0 && loaded.IndexOf('\u221E') < 0 && !loaded.EndsWith("%") ? loaded + "/" + capacity.ToString(CultureInfo.InvariantCulture) : loaded;
		}

		/// <summary>Caliber of a gun, magazine, clip, speedloader or cartridge, as the game names it. Null for anything else.</summary>
		private static string CaliberOf(FVRPhysicalObject o)
		{
			if (o == null) return null;
			try
			{
				FireArmRoundType t;
				FVRFireArm fa = o as FVRFireArm;
				FVRFireArmMagazine mag = o as FVRFireArmMagazine;
				FVRFireArmClip clip = o as FVRFireArmClip;
				FVRFireArmRound round = o as FVRFireArmRound;
				Speedloader sl = o as Speedloader;
				if (fa != null) t = fa.RoundType;
				else if (mag != null) t = mag.RoundType;
				else if (clip != null) t = clip.RoundType;
				else if (round != null) t = round.RoundType;
				else if (sl != null && sl.Chambers != null && sl.Chambers.Count > 0 && sl.Chambers[0] != null) t = sl.Chambers[0].Type;
				else return null;
				return RoundName(t);
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static string RoundName(FireArmRoundType t)
		{
			try
			{
				Dictionary<FireArmRoundType, FVRFireArmRoundDisplayData> dic = AM.SRoundDisplayDataDic;
				FVRFireArmRoundDisplayData dd;
				if (dic != null && dic.TryGetValue(t, out dd) && dd != null && !string.IsNullOrEmpty(dd.DisplayName)) return FixCaliberName(t, dd.DisplayName.Trim().TrimEnd('.'));
			}
			catch (Exception)
			{
				// no ammo manager in this scene: use the type name
			}
			string n = t.ToString();
			string pretty;
			if (PrettyCalibers.TryGetValue(n, out pretty)) return pretty;
			if (n.Length > 1 && n[0] == 'a' && char.IsDigit(n[1])) n = n.Substring(1);
			return n.Replace('_', ' ');
		}

		/// <summary>The game's display name, unless it lost the decimal point of the caliber ("46x30mm" -> "4.6x30mm").</summary>
		private static string FixCaliberName(FireArmRoundType t, string name)
		{
			string pretty;
			if (name == null || !PrettyCalibers.TryGetValue(t.ToString(), out pretty)) return name;
			string a = name.Replace(".", "").Replace(" ", "").ToLowerInvariant();
			string b = pretty.Replace(".", "").Replace(" ", "").ToLowerInvariant();
			bool lostDot = name.IndexOf('.') < 0 && pretty.IndexOf('.') >= 0 && (a == b || b.StartsWith(a) || a.StartsWith(b));
			return lostDot ? pretty : name;
		}

		// Names for calibers whose type name has no decimal point (used when the game has no display name, or lost the point)
		private static readonly Dictionary<string, string> PrettyCalibers = new Dictionary<string, string>
		{
			{ "a46x30mm", "4.6x30mm" }, { "a57x28mm", "5.7x28mm" }, { "a545x18mm", "5.45x18mm" }, { "a47x33mm", "4.7x33mm" },
			{ "a58x42mm", "5.8x42mm" }, { "a65x52mmCarcano", "6.5x52mm Carcano" }, { "a763x25mmMauser", "7.63x25mm Mauser" },
			{ "a765x25mmBorchardt", "7.65x25mm Borchardt" }, { "a765x20mmLongue", "7.65x20mm Longue" },
			{ "a792x57mmMauser", "7.92x57mm Mauser" }, { "a792x33mmKurz", "7.92x33mm Kurz" }, { "a75x54mmFrench", "7.5x54mm French" },
			{ "a762x38mmR", "7.62x38mmR" }, { "a762x42mm", "7.62x42mm" }, { "a762x36mm", "7.62x36mm" },
			{ "a7_7x58mmAriska", "7.7x58mm Arisaka" }, { "a7_5Swiss", "7.5 Swiss" }, { "a6_5Swedish", "6.5 Swedish" }, { "a7_5FK", "7.5 FK" },
			{ "a545_39_Soviet", "5.45x39mm" }, { "a556_45_Nato", "5.56x45mm" }, { "a762_39_Soviet", "7.62x39mm" },
			{ "a762_51_Nato", "7.62x51mm" }, { "a762_54_Mosin", "7.62x54mmR" }, { "a762_25_Tokarev", "7.62x25mm" },
			{ "a9_19_Parabellum", "9x19mm" }, { "a9_18_Makarov", "9x18mm" }, { "a127_108_AntiMaterial", "12.7x108mm" },
			{ "a145_114_AntiMaterial", "14.5x114mm" }, { "a50_BMG", ".50 BMG" }, { "a22_LR", ".22 LR" }, { "a22_250", ".22-250" },
			{ "a3006_Springfield", ".30-06" }, { "a308_Winchester", ".308 Win" }, { "a357_Magnum", ".357 Magnum" },
			{ "a40_SW", ".40 S&W" }, { "a44_Magnum", ".44 Magnum" }, { "a45_ACP", ".45 ACP" }, { "a45_Colt", ".45 Colt" },
			{ "a45_70_Govt", ".45-70" }, { "a380_ACP", ".380 ACP" }, { "a25_ACP", ".25 ACP" }, { "a32ACP", ".32 ACP" },
			{ "a65CBJ", "6.5x25mm CBJ" }, { "a10mmAuto", "10mm Auto" }, { "a357Sig", ".357 SIG" }, { "a9x21mmGyurza", "9x21mm" }
		};

		// Rounds left in a slot when a bigger stack than can be palmed was taken out (put back right after the detach)
		private class Remainder { public StashPage Page; public StashEntry From; public List<string> Rounds; }
		private readonly List<Remainder> _remainders = new List<Remainder>();

		private void Detach(Displayed d)
		{
			FVRFireArmRound big = d.Obj as FVRFireArmRound;
			if (big != null && d.Entry.Proxies != null)
			{
				int shown = big.ProxyRounds != null ? big.ProxyRounds.Count : 0;
				// the card shows at most 5: taking it out gives a palmful
				int palm = Mathf.Min(d.Entry.Proxies.Count, Mathf.Max(0, ItemState.StackMax(big) - 1));
				if (palm > shown)
				{
					ItemState.AddProxies(big, d.Entry.Proxies.GetRange(shown, palm - shown));
					shown = big.ProxyRounds != null ? big.ProxyRounds.Count : shown;
				}
				if (d.Entry.Proxies.Count > shown)
					_remainders.Add(new Remainder { Page = Page, From = d.Entry, Rounds = d.Entry.Proxies.GetRange(shown, d.Entry.Proxies.Count - shown) });
			}
			if (d.Lossy)
				StashBoardPlugin.Log.LogWarning(d.Entry.DisplayName + " was taken out with parts missing (mod missing?).");
			Page.Entries.Remove(d.Entry);
			SaveSoon();
			_displayed.Remove(d.Entry.Id);
			_displayedByObj.Remove(d.Obj);
			UnregisterParts(d.Obj); // its parts work again
			_missingParts.Remove(d.Entry.Id);
			RemoveSlot(d.Entry);
			RemoveItemPointables(d);
			RestoreLayers(d);
			FVRPhysicalObject o = d.Obj;
			o.transform.SetParent(null, true);
			o.transform.localScale = d.OrigScale;
			if (big != null && big.ProxyRounds != null && big.ProxyRounds.Count > 0)
			{
				// rounds added above while it was still shrunk / grown on its card: their size, then the game's layout at full size
				ItemState.FixProxyScale(big, d.OrigScale);
				big.UpdateProxyDisplay();
			}
			BreakOpen.Release(o);
			o.SetIsKinematicLocked(false);
		}

		/// <summary>Put the rest of a taken stack back into its slot: a fresh round of the first class, the others in its data.</summary>
		private void ProcessRemainders()
		{
			if (_remainders.Count == 0) return;
			List<Remainder> list = new List<Remainder>(_remainders);
			_remainders.Clear();
			foreach (Remainder r in list)
			{
				if (r.Rounds == null || r.Rounds.Count == 0) continue;
				StashEntry f = r.From;
				bool placed = false;
				if (r.Page == Page && !_loading)
				{
					string first = r.Rounds[0];
					int bar = first.LastIndexOf('|');
					FVRObject fo;
					if (bar > 0 && IM.OD.TryGetValue(first.Substring(0, bar), out fo) && fo != null)
					{
						FVRFireArmRound round = ItemState.SpawnLoose(fo, transform.TransformPoint(new Vector3(FootprintCenter(f.X, f.Y, f.W, f.H).x, FootprintCenter(f.X, f.Y, f.W, f.H).y, -0.05f / _scale)), transform.rotation);
						// the rest stays as the stack lay; if it does not fit that way, lying down as a new stack would
						if (round != null && (StoreRoundAt(round, f.X, f.Y, f.LocalRot) || StoreRoundAt(round, f.X, f.Y)))
						{
							Displayed nd;
							if (_displayedByObj.TryGetValue(round, out nd))
							{
								nd.Entry.Proxies = r.Rounds.GetRange(1, r.Rounds.Count - 1);
								ItemState.RestoreProxies(round, ShownProxies(round, nd.Entry.Proxies));
								ItemState.LayProxies(round, nd.OrigScale); // added while shown (shrunk / grown)
								SaveSoon();
								RefreshCountText(nd.Entry);
								placed = true;
							}
						}
						else if (round != null) Destroy(round.gameObject);
					}
				}
				if (placed) continue;
				// Could not show it right now: keep it as data, and load it
				StashEntry e = new StashEntry
				{
					Id = Guid.NewGuid().ToString("N"), X = f.X, Y = f.Y, W = f.W, H = f.H, LocalRot = f.LocalRot,
					ItemID = f.ItemID, DisplayName = f.DisplayName, VaultJson = f.VaultJson, Caliber = f.Caliber,
					LongCm = f.LongCm, ShortCm = f.ShortCm, Proxies = r.Rounds.GetRange(1, r.Rounds.Count - 1)
				};
				r.Page.Entries.Add(e);
				SaveSoon();
				StashBoardPlugin.Log.LogWarning("The rest of a stack (" + r.Rounds.Count + " rounds) was kept as data; it is loaded from there.");
				if (r.Page == _pageRef) _syncDue = true; // has no card yet: loaded (SyncShared)
			}
		}

		/// <summary>Re-scan a shown item so that changes made while it was on the board (magazine removed, etc.) are kept.</summary>
		/// <summary>Reads a shown item as the game would save it (at its real size, off the board for a moment).</summary>
		private bool ReadShown(Displayed d, out VaultFile vf, out List<PartState> parts, out List<string> proxies)
		{
			vf = null; parts = null; proxies = null;
			FVRPhysicalObject o = d.Obj;
			if (o == null || o.IsHeld || o.IsAltHeld || o.QuickbeltSlot != null) return false;
			Vector3 lp = o.transform.localPosition;
			Quaternion lr = o.transform.localRotation;
			Vector3 ls = o.transform.localScale;
			try
			{
				o.transform.SetParent(null, true);
				o.transform.localScale = d.OrigScale;
				VaultFile f = new VaultFile();
				if (!ScanItem(f, o) || f.Objects.Count < 1) return false;
				vf = f;
				parts = ItemState.CaptureParts(o);
				proxies = ItemState.CaptureProxies(o);
				List<string> old = d.Entry.Proxies;
				if (o is FVRFireArmRound && old != null && old.Count > proxies.Count)
					proxies.AddRange(old.GetRange(proxies.Count, old.Count - proxies.Count)); // the rest of a big stack
				return true;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Reading " + d.Entry.DisplayName + " failed, keeping the stored data: " + ex.Message);
				return false;
			}
			finally
			{
				o.transform.SetParent(transform, true);
				o.transform.localPosition = lp;
				o.transform.localRotation = lr;
				o.transform.localScale = ls;
			}
		}

		/// <summary>Once, when it has settled on the board: how it looks before the player does anything with it.</summary>
		private void TakeBase(Displayed d)
		{
			if (d.Base != null || d.Lossy) return;
			VaultFile vf; List<PartState> parts; List<string> proxies;
			if (!ReadShown(d, out vf, out parts, out proxies)) return;
			d.Base = vf;
			d.BaseAt = Time.unscaledTime;
			d.BaseParts = parts;
			d.BaseProxies = proxies;
		}

		/// <summary>
		/// Leaving the page: read the item again; if the player changed it (magazine out, slide racked, a part added),
		/// that becomes its stored data. Otherwise the stored data stays exactly as it is. True if it changed.
		/// </summary>
		private bool Rescan(Displayed d)
		{
			VaultFile vf; List<PartState> parts; List<string> proxies;
			if (!ReadShown(d, out vf, out parts, out proxies)) return false;
			string why;
			bool same;
			_partsWhy = "rounds held with it";
			if (d.Base == null)
			{
				// Not settled yet when the page was left: the player cannot have changed it, but it may not be fully
				// built yet (a Modular Workshop gun whose parts are still loading), so its stored data stays as it is.
				StashBoardPlugin.Detail("Re-read: " + d.Entry.DisplayName + " left before it settled; stored data kept.");
				return false;
			}
			same = VaultCompare.Same(d.Base, vf, out why) && SameParts(parts, d.BaseParts) && SameStrings(proxies, d.BaseProxies);
			if (same) return false;
			StashBoardPlugin.Log.LogInfo("Re-read: " + d.Entry.DisplayName + " changed on the board (" + (why ?? "moving parts: " + _partsWhy) + "); saved."
				+ " On the board " + (Time.unscaledTime - d.ShownAt).ToString("0", CultureInfo.InvariantCulture) + " s"
				+ (d.BaseAt > 0f ? ", read as shown " + (d.BaseAt - d.ShownAt).ToString("0.0", CultureInfo.InvariantCulture) + " s after it appeared" : ", not read as shown") + ".");
			LogElementChange(d.Entry, vf);
			d.Entry.VaultJson = JsonUtility.ToJson(vf);
			d.Entry.Parts = parts;
			d.Entry.Proxies = proxies;
			d.Entry.SizeRev = 0; // measured again next time it is shown
			d.Base = vf;
			d.BaseParts = parts;
			d.BaseProxies = proxies;
			return true;
		}

		private static bool SameStrings(List<string> a, List<string> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) return false;
			for (int i = 0; i < na; i++) if (a[i] != b[i]) return false;
			return true;
		}

		private static string _partsWhy = ""; // for the log: which moving part differed last

		/// <summary>
		/// Same moving parts with the same values. Matched by where they are (path, type, n-th): the list's order follows
		/// the object tree, which changes when attachments are put back in another order.
		/// </summary>
		private static bool SameParts(List<PartState> a, List<PartState> b)
		{
			int na = a == null ? 0 : a.Count, nb = b == null ? 0 : b.Count;
			if (na != nb) { _partsWhy = na + " -> " + nb + " part(s)"; return false; }
			if (na == 0) return true;
			Dictionary<string, List<PartState>> byKey = new Dictionary<string, List<PartState>>();
			foreach (PartState y in b)
			{
				if (y == null) continue;
				string key = y.Path + "|" + y.Type + "|" + y.Index;
				List<PartState> l;
				if (!byKey.TryGetValue(key, out l)) byKey[key] = l = new List<PartState>();
				l.Add(y);
			}
			foreach (PartState x in a)
			{
				if (x == null) continue;
				List<PartState> l;
				if (!byKey.TryGetValue(x.Path + "|" + x.Type + "|" + x.Index, out l) || l.Count == 0)
				{
					_partsWhy = "part " + x.Type + (x.Path.Length > 0 ? " at " + x.Path : "") + " not there now";
					return false;
				}
				int hit = -1;
				string diff = null;
				for (int j = 0; j < l.Count && hit < 0; j++)
				{
					string d = PartDiff(x, l[j]);
					if (d == null) hit = j; else if (diff == null) diff = d;
				}
				if (hit < 0) { _partsWhy = diff; return false; }
				l.RemoveAt(hit);
			}
			return true;
		}

		/// <summary>The first value of a moving part that differs, null if all are the same.</summary>
		private static string PartDiff(PartState x, PartState y)
		{
			int vx = x.Values == null ? 0 : x.Values.Count, vy = y.Values == null ? 0 : y.Values.Count;
			if (vx != vy) return x.Type + " values";
			for (int k = 0; k < vx; k++)
				if (!SameValue(x.Values[k], y.Values[k]))
				{
					string v0 = x.Values[k], v1 = y.Values[k];
					return x.Type + (x.Path.Length > 0 ? " at " + x.Path : "") + ": " + (v0.Length > 60 ? v0.Substring(0, 60) : v0) + " -> " + (v1.Length > 60 ? v1.Substring(0, 60) : v1);
				}
			return null;
		}

		/// <summary>"kind:name=value" of a moving part: numbers within a small tolerance (they are never written the same twice).</summary>
		private static bool SameValue(string a, string b)
		{
			if (a == b) return true;
			if (a == null || b == null) return false;
			int ea = a.IndexOf('='), eb = b.IndexOf('=');
			if (ea < 2 || ea != eb || string.CompareOrdinal(a, 0, b, 0, ea) != 0) return false;
			char kind = a[0];
			if (kind != 'f' && kind != 'v' && kind != 'q' && kind != 't') return false;
			string[] pa = a.Substring(ea + 1).Split(','), pb = b.Substring(eb + 1).Split(',');
			if (pa.Length != pb.Length) return false;
			for (int i = 0; i < pa.Length; i++)
			{
				float fa, fb;
				if (!float.TryParse(pa[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fa)
					|| !float.TryParse(pb[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fb)) return false;
				if (Mathf.Abs(fa - fb) > Mathf.Max(0.002f, Mathf.Abs(fa) * 0.001f)) return false;
			}
			return true;
		}

		/// <summary>Diagnostics: parts that a re-save added or dropped (attachments, a bag's contents).</summary>
		private static void LogElementChange(StashEntry e, VaultFile now)
		{
			try
			{
				List<string> before = ElementIds(JsonUtility.FromJson<VaultFile>(e.VaultJson));
				List<string> after = ElementIds(now);
				List<string> added = new List<string>(after), removed = new List<string>(before);
				foreach (string id in before) added.Remove(id);
				foreach (string id in after) removed.Remove(id);
				if (added.Count > 0 || removed.Count > 0)
					StashBoardPlugin.Detail("Re-saved " + e.DisplayName + ":" + (added.Count > 0 ? " + " + string.Join(", ", added.ToArray()) : "")
						+ (removed.Count > 0 ? " - " + string.Join(", ", removed.ToArray()) : ""));
			}
			catch (Exception) { }
		}

		private void TryPlace(FVRPhysicalObject o, HandState hs)
		{
			if (IsShownAnywhere(o)) return;
			if (_loading) return;
			if (CheckStorable(o) != null) return;
			if (!IsFree(hs.X, hs.Y, hs.W, hs.H)) return;
			if (_ammoSlot && SlotRefuses(o) != null) return;
			if (o.transform.parent != null) return;

			// A palmed stack bigger than a slot takes (e.g. 4 grenades where 1 fits): the rest falls out in front of the slot
			FVRFireArmRound heldRounds = o as FVRFireArmRound;
			if (heldRounds != null && heldRounds.ProxyRounds != null && heldRounds.ProxyRounds.Count > 0)
			{
				int max = Mathf.Max(1, SlotMaxRounds(heldRounds));
				int count = 1 + heldRounds.ProxyRounds.Count;
				if (count > max)
				{
					Vector2 fc = FootprintCenter(hs.X, hs.Y, hs.W, hs.H);
					Vector3 spill = transform.TransformPoint(new Vector3(fc.x, fc.y, -0.12f / _scale));
					for (int i = heldRounds.ProxyRounds.Count - 1; i >= max - 1; i--)
					{
						FVRFireArmRound.ProxyRound p = heldRounds.ProxyRounds[i];
						if (p != null && p.ObjectWrapper != null) ItemState.SpawnLoose(p.ObjectWrapper, spill + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
					}
					ItemState.TrimProxies(heldRounds, max - 1);
					Flash((heldRounds.ObjectWrapper != null ? heldRounds.ObjectWrapper.DisplayName + ":  " + max + "  " : "") + L("(" + (count - max) + " over)", "（" + (count - max) + " 発あふれ）"));
				}
			}

			System.Diagnostics.Stopwatch storeWatch = System.Diagnostics.Stopwatch.StartNew();
			VaultFile vf = new VaultFile();
			bool ok = false;
			try { ok = ScanItem(vf, o); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Scan failed: " + ex); }
			if (!ok || vf.Objects == null || vf.Objects.Count < 1)
			{
				StashBoardPlugin.Log.LogWarning("Could not store " + o.name + " (scan failed).");
				return;
			}

			StashEntry e = new StashEntry
			{
				Id = Guid.NewGuid().ToString("N"),
				X = hs.X, Y = hs.Y, W = hs.W, H = hs.H,
				LocalRot = hs.LocalRot,
				ItemID = o.ObjectWrapper.ItemID,
				DisplayName = o.ObjectWrapper.DisplayName,
				VaultJson = JsonUtility.ToJson(vf),
				Caliber = CaliberOf(o),
				LongCm = hs.LongCm,
				SizeRev = SizeRules.RulesRevision,
				ShortCm = hs.ShortCm,
				Parts = ItemState.CaptureParts(o),
				Proxies = ItemState.CaptureProxies(o)
			};
			ItemState.LogScripts(o, e.Parts.Count);
			{
				List<string> ids = ElementIds(vf);
				StashBoardPlugin.Detail("Stored " + e.DisplayName + ": " + ids.Count + " part(s)" + (vf.Objects.Count > 1 ? ", " + (vf.Objects.Count - 1) + " item(s) inside" : "")
					+ " (" + string.Join(", ", ids.ToArray()) + ").");
			}
			if (_ammoSlot && Ammo.WriteFailed)
			{
				Ammo.Save();
				Flash(L("ammo.json could not be saved (see the log), so it was not put in.", "ammo.json を保存できなかったため、スロットに入れていません（ログを参照）。"));
				return;
			}
			if (!_ammoSlot && StashBoardPlugin.Store.WriteFailed)
			{
				// The stash file could not be written last time: leave the item in the world, and try writing again.
				StashBoardPlugin.Store.Save();
				Flash(L("The stash file could not be saved (see the log), so the item was not stored.", "倉庫ファイルを保存できなかったため、アイテムはしまっていません（ログを参照）。"));
				return;
			}
			Page.Entries.Add(e);
			_opened.Add(e.Id); // just stored: real until the game ends
			SaveSoon();
			// a palmed stack of more than 5: the card shows 5, the data keeps all
			FVRFireArmRound heldStack = o as FVRFireArmRound;
			if (heldStack != null) ItemState.TrimProxies(heldStack, ShownProxyCap(heldStack));
			AttachDisplay(o, e, false);
			Displayed placed;
			if (_displayed.TryGetValue(e.Id, out placed)) placed.FitChecked = true; // just measured by the ghost
			_loggedSizes.Add(e.Id);
			LogSize(e, hs.SizeSource, hs.DepthM, e.W, e.H, true);
			foreach (string id in ElementIds(vf)) ModNames.Learn(id);
			Perf.Note("stored " + e.DisplayName + " (" + vf.Objects.Count + " object(s)) in " + storeWatch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms");
		}

		// ---------- game pointer callbacks (called from the hands' Update) ----------

		/// <summary>
		/// The pointer is on a part of this board (the game's pointer, or the board's own with the grab-laser button held).
		/// True if it points at something (an item, a usable button or handle): its beam shows lit.
		/// </summary>
		public bool OnPointed(BoardPointable p, FVRViveHand hand)
		{
			if (_closing || p == null || hand == null) return false;
			int hi = HandIndex(hand);
			Vector3 hitWorld;
			Vector3 hitLocal;
			bool hit = PointerRay(hand, out hitLocal, out hitWorld);
			BoardButton b = p.Target as BoardButton;

			// A window is open: only its own buttons
			if (_modal != ModalKind.None)
			{
				if (b != null && Usable(b))
				{
					b.Hover = true;
					HoverBuzz(hi, hand, b);
					if (hand.Input.TriggerDown) Press(b, hand);
					return true;
				}
				return false;
			}

			bool onGrid = p.Kind == BoardPointable.PointKind.Slot || p.Kind == BoardPointable.PointKind.Surface;
			if (onGrid && hit) SlotHoverBuzz(hi, hand, hitLocal);
			StashEntry pointed = p.Kind == BoardPointable.PointKind.Slot ? p.Target as StashEntry : (onGrid && hit ? EntryAt(hitLocal) : null);
			bool on = false;
			if (pointed != null && _slots.ContainsKey(pointed.Id))
			{
				on = true;
				_tooltipEntry = pointed;
				_tooltipLocal = hit ? hitLocal : _tooltipLocal;
				_tooltipFrame = Time.frameCount;
				if (_trashMode && hand.Input.TriggerDown)
				{
					DeleteEntry(pointed);
					return true;
				}
				// Grip while the name window shows: take the item out into this hand
				if (hand.Input.GripDown && _displayed.ContainsKey(pointed.Id))
				{
					_retrieveHand = hand;
					_retrieveEntry = pointed;
				}
				// An icon: load the item now, or bring it from the other board (trigger or grip; with the grip it comes into the hand)
				else if ((hand.Input.GripDown || hand.Input.TriggerDown) && _iconEntries.Contains(pointed.Id)) PressIcon(pointed, hand);
			}

			if (_dragHand >= 0 || b == null || !Usable(b)) return on;
			b.Hover = true;
			HoverBuzz(hi, hand, b);
			if (b.IsHandle)
			{
				if (hand.Input.GripDown && hi >= 0) StartDrag(hi, hand, true, hitWorld, b);
			}
			else if (b.OnGrip != null && hand.Input.GripDown) Grip(b, hand);
			else if (b.OnTake != null && hand.Input.GripDown && TakePointed(hand)) Take(b, hand, false);
			else if (hand.Input.TriggerDown)
			{
				Press(b, hand);
			}
			return true;
		}

		/// <summary>Press once per frame even if both the pointer and a touching hand report it.</summary>
		private void Press(BoardButton b, FVRViveHand hand)
		{
			if (b.LastPressFrame == Time.frameCount) return;
			b.LastPressFrame = Time.frameCount;
			if (_dropdownOpen && b.Layer == 0 && b != (_ddAnchor ?? _groupButton)) CloseDropdown();
			try { b.OnPress(); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Button " + b.Name + " failed: " + ex); }
		}

		/// <summary>Grip on a button that stands for an item (once per frame, as Press), with an empty hand.</summary>
		private void Grip(BoardButton b, FVRViveHand hand)
		{
			if (b.LastPressFrame == Time.frameCount || hand.CurrentInteractable != null) return;
			b.LastPressFrame = Time.frameCount;
			try { b.OnGrip(hand); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Grip on " + b.Name + " failed: " + ex); }
		}

		/// <summary>
		/// A kind of round in the AMMO list can be taken by pointing: as items, only with the grab laser's button held (POINTER =
		/// ALWAYS: any time). The pointer itself always works there (trigger chooses the kind).
		/// </summary>
		private static bool TakePointed(FVRViveHand hand)
		{
			return PointerAlways || GrabLaserHeld(hand);
		}

		/// <summary>Grip (a handful) or B / Y (one) on a kind of round in the AMMO list, with an empty hand.</summary>
		private void Take(BoardButton b, FVRViveHand hand, bool one)
		{
			if (b.LastPressFrame == Time.frameCount || hand.CurrentInteractable != null) return;
			b.LastPressFrame = Time.frameCount;
			try { b.OnTake(hand, one); }
			catch (Exception ex) { StashBoardPlugin.Log.LogError("Taking rounds failed: " + ex); }
		}

		private static FVRHapticBuzzProfile _hapLight, _hapItem, _hapGrab;

		/// <summary>
		/// Controller vibration, weaker than the game's own: light = a new button, slot or placing position;
		/// grab = a handle taken. Pressing a button does not vibrate.
		/// </summary>
		private static void Buzz(FVRViveHand hand, bool grab)
		{
			Buzz(hand, grab ? 2 : 0);
		}

		/// <summary>kind: 0 = button / handle reached, 1 = item (slot reached, placing position changed), 2 = handle grabbed.</summary>
		private static void Buzz(FVRViveHand hand, int kind)
		{
			if (hand == null || !StashBoardPlugin.Haptics.Value) return;
			try
			{
				FVRHaptics h = hand.Buzzer;
				if (h == null) return;
				if (_hapLight == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInventorySlot != null ? h.Buzz_OnHoverInventorySlot : h.Buzz_OnHoverInteractive;
					if (src != null)
					{
						_hapLight = UnityEngine.Object.Instantiate(src);
						_hapLight.AmpMult = src.AmpMult * 0.45f;
					}
				}
				if (_hapItem == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInventorySlot != null ? h.Buzz_OnHoverInventorySlot : h.Buzz_OnHoverInteractive;
					if (src != null)
					{
						_hapItem = UnityEngine.Object.Instantiate(src);
						_hapItem.AmpMult = src.AmpMult * 0.6f;
					}
				}
				if (_hapGrab == null)
				{
					FVRHapticBuzzProfile src = h.Buzz_OnHoverInteractive != null ? h.Buzz_OnHoverInteractive : h.Buzz_BeginInteraction;
					if (src != null)
					{
						_hapGrab = UnityEngine.Object.Instantiate(src);
						_hapGrab.AmpMult = src.AmpMult * 0.6f;
					}
				}
				FVRHapticBuzzProfile p = kind == 2 ? _hapGrab : kind == 1 ? _hapItem : _hapLight;
				if (p != null) hand.Buzz(p);
			}
			catch (Exception) { /* no vibration on this controller */ }
		}

		/// <summary>
		/// Light buzz when the cursor reaches another item on the grid. Moving inside one item (over the several cells it
		/// takes) or over empty cells does not buzz.
		/// </summary>
		private void SlotHoverBuzz(int hi, FVRViveHand hand, Vector3 lp)
		{
			if (hi < 0 || hi >= _hands.Length) return;
			HandState hs = _hands[hi];
			if (Time.frameCount - hs.SlotFrame > 3) hs.SlotEntry = null; // left the grid for a while: next item buzzes
			hs.SlotFrame = Time.frameCount;
			StashEntry e = null; // empty cells: no buzz
			if (lp.x >= -_bw / 2f && lp.x <= _bw / 2f && lp.y >= -_bh / 2f && lp.y <= _bh / 2f) e = EntryAt(lp);
			if (e != null && e != hs.SlotEntry) Buzz(hand, 1);
			hs.SlotEntry = e;
		}

		/// <summary>Light buzz when the hand reaches another button (or comes back to one after leaving it).</summary>
		private void HoverBuzz(int hi, FVRViveHand hand, BoardButton b)
		{
			if (hi < 0 || hi >= _hands.Length || b == null) return;
			HandState hs = _hands[hi];
			if (hs == null) return;
			if (hs.HoverButton != b || Time.frameCount - hs.HoverFrame > 3) Buzz(hand, false);
			hs.HoverButton = b;
			hs.HoverFrame = Time.frameCount;
		}

		public void OnPointEnded(BoardPointable p, FVRViveHand hand)
		{
			// Nothing to do: hover and the name window fade out by themselves when no longer pointed at.
		}

		private static int HandIndex(FVRViveHand hand)
		{
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return -1;
			for (int i = 0; i < mm.Hands.Length && i < 2; i++) if (mm.Hands[i] == hand) return i;
			return -1;
		}

		/// <summary>The same pointing ray the game's UI pointer uses, hit against the board plane.</summary>
		private bool PointerRay(FVRViveHand hand, out Vector3 hitLocal, out Vector3 hitWorld)
		{
			Vector3 origin = hand.Input.OneEuroPointingPos;
			Vector3 dir = hand.Input.OneEuroPointRotation * Vector3.forward;
			hitLocal = Vector3.zero;
			hitWorld = Vector3.zero;
			Plane plane = new Plane(transform.forward, transform.position);
			Ray ray = new Ray(origin, dir);
			float enter;
			if (!plane.Raycast(ray, out enter) || enter <= 0f || enter > LaserMaxDistance * 2f) return false;
			hitWorld = ray.GetPoint(enter);
			hitLocal = transform.InverseTransformPoint(hitWorld);
			hitLocal.z = 0f;
			return true;
		}

		// ---------- per frame ----------

		// StashBoard's own work per frame (not the items' own scripts), for the PERFORMANCE tab
		private readonly System.Diagnostics.Stopwatch _frameWatch = new System.Diagnostics.Stopwatch();
		private float _frameMsAvg = -1f, _frameMsMax;
		private float _frameMaxResetAt;

		private void LateUpdate()
		{
			int gc0 = Perf.GcCount();
			bool gcBefore = gc0 != _gcSeen && _gcSeen >= 0; // a collection since our last frame (somewhere in the game)
			float gameMs = Time.unscaledDeltaTime * 1000f;  // the whole previous frame
			_frameWatch.Reset();
			_frameWatch.Start();
			try { LateUpdateBoard(); }
			finally
			{
				_frameWatch.Stop();
				float ms = (float)_frameWatch.Elapsed.TotalMilliseconds;
				int gc1 = Perf.GcCount();
				_gcSeen = gc1;
				_frameMsAvg = _frameMsAvg < 0f ? ms : _frameMsAvg + (ms - _frameMsAvg) * 0.02f;
				if (Time.unscaledTime >= _frameMaxResetAt) { _frameMaxResetAt = Time.unscaledTime + 5f; _frameMsMax = 0f; }
				if (ms > _frameMsMax) _frameMsMax = ms;
				if (ms > _frameMsPeak) _frameMsPeak = ms;
				if (_openedAt < 0f) _openedAt = Time.unscaledTime;
				else
				{
					// the game's frames (everything, not just StashBoard)
					if (gameMs > _gameMsPeak) _gameMsPeak = gameMs;
					if (gameMs > 50f) _gameSlow++;
					if (gameMs > 150f) LogSlow("Game frame " + gameMs.ToString("0", CultureInfo.InvariantCulture) + " ms"
						+ (gcBefore ? ", memory cleanup (GC) ran" : ""), Perf.NotesOf(Time.frameCount - 1));
				}
				// StashBoard's own part of this frame
				if (ms > 30f) LogSlow("StashBoard frame " + ms.ToString("0", CultureInfo.InvariantCulture) + " ms"
					+ (gc1 != gc0 && gc0 >= 0 ? ", memory cleanup (GC) ran inside it" : ""), Perf.NotesOf(Time.frameCount));
				// Detailed log: a line every 30 s while the board is open
				if (Time.unscaledTime >= _perfLogAt)
				{
					if (_perfLogAt > 0f && StashBoardPlugin.DetailedLog.Value) LogPerf("30 s");
					else ResetPerf();
					_perfLogAt = Time.unscaledTime + 30f;
				}
			}
		}

		private float _frameMsPeak, _perfLogAt, _gameMsPeak, _openedAt = -1f, _slowLogAt;
		private int _gameSlow, _gcSeen = -1, _slowLines;

		private void LogSlow(string what, string notes)
		{
			// at most 10 lines per 30 s (a bundle being loaded makes many slow frames in a row)
			if (Time.unscaledTime >= _slowLogAt) { _slowLogAt = Time.unscaledTime + 30f; _slowLines = 0; }
			if (notes.Length == 0 && !StashBoardPlugin.DetailedLog.Value) return; // a slow game frame StashBoard had no part in
			if (++_slowLines > 10) return;
			StashBoardPlugin.Log.LogInfo("Slow: " + what + (notes.Length > 0 ? "; StashBoard: " + notes : "; StashBoard did nothing special") + ".");
		}

		private void LogPerf(string span)
		{
			if (IsMini) return; // the board's own line covers it
			string sys = Perf.SystemText();
			StashBoardPlugin.Log.LogInfo("Perf (" + span + "): StashBoard " + Mathf.Max(0f, _frameMsAvg).ToString("0.00", CultureInfo.InvariantCulture) + " ms/frame (max "
				+ _frameMsPeak.ToString("0.00", CultureInfo.InvariantCulture) + " ms); game frames max " + _gameMsPeak.ToString("0", CultureInfo.InvariantCulture)
				+ " ms, " + _gameSlow + " over 50 ms; " + Perf.SaveText() + (StashBoardPlugin.Store.CheckText().Length > 0 ? " [" + StashBoardPlugin.Store.CheckText() + "]" : "")
				+ (StashBoardPlugin.Store.LastWriteMs >= 0f ? " (file written in the background, last " + StashBoardPlugin.Store.LastWriteMs.ToString("0", CultureInfo.InvariantCulture) + " ms)" : "")
				+ "; StashBoard loads " + Budget.Text() + "; game memory " + Perf.MB(Perf.ProcessBytes())
				+ " (Unity " + Perf.MB(Perf.UnityBytes()) + ", scripts " + Perf.MB(Perf.ScriptBytes()) + ")" + (sys.Length > 0 ? "; " + sys : "")
				+ "; shown " + _displayed.Count + " item(s), kept " + _kept.Count + " page(s) / " + KeptItemCount()
				+ " item(s), preload " + (StashBoardPlugin.Preload.Value ? _preloadDone + "/" + _preloadTotal : "off") + ".");
			ResetPerf();
		}

		private void ResetPerf()
		{
			_frameMsPeak = 0f;
			_gameMsPeak = 0f;
			_gameSlow = 0;
			Perf.ResetSaves();
		}

		// Below this much PC memory left (RAM + page file): a warning (preload and kept pages work whatever is left)
		private const long WarnMinFree = 2L * Perf.OneGB;
		private float _memCheckAt, _memWarnAt;
		private bool _memWarned; // logged once each time PC memory gets low

		private void MemoryWatch()
		{
			if (Time.unscaledTime < _memCheckAt) return;
			_memCheckAt = Time.unscaledTime + 2f;
			StashBoardPlugin.Store.PollWrites();
			long free = Perf.CommitFree();
			if (free < 0) return;
			if (free > WarnMinFree + Perf.OneGB / 2) _memWarned = false;
			if (free < WarnMinFree && (!_memWarned || StashBoardPlugin.DetailedLog.Value) && Time.unscaledTime >= _memWarnAt)
			{
				_memWarned = true;
				_memWarnAt = Time.unscaledTime + 60f;
				// Log only: this is Windows' commit limit (what programs have reserved), not free RAM. It can be near its end
				// with plenty of RAM free, and Windows may still grow the page file, so it is no sure sign of a crash.
				long ram, total, commit;
				Perf.SystemMemory(out ram, out total, out commit);
				StashBoardPlugin.Log.LogInfo("Memory: Windows commit has " + Perf.GB(free) + " left (RAM + page file reserved by programs); RAM free "
					+ Perf.GB(ram) + "; game " + Perf.MB(Perf.ProcessBytes()) + ".");
			}
		}

		private void LateUpdateBoard()
		{
			if (_saveAt >= 0f && Time.unscaledTime >= _saveAt) FlushSave();
			MemoryWatch();
			// PERFORMANCE tab open: memory and progress once a second
			if (_statText != null && Time.unscaledTime >= _statNext) UpdateStatPanel();
			MeasureItemSizes();
			if (_closing) return;
			if (IsMini && _miniParent != null && _trashMode != _miniParent._trashMode)
			{
				// the board's TRASH MODE
				_trashMode = _miniParent._trashMode;
				if (_trashFx != null) _trashFx.SetActive(_trashMode);
			}
			UpdateMultiBoard();
			UpdateTablePose();
			UpdateVisePose();
			UpdateVise();
			if (_clearTableAskUntil > 0f && Time.unscaledTime > _clearTableAskUntil) SetClearTableAsk(false);
			FVRMovementManager mm = GM.CurrentMovementManager;
			if (mm == null || mm.Hands == null) return;

			// 0) Grip on a pointed item: put it into the hand (the game's own "retrieve into hand")
			if (_retrieveHand != null && _modal != ModalKind.None) _retrieveHand = null;
			if (_retrieveHand != null)
			{
				FVRViveHand rh = _retrieveHand;
				StashEntry re = _retrieveEntry;
				_retrieveHand = null;
				_retrieveEntry = null;
				Displayed rd;
				if (re != null && _displayed.TryGetValue(re.Id, out rd) && rd.Obj != null && rh.CurrentInteractable == null)
				{
					FVRPhysicalObject ro = rd.Obj;
					Detach(rd);
					try { rh.RetrieveObject(ro); }
					catch (Exception ex) { StashBoardPlugin.Log.LogError("Could not put " + re.DisplayName + " into the hand: " + ex); }
				}
			}

			// 1) Items taken off the board, or destroyed by something else
			List<Displayed> toDetach = null;
			List<string> gone = null;
			foreach (KeyValuePair<string, Displayed> kv in _displayed)
			{
				Displayed d = kv.Value;
				if (d.Obj == null)
				{
					if (gone == null) gone = new List<string>();
					gone.Add(kv.Key);
				}
				else if (d.Obj.IsHeld || d.Obj.IsAltHeld)
				{
					if (toDetach == null) toDetach = new List<Displayed>();
					toDetach.Add(d);
				}
			}
			if (toDetach != null) foreach (Displayed d in toDetach) Detach(d);
			ProcessRemainders();
			if (gone != null)
			{
				foreach (string id in gone)
				{
					Displayed d = _displayed[id];
					_displayed.Remove(id);
					// The object was destroyed by something else (scene clear etc). Its data is kept.
					List<FVRPhysicalObject> deadKeys = new List<FVRPhysicalObject>();
					foreach (KeyValuePair<FVRPhysicalObject, Displayed> kv in _displayedByObj) if (kv.Value == d) deadKeys.Add(kv.Key);
					foreach (FVRPhysicalObject k in deadKeys) _displayedByObj.Remove(k);
					if (Page.Entries.Contains(d.Entry))
					{
						SetSlot(d.Entry, SlotState.NotShown);
						// shown again in a moment (once: if it is destroyed again, the card stays empty until the page is shown again)
						if (_reloadedGone.Add(d.Entry.Id)) StartCoroutine(ReloadGone(d.Entry, _loadToken));
					}
				}
			}

			// 2) Hands: release -> place, held -> ghost, empty -> touch buttons / handles (and own laser if needed)
			HandState placing = null;
			for (int i = 0; i < mm.Hands.Length && i < 2; i++)
			{
				FVRViveHand hand = mm.Hands[i];
				if (hand == null) continue;
				HandState hs = _hands[i];
				FVRPhysicalObject cur = ResolveHeld(hand);

				if (hs.LastHeld != null && hs.LastHeld != cur)
				{
					// Let go: over the bin = delete, over a stack of the same rounds = add to it, over a free place = store
					FVRPhysicalObject o = hs.LastHeld;
					if (o != null && !o.IsHeld && !o.IsAltHeld && o.QuickbeltSlot == null && _modal == ModalKind.None && hs.GhostFor == o)
					{
						if (hs.OverBin) TrashObject(o);
						else if (hs.OverAmmo) DropAtAmmo(o as FVRFireArmRound);
						else if (hs.MergeTarget != null) MergeInto(o, hs.MergeTarget);
						else if (hs.Visible && hs.Valid) TryPlace(o, hs);
					}
					hs.OverBin = false;
					hs.OverAmmo = false;
					hs.MergeTarget = null;
				}
				hs.LastHeld = cur;

				UpdateGhost(hs, hand, cur);
				if ((hs.Visible || hs.OverBin || hs.OverAmmo) && hs.HeadTitle != null) placing = hs;
				{
					// a light buzz when where it would go changes (other cells, the bin, a stack); not for turning in place
					int kind = cur == null ? -1 : hs.OverBin ? 1 : hs.OverAmmo ? 3 : hs.MergeTarget != null ? 2 : hs.Visible ? 0 : -1;
					bool changed = kind != hs.PlaceKind
						|| (kind == 0 && (hs.X != hs.PlaceX || hs.Y != hs.PlaceY || hs.W != hs.PlaceW || hs.H != hs.PlaceH))
						|| (kind == 2 && hs.MergeTarget != hs.PlaceStack);
					if (kind >= 0 && changed) Buzz(hand, 1);
					hs.PlaceKind = kind;
					hs.PlaceX = hs.X; hs.PlaceY = hs.Y; hs.PlaceW = hs.W; hs.PlaceH = hs.H;
					hs.PlaceStack = hs.MergeTarget;
				}

				if (cur == null && hand.CurrentInteractable == null)
				{
					UpdateEmptyHand(i, hand);
				}
				else
				{
					if (_dragHand == i) EndDrag();
					HideLaser(hs);
				}
				if (_closing) return; // CLOSE was pressed
			}
			UpdateMini();
			UpdateDeleted();
			UpdateAmmo();
			if (_ammoSetButton != null) _ammoSetButton.Lit = _hands[0].OverAmmo || _hands[1].OverAmmo; // rounds held there go into this set

			foreach (BoardButton b in _buttons)
			{
				if (b.Renderer == null) continue;
				Material m = b.Lit ? b.LitMat : (b.Hover && Usable(b) ? b.HoverMat : b.Normal);
				if (m == null) m = b.Hover ? _matButtonHover : _matButton;
				if (b.Renderer.sharedMaterial != m) b.Renderer.sharedMaterial = m;
			}
			bool binHot = false;
			foreach (HandState h in _hands) if (h.OverBin) binHot = true;
			if (_binRenderer != null) _binRenderer.sharedMaterial = binHot ? _matBinHot : _matBin;
			if (_cellsDirty) RebuildCells();
			foreach (BoardButton b in _handles)
			{
				Material m = _controlsLocked ? (b.LockedMat ?? b.Normal)
					: (b.Hover && _modal == ModalKind.None) || (_dragHand >= 0 && _dragButton == b) ? b.HoverMat : b.Normal;
				if (m != null && b.Renderer.sharedMaterial != m) b.Renderer.sharedMaterial = m;
			}
			UpdateTrashHover();
			// Hover flags are set again next frame by touch (here) or by the game's pointer (OnPointed, during the hands' Update)
			_hintButton = null;
			foreach (BoardButton b in _buttons)
				if (b.Hover && b.Hint != null && b.Layer == 0 && _modal == ModalKind.None) { _hintButton = b; break; }
			UpdateHelp();
			foreach (BoardButton b in _buttons) b.Hover = false;
			foreach (BoardButton b in _handles) b.Hover = false;

			UpdateTextVisibility();
			UpdateTooltip();
			RefreshLoaded();
			FitLabels();

			UpdatePreloadLine();
			AnimateSource();
			UpdateHeader(placing);

			if (_infoText != null)
			{
				string info = null;
				if (_flashText != null && Time.unscaledTime < _flashUntil) info = _flashText;
				bool message = info != null;
				if (info == null)
				{
					int key = (_loading ? 1 : 0) + (_waitingMods ? 3 : 0) + (Ja ? 13 : 0) + Page.Entries.Count * 5 + _errorEntries.Count * 100003 + _lossyEntries.Count * 7919 + _modMissing.Count * 31 + _iconEntries.Count * 211 + _away.Count * 1000003;
					if (key != _infoKey || _infoIdle == null)
					{
						_infoKey = key;
						_infoIdle = _waitingMods ? L("Waiting for the mods to finish loading...", "mod の読み込みが終わるのを待っています...")
							: _loading ? L("Loading page...", "ページを読み込み中...") : L(Page.Entries.Count + " item(s) on this page", "このページのアイテム " + Page.Entries.Count + " 個");
						if (_errorEntries.Count > 0) _infoIdle += L(", " + _errorEntries.Count + " could not load (orange)", "、読み込めない物 " + _errorEntries.Count + " 個（オレンジ）");
						int lossy = _lossyEntries.Count - _modMissing.Count;
						if (_modMissing.Count > 0) _infoIdle += L(", " + _modMissing.Count + " not loaded: mod missing (yellow)", "、mod がなく読み込んでいない物 " + _modMissing.Count + " 個（黄）");
						if (lossy > 0) _infoIdle += L(", " + lossy + " with missing parts (yellow)", "、部品が欠けている物 " + lossy + " 個（黄）");
						int icons = _iconEntries.Count - _away.Count;
						if (icons > 0) _infoIdle += L(", " + icons + " shown as icons (trigger / grip to load)", "、アイコン表示 " + icons + " 個（トリガー / グリップで読み込み）");
						if (_away.Count > 0) _infoIdle += L(", " + _away.Count + " on another board (trigger / grip to bring here)", "、別のボードにある物 " + _away.Count + " 個（トリガー / グリップでこちらへ）");
					}
					info = _infoIdle;
				}
				FitHeadLine(info, message);
			}
		}

		/// <summary>Top display: the item being placed, else the item being pointed at (name, cells, real size); trash mode warning.</summary>
		private void UpdateHeader(HandState placing)
		{
			if (_headTitle == null) return;
			string title = "", sub = "";
			Color titleColor = Color.white;
			Color subColor = new Color(0.80f, 0.84f, 0.90f, 1f);
			bool pointing = _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id);
			if (placing != null && placing.OverBin)
			{
				title = "LET GO TO DELETE";
				sub = placing.HeadTitle;
				titleColor = new Color(1f, 0.35f, 0.25f, 1f);
			}
			else if (placing != null)
			{
				title = placing.HeadTitle;
				sub = placing.HeadSub;
			}
			else if (_miniBoard != null && _miniBoard._pubFrame >= Time.frameCount - 1)
			{
				// the side panel's small page view: what is held over it / pointed at there
				title = _miniBoard._pubTitle;
				sub = _miniBoard._pubSub;
				titleColor = _miniBoard._pubTitleColor;
				subColor = _miniBoard._pubSubColor;
			}
			else if (PointingAtDeleted())
			{
				DeletedTexts();
				title = _delTitle;
				sub = _delSub;
				if (_trashMode) titleColor = new Color(1f, 0.45f, 0.38f, 1f);
				else if (_delMissing) subColor = MissingColor;
			}
			else if (_trashMode)
			{
				title = "TRASH MODE";
				titleColor = new Color(1f, 0.45f, 0.38f, 1f);
				if (!pointing)
				{
					int tk = (Ja ? 1 : 0) + (PointerAlways ? 2 : 0);
					if (tk != _trashSubKey || _trashSub == null)
					{
						_trashSubKey = tk;
						_trashSub = Ja
							? (PointerAlways ? "アイテムを指すか手を寄せて" : "B / Y を押して指すか手を寄せて") + "トリガーで削除。  -PAGE：ページごと削除。"
							: (PointerAlways ? "Point at or reach an item" : "Hold B / Y and point, or reach an item") + ": trigger deletes it.  -PAGE: a page and its items.";
					}
					sub = _trashSub;
				}
				else
				{
					if (!HeaderCached(_tooltipEntry, true)) _hdrSub = L("Pull the trigger to DELETE:  ", "トリガーで削除：") + NameOf(_tooltipEntry);
					sub = _hdrSub;
				}
			}
			else if (pointing)
			{
				StashEntry e = _tooltipEntry;
				if (!HeaderCached(e, false))
				{
					_hdrTitle = HeaderName(e);
					_hdrSub = e.W + " x " + e.H;
					if (e.LongCm > 0f) _hdrSub += "   " + Mathf.RoundToInt(e.LongCm * 10f) + " x " + Mathf.RoundToInt(e.ShortCm * 10f) + " mm";
					if (_hdrRounds > 0) _hdrSub += "   " + _hdrRounds + L(_hdrRounds == 1 ? " round" : " rounds", " 発");
				}
				title = _hdrTitle;
				sub = _hdrSub;
				// not loaded because a mod is missing: which parts
				List<string> miss;
				if (_modMissing.Contains(e.Id) && _missingParts.TryGetValue(e.Id, out miss))
				{
					sub = (IsMini && _miniParent != null ? _miniParent : this).MissingText(e.Id, miss);
					subColor = MissingColor;
				}
				long hb;
				if (_away.Contains(e.Id))
				{
					sub = L("On another board.  Trigger: bring it here.  Grip: into your hand.", "別のボードにあります。トリガーでこのボードへ、グリップで手に取ります。");
					subColor = new Color(0.75f, 0.85f, 1f, 1f);
				}
				else if (_iconEntries.Contains(e.Id) && _heavyBytes.TryGetValue(e.Id, out hb))
				{
					bool whole = _heavyWhole.Contains(e.Id), ja = Ja;
					if ((object)_iconSubFor != (object)e.Id || _iconSubBytes != hb || _iconSubWhole != whole || _iconSubJa != ja || _iconSub == null)
					{
						_iconSubFor = e.Id;
						_iconSubBytes = hb;
						_iconSubWhole = whole;
						_iconSubJa = ja;
						_iconSub = ja
							? "未読み込み：" + SmallMB(hb) + " MB" + (whole ? "（アイテム全体）" : "（mod ファイルの大きさ。表示したときにアイテム全体を測ります）")
								+ "。トリガーで読み込み、グリップで手に取ります。"
							: "Not loaded: " + SmallMB(hb) + " MB" + (whole ? " (whole item)" : " (its mod files; the whole item is read once shown)")
								+ ".  Trigger: load it.  Grip: into your hand.";
					}
					sub = _iconSub;
					subColor = new Color(0.75f, 0.85f, 1f, 1f);
				}
			}
			else if (_hintButton != null)
			{
				// what the pointed icon button does
				if ((object)_hintFor != (object)_hintButton.Hint)
				{
					_hintFor = _hintButton.Hint;
					int bar = _hintFor.IndexOf('|');
					_hintTitle = bar >= 0 ? _hintFor.Substring(0, bar) : _hintFor;
					_hintSub = bar >= 0 ? _hintFor.Substring(bar + 1) : "";
				}
				title = _hintTitle;
				sub = _hintSub;
				titleColor = Color.Lerp(_pal.Accent, Color.white, 0.35f);
			}
			else if (_groupIndex < Data.Groups.Count)
			{
				// nothing pointed at: which set / page this is
				string gn = Group.Name;
				if ((object)gn != (object)_idleTitleFor || _idleTitle == null) { _idleTitleFor = gn; _idleTitle = gn.ToUpperInvariant(); }
				title = _idleTitle;
				titleColor = _pal.Muted;
				if (_idleSubPage != _pageIndex || _idleSubCount != Group.Pages.Count || _idleSub == null)
				{
					_idleSubPage = _pageIndex;
					_idleSubCount = Group.Pages.Count;
					_idleSub = "PAGE " + (_pageIndex + 1) + " / " + Group.Pages.Count;
				}
				sub = _idleSub;
				subColor = new Color(_pal.Muted.r, _pal.Muted.g, _pal.Muted.b, 0.8f);
			}
			if (IsMini)
			{
				// no top display of its own: the board shows it
				if (placing != null || pointing)
				{
					_pubTitle = title;
					_pubSub = sub;
					_pubTitleColor = titleColor;
					_pubSubColor = subColor;
					_pubFrame = Time.frameCount;
				}
				return;
			}
			if (_rightColW > 0f && title.Length > 0)
			{
				float avail = Mathf.Max(0.05f * _ui, _headTextW - _rightColW);
				int key = Mathf.RoundToInt(avail * 2000f) + Mathf.RoundToInt(TextUnit() * 100000f) * 7919;
				if (title != _fitTitleSrc || key != _fitTitleKey)
				{
					_fitTitleSrc = title;
					_fitTitleKey = key;
					_fitTitle = FitTextToWidth(_headTitle, title, avail, TextUnit());
				}
				title = _fitTitle;
			}
			if (_headTitle.text != title) _headTitle.text = title;
			if (_headTitle.color != titleColor) _headTitle.color = titleColor;
			_headSubFull = sub;
			if (_headSub.color != subColor) _headSub.color = subColor;
		}

		private static readonly Color MissingColor = new Color(1f, 0.82f, 0.35f, 1f);
		private string _headSubFull = "";
		private string _lineSub, _lineInfo, _lineSubFit, _lineInfoFit; // the lower line as last fitted
		private int _lineKey;

		/// <summary>
		/// The top display's lower line: left what is pointed at, right a message or what is on the page. Where both do not fit, a
		/// message stays whole and the left text gives way, else the left text stays whole (before, they were drawn over each other).
		/// </summary>
		private void FitHeadLine(string info, bool message)
		{
			string sub = IsMini ? "" : _headSubFull;
			float unit = TextUnit();
			int key = (Mathf.RoundToInt(_headTextW * 2000f) * 7919 + Mathf.RoundToInt(unit * 100000f)) * 2 + (message ? 1 : 0);
			if (key != _lineKey || sub != _lineSub || info != _lineInfo)
			{
				_lineKey = key;
				_lineSub = sub;
				_lineInfo = info;
				_lineSubFit = sub;
				_lineInfoFit = info;
				float ws = LineWidth(_headSub, sub, unit), wi = LineWidth(_infoText, info, unit), gap = 0.03f * _ui;
				if (ws > 0f && wi > 0f ? ws + gap + wi > _headTextW : ws + wi > _headTextW)
				{
					float rest = _headTextW - Mathf.Min(message ? wi : ws, _headTextW) - gap;
					bool room = rest > 0.12f * _headTextW; // else the other one is not shown at all
					_lineSubFit = message ? (room ? FitTextToWidth(_headSub, sub, rest, unit) : "") : FitTextToWidth(_headSub, sub, _headTextW, unit);
					_lineInfoFit = !message ? (room ? FitTextToWidth(_infoText, info, rest, unit) : "") : FitTextToWidth(_infoText, info, _headTextW, unit);
				}
			}
			if (!IsMini && _headSub != null && _headSub.text != _lineSubFit) _headSub.text = _lineSubFit;
			if (_infoText.text != _lineInfoFit) _infoText.text = _lineInfoFit;
		}

		private static float LineWidth(TextMesh tm, string text, float unit)
		{
			if (tm == null || string.IsNullOrEmpty(text)) return 0f;
			float w = InkWidth(tm, text);
			return w >= 0f ? w * tm.characterSize * unit : text.Length * 5f * tm.characterSize;
		}

		// ---------- top display, right column: how the page came, preload progress ----------

		private static readonly Color PreloadedColor = new Color(0.40f, 1f, 0.62f, 1f);
		private static readonly Color MemoryColor = new Color(0.55f, 0.78f, 1f, 1f);

		/// <summary>A page just opened: say where its items came from (nothing for a page loaded the usual way).</summary>
		private void FlashSource(int restored, List<StashEntry> toLoad)
		{
			int total = restored + toLoad.Count, pre = 0;
			foreach (StashEntry e in toLoad) if (!string.IsNullOrEmpty(e.ItemID) && _preloadFresh.Contains(e.ItemID)) pre++;
			string text = "";
			Color col = Color.white;
			if (restored > 0) { text = restored == total ? "FROM MEMORY" : "FROM MEMORY  " + restored + "/" + total; col = MemoryColor; }
			else if (pre > 0) { text = pre == toLoad.Count ? "PRELOADED" : "PRELOADED  " + pre + "/" + toLoad.Count; col = PreloadedColor; }
			_srcText = text;   // a page opened before the last one faded: replaced (or cleared)
			_srcColor = col;
			_srcStart = Time.unscaledTime;
			if (_headSource != null) _headSource.text = ""; // placed again for the new text
			UpdateRightColumnWidth();
		}

		/// <summary>Shows at its size and color as the page opens, stays a moment, then fades.</summary>
		private void AnimateSource()
		{
			if (_headSource == null) return;
			const float Hold = 1.0f, Fade = 1.6f;
			float t = Time.unscaledTime - _srcStart;
			if (_srcText.Length == 0 || t > Hold + Fade)
			{
				if (_headSource.text.Length > 0) { _headSource.text = ""; UpdateRightColumnWidth(); }
				return;
			}
			if (_headSource.text != _srcText)
			{
				_headSource.text = _srcText;
				float w = InkWidth(_headSource, _srcText);
				float half = w > 0f ? w * _srcSize * TextUnit() / 2f : _srcText.Length * 2.5f * _srcSize;
				_headSource.transform.localPosition = new Vector3(_srcRightX - half, _srcY, -0.003f);
			}
			float a = t <= Hold ? 1f : 1f - Mathf.Clamp01((t - Hold) / Fade);
			Color c = _srcColor;
			c.a = a * a * (3f - 2f * a);
			_headSource.color = c;
		}

		private string _preloadLineShown;
		private int _preloadLineKey = int.MinValue;

		/// <summary>"PRELOAD 64%": how much of what is in range has been loaded ahead. Nothing while preload is off.</summary>
		private void UpdatePreloadLine()
		{
			if (_headPreload == null) return;
			int key = !StashBoardPlugin.Preload.Value || _preloadElsewhere ? -2 : (_preloadPct + 2) * 2 + (_preloadAtLimit ? 1 : 0);
			if (key == _preloadLineKey) return;
			_preloadLineKey = key;
			string t;
			Color c = new Color(0.62f, 0.70f, 0.80f, 1f);
			if (!StashBoardPlugin.Preload.Value || _preloadElsewhere) t = "";
			else if (_preloadAtLimit)
			{
				t = "PRELOAD " + (_preloadPct >= 0 ? _preloadPct + "%  " : "") + "- PC MEMORY LOW";
				c = new Color(1f, 0.62f, 0.35f, 1f);
			}
			else if (_preloadPct < 0) t = "PRELOAD ...";
			else
			{
				t = "PRELOAD " + _preloadPct + "%";
				if (_preloadPct >= 100) c = new Color(0.45f, 0.85f, 0.60f, 1f);
			}
			if ((object)t == (object)_preloadLineShown || t == _preloadLineShown) return;
			_preloadLineShown = t;
			_headPreload.text = t;
			_headPreload.color = c;
			UpdateRightColumnWidth();
		}

		private void UpdateRightColumnWidth()
		{
			float unit = TextUnit(), w = 0f;
			if (_headPreload != null && !string.IsNullOrEmpty(_headPreload.text))
			{
				float iw = InkWidth(_headPreload, _headPreload.text);
				w = Mathf.Max(w, iw > 0f ? iw * _headPreload.characterSize * unit : _headPreload.text.Length * 5f * _headPreload.characterSize);
			}
			if (_srcText.Length > 0 && _headSource != null)
			{
				float iw = InkWidth(_headSource, _srcText);
				w = Mathf.Max(w, iw > 0f ? iw * _srcSize * unit : _srcText.Length * 5f * _srcSize);
			}
			_rightColW = w > 0f ? w + 0.03f * _ui : 0f;
		}

		private readonly Dictionary<string, string> _missingText = new Dictionary<string, string>();

		/// <summary>"Missing mods: A, B, C (+2 more)" for the top display: as many as fit on its lower line (FitHeadLine).</summary>
		private string MissingText(string entryId, List<string> miss)
		{
			float unit = TextUnit();
			float avail = Mathf.Max(0.05f * _ui, _headTextW);
			string key = entryId + "|" + Mathf.RoundToInt(avail * 1000f) + "|" + Mathf.RoundToInt(unit * 10000f) + (Ja ? "|ja" : "");
			string t;
			if (_missingText.TryGetValue(key, out t)) return t;
			if (_missingText.Count > 300) _missingText.Clear();
			List<string> mods = MissingMods(miss, Ja);
			t = L(mods.Count == 1 ? "Missing mod: " : "Missing mods: ", "足りない mod：");
			float k = _headSub.characterSize * unit;
			int shown = 0;
			foreach (string id in mods)
			{
				string add = (shown > 0 ? ", " : "") + id;
				int left = mods.Count - shown - 1;
				string more = left > 0 ? L("  (+" + left + " more)", "（ほか " + left + " 個）") : "";
				float w = InkWidth(_headSub, t + add + more);
				if (shown > 0 && (w < 0f ? (t + add + more).Length > 78 : w * k > avail)) break;
				t += add;
				shown++;
			}
			if (shown < mods.Count) t += L("  (+" + (mods.Count - shown) + " more)", "（ほか " + (mods.Count - shown) + " 個）");
			t = FitTextToWidth(_headSub, t, avail, unit); // one very long name: shortened
			_missingText[key] = t;
			return t;
		}

		/// <summary>For a nameplate: the missing mods, one on each line.</summary>
		private static string MissingLines(List<string> parts)
		{
			const int max = 8;
			List<string> mods = MissingMods(parts, Ja);
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			sb.Append('\n').Append(mods.Count == 1 ? L("Missing mod:", "足りない mod：") : L("Missing mods:", "足りない mod："));
			for (int i = 0; i < mods.Count && i < max; i++) sb.Append("\n   ").Append(mods[i]);
			if (mods.Count > max) sb.Append("\n   ").Append(L("+" + (mods.Count - max) + " more", "ほか " + (mods.Count - max) + " 個"));
			return sb.ToString();
		}

		/// <summary>The mods missing parts come from (learned where they were installed); unknown ones by part name.</summary>
		private static List<string> MissingMods(List<string> parts, bool ja = false)
		{
			List<string> mods = new List<string>();
			int unknown = 0;
			string firstUnknown = null;
			int modular = 0;
			string firstModular = null;
			foreach (string id in parts)
			{
				if (id.StartsWith("MW:", StringComparison.Ordinal)) { modular++; if (firstModular == null) firstModular = id.Substring(3); continue; }
				string m = ModNames.Known(id);
				if (m == null) { unknown++; if (firstUnknown == null) firstUnknown = id; continue; }
				if (!mods.Contains(m)) mods.Add(m);
			}
			if (unknown == 1) mods.Add(ja ? "不明（部品 " + firstUnknown + "）" : "? (part " + firstUnknown + ")");
			else if (unknown > 1) mods.Add(ja ? "不明（部品 " + unknown + " 個、例：" + firstUnknown + "）" : "? (" + unknown + " parts, e.g. " + firstUnknown + ")");
			if (modular == 1) mods.Add(ja ? "Modular Workshop の部品 " + firstModular : "modular part " + firstModular);
			else if (modular > 1) mods.Add(ja ? "Modular Workshop の部品 " + modular + " 個（例：" + firstModular + "）" : modular + " modular parts (e.g. " + firstModular + ")");
			return mods;
		}

		private string _dirtyWhy = "";

		/// <summary>Save after this many seconds (an earlier pending save is kept). why: for the log, filled in by the compiler.</summary>
		private void MarkDirty(float delay = 1f, [System.Runtime.CompilerServices.CallerMemberName] string why = "")
		{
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
			if (_ammoSlot)
			{
				_dirtyWhy = "";
				Ammo.Save(); // its page is in ammo.json
				return;
			}
			Perf.SaveReason(_dirtyWhy);
			_dirtyWhy = "";
			StashBoardPlugin.Store.Save(check);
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

		// ---------- empty hand: touch buttons / handles, own laser fallback ----------

		/// <summary>
		/// The button or handle a hand at lp (board local) touches (touch), or the pointer's hit at lp is on; the one nearest to
		/// the player wins. A handle is touched only by a hand as close as for grabbing a thing (TouchReach from its body).
		/// </summary>
		private BoardButton FindTarget(Vector3 lp, float margin, bool touch)
		{
			BoardButton best = null;
			foreach (BoardButton b in _buttons)
			{
				if (!Usable(b)) continue;
				float dz = (lp.z - b.LocalPos.z) * _scale; // real distance in front of / behind the button
				if (dz < -0.13f || dz > 0.10f) continue;
				if (Mathf.Abs(lp.x - b.LocalPos.x) < b.Size.x / 2f + margin + b.Pad && Mathf.Abs(lp.y - b.LocalPos.y) < b.Size.y / 2f + margin + b.Pad)
					if (best == null || b.LocalPos.z < best.LocalPos.z) best = b;
			}
			if (best != null) return best;
			if (_modal != ModalKind.None) return null;
			foreach (BoardButton b in _handles)
			{
				if (b.Mode == HandleMode.TableHeight || b.Mode == HandleMode.TableSlide || IsViseMode(b.Mode)) continue; // checked on their own (not on the board)
				if (touch)
				{
					if (b.Root == null || b.Renderer == null) continue;
					Vector3 half = b.Renderer.transform.localScale / 2f + Vector3.one * (TouchReach / Mathf.Max(0.001f, _scale));
					Vector3 d = lp - b.Root.localPosition;
					if (Mathf.Abs(d.x) < half.x && Mathf.Abs(d.y) < half.y && Mathf.Abs(d.z) < half.z) return b;
					continue;
				}
				if (lp.z * _scale < -0.15f || lp.z * _scale > 0.08f) continue;
				if (Mathf.Abs(lp.x - b.LocalPos.x) < b.Size.x / 2f + margin * 2f && Mathf.Abs(lp.y - b.LocalPos.y) < b.Size.y / 2f + margin * 2f) return b;
			}
			return null;
		}

		private bool InBoardArea(Vector3 lp)
		{
			float right = (_panelOpen ? _trayPanelR : _trayGridR) + 0.10f * _ui;
			return lp.x >= _trayL - 0.10f * _ui && lp.x <= right && lp.y <= _trayTop + 0.06f * _ui && lp.y >= _trayBot - 0.08f * _ui;
		}

		private void UpdateEmptyHand(int i, FVRViveHand hand)
		{
			HandState hs = _hands[i];
			if (_dragHand == i)
			{
				ContinueDrag(hs, hand);
				UpdateTablePose(); // the table moves with the board in the same frame
				UpdateVisePose();
				return;
			}

			// Touching a button or handle with the hand
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			BoardButton target = FindTarget(lp, 0.015f * _ui, true);
			bool remote = false;
			Vector3 hitWorld = Vector3.zero;

			// Right in front of the grid: an item there is taken by hand (before any pointer)
			if (target == null && _modal == ModalKind.None && TakeByHand(i, hand))
			{
				HideLaser(hs);
				return;
			}

			// Own laser, only when the game's pointer cannot be used. On the grid it works as the game's would
			// (POINTER: always, or with the grab laser's button held); buttons and handles always.
			if (target == null && _pointLayer < 0)
			{
				Vector3 hitLocal;
				if (PointerRay(hand, out hitLocal, out hitWorld) && InBoardArea(hitLocal) && transform.InverseTransformPoint(hand.Input.OneEuroPointingPos).z * _scale < -0.02f)
				{
					target = FindTarget(new Vector3(hitLocal.x, hitLocal.y, _modal != ModalKind.None ? -0.24f : -0.002f), 0.004f * _ui, false);
					bool onGrid = _modal == ModalKind.None && Mathf.Abs(hitLocal.x) <= _bw / 2f && Mathf.Abs(hitLocal.y) <= _bh / 2f;
					bool onItem = target != null && target.OnGrip != null; // the DELETED list: as on the grid
					if (onItem && ((!PointerAlways && !GrabLaserHeld(hand)) || HandAtGrid(hand)))
					{
						target = null;
						HideLaser(hs);
					}
					else if (target == null && onGrid && ((!PointerAlways && !GrabLaserHeld(hand)) || HandAtGrid(hand))) HideLaser(hs);
					else
					{
						ShowLaser(hs, hand.Input.OneEuroPointingPos, hitWorld, target != null);
						remote = true;
						if (onGrid) SlotHoverBuzz(i, hand, hitLocal);
						StashEntry e = onGrid ? EntryAt(hitLocal) : null;
						if (e != null && _slots.ContainsKey(e.Id))
						{
							_tooltipEntry = e;
							_tooltipLocal = hitLocal;
							_tooltipFrame = Time.frameCount;
							if (_trashMode && hand.Input.TriggerDown) { DeleteEntry(e); return; }
							if (hand.Input.GripDown && _displayed.ContainsKey(e.Id)) { _retrieveHand = hand; _retrieveEntry = e; return; }
							if ((hand.Input.GripDown || hand.Input.TriggerDown) && _iconEntries.Contains(e.Id)) { PressIcon(e, hand); return; }
						}
					}
				}
				else HideLaser(hs);
			}
			else HideLaser(hs);

			if (target == null && _modal == ModalKind.None) target = TouchedTableControl(HandPoint(hand));
			if (target == null || _dragHand >= 0) return;
			target.Hover = true;
			HoverBuzz(i, hand, target);
			if (target.IsHandle)
			{
				if (hand.Input.GripDown) StartDrag(i, hand, remote, hitWorld, target);
			}
			else if (target.OnGrip != null && hand.Input.GripDown) Grip(target, hand);
			else if (target.OnTake != null && hand.Input.GripDown && (!remote || TakePointed(hand))) Take(target, hand, false);
			else if (target.OnTake != null && !remote && OneRoundPress(hand)) Take(target, hand, true); // pointing, the button is the grab laser's
			else if (hand.Input.TriggerDown)
			{
				Press(target, hand);
			}
		}

		private void StartDrag(int i, FVRViveHand hand, bool remote, Vector3 hitWorld, BoardButton part)
		{
			if (_modal != ModalKind.None || part == null) return;
			Buzz(hand, true);
			if (_controlsLocked)
			{
				Flash(L("Locked", "ロック中です"));
				return;
			}
			_dragHand = i;
			_dragRemote = remote;
			_dragButton = part;
			_dragStartPos = transform.position;
			_dragStartRot = transform.rotation;
			_dragStartHand = HandPoint(hand);
			_dragStartHandRot = hand.Input.OneEuroPointRotation;
			_dragStartHit = hitWorld;
			_dragRight = transform.right;
			_dragUp = transform.up;
			_dragPivot = (part.Root != null ? part.Root : part.Renderer.transform).position; // knobs turn the board about themselves
			if (part.Mode == HandleMode.TableHeight)
			{
				_dragTableStartDrop = _tableDrop;
				_dragTablePlane = new Plane(FlatForward(), _dragPivot);
				_dragTableStartY = remote ? PointerPlaneY(hand, _dragTablePlane, _dragPivot.y) : HandPoint(hand).y;
			}
			else if (part.Mode == HandleMode.TableSlide)
			{
				_dragTablePlane = new Plane(Vector3.up, _dragPivot);
				_dragTableStartPos = remote ? PointerPlanePoint(hand, _dragTablePlane, _dragPivot) : HandPoint(hand);
			}
			else if (IsViseMode(part.Mode)) StartViseDrag(hand, remote, part);
			_dragPlane = new Plane(transform.forward, transform.position);
		}

		/// <summary>
		/// Bars: move along one board axis only (up/down on the side handles, left/right on the bottom one; a tilted board moves along its tilt).
		/// Knobs sit on the axis they turn about: side knobs = tilt (about the board's left-right axis), bottom knob = turn
		/// (about the world's vertical). The board follows the direction of the hand (turn the wrist) / of the pointer, about that axis only.
		/// </summary>
		private void ContinueDrag(HandState hs, FVRViveHand hand)
		{
			if (!hand.Input.GripPressed || _dragButton == null)
			{
				EndDrag();
				HideLaser(hs);
				return;
			}
			HandleMode mode = _dragButton.Mode;
			if (mode == HandleMode.TableHeight)
			{
				// the table follows the box up / down
				float y = _dragRemote ? PointerPlaneY(hand, _dragTablePlane, _dragTableStartY) : HandPoint(hand).y;
				_tableDrop = Mathf.Clamp(_dragTableStartDrop - (y - _dragTableStartY), TableDropMin, TableDropMax);
				UpdateTablePose();
				HideLaser(hs);
				return;
			}
			if (mode == HandleMode.TableSlide)
			{
				// the whole board (and its table) follows the bar toward you / away, level
				Vector3 p = _dragRemote ? PointerPlanePoint(hand, _dragTablePlane, _dragTableStartPos) : HandPoint(hand);
				Vector3 f = FlatForward();
				transform.position = _dragStartPos + f * Vector3.Dot(p - _dragTableStartPos, f);
				UpdateTablePose();
				HideLaser(hs);
				return;
			}
			if (IsViseMode(mode))
			{
				ContinueViseDrag(hand, mode);
				HideLaser(hs);
				return;
			}
			if (mode == HandleMode.Yaw || mode == HandleMode.Pitch)
			{
				Vector3 axis = mode == HandleMode.Yaw ? Vector3.up : _dragRight;
				// The knob is on the axis, so the hand's position says nothing: use its direction
				Vector3 v0 = _dragStartHandRot * Vector3.forward;
				Vector3 v1 = hand.Input.OneEuroPointRotation * Vector3.forward;
				v0 = Vector3.ProjectOnPlane(v0, axis);
				v1 = Vector3.ProjectOnPlane(v1, axis);
				if (v0.sqrMagnitude > 1e-6f && v1.sqrMagnitude > 1e-6f)
				{
					float ang = SignedAngle(v0, v1, axis);
					Quaternion r = Quaternion.AngleAxis(ang, axis) * _dragStartRot;
					Quaternion nr = NoRoll(r * Vector3.forward, _dragStartRot);
					// about the knob: it stays where it is, the rest of the board swings around it
					Quaternion delta = nr * Quaternion.Inverse(_dragStartRot);
					transform.rotation = nr;
					transform.position = _dragPivot + delta * (_dragStartPos - _dragPivot);
				}
				HideLaser(hs);
				return;
			}
			Vector3 d;
			if (_dragRemote)
			{
				Ray ray = new Ray(hand.Input.OneEuroPointingPos, hand.Input.OneEuroPointRotation * Vector3.forward);
				float enter;
				if (!_dragPlane.Raycast(ray, out enter) || enter <= 0f || enter > LaserMaxDistance * 2f) return;
				Vector3 hitWorld = ray.GetPoint(enter);
				d = hitWorld - _dragStartHit;
				if (_pointLayer < 0) ShowLaser(hs, hand.Input.OneEuroPointingPos, hitWorld, true);
			}
			else
			{
				d = HandPoint(hand) - _dragStartHand;
				HideLaser(hs);
			}
			Vector3 dir = mode == HandleMode.MoveY ? _dragUp : _dragRight;
			transform.position = _dragStartPos + dir * Vector3.Dot(d, dir);
		}

		private static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
		{
			float a = Vector3.Angle(from, to);
			return Vector3.Dot(axis, Vector3.Cross(from, to)) < 0f ? -a : a;
		}

		/// <summary>Rotation that looks along f with no roll (its right side stays level); tilt limited to 80 degrees.</summary>
		private static Quaternion NoRoll(Vector3 f, Quaternion fallback)
		{
			if (f.sqrMagnitude < 1e-6f) return fallback;
			f.Normalize();
			float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 80f);
			Vector3 flat = new Vector3(f.x, 0f, f.z);
			float yaw;
			if (flat.sqrMagnitude > 1e-6f) yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
			else
			{
				Vector3 ff = fallback * Vector3.forward;
				yaw = Mathf.Atan2(ff.x, ff.z) * Mathf.Rad2Deg;
			}
			return Quaternion.Euler(-pitch, yaw, 0f);
		}

		private void EndDrag()
		{
			if (_dragHand < 0) return;
			_dragHand = -1;
			_dragButton = null;
			SaveBoardPlace();
		}

		private void EndAllDrags()
		{
			if (_dragHand >= 0) EndDrag();
		}

		/// <summary>After a drag: the board's own place is not kept (it always opens at the same place); the table's height and distance are.</summary>
		private void SaveBoardPlace()
		{
			SaveTable();
		}

		private void ShowLaser(HandState hs, Vector3 from, Vector3 to, bool onTarget)
		{
			if (hs.Laser == null)
			{
				GameObject go = new GameObject("Laser");
				go.transform.SetParent(transform, false);
				LineRenderer lr = go.AddComponent<LineRenderer>();
				lr.useWorldSpace = true;
				lr.positionCount = 2;
				lr.startWidth = 0.003f;
				lr.endWidth = 0.002f;
				lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				lr.receiveShadows = false;
				lr.sharedMaterial = _matLaser;
				hs.Laser = lr;
				hs.LaserDot = MakeQuad("LaserDot", Vector3.zero, new Vector2(0.014f * _ui, 0.014f * _ui), _matLaserDot);
			}
			hs.Laser.gameObject.SetActive(true);
			hs.Laser.sharedMaterial = onTarget ? _matLaserOn : _matLaser;
			hs.Laser.SetPosition(0, from);
			hs.Laser.SetPosition(1, to);
			hs.LaserDot.SetActive(true);
			Vector3 l = transform.InverseTransformPoint(to);
			hs.LaserDot.transform.localPosition = new Vector3(l.x, l.y, -0.006f);
		}

		private static void HideLaser(HandState hs)
		{
			if (hs.Laser != null && hs.Laser.gameObject.activeSelf) hs.Laser.gameObject.SetActive(false);
			if (hs.LaserDot != null && hs.LaserDot.activeSelf) hs.LaserDot.SetActive(false);
		}

		// ---------- ghost ----------

		private readonly HashSet<string> _noGhostLogged = new HashSet<string>();

		/// <summary>Detailed log, once per item and reason: a held item at the board that gets no place shown (to find why).</summary>
		private void NoGhostWhy(FVRPhysicalObject o, FVRViveHand hand, string why)
		{
			if (!StashBoardPlugin.DetailedLog.Value || o == null) return;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			if (Mathf.Abs(lp.z * _scale) > 0.25f || Mathf.Abs(lp.x) > _bw / 2f || Mathf.Abs(lp.y) > _bh / 2f) return; // not at the board
			string key = o.GetInstanceID() + why;
			if (!_noGhostLogged.Add(key)) return;
			StashBoardPlugin.Detail("No place shown for " + (o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name) + " held at the board: " + why
				+ " (parent " + (o.transform.parent != null ? o.transform.parent.name : "none") + ", kinematic " + (o.RootRigidbody != null && o.RootRigidbody.isKinematic) + ").");
		}

		private string UpdateGhost(HandState hs, FVRViveHand hand, FVRPhysicalObject o)
		{
			hs.OverBin = false;
			hs.OverAmmo = false;
			hs.MergeTarget = null;
			if (o == null || IsShownAnywhere(o))
			{
				// Rebuilt on the next grab, so attachment changes are picked up.
				if (hs.GhostRoot != null) DestroyGhost(hs);
				if (o != null) NoGhostWhy(o, hand, "it counts as an item shown on a board");
				return null;
			}
			if (_modal != ModalKind.None)
			{
				HideGhost(hs);
				return null;
			}
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			string heldName = o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name;

			// The hand at the trash bin: let go = delete
			if (HandAtBin(lp))
			{
				HideGhost(hs);
				if (hs.GhostFor != o) { DestroyGhost(hs); hs.GhostFor = o; }
				hs.OverBin = true;
				hs.HeadTitle = heldName;
				return null;
			}

			// Rounds in front of the AMMO tab: let go = into its set
			FVRFireArmRound live = o as FVRFireArmRound;
			if (live != null && live.IsSpent) live = null;
			if (live != null && HandAtAmmo(lp))
			{
				HideGhost(hs);
				if (hs.GhostFor != o) { DestroyGhost(hs); hs.GhostFor = o; }
				hs.OverAmmo = true;
				hs.HeadTitle = "STORE ROUNDS";
				hs.HeadSub = AmmoDropText(RoundsGoTo());
				return null;
			}

			if (IsMini)
			{
				Vector3 pp = _miniParent.transform.InverseTransformPoint(HandPoint(hand));
				if (_miniParent.HandAtBin(pp) || (live != null && _miniParent.HandAtAmmo(pp)))
				{
					HideGhost(hs); // the bin or the AMMO tab it is next to comes first
					return null;
				}
			}

			// The item counts as over the grid when any part of it is at the board's face (a muzzle pushed in works);
			// it goes where that part is (the middle of what is at the face, seen straight on the board).
			// The side panel's small page view is a board of its own, judged the same way: it takes the item when that middle is over it.
			if (lp.z * _scale < -2.0f || lp.z * _scale > 1.0f)
			{
				HideGhost(hs);
				return null;
			}
			Bounds mb;
			if (hs.GhostFor == o && hs.GhostRoot != null) mb = hs.GhostBounds;
			else
			{
				if (hs.MeasuredFor != o || Time.frameCount % 15 == 0)
				{
					hs.MeasuredFor = o;
					hs.MeasuredBounds = ComputeLocalBounds(o.transform);
				}
				mb = hs.MeasuredBounds;
			}

			Vector3 itemMid;
			if (!IsMini && _miniBoard != null && !_miniBoard._closing && _miniBoard.ItemAtGridNow(o, mb, out itemMid))
			{
				HideGhost(hs);
				return null;
			}
			if (!ItemAtGridNow(o, mb, out itemMid))
			{
				HideGhost(hs);
				if (Mathf.Abs(lp.z * _scale) < 0.25f && Mathf.Abs(lp.x) < _bw / 2f && Mathf.Abs(lp.y) < _bh / 2f)
					NoGhostWhy(o, hand, "the item is not at the grid (measured " + mb.size.ToString("F2") + " m)");
				return null;
			}
			if (hs.GhostFor != o || hs.GhostRoot == null) BuildGhost(hs, o);
			else if (Time.frameCount % 15 == 0)
			{
				// Stock folded / attachment changed while holding: measure and redraw the ghost
				Bounds nb = ComputeLocalBounds(o.transform);
				if ((nb.size - hs.GhostBounds.size).magnitude > 0.01f) BuildGhost(hs, o);
			}

			// A round over a stack of the same caliber: let go = add it to the stack
			FVRFireArmRound heldRound = o as FVRFireArmRound;
			string mergeWhy = null;
			if (heldRound != null)
			{
				StashEntry te = EntryAt(itemMid);
				Displayed td;
				if (te != null && ShownHereOrThere(te, out td))
				{
					FVRFireArmRound tr = td.Obj as FVRFireArmRound;
					if (tr != null && CanMergeInto(te, tr, heldRound, out mergeWhy))
					{
						ShowMergeGhost(hs, te);
						hs.MergeTarget = te;
						hs.HeadTitle = "ADD TO STACK";
						int a = DataCount(te), b = ItemState.StackCount(heldRound), mx = SlotMaxRounds(tr);
						int over = Mathf.Max(0, a + b - mx);
						hs.HeadSub = heldName + ":  " + a + " + " + b + " -> " + Mathf.Min(mx, a + b) + " / " + mx + (over > 0 ? "   " + L("(" + over + " fall out)", "（" + over + " 発あふれます）") : "");
						return null;
					}
				}
			}

			Quaternion lr = OrientForBoard(Quaternion.Inverse(transform.rotation) * o.transform.rotation, hs.SizeBounds,
				o.ObjectWrapper != null ? StashBoardPlugin.Sizes.GetFace(o.ObjectWrapper.ItemID) : null, IsLongGun(o, hs.SizeBounds));
			int w, h;
			if (StashBoardPlugin.Sizes.ModelMode)
			{
				// Measured from the item itself: its size with the thinnest side toward you, whichever way it faces
				bool sameItem = hs.GhostFor == o && hs.Visible;
				int kw = sameItem ? hs.W : 0, kh = sameItem ? hs.H : 0;
				if (hs.FpFor == o && hs.FpSize == hs.SizeBounds.size && hs.FpRot == lr && hs.FpKeepW == kw && hs.FpKeepH == kh)
				{
					w = hs.FpW;
					h = hs.FpH;
				}
				else
				{
					string src;
					Footprint(o, hs.SizeBounds, lr, out w, out h, out src, out hs.LongCm, out hs.ShortCm, out hs.DepthM, kw, kh);
					hs.SizeSource = src;
					hs.FpFor = o; hs.FpSize = hs.SizeBounds.size; hs.FpRot = lr; hs.FpKeepW = kw; hs.FpKeepH = kh;
					hs.FpW = w; hs.FpH = h;
				}
			}
			else
			{
				Vector3 fwd = lr * Vector3.forward;
				bool vertical = Mathf.Abs(fwd.y) > Mathf.Abs(fwd.x);
				w = vertical ? hs.BaseH : hs.BaseW;
				h = vertical ? hs.BaseW : hs.BaseH;
				if (_ammoSlot) w = h = 1;
			}

			float col = (itemMid.x + _bw / 2f) / _cs;
			float row = (_bh / 2f - itemMid.y) / _cs;
			int x = Mathf.Clamp(Mathf.RoundToInt(col - w / 2f), 0, Mathf.Max(0, _cols - w));
			int y = Mathf.Clamp(Mathf.RoundToInt(row - h / 2f), 0, Mathf.Max(0, _rows - h));

			string reason = hs.StorableReason;
			if (reason == null && mergeWhy != null) reason = mergeWhy;
			if (reason == null && _ammoSlot) reason = SlotRefuses(o);
			if (reason == null && (w > _cols || h > _rows)) reason = L("Too big for this direction", "この向きでは大きすぎます");
			if (reason == null && _loading) reason = L("Page is loading...", "ページを読み込み中です...");
			if (reason == null && !IsFree(x, y, w, h)) reason = _ammoSlot ? L("Take out what is in it first", "先に中の物を取り出してください") : L("No space here", "ここには空きがありません");

			hs.Visible = true;
			hs.Valid = reason == null;
			hs.X = x; hs.Y = y; hs.W = w; hs.H = h;
			hs.LocalRot = lr;

			Vector3 pos;
			float scale;
			ComputePose(hs.GhostBounds, x, y, Mathf.Min(w, _cols), Mathf.Min(h, _rows), lr, out pos, out scale);

			if (!hs.GhostRoot.activeSelf) hs.GhostRoot.SetActive(true);
			Vector2 c = FootprintCenter(x, y, w, h);
			hs.GhostRect.transform.localPosition = new Vector3(c.x, c.y, -0.003f);
			if (hs.RectW != w || hs.RectH != h || hs.RectValid != hs.Valid)
			{
				hs.RectW = w;
				hs.RectH = h;
				hs.RectValid = hs.Valid;
				float fa = Mathf.Clamp01(StashBoardPlugin.FootprintAlpha.Value);
				Color line = hs.Valid ? new Color(0.85f, 1f, 0.9f, 0.95f) : new Color(1f, 0.3f, 0.3f, 0.95f);
				Color fill = hs.Valid ? new Color(0.3f, 1f, 0.45f, fa) : new Color(1f, 0.2f, 0.2f, Mathf.Clamp01(Mathf.Max(fa * 3f, 0.12f)));
				List<Vector3> v = new List<Vector3>();
				List<Color> cl = new List<Color>();
				List<int> t = new List<int>();
				AddRoundRect(v, cl, t, Vector2.zero, w * _cs - _cs * 0.06f, h * _cs - _cs * 0.06f, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.035f, 0.006f), line);
				ApplyMesh(hs.GhostRectMesh, v, cl, t);
			}
			if (hs.GhostMeshRoot != null)
			{
				if (!hs.GhostMeshRoot.activeSelf) hs.GhostMeshRoot.SetActive(true);
				hs.GhostMeshRoot.transform.localPosition = pos;
				hs.GhostMeshRoot.transform.localRotation = lr;
				hs.GhostMeshRoot.transform.localScale = Vector3.one * scale;
			}

			hs.HeadTitle = heldName;
			FVRFireArmRound hr = o as FVRFireArmRound;
			int stackCnt = 0, stackMax = 0;
			if (reason == null && hr != null)
			{
				stackCnt = ItemState.StackCount(hr);
				stackMax = Mathf.Max(1, SlotMaxRounds(hr));
			}
			if (hs.SubW != w || hs.SubH != h || (object)hs.SubSrc != (object)hs.SizeSource || (object)hs.SubReason != (object)reason
				|| hs.SubCnt != stackCnt || hs.SubMx != stackMax || hs.HeadSub == null)
			{
				hs.SubW = w; hs.SubH = h; hs.SubSrc = hs.SizeSource; hs.SubReason = reason; hs.SubCnt = stackCnt; hs.SubMx = stackMax;
				hs.HeadSub = _ammoSlot ? reason ?? L("Let go: into the AMMO slot", "離すと、AMMO のスロットに入ります") : w + " x " + h + "   " + hs.SizeSource + (reason != null ? "   - " + reason : "");
				if (stackCnt > stackMax) hs.HeadSub += "   " + L("(" + stackMax + " fit, " + (stackCnt - stackMax) + " fall out)", "（" + stackMax + " 発入り、" + (stackCnt - stackMax) + " 発あふれます）");
			}
			return reason;
		}

		/// <summary>Green frame on the stack the held round will be added to (no item copy).</summary>
		private void ShowMergeGhost(HandState hs, StashEntry t)
		{
			hs.Visible = true;
			hs.Valid = true;
			if (!hs.GhostRoot.activeSelf) hs.GhostRoot.SetActive(true);
			if (hs.GhostMeshRoot != null) hs.GhostMeshRoot.SetActive(false);
			Vector2 c = FootprintCenter(t.X, t.Y, t.W, t.H);
			hs.GhostRect.transform.localPosition = new Vector3(c.x, c.y, -0.003f);
			if (hs.RectW != t.W || hs.RectH != t.H || !hs.RectValid)
			{
				hs.RectW = t.W;
				hs.RectH = t.H;
				hs.RectValid = true;
				Color line = new Color(0.85f, 1f, 0.9f, 0.95f);
				Color fill = new Color(0.3f, 1f, 0.45f, 0.18f);
				List<Vector3> v = new List<Vector3>();
				List<Color> cl = new List<Color>();
				List<int> tr = new List<int>();
				AddRoundRect(v, cl, tr, Vector2.zero, t.W * _cs - _cs * 0.06f, t.H * _cs - _cs * 0.06f, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.035f, 0.006f), line);
				ApplyMesh(hs.GhostRectMesh, v, cl, tr);
			}
		}

		/// <summary>Add the round (stack) let go over a stored stack of the same caliber.</summary>
		private void MergeInto(FVRPhysicalObject o, StashEntry t)
		{
			Displayed td;
			FVRFireArmRound held = o as FVRFireArmRound;
			if (held == null || !Page.Entries.Contains(t)) return;
			if (_away.Contains(t.Id)) BringHere(t); // the stack is on another board
			if (!_displayed.TryGetValue(t.Id, out td)) return;
			FVRFireArmRound tr = td.Obj as FVRFireArmRound;
			string why;
			if (tr == null || !CanMergeInto(t, tr, held, out why)) return;
			int offered = ItemState.StackCount(held);
			int moved = 0;
			try
			{
				// Fill the slot up to its limit (data); whatever does not fit falls out in front of the stack
				Vector3 spill = transform.TransformPoint(new Vector3(FootprintCenter(t.X, t.Y, t.W, t.H).x, FootprintCenter(t.X, t.Y, t.W, t.H).y, -0.12f / _scale));
				List<KeyValuePair<FireArmRoundClass, FVRObject>> all = new List<KeyValuePair<FireArmRoundClass, FVRObject>>();
				all.Add(new KeyValuePair<FireArmRoundClass, FVRObject>(held.RoundClass, held.ObjectWrapper));
				if (held.ProxyRounds != null)
					foreach (FVRFireArmRound.ProxyRound p in held.ProxyRounds)
						if (p != null && p.ObjectWrapper != null) all.Add(new KeyValuePair<FireArmRoundClass, FVRObject>(p.Class, p.ObjectWrapper));
				int free = SlotFree(t, tr);
				foreach (KeyValuePair<FireArmRoundClass, FVRObject> kv in all)
				{
					if (moved < free && kv.Value != null)
					{
						AddRoundToEntry(t, tr, kv.Key, kv.Value);
						moved++;
					}
					else ItemState.SpawnLoose(kv.Value, spill + UnityEngine.Random.insideUnitSphere * 0.03f, transform.rotation);
				}
				ItemState.LayProxies(tr, td.OrigScale); // shown shrunk / grown: spaced as at full size
				Destroy(held.gameObject);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Could not add the rounds to the stack: " + ex);
				return;
			}
			SaveSoon();
			RefreshCountText(t);
			StartCoroutine(RefitLater(td, 0.1f, false));
			Flash(NameOf(t) + ":  " + DataCount(t) + (moved < offered ? "  " + L("(" + (offered - moved) + " over)", "（" + (offered - moved) + " 発あふれ）") : ""));
		}

		/// <summary>Called by the round patch when a round is let go: keep a palmed stack together if it goes onto the board.</summary>
		public bool KeepStackOnRelease(FVRFireArmRound r)
		{
			if (_closing || _modal != ModalKind.None || r == null) return false;
			foreach (HandState hs in _hands)
				if (hs.GhostFor == r && (hs.OverBin || hs.OverAmmo || hs.MergeTarget != null || (hs.Visible && hs.Valid))) return true;
			return false;
		}

		/// <summary>B / Y (streamlined controllers) or touchpad up (others): the game's "take one round out" press.</summary>
		private static bool OneRoundPress(FVRViveHand hand)
		{
			return hand.IsInStreamlinedMode
				? hand.Input.BYButtonDown
				: hand.Input.TouchpadDown && hand.Input.TouchpadAxes.magnitude > 0.1f && Vector2.Angle(hand.Input.TouchpadAxes, Vector2.up) < 45f;
		}

		/// <summary>The cell under a board-local point (clamped to the grid).</summary>
		private void CellAt(Vector3 lp, out int x, out int y)
		{
			x = Mathf.Clamp(Mathf.FloorToInt((lp.x + _bw / 2f) / _cs), 0, _cols - 1);
			y = Mathf.Clamp(Mathf.FloorToInt((_bh / 2f - lp.y) / _cs), 0, _rows - 1);
		}

		private StashEntry EntryAtCell(int x, int y)
		{
			foreach (StashEntry e in Page.Entries)
				if (x >= e.X && x < e.X + e.W && y >= e.Y && y < e.Y + e.H) return e;
			return null;
		}

		/// <summary>
		/// Where one round goes: the slot under the hand. A stack of the same rounds with room -> target;
		/// an empty cell -> new stack there (target null, ok true); anything else (full, other item) -> not here (ok false).
		/// </summary>
		private bool RoundSlot(Vector3 lp, FireArmRoundType type, out FVRFireArmRound target, out int cx, out int cy)
		{
			target = null;
			CellAt(lp, out cx, out cy);
			StashEntry under = EntryAtCell(cx, cy);
			if (under == null) return true;
			Displayed d;
			if (!ShownHereOrThere(under, out d)) return false;
			FVRFireArmRound r = d.Obj as FVRFireArmRound;
			if (r == null || r.RoundType != type || r.IsSpent || SlotFree(under, r) <= 0) return false;
			if (!_displayed.ContainsKey(under.Id) && !BringHere(under)) return false; // from another board
			target = r;
			return true;
		}

		/// <summary>One more round onto a stored stack.</summary>
		private void AddToStack(FVRFireArmRound target, FireArmRoundClass cls, FVRObject fo)
		{
			Displayed d;
			if (!_displayedByObj.TryGetValue(target, out d)) return;
			AddRoundToEntry(d.Entry, target, cls, fo);
			ItemState.LayProxies(target, d.OrigScale); // shown shrunk / grown: spaced as at full size
			SaveSoon();
			RefreshCountText(d.Entry);
			MarkDirty();
			StartCoroutine(RefitLater(d, 0.1f, false));
		}

		/// <summary>Store a loose round as a new stack in cell (cx, cy). False if it could not be stored (the round is left as it is).</summary>
		private bool StoreRoundAt(FVRFireArmRound round, int cx, int cy, Quaternion? keepRot = null)
		{
			HandState tmp = new HandState();
			Bounds full = ComputeLocalBounds(round.transform);
			tmp.SizeBounds = full;
			// as the stack it came from lay (the rest of a stack), else lying down, pointing right
			tmp.LocalRot = keepRot.HasValue ? keepRot.Value : OrientForBoard(Quaternion.LookRotation(Vector3.right, Vector3.up), full, null, false);
			int w, h;
			string src;
			Footprint(round, full, tmp.LocalRot, out w, out h, out src, out tmp.LongCm, out tmp.ShortCm, out tmp.DepthM);
			tmp.SizeSource = src;
			cx = Mathf.Clamp(cx, 0, Mathf.Max(0, _cols - w));
			cy = Mathf.Clamp(cy, 0, Mathf.Max(0, _rows - h));
			if (!IsFree(cx, cy, w, h)) return false;
			tmp.X = cx; tmp.Y = cy; tmp.W = w; tmp.H = h;
			TryPlace(round, tmp);
			return _displayedByObj.ContainsKey(round);
		}

		/// <summary>
		/// Magazine / clip / speedloader patch: B / Y over the grid moves the top round into the slot under the hand (a stack of the
		/// same rounds, or a new stack in an empty cell); full stack / other item there: false, so the game ejects the round as usual
		/// (it falls). In front of the AMMO tab it goes into the tab's set; without room there it stays in. M134 boxes give no rounds.
		/// </summary>
		public bool TryUnloadRound(FVRPhysicalObject mag, FVRViveHand hand)
		{
			if (_closing || _ammoSlot || _modal != ModalKind.None || mag == null || hand == null) return false;
			if (!OneRoundPress(hand) || hand.CurrentInteractable != mag) return false;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			bool ammo = HandAtAmmo(lp);
			if (!ammo && !OverGrid(lp)) return false;
			FireArmRoundType type;
			FireArmRoundClass cls;
			FVRObject fo;
			if (mag is MinigunBox) return true; // nothing happens (the game's own eject fails on it)
			if (!CanBeEmptied(mag) || !TopRound(mag, out type, out cls, out fo)) return false;
			if (ammo)
			{
				if (StoreOne(fo, cls)) RemoveTop(mag);
				return true;
			}
			if (_loading) { Flash(L("Page is loading...", "ページを読み込み中です...")); return true; }
			FVRFireArmRound target;
			int cx, cy;
			if (!RoundSlot(lp, type, out target, out cx, out cy)) return false;
			if (target != null)
			{
				RemoveTop(mag);
				AddToStack(target, cls, fo);
				return true;
			}
			FVRFireArmRound round = ItemState.SpawnLoose(fo, HandPoint(hand) - transform.forward * 0.05f, transform.rotation);
			if (round == null) return false;
			if (!StoreRoundAt(round, cx, cy)) { Destroy(round.gameObject); return false; }
			RemoveTop(mag);
			return true;
		}

		/// <summary>
		/// Round patch: B / Y with rounds in the hand over the grid puts one round into the slot under the hand
		/// (the last one too), in front of the AMMO tab into its set. 0 = not handled (the game's own action runs), 1 = handled, 2 = handled and the round left the hand.
		/// </summary>
		public int TryInsertHeldRound(FVRFireArmRound held, FVRViveHand hand)
		{
			if (_closing || _ammoSlot || _modal != ModalKind.None || held == null || hand == null) return 0;
			if (!OneRoundPress(hand) || hand.CurrentInteractable != held) return 0;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			bool ammo = !held.IsSpent && HandAtAmmo(lp);
			if (ammo && held.ProxyRounds != null && held.ProxyRounds.Count > 0)
			{
				FVRFireArmRound.ProxyRound p = held.ProxyRounds[held.ProxyRounds.Count - 1];
				FireArmRoundClass c;
				FVRObject f;
				if (p != null && StoreOne(p.ObjectWrapper, p.Class)) ItemState.TakeProxy(held, out c, out f);
				return 1;
			}
			if (ammo)
			{
				if (!StoreOne(held.ObjectWrapper, held.RoundClass)) return 1; // it stays in the hand
				ForgetHeld(hand);
				held.ForceBreakInteraction();
				Destroy(held.gameObject);
				return 2;
			}
			if (!OverGrid(lp)) return 0;
			if (_loading) { Flash(L("Page is loading...", "ページを読み込み中です...")); return 1; }
			if (held.IsSpent) return 0;
			FVRFireArmRound target;
			int cx, cy;
			if (!RoundSlot(lp, held.RoundType, out target, out cx, out cy)) return 0;
			bool last = held.ProxyRounds == null || held.ProxyRounds.Count == 0;
			if (!last)
			{
				FireArmRoundClass cls;
				FVRObject fo;
				if (target != null)
				{
					if (!ItemState.TakeProxy(held, out cls, out fo)) return 0;
					AddToStack(target, cls, fo);
					return 1;
				}
				FVRFireArmRound.ProxyRound p = held.ProxyRounds[held.ProxyRounds.Count - 1];
				FVRFireArmRound round = ItemState.SpawnLoose(p.ObjectWrapper, HandPoint(hand) - transform.forward * 0.05f, transform.rotation);
				if (round == null) return 0;
				if (!StoreRoundAt(round, cx, cy)) { Destroy(round.gameObject); return 0; }
				ItemState.TakeProxy(held, out cls, out fo);
				return 1;
			}
			ForgetHeld(hand); // the last round: it leaves the hand itself
			if (target != null)
			{
				FireArmRoundClass cls = held.RoundClass;
				FVRObject fo = held.ObjectWrapper;
				held.ForceBreakInteraction();
				AddToStack(target, cls, fo);
				Destroy(held.gameObject);
				return 2;
			}
			held.ForceBreakInteraction();
			StoreRoundAt(held, cx, cy); // if it cannot be stored it simply drops, like letting go
			return 2;
		}

		/// <summary>What this hand holds leaves it now: letting go must not place it a second time.</summary>
		private void ForgetHeld(FVRViveHand hand)
		{
			int hi = HandIndex(hand);
			if (hi < 0) return;
			HandState hs = _hands[hi];
			hs.LastHeld = null;
			hs.GhostFor = null;
			hs.MergeTarget = null;
			hs.OverBin = false;
			hs.OverAmmo = false;
		}

		/// <summary>A held item at lp (board local) is over the grid: up to 10 cm around it, 35 cm in front (real distances).</summary>
		// How close (meters in front of the grid's face) the nearest part of a held item must be: small items must
		// nearly touch it, long guns count from a little farther (a muzzle pushed toward the grid)
		private const float ReachSmall = 0.05f, ReachLong = 0.17f, ReachSmallLen = 0.25f, ReachLongLen = 0.60f;

		/// <summary>
		/// mid = the middle of the part of the held item that is at the grid's face (board local): within ReachSmall - ReachLong
		/// in front of it, or through it. Held flat against the grid that is the whole item; pushed in muzzle first, the end
		/// that touches it. True when such a part exists and its middle is over the grid (not below it, where the table is).
		/// </summary>
		/// <summary>
		/// Is any part of the item at the board's face (a little in front of it, or pushed into it)? mid = the middle of those
		/// parts (board local): where the item counts as being (the grid, the bin).
		/// </summary>
		private bool AtFace(FVRPhysicalObject o, Bounds lb, out Vector3 mid)
		{
			Transform t = o.transform;
			Matrix4x4 toBoard = transform.worldToLocalMatrix * Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
			mid = toBoard.MultiplyPoint3x4(lb.center);
			Vector3 s = lb.size;
			float len = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
			float reach = Mathf.Lerp(ReachSmall, ReachLong, Mathf.InverseLerp(ReachSmallLen, ReachLongLen, len));
			// points through the item's box, about every 5 cm (corners included): the ones at the face give the middle
			int nx = SampleCount(s.x), ny = SampleCount(s.y), nz = SampleCount(s.z);
			Vector3 min = lb.min;
			Vector3 sum = Vector3.zero;
			int n = 0;
			for (int ix = 0; ix < nx; ix++)
				for (int iy = 0; iy < ny; iy++)
					for (int iz = 0; iz < nz; iz++)
					{
						Vector3 p = toBoard.MultiplyPoint3x4(new Vector3(
							min.x + s.x * ix / (nx - 1),
							min.y + s.y * iy / (ny - 1),
							min.z + s.z * iz / (nz - 1)));
						float z = p.z * _scale; // negative = in front of the face
						if (z < -reach || z > WellDepth) continue;
						sum += p;
						n++;
					}
			if (n == 0) return false;
			mid = sum / n;
			return true;
		}

		// AtFace once per frame and item (the board asks its side panel's small page too)
		private FVRPhysicalObject _atFaceObj;
		private int _atFaceFrame = -1;
		private bool _atFaceResult;
		private Vector3 _atFaceMid;

		private bool AtFaceNow(FVRPhysicalObject o, Bounds lb, out Vector3 mid)
		{
			if (_atFaceFrame != Time.frameCount || _atFaceObj != o)
			{
				_atFaceFrame = Time.frameCount;
				_atFaceObj = o;
				_atFaceResult = AtFace(o, lb, out _atFaceMid);
			}
			mid = _atFaceMid;
			return _atFaceResult;
		}

		/// <summary>The item is at the face over the grid: the middle of what is at the face (mid) is over it.</summary>
		private bool ItemAtGridNow(FVRPhysicalObject o, Bounds lb, out Vector3 mid)
		{
			if (!AtFaceNow(o, lb, out mid)) return false;
			float side = 0.03f / _scale; // a little past the grid's left, right and top edge; nothing below it
			return !(mid.x < -_bw / 2f - side || mid.x > _bw / 2f + side || mid.y < -_bh / 2f || mid.y > _bh / 2f + side);
		}

		/// <summary>
		/// The hand (board local lp) is at the trash bin: over it (or up to 3 cm past its edges), at most 15 cm in front of it or
		/// 10 cm behind its face. Only the hand counts, not the size of what it holds.
		/// </summary>
		private bool HandAtBin(Vector3 lp)
		{
			if (!_panelOpen || IsMini) return false;
			float m = 0.03f / Mathf.Max(0.01f, _scale);
			float z = lp.z * _scale;
			return Mathf.Abs(lp.x - _binCenter.x) < _binSize.x / 2f + m && Mathf.Abs(lp.y - _binCenter.y) < _binSize.y / 2f + m
				&& z > -0.15f && z < 0.10f;
		}

		private static int SampleCount(float size)
		{
			return Mathf.Clamp(Mathf.CeilToInt(size / 0.05f) + 1, 2, 13);
		}

		/// <summary>A hand (board local) over the grid, close to it: not below the grid, where the table is.</summary>
		private bool OverGrid(Vector3 lp)
		{
			float m = 0.03f / _scale;
			return lp.x > -_bw / 2f - m && lp.x < _bw / 2f + m && lp.y > -_bh / 2f && lp.y < _bh / 2f + m
				&& lp.z * _scale > -0.15f && lp.z * _scale < 0.10f;
		}

		private void BuildGhost(HandState hs, FVRPhysicalObject o)
		{
			DestroyGhost(hs);
			hs.GhostFor = o;
			hs.StorableReason = CheckStorable(o);
			if (hs.StorableReason != null)
			{
				string id = o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : o.name;
				if (_loggedNotStorable.Add(id))
					StashBoardPlugin.Detail("Not storable: " + (o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name) + " (" + id + "): " + hs.StorableReason);
			}
			hs.GhostBounds = ComputeLocalBounds(o.transform);
			hs.SizeBounds = SizeBounds(o, hs.GhostBounds);
			Vector3 bs = hs.GhostBounds.size;
			float length = Mathf.Max(bs.x, Mathf.Max(bs.y, bs.z));
			int w = 1, h = 1;
			string sizeSrc = "";
			if (!StashBoardPlugin.Sizes.ModelMode)
				StashBoardPlugin.Sizes.Get(o.ObjectWrapper, length, _cols, _rows, out w, out h, out sizeSrc);
			hs.BaseW = w;
			hs.BaseH = h;
			hs.SizeSource = sizeSrc;

			hs.GhostRoot = new GameObject("Ghost");
			hs.GhostRoot.transform.SetParent(transform, false);
			hs.GhostRect = new GameObject("GhostFootprint");
			hs.GhostRect.transform.SetParent(hs.GhostRoot.transform, false);
			hs.GhostRectMesh = new Mesh();
			hs.GhostRect.AddComponent<MeshFilter>().sharedMesh = hs.GhostRectMesh;
			MeshRenderer gr = hs.GhostRect.AddComponent<MeshRenderer>();
			gr.sharedMaterial = _matFootprint;
			gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			gr.receiveShadows = false;
			hs.RectW = -1;
			hs.RectH = -1;

			// Copy of the item's meshes, drawn see-through at the target position
			List<GhostMesh> meshes = new List<GhostMesh>();
			Matrix4x4 inv = Matrix4x4.TRS(o.transform.position, o.transform.rotation, Vector3.one).inverse;
			foreach (MeshFilter mf in o.GetComponentsInChildren<MeshFilter>())
			{
				if (meshes.Count >= MaxGhostMeshes) break;
				if (mf.sharedMesh == null) continue;
				MeshRenderer mr = mf.GetComponent<MeshRenderer>();
				if (mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
				Matrix4x4 rel = inv * mf.transform.localToWorldMatrix;
				Vector3 c0 = rel.GetColumn(0), c1 = rel.GetColumn(1), c2 = rel.GetColumn(2);
				Vector3 sc = new Vector3(c0.magnitude, c1.magnitude, c2.magnitude);
				if (sc.x < 1e-6f || sc.y < 1e-6f || sc.z < 1e-6f) continue;
				if (TransformBounds(rel, mf.sharedMesh.bounds).size.magnitude > 4f) continue;
				meshes.Add(new GhostMesh
				{
					Mesh = mf.sharedMesh,
					Pos = rel.GetColumn(3),
					Rot = Quaternion.LookRotation(c2 / sc.z, c1 / sc.y),
					Scale = sc,
					Materials = mr.sharedMaterials
				});
			}
			if (meshes.Count > 0)
			{
				hs.GhostMeshRoot = new GameObject("GhostMeshes");
				hs.GhostMeshRoot.transform.SetParent(hs.GhostRoot.transform, false);
				Dictionary<Material, Material> converted = new Dictionary<Material, Material>();
				Material fallback = null;
				foreach (GhostMesh gm in meshes)
				{
					GameObject g = new GameObject("GhostPart");
					g.transform.SetParent(hs.GhostMeshRoot.transform, false);
					g.transform.localPosition = gm.Pos;
					g.transform.localRotation = gm.Rot;
					g.transform.localScale = gm.Scale;
					g.AddComponent<MeshFilter>().sharedMesh = gm.Mesh;
					MeshRenderer r = g.AddComponent<MeshRenderer>();
					// Same look as the item (its own texture and color), just see-through
					int n = Mathf.Max(1, Mathf.Max(gm.Materials != null ? gm.Materials.Length : 0, gm.Mesh.subMeshCount));
					Material[] mats = new Material[n];
					for (int k = 0; k < n; k++)
					{
						Material srcMat = gm.Materials != null && k < gm.Materials.Length ? gm.Materials[k] : null;
						if (StashBoardPlugin.GhostStyle.Value != "Textured") srcMat = null; // one plain material for everything
						Material m;
						if (srcMat == null)
						{
							if (fallback == null) { fallback = MakeGhostMaterial(null); hs.GhostMaterials.Add(fallback); }
							m = fallback;
						}
						else if (!converted.TryGetValue(srcMat, out m))
						{
							m = MakeGhostMaterial(srcMat);
							converted[srcMat] = m;
							hs.GhostMaterials.Add(m);
						}
						mats[k] = m;
					}
					r.sharedMaterials = mats;
					r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
					r.receiveShadows = false;
					hs.GhostMeshRenderers.Add(r);
				}
			}
			hs.GhostRoot.SetActive(false);
		}

		private static void HideGhost(HandState hs)
		{
			hs.Visible = false;
			hs.Valid = false;
			if (hs.GhostRoot != null) hs.GhostRoot.SetActive(false);
		}

		/// <summary>See-through copy of an item material: keeps its main texture and color.</summary>
		private static Material MakeGhostMaterial(Material src)
		{
			if (_ghostShader == null)
			{
				string[] names = { "Sprites/Default", "Legacy Shaders/Transparent/Diffuse", "UI/Default" };
				foreach (string n in names)
				{
					if (string.IsNullOrEmpty(n)) continue;
					Shader s = Shader.Find(n);
					if (s != null && s.isSupported) { _ghostShader = s; break; }
				}
				if (_ghostShader == null) _ghostShader = Shader.Find("Sprites/Default");
				StashBoardPlugin.Detail("Ghost shader: " + (_ghostShader != null ? _ghostShader.name : "none"));
			}
			Material m = new Material(_ghostShader);
			Color c = Color.white;
			Texture tex = null;
			if (StashBoardPlugin.GhostStyle.Value != "Textured")
			{
				Color g = StashBoardPlugin.GhostColor.Value;
				g.a = Mathf.Clamp(StashBoardPlugin.GhostAlpha.Value, 0.05f, 1f);
				m.color = g;
				m.renderQueue = QGhost;
				return m;
			}
			if (src != null)
			{
				try
				{
					if (src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
					if (src.HasProperty("_Color")) c = src.GetColor("_Color");
				}
				catch (Exception) { }
			}
			c.a = Mathf.Clamp(StashBoardPlugin.GhostAlpha.Value, 0.05f, 1f);
			m.color = c;
			if (tex != null) m.mainTexture = tex;
			m.renderQueue = QGhost;
			return m;
		}

		private static void DestroyGhost(HandState hs)
		{
			if (hs.GhostRoot != null) Destroy(hs.GhostRoot);
			foreach (Material m in hs.GhostMaterials) if (m != null) Destroy(m);
			hs.GhostMaterials.Clear();
			hs.GhostRoot = null;
			if (hs.GhostRectMesh != null) Destroy(hs.GhostRectMesh);
			hs.GhostRect = null;
			hs.GhostRectMesh = null;
			hs.GhostMeshRoot = null;
			hs.GhostMeshRenderers.Clear();
			hs.GhostFor = null;
			hs.Visible = false;
			hs.Valid = false;
		}
	}
}
