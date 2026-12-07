using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace StashBoard
{
	/// <summary>
	/// The graphics card, as the Task Manager shows it (1.3.2-a15), for the Game line in the log (GameWatch.cs): Windows'
	/// performance counters "GPU Process Memory" (what this game uses: dedicated = on the card, shared = in the PC's RAM when the
	/// card is full), "GPU Adapter Memory" (the whole card, all programs) and "GPU Engine" (how busy the 3D engine is, for this
	/// game and for all programs, the VR compositor included). Unity 5.6 cannot tell any of this itself.
	/// Read on a background thread every few seconds: the counters walk every process (tens of ms), which would show as a hitch.
	/// Nothing here touches Unity, so it can be tried outside the game. If Windows has no such counters (before Windows 10 1709)
	/// or a call fails, it stops and says why (Error); without the engine counter, memory still works.
	/// </summary>
	internal static class GpuMemory
	{
		private const uint PdhMoreData = 0x800007D2, FmtDouble = 0x00000200, FmtLarge = 0x00000400;

		[DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);
		[DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
		[DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
		[DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
		[DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);

		private static readonly object _lock = new object();
		private static long _gameDedicated = -1, _gameShared = -1, _cardUsed = -1;
		private static long _gameMax = -1, _cardMax = -1;      // since TakeWindow
		private static double _busyGameSum, _busyAllSum, _busyAllMax = -1;
		private static int _busyCount;
		private static string _error;
		private static Thread _thread;
		private static volatile bool _stop;
		private static readonly ManualResetEvent _wake = new ManualResetEvent(false);

		/// <summary>True: skip the readings (Detailed log turned off in a release); the thread waits.</summary>
		internal static volatile bool Paused;

		/// <summary>Starts reading for the process pid, every everyMs milliseconds (once is enough: later calls do nothing).</summary>
		public static void Start(int pid, int everyMs)
		{
			if (_thread != null) return;
			_stop = false;
			_thread = new Thread(() => Run(pid, Math.Max(500, everyMs)));
			_thread.IsBackground = true; // never keeps the game from quitting
			_thread.Name = "StashBoard GPU memory";
			_thread.Start();
		}

		public static void Stop()
		{
			_stop = true;
			_wake.Set();
		}

		/// <summary>
		/// The last reading, in bytes (-1: not known yet, or not available). gameDedicated / gameShared: this game's; cardUsed:
		/// the graphics card's memory used by all programs (the card with the most in use).
		/// </summary>
		public static void Get(out long gameDedicated, out long gameShared, out long cardUsed)
		{
			lock (_lock)
			{
				gameDedicated = _gameDedicated;
				gameShared = _gameShared;
				cardUsed = _cardUsed;
			}
		}

		/// <summary>
		/// Since the last call (then starts again): the most card memory the game and all programs used (bytes, -1 unknown), and
		/// how busy the 3D engine was (percent, -1 unknown): the game's and all programs' average, and all programs' highest.
		/// </summary>
		public static void TakeWindow(out long gameMax, out long cardMax, out float busyGame, out float busyAll, out float busyAllMax)
		{
			lock (_lock)
			{
				gameMax = _gameMax;
				cardMax = _cardMax;
				busyGame = _busyCount > 0 ? (float)(_busyGameSum / _busyCount) : -1f;
				busyAll = _busyCount > 0 ? (float)(_busyAllSum / _busyCount) : -1f;
				busyAllMax = (float)_busyAllMax;
				_gameMax = _gameDedicated;
				_cardMax = _cardUsed;
				_busyGameSum = _busyAllSum = 0;
				_busyAllMax = -1;
				_busyCount = 0;
			}
		}

		/// <summary>Why it stopped, or null.</summary>
		public static string Error
		{
			get { lock (_lock) return _error; }
		}

		private static void Run(int pid, int everyMs)
		{
			IntPtr query = IntPtr.Zero;
			try
			{
				uint st = PdhOpenQuery(null, IntPtr.Zero, out query);
				if (st != 0) { Fail("PdhOpenQuery 0x" + st.ToString("X8")); return; }
				IntPtr procDedicated, procShared, cardDedicated, engine;
				st = PdhAddEnglishCounter(query, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out procDedicated);
				if (st == 0) st = PdhAddEnglishCounter(query, @"\GPU Process Memory(*)\Shared Usage", IntPtr.Zero, out procShared);
				else procShared = IntPtr.Zero;
				if (st == 0) st = PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cardDedicated);
				else cardDedicated = IntPtr.Zero;
				if (st != 0) { Fail("these counters are not in this Windows (0x" + st.ToString("X8") + ")"); return; }
				if (PdhAddEnglishCounter(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out engine) != 0) engine = IntPtr.Zero;
				string mine = "pid_" + pid + "_";
				List<KeyValuePair<string, long>> items = new List<KeyValuePair<string, long>>();
				Dictionary<string, double> all = new Dictionary<string, double>(), game = new Dictionary<string, double>();
				while (!_stop)
				{
					if (Paused)
					{
						_wake.WaitOne(everyMs, false);
						continue;
					}
					st = PdhCollectQueryData(query);
					if (st != 0) { Fail("PdhCollectQueryData 0x" + st.ToString("X8")); return; }
					long dedicated = SumOf(procDedicated, mine, items);
					long shared = SumOf(procShared, mine, items);
					long card = MaxOf(cardDedicated, items);
					double busyGame = -1, busyAll = -1;
					if (engine != IntPtr.Zero) Busy(engine, mine, items, all, game, out busyGame, out busyAll);
					lock (_lock)
					{
						_gameDedicated = dedicated;
						_gameShared = shared;
						_cardUsed = card;
						if (dedicated > _gameMax) _gameMax = dedicated;
						if (card > _cardMax) _cardMax = card;
						if (busyAll >= 0)
						{
							_busyGameSum += busyGame;
							_busyAllSum += busyAll;
							if (busyAll > _busyAllMax) _busyAllMax = busyAll;
							_busyCount++;
						}
					}
					_wake.WaitOne(everyMs, false);
				}
			}
			catch (Exception ex)
			{
				Fail(ex.GetType().Name + ": " + ex.Message); // e.g. no pdh.dll
			}
			finally
			{
				if (query != IntPtr.Zero)
				{
					try { PdhCloseQuery(query); }
					catch (Exception) { }
				}
			}
		}

		private static void Fail(string why)
		{
			lock (_lock)
			{
				_error = why;
				_gameDedicated = _gameShared = _cardUsed = -1;
			}
		}

		/// <summary>The sum over the instances whose name starts with prefix (this process, on every graphics card); -1 if none.</summary>
		private static long SumOf(IntPtr counter, string prefix, List<KeyValuePair<string, long>> items)
		{
			if (!Read(counter, FmtLarge, items)) return -1;
			long sum = -1;
			foreach (KeyValuePair<string, long> kv in items)
				if (kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) sum = Math.Max(0L, sum) + kv.Value;
			return sum;
		}

		private static long MaxOf(IntPtr counter, List<KeyValuePair<string, long>> items)
		{
			if (!Read(counter, FmtLarge, items)) return -1;
			long max = -1;
			foreach (KeyValuePair<string, long> kv in items) if (kv.Value > max) max = kv.Value;
			return max;
		}

		/// <summary>
		/// How busy the busiest 3D engine is (percent over the last few seconds), as the Task Manager's "3D" graph: one instance
		/// per process and engine ("pid_1234_luid_0x..._phys_0_eng_0_engtype_3D"), added up per engine (the name after the
		/// pid). game: this process's instances only. -1 if not known (the first reading has nothing to compare with).
		/// </summary>
		private static void Busy(IntPtr counter, string mine, List<KeyValuePair<string, long>> items, Dictionary<string, double> all,
			Dictionary<string, double> game, out double busyGame, out double busyAll)
		{
			busyGame = busyAll = -1;
			if (!Read(counter, FmtDouble, items) || items.Count == 0) return;
			all.Clear();
			game.Clear();
			foreach (KeyValuePair<string, long> kv in items)
			{
				int at = kv.Key.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
				if (at < 0) continue;
				string engine = kv.Key.Substring(at);
				double v = BitConverter.Int64BitsToDouble(kv.Value), had;
				all[engine] = (all.TryGetValue(engine, out had) ? had : 0) + v;
				if (kv.Key.StartsWith(mine, StringComparison.OrdinalIgnoreCase)) game[engine] = (game.TryGetValue(engine, out had) ? had : 0) + v;
			}
			if (all.Count == 0) return;
			busyAll = busyGame = 0;
			foreach (double v in all.Values) busyAll = Math.Max(busyAll, v);
			foreach (double v in game.Values) busyGame = Math.Max(busyGame, v);
		}

		/// <summary>
		/// All instances of a counter with a wildcard, as (name, value: a long, or a double's bits with FmtDouble). False if it
		/// could not be read.
		/// </summary>
		private static bool Read(IntPtr counter, uint format, List<KeyValuePair<string, long>> items)
		{
			items.Clear();
			uint size = 0, count;
			uint st = PdhGetFormattedCounterArray(counter, format, ref size, out count, IntPtr.Zero);
			if (st != PdhMoreData || size == 0) return st == 0;
			IntPtr buf = Marshal.AllocHGlobal((int)size);
			try
			{
				st = PdhGetFormattedCounterArray(counter, format, ref size, out count, buf);
				if (st != 0) return false;
				// PDH_FMT_COUNTERVALUE_ITEM_W: the name's pointer, then PDH_FMT_COUNTERVALUE (CStatus, then an 8-byte value), which
				// is aligned to 8 bytes: at 8 whether a pointer is 4 or 8 bytes. 24 bytes each.
				const int itemSize = 24, statusAt = 8, valueAt = 16;
				for (int i = 0; i < count; i++)
				{
					IntPtr item = new IntPtr(buf.ToInt64() + (long)i * itemSize);
					uint cs = (uint)Marshal.ReadInt32(item, statusAt);
					if (cs > 1) continue; // PDH_CSTATUS_VALID_DATA / NEW_DATA only
					string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item, 0)) ?? "";
					items.Add(new KeyValuePair<string, long>(name, Marshal.ReadInt64(item, valueAt)));
				}
				return true;
			}
			finally
			{
				Marshal.FreeHGlobal(buf);
			}
		}
	}
}
