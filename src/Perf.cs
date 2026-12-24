using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Profiling;

namespace StashBoard
{
	/// <summary>Memory readings for the PERFORMANCE tab and the log (whatever this game's runtime can tell).</summary>
	internal static class Perf
	{
		private static bool _processFailed, _winFailed, _sysFailed;

		[StructLayout(LayoutKind.Sequential)]
		private struct ProcessCounters
		{
			public uint cb, PageFaultCount;
			public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
				QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
		}

		[StructLayout(LayoutKind.Sequential)]
		private class MemoryStatus
		{
			public uint dwLength, dwMemoryLoad;
			public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
		}

		[DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
		[DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")] private static extern bool K32GetProcessMemoryInfo(IntPtr process, ref ProcessCounters counters, uint size);
		[DllImport("psapi.dll", EntryPoint = "GetProcessMemoryInfo")] private static extern bool PsapiGetProcessMemoryInfo(IntPtr process, ref ProcessCounters counters, uint size);
		[DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus status);

		private static int _winApi; // 0 = not tried, 1 = kernel32, 2 = psapi

		/// <summary>The game's own memory from Windows (private bytes = what it has reserved in RAM + page file); -1 if unknown.</summary>
		private static long WindowsProcessBytes()
		{
			if (_winFailed) return -1;
			ProcessCounters c = new ProcessCounters();
			c.cb = (uint)Marshal.SizeOf(typeof(ProcessCounters));
			IntPtr me = GetCurrentProcess();
			if (_winApi != 2)
			{
				try
				{
					if (K32GetProcessMemoryInfo(me, ref c, c.cb)) { _winApi = 1; return Bytes(c); }
				}
				catch (Exception) { }
				if (_winApi == 1) return -1;
			}
			try
			{
				if (PsapiGetProcessMemoryInfo(me, ref c, c.cb)) { _winApi = 2; return Bytes(c); }
			}
			catch (Exception) { }
			_winFailed = true;
			return -1;
		}

		private static long Bytes(ProcessCounters c)
		{
			long v = (long)c.PrivateUsage.ToUInt64();
			if (v <= 0) v = (long)c.WorkingSetSize.ToUInt64();
			return v > 0 ? v : -1;
		}

		/// <summary>The whole PC: free RAM, total RAM, and free commit (RAM + page file left; at 0 the game crashes).</summary>
		public static bool SystemMemory(out long freeRam, out long totalRam, out long freeCommit)
		{
			freeRam = totalRam = freeCommit = -1;
			if (_sysFailed) return false;
			try
			{
				MemoryStatus m = new MemoryStatus();
				m.dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatus));
				if (!GlobalMemoryStatusEx(m)) return false;
				freeRam = (long)m.ullAvailPhys;
				totalRam = (long)m.ullTotalPhys;
				freeCommit = (long)m.ullAvailPageFile;
				return true;
			}
			catch (Exception)
			{
				_sysFailed = true;
				return false;
			}
		}

		public const long OneGB = 1L << 30;
		private static float _commitAt = -10f;
		private static long _commitFree = -1;

		/// <summary>RAM + page file the PC still has for the game (checked at most twice a second); -1 if unknown.</summary>
		public static long CommitFree()
		{
			if (Time.realtimeSinceStartup - _commitAt >= 0.5f)
			{
				_commitAt = Time.realtimeSinceStartup;
				long f, t, c;
				_commitFree = SystemMemory(out f, out t, out c) ? c : -1;
			}
			return _commitFree;
		}

		/// <summary>True if the PC is known to have less than this much memory left (unknown = not low).</summary>
		public static bool Low(long bytes)
		{
			long c = CommitFree();
			return c >= 0 && c < bytes;
		}

		public static string GB(long bytes)
		{
			if (bytes < 0) return "?";
			return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
		}

		/// <summary>"PC RAM free 21.3 / 47.8 GB, commit free 30.1 GB", or "" if unknown.</summary>
		public static string SystemText()
		{
			long free, total, commit;
			if (!SystemMemory(out free, out total, out commit)) return "";
			return "PC RAM free " + GB(free).Replace(" GB", "") + " / " + GB(total) + ", commit free " + GB(commit);
		}

		// ---------- what StashBoard did in a frame (for slow-frame lines) ----------

		private struct NoteRec { public int Frame; public string Text; }
		private static readonly NoteRec[] _notes = new NoteRec[32];
		private static int _noteNext;

		public static void Note(string text)
		{
			_notes[_noteNext] = new NoteRec { Frame = Time.frameCount, Text = text };
			_noteNext = (_noteNext + 1) % _notes.Length;
		}

		public static string NotesOf(int frame)
		{
			List<string> l = null;
			for (int i = 0; i < _notes.Length; i++)
			{
				NoteRec r = _notes[(_noteNext + i) % _notes.Length];
				if (r.Text == null || r.Frame != frame) continue;
				if (l == null) l = new List<string>();
				l.Add(r.Text);
			}
			return l == null ? "" : string.Join("; ", l.ToArray());
		}

		// ---------- saving the stash ----------

		public static int SaveCount;
		public static float SaveMsTotal, SaveMsMax;
		public static long SaveBytes;
		public static int SavePagesMade, SavePagesAll; // pages made into text again / pages, added up over the saves

		/// <summary>made: pages made into text again, of all; -1: the whole stash was.</summary>
		public static void Saved(float ms, long bytes, int made, int all)
		{
			SaveCount++;
			SavePagesMade += made < 0 ? all : made;
			SavePagesAll += all;
			SaveMsTotal += ms;
			if (ms > SaveMsMax) SaveMsMax = ms;
			SaveBytes = bytes;
			Note("saved the stash (text made in " + ms.ToString("0.0", CultureInfo.InvariantCulture) + " ms, " + (made < 0 ? "every page" : made + " of " + all + " pages") + ", " + (bytes / 1024) + " KB)");
		}

		public static string SaveText()
		{
			if (SaveCount == 0) return "no saves";
			string why = SaveWhyText();
			return SaveCount + " save(s) avg " + (SaveMsTotal / SaveCount).ToString("0.0", CultureInfo.InvariantCulture) + " ms max "
				+ SaveMsMax.ToString("0.0", CultureInfo.InvariantCulture) + " ms, " + (SaveBytes / 1024) + " KB, " + SavePagesMade + " of " + SavePagesAll + " pages made again" + (why.Length > 0 ? " (by " + why + ")" : "");
		}

		private static readonly Dictionary<string, int> _saveWhy = new Dictionary<string, int>();

		public static void SaveReason(string why)
		{
			if (string.IsNullOrEmpty(why)) why = "?";
			int n;
			_saveWhy.TryGetValue(why, out n);
			_saveWhy[why] = n + 1;
		}

		/// <summary>"HidePage 12, later:CheckFit 3" (most first).</summary>
		public static string SaveWhyText()
		{
			if (_saveWhy.Count == 0) return "";
			List<KeyValuePair<string, int>> l = new List<KeyValuePair<string, int>>(_saveWhy);
			l.Sort((x, y) => y.Value.CompareTo(x.Value));
			List<string> parts = new List<string>();
			for (int i = 0; i < l.Count && i < 4; i++) parts.Add(l[i].Key + " " + l[i].Value);
			return string.Join(", ", parts.ToArray());
		}

		public static void ResetSaves() { SaveCount = 0; SaveMsTotal = 0f; SaveMsMax = 0f; SavePagesMade = 0; SavePagesAll = 0; _saveWhy.Clear(); }

		public static int GcCount()
		{
			try { return GC.CollectionCount(0); } catch (Exception) { return -1; }
		}

		// What the scripts' memory grew by (new objects: the more, the more often the game stops 0.1 - 0.2 s to clean up): the whole
		// game, and StashBoard's boards in it. Only counted with Detailed log on; Mono counts whole blocks, so it is about right
		// over 30 s, not for one frame (1.4.0-a104)
		public static long MadeByGame, MadeByBoards;

		public static long ScriptsNow() { return GC.GetTotalMemory(false); }

		public static string MadeText()
		{
			return "scripts made about " + (MadeByGame / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB of new objects, StashBoard's boards "
				+ (MadeByBoards / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB of it";
		}

		/// <summary>Memory the whole game uses (private bytes, else working set); -1 if unknown.</summary>
		public static long ProcessBytes()
		{
			long w = WindowsProcessBytes();
			if (w > 0) return w;
			if (_processFailed) return -1;
			try
			{
				using (System.Diagnostics.Process p = System.Diagnostics.Process.GetCurrentProcess())
				{
					long v = p.PrivateMemorySize64;
					if (v <= 0) v = p.WorkingSet64;
					return v > 0 ? v : -1;
				}
			}
			catch (Exception)
			{
				_processFailed = true;
				return -1;
			}
		}

		/// <summary>Memory Unity itself has allocated (models, textures, objects); -1 if this build does not tell.</summary>
		public static long UnityBytes()
		{
			try
			{
				long v = Profiler.GetTotalAllocatedMemoryLong();
				return v > 0 ? v : -1;
			}
			catch (Exception) { return -1; }
		}

		/// <summary>Memory used by scripts (C#); -1 if unknown.</summary>
		public static long ScriptBytes()
		{
			try
			{
				long v = Profiler.GetMonoUsedSizeLong();
				if (v <= 0) v = GC.GetTotalMemory(false);
				return v > 0 ? v : -1;
			}
			catch (Exception) { return -1; }
		}

		/// <summary>The best overall reading, for before / after comparisons.</summary>
		public static long Now()
		{
			long p = ProcessBytes();
			return p > 0 ? p : UnityBytes();
		}

		public static string MB(long bytes)
		{
			if (bytes < 0) return "?";
			return (bytes / (1024.0 * 1024.0)).ToString("0", CultureInfo.InvariantCulture) + " MB";
		}

		public static string DeltaMB(long bytes)
		{
			double mb = bytes / (1024.0 * 1024.0);
			return (mb >= 0 ? "+" : "") + mb.ToString("0", CultureInfo.InvariantCulture) + " MB";
		}
	}

	/// <summary>
	/// Memory the game took while StashBoard was loading items this session (page loads, preload). Mod items stay in
	/// memory once loaded, so this only grows until the game restarts. Anything else loading at the same time counts too.
	/// </summary>
	internal static class Budget
	{
		public const long MB = 1024L * 1024L;
		public static long Used;

		public static void Add(long delta)
		{
			if (delta > 0) Used += delta;
		}

		private static float _t0 = -1f, _t1 = -1f; // the last stretch counted (realtimeSinceStartup), and the memory at its ends
		private static long _m0, _m1;

		/// <summary>
		/// What the game took since (time, memory) until now, when something of ours was loading. Two pages loading at the same time see
		/// the same memory grow: what was counted already is left out (1.4.0-a91; before, 16 GB were counted twice).
		/// </summary>
		public static void Add(float since, long mem)
		{
			long now = Perf.Now();
			if (mem <= 0 || now <= 0) return;
			if (since >= _t1 || _t1 < 0f)
			{
				Add(now - mem);
				_t0 = since;
				_m0 = mem;
			}
			else
			{
				Add(now - _m1);
				if (since < _t0)
				{
					Add(_m0 - mem); // it began before that stretch
					_t0 = since;
					_m0 = mem;
				}
			}
			_t1 = Time.realtimeSinceStartup;
			_m1 = now;
		}

		public static string Text()
		{
			return (Used / MB) + " MB";
		}
	}
}
