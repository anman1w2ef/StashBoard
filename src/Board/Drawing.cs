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
	/// Meshes and materials the board is drawn with: draw order, rounded rectangles in vertex colors, button bodies, frames,
	/// screws and icons. Nothing here knows about items or pages.
	/// </summary>
	public partial class Board
	{
		// ---------- draw order (render queues) ----------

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
		private const int QDialogKnob = QBase + 95;   // a slider's and a switch's knob: over the bar
		private const int QTooltip = QBase + 100;
		private const int QTooltipText = QBase + 101;

		// ---------- vertex-colored shapes (cards, frames, windows) ----------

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

		// ---------- freeing what was made ----------

		// Meshes and materials made in code stay in memory until they are destroyed: destroying the objects that show them does not
		// free them (Unity frees them only at a scene change). So from 1.3.2-a17 each one goes on a list and is destroyed with what
		// it belongs to. Before, every board opened, rebuilt or switched (the side page and AMMO slot are small boards too), every
		// click in a window and every table rebuild left some behind until the scene changed.
		//   Own: the board's, destroyed with the board (OnDestroy)
		//   OwnWindow: the OPTIONS window's (CloseModal)   OwnList: the set list's (CloseDropdown)   OwnTable: the table's (BuildTableOnly)
		// Cards, icons, ghosts, loading rings and the vise destroy their own meshes (Cards.cs, Ghost.cs, LoadingMarks.cs, Vise.cs).
		// A new mesh or material made in code goes through one of these.
		private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
		private readonly List<UnityEngine.Object> _ownedWindow = new List<UnityEngine.Object>();
		private readonly List<UnityEngine.Object> _ownedList = new List<UnityEngine.Object>();
		private readonly List<UnityEngine.Object> _ownedTable = new List<UnityEngine.Object>();

		private T Own<T>(T o) where T : UnityEngine.Object
		{
			if (o != null) _owned.Add(o);
			return o;
		}

		// ---------- which board is drawn over which ----------
		// The boards' parts are see-through, and Unity draws see-through things by render queue first, by distance only within
		// one queue. So where two boards overlap (a bag's panel in front of the stash board), parts of the one behind came out
		// over the one in front (its cards over the other's cells, ...). Each frame the boards are ranked by their distance from
		// the head: the nearest keeps its queues, the next one is drawn QueueBand lower, the rest two bands lower (the queues stay
		// above 2500, under which Unity draws things as solid). A board's own small views (side page, AMMO slot) go with it.
		// Ghosts (static materials, QGhost) are not moved. 1.3.3-a3.
		// The flat parts at the bottom (backings, screens, cell frames, cards: base queues FlatLow .. QCards) have a place of their own
		// since 1.4.0-a83: before the depth masks (QFirstMask), all boards' from the farthest to the nearest, each board and each pouch
		// window FlatLevels queues. So behind a bag's panel or a pouch's window the frames and cards still show through its backing,
		// and only what comes after the masks (texts, buttons) is hidden (the user, a82: only the texts were meant to go).
		private const int QueueBand = 110; // more than all of a board's other queues (QFootprint .. QTooltipText)
		private const int FlatLow = QBase - 4, FlatLevels = QCards - FlatLow + 1; // a bag's backings first
		private const int QFlat = 2501, FlatBands = (QFirstMask - QFlat) / FlatLevels;
		private int _qOffset, _qSeen;
		private int _flatBand = FlatBands - 1, _flatWant = FlatBands - 1;
		private readonly Dictionary<Material, int> _qBase = new Dictionary<Material, int>();
		private static int _rankFrame = -1;
		private static readonly List<Board> _rankBuf = new List<Board>();
		private static readonly List<float> _rankDist = new List<float>();

		/// <summary>Once a frame (from any board): every board's queues, by its distance from the head.</summary>
		private static void RankBoards()
		{
			if (_rankFrame == Time.frameCount) return;
			_rankFrame = Time.frameCount;
			FVRPlayerBody body = GM.CurrentPlayerBody;
			if (body == null || body.Head == null) return;
			Vector3 head = body.Head.position;
			_rankBuf.Clear();
			_rankDist.Clear();
			foreach (Board b in All)
			{
				if (b == null || b._closing || b._miniParent != null) continue;
				float d = (b.transform.position - head).sqrMagnitude;
				// a bag's panel comes before the stash boards: held up to a board, it is in front of it, but the board's middle may be
				// nearer to the head than the panel's (the user, a28: the board's TRASH and UNLOAD showed through the panel). Behind
				// a board's screens it is still hidden by them (they write depth).
				if (b.IsBagBoard) d -= 1e6f;
				int i = 0;
				while (i < _rankDist.Count && _rankDist[i] <= d) i++;
				_rankBuf.Insert(i, b);
				_rankDist.Insert(i, d);
			}
			RankFlat();
			for (int i = 0; i < _rankBuf.Count; i++) _rankBuf[i].SetQueueOffset(-Mathf.Min(i, 2) * QueueBand);
			// a pouch window of a small page (a bag on the side page, MiniPanel.cs): one band over the stash board, which goes a band
			// lower for it. In the board's band, its backing and the board's cells and cards came and went with the angle (the user, a40).
			foreach (Board b in _bagWindows)
				if (b != null && !b._closing && b._winRoot != null && b._winRoot._miniParent != null && b._winRoot._miniParent._qOffset > -QueueBand)
					b._winRoot._miniParent.SetQueueOffset(-QueueBand);
			// a pouch window: in its bag's panel's band, so it is drawn over the panel and under the panel's grab points and
			// padlock (BagPanel.cs QGrabBack)
			foreach (Board b in _bagWindows)
				if (b != null && !b._closing && b._winRoot != null)
					b.SetQueueOffset(b._winRoot._miniParent != null ? Mathf.Min(0, b._winRoot._miniParent._qOffset + QueueBand) : b._winRoot._qOffset);
			// small views last, after their boards' bands are set. Before a44 they came before the windows': a window's speedloader
			// slot took the band the window was ranked in by its own distance, and when that was under the window's (its panel's),
			// the window's backing was drawn over the slot (the user, a38 .. a43: its frame went dark as the bag turned).
			foreach (Board b in All)
				if (b != null && !b._closing && b._miniParent != null) b.SetQueueOffset(b._miniParent._qOffset);
		}

		/// <summary>The flat parts' places: the farthest board first, each followed by its pouch windows (the nearest last).</summary>
		private static void RankFlat()
		{
			int n = 0;
			foreach (Board b in _rankBuf) b._flatWant = -1;
			for (int i = _rankBuf.Count - 1; i >= 0; i--)
			{
				Board b = _rankBuf[i];
				if (WindowRoot(b) != null) continue;
				b._flatWant = n++;
				for (int k = _rankBuf.Count - 1; k >= 0; k--)
					if (WindowRoot(_rankBuf[k]) == b) _rankBuf[k]._flatWant = n++;
			}
			int down = Mathf.Max(0, FlatBands - n); // the nearest at the top; too many: the farthest share the bottom
			foreach (Board b in _rankBuf) b._flatWant = Mathf.Clamp(b._flatWant < 0 ? FlatBands - 1 : b._flatWant + down - Mathf.Max(0, n - FlatBands), 0, FlatBands - 1);
			foreach (Board b in All)
				if (b != null && !b._closing && b._miniParent != null) b._flatWant = b._miniParent._flatWant;
		}

		/// <summary>The board a pouch window belongs to (a bag's panel, or the stash board whose side page shows the bag); null: no window.</summary>
		private static Board WindowRoot(Board b)
		{
			if (!b._isWindow || b._winRoot == null) return null;
			return b._winRoot._miniParent ?? b._winRoot;
		}

		private int QueueOf(int q) { return q >= FlatLow && q <= QCards ? QFlat + _flatBand * FlatLevels + q - FlatLow : q + _qOffset; }

		/// <summary>A material of the board made with another queue: q before the board's offset.</summary>
		private void SetBaseQueue(Material m, int q)
		{
			_qBase[m] = q;
			m.renderQueue = QueueOf(q);
		}

		/// <summary>Every material of the board drawn off queues lower (0: as made). New materials get it too.</summary>
		private void SetQueueOffset(int off)
		{
			int from = off == _qOffset && _flatWant == _flatBand ? _qSeen : 0;
			if (from >= _owned.Count && from > 0) return;
			_qOffset = off;
			_flatBand = _flatWant;
			for (int i = from; i < _owned.Count; i++)
			{
				Material m = _owned[i] as Material;
				if (m == null) continue;
				int b;
				if (!_qBase.TryGetValue(m, out b))
				{
					b = m.renderQueue; // as made (before any offset)
					_qBase[m] = b;
				}
				int q = QueueOf(b);
				if (m.renderQueue != q) m.renderQueue = q;
			}
			_qSeen = _owned.Count;
		}

		// ---------- depth mask ----------
		// The boards' see-through parts write no depth, so see-through things the game draws later (the item spawner's screen and
		// other UI, queue 3000) came out over them even from behind. The stash board's screens are solid (they write depth);
		// a bag's panel has only a faint backing, so it gets a depth mask behind it: a quad that writes depth and no color (the
		// Standard shader with blend Zero One), drawn after the board's parts and before the game's UI. 1.3.3-a4.
		private const int QDepthMask = 2990;
		// Drawn before every board's see-through parts, whatever band they are in (RankBoards: two bands under QBase - 4 at the
		// lowest), and after the solid things (2500): no board's texts, buttons and cards behind it are drawn at all. Up to a69 it was
		// in its own board's band (QScreenFx): the stash board was drawn before it, and its texts came through a bag's
		// see-through backing (the user, a69).
		private const int QFirstMask = QBase - 2 * QueueBand - 5; // before QFootprint of the lowest band; the flat parts are before it (QFlat)
		private Material _depthMaskMat;
		private static Material _firstMaskMat; // one for all boards: it is in no band (not Own: SetQueueOffset would move it)
		private static bool _depthMaskFailed;

		/// <summary>
		/// An invisible quad that hides see-through things drawn later behind it; null if the shader is missing (logged once).
		/// first: also every board's texts and buttons behind it (QFirstMask), not its cell frames and cards (QFlat). It hides only what is behind the quad itself, so a
		/// part that stands out toward you needs one right behind it: seen at an angle, it is over things beside the panel's.
		/// </summary>
		private GameObject MakeDepthMask(string name, Vector3 localPos, Vector2 size, bool first = false)
		{
			Material m = first ? _firstMaskMat : _depthMaskMat;
			if (m == null)
			{
				Shader sh = _depthMaskFailed ? null : Shader.Find("Standard");
				if (sh == null)
				{
					if (!_depthMaskFailed) StashBoardPlugin.Log.LogWarning("Standard shader not found: what is behind a bag's panel may show over it.");
					_depthMaskFailed = true;
					return null;
				}
				m = new Material(sh);
				m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
				m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
				m.SetFloat("_ZWrite", 1f);
				m.renderQueue = first ? QFirstMask : QDepthMask;
				if (first) _firstMaskMat = m;
				else _depthMaskMat = Own(m);
			}
			return MakeQuad(name, localPos, size, m);
		}

		private Mesh OwnWindow(Mesh m)
		{
			if (m != null) _ownedWindow.Add(m);
			return m;
		}

		private Mesh OwnList(Mesh m)
		{
			if (m != null) _ownedList.Add(m);
			return m;
		}

		private Mesh OwnTable(Mesh m)
		{
			if (m != null) _ownedTable.Add(m);
			return m;
		}

		private static void FreeOwned(List<UnityEngine.Object> list)
		{
			foreach (UnityEngine.Object o in list) if (o != null) Destroy(o); // some were destroyed already
			list.Clear();
		}

		// ---------- materials ----------

		private Material MakeMat(Color c, int queue)
		{
			Shader sh = Shader.Find("Sprites/Default");
			if (sh == null) sh = Shader.Find("UI/Default");
			if (sh == null) sh = Shader.Find("Unlit/Color");
			if (sh == null) sh = Shader.Find("Standard");
			Material m = new Material(sh);
			m.color = c;
			m.renderQueue = queue;
			return Own(m);
		}

		/// <summary>Solid (opaque, lit) material for the tray, so it reads as a real object.</summary>
		private Material MakeSolidMat(Color c)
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
			return Own(m);
		}

		/// <summary>Material color for a shaded body (its mesh is about 0.75 bright on average).</summary>
		private static Color Tint(Color c)
		{
			return new Color(Mathf.Clamp01(c.r / 0.75f), Mathf.Clamp01(c.g / 0.75f), Mathf.Clamp01(c.b / 0.75f), 0.97f);
		}

		// ---------- parts: button bodies, quads, frames, screen shading, screws ----------

		/// <summary>Button body: rounded, lighter rim at the top fading darker toward the bottom (a slight bevel). Unit size, scaled by the object.</summary>
		/// <param name="square">square corners (a pouch window's bar: buttons side by side with no gaps)</param>
		/// <param name="flat">the board's own since a45: one tone, a thin rim</param>
		private Mesh ButtonMesh(Vector2 size, bool square = false, bool flat = false)
		{
			long key = ((long)Mathf.RoundToInt(size.x * 100000f) << 32) ^ Mathf.RoundToInt(size.y * 100000f) ^ (square ? 1L << 62 : 0L) ^ (flat ? 1L << 61 : 0L);
			Mesh m;
			if (_buttonMeshes.TryGetValue(key, out m) && m != null) return m;
			float w = Mathf.Max(size.x, 1e-5f), h = Mathf.Max(size.y, 1e-5f);
			float r = square ? 0f : Mathf.Min(w, h) * (flat ? 0.08f : 0.18f);
			float lw = Mathf.Min((flat ? 0.0014f : 0.0024f) * _ui, Mathf.Min(w, h) * 0.08f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, w, h, r, Color.white, Color.white, true, 0f, Color.clear, 4);
			int rim = v.Count;
			AddRoundRect(v, c, t, Vector2.zero, w, h, r, Color.clear, Color.clear, false, lw, Color.white, 4);
			for (int i = 0; i < v.Count; i++)
			{
				float k = Mathf.Clamp01((v[i].y + h / 2f) / h);
				float g = flat ? (i < rim ? 0.70f : 1f) : i < rim ? Mathf.Lerp(0.60f, 0.86f, k) : Mathf.Lerp(0.48f, 1f, k * k);
				c[i] = new Color(g, g, g, 1f);
				v[i] = new Vector3(v[i].x / w, v[i].y / h, 0f);
			}
			m = Own(new Mesh());
			m.name = "StashBoardButton";
			ApplyMesh(m, v, c, t);
			_buttonMeshes[key] = m;
			return m;
		}

		private GameObject MakeButtonBody(string name, Vector3 localPos, Vector2 size, Material mat, bool flat = false)
		{
			GameObject q = new GameObject(name);
			q.transform.SetParent(transform, false);
			q.transform.localPosition = localPos;
			q.transform.localRotation = Quaternion.identity;
			q.transform.localScale = new Vector3(size.x, size.y, 1f);
			q.AddComponent<MeshFilter>().sharedMesh = ButtonMesh(size, false, flat);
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

		/// <summary>Raised frame around a recessed area (the grid screen, the top display, the side panel).</summary>
		private void MakeFrame(string name, float cx, float halfW, float top, float bottom, float ft, float fd, float fz, Transform parent)
		{
			ToParent(MakeCube(name + "Top", new Vector3(cx, top + ft / 2f, fz), new Vector3(halfW * 2f + ft * 2f, ft, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Bottom", new Vector3(cx, bottom - ft / 2f, fz), new Vector3(halfW * 2f + ft * 2f, ft, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Left", new Vector3(cx - halfW - ft / 2f, (top + bottom) / 2f, fz), new Vector3(ft, top - bottom, fd), _matFrame), parent);
			ToParent(MakeCube(name + "Right", new Vector3(cx + halfW + ft / 2f, (top + bottom) / 2f, fz), new Vector3(ft, top - bottom, fd), _matFrame), parent);
		}

		/// <summary>
		/// Recessed-screen look for a screen area: darker edges (up to a44 also a glare over the top half, which washed out
		/// the cards' colors, and corner marks). extra: optional extra parts (lines, marks) added to the same mesh.
		/// </summary>
		private GameObject BuildScreenFx(string name, Transform parent, float x0, float y0, float x1, float y1, Action<List<Vector3>, List<Color>, List<int>> extra)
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
			if (extra != null) extra(v, c, t);
			Mesh m = Own(new Mesh());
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
			Mesh m = Own(new Mesh());
			ApplyMesh(m, v, c, t);
			GameObject s = MakeMeshObject("BoltSlot", transform, new Vector3(localPos.x, localPos.y, -0.0032f), m, _matIcon);
			s.transform.localRotation = Quaternion.Euler(0f, 0f, 25f + index * 47f);
			ToParent(s, parent);
		}

		// ---------- icons ----------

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
	}
}
