using System.Collections.Generic;
using System.Globalization;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// What the AMMO tab and a bag's speedloader panel show while rounds go in or out (the user, 1.4.0-a83): with rounds held in
	/// front of it, a green place over the kinds (as the grid's) and how many; once they are in, the kind's row lights up green with
	/// "+3" for a moment; rounds taken out or loaded from there, amber with "-3". So at a speedloader panel no message is needed for what
	/// goes as asked (AmmoSays); the others come up over that panel, not over the middle of the bag's.
	/// A magazine held there: the same green place for its rounds (+1), whenever B / Y would put one in, also at the slot
	/// (the user, a83 and a85). The slot shows only its own ghost: lit earlier (a84), it looked as if letting go there put it in.
	/// </summary>
	public partial class Board
	{
		private const float MarkSeconds = 1.6f, MarkFade = 0.5f;
		private const int QAmmoMark = QTableIcon + 1; // over the rows' texts, under the names' plate
		private static readonly Color PlusColor = new Color(0.30f, 1f, 0.45f, 1f), MinusColor = new Color(1f, 0.72f, 0.20f, 1f); // the grid's green; amber

		private class AmmoMark
		{
			public int N;
			public float Until;
		}

		private readonly Dictionary<RoundKind, AmmoMark> _ammoMarks = new Dictionary<RoundKind, AmmoMark>();
		private readonly List<RoundKind> _ammoMarksGone = new List<RoundKind>();
		private RoundKind _ammoShow;                 // rounds of it just went in: its row is scrolled into view
		private Material _matPlus, _matMinus;
		private Mesh _ammoMarkMesh;
		private Vector3 _ammoListMid;                // the kinds' list, in _ammoRoot
		private Vector2 _ammoListSize;
		private GameObject _ammoDrop;                // the green place
		private TextMesh _ammoDropText;
		private Mesh _ammoDropPlate;
		private string _ammoDropShown;
		private readonly FVRPhysicalObject[] _nearFor = new FVRPhysicalObject[2]; // the magazine in each hand, as last looked at
		private readonly bool[] _nearGives = new bool[2];

		/// <summary>
		/// A message about the rounds. asked: all went as asked, which the ring, the counts and the marks show already: a bag's
		/// speedloader panel leaves it out (the user, a83); the AMMO tab says it in the top display, as before.
		/// </summary>
		private void AmmoSays(string text, bool asked = false)
		{
			if (IsBagBoard)
			{
				if (asked)
				{
					if (_flashAmmo) _flashUntil = 0f; // what went wrong before is over
					return;
				}
				Flash(text);
				_flashAmmo = true;
			}
			else Flash(text);
		}

		/// <summary>Rounds of a kind went into (n > 0) or out of the set shown: marked on its row.</summary>
		private void MarkRounds(StashGroup g, RoundKind k, int n)
		{
			if (k == null || n == 0 || !AmmoTabOpen() || (_ammoBag == null && g != _ammoGroup)) return;
			AmmoMark m;
			if (!_ammoMarks.TryGetValue(k, out m)) _ammoMarks[k] = m = new AmmoMark();
			if (Time.unscaledTime > m.Until || (m.N > 0) != (n > 0)) m.N = 0;
			m.N += n; // one by one: they add up
			m.Until = Time.unscaledTime + MarkSeconds;
			if (n > 0)
			{
				_ammoShow = k;
				// its caliber comes up, but not over a magazine's in the slot, nor over rounds that went in just now (UNLOAD TABLE)
				if (SlotEntry() == null && !JustPlus(_ammoCal)) ChooseCaliber(k.Type);
			}
			_ammoDirty = true;
		}

		private bool JustPlus(FireArmRoundType? cal)
		{
			if (cal.HasValue)
				foreach (KeyValuePair<RoundKind, AmmoMark> kv in _ammoMarks)
					if (kv.Key.Type == cal.Value && kv.Value.N > 0 && Time.unscaledTime < kv.Value.Until) return true;
			return false;
		}

		private AmmoMark MarkOf(RoundKind k)
		{
			AmmoMark m;
			return k != null && _ammoMarks.TryGetValue(k, out m) && Time.unscaledTime < m.Until ? m : null;
		}

		/// <summary>The count with what just went in or out before it.</summary>
		private string CountWithMark(RoundKind k, int have)
		{
			string s = have.ToString(CultureInfo.InvariantCulture);
			AmmoMark m = MarkOf(k);
			if (m == null) return s;
			return "<color=#" + ColorUtility.ToHtmlStringRGB(Color.Lerp(m.N > 0 ? PlusColor : MinusColor, Color.white, 0.25f)) + ">" + MarkText(m.N) + "</color>  " + s;
		}

		private static string MarkText(int n) { return (n > 0 ? "+" : "") + n.ToString(CultureInfo.InvariantCulture); }

		/// <summary>The kind that just went in, on the rows shown (DrawAmmo).</summary>
		private void ScrollToMark(int rows)
		{
			if (_ammoShow == null) return;
			int i = _ammoKinds.IndexOf(_ammoShow);
			if (i < 0)
			{
				if (MarkOf(_ammoShow) == null) _ammoShow = null; // another caliber is shown
				return;
			}
			_ammoFirst = Mathf.Clamp(_ammoFirst, i - rows + 1, i);
			_ammoShow = null;
		}

		private void BuildAmmoMarks(Transform ar, float x0, float x1, float top, float bot, float rowW, float rowH)
		{
			float u = AmmoU;
			_ammoMarks.Clear();
			_ammoListMid = new Vector3((x0 + x1) / 2f, (top + bot) / 2f, -0.0055f);
			_ammoListSize = new Vector2(x1 - x0, top - bot);
			_matPlus = MakeMat(Color.white, QAmmoMark);
			_matMinus = MakeMat(Color.white, QAmmoMark);
			_ammoMarkMesh = Own(new Mesh());
			AmmoRect(_ammoMarkMesh, new Vector2(rowW, rowH), 0.006f * u, new Color(1f, 1f, 1f, 0.22f), new Color(1f, 1f, 1f, 0.95f));
			foreach (AmmoRow r in _ammoRows)
			{
				Vector3 p = r.Button.LocalPos;
				r.Mark = MakeMeshObject("AmmoMark", ar, new Vector3(p.x, p.y, -0.0055f), _ammoMarkMesh, _matPlus);
				r.Mark.SetActive(false);
			}

			_ammoDrop = MakeMeshObject("AmmoDrop", ar, _ammoListMid, Own(new Mesh()), MakeMat(Color.white, QAmmoMark));
			float fa = Mathf.Max(0.14f, Mathf.Clamp01(StashBoardPlugin.FootprintAlpha.Value));
			AmmoRect(_ammoDrop.GetComponent<MeshFilter>().sharedMesh, _ammoListSize, 0.010f * u, new Color(PlusColor.r, PlusColor.g, PlusColor.b, fa), new Color(0.85f, 1f, 0.9f, 0.95f)); // as the grid's (Ghost.cs)
			_ammoDropText = MakeText("AmmoDropText", Vector3.zero, 0.0052f * u, TextAnchor.MiddleCenter);
			_ammoDropText.fontStyle = FontStyle.Bold;
			_ammoDropText.color = Color.Lerp(PlusColor, Color.white, 0.35f);
			_ammoDropText.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
			_ammoDropText.transform.SetParent(_ammoDrop.transform, false);
			_ammoDropText.transform.localPosition = new Vector3(0f, 0f, -0.002f);
			_ammoDropPlate = Own(new Mesh());
			MakeMeshObject("AmmoDropPlate", _ammoDrop.transform, new Vector3(0f, 0f, -0.001f), _ammoDropPlate, _matTooltipVtx);
			_ammoDropShown = null;
			_ammoDrop.SetActive(false);
		}

		/// <summary>Hand i holds a magazine (clip, speedloader ...) in front of the controls, and B / Y would put a round of it in (as TryUnloadRound).</summary>
		private bool GivesNear(int i, FVRViveHand hand)
		{
			FVRPhysicalObject o = _hands[i].AmmoNear ? _hands[i].LastHeld : null;
			if (o == null || hand == null || hand.CurrentInteractable != o)
			{
				_nearFor[i] = null;
				return false;
			}
			if (_nearFor[i] != o || Time.frameCount % 10 == 0)
			{
				_nearFor[i] = o;
				FireArmRoundType t;
				FireArmRoundClass c;
				FVRObject fo;
				_nearGives[i] = !(o is MinigunBox) && CanBeEmptied(o) && TopRound(o, out t, out c, out fo);
			}
			return _nearGives[i];
		}

		private static void AmmoRect(Mesh m, Vector2 size, float r, Color fill, Color line)
		{
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			AddRoundRect(v, c, t, Vector2.zero, size.x, size.y, r, fill, fill, true, Mathf.Min(size.x, size.y) * 0.05f < 0.003f ? 0.0015f : 0.003f, line);
			ApplyMesh(m, v, c, t);
		}

		/// <summary>Every frame while the controls are open (UpdateAmmo).</summary>
		private void UpdateAmmoMarks()
		{
			if (_ammoDrop == null) return;
			// rounds held in front of it: let go = in
			int held = 0;
			bool gives = false;
			FVRMovementManager mm = GM.CurrentMovementManager;
			for (int i = 0; i < _hands.Length; i++)
			{
				if (_hands[i].OverAmmo) held += ItemState.StackCount(_hands[i].LastHeld as FVRFireArmRound);
				if (mm != null && mm.Hands != null && i < mm.Hands.Length) gives |= GivesNear(i, mm.Hands[i]);
			}
			string drop = held > 0 ? MarkText(held) : gives ? MarkText(1) : null; // (no button name: it is not B / Y on every controller)
			if (_ammoDrop.activeSelf != (drop != null)) _ammoDrop.SetActive(drop != null);
			if (drop != null && drop != _ammoDropShown)
			{
				_ammoDropShown = drop;
				_ammoDropText.text = drop;
				float cs = 0.0052f * AmmoU, h = cs * _ammoDropText.fontSize * 0.1f * 1.25f;
				_ammoDropText.characterSize = cs;
				AmmoRect(_ammoDropPlate, new Vector2(LineWidth(_ammoDropText, drop, TextUnit()) + h * 0.6f, h), h * 0.15f, new Color(PlateTop.r, PlateTop.g, PlateTop.b, 0.94f), new Color(0.85f, 1f, 0.9f, 0.6f));
			}

			// the rows' marks
			if (_ammoMarks.Count == 0) return;
			float now = Time.unscaledTime, plus = 0f, minus = 0f;
			foreach (KeyValuePair<RoundKind, AmmoMark> kv in _ammoMarks)
			{
				float left = kv.Value.Until - now;
				if (left <= 0f) _ammoMarksGone.Add(kv.Key);
				else if (kv.Value.N > 0) plus = Mathf.Max(plus, left);
				else minus = Mathf.Max(minus, left);
			}
			if (_ammoMarksGone.Count > 0)
			{
				foreach (RoundKind k in _ammoMarksGone) _ammoMarks.Remove(k);
				_ammoMarksGone.Clear();
				_ammoDirty = true;
			}
			_matPlus.color = new Color(PlusColor.r, PlusColor.g, PlusColor.b, Mathf.Clamp01(plus / MarkFade));
			_matMinus.color = new Color(MinusColor.r, MinusColor.g, MinusColor.b, Mathf.Clamp01(minus / MarkFade));
			foreach (AmmoRow r in _ammoRows)
			{
				AmmoMark m = MarkOf(r.Kind);
				if (r.Mark.activeSelf != (m != null)) r.Mark.SetActive(m != null);
				Material mat = m != null && m.N < 0 ? _matMinus : _matPlus;
				MeshRenderer mr = r.Mark.GetComponent<MeshRenderer>();
				if (mr.sharedMaterial != mat) mr.sharedMaterial = mat;
			}
		}
	}
}
