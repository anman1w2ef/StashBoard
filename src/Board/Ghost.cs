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
	/// The ghost: where a held item would go (a see-through copy of it on the grid), and whether the item is at the board's face.
	/// </summary>
	public partial class Board
	{
		// ---------- ghost ----------

		private readonly HashSet<string> _noGhostLogged = new HashSet<string>();

		/// <summary>Detailed log, once per item and reason: a held item at the board that gets no place shown (to find why).</summary>
		private void NoGhostWhy(FVRPhysicalObject o, FVRViveHand hand, string why, bool farthest = false)
		{
			if (!StashBoardPlugin.DetailedLog.Value || o == null) return;
			Vector3 lp = transform.InverseTransformPoint(HandPoint(hand));
			if (Mathf.Abs(lp.z * _scale) > 0.25f || Mathf.Abs(lp.x) > _bw / 2f || Mathf.Abs(lp.y) > _bh / 2f) return; // not at the board
			string key = o.GetInstanceID() + why;
			if (!_noGhostLogged.Add(key)) return;
			StashBoardPlugin.Detail("No place shown for " + (o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name) + " held at the board: " + why
				+ (farthest ? "; farthest part " + FarthestPart(o.transform) : "")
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

			if (_miniParent != null)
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
					NoGhostWhy(o, hand, "the item is not at the grid (measured " + mb.size.ToString("F2") + " m)", Mathf.Max(mb.size.x, Mathf.Max(mb.size.y, mb.size.z)) > 1f);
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
				if (_rules.OneCell) w = h = 1;
			}

			float col = (itemMid.x + _bw / 2f) / _cs;
			float row = (_bh / 2f - itemMid.y) / _cs;
			int x = Mathf.Clamp(Mathf.RoundToInt(col - w / 2f), 0, Mathf.Max(0, _cols - w));
			int y = Mathf.Clamp(Mathf.RoundToInt(row - h / 2f), 0, Mathf.Max(0, _rows - h));

			string reason = hs.StorableReason;
			if (reason == null && mergeWhy != null) reason = mergeWhy;
			if (reason == null && _rules.Refuses != null) reason = _rules.Refuses(o);
			if (reason == null && (w > _cols || h > _rows)) reason = L("Too big for this direction", "この向きでは大きすぎます");
			if (reason == null && _loading) reason = L("Page is loading...", "ページを読み込み中です...");
			if (reason == null && !IsFree(x, y, w, h)) reason = _rules.NoRoomText();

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
				hs.HeadSub = _rules.LetGoText != null ? reason ?? _rules.LetGoText() : w + " x " + h + "   " + hs.SizeSource + (reason != null ? "   - " + reason : "");
				if (stackCnt > stackMax) hs.HeadSub += "   " + L("(" + stackMax + " fit, " + (stackCnt - stackMax) + " fall out)", "（" + stackMax + " 発入り、" + (stackCnt - stackMax) + " 発あふれます）");
			}
			return reason;
		}

		// How close (meters in front of the grid's face) the nearest part of a held item must be: small items must
		// nearly touch it, long guns count from a little farther (a muzzle pushed toward the grid)
		private const float ReachSmall = 0.05f, ReachLong = 0.17f, ReachSmallLen = 0.25f, ReachLongLen = 0.60f;

		/// <summary>
		/// Is any part of the item at the board's face (within ReachSmall - ReachLong in front of it, or pushed into it)? mid = the
		/// middle of those parts (board local): where the item counts as being (the grid, the bin). Held flat against the board that
		/// is the whole item; pushed in muzzle first, the end that touches it.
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

		private static int SampleCount(float size)
		{
			return Mathf.Clamp(Mathf.CeilToInt(size / 0.05f) + 1, 2, 13);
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
