using System;
using System.Collections.Generic;

namespace StashBoard
{
	/// <summary>A rectangle of cells: X, Y = its top-left cell (0, 0 = the grid's top left), W x H cells.</summary>
	[Serializable]
	public class CellRect
	{
		public int X, Y, W, H;

		public CellRect() { }

		public CellRect(int x, int y, int w, int h)
		{
			X = x;
			Y = y;
			W = w;
			H = h;
		}
	}

	/// <summary>
	/// Where items may lie on a page: its grid (Cols x Rows), and for a bag (1.4.0, see Bags.cs) its compartments (Sections): an
	/// item lies inside one compartment, never across a divider, and cells outside every compartment are not used. Without
	/// sections the whole grid is one compartment, as on a set's pages and the AMMO tab's slot.
	/// Every "is this place free" check goes through IsFree: the board's grid (Grid.cs) and the AMMO tab putting rounds into a
	/// set's pages (AmmoStore.cs). Until 1.3.2-a11 they had a check each.
	/// </summary>
	public sealed class PageLayout
	{
		public readonly int Cols, Rows;
		public readonly List<CellRect> Sections; // null or empty: the whole grid

		public PageLayout(int cols, int rows, List<CellRect> sections = null)
		{
			Cols = cols;
			Rows = rows;
			Sections = sections;
		}

		/// <summary>A w x h place at x, y lies on the grid, inside one compartment.</summary>
		public bool Inside(int x, int y, int w, int h)
		{
			if (x < 0 || y < 0 || x + w > Cols || y + h > Rows) return false;
			if (Sections == null || Sections.Count == 0) return true;
			foreach (CellRect s in Sections)
				if (s != null && x >= s.X && y >= s.Y && x + w <= s.X + s.W && y + h <= s.Y + s.H) return true;
			return false;
		}

		/// <summary>The compartment the cell is in (its index in Sections); -1: in none, or the page has none.</summary>
		public int SectionOf(int x, int y)
		{
			if (Sections == null) return -1;
			for (int i = 0; i < Sections.Count; i++)
			{
				CellRect s = Sections[i];
				if (s != null && x >= s.X && y >= s.Y && x < s.X + s.W && y < s.Y + s.H) return i;
			}
			return -1;
		}

		/// <summary>A cell items can use (in a compartment).</summary>
		public bool Usable(int x, int y)
		{
			return Inside(x, y, 1, 1);
		}

		/// <summary>The place lies inside (see Inside) and on none of the page's items; except: one not counted (being moved).</summary>
		public bool IsFree(StashPage page, int x, int y, int w, int h, StashEntry except = null)
		{
			if (!Inside(x, y, w, h)) return false;
			if (page == null || page.Entries == null) return true;
			foreach (StashEntry e in page.Entries)
				if (e != null && e != except && Overlap(x, y, w, h, e.X, e.Y, e.W, e.H)) return false;
			return true;
		}

		/// <summary>Two places share a cell.</summary>
		public static bool Overlap(int x0, int y0, int w0, int h0, int x1, int y1, int w1, int h1)
		{
			return x0 < x1 + w1 && x1 < x0 + w0 && y0 < y1 + h1 && y1 < y0 + h0;
		}
	}
}
