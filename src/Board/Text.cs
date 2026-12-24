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
	/// Texts on the board and how wide they are drawn: the font is measured once from a drawn text, then texts are shortened
	/// ("...") or made smaller to fit their room.
	/// </summary>
	public partial class Board
	{
		// ---------- making texts ----------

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
			return Own(m);
		}

		private void OnFontTextureRebuilt(Font f)
		{
			if (f != _font) return;
			if (_textMat != null && _textMat != _font.material) _textMat.mainTexture = _font.material.mainTexture;
			if (_textShadowMat != null && _textShadowMat != _font.material) _textShadowMat.mainTexture = _font.material.mainTexture;
			if (_tooltipTextMat != null && _tooltipTextMat != _font.material) _tooltipTextMat.mainTexture = _font.material.mainTexture;
			if (_dlgTextMat != null && _dlgTextMat != _font.material) _dlgTextMat.mainTexture = _font.material.mainTexture;
		}

		private int _textAdds;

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
			if (++_textAdds % 200 == 0) _textRenderers.RemoveAll(x => x == null); // texts of cards and windows that are gone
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

		// ---------- measuring and fitting ----------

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

		private static string FirstGuess(string n, float maxW, float charSize)
		{
			float charW = 5f * charSize; // first guess; the real width is measured afterwards
			int max = Mathf.Max(2, Mathf.FloorToInt(maxW / charW));
			if (n.Length > max) n = n.Substring(0, Mathf.Max(1, max - 1)).TrimEnd() + Cut;
			return n;
		}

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

		// ---------- messages: never cut (the user, a83: a message that ends in ... says nothing) ----------

		private const float LineInk = 74f; // line height of the font at size 64

		/// <summary>
		/// A message as it fits into maxW (board units): smaller letters first (from baseCs down to minScale of it), then on more lines,
		/// up to maxLines within maxH (0: any height). cs: the letters' size; fits: false if it is longer than all that (it is whole
		/// all the same, on as many lines as it takes).
		/// </summary>
		private static string FitMessage(TextMesh tm, float baseCs, string text, float maxW, float maxH, float unit, float minScale, int maxLines, out float cs, out int lines, out bool fits)
		{
			cs = baseCs;
			lines = 1;
			fits = true;
			if (string.IsNullOrEmpty(text)) return "";
			List<string> l = null;
			bool broke;
			for (int n = 1; n <= maxLines; n++)
			{
				float top = maxH > 0f ? Mathf.Min(1f, maxH / (n * LineInk * baseCs * unit)) : 1f;
				if (top < minScale - 0.001f && n > 1) break; // no room for so many lines
				for (float s = top; s > minScale - 0.001f; s = s > minScale + 0.001f ? Mathf.Max(minScale, s - 0.05f) : 0f)
				{
					l = WrapLines(tm, text, maxW / (baseCs * s * unit), out broke);
					if (l.Count > n || broke) continue;
					cs = baseCs * s;
					lines = l.Count;
					return string.Join("\n", l.ToArray());
				}
			}
			fits = false;
			cs = baseCs * minScale;
			l = WrapLines(tm, text, maxW / (cs * unit), out broke);
			lines = l.Count;
			return string.Join("\n", l.ToArray());
		}

		/// <summary>Broken at spaces, between Japanese letters anywhere (no closing mark starts a line). broke: a word alone was too long and was broken.</summary>
		private static List<string> WrapLines(TextMesh tm, string text, float maxInk, out bool broke)
		{
			broke = false;
			List<string> l = new List<string>();
			foreach (string part in text.Split('\n'))
			{
				string cur = "", gap = "";
				int i = 0;
				while (i < part.Length)
				{
					if (part[i] == ' ') { gap += ' '; i++; continue; }
					int j = i + 1;
					if (IsWide(part[i]))
					{
						if ("（「『".IndexOf(part[i]) >= 0 && j < part.Length) j++;
					}
					else while (j < part.Length && part[j] != ' ' && !IsWide(part[j])) j++;
					while (j < part.Length && "、。，．）」』！？ー…・：".IndexOf(part[j]) >= 0) j++;
					string word = part.Substring(i, j - i);
					i = j;
					if (cur.Length > 0 && Ink(tm, cur + gap + word) > maxInk)
					{
						l.Add(cur);
						cur = "";
					}
					if (cur.Length > 0) cur += gap;
					gap = "";
					while (cur.Length == 0 && word.Length > 1 && Ink(tm, word) > maxInk)
					{
						broke = true;
						int k = word.Length - 1;
						while (k > 1 && Ink(tm, word.Substring(0, k)) > maxInk) k--;
						l.Add(word.Substring(0, k));
						word = word.Substring(k);
					}
					cur += word;
				}
				l.Add(cur);
			}
			return l;
		}

		private static bool IsWide(char c) { return c >= '\u2E80'; }

		private static float Ink(TextMesh tm, string s)
		{
			float w = InkWidth(tm, s);
			return w >= 0f ? w : s.Length * 50f;
		}

		/// <summary>A name in its place: a little smaller if that makes it fit (from baseCs down to minScale of it), else cut.</summary>
		private static string FitName(TextMesh tm, float baseCs, string full, float maxW, float unit, float minScale)
		{
			float w = InkWidth(tm, full) * baseCs * unit, s = w > maxW && w > 0f ? Mathf.Clamp(maxW / w * 0.995f, minScale, 1f) : 1f;
			if (Mathf.Abs(tm.characterSize - baseCs * s) > 1e-7f) tm.characterSize = baseCs * s;
			return FitTextToWidth(tm, full, maxW, unit);
		}

		private static float LineWidth(TextMesh tm, string text, float unit)
		{
			if (tm == null || string.IsNullOrEmpty(text)) return 0f;
			float w = InkWidth(tm, text);
			return w >= 0f ? w * tm.characterSize * unit : text.Length * 5f * tm.characterSize;
		}
	}
}
