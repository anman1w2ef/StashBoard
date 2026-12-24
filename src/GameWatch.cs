using System;
using System.Globalization;
using System.Runtime.InteropServices;
using FistVR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StashBoard
{
	/// <summary>
	/// The whole game, whether a board is open or not (1.3.2-a15): every 30 s a "Game" line in the log with the frame times,
	/// how many interactive objects there are, the graphics card (memory and how busy it is, GpuMemory.cs) and memory. For tests
	/// where the game gets slow with many items out (from the item spawner too, without StashBoard), to tell what grows.
	/// Test builds always write it; releases only with Detailed log (OPTIONS > PERFORMANCE > DEBUG).
	/// The game calls FVRUpdate / FVRFixedUpdate on every enabled interactive object whose GameObject is active
	/// (FVRInteractiveObject.All) each frame and each physics step, so their number is one cost of many items out; items whose
	/// rigidbody is awake also cost physics (docs/dev/game-notes.md).
	/// Each frame (StashBoardPlugin.Update) adds the frame's time to a table; the counting and the line come once per 30 s.
	/// From 1.3.2-a16 the line also says how many garbage collections ran (GC.CollectionCount(0): Unity 5.6's Mono collects the
	/// whole heap each time, which stops the game for a while) and how many of the frames over 50 ms had one.
	/// </summary>
	internal static class GameWatch
	{
		private const float Every = 30f;
		private const int Bins = 250; // frame times in whole ms; 249 ms and longer go in the last
		private static readonly int[] _bins = new int[Bins];
		private static int _frames, _over50, _boardFrames, _gcs, _gcSlow, _gcLast = -1;
		private static double _msSum;
		private static float _msMax, _logAt = -1f;
		private static string _sceneFrom;
		private static bool _gpuStarted, _gpuErrorSaid;

		[DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();

		/// <summary>Once a frame.</summary>
		public static void Tick()
		{
			bool on = StashBoardPlugin.IsTest || (StashBoardPlugin.DetailedLog != null && StashBoardPlugin.DetailedLog.Value);
			GpuMemory.Paused = !on;
			if (!on)
			{
				_logAt = -1f; // starts afresh when it is turned on
				return;
			}
			if (_logAt < 0f)
			{
				StartGpu();
				Reset();
				return; // this frame's time may be from before
			}
			float ms = Time.unscaledDeltaTime * 1000f;
			_bins[Mathf.Clamp((int)ms, 0, Bins - 1)]++;
			_frames++;
			_msSum += ms;
			if (ms > _msMax) _msMax = ms;
			// collections since the last frame: they ran in the frame just timed
			int gc = Perf.GcCount();
			int ran = gc >= 0 && _gcLast >= 0 && gc > _gcLast ? gc - _gcLast : 0;
			_gcLast = gc;
			_gcs += ran;
			long made = Perf.ScriptsNow();
			if (_madeLast > 0 && made > _madeLast) Perf.MadeByGame += made - _madeLast;
			_madeLast = made;
			if (ms > 50f)
			{
				_over50++;
				if (ran > 0) _gcSlow++;
			}
			if (Board.AnyOpen()) _boardFrames++;
			if (Time.unscaledTime < _logAt) return;
			try
			{
				StashBoardPlugin.Log.LogInfo(Line());
			}
			catch (Exception ex)
			{
				StashBoardPlugin.Log.LogWarning("Game line failed: " + ex.Message);
			}
			Reset();
		}

		private static long _madeLast; // the scripts' memory a frame ago

		private static void Reset()
		{
			Array.Clear(_bins, 0, Bins);
			_frames = _over50 = _boardFrames = _gcs = _gcSlow = 0;
			_gcLast = Perf.GcCount();
			_madeLast = 0;
			Perf.MadeByGame = Perf.MadeByBoards = 0;
			_msSum = 0;
			_msMax = 0f;
			_sceneFrom = SceneName();
			_logAt = Time.unscaledTime + Every;
		}

		private static void StartGpu()
		{
			if (_gpuStarted) return;
			_gpuStarted = true;
			int pid;
			try { pid = (int)GetCurrentProcessId(); }
			catch (Exception)
			{
				try
				{
					using (System.Diagnostics.Process p = System.Diagnostics.Process.GetCurrentProcess()) pid = p.Id;
				}
				catch (Exception) { return; } // no GPU part in the line
			}
			GpuMemory.Start(pid, 5000);
		}

		private static string SceneName()
		{
			try { return SceneManager.GetActiveScene().name; }
			catch (Exception) { return "?"; }
		}

		// "Game (30 s, scene IndoorRange, no board open): 89.8 fps (median 11 ms; 1% of frames 14 ms or more; max 52 ms; 1 over
		// 50 ms; headset 90 Hz); 3 garbage collection(s) (1 of the 1 frames over 50 ms had one); 1234 interactive objects (812 updated each frame; 140 of them items, 12 moving); graphics card:
		// game 5.1 GB on it (most 5.3) + 0.2 GB in PC RAM; all programs 11.9 / 16.0 GB (most 12.1); 3D busy: game 78 %, all
		// programs 85 % (most 100 %); game memory 9800 MB; PC RAM free 21.3 / 47.8 GB, commit free 30.1 GB."
		private static string Line()
		{
			CultureInfo ci = CultureInfo.InvariantCulture;
			string scene = SceneName();
			string where = scene == _sceneFrom ? "scene " + scene : "scene " + _sceneFrom + " -> " + scene + ", loading in it";
			string board = _boardFrames == 0 ? "no board open" : _boardFrames >= _frames ? "board open" : "board open part of the time";
			string fps = _msSum > 0 ? (_frames * 1000.0 / _msSum).ToString("0.0", ci) : "?";
			string hz = "";
			try
			{
				float r = UnityEngine.VR.VRDevice.refreshRate;
				if (r > 0f) hz = "; headset " + r.ToString("0", ci) + " Hz";
			}
			catch (Exception) { }
			string frames = fps + " fps (median " + SlowestPart(0.5f) + " ms; 1% of frames " + SlowestPart(0.01f) + " ms or more; max "
				+ _msMax.ToString("0", ci) + " ms; " + _over50 + " over 50 ms" + hz + "); " + (_gcLast < 0 ? "garbage collections: ?" : _gcs
				+ " garbage collection(s)" + (_over50 > 0 ? " (" + _gcSlow + " of the " + _over50 + " frames over 50 ms had one)" : ""))
				+ "; " + Perf.MadeText();
			string sys = Perf.SystemText();
			string gpu = Gpu();
			return "Game (" + Every.ToString("0", ci) + " s, " + where + ", " + board + "): " + frames + "; " + Objects()
				+ (gpu.Length > 0 ? "; " + gpu : "") + "; game memory " + Perf.MB(Perf.ProcessBytes()) + (sys.Length > 0 ? "; " + sys : "") + ".";
		}

		/// <summary>The frame time (whole ms) that the slowest part of the frames (0.01 = 1%) took or more.</summary>
		private static int SlowestPart(float part)
		{
			int want = Mathf.Max(1, Mathf.CeilToInt(_frames * part)), seen = 0;
			for (int i = Bins - 1; i >= 0; i--)
			{
				seen += _bins[i];
				if (seen >= want) return i;
			}
			return 0;
		}

		/// <summary>The game's interactive objects: all, those it updates each frame, the items among them and those moving.</summary>
		private static string Objects()
		{
			System.Collections.Generic.List<FVRInteractiveObject> all = FVRInteractiveObject.All;
			if (all == null) return "interactive objects: ?";
			int total = 0, active = 0, items = 0, moving = 0;
			for (int i = 0; i < all.Count; i++)
			{
				FVRInteractiveObject o = all[i];
				if (o == null) continue;
				total++;
				if (!o.enabled || !o.gameObject.activeInHierarchy) continue; // what FVRInteractiveObject.GlobalUpdate skips
				active++;
				FVRPhysicalObject p = o as FVRPhysicalObject;
				if (p == null) continue;
				items++;
				Rigidbody rb = p.RootRigidbody;
				if (rb != null && !rb.isKinematic && !rb.IsSleeping()) moving++;
			}
			return total + " interactive objects (" + active + " updated each frame; " + items + " of them items, " + moving + " moving)";
		}

		/// <summary>GB without its unit ("?" if not known).</summary>
		private static string Num(long bytes)
		{
			return Perf.GB(bytes).Replace(" GB", "");
		}

		/// <summary>The graphics card's part of the line, or "" (said once when Windows cannot tell).</summary>
		private static string Gpu()
		{
			if (!_gpuStarted) return "";
			string err = GpuMemory.Error;
			if (err != null)
			{
				if (_gpuErrorSaid) return "";
				_gpuErrorSaid = true;
				return "graphics card: not known (" + err + ")";
			}
			long game, shared, card, gameMax, cardMax;
			float busyGame, busyAll, busyAllMax;
			GpuMemory.Get(out game, out shared, out card);
			GpuMemory.TakeWindow(out gameMax, out cardMax, out busyGame, out busyAll, out busyAllMax);
			if (game < 0 && card < 0) return "graphics card: not read yet";
			int totalMb = SystemInfo.graphicsMemorySize;
			string s = "graphics card: game " + Perf.GB(game) + " on it (most " + Num(gameMax) + ") + " + Perf.GB(shared) + " in PC RAM; all programs "
				+ Num(card) + (totalMb > 0 ? " / " + Perf.GB(totalMb * 1024L * 1024L) : " GB") + " (most " + Num(cardMax) + ")";
			if (busyAll >= 0f)
			{
				CultureInfo ci = CultureInfo.InvariantCulture;
				s += "; 3D busy: game " + busyGame.ToString("0", ci) + " %, all programs " + busyAll.ToString("0", ci) + " % (most "
					+ busyAllMax.ToString("0", ci) + " %)";
			}
			return s;
		}
	}
}
