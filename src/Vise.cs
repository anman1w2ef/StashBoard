using System;
using System.Collections.Generic;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The vise (OPTIONS > UNIVERSAL OPTIONS > VISE, one for all sets and boards): a round stand for a Modular Workshop platform (e.g.
	/// NotWolfie's ModulAR Workshop Platform) at the table's front edge, its top 1 cm above the table's rim. Its middle is
	/// on the edge (half of it on the table) or further toward you (then it reaches back to the edge, round at both ends);
	/// without the table it stands on its own where that edge would be. Its radius is the platform's + 1 cm.
	/// A ring on it shows where the platform goes; a platform let go near it snaps in and stays there, level, moving with the
	/// table; grabbing it takes it out. Handles: the clear cylinder under the stand moves it left / right (on its own: also
	/// up / down), the small blocks low at its sides toward you / away, the short bar in front (at its top) turns the
	/// platform (+-90 degrees).
	/// Left / right and turning click into the middle. Changing the set keeps it (it goes to that set's table).
	/// When the vise goes away (board closed, vise turned off) the platform and the gun on it are stored and destroyed;
	/// they come back onto the stand the next time it is shown.
	/// While a platform is on the stand it is parented to it and the gun on it is hidden during the game's scene scan:
	/// scene saves leave them out (they are in the stash instead, written when the platform snaps in and with every scene save).
	/// </summary>
	public partial class Board
	{
		private const float ViseRadiusDefault = 0.13f, ViseRadiusMin = 0.06f, ViseRadiusMax = 0.31f, ViseRoom = 0.01f;
		private const float TableRimH = 0.016f, TableRimT = 0.012f; // the table's rim: how high, how thick
		private const float ViseTopH = 0.026f;       // the stand's top above the table's top: 1 cm above the rim
		private const float ViseOutMax = 0.30f;      // how far its middle may be in front of the table's edge
		private const float ViseCylH = 0.06f;        // the clear cylinder under it
		private const float ViseBelow = 0.015f;      // the stand reaches this far below the table's underside
		private const float ViseEarW = 0.015f, ViseEarH = 0.015f, ViseEarL = 0.034f, ViseEarZ = -0.046f, ViseEarGap = 0.004f; // blocks at its sides
		private const float ViseBarT = 0.014f, ViseBarL = 0.045f; // the turning bar in front
		private const float ViseXSnap = 0.015f, ViseYawSnap = 6f, ViseYawMax = 90f; // clicks into the middle within these
		private const int ViseSegments = 48;
		private const int ViseTab = 5;               // OPTIONS > UNIVERSAL OPTIONS > VISE

		private GameObject _viseRoot;                 // the stand: origin = its round part's middle, on its top
		private MeshCollider _viseStandCol;
		private MeshFilter _viseStandMf;
		private readonly List<Mesh> _viseMeshes = new List<Mesh>();
		private float _viseShapeR = -1f, _viseShapeOut = -1f;
		private bool _viseShapeOnTable;
		private BoardButton _viseHandle, _viseOutL, _viseOutR, _viseTurn;
		private Transform _viseTurnRoot;              // turns with the platform: the bar in front
		private Mesh _viseGuide;                      // ring where the platform goes
		private int _viseGuideState = -1;             // 0 hidden, 1 shown, 2 a platform is held near
		private GameObject _viseGuideObj;
		private bool _viseGuideHot;
		private float _dragTurnOffset;
		private bool _dragViseInDetent;
		private bool _viseOnTable;                    // at the table's edge (else on its own)
		private float _viseX, _viseOut, _viseR;       // along the edge from the middle; in front of the edge; radius (m)
		private GameObject _rimFront, _rimFrontL, _rimFrontR; // the table's front rim: in two parts either side of the vise

		private FVRPhysicalObject _vp;                // the platform on this board's stand
		private Bounds _vpBounds;                     // its size (its own axes, without what sits on it)
		private float _vpMeasureAt;
		private bool _viseSpawning;                   // a stored platform / gun is being spawned
		private float _viseSpawnStarted;
		private StashEntry _viseSpawnEntry;
		private readonly HashSet<string> _viseFailed = new HashSet<string>(); // stored entries that could not be spawned
		private StashEntry _viseGunStored;            // the stored gun, not on the platform yet: it stays stored until it is
		private int _viseGunDueFrame;
		private float _dragViseStartX, _dragViseStartOut;
		private Vector3 _dragViseStartPos;
		private readonly HashSet<FVRPhysicalObject> _viseNearLogged = new HashSet<FVRPhysicalObject>();
		private List<FVRPhysicalObject> _viseHidden;  // hidden during the game's scene scan
		private FVRPhysicalObject _viseSeenGun;       // what was on the platform at the last scan
		private float _viseSeenAt;
		private bool _viseSeenChanged;

		private static Board _viseBoard;              // the board that shows the vise (one at a time)
		private static readonly Collider[] _viseOverlap = new Collider[512];

		private static StashVise ViseData
		{
			get
			{
				StashData d = StashBoardPlugin.Store.Data;
				if (d.Vise == null) d.Vise = new StashVise();
				if (d.Vise.Items == null) d.Vise.Items = new List<StashEntry>();
				return d.Vise;
			}
		}

		private static bool ViseOnSetting()
		{
			return ViseData.On > 0;
		}

		/// <summary>This board may show the vise: no other board shows it.</summary>
		private bool MayShowVise()
		{
			return !IsMini && (_viseBoard == null || _viseBoard == this); // never the side panel's small page view
		}

		// ---------- the Modular Workshop platform ----------

		/// <summary>
		/// Its ModularWorkshopPlatform script, found by name on the item (other mods carry stand-in copies of Modular Workshop's
		/// classes, so the type is not looked up by name in the loaded assemblies).
		/// </summary>
		private static Component PlatformComponent(FVRPhysicalObject o)
		{
			if (o == null) return null;
			foreach (MonoBehaviour m in o.GetComponentsInChildren<MonoBehaviour>(true))
				if (m != null && m.GetType().Name == "ModularWorkshopPlatform") return m;
			return null;
		}

		/// <summary>The slot on the platform that a gun is put on.</summary>
		private static FVRQuickBeltSlot PlatformSlot(FVRPhysicalObject platform)
		{
			Component c = PlatformComponent(platform);
			if (c == null) return null;
			try
			{
				FieldInfo f = c.GetType().GetField("QuickBeltSlot", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				return f != null ? f.GetValue(c) as FVRQuickBeltSlot : null;
			}
			catch (Exception) { return null; }
		}

		private static readonly Dictionary<int, bool> _isPlatform = new Dictionary<int, bool>();

		private static bool IsPlatform(FVRPhysicalObject o)
		{
			int id = o.GetInstanceID();
			bool v;
			if (_isPlatform.TryGetValue(id, out v)) return v;
			if (_isPlatform.Count > 2000) _isPlatform.Clear();
			v = PlatformComponent(o) != null;
			_isPlatform[id] = v;
			return v;
		}

		/// <summary>The vise's platform, or what sits on it (CLEAR TABLE leaves them).</summary>
		private static bool IsViseThing(FVRPhysicalObject o)
		{
			Board b = _viseBoard;
			FVRPhysicalObject p = b != null ? b._vp : null;
			if (o == null || p == null) return false;
			if (o == p) return true;
			FVRQuickBeltSlot s = PlatformSlot(p);
			return s != null && (s.CurObject == o || o.QuickbeltSlot == s);
		}

		// ---------- building ----------

		/// <summary>
		/// The stand, if the vise is on and no other board shows it; a clear cylinder of the same radius under it moves it.
		/// At the table the table's front rim is cut where the stand is.
		/// </summary>
		private void BuildVise()
		{
			if (_closing || !ViseOnSetting() || !MayShowVise()) return;
			_viseBoard = this;
			EnsureTableMats();
			StashVise vd = ViseData;
			_viseOnTable = _table != null;
			_viseR = Mathf.Clamp(vd.Radius > 0f ? vd.Radius : ViseRadiusDefault, ViseRadiusMin, ViseRadiusMax);
			_viseOut = ClampViseOut(vd.Out);
			_viseX = ClampViseX(vd.X);
			_viseRoot = new GameObject("StashBoardVise");
			Transform vr = _viseRoot.transform;

			GameObject stand = new GameObject("Stand");
			stand.transform.SetParent(vr, false);
			stand.layer = _tableLayer;
			_viseStandMf = stand.AddComponent<MeshFilter>();
			MeshRenderer sr = stand.AddComponent<MeshRenderer>();
			sr.sharedMaterial = _matFrame;
			sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			_viseStandCol = stand.AddComponent<MeshCollider>();
			_viseShapeR = -1f;
			UpdateViseShape();

			// clear cylinder under it: drag it to move the vise
			float r = _viseR;
			GameObject hr = new GameObject("ViseMoveCylinder");
			hr.transform.SetParent(vr, false);
			hr.transform.localPosition = new Vector3(0f, -ViseTopH - TableThick - ViseBelow - ViseCylH / 2f, 0f);
			GameObject cyl = new GameObject("Cylinder");
			cyl.transform.SetParent(hr.transform, false);
			Mesh cm = CylinderMesh(r, ViseCylH, ViseSegments);
			_viseMeshes.Add(cm);
			cyl.AddComponent<MeshFilter>().sharedMesh = cm;
			MeshRenderer cr = cyl.AddComponent<MeshRenderer>();
			cr.sharedMaterial = _matTableKnob;
			cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			cr.receiveShadows = false;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color ic = new Color(1f, 1f, 1f, 0.9f);
			float aw = ViseCylH * 0.42f, ah = Mathf.Min(r * 0.22f, 0.03f);
			AddArrow(v, c, t, new Vector2(-ah * 1.2f, 0f), aw, ah, 3, ic);
			AddArrow(v, c, t, new Vector2(ah * 1.2f, 0f), aw, ah, 1, ic);
			if (!_viseOnTable)
			{
				AddArrow(v, c, t, new Vector2(0f, ViseCylH * 0.24f), ah * 0.8f, ViseCylH * 0.2f, 0, ic);
				AddArrow(v, c, t, new Vector2(0f, -ViseCylH * 0.24f), ah * 0.8f, ViseCylH * 0.2f, 2, ic);
			}
			Mesh im = new Mesh();
			ApplyMesh(im, v, c, t);
			_viseMeshes.Add(im);
			GameObject icon = new GameObject("CylinderArrows");
			icon.transform.SetParent(hr.transform, false);
			icon.transform.localPosition = new Vector3(0f, 0f, -r - 0.001f); // on its front
			icon.AddComponent<MeshFilter>().sharedMesh = im;
			MeshRenderer ir = icon.AddComponent<MeshRenderer>();
			ir.sharedMaterial = _matTableIcon;
			ir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			ir.receiveShadows = false;
			Vector3 ext = new Vector3(r, ViseCylH / 2f, r);
			_viseHandle = new BoardButton
			{
				Name = "ViseMove", Size = new Vector2(r * 2f, ViseCylH), Renderer = cr,
				IsHandle = true, Mode = HandleMode.ViseSlide, Root = hr.transform, Normal = _matTableKnob, HoverMat = _matTableKnobHover, LockedMat = _matTableKnobLocked,
				Extent = ext
			};
			_handles.Add(_viseHandle);
			AddPointable(cyl, BoardPointable.PointKind.Handle, _viseHandle, ext * 2f);

			// blocks at its sides: toward you / away
			_viseOutL = ViseEar("ViseOutL", vr, -1f);
			_viseOutR = ViseEar("ViseOutR", vr, 1f);

			// short bar in front: turns the platform
			GameObject tr0 = new GameObject("ViseTurn");
			tr0.transform.SetParent(vr, false);
			_viseTurnRoot = tr0.transform;
			GameObject br = new GameObject("TurnBar");
			br.transform.SetParent(_viseTurnRoot, false);
			br.transform.localPosition = new Vector3(0f, -ViseBarT / 2f - 0.001f, -(r + 0.002f + ViseBarL / 2f)); // at the top: the blocks are low
			Vector3 bsz = new Vector3(ViseBarT, ViseBarT, ViseBarL);
			GameObject bar = TablePart("Bar", br.transform, Vector3.zero, bsz, _matHandle, false);
			_viseTurn = new BoardButton
			{
				Name = "ViseTurn", Size = new Vector2(ViseBarT, ViseBarL), Renderer = bar.GetComponent<MeshRenderer>(),
				IsHandle = true, Mode = HandleMode.ViseTurn, Root = br.transform, Normal = _matHandle, HoverMat = _matHandleHover, LockedMat = _matHandleLocked,
				Extent = bsz / 2f
			};
			_handles.Add(_viseTurn);
			AddPointable(bar, BoardPointable.PointKind.Handle, _viseTurn, new Vector3(2.5f, 2.5f, 1.3f));

			// ring where the platform goes
			_viseGuide = GuideRingMesh(Mathf.Max(0.03f, r - ViseRoom), 0.004f);
			_viseMeshes.Add(_viseGuide);
			_viseGuideObj = new GameObject("PlaceRing");
			_viseGuideObj.transform.SetParent(vr, false);
			_viseGuideObj.transform.localPosition = new Vector3(0f, 0.001f, 0f);
			_viseGuideObj.AddComponent<MeshFilter>().sharedMesh = _viseGuide;
			MeshRenderer gr = _viseGuideObj.AddComponent<MeshRenderer>();
			gr.sharedMaterial = _matTableIcon;
			gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			gr.receiveShadows = false;
			_viseGuideState = -1;
			UpdateViseGuide();

			// the table's front rim in two parts, either side of the stand
			if (_viseOnTable && _rimFront != null)
			{
				_rimFront.SetActive(false);
				Transform tr = _table.transform;
				_rimFrontL = TablePart("RimFrontL", tr, Vector3.zero, Vector3.one, _matFrame, true);
				_rimFrontR = TablePart("RimFrontR", tr, Vector3.zero, Vector3.one, _matFrame, true);
			}
			UpdateVisePose();
		}

		/// <summary>How far the vise may go from the middle: within the table, clear of the height boxes under its corners.</summary>
		private float ClampViseX(float x)
		{
			float half = _viseOnTable ? _tableW / 2f - _viseR - TableKnobSize - 0.005f : TableWidth() / 2f;
			return half > 0f ? Mathf.Clamp(x, -half, half) : 0f;
		}

		private static float ClampViseOut(float o)
		{
			return Mathf.Clamp(o, 0f, ViseOutMax);
		}

		/// <summary>How the platform is turned on the stand (degrees, -90 .. 90).</summary>
		private static float ViseYaw()
		{
			return Mathf.Clamp(Mathf.DeltaAngle(0f, ViseData.Yaw), -ViseYawMax, ViseYawMax);
		}

		/// <summary>Block at one side of the stand (side -1 left, 1 right): drag it toward you / away. Arrows on its top.</summary>
		private BoardButton ViseEar(string name, Transform vr, float side)
		{
			GameObject er = new GameObject(name);
			er.transform.SetParent(vr, false);
			er.transform.localPosition = new Vector3(side * (_viseR + ViseEarGap + ViseEarW / 2f), -(ViseTopH + TableThick + ViseBelow) + ViseEarH / 2f + 0.001f, ViseEarZ); // low: clear of the bar at the top
			Vector3 es = new Vector3(ViseEarW, ViseEarH, ViseEarL);
			GameObject box = TablePart("Block", er.transform, Vector3.zero, es, _matHandle, false);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Color ac = new Color(0.90f, 0.91f, 0.88f, 0.95f);
			float aw = ViseEarW * 0.55f, ah = ViseEarW * 0.42f, ao = ViseEarL * 0.22f;
			AddArrow(v, c, t, new Vector2(0f, ao), aw, ah, 0, ac);   // away from you
			AddArrow(v, c, t, new Vector2(0f, -ao), aw, ah, 2, ac);  // toward you
			Mesh m = new Mesh();
			ApplyMesh(m, v, c, t);
			_viseMeshes.Add(m);
			GameObject icon = new GameObject("BlockArrows");
			icon.transform.SetParent(er.transform, false);
			icon.transform.localPosition = new Vector3(0f, ViseEarH / 2f + 0.001f, 0f);
			icon.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // lying on its top
			icon.AddComponent<MeshFilter>().sharedMesh = m;
			MeshRenderer ir = icon.AddComponent<MeshRenderer>();
			ir.sharedMaterial = _matTableIcon;
			ir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			ir.receiveShadows = false;
			BoardButton b = new BoardButton
			{
				Name = name, Size = new Vector2(ViseEarW, ViseEarL), Renderer = box.GetComponent<MeshRenderer>(),
				IsHandle = true, Mode = HandleMode.ViseOut, Root = er.transform, Normal = _matHandle, HoverMat = _matHandleHover, LockedMat = _matHandleLocked,
				Extent = es / 2f
			};
			_handles.Add(b);
			AddPointable(box, BoardPointable.PointKind.Handle, b, new Vector3(2.2f, 2.2f, 1.4f));
			return b;
		}

		/// <summary>A flat ring lying on y = 0 (vertex colors set by UpdateViseGuide).</summary>
		private static Mesh GuideRingMesh(float r, float w)
		{
			int n = ViseSegments * 2;
			Vector3[] v = new Vector3[n * 2];
			int[] t = new int[n * 12];
			for (int i = 0; i < n; i++)
			{
				float a = Mathf.PI * 2f * i / n;
				Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
				v[i * 2] = d * (r - w / 2f);
				v[i * 2 + 1] = d * (r + w / 2f);
				int j = (i + 1) % n;
				// both sides
				int k = i * 12;
				t[k] = i * 2; t[k + 1] = j * 2 + 1; t[k + 2] = i * 2 + 1;
				t[k + 3] = i * 2; t[k + 4] = j * 2; t[k + 5] = j * 2 + 1;
				t[k + 6] = i * 2; t[k + 7] = i * 2 + 1; t[k + 8] = j * 2 + 1;
				t[k + 9] = i * 2; t[k + 10] = j * 2 + 1; t[k + 11] = j * 2;
			}
			Mesh m = new Mesh();
			m.vertices = v;
			m.triangles = t;
			m.colors = new Color[v.Length];
			m.RecalculateBounds();
			return m;
		}

		/// <summary>The ring: shown while the stand is empty, lit while a platform is held near it.</summary>
		private void UpdateViseGuide()
		{
			if (_viseGuideObj == null || _viseGuide == null) return;
			int state = !ReferenceEquals(_vp, null) || _viseSpawning ? 0 : _viseGuideHot ? 2 : 1;
			if (state == _viseGuideState) return;
			_viseGuideState = state;
			_viseGuideObj.SetActive(state != 0);
			if (state == 0) return;
			Color a = _pal.Accent;
			Color col = state == 2 ? new Color(a.r, a.g, a.b, 0.95f) : new Color(1f, 1f, 1f, 0.45f);
			Color[] cs = new Color[_viseGuide.vertexCount];
			for (int i = 0; i < cs.Length; i++) cs[i] = col;
			_viseGuide.colors = cs;
		}

		// ---------- dragging the handles ----------

		private static bool IsViseMode(HandleMode m)
		{
			return m == HandleMode.ViseSlide || m == HandleMode.ViseOut || m == HandleMode.ViseTurn;
		}

		private void StartViseDrag(FVRViveHand hand, bool remote, BoardButton part)
		{
			// cylinder at the table / blocks / bar: level; cylinder on its own: along and up / down (in a plane facing you)
			bool upright = part.Mode == HandleMode.ViseSlide && _table == null;
			_dragTablePlane = upright ? new Plane(FlatForward(), _dragPivot) : new Plane(Vector3.up, _dragPivot);
			_dragViseStartPos = remote ? PointerPlanePoint(hand, _dragTablePlane, _dragPivot) : HandPoint(hand);
			_dragViseStartX = _viseX;
			_dragViseStartOut = _viseOut;
			_dragTableStartDrop = _tableDrop;
			_dragViseInDetent = part.Mode == HandleMode.ViseTurn ? Mathf.Abs(ViseYaw()) < 0.01f : Mathf.Abs(_viseX) < 0.0001f;
			if (part.Mode == HandleMode.ViseTurn && _viseRoot != null) _dragTurnOffset = TurnAngleAt(_dragViseStartPos) - ViseYaw();
		}

		/// <summary>Where (degrees) a point is around the stand's middle, as the bar's turn (0 = in front, toward you).</summary>
		private float TurnAngleAt(Vector3 world)
		{
			Vector3 l = _viseRoot.transform.InverseTransformPoint(world);
			return Mathf.Atan2(-l.x, -l.z) * Mathf.Rad2Deg;
		}

		private void ContinueViseDrag(FVRViveHand hand, HandleMode mode)
		{
			if (_viseRoot == null) return;
			Vector3 p = _dragRemote ? PointerPlanePoint(hand, _dragTablePlane, _dragViseStartPos) : HandPoint(hand);
			Vector3 dv = p - _dragViseStartPos;
			if (mode == HandleMode.ViseSlide)
			{
				// left / right (clicks into the middle); on its own also up / down
				float x = ClampViseX(_dragViseStartX + Vector3.Dot(dv, _viseRoot.transform.right));
				_viseX = Detent(x, ViseXSnap, hand);
				if (_table == null) _tableDrop = Mathf.Clamp(_dragTableStartDrop - dv.y, TableDropMin, TableDropMax);
			}
			else if (mode == HandleMode.ViseOut)
				_viseOut = ClampViseOut(_dragViseStartOut - Vector3.Dot(dv, _viseRoot.transform.forward));
			else if (mode == HandleMode.ViseTurn)
			{
				Vector3 l = _viseRoot.transform.InverseTransformPoint(p);
				if (l.x * l.x + l.z * l.z > 0.03f * 0.03f)
				{
					float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, TurnAngleAt(p) - _dragTurnOffset), -ViseYawMax, ViseYawMax);
					ViseData.Yaw = Detent(yaw, ViseYawSnap, hand);
				}
			}
			UpdateVisePose();
		}

		/// <summary>Near 0 it clicks into 0 (a short vibration when it does).</summary>
		private float Detent(float v, float within, FVRViveHand hand)
		{
			bool inside = Mathf.Abs(v) < within;
			if (inside && !_dragViseInDetent) Buzz(hand, 1);
			_dragViseInDetent = inside;
			return inside ? 0f : v;
		}

		/// <summary>The stand at the table's front edge (or where it would be), _viseX along it and _viseOut in front of it.</summary>
		private void UpdateVisePose()
		{
			if (_viseRoot == null) return;
			UpdateViseShape();
			if (_viseTurnRoot != null)
			{
				Quaternion tr = Quaternion.Euler(0f, ViseYaw(), 0f);
				if (Quaternion.Angle(_viseTurnRoot.localRotation, tr) > 0.01f) _viseTurnRoot.localRotation = tr;
			}
			Vector3 pos;
			Quaternion rot;
			if (_table != null)
			{
				Transform tt = _table.transform;
				rot = tt.rotation;
				pos = tt.TransformPoint(new Vector3(_viseX, ViseTopH, -_tableD / 2f - _viseOut));
				LayoutFrontRim();
			}
			else
			{
				float trayR = _panelOpen ? _trayPanelR : _trayGridR;
				Vector3 bottom = transform.TransformPoint(new Vector3((_trayL + trayR) / 2f, _trayBot, 0f));
				Vector3 f = FlatForward();
				rot = Quaternion.LookRotation(f, Vector3.up);
				float d = TableDepth(Group);
				pos = bottom + Vector3.down * (_tableDrop - ViseTopH) - f * (d + _tableOffset + _viseOut) + rot * Vector3.right * _viseX;
			}
			Transform vr = _viseRoot.transform;
			if ((vr.position - pos).sqrMagnitude > 1e-8f) vr.position = pos;
			if (Quaternion.Angle(vr.rotation, rot) > 0.01f) vr.rotation = rot;
		}

		/// <summary>
		/// The stand's shape: a round block (its top at y = 0, a little above the table; its bottom a little below the table's
		/// underside). Out in front of the table, a piece as high as the table joins it to the table's edge (only where there is
		/// no vise, the table's height). The table's front rim is cut only where the round block reaches it.
		/// </summary>
		private void UpdateViseShape()
		{
			if (_viseStandMf == null) return;
			bool onTable = _viseOnTable;
			float o = onTable ? _viseOut : 0f;
			if (Mathf.Abs(_viseR - _viseShapeR) < 1e-4f && Mathf.Abs(o - _viseShapeOut) < 5e-4f && onTable == _viseShapeOnTable) return;
			_viseShapeR = _viseR;
			_viseShapeOut = o;
			_viseShapeOnTable = onTable;
			float r = _viseR;
			List<Vector3> v = new List<Vector3>();
			List<int> t = new List<int>();
			List<Vector2> circle = new List<Vector2>();
			for (int i = 0; i < ViseSegments; i++)
			{
				float a = Mathf.PI * 2f * i / ViseSegments;
				circle.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
			}
			AddExtrude(v, t, circle, Vector2.zero, 0f, -(ViseTopH + TableThick + ViseBelow));
			if (onTable && o > 0.0005f)
			{
				// from its middle to the table's edge (z = o), as high and as thick as the table
				List<Vector2> box = new List<Vector2> { new Vector2(-r, 0f), new Vector2(r, 0f), new Vector2(r, o), new Vector2(-r, o) };
				AddExtrude(v, t, box, new Vector2(0f, o / 2f), -ViseTopH, -(ViseTopH + TableThick));
			}
			Mesh m = new Mesh();
			m.vertices = v.ToArray();
			m.triangles = t.ToArray();
			m.RecalculateNormals();
			m.RecalculateBounds();
			Mesh old = _viseStandMf.sharedMesh;
			_viseStandMf.sharedMesh = m;
			_viseStandCol.sharedMesh = null;
			_viseStandCol.sharedMesh = m;
			if (old != null)
			{
				_viseMeshes.Remove(old);
				Destroy(old);
			}
			_viseMeshes.Add(m);
		}

		/// <summary>
		/// The table's front rim either side of the stand: cut only where the round block reaches the rim (the rim lies just inside
		/// the table's edge); out in front of it, the rim is whole.
		/// </summary>
		private void LayoutFrontRim()
		{
			if (_rimFrontL == null || _rimFrontR == null) return;
			float w = _tableW, d = _tableD;
			float o = _viseOut;
			if (o >= _viseR - 0.0005f)
			{
				PlaceRimPart(_rimFrontL, -w / 2f, w / 2f, d);
				PlaceRimPart(_rimFrontR, 0f, 0f, d);
				return;
			}
			float hw = Mathf.Sqrt(Mathf.Max(0f, _viseR * _viseR - o * o)); // the block's half width where the rim begins
			float x0 = Mathf.Clamp(_viseX - hw, -w / 2f, w / 2f), x1 = Mathf.Clamp(_viseX + hw, -w / 2f, w / 2f);
			PlaceRimPart(_rimFrontL, -w / 2f, x0, d);
			PlaceRimPart(_rimFrontR, x1, w / 2f, d);
		}

		private static void PlaceRimPart(GameObject part, float x0, float x1, float d)
		{
			float len = x1 - x0;
			bool show = len > 0.002f;
			if (part.activeSelf != show) part.SetActive(show);
			if (!show) return;
			Transform t = part.transform;
			Vector3 p = new Vector3((x0 + x1) / 2f, TableRimH / 2f, -d / 2f + TableRimT / 2f);
			Vector3 s = new Vector3(len, TableRimH, TableRimT);
			if ((t.localPosition - p).sqrMagnitude > 1e-10f) t.localPosition = p;
			if ((t.localScale - s).sqrMagnitude > 1e-10f) t.localScale = s;
		}

		/// <summary>A flat convex shape (x, z) between heights yTop and yBottom (a fan from mid), all faces drawn from both sides.</summary>
		private static void AddExtrude(List<Vector3> v, List<int> t, List<Vector2> outline, Vector2 mid, float yTop, float yBottom)
		{
			Vector3 down = new Vector3(0f, yBottom - yTop, 0f);
			Vector3 m = new Vector3(mid.x, yTop, mid.y);
			int n = outline.Count;
			for (int i = 0; i < n; i++)
			{
				Vector3 a = new Vector3(outline[i].x, yTop, outline[i].y);
				Vector3 b = new Vector3(outline[(i + 1) % n].x, yTop, outline[(i + 1) % n].y);
				if ((a - b).sqrMagnitude < 1e-10f) continue;
				TwoSided(v, t, m, a, b);                      // top
				TwoSided(v, t, m + down, a + down, b + down); // bottom
				TwoSided(v, t, a, b, b + down);               // side
				TwoSided(v, t, a, b + down, a + down);
			}
		}

		/// <summary>A cylinder around y, its middle at the origin.</summary>
		private static Mesh CylinderMesh(float r, float h, int n)
		{
			List<Vector3> v = new List<Vector3>();
			List<int> t = new List<int>();
			Vector3 up = new Vector3(0f, h / 2f, 0f);
			for (int i = 0; i < n; i++)
			{
				float a0 = Mathf.PI * 2f * i / n, a1 = Mathf.PI * 2f * (i + 1) / n;
				Vector3 p0 = new Vector3(Mathf.Cos(a0) * r, 0f, Mathf.Sin(a0) * r), p1 = new Vector3(Mathf.Cos(a1) * r, 0f, Mathf.Sin(a1) * r);
				TwoSided(v, t, up, p0 + up, p1 + up);
				TwoSided(v, t, -up, p0 - up, p1 - up);
				TwoSided(v, t, p0 + up, p1 + up, p1 - up);
				TwoSided(v, t, p0 + up, p1 - up, p0 - up);
			}
			Mesh m = new Mesh();
			m.vertices = v.ToArray();
			m.triangles = t.ToArray();
			m.RecalculateNormals();
			m.RecalculateBounds();
			return m;
		}

		/// <summary>A triangle seen from both sides (own corners for each side, so the normals are right).</summary>
		private static void TwoSided(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
		{
			int i = v.Count;
			v.Add(a); v.Add(b); v.Add(c);
			t.Add(i); t.Add(i + 1); t.Add(i + 2);
			i = v.Count;
			v.Add(a); v.Add(c); v.Add(b);
			t.Add(i); t.Add(i + 1); t.Add(i + 2);
		}

		/// <summary>The stand is made again (or goes away): the platform leaves it for that time (it would be destroyed with it).</summary>
		private void DestroyVise()
		{
			if (_vp != null && _vp.transform.parent != null) _vp.SetParentage(null);
			foreach (BoardButton b in new[] { _viseHandle, _viseOutL, _viseOutR, _viseTurn }) if (b != null) _handles.Remove(b);
			_viseHandle = _viseOutL = _viseOutR = _viseTurn = null;
			_viseTurnRoot = null;
			_viseGuide = null;
			_viseGuideObj = null;
			if (_viseRoot != null) Destroy(_viseRoot);
			_viseRoot = null;
			_viseStandMf = null;
			_viseStandCol = null;
			_viseShapeR = -1f;
			foreach (Mesh m in _viseMeshes) if (m != null) Destroy(m);
			_viseMeshes.Clear();
			if (_rimFrontL != null) Destroy(_rimFrontL);
			if (_rimFrontR != null) Destroy(_rimFrontR);
			_rimFrontL = null;
			_rimFrontR = null;
			if (_rimFront != null) _rimFront.SetActive(true);
		}

		// ---------- OPTIONS > UNIVERSAL OPTIONS > VISE ----------

		private TextMesh _optVisePos, _optViseOut;

		private void BuildViseTab(float w, float top)
		{
			float u = _ui;
			Vector2 pm = new Vector2(0.085f * u, OptBtnH * u);
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			RowLabel("Vise", lx, y, HelpX * u);
			bool on = ViseOnSetting();
			BoardButton vb = DialogButton(on ? "ON" : "OFF", new Vector3(OptValX * u, y, -0.003f), new Vector2(0.405f * u, OptBtnH * u), () =>
			{
				StashVise vd = ViseData;
				vd.On = vd.On > 0 ? 0 : 1;
				SaveSoon();
				if (vd.On > 0)
				{
					if (_viseRoot == null) BuildVise(); // another open board may show it instead
				}
				else if (_viseBoard != null) _viseBoard.DestroyVise(); // what is on it is stored next frame
				ShowOptions(ViseTab);
			}, false);
			vb.Lit = on;
			y -= OptRowH * u * 1.25f;
			BeginRows();
			OptionRow("Left / right", lx, y, pm, out _optVisePos, () => StepVise(-0.05f, 0f), () => StepVise(0.05f, 0f), () => SetVise(0f, CurViseOut()));
			y -= OptRowH * u;
			OptionRow("Toward you", lx, y, pm, out _optViseOut, () => StepVise(0f, -0.05f), () => StepVise(0f, 0.05f), () => SetVise(CurViseX(), 0f));
			EndRows(!on);
			_optMsg.text = L("All sets.", "全セット共通。");
			UpdateViseTexts();
		}

		private static float CurViseX()
		{
			Board b = _viseBoard;
			return b != null && b._viseRoot != null ? b._viseX : ViseData.X;
		}

		private static float CurViseOut()
		{
			Board b = _viseBoard;
			return b != null && b._viseRoot != null ? b._viseOut : ViseData.Out;
		}

		private void StepVise(float dx, float dOut)
		{
			SetVise(CurViseX() + dx, CurViseOut() + dOut);
		}

		private void SetVise(float x, float o)
		{
			StashVise vd = ViseData;
			Board b = _viseBoard;
			if (b != null && b._viseRoot != null)
			{
				b._viseX = b.ClampViseX(x);
				b._viseOut = ClampViseOut(o);
				vd.X = b._viseX;
				vd.Out = b._viseOut;
				b.UpdateVisePose();
			}
			else
			{
				vd.X = Mathf.Clamp(x, -3f, 3f);
				vd.Out = ClampViseOut(o);
			}
			SaveSoon();
			UpdateViseTexts();
		}

		private void UpdateViseTexts()
		{
			if (_optVisePos != null)
			{
				int cm = Mathf.RoundToInt(CurViseX() * 100f);
				_optVisePos.text = cm == 0 ? "MIDDLE" : cm < 0 ? (-cm) + " cm LEFT" : cm + " cm RIGHT";
			}
			if (_optViseOut != null)
			{
				int cm = Mathf.RoundToInt(CurViseOut() * 100f);
				_optViseOut.text = cm == 0 ? "ON EDGE" : cm + " cm";
			}
		}

		// ---------- every frame ----------

		private void UpdateVise()
		{
			if (IsMini) return;
			if (!ReferenceEquals(_vp, null)) KeepPlatform();
			if (_viseSpawning && Time.realtimeSinceStartup - _viseSpawnStarted > 90f)
			{
				// the game's loader never called back
				StashBoardPlugin.Log.LogWarning("Vise: loading took too long; given up (the stored data is kept).");
				if (_viseSpawnEntry != null) _viseFailed.Add(_viseSpawnEntry.Id);
				_viseSpawning = false;
			}
			if (_closing) return;
			if (ViseOnSetting())
			{
				if (_viseRoot == null && MayShowVise()) BuildVise(); // turned on, or the board that showed it closed
			}
			else
			{
				if (_viseRoot != null) DestroyVise(); // turned off (what is on it is stored)
				if (_viseBoard == this && ReferenceEquals(_vp, null) && !_viseSpawning) _viseBoard = null;
			}
			UpdateViseGuide();
			if (_viseRoot == null || !ReferenceEquals(_vp, null) || _viseSpawning) return;
			StashEntry pe = ViseEntry(0);
			if (pe != null && !_viseFailed.Contains(pe.Id))
			{
				SpawnViseEntry(pe, true);
				return;
			}
			TrySnapPlatform();
		}

		/// <summary>The platform on the stand: taken out (grabbed / gone), or kept in place; its stored gun comes back onto it.</summary>
		private void KeepPlatform()
		{
			if (_vp == null)
			{
				// destroyed by something else: not brought back
				StashBoardPlugin.Log.LogInfo("Vise: the platform was removed.");
				ReleaseVise(true);
				return;
			}
			if (_vp.IsHeld)
			{
				FVRPhysicalObject p = _vp;
				ReleaseVise(true);
				if (p.transform.parent != null) p.SetParentage(null);
				Flash(L("Platform taken out of the vise", "プラットフォームをバイスから外しました"));
				return;
			}
			if (_viseRoot == null || _closing)
			{
				// the vise went away (turned off, board closed): stored
				StoreVise();
				return;
			}
			Rigidbody rb = _vp.RootRigidbody;
			if (rb != null && !rb.isKinematic) rb.isKinematic = true;
			if (Time.unscaledTime >= _vpMeasureAt)
			{
				_vpMeasureAt = Time.unscaledTime + 2f;
				MeasurePlatform(); // its size can change (the shrink cog on NotWolfie's platform)
				if (_viseRoot == null) return;
			}
			PosePlatform();
			// the stored gun goes back onto it (a frame after the platform came, then it is settled)
			if (_viseGunStored != null && !_viseSpawning && Time.frameCount >= _viseGunDueFrame && !_viseFailed.Contains(_viseGunStored.Id))
				SpawnViseEntry(_viseGunStored, false);
			// a gun put on / taken off: stored a second after (so the stash is right even if the game stops)
			FVRPhysicalObject gun = GunOnPlatform();
			if (gun != _viseSeenGun)
			{
				_viseSeenGun = gun;
				_viseSeenAt = Time.unscaledTime;
				_viseSeenChanged = true;
			}
			if (_viseSeenChanged && Time.unscaledTime - _viseSeenAt > 1f && !_viseSpawning && _viseGunStored == null)
			{
				_viseSeenChanged = false;
				if (SnapshotVise()) StashBoardPlugin.Detail("Vise: stored " + Named(_vp) + (gun != null ? " with " + Named(gun) : "") + " (kept on the stand).");
			}
		}

		/// <summary>The gun on the platform (not while it is held).</summary>
		private FVRPhysicalObject GunOnPlatform()
		{
			FVRQuickBeltSlot s = PlatformSlot(_vp);
			FVRPhysicalObject g = s != null ? s.CurObject : null;
			return g != null && !g.IsHeld ? g : null;
		}

		/// <summary>The platform level on the stand, its middle on the stand's middle, turned with it by the saved angle.</summary>
		private void PosePlatform()
		{
			Transform vr = _viseRoot.transform;
			if (_vp.transform.parent != vr) _vp.SetParentage(vr);
			Quaternion lr = Quaternion.Euler(0f, ViseYaw(), 0f);
			Vector3 lp = -(lr * new Vector3(_vpBounds.center.x, _vpBounds.min.y, _vpBounds.center.z));
			Transform t = _vp.transform;
			if ((t.localPosition - lp).sqrMagnitude > 1e-8f) t.localPosition = lp;
			if (Quaternion.Angle(t.localRotation, lr) > 0.01f) t.localRotation = lr;
		}

		/// <summary>The platform's size, not counting what sits on it; the stand is made 1 cm wider than it.</summary>
		private void MeasurePlatform()
		{
			if (_vp == null) return;
			HashSet<GameObject> skip = null;
			FVRQuickBeltSlot s = PlatformSlot(_vp);
			if (s != null && s.CurObject != null)
			{
				skip = new HashSet<GameObject>();
				foreach (Transform c in s.CurObject.GetComponentsInChildren<Transform>(true)) skip.Add(c.gameObject);
			}
			Bounds b = PlatformBounds(_vp, skip);
			bool changed = (b.size - _vpBounds.size).sqrMagnitude > 0.005f * 0.005f || (b.center - _vpBounds.center).sqrMagnitude > 0.005f * 0.005f;
			_vpBounds = b;
			float r = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z) + ViseRoom, ViseRadiusMin, ViseRadiusMax);
			if (changed) StashBoardPlugin.Detail("Vise: " + Named(_vp) + " is " + (b.size.x * 100f).ToString("0.0") + " x " + (b.size.z * 100f).ToString("0.0")
				+ " x " + (b.size.y * 100f).ToString("0.0") + " cm; stand radius " + (r * 100f).ToString("0.0") + " cm.");
			StashVise vd = ViseData;
			if (Mathf.Abs(r - vd.Radius) > 0.001f)
			{
				vd.Radius = r;
				SaveSoon();
			}
			if (_viseRoot != null && Mathf.Abs(r - _viseR) > 0.004f && !(_dragHand >= 0 && _dragButton != null && IsViseMode(_dragButton.Mode)))
			{
				// the stand made to fit
				DestroyVise();
				BuildVise();
				if (_viseRoot != null) PosePlatform();
			}
		}

		/// <summary>
		/// The platform's size from its solid colliders (its slot's trigger, as big as a gun, does not count), in its own axes.
		/// </summary>
		private static Bounds PlatformBounds(FVRPhysicalObject o, HashSet<GameObject> skip)
		{
			Transform root = o.transform;
			Matrix4x4 inv = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
			bool any = false;
			Bounds b = new Bounds();
			foreach (Collider c in root.GetComponentsInChildren<Collider>(false))
			{
				if (c == null || !c.enabled || c.isTrigger) continue;
				if (skip != null && skip.Contains(c.gameObject)) continue;
				Bounds cb = LocalColliderBounds(c, inv);
				if (cb.size.magnitude > 3f) continue;
				if (!any) { b = cb; any = true; }
				else b.Encapsulate(cb);
			}
			return any ? b : ComputeLocalBounds(root, skip);
		}

		/// <summary>A platform near the stand that is let go (not held) snaps in. Looked for every few frames.</summary>
		private void TrySnapPlatform()
		{
			if (Time.frameCount % 5 != 0) return;
			Vector3 c = _viseRoot.transform.position + Vector3.up * 0.05f;
			int n = Physics.OverlapSphereNonAlloc(c, _viseR + 0.15f, _viseOverlap, ~0, QueryTriggerInteraction.Ignore);
			FVRPhysicalObject found = null;
			bool held = false;
			for (int i = 0; i < n; i++)
			{
				Collider col = _viseOverlap[i];
				_viseOverlap[i] = null;
				if (found != null || col == null) continue;
				Rigidbody rb = col.attachedRigidbody;
				FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
				if (o == null || !IsPlatform(o)) continue;
				string why = o.IsHeld ? null : o.QuickbeltSlot != null ? "it is in a slot" : IsShownAnywhere(o) ? "it is shown on a board" : "";
				if (why == null)
				{
					held = true; // still in the hand: the ring lights up
					continue;
				}
				if (why.Length > 0)
				{
					if (_viseNearLogged.Add(o)) StashBoardPlugin.Detail("Vise: " + Named(o) + " is near but not taken: " + why + ".");
					continue;
				}
				found = o;
			}
			_viseGuideHot = held;
			if (found == null) return;
			_viseGuideHot = false;
			TakePlatform(found); // turned as the bar in front says
			_viseGunStored = ViseEntry(1); // a stored gun that never made it onto the last platform
			_viseGunDueFrame = Time.frameCount + 1;
			StashBoardPlugin.Log.LogInfo("Vise: " + Named(found) + " set in the vise.");
			Flash(L("Platform set in the vise", "プラットフォームをバイスにはめました"));
			SnapshotVise(); // stored from now on (a scene save leaves it out)
		}

		/// <summary>This platform is on the stand now (held in place, parented to it).</summary>
		private void TakePlatform(FVRPhysicalObject o)
		{
			_vp = o;
			_viseBoard = this;
			Rigidbody rb = o.RootRigidbody;
			if (rb != null)
			{
				rb.velocity = Vector3.zero;
				rb.angularVelocity = Vector3.zero;
				rb.isKinematic = true;
			}
			_vpBounds = new Bounds();
			_vpMeasureAt = 0f;
			o.SetParentage(_viseRoot.transform);
			MeasurePlatform();
			if (_viseRoot != null) PosePlatform();
		}

		/// <summary>
		/// The vise lets go of its platform. Taken out by hand: no longer stored (a stored gun that is not on it yet stays
		/// stored and goes onto the next platform).
		/// </summary>
		private void ReleaseVise(bool takenOut)
		{
			_vp = null;
			if (takenOut)
			{
				StashVise vd = ViseData;
				List<StashEntry> keep = new List<StashEntry>();
				if (_viseGunStored != null) keep.Add(_viseGunStored);
				if (vd.Items.Count != keep.Count || (keep.Count > 0 && vd.Items[0] != keep[0]))
				{
					vd.Items = keep;
					SaveSoon();
				}
			}
			_viseGunStored = null;
		}

		private static StashEntry ViseEntry(int role)
		{
			foreach (StashEntry e in ViseData.Items) if (e != null && e.X == role && !string.IsNullOrEmpty(e.VaultJson)) return e;
			return null;
		}

		private static string Named(FVRPhysicalObject o)
		{
			return o == null ? "?" : o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name;
		}

		// ---------- stored ----------

		/// <summary>Scans the platform and the gun on it into the stash (they stay on the stand). False if a scan failed.</summary>
		private bool SnapshotVise()
		{
			if (_vp == null) return false;
			StashEntry pe, ge;
			if (!ScanVise(out pe, out ge)) return false;
			List<StashEntry> l = new List<StashEntry> { pe };
			if (ge != null)
			{
				if (_viseGunStored != null && !_viseSpawning)
				{
					StashBoardPlugin.Log.LogWarning("Vise: the stored " + _viseGunStored.DisplayName + " could not be loaded and is no longer kept (" + ge.DisplayName + " is on the platform now).");
					_viseGunStored = null;
				}
				l.Add(ge);
			}
			else if (_viseGunStored != null) l.Add(_viseGunStored); // not on the platform yet: stays stored
			ViseData.Items = l;
			SaveSoon();
			_viseSeenGun = GunOnPlatform();
			_viseSeenChanged = false;
			return true;
		}

		/// <summary>
		/// The platform, and the gun on it on its own (taken off for both scans and put back: a scan of the platform would
		/// take the gun in its slot with it, as for a bag).
		/// </summary>
		private bool ScanVise(out StashEntry pe, out StashEntry ge)
		{
			pe = null;
			ge = null;
			FVRQuickBeltSlot s = PlatformSlot(_vp);
			FVRPhysicalObject gun = s != null ? s.CurObject : null;
			if (gun != null && gun.IsHeld) gun = null;
			Transform parent = _vp.transform.parent;
			try
			{
				if (gun != null)
				{
					gun.SetQuickBeltSlot(null);
					if (gun.transform.parent != null) gun.SetParentage(null);
					try { ge = ScanToEntry(gun, 1); }
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: could not read " + Named(gun) + ": " + ex.Message); }
					if (ge == null) return false;
				}
				try { pe = ScanToEntry(_vp, 0); }
				catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: could not read " + Named(_vp) + ": " + ex.Message); }
			}
			finally
			{
				if (_vp.transform.parent != parent) _vp.SetParentage(parent);
				if (gun != null)
				{
					try { gun.ForceObjectIntoInventorySlot(s); }
					catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: could not put " + Named(gun) + " back on the platform: " + ex.Message); }
				}
			}
			return pe != null;
		}

		private static StashEntry ScanToEntry(FVRPhysicalObject o, int role)
		{
			if (o == null || o.ObjectWrapper == null) return null;
			VaultFile vf = new VaultFile();
			if (!ScanItem(vf, o) || vf.Objects == null || vf.Objects.Count < 1) return null;
			return new StashEntry
			{
				Id = Guid.NewGuid().ToString("N"),
				X = role,
				ItemID = o.ObjectWrapper.ItemID,
				DisplayName = o.ObjectWrapper.DisplayName,
				VaultJson = JsonUtility.ToJson(vf),
				Parts = ItemState.CaptureParts(o),
				Proxies = ItemState.CaptureProxies(o)
			};
		}

		/// <summary>The vise goes away: the platform and its gun are stored and removed from the world.</summary>
		private void StoreVise()
		{
			if (ReferenceEquals(_vp, null)) return;
			if (_vp == null || _vp.IsHeld)
			{
				ReleaseVise(false);
				return;
			}
			FVRPhysicalObject p = _vp;
			bool ok = false;
			try { ok = SnapshotVise(); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: storing failed: " + ex.Message); }
			FVRQuickBeltSlot s = PlatformSlot(p);
			FVRPhysicalObject gun = s != null ? s.CurObject : null;
			ReleaseVise(false);
			if (!ok)
			{
				// left in the world: it falls where it is
				if (p.transform.parent != null) p.SetParentage(null);
				Rigidbody rb = p.RootRigidbody;
				if (rb != null) rb.isKinematic = false;
				StashBoardPlugin.Log.LogWarning("Vise: " + Named(p) + " could not be stored; it is left where it is.");
				return;
			}
			StashBoardPlugin.Log.LogInfo("Vise: stored " + Named(p) + (gun != null ? " with " + Named(gun) : "") + ".");
			if (gun != null && !gun.IsHeld) Destroy(gun.gameObject);
			Destroy(p.gameObject);
		}

		/// <summary>Scene save (before the game's scan): what is on the stand is written to the stash, the gun on it hidden.</summary>
		public static void ViseBeforeSceneScan()
		{
			Board b = _viseBoard;
			if (b == null || b._vp == null || b._vp.IsHeld) return;
			try
			{
				if (b.SnapshotVise()) StashBoardPlugin.Log.LogInfo("Scene save: the vise's " + Named(b._vp) + " is kept in the stash.");
			}
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: " + ex.Message); }
			FVRQuickBeltSlot s = PlatformSlot(b._vp);
			FVRPhysicalObject gun = s != null ? s.CurObject : null;
			if (gun == null || gun.IsHeld) return;
			b._viseHidden = new List<FVRPhysicalObject> { gun };
			gun.gameObject.SetActive(false);
		}

		public static void ViseAfterSceneScan()
		{
			Board b = _viseBoard;
			if (b == null || b._viseHidden == null) return;
			foreach (FVRPhysicalObject o in b._viseHidden) if (o != null) o.gameObject.SetActive(true);
			b._viseHidden = null;
		}

		// ---------- coming back ----------

		/// <summary>Spawns the stored platform (onto the stand) or the gun that sat on it (onto the platform).</summary>
		private void SpawnViseEntry(StashEntry e, bool platform)
		{
			VaultFile vf = null;
			try { vf = JsonUtility.FromJson<VaultFile>(e.VaultJson); }
			catch (Exception) { }
			if (vf == null || vf.Objects == null || vf.Objects.Count == 0)
			{
				_viseFailed.Add(e.Id);
				StashBoardPlugin.Log.LogWarning("Vise: bad data for " + e.DisplayName + "; the stored data is kept.");
				return;
			}
			if (platform && vf.Objects.Count > 1)
			{
				// stored by 1.2.0-a1 / a2 with the gun in its slot: the gun comes from its own entry
				VaultObject keep = vf.Objects[0];
				foreach (VaultObject vo in vf.Objects)
					if (vo != null && vo.Elements != null && vo.Elements.Count > 0 && vo.Elements[0] != null && vo.Elements[0].ObjectID == e.ItemID) { keep = vo; break; }
				vf.Objects = new List<VaultObject> { keep };
			}
			bool pickupOn;
			VaultFlags.Clean(vf, out pickupOn);
			List<string> absent = AbsentParts(vf);
			ModularParts.AddMissing(vf, absent);
			if (absent.Count > 0)
			{
				_viseFailed.Add(e.Id);
				StashBoardPlugin.Log.LogWarning("Vise: " + e.DisplayName + " not loaded, missing mod(s): " + string.Join(", ", MissingMods(absent).ToArray()) + ". The stored data is kept.");
				Flash(e.DisplayName + L(": missing mods", "：必要な mod がありません"));
				return;
			}
			SpawnRequest req = new SpawnRequest { Entry = e, Started = Time.realtimeSinceStartup, Modular = LooksModular(e), Owner = this, File = vf, Vise = true };
			req.Anchor = new GameObject("StashBoard_ViseSpawnPoint");
			Transform at = _viseRoot != null ? _viseRoot.transform : transform;
			req.Anchor.transform.position = at.position + Vector3.up * (platform ? 0.25f : 0.45f);
			req.Anchor.transform.rotation = at.rotation;
			req.Shim = SpawnerIdShim.Apply(vf);
			_pendingShims.Add(req.Shim);
			_spawnFiles[vf] = req;
			_viseSpawning = true;
			_viseSpawnStarted = Time.realtimeSinceStartup;
			_viseSpawnEntry = e;
			if (platform) _viseBoard = this;
			string err = null;
			bool ok = false;
			try
			{
				ok = VaultSystem.SpawnVaultFile(vf, req.Anchor.transform, true, false, false, out err, Vector3.zero,
					new VaultSystem.ReturnObjectListDelegate(objs => OnViseSpawned(req, objs, platform)), false, -1);
			}
			catch (Exception ex) { err = ex.Message; }
			if (!ok)
			{
				ViseSpawnFailed(req, err);
				return;
			}
			StashBoardPlugin.Detail("Vise: loading " + e.DisplayName + (platform ? "" : " onto the platform") + ".");
		}

		private void OnViseSpawned(SpawnRequest req, List<FVRPhysicalObject> objs, bool platform)
		{
			req.Done = true;
			if (req.File != null) _spawnFiles.Remove(req.File);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			if (this == null)
			{
				// the board is gone: the data is still stored
				if (req.Shim != null) SpawnerIdShim.Revert(req.Shim);
				DestroyAll(objs);
				return;
			}
			LogMountFixes(req);
			ReleaseShim(req);
			if (_viseSpawnEntry == req.Entry) _viseSpawning = false;
			FVRPhysicalObject root = null;
			if (objs != null)
			{
				foreach (FVRPhysicalObject o in objs)
					if (o != null && root == null && o.ObjectWrapper != null && o.ObjectWrapper.ItemID == req.Entry.ItemID) root = o;
				if (root == null && objs.Count > 0) root = objs[0];
			}
			bool stale = _closing || _viseRoot == null || (platform ? !ReferenceEquals(_vp, null) : _vp == null);
			if (root == null || stale)
			{
				// nothing came, or the vise / platform went away meanwhile: the data is still stored
				DestroyAll(objs);
				if (root == null && !stale) _viseFailed.Add(req.Entry.Id);
				return;
			}
			HashSet<FVRPhysicalObject> inside = new HashSet<FVRPhysicalObject>(ContentsOf(root));
			foreach (FVRPhysicalObject o in objs)
				if (o != null && o != root && !inside.Contains(o) && !o.transform.IsChildOf(root.transform)) Destroy(o.gameObject);
			try
			{
				ItemState.RestoreParts(root, req.Entry.Parts);
				ItemState.RestoreProxies(root, req.Entry.Proxies);
			}
			catch (Exception ex) { StashBoardPlugin.Detail("Vise: " + req.Entry.DisplayName + ": " + ex.Message); }
			if (platform)
			{
				TakePlatform(root);
				_viseGunStored = ViseEntry(1);
				_viseGunDueFrame = Time.frameCount + 1;
				StashBoardPlugin.Log.LogInfo("Vise: " + req.Entry.DisplayName + " is back in the vise.");
				return;
			}
			if (_viseGunStored == req.Entry) _viseGunStored = null;
			FVRQuickBeltSlot s = PlatformSlot(_vp);
			if (s != null && s.CurObject == null)
			{
				try
				{
					root.ForceObjectIntoInventorySlot(s);
					StashBoardPlugin.Log.LogInfo("Vise: " + req.Entry.DisplayName + " is back on the platform.");
				}
				catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Vise: could not put " + req.Entry.DisplayName + " on the platform: " + ex.Message); }
			}
			else StashBoardPlugin.Log.LogInfo("Vise: " + req.Entry.DisplayName + " is left next to the vise (something else is on the platform).");
		}

		private void ViseSpawnFailed(SpawnRequest req, string why)
		{
			if (req.File != null) _spawnFiles.Remove(req.File);
			if (req.Anchor != null) Destroy(req.Anchor);
			req.Anchor = null;
			ReleaseShim(req);
			req.Done = true;
			_viseFailed.Add(req.Entry.Id);
			if (_viseSpawnEntry == req.Entry) _viseSpawning = false;
			StashBoardPlugin.Log.LogWarning("Vise: could not load " + req.Entry.DisplayName + (why != null ? " (" + why + ")" : "") + "; the stored data is kept.");
		}

		/// <summary>MountFix: the game's loader stopped with an error on the vise's platform or its gun.</summary>
		private void ViseLoaderFailed(SpawnRequest req)
		{
			_viseFailed.Add(req.Entry.Id);
			if (_viseSpawnEntry == req.Entry) _viseSpawning = false;
		}

		// ---------- closing / a new board ----------

		/// <summary>The board closes: the vise's platform is stored (taken by the new board instead when it is replaced).</summary>
		private void CloseVise()
		{
			try { StoreVise(); }
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Vise: " + ex.Message);
				if (_vp != null && _vp.transform.parent != null) _vp.SetParentage(null);
				ReleaseVise(false);
			}
			_viseSpawning = false;
			if (_viseBoard == this) _viseBoard = null; // another open board shows it now
		}

		/// <summary>Rebuild: the platform goes to the new board as it is (not stored and spawned again).</summary>
		private FVRPhysicalObject HandOverVise(out StashEntry gunStored)
		{
			gunStored = _viseGunStored;
			FVRPhysicalObject p = _vp;
			if (p == null || p.IsHeld)
			{
				gunStored = null;
				return null;
			}
			if (p.transform.parent != null) p.SetParentage(null);
			_vp = null;
			_viseGunStored = null;
			return p;
		}

		private void AdoptVise(FVRPhysicalObject p, StashEntry gunStored)
		{
			if (p == null) return;
			_vp = p;
			_viseBoard = this;
			_viseGunStored = gunStored;
			_viseGunDueFrame = Time.frameCount + 1;
			_vpBounds = new Bounds();
			_vpMeasureAt = 0f;
			// put in place next frame (or stored, if this board has no vise)
		}
	}
}
