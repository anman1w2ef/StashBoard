using System;
using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The size of a backpack's body, for its cells (1.4.0-a75, the user: bags took impossibly many). Many mods model the shoulder
	/// straps hanging out behind the bag, and hip belts: a MOAB, 23 cm wide, is 41 cm deep with them, and the size rules took that
	/// for its shorter side. What is in its slots stuck out too.
	///
	/// How: the bag's meshes are put into a grid of 1.5 cm cubes; a cube is filled when it is on a surface or has surface on all six
	/// sides (the inside of a bag; not the loop of a strap). What is thinner than 5 cubes goes (straps, belts, handles), and so do the
	/// ends where little is left. A chest rig or a helmet has no such body left: IsRig, it is sized as any other item. They cannot
	/// be told from a backpack otherwise (Meats_Rigs: the same class, slot type and place in the item spawner).
	/// The game's own backpacks are open at the mouth or the back and have no such body either (Backpack A), but their Category is
	/// Backpack, which no rig's is: always a bag, by its whole size. So is a model that cannot be read.
	/// Checked on the models of the bags and rigs of V1 and of the game's two.
	/// </summary>
	internal static class BagShape
	{
		private const float Cube = 0.015f;
		private const int Thin = 5;             // cubes: thinner than this is no body
		private const float SlicePart = 0.3f;   // ends with less than this part of the largest slice are cut off
		private const float MinFill = 0.70f, MinLitres = 7f, MinLong = 0.5f; // a bag's body: solid, not tiny, half as long as all of it

		private class Shape { public bool Read, Bag; public Bounds Body; }
		private static readonly Dictionary<string, Shape> _shapes = new Dictionary<string, Shape>();
		private static readonly HashSet<string> _rigs = new HashSet<string>();

		/// <summary>Known (after Size) to have no body of a bag.</summary>
		public static bool IsRig(string itemId) { return itemId != null && _rigs.Contains(itemId); }

		/// <summary>
		/// The body's box in the item's own axes (meters, as full), or full if it has none or cannot be read. cells: for its cells on
		/// a board (then IsRig is told).
		/// </summary>
		public static Bounds Size(FVRPhysicalObject o, string itemId, Bounds full, bool cells = true)
		{
			try
			{
				Matrix4x4 inv = Matrix4x4.TRS(o.transform.position, o.transform.rotation, Vector3.one).inverse;
				List<MeshFilter> meshes = new List<MeshFilter>();
				Bounds all = new Bounds();
				bool any = false;
				foreach (MeshFilter mf in o.GetComponentsInChildren<MeshFilter>(false))
				{
					if (mf.sharedMesh == null || !IsOwn(o, mf.transform)) continue;
					MeshRenderer mr = mf.GetComponent<MeshRenderer>();
					if (mr == null || !mr.enabled) continue;
					Bounds b = InAxes(inv * mf.transform.localToWorldMatrix, mf.sharedMesh.bounds);
					if (b.size.magnitude > 4f) continue; // an effect
					meshes.Add(mf);
					if (any) all.Encapsulate(b); else { all = b; any = true; }
				}
				if (!any) return full;
				Vector3 s = all.size * 100f;
				string key = itemId + "|" + meshes.Count + "|" + Mathf.RoundToInt(s.x) + "|" + Mathf.RoundToInt(s.y) + "|" + Mathf.RoundToInt(s.z);
				Shape sh;
				if (!_shapes.TryGetValue(key, out sh))
				{
					sh = Read(o, itemId, meshes, inv);
					_shapes[key] = sh;
				}
				if (!cells) return sh.Bag ? sh.Body : full;
				if (sh.Read && !sh.Bag && o.ObjectWrapper.Category != FVRObject.ObjectCategory.Backpack) _rigs.Add(itemId); else _rigs.Remove(itemId);
				return sh.Bag ? sh.Body : full;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("The body of " + itemId + " could not be measured, its whole size is used: " + ex.Message);
				return full;
			}
		}

		/// <summary>Part of the bag itself or of something attached to it: not a slot's marks, nor what is in a slot.</summary>
		private static bool IsOwn(FVRPhysicalObject o, Transform t)
		{
			for (Transform p = t; p != null && p != o.transform; p = p.parent)
			{
				if (p.GetComponent<FVRQuickBeltSlot>() != null) return false;
				FVRPhysicalObject other = p.GetComponent<FVRPhysicalObject>();
				if (other != null && !(other is FVRFireArmAttachment)) return false;
			}
			if (o.Slots != null)
				foreach (FVRQuickBeltSlot q in o.Slots)
					if (q != null && ((q.HoverGeo != null && t.IsChildOf(q.HoverGeo.transform)) || (q.RectBounds != null && t == q.RectBounds))) return false;
			return true;
		}

		private static Shape Read(FVRPhysicalObject o, string itemId, List<MeshFilter> meshes, Matrix4x4 inv)
		{
			Shape sh = new Shape();
			List<Vector3> pts = new List<Vector3>();
			List<int> tris = new List<int>();
			foreach (MeshFilter mf in meshes)
			{
				Mesh m = mf.sharedMesh;
				if (!m.isReadable)
				{
					StashBoardPlugin.Detail("Bag body: " + itemId + ": the model cannot be read, its whole size is used.");
					return sh;
				}
				Matrix4x4 mx = inv * mf.transform.localToWorldMatrix;
				int first = pts.Count;
				foreach (Vector3 v in m.vertices) pts.Add(mx.MultiplyPoint3x4(v));
				foreach (int i in m.triangles) tris.Add(first + i);
			}
			if (tris.Count == 0) return sh;
			float t0 = Time.realtimeSinceStartup, fill, litres, part;
			sh.Read = true;
			sh.Bag = Body(pts, tris, out sh.Body, out fill, out litres, out part) && fill >= MinFill && litres >= MinLitres && part >= MinLong;
			Vector3 s = sh.Body.size * 1000f;
			StashBoardPlugin.Detail("Bag body: " + itemId + ": " + (sh.Bag ? "" : "no solid body (a rig, a helmet, an open bag), its whole size is used; ") + Mathf.RoundToInt(s.x) + " x " + Mathf.RoundToInt(s.y) + " x " + Mathf.RoundToInt(s.z)
				+ " mm, " + litres.ToString("0") + " l, filled " + fill.ToString("0.00") + ", " + part.ToString("0.00") + " of its length (" + meshes.Count + " meshes, "
				+ tris.Count / 3 + " triangles, " + Mathf.RoundToInt((Time.realtimeSinceStartup - t0) * 1000f) + " ms).");
			return sh;
		}

		private static Bounds InAxes(Matrix4x4 m, Bounds b)
		{
			Bounds r = new Bounds(m.MultiplyPoint3x4(b.center), Vector3.zero);
			for (int i = 0; i < 8; i++)
				r.Encapsulate(m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f))));
			return r;
		}

		/// <summary>The body of the triangles (see the class): its box, how much of the box it fills, its litres, its length to theirs. False: none.</summary>
		internal static bool Body(List<Vector3> pts, List<int> tris, out Bounds box, out float fill, out float litres, out float part)
		{
			box = new Bounds();
			fill = litres = part = 0f;
			Vector3 lo = pts[tris[0]], hi = lo;
			for (int i = 0; i < tris.Count; i++) { lo = Vector3.Min(lo, pts[tris[i]]); hi = Vector3.Max(hi, pts[tris[i]]); }
			float r = Mathf.Max(Cube, Mathf.Max(hi.x - lo.x, Mathf.Max(hi.y - lo.y, hi.z - lo.z)) / 120f);
			lo -= Vector3.one * (r * 0.5f);
			int[] n = new int[3];
			for (int a = 0; a < 3; a++) n[a] = Mathf.FloorToInt((hi[a] - lo[a]) / r) + 1;
			int[] step = { 1, n[0], n[0] * n[1] };
			int count = n[0] * n[1] * n[2];
			bool[] g = new bool[count];

			// the surface
			for (int i = 0; i + 2 < tris.Count; i += 3)
			{
				Vector3 a = pts[tris[i]], ab = pts[tris[i + 1]] - a, ac = pts[tris[i + 2]] - a;
				float edge = Mathf.Sqrt(Mathf.Max(ab.sqrMagnitude, Mathf.Max(ac.sqrMagnitude, (ab - ac).sqrMagnitude)));
				int q = Mathf.Clamp(Mathf.CeilToInt(edge / (r * 0.7f)), 1, 300);
				for (int u = 0; u <= q; u++)
					for (int v = 0; u + v <= q; v++)
					{
						Vector3 p = a + ab * ((float)u / q) + ac * ((float)v / q) - lo;
						int x = Mathf.Clamp((int)(p.x / r), 0, n[0] - 1), y = Mathf.Clamp((int)(p.y / r), 0, n[1] - 1), z = Mathf.Clamp((int)(p.z / r), 0, n[2] - 1);
						g[x + step[1] * y + step[2] * z] = true;
					}
			}

			// inside: surface on both sides along all three axes
			byte[] within = new byte[count];
			for (int a = 0; a < 3; a++)
				foreach (int s in Lines(n, step, a))
				{
					int first = -1, last = -1;
					for (int k = 0; k < n[a]; k++) if (g[s + k * step[a]]) { if (first < 0) first = k; last = k; }
					if (first >= 0) for (int k = first; k <= last; k++) within[s + k * step[a]]++;
				}
			for (int i = 0; i < count; i++) if (within[i] == 3) g[i] = true;

			// only what a block of Thin cubes a side fits into
			for (int a = 0; a < 3; a++)
				foreach (int s in Lines(n, step, a))
				{
					int run = 0;
					for (int k = n[a] - 1; k >= 0; k--)
					{
						int c = s + k * step[a];
						run = g[c] ? run + 1 : 0;
						g[c] = run >= Thin; // blocks starting here
					}
				}
			for (int a = 0; a < 3; a++)
				foreach (int s in Lines(n, step, a))
				{
					int left = 0;
					for (int k = 0; k < n[a]; k++)
					{
						int c = s + k * step[a];
						if (g[c]) left = Thin;
						g[c] = left > 0;
						left--;
					}
				}

			int[][] slices = { new int[n[0]], new int[n[1]], new int[n[2]] };
			int filled = 0;
			for (int z = 0, c = 0; z < n[2]; z++)
				for (int y = 0; y < n[1]; y++)
					for (int x = 0; x < n[0]; x++, c++)
						if (g[c]) { filled++; slices[0][x]++; slices[1][y]++; slices[2][z]++; }
			if (filled == 0) return false;
			Vector3 mn = Vector3.zero, mx = Vector3.zero;
			int cubes = 1, longest = 0, whole = Mathf.Max(n[0], Mathf.Max(n[1], n[2]));
			for (int a = 0; a < 3; a++)
			{
				int most = 0, first = 0, last = n[a] - 1;
				foreach (int c in slices[a]) most = Mathf.Max(most, c);
				while (slices[a][first] < most * SlicePart) first++;
				while (slices[a][last] < most * SlicePart) last--;
				mn[a] = lo[a] + first * r;
				mx[a] = lo[a] + (last + 1) * r;
				cubes *= last - first + 1;
				longest = Mathf.Max(longest, last - first + 1);
			}
			box.SetMinMax(mn, mx);
			fill = (float)filled / cubes;
			litres = filled * r * r * r * 1000f;
			part = (float)longest / whole;
			return true;
		}

		/// <summary>Where each line of cubes along the axis starts.</summary>
		private static IEnumerable<int> Lines(int[] n, int[] step, int axis)
		{
			int b = axis == 0 ? 1 : 0, c = axis == 2 ? 1 : 2;
			for (int j = 0; j < n[c]; j++)
				for (int i = 0; i < n[b]; i++) yield return i * step[b] + j * step[c];
		}
	}
}
