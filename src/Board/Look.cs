using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The look of the stash board (since 1.4.0-a45) and the bags' panels (a51): what you look at is the item, so the empty places are quiet. Brightness, from the
	/// top: items, the pointed card, texts, cards, empty cells.
	///
	/// Colors: the game draws in linear color, and Unity converts a material's color but not a mesh's vertex colors. Cards, cell
	/// frames, texts (TextMesh) and glares are vertex colors, so up to a44 they came out much brighter and grayer than written (a glare of
	/// 3.5 % white as 80 of 255 at its top). Shine and Seen take the color as it should look on the screen.
	/// </summary>
	public partial class Board
	{
		// ---------- vertex colors as they should look ----------

		// What the game's camera makes of an unlit color: worked out from a video of a44. With it the colors as drawn come within
		// about 8 of 255 of those measured (cards, glare, cell lines). Not read from the game.
		private const float SceneGain = 1.75f;

		private static bool LinearColors { get { return QualitySettings.activeColorSpace == ColorSpace.Linear; } }

		/// <summary>A vertex color that looks like c (as a paint program shows it) on the screen.</summary>
		private static Color Seen(Color c)
		{
			if (!LinearColors) return c;
			Color l = c.linear;
			return new Color(Mathf.Clamp01(l.r / SceneGain), Mathf.Clamp01(l.g / SceneGain), Mathf.Clamp01(l.b / SceneGain), c.a);
		}

		/// <summary>
		/// A faint layer (opacity alpha) that looks as bright as "bright" (0 ~ 1) over black, in hue's color, its saturation times
		/// sat. Faint on purpose: items reach behind the cards, and a solid card would cut them off.
		/// </summary>
		private static Color Shine(Color hue, float bright, float sat, float alpha)
		{
			float h, s, v;
			Color.RGBToHSV(hue, out h, out s, out v);
			Color c = Color.HSVToRGB(h, Mathf.Clamp01(s * sat), v);
			bool lin = LinearColors;
			if (lin) c = c.linear;
			float want = lin ? Mathf.GammaToLinearSpace(bright) / SceneGain : bright;
			float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
			float k = want / Mathf.Max(1e-4f, lum * alpha);
			k = Mathf.Min(k, 1f / Mathf.Max(1e-4f, Mathf.Max(c.r, Mathf.Max(c.g, c.b))));
			return new Color(c.r * k, c.g * k, c.b * k, alpha);
		}

		// ---------- cells and cards ----------

		// brightness on the screen, 0 ~ 1 (x 255)
		private const float BagCellBright = 0.52f; // a bag's, on its lighter background
		private const float CellBright = 0.41f, CardTopBright = 0.15f, CardBottomBright = 0.12f, SpotBright = 0.13f, CardLineBright = 0.45f;
		private const float UnderCellBright = 0.22f, MissingBright = 0.11f, HoverBright = 0.25f; // pointed: up to a46 0.42, a white panel its texts vanished on
		// a45's cards were one flat strong blue or brown (saturation x 1.35): big fields of it looked cheap (the user). Since a46 the
		// color only tints them, the line carries it, and a soft light behind the item gives depth.
		private const float CardSat = 0.5f;

		private Color NewCellLine { get { return Shine(_pal.CellLine, IsBagBoard ? BagCellBright : CellBright, IsBagBoard ? 0.15f : 1f, 0.45f); } }

		/// <summary>The small squares under an item: which cells it takes.</summary>
		private Color UnderCellLine { get { return Shine(_pal.CellLine, UnderCellBright, 1f, 0.15f); } }

		/// <summary>A card's colors: dark, with only a tint of the palette's; its line shows the kind.</summary>
		/// <param name="empty">not loaded, its mod is missing: dark, so that it does not outshine the items (it says so, RefreshMissingNote)</param>
		/// <param name="strong">the full color (could not load, mod missing)</param>
		private void NewCardColors(Palette.Card card, bool strong, bool empty, out Color tl, out Color br, out Color line)
		{
			float sat = strong ? 1f : CardSat;
			tl = Shine(card.Top, empty ? MissingBright : CardTopBright, sat, 0.10f);
			br = Shine(card.Bottom, empty ? MissingBright : CardBottomBright, sat, 0.10f);
			line = Shine(card.Line, CardLineBright, 1f, 0.45f);
		}

		/// <summary>
		/// The card of an item that could not be given the cells it needs now (Displayed.NeedW): pink and brighter than the others,
		/// as the item, too big for it, hides most of it.
		/// </summary>
		private void MisfitColors(out Color tl, out Color br, out Color line)
		{
			tl = Shine(_pal.Misfit.Top, MisfitBright, 1f, 0.16f);
			br = Shine(_pal.Misfit.Bottom, MisfitBright * 0.8f, 1f, 0.16f);
			line = Shine(_pal.Misfit.Line, 0.62f, 1f, 0.75f);
		}

		private const float MisfitBright = 0.26f;
		private static readonly Color MisfitTextColor = new Color(1f, 0.62f, 0.86f, 1f);

		/// <summary>A soft light in the middle of a card (w x h), behind its item: a dark gun stands out, and the card is not flat.</summary>
		private static void AddCardLight(List<Vector3> v, List<Color> c, List<int> t, float w, float h, Color hue)
		{
			const int Rings = 5, Segs = 28;
			Color light = Shine(hue, SpotBright, CardSat, 0.06f);
			int first = v.Count;
			v.Add(Vector3.zero);
			c.Add(light);
			for (int r = 1; r <= Rings; r++)
			{
				float k = r / (float)Rings, f = (1f - k * k) * (1f - k * k);
				for (int i = 0; i < Segs; i++)
				{
					float a = -i * Mathf.PI * 2f / Segs; // clockwise as seen by the player, as the other shapes
					v.Add(new Vector3(Mathf.Cos(a) * w * 0.5f * k, Mathf.Sin(a) * h * 0.5f * k, 0f));
					c.Add(new Color(light.r, light.g, light.b, light.a * f));
				}
			}
			for (int i = 0; i < Segs; i++)
			{
				int j = (i + 1) % Segs;
				t.Add(first); t.Add(first + 1 + i); t.Add(first + 1 + j);
				for (int r = 1; r < Rings; r++)
				{
					int a = first + 1 + (r - 1) * Segs, b = a + Segs;
					t.Add(a + i); t.Add(b + i); t.Add(b + j);
					t.Add(a + i); t.Add(b + j); t.Add(a + j);
				}
			}
		}

		// ---------- flat buttons ----------

		/// <summary>A thin accent bar on a button, shown instead of the orange body while it is lit: under a tab, left of a row.</summary>
		private void AddLitBar(BoardButton b, bool left)
		{
			if (b.Renderer == null) return;
			float w = Mathf.Max(1e-5f, b.Size.x), h = Mathf.Max(1e-5f, b.Size.y);
			float th = Mathf.Min(0.005f * _ui, h * 0.14f); // thinner on small rows: a bag's speedloader panel had it over the names (the user, a83)
			bool top = b.Layer > 0; // a list's or a window's: drawn over it
			if (_matAccent == null) _matAccent = MakeMat(_pal.Accent, QTextShadow);
			if (_matDlgAccent == null) _matDlgAccent = MakeMat(_pal.Accent, QDialogText);
			if (_matButtonOn == null) _matButtonOn = MakeMat(Tint(Color.Lerp(_pal.Button, Color.white, 0.10f)), QButton);
			GameObject q = MakeQuad("LitBar", Vector3.zero, Vector2.one, top ? _matDlgAccent : _matAccent);
			q.transform.SetParent(b.Renderer.transform, false);
			q.transform.localPosition = left ? new Vector3(-0.5f + th / w / 2f, 0f, -0.001f) : new Vector3(0f, -0.5f + th / h / 2f, -0.001f);
			q.transform.localScale = left ? new Vector3(th / w, 1f, 1f) : new Vector3(1f, th / h, 1f);
			q.SetActive(false);
			b.LitBar = q;
			if (!top) b.LitMat = _matButtonOn;
		}

		private Material _matAccent, _matDlgAccent, _matButtonOn;

		// ---------- windows and lists ----------

		// Their vertex colors as they should look (up to a46 the nearly black written here came out a light gray haze)
		// A window has the board's housing's and frames' color, all over (a47's was nearly black, a48's a tone the board has nowhere,
		// a49's had a black middle: too dark, or standing out, the user). What can be pressed is a clearly different tone (WinButtons).
		// The housing is lit, a window is not: a little lighter than the palette's, as the housing comes out in the game.
		private Color WinBody { get { return AsLit(_pal.Tray); } }
		private Color WinRim { get { return AsLit(_pal.Frame); } }
		private Color WinInset { get { return AsLit(Color.Lerp(_pal.Tray, Color.black, 0.10f)); } } // where the settings are: hardly darker

		/// <summary>The buttons of windows, lists and the board's set selector: all lie on the housing's color, and are lighter than it (the user's choice, a50; the other was dark ones).</summary>
		private void WinButtons()
		{
			Color btn = Color.Lerp(_pal.Button, Color.white, 0.15f);
			Color lit = Color.Lerp(_pal.Button, Color.white, 0.25f);
			Color hover = Color.Lerp(_pal.Button, _pal.Accent, 0.45f);
			Color off = btn;
			off.a = 0.30f;
			_matDlgButton.color = _matSelect.color = Tint(btn);
			_matDlgButtonLit.color = Tint(lit);
			_matDlgButtonHover.color = Tint(hover);
			_matDlgButtonOff.color = off;
		}

		private Material _matSelect; // the set selector on the board

		/// <summary>
		/// The set on the board, where OPTIONS chooses a set: its name is green, the button as the others (the user, a53: no other
		/// body). As bright as the white names: a50's darker green was hard to read on the light buttons.
		/// </summary>
		private static void MarkShownSet(BoardButton b)
		{
			if (b.Label != null) b.Label.color = ShownSetColor;
		}

		private static Color ShownSetColor { get { return Seen(new Color(0.65f, 1f, 0.62f, 1f)); } }

		private static Color AsLit(Color solid)
		{
			Color c = Color.Lerp(solid, Color.white, 0.05f);
			c.a = 1f;
			return Seen(c);
		}
		private static Color WinLine { get { return Seen(new Color(0.42f, 0.43f, 0.37f, 1f)); } } // between groups of settings
		// name plates and the help texts lie over cards and windows: darker than both
		private static Color PlateTop { get { return Seen(new Color(0.125f, 0.130f, 0.115f, 0.985f)); } }
		private static Color PlateBottom { get { return Seen(new Color(0.090f, 0.094f, 0.082f, 0.985f)); } }
		private static Color WinQuiet { get { return Seen(new Color(0.76f, 0.77f, 0.71f, 1f)); } } // notes, counts

		// ---------- the cards' texts ----------

		/// <summary>Name, caliber and count: the same clear white (the user, a46; in a46 the caliber was bigger and the others dim).</summary>
		private static Color CardText { get { return Seen(new Color(0.94f, 0.94f, 0.90f, 1f)); } }

		/// <summary>
		/// A caliber as it fits: "7.62x51mm Nato", else "7.62x51mm", else "7.62x51" (its numbers never cut while they fit).
		/// Others (".308 Winchester") are cut at the end as other texts.
		/// </summary>
		private static string FitCaliber(TextMesh tm, string full, float maxW, float unit)
		{
			string shown = FitTextToWidth(tm, full, maxW, unit);
			if (shown == full) return full;
			int x = full.IndexOf('x'), mm = full.IndexOf("mm", StringComparison.Ordinal);
			if (x <= 0 || mm <= x) return shown;
			int end = full.IndexOf(' ', mm);
			string tail = end < 0 ? full.Substring(mm + 2) : full.Substring(mm + 2, end - mm - 2); // the R of 7.62x54mmR
			if (tail.Length > 2) tail = "";
			string head = full.Substring(0, mm), word = head + "mm" + tail;
			if (FitTextToWidth(tm, word, maxW, unit) == word) return word;
			return FitTextToWidth(tm, head + tail, maxW, unit);
		}

		/// <summary>"Mod missing" in the middle of a card whose item is not loaded for that reason.</summary>
		private void RefreshMissingNote(Slot s, StashEntry e)
		{
			bool want = _modMissing.Contains(e.Id);
			SlotText note = null;
			foreach (SlotText st in s.Texts) if (st.Name == "SlotNote") note = st;
			if (want == (note != null)) return;
			if (!want)
			{
				if (note.Go != null) Destroy(note.Go);
				s.Texts.Remove(note);
				return;
			}
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			note = MakeSlotText("SlotNote", new Vector3(c.x, c.y, s.TextZ), LabelCharSize * _gu, TextAnchor.MiddleCenter,
				e.W > 1 ? L("Mod missing", "mod がありません") : L("Mod\nmissing", "mod が\nありません"), s.W - s.Pad * 1.5f, Seen(new Color(0.71f, 0.65f, 0.36f, 1f)), true);
			note.Main.alignment = TextAlignment.Center;
			if (note.Shadow != null) note.Shadow.alignment = TextAlignment.Center;
			s.Texts.Add(note);
		}

		// a note on every card of this board, in red over its middle (the AMMO slot: what is wrong with what is in it, AmmoPanel.cs;
		// the user, a61: on the card, not on the name plate as in a60)
		private string _cardNote = "";

		private void SetCardNote(string note)
		{
			note = note ?? "";
			if (note == _cardNote) return;
			_cardNote = note;
			foreach (StashEntry e in Page.Entries)
			{
				Slot s;
				if (e != null && _slots.TryGetValue(e.Id, out s)) RefreshCardNote(s, e);
			}
		}

		private void RefreshCardNote(Slot s, StashEntry e)
		{
			SlotText note = null;
			foreach (SlotText st in s.Texts) if (st.Name == "SlotWarn") note = st;
			if (note != null && note.Full == _cardNote) return;
			if (note != null)
			{
				if (note.Go != null) Destroy(note.Go);
				s.Texts.Remove(note);
			}
			if (_cardNote.Length == 0) return;
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			note = MakeSlotText("SlotWarn", new Vector3(c.x, c.y, s.TextZ), LabelCharSize * _gu, TextAnchor.MiddleCenter, _cardNote, s.W - s.Pad * 1.5f, Seen(new Color(1f, 0.42f, 0.36f, 1f)), true);
			note.Main.alignment = TextAlignment.Center;
			if (note.Shadow != null) note.Shadow.alignment = TextAlignment.Center;
			s.Texts.Add(note);
		}
	}
}
