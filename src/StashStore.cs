using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;

namespace StashBoard
{
	/// <summary>Loads and saves stash.json. Writes go to a temp file first and keep a .bak copy.</summary>
	public class StashStore
	{
		private readonly string _path;
		public StashData Data { get; private set; }

		public StashStore(string path)
		{
			_path = path;
		}

		public void Load()
		{
			Data = TryRead(_path);
			if (Data == null && !File.Exists(_path))
			{
				// The game stopped between removing the old file and putting the new one in place: the new one is .tmp
				Data = TryRead(_path + ".tmp");
				if (Data != null) StashBoardPlugin.Log.LogWarning("stash.json was missing; loaded the last save (stash.json.tmp).");
				else
				{
					Data = TryRead(_path + ".bak");
					if (Data != null) StashBoardPlugin.Log.LogWarning("stash.json was missing; loaded stash.json.bak.");
				}
			}
			if (Data == null && File.Exists(_path))
			{
				// Do not overwrite a file we could not read: move it aside and try the backup.
				string corrupt = _path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
				try
				{
					File.Move(_path, corrupt);
					StashBoardPlugin.Log.LogError("stash.json could not be read. It was moved to " + corrupt);
				}
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogError("stash.json could not be read or moved: " + ex);
				}
				Data = TryRead(_path + ".bak");
				if (Data != null) StashBoardPlugin.Log.LogWarning("Loaded stash from stash.json.bak instead.");
			}
			if (Data == null) Data = new StashData();
			if (Data.Groups == null) Data.Groups = new List<StashGroup>();
			if (Data.Pages == null) Data.Pages = new List<StashPage>();
			if (Data.Groups.Count == 0)
			{
				// Version 1 file: its pages become "Set1", plus a few empty sets to choose from.
				if (File.Exists(_path))
				{
					try { File.Copy(_path, _path + ".v1.bak", true); }
					catch (Exception) { /* backup is best effort */ }
				}
				StashGroup first = new StashGroup { Name = "Set1", Pages = new List<StashPage>(Data.Pages) };
				Data.Groups.Add(first);
				foreach (string n in DefaultGroupNames) if (n != "Set1") Data.Groups.Add(new StashGroup { Name = n });
				Data.Pages.Clear();
				Data.CurrentGroup = 0;
				if (Data.Version < 2) StashBoardPlugin.Log.LogInfo("Stash moved to page sets (old pages are in Set1). Old file kept as stash.json.v1.bak");
			}
			Data.Version = 3;
			if (Data.Vise == null) Data.Vise = new StashVise();
			if (Data.Vise.Items == null) Data.Vise.Items = new List<StashEntry>();
			foreach (StashEntry e in Data.Vise.Items)
			{
				if (e == null) continue;
				if (e.Proxies == null) e.Proxies = new List<string>();
				if (e.Parts == null) e.Parts = new List<PartState>();
			}
			foreach (StashGroup g in Data.Groups)
			{
				if (string.IsNullOrEmpty(g.Name)) g.Name = "Set";
				if (g.Pages == null) g.Pages = new List<StashPage>();
				foreach (StashPage p in g.Pages)
				{
					if (p.Entries == null) p.Entries = new List<StashEntry>();
					foreach (StashEntry e in p.Entries)
					{
						if (e.Proxies == null) e.Proxies = new List<string>();
						if (e.Parts == null) e.Parts = new List<PartState>();
					}
				}
				while (g.Pages.Count < 1) g.Pages.Add(new StashPage());
				g.LastPage = Mathf.Clamp(g.LastPage, 0, g.Pages.Count - 1);
			}
			Data.CurrentGroup = Mathf.Clamp(Data.CurrentGroup, 0, Data.Groups.Count - 1);

			int count = 0, pages = 0;
			foreach (StashGroup g in Data.Groups)
				foreach (StashPage p in g.Pages) { pages++; count += p.Entries.Count; }
			StashBoardPlugin.Log.LogInfo("Stash loaded: " + Data.Groups.Count + " set(s), " + pages + " page(s), " + count + " item(s).");
			PrepareText();
		}

		/// <summary>Every page as text once while the game starts, so that the first save has little to do too.</summary>
		private void PrepareText()
		{
			if (_text.Problem != null) StashBoardPlugin.Log.LogWarning("Saving: every page is made into text each time (" + _text.Problem + ").");
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				List<byte[]> pieces = _text.Make(Data);
				if (pieces != null)
					StashBoardPlugin.Log.LogInfo("Stash text ready: " + _text.Total + " page(s), " + (StashText.Length(pieces) / 1024) + " KB in " + sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms.");
			}
			catch (Exception ex)
			{
				_text.Forget();
				StashBoardPlugin.Log.LogWarning("Stash text could not be prepared: " + ex.Message);
			}
		}

		public static readonly string[] DefaultGroupNames = { "Set1", "Set2", "Set3" };

		/// <summary>
		/// Shared stash (one for all mod profiles): bring in the stash this profile had in its own config folder.
		/// No shared stash yet: it is copied over. Otherwise its sets that hold items are added, named "Set1 (profile)".
		/// The profile's file is then renamed (.moved / .merged), so this happens once.
		/// </summary>
		public static void BringInProfileStash(string localPath, string sharedPath, string profile)
		{
			try
			{
				if (!File.Exists(localPath) || string.Equals(Path.GetFullPath(localPath), Path.GetFullPath(sharedPath), StringComparison.OrdinalIgnoreCase)) return;
				if (!File.Exists(sharedPath))
				{
					File.Copy(localPath, sharedPath);
					File.Move(localPath, localPath + ".moved");
					StashBoardPlugin.Log.LogInfo("Stash of profile " + profile + " moved to the shared stash (" + sharedPath + ").");
					return;
				}
				StashData shared = TryRead(sharedPath), local = TryRead(localPath);
				if (shared == null || local == null)
				{
					StashBoardPlugin.Log.LogWarning("Could not add the stash of profile " + profile + " to the shared stash; " + localPath + " was left as it is.");
					return;
				}
				if (shared.Groups == null) shared.Groups = new List<StashGroup>();
				List<StashGroup> sets = local.Groups != null && local.Groups.Count > 0 ? local.Groups : new List<StashGroup>();
				if (sets.Count == 0 && local.Pages != null && local.Pages.Count > 0) sets.Add(new StashGroup { Name = "Set1", Pages = local.Pages });
				int added = 0, items = 0;
				foreach (StashGroup g in sets)
				{
					int n = 0;
					if (g.Pages != null) foreach (StashPage pg in g.Pages) n += pg.Entries != null ? pg.Entries.Count : 0;
					if (n == 0) continue; // empty sets are not worth bringing over
					g.Name = g.Name + " (" + profile + ")";
					shared.Groups.Add(g);
					added++;
					items += n;
				}
				if (added > 0)
				{
					string tmp = sharedPath + ".tmp";
					File.WriteAllText(tmp, JsonUtility.ToJson(shared, true));
					File.Copy(sharedPath, sharedPath + ".bak", true);
					File.Delete(sharedPath);
					File.Move(tmp, sharedPath);
				}
				File.Move(localPath, localPath + ".merged");
				StashBoardPlugin.Log.LogInfo("Stash of profile " + profile + ": " + added + " set(s) with " + items + " item(s) added to the shared stash.");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Could not bring in the stash of profile " + profile + ": " + ex.Message);
			}
		}

		private static StashData TryRead(string path)
		{
			try
			{
				if (!File.Exists(path)) return null;
				string json = File.ReadAllText(path);
				if (string.IsNullOrEmpty(json)) return null;
				StashData d = JsonUtility.FromJson<StashData>(json);
				if (d != null && !json.Contains("\"Vise\":"))
				{
					// No vise in the file (saved by 1.1.1 or earlier, or by test builds a1 / a2): it starts on.
					d.Vise = new StashVise { On = 1 };
					if (json.Contains("\"ViseItems\"")) TakeOldVise(d, json);
				}
				return d;
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogError("Failed to read " + path + ": " + ex.Message);
				return null;
			}
		}

		/// <summary>
		/// Test builds 1.2.0-a1 / a2 kept a vise per set: the shown set's (or the first that held a platform) becomes the vise
		/// of all sets.
		/// </summary>
		private static void TakeOldVise(StashData d, string json)
		{
			try
			{
				if (d.Vise == null) d.Vise = new StashVise();
				if (d.Vise.Items != null && d.Vise.Items.Count > 0) return;
				OldViseFile old = JsonUtility.FromJson<OldViseFile>(json);
				if (old == null || old.Groups == null || old.Groups.Count == 0) return;
				OldViseSet cur = old.Groups[Mathf.Clamp(old.CurrentGroup, 0, old.Groups.Count - 1)];
				OldViseSet from = cur != null && cur.ViseItems != null && cur.ViseItems.Count > 0 ? cur : null;
				bool on = false;
				foreach (OldViseSet g in old.Groups)
				{
					if (g == null) continue;
					if (g.ViseOn > 0) on = true;
					if (from == null && g.ViseItems != null && g.ViseItems.Count > 0) from = g;
				}
				OldViseSet src = from ?? cur;
				if (src == null) return;
				d.Vise.On = on ? 1 : 0;
				d.Vise.X = src.ViseX;
				d.Vise.Yaw = src.ViseYaw;
				d.Vise.Radius = src.ViseRadius;
				d.Vise.Items = from != null ? from.ViseItems : new List<StashEntry>();
				StashBoardPlugin.Log.LogInfo("Vise: now one for all sets" + (from != null ? " (holds what was in " + from.Name + "'s)" : "") + ".");
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Vise: could not read the old per-set vise: " + ex.Message);
			}
		}

		// Saving: the text is made here, the file is written by a background thread, so the game does not wait for the disk.
		// No line breaks or indents (about 30 % less text to make and write); the game reads it the same way.
		// Only the pages that changed are made into text again (StashText).
		private readonly StashText _text = new StashText();
		private readonly object _writeLock = new object();
		private List<byte[]> _pendingText;
		private bool _saved;          // something was saved since the game started
		private int _checked, _wrong; // saves compared with the whole stash made into text, and how many were not the same
		private bool _writerBusy;
		private volatile bool _lastWriteFailed;
		private volatile string _writeError;
		private volatile float _lastWriteMs = -1f;

		/// <summary>
		/// False if the stash could not be turned into text, or the last file write failed. check: also makes the whole stash
		/// into text at once and compares (slow); if they are not the same, the whole one is written.
		/// </summary>
		public bool Save(bool check = false)
		{
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			List<byte[]> text = null;
			try { text = _text.Make(Data); }
			catch (Exception ex)
			{
				_text.Forget();
				StashBoardPlugin.Log.LogWarning("Saving: the pages could not be put together, the whole stash is made into text instead: " + ex.Message);
			}
			bool byPage = text != null;
			if (!byPage)
			{
				try { text = new List<byte[]> { StashText.Bytes(JsonUtility.ToJson(Data, false)) }; }
				catch (Exception ex)
				{
					StashBoardPlugin.Log.LogError("Failed to save stash: " + ex);
					return false;
				}
			}
			float ms = (float)sw.Elapsed.TotalMilliseconds;
			if (byPage && (check || (StashBoardPlugin.IsTest && StashBoardPlugin.DetailedLog.Value))) text = Check(text);
			_saved = true;
			lock (_writeLock)
			{
				_pendingText = text; // a newer save replaces one not written yet
				if (!_writerBusy)
				{
					_writerBusy = true;
					ThreadPool.QueueUserWorkItem(WriteLoop);
				}
			}
			Perf.Saved(ms, StashText.Length(text), byPage ? _text.Made : -1, _text.Total);
			PollWrites();
			return !_lastWriteFailed;
		}

		/// <summary>
		/// The text put together from the pages must be the same as the whole stash made into text: that one is used if not.
		/// Test builds do this when a board closes, and at every save with Detailed log on; releases when the game quits.
		/// </summary>
		private List<byte[]> Check(List<byte[]> text)
		{
			try
			{
				byte[] whole = StashText.Bytes(JsonUtility.ToJson(Data, false));
				_checked++;
				int at = StashText.Difference(text, whole);
				if (at < 0) return text;
				_wrong++;
				_text.Forget();
				int from = Math.Max(0, at - 80);
				StashBoardPlugin.Log.LogWarning("Save check: the pages put together are NOT the same as the whole stash (byte " + at + " of " + whole.Length + ", put together "
					+ StashText.Length(text) + "). The whole stash is saved instead. There: ..." + System.Text.Encoding.UTF8.GetString(whole, from, Math.Min(160, whole.Length - from)) + "...");
				return new List<byte[]> { whole };
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Save check failed: " + ex.Message);
				return text;
			}
		}

		/// <summary>"12 save(s) compared with the whole stash, 0 not the same"; empty if none were.</summary>
		public string CheckText()
		{
			return _checked == 0 ? "" : _checked + " save(s) compared with the whole stash, " + _wrong + " not the same";
		}

		/// <summary>The game quits: if anything was saved, once more from the whole stash, then wait for the file.</summary>
		public void Quit(int waitMs)
		{
			if (_saved)
			{
				Save(true);
				_saved = false; // the boards and the plugin both call this
				if (StashBoardPlugin.IsTest) StashBoardPlugin.Log.LogInfo("Save check: " + CheckText() + ".");
			}
			WaitForWrites(waitMs);
		}

		private void WriteLoop(object state)
		{
			while (true)
			{
				List<byte[]> text;
				lock (_writeLock)
				{
					text = _pendingText;
					_pendingText = null;
					if (text == null)
					{
						_writerBusy = false;
						Monitor.PulseAll(_writeLock);
						return;
					}
				}
				System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
				string tmp = _path + ".tmp";
				try
				{
					using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read, 65536))
						foreach (byte[] b in text) fs.Write(b, 0, b.Length);
					if (File.Exists(_path))
					{
						File.Copy(_path, _path + ".bak", true);
						File.Delete(_path);
					}
					File.Move(tmp, _path);
					_lastWriteFailed = false;
				}
				catch (Exception ex)
				{
					_lastWriteFailed = true;
					_writeError = ex.ToString();
				}
				_lastWriteMs = (float)sw.Elapsed.TotalMilliseconds;
			}
		}

		/// <summary>Main thread: report a failed write in the log (the thread does not log itself).</summary>
		public void PollWrites()
		{
			string err = _writeError;
			if (err == null) return;
			_writeError = null;
			StashBoardPlugin.Log.LogError("Failed to save stash: " + err);
		}

		/// <summary>The last file write failed (disk full, file locked ...).</summary>
		public bool WriteFailed { get { return _lastWriteFailed; } }

		/// <summary>Milliseconds the last file write took in the background; -1 if none yet.</summary>
		public float LastWriteMs { get { return _lastWriteMs; } }

		/// <summary>Wait (up to the time given) until everything saved is in the file. For quitting the game.</summary>
		public void WaitForWrites(int ms)
		{
			DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
			lock (_writeLock)
			{
				while (_writerBusy)
				{
					int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
					if (left <= 0) break;
					Monitor.Wait(_writeLock, left);
				}
			}
			PollWrites();
		}

	}

#pragma warning disable 0649 // filled in by JsonUtility
	/// <summary>Only for reading the per-set vise of test builds 1.2.0-a1 / a2 (see StashStore.TakeOldVise).</summary>
	[Serializable]
	public class OldViseFile
	{
		public int CurrentGroup;
		public List<OldViseSet> Groups = new List<OldViseSet>();
	}

	[Serializable]
	public class OldViseSet
	{
		public string Name;
		public int ViseOn;
		public float ViseX;
		public float ViseYaw;
		public float ViseRadius;
		public List<StashEntry> ViseItems = new List<StashEntry>();
	}
#pragma warning restore 0649
}
