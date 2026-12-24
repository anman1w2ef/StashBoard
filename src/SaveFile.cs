using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace StashBoard
{
	/// <summary>
	/// One of StashBoard's own files (stash.json, deleted.json, ammo.json, bags.json): reading it when the game starts, and writing it in
	/// the background, so the game does not wait for the disk. (Until 1.3.2-a11 each of the three had its own copy of this.)
	/// - Writing: a new text replaces one not written yet. It goes to name.tmp first; the file it replaces stays as name.bak.
	/// - Reading: a file another program holds at that moment (antivirus, a cloud or backup tool) is tried again for up to
	///   RetrySecs, so a passing lock does not bring back the older .bak (1.4.0-a81). A missing file means the game stopped between removing the old file and putting the new one in place: the
	///   .tmp is tried, then the .bak. A file that is there but cannot be read is never written over: it is moved aside
	///   (name.corrupt-date) and the .bak is used. If it is held all that time, or cannot even be moved, it is left alone: the
	///   .bak is shown, and nothing is written to the file in this session (NoWrite), so nothing in it can be lost.
	/// The writing thread never logs: Poll (main thread) reports a failed write.
	/// </summary>
	internal sealed class SaveFile
	{
		public readonly string FilePath;
		private readonly string _name; // for the log: "stash.json"

		public SaveFile(string path)
		{
			FilePath = path;
			_name = Path.GetFileName(path);
		}

		// ---------- reading ----------

		/// <summary>The file could not be read, nor moved aside: it is left as it is, Write does nothing (see Load).</summary>
		public bool NoWrite { get; private set; }

		/// <summary>The names of the files that are NoWrite, for the note on the board.</summary>
		public static readonly List<string> Unread = new List<string>();

		private const int RetryMs = 100;
		private static int _waitLeft = 5000; // ms, for all the files together: a file held for good does not cost this for each

		/// <summary>Another program has the file open (not: it is not there, or its text is broken).</summary>
		private static bool IsHeld(Exception ex)
		{
			return (ex is IOException && !(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException)) || ex is UnauthorizedAccessException;
		}

		/// <summary>Does what reads the file, again while another program holds it (until the time for that is used up; then it throws).</summary>
		private static T Patiently<T>(string path, Func<T> read)
		{
			int waited = 0;
			while (true)
			{
				try
				{
					T r = read();
					if (waited > 0) StashBoardPlugin.Log.LogInfo(Path.GetFileName(path) + " was held by another program; read after " + waited + " ms.");
					return r;
				}
				catch (Exception ex)
				{
					if (!IsHeld(ex) || _waitLeft <= 0) throw;
				}
				Thread.Sleep(RetryMs);
				_waitLeft -= RetryMs;
				waited += RetryMs;
			}
		}

		/// <summary>Copies one of the files, waiting for it as Load does. Throws if it cannot.</summary>
		public static void CopyPatiently(string from, string to)
		{
			Patiently(from, () => { File.Copy(from, to, true); return true; });
		}

		private void LeaveAlone(string why)
		{
			NoWrite = true;
			if (!Unread.Contains(_name)) Unread.Add(_name);
			StashBoardPlugin.Log.LogError(_name + " " + why + "; it is left as it is, and nothing is saved to it until the game is started again.");
		}

		/// <summary>
		/// The file's contents (parse gets its text; an empty file counts as unreadable), with the fallbacks above; null if there
		/// is nothing to read.
		/// </summary>
		public T Load<T>(Func<string, T> parse) where T : class
		{
			bool held;
			T d = Read(FilePath, parse, out held);
			if (d != null) return d;
			if (held) LeaveAlone("could not be read: another program has it open");
			else if (!File.Exists(FilePath))
			{
				d = Read(FilePath + ".tmp", parse);
				if (d != null)
				{
					StashBoardPlugin.Log.LogWarning(_name + " was missing; loaded the last save (" + _name + ".tmp).");
					return d;
				}
				d = Read(FilePath + ".bak", parse);
				if (d != null) StashBoardPlugin.Log.LogWarning(_name + " was missing; loaded " + _name + ".bak.");
				return d;
			}
			else
			{
				string corrupt = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
				try
				{
					File.Move(FilePath, corrupt);
					StashBoardPlugin.Log.LogError(_name + " could not be read. It was moved to " + corrupt);
				}
				catch (Exception ex) { LeaveAlone("could not be read or moved (" + ex.Message + ")"); }
			}
			d = Read(FilePath + ".bak", parse);
			if (d != null) StashBoardPlugin.Log.LogWarning("Loaded " + _name + ".bak instead.");
			return d;
		}

		/// <summary>One file's contents; null if it is not there, empty, or cannot be read (logged).</summary>
		public static T Read<T>(string path, Func<string, T> parse) where T : class
		{
			bool held;
			return Read(path, parse, out held);
		}

		/// <summary>held: it is there, but another program has it open.</summary>
		private static T Read<T>(string path, Func<string, T> parse, out bool held) where T : class
		{
			held = false;
			try
			{
				if (!File.Exists(path)) return null;
				string json = Patiently(path, () => File.ReadAllText(path));
				return string.IsNullOrEmpty(json) ? null : parse(json);
			}
			catch (Exception ex)
			{
				held = IsHeld(ex);
				StashBoardPlugin.Log.LogError("Failed to read " + path + ": " + ex.Message);
				return null;
			}
		}

		// ---------- writing ----------

		private readonly object _lock = new object();
		private List<byte[]> _pending;
		private bool _busy;
		private volatile string _error;
		private volatile bool _failed;
		private volatile float _lastMs = -1f;

		/// <summary>The last write failed (disk full, file locked ...).</summary>
		public bool Failed { get { return _failed; } }

		/// <summary>Milliseconds the last write took in the background; -1 if none yet.</summary>
		public float LastWriteMs { get { return _lastMs; } }

		/// <summary>Written in the background, the pieces one after another. Nothing when NoWrite.</summary>
		public void Write(List<byte[]> text)
		{
			if (NoWrite || text == null) return;
			lock (_lock)
			{
				_pending = text; // a newer one replaces one not written yet
				if (_busy) return;
				_busy = true;
				ThreadPool.QueueUserWorkItem(WriteLoop);
			}
		}

		private void WriteLoop(object state)
		{
			while (true)
			{
				List<byte[]> text;
				lock (_lock)
				{
					text = _pending;
					_pending = null;
					if (text == null)
					{
						_busy = false;
						Monitor.PulseAll(_lock);
						return;
					}
				}
				Stopwatch sw = Stopwatch.StartNew();
				try
				{
					WriteNow(FilePath, text);
					_failed = false;
				}
				catch (Exception ex)
				{
					_failed = true;
					_error = ex.ToString();
				}
				_lastMs = (float)sw.Elapsed.TotalMilliseconds;
			}
		}

		[DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushFileBuffers(SafeFileHandle file);

		/// <summary>
		/// Writes at once, on this thread: path.tmp first, all of it onto the disk (else Windows may still hold it in memory when the
		/// PC stops, and the file would be empty or half written, 1.4.0-a104); then the old file becomes path.bak, the new one takes
		/// its place. Stopped in between, Load finds the .tmp.
		/// </summary>
		public static void WriteNow(string path, List<byte[]> text)
		{
			string tmp = path + ".tmp";
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read, 65536))
			{
				foreach (byte[] b in text) fs.Write(b, 0, b.Length);
				fs.Flush();
				try { FlushFileBuffers(fs.SafeFileHandle); }
				catch (Exception) { } // written all the same
			}
			if (File.Exists(path))
			{
				if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
				File.Move(path, path + ".bak");
			}
			File.Move(tmp, path);
		}

		/// <summary>Main thread: a failed write into the log.</summary>
		public void Poll()
		{
			string err = _error;
			if (err == null) return;
			_error = null;
			StashBoardPlugin.Log.LogError("Failed to save " + _name + ": " + err);
		}

		/// <summary>Waits (up to the time given) until what was written is in the file. For quitting the game.</summary>
		public void WaitForWrites(int ms)
		{
			DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
			lock (_lock)
			{
				while (_busy)
				{
					int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
					if (left <= 0) break;
					Monitor.Wait(_lock, left);
				}
			}
			Poll();
		}
	}
}
