using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace StashBoard
{
	/// <summary>
	/// One of StashBoard's own files (stash.json, deleted.json, ammo.json): reading it when the game starts, and writing it in
	/// the background, so the game does not wait for the disk. (Until 1.3.2-a11 each of the three had its own copy of this.)
	/// - Writing: a new text replaces one not written yet. It goes to name.tmp first; the file it replaces stays as name.bak.
	/// - Reading: a missing file means the game stopped between removing the old file and putting the new one in place: the
	///   .tmp is tried, then the .bak. A file that is there but cannot be read is never written over: it is moved aside
	///   (name.corrupt-date) and the .bak is used. If it cannot even be moved, it is left alone and nothing is written to it in
	///   this session (NoWrite); stash.json alone writes over it anyway (writeOverStuck, as it always did).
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

		/// <summary>The file could neither be read nor moved aside: it is left as it is, Write does nothing (see Load).</summary>
		public bool NoWrite { get; private set; }

		/// <summary>
		/// The file's contents (parse gets its text; an empty file counts as unreadable), with the fallbacks above; null if there
		/// is nothing to read. writeOverStuck: a file that can neither be read nor moved is still written over later.
		/// </summary>
		public T Load<T>(Func<string, T> parse, bool writeOverStuck = false) where T : class
		{
			T d = Read(FilePath, parse);
			if (d != null) return d;
			if (!File.Exists(FilePath))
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
			string corrupt = FilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
			try
			{
				File.Move(FilePath, corrupt);
				StashBoardPlugin.Log.LogError(_name + " could not be read. It was moved to " + corrupt);
			}
			catch (Exception ex)
			{
				if (!writeOverStuck)
				{
					NoWrite = true;
					StashBoardPlugin.Log.LogError(_name + " could not be read or moved; it is left as it is, and nothing is saved to it in this session: " + ex.Message);
					return null;
				}
				StashBoardPlugin.Log.LogError(_name + " could not be read or moved: " + ex);
			}
			d = Read(FilePath + ".bak", parse);
			if (d != null) StashBoardPlugin.Log.LogWarning("Loaded " + _name + ".bak instead.");
			return d;
		}

		/// <summary>One file's contents; null if it is not there, empty, or cannot be read (logged).</summary>
		public static T Read<T>(string path, Func<string, T> parse) where T : class
		{
			try
			{
				if (!File.Exists(path)) return null;
				string json = File.ReadAllText(path);
				return string.IsNullOrEmpty(json) ? null : parse(json);
			}
			catch (Exception ex)
			{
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

		/// <summary>Writes at once, on this thread: path.tmp first, the old file to path.bak, then the new one in its place.</summary>
		public static void WriteNow(string path, List<byte[]> text)
		{
			string tmp = path + ".tmp";
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read, 65536))
				foreach (byte[] b in text) fs.Write(b, 0, b.Length);
			if (File.Exists(path))
			{
				File.Copy(path, path + ".bak", true);
				File.Delete(path);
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
