using System.Collections.Generic;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Loading marks (1.3.2-a14): a turning ring on what is being loaded, so that one can tell at a glance that it is on its way
	/// (before, its card looked like an icon or an item that is not shown). On its card on the grid (also the side page and the
	/// AMMO slot; pointing at it tells the seconds so far), and on a plate over the vise (Vise.cs, UpdateViseLoading). A DELETED
	/// tile says LOADING instead of its picture. With ModulWorkshop Optimizer a Modular Workshop gun can take close to a minute
	/// the first time (docs/dev/game-notes.md).
	/// </summary>
	public partial class Board
	{
		// ---------- the turning ring ----------

		private const float SpinDegPerSec = 300f;
		private Mesh _spinMesh;
		private readonly Dictionary<int, Material> _spinMats = new Dictionary<int, Material>();
		private readonly List<Transform> _spinners = new List<Transform>();

		/// <summary>A ring 1 across, open at its tail (fading out behind its head), seen from both sides; in the accent color.</summary>
		private Mesh SpinnerMesh()
		{
			if (_spinMesh == null) _spinMesh = SpinnerMesh(290f, 0.37f);
			return _spinMesh;
		}

		/// <summary>Such a ring: arc degrees long, from r0 out to 0.5 (a new mesh; the AMMO slot's is thinner and shorter, AmmoPanel.cs).</summary>
		private Mesh SpinnerMesh(float arc, float r0)
		{
			const int n = 36;
			const float r1 = 0.5f;
			Color head = Color.Lerp(_pal.Accent, Color.white, 0.3f);
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			for (int i = 0; i <= n; i++)
			{
				float k = (float)i / n;                    // 0 at its head, 1 at the end of its tail
				float a = (90f - arc * k) * Mathf.Deg2Rad; // the tail lies clockwise from the head; it turns the other way
				Vector3 d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
				Color col = new Color(head.r, head.g, head.b, Mathf.Pow(1f - k, 1.6f));
				v.Add(d * r0);
				v.Add(d * r1);
				c.Add(col);
				c.Add(col);
				if (i == 0) continue;
				int p = (i - 1) * 2, q = i * 2;
				t.Add(p); t.Add(q + 1); t.Add(p + 1); // one side
				t.Add(p); t.Add(q); t.Add(q + 1);
				t.Add(p); t.Add(p + 1); t.Add(q + 1); // the other side
				t.Add(p); t.Add(q + 1); t.Add(q);
			}
			Mesh m = new Mesh();
			m.name = "StashBoardSpinner";
			ApplyMesh(m, v, c, t);
			return m;
		}

		private Material SpinnerMat(int queue)
		{
			Material m;
			if (!_spinMats.TryGetValue(queue, out m) || m == null) _spinMats[queue] = m = MakeMat(Color.white, queue);
			return m;
		}

		/// <summary>A turning ring, size across (in its parent's units), drawn in the render queue given.</summary>
		private GameObject MakeSpinner(Transform parent, Vector3 localPos, float size, int queue)
		{
			GameObject go = MakeMeshObject("Loading", parent, localPos, SpinnerMesh(), SpinnerMat(queue));
			go.transform.localScale = new Vector3(size, size, 1f);
			_spinners.Add(go.transform);
			return go;
		}

		/// <summary>Once a frame: the rings turn (counterclockwise, seen from the front).</summary>
		private void TurnSpinners()
		{
			if (_spinners.Count == 0) return;
			Quaternion step = Quaternion.Euler(0f, 0f, SpinDegPerSec * Time.unscaledDeltaTime);
			for (int i = _spinners.Count - 1; i >= 0; i--)
			{
				Transform t = _spinners[i];
				if (t == null)
				{
					_spinners.RemoveAt(i); // went with its card
					continue;
				}
				t.localRotation = t.localRotation * step;
			}
		}

		private void DestroyLoadingMarks()
		{
			if (_spinMesh != null) Destroy(_spinMesh);
			_spinMesh = null;
			foreach (Material m in _spinMats.Values) if (m != null) Destroy(m);
			_spinMats.Clear();
			_spinners.Clear();
		}

		/// <summary>Turns t about the vertical only, so that its front (-z) faces the player.</summary>
		private static void FaceHead(Transform t)
		{
			FVRPlayerBody body = GM.CurrentPlayerBody;
			if (body == null || body.Head == null) return;
			Vector3 d = t.position - body.Head.position;
			d.y = 0f;
			if (d.sqrMagnitude < 1e-6f) return;
			Quaternion r = Quaternion.LookRotation(d, Vector3.up);
			if (Quaternion.Angle(t.rotation, r) > 0.5f) t.rotation = r;
		}

		// ---------- a card while its item loads ----------

		private float SpinnerSize(Slot s) { return Mathf.Min(Mathf.Min(s.W, s.H) * 0.5f, _cs * 0.6f); }

		/// <summary>The ring in the middle of a card while its item is loading (SetSlot, when the card's state changes).</summary>
		private void ShowCardLoading(Slot s, bool on)
		{
			if (on)
			{
				if (s.Spinner == null && s.Fill != null)
				{
					float d = SpinnerSize(s);
					s.Spinner = MakeSpinner(s.Fill.transform, new Vector3(0f, 0f, -0.0008f), d, QFootprint); // over the card, under its texts
				}
				s.LoadingSince = Time.realtimeSinceStartup;
				return;
			}
			if (s.Spinner != null) Destroy(s.Spinner);
			s.Spinner = null;
		}

		/// <summary>Seconds since the item's card began to show it loading, or -1 if it is not loading.</summary>
		private float LoadingFor(StashEntry e)
		{
			Slot s;
			return e != null && _slots.TryGetValue(e.Id, out s) && s.State == SlotState.Loading ? Time.realtimeSinceStartup - s.LoadingSince : -1f;
		}

		private string _loadSub;
		private int _loadSubKey = -1;
		private string _loadSubFor;

		/// <summary>The top display's line for a pointed item that is loading (made again once a second).</summary>
		private string LoadingSub(StashEntry e, float secs)
		{
			int n = Mathf.FloorToInt(secs);
			int key = n * 2 + (Ja ? 1 : 0);
			if (key != _loadSubKey || _loadSub == null || _loadSubFor != e.Id)
			{
				_loadSubKey = key;
				_loadSubFor = e.Id;
				bool waits;
				string what = LoadingWhat(e, out waits);
				_loadSub = what + (waits ? L("Waiting...  " + n + " s", "待機中…  " + n + " 秒") : L("Loading...  " + n + " s", "読み込み中…  " + n + " 秒"));
			}
			return _loadSub;
		}
	}
}
