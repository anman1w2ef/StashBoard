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
	/// The grid: free cells, the cell under a point, and how many cells an item takes (its measured size, sizes.json rules) and how
	/// it stands on the board (which side faces you).
	/// </summary>
	public partial class Board
	{
		// ---------- cells ----------

		// A bag's compartments are drawn apart from each other (Bags.cs, BagDef.Shifts): per compartment of the layout, where its
		// cells are drawn minus where they are on the grid (cells). Null: drawn as on the grid (every other board).
		// _bw / _bh are then the drawn panel's size, not the grid's.
		private Vector2[] _secShift;

		/// <summary>Where the cell is drawn minus where it is on the grid (cells): its compartment's shift.</summary>
		private Vector2 ShiftAt(int x, int y)
		{
			if (_secShift == null) return Vector2.zero;
			int i = _layout.SectionOf(x, y);
			return i >= 0 && i < _secShift.Length ? _secShift[i] : Vector2.zero;
		}

		private Vector2 FootprintCenter(int x, int y, int w, int h)
		{
			Vector2 s = ShiftAt(x, y);
			return new Vector2(-_bw / 2f + (x + s.x + w / 2f) * _cs, _bh / 2f - (y + s.y + h / 2f) * _cs);
		}

		/// <summary>
		/// A board-local point as a place on the grid (cells, fractions kept). With compartments drawn apart: in the compartment
		/// drawn there (false between them), or with nearest, the nearest one (the point is moved into it). section: its index, -1
		/// without such compartments.
		/// </summary>
		private bool GridPoint(Vector3 lp, bool nearest, out float col, out float row, out int section)
		{
			col = (lp.x + _bw / 2f) / _cs;
			row = (_bh / 2f - lp.y) / _cs;
			section = -1;
			if (_secShift == null || _layout.Sections == null) return true;
			float best = float.MaxValue;
			for (int i = 0; i < _layout.Sections.Count && i < _secShift.Length; i++)
			{
				CellRect s = _layout.Sections[i];
				float x0 = s.X + _secShift[i].x, y0 = s.Y + _secShift[i].y;
				float dx = Mathf.Max(0f, Mathf.Max(x0 - col, col - (x0 + s.W)));
				float dy = Mathf.Max(0f, Mathf.Max(y0 - row, row - (y0 + s.H)));
				float d = dx * dx + dy * dy;
				if (d < best) { best = d; section = i; }
			}
			if (section < 0 || (!nearest && best > 0f)) { section = -1; return false; }
			CellRect r = _layout.Sections[section];
			col -= _secShift[section].x;
			row -= _secShift[section].y;
			if (nearest)
			{
				col = Mathf.Clamp(col, r.X, r.X + r.W - 0.001f);
				row = Mathf.Clamp(row, r.Y, r.Y + r.H - 0.001f);
			}
			return true;
		}

		/// <summary>A w x h place on the page shown is free (PageLayout.IsFree: on the grid, in one compartment, on no item).</summary>
		private bool IsFree(int x, int y, int w, int h)
		{
			return _layout.IsFree(Page, x, y, w, h);
		}

		private StashEntry EntryAt(Vector3 lp)
		{
			float col, row;
			int sec;
			if (!GridPoint(lp, false, out col, out row, out sec)) return null;
			foreach (StashEntry e in Page.Entries)
				if (col >= e.X && col < e.X + e.W && row >= e.Y && row < e.Y + e.H) return e;
			return null;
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
			if (InPouchSlot(x, y)) return false; // an item made bigger or smaller never moves into a bag's pouch slot
			return _layout.IsFree(Page, x, y, w, h, except);
		}

		/// <summary>The cell under a board-local point (clamped to the grid).</summary>
		private void CellAt(Vector3 lp, out int x, out int y)
		{
			float col, row;
			int sec;
			GridPoint(lp, true, out col, out row, out sec);
			x = Mathf.Clamp(Mathf.FloorToInt(col), 0, _cols - 1);
			y = Mathf.Clamp(Mathf.FloorToInt(row), 0, _rows - 1);
		}

		private StashEntry EntryAtCell(int x, int y)
		{
			foreach (StashEntry e in Page.Entries)
				if (x >= e.X && x < e.X + e.W && y >= e.Y && y < e.Y + e.H) return e;
			return null;
		}

		/// <summary>A hand (board local) over the grid, close to it: not below the grid, where the table is.</summary>
		private bool OverGrid(Vector3 lp)
		{
			float m = 0.03f / _scale;
			return lp.x > -_bw / 2f - m && lp.x < _bw / 2f + m && lp.y > -_bh / 2f && lp.y < _bh / 2f + m
				&& lp.z * _scale > -0.15f && lp.z * _scale < 0.10f;
		}

		// ---------- item size ----------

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
		/// What is under the item but no part of its size:
		/// - laser beams / dots and flashlight beams of its lasers and lights (fields like BeamHitPoint, BeamEffect, laserDot,
		///   LightParts): the dot sits where the laser hits, maybe meters away;
		/// - pins pulled out of a grenade (PinnedGrenade): the game leaves them under it, in the other hand or wherever they fell.
		///   Until 1.3.2-a19 they were measured: an XM84 with its two pins pulled took 2x4 cells instead of 1x1;
		/// - other pieces that came off but stay under it (LoosePieces).
		/// </summary>
		private static List<Transform> EffectParts(Transform root)
		{
			List<Transform> list = new List<Transform>();
			LoosePieces(root, list);
			root.GetComponentsInChildren<MonoBehaviour>(true, _bufBehaviours);
			foreach (MonoBehaviour mb in _bufBehaviours)
			{
				if (mb == null) continue;
				PinnedGrenadeRing ring = mb as PinnedGrenadeRing;
				if (ring != null)
				{
					if (ring.HasPinDetached() && ring.Pin != null && ring.Pin.transform != root) list.Add(ring.Pin.transform); // (the ring hangs under it)
					continue;
				}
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

		private static readonly List<Rigidbody> _bufBodies = new List<Rigidbody>();
		private static readonly List<Joint> _bufJoints = new List<Joint>();
		private static readonly HashSet<int> _loggedLoose = new HashSet<int>();

		/// <summary>
		/// Pieces under the item that move by themselves: a body of their own that is not kinematic and not held on by a joint
		/// (a pulled pin, a cap or lid that came off). They can lie meters away (on the floor), so they are no part of its size.
		/// Until 1.3.2-a20 they were measured: an RPO "Shmel" held at the board measured 1.3 to 3.3 m and showed no place
		/// (2026-12-07; which of its pieces it was is not known). Pieces on a joint (a grenade's lever) are part of it.
		/// </summary>
		private static void LoosePieces(Transform root, List<Transform> list)
		{
			root.GetComponentsInChildren<Rigidbody>(true, _bufBodies);
			if (_bufBodies.Count > 0)
			{
				root.GetComponentsInChildren<Joint>(true, _bufJoints);
				foreach (Rigidbody rb in _bufBodies)
				{
					if (rb == null || rb.isKinematic || rb.transform == root) continue;
					bool joined = false;
					foreach (Joint j in _bufJoints)
						if (j != null && (j.gameObject == rb.gameObject || j.connectedBody == rb)) { joined = true; break; }
					if (joined) continue;
					list.Add(rb.transform);
					if (_loggedLoose.Add(rb.GetInstanceID()))
						StashBoardPlugin.Log.LogInfo("Size: " + root.name + " leaves out " + rb.name + " (it moves by itself, " + Vector3.Distance(root.position, rb.position).ToString("F2") + " m away).");
				}
			}
			_bufBodies.Clear();
			_bufJoints.Clear();
		}

		/// <summary>For the log: the item's collider or mesh farthest from it, and how far (to find what makes it measure too big).</summary>
		private static string FarthestPart(Transform root)
		{
			Transform part = null;
			string kind = "";
			float far = -1f;
			root.GetComponentsInChildren<Collider>(false, _bufColliders);
			foreach (Collider c in _bufColliders)
			{
				if (c == null || !c.enabled) continue;
				float d = Vector3.Distance(root.position, c.bounds.center);
				if (d > far) { far = d; part = c.transform; kind = c.isTrigger ? "trigger collider" : "collider"; }
			}
			_bufColliders.Clear();
			root.GetComponentsInChildren<MeshFilter>(false, _bufMeshFilters);
			foreach (MeshFilter mf in _bufMeshFilters)
			{
				MeshRenderer mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
				if (mr == null || !mr.enabled) continue;
				float d = Vector3.Distance(root.position, mr.bounds.center);
				if (d > far) { far = d; part = mf.transform; kind = "mesh"; }
			}
			_bufMeshFilters.Clear();
			if (part == null) return "none";
			string path = part == root ? root.name : "";
			for (Transform t = part; t != null && t != root; t = t.parent) path = t.name + (path.Length > 0 ? "/" + path : "");
			return path + " (" + kind + "), " + far.ToString("F2") + " m away";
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

		/// <summary>What the footprint is measured from: the item, for a stack of rounds the single round, for a backpack its body.</summary>
		private static Bounds SizeBounds(FVRPhysicalObject o, Bounds full)
		{
			FVRFireArmRound r = o as FVRFireArmRound;
			if (r == null && SizedByBody(o)) return BagShape.Size(o, o.ObjectWrapper.ItemID, full);
			if (r == null || r.ProxyRounds == null || r.ProxyRounds.Count == 0) return full;
			HashSet<GameObject> skip = new HashSet<GameObject>();
			foreach (FVRFireArmRound.ProxyRound p in r.ProxyRounds) if (p != null && p.GO != null) skip.Add(p.GO);
			return ComputeLocalBounds(r.transform, skip);
		}

		/// <summary>A backpack whose definition does not say its cells: sized and centered by its body, without the straps.</summary>
		private static bool SizedByBody(FVRPhysicalObject o)
		{
			string id = o != null && o.ObjectWrapper != null ? o.ObjectWrapper.ItemID : null;
			if (id == null || !SizeRules.IsBag(id, o.ObjectWrapper)) return false;
			BagDef def = Bags.DefOfId(id);
			return def == null || (!def.Pouch && def.StashW <= 0);
		}

		/// <summary>What comes to the middle of the item's cells (in its own axes): a backpack's body, for the others the middle of all of it.</summary>
		private static Vector3 MiddleOf(FVRPhysicalObject o, Bounds full)
		{
			return SizedByBody(o) ? BagShape.Size(o, o.ObjectWrapper.ItemID, full).center : full.center;
		}

		private static int MagCapacity(FVRPhysicalObject o)
		{
			FVRFireArmMagazine m = o as FVRFireArmMagazine;
			if (m == null) return 0;
			int cap = m.m_capacity;
			if (m.ObjectWrapper != null) cap = Mathf.Max(cap, m.ObjectWrapper.MagazineCapacity);
			return cap;
		}

		// A size this close (meters) to where the cell count changes keeps the footprint it had (moving parts, a hammer,
		// a slightly different measure after loading do not flip it between 3x1 and 3x2)
		private const float FootprintHold = 0.008f;

		/// <summary>
		/// Cells for an item placed with rotation rot: always its size with the thinnest side toward you
		/// (so turning it does not change the footprint), the long side along whichever board axis the item is longer on.
		/// </summary>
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
			if (_rules.OneCell) w = h = 1; // the AMMO tab's slot is one cell
			longCm = a * 100f;
			shortCm = b * 100f;
			depth = ez;
		}

		/// <summary>Log the measured size once per item and session (used to tune sizes.json).</summary>
		private static void LogSize(StashEntry e, string src, float depthM, int w, int h, bool always)
		{
			if (!always && !_loggedSizes.Add(e.Id)) return;
			StashBoardPlugin.Detail("Size: " + e.DisplayName + " (" + e.ItemID + "): " + src + ", depth " + Mathf.RoundToInt(depthM * 1000f) + " mm -> " + w + "x" + h
				+ (string.IsNullOrEmpty(e.Caliber) ? "" : ", " + e.Caliber));
		}

		// ---------- item pose ----------

		/// <summary>
		/// Where the item's pivot goes (board local) and its scale: 1 (real size) whenever it fits inside its card,
		/// smaller only when it does not (a fixed size from sizes.json, or no room to grow).
		/// </summary>
		private void ComputePose(Bounds lb, Vector3 middle, int x, int y, int w, int h, Quaternion localRot, out Vector3 localPos, out float scale)
		{
			float front;
			ComputePose(lb, middle, x, y, w, h, localRot, out localPos, out scale, out front);
		}

		// Housing depth, and the empty space behind the grid's face (items reaching back are not cut off)
		private const float WellDepth = 0.20f, HousingDepth = 0.22f;

		// Depth of the middle of the frames around the grid (they stick out 14 mm from the screen); items are centered
		// this far in front of it (1.5 cm at 100 % board size)
		private const float FrameMidZ = 0.001f - 0.014f / 2f, ItemForward = 0.015f;

		/// <summary>frontZ: the item's side toward you (board units).</summary>
		private void ComputePose(Bounds lb, Vector3 middle, int x, int y, int w, int h, Quaternion localRot, out Vector3 localPos, out float scale, out float frontZ)
		{
			Matrix4x4 m = Matrix4x4.TRS(Vector3.zero, localRot, Vector3.one);
			Vector3 s = lb.size;
			float sz = Mathf.Abs(m.m20) * s.x + Mathf.Abs(m.m21) * s.y + Mathf.Abs(m.m22) * s.z; // depth
			scale = 1f; // full size, even if it reaches past its cells
			float cz = FrameMidZ - ItemForward; // may reach behind the cards: the well is there for that
			if (_rules.ShrinkToFit || InPouchSlot(x, y))
			{
				// the AMMO tab's slot, a bag's pouch slot: as big as on the board's grid, smaller if it would not fit; the AMMO slot in
				// front of the panel
				float ex = Mathf.Abs(m.m00) * s.x + Mathf.Abs(m.m01) * s.y + Mathf.Abs(m.m02) * s.z;
				float ey = Mathf.Abs(m.m10) * s.x + Mathf.Abs(m.m11) * s.y + Mathf.Abs(m.m12) * s.z;
				float room = Mathf.Min(w, h) * _cs * 0.90f;
				scale = Mathf.Min(_miniParent != null ? _miniParent._scale / Mathf.Max(0.01f, _scale) : 1f, Mathf.Min(room / Mathf.Max(0.001f, ex), room / Mathf.Max(0.001f, ey)));
				if (_rules.ShrinkToFit) cz = Mathf.Min(cz, -sz * scale * 0.5f - 0.004f); // a bag's pouch slot: centered as in the compartments (the user, a20)
			}
			else if (_rules.InFront) cz = Mathf.Min(cz, -sz * scale * 0.5f - 0.004f); // a bag's panel: not into the bag
			if (_rules.FrontMax > 0f)
			{
				// a bag's panel: not into its pouch windows, shown or not (the user, a22)
				float lim = -_rules.FrontMax / Mathf.Max(0.001f, _scale), f = cz - sz * scale * 0.5f;
				if (f < lim) cz += lim - f;
			}
			Vector2 c = FootprintCenter(x, y, w, h);
			Vector3 desiredCenter = new Vector3(c.x, c.y, cz);
			localPos = desiredCenter - localRot * (lb.center * scale);
			if (scale == 1f)
			{
				// a backpack's body in the middle of the cells, whatever way its straps hang (MiddleOf); its depth stays by all of it
				Vector3 off = localRot * (lb.center - middle);
				localPos.x += off.x;
				localPos.y += off.y;
			}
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
	}
}
