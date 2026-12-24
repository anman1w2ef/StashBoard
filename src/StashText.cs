using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The stash as text for stash.json, made page by page: a page that did not change since the last save keeps the text it
	/// had, only the others are made again. The result is the same text as JsonUtility.ToJson(Data, false) (the pages are the
	/// last thing in a set, and the sets are an empty list in the shell they are put into).
	/// Nothing has to say which page changed: every field of every item is compared with a copy from when the page's text was
	/// made. Most of the data is text, and unchanged text is the same string object, so this takes well under a millisecond.
	/// A field added to StashEntry / PartState / StashPage (but not a [NonSerialized] one: it is not in the file; until 1.4.0-a106
	/// those counted too, and a104 / a105 made the whole stash into text at every save) must be added to Same() and to the lists below; until it is,
	/// Problem says so and the whole stash is made into text each time, as before 1.3.0 (slower, never wrong).
	/// Main thread only. The byte arrays are never changed once made, so the writing thread can use them.
	/// </summary>
	internal sealed class StashText
	{
		private sealed class PageText
		{
			public byte[] Bytes;
			public List<StashEntry> Copy; // the page's items when Bytes was made
			public int Round;             // the last Make() it was part of
		}

		private const string EntryFields = "Id X Y W H LocalRot ItemID DisplayName VaultJson Caliber Capacity LongCm ShortCm SizeRev ItemKB Proxies Parts";
		private const string PartFields = "Path Type Index Values";
		private const string PageFields = "Entries";
		private const string NoSets = "\"Groups\":[]";
		private const string NoPages = "\"Pages\":[]}";

		private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
		private static readonly byte[] Comma = { (byte)',' };

		private readonly Dictionary<StashPage, PageText> _pages = new Dictionary<StashPage, PageText>();
		private int _round;

		/// <summary>Why pages are not kept as text (a data field this class does not know); null = all right.</summary>
		public readonly string Problem;

		/// <summary>Last Make(): pages made into text again, and pages in all.</summary>
		public int Made { get; private set; }
		public int Total { get; private set; }

		public StashText()
		{
			Problem = Unknown(typeof(StashEntry), EntryFields) ?? Unknown(typeof(PartState), PartFields) ?? Unknown(typeof(StashPage), PageFields);
		}

		private static string Unknown(Type t, string known)
		{
			List<string> k = new List<string>(known.Split(' '));
			foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
				if (!f.IsNotSerialized && !k.Remove(f.Name)) return t.Name + "." + f.Name + " is not compared";
			return k.Count > 0 ? t.Name + "." + k[0] + " is gone" : null;
		}

		/// <summary>The whole stash as UTF-8 text, in pieces; null if it cannot be made page by page.</summary>
		public List<byte[]> Make(StashData d)
		{
			Made = 0;
			Total = 0;
			if (Problem != null || d == null || d.Groups == null) return null;
			_round++;
			string shell = JsonUtility.ToJson(d.WithoutSets(), false);
			int at = shell.IndexOf(NoSets, StringComparison.Ordinal);
			if (at < 0) return null;
			at += NoSets.Length - 1; // before the ]
			List<byte[]> pieces = new List<byte[]>();
			StringBuilder sb = new StringBuilder(1024);
			sb.Append(shell, 0, at);
			for (int gi = 0; gi < d.Groups.Count; gi++)
			{
				StashGroup g = d.Groups[gi];
				if (g == null || g.Pages == null) return null;
				string gs = JsonUtility.ToJson(g.WithoutPages(), false);
				if (!gs.EndsWith(NoPages, StringComparison.Ordinal)) return null;
				if (gi > 0) sb.Append(',');
				sb.Append(gs, 0, gs.Length - 2); // before the ]}
				for (int pi = 0; pi < g.Pages.Count; pi++)
				{
					if (g.Pages[pi] == null) return null;
					byte[] page = TextOf(g.Pages[pi]);
					if (sb.Length > 0)
					{
						pieces.Add(Utf8.GetBytes(sb.ToString()));
						sb.Length = 0;
					}
					else pieces.Add(Comma);
					pieces.Add(page);
				}
				sb.Append("]}");
			}
			sb.Append(shell, at, shell.Length - at);
			pieces.Add(Utf8.GetBytes(sb.ToString()));
			if (_pages.Count > Total) DropGone();
			return pieces;
		}

		private byte[] TextOf(StashPage p)
		{
			Total++;
			PageText t;
			if (!_pages.TryGetValue(p, out t))
			{
				t = new PageText();
				_pages[p] = t;
			}
			t.Round = _round;
			if (t.Bytes != null && SamePage(t.Copy, p.Entries)) return t.Bytes;
			Made++;
			byte[] b = Utf8.GetBytes(JsonUtility.ToJson(p, false));
			List<StashEntry> copy = new List<StashEntry>(p.Entries != null ? p.Entries.Count : 0);
			if (p.Entries != null) foreach (StashEntry e in p.Entries) copy.Add(e != null ? e.Copy() : null);
			t.Copy = copy;
			t.Bytes = b;
			return b;
		}

		/// <summary>Pages that are not in the stash any more.</summary>
		private void DropGone()
		{
			List<StashPage> gone = new List<StashPage>();
			foreach (KeyValuePair<StashPage, PageText> kv in _pages) if (kv.Value.Round != _round) gone.Add(kv.Key);
			foreach (StashPage p in gone) _pages.Remove(p);
		}

		/// <summary>Every page is made into text again next time.</summary>
		public void Forget()
		{
			_pages.Clear();
		}

		/// <summary>Where the pieces and the whole text part (bytes from the start); -1 = the same.</summary>
		public static int Difference(List<byte[]> pieces, byte[] whole)
		{
			int at = 0;
			foreach (byte[] b in pieces)
				for (int i = 0; i < b.Length; i++, at++)
					if (at >= whole.Length || whole[at] != b[i]) return at;
			return at == whole.Length ? -1 : at;
		}

		public static int Length(List<byte[]> pieces)
		{
			int n = 0;
			foreach (byte[] b in pieces) n += b.Length;
			return n;
		}

		public static byte[] Bytes(string text)
		{
			return Utf8.GetBytes(text);
		}

		// ---------- is it as it was? (any doubt: no) ----------

		private static bool SamePage(List<StashEntry> was, List<StashEntry> now)
		{
			if (was == null || now == null || was.Count != now.Count) return false;
			for (int i = 0; i < now.Count; i++) if (!Same(was[i], now[i])) return false;
			return true;
		}

		private static bool Same(StashEntry a, StashEntry b)
		{
			if (a == null || b == null) return false;
			return a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H
				&& a.Capacity == b.Capacity && a.SizeRev == b.SizeRev && a.ItemKB == b.ItemKB
				&& Same(a.LongCm, b.LongCm) && Same(a.ShortCm, b.ShortCm)
				&& Same(a.LocalRot.x, b.LocalRot.x) && Same(a.LocalRot.y, b.LocalRot.y) && Same(a.LocalRot.z, b.LocalRot.z) && Same(a.LocalRot.w, b.LocalRot.w)
				&& Same(a.VaultJson, b.VaultJson) && Same(a.Id, b.Id) && Same(a.ItemID, b.ItemID) && Same(a.DisplayName, b.DisplayName) && Same(a.Caliber, b.Caliber)
				&& Same(a.Proxies, b.Proxies) && Same(a.Parts, b.Parts);
		}

		private static bool Same(List<PartState> a, List<PartState> b)
		{
			if (a == null || b == null) return a == null && b == null;
			if (a.Count != b.Count) return false;
			for (int i = 0; i < a.Count; i++)
			{
				PartState p = a[i], q = b[i];
				if (p == null || q == null || p.Index != q.Index || !Same(p.Path, q.Path) || !Same(p.Type, q.Type) || !Same(p.Values, q.Values)) return false;
			}
			return true;
		}

		private static bool Same(List<string> a, List<string> b)
		{
			if (a == null || b == null) return a == null && b == null;
			if (a.Count != b.Count) return false;
			for (int i = 0; i < a.Count; i++) if (!Same(a[i], b[i])) return false;
			return true;
		}

		private static bool Same(string a, string b)
		{
			return (object)a == (object)b || string.Equals(a, b, StringComparison.Ordinal);
		}

		private static bool Same(float a, float b)
		{
			return a == b && (a != 0f || 1f / a == 1f / b); // 0 and -0 are written differently
		}
	}
}
