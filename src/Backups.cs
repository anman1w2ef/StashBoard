using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace StashBoard
{
	/// <summary>
	/// Copies of the stash files (stash.json, deleted.json, ammo.json, bags.json, sizes.json) in StashBoard\backups\, made when the game
	/// starts, before anything is saved. None is made if the files are the same as in the newest copy.
	/// Kept: the 5 newest, and the newest of each of the 7 newest days; older ones are deleted (only folders named like ours).
	///
	/// Older version: the stash is shared by every mod profile, and a profile can have an older StashBoard. JsonUtility drops
	/// the fields it does not know when it saves, so an older version would lose what newer ones added. Since 1.3.2 each file
	/// says which version saved it (SavedBy). If one was saved by a newer version than this one, the copy is made in a folder
	/// of its own ("..._from-1.5.0", the 3 newest of those are kept), and the log and the board say so.
	/// Versions before 1.3.2 do not write SavedBy (they drop it when they save): such a file counts as older.
	/// </summary>
	internal static class Backups
	{
		public static readonly string[] Files = { "stash.json", "deleted.json", "ammo.json", "bags.json", "sizes.json" };
		private static readonly string[] Versioned = { "stash.json", "deleted.json", "ammo.json", "bags.json" };
		private const int KeepLast = 5, KeepDays = 7, KeepNewer = 3;
		private const string NewerMark = "_from-";
		private static readonly Regex FolderName = new Regex(@"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(_from-[0-9A-Za-z.\-]+)?$");
		private static readonly Regex SavedByField = new Regex("\"SavedBy\"\\s*:\\s*\"([^\"]*)\"");

		/// <summary>The newest StashBoard that saved one of the files, when it is newer than this one; else null.</summary>
		public static string NewerVersion { get; private set; }

		/// <summary>The folder with the copy made this time (or the newest one, if nothing changed); null if none.</summary>
		public static string LastFolder { get; private set; }

		public static void AtStart(string dir)
		{
			try
			{
				string mine = StashBoardPlugin.VersionLabel, newer = null, newerFile = null;
				foreach (string f in Versioned)
				{
					string by = SavedBy(Path.Combine(dir, f));
					if (CompareVersions(by, mine) > 0 && (newer == null || CompareVersions(by, newer) > 0))
					{
						newer = by;
						newerFile = f;
					}
				}
				NewerVersion = newer;

				List<string> present = new List<string>();
				foreach (string f in Files) if (File.Exists(Path.Combine(dir, f))) present.Add(f);
				if (present.Count == 0) return; // nothing saved yet

				string root = Path.Combine(dir, "backups");
				Directory.CreateDirectory(root);
				List<string> normal = new List<string>(), fromNewer = new List<string>();
				foreach (string d in Directory.GetDirectories(root))
				{
					string name = Path.GetFileName(d);
					if (!FolderName.IsMatch(name)) continue; // not ours: left alone
					if (name.Contains(NewerMark)) fromNewer.Add(name);
					else normal.Add(name);
				}
				normal.Sort(StringComparer.Ordinal);
				normal.Reverse(); // newest first (the names start with the date and time)
				fromNewer.Sort(StringComparer.Ordinal);
				fromNewer.Reverse();

				List<string> kind = newer != null ? fromNewer : normal;
				if (kind.Count > 0 && SameFiles(dir, Path.Combine(root, kind[0])))
				{
					LastFolder = Path.Combine(root, kind[0]);
					StashBoardPlugin.Detail("Backup: the stash files are the same as in backups\\" + kind[0] + "; no new copy.");
				}
				else
				{
					string name = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + (newer != null ? NewerMark + Safe(newer) : "");
					string to = Path.Combine(root, name);
					Directory.CreateDirectory(to);
					long bytes = 0;
					foreach (string f in present)
					{
						try { SaveFile.CopyPatiently(Path.Combine(dir, f), Path.Combine(to, f)); } // another program may have it open for a moment
						catch (Exception ex)
						{
							StashBoardPlugin.Log.LogWarning("Backup: " + f + " could not be copied: " + ex.Message);
							continue; // the others still are
						}
						bytes += new FileInfo(Path.Combine(to, f)).Length;
					}
					LastFolder = to;
					kind.Insert(0, name);
					StashBoardPlugin.Log.LogInfo("Backup: " + string.Join(", ", present.ToArray()) + " copied to " + to + " (" + (bytes / 1024) + " KB).");
				}
				if (newer != null)
					StashBoardPlugin.Log.LogWarning(newerFile + " was last saved by StashBoard " + newer + ", newer than this one (" + mine + "). When this version saves, "
						+ "what only newer versions know is lost. The files as they were are in " + LastFolder + ". Use the same StashBoard version in every profile.");

				Prune(root, normal, fromNewer);
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Backup: could not copy the stash files: " + ex.Message);
			}
		}

		/// <summary>The 5 newest, and the newest of each of the 7 newest days; of the copies from a newer version, the 3 newest.</summary>
		private static void Prune(string root, List<string> normal, List<string> fromNewer)
		{
			HashSet<string> keep = new HashSet<string>();
			List<string> days = new List<string>();
			for (int i = 0; i < normal.Count; i++)
			{
				if (i < KeepLast) keep.Add(normal[i]);
				string day = normal[i].Substring(0, 10);
				if (days.Contains(day) || days.Count >= KeepDays) continue;
				days.Add(day);
				keep.Add(normal[i]); // newest first: the first one of a day is its newest
			}
			for (int i = 0; i < fromNewer.Count && i < KeepNewer; i++) keep.Add(fromNewer[i]);
			List<string> all = new List<string>(normal);
			all.AddRange(fromNewer);
			foreach (string name in all)
			{
				if (keep.Contains(name)) continue;
				try
				{
					Directory.Delete(Path.Combine(root, name), true);
					StashBoardPlugin.Detail("Backup: old copy backups\\" + name + " deleted.");
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogWarning("Backup: could not delete the old copy backups\\" + name + ": " + ex.Message);
				}
			}
		}

		/// <summary>The same files (none more, none less) with the same bytes.</summary>
		private static bool SameFiles(string dir, string backup)
		{
			foreach (string f in Files)
			{
				string a = Path.Combine(dir, f), b = Path.Combine(backup, f);
				bool ea = File.Exists(a), eb = File.Exists(b);
				if (ea != eb) return false;
				if (!ea) continue;
				if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
				byte[] x, y;
				try
				{
					x = File.ReadAllBytes(a);
					y = File.ReadAllBytes(b);
				}
				catch (Exception) { return false; } // held by another program: the copy waits for it
				if (x.Length != y.Length) return false;
				for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
			}
			return true;
		}

		/// <summary>"SavedBy" near the start of the file; null if it has none (saved before 1.3.2) or cannot be read.</summary>
		private static string SavedBy(string path)
		{
			try
			{
				if (!File.Exists(path)) return null;
				byte[] b = new byte[1024];
				int n;
				using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) n = fs.Read(b, 0, b.Length);
				Match m = SavedByField.Match(Encoding.UTF8.GetString(b, 0, n));
				return m.Success ? m.Groups[1].Value : null;
			}
			catch (Exception)
			{
				return null;
			}
		}

		private static string Safe(string version)
		{
			StringBuilder sb = new StringBuilder();
			foreach (char c in version) sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '-');
			return sb.ToString();
		}

		/// <summary>
		/// Order of version labels: 1.3.2-a1 &lt; 1.3.2-a2 &lt; 1.3.2-b1 &lt; 1.3.2 &lt; 1.3.3 &lt; 1.10.0. Null or empty (a file
		/// saved before 1.3.2) comes before any.
		/// </summary>
		internal static int CompareVersions(string a, string b)
		{
			long[] x = Key(a), y = Key(b);
			for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
			return 0;
		}

		// major, minor, patch, stage (0 = a, 1 = b, 2 = another test letter, 3 = release), test number
		private static long[] Key(string v)
		{
			long[] k = new long[5];
			if (string.IsNullOrEmpty(v))
			{
				k[0] = -1;
				return k;
			}
			int dash = v.IndexOf('-');
			string[] n = (dash < 0 ? v : v.Substring(0, dash)).Split('.');
			for (int i = 0; i < 3 && i < n.Length; i++)
			{
				long p;
				if (long.TryParse(n[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) k[i] = p;
			}
			if (dash < 0)
			{
				k[3] = 3;
				return k;
			}
			string s = v.Substring(dash + 1).ToLowerInvariant();
			k[3] = s.StartsWith("a") ? 0 : s.StartsWith("b") ? 1 : 2;
			int at = 0;
			while (at < s.Length && !char.IsDigit(s[at])) at++;
			int end = at;
			while (end < s.Length && char.IsDigit(s[end])) end++;
			long t;
			if (end > at && long.TryParse(s.Substring(at, end - at), NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) k[4] = t;
			return k;
		}
	}
}
