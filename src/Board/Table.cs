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
	/// The table under the board: its settings per set (OPTIONS > SETS > TABLE), building it, keeping it under the board,
	/// and carrying the items lying on it when it moves.
	/// </summary>
	public partial class Board
	{
		// ---------- table settings ----------

		private const int DefaultTableDepthCm = SetDefaults.TableDepthCm;
		// Length and depth in cm (also the help texts, Help.cs). Up to 1.3.2-a16 the longest was 600 cm; the largest board with
		// AUTO is about 15 m long, so a table set by hand may now be as long.
		private const int TableLengthMin = 40, TableLengthMax = 2000, TableDepthMin = 20, TableDepthMax = 100;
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
			TellTables(g, false);
		}

		/// <summary>
		/// The other boards on this set: their tables as the set says now. Each board has its own copy of the height and distance, and
		/// before 1.4.0-a81 one that was moved wrote its old ones back. build: the table itself changed (on, length, depth).
		/// </summary>
		private void TellTables(StashGroup g, bool build)
		{
			foreach (Board b in new List<Board>(All))
			{
				if (b == null || b == this || b._closing || b.IsMini || !b._rules.InSet || b._groupRef != g) continue;
				if (b._dragHand >= 0 && b._dragButton != null && (b._dragButton.Mode == HandleMode.TableHeight || b._dragButton.Mode == HandleMode.TableSlide || IsViseMode(b._dragButton.Mode))) continue; // held there now: that counts
				b.LoadTableSettings();
				if (build) b.BuildTable();
				if (b._modal != ModalKind.Options) continue;
				if (build) b.ShowOptions(b._optTab);
				else b.RefreshRows();
			}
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
			if (cm > 0) return Mathf.Clamp(cm, TableLengthMin, TableLengthMax) / 100f;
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
			return Mathf.Clamp(d, TableDepthMin, TableDepthMax) / 100f;
		}

		// ---------- building the table ----------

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
			FreeOwned(_ownedTable);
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
			Mesh sm = OwnTable(new Mesh());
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
			Mesh im = OwnTable(new Mesh());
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

		/// <summary>The board's facing, level (the table stays level whatever the board's tilt).</summary>
		private Vector3 FlatForward()
		{
			Vector3 f = transform.forward;
			f.y = 0f;
			if (f.sqrMagnitude < 1e-6f) { f = transform.up; f.y = 0f; }
			if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
			return f.normalized;
		}

		// ---------- items on the table ----------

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

		// ---------- table controls ----------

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

		// ---------- OPTIONS: table tab ----------

		private const float TableSlide = 0.5f; // the sliders of Height and Toward you: 50 cm each way (- and + go on); all the way was too coarse to aim

		private void TableRows(float y)
		{
			float u = _ui;
			bool on = TableEnabledSetting(OptSet);
			SwitchRow("Table", y, on, true, () =>
			{
				StashGroup sg = OptSet;
				sg.TableOn = TableEnabledSetting(sg) ? -1 : 1;
				SaveSoon();
				if (sg == Group) BuildTable();
				TellTables(sg, true);
				ShowOptions(SetsTab);
			});
			y -= RowH * u;
			BeginRows();
			int[] len = TableLengths();
			NumberRow("Length", y, () => TableLengthSetting(OptSet), v => SetTableLength(Mathf.RoundToInt(v)),
				v => { int i = 0; while (i < len.Length - 1 && len[i] < v) i++; return i / (float)(len.Length - 1); }, f => len[Mathf.RoundToInt(f * (len.Length - 1))],
				StepTableLength, v => v > 0f ? Mathf.RoundToInt(v) + " cm" : OptSet == Group && TableLengthSetting(Group) <= 0 ? "AUTO (" + Mathf.RoundToInt(TableWidth() * 100f) + ")" : "AUTO", 0f, false);
			y -= RowH * u;
			StepRow("Depth", y, () => Mathf.RoundToInt(TableDepth(OptSet) * 100f), v => { OptSet.TableDepthCm = Mathf.RoundToInt(v); TableSetChanged(OptSet); },
				TableDepthMin, TableDepthMax, TableDepthMin, TableDepthMax, 5f, v => Mathf.RoundToInt(v) + " cm", DefaultTableDepthCm, false);
			y -= RowH * u;
			// + = above the board's bottom edge
			StepRow("Height", y, () => -SetDrop(OptSet), v => GlideTable(-SetDrop(OptSet), v, h => SetTableDrop(OptSet, -h)), -TableDropMax, -TableDropMin, -TableSlide, TableSlide, 0.01f,
				v => { int cm = Mathf.RoundToInt(v * 100f); return (cm > 0 ? "+" : "") + cm + " cm"; }, -DefaultTableDrop, true, null, 0.05f);
			y -= RowH * u;
			StepRow("Toward you", y, () => SetForward(OptSet), v => GlideTable(SetForward(OptSet), v, f => SetTableForward(OptSet, f)), TableOffsetMin, TableOffsetMax, -TableSlide, TableSlide, 0.01f,
				v => Mathf.RoundToInt(v * 100f) + " cm", DefaultTableForward, true, "Table toward you", 0.05f);
			EndRows(!on);
		}

		/// <summary>From a to b in short moves: what lies on the table goes with it only if it moves less than half a meter at once (UpdateTablePose).</summary>
		private static void GlideTable(float a, float b, Action<float> set)
		{
			int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(b - a) / 0.25f));
			for (int i = 1; i <= n; i++) set(i == n ? b : Mathf.Lerp(a, b, i / (float)n));
		}

		/// <summary>The lengths on the slider: AUTO (0), then in the steps of - and +.</summary>
		private static int[] TableLengths()
		{
			List<int> l = new List<int> { 0 };
			for (int cm = TableLengthMin; cm <= TableLengthMax; cm = LengthStep(cm, 1)) l.Add(cm);
			return l.ToArray();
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
			TellTables(g, true);
			RefreshRows();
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
				TellTables(g, false);
			}
			RefreshRows();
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
				TellTables(g, false);
			}
			RefreshRows();
		}

		/// <summary>Length in steps (LengthStep); below TableLengthMin it goes back to AUTO (as long as the board).</summary>
		private void StepTableLength(int dir)
		{
			StashGroup g = OptSet;
			int len = TableLengthSetting(g);
			if (len <= 0) len = g == Group ? Mathf.RoundToInt(TableWidth() * 10f) * 10 : 100; // from AUTO: its length now, in 10 cm
			len = LengthStep(len, dir);
			SetTableLength(len < TableLengthMin ? 0 : Mathf.Min(len, TableLengthMax));
		}

		private void SetTableLength(int cm)
		{
			StashGroup g = OptSet;
			g.TableLengthCm = cm > 0 ? cm : -1; // this set's own (-1 = AUTO)
			TableSetChanged(g);
		}

		/// <summary>
		/// The next table length (cm) up or down: 10 cm steps up to 2 m, 50 cm up to 5 m, then 1 m (from 1.3.2-a17, when the longest
		/// became 20 m). A length between steps (set before) goes to the next step on that side.
		/// </summary>
		private static int LengthStep(int len, int dir)
		{
			if (dir > 0)
			{
				int up = len >= 500 ? 100 : len >= 200 ? 50 : 10;
				return (len / up + 1) * up;
			}
			int down = len > 500 ? 100 : len > 200 ? 50 : 10;
			return ((len + down - 1) / down - 1) * down;
		}

	}
}
