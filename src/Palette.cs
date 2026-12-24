using UnityEngine;

namespace StashBoard
{
	/// <summary>Color sets for the board. Chosen with the "Palette" setting.</summary>
	public class Palette
	{
		public struct Card
		{
			public Color Top, Bottom, Line;
			public Card(Color top, Color bottom, Color line) { Top = top; Bottom = bottom; Line = line; }
		}

		public string Name;
		public Color Tray, Frame, Screen;   // solid parts
		public Color CellLine;              // empty cell frames
		public Card Firearm, Ammo, Attachment, Melee, Other;
		public Card Loading, Error, Missing, Misfit; // Misfit: its size changed and there was no room for it (1.4.0-a73)
		public Color WindowTop, WindowBottom, WindowLine;
		public Color Accent;                // hover / selected, screen corner marks
		public Color Button;                // button body
		public Color Muted;                 // secondary text
		public Color Bolt;                  // screws on the housing

		public Card ForCategory(int cat)
		{
			switch (cat)
			{
				case (int)FistVR.FVRObject.ObjectCategory.Firearm: return Firearm;
				case (int)FistVR.FVRObject.ObjectCategory.Magazine:
				case (int)FistVR.FVRObject.ObjectCategory.Clip:
				case (int)FistVR.FVRObject.ObjectCategory.SpeedLoader:
				case (int)FistVR.FVRObject.ObjectCategory.Cartridge:
				case (int)FistVR.FVRObject.ObjectCategory.CartridgeBox: return Ammo;
				case (int)FistVR.FVRObject.ObjectCategory.Attachment: return Attachment;
				case (int)FistVR.FVRObject.ObjectCategory.MeleeWeapon:
				case (int)FistVR.FVRObject.ObjectCategory.Thrown:
				case (int)FistVR.FVRObject.ObjectCategory.Explosive: return Melee;
				default: return Other;
			}
		}

		private static Color Hex(string hex, float a)
		{
			Color c;
			if (!ColorUtility.TryParseHtmlString(hex, out c)) c = Color.gray;
			c.a = a;
			return c;
		}

		private static Card C(string top, string bottom, string line)
		{
			return new Card(Hex(top, 0.72f), Hex(bottom, 0.72f), Hex(line, 0.85f));
		}

		private static void Common(Palette p)
		{
			p.Loading = C("#4A4C50", "#2E3033", "#8A8D92");
			p.Error = C("#7A3E22", "#4A2414", "#C98A63");
			p.Missing = C("#7A6424", "#4A3C14", "#D1B56A");
			p.Misfit = C("#8A2A6A", "#551A42", "#E070B8"); // pink: no palette has it, and not the red of TRASH MODE
			p.WindowTop = Hex("#14181E", 0.95f);
			p.WindowBottom = Hex("#0C0F13", 0.95f);
		}

		public static Palette Get(string name)
		{
			Palette p = new Palette();
			string n = (name ?? "").Trim().ToLowerInvariant();
			Common(p);
			switch (n)
			{
				case "gunmetal":
					// Almost monochrome; only firearms carry a cold blue
					p.Name = "Gunmetal";
					p.Tray = Hex("#3A3C40", 1f); p.Frame = Hex("#56595E", 1f); p.Screen = Hex("#08090A", 1f);
					p.CellLine = Hex("#6E7278", 0.45f);
					p.Firearm = C("#34495E", "#212E3B", "#8FA6BD");
					p.Ammo = C("#4B4B4E", "#2D2D30", "#A3A3A8");
					p.Attachment = C("#3E4246", "#26292C", "#9AA0A6");
					p.Melee = C("#4A3F41", "#2C2527", "#A8999C");
					p.Other = C("#3A3B3E", "#232426", "#8E9095");
					p.Accent = Hex("#3FA7C9", 1f); p.Button = Hex("#2A2C30", 1f); p.Muted = Hex("#8E949C", 1f); p.Bolt = Hex("#6E7278", 1f);
					break;
				case "field":
					// Military: navy guns, coyote ammo, olive drab attachments
					p.Name = "Field";
					p.Tray = Hex("#3F4135", 1f); p.Frame = Hex("#5A5C4C", 1f); p.Screen = Hex("#0B0C08", 1f);
					p.CellLine = Hex("#7A7C6C", 0.45f);
					p.Firearm = C("#2B3A55", "#1A2436", "#7F95B8");
					p.Ammo = C("#6B5B45", "#43392B", "#C2AD8C");
					p.Attachment = C("#4B5320", "#2F3414", "#A3AD72");
					p.Melee = C("#5E3A30", "#3A241E", "#B88C7E");
					p.Other = C("#4A4A42", "#2E2E28", "#9C9C8E");
					p.Accent = Hex("#D08C2C", 1f); p.Button = Hex("#2E3027", 1f); p.Muted = Hex("#9A9C88", 1f); p.Bolt = Hex("#6F7160", 1f);
					break;
				case "midnight":
					// Deep navy, jewel tones kept dark
					p.Name = "Midnight";
					p.Tray = Hex("#262B36", 1f); p.Frame = Hex("#3B4252", 1f); p.Screen = Hex("#05070D", 1f);
					p.CellLine = Hex("#5C6478", 0.45f);
					p.Firearm = C("#27467A", "#162847", "#8AA8DC");
					p.Ammo = C("#4A3555", "#2E2136", "#B59AC4");
					p.Attachment = C("#24505A", "#163339", "#86BAC4");
					p.Melee = C("#5A2A38", "#371923", "#C4899A");
					p.Other = C("#353A48", "#20242D", "#8F97AA");
					p.Accent = Hex("#5B8EF0", 1f); p.Button = Hex("#1F2433", 1f); p.Muted = Hex("#8A93AA", 1f); p.Bolt = Hex("#566078", 1f);
					break;
				default:
					// Slate: graphite tray, steel-blue guns, muted brass / sage / oxblood
					p.Name = "Slate";
					p.Tray = Hex("#4D4F53", 1f); p.Frame = Hex("#6B6E73", 1f); p.Screen = Hex("#070809", 1f);
					p.CellLine = Hex("#8C9097", 0.42f);
					p.Firearm = C("#2F4C6E", "#1C2E44", "#8DADCF");
					p.Ammo = C("#5C5038", "#3A3224", "#C7B48A");
					p.Attachment = C("#3F5247", "#28352E", "#9DBDA8");
					p.Melee = C("#5A3434", "#3A2222", "#C99494");
					p.Other = C("#3B3E44", "#26282C", "#A9ADB4");
					p.Accent = Hex("#E07A2E", 1f); p.Button = Hex("#2B2D31", 1f); p.Muted = Hex("#959AA2", 1f); p.Bolt = Hex("#80848B", 1f);
					break;
			}
			p.WindowLine = p.Firearm.Line;
			return p;
		}
	}
}
